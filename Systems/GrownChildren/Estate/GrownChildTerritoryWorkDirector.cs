using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Machines;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.4.0 Act 3 Multitask Territory Work Director:
/// Coordinates physical, real-time work for expanded grown children (<see cref="GrownChildProfile.IsExpansionActive"/>)
/// when at least one online player is present in the child's territory or owned estate building:
/// - Controlled Forestry (09:00-16:00): gathers strictly validated natural debris & wild trees inside territory,
///   accumulating persistent WoodCount / StoneCount / FiberCount (daily cap 18/child shared with OffscreenSim).
/// - Artisan Production (08:00-17:00): harvests ready child-owned BigCraftable machines in territory and owned Sheds,
///   crediting exact vanilla <c>sellToStorePrice()</c> under ledger kind <c>"sale_artisan"</c>.
/// 100% Host-authoritative, 0 Game1.viewport, 0 Game1.ticks, 0 Harmony patches.
/// </summary>
public sealed class GrownChildTerritoryWorkDirector
{
    public static GrownChildTerritoryWorkDirector Instance { get; } = new();

    public const int MaxDailyForestryGathers = 18;
    public const int MaxDailyZoneClearingActions = 60;
    /// <summary>v9.0.0 New-zone work: clearing starts as soon as the child steps into the territory in the morning.</summary>
    public const int ZoneClearingStartTime = 630;
    public const int ZoneClearingEndTime = 1630;
    private const int ZoneClearingRadarWindowMinutes = 30;
    private const ulong TickInterval = 10UL;
    private const ulong UpdatePhaseOffset = 8UL;
    private const int DefaultNoBoundsScanRadius = 20;
    private const int MaxStuckTicks = 90;
    /// <summary>v9.3.9 Zone clearing stuck budget (~5 s, same as vanilla PathFindController's 5000 ms give-up).</summary>
    private const int ZoneClearingMaxStuckTicks = 300;
    /// <summary>v9.3.9 Short per-worker skip after one failed walk (the tile is retried later the same day).</summary>
    private const ulong ZoneClearingRetrySkipTicks = 900UL;
    /// <summary>v9.3.9 A target is blacklisted for the rest of the day only after this many failed walks.</summary>
    private const int ZoneClearingFailuresBeforeDailyBlacklist = 2;
    /// <summary>v9.3.9 Consecutive empty scans before the zone counts as exhausted for the next 30 in-game minutes.</summary>
    private const int ZoneClearingEmptyScansBeforeExhausted = 3;

    // Natural large resource clumps that block an expansion zone (vanilla ResourceClump ids)
    private const int ClumpLargeStumpId = 600;
    private const int ClumpHollowLogId = 602;
    private const int ClumpBoulderId = 672;

    private enum DirectorOrderKind
    {
        ForestryResource,
        ArtisanHarvest,
        ArtisanReload,
        FishPondHarvest,
        ZoneClearing
    }

    /// <summary>Material family produced by clearing one natural obstacle of an expansion zone.</summary>
    public enum ZoneObstacleKind
    {
        None = 0,
        Weeds,
        Twig,
        Stone,
        WildTree,
        LargeStump,
        HollowLog,
        Boulder,
        /// <summary>v9.0.0 Tall wild grass (TerrainFeatures.Grass), cut with a 3x3 scythe sweep (no hay, no gold).</summary>
        Grass
    }

    /// <summary>SDV 1.6 <c>Grass.blueGrass</c>: player-planted Blue Grass is never cut.</summary>
    private const int BlueGrassType = 7;
    /// <summary>Vanilla Scythe weapon id, used only for the swing visual.</summary>
    private const string ScytheToolItemId = "(W)47";

    private sealed class ActiveDirectorOrder
    {
        public DirectorOrderKind Kind { get; init; }
        public string LocationName { get; init; } = string.Empty;
        public Vector2 TargetTile { get; init; }
        public Point StandTile { get; set; }
        public FishPond? TargetPond { get; init; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong StartedTick { get; init; }
        /// <summary>v9.3.12 Last tile seen on a valid controller walk (snap-back target after an off-path drift).</summary>
        public Point? LastOnPathTile { get; set; }
    }

    private readonly Dictionary<string, ActiveDirectorOrder> _activeOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _pauseUntilTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _forestryGathersTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _zoneClearsTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastZoneClearTimeOfDayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _zoneScanCooldownUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<Point, ulong>> _skippedTilesByChild = new(StringComparer.OrdinalIgnoreCase);
    // v9.3.3 Daily blacklist of unreachable ZoneClearing targets (cleared ONLY on OnDayStarted / OnReturnedToTitle / OnSaveLoaded)
    private readonly HashSet<(string LocName, int X, int Y)> _unreachableClearTilesToday = new();
    private readonly HashSet<string> _didArtisanBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didForestryBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    // v9.0 "Sparks of life" (RAM only, reset every morning / save load / title; no save fields)
    private readonly HashSet<string> _didClearLandSparkToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didClearDoneCelebrationToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didSavingDreamRollToday = new(StringComparer.OrdinalIgnoreCase);

    private const int ClearLandSparkVariants = 3;
    private const int ClearDoneVariants = 2;
    private const int SavingDreamVariants = 4;
    private const double SavingDreamChancePerWorkAction = 0.08;

    // v9.3.8 Simple Wavefront BFS + Immediate Adjacent Reach (0 LINQ, reusable buffers, exact BFS pathing)
    private const int MaxWaveBfsNodes = 32768;
    private const ulong ClearingBreatherMinTicks = 8UL;
    private const ulong ClearingBreatherMaxTicks = 12UL;

    // v9.3.9 Continuous clearing session marker (value = tick of the last session refresh): a child keeps control between
    // cuts AND across short empty scans while real zone work remains, so Schedule / SocialStroll never pull them back to
    // the door mid-session. Closed explicitly (ClearClearingSession) when the zone is exhausted, the window ends, the cap
    // is reached, or the child leaves / yields the territory.
    private readonly Dictionary<string, ulong> _clearingBreatherUntilByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _emptyScanStrikesByWorker = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _zoneExhaustedUntilTimeByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Worker, Point Tile), int> _clearWalkFailuresToday = new();
    private readonly Queue<Point> _bfsQueue = new(1024);
    private readonly Dictionary<Point, int> _bfsDist = new(2048);
    private readonly Dictionary<Point, Point> _bfsParent = new(2048);
    private readonly Dictionary<Point, ResourceClump> _waveClumpMap = new(64);
    private readonly HashSet<Point> _waveEvaluatedTargets = new(256);

    private GrownChildTerritoryWorkDirector() { }

    public bool HasActivePhysicalWork(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;
        if (_activeOrders.ContainsKey(childNpcId))
            return true;
        // v9.3.9 Hold control for the whole clearing session (between cuts and across short empty scans), so
        // Schedule / SocialStroll / MiniFarm never steal the NPC or reset npc.controller mid-session.
        return _clearingBreatherUntilByChild.ContainsKey(childNpcId)
            && Game1.timeOfDay >= ZoneClearingStartTime && Game1.timeOfDay <= ZoneClearingEndTime
            && CanClearMoreZoneObstaclesToday(childNpcId)
            && !IsZoneExhaustedNow(childNpcId);
    }

    public bool HasActivePhysicalOrder(string? childNpcId) => HasActivePhysicalWork(childNpcId);

    /// <summary>v9.3.9 True while the child holds an open clearing session (used by the partner to stay on task).</summary>
    public bool HasOpenClearingSession(string? childNpcId)
        => !string.IsNullOrWhiteSpace(childNpcId) && HasActivePhysicalWork(childNpcId);

    private void OpenClearingSession(string childNpcId, ulong gameTick)
    {
        if (CanClearMoreZoneObstaclesToday(childNpcId) && Game1.timeOfDay <= ZoneClearingEndTime)
            _clearingBreatherUntilByChild[childNpcId] = gameTick;
        else
            ClearClearingSession(childNpcId);
    }

    private void ClearClearingSession(string? childNpcId)
    {
        if (!string.IsNullOrWhiteSpace(childNpcId))
            _clearingBreatherUntilByChild.Remove(childNpcId);
    }

