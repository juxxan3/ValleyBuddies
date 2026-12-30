using System;
using Microsoft.Xna.Framework;
using System.Linq;
using System.Text;
using ValleyBuddies.Actions;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Bridge;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Memory;
using ValleyBuddies.Systems;
using Parts = ValleyBuddies.Utilities.Parts;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace ValleyBuddies;

public sealed class ActionSyncMessage
{
    public string NpcName { get; set; } = string.Empty;
    public JobKind Kind { get; set; }
    public long FarmerId { get; set; }
    public string FarmerName { get; set; } = string.Empty;
    public string Extra { get; set; } = string.Empty;
}

public sealed class ModEntry : Mod
{
    private static IModHelper? _staticHelper;
    private static IManifest? _staticManifest;
    private static ulong _lastMenuTick = 0;

    private static ModEntry? _instance;
    private static ActionsConfig _config = null!;
    public static ActionsConfig Config => _config ?? new();
    public static ulong CurrentTick { get; private set; }
    public static Multiplayer.MultiplayerSyncService? MultiplayerSync => _instance?._multiplayerSync;
    public static IConversationBridge ConversationBridge { get; private set; } = new NullConversationBridge();
    public static IMonitor? ModMonitor => _instance?.Monitor;
    public static ActionMemory? Memory => _instance?._memory;

    // ── Modo Dual Harmony (v4.0) ──
    public static bool IsAliveNpcsInstalled { get; private set; }
    public static bool IsOfflineModeActive =>
        _config?.ForceOfflineMode == true ||
        !IsAliveNpcsInstalled ||
        ConversationBridge?.Mode == ConversationBridgeMode.OfflineStandalone;
    public static bool IsAliveNpcsModeActive => !IsOfflineModeActive;

    private ActionRegistry _registry = null!;
    private ActionContext _context = null!;
    private ActionMemory _memory = null!;
    private Harmony _coreHarmony = null!;
    private Harmony _aliveNpcsHarmony = null!;
    private DynamicMailService _mailService = null!;
    private Multiplayer.MultiplayerSyncService _multiplayerSync = null!;
    private bool _active;
    private readonly ValleyAgencyApi _publicApi = new();

    public override object GetApi() => _publicApi;

    public override void Entry(IModHelper helper)
    {
        _instance = this;
        _staticHelper = helper;
        _staticManifest = ModManifest;
        Parts.Do("EasterEggEngine", () => ValleyBuddies.Systems.EasterEggEngine.InitializeFourthWall(helper));

        if (!Parts.Do("config.json", () => _config = helper.ReadConfig<ActionsConfig>()))
            _config = new ActionsConfig();
        _memory = new ActionMemory(helper, Monitor);
        _registry = new ActionRegistry();
        _context = new ActionContext(_config, Monitor, _memory, helper);
        _mailService = new DynamicMailService(helper);

        // each part starts by itself: if one cannot, the others do not notice
        Parts.Do("I18n", () =>
        {
            Utilities.I18n.Configure(helper, () => _config?.LanguageOverride);
            Utilities.I18n.SetLanguageOverride(_config.LanguageOverride);
        });
        Parts.Do("AssetLocalizationService", () => Utilities.AssetLocalizationService.Initialize(helper, Monitor));
        Parts.Do("TogetherModule", () => ValleyBuddies.Systems.TogetherModule.Initialize(helper, Monitor));
        Parts.Do("ShopDutyDetector", () => ShopDutyDetector.Initialize(helper, Monitor));
        Parts.Do("PostDialogueInviteMonitor", () => PostDialogueInviteMonitor.Initialize(helper, Monitor, _config));
        _multiplayerSync = new Multiplayer.MultiplayerSyncService(
            helper,
            ModManifest,
            CompanionSynergyManager.Instance,
            _mailService,
            dto =>
            {
                var farmhand = Game1.GetPlayer(dto.OwnerPlayerId, onlyOnline: true);
                string farmhandName = farmhand?.displayName ?? (farmhand?.Name ?? "Farmhand");
                Monitor.Log($"[Actions] Host received farmhand action '{dto.ActionName}' for {dto.NpcName} from {farmhandName} [{dto.OwnerPlayerId}] at '{dto.LocationName}'.", LogLevel.Info);

                bool canOverride = _config.AllowHostOverrideCompanion && dto.OwnerPlayerId == Game1.MasterPlayer.UniqueMultiplayerID;

                if (NpcActionExecutor.Instance.TryGetCompanionInfo(dto.NpcName, out var compInfo) && compInfo.FarmerId != 0 && compInfo.FarmerId != dto.OwnerPlayerId)
                {
                    var existingOwner = Game1.GetPlayer(compInfo.FarmerId, onlyOnline: true);
                    if (existingOwner != null && !canOverride)
                    {
                        string npcDisplay = Game1.getCharacterFromName(dto.NpcName)?.displayName ?? dto.NpcName;
                        string ownerDisplay = existingOwner.displayName ?? existingOwner.Name;
                        _multiplayerSync?.SendPrivateNotice(dto.OwnerPlayerId, Utilities.I18n.Get("mp.not_owner", new { npcName = npcDisplay, ownerName = ownerDisplay }));
                        return;
                    }
                }
                else if (NpcActionExecutor.Instance.HasActiveJob(dto.NpcName))
                {
                    var existing = NpcActionExecutor.Instance.GetAllActiveJobsSnapshot()
                        .FirstOrDefault(j => j.NpcName.Equals(dto.NpcName, StringComparison.OrdinalIgnoreCase));
                    if (existing != null && existing.OwnerPlayerId != dto.OwnerPlayerId)
                    {
                        var existingOwner = Game1.GetPlayer(existing.OwnerPlayerId, onlyOnline: true);
                        if (existingOwner != null && !canOverride)
                        {
                            string npcDisplay = Game1.getCharacterFromName(dto.NpcName)?.displayName ?? dto.NpcName;
                            string ownerDisplay = existingOwner.displayName ?? existingOwner.Name;
                            _multiplayerSync?.SendPrivateNotice(dto.OwnerPlayerId, Utilities.I18n.Get("mp.not_owner", new { npcName = npcDisplay, ownerName = ownerDisplay }));
                            return;
                        }
                    }
                }

                // N-04: el host aplica SU config de reclutamiento a las acciones de IA de farmhands.
                if (IsHostRecruitmentBlocked(dto, farmhandName))
                    return;

                try
                {
                    System.Text.Json.JsonElement clonedPayload = default;
                    if (!string.IsNullOrWhiteSpace(dto.PayloadJson))
                    {
                        using var payloadDoc = System.Text.Json.JsonDocument.Parse(dto.PayloadJson);
                        clonedPayload = payloadDoc.RootElement.Clone();
                    }

                    var req = new Actions.ActionRequest
                    {
                        Action = dto.ActionName,
                        NpcName = dto.NpcName,
                        OwnerPlayerId = dto.OwnerPlayerId,
                        Payload = clonedPayload
                    };
                    if (_registry.TryGet(req.Action, out var act) && act != null)
                    {
                        int hearts = farmhand?.getFriendshipHeartLevelForNPC(dto.NpcName) ?? 0;
                        if (!act.IsEnabled(_context))
                        {
                            _multiplayerSync?.SendPrivateNotice(dto.OwnerPlayerId, Utilities.I18n.Get("hud.refused", new { name = Actions.ActionWords.Who(dto.NpcName) }));
                            return;
                        }
                        if (hearts < act.GetMinHearts(_context))
                        {
                            string shown = Actions.ActionWords.Who(dto.NpcName);
                            _multiplayerSync?.SendPrivateNotice(dto.OwnerPlayerId, Actions.ActionWords.Task(act.Name) is { } task
                                ? Utilities.I18n.Get("mp.action.needs_hearts", new { npcName = shown, hearts = act.GetMinHearts(_context), action = task })
                                : Utilities.I18n.Get("hud.refused", new { name = shown }));
                            return;
                        }
                        var validation = act.Validate(req, _context, hearts);
                        if (!validation.IsSuccess)
                        {
                            // the reason is written for the log, in English; the player reads that the neighbour will not do it
                            Monitor.Log($"[MP] {dto.NpcName} will not do '{act.Name}' for a guest: {validation.Message}", LogLevel.Trace);
                            _multiplayerSync?.SendPrivateNotice(dto.OwnerPlayerId, Utilities.I18n.Get("hud.refused", new { name = Actions.ActionWords.Who(dto.NpcName) }));
                            return;
                        }

                        var job = act.BuildJob(req, _context);
                        if (job != null)
                        {
                            job.OwnerPlayerId = dto.OwnerPlayerId;
                            job.FarmerName = farmhand?.Name ?? string.Empty;

                            if ((job.Kind is JobKind.VisitFarm or JobKind.HangOut) && !string.IsNullOrWhiteSpace(dto.LocationName))
                            {
                                job.Data["locationName"] = dto.LocationName;
                            }

                            if (job.Kind is JobKind.Follow or JobKind.VisitFarm or JobKind.HangOut)
                            {
                                NpcActionExecutor.Instance.SetCompanion(
                                    job.NpcName,
                                    dto.OwnerPlayerId,
                                    isVisitingFarm: job.Kind is JobKind.VisitFarm,
                                    isFollowing: job.Kind is JobKind.Follow,
                                    farmerName: job.FarmerName);
                            }

                            NpcActionExecutor.Instance.Enqueue(job);
                            string extra = job.Data.TryGetValue("locationName", out var loc) ? (loc?.ToString() ?? "") : "";
                            BroadcastJob(job.NpcName, job.Kind, dto.OwnerPlayerId, job.FarmerName, extra);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Monitor.Log($"Failed to process farmhand action {dto.ActionName}: {ex.Message}", LogLevel.Warn);
                }
            }
        );
        Parts.Do("NpcActionExecutor", () =>
        {
            NpcActionExecutor.Instance.Configure(Monitor, _memory, _config);
            NpcActionExecutor.Instance.SetMultiplayerSync(_multiplayerSync);
            NpcActionExecutor.Instance.SetMailService(_mailService);
            ReactionInterceptor.MultiplayerSync = _multiplayerSync;
        });

        // Register all actions
        Parts.Do("RegisterActions", RegisterActions);

        // Wire SMAPI events
        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded   += OnSaveLoaded;
        helper.Events.GameLoop.DayEnding    += OnDayEnding;
        helper.Events.GameLoop.DayStarted   += OnDayStarted;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
        helper.Events.GameLoop.Saving       += OnSaving;
        helper.Events.GameLoop.Saved        += OnSaved;
        helper.Events.GameLoop.TimeChanged  += OnTimeChanged;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.Player.Warped         += OnPlayerWarped;
        // v9.4.0 (M2): items picked up from a child's decor lose their mod ownership tags when entering a player inventory
        helper.Events.Player.InventoryChanged += (s, e) => ValleyBuddies.Systems.GrownChildren.GrownChildHomeDecorService.OnPlayerInventoryChanged(e);
        helper.Events.Input.ButtonPressed   += OnButtonPressed;
        helper.Events.Input.ButtonsChanged  += OnButtonsChanged;
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.AssetsInvalidated += (s, e) => ShopDutyDetector.OnAssetsInvalidated(e, Helper);
        helper.Events.Multiplayer.ModMessageReceived += OnModMessageReceived;
        helper.Events.Multiplayer.PeerConnected += _multiplayerSync.OnPeerConnected;
        helper.Events.Multiplayer.PeerDisconnected += _multiplayerSync.OnPeerDisconnected;
        helper.Events.Display.RenderedStep += OnRenderedStep;
        helper.Events.Display.RenderedHud  += OnRenderedHud;
        helper.Events.Display.RenderedActiveMenu += OnRenderedActiveMenu;
        helper.Events.Display.MenuChanged  += OnMenuChanged;
        helper.Events.World.ObjectListChanged += (s, e) =>
        {
            if (e.Location == null) return;
            Farm? farmLoc = Context.IsMainPlayer ? e.Location as Farm : null;
            // v9.1.1 (Q10): removed objects (incl. branch signboard tracking) are ALWAYS processed,
            // even when a bulk add exceeds the per-event walkability budget.
            if (e.Removed != null && Context.IsMainPlayer && e.Location.IsOutdoors)
            {
                ValleyBuddies.Systems.GrownChildren.GrownChildBranchSignService.Instance.OnLocationObjectsRemoved(e.Location, e.Removed);
                ValleyBuddies.Systems.GrownChildren.GrownChildEstateBuilderService.OnLocationObjectsRemoved(e.Location, e.Removed);
            }
            // v9.3.10 (A1b): a child machine / pot carried out of an interior stops counting as the child's
            if (e.Removed != null && !e.Location.IsOutdoors)
                ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.OnIndoorChildObjectsRemoved(e.Location, e.Removed);
            int changed = 0;
            bool fullInvalidate = false;
            foreach (var kv in e.Added)
            {
                if (farmLoc != null && kv.Value != null && changed < 8)
                {
                    ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnFarmObjectAdded(farmLoc, kv.Key, kv.Value);
                }
                if (++changed > 64) { fullInvalidate = true; break; }
                NpcActionExecutor.InvalidateWalkabilityTile(e.Location, kv.Key.ToPoint());
            }
            if (!fullInvalidate && e.Removed != null)
            {
                foreach (var kv in e.Removed)
                {
                    if (++changed > 64) { fullInvalidate = true; break; }
                    NpcActionExecutor.InvalidateWalkabilityTile(e.Location, kv.Key.ToPoint());
                }
            }
            if (fullInvalidate)
                NpcActionExecutor.InvalidateWalkabilityCache(e.Location.NameOrUniqueName);
        };
        helper.Events.World.TerrainFeatureListChanged += (s, e) =>
        {
            if (e.Location == null) return;
            Farm? farmLoc = Context.IsMainPlayer ? e.Location as Farm : null;
            int changed = 0;
            foreach (var kv in e.Added)
            {
                NpcActionExecutor.InvalidateWalkabilityTile(e.Location, kv.Key.ToPoint());
                if (farmLoc != null && kv.Value != null && changed < 8)
                {
                    ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnFarmTerrainFeatureAdded(farmLoc, kv.Key, kv.Value);
                }
                if (++changed > 64) { NpcActionExecutor.InvalidateWalkabilityCache(e.Location.NameOrUniqueName); return; }
            }
            foreach (var kv in e.Removed)
            {
                NpcActionExecutor.InvalidateWalkabilityTile(e.Location, kv.Key.ToPoint());
                if (++changed > 64) { NpcActionExecutor.InvalidateWalkabilityCache(e.Location.NameOrUniqueName); return; }
            }
        };
        helper.Events.World.BuildingListChanged += (s, e) =>
        {
            NpcActionExecutor.InvalidateWalkabilityCache(e.Location.NameOrUniqueName);
            ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnBuildingListChanged(e);
        };
        helper.Events.World.FurnitureListChanged += (s, e) =>
        {
            NpcActionExecutor.InvalidateWalkabilityCache(e.Location.NameOrUniqueName);
            ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.OnFurnitureListChanged(e);
        };

        Parts.Do("ValleyPacingDirector", () => ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.Initialize(helper));
        Parts.Do("NpcOutingInvitationService", () => ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.Initialize(helper));
        Parts.Do("PlayerBirthdayService", () => ValleyBuddies.Systems.PlayerBirthdayService.Instance.Initialize(helper, Monitor));
        Parts.Do("MissingMuseumGiftService", () => ValleyBuddies.Systems.MissingMuseumGiftService.Instance.Initialize(helper, Monitor));
        Parts.Do("SpouseEmotionalMomentsService", () => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.Initialize(helper, Monitor));
        Parts.Do("SpousePlayfulLifeService", () => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.Initialize(helper, Monitor));
        Parts.Do("SpouseCinematicService", () => ValleyBuddies.Systems.SpouseCinematicService.Instance.Initialize(helper, Monitor));
        Parts.Do("SpouseJealousyService", () => ValleyBuddies.Systems.SpouseJealousyService.Instance.Initialize(helper, Monitor));
        Parts.Do("ValleyGossipService", () => ValleyBuddies.Systems.ValleyGossipService.Instance.Initialize(helper, Monitor));
        Parts.Do("SharedHouseholdService", () => ValleyBuddies.Systems.SharedHouseholdService.Instance.Initialize(helper, Monitor));
        Parts.Do("SocialCircleIntelligenceService", () => ValleyBuddies.Systems.SocialCircleIntelligenceService.Instance.Initialize(helper, Monitor));
        Parts.Do("SpontaneousLetterService", () => ValleyBuddies.Systems.SpontaneousLetterService.Instance.Initialize(helper, Monitor));
        Parts.Do("GrownChildrenModuleHost", () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.Initialize(helper, Monitor));
        Parts.Do("RegisterConsoleCommands", () => RegisterConsoleCommands(helper));
    }

    // ─────────────────────────── Setup ────────────────────────────

    private void RegisterActions()
    {
        // 1. Movement & company (8)
        _registry.Register(new FollowPlayerAction());
        _registry.Register(new StopFollowingAction());
        _registry.Register(new ComeHereAction());
        _registry.Register(new GoToLocationAction());
        _registry.Register(new VisitFarmAction());
        _registry.Register(new SitOrRestAction());
        _registry.Register(new GuardOrWaitAction());
        _registry.Register(new EscortHomeAction());

        // 2. Farm help & resource gathering (10 existing + 6 new = 16)
        _registry.Register(new WaterCropsAction());
        _registry.Register(new HarvestCropsAction());
        _registry.Register(new HarvestForageAction());
        _registry.Register(new ClearDebrisAction());
        _registry.Register(new PetAnimalsAction());
        _registry.Register(new MineNearbyRockAction());
        _registry.Register(new ChopWoodAction());
        _registry.Register(new ChopTreesAction());
        _registry.Register(new TakeFromChestAction());
        _registry.Register(new FetchFromChestAction());
        _registry.Register(new FeedAnimalsAction());
        _registry.Register(new CollectAnimalProductsAction());
        _registry.Register(new WaterPetBowlAction());
        _registry.Register(new CollectMachinesAction());
        _registry.Register(new PlantSeedsAction());
        _registry.Register(new RepairFencesAction());

        // 3. Social & emotional (10 existing + 4 new = 14)
        _registry.Register(new GiveItemToPlayerAction());
        _registry.Register(new ShowEmoteAction());
        _registry.Register(new FacePlayerAction());
        _registry.Register(new DoAnimationAction());
        _registry.Register(new HugOrCelebrateAction());
        _registry.Register(new TakeBreakAction());
        _registry.Register(new TakePhotoAction());
        _registry.Register(new PicnicAction());
        _registry.Register(new AdmireFarmAction());
        _registry.Register(new PlayMusicAction());
        _registry.Register(new DanceTogetherAction());
        _registry.Register(new StargazeAction());
        _registry.Register(new SendLetterAction());
        _registry.Register(new MeetAtTimeAction());

        // 4. Adventure & Homestead (4 new)
        _registry.Register(new CombatAssistAction());
        _registry.Register(new FishTogetherAction());
        _registry.Register(new ScoutMinesAction());
        _registry.Register(new CookMealAction());
        _registry.Register(new SetupCampAction());
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        Parts.Do("RegisterGmcm", RegisterGmcm);
        Parts.Do("RegisterGameStateQueries", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.RegisterGameStateQueries());
        Parts.Do("UmbraPreDawnGate", () => Utilities.UmbraPreDawnGate.Initialize(Helper.ModRegistry));

        if (!_config.EnableMod)
        {
            Monitor.Log("ValleyBuddies disabled by config.", LogLevel.Info);
            return;
        }

        _coreHarmony = new Harmony(ModManifest.UniqueID);
        _aliveNpcsHarmony = new Harmony(ModManifest.UniqueID + ".AliveNpcsBridge");
        IsAliveNpcsInstalled = Helper.ModRegistry.IsLoaded("Lucas.AliveNpcs");

        // Check coexistence warnings with other companion mods
        Parts.Do("ShopDutyDetector", () => ShopDutyDetector.CheckCoexistenceWarnings(Helper, Monitor));

        // 1. ALWAYS ACTIVE Harmony Patches (Offline & Integrated)
        Parts.Do("PreventObjectDestructionPatches", () => PreventObjectDestructionPatches.Apply(_coreHarmony, Monitor));
        Parts.Do("TextAboveHeadPatches", () => TextAboveHeadPatches.Apply(_coreHarmony, Monitor));
        Parts.Do("TallerChildren", () => Systems.Childhood.TallerChildren.Apply(_coreHarmony, Monitor));
        Parts.Do("PathfindingSafetyPatches", () => PathfindingSafetyPatches.Apply(_coreHarmony, Monitor));
        Parts.Do("BedtimePatches", () => BedtimePatches.Apply(_coreHarmony, Monitor));
        Parts.Do("WarpTracePatches", () => WarpTracePatches.Apply(_coreHarmony, Monitor));

        Parts.Do("DialogueBypassPatches", () => DialogueBypassPatches.Apply(_coreHarmony, Monitor));

        // 2. Conversation Bridge (con soporte a runtime toggle via GMCM)
        Parts.Do("ConversationBridge", ApplyConversationBridgeMode);

        // 3. Cargar paquetes modulares de voces cinemáticas, escenarios climáticos, charlas del pueblo y frases personales (assets/)
        Parts.Do("CharacterVoicePackService", () => ValleyBuddies.Systems.LivingEvents.CharacterVoicePackService.Instance.Initialize(Helper, Monitor));
        Parts.Do("CinematicDirectorService", () => ValleyBuddies.Systems.LivingEvents.CinematicDirectorService.Instance.Initialize(Helper, Monitor));
        Parts.Do("AmbientTownBanterService", () => ValleyBuddies.Systems.AmbientTownBanterService.Instance.Initialize(Helper, Monitor));
        Parts.Do("CharacterAmbientChatterService", () => ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.Initialize(Helper, Monitor));
        Parts.Do("SaloonAtmosphereService", () => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.Initialize(Helper, Monitor));
        Parts.Do("PassByGreetingService", () => ValleyBuddies.Systems.PassByGreetingService.Instance.Initialize(Helper, Monitor));
        Parts.Do("LivingTownVignetteService", () => ValleyBuddies.Systems.LivingTownVignetteService.Instance.Initialize(Helper, Monitor));
        Parts.Do("AmbientCutsceneDirectorService", () => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.Initialize(Helper, Monitor));
        Parts.Do("ValleyWorldReactionsService", () => ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.Initialize(Helper, Monitor));

        _active = true;
        Monitor.Log($"ValleyBuddies active ✔ (Mode: {ConversationBridge.Mode})", LogLevel.Info);
    }

    // ─────────────────── Dual Harmony Bridge Switch ───────────────────

    /// <summary>
    /// Recrea el puente de conversación en función de ForceOfflineMode y AliveNpcs.
    /// Se llama al lanzar el juego Y cada vez que el usuario guarda config en GMCM.
    /// </summary>
    private static bool IsAiChatRecruitingAction(string? actionName) =>
        !string.IsNullOrWhiteSpace(actionName) && actionName.ToLowerInvariant() is
            "follow_player" or "visit_player_farm" or "hang_out" or "escort_home" or
            "come_here" or "go_to_location" or "sleepover" or "setup_camp" or
            "camp_sleep_together" or "picnic";

    /// <summary>
    /// N-04: replica con la config del host las reglas de reclutamiento por chat IA
    /// (AllowAiChatRecruitment, ExcludedNpcNames, AllowRecruitingChildren, BlockDuringEvents).
    /// </summary>
    private bool IsHostRecruitmentBlocked(Multiplayer.ExecuteNpcActionDto dto, string requesterName)
    {
        if (!IsAiChatRecruitingAction(dto.ActionName)) return false;

        string? reason = null;
        if (_config.BlockDuringEvents && Game1.eventUp)
            reason = "BlockDuringEvents";
        else if (!_config.AllowAiChatRecruitment && !NpcActionExecutor.Instance.IsManagedCompanion(dto.NpcName))
            reason = "AllowAiChatRecruitment=false";
        else if (!string.IsNullOrWhiteSpace(_config.ExcludedNpcNames) &&
                 _config.ExcludedNpcNames.Split(',', StringSplitOptions.RemoveEmptyEntries)
                     .Any(n => string.Equals(n.Trim(), dto.NpcName, StringComparison.OrdinalIgnoreCase)))
            reason = "ExcludedNpcNames";
        else if (!_config.AllowRecruitingChildren)
        {
            NPC? target = Game1.getCharacterFromName(dto.NpcName);
            if (target != null && (target.Age == NPC.child || Systems.CavePersonalityRegistry.ResolveProfile(target).IsChildProtected))
                reason = "AllowRecruitingChildren=false";
        }

        if (reason == null) return false;
        Monitor.Log($"[Actions] Host blocked farmhand action '{dto.ActionName}' for {dto.NpcName} from {requesterName}: {reason}.", LogLevel.Debug);
        return true;
    }

    private void ApplyConversationBridgeMode()
    {
        bool useOffline = _config.ForceOfflineMode || !IsAliveNpcsInstalled;

        // Cierre limpio del puente anterior
        try { ConversationBridge?.Shutdown(); } catch (Exception ex) { Monitor.Log($"[Bridge] Shutdown of previous conversation bridge failed: {ex.Message}", LogLevel.Trace); }

        // Desparchar sólo los parches del bridge de AliveNpcs (no los Core)
        try { _aliveNpcsHarmony?.UnpatchAll(_aliveNpcsHarmony.Id); } catch (Exception ex) { Monitor.Log($"[Bridge] Unpatching AliveNpcs bridge patches failed: {ex.Message}", LogLevel.Trace); }
        _aliveNpcsHarmony = new Harmony($"{ModManifest.UniqueID}.AliveNpcsBridge");

        if (useOffline)
        {
            var offline = new OfflineConversationBridge();
            offline.Initialize(Helper, Monitor, _aliveNpcsHarmony);
            ConversationBridge = offline;
            Monitor.Log(
                _config.ForceOfflineMode
                    ? "Valley Buddies: Modo Offline Standalone activo (forzado por config)."
                    : "Valley Buddies: Modo Offline Standalone activo (AliveNpcs no instalado).",
                LogLevel.Info);
        }
        else
        {
            try
            {
                ConversationBridge = ConversationBridgeFactory.CreateIsolated(
                    Helper, Monitor, _aliveNpcsHarmony,
                    _registry, _context, _memory, BuildPromptBlock, _multiplayerSync);

                // N-01: el puente senala fallos con return/bool (no con excepcion). Validar que
                // realmente quedo operativo; si no, lanzar para reutilizar la degradacion a Offline.
                if (!ConversationBridge.IsAliveNpcsActive)
                    throw new InvalidOperationException("AliveNpcs bridge no operativo");

                var parseMethod = AccessTools.Method(
                    AccessTools.TypeByName("AliveNpcs.Services.GeminiService"),
                    "ParseReactionResponse", new[] { typeof(string) });
                var patchInfo = parseMethod != null ? Harmony.GetPatchInfo(parseMethod) : null;
                bool patched = patchInfo?.Postfixes.Any(p => p.owner == _aliveNpcsHarmony.Id) == true;
                if (!patched)
                    throw new InvalidOperationException("ParseReactionResponse no quedo parcheado por el puente");

                Monitor.Log("Valley Buddies: working together with AliveNpcs.", LogLevel.Info);
            }
            catch (Exception ex)
            {
                Monitor.Log($"The AliveNpcs bridge failed ({ex.GetType().Name}: {ex.Message}). Working without it.", LogLevel.Warn);
                try { ConversationBridge?.Shutdown(); } catch (Exception shutdownEx) { Monitor.Log($"Shutdown del puente fallido: {shutdownEx.Message}", LogLevel.Trace); }
                try { _aliveNpcsHarmony.UnpatchAll(_aliveNpcsHarmony.Id); } catch (Exception unpatchEx) { Monitor.Log($"Unpatch del puente fallido: {unpatchEx.Message}", LogLevel.Trace); }
                var fallback = new OfflineConversationBridge();
                fallback.Initialize(Helper, Monitor, _aliveNpcsHarmony);
                ConversationBridge = fallback;
            }
        }
    }

    // ──────────────────────── Prompt block ────────────────────────

    private string BuildPromptBlock(string npcName)
    {
        if (!_active || !_config.EnableMod) return string.Empty;

        int hearts = 0;
        try { hearts = Game1.player.getFriendshipHeartLevelForNPC(npcName); }
        catch { /* NPC not found */ }

        var sb = new StringBuilder();
        sb.AppendLine("[NPC PHYSICAL ACTIONS]");
        sb.AppendLine($"Current friendship with {npcName}: {hearts}/10 hearts.");
        sb.AppendLine();
        string justSaid = Systems.Memories.MemoryTalk.JustSaidBy(npcName);
        if (justSaid.Length > 0)
            sb.AppendLine(justSaid);
        sb.AppendLine("You can perform REAL physical actions in the game world by adding an");
        sb.AppendLine("\"npc_action\" field (null or array) to the JSON you already return.");
        sb.AppendLine("Use null when you decide not to do anything physical.");
        sb.AppendLine();

        // Heart-tier rules & strict family context guard for player's grown children
        bool isPlayerChild = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpcName(npcName);
        if (isPlayerChild)
        {
            sb.AppendLine("[FAMILY CONTEXT]");
            sb.AppendLine("This character is the farmer's grown child living in the valley. Speak with natural warmth, family affection, and respect.");
            sb.AppendLine("NEVER flirt, NEVER act romantically, NEVER treat yourself as an overnight guest or romantic partner.");
            sb.AppendLine();
        }
        AppendHeartRules(sb, hearts, npcName, isPlayerChild);
        sb.AppendLine();

        // Available actions for this NPC at current heart level
        var enabled = _registry.EnabledActions(_context, npcName, hearts).ToList();

        // Filter out recruitment/movement actions when NPC is excluded, child-protected, or AI chat recruitment is disabled
        bool isExcludedNpc = !string.IsNullOrWhiteSpace(_config.ExcludedNpcNames) &&
            _config.ExcludedNpcNames.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Any(n => string.Equals(n.Trim(), npcName, StringComparison.OrdinalIgnoreCase));
        NPC? targetNpc = Game1.getCharacterFromName(npcName);
        bool isBlockedChild = targetNpc != null && !_config.AllowRecruitingChildren &&
            (targetNpc.Age == NPC.child || ValleyBuddies.Systems.CavePersonalityRegistry.ResolveProfile(targetNpc).IsChildProtected);
        bool isBlockedAiRecruit = !_config.AllowAiChatRecruitment && !NpcActionExecutor.Instance.IsManagedCompanion(npcName);

        if (isExcludedNpc || isBlockedChild || isBlockedAiRecruit)
        {
            enabled.RemoveAll(a => a.Name is "follow_player" or "visit_player_farm" or "come_here" or "go_to_location" or "escort_home" or "setup_camp");
        }

        if (enabled.Count == 0)
        {
            sb.AppendLine("At this friendship level no physical actions are available yet.");
        }
        else
        {
            sb.AppendLine("Available physical actions (use the exact \"action\" name in the JSON):");
            foreach (var a in enabled)
                sb.AppendLine($"  - {a.Name} | Schema: {a.PromptSchema} | When: {a.PromptDescription}");
        }

        // How long the answers are is for AliveNPCs to say: its player has two options for that. Until v12.1.3 a rule of ours asked
        // for "1 to 2 short sentences" here, so the greeting was as long as the player wanted and every answer after it was short.
        sb.AppendLine();
        sb.AppendLine($"LANGUAGE RULE: Always write all spoken dialogue strictly in {Bridge.AliveNpcsLanguage.Name}. Never switch to another language unless the player explicitly asks you to.");
        sb.AppendLine();
        sb.AppendLine("CRITICAL ACTION SELECTION RULES:");
        sb.AppendLine("0. STRICT CONSENT RULE: NEVER emit 'follow_player', 'visit_player_farm', 'come_here', 'escort_home', or 'go_to_location' spontaneously during casual greetings or normal chat. ONLY emit movement or following actions if the player EXPLICITLY asks or invites you to follow them, go with them, or visit their farm in their message. For normal conversation, emit \"npc_action\": null.");
        sb.AppendLine("1. If the player asks you to follow, accompany them, or go somewhere together (e.g. 'follow me', 'come with me', 'let's go') and you accept, you MUST emit [{\"action\":\"follow_player\"}]. DO NOT emit 'face_player' when you agree to walk with them!");
        sb.AppendLine("2. 'face_player' is ONLY for standing still and turning your head/body towards the player.");
        sb.AppendLine("3. If the player asks for farm work (watering, weeding, petting) or mining, and you agree, emit the appropriate action (e.g. 'water_crops', 'harvest_crops', 'clear_debris', 'pet_animals', 'mine_nearby_rock'). The game will walk/travel you to the farm or location to do it.");
        sb.AppendLine("4. If you need materials (e.g. wood, stone, resources) for your hobbies or projects, or the farmer told you 'grab some wood', 'take what you need from the chest', etc., you can emit [{\"action\":\"chop_wood\"}] (branches), [{\"action\":\"chop_trees\", \"tree_type\":\"all\"}] (to chop trees on the farm), or [{\"action\":\"take_from_chest\", \"item\":\"wood\"}].");
        sb.AppendLine("5. If the player asks you to bring them items from the chest (e.g. 'bring me wood from the chest', 'bring me stone', 'bring me what you stored'), emit [{\"action\":\"fetch_from_chest\", \"category\":\"wood\"|\"stone\"|\"crops\"|\"anything\"}]. You will walk to the chest, pick it up, and deliver it to their hands!");
        sb.AppendLine("6. If you or the player want to relax together or take a break, emit [{\"action\":\"take_break\"}]. If taking a picture together, emit [{\"action\":\"take_photo\"}].");
        sb.AppendLine("7. If the player says goodbye, tells you to stop following, to go back to what you were doing, or that's all for now (e.g. 'goodbye', 'you can go back to your routine', 'see you later', 'stop following me'), emit [{\"action\":\"stop_following\"}]. You will wave and resume your normal daily schedule.");
        sb.AppendLine("8. MESSENGER / INVITATIONS: If the player invites you (in person OR via farm computer Messenger text — e.g. 'come over', 'can you come', 'visit my farm', 'come to my house', 'I'll wait for you', 'visit') and you say you are coming or on your way, you MUST emit [{\"action\":\"visit_player_farm\"}] (or [{\"action\":\"go_to_location\", \"location\":\"<name>\"}]). NEVER say you are coming over while emitting \"npc_action\": null!");
        sb.AppendLine("9. If you refuse or decline, explain your reason naturally in your dialogue and emit \"npc_action\": null.");
        sb.AppendLine();
        sb.AppendLine("SCHEMA: \"npc_action\": [{\"action\":\"<name>\", ... extra fields per action ...}]");
        sb.AppendLine("If you are doing nothing physical, write: \"npc_action\": null");
        sb.AppendLine();
        sb.AppendLine("FREE WILL RULE: You are a living person with your own desires. Use your personality, mood,");
        sb.AppendLine("and friendship level to decide whether you WANT to do the action. If you accept, the game will physically move you!");

        if (NpcActionExecutor.Instance.TryGetCompanionInfo(npcName, out var compInfo) && compInfo.FarmerId != 0)
        {
            sb.AppendLine();
            sb.AppendLine("[CURRENT SOCIAL CONTEXT]");
            string owner = !string.IsNullOrWhiteSpace(compInfo.FarmerName) ? compInfo.FarmerName : "the host farmer";
            if (compInfo.IsFollowing)
                sb.AppendLine($"You are currently accompanying and following {owner} today.");
            else if (compInfo.IsVisitingFarm)
                sb.AppendLine($"You were invited by {owner} to visit their farm today, and you are happily spending time at the farm helping out or enjoying the surroundings.");
            else
                sb.AppendLine($"You are spending time with {owner} today.");
            sb.AppendLine($"If another player talks to you, kindly let them know that {owner} invited you to the farm or asked you to accompany them, and mention how nice everything is!");
        }

        var recentEvents = _memory.GetRecentEvents(npcName, 6);
        if (recentEvents.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[RECENT SHARED EXPERIENCES & MEMORIES WITH THE FARMER]");
            sb.AppendLine("You remember sharing these recent real activities and moments with the farmer:");
            foreach (var ev in recentEvents)
                sb.AppendLine($"  - {ev}");
            sb.AppendLine("You can naturally mention, reminisce, or comment about these shared moments in your dialogue if appropriate!");
        }

        string scenes = Systems.Memories.MemoryTalk.ScenesOf(npcName);
        if (scenes.Length > 0)
        {
            sb.AppendLine();
            sb.Append(scenes);
        }

        return sb.ToString();
    }

    private static void AppendHeartRules(StringBuilder sb, int hearts, string npcName, bool isPlayerChild = false)
    {
        sb.AppendLine("FRIENDSHIP & FREE WILL RULES (follow them or explain in dialogue why you don't):");
        if (isPlayerChild)
        {
            sb.AppendLine($"  {npcName} is the farmer's grown child ({hearts}/10 hearts).");
            sb.AppendLine("  You happily help your parent on the farm, join adventures, or hang out as family (never charge money or act like an overnight guest).");
            sb.AppendLine("  Keep all dialogue strictly warm, familial, and non-romantic.");
            return;
        }
        if (hearts <= 3)
        {
            sb.AppendLine($"  {npcName} and the farmer are only acquaintances ({hearts}/10 hearts).");
            sb.AppendLine("  If the player asks you to help out with farm work (clearing weeds, watering crops, chopping wood, mining, etc.), you are willing to help if offered or paid a modest fee (100g), or you can ask: 'Sure, I can help out if you pay me 100g for my time'.");
            sb.AppendLine("  Decline heavy free favors unless they offer compensation or a compelling reason.");
        }
        else if (hearts <= 6)
        {
            sb.AppendLine($"  {npcName} and the farmer are good friends ({hearts}/10 hearts).");
            sb.AppendLine("  You happily help out for free because you are friends: 'Of course! I'm happy to help—that's what friends are for'.");
            sb.AppendLine("  You are happy to follow the player, visit the farm, help out, or hang out.");
        }
        else if (hearts <= 8)
        {
            sb.AppendLine($"  {npcName} and the farmer are good friends ({hearts}/10 hearts).");
            sb.AppendLine("  You are happy to follow the player, visit the farm, help out, or hang out.");
            sb.AppendLine("  You still keep your own personality — refuse if it violates who you are (e.g. Haley hating dirt).");
        }
        else
        {
            sb.AppendLine($"  {npcName} deeply trusts and cares for the farmer ({hearts}/10 hearts).");
            sb.AppendLine("  You accept almost any proposal with warmth and enthusiasm.");
            sb.AppendLine("  You readily follow the player anywhere, help on the farm, and show deep affection.");
        }
        sb.AppendLine("  LATE NIGHT & CAMPING (After 9:00 PM on Farm): If you are on the farm late at night, you notice how dark it is and can suggest lighting a campfire to watch the stars, staying over at the farm, or heading home to rest. If you stay over, you wake up early, make coffee or breakfast for the farmer, and leave in the morning for your daily routine.");
    }

    // ──────────────────────── SMAPI events ────────────────────────

    private bool _bridgeNeedsReinit;

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        // v9.3.5 Split-Screen: secondary screens share singletons with the local Host; never wipe Host save/memory/mail state!
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
        {
            Parts.Do("GrownChildFamilyStatusService", static () => ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.InvalidateHudLayoutCache());
            return;
        }

        if (_bridgeNeedsReinit && _active && _config.EnableMod)
        {
            _bridgeNeedsReinit = false;
            Parts.Do("ConversationBridge", ApplyConversationBridgeMode);
        }
        Parts.Do("ConversationBridge", static () => ConversationBridge.ResetDaily());
        Parts.Do("ActionMemory", () => _memory.Load());
        Parts.Do("DynamicMailService", () => _mailService.LoadFromSave());
        Parts.Do("DialogueBypassPatches", static () => DialogueBypassPatches.ResetDaily());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.OnSaveLoaded());
        Parts.Do("ValleyPacingDirector", static () => ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.OnSaveLoaded());
        Parts.Do("NpcOutingInvitationService", static () => ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.OnSaveLoaded());
        Parts.Do("CinematicDirectorService", static () => ValleyBuddies.Systems.LivingEvents.CinematicDirectorService.Instance.ResetAll());
        Parts.Do("AmbientTownBanterService", static () => ValleyBuddies.Systems.AmbientTownBanterService.Instance.ResetDaily());
        Parts.Do("CharacterAmbientChatterService", static () => ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.ResetDaily());
        Parts.Do("SaloonAtmosphereService", static () => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.OnSaveLoaded());
        Parts.Do("PassByGreetingService", static () => ValleyBuddies.Systems.PassByGreetingService.Instance.ResetDaily());
        Parts.Do("LivingTownVignetteService", static () => ValleyBuddies.Systems.LivingTownVignetteService.Instance.ResetDaily());
        Parts.Do("AmbientCutsceneDirectorService", static () => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.OnSaveLoaded());
        Parts.Do("SeasonalActivitiesService", static () => ValleyBuddies.Systems.LivingEvents.SeasonalActivitiesService.Instance.ResetDaily());
        Parts.Do("ValleyWorldReactionsService", static () => ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.OnSaveLoaded());
        Parts.Do("LivingTownPerformancesService", static () => ValleyBuddies.Systems.LivingTownPerformancesService.Instance.ResetDaily());
        Parts.Do("PlayerBirthdayService", static () => ValleyBuddies.Systems.PlayerBirthdayService.Instance.ResetDaily());
        Parts.Do("MissingMuseumGiftService", () => ValleyBuddies.Systems.MissingMuseumGiftService.Instance.LoadFromSave(Helper));
        Parts.Do("SpouseEmotionalMomentsService", static () => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.OnSaveLoaded());
        Parts.Do("SpousePlayfulLifeService", static () => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.OnSaveLoaded());
        Parts.Do("SpouseCinematicService", static () => ValleyBuddies.Systems.SpouseCinematicService.Instance.OnSaveLoaded());
        Parts.Do("SpouseJealousyService", static () => ValleyBuddies.Systems.SpouseJealousyService.Instance.OnSaveLoaded());
        Parts.Do("ValleyGossipService", static () => ValleyBuddies.Systems.ValleyGossipService.Instance.OnSaveLoaded());
        Parts.Do("SharedHouseholdService", static () => ValleyBuddies.Systems.SharedHouseholdService.Instance.ResetAll());
        Parts.Do("SocialCircleIntelligenceService", static () => ValleyBuddies.Systems.SocialCircleIntelligenceService.Instance.ResetAll());
        Parts.Do("SpouseDomesticDialogueBank", static () => ValleyBuddies.Systems.SpouseDomesticDialogueBank.Instance.ResetAll());
        Parts.Do("SpontaneousLetterService", static () => ValleyBuddies.Systems.SpontaneousLetterService.Instance.OnSaveLoaded());
        Parts.Do("NpcScheduleResumeService", static () => ValleyBuddies.Systems.NpcScheduleResumeService.Instance.ResetAll());
        Parts.Do("BubbleBreathingDirector", static () => ValleyBuddies.Systems.LivingEvents.BubbleBreathingDirector.Instance.ResetAll());
        Parts.Do("LivingVisualFxService", static () => ValleyBuddies.Systems.LivingEvents.LivingVisualFxService.Reset());
        Parts.Do("GrownChildrenModuleHost", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnSaveLoaded(Game1.player));
        Parts.Do("EasterEggEngine", static () => ValleyBuddies.Systems.EasterEggEngine.OnSaveLoadedFourthWall());
        if (Game1.IsMasterGame && Game1.IsMultiplayer)
        {
            Helper.Multiplayer.SendMessage("ResetAllDayState", "AliveNpcsResetState", modIDs: new[] { ModManifest.UniqueID });
        }
    }

