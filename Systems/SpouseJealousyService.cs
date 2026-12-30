namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Multiplayer;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.9.0 Emergent Jealousy, Playful Pouting &amp; Reconciliation System (SpouseJealousyService):
/// - Strictly isolated per pair "{farmerId}|{partnerName}" (100% Multi-Spouse + Co-op Cabins safe)
/// - Weekly rhythm cap (default 7 days per pair) and max 1 jealousy episode farm-wide per day
/// - Zero false positives: romancable third-parties only, never children, never on their birthday,
///   and respects PolyamoryNoCoSpouseJealousy for co-spouses of the same farmer
/// - Adorable best-friend tone for Krobus / Apples / roommates (never romantic drama)
/// - 5 zero-Harmony triggers: romantic/flower/loved gift, outing/date, caught in public, sleepover/camp, home confrontation
/// - Native transient Event confrontation cutscene ("-1", markEventSeen = false, zero save pollution) with 3 interactive choices
/// - Temporary Pout state (clears at day end) with 3 real ways to reconcile (gift, affection, date) + morning apology letter.
/// </summary>
public sealed class SpouseJealousyService
{
    public static SpouseJealousyService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.JealousyHistory";
    private const string ModDataCooldownPrefix = "Juxxan.ValleyBuddies/Jealousy/";
    private const string ModDataPendingLetterPrefix = "Juxxan.ValleyBuddies/JealousyPendingLetter/";
    private const string ModDataThirdPartyPrefix = "Juxxan.ValleyBuddies/JealousyThirdParty/";
    private const ulong WarpBreathDelayTicks = 132UL; // ~2.2s breathing room on entering home
    private const ulong PoutBubbleMinGapTicks = 2700UL; // ~45 seconds between pout bubbles
    private const float LiveGiftWitnessRangeTiles = 12f;
    private const float PublicCaughtRangeTiles = 8f;
    private const float PoutApproachRangeTiles = 5.5f;
    private const float ThirdPartyApproachRangeTiles = 6.0f;
    private const float ThirdPartyPartnerSeparationTiles = 5.0f;
    private const int MaxPendingThirdPartyReactions = 4;
    private const int OutingJealousyThresholdMinutes = 120; // > 2 in-game hours walking together

