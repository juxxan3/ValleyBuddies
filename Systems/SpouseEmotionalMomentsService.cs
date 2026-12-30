using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Multiplayer;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

/// <summary>
/// v6.2.0 Marriage Heart Expansion — 7 organic emotional moments for spouses and roommates:
/// 1. Annual Wedding Anniversary (real WeddingDate, confetti, gift, buff, optional celebration date)
/// 2. Real affection toward children at home (short indoor walk + heart emotes + real child name)
/// 3. Playful affectionate scolding for late arrival (23:30+) and passing out / 2:00 AM the night before
/// 4. Quick lunchbox / snack before heading out the farmhouse door (4-day persisted cooldown)
/// 5. Cozy night by the fireplace when raining/storming/snowing (+15 Stamina, warm steam, +15 friendship)
/// 6. Reaction when redecorating the farmhouse/cabin with new furniture
/// 7. Warm reunion when returning home from a vanilla town workday
///
/// All state is isolated per "{farmerId}|{spouseName}" pair for 100% Multi-Spouse and Co-op Cabin safety.
/// Zero Harmony patches; Host-authoritative; uses unified ModEntry.CurrentTick.
/// </summary>
public sealed class SpouseEmotionalMomentsService
{
    public static SpouseEmotionalMomentsService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.SpouseMomentsHistory";

