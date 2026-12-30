namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

public sealed class BanterTurnData
{
    public string Speaker { get; set; } = "A";
    public int Emote { get; set; } = 0;
    public string En { get; set; } = string.Empty;
    public string Es { get; set; } = string.Empty;
    public string? LocalText { get; set; }
}

public sealed class BanterConversationData
{
    public string Id { get; set; } = string.Empty;
    public bool ChildSafe { get; set; } = true;
    public string[]? Locations { get; set; }
    public string[]? Seasons { get; set; }
    public string[]? Weather { get; set; }
    /// <summary>The hours and places where it is true, with the words of <see cref="LineMoment"/>.</summary>
    public string? When { get; set; }
    public List<BanterTurnData> Turns { get; set; } = new();
}

public sealed class BanterPairData
{
    public string NpcA { get; set; } = string.Empty;
    public string NpcB { get; set; } = string.Empty;
    public List<BanterConversationData> Conversations { get; set; } = new();
}

public sealed class BanterGroupData
{
    public string NpcA { get; set; } = string.Empty;
    public string NpcB { get; set; } = string.Empty;
    public string NpcC { get; set; } = string.Empty;
    public List<BanterConversationData> Conversations { get; set; } = new();
}

public sealed class BanterPackFile
{
    public List<BanterPairData> Pairs { get; set; } = new();
    public Dictionary<string, List<BanterConversationData>> Pools { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<BanterGroupData> Groups { get; set; } = new();
    public Dictionary<string, List<BanterConversationData>> GroupPools { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<BanterConversationData>> WorkPools { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<BanterConversationData>> WorkGroupPools { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Living Town ("Pueblo Vivo") ambient conversation engine.
/// Pairs nearby town villagers and recruited companions organically using modular JSON packs,
/// shows multi-turn speech bubbles via tick-based progression (pausing cleanly in single-player menus),
/// echoes nearby banter to the chat box with Co-op sync, and records a 50-line diagnostic transcript.
/// </summary>
public sealed class AmbientTownBanterService
{
    public static AmbientTownBanterService Instance { get; } = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private sealed class PairBucket
    {
        public string NpcA { get; init; } = string.Empty;
        public string NpcB { get; init; } = string.Empty;
        public List<BanterConversationData> Conversations { get; } = new();
    }

    private sealed class GroupBucket
    {
        public string NpcA { get; init; } = string.Empty;
        public string NpcB { get; init; } = string.Empty;
        public string NpcC { get; init; } = string.Empty;
        public List<BanterConversationData> Conversations { get; } = new();
    }

    private sealed class ActiveBanterSession
    {
        public string ConversationId { get; init; } = string.Empty;
        public string LocationName { get; init; } = string.Empty;
        public string NpcAName { get; init; } = string.Empty;
        public string NpcBName { get; init; } = string.Empty;
        public string? NpcCName { get; init; }
        public bool IsGroupSession => !string.IsNullOrWhiteSpace(NpcCName);
        public bool IsCompanionChat { get; init; }
        public bool IsWorkBanter { get; init; }
        public bool IsTestSession { get; init; }
        public string WitnessFarmerName { get; init; } = string.Empty;
        public string? TaskALabel { get; init; }
        public string? TaskBLabel { get; init; }
        public string? LastSpeakerName { get; set; }
        public List<BanterTurnData> Turns { get; init; } = new();
        public int CurrentTurnIndex { get; set; }
        public ulong NextTurnTick { get; set; }
    }

    private const int RecentHistoryCapacity = 25;
    private const int TranscriptCapacity = 50;
    private const ulong PerNpcCooldownTicks = 90 * 60; // 90 seconds at 60 FPS
    private const ulong WorkPerNpcCooldownTicks = 45 * 60; // Friendly 45s cooldown for farm work banter
    private const ulong PerTrioCooldownTicks = 300 * 60; // 5 minutes per trio
    private const float TownPairMaxDistanceTiles = 5.5f;
    private const float GroupTrioMaxDistanceTiles = 8.0f;
    private const float CompanionPairMaxDistanceTiles = 6.5f;
    private const float FarmWorkOutdoorMaxDistanceTiles = 14.0f;
    private const float FarmWorkIndoorMaxDistanceTiles = 10.0f;
    private const float FarmerWitnessMaxDistanceTiles = 16.0f;
    private const float ChatEchoMaxDistanceTiles = 15.0f;
    private const float BreakAwayDistanceTiles = 15.0f;
    private const float WorkBreakAwayDistanceTiles = 18.0f;

    private readonly Dictionary<string, PairBucket> _pairBuckets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<BanterConversationData>> _pools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GroupBucket> _groupBuckets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<BanterConversationData>> _groupPools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<BanterConversationData>> _workPools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<BanterConversationData>> _workGroupPools = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ActiveBanterSession> _activeSessions = new();
    private readonly Dictionary<string, ulong> _npcLastSpokeTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _trioLastSpokeTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usedGroupScriptIdsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _recentConversationIds = new();
    private readonly List<string> _transcriptLog = new();

    private ulong _lastBanterStartedTick = 0;
    private ulong _lastUpdateTick = 0;

    public bool IsSveDetected { get; private set; }
    public int LoadedPairsCount => _pairBuckets.Count;
    public int LoadedPoolCount => _pools.Count;
    public int LoadedPoolConversationsCount => _pools.Values.Sum(v => v.Count);
    public int LoadedGroupsCount => _groupBuckets.Count;
    public int LoadedGroupPoolsCount => _groupPools.Count;
    public int LoadedWorkPoolCount => _workPools.Count;
    public int LoadedWorkConversationsCount => _workPools.Values.Sum(v => v.Count) + _workGroupPools.Values.Sum(v => v.Count);
    public int LoadedWorkGroupPoolsCount => _workGroupPools.Count;
    public int LoadedGroupConversationsCount { get; private set; }
    public int LoadedConversationsCount { get; private set; }
    public int LoadedTurnsCount { get; private set; }
    public int VanillaLoadedPairs { get; private set; }
    public int SveLoadedPairs { get; private set; }
    public int CustomLoadedPairs { get; private set; }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _pairBuckets.Clear();
        _pools.Clear();
        _groupBuckets.Clear();
        _groupPools.Clear();
        _workPools.Clear();
        _workGroupPools.Clear();
        ResetAll();

        LoadedConversationsCount = 0;
        LoadedGroupConversationsCount = 0;
        LoadedTurnsCount = 0;
        VanillaLoadedPairs = 0;
        SveLoadedPairs = 0;
        CustomLoadedPairs = 0;

        if (helper == null) return;

        // Load dedicated 3-NPC group town banter file if present
        string groupBanterPath = Path.Combine(helper.DirectoryPath, "assets", "group_town_banter.json");
        if (File.Exists(groupBanterPath))
        {
            LoadPackFile(groupBanterPath, monitor);
        }

        // Load dedicated farm/home work banter file if present
        string workBanterPath = Path.Combine(helper.DirectoryPath, "assets", "farm_work_banter.json");
        if (File.Exists(workBanterPath))
        {
            LoadPackFile(workBanterPath, monitor);
        }

        string banterDir = Path.Combine(helper.DirectoryPath, "assets", "banter");
        if (!Directory.Exists(banterDir))
        {
            monitor?.Log($"[LivingTownBanter] Directory not found: {banterDir}", LogLevel.Warn);
            return;
        }

        // 1. Always load vanilla_*.json packs
        foreach (string vanillaFile in Directory.GetFiles(banterDir, "vanilla_*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            VanillaLoadedPairs += LoadPackFile(vanillaFile, monitor);
        }

        // 2. SVE on-demand
        IsSveDetected = helper.ModRegistry.IsLoaded("FlashShifter.StardewValleyExpandedCP")
                     || helper.ModRegistry.IsLoaded("FlashShifter.SVECode");
        if (IsSveDetected)
        {
            foreach (string sveFile in Directory.GetFiles(banterDir, "sve_*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                SveLoadedPairs += LoadPackFile(sveFile, monitor);
            }
        }

        // 3. Custom packs (custom_*.json)
        try
        {
            foreach (string customFile in Directory.GetFiles(banterDir, "custom_*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                CustomLoadedPairs += LoadPackFile(customFile, monitor);
            }
        }
        catch (Exception ex)
        {
            monitor?.Log($"[LivingTownBanter] Could not enumerate custom banter packs: {ex.Message}", LogLevel.Trace);
        }

        monitor?.Log(
            $"[LivingTownBanter] Loaded {LoadedPairsCount} named pairs, {LoadedPoolCount} pools, {LoadedConversationsCount} conversations, {LoadedTurnsCount} turns " +
            $"(Vanilla={VanillaLoadedPairs}, SVE={SveLoadedPairs} [installed={IsSveDetected}], Custom={CustomLoadedPairs}).",
            LogLevel.Info);
    }

    private int LoadPackFile(string fullPath, IMonitor? monitor)
    {
        if (!File.Exists(fullPath)) return 0;

        try
        {
            string raw = File.ReadAllText(fullPath);
            var pack = JsonSerializer.Deserialize<BanterPackFile>(raw, JsonOpts);
            if (pack == null) return 0;

            int loadedPairs = 0;

            if (pack.Pairs != null)
            {
                foreach (var p in pack.Pairs)
                {
                    if (p == null || string.IsNullOrWhiteSpace(p.NpcA) || string.IsNullOrWhiteSpace(p.NpcB) || p.Conversations == null)
                        continue;

                    string pairKey = MakePairKey(p.NpcA, p.NpcB);
                    if (!_pairBuckets.TryGetValue(pairKey, out var bucket))
                    {
                        bucket = new PairBucket
                        {
                            NpcA = p.NpcA.Trim(),
                            NpcB = p.NpcB.Trim()
                        };
                        _pairBuckets[pairKey] = bucket;
                        loadedPairs++;
                    }

                    foreach (var convo in p.Conversations)
                    {
                        if (convo == null || convo.Turns == null || convo.Turns.Count == 0) continue;
                        if (string.IsNullOrWhiteSpace(convo.Id))
                            convo.Id = $"{pairKey}_{bucket.Conversations.Count + 1}";

                        // Remap speaker tags if pack appended entries under swapped order
                        bool swapped = !string.Equals(bucket.NpcA, p.NpcA.Trim(), StringComparison.OrdinalIgnoreCase);
                        if (swapped)
                        {
                            foreach (var t in convo.Turns)
                            {
                                t.Speaker = string.Equals(t.Speaker, "B", StringComparison.OrdinalIgnoreCase) ? "A" : "B";
                            }
                        }

                        bucket.Conversations.Add(convo);
                        LoadedConversationsCount++;
                        LoadedTurnsCount += convo.Turns.Count;
                    }
                }
            }

            if (pack.Pools != null)
            {
                foreach (var (poolName, convos) in pack.Pools)
                {
                    if (string.IsNullOrWhiteSpace(poolName) || convos == null) continue;
                    string cleanPool = poolName.Trim().ToLowerInvariant();
                    if (!_pools.TryGetValue(cleanPool, out var list))
                    {
                        list = new List<BanterConversationData>();
                        _pools[cleanPool] = list;
                    }

                    foreach (var convo in convos)
                    {
                        if (convo == null || convo.Turns == null || convo.Turns.Count == 0) continue;
                        if (string.IsNullOrWhiteSpace(convo.Id))
                            convo.Id = $"pool_{cleanPool}_{list.Count + 1}";

                        list.Add(convo);
                        LoadedConversationsCount++;
                        LoadedTurnsCount += convo.Turns.Count;
                    }
                }
            }

            if (pack.Groups != null)
            {
                foreach (var g in pack.Groups)
                {
                    if (g == null || string.IsNullOrWhiteSpace(g.NpcA) || string.IsNullOrWhiteSpace(g.NpcB) || string.IsNullOrWhiteSpace(g.NpcC) || g.Conversations == null)
                        continue;

                    string trioKey = MakeTrioKey(g.NpcA, g.NpcB, g.NpcC);
                    if (!_groupBuckets.TryGetValue(trioKey, out var bucket))
                    {
                        bucket = new GroupBucket
                        {
                            NpcA = g.NpcA.Trim(),
                            NpcB = g.NpcB.Trim(),
                            NpcC = g.NpcC.Trim()
                        };
                        _groupBuckets[trioKey] = bucket;
                    }

                    foreach (var convo in g.Conversations)
                    {
                        if (convo == null || convo.Turns == null || convo.Turns.Count < 2) continue;
                        if (string.IsNullOrWhiteSpace(convo.Id))
                            convo.Id = $"grp_{trioKey}_{bucket.Conversations.Count + 1}";

                        // Remap speaker tags if pack appended entries in a different A/B/C order
                        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["A"] = ResolveRoleTagInBucket(g.NpcA.Trim(), bucket),
                            ["B"] = ResolveRoleTagInBucket(g.NpcB.Trim(), bucket),
                            ["C"] = ResolveRoleTagInBucket(g.NpcC.Trim(), bucket)
                        };
                        foreach (var t in convo.Turns)
                        {
                            if (map.TryGetValue(t.Speaker.Trim(), out var mapped))
                                t.Speaker = mapped;
                        }

                        bucket.Conversations.Add(convo);
                        LoadedGroupConversationsCount++;
                        LoadedConversationsCount++;
                        LoadedTurnsCount += convo.Turns.Count;
                    }
                }
            }

            if (pack.GroupPools != null)
            {
                foreach (var (poolName, convos) in pack.GroupPools)
                {
                    if (string.IsNullOrWhiteSpace(poolName) || convos == null) continue;
                    string cleanPool = poolName.Trim().ToLowerInvariant();
                    if (!_groupPools.TryGetValue(cleanPool, out var list))
                    {
                        list = new List<BanterConversationData>();
                        _groupPools[cleanPool] = list;
                    }

                    foreach (var convo in convos)
                    {
                        if (convo == null || convo.Turns == null || convo.Turns.Count < 2) continue;
                        if (string.IsNullOrWhiteSpace(convo.Id))
                            convo.Id = $"gpool_{cleanPool}_{list.Count + 1}";

                        list.Add(convo);
                        LoadedGroupConversationsCount++;
                        LoadedConversationsCount++;
                        LoadedTurnsCount += convo.Turns.Count;
                    }
                }
            }

            if (pack.WorkPools != null)
            {
                foreach (var (poolName, convos) in pack.WorkPools)
                {
                    if (string.IsNullOrWhiteSpace(poolName) || convos == null) continue;
                    string cleanPool = poolName.Trim().ToLowerInvariant();
                    if (!_workPools.TryGetValue(cleanPool, out var list))
                    {
                        list = new List<BanterConversationData>();
                        _workPools[cleanPool] = list;
                    }

                    foreach (var convo in convos)
                    {
                        if (convo == null || convo.Turns == null || convo.Turns.Count < 2) continue;
                        if (string.IsNullOrWhiteSpace(convo.Id))
                            convo.Id = $"wpool_{cleanPool}_{list.Count + 1}";

                        list.Add(convo);
                        LoadedConversationsCount++;
                        LoadedTurnsCount += convo.Turns.Count;
                    }
                }
            }

            if (pack.WorkGroupPools != null)
            {
                foreach (var (poolName, convos) in pack.WorkGroupPools)
                {
                    if (string.IsNullOrWhiteSpace(poolName) || convos == null) continue;
                    string cleanPool = poolName.Trim().ToLowerInvariant();
                    if (!_workGroupPools.TryGetValue(cleanPool, out var list))
                    {
                        list = new List<BanterConversationData>();
                        _workGroupPools[cleanPool] = list;
                    }

                    foreach (var convo in convos)
                    {
                        if (convo == null || convo.Turns == null || convo.Turns.Count < 2) continue;
                        if (string.IsNullOrWhiteSpace(convo.Id))
                            convo.Id = $"wgpool_{cleanPool}_{list.Count + 1}";

                        list.Add(convo);
                        LoadedGroupConversationsCount++;
                        LoadedConversationsCount++;
                        LoadedTurnsCount += convo.Turns.Count;
                    }
                }
            }

            return loadedPairs;
        }
        catch (Exception ex)
        {
            monitor?.Log($"[LivingTownBanter] Failed to parse '{Path.GetFileName(fullPath)}': {ex.Message}", LogLevel.Warn);
            return 0;
        }
    }

    private readonly Dictionary<string, ulong> _lastStrollBanterTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private const ulong StrollBanterCooldownTicks = 2400UL; // ~40s between 3-turn stroll conversations per child

    public void ResetDaily()
    {
        _activeSessions.Clear();
        _npcLastSpokeTick.Clear();
        _trioLastSpokeTick.Clear();
        _usedGroupScriptIdsToday.Clear();
        _lastStrollBanterTickByChild.Clear();
        _lastBanterStartedTick = 0;
    }

    public void ResetAll()
    {
        ResetDaily();
        _recentConversationIds.Clear();
        _transcriptLog.Clear();
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg == null) return;
        bool allowTown = cfg.EnableAmbientTownConversations;
        bool allowCompanions = cfg.EnableOfflineGroupBanter;
        bool allowGroups = cfg.EnableGroupTownConversations;
        bool allowWork = allowTown || allowCompanions;
        if (!cfg.EnableMod || (!allowTown && !allowCompanions && !allowGroups && !allowWork))
        {
            _activeSessions.Clear();
            return;
        }
        _activeSessions.RemoveAll(s =>
            (s.IsWorkBanter && !allowWork)
            || (!s.IsWorkBanter && s.IsGroupSession && !allowGroups)
            || (!s.IsWorkBanter && !s.IsGroupSession && s.IsCompanionChat && !allowCompanions)
            || (!s.IsWorkBanter && !s.IsGroupSession && !s.IsCompanionChat && !allowTown)
            || (!cfg.EnableVillagerChildRecognition
                && (s.ConversationId.StartsWith("gc_villager_banter_", StringComparison.OrdinalIgnoreCase)
                    || s.ConversationId.StartsWith("gc_villager_stroll_", StringComparison.OrdinalIgnoreCase))));
    }

    public IReadOnlyList<string> GetRecentTranscript() => _transcriptLog.AsReadOnly();

    public bool IsNpcInActiveBanter(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return false;
        return _activeSessions.Any(s =>
            string.Equals(s.NpcAName, npcName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcName, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(s.NpcCName) && string.Equals(s.NpcCName, npcName, StringComparison.OrdinalIgnoreCase)));
    }

    public bool HasActiveSessionInLocation(string? locationName)
    {
        if (string.IsNullOrWhiteSpace(locationName)) return false;
        return _activeSessions.Any(s =>
            string.Equals(s.LocationName, locationName, StringComparison.OrdinalIgnoreCase));
    }

    public void RecordExternalTranscriptLine(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry)) return;
        _transcriptLog.Add(entry);
        while (_transcriptLog.Count > TranscriptCapacity)
            _transcriptLog.RemoveAt(0);
    }

    public void Update(ulong gameTick)
    {
        _lastUpdateTick = gameTick;
        if (!Context.IsWorldReady || Game1.paused) return;
        if (Game1.IsMultiplayer && !Context.IsMainPlayer) return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.QuietPhotoMode == true)
        {
            if (_activeSessions.Count > 0) _activeSessions.Clear();
            return;
        }

        CancelIfDisabled(ModEntry.Config);

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
        {
            if (_activeSessions.Count > 0)
                _activeSessions.Clear();
            return;
        }

        // 1. Advance active multi-turn banter sessions (tick-driven so singleplayer pause pauses them automatically)
        ProcessActiveSessions(gameTick);

        // 2. Scan nearby villagers & companions once per second (60 ticks)
        if (gameTick % 60 != 0) return;
        if (_activeSessions.Count >= 2) return;

        bool allowTown = ModEntry.Config?.EnableAmbientTownConversations != false;
        bool allowCompanions = ModEntry.Config?.EnableOfflineGroupBanter != false;
        bool allowGroups = ModEntry.Config?.EnableGroupTownConversations != false;
        if (!allowTown && !allowCompanions && !allowGroups) return;

        int cooldownSec = Math.Clamp(ModEntry.Config?.AmbientTownBanterCooldownSeconds ?? 25, 10, 90);
        if (_lastBanterStartedTick > 0 && gameTick < _lastBanterStartedTick + (ulong)(cooldownSec * 60))
            return;

        if ((allowTown || allowCompanions) && TryStartFarmWorkBanter(gameTick, allowGroups))
            return;

        TryStartAmbientBanterScan(gameTick, allowTown, allowCompanions, allowGroups);
    }

    private void ProcessActiveSessions(ulong gameTick)
    {
        for (int i = _activeSessions.Count - 1; i >= 0; i--)
        {
            var session = _activeSessions[i];

            var npcA = Game1.getCharacterFromName(session.NpcAName);
            var npcB = Game1.getCharacterFromName(session.NpcBName);
            var npcC = session.IsGroupSession ? Game1.getCharacterFromName(session.NpcCName!) : null;
            float maxBreakDist = session.IsWorkBanter ? WorkBreakAwayDistanceTiles : BreakAwayDistanceTiles;

            bool invalid = npcA?.currentLocation == null || npcB?.currentLocation == null
                || !string.Equals(npcA.currentLocation.NameOrUniqueName, session.LocationName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(npcB.currentLocation.NameOrUniqueName, session.LocationName, StringComparison.OrdinalIgnoreCase)
                || npcA.isSleeping.Value || npcB.isSleeping.Value
                || (!session.IsTestSession && Vector2.Distance(npcA.Tile, npcB.Tile) > maxBreakDist);

            if (!invalid && session.IsWorkBanter && !session.IsTestSession)
            {
                // For work banter: keep running through farm chores, only abort if ExternalTask/sleep/cave/scene starts
                if (!NpcActionExecutor.Instance.TryGetFarmWorkBanterRole(npcA!.Name, out _, out _, out _)
                    || !NpcActionExecutor.Instance.TryGetFarmWorkBanterRole(npcB!.Name, out _, out _, out _))
                {
                    invalid = true;
                }
            }

            if (!invalid && session.IsGroupSession)
            {
                if (npcC?.currentLocation == null
                    || !string.Equals(npcC.currentLocation.NameOrUniqueName, session.LocationName, StringComparison.OrdinalIgnoreCase)
                    || npcC.isSleeping.Value
                    || (!session.IsTestSession && (
                        Vector2.Distance(npcA!.Tile, npcC.Tile) > maxBreakDist
                        || Vector2.Distance(npcB!.Tile, npcC.Tile) > maxBreakDist)))
                {
                    invalid = true;
                }
                else if (!session.IsTestSession)
                {
                    if (session.IsWorkBanter)
                    {
                        if (!NpcActionExecutor.Instance.TryGetFarmWorkBanterRole(npcC.Name, out _, out _, out _))
                            invalid = true;
                    }
                    else if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npcA!.Name, out _)
                        || NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npcB!.Name, out _)
                        || NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npcC.Name, out _))
                    {
                        invalid = true;
                    }
                }
            }

            if (invalid)
            {
                _activeSessions.RemoveAt(i);
                continue;
            }

            if (gameTick < session.NextTurnTick) continue;

            if (session.CurrentTurnIndex >= session.Turns.Count)
            {
                _activeSessions.RemoveAt(i);
                continue;
            }

            var turn = session.Turns[session.CurrentTurnIndex];
            NPC speaker;
            NPC listener;
            NPC? secondListener = null;

            if (session.IsGroupSession && npcC != null)
            {
                speaker = ResolveGroupSpeaker(turn.Speaker, npcA!, npcB!, npcC);
                NPC? prevSpeaker = !string.IsNullOrWhiteSpace(session.LastSpeakerName)
                    ? Game1.getCharacterFromName(session.LastSpeakerName)
                    : null;

                if (speaker == npcA)
                {
                    listener = (prevSpeaker == npcC) ? npcC : npcB!;
                    secondListener = (listener == npcC) ? npcB : npcC;
                }
                else if (speaker == npcB)
                {
                    listener = (prevSpeaker == npcC) ? npcC : npcA!;
                    secondListener = (listener == npcC) ? npcA : npcC;
                }
                else
                {
                    listener = (prevSpeaker == npcB) ? npcB! : npcA!;
                    secondListener = (listener == npcB) ? npcA : npcB;
                }
            }
            else
            {
                bool speakerIsB = string.Equals(turn.Speaker, "B", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(turn.Speaker, npcB!.Name, StringComparison.OrdinalIgnoreCase);
                speaker = speakerIsB ? npcB! : npcA!;
                listener = speakerIsB ? npcA! : npcB!;
            }

            if (session.CurrentTurnIndex > 0 && BubbleBreathingDirector.HasActiveBubble(speaker))
            {
                session.NextTurnTick = gameTick + 60UL;
                continue;
            }

            NPC? handoffPrev = !string.IsNullOrWhiteSpace(session.LastSpeakerName)
                ? Game1.getCharacterFromName(session.LastSpeakerName)
                : listener;
            if (session.CurrentTurnIndex > 0 && handoffPrev != null && handoffPrev != speaker)
                ValleyBuddies.Bridge.TextAboveHeadPatches.ShortenBubbleForHandoff(handoffPrev);

            EmitTurn(session, speaker, listener, secondListener, npcA!, npcB!, npcC, turn, gameTick);
            session.LastSpeakerName = speaker.Name;
            session.CurrentTurnIndex++;

            if (session.CurrentTurnIndex >= session.Turns.Count)
            {
                _activeSessions.RemoveAt(i);
            }
            else
            {
                string currentRendered = RenderLocalizedLine(turn, Game1.player, npcA!, npcB!, npcC, session.WitnessFarmerName);
                // Smart spacing between turns: ~2.8s to ~4.2s at 60 FPS
                int delayTicks = Math.Clamp(155 + currentRendered.Length * 2, 168, 252);
                session.NextTurnTick = gameTick + (ulong)delayTicks;
            }
        }
    }