    private static readonly HashSet<string> NamedThirdPartyVoiceCharacters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Abigail", "Penny", "Haley", "Sebastian", "Sam", "Alex",
        "Leah", "Elliott", "Harvey", "Maru", "Emily", "Shane",
        "Sophia", "Claire", "Lance", "Olivia", "Victor", "Scarlett"
    };

    private static readonly HashSet<string> NamedVoiceCharacters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Abigail", "Alex", "Elliott", "Emily", "Haley", "Harvey",
        "Leah", "Maru", "Penny", "Sam", "Sebastian", "Shane",
        "Sophia", "Claire", "Lance", "Olivia", "Victor", "Wizard", "Scarlett",
        "Krobus", "Apples"
    };

    private sealed class JealousyPairRecord
    {
        public int LastJealousyTotalDay { get; set; } = -999;
        public bool PendingMorningApologyLetter { get; set; }
        public string PendingLetterOtherNpc { get; set; } = string.Empty;
    }

    private sealed class JealousySaveData
    {
        public Dictionary<string, JealousyPairRecord> Pairs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class PendingJealousyTrigger
    {
        public string Reason { get; set; } = "outing";
        public string OtherNpcName { get; set; } = string.Empty;
        public string ItemName { get; set; } = string.Empty;
        public bool WitnessedInPerson { get; set; }
        public int RecordedTime { get; set; }
    }

    private sealed class DailyPairJealousyState
    {
        public PendingJealousyTrigger? PendingTrigger { get; set; }
        public bool IsPoutingToday { get; set; }
        public string PoutOtherNpcName { get; set; } = string.Empty;
        public int PoutBubblesSpoken { get; set; }
        public ulong LastPoutTick { get; set; }
        public bool EpisodeConsumedToday { get; set; }
    }

    private sealed class PendingThirdPartyReaction
    {
        public string OtherNpcName { get; set; } = string.Empty;
        public string PartnerName { get; set; } = string.Empty;
        public string Reason { get; set; } = "outing";
        public int ExpiresTotalDay { get; set; }
        public ulong EarliestTick { get; set; }
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private JealousySaveData _saveData = new();

    private readonly Dictionary<string, DailyPairJealousyState> _dailyByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _companionOutingStartMinutes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _outingReportedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PendingThirdPartyReaction> _pendingThirdPartyReactions = new();

    private bool _triggeredEpisodeFarmWideToday;
    private bool _isStartingFade;
    private ulong _pendingHomeEvalTick;
    private string? _pendingHomeLocationName;
    private ulong _lastPeriodicCheckTick;

    private SpouseJealousyService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        ResetDailyState();
        _saveData = new JealousySaveData();

        if (!Context.IsMainPlayer)
        {
            if (Game1.player != null)
            {
                try
                {
                    foreach (var kvp in Game1.player.modData.Pairs)
                    {
                        if (string.IsNullOrEmpty(kvp.Key) || !kvp.Key.StartsWith(ModDataCooldownPrefix, StringComparison.OrdinalIgnoreCase))
                            continue;

                        string partnerName = kvp.Key[ModDataCooldownPrefix.Length..];
                        if (string.IsNullOrWhiteSpace(partnerName))
                            continue;

                        if (int.TryParse(kvp.Value, out int lastDay))
                        {
                            string pairKey = $"{Game1.player.UniqueMultiplayerID}|{partnerName}";
                            _saveData.Pairs[pairKey] = new JealousyPairRecord { LastJealousyTotalDay = lastDay };
                        }
                    }
                }
                catch (Exception ex)
                {
                    _monitor?.Log($"[SpouseJealousy] Failed reading farmhand modData: {ex.Message}", LogLevel.Trace);
                }
            }
            LoadPendingThirdPartyFromModData();
            return;
        }

        if (_helper == null)
        {
            LoadPendingThirdPartyFromModData();
            return;
        }

        try
        {
            var loaded = _helper.Data.ReadSaveData<JealousySaveData>(SaveDataKey);
            if (loaded?.Pairs != null)
            {
                _saveData = new JealousySaveData
                {
                    Pairs = new Dictionary<string, JealousyPairRecord>(loaded.Pairs, StringComparer.OrdinalIgnoreCase)
                };
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseJealousy] Failed reading SaveData: {ex.Message}", LogLevel.Trace);
        }

        LoadPendingThirdPartyFromModData();
    }

    public void OnDayStarted(DynamicMailService? mailService = null, MultiplayerSyncService? syncService = null)
    {
        ResetDailyState();
        PruneExpiredThirdPartyReactions();

        var cfg = ModEntry.Config;
        if (!Context.IsWorldReady || cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem)
            return;

        // Host queues any pending morning apology letters from partners who went to sleep pouting (Host + Farmhands)
        if (Context.IsMainPlayer)
        {
            var mail = mailService ?? DynamicMailService.Instance;
            bool dirty = false;

            if (_saveData.Pairs.Count > 0)
            {
                foreach (var kvp in _saveData.Pairs.ToList())
                {
                    var rec = kvp.Value;
                    if (rec == null || !rec.PendingMorningApologyLetter)
                        continue;

                    rec.PendingMorningApologyLetter = false;
                    string otherNpc = rec.PendingLetterOtherNpc;
                    rec.PendingLetterOtherNpc = string.Empty;
                    dirty = true;

                    if (mail == null)
                        continue;

                    if (!TryParsePairKey(kvp.Key, out long farmerId, out string partnerName))
                        continue;

                    Farmer? targetFarmer = Game1.GetPlayer(farmerId, onlyOnline: false);
                    if (targetFarmer != null)
                        QueueMorningReconciliationLetter(mail, targetFarmer, partnerName, otherNpc, syncService);
                }
            }

            if (dirty)
                SaveHistory();

            // Also process pending reconciliation letters written into Farmhand farmer.modData before sleep
            if (mail != null)
            {
                foreach (Farmer onlineFarmer in Game1.getOnlineFarmers())
                {
                    if (onlineFarmer == null || onlineFarmer.modData == null)
                        continue;

                    List<string>? pendingKeys = null;
                    foreach (var kvp in onlineFarmer.modData.Pairs)
                    {
                        if (!string.IsNullOrEmpty(kvp.Key) && kvp.Key.StartsWith(ModDataPendingLetterPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            pendingKeys ??= new List<string>();
                            pendingKeys.Add(kvp.Key);
                        }
                    }

                    if (pendingKeys == null)
                        continue;

                    foreach (string fullKey in pendingKeys)
                    {
                        string otherNpc = onlineFarmer.modData.TryGetValue(fullKey, out string? storedOther) ? (storedOther ?? string.Empty) : string.Empty;
                        onlineFarmer.modData.Remove(fullKey);
                        string partnerName = fullKey[ModDataPendingLetterPrefix.Length..];
                        if (!string.IsNullOrWhiteSpace(partnerName))
                        {
                            QueueMorningReconciliationLetter(mail, onlineFarmer, partnerName, otherNpc, syncService);
                        }
                    }
                }
            }
        }
    }

    private void QueueMorningReconciliationLetter(
        DynamicMailService mail,
        Farmer targetFarmer,
        string partnerName,
        string otherNpc,
        MultiplayerSyncService? syncService)
    {
        NPC? partner = Game1.getCharacterFromName(partnerName);
        if (partner == null)
            return;

        bool isRoommate = IsRoommate(targetFarmer, partner);
        string playerName = targetFarmer.displayName ?? targetFarmer.Name ?? "Farmer";
        string partnerDisplay = partner.displayName ?? partner.Name;
        string otherDisplay = ResolveNpcDisplayName(otherNpc);

        string titleKey = isRoommate ? "jealousy.letter.title.roommate" : "jealousy.letter.title";
        string bodyKey = isRoommate ? "jealousy.letter.body.roommate" : "jealousy.letter.body";
        string title = I18n.Get(titleKey, new { npcName = partnerDisplay, playerName });
        string body = I18n.Get(bodyKey, new { playerName, npcName = partnerDisplay, otherNpc = otherDisplay });
        string giftId = Game1.random.NextDouble() < 0.5 ? "(O)395" : "(O)223"; // Coffee or Cookie

        mail.QueueLetter(partner.Name, title, body, giftId, targetFarmer.UniqueMultiplayerID, syncService);
        _monitor?.Log($"[SpouseJealousy] Queued morning reconciliation letter from {partner.Name} to {playerName}.", LogLevel.Debug);
    }

    public void OnDayEnding()
    {
        if (Context.IsMainPlayer && _dailyByPair.Count > 0)
        {
            bool dirty = false;
            foreach (var kvp in _dailyByPair)
            {
                if (kvp.Value.IsPoutingToday)
                {
                    var rec = GetOrCreateRecord(kvp.Key);
                    rec.PendingMorningApologyLetter = true;
                    rec.PendingLetterOtherNpc = kvp.Value.PoutOtherNpcName ?? string.Empty;
                    dirty = true;
                }
            }
            if (dirty)
                SaveHistory();
        }
        else if (!Context.IsMainPlayer && Game1.player != null && _dailyByPair.Count > 0)
        {
            try
            {
                string farmerPrefix = $"{Game1.player.UniqueMultiplayerID}|";
                foreach (var kvp in _dailyByPair)
                {
                    if (!kvp.Value.IsPoutingToday)
                        continue;
                    if (!kvp.Key.StartsWith(farmerPrefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string partnerName = kvp.Key[farmerPrefix.Length..];
                    if (string.IsNullOrWhiteSpace(partnerName))
                        continue;
                    Game1.player.modData[$"{ModDataPendingLetterPrefix}{partnerName}"] = kvp.Value.PoutOtherNpcName ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SpouseJealousy] Failed saving farmhand pending letter modData: {ex.Message}", LogLevel.Trace);
            }
        }

        ResetDailyState();
    }

    public void ResetAll()
    {
        ResetDailyState();
        _pendingThirdPartyReactions.Clear();
        _saveData = new JealousySaveData();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem)
        {
            _dailyByPair.Clear();
            _companionOutingStartMinutes.Clear();
            _outingReportedToday.Clear();
            _pendingThirdPartyReactions.Clear();
            _pendingHomeEvalTick = 0UL;
            _pendingHomeLocationName = null;
        }
        else if (!cfg.EnableJealousyThirdPartyReactions)
        {
            _pendingThirdPartyReactions.Clear();
        }
    }

    private void ResetDailyState()
    {
        _dailyByPair.Clear();
        _companionOutingStartMinutes.Clear();
        _outingReportedToday.Clear();
        _triggeredEpisodeFarmWideToday = false;
        _isStartingFade = false;
        _pendingHomeEvalTick = 0UL;
        _pendingHomeLocationName = null;
        _lastPeriodicCheckTick = 0UL;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // TRIGGER A — GIFT GIVEN TO ANOTHER VILLAGER (OR POUT RECONCILIATION GIFT)
    // ═══════════════════════════════════════════════════════════════════════

    public void NotifyGiftGivenToVillager(Farmer? giver, NPC? recipient, StardewValley.Object? giftedItem, string? itemDisplayName = null)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem)
            return;
        if (!Context.IsWorldReady || giver == null || recipient == null || !giver.IsLocalPlayer)
            return;
        if (Game1.eventUp || Game1.isFestival())
            return;

        // Reconciliation Method #1: Gifting a liked, loved, or flower item to a currently pouting partner
        string recipientPairKey = MakePairKey(giver, recipient);
        if (_dailyByPair.TryGetValue(recipientPairKey, out var poutState) && poutState.IsPoutingToday)
        {
            if (IsReconciliationGift(recipient, giftedItem))
            {
                TryReconcileInternal(giver, recipient, "gift");
            }
            return;
        }

        // Otherwise check if recipient is an eligible romancable third party
        if (giftedItem == null)
            return;
        if (!IsEligibleThirdParty(giver, null, recipient))
            return;

        string? reason = ClassifyGiftReason(recipient, giftedItem);
        if (reason == null)
            return;

        // v7.0.0 Valley Gossip: record public gift rumor if given outside home with at least one other adult villager on the map
        if (recipient.currentLocation != null
            && recipient.currentLocation is not FarmHouse
            && recipient.currentLocation is not Cabin
            && HasAdultWitnessOnMap(recipient.currentLocation, recipient.Name))
        {
            ValleyGossipService.Instance.RecordRumor(giver, "public_gift", recipient.Name, "");
        }

        string resolvedItemName = !string.IsNullOrWhiteSpace(itemDisplayName)
            ? itemDisplayName!
            : (giftedItem.DisplayName ?? string.Empty);

        var partners = EnumeratePlayerPartners(giver);
        if (partners.Count == 0)
            return;

        int cooldownDays = GetCooldownDays(cfg);
        int totalDays = Game1.Date.TotalDays;
        string intensity = NormalizeIntensity(cfg.JealousyIntensity);

        foreach (NPC partner in partners)
        {
            if (!IsEligibleThirdParty(giver, partner, recipient))
                continue;

            string pairKey = MakePairKey(giver, partner);
            var daily = GetOrCreateDailyState(pairKey);
            if (daily.IsPoutingToday || daily.EpisodeConsumedToday)
                continue;
            if (!IsWeeklyCooldownReady(pairKey, totalDays, cooldownDays))
                continue;

            bool sameMap = partner.currentLocation != null
                && recipient.currentLocation != null
                && string.Equals(partner.currentLocation.NameOrUniqueName, recipient.currentLocation.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);

            float dist = sameMap ? Vector2.Distance(partner.Tile, giver.Tile) : float.MaxValue;
            if (sameMap && dist <= LiveGiftWitnessRangeTiles && !partner.IsInvisible && !partner.isSleeping.Value)
            {
                if (_triggeredEpisodeFarmWideToday)
                    continue;

                DispatchLiveGiftWitnessReaction(giver, partner, recipient, reason, resolvedItemName, intensity, pairKey, daily);
                return;
            }
            else if (daily.PendingTrigger == null)
            {
                // Town gossip chance when partner is on another map
                double gossipChance = (reason == "bouquet" || reason == "flower") ? 0.75 : 0.45;
                if (Game1.random.NextDouble() <= gossipChance)
                {
                    daily.PendingTrigger = new PendingJealousyTrigger
                    {
                        Reason = reason,
                        OtherNpcName = recipient.Name,
                        ItemName = resolvedItemName,
                        WitnessedInPerson = false,
                        RecordedTime = Game1.timeOfDay
                    };
                    _monitor?.Log($"[SpouseJealousy] Armed home trigger ({reason}) for {partner.Name} about {recipient.Name}.", LogLevel.Trace);
                }
            }
        }
    }

    private void DispatchLiveGiftWitnessReaction(
        Farmer giver,
        NPC partner,
        NPC otherNpc,
        string reason,
        string itemName,
        string intensity,
        string pairKey,
        DailyPairJealousyState daily)
    {
        bool isRoommate = IsRoommate(giver, partner);
        partner.faceGeneralDirection(giver.Position);
        partner.doEmote(isRoommate ? 28 : 12);

        string key = isRoommate
            ? "jealousy.live_gift.roommate"
            : $"jealousy.live_gift.{reason}";

        string line = I18n.Get(key, new
        {
            playerName = giver.displayName ?? giver.Name,
            npcName = partner.displayName ?? partner.Name,
            otherNpc = otherNpc.displayName ?? otherNpc.Name,
            itemName
        });

        SpeakPartnerBubble(partner, line, 4400);

        MarkEpisodeConsumed(pairKey, daily);
        ArmThirdPartyReaction(giver, partner, otherNpc.Name, reason);
        ValleyGossipService.Instance.RecordRumor(giver, "jealousy", partner.Name, otherNpc.Name);

        if (intensity == "Balanced" || intensity == "Dramatic")
        {
            if (IsLivingWithFarmer(giver, partner))
            {
                // Arm follow-up home confrontation as part of this same weekly episode
                daily.PendingTrigger = new PendingJealousyTrigger
                {
                    Reason = reason,
                    OtherNpcName = otherNpc.Name,
                    ItemName = itemName,
                    WitnessedInPerson = true,
                    RecordedTime = Game1.timeOfDay
                };
            }
            else if (intensity == "Dramatic")
            {
                ActivatePout(pairKey, daily, otherNpc.Name);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // TRIGGER B — OUTING / PLAYER-INITIATED DATE WITH ANOTHER ROMANCABLE
    // ═══════════════════════════════════════════════════════════════════════

    public void NotifyOutingOrDateWithVillager(Farmer? farmer, NPC? otherNpc, bool isDate)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem)
            return;
        if (!Context.IsWorldReady || farmer == null || otherNpc == null || !farmer.IsLocalPlayer)
            return;

        // Reconciliation Method #3: Taking a pouting partner on a date immediately reconciles!
        if (isDate && TryReconcileByDate(farmer, otherNpc))
            return;

        if (!IsEligibleThirdParty(farmer, null, otherNpc))
            return;

        if (isDate)
            ValleyGossipService.Instance.RecordRumor(farmer, "date", otherNpc.Name, "");

        string reason = isDate ? "date" : "outing";
        ArmPendingTriggerForPartners(farmer, otherNpc, reason, priorityOverwrite: isDate);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // TRIGGER D — SLEEPOVER / CAMPOUT WITH ANOTHER ROMANCABLE
    // ═══════════════════════════════════════════════════════════════════════

    public void NotifySleepoverOrCampWithVillager(Farmer? farmer, NPC? otherNpc)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem)
            return;
        if (!Context.IsWorldReady || farmer == null || otherNpc == null || !farmer.IsLocalPlayer)
            return;
        if (!IsEligibleThirdParty(farmer, null, otherNpc))
            return;

        ValleyGossipService.Instance.RecordRumor(farmer, "sleepover", otherNpc.Name, "");
        ArmPendingTriggerForPartners(farmer, otherNpc, "sleepover", priorityOverwrite: true);
    }

    private void ArmPendingTriggerForPartners(Farmer farmer, NPC otherNpc, string reason, bool priorityOverwrite)
    {
        var cfg = ModEntry.Config;
        int cooldownDays = GetCooldownDays(cfg);
        int totalDays = Game1.Date.TotalDays;

        foreach (NPC partner in EnumeratePlayerPartners(farmer))
        {
            if (!IsEligibleThirdParty(farmer, partner, otherNpc))
                continue;

            string pairKey = MakePairKey(farmer, partner);
            var daily = GetOrCreateDailyState(pairKey);
            if (daily.IsPoutingToday || daily.EpisodeConsumedToday)
                continue;
            if (!IsWeeklyCooldownReady(pairKey, totalDays, cooldownDays))
                continue;

            if (daily.PendingTrigger == null || priorityOverwrite)
            {
                daily.PendingTrigger = new PendingJealousyTrigger
                {
                    Reason = reason,
                    OtherNpcName = otherNpc.Name,
                    ItemName = string.Empty,
                    WitnessedInPerson = false,
                    RecordedTime = Game1.timeOfDay
                };
                _monitor?.Log($"[SpouseJealousy] Armed home trigger ({reason}) for {partner.Name} about {otherNpc.Name}.", LogLevel.Trace);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // TRIGGER E — HOME REACTION ON WARP TO FARMHOUSE / CABIN
    // ═══════════════════════════════════════════════════════════════════════

    public void OnPlayerWarped(WarpedEventArgs e)
    {
        if (e == null || !e.IsLocalPlayer || e.NewLocation == null)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem || cfg.QuietPhotoMode)
            return;

        if (e.NewLocation is FarmHouse or Cabin && IsOwnerHouseLocation(e.NewLocation, Game1.player))
        {
            if (HasAnyPendingTriggerForHome(Game1.player, e.NewLocation))
            {
                _pendingHomeEvalTick = ModEntry.CurrentTick + WarpBreathDelayTicks;
                _pendingHomeLocationName = e.NewLocation.NameOrUniqueName;
            }
        }
        else
        {
            _pendingHomeEvalTick = 0UL;
            _pendingHomeLocationName = null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // UPDATE TICK — TRIGGER C (CAUGHT IN PUBLIC), OUTING DURATION, HOME EVAL, POUTING
    // ═══════════════════════════════════════════════════════════════════════

    public void Update(ulong gameTick)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem || !Context.IsWorldReady)
            return;

        Farmer? farmer = Game1.player;
        GameLocation? loc = farmer?.currentLocation;
        if (farmer == null || loc == null)
            return;

        // 1. Evaluate armed home confrontation / dialogue
        if (_pendingHomeEvalTick != 0UL && gameTick >= _pendingHomeEvalTick)
        {
            string? expectedLoc = _pendingHomeLocationName;
            _pendingHomeEvalTick = 0UL;
            _pendingHomeLocationName = null;

            if (string.IsNullOrEmpty(expectedLoc)
                || string.Equals(loc.NameOrUniqueName, expectedLoc, StringComparison.OrdinalIgnoreCase))
            {
                TryTriggerHomeReaction(farmer, loc, cfg);
            }
        }

        // 2. Periodic checks every 60 ticks (~1s)
        if (gameTick < _lastPeriodicCheckTick + 60UL)
            return;
        _lastPeriodicCheckTick = gameTick;

        if (cfg.QuietPhotoMode || Game1.eventUp || Game1.CurrentEvent != null || Game1.dialogueUp || Game1.activeClickableMenu != null || Game1.isFestival())
            return;

        CheckCompanionOutingDuration(farmer);
        CheckCaughtInPublic(farmer, loc, cfg);
        CheckPoutingPartnerApproach(farmer, loc, gameTick);
        CheckThirdPartyReactions(farmer, loc, cfg, gameTick);
    }

    private void CheckCompanionOutingDuration(Farmer farmer)
    {
        NPC? follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID);
        if (follower == null || !IsEligibleThirdParty(farmer, null, follower))
            return;

        string key = $"{farmer.UniqueMultiplayerID}|{follower.Name}";
        if (_outingReportedToday.Contains(key))
            return;

        int nowMins = ToInGameMinutes(Game1.timeOfDay);
        if (!_companionOutingStartMinutes.TryGetValue(key, out int startMins))
        {
            _companionOutingStartMinutes[key] = nowMins;
            return;
        }

        if (nowMins - startMins >= OutingJealousyThresholdMinutes)
        {
            _outingReportedToday.Add(key);
            NotifyOutingOrDateWithVillager(farmer, follower, isDate: false);
        }
    }

    private void CheckCaughtInPublic(Farmer farmer, GameLocation loc, ActionsConfig cfg)
    {
        if (_triggeredEpisodeFarmWideToday)
            return;
        // Public maps only (not own house/cabin/farm)
        if (loc is FarmHouse or Cabin or Farm)
            return;

        NPC? follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID);
        if (follower == null || follower.currentLocation != loc || follower.IsInvisible)
            return;
        if (!IsEligibleThirdParty(farmer, null, follower))
            return;

        int cooldownDays = GetCooldownDays(cfg);
        int totalDays = Game1.Date.TotalDays;
        string intensity = NormalizeIntensity(cfg.JealousyIntensity);

        foreach (NPC partner in EnumeratePlayerPartners(farmer))
        {
            if (partner.currentLocation != loc || partner.IsInvisible || partner.isSleeping.Value)
                continue;
            if (!IsEligibleThirdParty(farmer, partner, follower))
                continue;

            float dist = Vector2.Distance(partner.Tile, farmer.Tile);
            if (dist > PublicCaughtRangeTiles)
                continue;

            string pairKey = MakePairKey(farmer, partner);
            var daily = GetOrCreateDailyState(pairKey);
            if (daily.IsPoutingToday || daily.EpisodeConsumedToday)
                continue;
            if (!IsWeeklyCooldownReady(pairKey, totalDays, cooldownDays))
                continue;

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, partner, ModEntry.CurrentTick, isTestOverride: false))
                continue;

            ExecuteCaughtInPublicMoment(farmer, partner, follower, intensity, pairKey, daily, isTestTrigger: false);
            return;
        }
    }

    private void ExecuteCaughtInPublicMoment(
        Farmer farmer,
        NPC partner,
        NPC follower,
        string intensity,
        string pairKey,
        DailyPairJealousyState daily,
        bool isTestTrigger)
    {
        bool isRoommate = IsRoommate(farmer, partner);
        partner.faceGeneralDirection(farmer.Position);
        partner.doEmote(16); // Exclamation "!"

        DelayedAction.functionAfterDelay(() =>
        {
            try
            {
                if (!Context.IsWorldReady || partner.currentLocation == null) return;
                partner.doEmote(isRoommate ? 28 : 12);
                int pv = isRoommate ? Game1.random.Next(1, 3) : Game1.random.Next(1, 5);
                string pKey = isRoommate
                    ? $"jealousy.caught.partner.roommate.v{pv}"
                    : $"jealousy.caught.partner.v{pv}";
                string pLine = I18n.Get(pKey, new
                {
                    playerName = farmer.displayName ?? farmer.Name,
                    npcName = partner.displayName ?? partner.Name,
                    otherNpc = follower.displayName ?? follower.Name
                });
                SpeakPartnerBubble(partner, pLine, 4400);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }, 650);

        DelayedAction.functionAfterDelay(() =>
        {
            try
            {
                if (!Context.IsWorldReady || follower.currentLocation == null) return;
                follower.faceGeneralDirection(partner.Position);
                follower.doEmote(28); // Nervous sweat
                int cv = Game1.random.Next(1, 4);
                string cLine = I18n.Get($"jealousy.caught.companion.v{cv}", new
                {
                    playerName = farmer.displayName ?? farmer.Name,
                    partnerName = partner.displayName ?? partner.Name,
                    npcName = follower.displayName ?? follower.Name
                });
                SpeakPartnerBubble(follower, cLine, 3800);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }, 1600);

        if (!isTestTrigger)
        {
            MarkEpisodeConsumed(pairKey, daily);
            ArmThirdPartyReaction(farmer, partner, follower.Name, "caught");
            ValleyGossipService.Instance.RecordRumor(farmer, "jealousy", partner.Name, follower.Name);

            if (intensity == "Balanced" || intensity == "Dramatic")
            {
                if (IsLivingWithFarmer(farmer, partner))
                {
                    daily.PendingTrigger = new PendingJealousyTrigger
                    {
                        Reason = "caught",
                        OtherNpcName = follower.Name,
                        ItemName = string.Empty,
                        WitnessedInPerson = true,
                        RecordedTime = Game1.timeOfDay
                    };
                }
                else
                {
                    ActivatePout(pairKey, daily, follower.Name);
                }
            }
        }
    }

    private void CheckPoutingPartnerApproach(Farmer farmer, GameLocation loc, ulong gameTick)
    {
        foreach (NPC partner in EnumeratePlayerPartners(farmer))
        {
            if (partner.currentLocation != loc || partner.IsInvisible || partner.isSleeping.Value)
                continue;

            string pairKey = MakePairKey(farmer, partner);
            if (!_dailyByPair.TryGetValue(pairKey, out var daily) || !daily.IsPoutingToday)
                continue;

            if (daily.LastPoutTick != 0UL && gameTick < daily.LastPoutTick + PoutBubbleMinGapTicks)
                continue;

            float dist = Vector2.Distance(partner.Tile, farmer.Tile);
            if (dist > PoutApproachRangeTiles)
                continue;

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, partner, gameTick, isTestOverride: false))
                continue;

            daily.LastPoutTick = gameTick;
            daily.PoutBubblesSpoken++;

            bool isRoommate = IsRoommate(farmer, partner);
            // Turn away slightly or frown playfully
            int awayDir = GetFacingAwayFrom(partner.TilePoint, farmer.TilePoint);
            partner.faceDirection(awayDir);
            partner.doEmote(isRoommate ? 28 : 12);

            int variant = ((daily.PoutBubblesSpoken - 1) % (isRoommate ? 3 : 5)) + 1;
            string key = isRoommate
                ? $"jealousy.pout.roommate.v{variant}"
                : $"jealousy.pout.v{variant}";
            string line = I18n.Get(key, new
            {
                playerName = farmer.displayName ?? farmer.Name,
                npcName = partner.displayName ?? partner.Name,
                otherNpc = ResolveNpcDisplayName(daily.PoutOtherNpcName)
            });

            SpeakPartnerBubble(partner, line, 4200);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, partner, gameTick, 4200);
            return;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // HOME REACTION: PLAYFUL DIALOGUE OR NATIVE CONFRONTATION CUTSCENE
    // ═══════════════════════════════════════════════════════════════════════

    private void TryTriggerHomeReaction(Farmer farmer, GameLocation loc, ActionsConfig cfg)
    {
        if (_isStartingFade || Game1.globalFade || Game1.fadeToBlack || Game1.isWarping || Game1.eventUp || Game1.CurrentEvent != null || Game1.dialogueUp || Game1.activeClickableMenu != null || Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday)
            return;

        int cooldownDays = GetCooldownDays(cfg);
        int totalDays = Game1.Date.TotalDays;
        string intensity = NormalizeIntensity(cfg.JealousyIntensity);

        foreach (NPC partner in EnumeratePlayerPartners(farmer))
        {
            if (partner.currentLocation != loc || partner.IsInvisible || partner.isSleeping.Value)
                continue;

            string pairKey = MakePairKey(farmer, partner);
            if (!_dailyByPair.TryGetValue(pairKey, out var daily) || daily.PendingTrigger == null)
                continue;

            PendingJealousyTrigger trigger = daily.PendingTrigger;

            // If this wasn't already part of a witnessed episode today, enforce weekly & daily farm-wide cap
            if (!trigger.WitnessedInPerson)
            {
                if (_triggeredEpisodeFarmWideToday || !IsWeeklyCooldownReady(pairKey, totalDays, cooldownDays))
                {
                    daily.PendingTrigger = null;
                    continue;
                }
            }

            daily.PendingTrigger = null;
            bool isRoommate = IsRoommate(farmer, partner);

            if (!trigger.WitnessedInPerson)
                MarkEpisodeConsumed(pairKey, daily);

            if (intensity == "Playful")
            {
                ShowPlayfulJealousyDialogue(farmer, partner, trigger, isRoommate);
            }
            else
            {
                LaunchJealousyCutscene(loc, partner, farmer, trigger, isRoommate, intensity, isTestTrigger: false);
            }
            return;
        }
    }

    private void ShowPlayfulJealousyDialogue(Farmer farmer, NPC partner, PendingJealousyTrigger trigger, bool isRoommate)
    {
        ArmThirdPartyReaction(farmer, partner, trigger.OtherNpcName, trigger.Reason);
        ValleyGossipService.Instance.RecordRumor(farmer, "jealousy", partner.Name, trigger.OtherNpcName);
        partner.faceGeneralDirection(farmer.Position);
        partner.doEmote(isRoommate ? 28 : 12);

        string playerName = farmer.displayName ?? farmer.Name;
        string otherDisplay = ResolveNpcDisplayName(trigger.OtherNpcName);
        string openText = GetOpeningContextLine(trigger.Reason, isRoommate, playerName, otherDisplay, trigger.ItemName);
        string voiceText = GetPersonalCharacterVoiceLine(partner, isRoommate, playerName, otherDisplay);
        string prompt = $"{openText} {voiceText}";

        string opt1 = I18n.Get(isRoommate ? "jealousy.scene.opt1.roommate" : "jealousy.scene.opt1");
        string opt2 = I18n.Get(isRoommate ? "jealousy.scene.opt2.roommate" : "jealousy.scene.opt2");
        string opt3 = I18n.Get(isRoommate ? "jealousy.scene.opt3.roommate" : "jealousy.scene.opt3");

        var responses = new[]
        {
            new Response("reassure", opt1),
            new Response("tease", opt2),
            new Response("excuse", opt3)
        };

        try
        {
            Game1.currentLocation?.createQuestionDialogue(prompt, responses, (who, key) =>
            {
                Farmer active = who ?? farmer;
                if (key == "reassure")
                {
                    partner.doEmote(20);
                    active.changeFriendship(25, partner);
                    string r1 = I18n.Get(isRoommate ? "jealousy.scene.reply1.roommate" : "jealousy.scene.reply1", new { playerName, otherNpc = otherDisplay });
                    SpeakPartnerBubble(partner, r1, 4400);
                    RecordReconciledMemory(partner, otherDisplay, fromScene: true);
                }
                else if (key == "tease")
                {
                    partner.doEmote(32);
                    active.changeFriendship(15, partner);
                    string r2 = I18n.Get(isRoommate ? "jealousy.scene.reply2.roommate" : "jealousy.scene.reply2", new { playerName, otherNpc = otherDisplay });
                    SpeakPartnerBubble(partner, r2, 4400);
                }
                else
                {
                    partner.doEmote(32);
                    string r3 = I18n.Get(isRoommate ? "jealousy.scene.reply3.playful.roommate" : "jealousy.scene.reply3.playful", new { playerName, otherNpc = otherDisplay });
                    SpeakPartnerBubble(partner, r3, 4400);
                }
            }, partner);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseJealousy] Playful dialogue failed: {ex.Message}", LogLevel.Trace);
        }
    }

    private bool LaunchJealousyCutscene(
        GameLocation loc,
        NPC partner,
        Farmer owner,
        PendingJealousyTrigger trigger,
        bool isRoommate,
        string intensity,
        bool isTestTrigger)
    {
        if (_isStartingFade || Game1.globalFade || Game1.fadeToBlack || Game1.isWarping || loc == null || partner == null || owner == null)
            return false;

        if (string.IsNullOrWhiteSpace(partner.Name)
            || partner.Name.Contains(' ')
            || partner.Name.Contains('/')
            || partner.Name.Contains('"')
            || partner.Sprite?.Texture == null)
        {
            ShowPlayfulJealousyDialogue(owner, partner, trigger, isRoommate);
            return true;
        }

        if (!TryFindSafeStagingPair(loc, owner.TilePoint, out Point farmerTile, out Point partnerTile, out int farmerFace, out int partnerFace))
        {
            // Fallback gracefully to portrait dialogue if room is extremely cramped
            ShowPlayfulJealousyDialogue(owner, partner, trigger, isRoommate);
            return true;
        }

        Point savedOwnerTile = owner.TilePoint;
        int savedOwnerFacing = owner.FacingDirection;
        Point savedPartnerTile = partner.TilePoint;
        int savedPartnerFacing = partner.FacingDirection;
        bool partnerWasOnSameMap = partner.currentLocation == loc;

        string playerName = SanitizeEventText(owner.displayName ?? owner.Name ?? "Farmer");
        string otherDisplay = SanitizeEventText(ResolveNpcDisplayName(trigger.OtherNpcName));
        string itemDisplay = SanitizeEventText(trigger.ItemName);

        string openLine = SanitizeEventText(GetOpeningContextLine(trigger.Reason, isRoommate, playerName, otherDisplay, itemDisplay));
        string voiceLine = SanitizeEventText(GetPersonalCharacterVoiceLine(partner, isRoommate, playerName, otherDisplay));

        string question = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.question.roommate" : "jealousy.scene.question", new { playerName, otherNpc = otherDisplay }));
        string opt1 = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.opt1.roommate" : "jealousy.scene.opt1"));
        string opt2 = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.opt2.roommate" : "jealousy.scene.opt2"));
        string opt3 = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.opt3.roommate" : "jealousy.scene.opt3"));

        string reply1 = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.reply1.roommate" : "jealousy.scene.reply1", new { playerName, otherNpc = otherDisplay }));
        string reply2 = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.reply2.roommate" : "jealousy.scene.reply2", new { playerName, otherNpc = otherDisplay }));
        string reply3 = SanitizeEventText(I18n.Get(isRoommate ? "jealousy.scene.reply3.roommate" : "jealousy.scene.reply3", new { playerName, otherNpc = otherDisplay }));

        int awayDir = (partnerFace + 2) % 4;
        string music = (intensity == "Dramatic" || trigger.Reason == "sleepover") ? "sadpiano" : "distantBanjo";
        int initialEmote = isRoommate ? 28 : 12;
        string pNameRaw = partner.Name;

        int vpX = (farmerTile.X + partnerTile.X) / 2;
        int vpY = (farmerTile.Y + partnerTile.Y) / 2;

        // Build clean native Stardew 1.6 Event script (3 choices via quickQuestion + top-level friendship commands)
        var cmds = new List<string>
        {
            music,
            $"{vpX} {vpY}",
            $"farmer {farmerTile.X} {farmerTile.Y} {farmerFace} {pNameRaw} {partnerTile.X} {partnerTile.Y} {awayDir}",
            "ignoreEventTileOffset",
            "skippable",
            "globalFadeToClear 0.02",
            "pause 500",
            $"emote {pNameRaw} {initialEmote}",
            "pause 650",
            $"faceDirection {pNameRaw} {partnerFace}",
            "pause 350",
            $"speak {pNameRaw} \"{openLine}\"",
            "pause 250",
            $"speak {pNameRaw} \"{voiceLine}\"",
            "pause 250",
            $"quickQuestion {question}#{opt1}#{opt2}#{opt3}" +
                $"(break)emote {pNameRaw} 20\\speak {pNameRaw} \"{reply1}\"\\friendship {pNameRaw} 25" +
                $"(break)emote {pNameRaw} 32\\speak {pNameRaw} \"{reply2}\"\\friendship {pNameRaw} 15" +
                $"(break)emote {pNameRaw} 12\\speak {pNameRaw} \"{reply3}\"\\friendship {pNameRaw} -15",
            "pause 450",
            "globalFade 0.02",
            "viewport -1000 -1000",
            "end"
        };

        string script = string.Join("/", cmds);
        _isStartingFade = true;

        ValleyBuddies.Utilities.SceneFadeHelper.FadeOutThen(() =>
        {
            _isStartingFade = false;
            try
            {
                bool stillSafe = Context.IsWorldReady
                    && Game1.currentLocation == loc
                    && !Game1.isWarping
                    && !Game1.eventUp
                    && Game1.CurrentEvent == null
                    && loc.currentEvent == null
                    && Game1.activeClickableMenu == null
                    && !Game1.dialogueUp
                    && (!Utility.isFestivalDay() || isTestTrigger);

                if (!stillSafe)
                {
                    ValleyBuddies.Utilities.SceneFadeHelper.RestoreScreen();
                    return;
                }

                // Zero save pollution: transient event ID "-1" and markEventSeen = false
                var evt = new Event(script, null, "-1", owner)
                {
                    markEventSeen = false,
                    ignoreTileOffsets = true
                };
                evt.onEventFinished = () =>
                {
                    OnJealousyCutsceneFinished(
                        evt, loc, partner, owner, trigger, isRoommate, intensity, isTestTrigger,
                        savedOwnerTile, savedOwnerFacing, savedPartnerTile, savedPartnerFacing, partnerWasOnSameMap);
                };

                loc.startEvent(evt);
                _monitor?.Log($"[SpouseJealousy] Launched confrontation cutscene with {partner.Name} (reason={trigger.Reason}, other={trigger.OtherNpcName}, test={isTestTrigger}).", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SpouseJealousy] Failed launching confrontation cutscene: {ex.Message}", LogLevel.Warn);
                ValleyBuddies.Utilities.SceneFadeHelper.RestoreScreen();
            }
        });

        return true;
    }

    private void OnJealousyCutsceneFinished(
        Event evt,
        GameLocation loc,
        NPC partner,
        Farmer owner,
        PendingJealousyTrigger trigger,
        bool isRoommate,
        string intensity,
        bool isTestTrigger,
        Point savedOwnerTile,
        int savedOwnerFacing,
        Point savedPartnerTile,
        int savedPartnerFacing,
        bool partnerWasOnSameMap)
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

        // Restore clean tile positioning and facing
        try
        {
            if (owner.currentLocation == loc)
            {
                owner.Position = new Vector2(savedOwnerTile.X * 64f, savedOwnerTile.Y * 64f);
                owner.faceDirection(savedOwnerFacing);
            }
            if (partnerWasOnSameMap && partner.currentLocation == loc)
            {
                partner.controller = null;
                partner.Halt();
                partner.Position = new Vector2(savedPartnerTile.X * 64f, savedPartnerTile.Y * 64f);
                partner.faceDirection(savedPartnerFacing);
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        // Detect chosen branch cleanly from spliced top-level friendship command (immune to 14-heart caps!)
        int chosenBranch = DetectChosenBranch(evt);
        string pairKey = MakePairKey(owner, partner);
        var daily = GetOrCreateDailyState(pairKey);
        string otherDisplay = ResolveNpcDisplayName(trigger.OtherNpcName);

        if (chosenBranch == 3)
        {
            // Clumsy excuse -> activate temporary pout state for rest of day
            ActivatePout(pairKey, daily, trigger.OtherNpcName);
        }
        else if (chosenBranch == 2)
        {
            if (intensity == "Dramatic")
                ActivatePout(pairKey, daily, trigger.OtherNpcName);
            else
                RecordReconciledMemory(partner, otherDisplay, fromScene: true);
        }
        else
        {
            // Branch 1 (Reassured warmly) or skipped gracefully
            daily.IsPoutingToday = false;
            RecordReconciledMemory(partner, otherDisplay, fromScene: true);
        }

        if (!isTestTrigger)
        {
            ArmThirdPartyReaction(owner, partner, trigger.OtherNpcName, trigger.Reason);
            ValleyGossipService.Instance.RecordRumor(owner, "jealousy", partner.Name, trigger.OtherNpcName);
            if (!daily.EpisodeConsumedToday)
            {
                MarkEpisodeConsumed(pairKey, daily);
            }
        }
    }

    private static int DetectChosenBranch(Event evt)
    {
        if (evt?.eventCommands == null)
            return 1;

        for (int i = 0; i < evt.eventCommands.Length; i++)
        {
            string? cmd = evt.eventCommands[i];
            if (string.IsNullOrWhiteSpace(cmd)) continue;
            if (!cmd.StartsWith("friendship ", StringComparison.OrdinalIgnoreCase)) continue;

            string trimmed = cmd.TrimEnd();
            if (trimmed.EndsWith("-15", StringComparison.Ordinal))
                return 3;
            if (trimmed.EndsWith(" 15", StringComparison.Ordinal))
                return 2;
            if (trimmed.EndsWith(" 25", StringComparison.Ordinal))
                return 1;
        }

        return 1;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 3 REAL RECONCILIATION METHODS (GIFT, AFFECTION, DATE)
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryReconcileByAffection(Farmer? farmer, NPC? partner)
    {
        if (farmer == null || partner == null || !Context.IsWorldReady)
            return false;
        return TryReconcileInternal(farmer, partner, "affection");
    }

    public bool TryReconcileByDate(Farmer? farmer, NPC? partner)
    {
        if (farmer == null || partner == null || !Context.IsWorldReady)
            return false;
        return TryReconcileInternal(farmer, partner, "date");
    }

    private bool TryReconcileInternal(Farmer farmer, NPC partner, string method)
    {
        string pairKey = MakePairKey(farmer, partner);
        if (!_dailyByPair.TryGetValue(pairKey, out var daily) || !daily.IsPoutingToday)
            return false;

        string otherDisplay = ResolveNpcDisplayName(daily.PoutOtherNpcName);
        daily.IsPoutingToday = false;
        daily.PoutOtherNpcName = string.Empty;
        daily.PoutBubblesSpoken = 0;

        bool isRoommate = IsRoommate(farmer, partner);
        partner.faceGeneralDirection(farmer.Position);
        partner.doEmote(20); // Heart
        try { partner.currentLocation?.playSound(method == "gift" ? "healSound" : "dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        farmer.changeFriendship(45, partner);

        string key = isRoommate
            ? $"jealousy.reconcile.{method}.roommate"
            : $"jealousy.reconcile.{method}";

        string line = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = partner.displayName ?? partner.Name,
            otherNpc = otherDisplay
        });

        SpeakPartnerBubble(partner, line, 4600);
        RecordReconciledMemory(partner, otherDisplay, fromScene: false);

        _monitor?.Log($"[SpouseJealousy] Reconciled pout with {partner.Name} via '{method}' (+45 friendship).", LogLevel.Debug);
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // QA CONSOLE COMMAND: vb_test_jealousy <gift|outing|caught|cutscene|pout|reconcile>
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryTriggerTestJealousy(string? modeArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null || Game1.currentLocation == null)
        {
            report = "Load a save first.";
            return false;
        }

        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;
        string mode = (modeArg ?? "cutscene").Trim().ToLowerInvariant();

        NPC? partner = EnumeratePlayerPartners(farmer).FirstOrDefault(p => p.currentLocation == loc)
            ?? EnumeratePlayerPartners(farmer).FirstOrDefault();
        if (partner == null)
        {
            report = "No spouse, dating partner, or roommate found for the local player.";
            return false;
        }

        NPC? otherNpc = FindSampleThirdParty(farmer, partner, loc);
        string otherName = otherNpc?.Name ?? "Haley";
        string otherDisplay = otherNpc?.displayName ?? otherName;

        string pairKey = MakePairKey(farmer, partner);
        var daily = GetOrCreateDailyState(pairKey);
        bool isRoommate = IsRoommate(farmer, partner);

        switch (mode)
        {
            case "gift":
            {
                partner.faceGeneralDirection(farmer.Position);
                partner.doEmote(isRoommate ? 28 : 12);
                string line = I18n.Get(isRoommate ? "jealousy.live_gift.roommate" : "jealousy.live_gift.flower", new
                {
                    playerName = farmer.displayName ?? farmer.Name,
                    npcName = partner.displayName ?? partner.Name,
                    otherNpc = otherDisplay,
                    itemName = "Tulip"
                });
                SpeakPartnerBubble(partner, line, 4400);
                report = $"Triggered live gift jealousy reaction for {partner.Name} about {otherDisplay} (cooldown NOT consumed).";
                return true;
            }

            case "outing":
            {
                daily.PendingTrigger = new PendingJealousyTrigger
                {
                    Reason = "date",
                    OtherNpcName = otherName,
                    ItemName = string.Empty,
                    WitnessedInPerson = false,
                    RecordedTime = Game1.timeOfDay
                };
                report = $"Armed home jealousy trigger (reason=date, other={otherDisplay}) for {partner.Name}. Walk into your FarmHouse/Cabin to see the confrontation.";
                return true;
            }

            case "caught":
            {
                NPC follower = otherNpc ?? partner;
                ExecuteCaughtInPublicMoment(farmer, partner, follower, "Balanced", pairKey, daily, isTestTrigger: true);
                report = $"Triggered Caught-in-Public reaction between {partner.Name} and {follower.displayName} (cooldown NOT consumed).";
                return true;
            }

            case "cutscene":
            {
                if (_isStartingFade || Game1.eventUp || Game1.CurrentEvent != null || Game1.dialogueUp || Game1.activeClickableMenu != null)
                {
                    report = "Cannot start cutscene while another event, dialogue, or menu is open.";
                    return false;
                }
                var trigger = new PendingJealousyTrigger
                {
                    Reason = "flower",
                    OtherNpcName = otherName,
                    ItemName = "Sunflower",
                    WitnessedInPerson = false,
                    RecordedTime = Game1.timeOfDay
                };
                string intensity = NormalizeIntensity(ModEntry.Config?.JealousyIntensity);
                bool started = LaunchJealousyCutscene(loc, partner, farmer, trigger, isRoommate, intensity, isTestTrigger: true);
                report = started
                    ? $"Started native jealousy confrontation cutscene with {partner.Name} (other={otherDisplay}, roommate={isRoommate}, cooldown NOT consumed)."
                    : "Failed to start confrontation cutscene.";
                return started;
            }

            case "pout":
            {
                ActivatePout(pairKey, daily, otherName);
                daily.LastPoutTick = 0UL;
                partner.faceDirection(GetFacingAwayFrom(partner.TilePoint, farmer.TilePoint));
                partner.doEmote(isRoommate ? 28 : 12);
                string line = I18n.Get(isRoommate ? "jealousy.pout.roommate.v1" : "jealousy.pout.v1", new
                {
                    playerName = farmer.displayName ?? farmer.Name,
                    npcName = partner.displayName ?? partner.Name,
                    otherNpc = otherDisplay
                });
                SpeakPartnerBubble(partner, line, 4400);
                report = $"Activated Pout state for {partner.Name} (other={otherDisplay}). Reconcile by gifting, quick affection, inviting on a date, or run 'vb_test_jealousy reconcile'.";
                return true;
            }

            case "reconcile":
            {
                if (!daily.IsPoutingToday)
                {
                    daily.IsPoutingToday = true;
                    daily.PoutOtherNpcName = otherName;
                }
                bool ok = TryReconcileInternal(farmer, partner, "affection");
                report = ok
                    ? $"Reconciled pout with {partner.Name} (+45 friendship, heart emote, journal memory recorded)."
                    : $"Could not reconcile with {partner.Name}.";
                return ok;
            }

            case "third_party":
            {
                NPC? speaker = FindNearestThirdPartyOnMap(farmer, partner, loc) ?? otherNpc;
                if (speaker == null)
                {
                    report = "No eligible third-party villager found to test triangular jealousy reaction.";
                    return false;
                }
                string spoken = DispatchThirdPartyReaction(farmer, loc, speaker, partner.Name, ModEntry.CurrentTick);
                report = $"Triggered third-party jealousy reaction from {speaker.displayName} about {partner.displayName}: \"{spoken}\" (cooldown NOT consumed).";
                return true;
            }

            default:
                report = "Unknown mode. Usage: vb_test_jealousy <gift|outing|caught|cutscene|pout|reconcile|third_party>";
                return false;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // TRIANGULAR JEALOUSY: THIRD-PARTY NPC FOLLOW-UP REACTIONS (v7.0.0)
    // ═══════════════════════════════════════════════════════════════════════

    private void LoadPendingThirdPartyFromModData()
    {
        _pendingThirdPartyReactions.Clear();
        Farmer? farmer = Game1.player;
        if (farmer?.modData == null)
            return;

        int today = Game1.Date?.TotalDays ?? 0;
        List<string>? expiredKeys = null;

        try
        {
            foreach (var kvp in farmer.modData.Pairs)
            {
                if (string.IsNullOrEmpty(kvp.Key) || !kvp.Key.StartsWith(ModDataThirdPartyPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                string otherNpcName = kvp.Key[ModDataThirdPartyPrefix.Length..];
                if (string.IsNullOrWhiteSpace(otherNpcName))
                {
                    expiredKeys ??= new List<string>();
                    expiredKeys.Add(kvp.Key);
                    continue;
                }

                string[] parts = (kvp.Value ?? string.Empty).Split('|');
                if (parts.Length < 3 || !int.TryParse(parts[2], out int expiresDay) || expiresDay < today)
                {
                    expiredKeys ??= new List<string>();
                    expiredKeys.Add(kvp.Key);
                    continue;
                }

                if (_pendingThirdPartyReactions.Count >= MaxPendingThirdPartyReactions)
                    continue;

                _pendingThirdPartyReactions.Add(new PendingThirdPartyReaction
                {
                    OtherNpcName = otherNpcName,
                    PartnerName = parts[0],
                    Reason = string.IsNullOrWhiteSpace(parts[1]) ? "outing" : parts[1],
                    ExpiresTotalDay = expiresDay,
                    EarliestTick = ModEntry.CurrentTick + 300UL
                });
            }

            if (expiredKeys != null)
            {
                foreach (string k in expiredKeys)
                    farmer.modData.Remove(k);
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseJealousy] Failed reading third-party modData: {ex.Message}", LogLevel.Trace);
        }
    }

    private void PruneExpiredThirdPartyReactions()
    {
        if (_pendingThirdPartyReactions.Count == 0)
            return;

        int today = Game1.Date?.TotalDays ?? 0;
        Farmer? farmer = Game1.player;
        for (int i = _pendingThirdPartyReactions.Count - 1; i >= 0; i--)
        {
            if (_pendingThirdPartyReactions[i].ExpiresTotalDay < today)
            {
                string npcName = _pendingThirdPartyReactions[i].OtherNpcName;
                _pendingThirdPartyReactions.RemoveAt(i);
                try { farmer?.modData?.Remove($"{ModDataThirdPartyPrefix}{npcName}"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            }
        }
    }

    private void ArmThirdPartyReaction(Farmer? farmer, NPC? partner, string? otherNpcName, string reason)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableJealousySystem || !cfg.EnableJealousyThirdPartyReactions)
            return;
        if (farmer == null || !farmer.IsLocalPlayer || partner == null || string.IsNullOrWhiteSpace(otherNpcName))
            return;
        if (string.Equals(partner.Name, otherNpcName, StringComparison.OrdinalIgnoreCase))
            return;
        if (IsCoSpouseOfSameFarmer(farmer, otherNpcName))
            return;

        NPC? otherNpc = Game1.getCharacterFromName(otherNpcName);
        if (otherNpc == null || !otherNpc.IsVillager || otherNpc.Age == 2)
            return;

        // Avoid duplicate pending reaction for the same third-party NPC
        if (_pendingThirdPartyReactions.Any(p => string.Equals(p.OtherNpcName, otherNpcName, StringComparison.OrdinalIgnoreCase)))
            return;

        // Cap at MaxPendingThirdPartyReactions (4) per local farmer
        while (_pendingThirdPartyReactions.Count >= MaxPendingThirdPartyReactions)
        {
            string oldest = _pendingThirdPartyReactions[0].OtherNpcName;
            _pendingThirdPartyReactions.RemoveAt(0);
            try { farmer.modData?.Remove($"{ModDataThirdPartyPrefix}{oldest}"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        int expiresDay = (Game1.Date?.TotalDays ?? 0) + 2;
        var entry = new PendingThirdPartyReaction
        {
            OtherNpcName = otherNpcName,
            PartnerName = partner.Name,
            Reason = string.IsNullOrWhiteSpace(reason) ? "outing" : reason,
            ExpiresTotalDay = expiresDay,
            EarliestTick = ModEntry.CurrentTick + 1800UL // >= ~30s breathing gap after the incident
        };

        _pendingThirdPartyReactions.Add(entry);
        try
        {
            if (farmer.modData != null)
                farmer.modData[$"{ModDataThirdPartyPrefix}{otherNpcName}"] = $"{entry.PartnerName}|{entry.Reason}|{entry.ExpiresTotalDay}";
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        _monitor?.Log($"[SpouseJealousy] Armed third-party reaction for {otherNpcName} about {partner.Name} (expires day {expiresDay}).", LogLevel.Trace);
    }

    private void CheckThirdPartyReactions(Farmer farmer, GameLocation loc, ActionsConfig cfg, ulong gameTick)
    {
        if (!cfg.EnableJealousyThirdPartyReactions || _pendingThirdPartyReactions.Count == 0)
            return;

        int today = Game1.Date?.TotalDays ?? 0;

        for (int i = _pendingThirdPartyReactions.Count - 1; i >= 0; i--)
        {
            var entry = _pendingThirdPartyReactions[i];
            if (entry.ExpiresTotalDay < today)
            {
                _pendingThirdPartyReactions.RemoveAt(i);
                try { farmer.modData?.Remove($"{ModDataThirdPartyPrefix}{entry.OtherNpcName}"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                continue;
            }

            if (gameTick < entry.EarliestTick)
                continue;

            NPC? otherNpc = Game1.getCharacterFromName(entry.OtherNpcName);
            if (otherNpc == null || otherNpc.currentLocation != loc || otherNpc.IsInvisible || otherNpc.isSleeping.Value)
                continue;

            if (Vector2.Distance(otherNpc.Tile, farmer.Tile) > ThirdPartyApproachRangeTiles)
                continue;

            // Ensure the jealous partner is NOT standing right next to the player (< 5 tiles)
            NPC? partner = Game1.getCharacterFromName(entry.PartnerName);
            if (partner != null
                && partner.currentLocation == loc
                && !partner.IsInvisible
                && Vector2.Distance(partner.Tile, farmer.Tile) < ThirdPartyPartnerSeparationTiles)
            {
                continue;
            }

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, otherNpc, gameTick, isTestOverride: false))
                continue;

            DispatchThirdPartyReaction(farmer, loc, otherNpc, entry.PartnerName, gameTick);
            _pendingThirdPartyReactions.RemoveAt(i);
            try { farmer.modData?.Remove($"{ModDataThirdPartyPrefix}{entry.OtherNpcName}"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            return;
        }
    }

    private string DispatchThirdPartyReaction(Farmer farmer, GameLocation loc, NPC otherNpc, string partnerInternalName, ulong gameTick)
    {
        if (!otherNpc.isMoving()
            && otherNpc.controller == null
            && !ShopDutyDetector.IsShopkeeperOnDuty(otherNpc, loc))
        {
            otherNpc.faceGeneralDirection(farmer.Position);
        }

        int emote = PickThirdPartyEmote(otherNpc);
        otherNpc.doEmote(emote);

        string playerName = farmer.displayName ?? farmer.Name ?? "Farmer";
        string partnerDisplay = ResolveNpcDisplayName(partnerInternalName);
        string line = GetThirdPartyVoiceLine(otherNpc, playerName, partnerDisplay);

        SpeakPartnerBubble(otherNpc, line, 4600);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, otherNpc, gameTick, 4600);

        try
        {
            string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
            AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
                $"[{stamp} @ {loc.NameOrUniqueName} (Jealousy-ThirdParty)] {otherNpc.displayName}: {line}");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        return line;
    }

    private static int PickThirdPartyEmote(NPC otherNpc)
    {
        string name = otherNpc.Name ?? string.Empty;
        if (name is "Penny" or "Harvey" or "Sophia" or "Sebastian" or "Victor")
            return 28; // Nervous sweat
        if (name is "Haley" or "Abigail" or "Sam" or "Emily" or "Olivia" or "Scarlett" or "Elliott")
            return 32; // Happy / amused smile
        return 8;      // Curious "?"
    }

    private static string GetThirdPartyVoiceLine(NPC otherNpc, string playerName, string partnerName)
    {
        string raw = otherNpc.Name ?? string.Empty;
        if (NamedThirdPartyVoiceCharacters.Contains(raw))
        {
            string namedKey = $"jealousy.third_party.{raw.ToLowerInvariant()}";
            string val = I18n.Get(namedKey, new { playerName, partnerName });
            if (val != namedKey)
                return val;
        }

        string arch = ResolveArchetype(otherNpc);
        return I18n.Get($"jealousy.third_party.arch.{arch}", new { playerName, partnerName });
    }

    private static NPC? FindNearestThirdPartyOnMap(Farmer farmer, NPC partner, GameLocation loc)
    {
        if (loc?.characters == null) return null;
        NPC? best = null;
        float bestDist = float.MaxValue;
        foreach (var ch in loc.characters)
        {
            if (!IsEligibleThirdParty(farmer, partner, ch))
                continue;
            float d = Vector2.Distance(ch.Tile, farmer.Tile);
            if (d < bestDist)
            {
                bestDist = d;
                best = ch;
            }
        }
        return best;
    }

    private static bool HasAdultWitnessOnMap(GameLocation loc, string recipientName)
    {
        if (loc?.characters == null) return false;
        foreach (var ch in loc.characters)
        {
            if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value || ch.Age == 2)
                continue;
            if (GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(ch))
                continue;
            if (string.Equals(ch.Name, recipientName, StringComparison.OrdinalIgnoreCase))
                continue;
            return true;
        }
        return false;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // HELPERS & ELIGIBILITY
    // ═══════════════════════════════════════════════════════════════════════

    private void ActivatePout(string pairKey, DailyPairJealousyState daily, string otherNpcName)
    {
        daily.IsPoutingToday = true;
        daily.PoutOtherNpcName = otherNpcName ?? string.Empty;
        daily.PoutBubblesSpoken = 0;
        daily.LastPoutTick = ModEntry.CurrentTick;
        _monitor?.Log($"[SpouseJealousy] Pout state active for '{pairKey}' (about '{otherNpcName}').", LogLevel.Debug);
    }

    private void MarkEpisodeConsumed(string pairKey, DailyPairJealousyState daily)
    {
        daily.EpisodeConsumedToday = true;
        _triggeredEpisodeFarmWideToday = true;
        var rec = GetOrCreateRecord(pairKey);
        rec.LastJealousyTotalDay = Game1.Date.TotalDays;
        SaveHistory();
    }

    private bool IsWeeklyCooldownReady(string pairKey, int totalDays, int cooldownDays)
    {
        if (!_saveData.Pairs.TryGetValue(pairKey, out var rec) || rec == null)
            return true;
        if (rec.LastJealousyTotalDay < 0)
            return true;
        return (totalDays - rec.LastJealousyTotalDay) >= cooldownDays;
    }

    private static int GetCooldownDays(ActionsConfig? cfg)
    {
        return Math.Clamp(cfg?.JealousyCooldownDays ?? 7, 3, 14);
    }

    private static string NormalizeIntensity(string? raw)
    {
        if (string.Equals(raw, "Playful", StringComparison.OrdinalIgnoreCase)) return "Playful";
        if (string.Equals(raw, "Dramatic", StringComparison.OrdinalIgnoreCase)) return "Dramatic";
        return "Balanced";
    }

    private static string? ClassifyGiftReason(NPC recipient, StardewValley.Object item)
    {
        if (string.Equals(item.QualifiedItemId, "(O)458", StringComparison.OrdinalIgnoreCase))
            return "bouquet";
        if (item.Category == -80)
            return "flower";
        try
        {
            if (recipient.getGiftTasteForThisItem(item) == NPC.gift_taste_love)
                return "loved_gift";
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        return null;
    }

    private static bool IsReconciliationGift(NPC partner, StardewValley.Object? item)
    {
        if (item == null) return false;
        if (item.Category == -80) return true;
        try
        {
            int taste = partner.getGiftTasteForThisItem(item);
            return taste == NPC.gift_taste_love || taste == NPC.gift_taste_like;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsEligibleThirdParty(Farmer farmer, NPC? partner, NPC? otherNpc)
    {
        if (farmer == null || otherNpc == null || !otherNpc.IsVillager || otherNpc.IsInvisible)
            return false;

        if (partner != null && string.Equals(partner.Name, otherNpc.Name, StringComparison.OrdinalIgnoreCase))
            return false;

        // Never children, player's grown children / household dependents, or grown children's married/engaged partners
        if (otherNpc.Age == 2
            || GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(otherNpc)
            || GrownChildren.GrownChildRegistryService.Instance.IsPartnerOfGrownChild(otherNpc))
            return false;

        // Strictly romancable villagers only
        if (Game1.characterData == null
            || !Game1.characterData.TryGetValue(otherNpc.Name, out var cd)
            || cd == null
            || !cd.CanBeRomanced)
        {
            return false;
        }

        // Never on the third party's birthday
        try
        {
            if (otherNpc.isBirthday())
                return false;
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        // Polyamory / Multi-Spouse protection: never jealous of co-spouses of the same farmer
        if (ModEntry.Config?.PolyamoryNoCoSpouseJealousy != false && IsCoSpouseOfSameFarmer(farmer, otherNpc.Name))
            return false;

        return true;
    }

    private static bool IsCoSpouseOfSameFarmer(Farmer farmer, string otherNpcName)
    {
        if (string.IsNullOrWhiteSpace(otherNpcName)) return false;
        if (!string.IsNullOrWhiteSpace(farmer.spouse)
            && string.Equals(farmer.spouse, otherNpcName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (farmer.friendshipData.TryGetValue(otherNpcName, out var fd) && fd != null)
        {
            return fd.IsMarried() || fd.IsRoommate();
        }
        return false;
    }

    private static bool IsLivingWithFarmer(Farmer farmer, NPC partner)
    {
        if (!string.IsNullOrWhiteSpace(farmer.spouse)
            && string.Equals(farmer.spouse, partner.Name, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return farmer.friendshipData.TryGetValue(partner.Name, out var fd)
            && fd != null
            && (fd.IsMarried() || fd.IsRoommate());
    }

    private static List<NPC> EnumeratePlayerPartners(Farmer farmer)
    {
        var result = new List<NPC>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(farmer.spouse))
        {
            var sp = Game1.getCharacterFromName(farmer.spouse);
            if (sp != null && seen.Add(sp.Name))
                result.Add(sp);
        }

        foreach (var kvp in farmer.friendshipData.Pairs)
        {
            if (kvp.Value == null) continue;
            if (!kvp.Value.IsMarried() && !kvp.Value.IsRoommate() && !kvp.Value.IsDating())
                continue;
            if (seen.Contains(kvp.Key)) continue;

            var npc = Game1.getCharacterFromName(kvp.Key);
            if (npc != null && seen.Add(npc.Name))
                result.Add(npc);
        }

        return result;
    }

    private static bool IsRoommate(Farmer farmer, NPC partner)
    {
        return farmer.friendshipData.TryGetValue(partner.Name, out var fd)
            && fd != null
            && fd.IsRoommate();
    }

    private static bool IsOwnerHouseLocation(GameLocation? loc, Farmer? farmer)
    {
        if (loc == null || farmer == null) return false;
        if (loc is FarmHouse fh)
        {
            if (fh.owner == null) return farmer.IsMainPlayer;
            return fh.owner.UniqueMultiplayerID == farmer.UniqueMultiplayerID;
        }
        return false;
    }

    private bool HasAnyPendingTriggerForHome(Farmer? farmer, GameLocation homeLoc)
    {
        if (farmer == null) return false;
        foreach (NPC partner in EnumeratePlayerPartners(farmer))
        {
            if (partner.currentLocation != homeLoc) continue;
            string pairKey = MakePairKey(farmer, partner);
            if (_dailyByPair.TryGetValue(pairKey, out var daily) && daily.PendingTrigger != null)
                return true;
        }
        return false;
    }

    private static NPC? FindSampleThirdParty(Farmer farmer, NPC partner, GameLocation loc)
    {
        if (loc.characters != null)
        {
            foreach (var ch in loc.characters)
            {
                if (IsEligibleThirdParty(farmer, partner, ch))
                    return ch;
            }
        }

        string[] fallbacks = { "Haley", "Sam", "Abigail", "Alex", "Penny", "Sebastian" };
        foreach (string name in fallbacks)
        {
            var npc = Game1.getCharacterFromName(name);
            if (npc != null && IsEligibleThirdParty(farmer, partner, npc))
                return npc;
        }
        return null;
    }

    private static string GetOpeningContextLine(string reason, bool isRoommate, string playerName, string otherNpc, string itemName)
    {
        string normReason = reason switch
        {
            "flower" or "bouquet" or "loved_gift" or "outing" or "date" or "sleepover" or "caught" => reason,
            _ => "outing"
        };

        string key = isRoommate
            ? $"jealousy.scene.open.{normReason}.roommate"
            : $"jealousy.scene.open.{normReason}";

        return I18n.Get(key, new
        {
            playerName,
            otherNpc,
            itemName = string.IsNullOrWhiteSpace(itemName) ? I18n.Get("jealousy.generic_gift") : itemName
        });
    }

    private static string GetPersonalCharacterVoiceLine(NPC partner, bool isRoommate, string playerName, string otherNpc)
    {
        string raw = partner.Name ?? string.Empty;
        if (NamedVoiceCharacters.Contains(raw))
        {
            string namedKey = $"jealousy.voice.{raw.ToLowerInvariant()}";
            string val = I18n.Get(namedKey, new { playerName, otherNpc });
            if (val != namedKey)
                return val;
        }

        if (isRoommate)
            return I18n.Get("jealousy.voice.roommate_generic", new { playerName, otherNpc });

        string arch = ResolveArchetype(partner);
        return I18n.Get($"jealousy.voice.arch.{arch}", new { playerName, otherNpc });
    }

    private static string ResolveArchetype(NPC partner)
    {
        string name = partner.Name ?? string.Empty;
        if (name is "Abigail" or "Alex" or "Sam" or "Lance" or "Marlon" or "Clint")
            return "adventurous";
        if (name is "Elliott" or "Leah" or "Emily" or "Haley" or "Sophia" or "Claire")
            return "artistic";
        if (name is "Sebastian" or "Shane" or "Wizard" or "Harvey" or "Maru" or "Victor")
            return "reserved";
        return "warm";
    }

    private static void SpeakPartnerBubble(NPC npc, string text, int durationMs)
    {
        if (npc == null || string.IsNullOrWhiteSpace(text)) return;
        try
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, durationMs);
        }
        catch
        {
            try { npc.showTextAboveHead(text, duration: durationMs); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }
    }

    private static void RecordReconciledMemory(NPC partner, string otherDisplay, bool fromScene)
    {
        try
        {
            string entry = fromScene
                ? $"We cleared up a jealous misunderstanding about {otherDisplay} and made up warmly."
                : $"We laughed off a silly bout of jealousy about {otherDisplay} and felt closer than ever.";
            ModEntry.Memory?.RecordEvent(partner.Name, entry);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }

    private static string ResolveNpcDisplayName(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName))
            return "someone";
        var npc = Game1.getCharacterFromName(internalName);
        return npc?.displayName ?? internalName;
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

    private static int ToInGameMinutes(int timeOfDay)
    {
        int hours = timeOfDay / 100;
        int mins = timeOfDay % 100;
        return hours * 60 + mins;
    }

    private static int GetFacingAwayFrom(Point self, Point other)
    {
        int dx = self.X - other.X;
        int dy = self.Y - other.Y;
        if (Math.Abs(dx) >= Math.Abs(dy))
            return dx >= 0 ? 1 : 3; // East or West away
        return dy >= 0 ? 2 : 0;     // South or North away
    }

    private static bool TryFindSafeStagingPair(
        GameLocation loc,
        Point anchor,
        out Point farmerTile,
        out Point partnerTile,
        out int farmerFace,
        out int partnerFace)
    {
        farmerTile = anchor;
        partnerTile = new Point(anchor.X + 1, anchor.Y);
        farmerFace = 1;
        partnerFace = 3;

        int mapW = loc.Map?.Layers[0]?.LayerWidth ?? 24;
        int mapH = loc.Map?.Layers[0]?.LayerHeight ?? 24;

        bool IsWalkable(Point p)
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

        for (int radius = 0; radius <= 6; radius++)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                    var candidate = new Point(anchor.X + dx, anchor.Y + dy);
                    if (!IsWalkable(candidate)) continue;

                    foreach (var (ox, oy, fDir, sDir) in pairs)
                    {
                        var partnerCand = new Point(candidate.X + ox, candidate.Y + oy);
                        if (IsWalkable(partnerCand))
                        {
                            farmerTile = candidate;
                            partnerTile = partnerCand;
                            farmerFace = fDir;
                            partnerFace = sDir;
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static string MakePairKey(Farmer farmer, NPC partner) => $"{farmer.UniqueMultiplayerID}|{partner.Name}";

    private static bool TryParsePairKey(string key, out long farmerId, out string partnerName)
    {
        farmerId = 0;
        partnerName = string.Empty;
        if (string.IsNullOrWhiteSpace(key)) return false;
        int sep = key.IndexOf('|');
        if (sep <= 0 || sep >= key.Length - 1) return false;
        partnerName = key[(sep + 1)..];
        return long.TryParse(key[..sep], out farmerId);
    }

    private JealousyPairRecord GetOrCreateRecord(string pairKey)
    {
        if (!_saveData.Pairs.TryGetValue(pairKey, out var rec) || rec == null)
        {
            rec = new JealousyPairRecord();
            _saveData.Pairs[pairKey] = rec;
        }
        return rec;
    }

    private DailyPairJealousyState GetOrCreateDailyState(string pairKey)
    {
        if (!_dailyByPair.TryGetValue(pairKey, out var st) || st == null)
        {
            st = new DailyPairJealousyState();
            _dailyByPair[pairKey] = st;
        }
        return st;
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
                    string partnerName = kvp.Key[farmerPrefix.Length..];
                    if (string.IsNullOrWhiteSpace(partnerName) || kvp.Value == null)
                        continue;
                    Game1.player.modData[$"{ModDataCooldownPrefix}{partnerName}"] =
                        kvp.Value.LastJealousyTotalDay.ToString();
                }
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SpouseJealousy] Failed saving farmhand modData: {ex.Message}", LogLevel.Trace);
            }
            return;
        }

        if (_helper == null) return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _saveData);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpouseJealousy] Failed writing SaveData: {ex.Message}", LogLevel.Trace);
        }
    }
}
