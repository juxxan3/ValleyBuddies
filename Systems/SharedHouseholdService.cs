namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// v7.0.0 Shared Household Life &amp; Chore Split (SharedHouseholdService):
/// Activates automatically for any farmer sharing a home with 2 or more spouses/roommates
/// using 100% native friendshipData detection. Coordinates distinct daily farm chore roles,
/// a warm morning chore-split huddle (2 or 3 turns), and organic home/farm partner banter
/// in Harmony or PlayfulRivalry dynamics. Host-authoritative, Co-op Cabin isolated, zero Harmony.
/// </summary>
public sealed class SharedHouseholdService
{
    public static SharedHouseholdService Instance { get; } = new();

    public const string RoleCrops = "crops";
    public const string RoleAnimals = "animals";
    public const string RoleGreenhouse = "greenhouse";
    public const string RoleYard = "yard";
    public const string RoleHome = "home";

    private const ulong Turn2DelayTicks = 156UL;        // ~2.6s
    private const ulong Turn3DelayTicks = 150UL;        // ~2.5s
    private const ulong SessionTailTicks = 240UL;       // ~4.0s
    private const ulong BanterCooldownTicks = 3000UL;   // ~50s
    private const int MaxBantersPerDayPerFarmer = 2;
    private const int BubbleDurationMs = 4600;
    private const float HuddlePairRangeTiles = 10.0f;
    private const float HuddleFarmerRangeTiles = 12.0f;
    private const float BanterPairRangeTiles = 6.5f;
    private const float BanterFarmerRangeTiles = 14.0f;
    private const float CoopChatEchoMaxDistanceTiles = 14.0f;

    private static readonly Color HouseholdChatColor = new(255, 224, 198);

    private sealed class HouseholdTurnStep
    {
        public string SpeakerName { get; set; } = string.Empty;
        public string FaceTargetName { get; set; } = string.Empty;
        public string PreviousSpeakerName { get; set; } = string.Empty;
        public string Line { get; set; } = string.Empty;
        public int Emote { get; set; } = 32;
        public ulong FireAtTick { get; set; }
        public bool Fired { get; set; }
    }

    private sealed class ActiveHouseholdSession
    {
        public string LocationName { get; set; } = string.Empty;
        public string Tag { get; set; } = "Household";
        public List<HouseholdTurnStep> Steps { get; set; } = new();
        public ulong EndsAtTick { get; set; }
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;

    private readonly Dictionary<string, string> _dailyRoleBySpouseKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<long> _assignedFarmersToday = new();
    private readonly HashSet<long> _didChoreHuddleTodayByFarmer = new();
    private readonly Dictionary<long, int> _banterCountTodayByFarmer = new();
    private readonly Dictionary<long, ulong> _nextBanterTickByFarmer = new();
    private readonly Dictionary<long, int> _lastBanterIndexByFarmer = new();

    private ActiveHouseholdSession? _activeSession;
    private ulong _lastScanTick;

