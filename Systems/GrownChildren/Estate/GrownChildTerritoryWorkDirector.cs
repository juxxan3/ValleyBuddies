using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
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
        public Point StandTile { get; init; }
        public FishPond? TargetPond { get; init; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong StartedTick { get; init; }
    }

    private readonly Dictionary<string, ActiveDirectorOrder> _activeOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _pauseUntilTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _forestryGathersTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _zoneClearsTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastZoneClearTimeOfDayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _zoneScanCooldownUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<Point, ulong>> _skippedTilesByChild = new(StringComparer.OrdinalIgnoreCase);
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

    private GrownChildTerritoryWorkDirector() { }

    public bool HasActivePhysicalWork(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _activeOrders.ContainsKey(childNpcId);
    }

    public bool HasActivePhysicalOrder(string? childNpcId) => HasActivePhysicalWork(childNpcId);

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
        // New bounds / new map: allow an immediate rescan of the zone (and a fresh pending-work answer for the schedule)
        _zoneScanCooldownUntilTick.Remove(childNpcId);
        _pendingZoneWorkCache.Remove(childNpcId);
        _pastureCache.Remove(childNpcId);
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
        public Point StandTile { get; init; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong LastTickedTick { get; set; }
    }

    private readonly Dictionary<string, PartnerZoneOrder> _partnerZoneOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _partnerZoneClearsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerZonePauseUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerZoneScanCooldownUntilTick = new(StringComparer.OrdinalIgnoreCase);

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
        _skippedTilesByChild.Remove(PartnerSkipKey(childNpcId));
        if (resetDailyCount)
            _partnerZoneClearsToday.Remove(childNpcId);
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

        if (_partnerZoneOrders.TryGetValue(id, out var order))
        {
            order.LastTickedTick = gameTick;
            TickPartnerZoneOrder(terrLoc, partner, profile!, order, gameTick, tickInterval);
            return true;
        }

        if (_partnerZonePauseUntilTick.TryGetValue(id, out ulong pauseUntil) && gameTick < pauseUntil)
            return true;
        if (_partnerZoneScanCooldownUntilTick.TryGetValue(id, out ulong cooldown) && gameTick < cooldown)
            return false;

        Vector2? childTile = GetActiveChildZoneClearTile(id);
        if (!TryFindZoneClearingCandidate(terrLoc, profile!, partner.TilePoint, gameTick, requireAdjacentStand: true,
                out Vector2 tile, out Point stand, excludedTile: childTile, skipKey: PartnerSkipKey(id)))
        {
            _partnerZoneScanCooldownUntilTick[id] = gameTick + 600UL;
            return false;
        }

        order = new PartnerZoneOrder
        {
            TargetTile = tile,
            StandTile = stand,
            LastTile = partner.Tile,
            LastTickedTick = gameTick
        };
        _partnerZoneOrders[id] = order;
        TickPartnerZoneOrder(terrLoc, partner, profile!, order, gameTick, tickInterval);
        return true;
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
            _partnerZonePauseUntilTick[id] = gameTick + (ulong)Game1.random.Next(30, 46);
            return;
        }

        // Anti-stuck watchdog (same 90-tick budget as the child's orders)
        if (Vector2.DistanceSquared(partner.Tile, order.LastTile) < 0.01f)
        {
            order.StuckTicks += Math.Max(1, tickInterval);
            if (order.StuckTicks >= MaxStuckTicks)
            {
                AbandonPartnerZoneOrder(partner, id, order, gameTick);
                return;
            }
        }
        else
        {
            order.LastTile = partner.Tile;
            order.StuckTicks = 0;
        }

        if (partner.controller == null && !TryStartAStarWalk(terrLoc, partner, order.StandTile, maxExpansions: 5500))
            AbandonPartnerZoneOrder(partner, id, order, gameTick);
    }

    private void AbandonPartnerZoneOrder(NPC partner, string childNpcId, PartnerZoneOrder order, ulong gameTick)
    {
        partner.controller = null;
        partner.Halt();
        MarkTileTemporarilySkipped(PartnerSkipKey(childNpcId), order.TargetTile.ToPoint(), gameTick + 1200UL);
        _partnerZoneOrders.Remove(childNpcId);
        _partnerZonePauseUntilTick[childNpcId] = gameTick + 30UL;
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
            && profile.IsExpansionActive
            && profile.Territory != null
            && profile.Territory.HasBounds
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
            || !CanClearMoreZoneObstaclesToday(profile.ChildNpcId))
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
    public static ZoneObstacleKind ClassifyZoneObstacle(GameLocation loc, Vector2 tile, GrownChildProfile profile, out ResourceClump? clump,
        bool? grassPastureProtected = null)
    {
        clump = null;
        if (loc == null || profile?.Territory == null || !profile.Territory.HasBounds)
            return ZoneObstacleKind.None;

        Rectangle bounds = profile.Territory.GetBoundsRect();
        Point pt = tile.ToPoint();
        if (!bounds.Contains(pt))
            return ZoneObstacleKind.None;

        if (loc.objects.TryGetValue(tile, out var obj) && obj != null)
        {
            if (!GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, tile, obj, out bool isTwig, out bool isStone))
                return ZoneObstacleKind.None;
            return isTwig ? ZoneObstacleKind.Twig : (isStone ? ZoneObstacleKind.Stone : ZoneObstacleKind.Weeds);
        }

        if (loc.terrainFeatures.TryGetValue(tile, out var grassTf) && grassTf is Grass)
        {
            bool pastureProtected = grassPastureProtected ?? IsZoneGrassPastureProtected(loc, profile);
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
            if (!bounds.Contains(clumpRect))
                return ZoneObstacleKind.None;
            clump = rc;
            return kind;
        }

        return ZoneObstacleKind.None;
    }

    /// <summary>
    /// v9.0.0 True when tall wild grass at <paramref name="tile"/> inside the child's TerritoryBounds may be cut:
    /// a <see cref="Grass"/> terrain feature that is not player-planted Blue Grass, has no object or building on it,
    /// and is not pasture the child's own (or the protected farm's) animals graze on.
    /// </summary>
    public static bool IsClearableZoneGrass(GameLocation loc, Vector2 tile, GrownChildProfile profile)
    {
        if (loc == null || profile?.Territory == null || !profile.Territory.HasBounds)
            return false;
        if (!profile.Territory.GetBoundsRect().Contains(tile.ToPoint()))
            return false;
        return IsClearableZoneGrassTile(loc, tile) && !IsZoneGrassPastureProtected(loc, profile);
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
    /// Pasture protection for a whole map, resolved once per scan: the child owns a Coop or Barn standing on
    /// <paramref name="loc"/> (built or under construction, so the grass waits for their animals), or farm protection
    /// is active there and animals already live on it (the player's own pasture; hay / silos are never touched).
    /// </summary>
    public static bool IsZoneGrassPastureProtected(GameLocation? loc, GrownChildProfile? profile)
    {
        if (loc == null || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return true;

        // Cached per child + map per 10-minute block (Coop/Barn lookup can fall back to a multi-map scan)
        string locName = loc.NameOrUniqueName ?? string.Empty;
        int day = Game1.Date.TotalDays;
        int block = Game1.timeOfDay / 10;
        if (_pastureCache.TryGetValue(profile.ChildNpcId, out var cached)
            && cached.Day == day && cached.Block == block
            && string.Equals(cached.Loc, locName, StringComparison.OrdinalIgnoreCase))
            return cached.Protected;

        bool result = ComputeZoneGrassPastureProtected(loc, profile);
        _pastureCache[profile.ChildNpcId] = (day, block, locName, result);
        return result;
    }

    private static readonly Dictionary<string, (int Day, int Block, string Loc, bool Protected)> _pastureCache = new(StringComparer.OrdinalIgnoreCase);

    private static bool ComputeZoneGrassPastureProtected(GameLocation loc, GrownChildProfile profile)
    {
        var coop = GrownChildRanchService.FindOwnedCoop(profile);
        if (coop != null && loc.buildings.Contains(coop))
            return true;
        var barn = GrownChildRanchService.FindOwnedBarn(profile);
        if (barn != null && loc.buildings.Contains(barn))
            return true;
        return ValleyBuddies.AgencyCore.FarmTaskHelper.IsFarmProtectionActive(loc) && loc.animals.Length > 0;
    }

    /// <summary>
    /// Counts remaining natural obstacles inside the child's TerritoryBounds (stops early at <paramref name="stopAt"/>).
    /// Includes cuttable tall grass (v9.0.0). Called only on snapshot refresh / daily build evaluation, never per frame.
    /// </summary>
    public static int CountRemainingZoneObstacles(GameLocation? loc, GrownChildProfile? profile, int stopAt = int.MaxValue)
    {
        if (loc == null || profile?.Territory == null || !profile.Territory.HasBounds)
            return 0;

        Rectangle bounds = profile.Territory.GetBoundsRect();
        bool pastureProtected = IsZoneGrassPastureProtected(loc, profile);
        int count = 0;

        foreach (var kv in loc.objects.Pairs)
        {
            if (!bounds.Contains(kv.Key.ToPoint()))
                continue;
            if (ClassifyZoneObstacle(loc, kv.Key, profile, out _, pastureProtected) != ZoneObstacleKind.None && ++count >= stopAt)
                return count;
        }
        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            bool isGrass = kv.Value is Grass;
            if ((!isGrass && kv.Value is not Tree) || (isGrass && pastureProtected) || !bounds.Contains(kv.Key.ToPoint()))
                continue;
            if (ClassifyZoneObstacle(loc, kv.Key, profile, out _, pastureProtected) != ZoneObstacleKind.None && ++count >= stopAt)
                return count;
        }
        for (int i = 0; i < loc.resourceClumps.Count; i++)
        {
            var rc = loc.resourceClumps[i];
            if (rc == null || !bounds.Contains(rc.Tile.ToPoint()))
                continue;
            if (ClassifyZoneObstacle(loc, rc.Tile, profile, out _, pastureProtected) != ZoneObstacleKind.None && ++count >= stopAt)
                return count;
        }
        return count;
    }

    /// <summary>
    /// Shared scanner (physical Work Director with a stand tile, or offscreen batch without it) returning the natural
    /// obstacle inside TerritoryBounds that is strictly nearest to <paramref name="referenceTile"/> (the child's live tile
    /// for physical work). Every kind (weeds, tall grass, twigs, stones, wild trees, 2x2 stumps/logs/boulders) competes on
    /// the same squared distance (2x2 clumps measured to their nearest footprint tile); exact ties go to the lower row,
    /// then the lower column, so the choice is stable. Distance is checked before classification, so far tiles cost one
    /// subtraction; 0 LINQ, 0 heap allocations in the loops.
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
        if (loc == null || profile?.Territory == null || !profile.Territory.HasBounds)
            return false;

        Rectangle bounds = profile.Territory.GetBoundsRect();
        string locName = loc.NameOrUniqueName ?? "Farm";
        string skipOwner = skipKey ?? profile.ChildNpcId;
        bool pastureProtected = IsZoneGrassPastureProtected(loc, profile);
        bool hasExcluded = excludedTile.HasValue;
        int exX = hasExcluded ? (int)excludedTile!.Value.X : 0;
        int exY = hasExcluded ? (int)excludedTile!.Value.Y : 0;
        int bestDistSq = int.MaxValue;
        bool found = false;
        Point bestPt = Point.Zero;
        Point bestStand = Point.Zero;

        void Consider(Vector2 tile, ResourceClump? rcHint)
        {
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
            int dSq = dx * dx + dy * dy;
            if (hasExcluded)
            {
                // Co-worker reservation: never the tile the other worker is on; tiles within 1 of it (its 3x3 sweep)
                // only when nothing farther is left, so child and partner spread over the zone naturally.
                int ex = Math.Abs(pt.X - exX), ey = Math.Abs(pt.Y - exY);
                if (ex == 0 && ey == 0)
                    return;
                if (ex < 2 && ey < 2)
                    dSq += CoWorkerNearReservationPenalty;
            }
            if (dSq > bestDistSq)
                return;
            if (dSq == bestDistSq && (pt.Y > bestPt.Y || (pt.Y == bestPt.Y && pt.X >= bestPt.X)))
                return;

            if (gameTick > 0UL && Instance.IsTileTemporarilySkipped(skipOwner, pt, gameTick))
                return;

            var kind = ClassifyZoneObstacle(loc, tile, profile, out ResourceClump? classified, pastureProtected);
            if (kind == ZoneObstacleKind.None)
                return;
            if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
                return;

            Point stand = pt;
            if (requireAdjacentStand)
            {
                bool hasStand = classified != null
                    ? TryFindClumpStandTile(loc, classified, referenceTile, out stand)
                    : TryFindAdjacentStandTile(loc, pt, referenceTile, out stand);

                // Tall grass is walkable: the child may also stand right on it (whichever is closer), so meadows are
                // cleared continuously around the child instead of failing for lack of a free neighbor.
                if (kind == ZoneObstacleKind.Grass && GrownChildHouseholdRoutineService.IsStaticPassable(loc, pt))
                {
                    int sx = stand.X - referenceTile.X, sy = stand.Y - referenceTile.Y;
                    if (!hasStand || dSq <= sx * sx + sy * sy)
                    {
                        stand = pt;
                        hasStand = true;
                    }
                }
                if (!hasStand)
                    return;
            }

            bestDistSq = dSq;
            bestPt = pt;
            bestStand = stand;
            found = true;
        }

        foreach (var kv in loc.objects.Pairs)
        {
            if (bounds.Contains(kv.Key.ToPoint()))
                Consider(kv.Key, null);
        }
        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            bool isGrass = kv.Value is Grass;
            if ((!isGrass && kv.Value is not Tree) || (isGrass && pastureProtected) || !bounds.Contains(kv.Key.ToPoint()))
                continue;
            Consider(kv.Key, null);
        }
        for (int i = 0; i < loc.resourceClumps.Count; i++)
        {
            var rc = loc.resourceClumps[i];
            if (rc != null && bounds.Contains(rc.Tile.ToPoint()))
                Consider(rc.Tile, rc);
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
                // v9.0.0 One scythe stroke sweeps up to 3x3 weeds / tall grass around the target (1 daily action)
                if (watched)
                {
                    PlayZoneScytheSwing(loc, npc, tile);
                    PlayZoneCue(loc, "cut", tile);
                }
                if (SweepZoneGrassAndWeeds(loc, tile, profile, watched, out fiber) == 0)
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
                stone = 2;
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
                wood = isMature ? 12 : 2;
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

        if (wood > 0) woodAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood);
        if (stone > 0) stoneAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone);
        if (fiber > 0) fiberAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiber);
        profile.Territory?.NormalizeAndSanitize();
        _ = gameTick;
        return true;
    }

    /// <summary>
    /// Clears the 3x3 area centered on <paramref name="center"/>: only tiles strictly inside TerritoryBounds that
    /// classify as Weeds (natural, unprotected object; +1 Fiber each) or cuttable tall Grass (removed cleanly, no hay,
    /// no gold, silos untouched). Pasture protection is resolved once for the whole sweep. Returns the tiles cleared.
    /// </summary>
    private static int SweepZoneGrassAndWeeds(GameLocation loc, Vector2 center, GrownChildProfile profile, bool watched, out int fiber)
    {
        fiber = 0;
        bool pastureProtected = IsZoneGrassPastureProtected(loc, profile);
        int cleared = 0;
        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                Vector2 t = new(center.X + ox, center.Y + oy);
                var kind = ClassifyZoneObstacle(loc, t, profile, out _, pastureProtected);
                if (kind == ZoneObstacleKind.Weeds)
                {
                    loc.objects.Remove(t);
                    fiber++;
                }
                else if (kind == ZoneObstacleKind.Grass)
                {
                    loc.terrainFeatures.Remove(t);
                }
                else
                {
                    continue;
                }

                cleared++;
                NpcActionExecutor.InvalidateWalkabilityTile(loc, t.ToPoint());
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
        return cleared;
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

    private static bool TryFindClumpStandTile(GameLocation loc, ResourceClump rc, Point fromTile, out Point bestStand)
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
            CheckPerimeterCandidate(loc, new Point(x0 + dx, y0 + h), fromTile, ref bestDistSq, ref bestStand, ref found);
            CheckPerimeterCandidate(loc, new Point(x0 + dx, y0 - 1), fromTile, ref bestDistSq, ref bestStand, ref found);
        }
        for (int dy = 0; dy < h; dy++)
        {
            CheckPerimeterCandidate(loc, new Point(x0 - 1, y0 + dy), fromTile, ref bestDistSq, ref bestStand, ref found);
            CheckPerimeterCandidate(loc, new Point(x0 + w, y0 + dy), fromTile, ref bestDistSq, ref bestStand, ref found);
        }
        return found;
    }

    private ActiveDirectorOrder? TryPickNextZoneClearingOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        // Full-map scans are throttled: after an empty scan wait ~10 s before scanning this child's zone again
        if (_zoneScanCooldownUntilTick.TryGetValue(profile.ChildNpcId, out ulong until) && gameTick < until)
            return null;

        // v9.0.0 Leave the married partner's reserved tile alone (and prefer spots >= 2 tiles away from it)
        Vector2? partnerTile = GetActivePartnerZoneClearTile(profile.ChildNpcId);
        if (!TryFindZoneClearingCandidate(loc, profile, npc.TilePoint, gameTick, requireAdjacentStand: true, out Vector2 tile, out Point stand,
                excludedTile: partnerTile))
        {
            _zoneScanCooldownUntilTick[profile.ChildNpcId] = gameTick + 600UL;
            // v9.0 The last obstacle may have been cleared by the offscreen batch: celebrate once the zone is really clear
            TryCelebrateZoneCleared(loc, npc, profile, gameTick);
            return null;
        }

        return new ActiveDirectorOrder
        {
            Kind = DirectorOrderKind.ZoneClearing,
            LocationName = loc.NameOrUniqueName ?? "Farm",
            TargetTile = tile,
            StandTile = stand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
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
    }

    public void OnDayEnding()
    {
        _activeOrders.Clear();
        _lastZoneClearTimeOfDayByChild.Clear();
        _partnerZoneOrders.Clear();
        _partnerZonePauseUntilTick.Clear();
        _partnerZoneScanCooldownUntilTick.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
            ClearRuntimeState();
    }

    private void ClearRuntimeState()
    {
        _activeOrders.Clear();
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

        return $"ZoneClear: eligible={eligibleStr} | pending={pending} | clearsToday={clears}/{MaxDailyZoneClearingActions} | activeOrder={active} | arbiter={arbiter}(canWork={canWork}) | morningYield={morningYield} | window={inWindow}"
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
            if (!profile.IsExpansionActive && !GrownChildTerritoryHelper.CanPerformArtisan(profile))
                continue;

            // Yield to any higher-priority system OR any other active level-40 physical work engine (MiniFarm / Ranch / Fisher)
            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.TerritoryWork))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            var loc = npc.currentLocation;
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            bool inTerrLoc = terrLoc != null && ReferenceEquals(loc, terrLoc);
            bool inOwnedBuilding = !inTerrLoc && IsOwnedEstateBuildingLocation(profile, loc);

            if (!inTerrLoc && !inOwnedBuilding)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            // 60 FPS Dual-Engine Guard: run physical A* ONLY when at least one online player is in this location.
            if (!GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc))
            {
                _activeOrders.Remove(profile.ChildNpcId);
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

            // Priority 1C (v8.4.0, v9.0.0 window 06:30-16:30): Prepare the expansion zone BEFORE building: clear natural
            // weeds / twigs / stones / wild trees / stumps / logs / boulders inside TerritoryBounds into the Backpack
            if (nextOrder == null
                && inTerrLoc
                && IsZonePreparationEligible(profile)
                && Game1.timeOfDay >= ZoneClearingStartTime && Game1.timeOfDay <= ZoneClearingEndTime
                && CanClearMoreZoneObstaclesToday(profile.ChildNpcId))
            {
                nextOrder = TryPickNextZoneClearingOrder(loc, npc, profile, gameTick);
            }

            // Priority 1D: Reload idle child-owned artisan machines (08:00-17:00, max 1/machine/day)
            if (nextOrder == null
                && GrownChildTerritoryHelper.CanPerformArtisan(profile)
                && Game1.timeOfDay >= 800 && Game1.timeOfDay <= 1700)
            {
                nextOrder = TryPickNextArtisanReloadOrder(loc, npc, profile, gameTick);
            }

            // Priority 2: Controlled Forestry gathering (09:00-16:00) outdoors in territory
            if (nextOrder == null
                && inTerrLoc
                && GrownChildTerritoryHelper.CanPerformForestry(profile)
                && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false
                && Game1.timeOfDay >= 900 && Game1.timeOfDay <= 1600
                && CanGatherMoreForestryToday(profile.ChildNpcId))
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
                        GrownChildEstateBuilderService.TryReloadIdleOwnedArtisanMachine(loc, machine, profile);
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
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 45UL;
            return;
        }

        // Anti-stuck watchdog (90 ticks)
        if (Vector2.DistanceSquared(npc.Tile, order.LastTile) < 0.01f)
        {
            order.StuckTicks += (int)TickInterval;
            if (order.StuckTicks >= MaxStuckTicks)
            {
                npc.controller = null;
                npc.Halt();
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 1200UL);
                _activeOrders.Remove(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
                return;
            }
        }
        else
        {
            order.LastTile = npc.Tile;
            order.StuckTicks = 0;
        }

        if (npc.controller == null)
        {
            if (!TryStartAStarWalk(loc, npc, order.StandTile, maxExpansions: 5500))
            {
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 1200UL);
                _activeOrders.Remove(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
            }
        }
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

    private static void CheckPerimeterCandidate(GameLocation loc, Point cand, Point fromTile, ref float bestDistSq, ref Point bestStand, ref bool found)
    {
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
                if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                    continue;
                if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
                    continue;
                if (gameTick > 0UL && Instance.IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;

                if (!GrownChildMiniFarmService.IsClearableNaturalFarmDebris(loc, kv.Key, kv.Value, out _, out _))
                    continue;

                Point stand = pt;
                if (requireAdjacentStand && !TryFindAdjacentStandTile(loc, pt, referenceTile, out stand))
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
                if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                    continue;
                if (IsTileInsideSiblingTerritory(locName, pt, profile.ChildNpcId))
                    continue;
                if (gameTick > 0UL && Instance.IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;

                if (!GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, kv.Key, out _))
                    continue;

                Point stand = pt;
                if (requireAdjacentStand && !TryFindAdjacentStandTile(loc, pt, referenceTile, out stand))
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
        int unitPrice = 0;
        try
        {
            unitPrice = held.sellToStorePrice();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] sellToStorePrice failed for '{held.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
        }
        if (unitPrice <= 0 && !string.IsNullOrWhiteSpace(held.QualifiedItemId))
        {
            unitPrice = GrownChildEconomyService.ResolveExactItemSalePrice(
                held.QualifiedItemId, profile.GrowthStage, out _, out _, explicitQuality: held.Quality);
        }

        goldEarned = Math.Max(0, unitPrice * stack);
        string itemName = !string.IsNullOrWhiteSpace(held.DisplayName)
            ? held.DisplayName
            : I18n.Get("grown_child.ledger.kind.sale_artisan");
        string detailText = stack > 1 ? $"{stack}x {itemName}" : itemName;

        // Clear machine state cleanly so it can be reused
        machine.heldObject.Value = null;
        machine.readyForHarvest.Value = false;
        machine.MinutesUntilReady = 0;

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
                stone = 2;
                if (playVisualAndAudio)
                {
                    PlayZoneToolSwing(loc, npc, tile.ToPoint(), isPickaxe: true);
                    PlayZoneCue(loc, "stoneCrack", tile);
                }
            }
            else
            {
                fiber = 1;
                if (playVisualAndAudio)
                {
                    PlayZoneCue(loc, "cut", tile);
                    Vector2 px = new(tile.X * 64f + 16f, tile.Y * 64f + 16f);
                    loc.temporarySprites.Add(new TemporaryAnimatedSprite(12, px, Color.ForestGreen, 6, false, 65f)
                    {
                        scale = 0.85f,
                        layerDepth = Math.Clamp((px.Y + 32f) / 10000f, 0.001f, 0.999f)
                    });
                }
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
            woodAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, isMature ? 12 : 2);
        }
        else
        {
            return false;
        }

        profile.Territory.NormalizeAndSanitize();

        if (playVisualAndAudio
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

    private static bool TryFindAdjacentStandTile(GameLocation loc, Point targetTile, Point fromTile, out Point bestStand)
    {
        bestStand = Point.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;

        for (int i = 0; i < CardinalOffsets.Length; i++)
        {
            Point cand = new(targetTile.X + CardinalOffsets[i].X, targetTile.Y + CardinalOffsets[i].Y);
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

    private static bool TryStartAStarWalk(GameLocation loc, NPC npc, Point destTile, int maxExpansions)
    {
        var path = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(loc, npc.TilePoint, destTile, npc, maxExpansions: maxExpansions);
        if (path == null || path.Count <= 1)
            return false;

        var st = new Stack<Point>(path.Count - 1);
        for (int i = path.Count - 1; i >= 1; i--)
            st.Push(path[i]);

        npc.speed = 2;
        npc.addedSpeed = 0;
        npc.Halt();
        npc.controller = new PathFindController(st, loc, npc, destTile)
        {
            nonDestructivePathing = true
        };
        return npc.controller != null;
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
}