    /// <summary>v9.3.9 True while the last scans found nothing reachable (re-checked after 30 in-game minutes).</summary>
    public bool IsZoneExhaustedNow(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId)
            && _zoneExhaustedUntilTimeByChild.TryGetValue(childNpcId, out int until)
            && Game1.timeOfDay < until;
    }

    /// <summary>
    /// v9.3.9 Registers one empty scan for <paramref name="workerKey"/>; returns true once the strikes reach
    /// <see cref="ZoneClearingEmptyScansBeforeExhausted"/> (the strike counter is then reset).
    /// </summary>
    private bool RegisterEmptyScan(string workerKey)
    {
        int n = (_emptyScanStrikesByWorker.TryGetValue(workerKey, out int c) ? c : 0) + 1;
        if (n >= ZoneClearingEmptyScansBeforeExhausted)
        {
            _emptyScanStrikesByWorker.Remove(workerKey);
            return true;
        }
        _emptyScanStrikesByWorker[workerKey] = n;
        return false;
    }

    private void MarkZoneExhausted(string childNpcId)
    {
        int minutes = ToMinutesOfDay(Game1.timeOfDay) + 30;
        _zoneExhaustedUntilTimeByChild[childNpcId] = (minutes / 60) * 100 + (minutes % 60);
        _pendingZoneWorkCache.Remove(childNpcId);
    }

    /// <summary>
    /// v9.3.9 One failed walk to a clearing target: short per-worker skip first, daily blacklist only after
    /// <see cref="ZoneClearingFailuresBeforeDailyBlacklist"/> failures on the same tile.
    /// </summary>
    private void RegisterClearWalkFailure(string workerKey, string locName, Point tile, ulong gameTick)
    {
        var key = (workerKey, tile);
        int n = (_clearWalkFailuresToday.TryGetValue(key, out int c) ? c : 0) + 1;
        _clearWalkFailuresToday[key] = n;
        MarkTileTemporarilySkipped(workerKey, tile, gameTick + ZoneClearingRetrySkipTicks);
        if (n >= ZoneClearingFailuresBeforeDailyBlacklist)
            MarkTileUnreachableClearToday(locName, tile.X, tile.Y);
    }

    /// <summary>
    /// v9.3.9 True while the walker is only momentarily held (tool swing pause, or a farmer / another NPC right next to
    /// them, which vanilla collision treats as solid): such ticks count toward the stuck budget at a reduced rate.
    /// </summary>
    private static bool IsTransientlyBlocked(GameLocation loc, NPC npc)
    {
        if (npc.movementPause > 0)
            return true;
        Vector2 me = npc.Tile;
        foreach (var f in loc.farmers)
        {
            if (f != null && Vector2.DistanceSquared(f.Tile, me) <= 2.3f)
                return true;
        }
        for (int i = 0; i < loc.characters.Count; i++)
        {
            var other = loc.characters[i];
            if (other != null && !ReferenceEquals(other, npc) && !other.IsInvisible
                && Vector2.DistanceSquared(other.Tile, me) <= 1.1f)
                return true;
        }
        return false;
    }

    public int GetDailyForestryCount(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        return _forestryGathersTodayByChild.TryGetValue(childNpcId, out int count) ? count : 0;
    }

    public bool CanGatherMoreForestryToday(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && GetDailyForestryCount(childNpcId) < MaxDailyForestryGathers;
    }

    public void RecordForestryGatherToday(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _forestryGathersTodayByChild[childNpcId] = GetDailyForestryCount(childNpcId) + 1;
    }

    public void ClearActiveOrderForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _activeOrders.Remove(childNpcId);
        ClearClearingSession(childNpcId);
        // New bounds / new map: allow an immediate rescan of the zone (and a fresh pending-work answer for the schedule)
        _zoneScanCooldownUntilTick.Remove(childNpcId);
        _pendingZoneWorkCache.Remove(childNpcId);
        _pastureCache.Remove(childNpcId);
        _skippedTilesByChild.Remove(childNpcId);
        _emptyScanStrikesByWorker.Remove(childNpcId);
        _zoneExhaustedUntilTimeByChild.Remove(childNpcId);
        ClearPartnerZoneStateForChild(childNpcId, resetDailyCount: false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.0.0 Married partner helps clear the zone (Host-only, RAM-only, same safety rules and Backpack as the child)
    // ─────────────────────────────────────────────────────────────────────────

    public const int MaxDailyPartnerZoneClears = 40;
    /// <summary>Added to a candidate's squared distance when it lies within 1 tile of the co-worker's reserved tile.</summary>
    private const int CoWorkerNearReservationPenalty = 1 << 20;
    /// <summary>A partner reservation older than this (partner left the map / stopped being ticked) is ignored.</summary>
    private const ulong PartnerReservationStaleTicks = 120UL;

    private sealed class PartnerZoneOrder
    {
        public Vector2 TargetTile { get; init; }
        public Point StandTile { get; set; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong LastTickedTick { get; set; }
        /// <summary>v9.3.12 Last tile seen on a valid controller walk (snap-back target after an off-path drift).</summary>
        public Point? LastOnPathTile { get; set; }
    }

    private readonly Dictionary<string, PartnerZoneOrder> _partnerZoneOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _partnerZoneClearsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerZonePauseUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerZoneScanCooldownUntilTick = new(StringComparer.OrdinalIgnoreCase);
    // v9.3.9 Partners holding position on task during a short empty-scan retry (keyed by child id)
    private readonly HashSet<string> _partnerIdleOnTask = new(StringComparer.OrdinalIgnoreCase);

    private static string PartnerSkipKey(string childNpcId) => "partner:" + childNpcId;

    public int GetPartnerZoneClearsToday(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _partnerZoneClearsToday.TryGetValue(childNpcId, out int c) ? c : 0;
    }

    public bool CanPartnerClearMoreZoneToday(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && GetPartnerZoneClearsToday(childNpcId) < MaxDailyPartnerZoneClears;
    }

    /// <summary>Counts one partner clear (physical or offscreen) and returns today's partner total.</summary>
    public int RecordPartnerZoneClearToday(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        int n = GetPartnerZoneClearsToday(childNpcId) + 1;
        _partnerZoneClearsToday[childNpcId] = n;
        return n;
    }

    /// <summary>The tile the married partner is currently walking to / clearing for this child, or null.</summary>
    public Vector2? GetActivePartnerZoneClearTile(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || !_partnerZoneOrders.TryGetValue(childNpcId, out var order))
            return null;
        return ModEntry.CurrentTick <= order.LastTickedTick + PartnerReservationStaleTicks ? order.TargetTile : null;
    }

    /// <summary>The tile the child's own physical zone-clearing order targets, or null.</summary>
    public Vector2? GetActiveChildZoneClearTile(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeOrders.TryGetValue(childNpcId, out var order)
            || order.Kind != DirectorOrderKind.ZoneClearing)
            return null;
        return order.TargetTile;
    }

    public bool HasActivePartnerZoneOrder(string? childNpcId) => GetActivePartnerZoneClearTile(childNpcId).HasValue;

    /// <summary>Drops the partner's order, pause and scan cooldown (and optionally today's partner count).</summary>
    public void ClearPartnerZoneStateForChild(string? childNpcId, bool resetDailyCount)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _partnerZoneOrders.Remove(childNpcId);
        _partnerZonePauseUntilTick.Remove(childNpcId);
        _partnerZoneScanCooldownUntilTick.Remove(childNpcId);
        _partnerIdleOnTask.Remove(childNpcId);
        _emptyScanStrikesByWorker.Remove(PartnerSkipKey(childNpcId));
        _skippedTilesByChild.Remove(PartnerSkipKey(childNpcId));
        if (resetDailyCount)
            _partnerZoneClearsToday.Remove(childNpcId);
    }

    /// <summary>
    /// v9.3.4 Cancels any active ZoneClearing order for <paramref name="childNpcId"/> and their partner
    /// (leaving Artisan/FishPond/Forestry orders untouched) and resets zone scan cooldowns.
    /// </summary>
    public void ClearZoneClearingOrdersForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;

        if (_activeOrders.TryGetValue(childNpcId, out var active) && active.Kind == DirectorOrderKind.ZoneClearing)
            _activeOrders.Remove(childNpcId);
        ClearClearingSession(childNpcId);
        _zoneScanCooldownUntilTick.Remove(childNpcId);
        _partnerZoneOrders.Remove(childNpcId);
        _partnerZoneScanCooldownUntilTick.Remove(childNpcId);
        _partnerIdleOnTask.Remove(childNpcId);
        _emptyScanStrikesByWorker.Remove(childNpcId);
        _emptyScanStrikesByWorker.Remove(PartnerSkipKey(childNpcId));
        _zoneExhaustedUntilTimeByChild.Remove(childNpcId);
        _pendingZoneWorkCache.Remove(childNpcId);
    }

    /// <summary>
    /// True when the married partner may physically clear the child's zone right now: Act 3 zone eligible, 06:30-16:30,
    /// no storm or festival, partner awake and visible on the territory map, not recruited by a player, partner daily
    /// cap not reached, and a player is on that map (otherwise the offscreen batch covers it with 0 A*).
    /// Town / shop duty is decided by the caller's household schedule (the partner is then not on the map at all).
    /// </summary>
    public bool CanPartnerHelpClearZoneNow(GameLocation? terrLoc, NPC? partner, GrownChildProfile? profile)
    {
        return Context.IsMainPlayer
            && terrLoc != null && partner != null && profile != null
            && profile.IsMarried
            && string.Equals(partner.Name, profile.PartnerNpcId, StringComparison.OrdinalIgnoreCase)
            && IsZonePreparationEligible(profile)
            && Game1.timeOfDay >= ZoneClearingStartTime && Game1.timeOfDay <= ZoneClearingEndTime
            && !Game1.isLightning && !Utility.isFestivalDay()
            && ReferenceEquals(partner.currentLocation, terrLoc)
            && !partner.IsInvisible && !partner.isSleeping.Value
            && GrownChildControlArbiter.GetActiveOwner(partner.Name) != ChildControlOwner.CompanionOrJob
            && CanPartnerClearMoreZoneToday(profile.ChildNpcId)
            && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(terrLoc);
    }

    /// <summary>
    /// One partner zone-clearing step (called by the cohabitation loop every <paramref name="tickInterval"/> ticks).
    /// Picks the obstacle nearest to the partner (never the child's active tile), walks there with the Director's A*
    /// (grass walkable, anti-stuck watchdog, per-partner skipped tiles), then clears it through the exact same
    /// <see cref="TryClearExpansionZoneObstacle"/> as the child (3x3 scythe sweep for grass/weeds, pickaxe, axe), storing
    /// every material in the child's Backpack. Returns true while the partner is busy (walking, working or in the short
    /// pause after a clear), so the follow-child stroll yields; false when there is nothing to do.
    /// </summary>
    public bool TickPartnerZoneClearing(GameLocation terrLoc, NPC partner, GrownChildProfile profile, ulong gameTick, int tickInterval)
    {
        string id = profile?.ChildNpcId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(id) || partner == null || terrLoc == null)
            return false;

        if (!CanPartnerHelpClearZoneNow(terrLoc, partner, profile))
        {
            if (_partnerZoneOrders.Remove(id)
                && GrownChildControlArbiter.GetActiveOwner(partner.Name) != ChildControlOwner.CompanionOrJob)
            {
                partner.controller = null;
                partner.Halt();
            }
            return false;
        }

        // v9.2.1 Partner BFS auto-rescue already runs in Cohabitation.TickPartnerTerritoryHelp right before this call
        // (and periodically in WorkDirector.Update), avoiding duplicate BFS seed lookups in the same tick.

        if (_partnerZoneOrders.TryGetValue(id, out var order))
        {
            order.LastTickedTick = gameTick;
            TickPartnerZoneOrder(terrLoc, partner, profile!, order, gameTick, tickInterval);
            return true;
        }

        if (_partnerZonePauseUntilTick.TryGetValue(id, out ulong pauseUntil) && gameTick < pauseUntil)
            return true;

        string partnerKey = PartnerSkipKey(id);
        Vector2? childTile = GetActiveChildZoneClearTile(id);

        // v9.3.8 Step 1: Immediate adjacent reach (Chebyshev <= 1, ZERO BFS/A*) — execute right on the spot!
        if (TryFindImmediateAdjacentClearTarget(terrLoc, partner, profile!, partnerKey, gameTick, childTile, out Vector2 immTile, out _))
        {
            partner.controller = null;
            partner.Halt();
            partner.faceGeneralDirection(new Vector2(immTile.X * 64f + 32f, immTile.Y * 64f + 32f));
            bool mutated = TryClearExpansionZoneObstacle(
                terrLoc, immTile, profile!, partner, gameTick,
                playVisualAndAudio: true, out _, out _, out _);
            if (mutated)
            {
                int n = RecordPartnerZoneClearToday(id);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile!, refreshAssetsAndNpc: false);
                if (n % 5 == 0)
                    partner.doEmote(Game1.random.NextDouble() < 0.6 ? 20 : 32);
            }
            else
            {
                // v9.3.9 Never re-pick the same adjacent tile in a loop when nothing could be cut there
                MarkTileTemporarilySkipped(partnerKey, immTile.ToPoint(), gameTick + ZoneClearingRetrySkipTicks);
            }
            _partnerZoneScanCooldownUntilTick.Remove(id);
            _emptyScanStrikesByWorker.Remove(partnerKey);
            _partnerIdleOnTask.Remove(id);
            _partnerZonePauseUntilTick[id] = gameTick + (ulong)Game1.random.Next((int)ClearingBreatherMinTicks, (int)ClearingBreatherMaxTicks + 1);
            return true;
        }

        // v9.3.9 While the child's clearing session is open, a short scan cooldown keeps the partner on task in place
        // (no follow-child round trip between targets); once her own scans keep coming back empty she yields.
        if (_partnerZoneScanCooldownUntilTick.TryGetValue(id, out ulong cooldown) && gameTick < cooldown)
        {
            if (!_partnerIdleOnTask.Contains(id) || !HasOpenClearingSession(id))
            {
                _partnerIdleOnTask.Remove(id);
                return false;
            }
            HoldPartnerOnTask(partner);
            return true;
        }

        // v9.3.8 Step 2: Single wavefront BFS from partner.TilePoint -> mathematically closest target + exact BFS path!
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile!);
        if (TryFindNearestWavefrontBfsTarget(
                terrLoc, partner, profile!, partnerKey, gameTick, reachable, childTile,
                out Vector2 tile, out Point standTile, out List<Point>? bfsPath, out _))
        {
            _emptyScanStrikesByWorker.Remove(partnerKey);
            _partnerIdleOnTask.Remove(id);
            order = new PartnerZoneOrder
            {
                TargetTile = tile,
                StandTile = standTile,
                LastTile = partner.Tile,
                LastTickedTick = gameTick
            };
            _partnerZoneOrders[id] = order;
            if (bfsPath != null && bfsPath.Count > 1)
                AssignAStarPathController(terrLoc, partner, standTile, bfsPath);
            TickPartnerZoneOrder(terrLoc, partner, profile!, order, gameTick, tickInterval);
            return true;
        }

        // v9.3.9 Empty scan: stay on task beside the work while the child's session is open (short 60-tick retry),
        // and only after repeated empty scans hand the partner back to the follow-child / household flow.
        if (HasOpenClearingSession(id) && !RegisterEmptyScan(partnerKey))
        {
            _partnerIdleOnTask.Add(id);
            _partnerZoneScanCooldownUntilTick[id] = gameTick + 60UL;
            HoldPartnerOnTask(partner);
            return true;
        }

        _partnerIdleOnTask.Remove(id);
        _partnerZoneScanCooldownUntilTick[id] = gameTick + 180UL;
        return false;
    }

    /// <summary>v9.3.9 Stops any leftover follow-child walk so the partner waits on task where she is.</summary>
    private static void HoldPartnerOnTask(NPC partner)
    {
        if (partner.controller != null || partner.isMoving())
        {
            partner.controller = null;
            partner.Halt();
        }
    }

    private void TickPartnerZoneOrder(GameLocation terrLoc, NPC partner, GrownChildProfile profile, PartnerZoneOrder order, ulong gameTick, int tickInterval)
    {
        string id = profile.ChildNpcId;

        // Gone already (cleared by the child's sweep / player) or the child just claimed the same tile
        Vector2? childTile = GetActiveChildZoneClearTile(id);
        if (ClassifyZoneObstacle(terrLoc, order.TargetTile, profile, out _) == ZoneObstacleKind.None
            || (childTile.HasValue && childTile.Value == order.TargetTile))
        {
            _partnerZoneOrders.Remove(id);
            partner.controller = null;
            return;
        }

        float distToTarget = Vector2.Distance(partner.Tile, order.TargetTile);
        float distToStand = Vector2.Distance(partner.Tile, order.StandTile.ToVector2());
        if (distToTarget <= 1.65f || distToStand <= 0.85f)
        {
            partner.controller = null;
            partner.Halt();
            partner.faceGeneralDirection(new Vector2(order.TargetTile.X * 64f + 32f, order.TargetTile.Y * 64f + 32f));

            bool mutated = TryClearExpansionZoneObstacle(
                terrLoc, order.TargetTile, profile, partner, gameTick,
                playVisualAndAudio: true, out _, out _, out _);
            _partnerZoneOrders.Remove(id);
            if (mutated)
            {
                int n = RecordPartnerZoneClearToday(id);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                // A happy / loving emote now and then (every 5th clear), never spammed
                if (n % 5 == 0)
                    partner.doEmote(Game1.random.NextDouble() < 0.6 ? 20 : 32);
            }
            // v9.3.8 Snappy natural breather (8-12 ticks) keeping partner active without drift
            _partnerZonePauseUntilTick[id] = gameTick + (ulong)Game1.random.Next((int)ClearingBreatherMinTicks, (int)ClearingBreatherMaxTicks + 1);
            return;
        }

        // v9.3.12 Drift guard (same as the child's): catches a latched +X escape the tile-based watchdog cannot see
        order.LastOnPathTile = ApplyPathDriftGuard(terrLoc, partner, order.LastOnPathTile);

        // v9.3.9 Anti-stuck watchdog (~5 s; tool pauses or a farmer / NPC right beside her count at 1/3 rate)
        if (Vector2.DistanceSquared(partner.Tile, order.LastTile) < 0.01f)
        {
            // A momentary block (tool pause / farmer or NPC beside) counts at 1/3 rate: patient, but never an endless wait
            int step = Math.Max(1, tickInterval);
            order.StuckTicks += IsTransientlyBlocked(terrLoc, partner) ? Math.Max(1, step / 3) : step;
            if (order.StuckTicks >= ZoneClearingMaxStuckTicks)
            {
                AbandonPartnerZoneOrder(terrLoc, partner, id, order, gameTick);
                return;
            }
        }
        else
        {
            order.LastTile = partner.Tile;
            order.StuckTicks = 0;
        }

        // Vanilla drops the controller after 5 s blocked or on a newly placed solid object: re-path once to the same stand
        if (partner.controller == null
            && !TryStartAStarWalk(terrLoc, partner, order.StandTile, maxExpansions: 5500, avoidWarpTiles: true, requireExactGoal: true))
        {
            AbandonPartnerZoneOrder(terrLoc, partner, id, order, gameTick);
        }
    }

    private void AbandonPartnerZoneOrder(GameLocation terrLoc, NPC partner, string childNpcId, PartnerZoneOrder order, ulong gameTick)
    {
        partner.controller = null;
        partner.Halt();
        // v9.3.9 Short retry skip first; daily blacklist only after repeated failures on the same tile
        RegisterClearWalkFailure(PartnerSkipKey(childNpcId), terrLoc.NameOrUniqueName ?? "Farm", order.TargetTile.ToPoint(), gameTick);
        _partnerZoneOrders.Remove(childNpcId);
        _partnerZonePauseUntilTick[childNpcId] = gameTick + ClearingBreatherMinTicks;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.4.0 Expansion Zone Preparation (clear natural obstacles inside TerritoryBounds before building)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// True when <paramref name="profile"/> is an independent Act 3 child with assigned TerritoryBounds and the
    /// GMCM option <c>AllowGrownChildClearBlockingDebris</c> is on. Independent of the 6 DisabledTasks toggles,
    /// so turning any task off never blocks zone preparation (and vice versa).
    /// </summary>
    public static bool IsZonePreparationEligible(GrownChildProfile? profile)
    {
        return profile != null
            && profile.IsIndependent
            && profile.Territory != null
            && ((profile.IsExpansionActive && profile.Territory.HasBounds) || profile.Territory.ClearEntireReachableMap)
            && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false;
    }

    public bool CanClearMoreZoneObstaclesToday(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId)
            && (!_zoneClearsTodayByChild.TryGetValue(childNpcId, out int c) || c < MaxDailyZoneClearingActions);
    }

    // v9.0.0 Pending-zone-work answer cached per child per 10-minute block (schedule / agenda / radar callers; never per frame)
    private readonly Dictionary<string, (int Day, int Block, bool Pending)> _pendingZoneWorkCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True while an independent child with assigned TerritoryBounds still has natural obstacles to clear there and has
    /// not hit today's cap (<see cref="MaxDailyZoneClearingActions"/>). The obstacle scan stops at the first hit and the
    /// answer is cached per 10-minute block, so schedule, agenda and radar can ask freely.
    /// </summary>
    public bool HasPendingZoneClearingWork(GameLocation? loc, GrownChildProfile? profile)
    {
        if (loc == null || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId)
            || !IsZonePreparationEligible(profile)
            || !CanClearMoreZoneObstaclesToday(profile.ChildNpcId)
            || IsZoneExhaustedNow(profile.ChildNpcId))
            return false;

        int day = Game1.Date.TotalDays;
        int block = Game1.timeOfDay / 10;
        if (_pendingZoneWorkCache.TryGetValue(profile.ChildNpcId, out var cached) && cached.Day == day && cached.Block == block)
            return cached.Pending;

        bool pending = CountRemainingZoneObstacles(loc, profile, stopAt: 1) > 0;
        _pendingZoneWorkCache[profile.ChildNpcId] = (day, block, pending);
        return pending;
    }

    /// <summary>Drops the cached pending-zone answer (territory assigned / moved).</summary>
    public void InvalidatePendingZoneWork(string? childNpcId)
    {
        if (!string.IsNullOrWhiteSpace(childNpcId))
            _pendingZoneWorkCache.Remove(childNpcId);
    }

    public void RecordZoneClearToday(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _zoneClearsTodayByChild[childNpcId] = (_zoneClearsTodayByChild.TryGetValue(childNpcId, out int c) ? c : 0) + 1;
        _lastZoneClearTimeOfDayByChild[childNpcId] = Game1.timeOfDay;
    }

    /// <summary>
    /// Live Radar state: true while the child holds a physical zone-clearing order, or cleared an obstacle
    /// (physically or in the offscreen batch) during the last 30 in-game minutes.
    /// </summary>
    public bool IsPreparingExpansionZone(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;
        if (_activeOrders.TryGetValue(childNpcId, out var order) && order.Kind == DirectorOrderKind.ZoneClearing)
            return true;
        if (!_lastZoneClearTimeOfDayByChild.TryGetValue(childNpcId, out int lastTime))
            return false;
        int elapsed = ToMinutesOfDay(Game1.timeOfDay) - ToMinutesOfDay(lastTime);
        return elapsed >= 0 && elapsed <= ZoneClearingRadarWindowMinutes;
    }

    private static int ToMinutesOfDay(int hhmm) => (hhmm / 100) * 60 + (hhmm % 100);

    /// <summary>
    /// Classifies a natural obstacle at <paramref name="tile"/> inside the child's TerritoryBounds.
    /// Player-safe by construction: weeds/twigs/plain stones via <see cref="GrownChildMiniFarmService.IsClearableNaturalFarmDebris"/>
    /// (never chests, machines, furniture, fences, paths, crops or anything ever held in an inventory), wild common
    /// trees via <see cref="GrownChildMiniFarmService.IsChoppableWildZoneTree"/> (never fruit trees, tapped or fertilized
    /// trees, and mossy trees stay protected while farm protection is on), and natural stump/log/boulder clumps whose
    /// whole 2x2 footprint lies inside the bounds.
    /// </summary>
    /// <summary>
    /// v9.2.0 True when <paramref name="pt"/> is inside the child's active clearing area:
    /// if the player defined colored zones, ONLY tiles inside those colored zones are cleared (decorative
    /// forests/edges stay untouched); otherwise falls back to the general <see cref="ChildTerritoryData.GetBoundsRect"/>.
    /// </summary>
    public static bool IsTileAllowedForZoneClearing(GrownChildProfile? profile, Point pt)
    {
        if (profile?.Territory == null)
            return false;
        if (profile.Territory.ClearEntireReachableMap)
            return true;
        if (!profile.Territory.HasBounds)
            return false;
        if (GrownChildTerritoryHelper.HasColoredZones(profile))
            return GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, null, pt.X, pt.Y);
        return profile.Territory.GetBoundsRect().Contains(pt);
    }

    private static bool IsRectAllowedForZoneClearing(GrownChildProfile? profile, Rectangle rect)
    {
        if (profile?.Territory == null)
            return false;
        if (profile.Territory.ClearEntireReachableMap)
            return true;
        if (!profile.Territory.HasBounds)
            return false;
        if (GrownChildTerritoryHelper.HasColoredZones(profile))
            return GrownChildTerritoryHelper.IsRectInsideColoredZones(profile, null, rect);
        return profile.Territory.GetBoundsRect().Contains(rect);
    }

    private static bool IsObstacleReachableFromAnchor(Point pt, ZoneObstacleKind kind, ResourceClump? clump, HashSet<Point> reachable)
    {
        if (reachable == null || reachable.Count == 0)
            return false;

        if (clump != null)
        {
            int x0 = (int)clump.Tile.X;
            int y0 = (int)clump.Tile.Y;
            int w = Math.Max(1, clump.width.Value);
            int h = Math.Max(1, clump.height.Value);
            for (int dx = 0; dx < w; dx++)
            {
                if (reachable.Contains(new Point(x0 + dx, y0 + h)) || reachable.Contains(new Point(x0 + dx, y0 - 1)))
                    return true;
            }
            for (int dy = 0; dy < h; dy++)
            {
                if (reachable.Contains(new Point(x0 - 1, y0 + dy)) || reachable.Contains(new Point(x0 + w, y0 + dy)))
                    return true;
            }
            return false;
        }

        if (kind == ZoneObstacleKind.Grass && reachable.Contains(pt))
            return true;

        return GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, pt);
    }

    public static ZoneObstacleKind ClassifyZoneObstacle(GameLocation loc, Vector2 tile, GrownChildProfile profile, out ResourceClump? clump,
        bool? grassPastureProtected = null)
    {
        clump = null;
        if (loc == null || profile?.Territory == null || (!profile.Territory.HasBounds && !profile.Territory.ClearEntireReachableMap))
            return ZoneObstacleKind.None;

        Point pt = tile.ToPoint();
        if (!IsTileAllowedForZoneClearing(profile, pt))
            return ZoneObstacleKind.None;
        if (GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, pt.X, pt.Y))
            return ZoneObstacleKind.None;
        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, pt.X, pt.Y))
            return ZoneObstacleKind.None;
        string locName = loc.NameOrUniqueName ?? "Farm";
        if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
            return ZoneObstacleKind.None;
        if (loc.furniture != null && loc.furniture.Count > 0)
        {
            Rectangle tileRect = new(pt.X * 64, pt.Y * 64, 64, 64);
            for (int fi = 0; fi < loc.furniture.Count; fi++)
            {
                var f = loc.furniture[fi];
                if (f != null && f.GetBoundingBox().Intersects(tileRect))
                    return ZoneObstacleKind.None;
            }
        }

        if (loc.objects.TryGetValue(tile, out var obj) && obj != null)
        {
            if (!GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, tile, obj, out bool isTwig, out bool isStone))
                return ZoneObstacleKind.None;
            return isTwig ? ZoneObstacleKind.Twig : (isStone ? ZoneObstacleKind.Stone : ZoneObstacleKind.Weeds);
        }

        if (loc.terrainFeatures.TryGetValue(tile, out var grassTf) && grassTf is Grass)
        {
            bool pastureProtected = grassPastureProtected ?? IsZoneGrassPastureProtectedAtTile(loc, profile, pt);
            return !pastureProtected && IsClearableZoneGrassTile(loc, tile) ? ZoneObstacleKind.Grass : ZoneObstacleKind.None;
        }

        if (loc.terrainFeatures.TryGetValue(tile, out var tf) && tf is Tree)
        {
            if (!GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, tile, out Tree? tree) || tree == null)
                return ZoneObstacleKind.None;
            if (tree.hasMoss.Value && ValleyBuddies.AgencyCore.FarmTaskHelper.IsFarmProtectionActive(loc))
                return ZoneObstacleKind.None;
            return ZoneObstacleKind.WildTree;
        }

        for (int i = 0; i < loc.resourceClumps.Count; i++)
        {
            var rc = loc.resourceClumps[i];
            if (rc == null || rc.Tile != tile)
                continue;
            int id = rc.parentSheetIndex.Value;
            ZoneObstacleKind kind = id switch
            {
                ClumpLargeStumpId => ZoneObstacleKind.LargeStump,
                ClumpHollowLogId => ZoneObstacleKind.HollowLog,
                ClumpBoulderId => ZoneObstacleKind.Boulder,
                _ => ZoneObstacleKind.None
            };
            if (kind == ZoneObstacleKind.None)
                return ZoneObstacleKind.None;
            Rectangle clumpRect = new(pt.X, pt.Y, Math.Max(1, rc.width.Value), Math.Max(1, rc.height.Value));
            if (!IsRectAllowedForZoneClearing(profile, clumpRect))
                return ZoneObstacleKind.None;
            if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(locName, clumpRect, profile.ChildNpcId, out _))
                return ZoneObstacleKind.None;
            for (int cx = clumpRect.Left; cx < clumpRect.Right; cx++)
            {
                for (int cy = clumpRect.Top; cy < clumpRect.Bottom; cy++)
                {
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, cx, cy))
                        return ZoneObstacleKind.None;
                }
            }
            clump = rc;
            return kind;
        }

        return ZoneObstacleKind.None;
    }

    /// <summary>Tile-only grass checks (no pasture lookup), for scan loops that resolve pasture protection once.</summary>
    private static bool IsClearableZoneGrassTile(GameLocation loc, Vector2 tile)
    {
        if (!loc.terrainFeatures.TryGetValue(tile, out var tf) || tf is not Grass grass)
            return false;
        if (grass.grassType.Value == BlueGrassType)
            return false;
        if (loc.objects.ContainsKey(tile) || loc.getBuildingAt(tile) != null)
            return false;
        return true;
    }

    /// <summary>
    /// v9.3.6 Tile-aware grass pasture protection: protects tall grass ONLY inside painted <c>ranch</c> zones
    /// or within a grazing apron around real built Coops/Barns on <paramref name="loc"/>, NEVER blocking grass
    /// clearing across <c>buildings</c> zones, corners, or empty fields.
    /// </summary>
    private static bool IsTilePastureProtectedWithCache(GameLocation loc, GrownChildProfile profile, List<Rectangle>? pastureRects, Point pt)
    {
        if (pastureRects == null || pastureRects.Count == 0 || !IsPointInsideAnyRect(pastureRects, pt))
            return false;

        // Painted non-ranch zones (Crops / Buildings / Artisan) are explicitly cleared unless also inside a Ranch zone
        if (GrownChildTerritoryHelper.HasColoredZones(profile)
            && !GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindRanch, pt.X, pt.Y)
            && (GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, pt.X, pt.Y)
                || GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindBuildings, pt.X, pt.Y)
                || GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindArtisan, pt.X, pt.Y)))
        {
            return false;
        }

        _ = loc;
        return true;
    }

    public static bool IsZoneGrassPastureProtectedAtTile(GameLocation? loc, GrownChildProfile? profile, Point pt)
    {
        if (loc == null || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return true;

        var rects = GetProtectedGrassPastureRects(loc, profile);
        return IsTilePastureProtectedWithCache(loc, profile, rects, pt);
    }

    private static readonly Dictionary<string, (int Day, int Block, string Loc, List<Rectangle> Rects)> _pastureCache = new(StringComparer.OrdinalIgnoreCase);

    private static List<Rectangle> GetProtectedGrassPastureRects(GameLocation loc, GrownChildProfile profile)
    {
        string locName = loc.NameOrUniqueName ?? string.Empty;
        int day = Game1.Date.TotalDays;
        int block = Game1.timeOfDay / 10;
        if (_pastureCache.TryGetValue(profile.ChildNpcId, out var cached)
            && cached.Day == day && cached.Block == block
            && string.Equals(cached.Loc, locName, StringComparison.OrdinalIgnoreCase))
        {
            return cached.Rects;
        }

        var rects = ComputeProtectedGrassPastureRects(loc, profile);
        _pastureCache[profile.ChildNpcId] = (day, block, locName, rects);
        return rects;
    }

    private static List<Rectangle> ComputeProtectedGrassPastureRects(GameLocation loc, GrownChildProfile profile)
    {
        var rects = new List<Rectangle>(4);

        // 1. If the player painted colored "ranch" zones, protect tall grass inside those ranch zones
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindRanch))
        {
            var ranchZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindRanch);
            for (int i = 0; i < ranchZones.Count; i++)
            {
                var z = ranchZones[i];
                if (z != null && z.Width > 0 && z.Height > 0)
                    rects.Add(new Rectangle(z.X, z.Y, z.Width, z.Height));
            }
        }

        // 2. Protect a tight immediate grazing apron around real built / under-construction Coops & Barns on this map
        static Rectangle BuildingPastureApron(Building b)
            => new(b.tileX.Value - 3, b.tileY.Value - 2, Math.Max(1, b.tilesWide.Value) + 6, Math.Max(1, b.tilesHigh.Value) + 6);

        var coop = GrownChildRanchService.FindOwnedCoop(profile);
        if (coop != null && loc.buildings != null && loc.buildings.Contains(coop))
            rects.Add(BuildingPastureApron(coop));
        var barn = GrownChildRanchService.FindOwnedBarn(profile);
        if (barn != null && loc.buildings != null && loc.buildings.Contains(barn))
            rects.Add(BuildingPastureApron(barn));

        // 3. When player farm protection is active and animals live on loc, protect grazing aprons around player Coops/Barns too
        if (ValleyBuddies.AgencyCore.FarmTaskHelper.IsFarmProtectionActive(loc)
            && loc.animals != null && loc.animals.Length > 0
            && loc.buildings != null)
        {
            for (int i = 0; i < loc.buildings.Count; i++)
            {
                var b = loc.buildings[i];
                if (b == null || ReferenceEquals(b, coop) || ReferenceEquals(b, barn))
                    continue;
                string bType = b.buildingType.Value ?? string.Empty;
                if (bType.Contains("Coop", StringComparison.OrdinalIgnoreCase)
                    || bType.Contains("Barn", StringComparison.OrdinalIgnoreCase))
                {
                    rects.Add(BuildingPastureApron(b));
                }
            }
        }

        return rects;
    }

    private static int GetZoneObstacleClearTier(ZoneObstacleKind kind)
    {
        return kind switch
        {
            ZoneObstacleKind.Weeds or ZoneObstacleKind.Grass => 0,
            ZoneObstacleKind.Twig or ZoneObstacleKind.Stone => 1,
            ZoneObstacleKind.LargeStump or ZoneObstacleKind.HollowLog or ZoneObstacleKind.Boulder or ZoneObstacleKind.WildTree => 2,
            _ => 99
        };
    }

    private static int GetClearingRadiusRing(int rawDistSq)
    {
        if (rawDistSq <= 36)  // <= 6 tiles
            return 0;
        if (rawDistSq <= 144) // <= 12 tiles
            return 1;
        if (rawDistSq <= 576) // <= 24 tiles
            return 2;
        return 3;             // entire reachable map
    }

    private static bool IsPointInsideAnyRect(List<Rectangle>? rects, Point pt)
    {
        if (rects == null || rects.Count == 0)
            return false;
        for (int i = 0; i < rects.Count; i++)
        {
            if (rects[i].Contains(pt))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Counts remaining natural obstacles inside the child's allowed clearing area (stops early at <paramref name="stopAt"/>).
    /// Includes cuttable tall grass (v9.0.0) with v9.3.6 tile-aware ranch pasture protection.
    /// Called only on snapshot refresh / daily build evaluation, never per frame.
    /// </summary>
    public static int CountRemainingZoneObstacles(GameLocation? loc, GrownChildProfile? profile, int stopAt = int.MaxValue)
    {
        if (loc == null || profile?.Territory == null || (!profile.Territory.HasBounds && !profile.Territory.ClearEntireReachableMap))
            return 0;

        var pastureRects = GetProtectedGrassPastureRects(loc, profile);
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
        if (reachable.Count == 0)
            return 0;

        string locName = loc.NameOrUniqueName ?? "Farm";
        int count = 0;

        foreach (var kv in loc.objects.Pairs)
        {
            Point pt = kv.Key.ToPoint();
            if (!IsTileAllowedForZoneClearing(profile, pt))
                continue;
            if (Instance.IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                continue;
            var kind = ClassifyZoneObstacle(loc, kv.Key, profile, out _, grassPastureProtected: false);
            if (kind != ZoneObstacleKind.None && IsObstacleReachableFromAnchor(pt, kind, null, reachable) && ++count >= stopAt)
                return count;
        }
        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            bool isGrass = kv.Value is Grass;
            Point pt = kv.Key.ToPoint();
            if ((!isGrass && kv.Value is not Tree) || !IsTileAllowedForZoneClearing(profile, pt))
                continue;
            bool tilePastureProtected = isGrass && IsTilePastureProtectedWithCache(loc, profile, pastureRects, pt);
            if (tilePastureProtected)
                continue;
            if (Instance.IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                continue;
            var kind = ClassifyZoneObstacle(loc, kv.Key, profile, out _, tilePastureProtected);
            if (kind != ZoneObstacleKind.None && IsObstacleReachableFromAnchor(pt, kind, null, reachable) && ++count >= stopAt)
                return count;
        }
        for (int i = 0; i < loc.resourceClumps.Count; i++)
        {
            var rc = loc.resourceClumps[i];
            if (rc == null)
                continue;
            Point pt = rc.Tile.ToPoint();
            if (!IsTileAllowedForZoneClearing(profile, pt))
                continue;
            if (Instance.IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                continue;
            var kind = ClassifyZoneObstacle(loc, rc.Tile, profile, out ResourceClump? classified, grassPastureProtected: false);
            if (kind != ZoneObstacleKind.None && IsObstacleReachableFromAnchor(pt, kind, classified ?? rc, reachable) && ++count >= stopAt)
                return count;
        }
        return count;
    }

    /// <summary>
    /// v9.3.6 Shared scanner (physical Work Director with a stand tile, or offscreen batch without it) using
    /// 3-tier priority + progressive radius expansion (<c>&lt;= 6 -&gt; &lt;= 12 -&gt; &lt;= 24 -&gt; full reachable map</c>)
    /// from <paramref name="referenceTile"/> (the NPC's live tile):
    /// Tier 0 = Weeds / Fiber &amp; clearable tall Grass first;
    /// Tier 1 = Twigs &amp; Stones second;
    /// Tier 2 = Stumps, Hollow Logs, Boulders &amp; choppable Wild Trees last.
    /// 0 LINQ, 0 heap allocations in the scan loops.
    /// </summary>
    public static bool TryFindZoneClearingCandidate(
        GameLocation loc,
        GrownChildProfile profile,
        Point referenceTile,
        ulong gameTick,
        bool requireAdjacentStand,
        out Vector2 candidateTile,
        out Point standTile,
        Vector2? excludedTile = null,
        string? skipKey = null)
    {
        candidateTile = Vector2.Zero;
        standTile = Point.Zero;
        if (loc == null || profile?.Territory == null || (!profile.Territory.HasBounds && !profile.Territory.ClearEntireReachableMap))
            return false;

        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
        if (reachable.Count == 0)
            return false;

        string locName = loc.NameOrUniqueName ?? "Farm";
        string skipOwner = skipKey ?? profile.ChildNpcId;
        var pastureRects = GetProtectedGrassPastureRects(loc, profile);
        bool hasExcluded = excludedTile.HasValue;
        int exX = hasExcluded ? (int)excludedTile!.Value.X : 0;
        int exY = hasExcluded ? (int)excludedTile!.Value.Y : 0;
        int bestTier = int.MaxValue;
        int bestRing = int.MaxValue;
        int bestDistSq = int.MaxValue;
        bool found = false;
        Point bestPt = Point.Zero;
        Point bestStand = Point.Zero;

        void Consider(Vector2 tile, ResourceClump? rcHint, int minPossibleTier, bool tilePastureProtected)
        {
            if (minPossibleTier > bestTier)
                return;

            Point pt = tile.ToPoint();

            int dx, dy;
            if (rcHint != null)
            {
                // 2x2 clump: distance to the nearest tile of its footprint
                int w = Math.Max(1, rcHint.width.Value);
                int h = Math.Max(1, rcHint.height.Value);
                dx = referenceTile.X < pt.X ? pt.X - referenceTile.X : (referenceTile.X > pt.X + w - 1 ? referenceTile.X - (pt.X + w - 1) : 0);
                dy = referenceTile.Y < pt.Y ? pt.Y - referenceTile.Y : (referenceTile.Y > pt.Y + h - 1 ? referenceTile.Y - (pt.Y + h - 1) : 0);
            }
            else
            {
                dx = pt.X - referenceTile.X;
                dy = pt.Y - referenceTile.Y;
            }
            int rawDistSq = dx * dx + dy * dy;
            int ring = GetClearingRadiusRing(rawDistSq);
            int dSq = rawDistSq;
            if (hasExcluded)
            {
                // Co-worker reservation: never the tile the other worker is on; tiles within 1 of it (its 3x3 sweep)
                // only when nothing farther is left in the same tier/ring, so child and partner spread naturally.
                int ex = Math.Abs(pt.X - exX), ey = Math.Abs(pt.Y - exY);
                if (ex == 0 && ey == 0)
                    return;
                if (ex < 2 && ey < 2)
                    dSq += CoWorkerNearReservationPenalty;
            }

            if (minPossibleTier == bestTier)
            {
                if (ring > bestRing)
                    return;
                if (ring == bestRing)
                {
                    if (dSq > bestDistSq)
                        return;
                    if (dSq == bestDistSq && (pt.Y > bestPt.Y || (pt.Y == bestPt.Y && pt.X >= bestPt.X)))
                        return;
                }
            }

            if (Instance.IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                return;
            if (gameTick > 0UL && Instance.IsTileTemporarilySkipped(skipOwner, pt, gameTick))
                return;

            var kind = ClassifyZoneObstacle(loc, tile, profile, out ResourceClump? classified, tilePastureProtected);
            if (kind == ZoneObstacleKind.None)
                return;

            int tier = GetZoneObstacleClearTier(kind);
            if (tier > bestTier)
                return;
            if (tier == bestTier)
            {
                if (ring > bestRing)
                    return;
                if (ring == bestRing)
                {
                    if (dSq > bestDistSq)
                        return;
                    if (dSq == bestDistSq && (pt.Y > bestPt.Y || (pt.Y == bestPt.Y && pt.X >= bestPt.X)))
                        return;
                }
            }

            if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
                return;

            // v9.2.0 Cliff/Border Reachability Shield: never target decorative trees/debris separated by cliffs/walls
            if (!IsObstacleReachableFromAnchor(pt, kind, classified ?? rcHint, reachable))
                return;

            Point stand = pt;
            if (requireAdjacentStand)
            {
                bool hasStand = classified != null
                    ? TryFindClumpStandTile(loc, classified, referenceTile, out stand, reachable)
                    : TryFindAdjacentStandTile(loc, pt, referenceTile, out stand, reachable);

                // Tall grass is walkable: the child may also stand right on it (whichever is closer), so meadows are
                // cleared continuously around the child instead of failing for lack of a free neighbor.
                if (kind == ZoneObstacleKind.Grass
                    && reachable.Contains(pt)
                    && !GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, pt.X, pt.Y)
                    && !GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, pt.X, pt.Y)
                    && GrownChildHouseholdRoutineService.IsStaticPassable(loc, pt))
                {
                    int sx = stand.X - referenceTile.X, sy = stand.Y - referenceTile.Y;
                    if (!hasStand || rawDistSq <= sx * sx + sy * sy)
                    {
                        stand = pt;
                        hasStand = true;
                    }
                }
                if (!hasStand)
                    return;
            }

            bestTier = tier;
            bestRing = ring;
            bestDistSq = dSq;
            bestPt = pt;
            bestStand = stand;
            found = true;
        }

        foreach (var kv in loc.objects.Pairs)
        {
            if (IsTileAllowedForZoneClearing(profile, kv.Key.ToPoint()))
                Consider(kv.Key, null, minPossibleTier: 0, tilePastureProtected: false);
        }
        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            bool isGrass = kv.Value is Grass;
            Point pt = kv.Key.ToPoint();
            if ((!isGrass && kv.Value is not Tree) || !IsTileAllowedForZoneClearing(profile, pt))
                continue;
            bool tilePastureProtected = isGrass && IsTilePastureProtectedWithCache(loc, profile, pastureRects, pt);
            if (tilePastureProtected)
                continue;
            Consider(kv.Key, null, minPossibleTier: isGrass ? 0 : 2, tilePastureProtected: false);
        }
        if (bestTier > 1)
        {
            for (int i = 0; i < loc.resourceClumps.Count; i++)
            {
                var rc = loc.resourceClumps[i];
                if (rc != null && IsTileAllowedForZoneClearing(profile, rc.Tile.ToPoint()))
                    Consider(rc.Tile, rc, minPossibleTier: 2, tilePastureProtected: false);
            }
        }

        candidateTile = bestPt.ToVector2();
        standTile = bestStand;
        return found;
    }

    /// <summary>
    /// Clears one natural obstacle of the expansion zone and stores the materials in the child's Backpack
    /// (Weeds -> Fiber, Twig / wild tree / stump / hollow log -> Wood, Stone / boulder -> Stone).
    /// Plays tool animation + <c>axchop</c>/<c>woodWhack</c>, <c>stoneCrack</c> or <c>cut</c> only when a player is watching.
    /// Shared by the physical Work Director and the 60 FPS offscreen batch. Host-only.
    /// </summary>
    public static bool TryClearExpansionZoneObstacle(
        GameLocation loc,
        Vector2 tile,
        GrownChildProfile profile,
        NPC? npc,
        ulong gameTick,
        bool playVisualAndAudio,
        out int woodAdded,
        out int stoneAdded,
        out int fiberAdded)
    {
        woodAdded = 0;
        stoneAdded = 0;
        fiberAdded = 0;
        if (!Context.IsMainPlayer || loc == null || profile == null)
            return false;

        var kind = ClassifyZoneObstacle(loc, tile, profile, out ResourceClump? clump);
        if (kind == ZoneObstacleKind.None)
            return false;

        bool watched = playVisualAndAudio && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc);
        Point pt = tile.ToPoint();
        int wood = 0, stone = 0, fiber = 0;

        switch (kind)
        {
            case ZoneObstacleKind.Weeds:
            case ZoneObstacleKind.Grass:
                // v9.3.7 Single unified 3x3 scythe sweep shared by child, partner, MiniFarm debris, and offscreen batch
                if (ExecuteUnifiedScytheSweep3x3(loc, tile, profile, npc, playVisualAndAudio, out fiber, respectZoneBounds: true) == 0)
                    return false;
                break;

            case ZoneObstacleKind.Twig:
                wood = 1;
                loc.objects.Remove(tile);
                if (watched)
                {
                    PlayZoneToolSwing(loc, npc, pt, isPickaxe: false);
                    PlayZoneCue(loc, "woodWhack", tile);
                }
                break;

            case ZoneObstacleKind.Stone:
                // v9.3.11 (D2/N1): exact vanilla stone yield + vanilla Coal roll (kept in the child's Backpack)
                stone = GrownChildHarvestMath.ResolveVanillaStoneYield(
                    loc.objects.TryGetValue(tile, out var zoneRock) ? zoneRock?.ItemId : null, pt.X, pt.Y, out int zoneCoal);
                if (zoneCoal > 0)
                    profile.AddMaterialToBackpack(GrownChildHarvestMath.CoalQid, zoneCoal);
                loc.objects.Remove(tile);
                if (watched)
                {
                    PlayZoneToolSwing(loc, npc, pt, isPickaxe: true);
                    PlayZoneCue(loc, "stoneCrack", tile);
                }
                break;

            case ZoneObstacleKind.WildTree:
                if (!loc.terrainFeatures.TryGetValue(tile, out var tf) || tf is not Tree tree)
                    return false;
                bool isMature = !tree.stump.Value && tree.growthStage.Value >= Tree.treeStage;
                // v9.3.11 (D2): exact vanilla wood (mature 12 + stump 5, Pine +1; stump 5; bush-stage 4; sprout 0)
                wood = GrownChildHarvestMath.ResolveVanillaTreeWood(tree, includeStumpOfMature: true);
                loc.terrainFeatures.Remove(tile);
                if (watched)
                {
                    PlayZoneToolSwing(loc, npc, pt, isPickaxe: false);
                    PlayZoneCue(loc, "axchop", tile);
                    if (isMature)
                    {
                        PlayZoneCue(loc, "treecrack", tile);
                        PlayZoneCue(loc, "treethud", tile);
                    }
                }
                break;

            case ZoneObstacleKind.LargeStump:
            case ZoneObstacleKind.HollowLog:
            case ZoneObstacleKind.Boulder:
                if (clump == null)
                    return false;
                bool isBoulder = kind == ZoneObstacleKind.Boulder;
                if (isBoulder)
                    stone = 15;
                else
                    wood = kind == ZoneObstacleKind.HollowLog ? 12 : 6;
                loc.resourceClumps.Remove(clump);
                GrownChildTerritoryHelper.InvalidateReachabilityCache(loc.NameOrUniqueName);
                for (int dx = 0; dx < Math.Max(1, clump.width.Value); dx++)
                {
                    for (int dy = 0; dy < Math.Max(1, clump.height.Value); dy++)
                        NpcActionExecutor.InvalidateWalkabilityTile(loc, new Point(pt.X + dx, pt.Y + dy));
                }
                if (watched)
                {
                    PlayZoneToolSwing(loc, npc, pt, isPickaxe: isBoulder);
                    PlayZoneCue(loc, isBoulder ? "stoneCrack" : "axchop", tile);
                    PlayZoneCue(loc, isBoulder ? "boulderBreak" : "stumpCrack", tile);
                }
                break;
        }

        NpcActionExecutor.InvalidateWalkabilityTile(loc, pt);
        // v9.3.6 Clearing an obstacle can unblock inner/corner tiles: clear skipped-tile memory AND nearby unreachable blacklist!
        Instance.ClearSkippedTilesAfterObstacleCleared(
            profile.ChildNpcId,
            loc.NameOrUniqueName,
            pt,
            clearAll: kind is not (ZoneObstacleKind.Weeds or ZoneObstacleKind.Grass));

        if (wood > 0) woodAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood);
        if (stone > 0) stoneAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone);
        if (fiber > 0) fiberAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiber);
        profile.Territory?.NormalizeAndSanitize();
        _ = gameTick;
        return true;
    }

    /// <summary>
    /// v9.3.7 Unified 3x3 scythe sweep shared by child ZoneClearing, married partner clearing, Forestry weeds,
    /// MiniFarm debris clearing, and offscreen batching. Respects Blue Grass (<c>grassType == 7</c>), tile-aware
    /// ranch/Coop/Barn pasture protection, player objects/crops/chests, house door safety margin, warp tiles,
    /// furniture, and sibling territories. Returns total tiles cleared (and Fiber harvested in <paramref name="fiber"/>).
    /// </summary>
    public static int ExecuteUnifiedScytheSweep3x3(
        GameLocation loc,
        Vector2 center,
        GrownChildProfile profile,
        NPC? npc,
        bool playVisualAndAudio,
        out int fiber,
        bool respectZoneBounds = true)
    {
        fiber = 0;
        if (!Context.IsMainPlayer || loc == null || profile == null)
            return 0;

        bool watched = playVisualAndAudio && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc);
        var pastureRects = GetProtectedGrassPastureRects(loc, profile);
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
        string locName = loc.NameOrUniqueName ?? "Farm";
        Rectangle customMiniFarmRect = profile.HasCustomMiniFarmZone ? profile.GetCustomMiniFarmRect() : Rectangle.Empty;

        int cleared = 0;
        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                Vector2 t = new(center.X + ox, center.Y + oy);
                Point pt = t.ToPoint();
                bool tilePastureProtected = IsTilePastureProtectedWithCache(loc, profile, pastureRects, pt);

                ZoneObstacleKind kind;
                if (respectZoneBounds)
                {
                    kind = ClassifyZoneObstacle(loc, t, profile, out _, tilePastureProtected);
                }
                else
                {
                    kind = ClassifyScytheSweepTileInTerritory(loc, t, pt, locName, profile, customMiniFarmRect, tilePastureProtected);
                }

                if (kind is not (ZoneObstacleKind.Weeds or ZoneObstacleKind.Grass))
                    continue;
                if (reachable.Count > 0 && !IsObstacleReachableFromAnchor(pt, kind, null, reachable))
                    continue;

                if (kind == ZoneObstacleKind.Weeds)
                {
                    loc.objects.Remove(t);
                    fiber++;
                }
                else
                {
                    loc.terrainFeatures.Remove(t);
                }

                cleared++;
                NpcActionExecutor.InvalidateWalkabilityTile(loc, pt);
                if (watched)
                {
                    Vector2 px = new(t.X * 64f + 16f, t.Y * 64f + 16f);
                    loc.temporarySprites.Add(new TemporaryAnimatedSprite(12, px,
                        kind == ZoneObstacleKind.Grass ? Color.LimeGreen : Color.ForestGreen, 6, false, 65f)
                    {
                        scale = 0.85f,
                        layerDepth = Math.Clamp((px.Y + 32f) / 10000f, 0.001f, 0.999f)
                    });
                }
            }
        }

        if (cleared > 0 && watched)
        {
            PlayZoneScytheSwing(loc, npc, center);
            PlayZoneCue(loc, "cut", center);
        }

        return cleared;
    }

    private static ZoneObstacleKind ClassifyScytheSweepTileInTerritory(
        GameLocation loc,
        Vector2 tile,
        Point pt,
        string locName,
        GrownChildProfile profile,
        Rectangle customMiniFarmRect,
        bool tilePastureProtected)
    {
        bool allowed = IsTileAllowedForZoneClearing(profile, pt)
            || GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, pt.X, pt.Y)
            || (customMiniFarmRect != Rectangle.Empty && customMiniFarmRect.Contains(pt))
            || GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt);
        if (!allowed)
            return ZoneObstacleKind.None;
        if (GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, pt.X, pt.Y))
            return ZoneObstacleKind.None;
        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, pt.X, pt.Y))
            return ZoneObstacleKind.None;
        if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
            return ZoneObstacleKind.None;
        if (loc.furniture != null && loc.furniture.Count > 0)
        {
            Rectangle tileRect = new(pt.X * 64, pt.Y * 64, 64, 64);
            for (int fi = 0; fi < loc.furniture.Count; fi++)
            {
                var f = loc.furniture[fi];
                if (f != null && f.GetBoundingBox().Intersects(tileRect))
                    return ZoneObstacleKind.None;
            }
        }

        if (loc.objects.TryGetValue(tile, out var obj) && obj != null)
        {
            if (GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, tile, obj, out bool isTwig, out bool isStone)
                && !isTwig && !isStone)
            {
                return ZoneObstacleKind.Weeds;
            }
            return ZoneObstacleKind.None;
        }

        if (!tilePastureProtected && IsClearableZoneGrassTile(loc, tile))
            return ZoneObstacleKind.Grass;

        return ZoneObstacleKind.None;
    }

    private static void PlayZoneScytheSwing(GameLocation loc, NPC? npc, Vector2 tile)
    {
        if (npc == null)
            return;
        try
        {
            ToolAnimationService.PlayWeaponSwing(loc, npc, new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f), toolItemId: ScytheToolItemId);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][ZonePrep] Scythe swing animation skipped for '{npc.Name}': {ex.Message}", LogLevel.Trace);
        }
    }

    private static void PlayZoneCue(GameLocation loc, string cue, Vector2 tile)
    {
        if (!ReferenceEquals(Game1.currentLocation, loc) || Game1.soundBank == null || !Game1.soundBank.Exists(cue))
            return;
        loc.playSound(cue, tile);
    }

    private static void PlayZoneToolSwing(GameLocation loc, NPC? npc, Point targetTile, bool isPickaxe)
    {
        if (npc == null)
            return;
        try
        {
            if (isPickaxe)
                ToolAnimationService.PlayPickaxeSwing(loc, npc, targetTile);
            else
                ToolAnimationService.PlayAxeSwing(loc, npc, targetTile, playSound: false);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][ZonePrep] Tool swing animation skipped for '{npc.Name}': {ex.Message}", LogLevel.Trace);
        }
    }

    private static bool TryFindClumpStandTile(GameLocation loc, ResourceClump rc, Point fromTile, out Point bestStand, HashSet<Point>? reachable = null)
    {
        bestStand = Point.Zero;
        int x0 = (int)rc.Tile.X;
        int y0 = (int)rc.Tile.Y;
        int w = Math.Max(1, rc.width.Value);
        int h = Math.Max(1, rc.height.Value);
        float bestDistSq = float.MaxValue;
        bool found = false;

        for (int dx = 0; dx < w; dx++)
        {
            CheckPerimeterCandidate(loc, new Point(x0 + dx, y0 + h), fromTile, ref bestDistSq, ref bestStand, ref found, reachable);
            CheckPerimeterCandidate(loc, new Point(x0 + dx, y0 - 1), fromTile, ref bestDistSq, ref bestStand, ref found, reachable);
        }
        for (int dy = 0; dy < h; dy++)
        {
            CheckPerimeterCandidate(loc, new Point(x0 - 1, y0 + dy), fromTile, ref bestDistSq, ref bestStand, ref found, reachable);
            CheckPerimeterCandidate(loc, new Point(x0 + w, y0 + dy), fromTile, ref bestDistSq, ref bestStand, ref found, reachable);
        }
        return found;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.3.8 Immediate Adjacent Reach (Chebyshev <= 1) + Single Wavefront BFS (0 LINQ)
    // ─────────────────────────────────────────────────────────────────────────

    private bool IsWalkableForWaveBfs(GameLocation loc, Point pt, HashSet<Point> reachable, NPC npc)
    {
        if (reachable.Count > 0 && !reachable.Contains(pt))
            return false;
        if (GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, pt.X, pt.Y))
            return false;
        if (GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, pt.X, pt.Y))
            return false;

        Vector2 v = new(pt.X, pt.Y);
        if (loc.objects.TryGetValue(v, out var obj) && obj != null && !obj.isPassable())
        {
            if (obj is not Fence f || !f.isGate.Value)
                return false;
        }

        // Grass and flat HoeDirt are 100% walkable in vanilla SDV; IsStaticPassable mirrors Back/Buildings/Buildings2/water/fences/trees
        return GrownChildHouseholdRoutineService.IsStaticPassable(loc, pt, npc);
    }

    private static int CountAdjacentScytheCover(GameLocation loc, Vector2 center, GrownChildProfile profile, List<Rectangle> pastureRects)
    {
        int count = 0;
        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                Vector2 t = new(center.X + ox, center.Y + oy);
                Point pt = t.ToPoint();
                bool pProt = IsPointInsideAnyRect(pastureRects, pt) && IsZoneGrassPastureProtectedAtTile(loc, profile, pt);
                var k = ClassifyZoneObstacle(loc, t, profile, out _, pProt);
                if (k is ZoneObstacleKind.Weeds or ZoneObstacleKind.Grass)
                    count++;
            }
        }
        return count;
    }

    /// <summary>
    /// v9.3.8 Rule 1 (Zero A*): inspects the NPC's own tile (tall Grass under feet) and all 8 surrounding tiles
    /// (<c>Chebyshev &lt;= 1</c>), plus any 2x2 clump adjacent to the NPC. Prioritizes Weeds/Grass (3x3 scythe sweep)
    /// over Stone/Twig over Stump/Log/Boulder/WildTree.
    /// </summary>
    private bool TryFindImmediateAdjacentClearTarget(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        string workerKey,
        ulong gameTick,
        Vector2? excludedTile,
        out Vector2 targetTile,
        out ZoneObstacleKind targetKind)
    {
        targetTile = Vector2.Zero;
        targetKind = ZoneObstacleKind.None;

        string locName = loc.NameOrUniqueName ?? "Farm";
        Point center = npc.TilePoint;
        var pastureRects = GetProtectedGrassPastureRects(loc, profile);
        bool hasEx = excludedTile.HasValue;
        int exX = hasEx ? (int)excludedTile!.Value.X : 0;
        int exY = hasEx ? (int)excludedTile!.Value.Y : 0;

        int bestTier = int.MaxValue;
        int bestScore = int.MaxValue; // lower is better (prefer higher 3x3 scythe cover, then cardinal over diagonal)
        bool found = false;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                Point pt = new(center.X + dx, center.Y + dy);
                if (hasEx && pt.X == exX && pt.Y == exY)
                    continue;
                if (IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                    continue;
                if (gameTick > 0UL && IsTileTemporarilySkipped(workerKey, pt, gameTick))
                    continue;

                Vector2 v = new(pt.X, pt.Y);
                bool pProt = IsPointInsideAnyRect(pastureRects, pt) && IsZoneGrassPastureProtectedAtTile(loc, profile, pt);
                var kind = ClassifyZoneObstacle(loc, v, profile, out _, pProt);
                if (kind == ZoneObstacleKind.None)
                    continue;

                // Standing directly on the same tile only applies to walkable tall Grass
                if (dx == 0 && dy == 0 && kind != ZoneObstacleKind.Grass)
                    continue;

                int tier = GetZoneObstacleClearTier(kind);
                if (tier > bestTier)
                    continue;

                int score = Math.Abs(dx) + Math.Abs(dy); // 0=under feet, 1=cardinal, 2=diagonal
                if (kind is ZoneObstacleKind.Weeds or ZoneObstacleKind.Grass)
                {
                    int cover = CountAdjacentScytheCover(loc, v, profile, pastureRects);
                    score -= cover * 4;
                }

                if (tier < bestTier || (tier == bestTier && score < bestScore))
                {
                    bestTier = tier;
                    bestScore = score;
                    targetTile = v;
                    targetKind = kind;
                    found = true;
                }
            }
        }

        // Also check 2x2 ResourceClumps whose nearest footprint tile is within Chebyshev <= 1 of npc.TilePoint
        if (!found && loc.resourceClumps != null && loc.resourceClumps.Count > 0)
        {
            for (int i = 0; i < loc.resourceClumps.Count; i++)
            {
                var rc = loc.resourceClumps[i];
                if (rc == null)
                    continue;
                Point pt = rc.Tile.ToPoint();
                int w = Math.Max(1, rc.width.Value);
                int h = Math.Max(1, rc.height.Value);
                int dx = center.X < pt.X ? pt.X - center.X : (center.X > pt.X + w - 1 ? center.X - (pt.X + w - 1) : 0);
                int dy = center.Y < pt.Y ? pt.Y - center.Y : (center.Y > pt.Y + h - 1 ? center.Y - (pt.Y + h - 1) : 0);
                if (Math.Max(dx, dy) > 1)
                    continue;
                if (hasEx && pt.X == exX && pt.Y == exY)
                    continue;
                if (IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                    continue;
                if (gameTick > 0UL && IsTileTemporarilySkipped(workerKey, pt, gameTick))
                    continue;

                var kind = ClassifyZoneObstacle(loc, rc.Tile, profile, out _, grassPastureProtected: false);
                if (kind == ZoneObstacleKind.None)
                    continue;

                targetTile = rc.Tile;
                targetKind = kind;
                return true;
            }
        }

        return found;
    }

    private List<Point> ReconstructBfsPath(Point start, Point seed, Point standTile)
    {
        var path = new List<Point>(32);
        Point cur = standTile;
        int guard = 0;
        while (cur != seed && guard++ < MaxWaveBfsNodes)
        {
            path.Add(cur);
            if (!_bfsParent.TryGetValue(cur, out Point parent))
                break;
            cur = parent;
        }
        path.Add(seed);
        if (seed != start)
            path.Add(start);
        path.Reverse();
        return path;
    }

    /// <summary>
    /// v9.3.8 Rule 2: Single expanding wavefront BFS from <c>npc.TilePoint</c> where <c>Grass</c> and <c>HoeDirt</c>
    /// are 100% passable. Stops as soon as the closest wave band containing valid clearable obstacles finishes,
    /// guaranteeing mathematically the closest target in real walking steps AND delivering the exact BFS path for free
    /// (zero second A* search, zero premature budget blacklisting!).
    /// </summary>
    private bool TryFindNearestWavefrontBfsTarget(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        string workerKey,
        ulong gameTick,
        HashSet<Point> reachable,
        Vector2? excludedTile,
        out Vector2 targetTile,
        out Point standTile,
        out List<Point>? exactPath,
        out int waveSteps)
    {
        targetTile = Vector2.Zero;
        standTile = Point.Zero;
        exactPath = null;
        waveSteps = -1;

        if (loc == null || npc == null || profile == null)
            return false;

        string locName = loc.NameOrUniqueName ?? "Farm";
        Point start = npc.TilePoint;

        _bfsQueue.Clear();
        _bfsDist.Clear();
        _bfsParent.Clear();
        _waveClumpMap.Clear();
        _waveEvaluatedTargets.Clear();

        // Pre-index 2x2 ResourceClump footprints for O(1) wave lookups
        if (loc.resourceClumps != null && loc.resourceClumps.Count > 0)
        {
            for (int i = 0; i < loc.resourceClumps.Count; i++)
            {
                var rc = loc.resourceClumps[i];
                if (rc == null)
                    continue;
                int x0 = (int)rc.Tile.X;
                int y0 = (int)rc.Tile.Y;
                int w = Math.Max(1, rc.width.Value);
                int h = Math.Max(1, rc.height.Value);
                for (int dy = 0; dy < h; dy++)
                {
                    for (int dx = 0; dx < w; dx++)
                        _waveClumpMap[new Point(x0 + dx, y0 + dy)] = rc;
                }
            }
        }

        // v9.3.9 Seed only on the NPC's own tile or a CARDINAL neighbor, so the returned path never starts with a
        // non-adjacent (diagonal / 2-3 tile) jump that vanilla PathFindController would try to walk straight through.
        Point seed = start;
        if (!IsWalkableForWaveBfs(loc, seed, reachable, npc))
        {
            bool foundSeed = false;
            for (int i = 0; i < CardinalOffsets.Length && !foundSeed; i++)
            {
                Point cand = new(start.X + CardinalOffsets[i].X, start.Y + CardinalOffsets[i].Y);
                if (IsWalkableForWaveBfs(loc, cand, reachable, npc))
                {
                    seed = cand;
                    foundSeed = true;
                }
            }
            if (!foundSeed)
                return false;
        }

        var pastureRects = GetProtectedGrassPastureRects(loc, profile);
        bool hasEx = excludedTile.HasValue;
        int exX = hasEx ? (int)excludedTile!.Value.X : 0;
        int exY = hasEx ? (int)excludedTile!.Value.Y : 0;

        bool hasPrimary = false;
        int primaryWaveDist = int.MaxValue;
        int primaryTier = int.MaxValue;
        int primaryScore = int.MaxValue;
        Point primaryTarget = Point.Zero;
        Point primaryStand = Point.Zero;

        bool hasNearCoWorkerFallback = false;
        int fallbackWaveDist = int.MaxValue;
        int fallbackTier = int.MaxValue;
        Point fallbackTarget = Point.Zero;
        Point fallbackStand = Point.Zero;

        void EvaluateWaveObstacle(Point obsPt, Point curStand, int curDist, bool standingOnGrass)
        {
            if (!_waveEvaluatedTargets.Add(obsPt))
                return;
            if (hasEx && obsPt.X == exX && obsPt.Y == exY)
                return;
            if (IsTileUnreachableClearToday(locName, obsPt.X, obsPt.Y))
                return;
            if (gameTick > 0UL && IsTileTemporarilySkipped(workerKey, obsPt, gameTick))
                return;

            Vector2 obsVec = new(obsPt.X, obsPt.Y);
            bool pProt = IsPointInsideAnyRect(pastureRects, obsPt) && IsZoneGrassPastureProtectedAtTile(loc, profile, obsPt);
            var kind = ClassifyZoneObstacle(loc, obsVec, profile, out _, pProt);
            if (kind == ZoneObstacleKind.None)
                return;
            if (standingOnGrass && kind != ZoneObstacleKind.Grass)
                return;

            int tier = GetZoneObstacleClearTier(kind);
            bool nearCoWorker = hasEx && Math.Abs(obsPt.X - exX) <= 2 && Math.Abs(obsPt.Y - exY) <= 2;

            if (nearCoWorker)
            {
                if (!hasNearCoWorkerFallback
                    || curDist < fallbackWaveDist
                    || (curDist == fallbackWaveDist && tier < fallbackTier))
                {
                    hasNearCoWorkerFallback = true;
                    fallbackWaveDist = curDist;
                    fallbackTier = tier;
                    fallbackTarget = obsPt;
                    fallbackStand = curStand;
                }
                return;
            }

            // Within the closest wave band (curDist <= primaryWaveDist + 1), prefer Weeds/Grass (Tier 0) and fuller 3x3 sweeps
            int score = curDist * 8;
            if (kind is ZoneObstacleKind.Weeds or ZoneObstacleKind.Grass)
                score -= Math.Min(6, CountAdjacentScytheCover(loc, obsVec, profile, pastureRects));

            if (!hasPrimary)
            {
                hasPrimary = true;
                primaryWaveDist = curDist;
                primaryTier = tier;
                primaryScore = score;
                primaryTarget = obsPt;
                primaryStand = curStand;
            }
            else if (curDist <= primaryWaveDist + 1)
            {
                if (tier < primaryTier || (tier == primaryTier && score < primaryScore))
                {
                    primaryTier = tier;
                    primaryScore = score;
                    primaryTarget = obsPt;
                    primaryStand = curStand;
                    if (curDist < primaryWaveDist)
                        primaryWaveDist = curDist;
                }
            }
        }

        _bfsDist[seed] = 0;
        _bfsQueue.Enqueue(seed);

        while (_bfsQueue.Count > 0 && _bfsDist.Count < MaxWaveBfsNodes)
        {
            Point cur = _bfsQueue.Dequeue();
            int curDist = _bfsDist[cur];

            // Stop expanding as soon as we finish the 1-step tie band around the closest real obstacle!
            if (hasPrimary && curDist > primaryWaveDist + 1)
                break;
            if (!hasPrimary && hasNearCoWorkerFallback && curDist > fallbackWaveDist + 4)
                break;

            // 1. Check clearable tall Grass directly on cur (valid walkable stand)
            if (loc.terrainFeatures.TryGetValue(new Vector2(cur.X, cur.Y), out var curTf) && curTf is Grass)
                EvaluateWaveObstacle(cur, cur, curDist, standingOnGrass: true);

            // 2. Inspect 4 cardinal neighbors for obstacles AND expand the walkable wave
            for (int i = 0; i < CardinalOffsets.Length; i++)
            {
                Point nb = new(cur.X + CardinalOffsets[i].X, cur.Y + CardinalOffsets[i].Y);

                // Check for any obstacle at nb reachable from cur
                if (_waveClumpMap.TryGetValue(nb, out var rc))
                {
                    EvaluateWaveObstacle(rc.Tile.ToPoint(), cur, curDist, standingOnGrass: false);
                }
                else
                {
                    Vector2 nbVec = new(nb.X, nb.Y);
                    if (loc.objects.ContainsKey(nbVec) || loc.terrainFeatures.ContainsKey(nbVec))
                        EvaluateWaveObstacle(nb, cur, curDist, standingOnGrass: false);
                }

                if (_bfsDist.ContainsKey(nb))
                    continue;
                if (!IsWalkableForWaveBfs(loc, nb, reachable, npc))
                    continue;

                _bfsDist[nb] = curDist + 1;
                _bfsParent[nb] = cur;
                _bfsQueue.Enqueue(nb);
            }
        }

        if (hasPrimary)
        {
            targetTile = primaryTarget.ToVector2();
            standTile = primaryStand;
            waveSteps = _bfsDist.TryGetValue(primaryStand, out int sd) ? sd : primaryWaveDist;
            exactPath = ReconstructBfsPath(start, seed, primaryStand);
            return true;
        }

        if (hasNearCoWorkerFallback)
        {
            targetTile = fallbackTarget.ToVector2();
            standTile = fallbackStand;
            waveSteps = _bfsDist.TryGetValue(fallbackStand, out int sd) ? sd : fallbackWaveDist;
            exactPath = ReconstructBfsPath(start, seed, fallbackStand);
            return true;
        }

        return false;
    }

    /// <summary>
    /// v9.3.9 Picks the next zone-clearing step. <paramref name="executedImmediate"/> is true when the step was handled
    /// this tick without a walking order (an adjacent sweep, or holding the session in place during a short empty-scan
    /// retry); the caller must then skip its idle fallback so the clearing session stays open.
    /// </summary>
    private ActiveDirectorOrder? TryPickNextZoneClearingOrder(GameLocation loc, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick, out bool executedImmediate)
    {
        executedImmediate = false;
        string locName = loc.NameOrUniqueName ?? "Farm";
        Vector2? partnerTile = GetActivePartnerZoneClearTile(profile.ChildNpcId);

        // v9.3.8 Step 1: Immediate adjacent reach (Chebyshev <= 1, ZERO BFS/A*)!
        if (TryFindImmediateAdjacentClearTarget(loc, npc, profile, profile.ChildNpcId, gameTick, partnerTile, out Vector2 immTile, out _))
        {
            npc.controller = null;
            npc.Halt();
            npc.faceGeneralDirection(new Vector2(immTile.X * 64f + 32f, immTile.Y * 64f + 32f));
            bool mutated = TryClearExpansionZoneObstacle(
                loc, immTile, profile, npc, gameTick,
                playVisualAndAudio: true, out _, out _, out _);
            if (mutated)
            {
                RecordZoneClearToday(profile.ChildNpcId);
                TryPlayClearLandSpark(loc, npc, profile, owner, gameTick);
                TryCelebrateZoneCleared(loc, npc, profile, gameTick);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                TryShareSavingDream(loc, npc, profile, owner, gameTick);
            }
            else
            {
                // v9.3.9 Never re-pick the same adjacent tile in a loop when nothing could be cut there
                MarkTileTemporarilySkipped(profile.ChildNpcId, immTile.ToPoint(), gameTick + ZoneClearingRetrySkipTicks);
            }
            _zoneScanCooldownUntilTick.Remove(profile.ChildNpcId);
            _emptyScanStrikesByWorker.Remove(profile.ChildNpcId);
            ulong breather = (ulong)Game1.random.Next((int)ClearingBreatherMinTicks, (int)ClearingBreatherMaxTicks + 1);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + breather;
            OpenClearingSession(profile.ChildNpcId, gameTick);
            executedImmediate = true;
            return null;
        }

        if (_zoneScanCooldownUntilTick.TryGetValue(profile.ChildNpcId, out ulong until) && gameTick < until)
        {
            // v9.3.9 Short empty-scan retry: hold position on task while the session is still open
            executedImmediate = HasOpenClearingSession(profile.ChildNpcId);
            return null;
        }

        // v9.3.8 Step 2: Single expanding wavefront BFS from npc.TilePoint -> mathematically closest target + exact BFS path!
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
        if (!TryFindNearestWavefrontBfsTarget(
                loc, npc, profile, profile.ChildNpcId, gameTick, reachable, partnerTile,
                out Vector2 tile, out Point standTile, out List<Point>? bfsPath, out _))
        {
            // v9.3.9 A single empty scan (targets briefly skipped / reserved by the partner) keeps the session and retries
            // in 1 s; repeated empty scans mark the zone exhausted for 30 in-game minutes and release the child.
            if (HasOpenClearingSession(profile.ChildNpcId) && !RegisterEmptyScan(profile.ChildNpcId))
            {
                _zoneScanCooldownUntilTick[profile.ChildNpcId] = gameTick + 60UL;
                if (npc.controller == null && npc.isMoving())
                    npc.Halt();
                executedImmediate = true;
                return null;
            }

            _emptyScanStrikesByWorker.Remove(profile.ChildNpcId);
            MarkZoneExhausted(profile.ChildNpcId);
            ClearClearingSession(profile.ChildNpcId);
            _zoneScanCooldownUntilTick[profile.ChildNpcId] = gameTick + 180UL;
            TryCelebrateZoneCleared(loc, npc, profile, gameTick);
            return null;
        }

        _emptyScanStrikesByWorker.Remove(profile.ChildNpcId);
        if (bfsPath != null && bfsPath.Count > 1)
            AssignAStarPathController(loc, npc, standTile, bfsPath);
        OpenClearingSession(profile.ChildNpcId, gameTick);

        return new ActiveDirectorOrder
        {
            Kind = DirectorOrderKind.ZoneClearing,
            LocationName = locName,
            TargetTile = tile,
            StandTile = standTile,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    /// <summary>
    /// v9.3.8 Diagnostic report for console command <c>vb_gc_clear_debug &lt;childName&gt;</c> (English SMAPI console text, 0 i18n keys).
    /// </summary>
    public string BuildClearingDiagnosticReport(GrownChildProfile? profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return "[GrownChildren][ClearDebug] No matching grown child profile.";

        var sb = new System.Text.StringBuilder(1024);
        string id = profile.ChildNpcId;
        var npc = GrownChildRegistryService.Instance.GetChildNpcCached(id);
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var partnerNpc = !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
            ? Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false)
            : null;

        string npcPos = npc != null ? $"{npc.currentLocation?.NameOrUniqueName ?? "null"}@({npc.TilePoint.X},{npc.TilePoint.Y}) ctrl={(npc.controller != null)}" : "not_spawned";
        string partnerPos = partnerNpc != null ? $"{partnerNpc.displayName ?? partnerNpc.Name}@{partnerNpc.currentLocation?.NameOrUniqueName ?? "null"}({partnerNpc.TilePoint.X},{partnerNpc.TilePoint.Y})" : "none";
        bool fullMap = profile.Territory?.ClearEntireReachableMap == true;
        bool hasBounds = profile.Territory?.HasBounds == true;
        int coloredZones = profile.Territory?.ColoredZones?.Count ?? 0;
        var ownerArbiter = GrownChildControlArbiter.GetActiveOwner(id);
        string activeStr = "none";
        if (_activeOrders.TryGetValue(id, out var ord))
        {
            float d = npc != null ? Vector2.Distance(npc.Tile, ord.TargetTile) : -1f;
            activeStr = $"{ord.Kind}->({(int)ord.TargetTile.X},{(int)ord.TargetTile.Y}) stand=({ord.StandTile.X},{ord.StandTile.Y}) dist={d:0.0} stuck={ord.StuckTicks}";
        }

        sb.AppendLine($"=== vb_gc_clear_debug: '{profile.DisplayName}' ({id}) ===");
        sb.AppendLine($"  Child={npcPos} | Partner={partnerPos}");
        sb.AppendLine($"  Territory={terrLoc?.NameOrUniqueName ?? "null"} | ClearEntireReachableMap={fullMap} | HasBounds={hasBounds} | ColoredZones={coloredZones} | Eligible={IsZonePreparationEligible(profile)}");
        sb.AppendLine($"  Arbiter={ownerArbiter} (CanTakeTerritoryWork={GrownChildControlArbiter.CanTakeWorkControl(id, ChildWorkEngineKind.TerritoryWork)}) | MorningYield={ResolveMorningVocationYield(terrLoc, profile) ?? "none"}");
        sb.AppendLine($"  ActiveOrder={activeStr} | ClearsToday={(_zoneClearsTodayByChild.TryGetValue(id, out int cc) ? cc : 0)}/{MaxDailyZoneClearingActions} | PartnerClears={GetPartnerZoneClearsToday(id)}/{MaxDailyPartnerZoneClears} | UnreachableToday={_unreachableClearTilesToday.Count}");
        // v9.3.9 Session / exhaustion state and the live controller route (who is actually steering the child)
        string exhaustedStr = _zoneExhaustedUntilTimeByChild.TryGetValue(id, out int exUntil) && Game1.timeOfDay < exUntil ? $"until {exUntil}" : "no";
        sb.AppendLine($"  Session={(HasOpenClearingSession(id) ? "open" : "closed")} | Exhausted={exhaustedStr} | EmptyScans={(_emptyScanStrikesByWorker.TryGetValue(id, out int es) ? es : 0)} | PartnerOnTaskIdle={_partnerIdleOnTask.Contains(id)}");
        if (npc?.controller != null)
        {
            var route = npc.controller.pathToEndPoint;
            string next = "none";
            if (route != null && route.Count > 0)
            {
                var nodes = new System.Text.StringBuilder(48);
                int shown = 0;
                foreach (Point p in route)
                {
                    if (shown > 0) nodes.Append(' ');
                    nodes.Append('(').Append(p.X).Append(',').Append(p.Y).Append(')');
                    if (++shown >= 3) break;
                }
                next = nodes.ToString();
            }
            sb.AppendLine($"  Controller: end=({npc.controller.endPoint.X},{npc.controller.endPoint.Y}) steps={route?.Count ?? 0} next={next} | movementPause={npc.movementPause}");
        }

        if (terrLoc == null || npc == null || !ReferenceEquals(npc.currentLocation, terrLoc))
        {
            sb.AppendLine("  (Child is not currently standing on territory map; skipping obstacle scan.)");
            return sb.ToString();
        }

        string locName = terrLoc.NameOrUniqueName ?? "Farm";
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
        var pastureRects = GetProtectedGrassPastureRects(terrLoc, profile);
        Point from = npc.TilePoint;
        ulong tick = ModEntry.CurrentTick;

        string ExplainTile(Vector2 tileVec, string rawKind, ResourceClump? rc)
        {
            Point pt = tileVec.ToPoint();
            if (!IsTileAllowedForZoneClearing(profile, pt))
                return "REJECTED:outside_clearing_area";
            if (GrownChildTerritoryHelper.IsWarpOrDoorTile(terrLoc, pt.X, pt.Y))
                return "REJECTED:warp_or_door";
            if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(terrLoc, profile, pt.X, pt.Y))
                return "REJECTED:door_safety_margin";
            if (IsTileInsideSiblingTerritory(locName, pt, id))
                return "REJECTED:sibling_territory";
            if (IsTileUnreachableClearToday(locName, pt.X, pt.Y))
                return "REJECTED:blacklisted_today";
            if (IsTileTemporarilySkipped(id, pt, tick))
                return "REJECTED:temp_skipped";

            if (rawKind == "Grass")
            {
                if (terrLoc.terrainFeatures.TryGetValue(tileVec, out var gtf) && gtf is Grass g && g.grassType.Value == BlueGrassType)
                    return "REJECTED:blue_grass";
                if (IsPointInsideAnyRect(pastureRects, pt) && IsZoneGrassPastureProtectedAtTile(terrLoc, profile, pt))
                    return "REJECTED:pasture_protected";
            }

            var kind = ClassifyZoneObstacle(terrLoc, tileVec, profile, out ResourceClump? classified);
            if (kind == ZoneObstacleKind.None)
                return rawKind == "Tree" ? "REJECTED:fruit_tapped_or_moss_tree" : (rawKind == "Object" ? "REJECTED:protected_or_not_debris" : "REJECTED:not_clearable");
            if (!IsObstacleReachableFromAnchor(pt, kind, classified ?? rc, reachable))
                return "REJECTED:off_territory_bfs";
            return $"ACCEPTED({kind})";
        }

        var nearest = new List<(float DistSq, Point Pt, string RawKind, string Status)>(64);
        foreach (var kv in terrLoc.objects.Pairs)
        {
            var obj = kv.Value;
            if (obj == null) continue;
            if (obj.bigCraftable.Value && !obj.IsWeeds()) continue;
            Point pt = kv.Key.ToPoint();
            float dSq = Vector2.DistanceSquared(from.ToVector2(), kv.Key);
            if (dSq > 36f * 36f) continue;
            string rk = obj.IsWeeds() ? "Weeds" : (obj.IsTwig() || obj.ItemId is "294" or "295" ? "Twig" : (obj.ItemId is "343" or "450" or "668" or "670" or "32" or "34" or "36" or "38" or "40" or "42" ? "Stone" : "Object"));
            if (rk == "Object") continue;
            nearest.Add((dSq, pt, rk, ExplainTile(kv.Key, rk, null)));
        }
        foreach (var kv in terrLoc.terrainFeatures.Pairs)
        {
            if (kv.Value is not Grass && kv.Value is not Tree) continue;
            Point pt = kv.Key.ToPoint();
            float dSq = Vector2.DistanceSquared(from.ToVector2(), kv.Key);
            if (dSq > 36f * 36f) continue;
            string rk = kv.Value is Grass ? "Grass" : "Tree";
            nearest.Add((dSq, pt, rk, ExplainTile(kv.Key, rk, null)));
        }
        for (int i = 0; i < terrLoc.resourceClumps.Count; i++)
        {
            var rc = terrLoc.resourceClumps[i];
            if (rc == null) continue;
            Point pt = rc.Tile.ToPoint();
            float dSq = Vector2.DistanceSquared(from.ToVector2(), rc.Tile);
            if (dSq > 36f * 36f) continue;
            nearest.Add((dSq, pt, "Clump", ExplainTile(rc.Tile, "Clump", rc)));
        }

        nearest.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
        int showCount = Math.Min(8, nearest.Count);
        sb.AppendLine($"  Nearest {showCount} obstacles within 36 tiles (reachableBFS={reachable.Count}):");
        for (int i = 0; i < showCount; i++)
        {
            var n = nearest[i];
            sb.AppendLine($"    #{i + 1}: ({n.Pt.X},{n.Pt.Y}) dist={MathF.Sqrt(n.DistSq).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} {n.RawKind} -> {n.Status}");
        }

        Vector2? partnerTile = GetActivePartnerZoneClearTile(id);
        if (TryFindImmediateAdjacentClearTarget(terrLoc, npc, profile, id, tick, partnerTile, out Vector2 immT, out var immK))
        {
            sb.AppendLine($"  WavefrontPick: IMMEDIATE_ADJACENT ({(int)immT.X},{(int)immT.Y}) kind={immK} steps=0");
        }
        else if (TryFindNearestWavefrontBfsTarget(terrLoc, npc, profile, id, tick, reachable, partnerTile, out Vector2 wfT, out Point wfStand, out List<Point>? wfPath, out int wfSteps))
        {
            var wfKind = ClassifyZoneObstacle(terrLoc, wfT, profile, out _);
            sb.AppendLine($"  WavefrontPick: ({(int)wfT.X},{(int)wfT.Y}) kind={wfKind} stand=({wfStand.X},{wfStand.Y}) bfsSteps={wfSteps} pathLen={wfPath?.Count ?? 0}");
        }
        else
        {
            sb.AppendLine("  WavefrontPick: NONE (no reachable clearable obstacle found)");
        }

        return sb.ToString();
    }

    public void OnReturnedToTitle()
    {
        ClearRuntimeState();
    }

    public void OnSaveLoaded()
    {
        ClearRuntimeState();
    }

    public void OnDayStarted()
    {
        ClearRuntimeState();
        RescueStrandedOnTerritories("day_start");
    }

    private void RescueStrandedOnTerritories(string reason)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc == null)
                continue;

            var childNpc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (childNpc != null && ReferenceEquals(childNpc.currentLocation, terrLoc))
            {
                if (GrownChildTerritoryHelper.TryRescueNpcIfOffReachableArea(terrLoc, childNpc, profile, $"child:{reason}"))
                    _activeOrders.Remove(profile.ChildNpcId);
            }

            if (profile.CourtshipStage >= 1 && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            {
                var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                if (partner != null && ReferenceEquals(partner.currentLocation, terrLoc))
                {
                    if (GrownChildTerritoryHelper.TryRescueNpcIfOffReachableArea(terrLoc, partner, profile, $"partner:{reason}"))
                        _partnerZoneOrders.Remove(profile.ChildNpcId);
                }
            }
        }
    }

    public void OnDayEnding()
    {
        _activeOrders.Clear();
        _clearingBreatherUntilByChild.Clear();
        _lastZoneClearTimeOfDayByChild.Clear();
        _partnerZoneOrders.Clear();
        _partnerZonePauseUntilTick.Clear();
        _partnerZoneScanCooldownUntilTick.Clear();
        _partnerIdleOnTask.Clear();
        _emptyScanStrikesByWorker.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
            ClearRuntimeState(keepDailyCounters: true);
    }

    private void ClearRuntimeState(bool keepDailyCounters = false)
    {
        _activeOrders.Clear();
        _partnerZoneOrders.Clear();
        _bfsQueue.Clear();
        _bfsDist.Clear();
        _bfsParent.Clear();
        _waveClumpMap.Clear();
        _waveEvaluatedTargets.Clear();
        _pauseUntilTickByChild.Clear();
        _zoneScanCooldownUntilTick.Clear();
        _pendingZoneWorkCache.Clear();
        _pastureCache.Clear();
        _partnerZonePauseUntilTick.Clear();
        _partnerZoneScanCooldownUntilTick.Clear();
        _zoneYieldCache.Clear();
        _zoneYieldWaitingSinceTick.Clear();
        _zoneYieldSuppressedUntilTick.Clear();
        // v9.3.11 (point 4): a GMCM toggle never resets today's forestry / zone / partner caps or once-per-day bubbles
        if (keepDailyCounters)
            return;
        _clearingBreatherUntilByChild.Clear();
        _emptyScanStrikesByWorker.Clear();
        _zoneExhaustedUntilTimeByChild.Clear();
        _clearWalkFailuresToday.Clear();
        _partnerIdleOnTask.Clear();
        _bfsQueue.Clear();
        _bfsDist.Clear();
        _bfsParent.Clear();
        _waveClumpMap.Clear();
        _waveEvaluatedTargets.Clear();
        _pauseUntilTickByChild.Clear();
        _forestryGathersTodayByChild.Clear();
        _zoneClearsTodayByChild.Clear();
        _lastZoneClearTimeOfDayByChild.Clear();
        _zoneScanCooldownUntilTick.Clear();
        _pendingZoneWorkCache.Clear();
        _pastureCache.Clear();
        _partnerZoneOrders.Clear();
        _partnerZoneClearsToday.Clear();
        _partnerZonePauseUntilTick.Clear();
        _partnerZoneScanCooldownUntilTick.Clear();
        _skippedTilesByChild.Clear();
        _unreachableClearTilesToday.Clear();
        _didArtisanBubbleToday.Clear();
        _didForestryBubbleToday.Clear();
        _didClearLandSparkToday.Clear();
        _didClearDoneCelebrationToday.Clear();
        _didSavingDreamRollToday.Clear();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.0 Sparks of life: zone clearing joy, "all clear" celebration, saving for the next build
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// First natural obstacle cleared today by a watched child (physical work only): a heart / music emote and one of
    /// 3 warm bubbles, at most once per child per day, respecting the shared bubble breathing room.
    /// </summary>
    private void TryPlayClearLandSpark(GameLocation loc, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        if (_didClearLandSparkToday.Contains(profile.ChildNpcId)
            || !GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc)
            || !BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            return;

        _didClearLandSparkToday.Add(profile.ChildNpcId);
        npc.doEmote(Game1.random.NextDouble() < 0.5 ? 20 : 56);
        string line = I18n.Get($"grown_child.empire.clear_land.v{Game1.random.Next(1, ClearLandSparkVariants + 1)}", new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner),
            childName = profile.DisplayName
        });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600, isPrioritySpeech: false);
    }

    /// <summary>
    /// The child has been clearing the zone today and a scan confirms 0 natural obstacles remain inside TerritoryBounds:
    /// a little hop, a heart and a proud bubble, once per child per day. The scan only runs after a clear or an empty
    /// throttled zone scan (never per frame).
    /// </summary>
    private void TryCelebrateZoneCleared(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (_didClearDoneCelebrationToday.Contains(profile.ChildNpcId)
            || !_zoneClearsTodayByChild.TryGetValue(profile.ChildNpcId, out int clearsToday)
            || clearsToday <= 0
            || !GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc)
            || CountRemainingZoneObstacles(loc, profile, stopAt: 1) > 0)
            return;

        _didClearDoneCelebrationToday.Add(profile.ChildNpcId);
        npc.jumpWithoutSound();
        npc.doEmote(20);
        PlayZoneCue(loc, "reward", npc.Tile);
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            return;

        var owner = ResolveOwnerForBubble(profile);
        string line = I18n.Get($"grown_child.empire.clear_done.v{Game1.random.Next(1, ClearDoneVariants + 1)}", new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner),
            childName = profile.DisplayName
        });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000, isPrioritySpeech: false);
    }

    /// <summary>
    /// After a finished work action in the territory, a low-chance roll (max 1 roll per child per day) lets the child
    /// share what they are saving up for: the next planned build from <see cref="GrownChildEstateBuilderService.EvaluateNextBuildForecast"/>
    /// (evaluated at most once per child per day, only when the roll succeeds and the bubble can be shown).
    /// </summary>
    private void TryShareSavingDream(GameLocation loc, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        if (_didSavingDreamRollToday.Contains(profile.ChildNpcId)
            || Game1.random.NextDouble() >= SavingDreamChancePerWorkAction
            || !BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            return;

        _didSavingDreamRollToday.Add(profile.ChildNpcId);
        var forecast = GrownChildEstateBuilderService.EvaluateNextBuildForecast(profile);
        bool isSavingUp = string.Equals(forecast.StatusKind, "needs_resources", StringComparison.OrdinalIgnoreCase)
            || string.Equals(forecast.StatusKind, "cooldown", StringComparison.OrdinalIgnoreCase);
        if (!isSavingUp || string.IsNullOrWhiteSpace(forecast.TargetName))
            return;

        string line = I18n.Get($"grown_child.empire.saving_dream.v{Game1.random.Next(1, SavingDreamVariants + 1)}", new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner),
            childName = profile.DisplayName,
            buildingName = forecast.TargetName
        });
        npc.doEmote(32);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000, isPrioritySpeech: false);
    }

    private static Farmer? ResolveOwnerForBubble(GrownChildProfile profile)
    {
        return Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: true)
            ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false)
            ?? Game1.MasterPlayer;
    }

    /// <summary>
    /// Returns why the Director must yield to the child's primary vocation this morning, or null when it may work.
    /// Rancher: only from 07:30 (<see cref="GrownChildRanchService.MorningRanchRoutineStartTime"/>), when the ranch engine
    /// really starts its morning routine; before that the old guard kept a child with a Coop/Barn idle at the door from
    /// 06:30. Farmer: only while dry owned crops exist and the mini-farm engine is enabled (it runs from 06:30).
    /// Cheap checks first; called at most once per idle child every 60-120 ticks, never per frame.
    /// </summary>
    private static string? ResolveMorningVocationYield(GameLocation? terrLoc, GrownChildProfile profile)
    {
        int now = Game1.timeOfDay;
        if (now >= 1030)
            return null;

        if (profile.IsRancher
            && now >= GrownChildRanchService.MorningRanchRoutineStartTime
            && GrownChildTerritoryHelper.CanPerformRanching(profile)
            && GrownChildRanchService.Instance.HasPendingMorningRanchWork(profile))
            return "ranch_morning";

        if (profile.IsFarmer
            && ModEntry.Config?.EnableIndependentChildMiniFarm != false
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && GrownChildMiniFarmService.HasUnwateredOwnedCrops(terrLoc, profile))
            return "dry_crops";

        return null;
    }

    private readonly Dictionary<string, (ulong Tick, string? Reason)> _zoneYieldCache = new(StringComparer.OrdinalIgnoreCase);
    private const ulong ZoneYieldCacheTicks = 60UL;

    /// <summary>
    /// v9.3.11 (D3): why "clear the zone / whole map" must wait right now, or null. Ripe or dry owned crops, planting,
    /// pending ranch care and the Act 3 territory fishing window all come BEFORE zone clearing (artisan harvest /
    /// reload and pond output already run first in the Director itself). Cached per child for ~1 s (never per frame).
    /// </summary>
    private string? ResolveZoneClearingYield(GameLocation? terrLoc, GrownChildProfile profile, ulong gameTick)
    {
        if (_zoneYieldCache.TryGetValue(profile.ChildNpcId, out var cached)
            && gameTick >= cached.Tick && gameTick - cached.Tick < ZoneYieldCacheTicks)
        {
            return cached.Reason;
        }

        string? reason = null;
        if (terrLoc != null)
        {
            if (ModEntry.Config?.EnableIndependentChildMiniFarm != false
                && GrownChildTerritoryHelper.CanPerformFarming(profile)
                && GrownChildMiniFarmService.HasPendingOutdoorGardenWork(terrLoc, profile))
            {
                reason = "garden";
            }
            else if (GrownChildTerritoryHelper.CanPerformRanching(profile)
                && ModEntry.Config?.EnableIndependentChildMiniFarm != false
                && Game1.timeOfDay >= GrownChildRanchService.MorningRanchRoutineStartTime
                && GrownChildRanchService.Instance.HasPendingMorningRanchWork(profile))
            {
                reason = "ranch";
            }
            else if (GrownChildFisherService.IsSecondaryTerritoryFishingWindowOpen(profile, terrLoc, Game1.timeOfDay))
            {
                reason = "fishing_window";
            }
        }

        // Anti-livelock: if the garden / ranch engine has not picked the work up within ~30 s (unreachable tile, engine
        // busy elsewhere), clearing resumes for ~10 in-game minutes (v9.3.13: 600 ticks, was 36000 = ~14 game hours)
        // instead of leaving the child idle all day, and the garden gets its turn back right after.
        if (reason is "garden" or "ranch")
        {
            bool engineBusy = GrownChildMiniFarmService.Instance.HasActivePhysicalOrder(profile.ChildNpcId)
                || GrownChildRanchService.Instance.HasActivePhysicalOrder(profile.ChildNpcId);
            if (_zoneYieldSuppressedUntilTick.TryGetValue(profile.ChildNpcId, out ulong suppressedUntil) && gameTick < suppressedUntil)
            {
                reason = null;
            }
            else if (engineBusy)
            {
                _zoneYieldWaitingSinceTick.Remove(profile.ChildNpcId);
            }
            else if (!_zoneYieldWaitingSinceTick.TryGetValue(profile.ChildNpcId, out ulong since))
            {
                _zoneYieldWaitingSinceTick[profile.ChildNpcId] = gameTick;
            }
            else if (gameTick - since > 1800UL)
            {
                _zoneYieldWaitingSinceTick.Remove(profile.ChildNpcId);
                _zoneYieldSuppressedUntilTick[profile.ChildNpcId] = gameTick + ZoneYieldSuppressTicks;
                reason = null;
            }
        }
        else
        {
            _zoneYieldWaitingSinceTick.Remove(profile.ChildNpcId);
        }

        _zoneYieldCache[profile.ChildNpcId] = (gameTick, reason);
        return reason;
    }

    /// <summary>v9.3.13 Anti-livelock suppression window: ~10 in-game minutes (7 s real per 10 game minutes at 60 FPS, rounded up).</summary>
    private const ulong ZoneYieldSuppressTicks = 600UL;

    private readonly Dictionary<string, ulong> _zoneYieldWaitingSinceTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _zoneYieldSuppressedUntilTick = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// QA console line (<c>vb_gc_where</c>, English debug text, no i18n) explaining whether zone clearing can run now.
    /// </summary>
    public string GetZoneClearingDebugLine(GrownChildProfile? profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return "ZoneClear: n/a";

        string id = profile.ChildNpcId;
        bool eligible = IsZonePreparationEligible(profile);
        string eligibleStr = eligible
            ? "true"
            : $"false(independent={profile.IsIndependent}, expansion={profile.IsExpansionActive}, bounds={profile.Territory?.HasBounds == true}, gmcm={ModEntry.Config?.AllowGrownChildClearBlockingDebris != false})";

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        int pending = eligible ? CountRemainingZoneObstacles(terrLoc, profile) : 0;
        int clears = _zoneClearsTodayByChild.TryGetValue(id, out int c) ? c : 0;
        string active = _activeOrders.TryGetValue(id, out var order)
            ? $"{order.Kind}->({(int)order.TargetTile.X},{(int)order.TargetTile.Y}) stand=({order.StandTile.X},{order.StandTile.Y}) stuck={order.StuckTicks}"
            : "none";
        string arbiter = GrownChildControlArbiter.GetActiveOwner(id).ToString();
        bool canWork = GrownChildControlArbiter.CanTakeWorkControl(id, ChildWorkEngineKind.TerritoryWork);
        string morningYield = ResolveMorningVocationYield(terrLoc, profile) ?? "none";
        bool inWindow = Game1.timeOfDay >= ZoneClearingStartTime && Game1.timeOfDay <= ZoneClearingEndTime;

        string clearMode = profile.Territory?.ClearEntireReachableMap == true ? "full_map" : "zones_only";
        return $"ZoneClear: eligible={eligibleStr} | mode={clearMode} | session={(HasOpenClearingSession(id) ? "open" : "closed")} | exhausted={IsZoneExhaustedNow(id)} | pending={pending} | clearsToday={clears}/{MaxDailyZoneClearingActions} | activeOrder={active} | arbiter={arbiter}(canWork={canWork}) | morningYield={morningYield} | window={inWindow}"
            + (profile.IsMarried
                ? $" | partner=(clearsToday={GetPartnerZoneClearsToday(id)}/{MaxDailyPartnerZoneClears}, activeTile={(GetActivePartnerZoneClearTile(id) is Vector2 pt ? $"({(int)pt.X},{(int)pt.Y})" : "none")})"
                : string.Empty);
    }

    public void Update(ulong gameTick)
    {
        // v9.0 Phase offset 8: staggered against the other child services' 10-tick loops (no shared spike frame)
        if (!Context.IsWorldReady || !Context.IsMainPlayer || (gameTick + UpdatePhaseOffset) % TickInterval != 0)
            return;
        if (Game1.eventUp || Game1.paused || !GrownChildRegistryService.Instance.IsSystemActive)
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                ClearClearingSession(profile.ChildNpcId);
                continue;
            }

            var loc = npc.currentLocation;
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            bool inTerrLoc = terrLoc != null && ReferenceEquals(loc, terrLoc);

            // v9.2.1 Gentle auto-rescue every 60 ticks BEFORE expansion & work-control guards so Act 2 or
            // MiniFarm/Ranch/Fisher children (and courting/married partners on terrLoc) are rescued live too.
            if ((gameTick + UpdatePhaseOffset) % 60UL == 0UL
                && terrLoc != null
                && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(terrLoc))
            {
                if (inTerrLoc && GrownChildTerritoryHelper.TryRescueNpcIfOffReachableArea(terrLoc, npc, profile, "child:update"))
                {
                    _activeOrders.Remove(profile.ChildNpcId);
                    ClearClearingSession(profile.ChildNpcId);
                    _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
                    continue;
                }

                if (profile.CourtshipStage >= 1 && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                {
                    var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                    if (partnerNpc != null
                        && ReferenceEquals(partnerNpc.currentLocation, terrLoc)
                        && GrownChildTerritoryHelper.TryRescueNpcIfOffReachableArea(terrLoc, partnerNpc, profile, "partner:update"))
                    {
                        _partnerZoneOrders.Remove(profile.ChildNpcId);
                        _partnerZonePauseUntilTick[profile.ChildNpcId] = gameTick + 30UL;
                    }
                }
            }

            if (!profile.IsExpansionActive
                && !GrownChildTerritoryHelper.CanPerformArtisan(profile)
                && profile.Territory?.ClearEntireReachableMap != true)
                continue;

            // Yield to any higher-priority system OR any other active level-40 physical work engine (MiniFarm / Ranch / Fisher)
            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.TerritoryWork))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                ClearClearingSession(profile.ChildNpcId);
                continue;
            }

            bool inOwnedBuilding = !inTerrLoc && IsOwnedEstateBuildingLocation(profile, loc);

            if (!inTerrLoc && !inOwnedBuilding)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                ClearClearingSession(profile.ChildNpcId);
                continue;
            }

            // 60 FPS Dual-Engine Guard: run physical A* ONLY when a player is in this location or (v9.3.11, point 11)
            // anywhere in the child's territory/home/owned buildings - the offscreen batch is skipped in that case, so
            // the live engine must cover it (same rule as the MiniFarm), never leaving a window where nobody works.
            if (!GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc)
                && !GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(profile, terrLoc))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                ClearClearingSession(profile.ChildNpcId);
                continue;
            }

            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: true)
                ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false)
                ?? Game1.MasterPlayer
                ?? Game1.player;

            if (_activeOrders.TryGetValue(profile.ChildNpcId, out var activeOrder))
            {
                string curLocName = loc.NameOrUniqueName ?? string.Empty;
                if (!string.Equals(activeOrder.LocationName, curLocName, StringComparison.OrdinalIgnoreCase))
                {
                    _activeOrders.Remove(profile.ChildNpcId);
                    ClearClearingSession(profile.ChildNpcId);
                    continue;
                }

                // v9.3.11 (D3): a running clearing session hands the child over as soon as crops / ranch / fishing need them
                if (activeOrder.Kind == DirectorOrderKind.ZoneClearing
                    && ResolveZoneClearingYield(terrLoc, profile, gameTick) != null)
                {
                    _activeOrders.Remove(profile.ChildNpcId);
                    ClearClearingSession(profile.ChildNpcId);
                    npc.controller = null;
                    npc.Halt();
                    _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 60UL;
                    continue;
                }

                TickActiveOrder(loc, npc, profile, owner, activeOrder, gameTick);
                continue;
            }

            if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong pauseUntil) && gameTick < pauseUntil)
                continue;

            // In the morning (< 10:30), let primary vocation urgent work (watering dry crops / morning animal care) go first,
            // but only while that work can actually run now (v9.0.0 fix: no idle 06:30-07:30 wait at the door)
            if (inTerrLoc && ResolveMorningVocationYield(terrLoc, profile) != null)
            {
                ClearClearingSession(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 60UL;
                continue;
            }

            ActiveDirectorOrder? nextOrder = null;

            // Priority 1: Artisan machine harvest (08:00-17:00) in territory or owned Shed interior
            if (GrownChildTerritoryHelper.CanPerformArtisan(profile)
                && Game1.timeOfDay >= 800 && Game1.timeOfDay <= 1700)
            {
                nextOrder = TryPickNextArtisanOrder(loc, npc, profile, gameTick);
            }

            // Priority 1B: Owned Fish Pond output collection (08:00-17:00) outdoors in territory
            if (nextOrder == null
                && inTerrLoc
                && GrownChildTerritoryHelper.CanPerformFishPond(profile)
                && Game1.timeOfDay >= 800 && Game1.timeOfDay <= 1700)
            {
                nextOrder = TryPickNextFishPondOrder(loc, npc, profile, gameTick);
            }

            // Priority 1D (v9.3.11 D3: before zone clearing): reload idle child-owned artisan machines (08:00-17:00, max 1/machine/day)
            if (nextOrder == null
                && GrownChildTerritoryHelper.CanPerformArtisan(profile)
                && Game1.timeOfDay >= 800 && Game1.timeOfDay <= 1700)
            {
                nextOrder = TryPickNextArtisanReloadOrder(loc, npc, profile, gameTick);
            }

            // Priority 1C (v9.3.8 Immediate Adjacent Reach + Wavefront BFS, v9.3.9 continuous session): clear natural obstacles in territory
            // v9.3.11 (D3): only once crops, ranch care and the Act 3 fishing window no longer need the child
            if (nextOrder == null
                && inTerrLoc
                && IsZonePreparationEligible(profile)
                && Game1.timeOfDay >= ZoneClearingStartTime && Game1.timeOfDay <= ZoneClearingEndTime
                && CanClearMoreZoneObstaclesToday(profile.ChildNpcId)
                && !IsZoneExhaustedNow(profile.ChildNpcId)
                && ResolveZoneClearingYield(terrLoc, profile, gameTick) == null)
            {
                nextOrder = TryPickNextZoneClearingOrder(loc, npc, profile, owner, gameTick, out bool executedImmediate);
                if (executedImmediate)
                    continue;
            }

            // Priority 2: Controlled Forestry gathering (09:00-16:00) outdoors in territory
            if (nextOrder == null
                && inTerrLoc
                && GrownChildTerritoryHelper.CanPerformForestry(profile)
                && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false
                && Game1.timeOfDay >= 900 && Game1.timeOfDay <= 1600
                && CanGatherMoreForestryToday(profile.ChildNpcId)
                && ResolveZoneClearingYield(terrLoc, profile, gameTick) == null)
            {
                nextOrder = TryPickNextForestryOrder(loc, npc, profile, gameTick);
            }

            if (nextOrder != null)
            {
                _activeOrders[profile.ChildNpcId] = nextOrder;
                TickActiveOrder(loc, npc, profile, owner, nextOrder, gameTick);
            }
            else
            {
                // 2-second idle cooldown so territories are never re-scanned 6x/sec when idle
                ClearClearingSession(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
            }
        }
    }

    private void TickActiveOrder(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ActiveDirectorOrder order,
        ulong gameTick)
    {
        if (!IsOrderStillValid(loc, profile, order))
        {
            _activeOrders.Remove(profile.ChildNpcId);
            if (order.Kind == DirectorOrderKind.ZoneClearing)
            {
                npc.controller = null;
                npc.Halt();
                OpenClearingSession(profile.ChildNpcId, gameTick);
            }
            return;
        }

        float distToTarget = Vector2.Distance(npc.Tile, order.TargetTile);
        float distToStand = Vector2.Distance(npc.Tile, order.StandTile.ToVector2());
        if (distToTarget <= 1.65f || distToStand <= 0.85f)
        {
            npc.controller = null;
            npc.Halt();
            npc.faceGeneralDirection(new Vector2(order.TargetTile.X * 64f + 32f, order.TargetTile.Y * 64f + 32f));

            bool mutated = false;
            if (order.Kind == DirectorOrderKind.ArtisanHarvest)
            {
                if (loc.objects.TryGetValue(order.TargetTile, out var machine)
                    && GrownChildTerritoryHelper.IsChildOwnedMachine(machine, profile.ChildNpcId))
                {
                    mutated = TryHarvestArtisanMachine(
                        loc, order.TargetTile, machine, profile, npc, owner, gameTick,
                        playVisualAndAudio: true, out _);
                    if (mutated)
                    {
                        // v9.2.2 A displaced machine is never reloaded in place: once collected it moves to the zones
                        if (!GrownChildEstateBuilderService.TryReloadIdleOwnedArtisanMachine(loc, machine, profile))
                            GrownChildEstateBuilderService.TryRelocateDisplacedArtisanMachine(loc, order.TargetTile, machine, profile, playVisualAndAudio: true);
                    }
                }
            }
            else if (order.Kind == DirectorOrderKind.ArtisanReload)
            {
                if (loc.objects.TryGetValue(order.TargetTile, out var machine)
                    && GrownChildTerritoryHelper.IsChildOwnedMachine(machine, profile.ChildNpcId))
                {
                    mutated = GrownChildEstateBuilderService.TryReloadIdleOwnedArtisanMachine(loc, machine, profile);
                    if (mutated)
                        PlayZoneCue(loc, "Ship", order.TargetTile);
                }
            }
            else if (order.Kind == DirectorOrderKind.ZoneClearing)
            {
                if (CanClearMoreZoneObstaclesToday(profile.ChildNpcId))
                {
                    mutated = TryClearExpansionZoneObstacle(
                        loc, order.TargetTile, profile, npc, gameTick,
                        playVisualAndAudio: true, out _, out _, out _);
                    if (mutated)
                    {
                        RecordZoneClearToday(profile.ChildNpcId);
                        // v9.0 Sparks of life: joy on the first clear of the day, then a hop when the zone is all clear
                        TryPlayClearLandSpark(loc, npc, profile, owner, gameTick);
                        TryCelebrateZoneCleared(loc, npc, profile, gameTick);
                    }
                }
            }
            else if (order.Kind == DirectorOrderKind.FishPondHarvest)
            {
                if (order.TargetPond != null)
                {
                    mutated = GrownChildEstateBuilderService.TryHarvestOwnedFishPond(
                        order.TargetPond, loc, profile, npc, owner, gameTick,
                        playVisualAndAudio: true, out _);
                }
            }
            else if (order.Kind == DirectorOrderKind.ForestryResource)
            {
                if (CanGatherMoreForestryToday(profile.ChildNpcId))
                {
                    mutated = TryGatherNaturalResourceTile(
                        loc, order.TargetTile, profile, npc, owner, gameTick,
                        playVisualAndAudio: true, out _, out _, out _);
                    if (mutated)
                        RecordForestryGatherToday(profile.ChildNpcId);
                }
            }

            if (mutated)
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                // v9.0 Saving dream: only while working on the territory map itself (not inside a Shed interior)
                var workTerrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
                if (workTerrLoc != null && ReferenceEquals(loc, workTerrLoc))
                    TryShareSavingDream(loc, npc, profile, owner, gameTick);
            }

            _activeOrders.Remove(profile.ChildNpcId);
            if (order.Kind == DirectorOrderKind.ZoneClearing)
            {
                // v9.3.8 Snappy natural pause (8-12 ticks); v9.3.9 the clearing session stays open so nothing hijacks between cuts
                ulong breather = (ulong)Game1.random.Next((int)ClearingBreatherMinTicks, (int)ClearingBreatherMaxTicks + 1);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + breather;
                if (!mutated)
                    MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + ZoneClearingRetrySkipTicks);
                OpenClearingSession(profile.ChildNpcId, gameTick);
            }
            else
            {
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 45UL;
            }
            return;
        }

        // v9.3.12 Drift guard: a moving child resets the tile-based stuck watchdog below, so a latched +X escape is caught here
        order.LastOnPathTile = ApplyPathDriftGuard(loc, npc, order.LastOnPathTile);

        // Anti-stuck watchdog. v9.3.9 ZoneClearing: ~5 s budget (vanilla PathFindController give-up), with tool pauses or
        // a farmer / NPC right beside the child counted at 1/3 rate; on failure the wavefront simply re-picks from the current
        // tile (no second A* stand search), and the tile is blacklisted for the day only after repeated failures.
        bool isClearingOrder = order.Kind == DirectorOrderKind.ZoneClearing;
        if (Vector2.DistanceSquared(npc.Tile, order.LastTile) < 0.01f)
        {
            // A momentary block (tool pause / farmer or NPC beside) counts at 1/3 rate: patient, but never an endless wait
            order.StuckTicks += isClearingOrder && IsTransientlyBlocked(loc, npc) ? (int)TickInterval / 3 : (int)TickInterval;
            if (order.StuckTicks >= (isClearingOrder ? ZoneClearingMaxStuckTicks : MaxStuckTicks))
            {
                FailActiveOrder(loc, npc, profile, order, gameTick);
                return;
            }
        }
        else
        {
            order.LastTile = npc.Tile;
            order.StuckTicks = 0;
        }

        // Vanilla drops the controller after 5 s blocked or on a newly placed solid object: re-path once to the same stand
        if (npc.controller == null
            && !TryStartAStarWalk(loc, npc, order.StandTile, maxExpansions: 5500, avoidWarpTiles: isClearingOrder, requireExactGoal: isClearingOrder))
        {
            FailActiveOrder(loc, npc, profile, order, gameTick);
        }
    }

    private void FailActiveOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ActiveDirectorOrder order, ulong gameTick)
    {
        npc.controller = null;
        npc.Halt();
        _activeOrders.Remove(profile.ChildNpcId);
        if (order.Kind == DirectorOrderKind.ZoneClearing)
        {
            RegisterClearWalkFailure(profile.ChildNpcId, loc.NameOrUniqueName ?? "Farm", order.TargetTile.ToPoint(), gameTick);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + ClearingBreatherMinTicks;
            OpenClearingSession(profile.ChildNpcId, gameTick);
            return;
        }

        MarkTileTemporarilySkipped(profile.ChildNpcId, GetOrderSkipKey(order), gameTick + 36000UL);
        _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
    }

    /// <summary>
    /// v9.3.7 (P1-B10-01) Consistent skip key across pickers and failure handlers:
    /// FishPond orders check <c>(pond.tileX, pond.tileY)</c> in <see cref="TryPickNextFishPondOrder"/>, so marking
    /// the same pond origin prevents infinite A* retry loops when a pond perimeter is temporarily blocked.
    /// </summary>
    private static Point GetOrderSkipKey(ActiveDirectorOrder order)
    {
        return order.Kind == DirectorOrderKind.FishPondHarvest && order.TargetPond != null
            ? new Point(order.TargetPond.tileX.Value, order.TargetPond.tileY.Value)
            : order.TargetTile.ToPoint();
    }

    private ActiveDirectorOrder? TryPickNextArtisanOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (loc.objects == null || loc.objects.Length == 0)
            return null;

        float bestDistSq = float.MaxValue;
        Vector2 bestTile = Vector2.Zero;
        Point bestStand = Point.Zero;
        bool found = false;

        foreach (var kv in loc.objects.Pairs)
        {
            var obj = kv.Value;
            if (!GrownChildTerritoryHelper.IsChildOwnedMachine(obj, profile.ChildNpcId))
                continue;
            if (!obj.readyForHarvest.Value || obj.heldObject.Value == null)
                continue;

            Point pt = kv.Key.ToPoint();
            if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                continue;

            if (!TryFindAdjacentStandTile(loc, pt, npc.TilePoint, out Point stand))
                continue;

            float dSq = Vector2.DistanceSquared(npc.Tile, kv.Key);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                found = true;
            }
        }

        if (!found)
            return null;

        return new ActiveDirectorOrder
        {
            Kind = DirectorOrderKind.ArtisanHarvest,
            LocationName = loc.NameOrUniqueName ?? "Farm",
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private ActiveDirectorOrder? TryPickNextArtisanReloadOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (loc.objects == null || loc.objects.Length == 0)
            return null;

        float bestDistSq = float.MaxValue;
        Vector2 bestTile = Vector2.Zero;
        Point bestStand = Point.Zero;
        bool found = false;

        foreach (var kv in loc.objects.Pairs)
        {
            var obj = kv.Value;
            if (!GrownChildEstateBuilderService.CanReloadOwnedArtisanMachine(loc, obj, profile))
                continue;

            Point pt = kv.Key.ToPoint();
            if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                continue;

            if (!TryFindAdjacentStandTile(loc, pt, npc.TilePoint, out Point stand))
                continue;

            float dSq = Vector2.DistanceSquared(npc.Tile, kv.Key);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                found = true;
            }
        }

        if (!found)
            return null;

        return new ActiveDirectorOrder
        {
            Kind = DirectorOrderKind.ArtisanReload,
            LocationName = loc.NameOrUniqueName ?? "Farm",
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private ActiveDirectorOrder? TryPickNextFishPondOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (loc.buildings == null || loc.buildings.Count == 0)
            return null;

        float bestDistSq = float.MaxValue;
        FishPond? bestPond = null;
        Vector2 bestTarget = Vector2.Zero;
        Point bestStand = Point.Zero;

        for (int i = 0; i < loc.buildings.Count; i++)
        {
            if (loc.buildings[i] is not FishPond pond)
                continue;
            if (!GrownChildEstateBuilderService.IsOwnedEstateBuilding(pond, profile.ChildNpcId))
                continue;
            if (pond.daysOfConstructionLeft.Value > 0 || pond.output.Value == null)
                continue;
            // v9.3.10 (A3g): with the economy disabled the child never collects (the output stays for the player)
            if (!GrownChildEconomyService.IsEconomyEnabled())
                continue;

            Point pondOrigin = new(pond.tileX.Value, pond.tileY.Value);
            if (IsTileTemporarilySkipped(profile.ChildNpcId, pondOrigin, gameTick))
                continue;

            if (!TryFindPondPerimeterStandTile(loc, pond, npc.TilePoint, out Point stand, out Vector2 faceTile))
                continue;

            float dSq = Vector2.DistanceSquared(npc.Tile, stand.ToVector2());
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestPond = pond;
                bestTarget = faceTile;
                bestStand = stand;
            }
        }

        if (bestPond == null)
            return null;

        return new ActiveDirectorOrder
        {
            Kind = DirectorOrderKind.FishPondHarvest,
            LocationName = loc.NameOrUniqueName ?? "Farm",
            TargetTile = bestTarget,
            StandTile = bestStand,
            TargetPond = bestPond,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private static bool TryFindPondPerimeterStandTile(GameLocation loc, FishPond pond, Point fromTile, out Point bestStand, out Vector2 faceTile)
    {
        bestStand = Point.Zero;
        faceTile = new Vector2(pond.tileX.Value + 2, pond.tileY.Value + 2);
        int x0 = pond.tileX.Value;
        int y0 = pond.tileY.Value;
        int w = Math.Max(1, pond.tilesWide.Value);
        int h = Math.Max(1, pond.tilesHigh.Value);

        float bestDistSq = float.MaxValue;
        bool found = false;

        for (int dx = 0; dx < w; dx++)
        {
            Point south = new(x0 + dx, y0 + h);
            Point north = new(x0 + dx, y0 - 1);
            CheckPerimeterCandidate(loc, south, fromTile, ref bestDistSq, ref bestStand, ref found);
            CheckPerimeterCandidate(loc, north, fromTile, ref bestDistSq, ref bestStand, ref found);
        }
        for (int dy = 0; dy < h; dy++)
        {
            Point west = new(x0 - 1, y0 + dy);
            Point east = new(x0 + w, y0 + dy);
            CheckPerimeterCandidate(loc, west, fromTile, ref bestDistSq, ref bestStand, ref found);
            CheckPerimeterCandidate(loc, east, fromTile, ref bestDistSq, ref bestStand, ref found);
        }

        return found;
    }

    private static void CheckPerimeterCandidate(GameLocation loc, Point cand, Point fromTile, ref float bestDistSq, ref Point bestStand, ref bool found, HashSet<Point>? reachable = null)
    {
        if (reachable != null && !reachable.Contains(cand))
            return;
        if (GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, cand.X, cand.Y))
            return;
        if (GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, cand.X, cand.Y))
            return;
        if (!GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand))
            return;
        float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), cand.ToVector2());
        if (dSq < bestDistSq)
        {
            bestDistSq = dSq;
            bestStand = cand;
            found = true;
        }
    }

    private ActiveDirectorOrder? TryPickNextForestryOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (!TryFindForestryCandidateTile(
            loc, profile, npc.TilePoint, gameTick, requireAdjacentStand: true,
            out Vector2 bestTile, out Point bestStand))
        {
            return null;
        }

        return new ActiveDirectorOrder
        {
            Kind = DirectorOrderKind.ForestryResource,
            LocationName = loc.NameOrUniqueName ?? "Farm",
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    /// <summary>
    /// Shared scanner used by both the physical Work Director (requiring adjacent walkable stand tile)
    /// and the 60 FPS Offscreen Simulator (selecting a valid natural resource tile inside territory).
    /// </summary>
    public static bool TryFindForestryCandidateTile(
        GameLocation loc,
        GrownChildProfile profile,
        Point referenceTile,
        ulong gameTick,
        bool requireAdjacentStand,
        out Vector2 candidateTile,
        out Point standTile)
    {
        candidateTile = Vector2.Zero;
        standTile = Point.Zero;

        if (loc == null || profile == null)
            return false;

        Rectangle scanRect = ResolveForestryScanRect(loc, profile, referenceTile);
        if (scanRect == Rectangle.Empty)
            return false;

        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
        if (reachable.Count == 0)
            return false;

        bool restrictToColoredZones = GrownChildTerritoryHelper.HasColoredZones(profile);
        string locName = loc.NameOrUniqueName ?? "Farm";
        float bestDistSq = float.MaxValue;
        bool found = false;

        // 1. Check natural debris objects (twigs, stones, weeds) strictly validated by IsClearableNaturalFarmDebris
        if (loc.objects != null)
        {
            foreach (var kv in loc.objects.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (!scanRect.Contains(pt))
                    continue;
                if (restrictToColoredZones
                    ? !GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, null, pt.X, pt.Y)
                    : !GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                    continue;
                if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
                    continue;
                if (gameTick > 0UL && Instance.IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;

                if (!GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, kv.Key, kv.Value, out _, out _))
                    continue;
                if (!GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, pt))
                    continue;

                Point stand = pt;
                if (requireAdjacentStand && !TryFindAdjacentStandTile(loc, pt, referenceTile, out stand, reachable))
                    continue;

                float dSq = Vector2.DistanceSquared(referenceTile.ToVector2(), kv.Key);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    candidateTile = kv.Key;
                    standTile = stand;
                    found = true;
                }
            }
        }

        // 2. Check choppable wild trees (never FruitTrees, tapped trees, or fertilized/special trees)
        if (loc.terrainFeatures != null)
        {
            foreach (var kv in loc.terrainFeatures.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (!scanRect.Contains(pt))
                    continue;
                if (restrictToColoredZones
                    ? !GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, null, pt.X, pt.Y)
                    : !GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                    continue;
                if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
                    continue;
                if (gameTick > 0UL && Instance.IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;

                if (!GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, kv.Key, out _))
                    continue;
                if (!GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, pt))
                    continue;

                Point stand = pt;
                if (requireAdjacentStand && !TryFindAdjacentStandTile(loc, pt, referenceTile, out stand, reachable))
                    continue;

                float dSq = Vector2.DistanceSquared(referenceTile.ToVector2(), kv.Key);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    candidateTile = kv.Key;
                    standTile = stand;
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Harvests a ready child-owned BigCraftable machine, credits exact vanilla <c>sellToStorePrice()</c>,
    /// and logs a <c>"sale_artisan"</c> ledger transaction.
    /// Shared by physical Work Director and 60 FPS Offscreen Simulator.
    /// </summary>
    public static bool TryHarvestArtisanMachine(
        GameLocation loc,
        Vector2 tile,
        StardewValley.Object machine,
        GrownChildProfile profile,
        NPC? npc,
        Farmer? owner,
        ulong gameTick,
        bool playVisualAndAudio,
        out int goldEarned)
    {
        goldEarned = 0;
        if (!Context.IsMainPlayer || loc == null || machine == null || profile == null)
            return false;

        if (!GrownChildTerritoryHelper.IsChildOwnedMachine(machine, profile.ChildNpcId))
            return false;

        var held = machine.heldObject.Value;
        if (!machine.readyForHarvest.Value || held == null)
            return false;

        int stack = Math.Max(1, held.Stack);
        // v9.3.11 (D1) neutral price: base x quality x difficulty, no player profession
        int unitPrice = GrownChildHarvestMath.GetNeutralSellPrice(held);

        goldEarned = Math.Max(0, unitPrice * stack);
        // v9.3.11 (D4): with the economy disabled (or an unpriceable output) the machine is never emptied:
        // the real product stays in the machine for the player to collect.
        if (goldEarned <= 0 || !GrownChildEconomyService.IsEconomyEnabled())
        {
            goldEarned = 0;
            return false;
        }
        string itemName = !string.IsNullOrWhiteSpace(held.DisplayName)
            ? held.DisplayName
            : I18n.Get("grown_child.ledger.kind.sale_artisan");
        // v13.1.0 the shop of the child goes first: only the rest is sold now
        stack -= ShopStore.Put(profile, held);
        goldEarned = unitPrice * stack;
        ShopStore.Say(profile, npc, loc, gameTick);
        string detailText = LedgerWords.Thing(held.QualifiedItemId, stack);

        // Clear machine state cleanly so it can be reused
        machine.heldObject.Value = null;
        machine.readyForHarvest.Value = false;
        machine.MinutesUntilReady = 0;

        // v9.3.6 (P1-B10-06) Re-arm SDV 1.6 automatic producers with MachineOutputTrigger.OutputCollected
        // (such as Worm Bin (BC)154, Deluxe Worm Bin, Mushroom Log, etc.) so harvesting them never leaves them dead!
        try
        {
            var machineData = machine.GetMachineData();
            if (machineData?.OutputRules != null
                && (machineData.AdditionalConsumedItems == null || machineData.AdditionalConsumedItems.Count == 0))
            {
                var ruleFarmer = owner ?? Game1.MasterPlayer ?? Game1.player;
                if (ruleFarmer != null
                    && MachineDataUtility.TryGetMachineOutputRule(
                        machine, machineData, MachineOutputTrigger.OutputCollected,
                        inputItem: null, who: ruleFarmer, location: loc,
                        out MachineOutputRule? outRule, out _, out _, out _)
                    && outRule != null)
                {
                    machine.OutputMachine(machineData, outRule, inputItem: null, who: ruleFarmer, location: loc, probe: false);
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] OutputCollected re-arm skipped for '{machine.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
        }

        if (goldEarned > 0 && GrownChildEconomyService.IsEconomyEnabled())
        {
            profile.SavingsGold += goldEarned;
            profile.TotalGoldEarned += goldEarned;
            GrownChildEconomyService.Instance.EvaluateGrowthStageProgression(profile, announce: true);
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, goldEarned, "sale_artisan", detailText, notifyParentIfSale: true);
        }

        if (playVisualAndAudio)
        {
            PlayZoneCue(loc, "dwop", tile);
            if (goldEarned > 0)
                PlayZoneCue(loc, "coin", tile);
            npc?.doEmote(20);

            if (npc != null
                && goldEarned > 0
                && !Instance._didArtisanBubbleToday.Contains(profile.ChildNpcId)
                && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            {
                Instance._didArtisanBubbleToday.Add(profile.ChildNpcId);
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                int variant = Game1.random.Next(1, 5);
                string line = I18n.Get($"grown_child.estate.artisan_bubble.v{variant}", new
                {
                    item = itemName,
                    gold = goldEarned.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000, isPrioritySpeech: false);
            }
        }

        return true;
    }

    /// <summary>
    /// Removes a strictly validated natural debris object or wild tree from <paramref name="loc"/>
    /// and credits persistent <c>WoodCount</c>, <c>StoneCount</c>, or <c>FiberCount</c> to <paramref name="profile"/>.
    /// Shared by physical Work Director and 60 FPS Offscreen Simulator.
    /// </summary>
    public static bool TryGatherNaturalResourceTile(
        GameLocation loc,
        Vector2 tile,
        GrownChildProfile profile,
        NPC? npc,
        Farmer? owner,
        ulong gameTick,
        bool playVisualAndAudio,
        out int woodAdded,
        out int stoneAdded,
        out int fiberAdded)
    {
        woodAdded = 0;
        stoneAdded = 0;
        fiberAdded = 0;

        if (!Context.IsMainPlayer || loc == null || profile == null)
            return false;

        profile.Territory ??= new ChildTerritoryData();

        // 1. Natural farm debris (twig / stone / weed)
        if (loc.objects.TryGetValue(tile, out var debrisObj)
            && debrisObj != null
            && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, tile, debrisObj, out bool isTwig, out bool isStone))
        {
            int wood = 0, stone = 0, fiber = 0;
            if (isTwig)
            {
                wood = 1;
                if (playVisualAndAudio)
                {
                    PlayZoneToolSwing(loc, npc, tile.ToPoint(), isPickaxe: false);
                    PlayZoneCue(loc, "woodWhack", tile);
                }
            }
            else if (isStone)
            {
                // v9.3.11 (D2/N1): exact vanilla stone yield + vanilla Coal roll
                stone = GrownChildHarvestMath.ResolveVanillaStoneYield(debrisObj.ItemId, (int)tile.X, (int)tile.Y, out int forestryCoal);
                if (forestryCoal > 0)
                    profile.AddMaterialToBackpack(GrownChildHarvestMath.CoalQid, forestryCoal);
                if (playVisualAndAudio)
                {
                    PlayZoneToolSwing(loc, npc, tile.ToPoint(), isPickaxe: true);
                    PlayZoneCue(loc, "stoneCrack", tile);
                }
            }
            else
            {
                // v9.3.7 Use unified 3x3 scythe sweep for Forestry weeds too (instead of 1x1 removal)
                int swept = ExecuteUnifiedScytheSweep3x3(loc, tile, profile, npc, playVisualAndAudio, out fiber, respectZoneBounds: false);
                if (swept == 0)
                {
                    fiber = 1;
                    loc.objects.Remove(tile);
                    NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
                }
                if (fiber > 0) fiberAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiber);
                profile.Territory.NormalizeAndSanitize();
                goto PostGatherBubble;
            }

            loc.objects.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
            // v8.4.0: clamped Backpack accounting (max stack 9999) instead of unbounded "+="
            if (wood > 0) woodAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood);
            if (stone > 0) stoneAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone);
            if (fiber > 0) fiberAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiber);
        }
        // 2. Wild choppable tree (mature -> +12 Wood, sapling/stump -> +2 Wood)
        else if (GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, tile, out Tree? tree) && tree != null)
        {
            bool isMature = !tree.stump.Value && tree.growthStage.Value >= Tree.treeStage;

            if (playVisualAndAudio)
            {
                PlayZoneToolSwing(loc, npc, tile.ToPoint(), isPickaxe: false);
                PlayZoneCue(loc, "woodWhack", tile);
                if (isMature)
                {
                    PlayZoneCue(loc, "treecrack", tile);
                    PlayZoneCue(loc, "treethud", tile);
                }
            }

            loc.terrainFeatures.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
            int vanillaWood = GrownChildHarvestMath.ResolveVanillaTreeWood(tree, includeStumpOfMature: true);
            if (vanillaWood > 0)
                woodAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, vanillaWood);
        }
        else
        {
            return false;
        }

        profile.Territory.NormalizeAndSanitize();

    PostGatherBubble:

        if (playVisualAndAudio
            && loc.IsOutdoors
            && npc != null
            && !Instance._didForestryBubbleToday.Contains(profile.ChildNpcId)
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
        {
            Instance._didForestryBubbleToday.Add(profile.ChildNpcId);
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            int variant = Game1.random.Next(1, 5);
            string line = I18n.Get($"grown_child.estate.forestry_bubble.v{variant}", new
            {
                parentTitle,
                childName = profile.DisplayName
            });
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600, isPrioritySpeech: false);
        }

        return true;
    }

    private static bool IsOrderStillValid(GameLocation loc, GrownChildProfile profile, ActiveDirectorOrder order)
    {
        if (order.Kind == DirectorOrderKind.ArtisanHarvest)
        {
            return loc.objects.TryGetValue(order.TargetTile, out var machine)
                && GrownChildTerritoryHelper.IsChildOwnedMachine(machine, profile.ChildNpcId)
                && machine.readyForHarvest.Value
                && machine.heldObject.Value != null;
        }

        if (order.Kind == DirectorOrderKind.ArtisanReload)
        {
            return loc.objects.TryGetValue(order.TargetTile, out var machine)
                && GrownChildEstateBuilderService.CanReloadOwnedArtisanMachine(loc, machine, profile);
        }

        if (order.Kind == DirectorOrderKind.FishPondHarvest)
        {
            return order.TargetPond != null
                && GrownChildEstateBuilderService.IsOwnedEstateBuilding(order.TargetPond, profile.ChildNpcId)
                && order.TargetPond.output.Value != null;
        }

        if (order.Kind == DirectorOrderKind.ZoneClearing)
            return ClassifyZoneObstacle(loc, order.TargetTile, profile, out _) != ZoneObstacleKind.None;

        if (order.Kind == DirectorOrderKind.ForestryResource)
        {
            if (loc.objects.TryGetValue(order.TargetTile, out var debrisObj)
                && debrisObj != null
                && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, order.TargetTile, debrisObj, out _, out _))
            {
                return true;
            }
            return GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, order.TargetTile, out _);
        }

        return false;
    }

    private static Rectangle ResolveForestryScanRect(GameLocation loc, GrownChildProfile profile, Point fallbackAnchor)
    {
        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 80;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 65;

        if (profile.Territory != null && profile.Territory.HasBounds)
        {
            Rectangle tb = profile.Territory.GetBoundsRect();
            int x1 = Math.Clamp(tb.Left, 2, Math.Max(2, mapW - 3));
            int y1 = Math.Clamp(tb.Top, 3, Math.Max(3, mapH - 3));
            int x2 = Math.Clamp(tb.Right, x1 + 1, mapW - 2);
            int y2 = Math.Clamp(tb.Bottom, y1 + 1, mapH - 2);
            return new Rectangle(x1, y1, x2 - x1, y2 - y1);
        }

        Point anchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        if (anchor == Point.Zero)
            anchor = fallbackAnchor != Point.Zero ? fallbackAnchor : new Point(mapW / 2, mapH / 2);

        int left = Math.Clamp(anchor.X - DefaultNoBoundsScanRadius, 2, Math.Max(2, mapW - 3));
        int top = Math.Clamp(anchor.Y - DefaultNoBoundsScanRadius, 3, Math.Max(3, mapH - 3));
        int right = Math.Clamp(anchor.X + DefaultNoBoundsScanRadius + 1, left + 1, mapW - 2);
        int bottom = Math.Clamp(anchor.Y + DefaultNoBoundsScanRadius + 1, top + 1, mapH - 2);
        return new Rectangle(left, top, right - left, bottom - top);
    }

    private static bool IsTileInsideSiblingTerritory(string locationName, Point tile, string selfChildNpcId)
    {
        return GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
            locationName,
            new Rectangle(tile.X, tile.Y, 1, 1),
            selfChildNpcId,
            out _);
    }

    private static bool IsOwnedEstateBuildingLocation(GrownChildProfile profile, GameLocation loc)
    {
        var list = profile.Territory?.OwnedEstateBuildingIds;
        if (list == null || list.Count == 0)
            return false;

        string name = loc.NameOrUniqueName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(name, list[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static readonly Point[] CardinalOffsets =
    {
        new(0, 1), new(1, 0), new(-1, 0), new(0, -1)
    };

    private static bool TryFindAdjacentStandTile(GameLocation loc, Point targetTile, Point fromTile, out Point bestStand, HashSet<Point>? reachable = null)
    {
        bestStand = Point.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;

        for (int i = 0; i < CardinalOffsets.Length; i++)
        {
            Point cand = new(targetTile.X + CardinalOffsets[i].X, targetTile.Y + CardinalOffsets[i].Y);
            if (reachable != null && !reachable.Contains(cand))
                continue;
            if (GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, cand.X, cand.Y))
                continue;
            if (GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, cand.X, cand.Y))
                continue;
            if (!GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand))
                continue;

            float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), cand.ToVector2());
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestStand = cand;
                found = true;
            }
        }

        return found;
    }

    private static void AssignAStarPathController(GameLocation loc, NPC npc, Point destTile, List<Point> path)
    {
        // v9.3.12 Keeps the start tile when the child is misaligned (a mid-step arrival Halt) so moveRight never latches
        var st = GrownChildHouseholdRoutineService.BuildAlignedPathStack(loc, npc, path);

        npc.speed = 2;
        npc.addedSpeed = 0;
        npc.Halt();
        npc.controller = new PathFindController(st, loc, npc, destTile)
        {
            nonDestructivePathing = true
        };
    }

    /// <summary>
    /// v9.3.12 Drift guard, run on the director's 10-tick cadence for a worker with an active walking order (public API
    /// only, no A*, no warps). A latched moveRight is released with Halt() so vanilla resumes the same path; an off-path
    /// child drops the controller (the caller's existing re-path then runs once) and, when the last valid walk tile is
    /// close, is placed back on it so a cliff crossed during the drift is never kept. Returns the updated last valid tile.
    /// </summary>
    private static Point? ApplyPathDriftGuard(GameLocation loc, NPC npc, Point? lastOnPathTile)
    {
        var verdict = GrownChildHouseholdRoutineService.CheckPathControllerDrift(npc);
        if (verdict == GrownChildHouseholdRoutineService.PathControllerDriftVerdict.DirectionLatch)
        {
            npc.Halt();
            ModEntry.ModMonitor?.Log($"[GrownChildren][PathGuard] '{npc.Name}' moveRight latch at ({npc.TilePoint.X},{npc.TilePoint.Y}) in {loc.NameOrUniqueName}: Halt, vanilla resumes the walk.", LogLevel.Trace);
            return lastOnPathTile;
        }

        Point cur = npc.TilePoint;
        if (verdict == GrownChildHouseholdRoutineService.PathControllerDriftVerdict.OffPath)
        {
            Point next = npc.controller!.pathToEndPoint.Peek();
            npc.controller = null;
            npc.Halt();
            ModEntry.ModMonitor?.Log($"[GrownChildren][PathGuard] '{npc.Name}' off path at ({cur.X},{cur.Y}), next node ({next.X},{next.Y}) in {loc.NameOrUniqueName}: controller dropped (re-routing naturally from current tile).", LogLevel.Debug);
            return lastOnPathTile;
        }

        if (npc.controller != null && GrownChildHouseholdRoutineService.IsStaticPassable(loc, cur, npc))
            return cur;
        return lastOnPathTile;
    }

    private static bool TryStartAStarWalk(GameLocation loc, NPC npc, Point destTile, int maxExpansions, bool avoidWarpTiles = false, bool requireExactGoal = false)
    {
        var path = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(
            loc, npc.TilePoint, destTile, npc, maxExpansions: maxExpansions, avoidWarpTiles: avoidWarpTiles, requireExactGoal: requireExactGoal);
        if (path == null || path.Count <= 1)
            return false;

        AssignAStarPathController(loc, npc, destTile, path);
        return npc.controller != null;
    }

    private bool IsTileUnreachableClearToday(string? locName, int x, int y)
    {
        if (string.IsNullOrWhiteSpace(locName) || _unreachableClearTilesToday.Count == 0)
            return false;
        return _unreachableClearTilesToday.Contains((locName.Trim().ToLowerInvariant(), x, y));
    }

    private void MarkTileUnreachableClearToday(string? locName, int x, int y)
    {
        if (string.IsNullOrWhiteSpace(locName))
            return;
        if (_unreachableClearTilesToday.Add((locName.Trim().ToLowerInvariant(), x, y)))
            _pendingZoneWorkCache.Clear();
    }

    private bool IsTileTemporarilySkipped(string childNpcId, Point tile, ulong gameTick)
    {
        if (!_skippedTilesByChild.TryGetValue(childNpcId, out var map) || map == null)
            return false;
        return map.TryGetValue(tile, out ulong untilTick) && gameTick < untilTick;
    }

    private void MarkTileTemporarilySkipped(string childNpcId, Point tile, ulong untilTick)
    {
        if (!_skippedTilesByChild.TryGetValue(childNpcId, out var map) || map == null)
        {
            map = new Dictionary<Point, ulong>();
            _skippedTilesByChild[childNpcId] = map;
        }
        map[tile] = untilTick;
    }

    private void ClearSkippedTilesAfterObstacleCleared(string? childNpcId, string? locName, Point clearedTile, bool clearAll)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;

        ClearSkipBucket(childNpcId, clearedTile, clearAll);
        ClearSkipBucket(PartnerSkipKey(childNpcId), clearedTile, clearAll);

        // v9.3.6 Also re-evaluate nearby (or all, on solid obstacle/clump removal) blacklisted clearing tiles
        // because clearing front weeds/trees/stumps opens walkable paths into edges and corners!
        if (!string.IsNullOrWhiteSpace(locName) && _unreachableClearTilesToday.Count > 0)
        {
            string normLoc = locName.Trim().ToLowerInvariant();
            const int unblockRadius = 10;
            List<(string LocName, int X, int Y)>? toUnblock = null;
            foreach (var entry in _unreachableClearTilesToday)
            {
                if (!string.Equals(entry.LocName, normLoc, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (clearAll
                    || (Math.Abs(entry.X - clearedTile.X) <= unblockRadius && Math.Abs(entry.Y - clearedTile.Y) <= unblockRadius))
                {
                    toUnblock ??= new List<(string, int, int)>();
                    toUnblock.Add(entry);
                }
            }
            if (toUnblock != null)
            {
                for (int i = 0; i < toUnblock.Count; i++)
                    _unreachableClearTilesToday.Remove(toUnblock[i]);
                _pendingZoneWorkCache.Remove(childNpcId);
            }
        }
    }

    private void ClearSkipBucket(string key, Point clearedTile, bool clearAll)
    {
        if (!_skippedTilesByChild.TryGetValue(key, out var map) || map == null || map.Count == 0)
            return;

        if (clearAll)
        {
            map.Clear();
            return;
        }

        const int radius = 8;
        List<Point>? toRemove = null;
        foreach (var pt in map.Keys)
        {
            if (Math.Abs(pt.X - clearedTile.X) <= radius && Math.Abs(pt.Y - clearedTile.Y) <= radius)
            {
                toRemove ??= new List<Point>();
                toRemove.Add(pt);
            }
        }
        if (toRemove != null)
        {
            for (int i = 0; i < toRemove.Count; i++)
                map.Remove(toRemove[i]);
        }
    }
}