    private SharedHouseholdService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnDayStarted()
    {
        ResetDailyState();
        if (!Context.IsMainPlayer || !Context.IsWorldReady)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSharedHouseholdLife)
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer != null)
                AssignDailyChoresForFarmer(farmer);
        }
    }

    public void ResetAll()
    {
        ResetDailyState();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSharedHouseholdLife)
        {
            _activeSession = null;
            _dailyRoleBySpouseKey.Clear();
            _assignedFarmersToday.Clear();
        }
        else if (!cfg.EnableSharedHouseholdChoreSplit)
        {
            _dailyRoleBySpouseKey.Clear();
            _assignedFarmersToday.Clear();
        }
    }

    public bool IsNpcInActiveHouseholdChat(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName) || _activeSession == null)
            return false;

        if (ModEntry.CurrentTick >= _activeSession.EndsAtTick)
            return false;

        for (int i = 0; i < _activeSession.Steps.Count; i++)
        {
            if (string.Equals(_activeSession.Steps[i].SpeakerName, npcName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public bool TryGetAssignedFarmRole(long farmerId, string? spouseName, out string role)
    {
        role = string.Empty;
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSharedHouseholdLife || !cfg.EnableSharedHouseholdChoreSplit)
            return false;
        if (string.IsNullOrWhiteSpace(spouseName))
            return false;

        if (!_assignedFarmersToday.Contains(farmerId))
        {
            Farmer? owner = Game1.GetPlayer(farmerId, onlyOnline: false);
            if (owner != null)
                AssignDailyChoresForFarmer(owner);
        }

        string key = MakeSpouseKey(farmerId, spouseName);
        if (_dailyRoleBySpouseKey.TryGetValue(key, out string? assigned) && !string.IsNullOrWhiteSpace(assigned))
        {
            role = assigned;
            return true;
        }
        return false;
    }

    public string GetLocalizedRoleName(string role)
    {
        string norm = role switch
        {
            RoleCrops or RoleAnimals or RoleGreenhouse or RoleYard or RoleHome => role,
            _ => RoleCrops
        };
        return I18n.Get($"household.role.{norm}");
    }

    private void ResetDailyState()
    {
        _dailyRoleBySpouseKey.Clear();
        _assignedFarmersToday.Clear();
        _didChoreHuddleTodayByFarmer.Clear();
        _banterCountTodayByFarmer.Clear();
        _nextBanterTickByFarmer.Clear();
        _lastBanterIndexByFarmer.Clear();
        _activeSession = null;
        _lastScanTick = 0UL;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 1. DAILY FARM CHORE ROLE SPLIT (2+ PARTNERS PER FARMER)
    // ═══════════════════════════════════════════════════════════════════════

    public void AssignDailyChoresForFarmer(Farmer farmer)
    {
        if (farmer == null || !Context.IsWorldReady)
            return;

        _assignedFarmersToday.Add(farmer.UniqueMultiplayerID);

        var partners = EnumerateHouseholdPartners(farmer);
        if (partners.Count < 2)
            return;

        List<string> roles = BuildAvailableFarmRoles();
        Shuffle(roles);

        for (int i = 0; i < partners.Count; i++)
        {
            string role = roles[i % roles.Count];
            string key = MakeSpouseKey(farmer.UniqueMultiplayerID, partners[i].Name);
            _dailyRoleBySpouseKey[key] = role;
        }

        _monitor?.Log(
            $"[SharedHousehold] Assigned daily roles for {farmer.displayName}: " +
            string.Join(", ", partners.Select(p => $"{p.Name}={_dailyRoleBySpouseKey[MakeSpouseKey(farmer.UniqueMultiplayerID, p.Name)]}")),
            LogLevel.Debug);
    }

    private static List<string> BuildAvailableFarmRoles()
    {
        var roles = new List<string>();
        Farm? farm = Game1.getFarm();

        bool hasCropsOrNonWinter = !Game1.IsWinter;
        if (!hasCropsOrNonWinter && farm != null)
        {
            foreach (var tf in farm.terrainFeatures.Values)
            {
                if (tf is HoeDirt hd && hd.crop != null && !hd.crop.dead.Value)
                {
                    hasCropsOrNonWinter = true;
                    break;
                }
            }
        }
        if (hasCropsOrNonWinter)
            roles.Add(RoleCrops);

        bool hasAnimals = false;
        if (farm != null)
        {
            if (farm.animals.Length > 0 || farm.characters.OfType<Pet>().Any())
            {
                hasAnimals = true;
            }
            else
            {
                foreach (var b in farm.buildings)
                {
                    if (b?.indoors.Value is AnimalHouse ah && ah.animals.Length > 0)
                    {
                        hasAnimals = true;
                        break;
                    }
                }
            }
        }
        if (hasAnimals)
            roles.Add(RoleAnimals);

        bool greenhouseUnlocked = (farm?.greenhouseUnlocked.Value == true)
            || (Game1.MasterPlayer?.hasOrWillReceiveMail("ccPantry") == true);
        if (greenhouseUnlocked)
            roles.Add(RoleGreenhouse);

        roles.Add(RoleYard);
        roles.Add(RoleHome);

        // Guarantee at least crops + yard + home exist as clean base roles
        if (!roles.Contains(RoleCrops) && roles.Count < 3)
            roles.Insert(0, RoleCrops);

        return roles;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 2. UPDATE LOOP: SEQUENTIAL TURNS, MORNING HUDDLE, ORGANIC BANTER
    // ═══════════════════════════════════════════════════════════════════════

    public void Update(ulong gameTick)
    {
        if (!Context.IsMainPlayer || !Context.IsWorldReady)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSharedHouseholdLife || cfg.QuietPhotoMode)
        {
            _activeSession = null;
            return;
        }

        if (_activeSession != null)
        {
            TickActiveSession(gameTick);
        }

        if (gameTick < _lastScanTick + 60UL)
            return;
        _lastScanTick = gameTick;

        if (_activeSession != null)
            return;

        if (Game1.paused || Game1.eventUp || Game1.CurrentEvent != null || Game1.isFestival() || Utility.isFestivalDay() || Game1.weddingToday)
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || farmer.currentLocation == null)
                continue;

            if (!_assignedFarmersToday.Contains(farmer.UniqueMultiplayerID))
                AssignDailyChoresForFarmer(farmer);

            var partners = EnumerateHouseholdPartners(farmer);
            if (partners.Count < 2)
                continue;

            GameLocation loc = farmer.currentLocation;
            if (!IsHouseholdLocation(loc, farmer))
                continue;

            // Morning Chore-Split Huddle (06:40 - 09:30, max 1/day per farmer)
            if (cfg.EnableSharedHouseholdChoreSplit
                && Game1.timeOfDay >= 640 && Game1.timeOfDay <= 930
                && !_didChoreHuddleTodayByFarmer.Contains(farmer.UniqueMultiplayerID))
            {
                if (TryRunChoreHuddle(farmer, loc, partners, cfg, gameTick, isTestOverride: false, out _))
                {
                    _didChoreHuddleTodayByFarmer.Add(farmer.UniqueMultiplayerID);
                    _nextBanterTickByFarmer[farmer.UniqueMultiplayerID] = gameTick + BanterCooldownTicks;
                    return;
                }
            }

            // Organic Co-Spouse Banter (09:30 - 21:30, max 2/day per farmer)
            if (Game1.timeOfDay >= 930 && Game1.timeOfDay <= 2130)
            {
                _banterCountTodayByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out int countToday);
                if (countToday >= MaxBantersPerDayPerFarmer)
                    continue;

                if (_nextBanterTickByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out ulong nextReady) && gameTick < nextReady)
                    continue;

                if (TryRunOrganicBanter(farmer, loc, partners, cfg, gameTick, forceStyle: null, isTestOverride: false, out _))
                {
                    _banterCountTodayByFarmer[farmer.UniqueMultiplayerID] = countToday + 1;
                    _nextBanterTickByFarmer[farmer.UniqueMultiplayerID] = gameTick + BanterCooldownTicks;
                    return;
                }
            }
        }
    }

    private void TickActiveSession(ulong gameTick)
    {
        var session = _activeSession;
        if (session == null) return;

        if (Game1.eventUp || Game1.isFestival() || Game1.paused)
        {
            _activeSession = null;
            return;
        }

        GameLocation? loc = Game1.getLocationFromName(session.LocationName);
        if (loc == null)
        {
            _activeSession = null;
            return;
        }

        for (int i = 0; i < session.Steps.Count; i++)
        {
            var step = session.Steps[i];
            if (step.Fired || gameTick < step.FireAtTick)
                continue;

            step.Fired = true;
            NPC? speaker = Game1.getCharacterFromName(step.SpeakerName);
            if (speaker == null || speaker.currentLocation != loc || speaker.IsInvisible || speaker.isSleeping.Value)
                continue;

            if (!string.IsNullOrEmpty(step.PreviousSpeakerName))
            {
                NPC? prev = Game1.getCharacterFromName(step.PreviousSpeakerName);
                if (prev != null && prev.currentLocation == loc)
                    ValleyBuddies.Bridge.TextAboveHeadPatches.ShortenBubbleForHandoff(prev);
            }

            if (!string.IsNullOrEmpty(step.FaceTargetName) && !speaker.isMoving() && speaker.controller == null)
            {
                NPC? target = Game1.getCharacterFromName(step.FaceTargetName);
                if (target != null && target.currentLocation == loc)
                    speaker.faceGeneralDirection(target.Position);
            }

            speaker.doEmote(step.Emote);
            speaker.showTextAboveHead(step.Line, duration: BubbleDurationMs);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, gameTick, BubbleDurationMs);
            RecordTranscriptAndEcho(loc, speaker, step.Line, session.Tag);
        }

        if (gameTick >= session.EndsAtTick)
        {
            _activeSession = null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // MORNING CHORE HUDDLE (2 OR 3 TURNS)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryRunChoreHuddle(
        Farmer farmer,
        GameLocation loc,
        List<NPC> partners,
        ActionsConfig cfg,
        ulong gameTick,
        bool isTestOverride,
        out string report)
    {
        report = string.Empty;

        var present = new List<NPC>();
        foreach (NPC p in partners)
        {
            if (!IsPartnerEligibleForHouseholdChat(p, loc, gameTick, isTestOverride))
                continue;
            present.Add(p);
        }

        if (present.Count < 2)
            return false;

        // Find a pair within <= 10 tiles of each other where at least one is within <= 12 tiles of the farmer
        NPC? npcA = null;
        NPC? npcB = null;
        NPC? npcC = null;

        float pairSq = HuddlePairRangeTiles * HuddlePairRangeTiles;
        float farmerSq = HuddleFarmerRangeTiles * HuddleFarmerRangeTiles;

        for (int i = 0; i < present.Count && npcA == null; i++)
        {
            for (int j = i + 1; j < present.Count; j++)
            {
                if (!isTestOverride)
                {
                    if (Vector2.DistanceSquared(present[i].Tile, present[j].Tile) > pairSq)
                        continue;
                    if (Vector2.DistanceSquared(farmer.Tile, present[i].Tile) > farmerSq
                        && Vector2.DistanceSquared(farmer.Tile, present[j].Tile) > farmerSq)
                        continue;
                }

                npcA = present[i];
                npcB = present[j];
                break;
            }
        }

        if (npcA == null || npcB == null)
            return false;

        // Optional 3rd partner joining the huddle
        for (int k = 0; k < present.Count; k++)
        {
            NPC cand = present[k];
            if (cand == npcA || cand == npcB) continue;
            if (isTestOverride || Vector2.DistanceSquared(cand.Tile, npcA.Tile) <= pairSq || Vector2.DistanceSquared(cand.Tile, npcB.Tile) <= pairSq)
            {
                npcC = cand;
                break;
            }
        }

        string roleA = TryGetAssignedFarmRole(farmer.UniqueMultiplayerID, npcA.Name, out string rA) ? rA : RoleCrops;
        string roleB = TryGetAssignedFarmRole(farmer.UniqueMultiplayerID, npcB.Name, out string rB) ? rB : RoleAnimals;
        string roleC = npcC != null && TryGetAssignedFarmRole(farmer.UniqueMultiplayerID, npcC.Name, out string rC) ? rC : RoleYard;

        bool anyRoommate = IsRoommate(farmer, npcA) || IsRoommate(farmer, npcB) || (npcC != null && IsRoommate(farmer, npcC));
        bool useRivalry = !anyRoommate && string.Equals(cfg.SharedHouseholdDynamic, "PlayfulRivalry", StringComparison.OrdinalIgnoreCase);
        string style = useRivalry ? "rivalry" : "harmony";

        string playerName = farmer.displayName ?? farmer.Name ?? "Farmer";
        string taskA = GetLocalizedRoleName(roleA);
        string taskB = GetLocalizedRoleName(roleB);
        string taskC = GetLocalizedRoleName(roleC);

        var tokens = new
        {
            playerName,
            partnerA = npcA.displayName ?? npcA.Name,
            partnerB = npcB.displayName ?? npcB.Name,
            taskA,
            taskB,
            taskC
        };

        string line1 = I18n.Get($"household.chore_split.{style}.turn1", tokens);
        string line2 = I18n.Get($"household.chore_split.{style}.turn2", tokens);
        string? line3 = npcC != null ? I18n.Get($"household.chore_split.{style}.turn3", tokens) : null;

        var steps = new List<HouseholdTurnStep>
        {
            new()
            {
                SpeakerName = npcA.Name,
                FaceTargetName = npcB.Name,
                PreviousSpeakerName = string.Empty,
                Line = line1,
                Emote = 32,
                FireAtTick = gameTick,
                Fired = false
            },
            new()
            {
                SpeakerName = npcB.Name,
                FaceTargetName = npcA.Name,
                PreviousSpeakerName = npcA.Name,
                Line = line2,
                Emote = useRivalry ? 32 : 20,
                FireAtTick = gameTick + Turn2DelayTicks,
                Fired = false
            }
        };

        ulong endsAt = gameTick + Turn2DelayTicks + SessionTailTicks;

        if (npcC != null && !string.IsNullOrWhiteSpace(line3))
        {
            steps.Add(new HouseholdTurnStep
            {
                SpeakerName = npcC.Name,
                FaceTargetName = npcA.Name,
                PreviousSpeakerName = npcB.Name,
                Line = line3,
                Emote = 32,
                FireAtTick = gameTick + Turn2DelayTicks + Turn3DelayTicks,
                Fired = false
            });
            endsAt = gameTick + Turn2DelayTicks + Turn3DelayTicks + SessionTailTicks;
        }

        _activeSession = new ActiveHouseholdSession
        {
            LocationName = loc.NameOrUniqueName ?? loc.Name ?? string.Empty,
            Tag = $"Household-Chores:{style}",
            Steps = steps,
            EndsAtTick = endsAt
        };

        // Fire Turn 1 immediately
        TickActiveSession(gameTick);

        report = npcC != null
            ? $"[ChoreSplit/{style} 3-turn] {npcA.displayName} ({taskA}) -> {npcB.displayName} ({taskB}) -> {npcC.displayName} ({taskC})"
            : $"[ChoreSplit/{style} 2-turn] {npcA.displayName} ({taskA}) -> {npcB.displayName} ({taskB})";
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // ORGANIC CO-SPOUSE BANTER (HARMONY / PLAYFUL RIVALRY)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryRunOrganicBanter(
        Farmer farmer,
        GameLocation loc,
        List<NPC> partners,
        ActionsConfig cfg,
        ulong gameTick,
        string? forceStyle,
        bool isTestOverride,
        out string report)
    {
        report = string.Empty;

        var present = new List<NPC>();
        foreach (NPC p in partners)
        {
            if (!IsPartnerEligibleForHouseholdChat(p, loc, gameTick, isTestOverride))
                continue;
            present.Add(p);
        }

        if (present.Count < 2)
            return false;

        NPC? npcA = null;
        NPC? npcB = null;
        float pairSq = BanterPairRangeTiles * BanterPairRangeTiles;
        float farmerSq = BanterFarmerRangeTiles * BanterFarmerRangeTiles;

        for (int i = 0; i < present.Count && npcA == null; i++)
        {
            for (int j = i + 1; j < present.Count; j++)
            {
                if (!isTestOverride)
                {
                    if (Vector2.DistanceSquared(present[i].Tile, present[j].Tile) > pairSq)
                        continue;
                    if (Vector2.DistanceSquared(farmer.Tile, present[i].Tile) > farmerSq
                        && Vector2.DistanceSquared(farmer.Tile, present[j].Tile) > farmerSq)
                        continue;
                }
                npcA = present[i];
                npcB = present[j];
                break;
            }
        }

        if (npcA == null || npcB == null)
            return false;

        bool anyRoommate = IsRoommate(farmer, npcA) || IsRoommate(farmer, npcB);
        bool useRivalry;
        if (string.Equals(forceStyle, "rivalry", StringComparison.OrdinalIgnoreCase))
        {
            useRivalry = !anyRoommate;
        }
        else if (string.Equals(forceStyle, "harmony", StringComparison.OrdinalIgnoreCase))
        {
            useRivalry = false;
        }
        else if (anyRoommate || !string.Equals(cfg.SharedHouseholdDynamic, "PlayfulRivalry", StringComparison.OrdinalIgnoreCase))
        {
            useRivalry = false;
        }
        else
        {
            // PlayfulRivalry dynamic blends 50% Harmony and 50% PlayfulRivalry
            useRivalry = Game1.random.NextDouble() < 0.50;
        }

        string style = useRivalry ? "rivalry" : "harmony";
        int poolCount = useRivalry ? 3 : 4;
        _lastBanterIndexByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out int lastIdx);
        int picked = Game1.random.Next(1, poolCount + 1);
        if (poolCount > 1 && picked == lastIdx)
            picked = (picked % poolCount) + 1;
        _lastBanterIndexByFarmer[farmer.UniqueMultiplayerID] = picked;

        var tokens = new
        {
            playerName = farmer.displayName ?? farmer.Name ?? "Farmer",
            partnerA = npcA.displayName ?? npcA.Name,
            partnerB = npcB.displayName ?? npcB.Name
        };

        string line1 = I18n.Get($"household.banter.{style}.p{picked}.turn1", tokens);
        string line2 = I18n.Get($"household.banter.{style}.p{picked}.turn2", tokens);

        var steps = new List<HouseholdTurnStep>
        {
            new()
            {
                SpeakerName = npcA.Name,
                FaceTargetName = npcB.Name,
                PreviousSpeakerName = string.Empty,
                Line = line1,
                Emote = 32,
                FireAtTick = gameTick,
                Fired = false
            },
            new()
            {
                SpeakerName = npcB.Name,
                FaceTargetName = npcA.Name,
                PreviousSpeakerName = npcA.Name,
                Line = line2,
                Emote = useRivalry ? 32 : 20,
                FireAtTick = gameTick + Turn2DelayTicks,
                Fired = false
            }
        };

        _activeSession = new ActiveHouseholdSession
        {
            LocationName = loc.NameOrUniqueName ?? loc.Name ?? string.Empty,
            Tag = $"Household-Banter:{style}",
            Steps = steps,
            EndsAtTick = gameTick + Turn2DelayTicks + SessionTailTicks
        };

        TickActiveSession(gameTick);

        report = $"[Banter/{style}#p{picked}] {npcA.displayName}: \"{line1}\" -> {npcB.displayName}: \"{line2}\"";
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // QA CONSOLE COMMAND: vb_test_household [chore_split|harmony|rivalry]
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryTriggerTestHousehold(string? modeArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null || Game1.currentLocation == null)
        {
            report = "Load a save first.";
            return false;
        }

        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;
        string mode = (modeArg ?? "chore_split").Trim().ToLowerInvariant();
        var cfg = ModEntry.Config ?? new ActionsConfig();

        var partners = EnumerateHouseholdPartners(farmer)
            .Where(p => p.currentLocation == loc && !p.IsInvisible && !p.isSleeping.Value)
            .ToList();

        bool usedFallback = false;
        if (partners.Count < 2 && loc.characters != null)
        {
            usedFallback = true;
            partners = loc.characters
                .Where(c => c != null && c.IsVillager && c.Age != 2 && !c.IsInvisible && !c.isSleeping.Value && c is not Pet and not Horse and not Junimo and not Monster)
                .OrderBy(c => Vector2.DistanceSquared(farmer.Tile, c.Tile))
                .Take(3)
                .ToList();
        }

        if (partners.Count < 2)
        {
            report = $"Need at least 2 adult villagers on {loc.NameOrUniqueName} to test Shared Household (move to Town/Saloon or FarmHouse with 2+ partners).";
            return false;
        }

        // Ensure temporary roles exist for QA preview without altering SaveData
        string[] sampleRoles = { RoleCrops, RoleAnimals, RoleGreenhouse };
        for (int i = 0; i < partners.Count; i++)
        {
            string k = MakeSpouseKey(farmer.UniqueMultiplayerID, partners[i].Name);
            if (!_dailyRoleBySpouseKey.ContainsKey(k))
                _dailyRoleBySpouseKey[k] = sampleRoles[i % sampleRoles.Length];
        }

        ulong now = ModEntry.CurrentTick;
        bool ok = mode switch
        {
            "harmony" => TryRunOrganicBanter(farmer, loc, partners, cfg, now, forceStyle: "harmony", isTestOverride: true, out report),
            "rivalry" => TryRunOrganicBanter(farmer, loc, partners, cfg, now, forceStyle: "rivalry", isTestOverride: true, out report),
            _ => TryRunChoreHuddle(farmer, loc, partners, cfg, now, isTestOverride: true, out report)
        };

        if (ok && usedFallback)
            report = $"(QA fallback: <2 spouses on map, using nearest villagers) {report}";

        return ok;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // HELPERS & CROSS-GUARDS
    // ═══════════════════════════════════════════════════════════════════════

    private bool IsPartnerEligibleForHouseholdChat(NPC? npc, GameLocation loc, ulong gameTick, bool isTestOverride)
    {
        if (npc == null || !npc.IsVillager || npc.currentLocation != loc || npc.IsInvisible || npc.isSleeping.Value)
            return false;
        if (npc.EventActor)
            return false;

        if (!isTestOverride)
        {
            if (IsNpcInActiveHouseholdChat(npc.Name)) return false;
            if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)) return false;
            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)) return false;
            if (ValleyGossipService.Instance.IsNpcInActiveGossip(npc.Name)) return false;
            if (LivingEventManager.Instance.IsNpcWalkingInApproach(npc.Name)) return false;
            if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(npc.Name)) return false;
            if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(npc.Name)) return false;
            if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(npc.Name)) return false;
            if (LivingTownPerformancesService.Instance.IsNpcPerforming(npc.Name)) return false;

            if (NpcActionExecutor.Instance != null && NpcActionExecutor.Instance.IsManagedCompanion(npc.Name))
                return false;

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick, isTestOverride: false))
                return false;
        }

        return true;
    }

    private static List<NPC> EnumerateHouseholdPartners(Farmer farmer)
    {
        var list = new List<NPC>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(farmer.spouse) && farmer.isMarriedOrRoommates())
        {
            var sp = Game1.getCharacterFromName(farmer.spouse);
            if (sp != null && seen.Add(sp.Name))
                list.Add(sp);
        }

        foreach (var kvp in farmer.friendshipData.Pairs)
        {
            if (kvp.Value == null || (!kvp.Value.IsMarried() && !kvp.Value.IsRoommate()))
                continue;
            if (string.IsNullOrWhiteSpace(kvp.Key) || !seen.Add(kvp.Key))
                continue;
            var npc = Game1.getCharacterFromName(kvp.Key);
            if (npc != null)
                list.Add(npc);
        }

        return list;
    }

    private static bool IsHouseholdLocation(GameLocation loc, Farmer farmer)
    {
        if (loc is Farm)
            return true;
        var ownerHouse = NpcActionExecutor.GetOwnerHouse(farmer);
        return ownerHouse != null && string.Equals(loc.NameOrUniqueName, ownerHouse.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRoommate(Farmer farmer, NPC npc)
    {
        return farmer.friendshipData.TryGetValue(npc.Name, out var fd) && fd != null && fd.IsRoommate();
    }

    private static string MakeSpouseKey(long farmerId, string spouseName) => $"{farmerId}|{spouseName}";

    private static void Shuffle<T>(List<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = Game1.random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private void RecordTranscriptAndEcho(GameLocation loc, NPC speaker, string line, string tag)
    {
        try
        {
            string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
            AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
                $"[{stamp} @ {loc.NameOrUniqueName} ({tag})] {speaker.displayName}: {line}");
        }
        catch { }

        if (ModEntry.Config?.EchoNpcConversationsToChat == false || string.Equals(ModEntry.Config?.BubbleDisplayMode, "OverheadOnly", StringComparison.OrdinalIgnoreCase))
            return;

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
                Bridge.TextAboveHeadPatches.TryAddDeduplicatedNpcChatMessage(speaker.displayName, line, HouseholdChatColor);
            }
            else if (Context.IsMultiplayer)
            {
                ModEntry.MultiplayerSync?.SendBanterChatEcho(
                    peer.UniqueMultiplayerID,
                    speaker,
                    line,
                    line,
                    line,
                    isCompanionChat: false,
                    isPersonalChatter: true,
                    maxDistanceTiles: CoopChatEchoMaxDistanceTiles);
            }
        }
    }
}