    private void TryStartAmbientBanterScan(ulong gameTick, bool allowTown, bool allowCompanions, bool allowGroups)
    {
        var farmers = GetOnlineFarmersSafe();
        if (farmers.Count == 0) return;

        var checkedLocations = new HashSet<GameLocation>();
        foreach (var farmer in farmers)
        {
            var loc = farmer.currentLocation;
            if (loc == null || loc.currentEvent != null) continue;
            if (loc.characters == null || loc.characters.Count < 2) continue;
            if (Saloon.SaloonAtmosphereService.Instance.ShouldClaimSaloon(loc)) continue;
            if (!checkedLocations.Add(loc)) continue;

            // Keep at most 1 active banter per location
            if (_activeSessions.Any(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
                continue;

            var candidates = CollectEligibleNpcsInLocation(loc, gameTick);
            if (candidates.Count < 2) continue;

            // Gather eligible 3-NPC trios when group conversations are enabled
            var validTrios = new List<(NPC NpcA, NPC NpcB, NPC NpcC, bool HasNamedTrio, string WitnessName, int PriorityScore)>();
            if (allowGroups && candidates.Count >= 3)
            {
                for (int i = 0; i < candidates.Count - 2; i++)
                {
                    for (int j = i + 1; j < candidates.Count - 1; j++)
                    {
                        if (Vector2.Distance(candidates[i].Npc.Tile, candidates[j].Npc.Tile) > GroupTrioMaxDistanceTiles)
                            continue;
                        for (int k = j + 1; k < candidates.Count; k++)
                        {
                            var a = candidates[i].Npc;
                            var b = candidates[j].Npc;
                            var c = candidates[k].Npc;
                            if (Vector2.Distance(a.Tile, c.Tile) > GroupTrioMaxDistanceTiles
                                || Vector2.Distance(b.Tile, c.Tile) > GroupTrioMaxDistanceTiles)
                                continue;

                            string trioKey = MakeTrioKey(a.Name, b.Name, c.Name);
                            if (_trioLastSpokeTick.TryGetValue(trioKey, out ulong lastTrio) && gameTick < lastTrio + PerTrioCooldownTicks)
                                continue;

                            Vector2 centroid = (a.Tile + b.Tile + c.Tile) / 3f;
                            Farmer? witness = farmers.FirstOrDefault(f =>
                                f.currentLocation == loc && Vector2.Distance(f.Tile, centroid) <= FarmerWitnessMaxDistanceTiles);
                            if (witness == null)
                                continue;

                            bool hasNamedTrio = _groupBuckets.ContainsKey(trioKey);
                            int score = hasNamedTrio ? 30 : 12;
                            validTrios.Add((a, b, c, hasNamedTrio, witness.displayName ?? witness.Name ?? "Farmer", score));
                        }
                    }
                }
            }

            // Score and gather valid pairs in this map
            var validPairs = new List<(NPC NpcA, NPC NpcB, bool IsCompanionChat, bool HasNamedPair, string WitnessName, int PriorityScore)>();
            if (allowTown || allowCompanions)
            {
                for (int i = 0; i < candidates.Count - 1; i++)
                {
                    for (int j = i + 1; j < candidates.Count; j++)
                    {
                        var candA = candidates[i];
                        var candB = candidates[j];

                        bool isCompanionChat = candA.IsManagedCompanion && candB.IsManagedCompanion;
                        if (isCompanionChat && !allowCompanions) continue;
                        if (!isCompanionChat && !allowTown) continue;

                        bool isSiblingPair = IsSiblingPair(candA.Npc, candB.Npc, out _, out _);
                        bool isChildSpousePair = !isSiblingPair && IsChildSpousePair(candA.Npc, candB.Npc, out _, out _, out _);
                        bool isVillagerChildPair = !isSiblingPair && !isChildSpousePair
                            && ModEntry.Config?.EnableVillagerChildRecognition != false
                            && IsVillagerGrownChildPair(candA.Npc, candB.Npc);

                        float maxPairDist = isCompanionChat
                            ? CompanionPairMaxDistanceTiles
                            : (isChildSpousePair ? 8.5f : (isVillagerChildPair ? 7.0f : TownPairMaxDistanceTiles));
                        if (Vector2.Distance(candA.Npc.Tile, candB.Npc.Tile) > maxPairDist)
                            continue;

                        Vector2 midpoint = (candA.Npc.Tile + candB.Npc.Tile) * 0.5f;
                        Farmer? witness = farmers.FirstOrDefault(f =>
                            f.currentLocation == loc && Vector2.Distance(f.Tile, midpoint) <= FarmerWitnessMaxDistanceTiles);
                        if (witness == null)
                            continue;

                        bool hasNamedPair = _pairBuckets.ContainsKey(MakePairKey(candA.Npc.Name, candB.Npc.Name));
                        int score = (isCompanionChat ? 20 : 10)
                            + (hasNamedPair ? 15 : 0)
                            + (isChildSpousePair ? 38 : 0)
                            + (isSiblingPair ? 30 : 0)
                            + (isVillagerChildPair ? 22 : 0);
                        validPairs.Add((candA.Npc, candB.Npc, isCompanionChat, hasNamedPair || isChildSpousePair || isSiblingPair || isVillagerChildPair, witness.displayName ?? witness.Name ?? "Farmer", score));
                    }
                }
            }

            if (validTrios.Count == 0 && validPairs.Count == 0) continue;

            // ~35% weight to 3-person group chat when both trios and pairs are available
            bool preferGroup = validTrios.Count > 0 && (validPairs.Count == 0 || Game1.random.NextDouble() < 0.35);
            if (preferGroup)
            {
                int topTrioScore = validTrios.Max(t => t.PriorityScore);
                var topTrios = validTrios.Where(t => t.PriorityScore >= topTrioScore - 5).ToList();
                var chosenTrio = topTrios[Game1.random.Next(topTrios.Count)];

                if (BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, chosenTrio.NpcA, gameTick)
                    && !BubbleBreathingDirector.HasActiveBubble(chosenTrio.NpcB)
                    && !BubbleBreathingDirector.HasActiveBubble(chosenTrio.NpcC))
                {
                    if (Game1.random.NextDouble() > 0.70)
                    {
                        _lastBanterStartedTick = gameTick;
                        return;
                    }

                    if (StartGroupBanterInternal(chosenTrio.NpcA, chosenTrio.NpcB, chosenTrio.NpcC, loc, chosenTrio.WitnessName, gameTick))
                    {
                        return;
                    }
                }
            }

            if (validPairs.Count == 0) continue;

            int topScore = validPairs.Max(v => v.PriorityScore);
            var topTier = validPairs.Where(v => v.PriorityScore >= topScore - 5).ToList();
            var chosen = topTier[Game1.random.Next(topTier.Count)];

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, chosen.NpcA, gameTick)
                || BubbleBreathingDirector.HasActiveBubble(chosen.NpcB))
            {
                continue;
            }

            // Reducción orgánica de frecuencia (~30% menos) para respetar pausas naturales del pueblo
            if (Game1.random.NextDouble() > 0.70)
            {
                _lastBanterStartedTick = gameTick;
                return;
            }

            if (StartBanterInternal(chosen.NpcA, chosen.NpcB, loc, chosen.IsCompanionChat, chosen.WitnessName, gameTick))
            {
                return;
            }
        }
    }

    private List<(NPC Npc, bool IsManagedCompanion)> CollectEligibleNpcsInLocation(GameLocation loc, ulong gameTick)
    {
        var list = new List<(NPC, bool)>();
        if (loc.characters == null) return list;
        if (UmbraPreDawnGate.IsSuppressedLocation(loc)) return list;

        foreach (var ch in loc.characters)
        {
            if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value)
                continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(ch))
                continue;

            if (_activeSessions.Any(s =>
                string.Equals(s.NpcAName, ch.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.NpcBName, ch.Name, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(s.NpcCName) && string.Equals(s.NpcCName, ch.Name, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }

            if (_npcLastSpokeTick.TryGetValue(ch.Name, out ulong lastSpoke) && gameTick < lastSpoke + PerNpcCooldownTicks)
                continue;

            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(ch.Name))
                continue;

            if (LivingEventManager.Instance.IsNpcWalkingInApproach(ch.Name))
                continue;

            if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(ch.Name))
                continue;

            if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(ch.Name))
                continue;

            if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(ch.Name))
                continue;

            if (LivingTownPerformancesService.Instance.IsNpcPerforming(ch.Name))
                continue;

            if (ValleyGossipService.Instance.IsNpcInActiveGossip(ch.Name))
                continue;

            if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(ch.Name))
                continue;

            if (GrownChildren.GrownChildSiblingService.Instance.IsNpcInActiveSiblingPlay(ch.Name))
                continue;

            if (GrownChildren.GrownChildFamilyBondService.Instance.IsNpcInActiveBondWalk(ch.Name))
                continue;

            if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(ch.Name, out bool isManagedCompanion))
                continue;

            if (NpcActionExecutor.Instance.IsNpcDismissingOrReturning(ch.Name))
                continue;

            list.Add((ch, isManagedCompanion));
        }

        return list;
    }

    private bool StartBanterInternal(
        NPC npc1,
        NPC npc2,
        GameLocation loc,
        bool isCompanionChat,
        string witnessName,
        ulong gameTick,
        bool isTestSession = false)
    {
        bool involvesChild = IsChildNpc(npc1) || IsChildNpc(npc2);
        string pairKey = MakePairKey(npc1.Name, npc2.Name);

        NPC orderedA = npc1;
        NPC orderedB = npc2;
        BanterConversationData? selectedConvo = null;

        // 00. Dedicated Sibling <-> Sibling Banter (8 warm 3-turn conversations when 2 grown children chat!)
        if (ModEntry.Config?.EnableGrownChildSiblingLife != false
            && TryBuildSiblingBanter(npc1, npc2, out var sibA, out var sibB, out var sibConvo)
            && sibConvo != null)
        {
            orderedA = sibA;
            orderedB = sibB;
            selectedConvo = sibConvo;
        }
        // 0. Exclusive Family Banter when a grown child chats with their parent's spouse (e.g. Child <-> Spouse)
        // NEVER fall back to generic neighbor pools where the spouse treats their own child like a polite stranger!
        else if (TryBuildChildSpouseFamilyBanter(npc1, npc2, out var famChild, out var famSpouse, out var famConvo) && famConvo != null)
        {
            orderedA = famChild;
            orderedB = famSpouse;
            selectedConvo = famConvo;
        }
        // 0a. Dedicated Courtship / Newlywed Banter when a grown child chats with their valley/mod partner!
        else if (ModEntry.Config?.EnableGrownChildMarriage != false
            && TryBuildChildPartnerBanter(npc1, npc2, out var cpChild, out var cpPartner, out var cpConvo)
            && cpConvo != null)
        {
            orderedA = cpChild;
            orderedB = cpPartner;
            selectedConvo = cpConvo;
        }
        // 0b. Dedicated Villager <-> Grown Child Recognition Banter (75% priority, 100% in QA)
        // Works dynamically with ALL vanilla, SVE, and custom adult villagers!
        else if (ModEntry.Config?.EnableVillagerChildRecognition != false
            && TryBuildVillagerChildRecognitionBanter(npc1, npc2, isTestSession, out var recVillager, out var recChild, out var recConvo)
            && recConvo != null)
        {
            orderedA = recVillager;
            orderedB = recChild;
            selectedConvo = recConvo;
        }

        // 1. Named pair match first (preserving exact A / B speaker binding y priorizando contexto específico!)
        if (selectedConvo == null && _pairBuckets.TryGetValue(pairKey, out var bucket))
        {
            var eligibleNamed = bucket.Conversations
                .Where(c => c.Turns.Count >= 2 && (!involvesChild || c.ChildSafe) && MatchesBanterContext(c, loc))
                .ToList();

            var contextualNamed = eligibleNamed.Where(HasBanterContextFilter).ToList();
            if (contextualNamed.Count > 0)
            {
                selectedConvo = PickNonRecentConversation(contextualNamed);
            }
            selectedConvo ??= PickNonRecentConversation(eligibleNamed);

            if (selectedConvo != null)
            {
                if (string.Equals(npc2.Name, bucket.NpcA, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(npc1.Name, bucket.NpcB, StringComparison.OrdinalIgnoreCase))
                {
                    orderedA = npc2;
                    orderedB = npc1;
                }
            }
        }

        // 2. Fallback to rich contextual pools
        if (selectedConvo == null)
        {
            selectedConvo = PickContextualPoolConversation(orderedA, orderedB, loc, involvesChild);
        }

        if (selectedConvo == null || selectedConvo.Turns.Count < 2)
            return false;

        RecordRecentConversation(selectedConvo.Id);
        _lastBanterStartedTick = gameTick;
        _npcLastSpokeTick[orderedA.Name] = gameTick;
        _npcLastSpokeTick[orderedB.Name] = gameTick;

        var session = new ActiveBanterSession
        {
            ConversationId = selectedConvo.Id,
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            NpcAName = orderedA.Name,
            NpcBName = orderedB.Name,
            IsCompanionChat = isCompanionChat,
            IsTestSession = isTestSession,
            WitnessFarmerName = witnessName,
            Turns = selectedConvo.Turns,
            CurrentTurnIndex = 0,
            NextTurnTick = gameTick
        };

        _activeSessions.Add(session);
        // Immediately fire turn 0 right now on the start tick
        ProcessActiveSessions(gameTick);
        return true;
    }

    private bool StartGroupBanterInternal(
        NPC npc1,
        NPC npc2,
        NPC npc3,
        GameLocation loc,
        string witnessName,
        ulong gameTick,
        bool isTestSession = false)
    {
        bool involvesChild = IsChildNpc(npc1) || IsChildNpc(npc2) || IsChildNpc(npc3);
        string trioKey = MakeTrioKey(npc1.Name, npc2.Name, npc3.Name);

        NPC orderedA = npc1;
        NPC orderedB = npc2;
        NPC orderedC = npc3;
        BanterConversationData? selectedConvo = null;

        // 1. Named trio match first (binding A/B/C to exact bucket order)
        if (_groupBuckets.TryGetValue(trioKey, out var bucket))
        {
            var eligibleNamed = bucket.Conversations
                .Where(c => c.Turns.Count >= 2
                    && (!involvesChild || c.ChildSafe)
                    && (isTestSession || !_usedGroupScriptIdsToday.Contains(c.Id))
                    && MatchesBanterContext(c, loc))
                .ToList();

            var contextualNamed = eligibleNamed.Where(HasBanterContextFilter).ToList();
            if (contextualNamed.Count > 0)
                selectedConvo = PickNonRecentConversation(contextualNamed);
            selectedConvo ??= PickNonRecentConversation(eligibleNamed);

            if (selectedConvo != null)
            {
                var allThree = new[] { npc1, npc2, npc3 };
                orderedA = allThree.FirstOrDefault(n => string.Equals(n.Name, bucket.NpcA, StringComparison.OrdinalIgnoreCase)) ?? npc1;
                orderedB = allThree.FirstOrDefault(n => string.Equals(n.Name, bucket.NpcB, StringComparison.OrdinalIgnoreCase)) ?? npc2;
                orderedC = allThree.FirstOrDefault(n => string.Equals(n.Name, bucket.NpcC, StringComparison.OrdinalIgnoreCase)) ?? npc3;
            }
        }

        // 2. Fallback to universal 3-NPC contextual templates (works for any Vanilla/SVE/Custom trio)
        if (selectedConvo == null)
        {
            selectedConvo = PickContextualGroupPoolConversation(loc, involvesChild, isTestSession);
        }

        if (selectedConvo == null || selectedConvo.Turns.Count < 2)
            return false;

        RecordRecentConversation(selectedConvo.Id);
        if (!isTestSession)
        {
            _usedGroupScriptIdsToday.Add(selectedConvo.Id);
            _trioLastSpokeTick[trioKey] = gameTick;
        }
        _lastBanterStartedTick = gameTick;
        _npcLastSpokeTick[orderedA.Name] = gameTick;
        _npcLastSpokeTick[orderedB.Name] = gameTick;
        _npcLastSpokeTick[orderedC.Name] = gameTick;

        var session = new ActiveBanterSession
        {
            ConversationId = selectedConvo.Id,
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            NpcAName = orderedA.Name,
            NpcBName = orderedB.Name,
            NpcCName = orderedC.Name,
            IsCompanionChat = false,
            IsTestSession = isTestSession,
            WitnessFarmerName = witnessName,
            Turns = selectedConvo.Turns,
            CurrentTurnIndex = 0,
            NextTurnTick = gameTick
        };

        _activeSessions.Add(session);
        ProcessActiveSessions(gameTick);
        return true;
    }

    private BanterConversationData? PickContextualGroupPoolConversation(GameLocation loc, bool involvesChild, bool isTestSession)
    {
        var candidatePools = new List<string>();
        string locName = loc.NameOrUniqueName ?? string.Empty;

        if (!involvesChild && (locName.Equals("Saloon", StringComparison.OrdinalIgnoreCase) || locName.Contains("Saloon", StringComparison.OrdinalIgnoreCase)))
            candidatePools.Add("saloon");
        if (loc is Beach || locName.Contains("Beach", StringComparison.OrdinalIgnoreCase) || LocationClimateHelper.IsTropicalOrIsland(loc))
            candidatePools.Add("beach");
        if (LocationClimateHelper.IsRainingEffectively(loc) || LocationClimateHelper.IsLightningEffectively(loc))
            candidatePools.Add("rain");
        if (Game1.timeOfDay < 1200)
            candidatePools.Add("morning");
        if (Game1.timeOfDay >= 1730)
            candidatePools.Add("evening");
        if (locName.Equals("Town", StringComparison.OrdinalIgnoreCase) || locName.Contains("Village", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add("town");

        // Fallback order across all universal group pools
        foreach (string key in _groupPools.Keys)
        {
            if (!candidatePools.Contains(key, StringComparer.OrdinalIgnoreCase))
                candidatePools.Add(key);
        }

        foreach (string poolKey in candidatePools)
        {
            if (!_groupPools.TryGetValue(poolKey, out var list) || list.Count == 0)
                continue;
            var eligible = list
                .Where(c => c.Turns.Count >= 2
                    && (!involvesChild || c.ChildSafe)
                    && (isTestSession || !_usedGroupScriptIdsToday.Contains(c.Id))
                    && MatchesBanterContext(c, loc))
                .ToList();
            if (eligible.Count > 0)
                return PickNonRecentConversation(eligible);
        }

        // If all group scripts were used today, allow non-recent replay
        foreach (string poolKey in candidatePools)
        {
            if (!_groupPools.TryGetValue(poolKey, out var list) || list.Count == 0)
                continue;
            var eligible = list.Where(c => c.Turns.Count >= 2 && (!involvesChild || c.ChildSafe)).ToList();
            if (eligible.Count > 0)
                return PickNonRecentConversation(eligible);
        }

        return null;
    }

    private static NPC ResolveGroupSpeaker(string? speakerTag, NPC npcA, NPC npcB, NPC npcC)
    {
        string tag = (speakerTag ?? "A").Trim();
        if (string.Equals(tag, "B", StringComparison.OrdinalIgnoreCase) || string.Equals(tag, npcB.Name, StringComparison.OrdinalIgnoreCase))
            return npcB;
        if (string.Equals(tag, "C", StringComparison.OrdinalIgnoreCase) || string.Equals(tag, npcC.Name, StringComparison.OrdinalIgnoreCase))
            return npcC;
        return npcA;
    }

    private BanterConversationData? PickContextualPoolConversation(NPC npcA, NPC npcB, GameLocation loc, bool involvesChild)
    {
        var candidatePools = new List<(string PoolName, int Weight)>();
        string locName = loc.NameOrUniqueName ?? string.Empty;

        if (loc is MineShaft || loc is VolcanoDungeon || locName.Contains("UndergroundMine", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("caves", 6));
        if (!involvesChild && (locName.Equals("Saloon", StringComparison.OrdinalIgnoreCase) || locName.Contains("Saloon", StringComparison.OrdinalIgnoreCase)))
            candidatePools.Add(("saloon", 6));
        if (locName.Contains("JojaMart", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("jojamart", 6));
        if (locName.Contains("Hospital", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("hospital", 6));
        if (locName.Equals("Blacksmith", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("blacksmith", 6));
        if (locName.Equals("ScienceHouse", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("sciencehouse", 6));
        if (locName.Equals("ArchaeologyHouse", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("museum", 5));
        if (locName.Equals("SeedShop", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("seedshop", 5));
        if (LocationClimateHelper.IsTropicalOrIsland(loc))
            candidatePools.Add(("island", 6));
        if (LocationClimateHelper.IsDesertOrArid(loc))
            candidatePools.Add(("desert", 6));
        if (loc is Beach || locName.Contains("Beach", StringComparison.OrdinalIgnoreCase) || LocationClimateHelper.IsTropicalOrIsland(loc))
            candidatePools.Add(("beach", 5));
        if (loc is Forest || locName.Equals("Woods", StringComparison.OrdinalIgnoreCase) || locName.Equals("Forest", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("forest", 5));
        if (locName.Equals("Mountain", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("mountain", 5));
        if (loc is Farm || loc.IsGreenhouse || locName.Contains("Greenhouse", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("farm", 5));
        if (locName.Equals("Town", StringComparison.OrdinalIgnoreCase) || locName.Contains("Village", StringComparison.OrdinalIgnoreCase))
            candidatePools.Add(("town", 5));

        if (LocationClimateHelper.IsSnowingEffectively(loc))
            candidatePools.Add(("snow", 4));
        else if (LocationClimateHelper.IsLightningEffectively(loc))
        {
            candidatePools.Add(("storm", 5));
            candidatePools.Add(("rain", 3));
        }
        else if (LocationClimateHelper.IsRainingEffectively(loc))
            candidatePools.Add(("rain", 4));

        if (Game1.timeOfDay >= 1800)
            candidatePools.Add(("evening", 3));

        string seasonKey = LocationClimateHelper.GetEffectiveSeasonKey(loc);
        if (_pools.ContainsKey(seasonKey))
            candidatePools.Add((seasonKey, 3));

        bool involvesPlayerChild = GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(npcA)
            || GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(npcB);
        if (!involvesPlayerChild && Game1.player != null && (Game1.player.getFriendshipHeartLevelForNPC(npcA.Name) >= 2 || Game1.player.getFriendshipHeartLevelForNPC(npcB.Name) >= 2))
            candidatePools.Add(("farmer_gossip", 2));

        candidatePools.Add(("general", 2));

        var available = candidatePools
            .Where(c => _pools.TryGetValue(c.PoolName, out var list)
                && list.Any(x => (!involvesChild || x.ChildSafe) && MatchesBanterContext(x, loc)))
            .ToList();

        if (available.Count == 0) return null;

        int totalWeight = available.Sum(a => a.Weight);
        int roll = Game1.random.Next(totalWeight);
        int running = 0;
        string chosenPool = available[0].PoolName;
        foreach (var item in available)
        {
            running += item.Weight;
            if (roll < running)
            {
                chosenPool = item.PoolName;
                break;
            }
        }

        var poolList = _pools[chosenPool]
            .Where(c => (!involvesChild || c.ChildSafe) && MatchesBanterContext(c, loc))
            .ToList();

        return PickNonRecentConversation(poolList);
    }

    private static bool HasBanterContextFilter(BanterConversationData convo)
        => (convo.Locations != null && convo.Locations.Length > 0)
            || (convo.Seasons != null && convo.Seasons.Length > 0)
            || (convo.Weather != null && convo.Weather.Length > 0);

    private static bool MatchesBanterContext(BanterConversationData convo, GameLocation loc)
    {
        if (!string.IsNullOrEmpty(convo.When) && !LineMoment.IsNow(convo.When, null, loc)) return false;

        if (convo.Locations != null && convo.Locations.Length > 0)
        {
            string locName = loc.Name ?? string.Empty;
            string locUnique = loc.NameOrUniqueName ?? string.Empty;
            bool locMatched = convo.Locations.Any(req =>
                !string.IsNullOrWhiteSpace(req)
                && (string.Equals(locName, req, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(locUnique, req, StringComparison.OrdinalIgnoreCase)
                    || locName.Contains(req, StringComparison.OrdinalIgnoreCase)));
            if (!locMatched) return false;
        }

        if (convo.Seasons != null && convo.Seasons.Length > 0)
        {
            string curSeason = LocationClimateHelper.GetEffectiveSeasonKey(loc);
            if (!convo.Seasons.Any(s => string.Equals(s, curSeason, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        if (convo.Weather != null && convo.Weather.Length > 0)
        {
            bool greenRain = loc.IsOutdoors && !LocationClimateHelper.IsDesertOrArid(loc) && !loc.IsGreenhouse && loc.InValleyContext() && Game1.isGreenRain;
            bool storm = LocationClimateHelper.IsLightningEffectively(loc);
            bool snow = LocationClimateHelper.IsSnowingEffectively(loc);
            bool rain = LocationClimateHelper.IsRainingEffectively(loc);
            bool sun = !greenRain && !storm && !snow && !rain;

            bool weatherMatched = convo.Weather.Any(w => w.ToLowerInvariant() switch
            {
                "green_rain" => greenRain,
                "storm" => storm,
                "snow" => snow,
                "rain" => rain || storm,
                "sun" or "clear" => sun,
                _ => false
            });
            if (!weatherMatched) return false;
        }

        return true;
    }

    private BanterConversationData? PickNonRecentConversation(List<BanterConversationData> candidates)
    {
        if (candidates == null || candidates.Count == 0) return null;
        var fresh = candidates.Where(c => !_recentConversationIds.Contains(c.Id)).ToList();
        var pool = fresh.Count > 0 ? fresh : candidates;
        return pool[Game1.random.Next(pool.Count)];
    }

    private void RecordRecentConversation(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        _recentConversationIds.Enqueue(id);
        while (_recentConversationIds.Count > RecentHistoryCapacity)
            _recentConversationIds.Dequeue();
    }

    private void EmitTurn(ActiveBanterSession session, NPC speaker, NPC listener, NPC? secondListener, NPC npcA, NPC npcB, NPC? npcC, BanterTurnData turn, ulong gameTick)
    {
        if (speaker?.currentLocation == null) return;

        // Critical rule: during Farm Work Banter NEVER turn, halt, or interrupt animations/movement
        if (!session.IsWorkBanter)
        {
            if (!speaker.isMoving() && speaker.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(speaker, speaker.currentLocation))
            {
                if (secondListener != null)
                {
                    Vector2 targetPos = (listener.Position + secondListener.Position) * 0.5f;
                    speaker.faceGeneralDirection(targetPos);
                }
                else
                {
                    speaker.faceGeneralDirection(listener.Position);
                }
            }

            // Gently face idle listeners toward the current speaker during 3-NPC group chats
            if (secondListener != null)
            {
                if (!listener.isMoving() && listener.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(listener, listener.currentLocation))
                    listener.faceGeneralDirection(speaker.Position);
                if (!secondListener.isMoving() && secondListener.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(secondListener, secondListener.currentLocation))
                    secondListener.faceGeneralDirection(speaker.Position);
            }
        }

        if (turn.Emote > 0)
            speaker.doEmote(turn.Emote);

        string activeLang = ValleyBuddies.Utilities.I18n.GetActiveLanguageCode();
        string enRendered = RenderSpecificLanguage(turn.En, speaker, Game1.player, npcA, npcB, npcC, session.WitnessFarmerName, "en", session.TaskALabel, session.TaskBLabel);
        string esRendered = RenderSpecificLanguage(turn.Es, speaker, Game1.player, npcA, npcB, npcC, session.WitnessFarmerName, "es", session.TaskALabel, session.TaskBLabel);
        string rawLocal = !string.IsNullOrWhiteSpace(turn.LocalText)
            ? turn.LocalText
            : ValleyBuddies.Utilities.AssetLocalizationService.Resolve(turn.En, turn.Es);
        string localText = RenderSpecificLanguage(rawLocal, speaker, Game1.player, npcA, npcB, npcC, session.WitnessFarmerName, activeLang, session.TaskALabel, session.TaskBLabel);

        if (string.IsNullOrWhiteSpace(localText)) return;

        int durationMs = Math.Clamp(2200 + localText.Length * 45, 2800, 5600);
        speaker.showTextAboveHead(localText, duration: durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(speaker.currentLocation, speaker, gameTick, durationMs);

        // Append transcript line (keep max 50 lines)
        string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
        string logEntry = $"[{stamp} @ {session.LocationName}] {speaker.displayName}: {localText}";
        _transcriptLog.Add(logEntry);
        while (_transcriptLog.Count > TranscriptCapacity)
            _transcriptLog.RemoveAt(0);

        var chatTokens = BuildBanterTokens(speaker, Game1.player, npcA, npcB, npcC, session.WitnessFarmerName, activeLang, session.TaskALabel, session.TaskBLabel);

        // Chat echo for nearby farmers (<= 15 tiles)
        var onlineFarmers = GetOnlineFarmersSafe();
        foreach (var farmer in onlineFarmers)
        {
            if (farmer?.currentLocation == null) continue;
            if (!string.Equals(farmer.currentLocation.NameOrUniqueName, session.LocationName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Vector2.Distance(farmer.Tile, speaker.Tile) > ChatEchoMaxDistanceTiles)
                continue;

            if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            {
                if (ModEntry.Config?.EchoNpcConversationsToChat != false && !string.Equals(ModEntry.Config?.BubbleDisplayMode, "OverheadOnly", StringComparison.OrdinalIgnoreCase))
                {
                    Color color = session.IsCompanionChat
                        ? new Color(195, 235, 255)
                        : new Color(235, 225, 195);
                    Utilities.NpcChatEcho.Add(speaker, speaker.displayName, localText, color);
                }
            }
            else if (Game1.IsMultiplayer)
            {
                ModEntry.MultiplayerSync?.SendBanterChatEcho(
                    farmer.UniqueMultiplayerID,
                    speaker,
                    localText,
                    enRendered,
                    esRendered,
                    session.IsCompanionChat,
                    enTemplate: turn.En,
                    esTemplate: turn.Es,
                    chatTokens: chatTokens);
            }
        }
    }

    private static string RenderLocalizedLine(BanterTurnData turn, Farmer? viewer, NPC npcA, NPC npcB, NPC? npcC, string fallbackFarmerName)
    {
        string activeLang = ValleyBuddies.Utilities.I18n.GetActiveLanguageCode();
        string raw = !string.IsNullOrWhiteSpace(turn.LocalText)
            ? turn.LocalText
            : ValleyBuddies.Utilities.AssetLocalizationService.Resolve(turn.En, turn.Es);
        return RenderSpecificLanguage(raw, npcA, viewer, npcA, npcB, npcC, fallbackFarmerName, activeLang);
    }

    private static BanterTurnData BuildLocalizedI18nTurn(string speaker, string i18nKey, object tokens, int emote)
    {
        return new BanterTurnData
        {
            Speaker = speaker,
            En = Utilities.I18n.GetForLanguage("en", i18nKey, tokens),
            Es = Utilities.I18n.GetForLanguage("es", i18nKey, tokens),
            LocalText = Utilities.I18n.Get(i18nKey, tokens),
            Emote = emote
        };
    }

    private static Dictionary<string, string> BuildBanterTokens(NPC speaker, Farmer? viewer, NPC npcA, NPC npcB, NPC? npcC, string fallbackFarmerName, string langCode, string? taskA = null, string? taskB = null)
    {
        // v9.0.2: token fallbacks resolved through i18n (11 languages) instead of EN/ES/ZH-only literals
        string farmerName = GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(speaker)
            ? GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(speaker, viewer)
            : (!string.IsNullOrWhiteSpace(fallbackFarmerName)
                ? fallbackFarmerName
                : (viewer?.displayName ?? viewer?.Name ?? Utilities.AssetLocalizationService.GetFarmerFallback(langCode)));

        string rawFarm = viewer?.farmName?.Value ?? Game1.player?.farmName?.Value ?? string.Empty;
        string farmLabel = Utilities.AssetLocalizationService.FormatFarmLabel(rawFarm, langCode);
        string choresFallback = (taskA == null || taskB == null)
            ? Utilities.AssetLocalizationService.GetChoresFallback(langCode)
            : string.Empty;

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["{npcA}"] = npcA.displayName ?? npcA.Name,
            ["{npcB}"] = npcB.displayName ?? npcB.Name,
            ["{npcC}"] = npcC != null ? (npcC.displayName ?? npcC.Name) : string.Empty,
            ["{speaker}"] = speaker.displayName ?? speaker.Name,
            ["{farmer}"] = farmerName,
            ["{farm}"] = farmLabel,
            ["{taskA}"] = taskA ?? choresFallback,
            ["{taskB}"] = taskB ?? choresFallback
        };
    }

    private static string RenderSpecificLanguage(string? template, NPC speaker, Farmer? viewer, NPC npcA, NPC npcB, NPC? npcC, string fallbackFarmerName, string langCode, string? taskA = null, string? taskB = null)
    {
        if (string.IsNullOrWhiteSpace(template)) return string.Empty;

        var tokens = BuildBanterTokens(speaker, viewer, npcA, npcB, npcC, fallbackFarmerName, langCode, taskA, taskB);
        string rendered = template;
        foreach (var (key, val) in tokens)
        {
            rendered = Utilities.AssetLocalizationService.PutToken(rendered, key, val);
        }
        return rendered;
    }

    public bool TryTriggerTestBanter(string? npcAName, string? npcBName, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded game world to test ambient town banter.";
            return false;
        }
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            report = "Ambient banter generation runs on the multiplayer host.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        NPC? npcA = !string.IsNullOrWhiteSpace(npcAName) ? Game1.getCharacterFromName(npcAName) : null;
        NPC? npcB = !string.IsNullOrWhiteSpace(npcBName) ? Game1.getCharacterFromName(npcBName) : null;

        if (npcA == null || npcB == null)
        {
            var localVillagers = new List<NPC>();
            foreach (var c in loc.characters)
            {
                if (c != null && c.IsVillager && !c.IsInvisible && !c.isSleeping.Value && c != npcA && c != npcB)
                    localVillagers.Add(c);
            }

            Vector2 playerTile = Game1.player.Tile;
            if (npcA == null && npcB == null && localVillagers.Count >= 2)
            {
                // Pick the closest pair to the player/camera whose inter-NPC distance is conversational
                float bestCost = float.MaxValue;
                for (int i = 0; i < localVillagers.Count - 1; i++)
                {
                    for (int j = i + 1; j < localVillagers.Count; j++)
                    {
                        var a = localVillagers[i];
                        var b = localVillagers[j];
                        float pairDist = Vector2.Distance(a.Tile, b.Tile);
                        Vector2 mid = (a.Tile + b.Tile) * 0.5f;
                        float distToPlayer = Vector2.Distance(mid, playerTile);
                        bool hasNamed = _pairBuckets.ContainsKey(MakePairKey(a.Name, b.Name));
                        // Strongly prioritize nearby pairs around the player; mild bonus for named pairs when close
                        float cost = distToPlayer + pairDist * 0.65f - (hasNamed && pairDist <= 14f ? 3.5f : 0f);
                        if (cost < bestCost)
                        {
                            bestCost = cost;
                            npcA = a;
                            npcB = b;
                        }
                    }
                }
            }
            else if (npcA != null && npcB == null && localVillagers.Count > 0)
            {
                // Choose the closest villager to npcA (preferring named pair only if reasonably close <= 14 tiles)
                float bestCost = float.MaxValue;
                foreach (var v in localVillagers)
                {
                    float d = Vector2.Distance(npcA.Tile, v.Tile);
                    bool hasNamed = _pairBuckets.ContainsKey(MakePairKey(npcA.Name, v.Name));
                    float cost = d - (hasNamed && d <= 14f ? 4f : 0f);
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        npcB = v;
                    }
                }
            }
        }

        if (npcA == null || npcB == null)
        {
            report = $"Could not find two villagers on '{loc.NameOrUniqueName}'. Pass explicit names (e.g. vb_test_banter Abigail Sebastian) or stand near 2 NPCs.";
            return false;
        }

        var sharedLoc = npcA.currentLocation ?? loc;
        if (npcB.currentLocation != sharedLoc)
        {
            report = $"{npcA.Name} ({npcA.currentLocation?.NameOrUniqueName}) and {npcB.Name} ({npcB.currentLocation?.NameOrUniqueName}) are on different maps.";
            return false;
        }

        // Remove any lingering session involving either test speaker cleanly
        _activeSessions.RemoveAll(s =>
            string.Equals(s.NpcAName, npcA.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcA.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcAName, npcB.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcB.Name, StringComparison.OrdinalIgnoreCase));

        NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npcA.Name, out bool compA);
        NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npcB.Name, out bool compB);
        bool bothCompanions = compA && compB;

        ulong tickNow = _lastUpdateTick > 0 ? _lastUpdateTick : ModEntry.CurrentTick;
        string witnessName = Game1.player.displayName ?? Game1.player.Name ?? "Farmer";
        if (!StartBanterInternal(npcA, npcB, sharedLoc, bothCompanions, witnessName, tickNow, isTestSession: true))
        {
            report = $"No eligible conversation matched between {npcA.Name} and {npcB.Name}.";
            return false;
        }

        var active = _activeSessions.LastOrDefault(s =>
            string.Equals(s.NpcAName, npcA.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcA.Name, StringComparison.OrdinalIgnoreCase));
        report = active != null
            ? $"Started banter '{active.ConversationId}' ({active.Turns.Count} turns) between {active.NpcAName} & {active.NpcBName} at {active.LocationName}."
            : $"Started banter between {npcA.Name} & {npcB.Name} at {sharedLoc.NameOrUniqueName}.";
        return true;
    }

    private static List<Farmer> GetOnlineFarmersSafe()
    {
        if (Game1.IsMultiplayer)
        {
            return Game1.getOnlineFarmers().Where(f => f != null).ToList();
        }
        return Game1.player != null ? new List<Farmer> { Game1.player } : new List<Farmer>();
    }

    private static bool IsChildNpc(NPC npc)
    {
        if (npc == null) return false;
        return npc.Age == NPC.child || CavePersonalityRegistry.ResolveProfile(npc).IsChildProtected;
    }

    private static string MakePairKey(string name1, string name2)
    {
        string a = name1.Trim();
        string b = name2.Trim();
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase) <= 0
            ? $"{a}|{b}"
            : $"{b}|{a}";
    }

    public bool TryTriggerTestGroupBanter(string? npcAName, string? npcBName, string? npcCName, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded game world to test group town banter.";
            return false;
        }
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            report = "Group town banter generation runs on the multiplayer host.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        NPC? npcA = !string.IsNullOrWhiteSpace(npcAName) ? Game1.getCharacterFromName(npcAName) : null;
        NPC? npcB = !string.IsNullOrWhiteSpace(npcBName) ? Game1.getCharacterFromName(npcBName) : null;
        NPC? npcC = !string.IsNullOrWhiteSpace(npcCName) ? Game1.getCharacterFromName(npcCName) : null;

        if (npcA == null || npcB == null || npcC == null)
        {
            var localVillagers = loc.characters
                .Where(c => c != null && c.IsVillager && !c.IsInvisible && !c.isSleeping.Value && c != npcA && c != npcB && c != npcC)
                .OrderBy(c => Vector2.Distance(c.Tile, Game1.player.Tile))
                .ToList();

            foreach (var v in localVillagers)
            {
                if (npcA == null) npcA = v;
                else if (npcB == null) npcB = v;
                else if (npcC == null) { npcC = v; break; }
            }
        }

        if (npcA == null || npcB == null || npcC == null)
        {
            report = $"Need 3 villagers on '{loc.NameOrUniqueName}'. Pass 3 names (e.g. vb_test_group_banter Sam Sebastian Abigail) or stand near 3 NPCs.";
            return false;
        }

        var sharedLoc = npcA.currentLocation ?? loc;
        if (npcB.currentLocation != sharedLoc || npcC.currentLocation != sharedLoc)
        {
            report = $"{npcA.Name}, {npcB.Name}, and {npcC.Name} must be in the same location.";
            return false;
        }

        _activeSessions.RemoveAll(s =>
            string.Equals(s.NpcAName, npcA.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcA.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcCName, npcA.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcAName, npcB.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcB.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcCName, npcB.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcAName, npcC.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, npcC.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcCName, npcC.Name, StringComparison.OrdinalIgnoreCase));

        ulong tickNow = _lastUpdateTick > 0 ? _lastUpdateTick : ModEntry.CurrentTick;
        string witnessName = Game1.player.displayName ?? Game1.player.Name ?? "Farmer";
        if (!StartGroupBanterInternal(npcA, npcB, npcC, sharedLoc, witnessName, tickNow, isTestSession: true))
        {
            report = $"No eligible group conversation matched for {npcA.Name}, {npcB.Name}, and {npcC.Name}.";
            return false;
        }

        var active = _activeSessions.LastOrDefault(s => s.IsGroupSession &&
            (string.Equals(s.NpcAName, npcA.Name, StringComparison.OrdinalIgnoreCase)
             || string.Equals(s.NpcBName, npcA.Name, StringComparison.OrdinalIgnoreCase)
             || string.Equals(s.NpcCName, npcA.Name, StringComparison.OrdinalIgnoreCase)));
        report = active != null
            ? $"Started group banter '{active.ConversationId}' ({active.Turns.Count} turns) between {active.NpcAName}, {active.NpcBName} & {active.NpcCName} at {active.LocationName}."
            : $"Started group banter between {npcA.Name}, {npcB.Name} & {npcC.Name} at {sharedLoc.NameOrUniqueName}.";
        return true;
    }

    private static string MakeTrioKey(string name1, string name2, string name3)
    {
        var arr = new[] { name1.Trim(), name2.Trim(), name3.Trim() };
        Array.Sort(arr, StringComparer.OrdinalIgnoreCase);
        return $"{arr[0]}|{arr[1]}|{arr[2]}";
    }

    private static string ResolveRoleTagInBucket(string npcName, GroupBucket bucket)
    {
        if (string.Equals(npcName, bucket.NpcB, StringComparison.OrdinalIgnoreCase)) return "B";
        if (string.Equals(npcName, bucket.NpcC, StringComparison.OrdinalIgnoreCase)) return "C";
        return "A";
    }

    private static bool IsFarmOrHomeLocation(GameLocation? loc)
    {
        if (loc == null) return false;
        if (loc is Farm or FarmHouse or Cabin or AnimalHouse || loc.IsGreenhouse)
            return true;
        string name = loc.NameOrUniqueName ?? string.Empty;
        return name.Equals("Greenhouse", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Cabin", StringComparison.OrdinalIgnoreCase);
    }

    private bool TryStartFarmWorkBanter(ulong gameTick, bool allowGroups)
    {
        if (_workPools.Count == 0 && _workGroupPools.Count == 0)
            return false;

        var farmers = GetOnlineFarmersSafe();
        if (farmers.Count == 0) return false;

        var checkedLocations = new HashSet<GameLocation>();
        foreach (var farmer in farmers)
        {
            var loc = farmer.currentLocation;
            if (loc == null || loc.currentEvent != null || !IsFarmOrHomeLocation(loc)) continue;
            if (loc.characters == null || loc.characters.Count < 2) continue;
            if (!checkedLocations.Add(loc)) continue;

            if (_activeSessions.Any(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
                continue;

            var workers = new List<(NPC Npc, JobKind? JobKind, bool IsActiveWork, bool IsSpouseHome)>();
            foreach (var ch in loc.characters)
            {
                if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value)
                    continue;
                if (UmbraPreDawnGate.IsSuppressedNpc(ch))
                    continue;
                if (IsNpcInActiveBanter(ch.Name))
                    continue;
                if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(ch.Name))
                    continue;
                if (NpcActionExecutor.Instance.IsNpcDismissingOrReturning(ch.Name))
                    continue;
                if (_npcLastSpokeTick.TryGetValue(ch.Name, out ulong lastSpoke) && gameTick < lastSpoke + WorkPerNpcCooldownTicks)
                    continue;

                if (NpcActionExecutor.Instance.TryGetFarmWorkBanterRole(ch.Name, out var jobKind, out bool isActiveWork, out bool isSpouseHome))
                {
                    workers.Add((ch, jobKind, isActiveWork, isSpouseHome));
                }
            }

            if (workers.Count < 2) continue;

            float maxDist = loc.IsOutdoors ? FarmWorkOutdoorMaxDistanceTiles : FarmWorkIndoorMaxDistanceTiles;
            string witnessName = farmer.displayName ?? farmer.Name ?? "Farmer";
            // v13.0.0 "Let's finish before it gets dark" is only for people who are working out there, and not for a night at home
            bool isWorkTime = loc.IsOutdoors && Game1.timeOfDay < 1900;

            // Try 3-person farm work banter when enabled and 3 workers are within patio range
            if (isWorkTime && allowGroups && workers.Count >= 3 && workers.Any(static each => each.IsActiveWork) && _workGroupPools.Count > 0 && Game1.random.NextDouble() < 0.40)
            {
                for (int i = 0; i < workers.Count - 2; i++)
                {
                    for (int j = i + 1; j < workers.Count - 1; j++)
                    {
                        if (Vector2.Distance(workers[i].Npc.Tile, workers[j].Npc.Tile) > maxDist) continue;
                        for (int k = j + 1; k < workers.Count; k++)
                        {
                            if (Vector2.Distance(workers[i].Npc.Tile, workers[k].Npc.Tile) > maxDist
                                || Vector2.Distance(workers[j].Npc.Tile, workers[k].Npc.Tile) > maxDist)
                                continue;

                            var a = workers[i];
                            var b = workers[j];
                            var c = workers[k];
                            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, a.Npc, gameTick)
                                || BubbleBreathingDirector.HasActiveBubble(b.Npc)
                                || BubbleBreathingDirector.HasActiveBubble(c.Npc))
                                continue;

                            if (StartFarmWorkBanterInternal(a.Npc, b.Npc, c.Npc, a.JobKind, b.JobKind, loc, witnessName, gameTick))
                                return true;
                        }
                    }
                }
            }

            // 2-person farm work banter
            for (int i = 0; i < workers.Count - 1; i++)
            {
                for (int j = i + 1; j < workers.Count; j++)
                {
                    var a = workers[i];
                    var b = workers[j];
                    if (Vector2.Distance(a.Npc.Tile, b.Npc.Tile) > maxDist) continue;

                    if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, a.Npc, gameTick)
                        || BubbleBreathingDirector.HasActiveBubble(b.Npc))
                        continue;

                    if (StartFarmWorkBanterInternal(a.Npc, b.Npc, null, a.JobKind, b.JobKind, loc, witnessName, gameTick, areWorking: isWorkTime && (a.IsActiveWork || b.IsActiveWork)))
                        return true;
                }
            }
        }

        return false;
    }

    private bool StartFarmWorkBanterInternal(
        NPC npcA,
        NPC npcB,
        NPC? npcC,
        JobKind? jobA,
        JobKind? jobB,
        GameLocation loc,
        string witnessName,
        ulong gameTick,
        bool isTestSession = false,
        bool areWorking = true)
    {
        bool involvesChild = IsChildNpc(npcA) || IsChildNpc(npcB) || (npcC != null && IsChildNpc(npcC));
        BanterConversationData? selectedConvo = null;

        if (npcC != null)
        {
            if (_workGroupPools.TryGetValue("general_work_trio", out var trioList))
            {
                var eligible = trioList.Where(c => c.Turns.Count >= 2 && (!involvesChild || c.ChildSafe) && MatchesBanterContext(c, loc)).ToList();
                selectedConvo = PickNonRecentConversation(eligible);
            }
        }
        else if (TryBuildChildSpouseFamilyBanter(npcA, npcB, out var workFamChild, out var workFamSpouse, out var workFamConvo) && workFamConvo != null)
        {
            npcA = workFamChild;
            npcB = workFamSpouse;
            selectedConvo = workFamConvo;
        }
        else if (areWorking)
        {
            string preferredPool = SelectWorkPoolKey(jobA, jobB);
            if (_workPools.TryGetValue(preferredPool, out var prefList))
            {
                var eligible = prefList.Where(c => c.Turns.Count >= 2 && (!involvesChild || c.ChildSafe) && MatchesBanterContext(c, loc)).ToList();
                selectedConvo = PickNonRecentConversation(eligible);
            }
            if (selectedConvo == null && _workPools.TryGetValue("general_work", out var genList))
            {
                var eligible = genList.Where(c => c.Turns.Count >= 2 && (!involvesChild || c.ChildSafe) && MatchesBanterContext(c, loc)).ToList();
                selectedConvo = PickNonRecentConversation(eligible);
            }
        }

        if (selectedConvo == null || selectedConvo.Turns.Count < 2)
            return false;

        RecordRecentConversation(selectedConvo.Id);
        _lastBanterStartedTick = gameTick;
        _npcLastSpokeTick[npcA.Name] = gameTick;
        _npcLastSpokeTick[npcB.Name] = gameTick;
        if (npcC != null)
            _npcLastSpokeTick[npcC.Name] = gameTick;

        var session = new ActiveBanterSession
        {
            ConversationId = selectedConvo.Id,
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            NpcAName = npcA.Name,
            NpcBName = npcB.Name,
            NpcCName = npcC?.Name,
            IsCompanionChat = true,
            IsWorkBanter = true,
            IsTestSession = isTestSession,
            WitnessFarmerName = witnessName,
            TaskALabel = FormatLocalizedJobLabel(jobA),
            TaskBLabel = FormatLocalizedJobLabel(jobB),
            Turns = selectedConvo.Turns,
            CurrentTurnIndex = 0,
            NextTurnTick = gameTick
        };

        _activeSessions.Add(session);
        ProcessActiveSessions(gameTick);
        return true;
    }

    private static string? FormatLocalizedJobLabel(JobKind? kind)
    {
        if (kind == null) return null;
        string? key = kind.Value switch
        {
            JobKind.WaterCrops or JobKind.WaterPetBowl => "activity.watering",
            JobKind.HarvestCrops => "activity.harvesting",
            JobKind.HarvestForage => "activity.foraging",
            JobKind.ClearDebris => "activity.clearing",
            JobKind.PetAnimals => "activity.petting",
            JobKind.FeedAnimals => "activity.feeding",
            JobKind.CollectAnimalProducts or JobKind.CollectMachines => "activity.collecting",
            JobKind.MineNearbyRock => "activity.mining",
            JobKind.ChopTrees or JobKind.ChopWood => "activity.chopping",
            JobKind.PlantSeeds => "activity.planting",
            JobKind.RepairFences => "activity.repairing",
            _ => null
        };
        return key != null ? I18n.Get(key) : null;
    }

    private static string SelectWorkPoolKey(JobKind? jobA, JobKind? jobB)
    {
        bool IsChop(JobKind? k) => k is JobKind.ChopTrees or JobKind.ChopWood;
        bool IsMine(JobKind? k) => k is JobKind.MineNearbyRock or JobKind.ClearDebris;
        bool IsWaterHarvest(JobKind? k) => k is JobKind.WaterCrops or JobKind.HarvestCrops or JobKind.HarvestForage or JobKind.PlantSeeds;
        bool IsAnimal(JobKind? k) => k is JobKind.PetAnimals or JobKind.FeedAnimals or JobKind.CollectAnimalProducts or JobKind.WaterPetBowl;

        if ((IsChop(jobA) && IsMine(jobB)) || (IsMine(jobA) && IsChop(jobB)) || (IsChop(jobA) && IsChop(jobB)) || (IsMine(jobA) && IsMine(jobB)))
            return "chopping_mining";
        if (IsWaterHarvest(jobA) || IsWaterHarvest(jobB))
            return "watering_harvesting";
        if (IsAnimal(jobA) || IsAnimal(jobB))
            return "animals_chores";
        return "general_work";
    }

    public bool TryTriggerTestWorkBanter(out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded game world to test farm work banter.";
            return false;
        }
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            report = "Farm work banter runs on the multiplayer host.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        var workers = new List<(NPC Npc, JobKind? JobKind)>();
        foreach (var ch in loc.characters)
        {
            if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value)
                continue;
            if (NpcActionExecutor.Instance.TryGetFarmWorkBanterRole(ch.Name, out var jk, out _, out _))
                workers.Add((ch, jk));
        }

        // Fallback to nearest 2 villagers on the map if fewer than 2 companions/spouses are present during QA
        if (workers.Count < 2)
        {
            foreach (var ch in loc.characters.Where(c => c != null && c.IsVillager && !c.IsInvisible && !c.isSleeping.Value)
                .OrderBy(c => Vector2.Distance(c.Tile, Game1.player.Tile)))
            {
                if (!workers.Any(w => w.Npc == ch))
                    workers.Add((ch, null));
                if (workers.Count >= 2) break;
            }
        }

        if (workers.Count < 2)
        {
            report = $"Need at least 2 companions/spouses (or villagers) on '{loc.NameOrUniqueName}' to test farm work banter.";
            return false;
        }

        var a = workers[0];
        var b = workers[1];
        NPC? c = workers.Count >= 3 && ModEntry.Config?.EnableGroupTownConversations != false ? workers[2].Npc : null;

        _activeSessions.RemoveAll(s =>
            string.Equals(s.NpcAName, a.Npc.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, a.Npc.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcCName, a.Npc.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcAName, b.Npc.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcBName, b.Npc.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.NpcCName, b.Npc.Name, StringComparison.OrdinalIgnoreCase));

        ulong tickNow = _lastUpdateTick > 0 ? _lastUpdateTick : ModEntry.CurrentTick;
        string witnessName = Game1.player.displayName ?? Game1.player.Name ?? "Farmer";
        if (!StartFarmWorkBanterInternal(a.Npc, b.Npc, c, a.JobKind, b.JobKind, loc, witnessName, tickNow, isTestSession: true))
        {
            report = "No eligible farm work banter script matched.";
            return false;
        }

        string participants = c != null ? $"{a.Npc.Name}, {b.Npc.Name} & {c.Name}" : $"{a.Npc.Name} & {b.Npc.Name}";
        report = $"Started non-intrusive Farm Work Banter between {participants} at {loc.NameOrUniqueName} (zero task interruption).";
        return true;
    }

    private static bool IsChildSpousePair(
        NPC npc1,
        NPC npc2,
        out NPC childNpc,
        out NPC spouseNpc,
        out GrownChildren.GrownChildProfile? profile)
    {
        childNpc = npc1;
        spouseNpc = npc2;
        profile = null;
        var reg = GrownChildren.GrownChildRegistryService.Instance;

        if (reg.TryGetProfile(npc1.Name, out var p1) && p1 != null && reg.IsSpouseOfChildOwner(p1, npc2))
        {
            childNpc = npc1;
            spouseNpc = npc2;
            profile = p1;
            return true;
        }

        if (reg.TryGetProfile(npc2.Name, out var p2) && p2 != null && reg.IsSpouseOfChildOwner(p2, npc1))
        {
            childNpc = npc2;
            spouseNpc = npc1;
            profile = p2;
            return true;
        }

        return false;
    }

    private BanterConversationData? BuildChildSpouseFamilyBanterData(GrownChildren.GrownChildProfile profile, NPC childNpc, NPC spouseNpc)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
        if (string.IsNullOrWhiteSpace(spouseParentTitle))
            spouseParentTitle = spouseNpc.displayName ?? spouseNpc.Name;

        var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, profile.EffectiveTerritoryLocationName);

        var tokens = new
        {
            parentTitle,
            spouseParentTitle,
            childName = profile.DisplayName,
            location = childLocLabel,
            savings = profile.SavingsGold.ToString()
        };

        if (profile.IsExpansionActive && Game1.random.NextDouble() < 0.45)
        {
            var empVariants = new List<int> { 1, 2, 3, 4 };
            var empFresh = empVariants.Where(v => !_recentConversationIds.Contains($"gc_empire_family_v{v}")).ToList();
            var empPool = empFresh.Count > 0 ? empFresh : empVariants;
            int empChosen = empPool[Game1.random.Next(empPool.Count)];

            return new BanterConversationData
            {
                Id = $"gc_empire_family_v{empChosen}",
                ChildSafe = true,
                Turns = new List<BanterTurnData>
                {
                    BuildLocalizedI18nTurn("A", $"grown_child.empire_family.v{empChosen}.t1", tokens, 32),
                    BuildLocalizedI18nTurn("B", $"grown_child.empire_family.v{empChosen}.t2", tokens, 20),
                    BuildLocalizedI18nTurn("A", $"grown_child.empire_family.v{empChosen}.t3", tokens, 20)
                }
            };
        }

        var variants = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 };
        var fresh = variants.Where(v => !_recentConversationIds.Contains($"gc_family_banter_v{v}")).ToList();
        var pool = fresh.Count > 0 ? fresh : variants;
        int chosen = pool[Game1.random.Next(pool.Count)];

        return new BanterConversationData
        {
            Id = $"gc_family_banter_v{chosen}",
            ChildSafe = true,
            Turns = new List<BanterTurnData>
            {
                BuildLocalizedI18nTurn("A", $"grown_child.family_banter.v{chosen}.t1", tokens, 32),
                BuildLocalizedI18nTurn("B", $"grown_child.family_banter.v{chosen}.t2", tokens, 20),
                BuildLocalizedI18nTurn("A", $"grown_child.family_banter.v{chosen}.t3", tokens, 20)
            }
        };
    }

    private bool TryBuildChildSpouseFamilyBanter(
        NPC npc1,
        NPC npc2,
        out NPC childNpc,
        out NPC spouseNpc,
        out BanterConversationData? convo)
    {
        convo = null;
        if (!IsChildSpousePair(npc1, npc2, out childNpc, out spouseNpc, out var profile) || profile == null)
            return false;

        convo = BuildChildSpouseFamilyBanterData(profile, childNpc, spouseNpc);
        return convo != null;
    }

    public bool TryTriggerChildSpouseFamilyBanterForQa(GrownChildren.GrownChildProfile profile, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player?.currentLocation == null)
        {
            report = "Host-only QA command requires a loaded world.";
            return false;
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        string spouseTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out var spouseNpc);
        if (spouseNpc == null)
        {
            report = $"Owner '{owner?.Name}' has no married spouse/roommate to chat with '{profile.DisplayName}'.";
            return false;
        }

        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (childNpc == null)
        {
            report = $"Grown child NPC '{profile.ChildNpcId}' is not currently spawned in the world.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        Point playerTile = Game1.player.TilePoint;
        if (childNpc.currentLocation != loc || Vector2.Distance(childNpc.Tile, playerTile.ToVector2()) > 8f)
        {
            Point cTile = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(playerTile.X - 1, playerTile.Y + 1), playerTile, childNpc);
            Game1.warpCharacter(childNpc, loc.NameOrUniqueName, cTile.ToVector2());
        }
        if (spouseNpc.currentLocation != loc || Vector2.Distance(spouseNpc.Tile, childNpc.Tile) > 6f)
        {
            Point sTile = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(childNpc.TilePoint.X + 2, childNpc.TilePoint.Y), playerTile, spouseNpc);
            Game1.warpCharacter(spouseNpc, loc.NameOrUniqueName, sTile.ToVector2());
        }

        _activeSessions.RemoveAll(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase));
        bool started = StartBanterInternal(
            childNpc,
            spouseNpc,
            loc,
            isCompanionChat: false,
            witnessName: owner?.displayName ?? owner?.Name ?? "Farmer",
            gameTick: ModEntry.CurrentTick,
            isTestSession: true);

        if (started)
        {
            report = $"Started dedicated Child<->Spouse family banter: {childNpc.displayName} <-> {spouseNpc.displayName} (calls spouse '{spouseTitle}') on {loc.NameOrUniqueName}.";
            return true;
        }

        report = "Failed to start family banter session.";
        return false;
    }

    private static bool IsVillagerGrownChildPair(NPC npc1, NPC npc2)
    {
        var reg = GrownChildren.GrownChildRegistryService.Instance;
        if (reg.TryGetProfile(npc1.Name, out var p1) && p1 != null
            && !reg.IsPlayerChildOrNonRomanticDependent(npc2)
            && !reg.IsSpouseOfChildOwner(p1, npc2)
            && !IsChildNpc(npc2))
            return true;

        if (reg.TryGetProfile(npc2.Name, out var p2) && p2 != null
            && !reg.IsPlayerChildOrNonRomanticDependent(npc1)
            && !reg.IsSpouseOfChildOwner(p2, npc1)
            && !IsChildNpc(npc1))
            return true;

        return false;
    }

    private bool TryBuildVillagerChildRecognitionBanter(
        NPC npc1,
        NPC npc2,
        bool forceAlways,
        out NPC villagerNpc,
        out NPC childNpc,
        out BanterConversationData? convo)
    {
        villagerNpc = npc1;
        childNpc = npc2;
        convo = null;

        var reg = GrownChildren.GrownChildRegistryService.Instance;
        GrownChildren.GrownChildProfile? profile = null;

        if (reg.TryGetProfile(npc1.Name, out var p1) && p1 != null
            && !reg.IsPlayerChildOrNonRomanticDependent(npc2)
            && !reg.IsSpouseOfChildOwner(p1, npc2)
            && !IsChildNpc(npc2))
        {
            childNpc = npc1;
            villagerNpc = npc2;
            profile = p1;
        }
        else if (reg.TryGetProfile(npc2.Name, out var p2) && p2 != null
            && !reg.IsPlayerChildOrNonRomanticDependent(npc1)
            && !reg.IsSpouseOfChildOwner(p2, npc1)
            && !IsChildNpc(npc1))
        {
            childNpc = npc2;
            villagerNpc = npc1;
            profile = p2;
        }

        if (profile == null)
            return false;

        if (!forceAlways && Game1.random.NextDouble() >= 0.90)
            return false;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string farmerName = owner?.displayName ?? owner?.Name ?? "Farmer";
        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string villagerName = villagerNpc.displayName ?? villagerNpc.Name;

        var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, profile.EffectiveTerritoryLocationName);

        var tokens = new
        {
            farmerName,
            parentTitle,
            childName = profile.DisplayName,
            villagerName,
            location = childLocLabel
        };

        if (profile.IsExpansionActive && Game1.random.NextDouble() < 0.50)
        {
            var empVariants = new List<int> { 1, 2, 3, 4, 5 };
            var empFresh = empVariants.Where(v => !_recentConversationIds.Contains($"gc_villager_empire_v{v}")).ToList();
            var empPool = empFresh.Count > 0 ? empFresh : empVariants;
            int empChosen = empPool[Game1.random.Next(empPool.Count)];

            string empBase = $"grown_child.villager_empire.v{empChosen}";

            convo = new BanterConversationData
            {
                Id = $"gc_villager_empire_v{empChosen}",
                ChildSafe = true,
                Turns = new List<BanterTurnData>
                {
                    BuildLocalizedI18nTurn("A", $"{empBase}.t1", tokens, 32),
                    BuildLocalizedI18nTurn("B", $"{empBase}.t2", tokens, 20),
                    BuildLocalizedI18nTurn("A", $"{empBase}.t3", tokens, 20)
                }
            };
            return true;
        }

        string theme = !profile.IsIndependent
            ? "home"
            : GrownChildren.GrownChildCareerRegistry.Resolve(profile).CareerI18nSlug;

        int maxThemeVariants = theme == "fisher" ? 3 : 6;
        var variants = Enumerable.Range(1, maxThemeVariants).ToList();
        var fresh = variants.Where(v => !_recentConversationIds.Contains($"gc_villager_banter_{theme}_v{v}")).ToList();
        var pool = fresh.Count > 0 ? fresh : variants;
        int chosen = pool[Game1.random.Next(pool.Count)];

        string keyBase = $"grown_child.villager_banter.{theme}.v{chosen}";

        convo = new BanterConversationData
        {
            Id = $"gc_villager_banter_{theme}_v{chosen}",
            ChildSafe = true,
            Turns = new List<BanterTurnData>
            {
                BuildLocalizedI18nTurn("A", $"{keyBase}.t1", tokens, 32),
                BuildLocalizedI18nTurn("B", $"{keyBase}.t2", tokens, 20),
                BuildLocalizedI18nTurn("A", $"{keyBase}.t3", tokens, 20)
            }
        };
        return true;
    }

    /// <summary>
    /// v8.3.0 Triggered by GrownChildHouseholdRoutineService.SocialStroll when a grown child walks up
    /// to an outdoor villager on Town, Beach, Forest, or Mountain.
    /// Mixes the 8 new valley stroll 3-turn conversations (grown_child.villager_stroll.v1..v8)
    /// with the 6 themed career/home scripts (14 total per career) under anti-repetition and a ~40s per-child cooldown.
    /// </summary>
    public bool TryTriggerStrollVillagerBanter(
        GrownChildren.GrownChildProfile? profile,
        NPC? childNpc,
        NPC? villagerNpc,
        GameLocation? loc,
        ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || childNpc == null || villagerNpc == null || loc == null)
            return false;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableAmbientTownConversations == false)
            return false;
        if (ModEntry.Config?.EnableVillagerChildRecognition == false)
            return false;
        if (UmbraPreDawnGate.IsSuppressedLocation(loc)
            || UmbraPreDawnGate.IsSuppressedNpc(childNpc)
            || UmbraPreDawnGate.IsSuppressedNpc(villagerNpc))
            return false;

        var reg = GrownChildren.GrownChildRegistryService.Instance;
        if (reg.IsPlayerChildOrNonRomanticDependent(villagerNpc) || reg.IsSpouseOfChildOwner(profile, villagerNpc) || IsChildNpc(villagerNpc))
            return false;

        if (_lastStrollBanterTickByChild.TryGetValue(profile.ChildNpcId, out ulong lastTick)
            && gameTick < lastTick + StrollBanterCooldownTicks)
        {
            return false;
        }

        if (_activeSessions.Any(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (IsNpcInActiveBanter(childNpc.Name) || IsNpcInActiveBanter(villagerNpc.Name))
            return false;
        if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(villagerNpc.Name))
            return false;
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, childNpc, gameTick)
            || BubbleBreathingDirector.HasActiveBubble(villagerNpc))
        {
            return false;
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string farmerName = owner?.displayName ?? owner?.Name ?? "Farmer";
        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string villagerName = villagerNpc.displayName ?? villagerNpc.Name;

        string theme = !profile.IsIndependent
            ? "home"
            : GrownChildren.GrownChildCareerRegistry.Resolve(profile).CareerI18nSlug;

        // Build unified candidate pool (8 valley stroll + 6 themed recognition, or 3 for Fisher)
        int maxThemeVariants = theme == "fisher" ? 3 : 6;
        var allCandidates = new List<(string Id, string KeyBase)>(8 + maxThemeVariants);
        for (int v = 1; v <= 8; v++)
            allCandidates.Add(($"gc_villager_stroll_v{v}", $"grown_child.villager_stroll.v{v}"));
        for (int v = 1; v <= maxThemeVariants; v++)
            allCandidates.Add(($"gc_villager_banter_{theme}_v{v}", $"grown_child.villager_banter.{theme}.v{v}"));

        var fresh = allCandidates.Where(c => !_recentConversationIds.Contains(c.Id)).ToList();
        var pool = fresh.Count > 0 ? fresh : allCandidates;
        var chosen = pool[Game1.random.Next(pool.Count)];

        var tokens = new
        {
            farmerName,
            parentTitle,
            childName = profile.DisplayName,
            villagerName
        };

        var turns = new List<BanterTurnData>
        {
            BuildLocalizedI18nTurn("A", $"{chosen.KeyBase}.t1", tokens, 32),
            BuildLocalizedI18nTurn("B", $"{chosen.KeyBase}.t2", tokens, 20),
            BuildLocalizedI18nTurn("A", $"{chosen.KeyBase}.t3", tokens, 20)
        };

        if (villagerNpc.controller == null)
            villagerNpc.faceGeneralDirection(childNpc.Position);
        childNpc.faceGeneralDirection(villagerNpc.Position);

        RecordRecentConversation(chosen.Id);
        _lastStrollBanterTickByChild[profile.ChildNpcId] = gameTick;
        _lastBanterStartedTick = gameTick;
        _npcLastSpokeTick[villagerNpc.Name] = gameTick;
        _npcLastSpokeTick[childNpc.Name] = gameTick;

        var session = new ActiveBanterSession
        {
            ConversationId = chosen.Id,
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            NpcAName = villagerNpc.Name,
            NpcBName = childNpc.Name,
            IsCompanionChat = false,
            IsTestSession = false,
            WitnessFarmerName = farmerName,
            Turns = turns,
            CurrentTurnIndex = 0,
            NextTurnTick = gameTick
        };

        _activeSessions.Add(session);
        ProcessActiveSessions(gameTick);
        return true;
    }

    public bool TryTriggerVillagerChildBanterForQa(GrownChildren.GrownChildProfile profile, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player?.currentLocation == null)
        {
            report = "Host-only QA command requires a loaded world.";
            return false;
        }

        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (childNpc == null)
        {
            report = $"Grown child NPC '{profile.ChildNpcId}' is not currently spawned.";
            return false;
        }

        var reg = GrownChildren.GrownChildRegistryService.Instance;
        var loc = Game1.player.currentLocation;

        // Pick a real non-spouse adult villager (prefer someone already on current map, then Marnie/Robin/Caroline/any Town villager)
        NPC? villager = loc.characters
            .FirstOrDefault(n => n != null && n.IsVillager && !n.IsInvisible && n.Age != 2
                && !reg.IsPlayerChildOrNonRomanticDependent(n) && !reg.IsSpouseOfChildOwner(profile, n));

        if (villager == null)
        {
            string[] preferred = profile.IsRancher
                ? new[] { "Marnie", "Robin", "Caroline", "Gus", "Lewis", "Emily" }
                : (profile.IsFisher
                    ? new[] { "Willy", "Elliott", "Gus", "Robin", "Lewis", "Caroline" }
                    : new[] { "Caroline", "Pierre", "Robin", "Lewis", "Gus", "Emily" });
            foreach (string name in preferred)
            {
                var cand = Game1.getCharacterFromName(name, mustBeVillager: true);
                if (cand != null && cand.Age != 2 && !reg.IsSpouseOfChildOwner(profile, cand))
                {
                    villager = cand;
                    break;
                }
            }
        }

        villager ??= Utility.getAllCharacters()
            .FirstOrDefault(n => n != null && n.IsVillager && n.Age != 2
                && !reg.IsPlayerChildOrNonRomanticDependent(n) && !reg.IsSpouseOfChildOwner(profile, n));

        if (villager == null)
        {
            report = "No eligible adult villager found for recognition banter.";
            return false;
        }

        Point playerTile = Game1.player.TilePoint;
        if (childNpc.currentLocation != loc || Vector2.Distance(childNpc.Tile, playerTile.ToVector2()) > 8f)
        {
            Point cTile = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(playerTile.X - 1, playerTile.Y + 1), playerTile, childNpc);
            Game1.warpCharacter(childNpc, loc.NameOrUniqueName, cTile.ToVector2());
        }
        if (villager.currentLocation != loc || Vector2.Distance(villager.Tile, childNpc.Tile) > 6f)
        {
            Point vTile = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(childNpc.TilePoint.X + 2, childNpc.TilePoint.Y), playerTile, villager);
            Game1.warpCharacter(villager, loc.NameOrUniqueName, vTile.ToVector2());
        }

        _activeSessions.RemoveAll(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase));
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        bool started = StartBanterInternal(
            villager,
            childNpc,
            loc,
            isCompanionChat: false,
            witnessName: owner?.displayName ?? owner?.Name ?? "Farmer",
            gameTick: ModEntry.CurrentTick,
            isTestSession: true);

        if (started)
        {
            report = $"Started Villager<->Child recognition banter: {villager.displayName} <-> {childNpc.displayName} (Career={profile.CareerPath}, Independent={profile.IsIndependent}) on {loc.NameOrUniqueName}.";
            return true;
        }

        report = "Failed to start villager child recognition banter.";
        return false;
    }

    // Couple Heart & Banter Pack variant caps (must match i18n: married_banter v1..v18, courtship.visit_banter v1..v12, empire_partner v1..v10).
    private const int MarriedBanterVariants = 18;
    private const int CourtshipBanterVariants = 12;
    private const int EmpirePartnerBanterVariants = 10;
    private const double MarriedSeasonBanterChance = 0.22;

    /// <summary>
    /// v13.1.2 They get closer little by little: the first two visits have words of their own, the next ones are of two friends, and
    /// only after the first date they talk like a couple.
    /// </summary>
    private static bool IsForThisVisit(int variant, GrownChildren.GrownChildProfile profile) => profile.CourtshipVisitsCompleted switch
    {
        0 => variant == 11,
        1 => variant == 12,
        _ => GrownChildren.GrownChildMarriageService.AreInLove(profile) ? variant is 2 or 3 or 4 or 7 or 9 or 10 : variant is 1 or 5 or 6 or 8
    };

    /// <summary>
    /// v9.3.12 Time / weather window of each married banter variant (grown_child.married_banter.vN), so a "long day,
    /// I'll make you tea" line never plays at breakfast. Variants without a time or weather reference always fit.
    /// </summary>
    private static bool IsMarriedBanterVariantInContext(int variant, GameLocation? loc)
    {
        int t = Game1.timeOfDay;
        bool raining = Game1.IsRainingHere(loc);
        bool snowing = Game1.IsSnowingHere(loc);
        return variant switch
        {
            1 => t < 1200,                                         // "Morning, sweetheart!" + errands "this afternoon"
            3 => t < 1300,                                         // "farm mornings fly by" + "this evening"
            5 => t < 1800,                                         // flowers for the table "later"
            7 => t < 1800,                                         // "a new recipe tonight"
            9 => t < 1100,                                         // "a slow breakfast today"
            10 => t >= 900,                                        // "walked past the town square this morning"
            11 => t < 1500,                                        // the blanket "last night"
            13 => t >= 1700,                                       // "a long day... I'll make you some tea"
            14 => t >= 1200 && t < 2000,                           // "a quiet dinner tonight"
            15 => t >= 1700 && t < 2100 && !raining && !snowing,   // "the sunset is painting the whole sky"
            16 => raining && !snowing,                             // "Rain again today"
            _ => true
        };
    }

    private static string ResolveMarriedSeasonKey(NPC childNpc, GameLocation? childTerrLoc)
    {
        string season = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        if (season is not ("spring" or "summer" or "fall" or "winter"))
            season = "spring";

        bool islandContext = GrownChildren.GrownChildTerritoryHelper.IsAllSeasonTerritory(childNpc.currentLocation)
            || GrownChildren.GrownChildTerritoryHelper.IsAllSeasonTerritory(childTerrLoc);
        if (islandContext && (season is "fall" or "winter"))
            season = "summer";
        return season;
    }

    private bool TryBuildChildPartnerBanter(
        NPC npc1,
        NPC npc2,
        out NPC childNpc,
        out NPC partnerNpc,
        out BanterConversationData? convo)
    {
        childNpc = npc1;
        partnerNpc = npc2;
        convo = null;

        var reg = GrownChildren.GrownChildRegistryService.Instance;
        GrownChildren.GrownChildProfile? profile = null;

        if (reg.TryGetProfile(npc1.Name, out var p1) && p1 != null
            && p1.CourtshipStage >= 1
            && !string.IsNullOrWhiteSpace(p1.PartnerNpcId)
            && string.Equals(p1.PartnerNpcId, npc2.Name, StringComparison.OrdinalIgnoreCase))
        {
            childNpc = npc1;
            partnerNpc = npc2;
            profile = p1;
        }
        else if (reg.TryGetProfile(npc2.Name, out var p2) && p2 != null
            && p2.CourtshipStage >= 1
            && !string.IsNullOrWhiteSpace(p2.PartnerNpcId)
            && string.Equals(p2.PartnerNpcId, npc1.Name, StringComparison.OrdinalIgnoreCase))
        {
            childNpc = npc2;
            partnerNpc = npc1;
            profile = p2;
        }

        if (profile == null)
            return false;

        bool isMarried = profile.IsMarried;
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string farmerName = owner?.displayName ?? owner?.Name ?? "Farmer";
        var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, profile.EffectiveTerritoryLocationName);

        var tokens = new
        {
            childName = profile.DisplayName,
            partnerName = partnerNpc.displayName ?? partnerNpc.Name,
            parentTitle,
            farmerName,
            location = childLocLabel
        };

        if (isMarried && profile.IsExpansionActive && Game1.random.NextDouble() < 0.48)
        {
            var empVariants = Enumerable.Range(1, EmpirePartnerBanterVariants).ToList();
            var empFresh = empVariants.Where(v => !_recentConversationIds.Contains($"gc_empire_partner_v{v}")).ToList();
            var empPool = empFresh.Count > 0 ? empFresh : empVariants;
            int empChosen = empPool[Game1.random.Next(empPool.Count)];

            convo = new BanterConversationData
            {
                Id = $"gc_empire_partner_v{empChosen}",
                ChildSafe = true,
                Turns = new List<BanterTurnData>
                {
                    BuildLocalizedI18nTurn("A", $"grown_child.empire_partner.v{empChosen}.t1", tokens, 20),
                    BuildLocalizedI18nTurn("B", $"grown_child.empire_partner.v{empChosen}.t2", tokens, 20),
                    BuildLocalizedI18nTurn("A", $"grown_child.empire_partner.v{empChosen}.t3", tokens, 32)
                }
            };
            return true;
        }

        // Couple Heart & Banter Pack: married couples sometimes chat about the current season (spring/summer/fall/winter).
        // Island / all-season territories never see snow or falling leaves, so fall/winter fall back to the summer talk there.
        if (isMarried && Game1.random.NextDouble() < MarriedSeasonBanterChance)
        {
            string season = ResolveMarriedSeasonKey(childNpc, childTerrLoc);
            string seasonId = $"gc_married_season_{season}";
            if (!_recentConversationIds.Contains(seasonId))
            {
                convo = new BanterConversationData
                {
                    Id = seasonId,
                    ChildSafe = true,
                    Turns = new List<BanterTurnData>
                    {
                        BuildLocalizedI18nTurn("B", $"grown_child.married_season.{season}.t1", tokens, 20),
                        BuildLocalizedI18nTurn("A", $"grown_child.married_season.{season}.t2", tokens, 20),
                        BuildLocalizedI18nTurn("B", $"grown_child.married_season.{season}.t3", tokens, 32)
                    }
                };
                return true;
            }
        }

        int maxVariants = isMarried ? MarriedBanterVariants : CourtshipBanterVariants;
        string prefix = isMarried ? "grown_child.married_banter" : "grown_child.courtship.visit_banter";
        string idPrefix = isMarried ? "gc_married_banter_v" : "gc_courtship_banter_v";

        // v9.3.12 Married variants that name a time of day or the weather only play when it fits (v2/4/6/8/12/17/18 always do)
        GameLocation? banterLoc = childNpc.currentLocation;
        var variants = Enumerable.Range(1, maxVariants)
            .Where(v => isMarried ? IsMarriedBanterVariantInContext(v, banterLoc) : IsForThisVisit(v, profile))
            .ToList();
        var fresh = variants.Where(v => !_recentConversationIds.Contains($"{idPrefix}{v}")).ToList();
        var pool = fresh.Count > 0 ? fresh : variants;
        int chosen = pool[Game1.random.Next(pool.Count)];

        convo = new BanterConversationData
        {
            Id = $"{idPrefix}{chosen}",
            ChildSafe = true,
            Turns = new List<BanterTurnData>
            {
                BuildLocalizedI18nTurn("B", $"{prefix}.v{chosen}.t1", tokens, 20),
                BuildLocalizedI18nTurn("A", $"{prefix}.v{chosen}.t2", tokens, 20),
                BuildLocalizedI18nTurn("B", $"{prefix}.v{chosen}.t3", tokens, 32)
            }
        };
        return true;
    }

    public bool TryTriggerCourtshipOrMarriedBanter(
        GrownChildren.GrownChildProfile profile,
        NPC childNpc,
        NPC partnerNpc,
        bool isMarried,
        ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || childNpc?.currentLocation == null || partnerNpc?.currentLocation == null)
            return false;
        if (childNpc.currentLocation != partnerNpc.currentLocation)
            return false;

        var loc = childNpc.currentLocation;
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        _activeSessions.RemoveAll(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase));
        return StartBanterInternal(
            childNpc,
            partnerNpc,
            loc,
            isCompanionChat: false,
            witnessName: owner?.displayName ?? owner?.Name ?? "Farmer",
            gameTick: gameTick,
            isTestSession: true);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.8.0 Dedicated Sibling <-> Sibling Banter (8 3-Turn Conversations)
    // ─────────────────────────────────────────────────────────────────────────

    private static bool IsSiblingPair(
        NPC npc1,
        NPC npc2,
        out GrownChildren.GrownChildProfile? profA,
        out GrownChildren.GrownChildProfile? profB)
    {
        profA = null;
        profB = null;
        if (npc1 == null || npc2 == null || string.Equals(npc1.Name, npc2.Name, StringComparison.OrdinalIgnoreCase))
            return false;

        var reg = GrownChildren.GrownChildRegistryService.Instance;
        if (reg.TryGetProfile(npc1.Name, out var p1) && p1 != null
            && reg.TryGetProfile(npc2.Name, out var p2) && p2 != null)
        {
            if (Game1.IsMultiplayer && p1.OwnerFarmerId != p2.OwnerFarmerId)
                return false;

            profA = p1;
            profB = p2;
            return true;
        }
        return false;
    }

    private bool TryBuildSiblingBanter(
        NPC npc1,
        NPC npc2,
        out NPC sibA,
        out NPC sibB,
        out BanterConversationData? convo)
    {
        sibA = npc1;
        sibB = npc2;
        convo = null;

        if (!IsSiblingPair(npc1, npc2, out var profA, out var profB) || profA == null || profB == null)
            return false;

        var owner = Game1.GetPlayer(profA.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(profA, owner);
        string spouseParentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profA, owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);

        bool canUseEmpireSiblings = profA.IsIndependent && profB.IsIndependent
            && (profA.IsExpansionActive
                || profB.IsExpansionActive
                || !string.Equals(profA.EffectiveTerritoryLocationName, profB.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase));
        if (canUseEmpireSiblings && Game1.random.NextDouble() < 0.50)
        {
            var locA = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(profA);
            var locB = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(profB);
            string locLabel1 = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(locA, profA.EffectiveTerritoryLocationName);
            string locLabel2 = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(locB, profB.EffectiveTerritoryLocationName);

            var empVariants = new List<int> { 1, 2, 3, 4 };
            var empFresh = empVariants.Where(v => !_recentConversationIds.Contains($"gc_empire_siblings_v{v}")).ToList();
            var empPool = empFresh.Count > 0 ? empFresh : empVariants;
            int empChosen = empPool[Game1.random.Next(empPool.Count)];

            var empTokens = new
            {
                child1 = profA.DisplayName,
                child2 = profB.DisplayName,
                location1 = locLabel1,
                location2 = locLabel2,
                parentTitle
            };
            convo = new BanterConversationData
            {
                Id = $"gc_empire_siblings_v{empChosen}",
                ChildSafe = true,
                Turns = new List<BanterTurnData>
                {
                    BuildLocalizedI18nTurn("A", $"grown_child.empire_siblings.v{empChosen}.t1", empTokens, 32),
                    BuildLocalizedI18nTurn("B", $"grown_child.empire_siblings.v{empChosen}.t2", empTokens, 56),
                    BuildLocalizedI18nTurn("A", $"grown_child.empire_siblings.v{empChosen}.t3", empTokens, 20)
                }
            };
            return true;
        }

        // Eligible pool: v1..v6 always valid; v7 mentions cottage/romance/marriage when applicable; v8 plans surprise dinner for parents!
        var candidates = new List<int> { 1, 2, 3, 4, 5, 6, 8 };
        if (GrownChildren.GrownChildMarriageService.AreInLove(profA) || GrownChildren.GrownChildMarriageService.AreInLove(profB))
            candidates.Add(7);

        var fresh = candidates.Where(v => !_recentConversationIds.Contains($"gc_sibling_banter_v{v}")).ToList();
        var pool = fresh.Count > 0 ? fresh : candidates;
        int chosen = pool[Game1.random.Next(pool.Count)];

        var tokens = new
        {
            childA = profA.DisplayName,
            childB = profB.DisplayName,
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle
        };

        string keyBase = $"grown_child.sibling_banter.v{chosen}";

        convo = new BanterConversationData
        {
            Id = $"gc_sibling_banter_v{chosen}",
            ChildSafe = true,
            Turns = new List<BanterTurnData>
            {
                BuildLocalizedI18nTurn("A", $"{keyBase}.t1", tokens, 32),
                BuildLocalizedI18nTurn("B", $"{keyBase}.t2", tokens, 56),
                BuildLocalizedI18nTurn("A", $"{keyBase}.t3", tokens, 20)
            }
        };
        return true;
    }

    public bool TryTriggerSiblingBanterForQa(out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player?.currentLocation == null)
        {
            report = "Host-only QA command requires a loaded world.";
            return false;
        }

        var profiles = GrownChildren.GrownChildRegistryService.Instance.GetAllProfiles()
            .OrderBy(p => p.SlotIndex)
            .ToList();
        if (profiles.Count < 2)
        {
            report = "Need at least 2 grown children. Run `vb_gc_siblings spawn_second [Name] [male|female] [farmer|rancher]` first!";
            return false;
        }

        var npcA = Game1.getCharacterFromName(profiles[0].ChildNpcId, mustBeVillager: false);
        var npcB = Game1.getCharacterFromName(profiles[1].ChildNpcId, mustBeVillager: false);
        var loc = Game1.player.currentLocation;
        if (npcA == null || npcB == null)
        {
            report = "Could not find both sibling NPCs in world.";
            return false;
        }

        Point pt = Game1.player.TilePoint;
        Point tileA = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(pt.X - 1, pt.Y + 1), pt, npcA);
        Point tileB = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(pt.X + 1, pt.Y + 1), pt, npcB);
        if (tileA == Point.Zero) tileA = new Point(Math.Max(1, pt.X - 1), pt.Y);
        if (tileB == Point.Zero || tileB == tileA) tileB = new Point(pt.X + 1, pt.Y);

        Game1.warpCharacter(npcA, loc.NameOrUniqueName, tileA.ToVector2());
        Game1.warpCharacter(npcB, loc.NameOrUniqueName, tileB.ToVector2());

        _activeSessions.RemoveAll(s => string.Equals(s.LocationName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase));
        bool ok = StartBanterInternal(
            npcA,
            npcB,
            loc,
            isCompanionChat: false,
            witnessName: Game1.player.displayName ?? Game1.player.Name ?? "Farmer",
            gameTick: ModEntry.CurrentTick,
            isTestSession: true);

        report = ok
            ? $"Started Sibling<->Sibling banter: '{npcA.displayName}' <-> '{npcB.displayName}' on '{loc.NameOrUniqueName}'!"
            : "Failed to start sibling banter.";
        return ok;
    }
}