    private void OnDayEnding(object? sender, DayEndingEventArgs e)
    {
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ClearAllRides());
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
        {
            Parts.Do("CompanionBackpackService", static () => ValleyBuddies.Systems.CompanionBackpackService.Instance.RescueAllBackpacks());
            return;
        }
        Parts.Do("PicnicSceneService", static () => ValleyBuddies.Systems.PicnicSceneService.Instance.Reset());
        Parts.Do("AmbientTownBanterService", static () => ValleyBuddies.Systems.AmbientTownBanterService.Instance.ResetDaily());
        Parts.Do("CharacterAmbientChatterService", static () => ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.ResetDaily());
        Parts.Do("SaloonAtmosphereService", static () => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.OnDayEnding());
        Parts.Do("PassByGreetingService", static () => ValleyBuddies.Systems.PassByGreetingService.Instance.ResetDaily());
        Parts.Do("LivingTownVignetteService", static () => ValleyBuddies.Systems.LivingTownVignetteService.Instance.ResetDaily());
        Parts.Do("AmbientCutsceneDirectorService", static () => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.ResetDaily());
        Parts.Do("SeasonalActivitiesService", static () => ValleyBuddies.Systems.LivingEvents.SeasonalActivitiesService.Instance.ResetDaily());
        Parts.Do("ValleyWorldReactionsService", static () => ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.ResetDaily());
        Parts.Do("LivingTownPerformancesService", static () => ValleyBuddies.Systems.LivingTownPerformancesService.Instance.ResetDaily());
        Parts.Do("PlayerBirthdayService", static () => ValleyBuddies.Systems.PlayerBirthdayService.Instance.ResetDaily());
        Parts.Do("MissingMuseumGiftService", static () => ValleyBuddies.Systems.MissingMuseumGiftService.Instance.ResetDaily());
        Parts.Do("SpouseEmotionalMomentsService", static () => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.OnDayEnding());
        Parts.Do("SpousePlayfulLifeService", static () => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.OnDayEnding());
        Parts.Do("SpouseJealousyService", static () => ValleyBuddies.Systems.SpouseJealousyService.Instance.OnDayEnding());
        Parts.Do("GrownChildrenModuleHost", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnDayEnding());
        Parts.Do("CompanionGiftReactionService", static () => ValleyBuddies.Systems.CompanionGiftReactionService.Instance.ResetDaily());
        Parts.Do("NpcScheduleResumeService", static () => ValleyBuddies.Systems.NpcScheduleResumeService.Instance.ResetDaily());
        Parts.Do("BubbleBreathingDirector", static () => ValleyBuddies.Systems.LivingEvents.BubbleBreathingDirector.Instance.ResetDaily());
        Parts.Do("LivingVisualFxService", static () => ValleyBuddies.Systems.LivingEvents.LivingVisualFxService.Reset());
        Parts.Do("CompanionBackpackService", static () => ValleyBuddies.Systems.CompanionBackpackService.Instance.RescueAllBackpacks());
        Parts.Do("CompanionGearResolver", static () => ValleyBuddies.Systems.CompanionGearResolver.Reset());
        Parts.Do("NpcOutingInvitationService", static () => ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.ClearAll(includeLastDestinationHistory: false));
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.CaptureLateNightGuestsBeforeDayEnd());
        Parts.Do("DynamicMailService", () => _mailService.ScheduleMorningSleepoverLetters(NpcActionExecutor.Instance.GetActiveSleepoverGuests(), _multiplayerSync));
        // N-05: solo el host muta NPCs (campos de red). Las farmhands conservan unicamente la limpieza local de estado sombra.
        if (Context.IsMainPlayer)
        {
            Parts.Do("NpcActionExecutor", static () =>
            {
                foreach (var job in NpcActionExecutor.Instance.GetAllActiveJobsSnapshot())
                {
                    var npc = Game1.getCharacterFromName(job.NpcName);
                    if (npc != null)
                    {
                        npc.farmerPassesThrough = false;
                        NpcActionExecutor.RestoreNpcToVanillaState(npc, job.OwnerPlayerId, resumeSchedule: false);
                    }
                }
            });
        }
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ClearSleepoverGuests());

        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.EvacuateAllBedsBeforeSave());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.CleanupCampBeforeSave());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.DepositPendingHarvestsBeforeSave());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllNightTorches());
        Parts.Do("CompanionSynergyManager", static () => ValleyBuddies.Systems.CompanionSynergyManager.Instance.ResetDaily());
        Parts.Do("EasterEggEngine", static () => ValleyBuddies.Systems.EasterEggEngine.ResetDaily());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.InvalidateWalkabilityCache());
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ClearAllRides());
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
        {
            Parts.Do("CompanionBackpackService", static () => ValleyBuddies.Systems.CompanionBackpackService.Instance.RescueAllBackpacks());
            Parts.Do("GrownChildFamilyStatusService", static () => ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.OnReturnedToTitle());
            return;
        }
        Parts.Do("ValleyAgencyApi", () => _publicApi.ResetNavJobs());
        Parts.Do("NpcAnimationService", static () => NpcAnimationService.ResetDaily());
        Parts.Do("ToolAnimationService", static () => ValleyBuddies.Systems.ToolAnimationService.Reset());
        Parts.Do("TextAboveHeadPatches", static () => ValleyBuddies.Bridge.TextAboveHeadPatches.Reset());
        Parts.Do("CompanionMiniHudService", static () => ValleyBuddies.Systems.CompanionMiniHudService.Instance.Reset());
        Parts.Do("ReactionInterceptor", static () => ValleyBuddies.Bridge.ReactionInterceptor.ClearQueue());
        Parts.Do("PicnicSceneService", static () => ValleyBuddies.Systems.PicnicSceneService.Instance.Reset());
        Parts.Do("AmbientTownBanterService", static () => ValleyBuddies.Systems.AmbientTownBanterService.Instance.ResetAll());
        Parts.Do("CharacterAmbientChatterService", static () => ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.ResetAll());
        Parts.Do("SaloonAtmosphereService", static () => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.OnReturnedToTitle());
        Parts.Do("PassByGreetingService", static () => ValleyBuddies.Systems.PassByGreetingService.Instance.ResetAll());
        Parts.Do("LivingTownVignetteService", static () => ValleyBuddies.Systems.LivingTownVignetteService.Instance.ResetAll());
        Parts.Do("NpcOutingInvitationService", static () => ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.OnReturnedToTitle());
        Parts.Do("CinematicDirectorService", static () => ValleyBuddies.Systems.LivingEvents.CinematicDirectorService.Instance.ResetAll());
        Parts.Do("AmbientCutsceneDirectorService", static () => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.ResetAll());
        Parts.Do("SeasonalActivitiesService", static () => ValleyBuddies.Systems.LivingEvents.SeasonalActivitiesService.Instance.ResetAll());
        Parts.Do("ValleyWorldReactionsService", static () => ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.ResetAll());
        Parts.Do("LivingTownPerformancesService", static () => ValleyBuddies.Systems.LivingTownPerformancesService.Instance.ResetAll());
        Parts.Do("PlayerBirthdayService", static () => ValleyBuddies.Systems.PlayerBirthdayService.Instance.ResetAll());
        Parts.Do("MissingMuseumGiftService", static () => ValleyBuddies.Systems.MissingMuseumGiftService.Instance.ResetAll());
        Parts.Do("SpouseEmotionalMomentsService", static () => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.ResetAll());
        Parts.Do("SpousePlayfulLifeService", static () => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.ResetAll());
        Parts.Do("SpouseCinematicService", static () => ValleyBuddies.Systems.SpouseCinematicService.Instance.ResetAll());
        Parts.Do("SpouseJealousyService", static () => ValleyBuddies.Systems.SpouseJealousyService.Instance.ResetAll());
        Parts.Do("ValleyGossipService", static () => ValleyBuddies.Systems.ValleyGossipService.Instance.ResetAll());
        Parts.Do("SharedHouseholdService", static () => ValleyBuddies.Systems.SharedHouseholdService.Instance.ResetAll());
        Parts.Do("SocialCircleIntelligenceService", static () => ValleyBuddies.Systems.SocialCircleIntelligenceService.Instance.ResetAll());
        Parts.Do("SpouseDomesticDialogueBank", static () => ValleyBuddies.Systems.SpouseDomesticDialogueBank.Instance.ResetAll());
        Parts.Do("GrownChildrenModuleHost", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnReturnedToTitle());
        Parts.Do("SpontaneousLetterService", static () => ValleyBuddies.Systems.SpontaneousLetterService.Instance.ResetAll());
        Parts.Do("CompanionBackpackService", static () => ValleyBuddies.Systems.CompanionBackpackService.Instance.ClearAllOnHostReturnedToTitle());
        Parts.Do("CompanionGearResolver", static () => ValleyBuddies.Systems.CompanionGearResolver.Reset());
        Parts.Do("CompanionUmbrellaService", static () => ValleyBuddies.Systems.CompanionUmbrellaService.Instance.Reset());
        Parts.Do("CompanionGiftReactionService", static () => ValleyBuddies.Systems.CompanionGiftReactionService.Instance.ResetAll());
        Parts.Do("NpcScheduleResumeService", static () => ValleyBuddies.Systems.NpcScheduleResumeService.Instance.ResetAll());
        Parts.Do("BubbleBreathingDirector", static () => ValleyBuddies.Systems.LivingEvents.BubbleBreathingDirector.Instance.ResetAll());
        Parts.Do("LivingVisualFxService", static () => ValleyBuddies.Systems.LivingEvents.LivingVisualFxService.Reset());
        Parts.Do("LivingEventManager", static () => ValleyBuddies.Systems.LivingEvents.LivingEventManager.Instance.ResetDaily());
        Parts.Do("ShinyFarmFindEvent", static () => ValleyBuddies.Systems.LivingEvents.Events.ShinyFarmFindEvent.Instance.ResetDaily());
        Parts.Do("MischievousAnimalEvent", static () => ValleyBuddies.Systems.LivingEvents.Events.MischievousAnimalEvent.Instance.ResetDaily());
        Parts.Do("ValleyPacingDirector", static () => ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.ResetAll());
        Parts.Do("CompanionSynergyManager", static () => ValleyBuddies.Systems.CompanionSynergyManager.Instance.ResetDaily());
        Parts.Do("EasterEggEngine", static () => ValleyBuddies.Systems.EasterEggEngine.ResetDaily());
        Parts.Do("EasterEggEngine", static () => ValleyBuddies.Systems.EasterEggEngine.ResetFourthWallAll());
        Parts.Do("ActionMemory", () => _memory.Clear());
        Parts.Do("DialogueBypassPatches", static () => DialogueBypassPatches.ResetDaily());
        Parts.Do("ConversationBridge", static () => ConversationBridge.ResetDaily());
        Parts.Do("DynamicMailService", () => _mailService.ClearState());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.InvalidateWalkabilityCache());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.ClearAllFollowSlots());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.ClearUnattendedStepCache());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllCaveLights());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllNightTorches());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ResetCaveFloorState());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ClearPendingMorningNote());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ResetAllCompanionsAndJobsToDefault());
        Parts.Do("PostDialogueInviteMonitor", static () => PostDialogueInviteMonitor.ResetAllScreens());
        Parts.Do("ShopDutyDetector", static () => ShopDutyDetector.ClearCache());
        Parts.Do("ConversationBridge", static () => ConversationBridge.Shutdown());
        _bridgeNeedsReinit = true;
        Parts.Do("PathfindingSafetyPatches", static () => ValleyBuddies.Bridge.PathfindingSafetyPatches.ClearAllBedExitNoClip());
        Parts.Do("AssetLocalizationService", static () => Utilities.AssetLocalizationService.ReloadIfNeeded());
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
        {
            Parts.Do("GrownChildFamilyStatusService", static () => ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.OnDayStarted());
            return;
        }
        Parts.Do("ValleyAgencyApi", () => _publicApi.ResetNavJobs());
        Parts.Do("NpcAnimationService", static () => NpcAnimationService.ResetDaily());
        Parts.Do("ToolAnimationService", static () => ValleyBuddies.Systems.ToolAnimationService.Reset());
        Parts.Do("PicnicSceneService", static () => ValleyBuddies.Systems.PicnicSceneService.Instance.Reset());
        Parts.Do("AmbientTownBanterService", static () => ValleyBuddies.Systems.AmbientTownBanterService.Instance.ResetDaily());
        Parts.Do("CharacterAmbientChatterService", static () => ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.ResetDaily());
        Parts.Do("SaloonAtmosphereService", static () => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.OnDayStarted());
        Parts.Do("PassByGreetingService", static () => ValleyBuddies.Systems.PassByGreetingService.Instance.ResetDaily());
        Parts.Do("LivingTownVignetteService", static () => ValleyBuddies.Systems.LivingTownVignetteService.Instance.ResetDaily());
        Parts.Do("AmbientCutsceneDirectorService", static () => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.ResetDaily());
        Parts.Do("SeasonalActivitiesService", static () => ValleyBuddies.Systems.LivingEvents.SeasonalActivitiesService.Instance.ResetDaily());
        Parts.Do("ValleyWorldReactionsService", static () => ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.ResetDaily());
        Parts.Do("LivingTownPerformancesService", static () => ValleyBuddies.Systems.LivingTownPerformancesService.Instance.ResetDaily());
        Parts.Do("PlayerBirthdayService", static () => ValleyBuddies.Systems.PlayerBirthdayService.Instance.ResetDaily());
        Parts.Do("MissingMuseumGiftService", static () => ValleyBuddies.Systems.MissingMuseumGiftService.Instance.ResetDaily());
        Parts.Do("SpouseEmotionalMomentsService", static () => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.OnDayStarted());
        Parts.Do("SpousePlayfulLifeService", static () => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.OnDayStarted());
        Parts.Do("SpouseCinematicService", static () => ValleyBuddies.Systems.SpouseCinematicService.Instance.OnDayStarted());
        Parts.Do("SpouseJealousyService", () => ValleyBuddies.Systems.SpouseJealousyService.Instance.OnDayStarted(_mailService, _multiplayerSync));
        Parts.Do("ValleyGossipService", static () => ValleyBuddies.Systems.ValleyGossipService.Instance.OnDayStarted());
        Parts.Do("SharedHouseholdService", static () => ValleyBuddies.Systems.SharedHouseholdService.Instance.OnDayStarted());
        Parts.Do("SocialCircleIntelligenceService", static () => ValleyBuddies.Systems.SocialCircleIntelligenceService.Instance.OnDayStarted());
        Parts.Do("SpontaneousLetterService", static () => ValleyBuddies.Systems.SpontaneousLetterService.Instance.OnDayStarted());
        Parts.Do("CompanionGiftReactionService", static () => ValleyBuddies.Systems.CompanionGiftReactionService.Instance.ResetDaily());
        Parts.Do("NpcScheduleResumeService", static () => ValleyBuddies.Systems.NpcScheduleResumeService.Instance.ResetDaily());
        Parts.Do("BubbleBreathingDirector", static () => ValleyBuddies.Systems.LivingEvents.BubbleBreathingDirector.Instance.ResetDaily());
        Parts.Do("PlayerBirthdayService", static () => ValleyBuddies.Systems.PlayerBirthdayService.Instance.AnnounceBirthdayMorningIfToday());
        Parts.Do("GrownChildrenModuleHost", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnDayStarted());
        if (_config.EnableMod && _config.EnableMorningValleySummary && Game1.player != null)
        {
            Parts.Do("AnnounceMorningValleySummaryIfSpecial", static () => AnnounceMorningValleySummaryIfSpecial());
        }
        Parts.Do("LivingVisualFxService", static () => ValleyBuddies.Systems.LivingEvents.LivingVisualFxService.Reset());
        Parts.Do("ValleyPacingDirector", static () => ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.ResetDaily());
        Parts.Do("NpcOutingInvitationService", static () => ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.OnDayStarted());
        Parts.Do("CinematicDirectorService", static () => ValleyBuddies.Systems.LivingEvents.CinematicDirectorService.Instance.ResetDaily());
        Parts.Do("LivingEventManager", static () => ValleyBuddies.Systems.LivingEvents.LivingEventManager.Instance.ResetDaily());
        Parts.Do("ShinyFarmFindEvent", static () => ValleyBuddies.Systems.LivingEvents.Events.ShinyFarmFindEvent.Instance.ResetDaily());
        Parts.Do("MischievousAnimalEvent", static () => ValleyBuddies.Systems.LivingEvents.Events.MischievousAnimalEvent.Instance.ResetDaily());
        Parts.Do("ActionMemory", () => _memory.ResetDaily());
        Parts.Do("ConversationBridge", static () => ConversationBridge.ResetDaily());
        Parts.Do("DialogueBypassPatches", static () => DialogueBypassPatches.ResetDaily());
        Parts.Do("ShopDutyDetector", () => ShopDutyDetector.LoadShops(Helper));
        Parts.Do("PostDialogueInviteMonitor", static () => PostDialogueInviteMonitor.ResetAllScreens());
        Parts.Do("CompanionSynergyManager", static () => ValleyBuddies.Systems.CompanionSynergyManager.Instance.ResetDaily());
        Parts.Do("EasterEggEngine", static () => ValleyBuddies.Systems.EasterEggEngine.ResetDaily());
        Parts.Do("EasterEggEngine", static () => ValleyBuddies.Systems.EasterEggEngine.OnDayStartedFourthWall());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.InvalidateWalkabilityCache());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.ClearUnattendedStepCache());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllCaveLights());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllNightTorches());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ResetCaveFloorState());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.OnDayStarted());
        Parts.Do("PathfindingSafetyPatches", static () => ValleyBuddies.Bridge.PathfindingSafetyPatches.ClearAllBedExitNoClip());
        if (Game1.IsMasterGame && Game1.IsMultiplayer)
        {
            Helper.Multiplayer.SendMessage("ResetAllDayState", "AliveNpcsResetState", modIDs: new[] { ModManifest.UniqueID });
        }
    }

    private static void AnnounceMorningValleySummaryIfSpecial()
    {
        if (Game1.player == null) return;

        NPC? bdayNpc = ValleyBuddies.Utilities.Birthday.Today();
        if (bdayNpc != null)
        {
            string bdayName = bdayNpc.displayName ?? bdayNpc.Name;
            DelayedAction.functionAfterDelay(() =>
            {
                if (!Context.IsWorldReady || ModEntry.Config?.EnableMorningValleySummary == false) return;
                string msg = Utilities.I18n.Get("qol.morning_summary.birthday", new { npcName = bdayName });
                Game1.addHUDMessage(new Utilities.HudNotice(msg, HUDMessage.newQuest_type));
            }, 1200);
        }

        if (Game1.player.isMarriedOrRoommates()
            && !string.IsNullOrWhiteSpace(Game1.player.spouse)
            && Game1.player.friendshipData.TryGetValue(Game1.player.spouse, out var spouseFs)
            && spouseFs?.WeddingDate != null
            && !spouseFs.IsRoommate()
            && spouseFs.WeddingDate.Season == Game1.season
            && spouseFs.WeddingDate.DayOfMonth == Game1.dayOfMonth
            && Game1.year > spouseFs.WeddingDate.Year)
        {
            var spouseNpc = Game1.getCharacterFromName(Game1.player.spouse);
            string spouseDisplay = spouseNpc?.displayName ?? Game1.player.spouse;
            int delayMs = bdayNpc != null ? 1800 : 1200;
            DelayedAction.functionAfterDelay(() =>
            {
                if (!Context.IsWorldReady || ModEntry.Config?.EnableMorningValleySummary == false) return;
                string msg = Utilities.I18n.Get("qol.morning_summary.anniversary", new { npcName = spouseDisplay });
                Game1.addHUDMessage(new Utilities.HudNotice(msg, HUDMessage.newQuest_type));
            }, delayMs);
        }
    }

    private void OnSaving(object? sender, SavingEventArgs e)
    {
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.ClearAllRides());
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
        {
            Parts.Do("CompanionBackpackService", static () => ValleyBuddies.Systems.CompanionBackpackService.Instance.RescueAllBackpacks());
            return;
        }
        Parts.Do("CompanionBackpackService", static () => ValleyBuddies.Systems.CompanionBackpackService.Instance.RescueAllBackpacks());
        Parts.Do("CompanionGearResolver", static () => ValleyBuddies.Systems.CompanionGearResolver.Reset());
        Parts.Do("LivingVisualFxService", static () => ValleyBuddies.Systems.LivingEvents.LivingVisualFxService.Reset());
        Parts.Do("PicnicSceneService", static () => ValleyBuddies.Systems.PicnicSceneService.Instance.Reset());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllCaveLights());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.EvacuateAllBedsBeforeSave());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.CleanupCampBeforeSave());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.DepositPendingHarvestsBeforeSave());
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.Instance.RemoveAllNightTorches());
        Parts.Do("ValleyPacingDirector", static () => ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.Save());
        Parts.Do("ActionMemory", () => _memory.Save());
        Parts.Do("GrownChildrenModuleHost", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnSaving());
    }

    private void OnSaved(object? sender, SavedEventArgs e)
    {
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
            return;
        Parts.Do("GrownChildrenModuleHost", static () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnSaved());
    }

    private void OnTimeChanged(object? sender, TimeChangedEventArgs e)
    {
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
            return;
        Parts.Do("GrownChildrenModuleHost", () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnTimeChanged(e.NewTime));
    }

    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        Parts.Do("DynamicMailService", () => _mailService.OnAssetRequested(sender, e));
        Parts.Do("GrownChildrenModuleHost", static what => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnAssetRequested(what), e);
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        // v9.3.5 Split-Screen: secondary local screens must NOT run Host global simulation loops a second time per tick!
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
        {
            if (!_active || !Context.IsWorldReady) return;
            Parts.Do("LivingFaces", static () => ValleyBuddies.Systems.GrownChildren.LivingFaces.Update());
            Parts.Do("GrownChildFamilyStatusService", static now => ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.Update(now), e.Ticks);
            if (e.IsMultipleOf(300) && _config.EnableCompanionBuffs)
            {
                long localSplitId = Game1.player?.UniqueMultiplayerID ?? 0;
                var splitFollower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(localSplitId);
                if (splitFollower != null && Game1.player != null)
                    ValleyBuddies.Systems.CompanionSynergyManager.Instance.RefreshCompanionAura(splitFollower, Game1.player, true);
            }
            return;
        }

        CurrentTick = e.Ticks;
        if (!_active || !Context.IsWorldReady) return;
        Parts.Do("ConversationBridge", static () => ConversationBridge.DrainQueue());
        Parts.Do("LivingFaces", static () => ValleyBuddies.Systems.GrownChildren.LivingFaces.Update()); // the portraits are seen in menus, so before the pause
        Parts.Do("MoneyOriginService", static () => ValleyBuddies.Systems.MoneyOriginService.Update()); // must also run under menus: that is where honest money comes from
        Parts.Do("TownWhispersService", static now => ValleyBuddies.Systems.TownWhispersService.Update(now), e.Ticks);
        if (!Context.IsMultiplayer && (Game1.paused || Game1.activeClickableMenu != null || Game1.eventUp))
        {
            Parts.Do("EasterEggEngine", static now => ValleyBuddies.Systems.EasterEggEngine.NotifyWorldPausedOrEvent(now), e.Ticks);
            return;
        }
        // from the ground nobody can talk to whoever is up in the air, invite them or bring them a gift: all that waits for the landing
        if (!Context.IsMultiplayer && ValleyBuddies.Systems.Air.Flight.FlightHost.HidesMap)
        {
            Parts.Do("EasterEggEngine", static now => ValleyBuddies.Systems.EasterEggEngine.NotifyWorldPausedOrEvent(now), e.Ticks);
            Parts.Do("GrownChildrenModuleHost", static now => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnUpdateTicked(now), e.Ticks);
            Parts.Do("NpcScheduleResumeService", static now => ValleyBuddies.Systems.NpcScheduleResumeService.Instance.Update(now), e.Ticks);
            Parts.Do("NpcActionExecutor", static now => NpcActionExecutor.Instance.Tick(now), e.Ticks);
            return;
        }
        Parts.Do("LivingVisualFxService", static now => ValleyBuddies.Systems.LivingEvents.LivingVisualFxService.Update(now), e.Ticks);
        Parts.Do("LivingEventManager", static now => ValleyBuddies.Systems.LivingEvents.LivingEventManager.Instance.Update(now), e.Ticks);
        Parts.Do("NpcOutingInvitationService", static now => ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.Update(now), e.Ticks);
        Parts.Do("AmbientTownBanterService", static now => ValleyBuddies.Systems.AmbientTownBanterService.Instance.Update(now), e.Ticks);
        Parts.Do("CharacterAmbientChatterService", static now => ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.Update(now), e.Ticks);
        Parts.Do("SaloonAtmosphereService", static now => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.Update(now), e.Ticks);
        Parts.Do("TownLifeModule", static now => ValleyBuddies.Systems.TownLife.TownLifeModule.Update(now), e.Ticks);
        Parts.Do("PassByGreetingService", static now => ValleyBuddies.Systems.PassByGreetingService.Instance.Update(now), e.Ticks);
        Parts.Do("LivingTownVignetteService", static now => ValleyBuddies.Systems.LivingTownVignetteService.Instance.Update(now), e.Ticks);
        Parts.Do("AmbientCutsceneDirectorService", static now => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.Update(now), e.Ticks);
        Parts.Do("SeasonalActivitiesService", static now => ValleyBuddies.Systems.LivingEvents.SeasonalActivitiesService.Instance.Update(now), e.Ticks);
        Parts.Do("ValleyWorldReactionsService", static now => ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.Update(now), e.Ticks);
        Parts.Do("LivingTownPerformancesService", static now => ValleyBuddies.Systems.LivingTownPerformancesService.Instance.Update(now), e.Ticks);
        Parts.Do("PlayerBirthdayService", static now => ValleyBuddies.Systems.PlayerBirthdayService.Instance.Update(now), e.Ticks);
        Parts.Do("GrownChildrenModuleHost", static now => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnUpdateTicked(now), e.Ticks);
        Parts.Do("MissingMuseumGiftService", static now => ValleyBuddies.Systems.MissingMuseumGiftService.Instance.Update(now), e.Ticks);
        Parts.Do("SpouseEmotionalMomentsService", static now => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.Update(now), e.Ticks);
        Parts.Do("SpousePlayfulLifeService", static now => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.Update(now), e.Ticks);
        Parts.Do("SpouseCinematicService", static now => ValleyBuddies.Systems.SpouseCinematicService.Instance.Update(now), e.Ticks);
        Parts.Do("SpouseJealousyService", static now => ValleyBuddies.Systems.SpouseJealousyService.Instance.Update(now), e.Ticks);
        if (Context.IsMainPlayer)
        {
            Parts.Do("ValleyGossipService", static now => ValleyBuddies.Systems.ValleyGossipService.Instance.Update(now), e.Ticks);
            Parts.Do("SharedHouseholdService", static now => ValleyBuddies.Systems.SharedHouseholdService.Instance.Update(now), e.Ticks);
            Parts.Do("SocialCircleIntelligenceService", static now => ValleyBuddies.Systems.SocialCircleIntelligenceService.Instance.Update(now), e.Ticks);
        }
        Parts.Do("NpcScheduleResumeService", static now => ValleyBuddies.Systems.NpcScheduleResumeService.Instance.Update(now), e.Ticks);
        Parts.Do("NpcActionExecutor", static now => NpcActionExecutor.Instance.Tick(now), e.Ticks);
        Parts.Do("EasterEggEngine", static now => ValleyBuddies.Systems.EasterEggEngine.UpdateFourthWall(now), e.Ticks);

        if (e.IsMultipleOf(300) && _config.EnableCompanionBuffs)
        {
            long localId = Game1.player?.UniqueMultiplayerID ?? 0;
            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(localId);
            if (follower != null && Game1.player != null)
            {
                ValleyBuddies.Systems.CompanionSynergyManager.Instance.RefreshCompanionAura(follower, Game1.player, true);
            }
        }
    }

    private void OnPlayerWarped(object? sender, WarpedEventArgs e)
    {
        if (!_active) return;
        Parts.Do("NpcActionExecutor", static () => NpcActionExecutor.InvalidateWalkabilityCache());
        Parts.Do("NpcActionExecutor", static what => NpcActionExecutor.Instance.OnPlayerWarped(what), e);
        Parts.Do("SpouseEmotionalMomentsService", static what => ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.OnPlayerWarped(what), e);
        Parts.Do("SpousePlayfulLifeService", static what => ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.OnPlayerWarped(what), e);
        Parts.Do("SpouseCinematicService", static what => ValleyBuddies.Systems.SpouseCinematicService.Instance.OnPlayerWarped(what), e);
        Parts.Do("SpouseJealousyService", static what => ValleyBuddies.Systems.SpouseJealousyService.Instance.OnPlayerWarped(what), e);
        Parts.Do("SaloonAtmosphereService", () => ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.OnPlayerWarped(e.OldLocation, e.NewLocation));
        if (e.IsLocalPlayer)
        {
            Parts.Do("AmbientCutsceneDirectorService", () => ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.OnPlayerWarped(e.NewLocation, CurrentTick));
            Parts.Do("EasterEggEngine", () => ValleyBuddies.Systems.EasterEggEngine.OnLocalPlayerWarped(e.NewLocation));
        }
        Parts.Do("GrownChildrenModuleHost", () => ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.OnPlayerWarped(e.NewLocation));
    }

    private void OnRenderedStep(object? sender, RenderedStepEventArgs e)
    {
        if (e.Step == StardewValley.Mods.RenderSteps.World_Background)
        {
            Parts.Do("PicnicSceneService", static b => ValleyBuddies.Systems.PicnicSceneService.Instance.DrawActivePicnics(b, Game1.currentLocation), e.SpriteBatch);
        }
        else if (e.Step == StardewValley.Mods.RenderSteps.World_Sorted)
        {
            Parts.Do("CompanionUmbrellaService", static b => ValleyBuddies.Systems.CompanionUmbrellaService.Instance.DrawUmbrellas(b, Game1.currentLocation), e.SpriteBatch);
            Parts.Do("ToolAnimationService", static b => ValleyBuddies.Systems.ToolAnimationService.DrawActiveFishingRods(b, Game1.currentLocation), e.SpriteBatch);
        }
    }

    private void OnRenderedHud(object? sender, RenderedHudEventArgs e)
    {
        if (!_active) return;
        Parts.Do("CompanionMiniHudService", static b => ValleyBuddies.Systems.CompanionMiniHudService.Instance.Draw(b), e.SpriteBatch);
        Parts.Do("GrownChildFamilyPortraitService", static b => ValleyBuddies.Systems.GrownChildren.GrownChildFamilyPortraitService.Instance.DrawHud(b), e.SpriteBatch);
    }

    // v8.4.0: the Family button lives in the GameMenu inventory tab (drawn after the menu, UI coordinates)
    private void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
    {
        if (!_active) return;
        Parts.Do("GrownChildFamilyStatusService", static b => ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.DrawFamilyMenuButton(b), e.SpriteBatch);
    }

    private void OnButtonsChanged(object? sender, ButtonsChangedEventArgs e)
    {
        if (!_active || !Context.IsWorldReady) return;

        // Toggle Quiet/Photo Mode even if companion is absent
        if (ValleyBuddies.Utilities.Moment.IsFree && Game1.activeClickableMenu == null && _config.QuietPhotoModeKey.JustPressed())
        {
            Helper.Input.SuppressActiveKeybinds(_config.QuietPhotoModeKey);
            _config.QuietPhotoMode = !_config.QuietPhotoMode;
            Helper.WriteConfig(_config);
            NpcActionExecutor.Instance.ApplyLiveConfigChanges(_config);
            string msg = Utilities.I18n.Get(_config.QuietPhotoMode ? "qol.quiet_mode.on" : "qol.quiet_mode.off");
            Game1.addHUDMessage(new Utilities.HudNotice(msg, HUDMessage.newQuest_type));
            return;
        }

        // Toggle Companion Quick Bar
        if (_config.CompanionQuickBarKey.JustPressed())
        {
            if (Game1.activeClickableMenu is ValleyBuddies.Systems.CompanionQuickBarMenu)
            {
                Helper.Input.SuppressActiveKeybinds(_config.CompanionQuickBarKey);
                Game1.activeClickableMenu.exitThisMenu();
                return;
            }
            if (ValleyBuddies.Utilities.Moment.IsFree && Game1.activeClickableMenu == null && Game1.player != null)
            {
                var snap = NpcActionExecutor.Instance.GetCompanionHudSnapshot(Game1.player.UniqueMultiplayerID);
                if (snap != null)
                {
                    Helper.Input.SuppressActiveKeybinds(_config.CompanionQuickBarKey);
                    if (ValleyBuddies.Systems.Clouds.CloudWheel.Enabled)
                    {
                        NpcActionExecutor.Instance.ShowFollowerActionMenu(snap.Value.PrimaryNpc, Game1.player);
                        return;
                    }
                    Game1.playSound("smallSelect");
                    Game1.activeClickableMenu = new ValleyBuddies.Systems.CompanionQuickBarMenu(snap.Value.PrimaryNpc, Game1.player);
                    return;
                }
            }
        }

        // Toggle Companion Journal directly via hotkey
        if (_config.CompanionJournalKey.JustPressed())
        {
            if (Game1.activeClickableMenu is ValleyBuddies.Systems.CompanionJournalMenu journal)
            {
                if (journal.IsSearchFocused)
                    return;
                Helper.Input.SuppressActiveKeybinds(_config.CompanionJournalKey);
                journal.exitThisMenu();
                return;
            }
            if (ValleyBuddies.Utilities.Moment.IsFree && Game1.activeClickableMenu == null && Game1.player != null)
            {
                Helper.Input.SuppressActiveKeybinds(_config.CompanionJournalKey);
                var snap = NpcActionExecutor.Instance.GetCompanionHudSnapshot(Game1.player.UniqueMultiplayerID);
                string? focusNpc = snap?.PrimaryNpc?.Name ?? Game1.player.spouse;
                Game1.playSound("shwip");
                Game1.activeClickableMenu = new ValleyBuddies.Systems.CompanionJournalMenu(focusNpc);
                return;
            }
        }

        // Toggle Family & Children Hub directly via hotkey from anywhere in the valley
        if (_config.ChildLedgerKey.JustPressed())
        {
            if (Game1.activeClickableMenu is ValleyBuddies.Systems.GrownChildren.GrownChildFamilyHubMenu famHub)
            {
                Helper.Input.SuppressActiveKeybinds(_config.ChildLedgerKey);
                famHub.exitThisMenu();
                return;
            }
            if (ValleyBuddies.Utilities.Moment.IsFree && Game1.activeClickableMenu == null && Game1.player != null)
            {
                Helper.Input.SuppressActiveKeybinds(_config.ChildLedgerKey);
                if (ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance.IsSystemActive)
                {
                    Game1.playSound("bigSelect");
                    Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildFamilyHubMenu(Game1.player);
                }
                return;
            }
        }

        // Open Companion Temporary Backpack directly via hotkey
        if (ValleyBuddies.Utilities.Moment.IsFree && Game1.activeClickableMenu == null && Game1.player != null && _config.CompanionBackpackKey.JustPressed())
        {
            Helper.Input.SuppressActiveKeybinds(_config.CompanionBackpackKey);
            if (_config.EnableCompanionBackpack)
            {
                var snap = NpcActionExecutor.Instance.GetCompanionHudSnapshot(Game1.player.UniqueMultiplayerID);
                if (snap?.PrimaryNpc != null)
                {
                    ValleyBuddies.Systems.CompanionBackpackService.Instance.OpenBackpack(snap.Value.PrimaryNpc, Game1.player);
                }
                else
                {
                    Game1.addHUDMessage(new Utilities.HudNotice(Utilities.I18n.Get("backpack.no_active_companion"), HUDMessage.newQuest_type));
                }
            }
            return;
        }

        if (!ValleyBuddies.Utilities.Moment.IsFree || Game1.activeClickableMenu != null) return;

        if (_config.RegroupWhistleKey.JustPressed() && Game1.player != null)
        {
            Helper.Input.SuppressActiveKeybinds(_config.RegroupWhistleKey);
            NpcActionExecutor.Instance.TriggerRegroupWhistle(Game1.player);
            return;
        }

        if (_config.OfflineCompanionMenuKey.JustPressed())
        {
            Helper.Input.SuppressActiveKeybinds(_config.OfflineCompanionMenuKey);
            HandleOfflineCompanionHotKey();
        }
    }

    private void HandleOfflineCompanionHotKey()
    {
        var loc = Game1.player?.currentLocation;
        if (loc == null || Game1.player == null) return;

        Vector2 cursorTile = Game1.currentCursorTile;
        Vector2 playerTile = Game1.player.Tile;

        NPC? bestNpc = null;
        float bestScore = float.MaxValue;

        foreach (var character in loc.characters)
        {
            if (character is NPC npc && !npc.IsInvisible && !npc.isSleeping.Value)
            {
                float cursorDist = Vector2.Distance(npc.Tile, cursorTile);
                float playerDist = Vector2.Distance(npc.Tile, playerTile);

                if (cursorDist <= 2.5f || playerDist <= 4.0f)
                {
                    bool isManaged = NpcActionExecutor.Instance.IsManagedCompanion(npc.Name);
                    bool isEligible = isManaged || ShopDutyDetector.IsNpcEligibleForOfflineRecruitment(npc, _config);
                    if (!isEligible)
                        continue;

                    float score = cursorDist <= 2.5f ? cursorDist : (playerDist + 2.0f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestNpc = npc;
                    }
                }
            }
        }

        if (bestNpc == null)
        {
            try
            {
                var nearby = loc.characters
                    .Where(c => c is NPC n && Vector2.Distance(n.Tile, playerTile) <= 6.0f)
                    .Select(c => $"{c.Name} ({c.GetType().Name})");
                ModMonitor?.Log($"[OfflineHotKey] No eligible NPC nearby. Found nearby: [{string.Join(", ", nearby)}]", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                ModMonitor?.Log($"[OfflineHotKey] Could not list nearby NPCs: {ex.Message}", LogLevel.Trace);
            }

            Utilities.HudNotice.ShowError(Utilities.I18n.Get("offline.invite.no_npc_nearby"));
            return;
        }

        if (NpcActionExecutor.Instance.IsManagedCompanion(bestNpc.Name))
        {
            NpcActionExecutor.Instance.HandlePlayerInteraction(bestNpc, Game1.player);
            return;
        }

        PostDialogueInviteMonitor.ShowOfflineInviteQuestion(bestNpc, Game1.player);
    }

    private void OnMenuChanged(object? sender, MenuChangedEventArgs e)
    {
        ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.OnInventoryMenuChanged(e.OldMenu, e.NewMenu);
        if (_active)
            ValleyBuddies.Systems.EasterEggEngine.OnMenuChangedFourthWall(e.OldMenu, e.NewMenu);
        if (Context.IsWorldReady && e.NewMenu != null)
        {
            ValleyBuddies.Utilities.NpcChatEcho.StepAside();
            ValleyBuddies.Utilities.TwoColumnQuestionBox.FitIfTooTall(e.NewMenu);
        }
        if (!Context.IsWorldReady || e.NewMenu != null || e.OldMenu == null)
            return;

        var player = Game1.player;
        if (player == null || player.isEating || player.itemToEat != null || player.UsingTool
            || player.isRidingHorse() || player.FarmerSprite?.PauseForSingleAnimation == true)
        {
            return;
        }

        // v8.9.9 Eating-Safe Root Menu-Exit Movement Guard:
        // Never touch vanilla food/drink/sleep/object DialogueBoxes; only release movement locks
        // after Valley Buddies custom menus or a Valley Buddies question DialogueBox.
        bool isVbCustomMenu = ValleyBuddies.Systems.GrownChildren.GrownChildrenModuleHost.Instance.IsGrownChildCustomMenu(e.OldMenu)
            || e.OldMenu is ValleyBuddies.Systems.CompanionJournalMenu
            || e.OldMenu is ValleyBuddies.Systems.CompanionQuickBarMenu
            || e.OldMenu is ValleyBuddies.Systems.Clouds.CloudWheelMenu;

        if (isVbCustomMenu)
        {
            NpcActionExecutor.EnsurePlayerControlReleased(player, Game1.currentLocation, forceWhileMenuClosing: false, allowForceCanMove: true);
            return;
        }

        if (e.OldMenu is StardewValley.Menus.DialogueBox)
        {
            bool wasVbDialogue = NpcActionExecutor.ConsumeRecentVbDialogueFlag();
            bool hasStaleAfterQuestion = !player.canMove
                && string.Equals(Game1.currentLocation?.lastQuestionKey, "afterQuestion", StringComparison.OrdinalIgnoreCase);

            if (wasVbDialogue || hasStaleAfterQuestion)
            {
                NpcActionExecutor.EnsurePlayerControlReleased(player, Game1.currentLocation, forceWhileMenuClosing: false, allowForceCanMove: false);
            }
        }
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!_active || !Context.IsWorldReady) return;
        ValleyBuddies.Systems.EasterEggEngine.NotifyPlayerInput();

        // v8.4.0 Family button inside the GameMenu inventory tab (mouse, Android tap, gamepad A on the snapped cursor).
        // Suppressed so the inventory never receives the click.
        if ((e.Button == SButton.MouseLeft || e.Button == SButton.ControllerA)
            && Game1.activeClickableMenu is StardewValley.Menus.GameMenu)
        {
            Vector2 famUiCursor = Utility.ModifyCoordinatesForUIScale(e.Cursor.ScreenPixels);
            int famUiX = (int)Math.Round(famUiCursor.X);
            int famUiY = (int)Math.Round(famUiCursor.Y);
            if (ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.TryHandleFamilyMenuButtonClick(famUiX, famUiY))
            {
                Helper.Input.Suppress(e.Button);
                return;
            }
        }

        if (!ValleyBuddies.Utilities.Moment.IsFree || Systems.Games.GameHost.IsOn) return;

        // Direct click on Companion Mini-HUD (left click = Quick Bar, right click = Full Action Hub)
        // v12.1.3 On a phone, a touch that another mod already took for one of its buttons is not ours
        bool isTaken = Utilities.PhoneScreen.IsPhone && Helper.Input.IsSuppressed(e.Button);
        if (e.Button == SButton.MouseLeft && !isTaken)
        {
            Vector2 uiCursor = Utility.ModifyCoordinatesForUIScale(e.Cursor.ScreenPixels);
            int uiX = (int)Math.Round(uiCursor.X);
            int uiY = (int)Math.Round(uiCursor.Y);
            if (ValleyBuddies.Systems.CompanionMiniHudService.Instance.TryHandleLeftClick(uiX, uiY))
            {
                Helper.Input.Suppress(e.Button);
                return;
            }
        }
        else if (e.Button == SButton.MouseRight)
        {
            Vector2 uiCursor = Utility.ModifyCoordinatesForUIScale(e.Cursor.ScreenPixels);
            int uiX = (int)Math.Round(uiCursor.X);
            int uiY = (int)Math.Round(uiCursor.Y);
            if (ValleyBuddies.Systems.CompanionMiniHudService.Instance.TryHandleRightClick(uiX, uiY))
            {
                Helper.Input.Suppress(e.Button);
                return;
            }
        }

        // v9.1.0 Protected interaction with a Grown Child's vanilla Branch Signboard ((BC)37):
        // Suppress BEFORE vanilla overwrites the sign's displayItem with the player's held item.
        if (_config.EnableGrownChildren
            && !isTaken && (Utilities.PhoneScreen.IsAction(e.Button) || e.Button == SButton.MouseRight)
            && ValleyBuddies.Systems.GrownChildren.GrownChildBranchSignService.Instance.TryHandleSignInteraction(Utilities.PhoneScreen.TileOf(e), e.Cursor.Tile))
        {
            Helper.Input.Suppress(e.Button);
            return;
        }

        // Hotkey dismissal
        if (!string.IsNullOrWhiteSpace(_config.DismissKey) &&
            Enum.TryParse<SButton>(_config.DismissKey, true, out var dismissBtn) &&
            e.Button == dismissBtn)
        {
            long localId = Game1.player?.UniqueMultiplayerID ?? 0;
            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(localId);
            if (follower != null)
            {
                NpcActionExecutor.Instance.DismissCompanion(follower.Name);
                if (Game1.IsMultiplayer)
                {
                    BroadcastJob(follower.Name, JobKind.Done, localId, Game1.player?.Name ?? string.Empty);
                }
                if (_config.ShowHudMessages)
                {
                    Game1.addHUDMessage(new Utilities.HudNotice(
                        Utilities.I18n.Get("hud.dismissed", new { name = follower.displayName }),
                        HUDMessage.newQuest_type));
                }
                return;
            }
        }

        // Action menu when right-clicking / interacting with follower or visitor
        // (a click that has already been used to hand something over does not open it as well)
        if (ConversationBridge.Mode == ConversationBridgeMode.AliveNpcsIntegrated && e.Button.IsActionButton() && _config.EnableFollowerActionMenu && Game1.currentLocation != null && Game1.player != null
            && !Systems.Crafts.Workshop.OrderPost.HasTakenClick)
        {
            if (_config.DisableCompanionMenuInMines && NpcActionExecutor.IsUndergroundDangerLocation(Game1.currentLocation))
                return;
            if (Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.currentSpeaker != null)
                return;
            if (CurrentTick - _lastMenuTick < 30UL)
                return;

            // Never intercept clicks on chests, crafting machines, or placed objects
            var loc = Game1.currentLocation;
            if (loc.objects.TryGetValue(e.Cursor.GrabTile, out var grabObj) && (grabObj is StardewValley.Objects.Chest || grabObj.bigCraftable.Value || grabObj.Name.Contains("Chest", StringComparison.OrdinalIgnoreCase)))
                return;
            if (loc.objects.TryGetValue(e.Cursor.Tile, out var cursorObj) && (cursorObj is StardewValley.Objects.Chest || cursorObj.bigCraftable.Value || cursorObj.Name.Contains("Chest", StringComparison.OrdinalIgnoreCase)))
                return;

            var targetNpc = NpcActionExecutor.Instance.GetActiveFollowerOrVisitor(Game1.currentLocation, e.Cursor.Tile, e.Cursor.GrabTile);
            if (targetNpc != null && Systems.Walking.MakeWay.IsFor(targetNpc, e.Cursor))
            {
                float playerDist = Vector2.Distance(targetNpc.Tile, Game1.player.Tile);
                if (playerDist <= 3.5f)
                {
                    _lastMenuTick = CurrentTick;
                    Helper.Input.Suppress(e.Button);
                    NpcActionExecutor.Instance.HandlePlayerInteraction(targetNpc, Game1.player);
                }
            }
        }
    }

    private void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != ModManifest.UniqueID) return;

        _multiplayerSync.OnModMessageReceived(sender, e);

        if (e.Type == ValleyBuddies.Systems.GrownChildren.GrownChildFamilyPortraitService.CardMessageType)
        {
            ValleyBuddies.Systems.GrownChildren.GrownChildFamilyPortraitService.Instance.OnRemoteCard(
                e.ReadAs<ValleyBuddies.Systems.GrownChildren.GrownChildFamilyPortraitService.PortraitCardMessage>());
            return;
        }

        if (e.Type == "AliveNpcsActionSync")
        {
            var message = e.ReadAs<ActionSyncMessage>();
            if (message != null && !string.IsNullOrEmpty(message.NpcName))
            {
                if (Game1.IsMasterGame)
                    message.FarmerId = e.FromPlayerID;

                bool applied = NpcActionExecutor.Instance.ApplyRemoteJob(message.NpcName, message.Kind, message.FarmerId, message.FarmerName, message.Extra);

                // If we are the Host, relay to other farmhands only when accepted/applied!
                if (applied && Game1.IsMasterGame)
                {
                    long senderId = e.FromPlayerID;
                    long hostId = Game1.player?.UniqueMultiplayerID ?? 0;
                    var otherFarmhandIds = Game1.getOnlineFarmers()
                        .Where(f => f != null && f.UniqueMultiplayerID != senderId && f.UniqueMultiplayerID != hostId)
                        .Select(f => f.UniqueMultiplayerID)
                        .ToArray();

                    if (otherFarmhandIds.Length > 0)
                    {
                        Helper.Multiplayer.SendMessage(message, "AliveNpcsActionSync", modIDs: new[] { ModManifest.UniqueID }, playerIDs: otherFarmhandIds);
                    }
                }
            }
        }
        else if (e.Type == "AliveNpcsResetState")
        {
            NpcActionExecutor.Instance.ResetAllCompanionsAndJobsToDefault();
        }
        else if (e.Type == "AliveNpcsNightPrompt")
        {
            string npcName = e.ReadAs<string>();
            if (!string.IsNullOrEmpty(npcName))
            {
                var npc = NpcActionExecutor.FindNpc(npcName);
                if (npc != null)
                {
                    NpcActionExecutor.Instance.PromptNighttimeActivity(npc);
                }
            }
        }
    }

    public static void SendNightPromptToPlayer(long farmerId, string npcName)
    {
        try
        {
            if (_staticHelper == null || _staticManifest == null) return;
            _staticHelper.Multiplayer.SendMessage(npcName, "AliveNpcsNightPrompt", modIDs: new[] { _staticManifest.UniqueID }, playerIDs: new[] { farmerId });
        }
        catch (Exception ex)
        {
            ModMonitor?.Log($"[Multiplayer] Failed to send night prompt for {npcName}: {ex.Message}", LogLevel.Trace);
        }
    }

    public static void BroadcastJob(string npcName, JobKind kind, long farmerId, string farmerName = "", string extra = "", long? specificPeerId = null)
    {
        try
        {
            if (_staticHelper == null || _staticManifest == null || !Context.IsMultiplayer) return;
            var message = new ActionSyncMessage
            {
                NpcName = npcName,
                Kind = kind,
                FarmerId = farmerId,
                FarmerName = farmerName,
                Extra = extra
            };
            long[]? targetIds = specificPeerId.HasValue
                ? new[] { specificPeerId.Value }
                : (!Context.IsMainPlayer && Game1.MasterPlayer != null
                    ? new[] { Game1.MasterPlayer.UniqueMultiplayerID }
                    : null);
            _staticHelper.Multiplayer.SendMessage(
                message,
                "AliveNpcsActionSync",
                modIDs: new[] { _staticManifest.UniqueID },
                playerIDs: targetIds);
        }
        catch (Exception ex)
        {
            ModMonitor?.Log($"[Multiplayer] Failed to broadcast job {kind} for {npcName}: {ex.Message}", LogLevel.Trace);
        }
    }

    public static void BroadcastReset()
    {
        try
        {
            if (_staticHelper == null || _staticManifest == null) return;
            _staticHelper.Multiplayer.SendMessage("reset", "AliveNpcsResetState", modIDs: new[] { _staticManifest.UniqueID });
        }
        catch (Exception ex)
        {
            ModMonitor?.Log($"[Multiplayer] Failed to broadcast reset: {ex.Message}", LogLevel.Trace);
        }
    }

    /// <summary>v9.5.0: host -> every other Valley Buddies peer (e.g. the family portrait card).</summary>
    public static void BroadcastModMessage<T>(T message, string messageType)
    {
        try
        {
            if (_staticHelper == null || _staticManifest == null || !Context.IsMultiplayer || message == null) return;
            _staticHelper.Multiplayer.SendMessage(message, messageType, modIDs: new[] { _staticManifest.UniqueID });
        }
        catch (Exception ex)
        {
            ModMonitor?.Log($"[Multiplayer] Failed to broadcast '{messageType}': {ex.Message}", LogLevel.Trace);
        }
    }

    // ──────────────────── Console commands ───────────────────────

    private void RegisterConsoleCommands(IModHelper helper)
    {
        RegisterStatusAndCutsceneCommands(helper);
        RegisterBanterAndVignetteCommands(helper);
        RegisterTraceAndSpouseCommands(helper);
        RegisterGiftAndLetterCommands(helper);
        RegisterModuleCommands(helper);
    }

    private void RegisterStatusAndCutsceneCommands(IModHelper helper)
    {
        helper.ConsoleCommands.Add("actions_status",
            "Show ValleyBuddies status and active NPC jobs.",
            (_, _) =>
            {
                Monitor.Log($"Active: {_active}", LogLevel.Info);
                NpcActionExecutor.Instance.LogStatus(Monitor);
            });

        helper.ConsoleCommands.Add("actions_cancel",
            "Cancel all active NPC physical jobs. Usage: actions_cancel [npcName]",
            (_, args) =>
            {
                string? name = args.Length > 0 ? args[0] : null;
                NpcActionExecutor.Instance.CancelAll(name);
                Monitor.Log(name != null ? $"Cancelled jobs for {name}." : "Cancelled all NPC jobs.", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("actions_dismiss",
            "Dismiss follower so they wave goodbye and resume their normal schedule. Usage: actions_dismiss [npcName]",
            (_, args) =>
            {
                string? name = args.Length > 0 ? args[0] : NpcActionExecutor.Instance.GetActiveFollowerName();
                if (!string.IsNullOrEmpty(name))
                {
                    NpcActionExecutor.Instance.DismissCompanion(name);
                    Monitor.Log($"Dismissed {name} — returned to normal schedule.", LogLevel.Info);
                }
                else
                {
                    Monitor.Log("No active follower found to dismiss.", LogLevel.Info);
                }
            });

        helper.ConsoleCommands.Add("vb_test_event",
            "Trigger a living micro-event immediately for testing. Usage: vb_test_event <eventId> [npcName]",
            (_, args) =>
            {
                if (args.Length == 0)
                {
                    string eventsList = string.Join(", ", ValleyBuddies.Systems.LivingEvents.LivingEventManager.SupportedEventIds);
                    Monitor.Log($"Usage: vb_test_event <eventId> [npcName]\n{ValleyBuddies.Systems.LivingEvents.LivingEventManager.SupportedEventIds.Count} Events: {eventsList}", LogLevel.Info);
                    return;
                }
                string eventId = args[0];
                string? npcName = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.LivingEvents.LivingEventManager.Instance.TestEvent(eventId, npcName, out string msg))
                {
                    Monitor.Log($"[LivingEvents] {msg}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[LivingEvents] {msg}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_invite",
            "Trigger an inverse NPC outing invitation for testing. Usage: vb_test_invite [npcName]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.TestInvite(npcName, out string statusMsg))
                {
                    Monitor.Log($"[OutingInvite] {statusMsg}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[OutingInvite] {statusMsg}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_picnic",
            "Start a picnic scene with follower for testing. Usage: vb_test_picnic [npcName]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : NpcActionExecutor.Instance.GetActiveFollowerName();
                if (string.IsNullOrEmpty(npcName))
                {
                    Monitor.Log("No active follower found. Specify an NPC name or recruit a companion first.", LogLevel.Warn);
                    return;
                }
                var npc = Game1.getCharacterFromName(npcName);
                if (npc == null)
                {
                    Monitor.Log($"NPC '{npcName}' not found.", LogLevel.Warn);
                    return;
                }
                NpcActionExecutor.Instance.Enqueue(new NpcJob
                {
                    NpcName = npc.Name,
                    Kind = JobKind.Picnic,
                    FarmerId = Game1.player.UniqueMultiplayerID,
                    FarmerName = Game1.player.Name,
                    CreatedTick = unchecked((int)CurrentTick)
                });
                BroadcastJob(npc.Name, JobKind.Picnic, Game1.player.UniqueMultiplayerID, Game1.player.Name);
                Monitor.Log($"Starting picnic job for {npcName}...", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_test_cutscene",
            "Play a native cinematic event immediately for testing. Usage: vb_test_cutscene [npcName] [sceneType|personal]\n20 Scenes: museum, beach, forest, mountain, saloon, town, farm, home, spa, greenhouse, mines, desert, night_stars, rainy_shelter, scenic, secret_woods, island, railroad, sewer, sunset_golden (+ 'personal')",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                string? sceneType = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.LivingEvents.CinematicDirectorService.Instance.TestCutscene(npcName, sceneType, out string statusMsg))
                {
                    Monitor.Log($"[CinematicDirector] {statusMsg}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[CinematicDirector] {statusMsg}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_list_cinematics",
            "List loaded cinematic voice packs, character counts, all 20 supported scenarios, and all 18 living micro-events.",
            (_, _) =>
            {
                var vp = ValleyBuddies.Systems.LivingEvents.CharacterVoicePackService.Instance;
                var scenarios = string.Join(", ", ValleyBuddies.Systems.LivingEvents.CinematicDirectorService.SupportedScenarios);
                var eventsList = string.Join(", ", ValleyBuddies.Systems.LivingEvents.LivingEventManager.SupportedEventIds);
                Monitor.Log(
                    $"=== Valley Buddies Cinematic & Living World Engine v{ModManifest.Version} ===\n" +
                    $"Loaded Voice Packs: Total={vp.TotalLoadedCount} characters | Vanilla={vp.VanillaLoadedCount} | SVE={vp.SveLoadedCount} (detected={vp.IsSveDetected}) | Custom={vp.CustomLoadedCount}\n" +
                    $"20 Supported Scenarios: {scenarios} (+ 'personal')\n" +
                    $"18 Supported Living Micro-Events (vb_test_event): {eventsList}",
                    LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_pacing_status",
            "Inspect ValleyPacingDirector counters, cooldowns, preset, and current pity-timer chances.",
            (_, _) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    Monitor.Log("You must be in-game to inspect pacing status.", LogLevel.Warn);
                    return;
                }
                Monitor.Log(ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.FormatStatusReport(Game1.player.UniqueMultiplayerID), LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_saloon_status",
            "Inspect the Stardrop Saloon / social venue engine here: toggles, banks, venue, claim, cooldowns and the first gate blocking each villager.",
            (_, _) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    Monitor.Log("You must be in-game to inspect the Saloon engine.", LogLevel.Warn);
                    return;
                }
                Monitor.Log(ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.BuildStatusReport(Game1.player), LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_saloon_now",
            "Force one Saloon / social venue moment here now, skipping cooldowns only (a disabled toggle aborts with its name). Usage: vb_saloon_now [auto|solo|duo|trio]",
            (_, args) =>
            {
                bool started = ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.TryForceMoment(
                    Game1.player, args.Length > 0 ? args[0] : null, out string report);
                Monitor.Log($"[Saloon] {report}", started ? LogLevel.Info : LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_spouse_date",
            "Trigger a surprise spouse date prompt immediately for testing. Usage: vb_test_spouse_date [npcName]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.TestSpouseDate(npcName, out string statusMsg))
                {
                    Monitor.Log($"[SpouseDate] {statusMsg}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[SpouseDate] {statusMsg}", LogLevel.Warn);
                }
            });

    }

    private void RegisterBanterAndVignetteCommands(IModHelper helper)
    {
        helper.ConsoleCommands.Add("vb_test_banter",
            "Trigger a multi-turn Living Town banter conversation immediately for testing. Usage: vb_test_banter [npcA] [npcB]",
            (_, args) =>
            {
                string? npcA = args.Length > 0 ? args[0] : null;
                string? npcB = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.AmbientTownBanterService.Instance.TryTriggerTestBanter(npcA, npcB, out string report))
                {
                    Monitor.Log($"[LivingTownBanter] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[LivingTownBanter] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_group_banter",
            "Trigger a 3-NPC Group Town Conversation immediately for testing. Usage: vb_test_group_banter [npcA npcB npcC]",
            (_, args) =>
            {
                string? npcA = args.Length > 0 ? args[0] : null;
                string? npcB = args.Length > 1 ? args[1] : null;
                string? npcC = args.Length > 2 ? args[2] : null;
                if (ValleyBuddies.Systems.AmbientTownBanterService.Instance.TryTriggerTestGroupBanter(npcA, npcB, npcC, out string report))
                {
                    Monitor.Log($"[GroupTownBanter] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[GroupTownBanter] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_work_banter",
            "Trigger a non-intrusive Farm/Home Work Banter between 2 or 3 working companions/spouses immediately.",
            (_, _) =>
            {
                if (ValleyBuddies.Systems.AmbientTownBanterService.Instance.TryTriggerTestWorkBanter(out string report))
                {
                    Monitor.Log($"[FarmWorkBanter] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[FarmWorkBanter] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_banter_log",
            "Inspect the last 50 Ambient Town & Group Banter transcript lines.",
            (_, _) =>
            {
                var svc = ValleyBuddies.Systems.AmbientTownBanterService.Instance;
                var lines = svc.GetRecentTranscript();
                Monitor.Log(
                    $"=== Living Town Banter Stats: Pairs={svc.LoadedPairsCount} | Pools={svc.LoadedPoolCount} | Convos={svc.LoadedConversationsCount} | Turns={svc.LoadedTurnsCount} (SVE={svc.IsSveDetected}) ===",
                    LogLevel.Info);
                if (lines.Count == 0)
                {
                    Monitor.Log("(No ambient banter lines recorded yet in this session.)", LogLevel.Info);
                    return;
                }
                foreach (string entry in lines)
                {
                    Monitor.Log(entry, LogLevel.Info);
                }
            });

        helper.ConsoleCommands.Add("vb_test_chatter",
            "Trigger a personal ambient character chatter line immediately. Usage: vb_test_chatter [npcName] [category]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                string? category = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.CharacterAmbientChatterService.Instance.TryTriggerTestChatter(npcName, category, out string report))
                {
                    Monitor.Log($"[CharacterChatter] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[CharacterChatter] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_greeting",
            "Trigger a Living Valley pass-by neighbor greeting immediately for testing. Usage: vb_test_greeting [npcName]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.PassByGreetingService.Instance.TryTriggerTestGreeting(npcName, out string report))
                {
                    Monitor.Log($"[PassByGreeting] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[PassByGreeting] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_vignette",
            "Trigger a staged Living Town micro-vignette immediately for testing. Usage: vb_test_vignette [category] [npcA] [npcB]",
            (_, args) =>
            {
                string? category = args.Length > 0 ? args[0] : null;
                string? npcA = args.Length > 1 ? args[1] : null;
                string? npcB = args.Length > 2 ? args[2] : null;
                if (ValleyBuddies.Systems.LivingTownVignetteService.Instance.TryTriggerTestVignette(category, npcA, npcB, out string report))
                {
                    Monitor.Log($"[LivingTownVignettes] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[LivingTownVignettes] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_ambient_scene",
            "List or trigger an ambient indoor cutscene immediately for testing. Usage: vb_test_ambient_scene [sceneId|list] [scriptIndex]",
            (_, args) =>
            {
                string? sceneId = args.Length > 0 ? args[0] : null;
                int scriptIdx = (args.Length > 1 && int.TryParse(args[1], out int parsed)) ? parsed : -1;
                if (ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance.TryTriggerTestScene(sceneId, scriptIdx, out string report))
                {
                    Monitor.Log($"[AmbientCutscenes] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[AmbientCutscenes] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_test_easter_egg",
            "Trigger any of the 10 easy Easter Eggs immediately for testing. Usage: vb_test_easter_egg <id> [npcName]",
            (_, args) =>
            {
                string? eggId = args.Length > 0 ? args[0] : null;
                string? npcName = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.EasterEggEngine.TestEasterEgg(eggId, npcName, out string report))
                {
                    Monitor.Log($"[EasterEgg] {report}", LogLevel.Info);
                }
                else
                {
                    Monitor.Log($"[EasterEgg] {report}", LogLevel.Warn);
                }
            });

        helper.ConsoleCommands.Add("vb_easter_egg",
            "v9.3.0 Fourth-Wall & Life Easter Eggs QA. Usage: vb_easter_egg list | status | test <id> [category]",
            (_, args) =>
            {
                string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "list";
                switch (sub)
                {
                    case "list":
                        Monitor.Log($"[EasterEgg] {ValleyBuddies.Systems.EasterEggEngine.BuildFourthWallList()}", LogLevel.Info);
                        break;
                    case "status":
                        Monitor.Log($"[EasterEgg] {ValleyBuddies.Systems.EasterEggEngine.BuildFourthWallStatus()}", LogLevel.Info);
                        break;
                    case "test":
                    {
                        string? eggId = args.Length > 1 ? args[1] : null;
                        string? category = args.Length > 2 ? args[2] : null;
                        bool ok = ValleyBuddies.Systems.EasterEggEngine.TestFourthWallEasterEgg(eggId, category, out string report);
                        Monitor.Log($"[EasterEgg] {report}", ok ? LogLevel.Info : LogLevel.Warn);
                        break;
                    }
                    default:
                        Monitor.Log("[EasterEgg] Usage: vb_easter_egg list | status | test <id> [category]", LogLevel.Warn);
                        break;
                }
            });

        helper.ConsoleCommands.Add("vb_dedup_npcs",
            "Scan world and cabins to remove duplicate villager clones on Host.",
            (_, _) =>
            {
                if (!Context.IsWorldReady || !Context.IsMainPlayer)
                {
                    Monitor.Log("[DedupGuard] Must be Host in an active world to deduplicate villagers.", LogLevel.Warn);
                    return;
                }
                int removed = NpcActionExecutor.Instance.DeduplicateVillagersIfNeeded();
                Monitor.Log($"[DedupGuard] Scan complete. Removed {removed} duplicate villager instance(s).", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_restore_qi",
            "Restore Mister Qi to QiNutRoom if he is missing (Host only).",
            (_, _) =>
            {
                if (!Context.IsWorldReady || !Context.IsMainPlayer)
                {
                    Monitor.Log("[DedupGuard] Must be Host in an active world to restore Mister Qi.", LogLevel.Warn);
                    return;
                }
                NpcActionExecutor.Instance.EnsureMisterQiInNutRoom(out string qiReport);
                Monitor.Log($"[DedupGuard] {qiReport}", LogLevel.Info);
            });

    }

    private void RegisterTraceAndSpouseCommands(IModHelper helper)
    {
        helper.ConsoleCommands.Add("vb_warp_trace",
            "Forensic warp/teleport stack tracer. Usage: vb_warp_trace <on|off|npcName|dump|clear>",
            (_, args) =>
            {
                if (args.Length == 0)
                {
                    Monitor.Log(
                        $"[WarpTrace] Status: Enabled={WarpTracePatches.IsEnabled} | Filter={WarpTracePatches.FilterNpcName ?? "ALL"} | Buffered={WarpTracePatches.GetDump().Count}/50\n" +
                        "Usage: vb_warp_trace on | off | <npcName> | dump | clear",
                        LogLevel.Info);
                    return;
                }

                string sub = args[0].Trim();
                switch (sub.ToLowerInvariant())
                {
                    case "on":
                        WarpTracePatches.EnableAll();
                        Monitor.Log("[WarpTrace] Live warp & tile-jump tracing ENABLED for ALL NPCs.", LogLevel.Info);
                        break;
                    case "off":
                        WarpTracePatches.Disable();
                        Monitor.Log("[WarpTrace] Live warp tracing DISABLED (0 overhead).", LogLevel.Info);
                        break;
                    case "dump":
                        var entries = WarpTracePatches.GetDump();
                        Monitor.Log($"=== [WarpTrace] Buffer Dump ({entries.Count} entries) ===", LogLevel.Info);
                        if (entries.Count == 0)
                        {
                            Monitor.Log("(Buffer is empty. Run 'vb_warp_trace on' or 'vb_warp_trace <npcName>' first.)", LogLevel.Info);
                        }
                        else
                        {
                            for (int idx = 0; idx < entries.Count; idx++)
                                Monitor.Log($"#{idx + 1}: {entries[idx]}", LogLevel.Info);
                        }
                        break;
                    case "clear":
                        WarpTracePatches.Clear();
                        Monitor.Log("[WarpTrace] Circular trace buffer cleared.", LogLevel.Info);
                        break;
                    default:
                        WarpTracePatches.EnableForNpc(sub);
                        Monitor.Log($"[WarpTrace] Live warp tracing ENABLED filtered for NPC '{sub}'.", LogLevel.Info);
                        break;
                }
            });

        helper.ConsoleCommands.Add("vb_test_birthday",
            "Simulate today as the local farmer's birthday to test pass-by gifts, confetti, spouse cake, and picnic.",
            (_, _) =>
            {
                if (ValleyBuddies.Systems.PlayerBirthdayService.Instance.TryTestBirthday(out string report))
                    Monitor.Log($"[Birthday] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[Birthday] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_seasonal",
            "Trigger any of the 20 dynamic seasonal activities immediately. Usage: vb_test_seasonal [spring|summer|fall|winter] [1..5] [npcName]",
            (_, args) =>
            {
                string? season = args.Length > 0 ? args[0] : null;
                int? idx = (args.Length > 1 && int.TryParse(args[1], out int p)) ? p : null;
                string? npcName = args.Length > 2 ? args[2] : null;
                if (ValleyBuddies.Systems.LivingEvents.SeasonalActivitiesService.Instance.TryTriggerTestSeasonal(season, idx, npcName, out string report))
                    Monitor.Log($"[SeasonalActivities] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SeasonalActivities] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_music",
            "Trigger a musical villager performance with live pitch-modulated notes. Usage: vb_test_music [npcName]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.LivingTownPerformancesService.Instance.TryTriggerTestMusic(npcName, out string report))
                    Monitor.Log($"[TownPerformances] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[TownPerformances] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_world_reaction",
            "Trigger any Living World Reaction immediately. Usage: vb_test_world_reaction <hat|festival|milestone|saloon|lightning>",
            (_, args) =>
            {
                string? kind = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.TryTriggerTestReaction(kind, out string report))
                    Monitor.Log($"[WorldReactions] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[WorldReactions] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_qol",
            "Trigger any v6.1.0 Spark of Life immediately. Usage: vb_test_qol <birthday|pet|eat|shop>",
            (_, args) =>
            {
                string? kind = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.LivingEvents.ValleyWorldReactionsService.Instance.TryTriggerTestQoL(kind, out string report))
                    Monitor.Log($"[QoL] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[QoL] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_spouse_moment",
            "Trigger any v6.2.0 Marriage Heart Expansion moment immediately. Usage: vb_test_spouse_moment <anniversary|child|late|passed_out|lunchbox|fireplace|redecorate|workday_return>",
            (_, args) =>
            {
                string? kind = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.SpouseEmotionalMomentsService.Instance.TryTriggerTestMoment(kind, out string report))
                    Monitor.Log($"[SpouseMoments] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SpouseMoments] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_birthday_status",
            "Inspect whether today counts as the farmer's birthday, configured GMCM date, and Happy Birthday mod status.",
            (_, _) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    Monitor.Log($"[Birthday] Not in-game. Configured GMCM Birthday={_config.PlayerBirthdaySeason} {_config.PlayerBirthdayDay}", LogLevel.Info);
                    return;
                }
                Monitor.Log($"[Birthday] {ValleyBuddies.Systems.PlayerBirthdayService.Instance.GetBirthdayDiagnostics(Game1.player)}", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_set_birthday",
            "Set and save your farmer birthday in config.json. Usage: vb_set_birthday <spring|summer|fall|winter|none> <0..28>",
            (_, args) =>
            {
                if (args.Length < 2 || !int.TryParse(args[1], out int day) || day < 0 || day > 28)
                {
                    Monitor.Log("Usage: vb_set_birthday <spring|summer|fall|winter|none> <0..28>", LogLevel.Warn);
                    return;
                }
                string season = args[0].Trim().ToLowerInvariant();
                if (season is not ("spring" or "summer" or "fall" or "winter" or "none"))
                {
                    Monitor.Log($"Invalid season '{args[0]}'. Use spring, summer, fall, winter, or none.", LogLevel.Warn);
                    return;
                }
                _config.PlayerBirthdaySeason = season;
                _config.PlayerBirthdayDay = day;
                Helper.WriteConfig(_config);
                Monitor.Log($"[Birthday] Saved GMCM birthday in config.json: {season} {day}.", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_test_museum_gift",
            "Trigger a villager approaching with a genuine un-donated Museum item (bypasses cooldown & chance). Usage: vb_test_museum_gift [npcName]",
            (_, args) =>
            {
                string? npcName = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.MissingMuseumGiftService.Instance.TryTriggerTestMuseumGift(npcName, out string report))
                    Monitor.Log($"[MissingMuseumGifts] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[MissingMuseumGifts] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_journal",
            "Open the Companion Memory Journal UI. Usage: vb_journal [npcName]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    Monitor.Log("[Journal] Load a save first before opening the Companion Memory Journal.", LogLevel.Warn);
                    return;
                }
                string? focusNpc = args.Length > 0 ? string.Join(" ", args).Trim() : null;
                Game1.activeClickableMenu = new ValleyBuddies.Systems.CompanionJournalMenu(focusNpc);
                Monitor.Log(string.IsNullOrWhiteSpace(focusNpc)
                    ? "[Journal] Opened Companion Memory Journal."
                    : $"[Journal] Opened Companion Memory Journal focused on '{focusNpc}'.", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_test_umbrella",
            "Toggle forced rain umbrella preview on companions even in sunny weather. Usage: vb_test_umbrella [on|off|auto]",
            (_, args) =>
            {
                if (!Context.IsWorldReady)
                {
                    Monitor.Log("[Umbrella] Load a save first to preview companion umbrellas in the world.", LogLevel.Warn);
                    return;
                }

                string modeArg = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "toggle";
                var svc = ValleyBuddies.Systems.CompanionUmbrellaService.Instance;
                var nextMode = modeArg switch
                {
                    "on" or "true" or "1" => ValleyBuddies.Systems.CompanionUmbrellaService.UmbrellaPreviewMode.ForceOn,
                    "off" or "false" or "0" => ValleyBuddies.Systems.CompanionUmbrellaService.UmbrellaPreviewMode.ForceOff,
                    "auto" => ValleyBuddies.Systems.CompanionUmbrellaService.UmbrellaPreviewMode.Auto,
                    _ => svc.ForcePreviewMode
                        ? ValleyBuddies.Systems.CompanionUmbrellaService.UmbrellaPreviewMode.Auto
                        : ValleyBuddies.Systems.CompanionUmbrellaService.UmbrellaPreviewMode.ForceOn
                };
                svc.SetPreviewMode(nextMode);
                Monitor.Log($"[Umbrella] Preview mode set to '{nextMode}' (Config EnableCompanionUmbrellas={_config.EnableCompanionUmbrellas}).", LogLevel.Info);
            });

    }

    private void RegisterGiftAndLetterCommands(IModHelper helper)
    {
        helper.ConsoleCommands.Add("vb_test_gift_react",
            "Immediately trigger a companion reaction to gifting another villager. Usage: vb_test_gift_react [companionName] [recipientName]",
            (_, args) =>
            {
                string? compName = args.Length > 0 ? args[0] : null;
                string? recName = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.CompanionGiftReactionService.Instance.TryTriggerTestGiftReaction(compName, recName, out string report))
                    Monitor.Log($"[GiftReaction] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[GiftReaction] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_stats",
            "Print persistent Companion Memory Journal statistics. Usage: vb_stats [npcName]",
            (_, args) =>
            {
                if (!Context.IsWorldReady)
                {
                    Monitor.Log("[Stats] Load a save first to inspect Companion Journal statistics.", LogLevel.Warn);
                    return;
                }

                if (args.Length > 0)
                {
                    string target = string.Join(" ", args).Trim();
                    var rec = _memory.GetStats(target);
                    if (rec == null)
                    {
                        Monitor.Log($"[Stats] No recorded journal statistics yet for '{target}'.", LogLevel.Info);
                        return;
                    }
                    Monitor.Log(
                        $"[Stats] {target}: DaysTogether={rec.DaysTogether}, Outings={rec.OutingsCount}, Picnics={rec.PicnicsCount}, " +
                        $"MineFloors={rec.MineFloorsExplored}, FarmTasks={rec.FarmTasksHelped}, GiftsWitnessed={rec.GiftsWitnessed}, " +
                        $"LastPlace='{rec.LastPlace}{rec.LastLocationName}', LastDay={rec.LastDay}.",
                        LogLevel.Info);
                    return;
                }

                var all = _memory.GetAllStatsSnapshot();
                if (all.Count == 0)
                {
                    Monitor.Log("[Stats] No companion statistics recorded in this save yet.", LogLevel.Info);
                    return;
                }

                all.Sort((a, b) =>
                {
                    int scoreA = a.Stats.DaysTogether * 10 + a.Stats.OutingsCount * 5 + a.Stats.PicnicsCount * 5 + a.Stats.FarmTasksHelped + a.Stats.MineFloorsExplored;
                    int scoreB = b.Stats.DaysTogether * 10 + b.Stats.OutingsCount * 5 + b.Stats.PicnicsCount * 5 + b.Stats.FarmTasksHelped + b.Stats.MineFloorsExplored;
                    return scoreB.CompareTo(scoreA);
                });

                int count = Math.Min(10, all.Count);
                Monitor.Log($"[Stats] Top {count} Companion Journal records (of {all.Count} tracked):", LogLevel.Info);
                for (int i = 0; i < count; i++)
                {
                    var (name, r) = all[i];
                    Monitor.Log(
                        $"  {i + 1,2}. {name}: Days={r.DaysTogether}, Outings={r.OutingsCount}, Picnics={r.PicnicsCount}, " +
                        $"Mines={r.MineFloorsExplored}, Farm={r.FarmTasksHelped}, Gifts={r.GiftsWitnessed} (day {r.LastDay})",
                        LogLevel.Info);
                }
            });

        helper.ConsoleCommands.Add("vb_test_spouse_fun",
            "Immediately trigger one of the 8 v6.5.0 playful spouse/roommate moments without consuming cooldowns. Usage: vb_test_spouse_fun <blanket|quirk|prank|hint|injured|date_night|pet_talk|season_debate> [npcName]",
            (_, args) =>
            {
                string? kind = args.Length > 0 ? args[0] : null;
                string? npcName = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.SpousePlayfulLifeService.Instance.TryTriggerTestFun(kind, npcName, out string report))
                    Monitor.Log($"[SpousePlayful] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SpousePlayful] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_dialogue_audit",
            "Print live RAM inventory of all loaded narrative banks (Banter, Trios, Pools, WorkPools, Chatter, Greetings, Vignettes, Cutscenes, Voices).",
            (_, _) =>
            {
                var banter = ValleyBuddies.Systems.AmbientTownBanterService.Instance;
                var chatter = ValleyBuddies.Systems.CharacterAmbientChatterService.Instance;
                var greetings = ValleyBuddies.Systems.PassByGreetingService.Instance;
                var vignettes = ValleyBuddies.Systems.LivingTownVignetteService.Instance;
                var cutscenes = ValleyBuddies.Systems.LivingEvents.AmbientCutsceneDirectorService.Instance;
                var voices = ValleyBuddies.Systems.LivingEvents.CharacterVoicePackService.Instance;

                Monitor.Log("========== VALLEY BUDDIES — LIVE NARRATIVE RAM AUDIT ==========", LogLevel.Info);
                Monitor.Log($"  Pares Banter:      {banter.LoadedPairsCount} pairs (Vanilla={banter.VanillaLoadedPairs}, SVE={banter.SveLoadedPairs}, Custom={banter.CustomLoadedPairs}) | Total convos={banter.LoadedConversationsCount}, turns={banter.LoadedTurnsCount}", LogLevel.Info);
                Monitor.Log($"  Trios Banter:      {banter.LoadedGroupsCount} named trios | Group convos={banter.LoadedGroupConversationsCount} | Group pools={banter.LoadedGroupPoolsCount}", LogLevel.Info);
                Monitor.Log($"  Pools:             {banter.LoadedPoolCount} pools | {banter.LoadedPoolConversationsCount} conversations", LogLevel.Info);
                Monitor.Log($"  WorkPools:         {banter.LoadedWorkPoolCount} pair pools + {banter.LoadedWorkGroupPoolsCount} group pools | {banter.LoadedWorkConversationsCount} work conversations", LogLevel.Info);
                Monitor.Log($"  CharacterChatter:  {chatter.LoadedCharacterCount} characters (Vanilla={chatter.VanillaCharactersLoaded}, SVE={chatter.SveCharactersLoaded}, Custom={chatter.CustomCharactersLoaded}) + {chatter.LoadedArchetypeCount} archetypes | {chatter.TotalLinesLoaded} lines", LogLevel.Info);
                Monitor.Log($"  Greetings:         {greetings.LoadedCharacterCount} characters + {greetings.LoadedArchetypeCount} archetypes | {greetings.LoadedTotalLines} lines", LogLevel.Info);
                Monitor.Log($"  Vignettes:         {vignettes.LoadedVignetteCount} staged vignettes", LogLevel.Info);
                Monitor.Log($"  AmbientCutscenes:  {cutscenes.LoadedSceneCount} scenes | {cutscenes.LoadedScriptCount} scripts", LogLevel.Info);
                Monitor.Log($"  Voices:            {voices.TotalLoadedCount} voices (Vanilla={voices.VanillaLoadedCount}, SVE={voices.SveLoadedCount}, Custom={voices.CustomLoadedCount})", LogLevel.Info);
                Monitor.Log("===============================================================", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_test_date",
            "Immediately start a player-initiated date/outing with the active or specified companion. Usage: vb_test_date [npcName] [destination]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    Monitor.Log("[Date] Load a save first.", LogLevel.Warn);
                    return;
                }

                NPC? targetNpc = null;
                string? destArg = null;

                if (args.Length >= 1 && !string.IsNullOrWhiteSpace(args[0]))
                {
                    targetNpc = Game1.getCharacterFromName(args[0].Trim());
                    if (targetNpc != null)
                    {
                        destArg = args.Length >= 2 ? args[1] : null;
                    }
                    else
                    {
                        // Allow shorthand: vb_test_date Beach (when active companion exists)
                        destArg = args[0];
                    }
                }

                if (targetNpc == null)
                {
                    var activeNames = NpcActionExecutor.Instance.GetActiveCompanionNames();
                    if (activeNames.Count > 0)
                        targetNpc = Game1.getCharacterFromName(activeNames[0]);
                    else if (!string.IsNullOrWhiteSpace(Game1.player.spouse))
                        targetNpc = Game1.getCharacterFromName(Game1.player.spouse);
                }

                if (targetNpc == null)
                {
                    Monitor.Log("[Date] No active companion or matching NPC found. Usage: vb_test_date [npcName] [destination]", LogLevel.Warn);
                    return;
                }

                if (string.IsNullOrWhiteSpace(destArg))
                {
                    var openDests = ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.GetCurrentlyOpenDateDestinations(targetNpc);
                    destArg = openDests.Count > 0 ? openDests[0].MapName : "Town";
                }

                if (ValleyBuddies.Systems.LivingEvents.NpcOutingInvitationService.Instance.StartPlayerInitiatedDate(targetNpc, Game1.player, destArg, out string status))
                    Monitor.Log($"[Date] {status}", LogLevel.Info);
                else
                    Monitor.Log($"[Date] {status}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_backpack",
            "Open the 6-slot volatile temporary backpack for the active or specified companion. Usage: vb_backpack [npcName]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    Monitor.Log("[Backpack] Load a save first.", LogLevel.Warn);
                    return;
                }

                NPC? targetNpc = null;
                if (args.Length >= 1 && !string.IsNullOrWhiteSpace(args[0]))
                {
                    targetNpc = Game1.getCharacterFromName(args[0].Trim());
                }
                else
                {
                    var activeNames = NpcActionExecutor.Instance.GetActiveCompanionNames();
                    if (activeNames.Count > 0)
                        targetNpc = Game1.getCharacterFromName(activeNames[0]);
                    else if (!string.IsNullOrWhiteSpace(Game1.player.spouse))
                        targetNpc = Game1.getCharacterFromName(Game1.player.spouse);
                }

                if (targetNpc == null)
                {
                    Monitor.Log("[Backpack] No active companion or matching NPC found. Usage: vb_backpack [npcName]", LogLevel.Warn);
                    return;
                }

                if (ValleyBuddies.Systems.CompanionBackpackService.Instance.OpenBackpack(targetNpc, Game1.player))
                    Monitor.Log($"[Backpack] Opened temporary 6-slot backpack for {targetNpc.Name}.", LogLevel.Info);
                else
                    Monitor.Log($"[Backpack] Could not open backpack for {targetNpc.Name} (check EnableCompanionBackpack config).", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_love_letter",
            "Immediately schedule a spontaneous love/friendship letter for tomorrow's mailbox. Usage: vb_test_love_letter [npcName]",
            (_, args) =>
            {
                string? npcArg = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.SpontaneousLetterService.Instance.TryQueueTestLetter(npcArg, out string report))
                    Monitor.Log($"[SpontaneousLetters] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SpontaneousLetters] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_spouse_cutscene",
            "Immediately trigger one of the 6 weekly marriage cutscenes without consuming cooldowns. Usage: vb_test_spouse_cutscene <lazy_morning|cooking_together|rainy_evening|porch_stars|wedding_memory|season_dreams|random>",
            (_, args) =>
            {
                string? sceneArg = args.Length > 0 ? args[0] : "random";
                if (ValleyBuddies.Systems.SpouseCinematicService.Instance.TryTriggerTestCutscene(sceneArg, out string report))
                    Monitor.Log($"[SpouseCinematics] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SpouseCinematics] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_jealousy",
            "Test any phase of the Jealousy & Reconciliation system immediately without consuming weekly cooldowns. Usage: vb_test_jealousy <gift|outing|caught|cutscene|pout|reconcile|third_party>",
            (_, args) =>
            {
                string? modeArg = args.Length > 0 ? args[0] : "cutscene";
                if (ValleyBuddies.Systems.SpouseJealousyService.Instance.TryTriggerTestJealousy(modeArg, out string report))
                    Monitor.Log($"[SpouseJealousy] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SpouseJealousy] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_gossip",
            "Trigger an immediate Living Valley Gossip event with nearby villagers without consuming daily caps or SaveData. Usage: vb_test_gossip [solo|pair] [jealousy|date|public_gift|anniversary|sleepover|birthday]",
            (_, args) =>
            {
                string? modeArg = args.Length > 0 ? args[0] : "auto";
                string? kindArg = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.ValleyGossipService.Instance.TryTriggerTestGossip(modeArg, kindArg, out string report))
                    Monitor.Log($"[ValleyGossip] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[ValleyGossip] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_household",
            "Trigger an immediate Shared Household chore-split huddle or banter without consuming daily limits. Usage: vb_test_household [chore_split|harmony|rivalry]",
            (_, args) =>
            {
                string? modeArg = args.Length > 0 ? args[0] : "chore_split";
                if (ValleyBuddies.Systems.SharedHouseholdService.Instance.TryTriggerTestHousehold(modeArg, out string report))
                    Monitor.Log($"[SharedHousehold] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SharedHousehold] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_test_social_circle",
            "Trigger an immediate Social Circle relative/friend reaction without consuming daily limits. Usage: vb_test_social_circle [jealousy|date|shared_home|married|dating]",
            (_, args) =>
            {
                string? ctxArg = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.SocialCircleIntelligenceService.Instance.TryTriggerTestSocialCircle(ctxArg, out string report))
                    Monitor.Log($"[SocialCircle] {report}", LogLevel.Info);
                else
                    Monitor.Log($"[SocialCircle] {report}", LogLevel.Warn);
            });

    }

    private void RegisterModuleCommands(IModHelper helper)
    {
        ValleyBuddies.Systems.GrownChildren.GrownChildConsoleCommands.Register(helper, Monitor);
        ValleyBuddies.Systems.Crafts.CraftsModule.Register(helper, Monitor);
        ValleyBuddies.Systems.GrownChildren.Town.GrownChildTownModule.Register(helper, Monitor);
        ValleyBuddies.Systems.GrownChildren.Legacy.GrownChildLegacyModule.Register(helper, Monitor);
        ValleyBuddies.Systems.CaveRescueModule.Register(helper, Monitor);
        ValleyBuddies.Systems.TownLife.TownLifeModule.Register(helper, Monitor);
        ValleyBuddies.Systems.Keepsakes.KeepsakesModule.Register(helper, Monitor);
    }

    // ──────────────────── GMCM registration ──────────────────────

    private static KeybindList SafeParseKeybind(string? raw, string fallback)
    {
        try
        {
            return KeybindList.Parse(string.IsNullOrWhiteSpace(raw) ? fallback : raw);
        }
        catch
        {
            return KeybindList.Parse(fallback);
        }
    }

    /// <summary>
    /// Applies the language override to I18n/AssetLocalizationService and, only when the effective
    /// language actually changed, invalidates the AssetRequested-baked game data that embeds translated
    /// text (Robin's cottage names, letters, grown-child character data) so it re-bakes in the new language.
    /// Local cache invalidation only; no world mutation, safe for farmhands.
    /// </summary>
    private void ApplyLanguageOverrideLive(string? languageOverride, string previousActiveLanguage)
    {
        Utilities.I18n.SetLanguageOverride(languageOverride);
        string currentActiveLanguage = Utilities.I18n.GetActiveLanguageCode();
        if (string.Equals(previousActiveLanguage, currentActiveLanguage, StringComparison.Ordinal))
            return;

        if (Helper?.GameContent == null)
            return;

        try
        {
            Helper.GameContent.InvalidateCache("Data/Buildings");
            ValleyBuddies.Systems.GrownChildren.GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
            // The mail is cached under a localized name (Data/mail.es-ES...), which the plain key does not match.
            Helper.GameContent.InvalidateCache(static asset => asset.NameWithoutLocale.IsEquivalentTo("Data/Mail"));
            Helper.GameContent.InvalidateCache("Data/Characters");
            if (Context.IsWorldReady)
                ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance.InvalidateAllGrownChildAssets();
            Monitor.Log($"[I18n] Language changed {previousActiveLanguage} -> {currentActiveLanguage}; localized game data invalidated.", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            Monitor.Log($"[I18n] Failed to invalidate localized game data after language change: {ex.Message}", LogLevel.Warn);
        }
    }

    private void ApplyQuickProfilePresetIfSelected()
    {
        string preset = (_config.QuickProfilePreset ?? "Custom").Trim();
        if (preset.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            return;

        if (preset.Equals("FullLivingWorld", StringComparison.OrdinalIgnoreCase))
        {
            _config.EnableAmbientTownConversations = true;
            _config.EnableGroupTownConversations = true;
            _config.EnableCharacterAmbientChatter = true;
            _config.EnablePassByGreetings = true;
            _config.EnableLivingTownVignettes = true;
            _config.EnableValleyGossip = true;
            _config.ValleyGossipFrequency = "Balanced";
            _config.EnableSocialCircleReactions = true;
            _config.EnableAmbientCutscenes = true;
            _config.EnableSeasonalActivities = true;
            _config.EnableTownMusicalPerformances = true;
            _config.EnableLivingWorldReactions = true;
            _config.EnableMissingMuseumGifts = true;
            _config.EnableSpontaneousVisits = true;
            _config.EnableNpcOutingInvitations = true;
            _config.EnableCinematicOutings = true;
            _config.EnableLivingMicroEvents = true;
            _config.EnableToolVisualOverlays = true;
            _config.EnableOfflineGroupBanter = true;
            _config.EnableEasterEggs = true;
            _config.EnableFourthWallEasterEggs = true;
            _config.ShowCompanionRadarArrow = true;
            _config.EnableCompanionUmbrellas = true;
            _config.EnableOtherNpcGiftReactions = true;
            _config.EnableSpousePlayfulMoments = true;
            _config.EnableSpouseCutscenes = true;
            _config.SpouseCinematicCooldownDays = 7;
            _config.EnableJealousySystem = true;
            _config.JealousyCooldownDays = 7;
            _config.JealousyIntensity = "Balanced";
            _config.PolyamoryNoCoSpouseJealousy = true;
            _config.EnableJealousyThirdPartyReactions = true;
            _config.EnableSharedHouseholdLife = true;
            _config.EnableSharedHouseholdChoreSplit = true;
            _config.SharedHouseholdDynamic = "Harmony";
            _config.EnableCompanionBackpack = true;
            _config.EnableSpontaneousLetters = true;
            _config.EnableMorningValleySummary = true;
            _config.QuietPhotoMode = false;
        }
        else if (preset.Equals("CompanionOnly", StringComparison.OrdinalIgnoreCase))
        {
            _config.EnableAmbientTownConversations = false;
            _config.EnableGroupTownConversations = false;
            _config.EnableCharacterAmbientChatter = false;
            _config.EnablePassByGreetings = false;
            _config.EnableLivingTownVignettes = false;
            _config.EnableValleyGossip = true;
            _config.ValleyGossipFrequency = "Low";
            _config.EnableSocialCircleReactions = true;
            _config.EnableAmbientCutscenes = false;
            _config.EnableSeasonalActivities = false;
            _config.EnableTownMusicalPerformances = false;
            _config.EnableLivingWorldReactions = false;
            _config.EnableMissingMuseumGifts = false;
            _config.EnableSpontaneousVisits = false;
            _config.EnableNpcOutingInvitations = false;
            _config.EnableCinematicOutings = false;
            _config.EnableLivingMicroEvents = false;
            _config.EnableCompanionUmbrellas = true;
            _config.EnableOtherNpcGiftReactions = true;
            _config.EnableSpousePlayfulMoments = true;
            _config.EnableSpouseCutscenes = true;
            _config.SpouseCinematicCooldownDays = 7;
            _config.EnableJealousySystem = true;
            _config.JealousyCooldownDays = 7;
            _config.JealousyIntensity = "Playful";
            _config.PolyamoryNoCoSpouseJealousy = true;
            _config.EnableJealousyThirdPartyReactions = true;
            _config.EnableSharedHouseholdLife = true;
            _config.EnableSharedHouseholdChoreSplit = true;
            _config.SharedHouseholdDynamic = "Harmony";
            _config.EnableCompanionBackpack = true;
            _config.EnableSpontaneousLetters = false;
            _config.EnableMorningValleySummary = true;
        }
        else if (preset.Equals("MinimalFps", StringComparison.OrdinalIgnoreCase))
        {
            _config.EnableAmbientTownConversations = false;
            _config.EnableGroupTownConversations = false;
            _config.EnableCharacterAmbientChatter = false;
            _config.EnablePassByGreetings = false;
            _config.EnableLivingTownVignettes = false;
            _config.EnableValleyGossip = false;
            _config.ValleyGossipFrequency = "Low";
            _config.EnableSocialCircleReactions = false;
            _config.EnableAmbientCutscenes = false;
            _config.EnableSeasonalActivities = false;
            _config.EnableTownMusicalPerformances = false;
            _config.EnableLivingWorldReactions = false;
            _config.EnableMissingMuseumGifts = false;
            _config.EnableSpontaneousVisits = false;
            _config.EnableNpcOutingInvitations = false;
            _config.EnableCinematicOutings = false;
            _config.EnableLivingMicroEvents = false;
            _config.EnableToolVisualOverlays = false;
            _config.EnableOfflineGroupBanter = false;
            _config.EnableEasterEggs = false;
            _config.EnableFourthWallEasterEggs = false;
            _config.ShowCompanionRadarArrow = false;
            _config.EnableCompanionUmbrellas = false;
            _config.EnableOtherNpcGiftReactions = false;
            _config.EnableSpousePlayfulMoments = false;
            _config.EnableSpouseCutscenes = false;
            _config.SpouseCinematicCooldownDays = 7;
            _config.EnableJealousySystem = false;
            _config.JealousyCooldownDays = 7;
            _config.JealousyIntensity = "Balanced";
            _config.PolyamoryNoCoSpouseJealousy = true;
            _config.EnableJealousyThirdPartyReactions = false;
            _config.EnableSharedHouseholdLife = false;
            _config.EnableSharedHouseholdChoreSplit = false;
            _config.SharedHouseholdDynamic = "Harmony";
            _config.EnableCompanionBackpack = false;
            _config.EnableSpontaneousLetters = false;
            _config.EnableMorningValleySummary = false;
        }

        // S-11: the selector returns to "Custom" right after, so leave a visible trace of what the profile switched
        Monitor.Log(
            $"[Config] Quick profile '{preset}' applied; the selector returns to 'Custom'. Villager chatter and Saloon atmosphere: {(_config.EnableCharacterAmbientChatter ? "on" : "off")}, "
            + $"living town conversations (incl. Saloon duos / trios): {(_config.EnableAmbientTownConversations ? "on" : "off")}.",
            LogLevel.Info);
        _config.QuickProfilePreset = "Custom";
    }

    private void RegisterGmcm()
    {
        try
        {
            var gmcm = RoomyConfigMenu.Around(Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu"));
            if (gmcm == null) return;

            gmcm.Register(ModManifest,
                reset: () =>
                {
                    string langBeforeReset = Utilities.I18n.GetActiveLanguageCode();
                    _config.ResetToDefaults();
                    TogetherOptions.ResetToDefaults();
                    TogetherPage.WasReset();
                    ApplyLanguageOverrideLive(_config.LanguageOverride, langBeforeReset);
                    ValleyBuddies.Bridge.TextAboveHeadPatches.ClearLayoutCache();
                },
                save:  () =>
                {
                    string langBeforeSave = Utilities.I18n.GetActiveLanguageCode();
                    ApplyQuickProfilePresetIfSelected();
                    Helper.WriteConfig(_config);
                    TogetherOptions.Save();
                    Systems.TogetherModule.OptionsChanged();
                    ApplyLanguageOverrideLive(_config.LanguageOverride, langBeforeSave);
                    ValleyBuddies.Bridge.TextAboveHeadPatches.ClearLayoutCache();
                    NpcActionExecutor.Instance.ApplyLiveConfigChanges(_config);
                    if (_active) ApplyConversationBridgeMode();
                });

            // ════════════════════════════════════════════════════════════════
            // PÁGINA PRINCIPAL: MODO + PANEL RÁPIDO + NAVEGACIÓN MODULAR
            // ════════════════════════════════════════════════════════════════
            gmcm.AddSectionTitle(
                ModManifest,
                () => Utilities.I18n.Get("config.main.section.general.title"),
                () => Utilities.I18n.Get("config.main.section.general.tooltip")
            );
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableMod,
                setValue: v => _config.EnableMod = v,
                name: () => Utilities.I18n.Get("config.EnableMod.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableMod.desc"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => Utilities.I18n.NormalizeLanguageCode(_config.LanguageOverride, allowAuto: true),
                setValue: v =>
                {
                    string langBeforeChange = Utilities.I18n.GetActiveLanguageCode();
                    string normalized = Utilities.I18n.NormalizeLanguageCode(v, allowAuto: true);
                    _config.LanguageOverride = normalized;
                    ApplyLanguageOverrideLive(normalized, langBeforeChange);
                },
                name: () => Utilities.I18n.Get("config.language_override.name"),
                tooltip: () => Utilities.I18n.Get("config.language_override.desc"),
                allowedValues: Utilities.I18n.Choices(),
                formatAllowedValue: v => v switch
                {
                    "auto" => Utilities.I18n.Get("config.language_override.auto"),
                    "en" => "English",
                    "es" => "Español",
                    "zh" => "Chinese (ZH)",
                    "pt" => "Português",
                    "ru" => "Russian (RU)",
                    "de" => "Deutsch",
                    "fr" => "Français",
                    "it" => "Italiano",
                    "ja" => "Japanese (JA)",
                    "ko" => "Korean (KO)",
                    _ => $"{Utilities.I18n.EnglishNameOf(v)} ({v.ToUpperInvariant()})"
                });
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.QuickProfilePreset,
                setValue: v => _config.QuickProfilePreset = v,
                name: () => Utilities.I18n.Get("config.QuickProfilePreset.label"),
                tooltip: () => Utilities.I18n.Get("config.QuickProfilePreset.desc"),
                allowedValues: new[] { "Custom", "FullLivingWorld", "CompanionOnly", "MinimalFps" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.QuickProfilePreset.{v}"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ForceOfflineMode,
                setValue: v => _config.ForceOfflineMode = v,
                name: () => Utilities.I18n.Get("config.offline.force_offline.name"),
                tooltip: () => Utilities.I18n.Get("config.offline.force_offline.tooltip"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnablePostDialogueInvitePrompt,
                setValue: v => _config.EnablePostDialogueInvitePrompt = v,
                name: () => Utilities.I18n.Get("config.offline.post_dialogue_invite.name"),
                tooltip: () => Utilities.I18n.Get("config.offline.post_dialogue_invite.tooltip"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.OfflineCompanionMenuKey,
                setValue: v => _config.OfflineCompanionMenuKey = v,
                name: () => Utilities.I18n.Get("config.offline.hotkey.name"),
                tooltip: () => Utilities.I18n.Get("config.offline.hotkey.tooltip"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => string.IsNullOrWhiteSpace(_config.DismissKey) ? new KeybindList() : SafeParseKeybind(_config.DismissKey, "End"),
                setValue: v => _config.DismissKey = v.IsBound ? v.Keybinds[0].Buttons[0].ToString() : string.Empty,
                name: () => Utilities.I18n.Get("config.DismissKey.label"),
                tooltip: () => Utilities.I18n.Get("config.DismissKey.desc"));

            TogetherPage.AddFirst(gmcm, Helper.ModRegistry.GetApi<IConfigStageApi>("spacechase0.GenericModConfigMenu"), ModManifest);

            gmcm.AddSectionTitle(
                ModManifest,
                () => Utilities.I18n.Get("config.main.section.pages.title"),
                () => Utilities.I18n.Get("config.main.section.pages.tooltip")
            );
            TogetherPage.AddLink(gmcm, ModManifest);
            gmcm.AddPageLink(ModManifest, "page_immersion",
                text: () => Utilities.I18n.Get("config.page.immersion.link"),
                tooltip: () => Utilities.I18n.Get("config.page.immersion.tooltip"));
            gmcm.AddPageLink(ModManifest, "page_spouse",
                text: () => Utilities.I18n.Get("config.page.spouse.link"),
                tooltip: () => Utilities.I18n.Get("config.page.spouse.tooltip"));
            gmcm.AddPageLink(ModManifest, "page_hangouts",
                text: () => Utilities.I18n.Get("config.page.hangouts.link"),
                tooltip: () => Utilities.I18n.Get("config.page.hangouts.tooltip"));
            gmcm.AddPageLink(ModManifest, "page_farm_combat",
                text: () => Utilities.I18n.Get("config.page.farm_combat.link"),
                tooltip: () => Utilities.I18n.Get("config.page.farm_combat.tooltip"));
            gmcm.AddPageLink(ModManifest, "page_advanced",
                text: () => Utilities.I18n.Get("config.page.advanced.link"),
                tooltip: () => Utilities.I18n.Get("config.page.advanced.tooltip"));

            // ════════════════════════════════════════════════════════════════
            // SUBPÁGINA 1: INMERSIÓN, BURBUJAS Y MICRO-EVENTOS
            // ════════════════════════════════════════════════════════════════
            gmcm.AddPage(ModManifest, "page_immersion", () => Utilities.I18n.Get("config.page.immersion.title"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.bubbles"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.BubbleTextScale,
                setValue: v => _config.BubbleTextScale = v,
                name: () => Utilities.I18n.Get("config.BubbleTextScale.label"),
                tooltip: () => Utilities.I18n.Get("config.BubbleTextScale.desc"),
                min: 0.70f,
                max: 1.00f,
                interval: 0.05f,
                formatValue: v => $"{Math.Round(v * 100):0}%");
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.BubbleMaxWidthPx,
                setValue: v => _config.BubbleMaxWidthPx = v,
                name: () => Utilities.I18n.Get("config.BubbleMaxWidthPx.label"),
                tooltip: () => Utilities.I18n.Get("config.BubbleMaxWidthPx.desc"),
                min: 140,
                max: 360,
                interval: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.BubbleDurationMultiplier,
                setValue: v => _config.BubbleDurationMultiplier = v,
                name: () => Utilities.I18n.Get("config.BubbleDurationMultiplier.label"),
                tooltip: () => Utilities.I18n.Get("config.BubbleDurationMultiplier.desc"),
                min: 0.8f,
                max: 2.0f,
                interval: 0.1f);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.BubbleOpacityPercent,
                setValue: v => _config.BubbleOpacityPercent = v,
                name: () => Utilities.I18n.Get("config.BubbleOpacityPercent.label"),
                tooltip: () => Utilities.I18n.Get("config.BubbleOpacityPercent.desc"),
                min: 30,
                max: 100,
                interval: 5,
                formatValue: v => $"{v}%");
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.BubbleDisplayMode,
                setValue: v => _config.BubbleDisplayMode = v,
                name: () => Utilities.I18n.Get("config.BubbleDisplayMode.label"),
                tooltip: () => Utilities.I18n.Get("config.BubbleDisplayMode.desc"),
                allowedValues: new[] { "OverheadAndChat", "OverheadOnly", "ChatOnly" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.BubbleDisplayMode.{v.ToLowerInvariant()}"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.BubbleStyle,
                setValue: v => _config.BubbleStyle = v,
                name: () => Utilities.I18n.Get("config.BubbleStyle.label"),
                tooltip: () => Utilities.I18n.Get("config.BubbleStyle.desc"),
                allowedValues: new[] { "Parchment", "VanillaCloud" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.BubbleStyle.{v.ToLowerInvariant()}"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ShowHudMessages,
                setValue: v => _config.ShowHudMessages = v,
                name: () => Utilities.I18n.Get("config.ShowHudMessages.label"),
                tooltip: () => Utilities.I18n.Get("config.ShowHudMessages.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableToolVisualOverlays,
                setValue: v => _config.EnableToolVisualOverlays = v,
                name: () => Utilities.I18n.Get("config.tool_overlays.label"),
                tooltip: () => Utilities.I18n.Get("config.tool_overlays.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCompanionUmbrellas,
                setValue: v => _config.EnableCompanionUmbrellas = v,
                name: () => Utilities.I18n.Get("config.EnableCompanionUmbrellas.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCompanionUmbrellas.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.living_immersion"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableLivingMicroEvents,
                setValue: v => _config.EnableLivingMicroEvents = v,
                name: () => Utilities.I18n.Get("config.EnableLivingMicroEvents.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableLivingMicroEvents.desc"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.LivingPacingPreset,
                setValue: v => _config.LivingPacingPreset = v,
                name: () => Utilities.I18n.Get("config.LivingPacingPreset.label"),
                tooltip: () => Utilities.I18n.Get("config.LivingPacingPreset.desc"),
                allowedValues: new[] { "Relaxed", "Balanced", "Lively" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.LivingPacingPreset.{v.ToLowerInvariant()}"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.AmbientBubbleMinGapSeconds,
                setValue: v => _config.AmbientBubbleMinGapSeconds = v,
                name: () => Utilities.I18n.Get("config.AmbientBubbleMinGapSeconds.label"),
                tooltip: () => Utilities.I18n.Get("config.AmbientBubbleMinGapSeconds.desc"),
                min: 5,
                max: 45,
                interval: 1,
                formatValue: v => $"{v}s");
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MicroEventFrequencyPercent,
                setValue: v => _config.MicroEventFrequencyPercent = v,
                name: () => Utilities.I18n.Get("config.MicroEventFrequencyPercent.label"),
                tooltip: () => Utilities.I18n.Get("config.MicroEventFrequencyPercent.desc"),
                min: 25,
                max: 200,
                interval: 25,
                formatValue: v => $"{v}%");
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableEasterEggs,
                setValue: v => _config.EnableEasterEggs = v,
                name: () => Utilities.I18n.Get("config.EnableEasterEggs.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableEasterEggs.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableFourthWallEasterEggs,
                setValue: v => _config.EnableFourthWallEasterEggs = v,
                name: () => Utilities.I18n.Get("gmcm.enable_fourth_wall_easter_eggs.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.enable_fourth_wall_easter_eggs.tooltip"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCompanionTenderMoments,
                setValue: v => _config.EnableCompanionTenderMoments = v,
                name: () => Utilities.I18n.Get("config.companion_tender.label"),
                tooltip: () => Utilities.I18n.Get("config.companion_tender.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableRareFindReactions,
                setValue: v => _config.EnableRareFindReactions = v,
                name: () => Utilities.I18n.Get("config.EnableRareFindReactions.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableRareFindReactions.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableOtherNpcGiftReactions,
                setValue: v => _config.EnableOtherNpcGiftReactions = v,
                name: () => Utilities.I18n.Get("config.EnableOtherNpcGiftReactions.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableOtherNpcGiftReactions.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSeasonalActivities,
                setValue: v => _config.EnableSeasonalActivities = v,
                name: () => Utilities.I18n.Get("config.EnableSeasonalActivities.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSeasonalActivities.desc"));

            // ════════════════════════════════════════════════════════════════
            // SUBPÁGINA 2: HOGAR, CÓNYUGES Y PIJAMADAS
            // ════════════════════════════════════════════════════════════════
            gmcm.AddPage(ModManifest, "page_spouse", () => Utilities.I18n.Get("config.page.spouse.title"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.home_heart"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseLivingHome,
                setValue: v => _config.EnableSpouseLivingHome = v,
                name: () => Utilities.I18n.Get("config.spouse_living_home.label"),
                tooltip: () => Utilities.I18n.Get("config.spouse_living_home.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseMorningKiss,
                setValue: v => _config.EnableSpouseMorningKiss = v,
                name: () => Utilities.I18n.Get("config.spouse_morning_kiss.label"),
                tooltip: () => Utilities.I18n.Get("config.spouse_morning_kiss.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseMorningBreakfast,
                setValue: v => _config.EnableSpouseMorningBreakfast = v,
                name: () => Utilities.I18n.Get("config.spouse_breakfast.label"),
                tooltip: () => Utilities.I18n.Get("config.spouse_breakfast.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseFarmChores,
                setValue: v => _config.EnableSpouseFarmChores = v,
                name: () => Utilities.I18n.Get("config.spouse_chores.label"),
                tooltip: () => Utilities.I18n.Get("config.spouse_chores.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseAutoHarvest,
                setValue: v => _config.EnableSpouseAutoHarvest = v,
                name: () => Utilities.I18n.Get("config.spouse_harvest.label"),
                tooltip: () => Utilities.I18n.Get("config.spouse_harvest.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseSurpriseDates,
                setValue: v => _config.EnableSpouseSurpriseDates = v,
                name: () => Utilities.I18n.Get("config.EnableSpouseSurpriseDates.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSpouseSurpriseDates.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseEmotionalMoments,
                setValue: v => _config.EnableSpouseEmotionalMoments = v,
                name: () => Utilities.I18n.Get("config.EnableSpouseEmotionalMoments.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSpouseEmotionalMoments.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpousePlayfulMoments,
                setValue: v => _config.EnableSpousePlayfulMoments = v,
                name: () => Utilities.I18n.Get("config.EnableSpousePlayfulMoments.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSpousePlayfulMoments.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpouseCutscenes,
                setValue: v => _config.EnableSpouseCutscenes = v,
                name: () => Utilities.I18n.Get("config.EnableSpouseCutscenes.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSpouseCutscenes.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.SpouseCinematicCooldownDays,
                setValue: v => _config.SpouseCinematicCooldownDays = v,
                name: () => Utilities.I18n.Get("config.SpouseCinematicCooldownDays.label"),
                tooltip: () => Utilities.I18n.Get("config.SpouseCinematicCooldownDays.desc"),
                min: 3, max: 14, interval: 1);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableJealousySystem,
                setValue: v => _config.EnableJealousySystem = v,
                name: () => Utilities.I18n.Get("config.EnableJealousySystem.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableJealousySystem.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.JealousyCooldownDays,
                setValue: v => _config.JealousyCooldownDays = v,
                name: () => Utilities.I18n.Get("config.JealousyCooldownDays.label"),
                tooltip: () => Utilities.I18n.Get("config.JealousyCooldownDays.desc"),
                min: 3, max: 14, interval: 1);
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.JealousyIntensity,
                setValue: v => _config.JealousyIntensity = v,
                name: () => Utilities.I18n.Get("config.JealousyIntensity.label"),
                tooltip: () => Utilities.I18n.Get("config.JealousyIntensity.desc"),
                allowedValues: new[] { "Playful", "Balanced", "Dramatic" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.JealousyIntensity.{v.ToLowerInvariant()}"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.PolyamoryNoCoSpouseJealousy,
                setValue: v => _config.PolyamoryNoCoSpouseJealousy = v,
                name: () => Utilities.I18n.Get("config.PolyamoryNoCoSpouseJealousy.label"),
                tooltip: () => Utilities.I18n.Get("config.PolyamoryNoCoSpouseJealousy.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableJealousyThirdPartyReactions,
                setValue: v => _config.EnableJealousyThirdPartyReactions = v,
                name: () => Utilities.I18n.Get("gmcm.jealousy_third_party.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.jealousy_third_party.tooltip"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSharedHouseholdLife,
                setValue: v => _config.EnableSharedHouseholdLife = v,
                name: () => Utilities.I18n.Get("gmcm.shared_household.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.shared_household.tooltip"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSharedHouseholdChoreSplit,
                setValue: v => _config.EnableSharedHouseholdChoreSplit = v,
                name: () => Utilities.I18n.Get("gmcm.shared_household_chores.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.shared_household_chores.tooltip"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.SharedHouseholdDynamic,
                setValue: v => _config.SharedHouseholdDynamic = v,
                name: () => Utilities.I18n.Get("gmcm.shared_household_dynamic.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.shared_household_dynamic.tooltip"),
                allowedValues: new[] { "Harmony", "PlayfulRivalry" },
                formatAllowedValue: v => Utilities.I18n.Get($"gmcm.shared_household_dynamic.{v.ToLowerInvariant()}"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.grown_children"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableGrownChildren,
                setValue: v => _config.EnableGrownChildren = v,
                name: () => Utilities.I18n.Get("config.EnableGrownChildren.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableGrownChildren.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.DaysAsToddlerBeforeGrowth,
                setValue: v => _config.DaysAsToddlerBeforeGrowth = v,
                name: () => Utilities.I18n.Get("config.DaysAsToddlerBeforeGrowth.label"),
                tooltip: () => Utilities.I18n.Get("config.DaysAsToddlerBeforeGrowth.desc"),
                min: 1, max: 112, interval: 1);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowGrownChildCaveCombat,
                setValue: v => _config.AllowGrownChildCaveCombat = v,
                name: () => Utilities.I18n.Get("config.AllowGrownChildCaveCombat.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowGrownChildCaveCombat.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.DaysBeforeIndependenceRequest,
                setValue: v => _config.DaysBeforeIndependenceRequest = v,
                name: () => Utilities.I18n.Get("config.DaysBeforeIndependenceRequest.label"),
                tooltip: () => Utilities.I18n.Get("config.DaysBeforeIndependenceRequest.desc"),
                min: 7, max: 224, interval: 7);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.WeeksOfCourtship,
                setValue: v => _config.WeeksOfCourtship = v,
                name: () => Utilities.I18n.Get("config.WeeksOfCourtship.label"),
                tooltip: () => Utilities.I18n.Get("config.WeeksOfCourtship.desc"),
                min: 2, max: 16, interval: 1);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableIndependentChildMiniFarm,
                setValue: v => _config.EnableIndependentChildMiniFarm = v,
                name: () => Utilities.I18n.Get("config.EnableIndependentChildMiniFarm.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableIndependentChildMiniFarm.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableIndependentChildFarmHelp,
                setValue: v => _config.EnableIndependentChildFarmHelp = v,
                name: () => Utilities.I18n.Get("config.EnableIndependentChildFarmHelp.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableIndependentChildFarmHelp.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableChildAutonomousEconomy,
                setValue: v => _config.EnableChildAutonomousEconomy = v,
                name: () => Utilities.I18n.Get("config.EnableChildAutonomousEconomy.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableChildAutonomousEconomy.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.ChildBigCottageSavingsGoal,
                setValue: v => _config.ChildBigCottageSavingsGoal = v,
                name: () => Utilities.I18n.Get("config.ChildBigCottageSavingsGoal.label"),
                tooltip: () => Utilities.I18n.Get("config.ChildBigCottageSavingsGoal.desc"),
                min: 2000, max: 25000, interval: 1000,
                formatValue: v => $"{v}g");
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowGrownChildClearBlockingDebris,
                setValue: v => _config.AllowGrownChildClearBlockingDebris = v,
                name: () => Utilities.I18n.Get("config.AllowGrownChildClearBlockingDebris.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowGrownChildClearBlockingDebris.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableVillagerChildRecognition,
                setValue: v => _config.EnableVillagerChildRecognition = v,
                name: () => Utilities.I18n.Get("config.EnableVillagerChildRecognition.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableVillagerChildRecognition.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableGrownChildMarriage,
                setValue: v => _config.EnableGrownChildMarriage = v,
                name: () => Utilities.I18n.Get("config.EnableGrownChildMarriage.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableGrownChildMarriage.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableGrownChildSiblingLife,
                setValue: v => _config.EnableGrownChildSiblingLife = v,
                name: () => Utilities.I18n.Get("config.EnableGrownChildSiblingLife.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableGrownChildSiblingLife.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableChildFullHomeDecoration,
                setValue: v => _config.EnableChildFullHomeDecoration = v,
                name: () => Utilities.I18n.Get("config.EnableChildFullHomeDecoration.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableChildFullHomeDecoration.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.NotifyParentOnChildSales,
                setValue: v => _config.NotifyParentOnChildSales = v,
                name: () => Utilities.I18n.Get("config.NotifyParentOnChildSales.label"),
                tooltip: () => Utilities.I18n.Get("config.NotifyParentOnChildSales.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ShowFamilyHudButton,
                setValue: v => _config.ShowFamilyHudButton = v,
                name: () => Utilities.I18n.Get("config.ShowFamilyHudButton.label"),
                tooltip: () => Utilities.I18n.Get("config.ShowFamilyHudButton.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableChildMorningDigest,
                setValue: v => _config.EnableChildMorningDigest = v,
                name: () => Utilities.I18n.Get("config.EnableChildMorningDigest.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableChildMorningDigest.desc"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.ChildLedgerKey,
                setValue: v => _config.ChildLedgerKey = v,
                name: () => Utilities.I18n.Get("config.ChildLedgerKey.label"),
                tooltip: () => Utilities.I18n.Get("config.ChildLedgerKey.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.sleepover"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCozyIndoorEvening,
                setValue: v => _config.EnableCozyIndoorEvening = v,
                name: () => Utilities.I18n.Get("config.EnableCozyIndoorEvening.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCozyIndoorEvening.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSleepoverCoffeeLetter,
                setValue: v => _config.EnableSleepoverCoffeeLetter = v,
                name: () => Utilities.I18n.Get("config.EnableSleepoverCoffeeLetter.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSleepoverCoffeeLetter.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.player_birthday"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnablePlayerBirthdayCelebrations,
                setValue: v => _config.EnablePlayerBirthdayCelebrations = v,
                name: () => Utilities.I18n.Get("config.EnablePlayerBirthdayCelebrations.label"),
                tooltip: () => Utilities.I18n.Get("config.EnablePlayerBirthdayCelebrations.desc"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.PlayerBirthdaySeason,
                setValue: v => _config.PlayerBirthdaySeason = v,
                name: () => Utilities.I18n.Get("config.PlayerBirthdaySeason.label"),
                tooltip: () => Utilities.I18n.Get("config.PlayerBirthdaySeason.desc"),
                allowedValues: new[] { "none", "spring", "summer", "fall", "winter" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.PlayerBirthdaySeason.{v.ToLowerInvariant()}"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.PlayerBirthdayDay,
                setValue: v => _config.PlayerBirthdayDay = v,
                name: () => Utilities.I18n.Get("config.PlayerBirthdayDay.label"),
                tooltip: () => Utilities.I18n.Get("config.PlayerBirthdayDay.desc"),
                min: 0, max: 28, interval: 1);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.BirthdayGiftApproachChancePercent,
                setValue: v => _config.BirthdayGiftApproachChancePercent = v,
                name: () => Utilities.I18n.Get("config.BirthdayGiftApproachChancePercent.label"),
                tooltip: () => Utilities.I18n.Get("config.BirthdayGiftApproachChancePercent.desc"),
                min: 0, max: 100, interval: 5, formatValue: v => $"{v}%");

            // ════════════════════════════════════════════════════════════════
            // SUBPÁGINA 3: SALIDAS, INVITACIONES Y CINEMÁTICAS
            // ════════════════════════════════════════════════════════════════
            gmcm.AddPage(ModManifest, "page_hangouts", () => Utilities.I18n.Get("config.page.hangouts.title"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.outings"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableNpcOutingInvitations,
                setValue: v => _config.EnableNpcOutingInvitations = v,
                name: () => Utilities.I18n.Get("config.EnableNpcOutingInvitations.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableNpcOutingInvitations.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.NpcOutingInviteChancePercent,
                setValue: v => _config.NpcOutingInviteChancePercent = v,
                name: () => Utilities.I18n.Get("config.NpcOutingInviteChancePercent.label"),
                tooltip: () => Utilities.I18n.Get("config.NpcOutingInviteChancePercent.desc"),
                min: 0,
                max: 100,
                interval: 5,
                formatValue: v => $"{v}%");
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.NpcOutingCooldownDays,
                setValue: v => _config.NpcOutingCooldownDays = v,
                name: () => Utilities.I18n.Get("config.NpcOutingCooldownDays.label"),
                tooltip: () => Utilities.I18n.Get("config.NpcOutingCooldownDays.desc"),
                min: 1,
                max: 14,
                interval: 1);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCinematicOutings,
                setValue: v => _config.EnableCinematicOutings = v,
                name: () => Utilities.I18n.Get("config.EnableCinematicOutings.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCinematicOutings.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableFavoriteSpotPrompts,
                setValue: v => _config.EnableFavoriteSpotPrompts = v,
                name: () => Utilities.I18n.Get("config.EnableFavoriteSpotPrompts.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableFavoriteSpotPrompts.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.FavoriteSpotPromptChancePercent,
                setValue: v => _config.FavoriteSpotPromptChancePercent = v,
                name: () => Utilities.I18n.Get("config.FavoriteSpotPromptChancePercent.label"),
                tooltip: () => Utilities.I18n.Get("config.FavoriteSpotPromptChancePercent.desc"),
                min: 0, max: 100, interval: 5, formatValue: v => $"{v}%");
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpontaneousLetters,
                setValue: v => _config.EnableSpontaneousLetters = v,
                name: () => Utilities.I18n.Get("config.EnableSpontaneousLetters.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSpontaneousLetters.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.hangouts"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableTownHangouts,
                setValue: v => _config.EnableTownHangouts = v,
                name: () => Utilities.I18n.Get("config.EnableTownHangouts.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableTownHangouts.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCompanionFishing,
                setValue: v => _config.EnableCompanionFishing = v,
                name: () => Utilities.I18n.Get("config.EnableCompanionFishing.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCompanionFishing.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableDailyBondingBonus,
                setValue: v => _config.EnableDailyBondingBonus = v,
                name: () => Utilities.I18n.Get("config.EnableDailyBondingBonus.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableDailyBondingBonus.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableOfflineGroupBanter,
                setValue: v => _config.EnableOfflineGroupBanter = v,
                name: () => Utilities.I18n.Get("config.EnableOfflineGroupBanter.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableOfflineGroupBanter.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableAmbientTownConversations,
                setValue: v => _config.EnableAmbientTownConversations = v,
                name: () => Utilities.I18n.Get("config.EnableAmbientTownConversations.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableAmbientTownConversations.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableGroupTownConversations,
                setValue: v => _config.EnableGroupTownConversations = v,
                name: () => Utilities.I18n.Get("config.EnableGroupTownConversations.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableGroupTownConversations.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCharacterAmbientChatter,
                setValue: v => _config.EnableCharacterAmbientChatter = v,
                name: () => Utilities.I18n.Get("config.EnableCharacterAmbientChatter.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCharacterAmbientChatter.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.AmbientTownBanterCooldownSeconds,
                setValue: v => _config.AmbientTownBanterCooldownSeconds = v,
                name: () => Utilities.I18n.Get("config.AmbientTownBanterCooldownSeconds.label"),
                tooltip: () => Utilities.I18n.Get("config.AmbientTownBanterCooldownSeconds.desc"),
                min: 10,
                max: 90,
                interval: 5,
                formatValue: v => $"{v}s");
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnablePassByGreetings,
                setValue: v => _config.EnablePassByGreetings = v,
                name: () => Utilities.I18n.Get("config.EnablePassByGreetings.label"),
                tooltip: () => Utilities.I18n.Get("config.EnablePassByGreetings.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableLivingTownVignettes,
                setValue: v => _config.EnableLivingTownVignettes = v,
                name: () => Utilities.I18n.Get("config.EnableLivingTownVignettes.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableLivingTownVignettes.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.LivingTownVignetteCooldownSeconds,
                setValue: v => _config.LivingTownVignetteCooldownSeconds = v,
                name: () => Utilities.I18n.Get("config.LivingTownVignetteCooldownSeconds.label"),
                tooltip: () => Utilities.I18n.Get("config.LivingTownVignetteCooldownSeconds.desc"),
                min: 20,
                max: 120,
                interval: 5,
                formatValue: v => $"{v}s");
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableValleyGossip,
                setValue: v => _config.EnableValleyGossip = v,
                name: () => Utilities.I18n.Get("gmcm.valley_gossip.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.valley_gossip.tooltip"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.ValleyGossipFrequency,
                setValue: v => _config.ValleyGossipFrequency = v,
                name: () => Utilities.I18n.Get("gmcm.valley_gossip_freq.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.valley_gossip_freq.tooltip"),
                allowedValues: new[] { "Low", "Balanced", "Lively" },
                formatAllowedValue: v => Utilities.I18n.Get($"gmcm.valley_gossip_freq.{v.ToLowerInvariant()}"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSocialCircleReactions,
                setValue: v => _config.EnableSocialCircleReactions = v,
                name: () => Utilities.I18n.Get("gmcm.social_circle.name"),
                tooltip: () => Utilities.I18n.Get("gmcm.social_circle.tooltip"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableAmbientCutscenes,
                setValue: v => _config.EnableAmbientCutscenes = v,
                name: () => Utilities.I18n.Get("config.EnableAmbientCutscenes.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableAmbientCutscenes.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.AmbientCutsceneChancePercent,
                setValue: v => _config.AmbientCutsceneChancePercent = v,
                name: () => Utilities.I18n.Get("config.AmbientCutsceneChancePercent.label"),
                tooltip: () => Utilities.I18n.Get("config.AmbientCutsceneChancePercent.desc"),
                min: 5,
                max: 100,
                interval: 5,
                formatValue: v => $"{v}%");
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MaxAmbientCutscenesPerDay,
                setValue: v => _config.MaxAmbientCutscenesPerDay = v,
                name: () => Utilities.I18n.Get("config.MaxAmbientCutscenesPerDay.label"),
                tooltip: () => Utilities.I18n.Get("config.MaxAmbientCutscenesPerDay.desc"),
                min: 1,
                max: 6,
                interval: 1);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EchoNpcConversationsToChat,
                setValue: v => _config.EchoNpcConversationsToChat = v,
                name: () => Utilities.I18n.Get("config.EchoNpcConversationsToChat.label"),
                tooltip: () => Utilities.I18n.Get("config.EchoNpcConversationsToChat.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableSpontaneousVisits,
                setValue: v => _config.EnableSpontaneousVisits = v,
                name: () => Utilities.I18n.Get("config.EnableSpontaneousVisits.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableSpontaneousVisits.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableTownMusicalPerformances,
                setValue: v => _config.EnableTownMusicalPerformances = v,
                name: () => Utilities.I18n.Get("config.EnableTownMusicalPerformances.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableTownMusicalPerformances.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableLivingWorldReactions,
                setValue: v => _config.EnableLivingWorldReactions = v,
                name: () => Utilities.I18n.Get("config.EnableLivingWorldReactions.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableLivingWorldReactions.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.UseElegantBubbleFont,
                setValue: v => _config.UseElegantBubbleFont = v,
                name: () => Utilities.I18n.Get("config.UseElegantBubbleFont.label"),
                tooltip: () => Utilities.I18n.Get("config.UseElegantBubbleFont.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ShowCompanionMiniHud,
                setValue: v => _config.ShowCompanionMiniHud = v,
                name: () => Utilities.I18n.Get("config.ShowCompanionMiniHud.label"),
                tooltip: () => Utilities.I18n.Get("config.ShowCompanionMiniHud.desc"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.MiniHudPosition,
                setValue: v => _config.MiniHudPosition = v,
                name: () => Utilities.I18n.Get("config.MiniHudPosition.label"),
                tooltip: () => Utilities.I18n.Get("config.MiniHudPosition.desc"),
                allowedValues: new[] { "TopLeft", "BottomLeft" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.MiniHudPosition.{v}"));
            if (Utilities.PhoneScreen.IsPhone)
            {
                gmcm.AddNumberOption(ModManifest,
                    getValue: () => _config.PhoneCornerSize,
                    setValue: v => _config.PhoneCornerSize = v,
                    name: () => Utilities.I18n.Get("config.PhoneCornerSize.label"),
                    tooltip: () => Utilities.I18n.Get("config.PhoneCornerSize.desc"),
                    min: 60,
                    max: 180,
                    interval: 5,
                    formatValue: v => $"{v}%");
            }
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ShowCompanionRadarArrow,
                setValue: v => _config.ShowCompanionRadarArrow = v,
                name: () => Utilities.I18n.Get("config.ShowCompanionRadarArrow.label"),
                tooltip: () => Utilities.I18n.Get("config.ShowCompanionRadarArrow.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.QuietPhotoMode,
                setValue: v => _config.QuietPhotoMode = v,
                name: () => Utilities.I18n.Get("config.QuietPhotoMode.label"),
                tooltip: () => Utilities.I18n.Get("config.QuietPhotoMode.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableMorningValleySummary,
                setValue: v => _config.EnableMorningValleySummary = v,
                name: () => Utilities.I18n.Get("config.EnableMorningValleySummary.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableMorningValleySummary.desc"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.RegroupWhistleKey,
                setValue: v => _config.RegroupWhistleKey = v,
                name: () => Utilities.I18n.Get("config.RegroupWhistleKey.label"),
                tooltip: () => Utilities.I18n.Get("config.RegroupWhistleKey.desc"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.CompanionQuickBarKey,
                setValue: v => _config.CompanionQuickBarKey = v,
                name: () => Utilities.I18n.Get("config.CompanionQuickBarKey.label"),
                tooltip: () => Utilities.I18n.Get("config.CompanionQuickBarKey.desc"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.CompanionJournalKey,
                setValue: v => _config.CompanionJournalKey = v,
                name: () => Utilities.I18n.Get("config.CompanionJournalKey.label"),
                tooltip: () => Utilities.I18n.Get("config.CompanionJournalKey.desc"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.CompanionBackpackKey,
                setValue: v => _config.CompanionBackpackKey = v,
                name: () => Utilities.I18n.Get("config.CompanionBackpackKey.label"),
                tooltip: () => Utilities.I18n.Get("config.CompanionBackpackKey.desc"));
            gmcm.AddKeybindList(ModManifest,
                getValue: () => _config.QuietPhotoModeKey,
                setValue: v => _config.QuietPhotoModeKey = v,
                name: () => Utilities.I18n.Get("config.QuietPhotoModeKey.label"),
                tooltip: () => Utilities.I18n.Get("config.QuietPhotoModeKey.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.museum_gifts"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableMissingMuseumGifts,
                setValue: v => _config.EnableMissingMuseumGifts = v,
                name: () => Utilities.I18n.Get("config.EnableMissingMuseumGifts.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableMissingMuseumGifts.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MissingMuseumGiftChancePercent,
                setValue: v => _config.MissingMuseumGiftChancePercent = v,
                name: () => Utilities.I18n.Get("config.MissingMuseumGiftChancePercent.label"),
                tooltip: () => Utilities.I18n.Get("config.MissingMuseumGiftChancePercent.desc"),
                min: 0, max: 100, interval: 5, formatValue: v => $"{v}%");
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MissingMuseumGiftCooldownDays,
                setValue: v => _config.MissingMuseumGiftCooldownDays = v,
                name: () => Utilities.I18n.Get("config.MissingMuseumGiftCooldownDays.label"),
                tooltip: () => Utilities.I18n.Get("config.MissingMuseumGiftCooldownDays.desc"),
                min: 1, max: 14, interval: 1);

            // ════════════════════════════════════════════════════════════════
            // SUBPÁGINA 4: GRANJA, SEGUIMIENTO Y COMBATE EN MINAS
            // ════════════════════════════════════════════════════════════════
            gmcm.AddPage(ModManifest, "page_farm_combat", () => Utilities.I18n.Get("config.page.farm_combat.title"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.follow"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.FollowDistanceTiles,
                setValue: v => _config.FollowDistanceTiles = v,
                name: () => Utilities.I18n.Get("config.FollowDistanceTiles.label"),
                tooltip: () => Utilities.I18n.Get("config.FollowDistanceTiles.desc"),
                min: 1, max: 8);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.ComeHereTimeoutMinutes,
                setValue: v => _config.ComeHereTimeoutMinutes = v,
                name: () => Utilities.I18n.Get("config.ComeHereTimeoutMinutes.label"),
                tooltip: () => Utilities.I18n.Get("config.ComeHereTimeoutMinutes.desc"),
                min: 10, max: 120, interval: 5);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowCrossMapFollow,
                setValue: v => _config.AllowCrossMapFollow = v,
                name: () => Utilities.I18n.Get("config.AllowCrossMapFollow.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowCrossMapFollow.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableFollowerActionMenu,
                setValue: v => _config.EnableFollowerActionMenu = v,
                name: () => Utilities.I18n.Get("config.EnableFollowerActionMenu.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableFollowerActionMenu.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowHostOverrideCompanion,
                setValue: v => _config.AllowHostOverrideCompanion = v,
                name: () => Utilities.I18n.Get("config.AllowHostOverrideCompanion.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowHostOverrideCompanion.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCompanionBackpack,
                setValue: v => _config.EnableCompanionBackpack = v,
                name: () => Utilities.I18n.Get("config.EnableCompanionBackpack.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCompanionBackpack.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.WalkThroughCompanions,
                setValue: v => _config.WalkThroughCompanions = v,
                name: () => Utilities.I18n.Get("config.WalkThroughCompanions.label"),
                tooltip: () => Utilities.I18n.Get("config.WalkThroughCompanions.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableAutonomousIdleFishing,
                setValue: v => _config.EnableAutonomousIdleFishing = v,
                name: () => Utilities.I18n.Get("config.EnableAutonomousIdleFishing.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableAutonomousIdleFishing.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableAutonomousQuarryMining,
                setValue: v => _config.EnableAutonomousQuarryMining = v,
                name: () => Utilities.I18n.Get("config.EnableAutonomousQuarryMining.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableAutonomousQuarryMining.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableAutonomousForaging,
                setValue: v => _config.EnableAutonomousForaging = v,
                name: () => Utilities.I18n.Get("config.EnableAutonomousForaging.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableAutonomousForaging.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.farm_work"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowFarmWork,
                setValue: v => _config.AllowFarmWork = v,
                name: () => Utilities.I18n.Get("config.AllowFarmWork.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowFarmWork.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.FarmWorkRadius,
                setValue: v => _config.FarmWorkRadius = v,
                name: () => Utilities.I18n.Get("config.FarmWorkRadius.label"),
                tooltip: () => Utilities.I18n.Get("config.FarmWorkRadius.desc"),
                min: 5, max: 100, interval: 5);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowFullMapFarmScan,
                setValue: v => _config.AllowFullMapFarmScan = v,
                name: () => Utilities.I18n.Get("config.AllowFullMapFarmScan.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowFullMapFarmScan.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MaxCropsPerWaterJob,
                setValue: v => _config.MaxCropsPerWaterJob = v,
                name: () => Utilities.I18n.Get("config.MaxCropsPerWaterJob.label"),
                tooltip: () => Utilities.I18n.Get("config.MaxCropsPerWaterJob.desc"),
                min: 10, max: 500, interval: 10);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ProtectFlowersNearBeeHouses,
                setValue: v => _config.ProtectFlowersNearBeeHouses = v,
                name: () => Utilities.I18n.Get("config.ProtectFlowersNearBeeHouses.label"),
                tooltip: () => Utilities.I18n.Get("config.ProtectFlowersNearBeeHouses.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ProtectFarmFromCompanion,
                setValue: v => _config.ProtectFarmFromCompanion = v,
                name: () => Utilities.I18n.Get("config.ProtectFarmFromCompanion.label"),
                tooltip: () => Utilities.I18n.Get("config.ProtectFarmFromCompanion.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.StoreHarvestInChests,
                setValue: v => _config.StoreHarvestInChests = v,
                name: () => Utilities.I18n.Get("config.StoreHarvestInChests.label"),
                tooltip: () => Utilities.I18n.Get("config.StoreHarvestInChests.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.combat"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCompanionCombat,
                setValue: v => _config.EnableCompanionCombat = v,
                name: () => Utilities.I18n.Get("config.EnableCompanionCombat.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCompanionCombat.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.ScaleCompanionGearFromOwner,
                setValue: v => _config.ScaleCompanionGearFromOwner = v,
                name: () => Utilities.I18n.Get("config.ScaleCompanionGearFromOwner.label"),
                tooltip: () => Utilities.I18n.Get("config.ScaleCompanionGearFromOwner.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.CompanionWeaponDamagePercent,
                setValue: v => _config.CompanionWeaponDamagePercent = v,
                name: () => Utilities.I18n.Get("config.CompanionWeaponDamagePercent.label"),
                tooltip: () => Utilities.I18n.Get("config.CompanionWeaponDamagePercent.desc"),
                min: 40, max: 100, interval: 5,
                formatValue: v => $"{v}%");
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableCompanionBuffs,
                setValue: v => _config.EnableCompanionBuffs = v,
                name: () => Utilities.I18n.Get("config.EnableCompanionBuffs.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableCompanionBuffs.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.DisableCompanionMenuInMines,
                setValue: v => _config.DisableCompanionMenuInMines = v,
                name: () => Utilities.I18n.Get("config.DisableCompanionMenuInMines.label"),
                tooltip: () => Utilities.I18n.Get("config.DisableCompanionMenuInMines.desc"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.CaveLootMode,
                setValue: v => _config.CaveLootMode = v,
                name: () => Utilities.I18n.Get("config.CaveLootMode.label"),
                tooltip: () => Utilities.I18n.Get("config.CaveLootMode.desc"),
                allowedValues: new[] { "Ground", "CompanionBackpack", "PlayerInventory" },
                formatAllowedValue: v => Utilities.I18n.Get($"config.CaveLootMode.{v.ToLowerInvariant()}"));

            // ════════════════════════════════════════════════════════════════
            // SUBPÁGINA 5: REGISTROS, ECONOMÍA, CORAZONES Y DEPURACIÓN
            // ════════════════════════════════════════════════════════════════
            gmcm.AddPage(ModManifest, "page_advanced", () => Utilities.I18n.Get("config.page.advanced.title"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.roster_memory"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowAiChatRecruitment,
                setValue: v => _config.AllowAiChatRecruitment = v,
                name: () => Utilities.I18n.Get("config.AllowAiChatRecruitment.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowAiChatRecruitment.desc"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowRecruitingChildren,
                setValue: v => _config.AllowRecruitingChildren = v,
                name: () => Utilities.I18n.Get("config.offline.allow_children.name"),
                tooltip: () => Utilities.I18n.Get("config.offline.allow_children.tooltip"));
            gmcm.AddTextOption(ModManifest,
                getValue: () => _config.ExcludedNpcNames,
                setValue: v => _config.ExcludedNpcNames = v,
                name: () => Utilities.I18n.Get("config.offline.excluded_npcs.name"),
                tooltip: () => Utilities.I18n.Get("config.offline.excluded_npcs.tooltip"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.EnableMemoryFeed,
                setValue: v => _config.EnableMemoryFeed = v,
                name: () => Utilities.I18n.Get("config.EnableMemoryFeed.label"),
                tooltip: () => Utilities.I18n.Get("config.EnableMemoryFeed.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MemoryDailyLimit,
                setValue: v => _config.MemoryDailyLimit = v,
                name: () => Utilities.I18n.Get("config.MemoryDailyLimit.label"),
                tooltip: () => Utilities.I18n.Get("config.MemoryDailyLimit.desc"),
                min: 1, max: 20, interval: 1);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.BypassDailyLimitWhenFollowing,
                setValue: v => _config.BypassDailyLimitWhenFollowing = v,
                name: () => Utilities.I18n.Get("config.BypassDailyLimitWhenFollowing.label"),
                tooltip: () => Utilities.I18n.Get("config.BypassDailyLimitWhenFollowing.desc"));

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.hearts_gifts"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MaxGiftQuantity,
                setValue: v => _config.MaxGiftQuantity = v,
                name: () => Utilities.I18n.Get("config.MaxGiftQuantity.label"),
                tooltip: () => Utilities.I18n.Get("config.MaxGiftQuantity.desc"),
                min: 1, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MaxGiftItemValue,
                setValue: v => _config.MaxGiftItemValue = v,
                name: () => Utilities.I18n.Get("config.MaxGiftItemValue.label"),
                tooltip: () => Utilities.I18n.Get("config.MaxGiftItemValue.desc"),
                min: 50, max: 5000, interval: 50);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.AllowRareNpcGifts,
                setValue: v => _config.AllowRareNpcGifts = v,
                name: () => Utilities.I18n.Get("config.AllowRareNpcGifts.label"),
                tooltip: () => Utilities.I18n.Get("config.AllowRareNpcGifts.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsFollow,
                setValue: v => _config.MinHeartsFollow = v,
                name: () => Utilities.I18n.Get("config.MinHeartsFollow.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsVisitFarm,
                setValue: v => _config.MinHeartsVisitFarm = v,
                name: () => Utilities.I18n.Get("config.MinHeartsVisitFarm.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsHug,
                setValue: v => _config.MinHeartsHug = v,
                name: () => Utilities.I18n.Get("config.MinHeartsHug.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsFarmWork,
                setValue: v => _config.MinHeartsFarmWork = v,
                name: () => Utilities.I18n.Get("config.MinHeartsFarmWork.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsChestAccess,
                setValue: v => _config.MinHeartsChestAccess = v,
                name: () => Utilities.I18n.Get("config.MinHeartsChestAccess.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsEscort,
                setValue: v => _config.MinHeartsEscort = v,
                name: () => Utilities.I18n.Get("config.MinHeartsEscort.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsGiveItem,
                setValue: v => _config.MinHeartsGiveItem = v,
                name: () => Utilities.I18n.Get("config.MinHeartsGiveItem.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsEmote,
                setValue: v => _config.MinHeartsEmote = v,
                name: () => Utilities.I18n.Get("config.MinHeartsEmote.label"),
                min: 0, max: 10);
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MinHeartsMeetAtTime,
                setValue: v => _config.MinHeartsMeetAtTime = v,
                name: () => Utilities.I18n.Get("config.MinHeartsMeetAtTime.label"),
                min: 0, max: 10);

            gmcm.AddSectionTitle(ModManifest, () => Utilities.I18n.Get("config.section.safety_debug"));
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.BlockDuringEvents,
                setValue: v => _config.BlockDuringEvents = v,
                name: () => Utilities.I18n.Get("config.BlockDuringEvents.label"),
                tooltip: () => Utilities.I18n.Get("config.BlockDuringEvents.desc"));
            gmcm.AddNumberOption(ModManifest,
                getValue: () => _config.MaxActionsPerNpcPerDay,
                setValue: v => _config.MaxActionsPerNpcPerDay = v,
                name: () => Utilities.I18n.Get("config.MaxActionsPerNpcPerDay.label"),
                tooltip: () => Utilities.I18n.Get("config.MaxActionsPerNpcPerDay.desc"),
                min: 5, max: 200, interval: 5);
            gmcm.AddBoolOption(ModManifest,
                getValue: () => _config.DebugLogging,
                setValue: v => _config.DebugLogging = v,
                name: () => Utilities.I18n.Get("config.DebugLogging.label"),
                tooltip: () => Utilities.I18n.Get("config.DebugLogging.desc"));

            // the page of what version 11 brought has options of its own (together.json)
            TogetherPage.Add(gmcm, Helper.ModRegistry.GetApi<IConfigStageApi>("spacechase0.GenericModConfigMenu"), ModManifest);
        }
        catch (Exception ex)
        {
            Monitor.Log($"GMCM registration failed: {ex.Message}", LogLevel.Trace);
        }
    }
}
