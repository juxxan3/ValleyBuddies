namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Monsters;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// v7.0.0 Living Valley Gossip Network (ValleyGossipService):
/// Tracks organic 3-day town rumors (jealousy, dates, public gifts, anniversaries, sleepovers, birthdays)
/// and lets adult villagers whisper about them in pairs (Mode A) or warmly bring them up in passing (Mode B).
/// 100% Host-authoritative, Co-op safe, zero Harmony patches, unified ModEntry.CurrentTick clock,
/// and 100% universal across Vanilla, SVE, and custom NPCs.
/// </summary>
public sealed class ValleyGossipService
{
    public static ValleyGossipService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.ValleyGossip";
    private const int RumorLifetimeDays = 3;
    private const int MaxRumorsPerFarmer = 6;
    private const ulong PostEventBreathTicks = 1200UL;   // ~20 seconds
    private const ulong PairTurn2DelayTicks = 168UL;     // ~2.8 seconds
    private const ulong PairSessionTailTicks = 240UL;    // ~4.0 seconds lock after Turn 2 starts
    private const float PairHearRadiusTiles = 10.0f;
    private const float PairNpcSeparationTiles = 4.5f;
    private const float SoloSpeakRadiusTiles = 5.5f;
    private const float CoopChatEchoMaxDistanceTiles = 12.0f;
    private const int GossipBubbleDurationMs = 4600;

    private static readonly Color GossipChatColor = new(245, 226, 178);

    private static readonly string[] ValidKinds =
    {
        "jealousy", "date", "public_gift", "anniversary", "sleepover", "birthday"
    };

    private static readonly HashSet<string> SociableTownFolks = new(StringComparer.OrdinalIgnoreCase)
    {
        "Haley", "Emily", "Caroline", "Jodi", "Pam", "Gus", "Evelyn", "Lewis", "Pierre", "Olivia", "Sophia"
    };

