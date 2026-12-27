using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Monsters;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

public sealed class GreetingLineData
{
    public string Id { get; set; } = string.Empty;
    public int Emote { get; set; } = 32;
    public string En { get; set; } = string.Empty;
    public string Es { get; set; } = string.Empty;
}

public sealed class GreetingPackFile
{
    public Dictionary<string, Dictionary<string, List<GreetingLineData>>> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Dictionary<string, List<GreetingLineData>>> Archetypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Servicio "Valle Vivo": saludos contextuales breves al pasar cerca (<= 4.5 casillas)
/// de cualquier aldeano para todos los granjeros conectados en Co-op, sin interrumpir
/// rutinas ni acompañantes activos. Corre exclusivamente en el Host con el reloj unificado gameTick.
/// </summary>
public sealed class PassByGreetingService
{
    public static PassByGreetingService Instance { get; } = new();

    private const ulong ScanIntervalTicks = 30UL;
    private const ulong FarmerGlobalCooldownTicks = 1500UL; // 25s global gap between pass-by greetings
    private const float MaxGreetingDistanceTiles = 4.5f;
    private const float CoopChatEchoMaxDistanceTiles = 10.0f;
    private const int BubbleDurationMs = 3800;
    private const int RecentLineBufferCapacity = 8;

    private static readonly Color GreetingChatColor = new(215, 240, 220);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private IModHelper? _helper;
    private IMonitor? _monitor;

    // characterName -> categoryKey -> lines
    private readonly Dictionary<string, Dictionary<string, List<GreetingLineData>>> _characterBanks = new(StringComparer.OrdinalIgnoreCase);
    // archetype -> categoryKey -> lines
    private readonly Dictionary<string, Dictionary<string, List<GreetingLineData>>> _archetypeBanks = new(StringComparer.OrdinalIgnoreCase);

    // Estado diario y anti-spam por jugador (solo en RAM del Host)
    private readonly HashSet<string> _greetedFarmerNpcToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _praisedChildFarmerNpcToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _greetedChildVillagerToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, ulong> _farmerGlobalCooldownUntilTick = new();
    private readonly Dictionary<string, Queue<string>> _recentLinesByPair = new(StringComparer.OrdinalIgnoreCase);

    public int LoadedCharacterCount => _characterBanks.Count;
    public int LoadedArchetypeCount => _archetypeBanks.Count;
    public int LoadedTotalLines { get; private set; }

    private static readonly int[] ShopkeeperChildGreetVariants = { 5, 6, 8, 13, 14 };
    private static readonly int[] ValleyChildGreetVariants = { 1, 2, 3, 4, 7, 9, 10, 11, 12 };

    private PassByGreetingService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        LoadAllGreetingBanks();
    }

    public void ResetDaily()
    {
        _greetedFarmerNpcToday.Clear();
        _praisedChildFarmerNpcToday.Clear();
        _greetedChildVillagerToday.Clear();
        _farmerGlobalCooldownUntilTick.Clear();
    }

