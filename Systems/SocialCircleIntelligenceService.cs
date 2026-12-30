namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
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
/// v7.0.0 Social Circle Intelligence (SocialCircleIntelligenceService):
/// Gives canonical relatives and close friends (Vanilla + SVE if present) warm, context-aware
/// reactions when crossing paths with the farmer in public locations, reacting to recent jealousy
/// rumors, recent dates, shared households, marriage, or dating. Host-authoritative, unified
/// tick clock (ModEntry.CurrentTick), zero Harmony patches, zero third-party dependencies.
/// </summary>
public sealed class SocialCircleIntelligenceService
{
    public static SocialCircleIntelligenceService Instance { get; } = new();

    private const ulong ScanIntervalTicks = 60UL;
    private const ulong GlobalCooldownTicks = 2400UL;   // ~40s
    private const ulong MissBackoffTicks = 900UL;       // ~15s backoff after a missed 25% roll
    private const float EncounterRadiusTiles = 5.5f;
    private const float CoopChatEchoMaxDistanceTiles = 14.0f;
    private const int BubbleDurationMs = 4600;
    private const double BaseRelationshipReactionChance = 0.25;

    private static readonly Color SocialCircleChatColor = new(242, 232, 200);

    private static readonly string[] ValidContexts =
    {
        "jealousy",
        "date",
        "shared_home",
        "married",
        "dating"
    };

    private sealed record NpcBondEntry(string TargetNpc, string RelatedNpc, string BondKind);

    private static readonly NpcBondEntry[] CanonicalBonds =
    {
        // Vanilla
        new("Abigail",   "Caroline",  "parent"),
        new("Abigail",   "Pierre",    "parent"),
        new("Abigail",   "Sebastian", "best_friend"),
        new("Abigail",   "Sam",       "best_friend"),

        new("Sebastian", "Robin",     "parent"),
        new("Sebastian", "Maru",      "sibling"),
        new("Sebastian", "Sam",       "best_friend"),
        new("Sebastian", "Abigail",   "best_friend"),

        new("Maru",      "Robin",     "parent"),
        new("Maru",      "Demetrius", "parent"),
        new("Maru",      "Sebastian", "sibling"),
        new("Maru",      "Penny",     "best_friend"),
        new("Maru",      "Harvey",    "best_friend"),

        new("Sam",       "Jodi",      "parent"),
        new("Sam",       "Kent",      "parent"),
        new("Sam",       "Sebastian", "best_friend"),
        new("Sam",       "Abigail",   "best_friend"),

        new("Haley",     "Emily",     "sibling"),
        new("Haley",     "Alex",      "best_friend"),

        new("Emily",     "Haley",     "sibling"),
        new("Emily",     "Sandy",     "best_friend"),
        new("Emily",     "Gus",       "best_friend"),
        new("Emily",     "Shane",     "best_friend"),

        new("Alex",      "Evelyn",    "grandparent"),
        new("Alex",      "George",    "grandparent"),
        new("Alex",      "Haley",     "best_friend"),

        new("Penny",     "Pam",       "parent"),
        new("Penny",     "Maru",      "best_friend"),

        new("Shane",     "Marnie",    "aunt_uncle"),
        new("Shane",     "Emily",     "best_friend"),

        new("Leah",      "Elliott",   "best_friend"),
        new("Leah",      "Robin",     "best_friend"),

        new("Elliott",   "Leah",      "best_friend"),
        new("Elliott",   "Willy",     "best_friend"),

        new("Harvey",    "Maru",      "best_friend"),

        new("Krobus",    "Wizard",    "best_friend"),

        // SVE (zero dependencies; only fires if both NPCs exist in the active save)
        new("Victor",    "Olivia",    "parent"),
        new("Olivia",    "Victor",    "best_friend"),
        new("Sophia",    "Scarlett",  "best_friend"),
        new("Sophia",    "Andy",      "best_friend"),
        new("Claire",    "Martin",    "best_friend"),
        new("Lance",     "Wizard",    "best_friend")
    };

    private static readonly Dictionary<string, List<NpcBondEntry>> BondsByRelatedNpc = BuildBondLookup();

    private IMonitor? _monitor;

    private readonly HashSet<long> _reactedTodayByFarmer = new();
    private readonly HashSet<string> _spokenBondsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, ulong> _nextTryTickByFarmer = new();
    private ulong _lastScanTick;
    private ulong _nextGlobalReactionTick;

    private SocialCircleIntelligenceService() { }