    private sealed class SpouseMomentsSaveData
    {
        public Dictionary<string, int> LastAnniversaryYearByPair { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> LastLunchboxTotalDayByPair { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ActiveChildWalk
    {
        public string PairKey { get; init; } = string.Empty;
        public long FarmerId { get; init; }
        public string SpouseName { get; init; } = string.Empty;
        public string ChildName { get; init; } = string.Empty;
        public string HouseName { get; init; } = string.Empty;
        public ulong StartedTick { get; init; }
        public ulong WatchdogTick { get; init; }
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private SpouseMomentsSaveData _saveData = new();

    // Daily in-memory sets isolated by "{farmerId}|{spouseName}"
    private readonly HashSet<string> _didAnniversaryToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didChildAffectionToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _babyCareCountTodayByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _lastBabyCareTickByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didLateArrivalTonight = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didPassedOutReactionToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _rolledLunchboxToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didFireplaceCozyToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didRedecorateToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didWorkdayReturnToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _domesticVoiceCountTodayByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _lastDomesticVoiceTickByPair = new(StringComparer.OrdinalIgnoreCase);

    // Cross-day memory for farmers who passed out / stayed up past 2:00 AM last night
    private readonly HashSet<long> _farmersPassedOutLastNight = new();

    // Active timers & pending windows
    private readonly Dictionary<string, ulong> _fireplaceDwellStartTickByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _pendingWorkdayReunionUntilTimeByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveChildWalk> _activeChildWalks = new(StringComparer.OrdinalIgnoreCase);

    private ulong _dayStartedTick;
    private ulong _lastChildScanTick;
    private readonly Dictionary<long, string> _lastLocationByFarmerId = new();

    private SpouseEmotionalMomentsService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        ResetDailyInternal(clearPassedOutMemory: true);
        _saveData = new SpouseMomentsSaveData();
        if (!Context.IsMainPlayer || _helper == null)
            return;

        try
        {
            var loaded = _helper.Data.ReadSaveData<SpouseMomentsSaveData>(SaveDataKey);
            if (loaded != null)
            {
                _saveData = new SpouseMomentsSaveData
                {
                    LastAnniversaryYearByPair = new Dictionary<string, int>(
                        loaded.LastAnniversaryYearByPair ?? new Dictionary<string, int>(),
                        StringComparer.OrdinalIgnoreCase),
                    LastLunchboxTotalDayByPair = new Dictionary<string, int>(
                        loaded.LastLunchboxTotalDayByPair ?? new Dictionary<string, int>(),
                        StringComparer.OrdinalIgnoreCase)
                };
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseMoments] Failed reading SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    public void OnDayEnding()
    {
        if (!Context.IsMainPlayer || !Context.IsWorldReady)
            return;

        _farmersPassedOutLastNight.Clear();
        try
        {
            foreach (Farmer farmer in Game1.getOnlineFarmers())
            {
                if (farmer == null || !HasAnySpouseOrRoommate(farmer))
                    continue;

                bool passedOutOrTooLate = !farmer.isInBed.Value
                    || Game1.timeOfDay >= 2550
                    || farmer.Stamina <= 0f
                    || farmer.health <= 0;

                if (passedOutOrTooLate)
                {
                    _farmersPassedOutLastNight.Add(farmer.UniqueMultiplayerID);
                }
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        ResetDailyInternal(clearPassedOutMemory: false);
    }

    public void OnDayStarted()
    {
        ResetDailyInternal(clearPassedOutMemory: false);
        _dayStartedTick = ModEntry.CurrentTick;
        _lastChildScanTick = ModEntry.CurrentTick;
    }

    public void ResetAll()
    {
        ResetDailyInternal(clearPassedOutMemory: true);
        _saveData = new SpouseMomentsSaveData();
    }

    public void CancelIfDisabled(ActionsConfig cfg)
    {
        if (cfg == null) return;
        if (!cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpouseEmotionalMoments)
        {
            CancelActiveChildWalks();
            _fireplaceDwellStartTickByPair.Clear();
            _pendingWorkdayReunionUntilTimeByPair.Clear();
        }
    }

    private void ResetDailyInternal(bool clearPassedOutMemory)
    {
        CancelActiveChildWalks();
        _didAnniversaryToday.Clear();
        _didChildAffectionToday.Clear();
        _babyCareCountTodayByPair.Clear();
        _lastBabyCareTickByPair.Clear();
        _didLateArrivalTonight.Clear();
        _didPassedOutReactionToday.Clear();
        _rolledLunchboxToday.Clear();
        _didFireplaceCozyToday.Clear();
        _didRedecorateToday.Clear();
        _didWorkdayReturnToday.Clear();
        _domesticVoiceCountTodayByPair.Clear();
        _lastDomesticVoiceTickByPair.Clear();
        _fireplaceDwellStartTickByPair.Clear();
        _pendingWorkdayReunionUntilTimeByPair.Clear();
        _lastLocationByFarmerId.Clear();
        if (clearPassedOutMemory)
            _farmersPassedOutLastNight.Clear();
    }

    private void CancelActiveChildWalks()
    {
        foreach (var walk in _activeChildWalks.Values)
        {
            var npc = Game1.getCharacterFromName(walk.SpouseName);
            if (npc != null && !NpcActionExecutor.Instance.IsManagedCompanion(npc.Name))
            {
                npc.controller = null;
                npc.Halt();
            }
        }
        _activeChildWalks.Clear();
    }

    private void SaveHistory()
    {
        if (!Context.IsMainPlayer || _helper == null)
            return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _saveData);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseMoments] Failed saving SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    private static bool IsServiceEnabled()
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpouseEmotionalMoments)
            return false;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return false;
        if (Game1.paused || (!Context.IsMultiplayer && Game1.activeClickableMenu != null))
            return false;
        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
            return false;
        return true;
    }

    private static string MakePairKey(Farmer farmer, NPC spouse) => $"{farmer.UniqueMultiplayerID}|{spouse.Name}";

    private static bool IsRoommate(Farmer farmer, NPC spouse)
    {
        return farmer.friendshipData.TryGetValue(spouse.Name, out var fd) && fd != null && fd.IsRoommate();
    }

    private static bool HasAnySpouseOrRoommate(Farmer farmer)
    {
        if (farmer == null) return false;
        if (!string.IsNullOrWhiteSpace(farmer.spouse) && farmer.isMarriedOrRoommates())
            return true;
        foreach (var kv in farmer.friendshipData.Pairs)
        {
            if (kv.Value != null && (kv.Value.IsMarried() || kv.Value.IsRoommate()))
                return true;
        }
        return false;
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

    private static bool IsSpouseAvailable(NPC spouse)
    {
        if (spouse == null || spouse.currentLocation == null)
            return false;
        if (spouse.isSleeping.Value)
            return false;
        if (NpcActionExecutor.Instance.IsManagedCompanion(spouse.Name))
            return false;
        return true;
    }

    private static bool IsOwnerHouseLocation(GameLocation? loc, Farmer farmer, out FarmHouse? house)
    {
        house = NpcActionExecutor.GetOwnerHouse(farmer);
        if (loc == null || house == null)
            return false;
        return string.Equals(loc.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
    }

    private static void DeliverItemCoopSafe(Farmer farmer, NPC spouse, Item item)
    {
        if (farmer == null || item == null) return;

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal)
        {
            try
            {
                Game1.player!.addItemByMenuIfNecessaryElseHoldUp(item);
            }
            catch
            {
                try { Game1.player!.addItemToInventoryBool(item); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            }
        }
        else
        {
            int quality = item is StardewValley.Object o ? o.Quality : 0;
            ModEntry.MultiplayerSync?.SendSpouseGift(farmer.UniqueMultiplayerID, item.QualifiedItemId, item.Stack, spouse.Name, quality);
        }
    }

    private static bool CanSpeakAmbient(NPC spouse, bool bypassCooldown = false)
    {
        if (ModEntry.Config?.QuietPhotoMode == true)
            return false;
        return BubbleBreathingDirector.Instance.CanStartAmbientSpeech(
            spouse.currentLocation,
            spouse,
            ModEntry.CurrentTick,
            isTestOverride: bypassCooldown);
    }

    private static void SpeakBubble(NPC spouse, string text, int durationMs = 4200, bool registerBreath = true)
    {
        if (spouse == null || string.IsNullOrWhiteSpace(text)) return;
        if (ModEntry.Config?.QuietPhotoMode == true) return;
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, text, durationMs);
        if (registerBreath)
        {
            BubbleBreathingDirector.Instance.RecordSpeech(spouse.currentLocation, spouse, ModEntry.CurrentTick, durationMs, isPrioritySpeech: true);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // MAIN TICK & EVENT HOOKS
    // ═══════════════════════════════════════════════════════════════════════

    public void Update(ulong gameTick)
    {
        if (!IsServiceEnabled())
            return;

        // Clear stale overnight passed-out memory after 11:00 AM
        if (_farmersPassedOutLastNight.Count > 0 && Game1.timeOfDay >= 1100)
        {
            _farmersPassedOutLastNight.Clear();
        }

        // Tick any active child-affection indoor walk every 5 ticks
        if (_activeChildWalks.Count > 0 && gameTick % 5UL == 0UL)
        {
            UpdateActiveChildWalks(gameTick);
        }

        // Light periodic scans every 30 ticks (~0.5s)
        if (gameTick % 30UL != 0UL)
            return;

        bool runChildScan = gameTick >= _lastChildScanTick + 1800UL;
        if (runChildScan)
            _lastChildScanTick = gameTick;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || (!farmer.IsMainPlayer && !Game1.IsMultiplayer))
                continue;
            if (farmer.currentLocation == null || Air.Flight.FlightHost.IsFlying(farmer))
                continue;

            string curLocName = farmer.currentLocation.NameOrUniqueName ?? farmer.currentLocation.Name ?? string.Empty;
            bool hasPrevLoc = _lastLocationByFarmerId.TryGetValue(farmer.UniqueMultiplayerID, out string? prevLocName);
            _lastLocationByFarmerId[farmer.UniqueMultiplayerID] = curLocName;

            if (!HasAnySpouseOrRoommate(farmer))
                continue;

            // Host-authoritative warp detection for remote Farmhands entering their house/cabin late at night
            if (hasPrevLoc
                && !string.Equals(prevLocName, curLocName, StringComparison.OrdinalIgnoreCase)
                && farmer.UniqueMultiplayerID != Game1.player?.UniqueMultiplayerID)
            {
                CheckLateArrivalHome(farmer, farmer.currentLocation, prevLocName);
            }

            foreach (NPC spouse in EnumerateFarmerSpouses(farmer))
            {
                if (!IsSpouseAvailable(spouse))
                    continue;

                string pairKey = MakePairKey(farmer, spouse);
                bool isRoommate = IsRoommate(farmer, spouse);

                // 1. Annual Wedding Anniversary (06:10 - 13:00)
                if (Game1.timeOfDay >= 610 && Game1.timeOfDay <= 1300)
                {
                    if (CheckAnniversary(farmer, spouse, pairKey, isRoommate))
                        continue;
                }

                // 3B. Passed Out / 2:00 AM Next Morning (06:15 - 10:30)
                if (_farmersPassedOutLastNight.Contains(farmer.UniqueMultiplayerID)
                    && Game1.timeOfDay >= 615 && Game1.timeOfDay <= 1030
                    && gameTick >= _dayStartedTick + 120UL)
                {
                    if (CheckPassedOutNextMorning(farmer, spouse, pairKey, isRoommate))
                        continue;
                }

                // 4. Lunchbox before exit (07:30 - 11:30)
                if (Game1.timeOfDay >= 730 && Game1.timeOfDay <= 1130)
                {
                    CheckLunchboxBeforeExit(farmer, spouse, pairKey, isRoommate);
                }

                // 2. Child affection at home (08:30 - 20:30, scanned every ~30s)
                if (runChildScan && Game1.timeOfDay >= 830 && Game1.timeOfDay <= 2030)
                {
                    CheckChildAffection(farmer, spouse, pairKey, gameTick);
                }

                // 5. Cozy night by the fireplace (19:00 - 22:20, rain/storm/snow)
                if (Game1.timeOfDay >= 1900 && Game1.timeOfDay <= 2220)
                {
                    CheckFireplaceCozyNight(farmer, spouse, pairKey, isRoommate, gameTick);
                }

                // 7. Workday return reunion
                if (_pendingWorkdayReunionUntilTimeByPair.ContainsKey(pairKey))
                {
                    CheckWorkdayReturnReunion(farmer, spouse, pairKey, isRoommate);
                }

                // 8. v6.8.0 Natural everyday domestic chatter (max 2/day per pair, <= 7 tiles, respects BubbleBreathingDirector)
                if (gameTick >= _dayStartedTick + 900UL && gameTick % 180UL == 0UL)
                {
                    TrySpeakDailyDomesticVoice(farmer, spouse, pairKey, isRoommate, gameTick);
                }
            }
        }
    }

    private void TrySpeakDailyDomesticVoice(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, ulong gameTick)
    {
        if (!IsOwnerHouseLocation(farmer.currentLocation, farmer, out var house) || house == null)
            return;
        if (spouse.currentLocation != house)
            return;

        _domesticVoiceCountTodayByPair.TryGetValue(pairKey, out int spokenCount);
        if (spokenCount >= 2)
            return;

        if (_lastDomesticVoiceTickByPair.TryGetValue(pairKey, out ulong lastTick) && gameTick < lastTick + 3600UL)
            return;

        if (Vector2.Distance(farmer.Tile, spouse.Tile) > 7.0f)
            return;

        if (!CanSpeakAmbient(spouse))
            return;

        // Gentle ~12% roll every 3 seconds when nearby indoors
        if (Game1.random.NextDouble() >= 0.12)
            return;

        string? line = SpouseDomesticDialogueBank.Instance.TryPickHomeLine(farmer, spouse, isRoommate);
        if (string.IsNullOrWhiteSpace(line))
            return;

        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(isRoommate ? 32 : 20);
        SpeakBubble(spouse, line, 4400);

        _domesticVoiceCountTodayByPair[pairKey] = spokenCount + 1;
        _lastDomesticVoiceTickByPair[pairKey] = gameTick;
    }

    public void OnPlayerWarped(WarpedEventArgs e)
    {
        if (!IsServiceEnabled())
            return;
        if (e.Player == null || e.NewLocation == null)
            return;

        Farmer farmer = e.Player;
        string newLocName = e.NewLocation.NameOrUniqueName ?? e.NewLocation.Name ?? string.Empty;
        _lastLocationByFarmerId[farmer.UniqueMultiplayerID] = newLocName;
        CheckLateArrivalHome(farmer, e.NewLocation, e.OldLocation?.NameOrUniqueName);
    }

    private void CheckLateArrivalHome(Farmer farmer, GameLocation newLoc, string? oldLocName)
    {
        if (farmer == null || newLoc == null)
            return;

        // 3A. Late arrival home (23:30+)
        if (Game1.timeOfDay >= 2330 && IsOwnerHouseLocation(newLoc, farmer, out _))
        {
            bool cameFromOutside = string.IsNullOrEmpty(oldLocName)
                || !string.Equals(oldLocName, newLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);

            if (cameFromOutside)
            {
                foreach (NPC spouse in EnumerateFarmerSpouses(farmer))
                {
                    if (!IsSpouseAvailable(spouse)) continue;
                    if (!string.Equals(spouse.currentLocation?.NameOrUniqueName, newLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string pairKey = MakePairKey(farmer, spouse);
                    if (_didLateArrivalTonight.Contains(pairKey))
                        continue;

                    // whoever fell asleep at the table waiting for them has their own words
                    if (Evenings.EveningModule.IsAsleepAtTable(spouse))
                    {
                        _didLateArrivalTonight.Add(pairKey);
                        break;
                    }

                    TriggerLateArrival(farmer, spouse, pairKey, IsRoommate(farmer, spouse), isTest: false);
                    break;
                }
            }
        }
    }

    public void OnFurnitureListChanged(FurnitureListChangedEventArgs e)
    {
        if (!IsServiceEnabled())
            return;
        if (ModEntry.Config?.QuietPhotoMode == true)
            return;
        if (e.Location is not FarmHouse house)
            return;

        Furniture? added = e.Added?.FirstOrDefault(f => f != null);
        if (added == null)
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null) continue;
            if (!IsOwnerHouseLocation(house, farmer, out _))
                continue;

            foreach (NPC spouse in EnumerateFarmerSpouses(farmer))
            {
                if (!IsSpouseAvailable(spouse)) continue;
                if (!string.Equals(spouse.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string pairKey = MakePairKey(farmer, spouse);
                if (_didRedecorateToday.Contains(pairKey))
                    continue;

                TriggerRedecorateReaction(farmer, spouse, pairKey, added, IsRoommate(farmer, spouse), isTest: false);
                return;
            }
        }
    }

    public void NotifySpouseReturnedFromTownOuting(Farmer farmer, NPC spouse)
    {
        if (!IsServiceEnabled() || farmer == null || spouse == null)
            return;

        string pairKey = MakePairKey(farmer, spouse);
        if (_didWorkdayReturnToday.Contains(pairKey))
            return;

        _pendingWorkdayReunionUntilTimeByPair[pairKey] = NpcActionExecutor.AdvanceGameTime(Game1.timeOfDay, 120);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 1. ANNUAL WEDDING ANNIVERSARY
    // ═══════════════════════════════════════════════════════════════════════

    private bool CheckAnniversary(Farmer farmer, NPC spouse, string pairKey, bool isRoommate)
    {
        if (_didAnniversaryToday.Contains(pairKey))
            return false;

        if (_saveData.LastAnniversaryYearByPair.TryGetValue(pairKey, out int lastYear) && lastYear == Game1.year)
            return false;

        if (!farmer.friendshipData.TryGetValue(spouse.Name, out var fd) || fd?.WeddingDate == null)
            return false;

        WorldDate wd = fd.WeddingDate;
        if (wd.Season != Game1.season || wd.DayOfMonth != Game1.dayOfMonth || Game1.year <= wd.Year)
            return false;

        bool validLoc = IsOwnerHouseLocation(farmer.currentLocation, farmer, out _) || farmer.currentLocation is Farm;
        if (!validLoc || spouse.currentLocation == null)
            return false;
        if (!string.Equals(farmer.currentLocation!.NameOrUniqueName, spouse.currentLocation.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return false;
        if (Vector2.Distance(farmer.Tile, spouse.Tile) > 7f)
            return false;

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal && (!ValleyBuddies.Utilities.Moment.IsFree || Game1.dialogueUp || Game1.activeClickableMenu != null))
            return false;

        int years = Math.Max(1, Game1.year - wd.Year);
        TriggerAnniversary(farmer, spouse, pairKey, isRoommate, years, isTest: false);
        return true;
    }

    private void TriggerAnniversary(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, int years, bool isTest)
    {
        if (!isTest)
        {
            _didAnniversaryToday.Add(pairKey);
            _saveData.LastAnniversaryYearByPair[pairKey] = Game1.year;
            SaveHistory();
        }

        GameLocation loc = spouse.currentLocation ?? farmer.currentLocation ?? Game1.currentLocation;
        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);

        LivingVisualFxService.SpawnBirthdayConfetti(loc, (spouse.Position + farmer.Position) / 2f, 18);
        try { loc?.playSound("getNewSpecialItem"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        // Pick anniversary gift
        string giftId;
        int quality = 0;
        if (isRoommate)
        {
            giftId = Game1.random.Next(2) == 0 ? "(O)221" : "(O)797"; // Pink Cake or Pearl
        }
        else
        {
            int pick = Game1.random.Next(3);
            if (pick == 0) giftId = "(O)221"; // Pink Cake
            else if (pick == 1) { giftId = "(O)348"; quality = 2; } // Gold-quality Wine
            else giftId = "(O)797"; // Pearl
        }

        Item? gift = SafeItemResolver.TryCreateValidItem(giftId, 1);
        if (gift is StardewValley.Object obj && quality > 0)
            obj.Quality = quality;

        string itemName = gift?.DisplayName ?? gift?.Name ?? "Pink Cake";
        if (gift != null)
            DeliverItemCoopSafe(farmer, spouse, gift);

        try { farmer.changeFriendship(75, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        if (!isTest)
            ValleyGossipService.Instance.RecordRumor(farmer, "anniversary", spouse.Name, "");

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal)
        {
            try
            {
                var buff = new Buff(
                    id: "ValleyBuddies_AnniversaryJoy",
                    displayName: I18n.Get("spouse.anniversary.buff_name"),
                    iconTexture: Game1.buffsIcons,
                    iconSheetIndex: 4,
                    duration: 180000,
                    effects: new BuffEffects
                    {
                        LuckLevel = { 1f },
                        Speed = { 1f }
                    });
                Game1.player?.applyBuff(buff);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

            string msgKey = isRoommate ? "spouse.anniversary.msg_roommate" : "spouse.anniversary.msg";
            string emotion = isRoommate ? "$h" : "$l";
            string text = I18n.Get(msgKey, new
            {
                playerName = farmer.displayName ?? farmer.Name,
                years = years.ToString(),
                itemName
            });

            DelayedAction.functionAfterDelay(() =>
            {
                try
                {
                    if (!Context.IsWorldReady || Game1.player == null) return;
                    PortraitDialogueHelper.ShowPortraitDialogue(
                        spouse,
                        text,
                        emotion,
                        onClosed: () => QueueAnniversaryFollowupQuestion(farmer, spouse, isRoommate));
                }
                catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            }, 350);
        }
        else
        {
            ModEntry.MultiplayerSync?.SendLivingEventBuff(farmer.UniqueMultiplayerID, "firefly_luck");
            ModEntry.MultiplayerSync?.SendPortraitDialogue(new PortraitDialogueMessage
            {
                TargetFarmerId = farmer.UniqueMultiplayerID,
                NpcName = spouse.Name,
                TextKey = isRoommate ? "spouse.anniversary.msg_roommate" : "spouse.anniversary.msg",
                EmotionTag = isRoommate ? "$h" : "$l",
                ItemDisplayName = itemName,
                ItemLine = Utilities.SpokenLine.SeedOfName(itemName),
                Years = years
            });
        }
    }

    private static void QueueAnniversaryFollowupQuestion(Farmer farmer, NPC spouse, bool isRoommate)
    {
        if (!Context.IsWorldReady || Game1.player == null)
            return;

        try
        {
            var responses = new[]
            {
                new Response("date", I18n.Get("spouse.anniversary.choice_date")),
                new Response("home", I18n.Get("spouse.anniversary.choice_home"))
            };

            Game1.currentLocation?.createQuestionDialogue(
                I18n.Get("spouse.anniversary.choice_prompt", new { npcName = spouse.displayName ?? spouse.Name }),
                responses,
                (who, key) =>
                {
                    if (key == "date")
                    {
                        NpcActionExecutor.Instance.MarkSpouseDateAccepted(spouse, who ?? farmer);
                    }
                    else if (key == "home")
                    {
                        spouse.doEmote(20);
                        string replyKey = isRoommate ? "spouse.anniversary.home_reply_roommate" : "spouse.anniversary.home_reply";
                        SpeakBubble(spouse, I18n.Get(replyKey, new { playerName = (who ?? farmer).displayName ?? (who ?? farmer).Name }), 4200);
                    }
                },
                spouse);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 2. CHILD AFFECTION AT HOME
    // ═══════════════════════════════════════════════════════════════════════

    private void CheckChildAffection(Farmer farmer, NPC spouse, string pairKey, ulong gameTick)
    {
        if (_activeChildWalks.ContainsKey(pairKey))
            return;
        if (!IsOwnerHouseLocation(spouse.currentLocation, farmer, out FarmHouse? house) || house == null)
            return;
        if (!string.Equals(farmer.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return;
        if (spouse.controller != null || spouse.isSleeping.Value)
            return;
        if (Game1.timeOfDay >= 2130)
            return;
        if (!CanSpeakAmbient(spouse))
            return;

        // v8.9.9: Allow 1 to 2 baby/toddler care moments per day (>= 1200 ticks = 20s cooldown)
        // covering ALL vanilla Child stages (Age 0-1 crib, Age 2 crawling, Age 3 toddler),
        // without skipping sleeping crib babies!
        int doneToday = _babyCareCountTodayByPair.TryGetValue(pairKey, out int cnt) ? cnt : 0;
        if (doneToday >= 2)
            return;
        if (_lastBabyCareTickByPair.TryGetValue(pairKey, out ulong lastTick) && gameTick < lastTick + 1200UL)
            return;

        Child? vanillaChild = house.characters
            .OfType<Child>()
            .Where(c => c != null && !c.IsInvisible && (c.Age <= 1 || !c.isSleeping.Value))
            .OrderByDescending(c => c.Age)
            .FirstOrDefault();

        NPC? targetChildOrGrown = vanillaChild;
        if (targetChildOrGrown == null)
        {
            if (_didChildAffectionToday.Contains(pairKey))
                return;
            targetChildOrGrown = house.characters.FirstOrDefault(c =>
                c != null
                && !c.isSleeping.Value
                && !c.IsInvisible
                && GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(c));
        }
        if (targetChildOrGrown == null)
            return;

        // 55% chance per scan while owner is home
        if (Game1.random.NextDouble() > 0.55)
            return;

        StartChildAffectionWalk(farmer, spouse, targetChildOrGrown, house, pairKey, gameTick, isTest: false);
    }

    private void StartChildAffectionWalk(Farmer farmer, NPC spouse, NPC child, FarmHouse house, string pairKey, ulong gameTick, bool isTest)
    {
        if (!isTest)
        {
            if (child is Child)
            {
                _babyCareCountTodayByPair[pairKey] = (_babyCareCountTodayByPair.TryGetValue(pairKey, out int prev) ? prev : 0) + 1;
                _lastBabyCareTickByPair[pairKey] = gameTick;
            }
            else
            {
                _didChildAffectionToday.Add(pairKey);
            }
        }

        float dist = Vector2.Distance(spouse.Tile, child.Tile);
        if (dist <= 2.6f)
        {
            CompleteChildAffectionMoment(farmer, spouse, child, IsRoommate(farmer, spouse), isTest);
            return;
        }

        Point standTile = NpcActionExecutor.FindBestWalkableIndoorStandTile(house, child.TilePoint, maxRadius: 3);
        bool started = NpcActionExecutor.TryStartPathTo(spouse, house, standTile, allowWarpExit: false);
        if (!started)
        {
            // Fallback immediately if path is obstructed by crib/furniture
            CompleteChildAffectionMoment(farmer, spouse, child, IsRoommate(farmer, spouse), isTest);
            return;
        }

        _activeChildWalks[pairKey] = new ActiveChildWalk
        {
            PairKey = pairKey,
            FarmerId = farmer.UniqueMultiplayerID,
            SpouseName = spouse.Name,
            ChildName = child.Name,
            HouseName = house.NameOrUniqueName,
            StartedTick = gameTick,
            WatchdogTick = gameTick + 300UL // 5-second watchdog
        };
    }

    private void UpdateActiveChildWalks(ulong gameTick)
    {
        foreach (var kv in _activeChildWalks.ToList())
        {
            var walk = kv.Value;
            var spouse = Game1.getCharacterFromName(walk.SpouseName);
            var farmer = Game1.GetPlayer(walk.FarmerId, onlyOnline: true);

            if (spouse == null || farmer == null || !IsSpouseAvailable(spouse)
                || !string.Equals(spouse.currentLocation?.NameOrUniqueName, walk.HouseName, StringComparison.OrdinalIgnoreCase))
            {
                _activeChildWalks.Remove(kv.Key);
                continue;
            }

            NPC? child = spouse.currentLocation?.characters
                .FirstOrDefault(c => c != null
                    && !c.IsInvisible
                    && (c is Child || GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(c))
                    && string.Equals(c.Name, walk.ChildName, StringComparison.OrdinalIgnoreCase));
            if (child == null)
            {
                spouse.controller = null;
                spouse.Halt();
                _activeChildWalks.Remove(kv.Key);
                continue;
            }

            float dist = Vector2.Distance(spouse.Tile, child.Tile);
            bool arrived = dist <= 2.5f || spouse.controller == null;
            bool timedOut = gameTick >= walk.WatchdogTick;

            if (arrived || timedOut)
            {
                spouse.controller = null;
                spouse.Halt();
                _activeChildWalks.Remove(kv.Key);
                CompleteChildAffectionMoment(farmer, spouse, child, IsRoommate(farmer, spouse), isTest: false);
            }
        }
    }

    private static void CompleteChildAffectionMoment(Farmer farmer, NPC spouse, NPC child, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;

        spouse.controller = null;
        spouse.Halt();
        spouse.faceGeneralDirection(child.Position);
        spouse.doEmote(Game1.random.Next(2) == 0 ? 20 : 32);
        try { spouse.currentLocation?.playSound("dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        string childDisplay = !string.IsNullOrWhiteSpace(child.displayName) ? child.displayName : child.Name;
        bool isGrownChild = GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(child);
        string key;
        if (isGrownChild)
        {
            child.doEmote(20);
            key = $"spouse.grown_child_affection.v{Game1.random.Next(1, 4)}";
        }
        else if (child is Child vanillaChild)
        {
            if (vanillaChild.Age <= 1)
            {
                key = $"spouse.baby_care.crib.v{Game1.random.Next(1, 5)}";
            }
            else if (vanillaChild.Age == 2)
            {
                key = $"spouse.baby_care.crawl.v{Game1.random.Next(1, 5)}";
                if (!vanillaChild.isSleeping.Value)
                {
                    try { vanillaChild.jump(); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    vanillaChild.doEmote(Game1.random.Next(2) == 0 ? 20 : 32);
                }
            }
            else
            {
                key = $"spouse.baby_care.toddler.v{Game1.random.Next(1, 6)}";
                if (!vanillaChild.isSleeping.Value)
                {
                    try { vanillaChild.jump(); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    vanillaChild.doEmote(Game1.random.Next(2) == 0 ? 20 : 32);
                }
            }
        }
        else
        {
            child.doEmote(20);
            key = isRoommate
                ? $"spouse.child_affection_roommate.v{Game1.random.Next(1, 3)}"
                : $"spouse.child_affection.v{Game1.random.Next(1, 4)}";
        }

        SpeakBubble(spouse, I18n.Get(key, new
        {
            childName = childDisplay,
            playerName = farmer.displayName ?? farmer.Name
        }), 4400);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 3. LATE ARRIVAL (23:30+) & PASSED OUT / 2:00 AM NEXT MORNING
    // ═══════════════════════════════════════════════════════════════════════

    private void TriggerLateArrival(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;
        if (!isTest)
            _didLateArrivalTonight.Add(pairKey);

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(Game1.random.Next(2) == 0 ? 16 : 28);

        string key = isRoommate
            ? $"spouse.late.arrival_roommate.v{Game1.random.Next(1, 3)}"
            : $"spouse.late.arrival.v{Game1.random.Next(1, 4)}";

        SpeakBubble(spouse, I18n.Get(key, new { playerName = farmer.displayName ?? farmer.Name }), 4500);
    }

    private bool CheckPassedOutNextMorning(Farmer farmer, NPC spouse, string pairKey, bool isRoommate)
    {
        if (_didPassedOutReactionToday.Contains(pairKey))
            return false;
        if (!IsOwnerHouseLocation(farmer.currentLocation, farmer, out FarmHouse? house) || house == null)
            return false;
        if (!string.Equals(spouse.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return false;
        if (Vector2.Distance(farmer.Tile, spouse.Tile) > 6.5f)
            return false;

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal && (Game1.dialogueUp || Game1.activeClickableMenu != null))
            return false;

        TriggerPassedOutReaction(farmer, spouse, pairKey, isRoommate, isTest: false);
        return true;
    }

    private void TriggerPassedOutReaction(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;
        if (!isTest)
        {
            _didPassedOutReactionToday.Add(pairKey);
            _farmersPassedOutLastNight.Remove(farmer.UniqueMultiplayerID);
        }

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(28);

        string drinkId = Game1.random.Next(2) == 0 ? "(O)395" : "(O)614"; // Coffee or Green Tea
        Item? drink = SafeItemResolver.TryCreateValidItem(drinkId, 1);
        string itemName = drink?.DisplayName ?? drink?.Name ?? "Coffee";
        if (drink != null)
            DeliverItemCoopSafe(farmer, spouse, drink);

        string key = isRoommate
            ? $"spouse.late.passed_out_roommate.v{Game1.random.Next(1, 3)}"
            : $"spouse.late.passed_out.v{Game1.random.Next(1, 4)}";

        SpeakBubble(spouse, I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            itemName
        }), 4800);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 4. QUICK LUNCHBOX / SNACK BEFORE EXIT
    // ═══════════════════════════════════════════════════════════════════════

    private static readonly string[] LunchboxSnackIds = { "(O)216", "(O)403", "(O)243", "(O)241", "(O)196" };

    private void CheckLunchboxBeforeExit(Farmer farmer, NPC spouse, string pairKey, bool isRoommate)
    {
        if (_rolledLunchboxToday.Contains(pairKey))
            return;

        if (_saveData.LastLunchboxTotalDayByPair.TryGetValue(pairKey, out int lastTotalDay)
            && Game1.Date.TotalDays - lastTotalDay < 4)
        {
            return;
        }

        if (!IsOwnerHouseLocation(farmer.currentLocation, farmer, out FarmHouse? house) || house == null)
            return;
        if (!string.Equals(spouse.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return;

        // Do not collide with pending morning breakfast
        if (NpcActionExecutor.Instance.TryGetSpouseHomeState(spouse.Name, out var sState) && sState.PreparedBreakfastItem != null)
            return;

        Vector2 entryTile = house.getEntryLocation().ToVector2();
        if (Vector2.Distance(farmer.Tile, entryTile) > 3.5f)
            return;

        // Roll once per day per pair
        _rolledLunchboxToday.Add(pairKey);
        bool badWeather = Game1.isRaining || Game1.isLightning || Game1.isSnowing;
        double chance = badWeather ? 0.55 : 0.25;
        if (Game1.random.NextDouble() > chance)
            return;

        TriggerLunchbox(farmer, spouse, pairKey, isRoommate, isTest: false);
    }

    private void TriggerLunchbox(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;
        if (!isTest)
        {
            _saveData.LastLunchboxTotalDayByPair[pairKey] = Game1.Date.TotalDays;
            SaveHistory();
        }

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);
        try { spouse.currentLocation?.playSound("coin"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        string snackId = LunchboxSnackIds[Game1.random.Next(LunchboxSnackIds.Length)];
        Item? snack = SafeItemResolver.TryCreateValidItem(snackId, 1);
        string itemName = snack?.DisplayName ?? snack?.Name ?? "Field Snack";
        if (snack != null)
            DeliverItemCoopSafe(farmer, spouse, snack);

        bool badWeather = Game1.isRaining || Game1.isLightning || Game1.isSnowing;
        string key;
        if (isRoommate)
            key = $"spouse.lunchbox.roommate.v{Game1.random.Next(1, 3)}";
        else if (badWeather)
            key = $"spouse.lunchbox.rain.v{Game1.random.Next(1, 3)}";
        else
            key = $"spouse.lunchbox.sun.v{Game1.random.Next(1, 3)}";

        SpeakBubble(spouse, I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            itemName
        }), 4600);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 5. COZY NIGHT BY THE FIREPLACE
    // ═══════════════════════════════════════════════════════════════════════

    private void CheckFireplaceCozyNight(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, ulong gameTick)
    {
        if (_didFireplaceCozyToday.Contains(pairKey))
            return;
        if (ModEntry.Config?.QuietPhotoMode == true)
            return;
        if (!(Game1.isRaining || Game1.isLightning || Game1.isSnowing))
            return;

        if (!IsOwnerHouseLocation(farmer.currentLocation, farmer, out FarmHouse? house) || house == null)
        {
            _fireplaceDwellStartTickByPair.Remove(pairKey);
            return;
        }
        if (!string.Equals(spouse.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
        {
            _fireplaceDwellStartTickByPair.Remove(pairKey);
            return;
        }

        Furniture? fireplace = house.furniture?.FirstOrDefault(f =>
            f != null && (f.furniture_type.Value == Furniture.fireplace
                || f.Name.Contains("Fireplace", StringComparison.OrdinalIgnoreCase)));
        if (fireplace == null)
        {
            _fireplaceDwellStartTickByPair.Remove(pairKey);
            return;
        }

        Vector2 fpTile = fireplace.TileLocation;
        bool farmerNear = Vector2.Distance(farmer.Tile, fpTile) <= 5.0f;
        bool spouseNear = Vector2.Distance(spouse.Tile, fpTile) <= 8.0f;

        if (!farmerNear || !spouseNear)
        {
            _fireplaceDwellStartTickByPair.Remove(pairKey);
            return;
        }

        if (!_fireplaceDwellStartTickByPair.TryGetValue(pairKey, out ulong startTick))
        {
            _fireplaceDwellStartTickByPair[pairKey] = gameTick;
            return;
        }

        // Wait ~3.5 seconds (210 ticks)
        if (gameTick - startTick < 210UL)
            return;

        _fireplaceDwellStartTickByPair.Remove(pairKey);
        TriggerFireplaceCozyNight(farmer, spouse, pairKey, fireplace, isRoommate, isTest: false);
    }

    private void TriggerFireplaceCozyNight(Farmer farmer, NPC spouse, string pairKey, Furniture? fireplace, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;
        if (!isTest)
            _didFireplaceCozyToday.Add(pairKey);

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);

        Vector2 fxOrigin = fireplace != null
            ? new Vector2(fireplace.TileLocation.X * 64f + 32f, fireplace.TileLocation.Y * 64f + 16f)
            : spouse.Position;
        LivingVisualFxService.SpawnWarmSteam(spouse.currentLocation, fxOrigin);

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal)
        {
            farmer.Stamina = Math.Min(farmer.MaxStamina, farmer.Stamina + 15f);
        }
        else
        {
            ModEntry.MultiplayerSync?.SendSupportHeal(farmer.UniqueMultiplayerID, 0, 15f, spouse.Name);
        }

        try { farmer.changeFriendship(15, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        string key;
        if (isRoommate)
            key = $"spouse.fireplace.roommate.v{Game1.random.Next(1, 3)}";
        else if (Game1.isSnowing)
            key = $"spouse.fireplace.snow.v{Game1.random.Next(1, 3)}";
        else
            key = $"spouse.fireplace.rain.v{Game1.random.Next(1, 4)}";

        SpeakBubble(spouse, I18n.Get(key, new { playerName = farmer.displayName ?? farmer.Name }), 4600);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 6. REACTION WHEN REDECORATING THE HOUSE
    // ═══════════════════════════════════════════════════════════════════════

    private void TriggerRedecorateReaction(Farmer farmer, NPC spouse, string pairKey, Furniture? addedFurniture, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;
        if (!isTest)
            _didRedecorateToday.Add(pairKey);

        spouse.Halt();
        if (addedFurniture != null)
            spouse.faceGeneralDirection(addedFurniture.TileLocation * 64f);
        else
            spouse.faceGeneralDirection(farmer.Position);

        spouse.doEmote(Game1.random.Next(2) == 0 ? 16 : 20);

        string itemName = !string.IsNullOrWhiteSpace(addedFurniture?.DisplayName)
            ? addedFurniture!.DisplayName
            : (!string.IsNullOrWhiteSpace(addedFurniture?.Name) ? addedFurniture!.Name : I18n.Get("spouse.redecorate.default_item"));

        string key = isRoommate
            ? $"spouse.redecorate_roommate.v{Game1.random.Next(1, 3)}"
            : $"spouse.redecorate.v{Game1.random.Next(1, 4)}";

        SpeakBubble(spouse, I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            itemName
        }), 4400);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 7. WORKDAY RETURN REUNION
    // ═══════════════════════════════════════════════════════════════════════

    private void CheckWorkdayReturnReunion(Farmer farmer, NPC spouse, string pairKey, bool isRoommate)
    {
        if (!_pendingWorkdayReunionUntilTimeByPair.TryGetValue(pairKey, out int untilTime))
            return;

        if (Game1.timeOfDay > untilTime || _didWorkdayReturnToday.Contains(pairKey))
        {
            _pendingWorkdayReunionUntilTimeByPair.Remove(pairKey);
            return;
        }

        if (!IsOwnerHouseLocation(farmer.currentLocation, farmer, out FarmHouse? house) || house == null)
            return;
        if (!string.Equals(spouse.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return;
        if (Vector2.Distance(farmer.Tile, spouse.Tile) > 9f)
            return;

        _pendingWorkdayReunionUntilTimeByPair.Remove(pairKey);
        TriggerWorkdayReturnReunion(farmer, spouse, pairKey, isRoommate, isTest: false);
    }

    private void TriggerWorkdayReturnReunion(Farmer farmer, NPC spouse, string pairKey, bool isRoommate, bool isTest)
    {
        if (!isTest && !CanSpeakAmbient(spouse))
            return;
        if (!isTest)
            _didWorkdayReturnToday.Add(pairKey);

        // Coordinate with SpouseHome evening welcome so we never double-greet on entry
        if (NpcActionExecutor.Instance.TryGetSpouseHomeState(spouse.Name, out var sState))
        {
            sState.DidEveningWelcomeToday = true;
        }

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);
        try { farmer.changeFriendship(10, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        string key = isRoommate
            ? $"spouse.workday_return_roommate.v{Game1.random.Next(1, 3)}"
            : $"spouse.workday_return.v{Game1.random.Next(1, 5)}";

        SpeakBubble(spouse, I18n.Get(key, new { playerName = farmer.displayName ?? farmer.Name }), 4600);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // QA CONSOLE COMMAND: vb_test_spouse_moment
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryTriggerTestMoment(string? kindArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first before running vb_test_spouse_moment.";
            return false;
        }

        string kind = (kindArg ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(kind))
        {
            report = "Usage: vb_test_spouse_moment <anniversary|child|late|passed_out|lunchbox|fireplace|redecorate|workday_return>";
            return false;
        }

        Farmer farmer = Game1.player;
        NPC? spouse = EnumerateFarmerSpouses(farmer).FirstOrDefault();
        bool fallbackVillager = false;
        if (spouse == null)
        {
            spouse = farmer.currentLocation?.characters
                .OfType<NPC>()
                .Where(n => n != null && n.IsVillager)
                .OrderBy(n => Vector2.Distance(n.Tile, farmer.Tile))
                .FirstOrDefault();
            fallbackVillager = true;
        }

        if (spouse == null)
        {
            report = "No spouse/roommate or nearby villager found to test.";
            return false;
        }

        string pairKey = MakePairKey(farmer, spouse);
        bool isRoommate = !fallbackVillager && IsRoommate(farmer, spouse);
        string note = fallbackVillager ? $" (unmarried save — using nearest villager {spouse.Name})" : $" (spouse={spouse.Name}, roommate={isRoommate})";

        switch (kind)
        {
            case "anniversary":
                int years = 1;
                if (farmer.friendshipData.TryGetValue(spouse.Name, out var fd) && fd?.WeddingDate != null)
                    years = Math.Max(1, Game1.year - fd.WeddingDate.Year);
                TriggerAnniversary(farmer, spouse, pairKey, isRoommate, years, isTest: true);
                report = $"Triggered Anniversary moment (years={years}){note}.";
                return true;

            case "child":
                FarmHouse? house = NpcActionExecutor.GetOwnerHouse(farmer);
                NPC? child = (NPC?)house?.characters.OfType<Child>().FirstOrDefault(c => c != null && !c.IsInvisible)
                    ?? house?.characters.FirstOrDefault(c => c != null && !c.IsInvisible && GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(c))
                    ?? (NPC?)farmer.currentLocation?.characters.OfType<Child>().FirstOrDefault(c => c != null && !c.IsInvisible)
                    ?? farmer.currentLocation?.characters.FirstOrDefault(c => c != null && !c.IsInvisible && GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(c));
                if (child != null && house != null && string.Equals(spouse.currentLocation?.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                {
                    StartChildAffectionWalk(farmer, spouse, child, house, pairKey, ModEntry.CurrentTick, isTest: true);
                    report = $"Triggered Child Affection moment for child '{child.displayName ?? child.Name}'{note}.";
                }
                else
                {
                    spouse.doEmote(20);
                    string key = isRoommate ? "spouse.child_affection_roommate.v1" : "spouse.child_affection.v1";
                    SpeakBubble(spouse, I18n.Get(key, new { childName = child?.displayName ?? child?.Name ?? "Leo", playerName = farmer.displayName ?? farmer.Name }), 4400, registerBreath: false);
                    report = $"Triggered Child Affection preview bubble (no awake child in same room){note}.";
                }
                return true;

            case "late":
                TriggerLateArrival(farmer, spouse, pairKey, isRoommate, isTest: true);
                report = $"Triggered Late Arrival moment{note}.";
                return true;

            case "passed_out":
                TriggerPassedOutReaction(farmer, spouse, pairKey, isRoommate, isTest: true);
                report = $"Triggered Passed Out Next Morning moment{note}.";
                return true;

            case "lunchbox":
                TriggerLunchbox(farmer, spouse, pairKey, isRoommate, isTest: true);
                report = $"Triggered Lunchbox Before Exit moment{note}.";
                return true;

            case "fireplace":
                FarmHouse? fpHouse = NpcActionExecutor.GetOwnerHouse(farmer);
                Furniture? fp = fpHouse?.furniture?.FirstOrDefault(f =>
                    f != null && (f.furniture_type.Value == Furniture.fireplace || f.Name.Contains("Fireplace", StringComparison.OrdinalIgnoreCase)));
                TriggerFireplaceCozyNight(farmer, spouse, pairKey, fp, isRoommate, isTest: true);
                report = $"Triggered Fireplace Cozy Night moment{note}.";
                return true;

            case "redecorate":
                FarmHouse? decHouse = NpcActionExecutor.GetOwnerHouse(farmer);
                Furniture? sampleFurn = decHouse?.furniture?.FirstOrDefault(f => f != null);
                TriggerRedecorateReaction(farmer, spouse, pairKey, sampleFurn, isRoommate, isTest: true);
                report = $"Triggered Redecorate Reaction moment{note}.";
                return true;

            case "workday_return":
                TriggerWorkdayReturnReunion(farmer, spouse, pairKey, isRoommate, isTest: true);
                report = $"Triggered Workday Return Reunion moment{note}.";
                return true;

            default:
                report = $"Unknown moment '{kind}'. Valid: anniversary, child, late, passed_out, lunchbox, fireplace, redecorate, workday_return.";
                return false;
        }
    }
}
