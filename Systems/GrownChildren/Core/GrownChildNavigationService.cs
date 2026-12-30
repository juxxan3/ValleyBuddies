using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Pathfinding;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Action returned by <see cref="GrownChildNavigationService.TickNavigationWatchdog"/> when the caller
/// (such as MultiMap) needs to synchronize waypoints or cleanly release an exhausted leg.
/// </summary>
public enum NavigationWatchdogAction
{
    None,
    ReplanRequested,
    AbortOrAdvanceLeg
}

/// <summary>
/// v9.4.0 Unified movement &amp; anti-stuck authority for grown children and their cohabiting partners (ZERO teleports / ZERO snaps).
/// - Single entry point (`TryAssignPath`) using aligned stacks (`BuildAlignedPathStack`) and optional dynamic-entity soft penalty (+80).
/// - Unified 3-tier watchdog (`TickNavigationWatchdog`, throttled every 15 ticks via `ModEntry.CurrentTick`, Host-only):
///   * Drift check (`CheckPathControllerDrift`) on every watchdog tick (Halt/replan only, never coordinate snaps).
///   * Tier 1 (45 ticks / ~0.75s without >= 8px progress): Real Cardinal Sidestep Walk (`TryCardinalSidestepWalk`) —
///     physically walks 1–2 tiles Right / Left / Up / Down via a real `PathFindController` to step around the obstacle
///     (prioritizing perpendiculars with anti-bounce penalty against `Opposite(LastSidestepDir)`, then 1 step back),
///     then immediately recalculates A* toward `mapGoal`.
///   * Tier 2 (135 ticks / ~2.25s in a 1-tile bottleneck): bounded 180-tick (3.0s) `TemporaryPassThrough` window +
///     `farmerPassesThrough = true` (entity-only pass-through verified against static walkability in `PathfindingSafetyPatches` —
///     NEVER clips walls/furniture/cliffs/closed fences) while continuing to walk normally.
///   * Tier 3 (300 ticks / ~5.0s or `MaxIntermediateLegReplans = 8` with no physical exit): natural halt + clean arbiter release
///     with 30s destination cooldown (`WasJourneyRecentlyExhausted`), ZERO teleports.
/// </summary>
public sealed class GrownChildNavigationService
{
    public static GrownChildNavigationService Instance { get; } = new();

    public const int DynamicEntitySoftPenalty = 80;
    public const ulong WatchdogThrottleTicks = 15UL;
    public const float ProgressThresholdPixels = 8f;
    public const int Level1SidestepStuckTicks = 45;
    public const int Level1OscillationSidestepTicks = 90;
    public const ulong SidestepFinishTimeoutTicks = 45UL;
    public const int SidestepStallCutoffTicks = 30;
    public const int MaxSidestepAttemptsBeforePassThrough = 2;
    public const int Level2PassThroughStuckTicks = 135;
    public const int Level2NoNetProgressTicks = 150;
    public const ulong TemporaryPassThroughDurationTicks = 180UL;
    public const int Level3ExhaustStuckTicks = 300;
    public const int Level3NoNetProgressTicks = 420;
    public const int MaxIntermediateLegReplans = 8;
    public const ulong DefaultExhaustedCooldownTicks = 1800UL; // 30s cooldown before retrying same failed destination
    // v9.5.0 (M-02): tiles a stuck NPC physically could not enter are remembered per NPC + map for 60 s and treated as hard
    // blocks by the A* (cleared on map change), so a replan routes AROUND a static obstacle the A* cannot see.
    public const ulong LearnedBlockedTileTtlTicks = 3600UL;
    public const int MaxLearnedBlockedTilesPerNpc = 16;
    // v9.5.0 (M-03): after a non-intermediate Tier 3 abort, the same goal on the same map is not re-assigned for 10 s.
    public const ulong SameGoalAbortCooldownTicks = 600UL;
    // v9.5.0 (M-10): watch entries untouched for 3 s (caller stopped without ClearWatch) start fresh instead of inheriting
    // stale stuck ticks. Every watchdog caller ticks at <= 30-tick cadence, so a live watch is never considered stale.
    public const ulong StaleWatchTicks = 180UL;

    private sealed class NavWatchState
    {
        public string LocationName { get; set; } = string.Empty;
        public Point GoalTile { get; set; }
        public Vector2 LastPosition { get; set; }
        public Vector2 ProgressAnchorPosition { get; set; }
        public ulong LastCheckedTick { get; set; }
        public float BestDistToGoal { get; set; } = float.MaxValue;
        public int StuckTicks { get; set; }
        public int NoNetProgressTicks { get; set; }
        public int ReplanCount { get; set; }
        public bool Level1DetourAttempted { get; set; }
        public bool Level2PassThroughAttempted { get; set; }
        public int LastSidestepDir { get; set; } = -1; // 0=Up, 1=Right, 2=Down, 3=Left
        public int SidestepAttempts { get; set; }
        public bool IsExecutingSidestep { get; set; }
        public Point SidestepTargetTile { get; set; }
        public ulong SidestepStartedTick { get; set; }
        public ulong SidestepTimeoutTicks { get; set; } = SidestepFinishTimeoutTicks;
        public int SidestepStuckTicks { get; set; }
    }

    private readonly Dictionary<string, NavWatchState> _watchByNpc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _tempPassThroughUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _forcedFarmerPassesThrough = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (ulong Tick, string FailedFinalMap)> _exhaustedJourneyByNpc = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _expiredKeyScratch = new(8);

    private sealed class LearnedBlockSet
    {
        public string LocationName = string.Empty;
        public readonly Dictionary<Point, ulong> ExpiryByTile = new();
    }