    private static Dictionary<string, List<NpcBondEntry>> BuildBondLookup()
    {
        var map = new Dictionary<string, List<NpcBondEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (NpcBondEntry entry in CanonicalBonds)
        {
            if (!map.TryGetValue(entry.RelatedNpc, out var list))
            {
                list = new List<NpcBondEntry>();
                map[entry.RelatedNpc] = list;
            }
            list.Add(entry);
        }
        return map;
    }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
    }

    public void OnDayStarted()
    {
        ResetDailyState();
    }

    public void ResetAll()
    {
        ResetDailyState();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSocialCircleReactions)
        {
            _nextGlobalReactionTick = 0UL;
            _nextTryTickByFarmer.Clear();
        }
    }

    private void ResetDailyState()
    {
        _reactedTodayByFarmer.Clear();
        _spokenBondsToday.Clear();
        _nextTryTickByFarmer.Clear();
        _lastScanTick = 0UL;
        _nextGlobalReactionTick = 0UL;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // MAIN UPDATE LOOP (HOST-AUTHORITATIVE, 100% ModEntry.CurrentTick)
    // ═══════════════════════════════════════════════════════════════════════

    public void Update(ulong gameTick)
    {
        if (!Context.IsMainPlayer || !Context.IsWorldReady)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSocialCircleReactions || cfg.QuietPhotoMode)
            return;

        if (gameTick < _lastScanTick + ScanIntervalTicks)
            return;
        _lastScanTick = gameTick;

        if (gameTick < _nextGlobalReactionTick)
            return;

        if (Game1.paused || Game1.eventUp || Game1.CurrentEvent != null || Game1.isFestival() || Utility.isFestivalDay() || Game1.weddingToday)
            return;

        float radiusSq = EncounterRadiusTiles * EncounterRadiusTiles;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || farmer.currentLocation == null)
                continue;

            if (_reactedTodayByFarmer.Contains(farmer.UniqueMultiplayerID))
                continue;

            if (_nextTryTickByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out ulong nextFarmerTick) && gameTick < nextFarmerTick)
                continue;

            GameLocation loc = farmer.currentLocation;
            // v9.5.0 (S-06): Umbra maps stay silent until Eternal Dawn
            if (UmbraPreDawnGate.IsSuppressedLocation(loc) || !IsPublicSocialLocation(loc))
                continue;

            GetFarmerRelationships(farmer, out HashSet<string> marriedOrRoommate, out HashSet<string> datingTargets);

            NPC? bestSpeaker = null;
            NpcBondEntry? bestBond = null;
            string bestContext = string.Empty;
            int bestPriority = int.MaxValue;
            float bestDistSq = float.MaxValue;

            foreach (NPC npc in loc.characters)
            {
                if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
                    continue;

                if (!BondsByRelatedNpc.TryGetValue(npc.Name, out var bonds) || UmbraPreDawnGate.IsSuppressedNpc(npc))
                    continue;

                float distSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
                if (distSq > radiusSq)
                    continue;

                // Keep reactions coming from relatives/friends in town rather than the farmer's own spouse
                if (marriedOrRoommate.Contains(npc.Name))
                    continue;

                if (!IsEligibleRelativeSpeaker(npc, loc, gameTick, isTestOverride: false))
                    continue;

                foreach (NpcBondEntry bond in bonds)
                {
                    if (string.Equals(npc.Name, bond.TargetNpc, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string dailyKey = MakeBondDailyKey(farmer.UniqueMultiplayerID, npc.Name, bond.TargetNpc);
                    if (_spokenBondsToday.Contains(dailyKey))
                        continue;

                    // Ensure the target character actually exists in this save (handles optional expansion NPCs cleanly)
                    if (Game1.getCharacterFromName(bond.TargetNpc) == null)
                        continue;

                    if (!TryResolveBondContext(farmer.UniqueMultiplayerID, bond.TargetNpc, marriedOrRoommate, datingTargets, out string ctx, out int priority))
                        continue;

                    if (priority < bestPriority || (priority == bestPriority && distSq < bestDistSq))
                    {
                        bestPriority = priority;
                        bestDistSq = distSq;
                        bestSpeaker = npc;
                        bestBond = bond;
                        bestContext = ctx;
                    }
                }
            }

            if (bestSpeaker == null || bestBond == null || string.IsNullOrEmpty(bestContext))
                continue;

            // Priority 4 (married/dating baseline reaction) rolls 25% per encounter to feel organic and surprising
            if (bestPriority == 4 && Game1.random.NextDouble() > BaseRelationshipReactionChance)
            {
                _nextTryTickByFarmer[farmer.UniqueMultiplayerID] = gameTick + MissBackoffTicks;
                continue;
            }

            TriggerReaction(farmer, loc, bestSpeaker, bestBond.BondKind, bestBond.TargetNpc, bestContext, gameTick, isTestOverride: false, out _);
            break;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // QA CONSOLE COMMAND: vb_test_social_circle [jealousy|date|shared_home|married|dating]
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryTriggerTestSocialCircle(string? contextArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null || Game1.currentLocation == null)
        {
            report = "Load a save first.";
            return false;
        }

        string context = NormalizeContext(contextArg) ?? "married";
        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;
        GetFarmerRelationships(farmer, out HashSet<string> marriedOrRoommate, out HashSet<string> datingTargets);

        NPC? chosenSpeaker = null;
        NpcBondEntry? chosenBond = null;
        float bestDistSq = float.MaxValue;

        // 1. Prefer nearest canonical relative/friend on the current map
        foreach (NPC npc in loc.characters)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
                continue;
            if (!IsEligibleRelativeSpeaker(npc, loc, ModEntry.CurrentTick, isTestOverride: true))
                continue;
            if (!BondsByRelatedNpc.TryGetValue(npc.Name, out var bonds))
                continue;

            NpcBondEntry? matchedBond = null;
            foreach (NpcBondEntry b in bonds)
            {
                if (Game1.getCharacterFromName(b.TargetNpc) == null)
                    continue;
                if (marriedOrRoommate.Contains(b.TargetNpc) || datingTargets.Contains(b.TargetNpc))
                {
                    matchedBond = b;
                    break;
                }
                matchedBond ??= b;
            }

            if (matchedBond == null)
                continue;

            float dSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                chosenSpeaker = npc;
                chosenBond = matchedBond;
            }
        }

        if (chosenSpeaker != null && chosenBond != null)
        {
            TriggerReaction(farmer, loc, chosenSpeaker, chosenBond.BondKind, chosenBond.TargetNpc, context, ModEntry.CurrentTick, isTestOverride: true, out report);
            return true;
        }

        // 2. QA fallback: nearest adult villager on the current map with bondKind="best_friend"
        NPC? fallbackNpc = null;
        float fallbackDistSq = float.MaxValue;
        foreach (NPC npc in loc.characters)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
                continue;
            if (!IsEligibleRelativeSpeaker(npc, loc, ModEntry.CurrentTick, isTestOverride: true))
                continue;

            float dSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
            if (dSq < fallbackDistSq)
            {
                fallbackDistSq = dSq;
                fallbackNpc = npc;
            }
        }

        if (fallbackNpc == null)
        {
            report = $"No eligible adult villager found on {loc.NameOrUniqueName}. Move to Town, Saloon, or a shop and try again.";
            return false;
        }

        string fallbackTarget = ResolveFallbackTargetName(farmer, loc, fallbackNpc.Name);
        TriggerReaction(farmer, loc, fallbackNpc, "best_friend", fallbackTarget, context, ModEntry.CurrentTick, isTestOverride: true, out string baseReport);
        report = $"(QA fallback: best_friend) {baseReport}";
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // EXECUTION, CONTEXT RESOLUTION & CROSS-GUARDS
    // ═══════════════════════════════════════════════════════════════════════

    private void TriggerReaction(
        Farmer farmer,
        GameLocation loc,
        NPC speaker,
        string bondKind,
        string targetNpcInternalName,
        string context,
        ulong gameTick,
        bool isTestOverride,
        out string report)
    {
        string playerName = farmer.displayName ?? farmer.Name ?? "Farmer";
        string targetName = ResolveNpcDisplayName(targetNpcInternalName);
        string key = $"social.bond.{bondKind}.{context}";
        string line = I18n.Get(key, new { playerName, targetName });

        if (!speaker.isMoving() && speaker.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(speaker, loc))
            speaker.faceGeneralDirection(farmer.Position);

        int emote = context is "shared_home" or "married" or "date" ? 20 : 32;
        speaker.doEmote(emote);
        speaker.showTextAboveHead(line, duration: BubbleDurationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, gameTick, BubbleDurationMs);
        RecordTranscriptAndEcho(loc, speaker, line, $"SocialCircle:{bondKind}/{context}");

        if (!isTestOverride)
        {
            _reactedTodayByFarmer.Add(farmer.UniqueMultiplayerID);
            _spokenBondsToday.Add(MakeBondDailyKey(farmer.UniqueMultiplayerID, speaker.Name, targetNpcInternalName));
            _nextGlobalReactionTick = gameTick + GlobalCooldownTicks;
        }

        report = $"[{bondKind}/{context}] {speaker.displayName} (about {targetName}): \"{line}\"";
        _monitor?.Log($"[SocialCircle] {report}", LogLevel.Trace);
    }

    private static bool TryResolveBondContext(
        long farmerId,
        string targetNpcName,
        HashSet<string> marriedOrRoommate,
        HashSet<string> datingTargets,
        out string context,
        out int priority)
    {
        context = string.Empty;
        priority = int.MaxValue;

        // 1. Recent jealousy rumor where targetNpc is SubjectA
        if (ValleyGossipService.Instance.TryGetRecentRumorForSubject(farmerId, targetNpcName, "jealousy", out _))
        {
            context = "jealousy";
            priority = 1;
            return true;
        }

        // 2. Recent date rumor where targetNpc is SubjectA
        if (ValleyGossipService.Instance.TryGetRecentRumorForSubject(farmerId, targetNpcName, "date", out _))
        {
            context = "date";
            priority = 2;
            return true;
        }

        // 3. Shared household (2+ spouses/roommates including targetNpc)
        if (marriedOrRoommate.Count >= 2 && marriedOrRoommate.Contains(targetNpcName))
        {
            context = "shared_home";
            priority = 3;
            return true;
        }

        // 4. Married/roommate or dating targetNpc
        if (marriedOrRoommate.Contains(targetNpcName))
        {
            context = "married";
            priority = 4;
            return true;
        }

        if (datingTargets.Contains(targetNpcName))
        {
            context = "dating";
            priority = 4;
            return true;
        }

        return false;
    }

    private static bool IsEligibleRelativeSpeaker(NPC? npc, GameLocation loc, ulong gameTick, bool isTestOverride)
    {
        if (npc == null || !npc.IsVillager || npc.isSleeping.Value || npc.IsInvisible || npc.EventActor)
            return false;
        if (npc is Pet or Horse or Junimo or Monster)
            return false;
        if (npc.Age == 2) // Never children
            return false;
        if (string.IsNullOrWhiteSpace(npc.Name))
            return false;

        if (!isTestOverride)
        {
            if (ShopDutyDetector.IsShopkeeperOnDuty(npc, loc)) return false;
            if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)) return false;
            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)) return false;
            if (ValleyGossipService.Instance.IsNpcInActiveGossip(npc.Name)) return false;
            if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(npc.Name)) return false;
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

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick, isTestOverride: false))
                return false;
        }

        return true;
    }

    private static bool IsPublicSocialLocation(GameLocation loc)
    {
        if (loc is FarmHouse or Cabin or MineShaft or VolcanoDungeon)
            return false;
        return true;
    }

    private static void GetFarmerRelationships(
        Farmer farmer,
        out HashSet<string> marriedOrRoommate,
        out HashSet<string> datingTargets)
    {
        marriedOrRoommate = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        datingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(farmer.spouse) && farmer.isMarriedOrRoommates())
            marriedOrRoommate.Add(farmer.spouse);

        foreach (var kvp in farmer.friendshipData.Pairs)
        {
            if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value == null)
                continue;

            if (kvp.Value.IsMarried() || kvp.Value.IsRoommate())
                marriedOrRoommate.Add(kvp.Key);
            else if (kvp.Value.IsDating())
                datingTargets.Add(kvp.Key);
        }
    }

    private static string ResolveFallbackTargetName(Farmer farmer, GameLocation loc, string speakerName)
    {
        if (!string.IsNullOrWhiteSpace(farmer.spouse)
            && !string.Equals(farmer.spouse, speakerName, StringComparison.OrdinalIgnoreCase))
        {
            return farmer.spouse;
        }

        foreach (var kvp in farmer.friendshipData.Pairs)
        {
            if (kvp.Value != null
                && (kvp.Value.IsMarried() || kvp.Value.IsRoommate() || kvp.Value.IsDating())
                && !string.Equals(kvp.Key, speakerName, StringComparison.OrdinalIgnoreCase))
            {
                return kvp.Key;
            }
        }

        foreach (NPC other in loc.characters)
        {
            if (other != null && other.IsVillager && other.Age != 2
                && !string.IsNullOrWhiteSpace(other.Name)
                && !string.Equals(other.Name, speakerName, StringComparison.OrdinalIgnoreCase))
            {
                return other.Name;
            }
        }

        return string.Equals(speakerName, "Abigail", StringComparison.OrdinalIgnoreCase) ? "Sebastian" : "Abigail";
    }

    private static string ResolveNpcDisplayName(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName))
            return string.Empty;
        var npc = Game1.getCharacterFromName(internalName);
        return npc?.displayName ?? internalName;
    }

    private static string? NormalizeContext(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string lower = raw.Trim().ToLowerInvariant();
        foreach (string c in ValidContexts)
        {
            if (c == lower)
                return c;
        }
        return null;
    }

    private static string MakeBondDailyKey(long farmerId, string relatedNpc, string targetNpc)
        => $"{farmerId}|{relatedNpc}|{targetNpc}";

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
                Utilities.NpcChatEcho.Add(speaker, speaker.displayName, line, SocialCircleChatColor);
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