    public void ResetAll()
    {
        ResetDaily();
        _recentLinesByPair.Clear();
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnablePassByGreetings))
        {
            _farmerGlobalCooldownUntilTick.Clear();
        }
        if (cfg != null && !cfg.EnableVillagerChildRecognition)
        {
            _praisedChildFarmerNpcToday.Clear();
            _greetedChildVillagerToday.Clear();
        }
    }

    private void LoadAllGreetingBanks()
    {
        _characterBanks.Clear();
        _archetypeBanks.Clear();
        LoadedTotalLines = 0;

        if (_helper == null) return;

        string dir = Path.Combine(_helper.DirectoryPath, "assets", "living_valley");
        if (!Directory.Exists(dir))
        {
            _monitor?.Log($"[PassByGreeting] Directory not found: {dir}", LogLevel.Trace);
            return;
        }

        bool hasSve = _helper.ModRegistry.IsLoaded("FlashShifter.StardewValleyExpandedCP")
            || _helper.ModRegistry.IsLoaded("FlashShifter.SVECode");

        var filesToLoad = new List<string>
        {
            "greetings_vanilla.json",
            "greetings_archetypes.json"
        };
        if (hasSve) filesToLoad.Add("greetings_sve.json");

        try
        {
            foreach (string extra in Directory.GetFiles(dir, "greetings_custom_*.json", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(extra);
                if (!filesToLoad.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                    filesToLoad.Add(fileName);
            }
        }
        catch { }

        foreach (string fileName in filesToLoad)
        {
            string fullPath = Path.Combine(dir, fileName);
            if (!File.Exists(fullPath)) continue;

            try
            {
                string raw = File.ReadAllText(fullPath);
                var pack = JsonSerializer.Deserialize<GreetingPackFile>(raw, JsonOpts);
                if (pack == null) continue;

                MergeBuckets(_characterBanks, pack.Characters);
                MergeBuckets(_archetypeBanks, pack.Archetypes);
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[PassByGreeting] Failed to parse '{fileName}': {ex.Message}", LogLevel.Warn);
            }
        }

        _monitor?.Log(
            $"[PassByGreeting] Loaded {LoadedTotalLines} greetings across {_characterBanks.Count} villagers and {_archetypeBanks.Count} archetypes (SVE={hasSve}).",
            LogLevel.Debug);
    }

    private void MergeBuckets(
        Dictionary<string, Dictionary<string, List<GreetingLineData>>> target,
        Dictionary<string, Dictionary<string, List<GreetingLineData>>>? source)
    {
        if (source == null) return;

        foreach (var (ownerKey, categories) in source)
        {
            if (string.IsNullOrWhiteSpace(ownerKey) || categories == null) continue;

            if (!target.TryGetValue(ownerKey, out var destCats))
            {
                destCats = new Dictionary<string, List<GreetingLineData>>(StringComparer.OrdinalIgnoreCase);
                target[ownerKey] = destCats;
            }

            foreach (var (catKey, lines) in categories)
            {
                if (string.IsNullOrWhiteSpace(catKey) || lines == null) continue;

                if (!destCats.TryGetValue(catKey, out var destLines))
                {
                    destLines = new List<GreetingLineData>();
                    destCats[catKey] = destLines;
                }

                foreach (var line in lines)
                {
                    if (line == null || (string.IsNullOrWhiteSpace(line.En) && string.IsNullOrWhiteSpace(line.Es)))
                        continue;

                    if (string.IsNullOrWhiteSpace(line.Id))
                        line.Id = $"{ownerKey}_{catKey}_{destLines.Count + 1}".ToLowerInvariant();

                    if (string.IsNullOrWhiteSpace(line.En)) line.En = line.Es;
                    if (string.IsNullOrWhiteSpace(line.Es)) line.Es = line.En;
                    if (line.Emote != 20 && line.Emote != 32) line.Emote = 32;

                    destLines.Add(line);
                    LoadedTotalLines++;
                }
            }
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.paused) return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.QuietPhotoMode == true) return;
        if (gameTick % ScanIntervalTicks != 0) return;

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
            return;

        if (Game1.CurrentEvent != null && !Game1.CurrentEvent.isWedding)
            return;

        if (ModEntry.Config?.EnablePassByGreetings != false)
        {
            foreach (Farmer farmer in Game1.getOnlineFarmers())
            {
                if (farmer == null || farmer.currentLocation == null) continue;
                if (!IsFarmerEligible(farmer, gameTick)) continue;

                NPC? candidate = FindNearestEligibleNpc(farmer);
                if (candidate == null) continue;

                if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farmer.currentLocation, candidate, gameTick))
                    continue;

                bool isFarmerBirthday = PlayerBirthdayService.Instance.IsPlayerBirthdayToday(farmer);
                if (!isFarmerBirthday && Game1.random.NextDouble() >= 0.50)
                {
                    _farmerGlobalCooldownUntilTick[farmer.UniqueMultiplayerID] = gameTick + 360UL; // 6s pause before next roll
                    continue;
                }

                if (TryTriggerGreetingForPair(farmer, candidate, gameTick, isTestOverride: false, out _))
                {
                    _farmerGlobalCooldownUntilTick[farmer.UniqueMultiplayerID] = gameTick + FarmerGlobalCooldownTicks;
                    MarkGreetedToday(farmer.UniqueMultiplayerID, candidate.Name);
                }
            }
        }

        // v8.9.6 Grown Child <-> Valley Villager lively pass-by greetings (without interrupting child's walk!)
        if (ModEntry.Config?.EnableVillagerChildRecognition != false
            && GrownChildren.GrownChildRegistryService.Instance.IsSystemActive)
        {
            TickGrownChildVillagerPassByGreetings(gameTick);
        }
    }

    private void TickGrownChildVillagerPassByGreetings(ulong gameTick)
    {
        var reg = GrownChildren.GrownChildRegistryService.Instance;
        var profiles = reg.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        var checkedMaps = new HashSet<GameLocation>();
        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || loc.currentEvent != null || loc.characters == null || loc.characters.Count < 2)
                continue;
            if (loc is MovieTheater or MineShaft or VolcanoDungeon)
                continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc))
                continue;
            if (!checkedMaps.Add(loc))
                continue;

            string locName = loc.NameOrUniqueName ?? string.Empty;
            bool isShopMap = locName is "SeedShop" or "JojaMart" or "AnimalShop" or "ScienceHouse" or "Saloon" or "Blacksmith" or "FishShop";

            foreach (var profile in profiles)
            {
                if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                    continue;

                var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                if (childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation != loc)
                    continue;
                if (BubbleBreathingDirector.HasActiveBubble(childNpc))
                    continue;
                if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(childNpc.Name))
                    continue;

                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? farmer;
                string farmerName = owner?.displayName ?? owner?.Name ?? "Farmer";

                foreach (var villager in loc.characters)
                {
                    if (villager == null || !villager.IsVillager || villager.IsInvisible || villager.isSleeping.Value)
                        continue;
                    if (ReferenceEquals(villager, childNpc))
                        continue;
                    if (UmbraPreDawnGate.IsSuppressedNpc(villager))
                        continue;
                    if (reg.IsPlayerChildOrNonRomanticDependent(villager))
                        continue;
                    if (reg.IsSpouseOfChildOwner(profile, villager))
                        continue;
                    if (profile.IsMarried
                        && string.Equals(villager.Name, profile.PartnerNpcId, StringComparison.OrdinalIgnoreCase)
                        && reg.IsChildCottageLocation(loc))
                        continue;
                    if (Game1.dialogueUp && (Game1.currentSpeaker == villager || Game1.currentSpeaker == childNpc))
                        continue;
                    if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(villager.Name))
                        continue;
                    if (Vector2.Distance(childNpc.Tile, villager.Tile) > 5.5f)
                        continue;

                    string pairKey = $"{profile.ChildNpcId}|{villager.Name}";
                    if (_greetedChildVillagerToday.Contains(pairKey))
                        continue;
                    if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, villager, gameTick))
                        continue;

                    _greetedChildVillagerToday.Add(pairKey);

                    bool isShopkeeper = isShopMap && villager.Name is "Pierre" or "Marnie" or "Robin" or "Morris" or "Gus" or "Willy" or "Clint" or "Caroline";
                    int vVariant = isShopkeeper
                        ? ShopkeeperChildGreetVariants[Game1.random.Next(ShopkeeperChildGreetVariants.Length)]
                        : ValleyChildGreetVariants[Game1.random.Next(ValleyChildGreetVariants.Length)];

                    string villagerDisplay = villager.displayName ?? villager.Name;
                    var tokens = new
                    {
                        childName = profile.DisplayName,
                        farmerName,
                        villagerName = villagerDisplay
                    };

                    string vLine = I18n.Get($"grown_child.npc_greet.villager_to_child.v{vVariant}", tokens);
                    villager.doEmote(32);
                    ModEntry.ConversationBridge.ShowCompanionBubble(villager, vLine, 3600);
                    BubbleBreathingDirector.Instance.RecordSpeech(loc, villager, gameTick, 3600, isPrioritySpeech: false);

                    string capturedChildId = profile.ChildNpcId;
                    string capturedLocName = loc.NameOrUniqueName ?? string.Empty;
                    int cVariant = 1 + (int)(unchecked((uint)(Game1.Date.TotalDays + profile.SlotIndex + villager.Name.Length)) % 12u);
                    DelayedAction.functionAfterDelay(() =>
                    {
                        if (!Context.IsWorldReady) return;
                        var liveChild = Game1.getCharacterFromName(capturedChildId, mustBeVillager: false);
                        if (liveChild == null || liveChild.IsInvisible || liveChild.isSleeping.Value || liveChild.currentLocation == null)
                            return;
                        if (Game1.dialogueUp && Game1.currentSpeaker == liveChild)
                            return;
                        if (!string.Equals(liveChild.currentLocation.NameOrUniqueName, capturedLocName, StringComparison.OrdinalIgnoreCase))
                            return;

                        string cLine = I18n.Get($"grown_child.npc_greet.child_to_villager.v{cVariant}", tokens);
                        liveChild.doEmote(Game1.random.NextDouble() < 0.55 ? 20 : 32);
                        ModEntry.ConversationBridge.ShowCompanionBubble(liveChild, cLine, 3600);
                        BubbleBreathingDirector.Instance.RecordSpeech(liveChild.currentLocation, liveChild, ModEntry.CurrentTick, 3600, isPrioritySpeech: false);
                    }, 1100);

                    return;
                }
            }
        }
    }

    public bool TryTriggerTestGreeting(string? npcName, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player?.currentLocation == null)
        {
            report = "You must be loaded into a world as the host to run vb_test_greeting.";
            return false;
        }

        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;
        NPC? target = null;

        if (!string.IsNullOrWhiteSpace(npcName))
        {
            target = loc.characters.FirstOrDefault(n =>
                n != null && n.IsVillager && string.Equals(n.Name, npcName.Trim(), StringComparison.OrdinalIgnoreCase));

            target ??= Game1.getCharacterFromName(npcName.Trim());
        }
        else
        {
            target = loc.characters
                .Where(n => n != null && IsEligibleNpcObject(n))
                .OrderBy(n => Vector2.DistanceSquared(farmer.Tile, n.Tile))
                .FirstOrDefault();
        }

        if (target == null)
        {
            report = string.IsNullOrWhiteSpace(npcName)
                ? $"No villagers found on '{loc.NameOrUniqueName}'. Pass an NPC name: vb_test_greeting Abigail"
                : $"Villager '{npcName}' not found on current map or world.";
            return false;
        }

        if (TryTriggerGreetingForPair(farmer, target, ModEntry.CurrentTick, isTestOverride: true, out string detail))
        {
            report = $"Pass-by greeting fired for {target.Name}: {detail}";
            return true;
        }

        report = $"No greeting line available for {target.Name}.";
        return false;
    }

    private bool IsFarmerEligible(Farmer farmer, ulong gameTick)
    {
        if (_farmerGlobalCooldownUntilTick.TryGetValue(farmer.UniqueMultiplayerID, out ulong untilTick)
            && gameTick < untilTick)
        {
            return false;
        }

        GameLocation loc = farmer.currentLocation;
        if (loc == null || Air.Flight.FlightHost.IsFlying(farmer)) return false;
        if (loc.currentEvent != null) return false;
        if (loc is MovieTheater or MineShaft or VolcanoDungeon) return false;
        if (UmbraPreDawnGate.IsSuppressedLocation(loc)) return false;

        if (farmer == Game1.player)
        {
            if (Game1.activeClickableMenu != null || Game1.dialogueUp)
                return false;
        }

        return true;
    }

    private NPC? FindNearestEligibleNpc(Farmer farmer)
    {
        GameLocation loc = farmer.currentLocation;
        if (loc?.characters == null) return null;

        NPC? best = null;
        float bestDistSq = MaxGreetingDistanceTiles * MaxGreetingDistanceTiles;

        foreach (NPC npc in loc.characters)
        {
            if (npc == null || !IsEligibleNpcObject(npc)) continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(npc)) continue;
            if (HasGreetedToday(farmer.UniqueMultiplayerID, npc.Name)) continue;

            float distSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
            if (distSq > bestDistSq) continue;

            if (!IsNpcAvailableForGreeting(npc)) continue;

            best = npc;
            bestDistSq = distSq;
        }

        return best;
    }

    private static bool IsEligibleNpcObject(NPC npc)
    {
        if (!npc.IsVillager) return false;
        if (npc is Pet or Horse or Junimo or Monster) return false;
        if (npc.isSleeping.Value || npc.IsInvisible) return false;
        return true;
    }

    private static bool IsNpcAvailableForGreeting(NPC npc)
    {
        if (string.IsNullOrWhiteSpace(npc.Name)) return false;
        if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)) return false;
        if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)) return false;
        if (LivingEventManager.Instance.IsNpcWalkingInApproach(npc.Name)) return false;
        if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(npc.Name)) return false;
        if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(npc.Name)) return false;
        if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(npc.Name)) return false;
        if (LivingTownPerformancesService.Instance.IsNpcPerforming(npc.Name)) return false;
        if (ValleyGossipService.Instance.IsNpcInActiveGossip(npc.Name)) return false;
        if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(npc.Name)) return false;

        if (NpcActionExecutor.Instance != null)
        {
            if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npc.Name, out bool isManaged) || isManaged)
                return false;

            if (NpcActionExecutor.Instance.IsSpouseInHomeRoutine(npc.Name))
                return false;
        }

        return true;
    }

    private bool TryTriggerGreetingForPair(
        Farmer farmer,
        NPC npc,
        ulong gameTick,
        bool isTestOverride,
        out string detailReport)
    {
        detailReport = string.Empty;
        GameLocation loc = npc.currentLocation ?? farmer.currentLocation;
        if (loc == null) return false;

        var (line, sourceTag) = SelectGreetingLine(npc, farmer, loc, isTestOverride);

        bool isBirthday = PlayerBirthdayService.Instance.IsPlayerBirthdayToday(farmer);
        string activeLang = ValleyBuddies.Utilities.I18n.GetActiveLanguageCode();
        string farmerDisplay = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);

        int emote;
        string localText;
        string enRendered;
        string esRendered;
        string? rawEnTemplate = null;
        string? rawEsTemplate = null;
        var chatTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (isBirthday && !isTestOverride)
        {
            localText = PlayerBirthdayService.Instance.GetRandomBirthdayPassByGreeting(farmer, out emote, npc);
            enRendered = localText;
            esRendered = localText;
            sourceTag = $"{npc.Name}:player_birthday";
            LivingEvents.LivingVisualFxService.SpawnBirthdayConfetti(loc, npc.Position, 6);
        }
        else if (TryBuildGrownChildOrSpouseFamilyGreeting(npc, farmer, loc, out string famText, out int famEmote, out string famTag))
        {
            localText = famText;
            enRendered = famText;
            esRendered = famText;
            emote = famEmote;
            sourceTag = famTag;
        }
        else
        {
            if (line == null) return false;

            string pairKey = BuildPairKey(farmer.UniqueMultiplayerID, npc.Name);
            RecordRecentLine(pairKey, line.Id);

            // v9.0.2: {farm} fallback localized for all 11 languages via i18n
            string? rawFarm = farmer.farmName?.Value;
            string farmNameEn = ValleyBuddies.Utilities.AssetLocalizationService.ResolveFarmNameOrDefault(rawFarm, "en");
            string farmNameEs = ValleyBuddies.Utilities.AssetLocalizationService.ResolveFarmNameOrDefault(rawFarm, "es");
            string farmNameLocal = ValleyBuddies.Utilities.AssetLocalizationService.ResolveFarmNameOrDefault(rawFarm, activeLang);

            enRendered = FormatTokens(line.En, farmerDisplay, farmNameEn);
            esRendered = FormatTokens(line.Es, farmerDisplay, farmNameEs);

            string localTemplate = ValleyBuddies.Utilities.AssetLocalizationService.Resolve(line.En, line.Es);
            localText = FormatTokens(localTemplate, farmerDisplay, farmNameLocal);
            rawEnTemplate = line.En;
            rawEsTemplate = line.Es;
            chatTokens["{farmer}"] = farmerDisplay;
            chatTokens["{farm}"] = farmNameLocal;
            emote = ResolveGreetingEmote(line, npc, farmer);
        }

        // Solo gira suavemente hacia el granjero si está quieto, sin ruta ni atendiendo tienda
        if (!npc.isMoving() && npc.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(npc, loc))
        {
            npc.faceGeneralDirection(farmer.Position);
        }

        npc.doEmote(emote);
        npc.showTextAboveHead(localText, duration: BubbleDurationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, BubbleDurationMs, isPrioritySpeech: isBirthday && !isTestOverride);

        AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
            $"[PassByGreeting:{sourceTag}] {npc.displayName}: {localText}");

        EchoGreetingToNearbyFarmers(loc, npc, localText, enRendered, esRendered, rawEnTemplate, rawEsTemplate, chatTokens);

        detailReport = $"[{sourceTag}] (emote={emote}) \"{localText}\"";
        return true;
    }

    private static int ResolveGreetingEmote(GreetingLineData line, NPC npc, Farmer farmer)
    {
        if (npc.isBirthday()) return 20;
        if (line.Emote == 20 || line.Emote == 32) return line.Emote;
        return farmer.getFriendshipHeartLevelForNPC(npc.Name) >= 7 ? 20 : 32;
    }

    private (GreetingLineData? Line, string SourceTag) SelectGreetingLine(
        NPC npc,
        Farmer farmer,
        GameLocation loc,
        bool isTestOverride)
    {
        string pairKey = BuildPairKey(farmer.UniqueMultiplayerID, npc.Name);
        _recentLinesByPair.TryGetValue(pairKey, out var recent);

        // Prioridad 1: Cumpleaños / GreenRain / Storm / Snow / Rain
        List<string> priority1Keys = BuildSpecialWeatherKeys(npc, loc);
        // Prioridad 2: Relación específica
        string relKey = ResolveRelationshipKey(npc, farmer);
        // Prioridad 3: Estación + Franja horaria
        List<string> priority3Keys = BuildSeasonTimeKeys(loc);

        bool hasCharBank = _characterBanks.TryGetValue(npc.Name, out var charBank);
        string archetype = ResolveArchetypeKey(npc);
        _archetypeBanks.TryGetValue(archetype, out var archBank);

        // Cumpleaños siempre es estricto si hay línea específica o en arquetipo
        if (npc.isBirthday())
        {
            if (hasCharBank && TryPickFromKeys(charBank!, new[] { "birthday" }, recent, allowRecent: isTestOverride, out var bLine, out _))
                return (bLine, $"{npc.Name}:birthday");
            if (archBank != null && TryPickFromKeys(archBank, new[] { "birthday" }, recent, allowRecent: true, out var archBLine, out _))
                return (archBLine, $"arch:{archetype}:birthday");
        }

        // Prioridad 1 (Clima especial / lluvia): busca línea no reciente en personaje -> arquetipo
        if (priority1Keys.Count > 0)
        {
            if (hasCharBank && TryPickFromKeys(charBank!, priority1Keys, recent, allowRecent: false, out var wLine, out string wCat))
                return (wLine, $"{npc.Name}:{wCat}");
            if (archBank != null && TryPickFromKeys(archBank, priority1Keys, recent, allowRecent: false, out var awLine, out string awCat))
                return (awLine, $"arch:{archetype}:{awCat}");
        }

        // Prioridad 2 (Relación)
        if (hasCharBank && TryPickFromKeys(charBank!, new[] { relKey }, recent, allowRecent: false, out var rLine, out string rCat))
            return (rLine, $"{npc.Name}:{rCat}");

        // Prioridad 3 (Estación + Franja horaria)
        if (hasCharBank && TryPickFromKeys(charBank!, priority3Keys, recent, allowRecent: false, out var stLine, out string stCat))
            return (stLine, $"{npc.Name}:{stCat}");

        // Prioridad 4 (Arquetipo: relación -> estación/franja -> general)
        if (archBank != null)
        {
            var archFallbackKeys = new List<string>();
            archFallbackKeys.AddRange(priority1Keys);
            archFallbackKeys.Add(relKey);
            archFallbackKeys.AddRange(priority3Keys);
            archFallbackKeys.Add("general");

            if (TryPickFromKeys(archBank, archFallbackKeys, recent, allowRecent: false, out var aLine, out string aCat))
                return (aLine, $"arch:{archetype}:{aCat}");
        }

        // Fallback permitiendo recientes si ya rotó todo el repertorio del personaje
        if (hasCharBank)
        {
            var allCharKeys = new List<string>();
            allCharKeys.AddRange(priority1Keys);
            allCharKeys.Add(relKey);
            allCharKeys.AddRange(priority3Keys);
            allCharKeys.Add("general");

            if (TryPickFromKeys(charBank!, allCharKeys, recent, allowRecent: true, out var anyCharLine, out string anyCharCat))
                return (anyCharLine, $"{npc.Name}:{anyCharCat}:repeat");
        }

        if (archBank != null)
        {
            var allArchKeys = new List<string> { relKey };
            allArchKeys.AddRange(priority3Keys);
            allArchKeys.Add("general");

            if (TryPickFromKeys(archBank, allArchKeys, recent, allowRecent: true, out var anyArchLine, out string anyArchCat))
                return (anyArchLine, $"arch:{archetype}:{anyArchCat}:repeat");
        }

        return (null, "none");
    }

    private static List<string> BuildSpecialWeatherKeys(NPC npc, GameLocation loc)
    {
        var keys = new List<string>(5);
        if (npc.isBirthday()) keys.Add("birthday");

        if (loc.IsOutdoors && !LocationClimateHelper.IsDesertOrArid(loc) && !loc.IsGreenhouse)
        {
            if (loc.InValleyContext() && Game1.isGreenRain)
                keys.Add("green_rain");
            else if (LocationClimateHelper.IsLightningEffectively(loc))
                keys.Add("storm");
            else if (LocationClimateHelper.IsSnowingEffectively(loc))
                keys.Add("snow");
            else if (LocationClimateHelper.IsRainingEffectively(loc))
                keys.Add("rain");
        }

        return keys;
    }

    private static string ResolveRelationshipKey(NPC npc, Farmer farmer)
    {
        if (npc.Age == NPC.child)
            return "child";

        if (farmer.friendshipData.TryGetValue(npc.Name, out var fData))
        {
            if (fData.IsMarried() || fData.IsRoommate())
                return "spouse";
            if (fData.IsDating())
                return "dating";
        }

        int hearts = farmer.getFriendshipHeartLevelForNPC(npc.Name);
        if (hearts >= 7) return "close_friend";
        if (hearts >= 4) return "friend";
        return "acquaintance";
    }

    private static List<string> BuildSeasonTimeKeys(GameLocation loc)
    {
        string season = LocationClimateHelper.GetEffectiveSeasonKey(loc);
        string timeBand = Game1.timeOfDay < 1200
            ? "morning"
            : (Game1.timeOfDay < 1700 ? "afternoon" : (Game1.timeOfDay < 2000 ? "evening" : "night"));

        return new List<string>(4)
        {
            $"{season}_{timeBand}",
            season,
            timeBand,
            "general"
        };
    }

    private static string ResolveArchetypeKey(NPC npc)
    {
        if (npc.Age == NPC.child)
            return "child";

        if (string.Equals(npc.Name, "Elliott", StringComparison.OrdinalIgnoreCase)
            || string.Equals(npc.Name, "Wizard", StringComparison.OrdinalIgnoreCase)
            || string.Equals(npc.Name, "Leah", StringComparison.OrdinalIgnoreCase)
            || string.Equals(npc.Name, "Lance", StringComparison.OrdinalIgnoreCase))
        {
            return "poetic";
        }

        if (npc.Manners == 1)
            return npc.SocialAnxiety == 0 ? "warm" : "poetic";

        if (npc.Manners == 2)
            return "reserved";

        return npc.SocialAnxiety == 0 ? "cheerful" : "practical";
    }

    private static bool TryPickFromKeys(
        Dictionary<string, List<GreetingLineData>> bank,
        IEnumerable<string> orderedKeys,
        Queue<string>? recent,
        bool allowRecent,
        out GreetingLineData? picked,
        out string matchedCategory)
    {
        picked = null;
        matchedCategory = string.Empty;

        foreach (string key in orderedKeys)
        {
            if (string.IsNullOrWhiteSpace(key) || !bank.TryGetValue(key, out var list) || list == null || list.Count == 0)
                continue;

            var candidates = allowRecent || recent == null
                ? list
                : list.Where(x => !recent.Contains(x.Id)).ToList();

            if (candidates.Count == 0) continue;

            picked = candidates[Game1.random.Next(candidates.Count)];
            matchedCategory = key;
            return true;
        }

        return false;
    }

    private void RecordRecentLine(string pairKey, string lineId)
    {
        if (string.IsNullOrWhiteSpace(lineId)) return;

        if (!_recentLinesByPair.TryGetValue(pairKey, out var queue))
        {
            queue = new Queue<string>(RecentLineBufferCapacity + 1);
            _recentLinesByPair[pairKey] = queue;
        }

        if (queue.Contains(lineId)) return;

        queue.Enqueue(lineId);
        while (queue.Count > RecentLineBufferCapacity)
            queue.Dequeue();
    }

    private void EchoGreetingToNearbyFarmers(
        GameLocation loc,
        NPC speaker,
        string localText,
        string enRendered,
        string esRendered,
        string? enTemplate,
        string? esTemplate,
        Dictionary<string, string> chatTokens)
    {
        if (speaker == null || loc == null) return;

        float maxSq = CoopChatEchoMaxDistanceTiles * CoopChatEchoMaxDistanceTiles;

        foreach (Farmer peer in Game1.getOnlineFarmers())
        {
            if (peer?.currentLocation == null) continue;
            if (!string.Equals(peer.currentLocation.NameOrUniqueName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (Vector2.DistanceSquared(peer.Tile, speaker.Tile) > maxSq)
                continue;

            if (peer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            {
                if (ModEntry.Config?.EchoNpcConversationsToChat != false && !string.Equals(ModEntry.Config?.BubbleDisplayMode, "OverheadOnly", StringComparison.OrdinalIgnoreCase))
                    Utilities.NpcChatEcho.Add(speaker, speaker.displayName, localText, GreetingChatColor);
            }
            else if (Context.IsMultiplayer)
            {
                ModEntry.MultiplayerSync?.SendBanterChatEcho(
                    peer.UniqueMultiplayerID,
                    speaker,
                    localText,
                    enRendered,
                    esRendered,
                    isCompanionChat: false,
                    isPersonalChatter: true,
                    maxDistanceTiles: CoopChatEchoMaxDistanceTiles,
                    enTemplate: enTemplate,
                    esTemplate: esTemplate,
                    chatTokens: chatTokens);
            }
        }
    }

    private bool HasGreetedToday(long farmerId, string npcName)
        => _greetedFarmerNpcToday.Contains(BuildPairKey(farmerId, npcName));

    private void MarkGreetedToday(long farmerId, string npcName)
        => _greetedFarmerNpcToday.Add(BuildPairKey(farmerId, npcName));

    private static string BuildPairKey(long farmerId, string npcName)
        => $"{farmerId}|{npcName}";

    private bool TryBuildGrownChildOrSpouseFamilyGreeting(
        NPC npc,
        Farmer farmer,
        GameLocation loc,
        out string text,
        out int emote,
        out string sourceTag)
    {
        text = string.Empty;
        emote = 32;
        sourceTag = string.Empty;

        var reg = GrownChildren.GrownChildRegistryService.Instance;

        // 1. Grown child greeting their parent warmly with {{parentTitle}}
        if (reg.TryGetProfile(npc.Name, out var childProfile)
            && childProfile != null
            && (!Game1.IsMultiplayer || childProfile.OwnerFarmerId == farmer.UniqueMultiplayerID))
        {
            string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(childProfile, farmer);
            string pairKey = BuildPairKey(farmer.UniqueMultiplayerID, npc.Name);
            _recentLinesByPair.TryGetValue(pairKey, out var recent);

            // v8.2.0 Organic mix: career voice (when independent, 22%), personality (v1..v4), gendered m/f greetings (v1..v8), classic pool
            string archKey = (childProfile.PersonalityArchetype ?? "Cozy").Trim().ToLowerInvariant();
            if (archKey is not ("adventurous" or "cozy" or "scholarly" or "shy" or "playful"))
                archKey = "cozy";
            string genderSuffix = GrownChildren.GrownChildRegistryService.ResolveGenderSuffix(childProfile);

            string chosenI18nKey;
            int chosenIdx;
            var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(childProfile);
            string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, childProfile.EffectiveTerritoryLocationName);
            bool onIslandNow = loc != null
                && (GrownChildren.GrownChildTerritoryHelper.IsAllSeasonTerritory(loc)
                    || string.Equals(loc.NameOrUniqueName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase));
            bool isEmpireBranch = childProfile.IsIndependent
                && (childProfile.IsExpansionActive
                    || !string.Equals(childProfile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase));

            int wIsland = onIslandNow ? 34 : 0;
            int wEmpire = isEmpireBranch ? 26 : 0;
            int wCareer = childProfile.IsIndependent ? 24 : 0;
            int wPers = childProfile.IsIndependent ? 18 : 32;
            int wGender = childProfile.IsIndependent ? 22 : 48;
            const int wClassic = 16;
            int totalW = wIsland + wEmpire + wCareer + wPers + wGender + wClassic;
            int wRoll = Game1.random.Next(totalW);

            if (wRoll < wIsland)
            {
                var iVariants = new List<int> { 1, 2, 3 };
                var freshI = recent != null
                    ? iVariants.Where(v => !recent.Contains($"gc_greet_island_{genderSuffix}_v{v}")).ToList()
                    : iVariants;
                var iPool = freshI.Count > 0 ? freshI : iVariants;
                chosenIdx = iPool[Game1.random.Next(iPool.Count)];
                RecordRecentLine(pairKey, $"gc_greet_island_{genderSuffix}_v{chosenIdx}");
                chosenI18nKey = $"grown_child.greeting.island.{genderSuffix}.v{chosenIdx}";
            }
            else if ((wRoll -= wIsland) < wEmpire)
            {
                var eVariants = new List<int> { 1, 2, 3 };
                var freshE = recent != null
                    ? eVariants.Where(v => !recent.Contains($"gc_greet_empire_{genderSuffix}_v{v}")).ToList()
                    : eVariants;
                var ePool = freshE.Count > 0 ? freshE : eVariants;
                chosenIdx = ePool[Game1.random.Next(ePool.Count)];
                RecordRecentLine(pairKey, $"gc_greet_empire_{genderSuffix}_v{chosenIdx}");
                chosenI18nKey = $"grown_child.greeting.empire.{genderSuffix}.v{chosenIdx}";
            }
            else if ((wRoll -= wEmpire) < wCareer)
            {
                string careerKey = GrownChildren.GrownChildCareerRegistry.Resolve(childProfile).CareerI18nSlug;
                var cVariants = new List<int> { 1, 2, 3 };
                var freshC = recent != null
                    ? cVariants.Where(v => !recent.Contains($"gc_greet_career_{careerKey}_{genderSuffix}_v{v}")).ToList()
                    : cVariants;
                var cPool = freshC.Count > 0 ? freshC : cVariants;
                chosenIdx = cPool[Game1.random.Next(cPool.Count)];
                RecordRecentLine(pairKey, $"gc_greet_career_{careerKey}_{genderSuffix}_v{chosenIdx}");
                chosenI18nKey = $"grown_child.greeting.career.{careerKey}.{genderSuffix}.v{chosenIdx}";
            }
            else if ((wRoll -= wCareer) < wPers)
            {
                var pVariants = new List<int> { 1, 2, 3, 4 };
                var freshP = recent != null
                    ? pVariants.Where(v => !recent.Contains($"gc_greet_pers_{archKey}_v{v}")).ToList()
                    : pVariants;
                var pPool = freshP.Count > 0 ? freshP : pVariants;
                chosenIdx = pPool[Game1.random.Next(pPool.Count)];
                RecordRecentLine(pairKey, $"gc_greet_pers_{archKey}_v{chosenIdx}");
                chosenI18nKey = $"grown_child.greeting.pers.{archKey}.v{chosenIdx}";
            }
            else if ((wRoll -= wPers) < wGender)
            {
                var gVariants = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 };
                var freshG = recent != null
                    ? gVariants.Where(v => !recent.Contains($"gc_greet_{genderSuffix}_v{v}")).ToList()
                    : gVariants;
                var gPool = freshG.Count > 0 ? freshG : gVariants;
                chosenIdx = gPool[Game1.random.Next(gPool.Count)];
                RecordRecentLine(pairKey, $"gc_greet_{genderSuffix}_v{chosenIdx}");
                chosenI18nKey = $"grown_child.greeting.{genderSuffix}.v{chosenIdx}";
            }
            else
            {
                var variants = (childProfile.IsIndependent && childProfile.SavingsGold > 0)
                    ? new List<int> { 1, 2, 3, 4, 5 }
                    : new List<int> { 1, 2, 3, 5 };
                var fresh = recent != null
                    ? variants.Where(v => !recent.Contains($"gc_greet_v{v}")).ToList()
                    : variants;
                var pool = fresh.Count > 0 ? fresh : variants;
                chosenIdx = pool[Game1.random.Next(pool.Count)];
                RecordRecentLine(pairKey, $"gc_greet_v{chosenIdx}");
                chosenI18nKey = $"grown_child.greeting.v{chosenIdx}";
            }

            text = ValleyBuddies.Utilities.I18n.Get(chosenI18nKey, new
            {
                parentTitle,
                childName = childProfile.DisplayName,
                location = childLocLabel,
                savings = childProfile.SavingsGold.ToString()
            });
            emote = chosenIdx % 2 == 0 ? 20 : 32;
            sourceTag = $"{npc.Name}:grown_child_family";
            return !string.IsNullOrWhiteSpace(text);
        }

        // 2. Farmer's spouse greeting warmly when their grown child is standing nearby on the same map
        if (!string.IsNullOrWhiteSpace(farmer.spouse)
            && string.Equals(farmer.spouse, npc.Name, StringComparison.OrdinalIgnoreCase)
            && loc?.characters != null
            && Game1.random.NextDouble() < 0.45)
        {
            foreach (var ch in loc.characters)
            {
                if (ch == null || ch == npc || ch.IsInvisible) continue;
                if (Vector2.Distance(ch.Tile, npc.Tile) > 7f) continue;
                if (reg.TryGetProfile(ch.Name, out var nearbyChild)
                    && nearbyChild != null
                    && nearbyChild.OwnerFarmerId == farmer.UniqueMultiplayerID)
                {
                    int v = Game1.random.Next(1, 3);
                    text = ValleyBuddies.Utilities.I18n.Get($"grown_child.spouse_passby_with_child.v{v}", new
                    {
                        childName = nearbyChild.DisplayName,
                        farmerName = farmer.displayName ?? farmer.Name
                    });
                    emote = 20;
                    sourceTag = $"{npc.Name}:spouse_with_child";
                    return !string.IsNullOrWhiteSpace(text);
                }
            }
        }

        // 2b. Child's married partner greeting the player warmly as family-in-law (35%)
        if (ModEntry.Config?.EnableGrownChildMarriage != false
            && reg.IsPartnerOfGrownChild(npc, out var inLawChild)
            && inLawChild != null
            && inLawChild.IsMarried
            && (inLawChild.OwnerFarmerId == farmer.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer))
            && Game1.random.NextDouble() < 0.35)
        {
            string pairKey = BuildPairKey(farmer.UniqueMultiplayerID, npc.Name);
            _recentLinesByPair.TryGetValue(pairKey, out var recentInLaw);
            var variants = new List<int> { 1, 2, 3 };
            var fresh = recentInLaw != null
                ? variants.Where(v => !recentInLaw.Contains($"gc_inlaw_v{v}")).ToList()
                : variants;
            var pool = fresh.Count > 0 ? fresh : variants;
            int chosen = pool[Game1.random.Next(pool.Count)];
            RecordRecentLine(pairKey, $"gc_inlaw_v{chosen}");
            text = ValleyBuddies.Utilities.I18n.Get($"grown_child.partner_greeting.v{chosen}", new
            {
                childName = inLawChild.DisplayName,
                farmerName = farmer.displayName ?? farmer.Name
            });
            emote = 20;
            sourceTag = $"{npc.Name}:child_partner_inlaw";
            return !string.IsNullOrWhiteSpace(text);
        }

        // 3. Adult villagers warmly praising the player's grown child (22%, daily per villager+farmer cooldown)
        if (ModEntry.Config?.EnableVillagerChildRecognition != false
            && npc.Age != 2
            && !reg.IsPlayerChildOrNonRomanticDependent(npc)
            && !reg.IsPartnerOfGrownChild(npc)
            && !string.Equals(farmer.spouse, npc.Name, StringComparison.OrdinalIgnoreCase))
        {
            string pairKey = BuildPairKey(farmer.UniqueMultiplayerID, npc.Name);
            if (!_praisedChildFarmerNpcToday.Contains(pairKey) && Game1.random.NextDouble() < 0.22)
            {
                var ownerChildren = reg.GetAllProfiles()
                    .Where(p => p != null && (p.OwnerFarmerId == farmer.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)))
                    .ToList();
                if (ownerChildren.Count > 0)
                {
                    var chosenChild = ownerChildren[Game1.random.Next(ownerChildren.Count)];
                    if (TryBuildVillagerPraiseText(npc, farmer, chosenChild, pairKey, out text))
                    {
                        _praisedChildFarmerNpcToday.Add(pairKey);
                        emote = 20;
                        sourceTag = $"{npc.Name}:villager_child_praise";
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private bool TryBuildVillagerPraiseText(
        NPC villager,
        Farmer farmer,
        GrownChildren.GrownChildProfile childProfile,
        string pairKey,
        out string text)
    {
        text = string.Empty;
        string poolKey;
        int maxVariants;
        if (childProfile.IsExpansionActive)
        {
            poolKey = "empire";
            maxVariants = 6;
        }
        else if (childProfile.BigCottageUpgraded)
        {
            poolKey = "big_cottage";
            maxVariants = 4;
        }
        else if (childProfile.IsIndependent && childProfile.IsRancher)
        {
            poolKey = "rancher";
            maxVariants = 4;
        }
        else if (childProfile.IsIndependent && childProfile.IsFisher)
        {
            poolKey = "fisher";
            maxVariants = 3;
        }
        else if (childProfile.IsIndependent)
        {
            poolKey = "farmer";
            maxVariants = 4;
        }
        else
        {
            poolKey = "home";
            maxVariants = 5;
        }

        _recentLinesByPair.TryGetValue(pairKey, out var recent);
        var variants = Enumerable.Range(1, maxVariants).ToList();
        var fresh = recent != null
            ? variants.Where(v => !recent.Contains($"gc_praise_{poolKey}_v{v}")).ToList()
            : variants;
        var pool = fresh.Count > 0 ? fresh : variants;
        int chosen = pool[Game1.random.Next(pool.Count)];

        var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(childProfile);
        string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, childProfile.EffectiveTerritoryLocationName);
        RecordRecentLine(pairKey, $"gc_praise_{poolKey}_v{chosen}");
        text = ValleyBuddies.Utilities.I18n.Get($"grown_child.villager_praise.{poolKey}.v{chosen}", new
        {
            childName = childProfile.DisplayName,
            farmerName = farmer.displayName ?? farmer.Name,
            villagerName = villager.displayName ?? villager.Name,
            location = childLocLabel
        });
        return !string.IsNullOrWhiteSpace(text);
    }

    public bool TryTriggerVillagerChildPraiseForQa(GrownChildren.GrownChildProfile profile, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player?.currentLocation == null)
        {
            report = "Host-only QA command requires a loaded world.";
            return false;
        }

        var farmer = Game1.player;
        var loc = farmer.currentLocation;
        var reg = GrownChildren.GrownChildRegistryService.Instance;

        NPC? villager = loc.characters
            .FirstOrDefault(n => n != null && n.IsVillager && !n.IsInvisible && n.Age != 2
                && !reg.IsPlayerChildOrNonRomanticDependent(n)
                && !string.Equals(farmer.spouse, n.Name, StringComparison.OrdinalIgnoreCase));

        if (villager == null)
        {
            string[] preferred = profile.IsRancher
                ? new[] { "Marnie", "Robin", "Caroline", "Gus", "Lewis" }
                : (profile.IsFisher
                    ? new[] { "Willy", "Elliott", "Gus", "Robin", "Lewis" }
                    : new[] { "Caroline", "Robin", "Gus", "Lewis", "Pierre" });
            foreach (string name in preferred)
            {
                var cand = Game1.getCharacterFromName(name, mustBeVillager: true);
                if (cand != null && cand.Age != 2 && !string.Equals(farmer.spouse, cand.Name, StringComparison.OrdinalIgnoreCase))
                {
                    villager = cand;
                    break;
                }
            }
        }

        if (villager == null)
        {
            report = "No eligible adult villager found.";
            return false;
        }

        if (villager.currentLocation != loc || Vector2.Distance(villager.Tile, farmer.Tile) > 8f)
        {
            Point vTile = Execution.NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(farmer.TilePoint.X + 2, farmer.TilePoint.Y), farmer.TilePoint, villager);
            Game1.warpCharacter(villager, loc.NameOrUniqueName, vTile.ToVector2());
        }

        string pairKey = BuildPairKey(farmer.UniqueMultiplayerID, villager.Name);
        if (!TryBuildVillagerPraiseText(villager, farmer, profile, pairKey, out string praise))
        {
            report = "Failed to build villager praise line.";
            return false;
        }

        villager.faceGeneralDirection(farmer.Position);
        villager.doEmote(20);
        villager.showTextAboveHead(praise, duration: 4800);
        LivingEvents.BubbleBreathingDirector.Instance.RecordSpeech(loc, villager, ModEntry.CurrentTick, 4800, isPrioritySpeech: true);

        report = $"Triggered villager praise from {villager.displayName} about '{profile.DisplayName}': \"{praise}\"";
        return true;
    }

    private static string FormatTokens(string template, string farmerName, string farmName)
        => (template ?? string.Empty)
            .Replace("{farmer}", farmerName, StringComparison.OrdinalIgnoreCase)
            .Replace("{farm}", farmName, StringComparison.OrdinalIgnoreCase);
}