    private readonly Dictionary<string, LearnedBlockSet> _learnedBlockedByNpc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string LocationName, Point Goal, ulong Tick)> _recentGoalAbortByNpc = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Point> _learnedExpiredScratch = new(8);

    private GrownChildNavigationService() { }

    /// <summary>
    /// O(1) fast-path query called from `PathfindingSafetyPatches.IsCollidingPosition_Postfix`.
    /// </summary>
    public bool IsTemporaryPassThroughActive(string? npcName)
    {
        if (_tempPassThroughUntilTick.Count == 0 || string.IsNullOrWhiteSpace(npcName))
            return false;

        if (!_tempPassThroughUntilTick.TryGetValue(npcName, out ulong untilTick))
            return false;

        return ModEntry.CurrentTick < untilTick;
    }

    /// <summary>
    /// Returns true if this NPC's previous multi-map journey recently hit an unrecoverable intermediate stall
    /// toward the same destination (or any destination when <paramref name="targetFinalMap"/> is null)
    /// and must respect a cooldown before retrying.
    /// </summary>
    public bool WasJourneyRecentlyExhausted(
        string? npcName,
        ulong gameTick,
        ulong windowTicks = DefaultExhaustedCooldownTicks,
        string? targetFinalMap = null)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return false;
        if (!_exhaustedJourneyByNpc.TryGetValue(npcName, out var entry))
            return false;
        if (gameTick >= entry.Tick + windowTicks)
        {
            _exhaustedJourneyByNpc.Remove(npcName);
            return false;
        }
        if (!string.IsNullOrWhiteSpace(targetFinalMap)
            && !string.IsNullOrWhiteSpace(entry.FailedFinalMap)
            && !string.Equals(entry.FailedFinalMap, targetFinalMap, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    public void ClearExhaustedJourney(string? npcName)
    {
        if (!string.IsNullOrWhiteSpace(npcName))
            _exhaustedJourneyByNpc.Remove(npcName);
    }

    /// <summary>
    /// v9.5.0 (M-02): unexpired learned-blocked tiles of <paramref name="npcName"/> on <paramref name="loc"/> (null when none).
    /// A different map clears the memory (it is per map). Called once per A* run, never per frame.
    /// </summary>
    public HashSet<Point>? GetLearnedBlockedTiles(string? npcName, GameLocation? loc)
    {
        if (_learnedBlockedByNpc.Count == 0 || string.IsNullOrWhiteSpace(npcName) || loc == null)
            return null;
        if (!_learnedBlockedByNpc.TryGetValue(npcName, out var set))
            return null;

        string locName = loc.NameOrUniqueName ?? string.Empty;
        if (!string.Equals(set.LocationName, locName, StringComparison.OrdinalIgnoreCase))
        {
            _learnedBlockedByNpc.Remove(npcName);
            return null;
        }

        ulong now = ModEntry.CurrentTick;
        _learnedExpiredScratch.Clear();
        HashSet<Point>? result = null;
        foreach (var kv in set.ExpiryByTile)
        {
            if (now >= kv.Value)
            {
                _learnedExpiredScratch.Add(kv.Key);
                continue;
            }
            result ??= new HashSet<Point>(set.ExpiryByTile.Count);
            result.Add(kv.Key);
        }
        for (int i = 0; i < _learnedExpiredScratch.Count; i++)
            set.ExpiryByTile.Remove(_learnedExpiredScratch[i]);
        _learnedExpiredScratch.Clear();
        if (set.ExpiryByTile.Count == 0)
            _learnedBlockedByNpc.Remove(npcName);
        return result;
    }

    /// <summary>
    /// Remembers the tile the NPC is physically failing to enter (the next path step) when no living entity stands on it,
    /// so the next A* routes around a static obstacle the planner cannot see (furniture edge, map prop, modded tile).
    /// </summary>
    private void LearnBlockedTileAhead(NPC npc, GameLocation loc, Point mapGoal, ulong gameTick)
    {
        if (string.IsNullOrWhiteSpace(npc.Name))
            return;

        Point cur = npc.TilePoint;
        var (dx, dy) = DirectionToDelta(ResolveBlockedDirection(npc, cur, mapGoal));
        Point ahead = new(cur.X + dx, cur.Y + dy);
        if (ahead == mapGoal || ahead == cur)
            return;

        // Living entities are handled by the soft penalty / Tier 2 pass-through, never learned as static blocks.
        var entities = CollectDynamicEntityTiles(loc, npc, mapGoal);
        if (entities != null && entities.Contains(ahead))
            return;

        // v13.0.0 A weed, twig or small stone is cleared a moment later: remembering it as a wall sent the child around for a minute.
        if (GrownChildTrail.CanClear(loc, ahead.ToVector2()))
            return;

        string locName = loc.NameOrUniqueName ?? string.Empty;
        if (!_learnedBlockedByNpc.TryGetValue(npc.Name, out var set)
            || !string.Equals(set.LocationName, locName, StringComparison.OrdinalIgnoreCase))
        {
            set = new LearnedBlockSet { LocationName = locName };
            _learnedBlockedByNpc[npc.Name] = set;
        }

        if (set.ExpiryByTile.Count >= MaxLearnedBlockedTilesPerNpc && !set.ExpiryByTile.ContainsKey(ahead))
        {
            // Drop the entry closest to expiring so the memory stays bounded.
            Point oldest = ahead;
            ulong oldestExpiry = ulong.MaxValue;
            foreach (var kv in set.ExpiryByTile)
            {
                if (kv.Value < oldestExpiry)
                {
                    oldestExpiry = kv.Value;
                    oldest = kv.Key;
                }
            }
            set.ExpiryByTile.Remove(oldest);
        }

        set.ExpiryByTile[ahead] = gameTick + LearnedBlockedTileTtlTicks;
    }

    private bool IsSameGoalAbortCoolingDown(string npcName, string locName, Point goalTile, ulong gameTick)
    {
        if (!_recentGoalAbortByNpc.TryGetValue(npcName, out var entry))
            return false;
        if (gameTick >= entry.Tick + SameGoalAbortCooldownTicks)
        {
            _recentGoalAbortByNpc.Remove(npcName);
            return false;
        }
        return string.Equals(entry.LocationName, locName, StringComparison.OrdinalIgnoreCase)
            && Math.Abs(entry.Goal.X - goalTile.X) + Math.Abs(entry.Goal.Y - goalTile.Y) <= 1;
    }

    /// <summary>
    /// Computes (or reuses) a viewport-free A* path, builds an axis-aligned stack (`BuildAlignedPathStack`),
    /// assigns `PathFindController(nonDestructivePathing = true)`, and arms watch tracking.
    /// </summary>
    public bool TryAssignPath(
        NPC? npc,
        GameLocation? loc,
        Point goalTile,
        bool avoidOccupiedTiles = false,
        int maxExpansions = 6500,
        bool avoidWarpTiles = false,
        bool requireExactGoal = false,
        int speed = 2,
        List<Point>? precomputedPath = null,
        bool preserveWatchProgress = false)
    {
        return TryAssignPathInternal(
            npc,
            loc,
            goalTile,
            avoidOccupiedTiles,
            maxExpansions,
            avoidWarpTiles,
            requireExactGoal,
            speed,
            precomputedPath,
            preserveWatchProgress,
            out _,
            out _);
    }

    private bool TryAssignPathInternal(
        NPC? npc,
        GameLocation? loc,
        Point goalTile,
        bool avoidOccupiedTiles,
        int maxExpansions,
        bool avoidWarpTiles,
        bool requireExactGoal,
        int speed,
        List<Point>? precomputedPath,
        bool preserveWatchProgress,
        out bool hitExpansionBudget,
        out bool hadSoftBlockedEntities)
    {
        hitExpansionBudget = false;
        hadSoftBlockedEntities = false;
        if (!Context.IsMainPlayer || npc == null || loc == null)
            return false;

        // v9.5.0 (M-03): a goal that just ended in a Tier 3 abort is not hammered again for 10 s (no abort-restart loop).
        if (!string.IsNullOrWhiteSpace(npc.Name)
            && IsSameGoalAbortCoolingDown(npc.Name, loc.NameOrUniqueName ?? string.Empty, goalTile, ModEntry.CurrentTick))
        {
            return false;
        }

        List<Point>? path = precomputedPath;
        if (path == null || path.Count <= 1)
        {
            HashSet<Point>? softBlocked = avoidOccupiedTiles
                ? CollectDynamicEntityTiles(loc, npc, goalTile)
                : null;
            hadSoftBlockedEntities = softBlocked != null && softBlocked.Count > 0;
            path = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(
                loc,
                npc.TilePoint,
                goalTile,
                npc,
                out hitExpansionBudget,
                maxExpansions: maxExpansions,
                avoidWarpTiles: avoidWarpTiles,
                requireExactGoal: requireExactGoal,
                softBlockedEntities: softBlocked);
        }

        if (path == null || path.Count <= 1)
            return false;

        var stack = GrownChildHouseholdRoutineService.BuildAlignedPathStack(loc, npc, path);
        if (stack.Count == 0)
            return false;

        npc.Halt();
        npc.speed = speed > 0 ? speed : 2;
        npc.addedSpeed = 0;
        npc.controller = new PathFindController(stack, loc, npc, path[^1])
        {
            nonDestructivePathing = true
        };

        EnsureWatchStateForAssignment(npc, loc, goalTile, ModEntry.CurrentTick, preserveWatchProgress);
        return npc.controller != null;
    }

    /// <summary>
    /// Collects tiles currently occupied by living dynamic entities (villagers, pets, farmers, farm animals)
    /// on <paramref name="loc"/>, excluding <paramref name="selfNpc"/>'s own tile and <paramref name="goalTile"/>.
    /// </summary>
    public static HashSet<Point>? CollectDynamicEntityTiles(GameLocation? loc, NPC? selfNpc, Point goalTile)
    {
        if (loc == null)
            return null;

        HashSet<Point>? blocked = null;
        Point selfTile = selfNpc != null ? selfNpc.TilePoint : new Point(int.MinValue, int.MinValue);

        void TryAdd(Point pt)
        {
            if (pt == selfTile || pt == goalTile)
                return;
            blocked ??= new HashSet<Point>(16);
            blocked.Add(pt);
        }

        if (loc.characters != null)
        {
            for (int i = 0; i < loc.characters.Count; i++)
            {
                var ch = loc.characters[i];
                if (ch == null || ReferenceEquals(ch, selfNpc) || ch.IsInvisible || ch.isSleeping.Value)
                    continue;
                TryAdd(ch.TilePoint);
            }
        }

        if (loc.farmers != null)
        {
            foreach (var farmer in loc.farmers)
            {
                if (farmer == null || farmer.hidden.Value)
                    continue;
                TryAdd(farmer.TilePoint);
            }
        }

        if (loc.animals != null && loc.animals.Length > 0)
        {
            foreach (var animal in loc.animals.Values)
            {
                if (animal == null)
                    continue;
                TryAdd(animal.TilePoint);
            }
        }

        return blocked;
    }

    /// <summary>
    /// Unified 3-tier navigation watchdog (Host-only, throttled every 15 ticks via <paramref name="gameTick"/>, ZERO teleports).
    /// Handles axis-latch drift, Tier 1 real cardinal sidestep walking (0.75s), Tier 2 bounded living-entity pass-through (2.25s),
    /// and Tier 3 clean natural halt &amp; leg release (5.0s or 8 replans).
    /// </summary>
    public NavigationWatchdogAction TickNavigationWatchdog(
        NPC? npc,
        GameLocation? loc,
        Point mapGoal,
        ulong gameTick,
        bool isIntermediateLeg = false,
        int externalReplanCount = 0,
        GrownChildProfile? profile = null,
        bool allowLevel3Recovery = true,
        int maxExpansions = 6500,
        int speed = 2,
        string? targetFinalMap = null)
    {
        if (!Context.IsMainPlayer || npc == null || loc == null || string.IsNullOrWhiteSpace(npc.Name))
            return NavigationWatchdogAction.None;

        ExpireTemporaryPassThroughIfNeeded(npc.Name, npc, gameTick);

        string npcKey = npc.Name;
        string locName = loc.NameOrUniqueName ?? string.Empty;

        if (!_watchByNpc.TryGetValue(npcKey, out var state))
        {
            state = new NavWatchState
            {
                LocationName = locName,
                GoalTile = mapGoal,
                LastPosition = npc.Position,
                ProgressAnchorPosition = npc.Position,
                LastCheckedTick = gameTick,
                BestDistToGoal = Vector2.Distance(npc.Tile, mapGoal.ToVector2())
            };
            _watchByNpc[npcKey] = state;
            return NavigationWatchdogAction.None;
        }

        // v9.5.0 (M-10): an entry nobody ticked for > 3 s belongs to a caller that stopped without ClearWatch:
        // restart it fresh instead of inheriting stale StuckTicks (which escalated Tier 1/2/3 prematurely).
        bool staleWatch = gameTick > state.LastCheckedTick + StaleWatchTicks;
        bool mapChanged = !string.Equals(state.LocationName, locName, StringComparison.OrdinalIgnoreCase);
        if (mapChanged || staleWatch)
        {
            if (_tempPassThroughUntilTick.Remove(npcKey) || _forcedFarmerPassesThrough.Contains(npcKey))
            {
                RestoreFarmerPassesThroughIfForced(npcKey, npc);
            }
            if (mapChanged)
                _learnedBlockedByNpc.Remove(npcKey);
            state.LocationName = locName;
            state.GoalTile = mapGoal;
            state.LastPosition = npc.Position;
            state.ProgressAnchorPosition = npc.Position;
            state.LastCheckedTick = gameTick;
            state.BestDistToGoal = Vector2.Distance(npc.Tile, mapGoal.ToVector2());
            state.StuckTicks = 0;
            state.NoNetProgressTicks = 0;
            state.ReplanCount = 0;
            state.Level1DetourAttempted = false;
            state.Level2PassThroughAttempted = false;
            state.LastSidestepDir = -1;
            state.SidestepAttempts = 0;
            state.IsExecutingSidestep = false;
            state.SidestepTargetTile = Point.Zero;
            state.SidestepStartedTick = 0UL;
            state.SidestepTimeoutTicks = SidestepFinishTimeoutTicks;
            state.SidestepStuckTicks = 0;
            return NavigationWatchdogAction.None;
        }

        if (gameTick < state.LastCheckedTick + WatchdogThrottleTicks)
            return NavigationWatchdogAction.None;

        int deltaTicks = (int)Math.Min(60UL, Math.Max(WatchdogThrottleTicks, gameTick - state.LastCheckedTick));
        state.LastCheckedTick = gameTick;
        if (Vector2.DistanceSquared(state.GoalTile.ToVector2(), mapGoal.ToVector2()) > 2.25f)
        {
            state.BestDistToGoal = Vector2.Distance(npc.Tile, mapGoal.ToVector2());
            state.ProgressAnchorPosition = npc.Position;
            state.NoNetProgressTicks = 0;
        }
        state.GoalTile = mapGoal;

        // Track genuine spatial progress (either >= 1.5 tiles closer to mapGoal OR >= 3.0 tiles displaced from anchor
        // along a healthy wide A* detour around ponds/buildings) so micro-oscillation cannot starve Tier 2/Tier 3.
        float liveDistToGoal = Vector2.Distance(npc.Tile, mapGoal.ToVector2());
        bool improvedTowardGoal = liveDistToGoal <= state.BestDistToGoal - 1.5f;
        bool displacedAlongDetour = Vector2.Distance(npc.Position, state.ProgressAnchorPosition) >= 192f;
        if (improvedTowardGoal)
        {
            state.BestDistToGoal = liveDistToGoal;
            state.ProgressAnchorPosition = npc.Position;
            state.NoNetProgressTicks = 0;
            state.ReplanCount = 0;
            state.SidestepAttempts = 0;
            state.LastSidestepDir = -1;
            state.Level2PassThroughAttempted = false;
        }
        else if (displacedAlongDetour)
        {
            state.ProgressAnchorPosition = npc.Position;
            state.NoNetProgressTicks = 0;
        }
        else
        {
            state.NoNetProgressTicks += deltaTicks;
        }

        if (loc.IsOutdoors)
            NpcActionExecutor.AutoOpenNearbyGate(loc, npc);

        // 0. Unified DriftGuard (prevents +X moveRight latches and off-path controllers without coordinate snaps)
        var drift = GrownChildHouseholdRoutineService.CheckPathControllerDrift(npc);
        if (drift == GrownChildHouseholdRoutineService.PathControllerDriftVerdict.DirectionLatch)
        {
            npc.Halt();
        }
        else if (drift == GrownChildHouseholdRoutineService.PathControllerDriftVerdict.OffPath)
        {
            npc.controller = null;
            npc.Halt();
            state.IsExecutingSidestep = false;
            state.SidestepTargetTile = Point.Zero;
            state.SidestepStuckTicks = 0;
            state.ReplanCount++;
            TryAssignPath(npc, loc, mapGoal, avoidOccupiedTiles: true, maxExpansions: maxExpansions, speed: speed, preserveWatchProgress: true);
            return NavigationWatchdogAction.ReplanRequested;
        }

        // 0B. Continuation of an active real cardinal sidestep walk: once the 1–2 tile sidestep finishes, stalls, or
        // reaches its dynamic timeout, immediately resume normal A* toward mapGoal WITHOUT resetting SidestepAttempts
        // or NoNetProgressTicks unless BestDistToGoal genuinely improved.
        if (state.IsExecutingSidestep)
        {
            float sidestepMovedPx = Vector2.Distance(npc.Position, state.LastPosition);
            if (sidestepMovedPx >= ProgressThresholdPixels)
            {
                state.LastPosition = npc.Position;
                state.SidestepStuckTicks = 0;
            }
            else
            {
                state.SidestepStuckTicks += deltaTicks;
            }

            ulong timeoutTicks = Math.Max(SidestepFinishTimeoutTicks, state.SidestepTimeoutTicks);
            bool arrivedSidestep = Vector2.Distance(npc.Tile, state.SidestepTargetTile.ToVector2()) <= 0.65f;
            bool timedOutSidestep = gameTick >= state.SidestepStartedTick + timeoutTicks;
            bool stalledSidestep = state.SidestepStuckTicks >= SidestepStallCutoffTicks;
            if (arrivedSidestep || npc.controller == null || timedOutSidestep || stalledSidestep)
            {
                state.IsExecutingSidestep = false;
                state.SidestepTargetTile = Point.Zero;
                state.SidestepStuckTicks = 0;
                state.LastPosition = npc.Position;
                state.StuckTicks = 0;

                bool resumed = TryAssignPathInternal(
                    npc,
                    loc,
                    mapGoal,
                    avoidOccupiedTiles: true,
                    maxExpansions: maxExpansions,
                    avoidWarpTiles: false,
                    requireExactGoal: false,
                    speed: speed,
                    precomputedPath: null,
                    preserveWatchProgress: true,
                    out bool resumeHitBudget,
                    out bool resumeHadSoft);

                if (!resumed && resumeHadSoft && resumeHitBudget)
                {
                    TryAssignPath(
                        npc,
                        loc,
                        mapGoal,
                        avoidOccupiedTiles: false,
                        maxExpansions: maxExpansions,
                        speed: speed,
                        preserveWatchProgress: true);
                }

                return NavigationWatchdogAction.ReplanRequested;
            }

            return NavigationWatchdogAction.None;
        }

        // 1. Real pixel progress check: >= 8px clears local StuckTicks; oscillation without net progress still escalates
        //    through Tier 1 sidestep (1.5s), Tier 2 entity pass-through (2.5s), and Tier 3 clean release (7.0s).
        float movedPx = Vector2.Distance(npc.Position, state.LastPosition);
        if (movedPx >= ProgressThresholdPixels)
        {
            state.LastPosition = npc.Position;
            state.StuckTicks = 0;
            if (state.NoNetProgressTicks < Level1OscillationSidestepTicks)
            {
                state.Level1DetourAttempted = false;
                return NavigationWatchdogAction.None;
            }
        }
        else
        {
            state.StuckTicks += deltaTicks;
        }

        int effectiveReplans = Math.Max(externalReplanCount, state.ReplanCount);
        if (isIntermediateLeg && effectiveReplans >= MaxIntermediateLegReplans)
        {
            npc.controller = null;
            npc.Halt();
            MarkJourneyExhausted(npcKey, gameTick, targetFinalMap);
            ClearWatch(npcKey, npc);
            return NavigationWatchdogAction.AbortOrAdvanceLeg;
        }

        // Tier 1 (~0.75s / 45 stuck ticks OR 1.5s / 90 oscillating ticks without net progress):
        // Real Cardinal Sidestep Walk (Right / Left / Up / Down) -> then resume A*
        if ((state.StuckTicks >= Level1SidestepStuckTicks || state.NoNetProgressTicks >= Level1OscillationSidestepTicks)
            && !state.Level1DetourAttempted)
        {
            state.Level1DetourAttempted = true;
            state.ReplanCount++;

            // v9.5.0 (M-02): physically pinned (not just oscillating) -> remember the tile ahead as a static block for 60 s
            if (state.StuckTicks >= Level1SidestepStuckTicks)
                LearnBlockedTileAhead(npc, loc, mapGoal, gameTick);

            if (loc.IsOutdoors && profile != null)
            {
                GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(loc, npc, profile, mapGoal.ToVector2(), gameTick);
            }

            if (state.SidestepAttempts < MaxSidestepAttemptsBeforePassThrough
                && TryCardinalSidestepWalk(npc, loc, mapGoal, profile, state, gameTick, speed))
            {
                // Sidestep controller is now actively walking 1–2 tiles; once it arrives/stalls/times out,
                // block 0B immediately recalculates A* toward mapGoal without jumping or teleporting.
                return NavigationWatchdogAction.None;
            }

            // Bottleneck (all 3 escape sides blocked or entity directly ahead) or sidestep quota spent ->
            // single clean detour replan, preserving StuckTicks & NoNetProgressTicks so Tier 2 escalates promptly.
            bool replanned = TryAssignPathInternal(
                npc,
                loc,
                mapGoal,
                avoidOccupiedTiles: true,
                maxExpansions: maxExpansions,
                avoidWarpTiles: false,
                requireExactGoal: false,
                speed: speed,
                precomputedPath: null,
                preserveWatchProgress: true,
                out bool hitExpansionBudget,
                out bool hadSoftBlocked);

            // Never run a redundant A* when open.Count == 0 proved static unreachability
            if (!replanned && hadSoftBlocked && hitExpansionBudget)
            {
                TryAssignPath(
                    npc,
                    loc,
                    mapGoal,
                    avoidOccupiedTiles: false,
                    maxExpansions: maxExpansions,
                    speed: speed,
                    preserveWatchProgress: true);
            }

            return NavigationWatchdogAction.ReplanRequested;
        }

        return TickNavigationWatchdogDeepRecovery(npc, loc, mapGoal, gameTick, isIntermediateLeg, allowLevel3Recovery, maxExpansions, speed, targetFinalMap, npcKey, locName, state);
    }

    /// <summary>Second half of <see cref="TickNavigationWatchdog"/>: tiers 2 and 3 of the recovery.</summary>
    private NavigationWatchdogAction TickNavigationWatchdogDeepRecovery(
        NPC npc, GameLocation loc, Point mapGoal, ulong gameTick, bool isIntermediateLeg, bool allowLevel3Recovery,
        int maxExpansions, int speed, string? targetFinalMap, string npcKey, string locName, NavWatchState state)
    {
        // Tier 2 (~2.25s / 135 stuck ticks, OR 2.5s / 150 ticks without net progress, OR 1.0s stuck after sidestep quota spent):
        // activate bounded 180-tick (3.0s) TemporaryPassThrough + farmerPassesThrough strictly for living dynamic entities
        // (NEVER walls, furniture, or closed fences) while walking normally.
        bool readyForTier2 = state.StuckTicks >= Level2PassThroughStuckTicks
            || state.NoNetProgressTicks >= Level2NoNetProgressTicks
            || (state.SidestepAttempts >= MaxSidestepAttemptsBeforePassThrough && state.StuckTicks >= 60);
        if (readyForTier2 && !state.Level2PassThroughAttempted)
        {
            state.Level2PassThroughAttempted = true;
            ActivateTemporaryPassThrough(npc, gameTick);

            if (npc.controller == null)
            {
                TryAssignPath(
                    npc,
                    loc,
                    mapGoal,
                    avoidOccupiedTiles: false,
                    maxExpansions: maxExpansions,
                    speed: speed,
                    preserveWatchProgress: true);
            }

            return NavigationWatchdogAction.None;
        }

        // Tier 3 (~5.0s / 300 stuck ticks OR 7.0s / 420 ticks without net progress):
        // route genuinely walled off with no physical exit -> natural halt & clean release (ZERO teleports)
        if (allowLevel3Recovery
            && (state.StuckTicks >= Level3ExhaustStuckTicks || state.NoNetProgressTicks >= Level3NoNetProgressTicks))
        {
            state.StuckTicks = 0;
            state.NoNetProgressTicks = 0;
            state.ProgressAnchorPosition = npc.Position;
            state.Level1DetourAttempted = false;
            state.Level2PassThroughAttempted = false;
            state.ReplanCount++;

            if (isIntermediateLeg)
            {
                npc.controller = null;
                npc.Halt();
                MarkJourneyExhausted(npcKey, gameTick, targetFinalMap);
                ClearWatch(npcKey, npc);
                return NavigationWatchdogAction.AbortOrAdvanceLeg;
            }

            if (state.ReplanCount >= 3)
            {
                npc.controller = null;
                npc.Halt();
                LearnBlockedTileAhead(npc, loc, mapGoal, gameTick);
                _recentGoalAbortByNpc[npcKey] = (locName, mapGoal, gameTick);
                ClearWatch(npcKey, npc);
                return NavigationWatchdogAction.AbortOrAdvanceLeg;
            }

            TryAssignPath(
                npc,
                loc,
                mapGoal,
                avoidOccupiedTiles: true,
                maxExpansions: maxExpansions,
                speed: speed,
                preserveWatchProgress: true);
            return NavigationWatchdogAction.ReplanRequested;
        }

        return NavigationWatchdogAction.None;
    }

    /// <summary>
    /// Periodic cleanup (called from `GrownChildrenModuleHost.OnUpdateTicked`, throttled every 15 ticks)
    /// so `TemporaryPassThrough` and `farmerPassesThrough` ALWAYS expire cleanly even if a caller yielded mid-walk.
    /// </summary>
    public void TickExpirations(ulong gameTick)
    {
        if (!Context.IsMainPlayer || _tempPassThroughUntilTick.Count == 0 || gameTick % WatchdogThrottleTicks != 0)
            return;

        _expiredKeyScratch.Clear();
        foreach (var kv in _tempPassThroughUntilTick)
        {
            if (gameTick >= kv.Value)
                _expiredKeyScratch.Add(kv.Key);
        }

        for (int i = 0; i < _expiredKeyScratch.Count; i++)
        {
            string npcName = _expiredKeyScratch[i];
            _tempPassThroughUntilTick.Remove(npcName);
            RestoreFarmerPassesThroughIfForced(npcName, npc: null);
        }
        _expiredKeyScratch.Clear();
    }

    public void ClearWatch(string? npcName, NPC? npc = null)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return;

        _watchByNpc.Remove(npcName);
        if (_tempPassThroughUntilTick.Remove(npcName))
        {
            RestoreFarmerPassesThroughIfForced(npcName, npc);
        }
        else if (_forcedFarmerPassesThrough.Contains(npcName))
        {
            RestoreFarmerPassesThroughIfForced(npcName, npc);
        }
    }

    public void Reset()
    {
        if (_forcedFarmerPassesThrough.Count > 0 && Context.IsWorldReady)
        {
            _expiredKeyScratch.Clear();
            foreach (string npcName in _forcedFarmerPassesThrough)
                _expiredKeyScratch.Add(npcName);

            for (int i = 0; i < _expiredKeyScratch.Count; i++)
            {
                RestoreFarmerPassesThroughIfForced(_expiredKeyScratch[i], npc: null);
            }
            _expiredKeyScratch.Clear();
        }

        _watchByNpc.Clear();
        _tempPassThroughUntilTick.Clear();
        _forcedFarmerPassesThrough.Clear();
        _exhaustedJourneyByNpc.Clear();
        _learnedBlockedByNpc.Clear();
        _recentGoalAbortByNpc.Clear();
    }

    private void EnsureWatchStateForAssignment(NPC npc, GameLocation loc, Point goalTile, ulong gameTick, bool preserveWatchProgress)
    {
        if (string.IsNullOrWhiteSpace(npc.Name))
            return;

        string locName = loc.NameOrUniqueName ?? string.Empty;
        if (_watchByNpc.TryGetValue(npc.Name, out var existing))
        {
            // v9.5.0 (M-03): callers that periodically re-assign the SAME goal on the SAME map (schedule every 10 min,
            // careers, cohabitation, indoor routine) no longer reset the escalation; a fresh or stale context still resets.
            bool sameMap = string.Equals(existing.LocationName, locName, StringComparison.OrdinalIgnoreCase);
            bool sameGoal = Math.Abs(existing.GoalTile.X - goalTile.X) + Math.Abs(existing.GoalTile.Y - goalTile.Y) <= 1;
            bool fresh = gameTick <= existing.LastCheckedTick + StaleWatchTicks;
            bool sameContext = sameMap && (preserveWatchProgress || (sameGoal && fresh));
            existing.LocationName = locName;
            existing.GoalTile = goalTile;
            // Assigning a normal path always supersedes any prior cardinal sidestep state
            existing.IsExecutingSidestep = false;
            existing.SidestepTargetTile = Point.Zero;
            existing.SidestepStuckTicks = 0;
            if (!sameContext)
            {
                existing.LastPosition = npc.Position;
                existing.ProgressAnchorPosition = npc.Position;
                existing.LastCheckedTick = gameTick;
                existing.BestDistToGoal = Vector2.Distance(npc.Tile, goalTile.ToVector2());
                existing.StuckTicks = 0;
                existing.NoNetProgressTicks = 0;
                existing.ReplanCount = 0;
                existing.Level1DetourAttempted = false;
                existing.Level2PassThroughAttempted = false;
                existing.LastSidestepDir = -1;
                existing.SidestepAttempts = 0;
                existing.IsExecutingSidestep = false;
                existing.SidestepTargetTile = Point.Zero;
                existing.SidestepStartedTick = 0UL;
                existing.SidestepTimeoutTicks = SidestepFinishTimeoutTicks;
                existing.SidestepStuckTicks = 0;
            }
            return;
        }

        _watchByNpc[npc.Name] = new NavWatchState
        {
            LocationName = locName,
            GoalTile = goalTile,
            LastPosition = npc.Position,
            ProgressAnchorPosition = npc.Position,
            LastCheckedTick = gameTick,
            BestDistToGoal = Vector2.Distance(npc.Tile, goalTile.ToVector2())
        };
    }

    private void ActivateTemporaryPassThrough(NPC npc, ulong gameTick)
    {
        if (string.IsNullOrWhiteSpace(npc.Name))
            return;

        _tempPassThroughUntilTick[npc.Name] = gameTick + TemporaryPassThroughDurationTicks;
        if (!npc.farmerPassesThrough)
        {
            npc.farmerPassesThrough = true;
            _forcedFarmerPassesThrough.Add(npc.Name);
        }
    }

    private void ExpireTemporaryPassThroughIfNeeded(string npcName, NPC? npc, ulong gameTick)
    {
        if (_tempPassThroughUntilTick.TryGetValue(npcName, out ulong untilTick) && gameTick >= untilTick)
        {
            _tempPassThroughUntilTick.Remove(npcName);
            RestoreFarmerPassesThroughIfForced(npcName, npc);
        }
    }

    private void RestoreFarmerPassesThroughIfForced(string npcName, NPC? npc)
    {
        if (!_forcedFarmerPassesThrough.Remove(npcName))
            return;

        // Do not strip farmerPassesThrough if NpcActionExecutor currently manages this NPC as an active companion
        if (NpcActionExecutor.Instance.IsManagedCompanion(npcName))
            return;

        var target = npc ?? (Context.IsWorldReady ? Game1.getCharacterFromName(npcName, mustBeVillager: false) : null);
        if (target != null)
            target.farmerPassesThrough = false;
    }

    private void MarkJourneyExhausted(string npcName, ulong gameTick, string? failedFinalMap)
    {
        _exhaustedJourneyByNpc[npcName] = (gameTick, failedFinalMap ?? string.Empty);
    }

    private static (int dx, int dy) DirectionToDelta(int dir)
    {
        return dir switch
        {
            0 => (0, -1), // Up
            1 => (1, 0),  // Right
            2 => (0, 1),  // Down
            _ => (-1, 0)  // Left (3)
        };
    }

    private static int OppositeDirection(int dir) => (dir + 2) & 3;

    private static int ResolveBlockedDirection(NPC npc, Point cur, Point mapGoal)
    {
        var stack = npc.controller?.pathToEndPoint;
        if (stack != null && stack.Count > 0)
        {
            Point next = stack.Peek();
            int ndx = next.X - cur.X;
            int ndy = next.Y - cur.Y;
            if (ndx != 0 || ndy != 0)
            {
                return Math.Abs(ndx) >= Math.Abs(ndy)
                    ? (ndx > 0 ? 1 : 3)
                    : (ndy > 0 ? 2 : 0);
            }
        }

        if (npc.FacingDirection >= 0 && npc.FacingDirection <= 3)
            return npc.FacingDirection;

        int gdx = mapGoal.X - cur.X;
        int gdy = mapGoal.Y - cur.Y;
        if (gdx != 0 || gdy != 0)
        {
            return Math.Abs(gdx) >= Math.Abs(gdy)
                ? (gdx > 0 ? 1 : 3)
                : (gdy > 0 ? 2 : 0);
        }

        return 2;
    }

    /// <summary>
    /// Tier 1 Real Cardinal Sidestep Walk (ZERO teleports / ZERO snaps):
    /// Evaluates the 4 true cardinal directions (Right / Left / Up / Down), prioritizing the 2 perpendiculars
    /// to the blocked heading (penalizing `Opposite(LastSidestepDir)` to prevent left-right bounce and preferring
    /// proximity to `mapGoal` + open forward lane), with 1 step back if both perpendiculars are blocked.
    /// Assigns a real 1–2 tile `PathFindController` so the NPC visibly walks around the obstacle.
    /// </summary>
    private static bool TryCardinalSidestepWalk(
        NPC npc,
        GameLocation loc,
        Point mapGoal,
        GrownChildProfile? profile,
        NavWatchState state,
        ulong gameTick,
        int speed)
    {
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        if (mapW <= 2 || mapH <= 2)
            return false;

        Point cur = npc.TilePoint;
        int blockedDir = ResolveBlockedDirection(npc, cur, mapGoal);
        var blockedDelta = DirectionToDelta(blockedDir);

        HashSet<Point>? reachFilter = null;
        if (!loc.IsOutdoors)
        {
            var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(loc);
            if (indoorReach.Count > 0)
                reachFilter = indoorReach;
        }
        else if (profile != null)
        {
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (loc is Farm || (terrLoc != null && ReferenceEquals(loc, terrLoc)))
            {
                var reach = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
                if (reach.Count > 0)
                    reachFilter = reach;
            }
        }

        // Collect ALL living dynamic entities on the map (sentinel goalTile ensures no living entity is excluded)
        HashSet<Point>? dynamicEntities = CollectDynamicEntityTiles(loc, npc, new Point(int.MinValue, int.MinValue));

        bool IsClearForSidestep(Point pt)
        {
            if (pt.X < 0 || pt.Y < 0 || pt.X >= mapW || pt.Y >= mapH)
                return false;
            if (reachFilter != null && !reachFilter.Contains(pt))
                return false;
            if (dynamicEntities != null && dynamicEntities.Contains(pt))
                return false;

            Rectangle tileRect = new(pt.X * 64 + 8, pt.Y * 64 + 32, 48, 32);
            return GrownChildHouseholdRoutineService.IsTilePhysicallyClearForPassThrough(loc, pt, tileRect, npc);
        }

        // 1. Evaluate the 2 perpendicular cardinal directions first (e.g., blocked Down/Up -> try Right & Left)
        int perpA = (blockedDir + 1) & 3;
        int perpB = (blockedDir + 3) & 3;
        int chosenDir = -1;
        Point chosenStep1 = Point.Zero;
        Point chosenStep2 = Point.Zero;
        bool useTwoTiles = false;
        float bestScore = float.NegativeInfinity;

        ReadOnlySpan<int> perpDirs = stackalloc int[] { perpA, perpB };
        for (int i = 0; i < perpDirs.Length; i++)
        {
            int dir = perpDirs[i];
            var (dx, dy) = DirectionToDelta(dir);
            Point step1 = new(cur.X + dx, cur.Y + dy);
            if (!IsClearForSidestep(step1))
                continue;

            float score = -Vector2.DistanceSquared(step1.ToVector2(), mapGoal.ToVector2());

            // Strong anti-bounce penalty so the child never oscillates Left <-> Right or Up <-> Down
            if (state.LastSidestepDir >= 0 && dir == OppositeDirection(state.LastSidestepDir))
                score -= 100000f;

            // Bonus when the forward lane opens immediately beside step1 (obstacle ends here)
            Point aheadFromStep1 = new(step1.X + blockedDelta.dx, step1.Y + blockedDelta.dy);
            bool opensAfterOne = IsClearForSidestep(aheadFromStep1);
            if (opensAfterOne)
                score += 250f;

            // Optional smooth 2-tile sidestep if the obstacle is 2 tiles wide (e.g. bench/porch/table)
            bool candTwoTiles = false;
            Point candStep2 = Point.Zero;
            if (!opensAfterOne)
            {
                Point step2 = new(cur.X + dx * 2, cur.Y + dy * 2);
                if (IsClearForSidestep(step2))
                {
                    Point aheadFromStep2 = new(step2.X + blockedDelta.dx, step2.Y + blockedDelta.dy);
                    if (IsClearForSidestep(aheadFromStep2))
                    {
                        score += 120f;
                        candTwoTiles = true;
                        candStep2 = step2;
                    }
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                chosenDir = dir;
                chosenStep1 = step1;
                chosenStep2 = candStep2;
                useTwoTiles = candTwoTiles;
            }
        }

        // 2. If both perpendicular sides are closed (corner/flowerpot/porch jamb), try 1 step backward ONLY when NOT
        // blocked by a living entity in a 1-tile bottleneck (for living-entity bottlenecks, yield straight to Tier 2
        // TemporaryPassThrough instead of moonwalking backward) and NEVER chain repeated backward steps.
        Point aheadTile = new(cur.X + blockedDelta.dx, cur.Y + blockedDelta.dy);
        bool blockedByLivingEntity = dynamicEntities != null && dynamicEntities.Contains(aheadTile);
        if (chosenDir < 0 && !blockedByLivingEntity)
        {
            int backDir = OppositeDirection(blockedDir);
            if (state.LastSidestepDir != backDir)
            {
                var (bdx, bdy) = DirectionToDelta(backDir);
                Point backStep = new(cur.X + bdx, cur.Y + bdy);
                if (IsClearForSidestep(backStep))
                {
                    chosenDir = backDir;
                    chosenStep1 = backStep;
                    useTwoTiles = false;
                }
            }
        }

        if (chosenDir < 0)
            return false;

        var sidestepPath = useTwoTiles
            ? new List<Point>(3) { cur, chosenStep1, chosenStep2 }
            : new List<Point>(2) { cur, chosenStep1 };

        var stack = GrownChildHouseholdRoutineService.BuildAlignedPathStack(loc, npc, sidestepPath);
        if (stack.Count == 0)
            return false;

        int effSpeed = speed > 0 ? speed : 2;
        npc.Halt();
        npc.speed = effSpeed;
        npc.addedSpeed = 0;
        npc.controller = new PathFindController(stack, loc, npc, sidestepPath[^1])
        {
            nonDestructivePathing = true
        };

        if (npc.controller == null)
            return false;

        int tilesCount = useTwoTiles ? 2 : 1;
        ulong dynamicTimeout = (ulong)Math.Ceiling((tilesCount * 64.0) / Math.Max(1, effSpeed)) + 25UL;
        state.IsExecutingSidestep = true;
        state.SidestepTargetTile = sidestepPath[^1];
        state.SidestepStartedTick = gameTick;
        state.SidestepTimeoutTicks = Math.Max(SidestepFinishTimeoutTicks, dynamicTimeout);
        state.SidestepStuckTicks = 0;
        state.LastPosition = npc.Position;
        state.LastSidestepDir = chosenDir;
        state.SidestepAttempts++;
        state.StuckTicks = 0;
        state.Level1DetourAttempted = false;
        return true;
    }
}