    private static readonly HashSet<string> PlayfulArchetypeNpcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Haley", "Abigail", "Sam", "Pam", "Alex", "Emily", "Olivia", "Scarlett", "Shane"
    };

    private static readonly HashSet<string> ReservedArchetypeNpcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sebastian", "Maru", "Harvey", "Demetrius", "Willy", "Clint", "Wizard", "Lance", "Victor", "George", "Kent", "Krobus"
    };

    public sealed class GossipRumor
    {
        public string Id { get; set; } = string.Empty;
        public string Kind { get; set; } = "date";
        public long FarmerId { get; set; }
        public string FarmerDisplayName { get; set; } = string.Empty;
        public string SubjectA { get; set; } = string.Empty;
        public string SubjectB { get; set; } = string.Empty;
        public int ExpiresTotalDay { get; set; }
        public ulong EarliestTick { get; set; }
        public HashSet<string> SpokenByNpcs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ValleyGossipSaveData
    {
        public List<GossipRumor> Rumors { get; set; } = new();
    }

    private sealed class ActivePairGossipSession
    {
        public string LocationName { get; set; } = string.Empty;
        public string NpcAName { get; set; } = string.Empty;
        public string NpcBName { get; set; } = string.Empty;
        public string Turn2Line { get; set; } = string.Empty;
        public int Turn2Emote { get; set; } = 32;
        public ulong Turn2AtTick { get; set; }
        public ulong EndsAtTick { get; set; }
        public bool Turn2Spoken { get; set; }
        public string Kind { get; set; } = string.Empty;
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private readonly List<GossipRumor> _rumors = new();
    private readonly Dictionary<long, int> _gossipCountTodayByFarmer = new();
    private readonly Dictionary<long, ulong> _nextGossipTickByFarmer = new();
    private ActivePairGossipSession? _activePairSession;
    private ulong _lastScanTick;

    private ValleyGossipService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        ResetDailyState();
        _rumors.Clear();

        if (!Context.IsMainPlayer || _helper == null)
            return;

        try
        {
            var loaded = _helper.Data.ReadSaveData<ValleyGossipSaveData>(SaveDataKey);
            if (loaded?.Rumors != null)
            {
                int today = Game1.Date?.TotalDays ?? 0;
                foreach (var r in loaded.Rumors)
                {
                    if (r == null || string.IsNullOrWhiteSpace(r.Id) || r.ExpiresTotalDay < today)
                        continue;
                    r.EarliestTick = ModEntry.CurrentTick + 300UL;
                    r.SpokenByNpcs = new HashSet<string>(r.SpokenByNpcs ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
                    _rumors.Add(r);
                }
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[ValleyGossip] Failed loading SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    public void OnDayStarted()
    {
        ResetDailyState();
        if (!Context.IsMainPlayer)
            return;

        int today = Game1.Date?.TotalDays ?? 0;
        int removed = _rumors.RemoveAll(r => r == null || r.ExpiresTotalDay < today);
        foreach (var r in _rumors)
        {
            r.EarliestTick = ModEntry.CurrentTick + 300UL;
        }
        if (removed > 0)
            SaveRumors();
    }

    public void ResetAll()
    {
        ResetDailyState();
        _rumors.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableValleyGossip)
        {
            _activePairSession = null;
        }
    }

    public bool IsNpcInActiveGossip(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName) || _activePairSession == null)
            return false;

        if (ModEntry.CurrentTick >= _activePairSession.EndsAtTick)
            return false;

        return string.Equals(_activePairSession.NpcAName, npcName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(_activePairSession.NpcBName, npcName, StringComparison.OrdinalIgnoreCase);
    }

    private void ResetDailyState()
    {
        _gossipCountTodayByFarmer.Clear();
        _nextGossipTickByFarmer.Clear();
        _activePairSession = null;
        _lastScanTick = 0UL;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // RUMOR RECORDING API
    // ═══════════════════════════════════════════════════════════════════════

    public void RecordRumor(Farmer? farmer, string kind, string? subjectA, string? subjectB = "")
    {
        if (!Context.IsWorldReady || farmer == null)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableValleyGossip)
            return;

        string? normKind = NormalizeKind(kind);
        if (normKind == null)
            return;

        string subA = (subjectA ?? string.Empty).Trim();
        string subB = (subjectB ?? string.Empty).Trim();
        int today = Game1.Date?.TotalDays ?? 0;

        string id = $"{normKind}|{farmer.UniqueMultiplayerID}|{subA}|{subB}|{today}";
        if (_rumors.Any(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase)))
            return;

        // Enforce FIFO cap of MaxRumorsPerFarmer (6) per farmer
        var farmerRumors = _rumors.Where(r => r.FarmerId == farmer.UniqueMultiplayerID).ToList();
        while (farmerRumors.Count >= MaxRumorsPerFarmer)
        {
            var oldest = farmerRumors[0];
            _rumors.Remove(oldest);
            farmerRumors.RemoveAt(0);
        }

        var rumor = new GossipRumor
        {
            Id = id,
            Kind = normKind,
            FarmerId = farmer.UniqueMultiplayerID,
            FarmerDisplayName = farmer.displayName ?? farmer.Name ?? "Farmer",
            SubjectA = subA,
            SubjectB = subB,
            ExpiresTotalDay = today + RumorLifetimeDays,
            EarliestTick = ModEntry.CurrentTick + PostEventBreathTicks,
            SpokenByNpcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };

        _rumors.Add(rumor);
        SaveRumors();
        _monitor?.Log($"[ValleyGossip] Recorded rumor '{normKind}' for {rumor.FarmerDisplayName} (A='{subA}', B='{subB}').", LogLevel.Trace);
    }

    public bool TryGetRecentRumorForSubject(long farmerId, string subjectNpcName, string kind, out string otherSubjectName)
    {
        otherSubjectName = string.Empty;
        if (string.IsNullOrWhiteSpace(subjectNpcName) || string.IsNullOrWhiteSpace(kind))
            return false;

        string? normKind = NormalizeKind(kind);
        if (normKind == null)
            return false;

        int today = Game1.Date?.TotalDays ?? 0;
        for (int i = _rumors.Count - 1; i >= 0; i--)
        {
            GossipRumor r = _rumors[i];
            if (r.FarmerId != farmerId || r.ExpiresTotalDay < today)
                continue;
            if (!string.Equals(r.Kind, normKind, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(r.SubjectA, subjectNpcName, StringComparison.OrdinalIgnoreCase))
                continue;

            otherSubjectName = r.SubjectB ?? string.Empty;
            return true;
        }

        return false;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // MAIN UPDATE LOOP (HOST-AUTHORITATIVE, 100% ModEntry.CurrentTick)
    // ═══════════════════════════════════════════════════════════════════════

    public void Update(ulong gameTick)
    {
        if (!Context.IsMainPlayer || !Context.IsWorldReady)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableValleyGossip || cfg.QuietPhotoMode)
        {
            _activePairSession = null;
            return;
        }

        // Always advance an active 2-neighbor whisper session cleanly on CurrentTick
        if (_activePairSession != null)
        {
            TickActivePairSession(gameTick);
        }

        if (gameTick < _lastScanTick + 60UL)
            return;
        _lastScanTick = gameTick;

        if (_activePairSession != null || _rumors.Count == 0)
            return;

        if (Game1.paused || Game1.eventUp || Game1.CurrentEvent != null || Game1.isFestival() || Utility.isFestivalDay() || Game1.weddingToday)
            return;

        GetFrequencyProfile(cfg.ValleyGossipFrequency, out int maxPerDay, out ulong cooldownTicks, out double baseChance);
        int today = Game1.Date?.TotalDays ?? 0;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || farmer.currentLocation == null)
                continue;

            GameLocation loc = farmer.currentLocation;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc))
                continue;
            if (!IsPublicGossipLocation(loc))
                continue;

            _gossipCountTodayByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out int countToday);
            if (countToday >= maxPerDay)
                continue;

            if (_nextGossipTickByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out ulong nextReady) && gameTick < nextReady)
                continue;

            List<GossipRumor> eligibleRumors = _rumors
                .Where(r => r.FarmerId == farmer.UniqueMultiplayerID && r.ExpiresTotalDay >= today && gameTick >= r.EarliestTick)
                .OrderByDescending(r => r.ExpiresTotalDay)
                .ToList();

            if (eligibleRumors.Count == 0)
                continue;

            if (Game1.random.NextDouble() > baseChance)
            {
                // Soft backoff (~15s) so it doesn't spam rolls every second
                _nextGossipTickByFarmer[farmer.UniqueMultiplayerID] = gameTick + 900UL;
                continue;
            }

            GossipRumor chosen = eligibleRumors[Game1.random.Next(eligibleRumors.Count)];

            // Mode A: 2 whispering neighbors within <= 10 tiles of player and <= 4.5 tiles of each other
            if (TryRunPairGossip(farmer, loc, chosen, gameTick, isTestOverride: false, out _))
            {
                _gossipCountTodayByFarmer[farmer.UniqueMultiplayerID] = countToday + 1;
                _nextGossipTickByFarmer[farmer.UniqueMultiplayerID] = gameTick + cooldownTicks;
                return;
            }

            // Mode B: 1 neighbor commenting in passing within <= 5.5 tiles
            if (TryRunSoloGossip(farmer, loc, chosen, gameTick, isTestOverride: false, out _))
            {
                _gossipCountTodayByFarmer[farmer.UniqueMultiplayerID] = countToday + 1;
                _nextGossipTickByFarmer[farmer.UniqueMultiplayerID] = gameTick + cooldownTicks;
                return;
            }
        }
    }

    private void TickActivePairSession(ulong gameTick)
    {
        var session = _activePairSession;
        if (session == null) return;

        if (Game1.eventUp || Game1.isFestival() || Game1.paused)
        {
            _activePairSession = null;
            return;
        }

        if (!session.Turn2Spoken && gameTick >= session.Turn2AtTick)
        {
            session.Turn2Spoken = true;
            GameLocation? loc = Game1.getLocationFromName(session.LocationName);
            NPC? npcA = Game1.getCharacterFromName(session.NpcAName);
            NPC? npcB = Game1.getCharacterFromName(session.NpcBName);

            if (loc != null && npcB != null && npcB.currentLocation == loc && !npcB.IsInvisible && !npcB.isSleeping.Value
                && !UmbraPreDawnGate.IsSuppressedContext(loc, npcA, npcB))
            {
                if (npcA != null && npcA.currentLocation == loc)
                {
                    ValleyBuddies.Bridge.TextAboveHeadPatches.ShortenBubbleForHandoff(npcA);
                    if (!npcB.isMoving() && npcB.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(npcB, loc))
                        npcB.faceGeneralDirection(npcA.Position);
                }

                npcB.doEmote(session.Turn2Emote);
                npcB.showTextAboveHead(session.Turn2Line, duration: GossipBubbleDurationMs);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npcB, gameTick, GossipBubbleDurationMs);

                RecordTranscriptAndEcho(loc, npcB, session.Turn2Line, $"Gossip-Pair:{session.Kind}");
            }
        }

        if (gameTick >= session.EndsAtTick)
        {
            _activePairSession = null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // MODE A (PAIR WHISPER) & MODE B (SOLO COMMENT IN PASSING)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryRunPairGossip(
        Farmer farmer,
        GameLocation loc,
        GossipRumor rumor,
        ulong gameTick,
        bool isTestOverride,
        out string report)
    {
        report = string.Empty;
        if (loc.characters == null || loc.characters.Count < 2)
            return false;

        List<NPC> candidates = new();
        float hearSq = PairHearRadiusTiles * PairHearRadiusTiles;

        foreach (NPC npc in loc.characters)
        {
            if (!IsEligibleGossipSpeaker(npc, farmer, loc, rumor, isTestOverride))
                continue;
            if (Vector2.DistanceSquared(farmer.Tile, npc.Tile) > hearSq)
                continue;
            if (!isTestOverride && !BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick, isTestOverride: false))
                continue;
            candidates.Add(npc);
        }

        if (candidates.Count < 2)
            return false;

        NPC? bestA = null;
        NPC? bestB = null;
        float bestPairSq = float.MaxValue;
        float sepSq = PairNpcSeparationTiles * PairNpcSeparationTiles;

        for (int i = 0; i < candidates.Count; i++)
        {
            for (int j = i + 1; j < candidates.Count; j++)
            {
                float dSq = Vector2.DistanceSquared(candidates[i].Tile, candidates[j].Tile);
                if (dSq <= sepSq && dSq < bestPairSq)
                {
                    bestPairSq = dSq;
                    bestA = candidates[i];
                    bestB = candidates[j];
                }
            }
        }

        if (bestA == null || bestB == null)
        {
            if (!isTestOverride)
                return false;
            bestA = candidates[0];
            bestB = candidates[1];
        }

        int variant = Game1.random.Next(1, 3);
        var tokens = BuildRumorTokens(rumor, farmer);
        string turn1Line = I18n.Get($"gossip.pair.{rumor.Kind}.turn1.v{variant}", tokens);
        string turn2Line = I18n.Get($"gossip.pair.{rumor.Kind}.turn2.v{variant}", tokens);

        if (!bestA.isMoving() && bestA.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(bestA, loc))
            bestA.faceGeneralDirection(bestB.Position);

        int emoteA = rumor.Kind is "jealousy" or "sleepover" ? 8 : 32;
        int emoteB = rumor.Kind is "anniversary" or "date" or "birthday" ? 20 : 32;

        bestA.doEmote(emoteA);
        bestA.showTextAboveHead(turn1Line, duration: GossipBubbleDurationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, bestA, gameTick, GossipBubbleDurationMs);
        RecordTranscriptAndEcho(loc, bestA, turn1Line, $"Gossip-Pair:{rumor.Kind}");

        _activePairSession = new ActivePairGossipSession
        {
            LocationName = loc.NameOrUniqueName ?? loc.Name ?? string.Empty,
            NpcAName = bestA.Name,
            NpcBName = bestB.Name,
            Turn2Line = turn2Line,
            Turn2Emote = emoteB,
            Turn2AtTick = gameTick + PairTurn2DelayTicks,
            EndsAtTick = gameTick + PairTurn2DelayTicks + PairSessionTailTicks,
            Turn2Spoken = false,
            Kind = rumor.Kind
        };

        if (!isTestOverride)
        {
            rumor.SpokenByNpcs.Add(bestA.Name);
            rumor.SpokenByNpcs.Add(bestB.Name);
            SaveRumors();
        }

        report = $"[Pair:{rumor.Kind}] {bestA.displayName}: \"{turn1Line}\" -> {bestB.displayName}: \"{turn2Line}\"";
        return true;
    }

    private bool TryRunSoloGossip(
        Farmer farmer,
        GameLocation loc,
        GossipRumor rumor,
        ulong gameTick,
        bool isTestOverride,
        out string report)
    {
        report = string.Empty;
        if (loc.characters == null || loc.characters.Count == 0)
            return false;

        float maxSq = isTestOverride ? 144f : (SoloSpeakRadiusTiles * SoloSpeakRadiusTiles);
        NPC? best = null;
        float bestScore = float.MaxValue;

        foreach (NPC npc in loc.characters)
        {
            if (!IsEligibleGossipSpeaker(npc, farmer, loc, rumor, isTestOverride))
                continue;

            float dSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
            if (dSq > maxSq)
                continue;

            if (!isTestOverride && !BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick, isTestOverride: false))
                continue;

            // Gentle priority bonus for sociable town residents while keeping every adult NPC eligible
            float score = SociableTownFolks.Contains(npc.Name) ? dSq * 0.65f : dSq;
            if (score < bestScore)
            {
                bestScore = score;
                best = npc;
            }
        }

        if (best == null)
            return false;

        string arch = ResolveSpeakerTone(best);
        var tokens = BuildRumorTokens(rumor, farmer);
        string line = I18n.Get($"gossip.solo.{rumor.Kind}.{arch}", tokens);

        if (!best.isMoving() && best.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(best, loc))
            best.faceGeneralDirection(farmer.Position);

        int emote = rumor.Kind is "jealousy" or "sleepover" ? 8 : 32;
        best.doEmote(emote);
        best.showTextAboveHead(line, duration: GossipBubbleDurationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, best, gameTick, GossipBubbleDurationMs);
        RecordTranscriptAndEcho(loc, best, line, $"Gossip-Solo:{rumor.Kind}");

        if (!isTestOverride)
        {
            rumor.SpokenByNpcs.Add(best.Name);
            SaveRumors();
        }

        report = $"[Solo:{rumor.Kind}/{arch}] {best.displayName}: \"{line}\"";
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // QA CONSOLE COMMAND: vb_test_gossip [solo|pair] [kind]
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryTriggerTestGossip(string? modeArg, string? kindArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null || Game1.currentLocation == null)
        {
            report = "Load a save first.";
            return false;
        }

        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;
        if (UmbraPreDawnGate.IsSuppressedLocation(loc))
        {
            report = "Gossip is suppressed in this pre-dawn location.";
            return false;
        }

        string mode = (modeArg ?? "auto").Trim().ToLowerInvariant();
        string? explicitKind = NormalizeKind(kindArg);
        if (explicitKind == null && NormalizeKind(modeArg) != null)
        {
            // Allow shorthand: vb_test_gossip jealousy
            explicitKind = NormalizeKind(modeArg);
            mode = "auto";
        }

        string kind = explicitKind ?? ValidKinds[Game1.random.Next(ValidKinds.Length)];
        string subA = !string.IsNullOrWhiteSpace(farmer.spouse) ? farmer.spouse : "Haley";
        string subB = string.Equals(subA, "Abigail", StringComparison.OrdinalIgnoreCase) ? "Penny" : "Abigail";

        var testRumor = new GossipRumor
        {
            Id = "test",
            Kind = kind,
            FarmerId = farmer.UniqueMultiplayerID,
            FarmerDisplayName = farmer.displayName ?? farmer.Name ?? "Farmer",
            SubjectA = kind == "birthday" ? string.Empty : subA,
            SubjectB = kind == "jealousy" ? subB : string.Empty,
            ExpiresTotalDay = (Game1.Date?.TotalDays ?? 0) + 3,
            EarliestTick = 0UL
        };

        ulong now = ModEntry.CurrentTick;
        if (mode == "pair")
        {
            if (TryRunPairGossip(farmer, loc, testRumor, now, isTestOverride: true, out report))
                return true;
            report = $"Need at least 2 eligible adult villagers near you in {loc.NameOrUniqueName} for 'pair' gossip.";
            return false;
        }

        if (mode == "solo")
        {
            if (TryRunSoloGossip(farmer, loc, testRumor, now, isTestOverride: true, out report))
                return true;
            report = $"No eligible adult villager found near you in {loc.NameOrUniqueName} for 'solo' gossip.";
            return false;
        }

        if (TryRunPairGossip(farmer, loc, testRumor, now, isTestOverride: true, out report))
            return true;
        if (TryRunSoloGossip(farmer, loc, testRumor, now, isTestOverride: true, out report))
            return true;

        report = $"No eligible adult villagers found near you in {loc.NameOrUniqueName}. Move to Town or Saloon and try again.";
        return false;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // ELIGIBILITY, CROSS-GUARDS & HELPERS
    // ═══════════════════════════════════════════════════════════════════════

    private bool IsEligibleGossipSpeaker(NPC? npc, Farmer farmer, GameLocation loc, GossipRumor rumor, bool isTestOverride)
    {
        if (npc == null || !npc.IsVillager || npc.isSleeping.Value || npc.IsInvisible)
            return false;
        if (UmbraPreDawnGate.IsSuppressedContext(loc, npc))
            return false;
        if (npc is Pet or Horse or Junimo or Monster)
            return false;
        if (npc.Age == 2) // Never children
            return false;
        if (GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(npc)
            && rumor.Kind is "jealousy" or "date" or "sleepover")
            return false;
        if (string.IsNullOrWhiteSpace(npc.Name))
            return false;

        // Never let the rumor subjects gossip about themselves
        if (!string.IsNullOrEmpty(rumor.SubjectA) && string.Equals(npc.Name, rumor.SubjectA, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrEmpty(rumor.SubjectB) && string.Equals(npc.Name, rumor.SubjectB, StringComparison.OrdinalIgnoreCase))
            return false;

        // Never let the player's own spouse gossip about a jealousy rumor
        if (rumor.Kind == "jealousy" && IsMarriedToFarmer(farmer, npc.Name))
            return false;

        if (!isTestOverride)
        {
            if (rumor.SpokenByNpcs.Contains(npc.Name))
                return false;

            if (IsNpcInActiveGossip(npc.Name)) return false;
            if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(npc.Name)) return false;
            if (ShopDutyDetector.IsShopkeeperOnDuty(npc, loc)) return false;
            if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)) return false;
            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)) return false;
            if (LivingEventManager.Instance.IsNpcWalkingInApproach(npc.Name)) return false;
            if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(npc.Name)) return false;
            if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(npc.Name)) return false;
            if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(npc.Name)) return false;
            if (LivingTownPerformancesService.Instance.IsNpcPerforming(npc.Name)) return false;

            if (NpcActionExecutor.Instance != null)
            {
                if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npc.Name, out bool isManaged) || isManaged)
                    return false;
                if (NpcActionExecutor.Instance.IsSpouseInHomeRoutine(npc.Name))
                    return false;
            }
        }

        return true;
    }

    private static bool IsPublicGossipLocation(GameLocation loc)
    {
        if (loc is FarmHouse or Cabin or Farm or MineShaft or VolcanoDungeon)
            return false;
        return true;
    }

    private static bool IsMarriedToFarmer(Farmer farmer, string npcName)
    {
        if (!string.IsNullOrWhiteSpace(farmer.spouse) && string.Equals(farmer.spouse, npcName, StringComparison.OrdinalIgnoreCase))
            return true;
        return farmer.friendshipData.TryGetValue(npcName, out var fd) && fd != null && (fd.IsMarried() || fd.IsRoommate());
    }

    private static void GetFrequencyProfile(string? freq, out int maxPerDay, out ulong cooldownTicks, out double baseChance)
    {
        if (string.Equals(freq, "Low", StringComparison.OrdinalIgnoreCase))
        {
            maxPerDay = 1;
            cooldownTicks = 3600UL;
            baseChance = 0.18;
        }
        else if (string.Equals(freq, "Lively", StringComparison.OrdinalIgnoreCase))
        {
            maxPerDay = 3;
            cooldownTicks = 1500UL;
            baseChance = 0.45;
        }
        else
        {
            maxPerDay = 2;
            cooldownTicks = 2400UL;
            baseChance = 0.30;
        }
    }

    private static string ResolveSpeakerTone(NPC npc)
    {
        if (PlayfulArchetypeNpcs.Contains(npc.Name))
            return "playful";
        if (ReservedArchetypeNpcs.Contains(npc.Name))
            return "reserved";
        return "warm";
    }

    private static object BuildRumorTokens(GossipRumor rumor, Farmer farmer)
    {
        string playerName = !string.IsNullOrWhiteSpace(rumor.FarmerDisplayName)
            ? rumor.FarmerDisplayName
            : (farmer.displayName ?? farmer.Name ?? "Farmer");
        string subjectA = ResolveNpcDisplayName(rumor.SubjectA);
        string subjectB = ResolveNpcDisplayName(rumor.SubjectB);

        return new
        {
            playerName,
            subjectA,
            subjectB
        };
    }

    private static string ResolveNpcDisplayName(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName))
            return string.Empty;
        var npc = Game1.getCharacterFromName(internalName);
        return npc?.displayName ?? internalName;
    }

    private static string? NormalizeKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string lower = raw.Trim().ToLowerInvariant();
        foreach (string k in ValidKinds)
        {
            if (k == lower) return k;
        }
        return null;
    }

    private void RecordTranscriptAndEcho(GameLocation loc, NPC speaker, string line, string tag)
    {
        try
        {
            string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
            AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
                $"[{stamp} @ {loc.NameOrUniqueName} ({tag})] {speaker.displayName}: {line}");
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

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
                Utilities.NpcChatEcho.Add(speaker, speaker.displayName, line, GossipChatColor);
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

    private void SaveRumors()
    {
        if (!Context.IsMainPlayer || _helper == null)
            return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, new ValleyGossipSaveData { Rumors = _rumors.ToList() });
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[ValleyGossip] Failed saving SaveData: {ex.Message}", LogLevel.Trace);
        }
    }
}
