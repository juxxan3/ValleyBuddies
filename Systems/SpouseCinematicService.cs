namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.8.0 Weekly Native Marriage Cutscenes Engine (SpouseCinematicService):
/// Runs 6 handcrafted native StardewValley.Event cutscenes for spouses &amp; roommates with:
/// - Strict per-pair "{farmerId}|{spouseName}" weekly cooldown (default 7 days) + Shuffle-Bag rotation
/// - Max 1 marriage cutscene per day across the whole farm (Multi-Spouse + Co-op Cabin safe)
/// - Zero save pollution (transient "-1" event ID, markEventSeen = false, cleaned from eventsSeen)
/// - Personalized character touch for 12 Vanilla + Krobus + 8 SVE marriageables + 4 universal archetypes
/// - Warm platonic roommate variants for Krobus / Apples / roommates
/// - 2 interactive choices per cutscene, real item/buff/stamina rewards, and Companion Journal memory entry.
/// </summary>
public sealed class SpouseCinematicService
{
    public static SpouseCinematicService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.SpouseCinematics";
    private const string ModDataPrefix = "Juxxan.ValleyBuddies/SpouseCinematic/";
    private const double EligibleDailyTriggerChance = 0.45;
    private const ulong WarpBreathDelayTicks = 150UL; // ~2.5s breathing room after entering house/farm

    public static readonly string[] AllSceneIds =
    {
        "spouse_lazy_morning",
        "spouse_cooking_together",
        "spouse_rainy_evening",
        "spouse_porch_stars",
        "spouse_wedding_memory",
        "spouse_season_dreams"
    };

    private static readonly HashSet<string> NamedTouchCharacters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Abigail", "Alex", "Elliott", "Emily", "Haley", "Harvey",
        "Leah", "Maru", "Penny", "Sam", "Sebastian", "Shane", "Krobus",
        "Sophia", "Claire", "Lance", "Olivia", "Victor", "Wizard", "Scarlett", "Apples"
    };

    private sealed class SpouseCinematicPairRecord
    {
        public int LastPlayedTotalDay { get; set; } = -999;
        public List<string> SeenSceneIdsInCycle { get; set; } = new();
    }

    private sealed class SpouseCinematicSaveData
    {
        public Dictionary<string, SpouseCinematicPairRecord> Pairs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private SpouseCinematicSaveData _saveData = new();

    private readonly HashSet<string> _rolledTodayByPair = new(StringComparer.OrdinalIgnoreCase);
    private bool _playedAnyCutsceneToday;
    private bool _isStartingFade;
    private ulong _pendingEvalTick;
    private string? _pendingEvalLocationName;

    private SpouseCinematicService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        ResetDailyState();
        _saveData = new SpouseCinematicSaveData();

        if (!Context.IsMainPlayer)
        {
            if (Game1.player != null)
            {
                try
                {
                    foreach (var kvp in Game1.player.modData.Pairs)
                    {
                        if (string.IsNullOrEmpty(kvp.Key) || !kvp.Key.StartsWith(ModDataPrefix, StringComparison.OrdinalIgnoreCase))
                            continue;

                        string spouseName = kvp.Key[ModDataPrefix.Length..];
                        if (string.IsNullOrWhiteSpace(spouseName))
                            continue;

                        var rec = new SpouseCinematicPairRecord();
                        string rawVal = kvp.Value ?? string.Empty;
                        int sep = rawVal.IndexOf('|');
                        string dayPart = sep >= 0 ? rawVal[..sep] : rawVal;
                        string scenesPart = sep >= 0 && sep + 1 < rawVal.Length ? rawVal[(sep + 1)..] : string.Empty;

                        if (int.TryParse(dayPart, out int parsedDay))
                            rec.LastPlayedTotalDay = parsedDay;

                        if (!string.IsNullOrWhiteSpace(scenesPart))
                        {
                            foreach (string s in scenesPart.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            {
                                if (!rec.SeenSceneIdsInCycle.Contains(s, StringComparer.OrdinalIgnoreCase))
                                    rec.SeenSceneIdsInCycle.Add(s);
                            }
                        }

                        _saveData.Pairs[MakePairKey(Game1.player, spouseName)] = rec;
                    }
                }
                catch (Exception ex)
                {
                    _monitor?.Log($"[SpouseCinematics] Failed reading farmhand modData: {ex.Message}", LogLevel.Trace);
                }
            }
            return;
        }

        if (_helper == null)
            return;

        try
        {
            var loaded = _helper.Data.ReadSaveData<SpouseCinematicSaveData>(SaveDataKey);
            if (loaded?.Pairs != null)
            {
                _saveData = new SpouseCinematicSaveData
                {
                    Pairs = new Dictionary<string, SpouseCinematicPairRecord>(loaded.Pairs, StringComparer.OrdinalIgnoreCase)
                };
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseCinematics] Failed reading SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    public void OnDayStarted()
    {
        ResetDailyState();
        if (!Context.IsWorldReady || Game1.player == null) return;

        // Arm a gentle morning evaluation inside home (~3.5s after waking so morning kiss/notes breathe)
        if (Game1.player.currentLocation is FarmHouse or Cabin)
        {
            _pendingEvalTick = ModEntry.CurrentTick + 210UL;
            _pendingEvalLocationName = Game1.player.currentLocation.NameOrUniqueName;
        }
    }

    public void OnPlayerWarped(WarpedEventArgs e)
    {
        if (e == null || !e.IsLocalPlayer || e.NewLocation == null)
            return;
        if (_playedAnyCutsceneToday || _isStartingFade)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpouseCutscenes || cfg.QuietPhotoMode)
            return;

        if (e.NewLocation is FarmHouse or Cabin || (e.NewLocation is Farm && Game1.timeOfDay >= 1930))
        {
            _pendingEvalTick = ModEntry.CurrentTick + WarpBreathDelayTicks;
            _pendingEvalLocationName = e.NewLocation.NameOrUniqueName;
        }
        else
        {
            _pendingEvalTick = 0UL;
            _pendingEvalLocationName = null;
        }
    }

    public void ResetAll()
    {
        ResetDailyState();
        _saveData = new SpouseCinematicSaveData();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpouseCutscenes)
        {
            _pendingEvalTick = 0UL;
            _pendingEvalLocationName = null;
        }
    }

    private void ResetDailyState()
    {
        _rolledTodayByPair.Clear();
        _playedAnyCutsceneToday = false;
        _isStartingFade = false;
        _pendingEvalTick = 0UL;
        _pendingEvalLocationName = null;
    }

    public void Update(ulong gameTick)
    {
        if (_pendingEvalTick == 0UL || gameTick < _pendingEvalTick)
            return;

        string? expectedLoc = _pendingEvalLocationName;
        _pendingEvalTick = 0UL;
        _pendingEvalLocationName = null;

        if (!CanTriggerNaturallyNow())
            return;

        Farmer? localFarmer = Game1.player;
        GameLocation? loc = localFarmer?.currentLocation;
        if (localFarmer == null || loc == null)
            return;

        if (!string.IsNullOrEmpty(expectedLoc)
            && !string.Equals(loc.NameOrUniqueName, expectedLoc, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Only evaluate inside the farmer's own house/cabin or on the Farm
        bool inOwnHouse = IsOwnerHouseLocation(loc, localFarmer);
        bool inFarm = loc is Farm;
        if (!inOwnHouse && !inFarm)
            return;

        int cooldownDays = Math.Clamp(ModEntry.Config?.SpouseCinematicCooldownDays ?? 7, 3, 14);
        int totalDays = Game1.Date.TotalDays;

        foreach (NPC spouse in EnumerateFarmerSpouses(localFarmer))
        {
            if (_playedAnyCutsceneToday) break;
            if (!IsSpouseEligibleInLocation(spouse, loc))
                continue;

            string pairKey = MakePairKey(localFarmer, spouse);
            if (_rolledTodayByPair.Contains(pairKey))
                continue;

            var rec = GetOrCreateRecord(pairKey);
            if (rec.LastPlayedTotalDay >= 0 && (totalDays - rec.LastPlayedTotalDay) < cooldownDays)
                continue;

            bool isRoommate = IsRoommate(localFarmer, spouse);
            List<string> eligibleScenes = GetEligibleScenesNow(loc, localFarmer, spouse, isRoommate);
            if (eligibleScenes.Count == 0)
                continue;

            // What can happen right now has already happened in this round: later today there may be something new
            string? chosenScene = PickFromShuffleBag(rec, eligibleScenes, totalDays);
            if (chosenScene == null)
                continue;

            // Mark rolled once for this pair today so re-entering the door doesn't spam rolls
            _rolledTodayByPair.Add(pairKey);

            if (Game1.random.NextDouble() >= EligibleDailyTriggerChance)
                continue;

            if (LaunchMarriageCutscene(loc, spouse, localFarmer, chosenScene, isRoommate, isTestTrigger: false))
                return;
        }
    }

    public bool TryTriggerTestCutscene(string? sceneArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null || Game1.currentLocation == null)
        {
            report = "Load a save first.";
            return false;
        }

        if (_isStartingFade || Game1.eventUp || Game1.CurrentEvent != null || Game1.dialogueUp || Game1.activeClickableMenu != null)
        {
            report = "Cannot start cutscene while another menu, dialogue, or event is active.";
            return false;
        }

        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;

        NPC? spouse = EnumerateFarmerSpouses(farmer).FirstOrDefault(s => s.currentLocation == loc)
            ?? EnumerateFarmerSpouses(farmer).FirstOrDefault();

        if (spouse == null)
        {
            report = "You are not currently married or living with a roommate in this save.";
            return false;
        }

        string resolvedScene = NormalizeTestSceneArg(sceneArg, loc);
        bool isRoommate = IsRoommate(farmer, spouse);

        if (LaunchMarriageCutscene(loc, spouse, farmer, resolvedScene, isRoommate, isTestTrigger: true))
        {
            report = $"Started marriage cutscene '{resolvedScene}' with {spouse.Name} (roommate={isRoommate}) in {loc.NameOrUniqueName}.";
            return true;
        }

        report = $"Could not find clear walkable staging tiles for '{resolvedScene}' with {spouse.Name} in {loc.NameOrUniqueName}.";
        return false;
    }

    private static string NormalizeTestSceneArg(string? raw, GameLocation loc)
    {
        string token = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(token) || token == "random")
        {
            if (loc is Farm)
                return "spouse_porch_stars";
            return AllSceneIds[Game1.random.Next(AllSceneIds.Length)];
        }

        if (!token.StartsWith("spouse_", StringComparison.OrdinalIgnoreCase))
            token = "spouse_" + token;

        foreach (string id in AllSceneIds)
        {
            if (id.Equals(token, StringComparison.OrdinalIgnoreCase))
                return id;
        }

        return "spouse_lazy_morning";
    }

    private bool CanTriggerNaturallyNow()
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpouseCutscenes || cfg.QuietPhotoMode)
            return false;
        if (_playedAnyCutsceneToday || _isStartingFade)
            return false;
        if (!Context.IsWorldReady || !ValleyBuddies.Utilities.Moment.IsFree)
            return false;
        if (Game1.eventUp || Game1.CurrentEvent != null || Game1.dialogueUp || Game1.activeClickableMenu != null || Game1.fadeToBlack || Game1.globalFade || Game1.isWarping)
            return false;
        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday)
            return false;
        return true;
    }

    private static bool IsSpouseEligibleInLocation(NPC spouse, GameLocation loc)
    {
        if (spouse == null || spouse.currentLocation == null)
            return false;
        if (!string.Equals(spouse.currentLocation.NameOrUniqueName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return false;
        if (spouse.isSleeping.Value || spouse.IsInvisible)
            return false;
        if (NpcActionExecutor.Instance.IsManagedCompanion(spouse.Name))
            return false;
        if (string.IsNullOrWhiteSpace(spouse.Name) || spouse.Name.Contains(' ') || spouse.Name.Contains('/') || spouse.Name.Contains('"'))
            return false;
        return true;
    }

    private static List<string> GetEligibleScenesNow(GameLocation loc, Farmer farmer, NPC spouse, bool isRoommate)
    {
        var eligible = new List<string>();
        int time = Game1.timeOfDay;
        bool inHouse = loc is FarmHouse or Cabin;
        bool inFarm = loc is Farm;
        bool inclement = Game1.isRaining || Game1.isLightning || Game1.isSnowing;

        if (inHouse)
        {
            // 1. Lazy Morning (06:20 - 09:30)
            if (time >= 620 && time <= 930)
                eligible.Add("spouse_lazy_morning");

            // 2. Cooking Together (11:00 - 17:00)
            if (time >= 1100 && time <= 1700)
                eligible.Add("spouse_cooking_together");

            // 3. Rainy / Snowy Cozy Evening (18:00 - 21:30, inclement weather)
            if (inclement && time >= 1800 && time <= 2130)
                eligible.Add("spouse_rainy_evening");

            // 5. Wedding / Moving-In Memory (09:00 - 19:00, >= 14 days together)
            if (time >= 900 && time <= 1900 && HasBeenTogetherAtLeastDays(farmer, spouse, 14))
                eligible.Add("spouse_wedding_memory");

            // 6. Season Dreams (days 21-28, 09:00 - 20:30)
            if (Game1.dayOfMonth >= 21 && Game1.dayOfMonth <= 28 && time >= 900 && time <= 2030)
                eligible.Add("spouse_season_dreams");
        }
        else if (inFarm)
        {
            // 4. Porch Stars (19:30 - 22:00, clear night)
            if (!inclement && time >= 1930 && time <= 2200)
                eligible.Add("spouse_porch_stars");
        }

        _ = isRoommate;
        return eligible;
    }

    private static bool HasBeenTogetherAtLeastDays(Farmer farmer, NPC spouse, int minDays)
    {
        if (farmer.friendshipData.TryGetValue(spouse.Name, out var fd) && fd?.WeddingDate != null)
        {
            int marriedDays = Game1.Date.TotalDays - fd.WeddingDate.TotalDays;
            if (marriedDays >= minDays)
                return true;
            if (marriedDays >= 0)
                return false;
        }
        return Game1.Date.TotalDays >= minDays;
    }

    /// <summary>A scene that has not been seen in this round. One that has comes back only after a whole month without any.</summary>
    private static string? PickFromShuffleBag(SpouseCinematicPairRecord rec, List<string> eligibleScenes, int today)
    {
        if (rec.SeenSceneIdsInCycle.Count >= AllSceneIds.Length)
            rec.SeenSceneIdsInCycle.Clear();

        var unseen = eligibleScenes
            .Where(s => !rec.SeenSceneIdsInCycle.Contains(s, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (unseen.Count > 0)
            return unseen[Game1.random.Next(unseen.Count)];

        return today - rec.LastPlayedTotalDay >= 28 ? eligibleScenes[Game1.random.Next(eligibleScenes.Count)] : null;
    }

    private bool LaunchMarriageCutscene(
        GameLocation loc,
        NPC spouse,
        Farmer owner,
        string sceneId,
        bool isRoommate,
        bool isTestTrigger)
    {
        if (!TryFindStagingTiles(loc, owner, spouse, sceneId, out Point farmerTile, out Point spouseTile, out Point camTile, out int farmerDir, out int spouseDir))
            return false;

        try
        {
            string texName = NPC.getTextureNameForCharacter(spouse.Name);
            if (!Game1.content.DoesAssetExist<Texture2D>("Characters\\" + texName))
                return false;
        }
        catch
        {
            return false;
        }

        Point savedOwnerTile = owner.TilePoint;
        int savedOwnerFacing = owner.FacingDirection;
        Point savedSpouseTile = spouse.TilePoint;
        int savedSpouseFacing = spouse.FacingDirection;
        bool spouseWasOnSameMap = spouse.currentLocation == loc;

        Event? evt;
        try
        {
            // everybody has one line of their own, and it would be tiring to hear it every week: only the first scene of a round has it
            bool isFirstOfRound = !_saveData.Pairs.TryGetValue(MakePairKey(owner, spouse), out SpouseCinematicPairRecord? past) || past.SeenSceneIdsInCycle.Count == 0;
            string script = BuildCutsceneScript(loc, spouse, owner, sceneId, isRoommate, isFirstOfRound, farmerTile, spouseTile, camTile, farmerDir, spouseDir);
            evt = new Event(script, null, "-1", owner)
            {
                markEventSeen = false,
                ignoreTileOffsets = true
            };
            evt.onEventFinished = () => OnCutsceneFinished(
                evt, loc, spouse, owner, sceneId, isRoommate, isTestTrigger,
                savedOwnerTile, savedOwnerFacing, savedSpouseTile, savedSpouseFacing, spouseWasOnSameMap);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseCinematics] Script build failed for {spouse.Name} ({sceneId}): {ex.Message}", LogLevel.Warn);
            return false;
        }

        _isStartingFade = true;
        ValleyBuddies.Utilities.SceneFadeHelper.FadeOutThen(() =>
        {
            _isStartingFade = false;
            try
            {
                bool stillSafe = Context.IsWorldReady
                    && Game1.player == owner
                    && Game1.player.currentLocation == loc
                    && !Game1.isWarping
                    && !Game1.eventUp
                    && Game1.CurrentEvent == null
                    && loc.currentEvent == null
                    && Game1.activeClickableMenu == null
                    && !Game1.dialogueUp
                    && (!Utility.isFestivalDay() || isTestTrigger);

                if (stillSafe)
                {
                    loc.startEvent(evt);
                    _monitor?.Log($"[SpouseCinematics] Started '{sceneId}' with {spouse.Name} (roommate={isRoommate}, test={isTestTrigger}) in {loc.NameOrUniqueName}.", LogLevel.Debug);
                }
                else
                {
                    ValleyBuddies.Utilities.SceneFadeHelper.RestoreScreen();
                }
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SpouseCinematics] Failed to start event '{sceneId}': {ex.Message}", LogLevel.Warn);
                ValleyBuddies.Utilities.SceneFadeHelper.RestoreScreen();
            }
        });

        return true;
    }

    private void OnCutsceneFinished(
        Event evt,
        GameLocation loc,
        NPC spouse,
        Farmer owner,
        string sceneId,
        bool isRoommate,
        bool isTestTrigger,
        Point savedOwnerTile,
        int savedOwnerFacing,
        Point savedSpouseTile,
        int savedSpouseFacing,
        bool spouseWasOnSameMap)
    {
        // Strictly ensure zero save pollution in eventsSeen
        try
        {
            if (!string.IsNullOrEmpty(evt.id))
            {
                Game1.player.eventsSeen.Remove(evt.id);
                Game1.eventsSeenSinceLastLocationChange.Remove(evt.id);
            }
            Game1.player.eventsSeen.Remove("-1");
            Game1.eventsSeenSinceLastLocationChange.Remove("-1");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        // Restore clean positioning/facing
        try
        {
            if (owner.currentLocation == loc)
            {
                owner.Position = new Vector2(savedOwnerTile.X * 64f, savedOwnerTile.Y * 64f);
                owner.faceDirection(savedOwnerFacing);
            }
            if (spouseWasOnSameMap && spouse.currentLocation == loc)
            {
                spouse.controller = null;
                spouse.Halt();
                spouse.Position = new Vector2(savedSpouseTile.X * 64f, savedSpouseTile.Y * 64f);
                spouse.faceDirection(savedSpouseFacing);
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (!isTestTrigger)
        {
            _playedAnyCutsceneToday = true;
            string pairKey = MakePairKey(owner, spouse);
            var rec = GetOrCreateRecord(pairKey);
            rec.LastPlayedTotalDay = Game1.Date.TotalDays;
            if (!rec.SeenSceneIdsInCycle.Contains(sceneId, StringComparer.OrdinalIgnoreCase))
                rec.SeenSceneIdsInCycle.Add(sceneId);
            if (rec.SeenSceneIdsInCycle.Count >= AllSceneIds.Length)
                rec.SeenSceneIdsInCycle.Clear();
            SaveHistory();
        }

        // Grant rewards, visual touch, and journal memory
        GrantSceneRewards(loc, spouse, owner, sceneId);
        RecordCutsceneMemory(spouse, sceneId);
    }

    private void GrantSceneRewards(GameLocation loc, NPC spouse, Farmer owner, string sceneId)
    {
        switch (sceneId)
        {
            case "spouse_lazy_morning":
                owner.changeFriendship(40, spouse);
                GiveResolvedItem(owner, spouse, Game1.random.NextDouble() < 0.6 ? "(O)395" : "(O)614"); // Coffee or Green Tea
                break;

            case "spouse_cooking_together":
                owner.changeFriendship(40, spouse);
                string[] dishes = { "(O)211", "(O)195", "(O)228", "(O)223" }; // Pancakes, Omelet, Maki Roll, Cookie
                GiveResolvedItem(owner, spouse, dishes[Game1.random.Next(dishes.Length)]);
                break;

            case "spouse_rainy_evening":
                owner.changeFriendship(45, spouse);
                owner.Stamina = Math.Min(owner.MaxStamina, owner.Stamina + 25f);
                break;

            case "spouse_porch_stars":
                owner.changeFriendship(45, spouse);
                LivingVisualFxService.SpawnFirefliesSwarm(loc, (owner.Position + spouse.Position) / 2f, 10);
                try
                {
                    var buff = new Buff(
                        id: "ValleyBuddies_PorchStars",
                        displayName: I18n.Get("spouse.cutscene.porch_stars.buff_name"),
                        duration: 180000,
                        effects: new BuffEffects { LuckLevel = { 1f } });
                    owner.applyBuff(buff);
                }
                catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                break;

            case "spouse_wedding_memory":
                owner.changeFriendship(50, spouse);
                break;

            case "spouse_season_dreams":
                owner.changeFriendship(40, spouse);
                break;
        }
    }

    private static void GiveResolvedItem(Farmer owner, NPC spouse, string rawItemId)
    {
        string? resolved = SafeItemResolver.ResolveObjectQualifiedId(rawItemId) ?? rawItemId;
        Item? item = ItemRegistry.Create(resolved, 1, allowNull: true);
        if (item == null) return;

        try
        {
            owner.addItemByMenuIfNecessaryElseHoldUp(item);
        }
        catch
        {
            try { owner.addItemToInventoryBool(item); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }
        _ = spouse;
    }

    private static void RecordCutsceneMemory(NPC spouse, string sceneId)
    {
        string englishKeyMemory = sceneId switch
        {
            "spouse_lazy_morning" => "We shared a slow, cozy morning over warm coffee together at home.",
            "spouse_cooking_together" => "We laughed and cooked a homemade meal together in our kitchen.",
            "spouse_rainy_evening" => "We spent a quiet, cozy evening indoors listening to the weather outside.",
            "spouse_porch_stars" => "We stood out by the porch together watching the stars and fireflies over the farm.",
            "spouse_wedding_memory" => "We smiled and reminisced together about the day we began our life on the farm.",
            "spouse_season_dreams" => "We talked warmly about our hopes and plans together for the coming season.",
            _ => "We shared a quiet, heartwarming moment together at home."
        };
        NpcActionExecutor.Instance.RecordMemory(spouse.Name, englishKeyMemory);
    }

    private string BuildCutsceneScript(
        GameLocation loc,
        NPC spouse,
        Farmer owner,
        string sceneId,
        bool isRoommate,
        bool isFirstOfRound,
        Point farmerTile,
        Point spouseTile,
        Point camTile,
        int farmerDir,
        int spouseDir)
    {
        string playerName = owner.displayName ?? owner.Name;
        string npcName = spouse.displayName ?? spouse.Name;
        string farmName = Game1.MasterPlayer?.farmName?.Value ?? owner.farmName?.Value ?? "Stardew";
        string nextSeasonKey = Game1.currentSeason?.ToLowerInvariant() switch
        {
            "spring" => "spouse.cutscene.next_season.summer",
            "summer" => "spouse.cutscene.next_season.fall",
            "fall" => "spouse.cutscene.next_season.winter",
            _ => "spouse.cutscene.next_season.spring"
        };
        string nextSeason = I18n.Get(nextSeasonKey);

        var tokens = new { playerName, npcName, farmName, nextSeason };

        string music = sceneId switch
        {
            "spouse_lazy_morning" => "CloudCountry",
            "spouse_cooking_together" => "jaunty",
            "spouse_rainy_evening" => "continue",
            "spouse_porch_stars" => "nightTime",
            "spouse_wedding_memory" => "musicboxsong",
            "spouse_season_dreams" => "CloudCountry",
            _ => "CloudCountry"
        };

        string keyPrefix = $"spouse.cutscene.{sceneId.Replace("spouse_", string.Empty, StringComparison.OrdinalIgnoreCase)}";
        string suffix = isRoommate ? ".roommate" : string.Empty;

        string open1 = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.open1{suffix}", $"{keyPrefix}.open1", tokens));
        string open2 = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.open2{suffix}", $"{keyPrefix}.open2", tokens));
        string personalTouch = SanitizeEventText(ResolvePersonalTouchLine(spouse, isRoommate, tokens));
        string qPrompt = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.question{suffix}", $"{keyPrefix}.question", tokens));
        string opt1 = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.opt1{suffix}", $"{keyPrefix}.opt1", tokens));
        string opt2 = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.opt2{suffix}", $"{keyPrefix}.opt2", tokens));
        string rep1 = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.reply1{suffix}", $"{keyPrefix}.reply1", tokens));
        string rep2 = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.reply2{suffix}", $"{keyPrefix}.reply2", tokens));
        string closing = SanitizeEventText(GetLocalizedWithFallback($"{keyPrefix}.closing{suffix}", $"{keyPrefix}.closing", tokens));

        string warmTag = isRoommate ? "$h" : "$l";
        bool lookOutTogether = sceneId == "spouse_porch_stars";
        int initFDir = lookOutTogether ? 2 : farmerDir;
        int initSDir = lookOutTogether ? 2 : spouseDir;

        var cmds = new List<string>
        {
            music,
            $"{camTile.X} {camTile.Y}",
            $"farmer {farmerTile.X} {farmerTile.Y} {initFDir} {spouse.Name} {spouseTile.X} {spouseTile.Y} {initSDir}",
            "ignoreEventTileOffset",
            "skippable",
            "globalFadeToClear 0.02",
            "pause 550",
            $"emote {spouse.Name} {(isRoommate ? 32 : 20)}",
            $"speak {spouse.Name} \"{open1}$h\"",
            "pause 300",
            $"faceDirection {spouse.Name} {spouseDir}",
            $"faceDirection farmer {farmerDir}",
            $"speak {spouse.Name} \"{open2}{warmTag}\"",
            "pause 250",
            $"emote {spouse.Name} 32",
            isFirstOfRound ? $"speak {spouse.Name} \"{personalTouch}$h\"" : "pause 200",
            "pause 250",
            $"quickQuestion {qPrompt}#{opt1}#{opt2}(break)speak {spouse.Name} \"{rep1}{warmTag}\"\\emote {spouse.Name} 20(break)speak {spouse.Name} \"{rep2}$h\"\\emote {spouse.Name} 32",
            "pause 250",
            $"speak {spouse.Name} \"{closing}{warmTag}\"",
            $"emote {spouse.Name} {(isRoommate ? 32 : 20)}",
            "pause 450",
            "globalFade 0.02",
            "viewport -1000 -1000",
            "end"
        };

        _ = loc;
        return string.Join("/", cmds);
    }

    private static string ResolvePersonalTouchLine(NPC spouse, bool isRoommate, object tokens)
    {
        string lower = spouse.Name.Trim().ToLowerInvariant();
        if (NamedTouchCharacters.Contains(spouse.Name))
        {
            string key = $"spouse.cutscene.touch.{lower}";
            string val = I18n.Get(key, tokens);
            if (!string.IsNullOrWhiteSpace(val) && val != key)
                return val;
        }

        if (isRoommate)
            return I18n.Get("spouse.cutscene.touch.roommate_generic", tokens);

        string arch = ResolveUniversalArchetype(spouse);
        return I18n.Get($"spouse.cutscene.touch.arch.{arch}", tokens);
    }

    public static string ResolveUniversalArchetype(NPC spouse)
    {
        // Deterministic mapping across 4 universal archetypes (warm, adventurous, artistic, reserved)
        string n = spouse.Name ?? string.Empty;
        if (n.Contains("Abigail", StringComparison.OrdinalIgnoreCase) || n.Contains("Alex", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Sam", StringComparison.OrdinalIgnoreCase) || n.Contains("Lance", StringComparison.OrdinalIgnoreCase))
            return "adventurous";
        if (n.Contains("Leah", StringComparison.OrdinalIgnoreCase) || n.Contains("Elliott", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Emily", StringComparison.OrdinalIgnoreCase) || n.Contains("Sophia", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Haley", StringComparison.OrdinalIgnoreCase))
            return "artistic";
        if (n.Contains("Sebastian", StringComparison.OrdinalIgnoreCase) || n.Contains("Shane", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Wizard", StringComparison.OrdinalIgnoreCase) || n.Contains("Krobus", StringComparison.OrdinalIgnoreCase))
            return "reserved";

        int hash = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(n));
        return (hash % 4) switch
        {
            0 => "warm",
            1 => "adventurous",
            2 => "artistic",
            _ => "reserved"
        };
    }

    private static string GetLocalizedWithFallback(string primaryKey, string fallbackKey, object tokens)
    {
        string v = I18n.Get(primaryKey, tokens);
        if (!string.IsNullOrWhiteSpace(v) && v != primaryKey)
            return v;
        return I18n.Get(fallbackKey, tokens);
    }

    private static bool TryFindStagingTiles(
        GameLocation loc,
        Farmer owner,
        NPC spouse,
        string sceneId,
        out Point farmerTile,
        out Point spouseTile,
        out Point camTile,
        out int farmerDir,
        out int spouseDir)
    {
        farmerTile = Point.Zero;
        spouseTile = Point.Zero;
        camTile = Point.Zero;
        farmerDir = 1;
        spouseDir = 3;

        if (loc.Map == null || loc.Map.Layers.Count == 0)
            return false;

        int mapW = loc.Map.Layers[0].LayerWidth;
        int mapH = loc.Map.Layers[0].LayerHeight;

        Point preferredCenter = owner.TilePoint;
        if (loc is FarmHouse fh)
        {
            if (sceneId is "spouse_lazy_morning" or "spouse_cooking_together")
            {
                Point k = fh.getKitchenStandingSpot();
                if (k.X > 1 && k.Y > 1)
                    preferredCenter = new Point(k.X, k.Y + 1);
            }
            else if (spouse.currentLocation == loc)
            {
                preferredCenter = spouse.TilePoint;
            }
        }
        else if (loc is Farm farm)
        {
            Point door = farm.GetMainFarmHouseEntry();
            if (door.X > 2 && door.Y > 2)
                preferredCenter = new Point(door.X, door.Y + 2);
        }

        bool IsClearTile(Point p)
        {
            if (p.X < 2 || p.Y < 2 || p.X >= mapW - 2 || p.Y >= mapH - 2)
                return false;
            try
            {
                if (!loc.isTilePassable(new xTile.Dimensions.Location(p.X, p.Y), Game1.viewport))
                    return false;
                if (loc.getObjectAtTile(p.X, p.Y) != null)
                    return false;
                if (loc.isWaterTile(p.X, p.Y))
                    return false;
                if (loc.furniture != null)
                {
                    var worldRect = new Rectangle(p.X * 64 + 8, p.Y * 64 + 8, 48, 48);
                    foreach (var furn in loc.furniture)
                    {
                        if (furn != null && furn.furniture_type.Value != 12 && furn.GetBoundingBox().Intersects(worldRect))
                            return false;
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        (int ox, int oy, int fDir, int sDir)[] pairs =
        {
            (1, 0, 1, 3),
            (-1, 0, 3, 1),
            (0, -1, 0, 2),
            (0, 1, 2, 0)
        };

        for (int radius = 0; radius <= 10; radius++)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                    Point cand = new(preferredCenter.X + dx, preferredCenter.Y + dy);
                    if (!IsClearTile(cand)) continue;

                    foreach (var (ox, oy, fDir, sDir) in pairs)
                    {
                        Point partner = new(cand.X + ox, cand.Y + oy);
                        if (IsClearTile(partner))
                        {
                            farmerTile = cand;
                            spouseTile = partner;
                            camTile = cand;
                            farmerDir = fDir;
                            spouseDir = sDir;
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static string SanitizeEventText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "...";
        string clean = FontSafeTextSanitizer.Sanitize(raw);
        clean = clean
            .Replace("/", " ")
            .Replace("\"", "'")
            .Replace("#", " ")
            .Replace("\\", " ")
            .Replace("^", " ")
            .Replace("$", " ")
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Replace("(break)", " ");
        return clean.Trim();
    }

    private SpouseCinematicPairRecord GetOrCreateRecord(string pairKey)
    {
        if (!_saveData.Pairs.TryGetValue(pairKey, out var rec))
        {
            rec = new SpouseCinematicPairRecord();
            _saveData.Pairs[pairKey] = rec;
        }
        return rec;
    }

    private void SaveHistory()
    {
        if (!Context.IsMainPlayer)
        {
            if (Game1.player == null)
                return;
            try
            {
                string farmerPrefix = $"{Game1.player.UniqueMultiplayerID}|";
                foreach (var kvp in _saveData.Pairs)
                {
                    if (!kvp.Key.StartsWith(farmerPrefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string spouseName = kvp.Key[farmerPrefix.Length..];
                    if (string.IsNullOrWhiteSpace(spouseName) || kvp.Value == null)
                        continue;
                    Game1.player.modData[$"{ModDataPrefix}{spouseName}"] =
                        $"{kvp.Value.LastPlayedTotalDay}|{string.Join(",", kvp.Value.SeenSceneIdsInCycle)}";
                }
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SpouseCinematics] Failed saving farmhand modData: {ex.Message}", LogLevel.Trace);
            }
            return;
        }

        if (_helper == null)
            return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _saveData);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseCinematics] Failed saving SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    private static string MakePairKey(Farmer farmer, NPC spouse) => $"{farmer.UniqueMultiplayerID}|{spouse.Name}";
    private static string MakePairKey(Farmer farmer, string spouseName) => $"{farmer.UniqueMultiplayerID}|{spouseName}";

    private static bool IsRoommate(Farmer farmer, NPC spouse)
    {
        return farmer.friendshipData.TryGetValue(spouse.Name, out var fd) && fd != null && fd.IsRoommate();
    }

    private static bool IsOwnerHouseLocation(GameLocation loc, Farmer farmer)
    {
        var house = NpcActionExecutor.GetOwnerHouse(farmer);
        return house != null && string.Equals(loc.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<NPC> EnumerateFarmerSpouses(Farmer farmer)
    {
        var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in farmer.friendshipData.Pairs)
        {
            if (kv.Value == null || (!kv.Value.IsMarried() && !kv.Value.IsRoommate()))
                continue;
            if (string.IsNullOrWhiteSpace(kv.Key) || !yielded.Add(kv.Key))
                continue;
            var npc = Game1.getCharacterFromName(kv.Key);
            if (npc != null)
                yield return npc;
        }

        if (!string.IsNullOrWhiteSpace(farmer.spouse) && farmer.isMarriedOrRoommates() && yielded.Add(farmer.spouse))
        {
            var npc = Game1.getCharacterFromName(farmer.spouse);
            if (npc != null)
                yield return npc;
        }
    }
}
