using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Modular, profession-agnostic autonomous resource-gathering service for all grown children
/// (Farmer, Rancher, Fisher, and any future IGrownChildCareerModule):
/// - Detects real Wood/Stone needs for upcoming builds (Rancher Coop/Barn, Act 3 Estate builds).
/// - Sends children map-by-map to Cindersap Forest for Wood (twigs & wild untapped trees, NEVER player Farm/tapped/chests/crops)
///   and to the Mountain Quarry (when bridge unlocked) or safe Mountain/Backwoods loose stones (when locked, NEVER crossing broken bridge).
/// - Protects rare Quarry ores/gems/geodes/mystic nodes for the player (mines ONLY common Stone rocks).
/// - Mirrors exact daily caps and Quarry bridge state in 60 FPS offscreen simulation when no player is watching.
/// 100% Host-authoritative, 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D.
/// </summary>
public sealed class GrownChildResourceGatheringService
{
    public static GrownChildResourceGatheringService Instance { get; } = new();

    public const string ActivityTagForestWood = "gathering_wood_forest";
    public const string ActivityTagQuarryStone = "gathering_stone_quarry";
    public const string ActivityTagMountainStone = "gathering_stone_mountain";

    public const int MaxDailyWoodGathered = 20;         // Balanced 15-25 Wood/day
    public const int MaxDailyQuarryStoneGathered = 16;  // Balanced 10-20 Stone/day (Quarry unlocked)
    public const int MaxDailyLockedStoneGathered = 10;  // Modest 6-12 Stone/day (Quarry locked)

    private const ulong TickInterval = 10UL;
    private const ulong UpdatePhaseOffset = 1UL;
    private const int MaxStuckTicks = 90;
    private const int QuarryMinX = 104;
    private const int QuarryMaxX = 127;
    private const int QuarryMinY = 16;
    private const int QuarryMaxY = 36;
    private const int LockedMountainMaxX = 86; // Strictly west of the broken Quarry bridge!

    private enum GatherOrderKind
    {
        ForestTwig,
        ForestWildTree,
        ForestFallbackChop,
        StoneNode,
        StoneFallbackChip
    }

    private sealed class ActiveGatherOrder
    {
        public GatherOrderKind Kind { get; init; }
        public string LocationName { get; init; } = string.Empty;
        public string ActivityTag { get; init; } = string.Empty;
        public Vector2 TargetTile { get; init; }
        public Point StandTile { get; init; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong StartedTick { get; init; }
    }

    private readonly Dictionary<string, ActiveGatherOrder> _activeOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _pauseUntilTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _woodGatheredTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _stoneGatheredTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<Point, ulong>> _skippedTilesByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didWoodBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didStoneBubbleToday = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Point[] CardinalOffsets =
    {
        new(0, 1), new(1, 0), new(-1, 0), new(0, -1)
    };

    private GrownChildResourceGatheringService() { }

    // ─────────────────────────────────────────────────────────────────────────
    // Lifecycle & Cleanup
    // ─────────────────────────────────────────────────────────────────────────

    public void OnReturnedToTitle() => ClearRuntimeState();
    public void OnSaveLoaded() => ClearRuntimeState();
    public void OnDayStarted() => ClearRuntimeState();

    public void OnDayEnding()
    {
        _activeOrders.Clear();
        _pauseUntilTickByChild.Clear();
        _skippedTilesByChild.Clear();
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
        _woodGatheredTodayByChild.Clear();
        _stoneGatheredTodayByChild.Clear();
        _skippedTilesByChild.Clear();
        _didWoodBubbleToday.Clear();
        _didStoneBubbleToday.Clear();
    }

    public bool HasActivePhysicalOrder(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _activeOrders.ContainsKey(childNpcId);
    }

    public bool TryGetActiveOrderActivityTag(string? childNpcId, out string activityTag)
    {
        activityTag = string.Empty;
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeOrders.TryGetValue(childNpcId, out var order))
            return false;
        activityTag = order.ActivityTag;
        return !string.IsNullOrWhiteSpace(activityTag);
    }

    public void ClearActiveOrderForChild(string? childNpcId)
    {
        if (!string.IsNullOrWhiteSpace(childNpcId))
            _activeOrders.Remove(childNpcId);
    }

    public int GetDailyWoodGathered(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        return _woodGatheredTodayByChild.TryGetValue(childNpcId, out int count) ? count : 0;
    }

    public int GetDailyStoneGathered(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        return _stoneGatheredTodayByChild.TryGetValue(childNpcId, out int count) ? count : 0;
    }

    public static int GetDailyStoneCap()
    {
        return IsQuarryBridgeUnlocked() ? MaxDailyQuarryStoneGathered : MaxDailyLockedStoneGathered;
    }

    public bool HasReachedDailyWoodCap(string? childNpcId) => GetDailyWoodGathered(childNpcId) >= MaxDailyWoodGathered;
    public bool HasReachedDailyStoneCap(string? childNpcId) => GetDailyStoneGathered(childNpcId) >= GetDailyStoneCap();

    public static bool IsGatheringActivityTag(string? tag)
    {
        return string.Equals(tag, ActivityTagForestWood, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, ActivityTagMountainStone, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsQuarryBridgeUnlocked()
    {
        if (!Context.IsWorldReady)
            return false;
        if (Game1.MasterPlayer?.mailReceived?.Contains("ccCraftsRoom") == true
            || Game1.MasterPlayer?.mailReceived?.Contains("jojaCraftsRoom") == true)
        {
            return true;
        }

        // Physical fallback: if a custom mod repaired the Mountain Quarry bridge tile directly without mail
        var mountain = Game1.getLocationFromName("Mountain");
        if (mountain != null && GrownChildHouseholdRoutineService.IsStaticPassable(mountain, new Point(95, 26), null))
            return true;

        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. Modular Material Need Detection (All Professions)
    // ─────────────────────────────────────────────────────────────────────────

    public static bool TryGetMaterialNeedForChild(
        GrownChildProfile? profile,
        out bool needsWood,
        out bool needsStone,
        out int missingWood,
        out int missingStone)
    {
        needsWood = false;
        needsStone = false;
        missingWood = 0;
        missingStone = 0;

        if (profile == null || !profile.IsIndependent)
            return false;

        // Respect explicit parent toggle disabling forestry/material gathering in Act 3
        if (profile.Territory?.IsTaskDisabled("forestry") == true)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
            return false;

        // 1. Rancher Stage 2/3 real Coop / Barn material needs (buildable territories only)
        if (profile.IsRancher && terrLoc.IsBuildableLocation())
        {
            var ownedCoop = GrownChildRanchService.FindOwnedCoop(profile);
            if (ownedCoop == null && !profile.CoopRequested)
            {
                GrownChildRanchService.GetRanchBuildCostsAndShortfall(
                    profile, "Coop",
                    out _, out _, out _,
                    out _, out int missW, out int missS);
                missingWood = Math.Max(missingWood, missW);
                missingStone = Math.Max(missingStone, missS);
            }
            else if (profile.GrowthStage >= 3 && ownedCoop != null
                && GrownChildRanchService.FindOwnedBarn(profile) == null
                && !profile.BarnRequested)
            {
                GrownChildRanchService.GetRanchBuildCostsAndShortfall(
                    profile, "Barn",
                    out _, out _, out _,
                    out _, out int missW, out int missS);
                missingWood = Math.Max(missingWood, missW);
                missingStone = Math.Max(missingStone, missS);
            }
        }

        // 2. Act 3 Expansion material needs for ANY profession (Farmer, Rancher, Fisher, future careers)
        if (profile.IsExpansionActive)
        {
            var forecast = GrownChildEstateBuilderService.EvaluateNextBuildForecast(profile);
            if (forecast != null
                && (string.Equals(forecast.StatusKind, "needs_resources", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(forecast.StatusKind, "cooldown", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(forecast.StatusKind, "ready_next_day", StringComparison.OrdinalIgnoreCase)))
            {
                int estMissW = Math.Max(0, forecast.RequiredWood - forecast.CurrentWood);
                int estMissS = Math.Max(0, forecast.RequiredStone - forecast.CurrentStone);
                missingWood = Math.Max(missingWood, estMissW);
                missingStone = Math.Max(missingStone, estMissS);
            }
        }

        needsWood = missingWood > 0;
        needsStone = missingStone > 0;
        return needsWood || needsStone;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. Schedule Integration Helper (Forest Wood & Quarry/Mountain Stone)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TryResolveExpeditionStop(
        GrownChildProfile profile,
        int timeOfDay,
        int siblingOffsetX,
        bool isEarlyRancherWindow,
        out string mapName,
        out Point standTile,
        out int facing,
        out string activityTag,
        out int blockStartTime)
    {
        mapName = string.Empty;
        standTile = Point.Zero;
        facing = 2;
        activityTag = string.Empty;
        blockStartTime = 1130;

        if (!Context.IsWorldReady || profile == null || !profile.IsIndependent)
            return false;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) || Game1.isLightning)
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return false;

        int minStart = isEarlyRancherWindow ? 900 : 1130;
        if (timeOfDay < minStart || timeOfDay >= 1630)
            return false;

        string terrMap = profile.EffectiveTerritoryLocationName;
        if (!string.Equals(terrMap, "Farm", StringComparison.OrdinalIgnoreCase)
            && !GrownChildHouseholdRoutineService.CanReachValleyFromLocation(terrMap))
        {
            return false;
        }

        if (!TryGetMaterialNeedForChild(profile, out bool needsWood, out bool needsStone, out int missingWood, out int missingStone))
            return false;

        bool canGatherWood = needsWood && !HasReachedDailyWoodCap(profile.ChildNpcId);
        bool canGatherStone = needsStone && !HasReachedDailyStoneCap(profile.ChildNpcId);
        if (!canGatherWood && !canGatherStone)
            return false;

        bool chooseWood;
        if (canGatherWood && !canGatherStone)
        {
            chooseWood = true;
        }
        else if (!canGatherWood && canGatherStone)
        {
            chooseWood = false;
        }
        else
        {
            // Both Wood & Stone needed: alternate cleanly by day/slot (biasing Wood if Stone shortfall is small)
            chooseWood = ((Game1.dayOfMonth + profile.SlotIndex) % 2 == 0) || (missingWood >= missingStone * 3 && Game1.dayOfMonth % 3 != 0);
        }

        blockStartTime = minStart;

        if (chooseWood)
        {
            mapName = "Forest";
            Point rawForest = (profile.SlotIndex % 2 == 0) ? new Point(54, 42) : new Point(70, 48);
            standTile = ResolveValidatedPublicStandTile("Forest", rawForest, siblingOffsetX, quarryOnly: false, lockedMountainOnly: false);
            facing = 2;
            activityTag = ActivityTagForestWood;
            return true;
        }

        if (IsQuarryBridgeUnlocked())
        {
            mapName = "Mountain";
            Point rawQuarry = (profile.SlotIndex % 2 == 0) ? new Point(112, 26) : new Point(118, 28);
            standTile = ResolveValidatedPublicStandTile("Mountain", rawQuarry, siblingOffsetX, quarryOnly: true, lockedMountainOnly: false);
            facing = 2;
            activityTag = ActivityTagQuarryStone;
            return true;
        }

        // Quarry bridge still locked: collect loose common stones strictly west of the broken bridge on Mountain or Backwoods
        bool useBackwoods = (Game1.dayOfMonth + profile.SlotIndex) % 2 == 1;
        if (useBackwoods)
        {
            mapName = "Backwoods";
            standTile = ResolveValidatedPublicStandTile("Backwoods", new Point(26, 16), siblingOffsetX, quarryOnly: false, lockedMountainOnly: false);
        }
        else
        {
            mapName = "Mountain";
            standTile = ResolveValidatedPublicStandTile("Mountain", new Point(52, 24), siblingOffsetX, quarryOnly: false, lockedMountainOnly: true);
        }
        facing = 2;
        activityTag = ActivityTagMountainStone;
        return true;
    }

    private static Point ResolveValidatedPublicStandTile(
        string mapName,
        Point desired,
        int siblingOffsetX,
        bool quarryOnly,
        bool lockedMountainOnly)
    {
        var loc = Game1.getLocationFromName(mapName);
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return desired;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        int minX = quarryOnly ? QuarryMinX : 2;
        int maxX = quarryOnly ? Math.Min(QuarryMaxX, mapW - 2) : (lockedMountainOnly ? Math.Min(LockedMountainMaxX, mapW - 2) : Math.Max(2, mapW - 2));
        int minY = quarryOnly ? QuarryMinY : 2;
        int maxY = quarryOnly ? Math.Min(QuarryMaxY, mapH - 2) : Math.Max(2, mapH - 2);

        Point shifted = new(Math.Clamp(desired.X + siblingOffsetX, minX, maxX), Math.Clamp(desired.Y, minY, maxY));
        if (GrownChildHouseholdRoutineService.IsStaticPassable(loc, shifted, null))
            return shifted;

        for (int r = 1; r <= 8; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    Point cand = new(shifted.X + dx, shifted.Y + dy);
                    if (cand.X < minX || cand.X > maxX || cand.Y < minY || cand.Y > maxY)
                        continue;
                    if (GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand, null))
                        return cand;
                }
            }
        }

        return shifted;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Real-Time Physical A* Gathering Loop (When a Player Observes)
    // ─────────────────────────────────────────────────────────────────────────

    public void Update(ulong gameTick)
    {
        // v9.0 Phase offset 1: staggered against the other child services' 10-tick loops (no shared spike frame)
        if (!Context.IsWorldReady || !Context.IsMainPlayer || (gameTick + UpdatePhaseOffset) % TickInterval != 0)
            return;
        if (Game1.eventUp || Game1.paused || !GrownChildRegistryService.Instance.IsSystemActive)
            return;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) || Game1.isLightning)
        {
            if (_activeOrders.Count > 0)
                _activeOrders.Clear();
            return;
        }

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.ResourceGathering))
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
            // NEVER touch the player's Farm (or any child territory — TerritoryWorkDirector handles territory forestry)
            if (loc is Farm)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            // 60 FPS Dual-Engine Guard: run live physical A* ONLY when at least one online farmer is watching this map
            if (!GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            string locName = loc.NameOrUniqueName ?? string.Empty;
            var scheduled = GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(profile, Game1.timeOfDay);
            bool inForestWood = string.Equals(scheduled.ActivityTag, ActivityTagForestWood, StringComparison.OrdinalIgnoreCase)
                && string.Equals(locName, "Forest", StringComparison.OrdinalIgnoreCase);
            bool inQuarryStone = string.Equals(scheduled.ActivityTag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase)
                && string.Equals(locName, "Mountain", StringComparison.OrdinalIgnoreCase)
                && IsQuarryBridgeUnlocked();
            bool inMountainStone = string.Equals(scheduled.ActivityTag, ActivityTagMountainStone, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(locName, "Mountain", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(locName, "Backwoods", StringComparison.OrdinalIgnoreCase));

            if (!inForestWood && !inQuarryStone && !inMountainStone)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            if (_activeOrders.TryGetValue(profile.ChildNpcId, out var activeOrder))
            {
                if (!string.Equals(activeOrder.LocationName, locName, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(activeOrder.ActivityTag, scheduled.ActivityTag, StringComparison.OrdinalIgnoreCase))
                {
                    _activeOrders.Remove(profile.ChildNpcId);
                    continue;
                }

                TickActiveOrder(loc, npc, profile, activeOrder, gameTick);
                continue;
            }

            if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong pauseUntil) && gameTick < pauseUntil)
                continue;

            ActiveGatherOrder? nextOrder = null;
            if (inForestWood)
            {
                if (!HasReachedDailyWoodCap(profile.ChildNpcId)
                    && TryGetMaterialNeedForChild(profile, out bool needsW, out _, out _, out _)
                    && needsW)
                {
                    nextOrder = TryPickNextForestWoodOrder(loc, npc, profile, gameTick);
                }
            }
            else if (inQuarryStone || inMountainStone)
            {
                if (!HasReachedDailyStoneCap(profile.ChildNpcId)
                    && TryGetMaterialNeedForChild(profile, out _, out bool needsS, out _, out _)
                    && needsS)
                {
                    nextOrder = TryPickNextStoneOrder(loc, npc, profile, inQuarryStone, scheduled.ActivityTag, gameTick);
                }
            }

            if (nextOrder != null)
            {
                _activeOrders[profile.ChildNpcId] = nextOrder;
                TickActiveOrder(loc, npc, profile, nextOrder, gameTick);
            }
            else
            {
                // Cap reached or need fulfilled -> let schedule re-evaluate smoothly without polling every frame
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 180UL;
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            }
        }
    }

    private void TickActiveOrder(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        ActiveGatherOrder order,
        ulong gameTick)
    {
        if (!IsOrderStillValid(loc, order))
        {
            _activeOrders.Remove(profile.ChildNpcId);
            return;
        }

        float distToTarget = Vector2.Distance(npc.Tile, order.TargetTile);
        float distToStand = Vector2.Distance(npc.Tile, order.StandTile.ToVector2());
        if (distToTarget <= 1.75f || distToStand <= 0.90f)
        {
            npc.controller = null;
            npc.Halt();
            npc.faceGeneralDirection(new Vector2(order.TargetTile.X * 64f + 32f, order.TargetTile.Y * 64f + 32f));

            bool mutated = ExecuteOrderAction(loc, npc, profile, order, gameTick);
            if (mutated)
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }

            _activeOrders.Remove(profile.ChildNpcId);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 75UL;

            // If cap or material target was reached, release schedule block cleanly so child continues their day
            if ((order.ActivityTag == ActivityTagForestWood && HasReachedDailyWoodCap(profile.ChildNpcId))
                || ((order.ActivityTag == ActivityTagQuarryStone || order.ActivityTag == ActivityTagMountainStone)
                    && HasReachedDailyStoneCap(profile.ChildNpcId))
                || !TryGetMaterialNeedForChild(profile, out _, out _, out _, out _))
            {
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            }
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
            if (!TryStartAStarWalk(loc, npc, order.StandTile, maxExpansions: 8000))
            {
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 1200UL);
                _activeOrders.Remove(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
            }
        }
    }

    private bool ExecuteOrderAction(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        ActiveGatherOrder order,
        ulong gameTick)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;

        if (order.Kind is GatherOrderKind.ForestTwig or GatherOrderKind.ForestWildTree or GatherOrderKind.ForestFallbackChop)
        {
            int remainingCap = Math.Max(0, MaxDailyWoodGathered - GetDailyWoodGathered(profile.ChildNpcId));
            if (remainingCap <= 0)
                return false;

            int rawWood = 0;
            bool fellMature = false;

            if (order.Kind == GatherOrderKind.ForestTwig)
            {
                if (!loc.objects.TryGetValue(order.TargetTile, out var twigObj) || !IsSafeForestTwig(loc, order.TargetTile, twigObj))
                    return false;
                loc.objects.Remove(order.TargetTile);
                NpcActionExecutor.InvalidateWalkabilityTile(loc, order.TargetTile.ToPoint());
                rawWood = 2;
            }
            else if (order.Kind == GatherOrderKind.ForestWildTree)
            {
                if (!IsSafeForestWildTree(loc, order.TargetTile, out Tree? tree) || tree == null)
                    return false;
                fellMature = !tree.stump.Value && tree.growthStage.Value >= Tree.treeStage;
                loc.terrainFeatures.Remove(order.TargetTile);
                NpcActionExecutor.InvalidateWalkabilityTile(loc, order.TargetTile.ToPoint());
                rawWood = fellMature ? 8 : 3;
            }
            else
            {
                rawWood = 3;
            }

            int woodToAdd = Math.Min(remainingCap, rawWood);
            int actuallyAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, woodToAdd);
            if (actuallyAdded <= 0)
                return false;

            _woodGatheredTodayByChild[profile.ChildNpcId] = GetDailyWoodGathered(profile.ChildNpcId) + actuallyAdded;

            try
            {
                ToolAnimationService.PlayAxeSwing(loc, npc, order.TargetTile.ToPoint(), playSound: false);
                if (Game1.currentLocation == loc)
                {
                    loc.playSound("axchop", order.TargetTile);
                    loc.playSound("woodWhack", order.TargetTile);
                    if (fellMature)
                    {
                        loc.playSound("treecrack", order.TargetTile);
                        loc.playSound("treethud", order.TargetTile);
                    }
                }
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            TryShowGatherBubble(loc, npc, profile, owner, isWood: true, gameTick);
            return true;
        }
        else
        {
            int cap = GetDailyStoneCap();
            int remainingCap = Math.Max(0, cap - GetDailyStoneGathered(profile.ChildNpcId));
            if (remainingCap <= 0)
                return false;

            int rawStone;
            if (order.Kind == GatherOrderKind.StoneNode)
            {
                if (!loc.objects.TryGetValue(order.TargetTile, out var rockObj) || !IsSafeCommonStoneNode(loc, order.TargetTile, rockObj))
                    return false;
                loc.objects.Remove(order.TargetTile);
                NpcActionExecutor.InvalidateWalkabilityTile(loc, order.TargetTile.ToPoint());
                rawStone = 3;
            }
            else
            {
                rawStone = 2;
            }

            int stoneToAdd = Math.Min(remainingCap, rawStone);
            int actuallyAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stoneToAdd);
            if (actuallyAdded <= 0)
                return false;

            _stoneGatheredTodayByChild[profile.ChildNpcId] = GetDailyStoneGathered(profile.ChildNpcId) + actuallyAdded;

            try
            {
                ToolAnimationService.PlayPickaxeSwing(loc, npc, order.TargetTile.ToPoint());
                if (Game1.currentLocation == loc)
                    loc.playSound("stoneCrack", order.TargetTile);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            TryShowGatherBubble(loc, npc, profile, owner, isWood: false, gameTick);
            return true;
        }
    }

    private void TryShowGatherBubble(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        bool isWood,
        ulong gameTick)
    {
        var set = isWood ? _didWoodBubbleToday : _didStoneBubbleToday;
        if (set.Contains(profile.ChildNpcId))
            return;
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            return;

        set.Add(profile.ChildNpcId);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string key = isWood
            ? "grown_child.gather.bubble.forest_wood"
            : (IsQuarryBridgeUnlocked() && string.Equals(loc.NameOrUniqueName, "Mountain", StringComparison.OrdinalIgnoreCase)
                ? "grown_child.gather.bubble.quarry_stone"
                : "grown_child.gather.bubble.mountain_stone");
        string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600, isPrioritySpeech: false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. Safe Target Scanners (Forest Twigs/Wild Trees & Common Stone Nodes)
    // ─────────────────────────────────────────────────────────────────────────

    private ActiveGatherOrder? TryPickNextForestWoodOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        Point fromTile = npc.TilePoint;
        float bestDistSq = float.MaxValue;
        Vector2 bestTile = Vector2.Zero;
        Point bestStand = Point.Zero;
        GatherOrderKind bestKind = GatherOrderKind.ForestFallbackChop;
        bool found = false;

        // 1. Prefer natural twigs in Forest (0 visual disruption, always safe)
        if (loc.objects != null)
        {
            foreach (var kv in loc.objects.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;
                if (!IsSafeForestTwig(loc, kv.Key, kv.Value))
                    continue;

                float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), kv.Key);
                if (dSq > 36f * 36f || dSq >= bestDistSq)
                    continue;
                if (!TryFindAdjacentStandTile(loc, pt, fromTile, out Point stand))
                    continue;

                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                bestKind = GatherOrderKind.ForestTwig;
                found = true;
            }
        }

        // 2. Wild common untapped trees in Forest (NEVER tapped, NEVER fertilized, NEVER fruit/specialty trees, NEVER near player chests/machines)
        if (!found && loc.terrainFeatures != null)
        {
            foreach (var kv in loc.terrainFeatures.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;
                if (!IsSafeForestWildTree(loc, kv.Key, out _))
                    continue;

                float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), kv.Key);
                if (dSq > 34f * 34f || dSq >= bestDistSq)
                    continue;
                if (!TryFindAdjacentStandTile(loc, pt, fromTile, out Point stand))
                    continue;

                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                bestKind = GatherOrderKind.ForestWildTree;
                found = true;
            }
        }

        // 3. Safe fallback clearing spot if player already cleared all twigs & trees in Forest
        if (!found)
        {
            Point fallbackStand = ResolveValidatedPublicStandTile("Forest", new Point(54 + (profile.SlotIndex % 3) * 4, 42), 0, false, false);
            bestTile = new Vector2(fallbackStand.X, fallbackStand.Y + 1);
            bestStand = fallbackStand;
            bestKind = GatherOrderKind.ForestFallbackChop;
        }

        return new ActiveGatherOrder
        {
            Kind = bestKind,
            LocationName = loc.NameOrUniqueName ?? "Forest",
            ActivityTag = ActivityTagForestWood,
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private ActiveGatherOrder? TryPickNextStoneOrder(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        bool quarryMode,
        string activityTag,
        ulong gameTick)
    {
        Point fromTile = npc.TilePoint;
        float bestDistSq = float.MaxValue;
        Vector2 bestTile = Vector2.Zero;
        Point bestStand = Point.Zero;
        GatherOrderKind bestKind = GatherOrderKind.StoneFallbackChip;
        bool found = false;

        bool isMountain = string.Equals(loc.NameOrUniqueName, "Mountain", StringComparison.OrdinalIgnoreCase);

        if (loc.objects != null)
        {
            foreach (var kv in loc.objects.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (quarryMode)
                {
                    if (pt.X < QuarryMinX || pt.X > QuarryMaxX || pt.Y < QuarryMinY || pt.Y > QuarryMaxY)
                        continue;
                }
                else if (isMountain && pt.X > LockedMountainMaxX)
                {
                    // NEVER cross or target anything past the broken Quarry bridge!
                    continue;
                }

                if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;
                if (!IsSafeCommonStoneNode(loc, kv.Key, kv.Value))
                    continue;

                float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), kv.Key);
                if (dSq > 32f * 32f || dSq >= bestDistSq)
                    continue;
                if (!TryFindAdjacentStandTile(loc, pt, fromTile, out Point stand))
                    continue;
                if (quarryMode && (stand.X < QuarryMinX - 1 || stand.X > QuarryMaxX + 1))
                    continue;
                if (!quarryMode && isMountain && stand.X > LockedMountainMaxX)
                    continue;

                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                bestKind = GatherOrderKind.StoneNode;
                found = true;
            }
        }

        // Safe fallback rock-chipping inside Quarry (if unlocked) or safe rocky edge (if locked)
        if (!found)
        {
            Point desired = quarryMode
                ? new Point(112 + (profile.SlotIndex % 3) * 3, 26)
                : (isMountain ? new Point(52 + (profile.SlotIndex % 2) * 3, 24) : new Point(26, 16));
            Point fallbackStand = ResolveValidatedPublicStandTile(
                loc.NameOrUniqueName ?? "Mountain",
                desired,
                0,
                quarryOnly: quarryMode,
                lockedMountainOnly: !quarryMode && isMountain);
            bestTile = new Vector2(fallbackStand.X, Math.Max(1, fallbackStand.Y - 1));
            bestStand = fallbackStand;
            bestKind = GatherOrderKind.StoneFallbackChip;
        }

        return new ActiveGatherOrder
        {
            Kind = bestKind,
            LocationName = loc.NameOrUniqueName ?? "Mountain",
            ActivityTag = activityTag,
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private static bool IsSafeForestTwig(GameLocation loc, Vector2 tile, StardewValley.Object? obj)
    {
        if (loc == null || loc is Farm || obj == null)
            return false;
        if (FarmTaskHelper.IsProtectedPlayerObject(obj) || obj.bigCraftable.Value || obj.heldObject.Value != null || obj.HasBeenInInventory)
            return false;
        if (loc.terrainFeatures.ContainsKey(tile))
            return false;
        return obj.IsTwig() || obj.ItemId is "294" or "295";
    }

    private static bool IsSafeForestWildTree(GameLocation loc, Vector2 tile, out Tree? tree)
    {
        tree = null;
        if (loc == null || loc is Farm)
            return false;
        if (loc.objects.ContainsKey(tile))
            return false;

        // Protect any tile adjacent to a player-placed chest, machine, or big craftable in Forest
        if (HasNearbyPlayerCraftable(loc, tile.ToPoint(), radius: 1))
            return false;

        if (!GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, tile, out tree) || tree == null)
            return false;

        // Strictly common Oak ("1"), Maple ("2"), Pine ("3") wild trees only
        return tree.treeType.Value is "1" or "2" or "3";
    }

    /// <summary>
    /// Returns true ONLY for plain common Stone nodes (never Copper/Iron/Gold/Iridium/Mystic/Gem/Geode/Radioactive nodes,
    /// never player chests/machines/furniture/craftables).
    /// </summary>
    private static bool IsSafeCommonStoneNode(GameLocation loc, Vector2 tile, StardewValley.Object? obj)
    {
        if (loc == null || loc is Farm || obj == null)
            return false;
        if (FarmTaskHelper.IsProtectedPlayerObject(obj) || obj.bigCraftable.Value || obj.heldObject.Value != null || obj.HasBeenInInventory)
            return false;
        if (loc.terrainFeatures.ContainsKey(tile))
            return false;

        return obj.ItemId is "343" or "450" or "668" or "670" or "760" or "762" or "845" or "846" or "847";
    }

    private static bool HasNearbyPlayerCraftable(GameLocation loc, Point center, int radius)
    {
        if (loc.objects == null || loc.objects.Length == 0)
            return false;

        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                Vector2 probe = new(center.X + dx, center.Y + dy);
                if (loc.objects.TryGetValue(probe, out var obj) && obj != null
                    && (obj.bigCraftable.Value || FarmTaskHelper.IsProtectedPlayerObject(obj)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool IsOrderStillValid(GameLocation loc, ActiveGatherOrder order)
    {
        return order.Kind switch
        {
            GatherOrderKind.ForestTwig => loc.objects.TryGetValue(order.TargetTile, out var o) && IsSafeForestTwig(loc, order.TargetTile, o),
            GatherOrderKind.ForestWildTree => IsSafeForestWildTree(loc, order.TargetTile, out _),
            GatherOrderKind.StoneNode => loc.objects.TryGetValue(order.TargetTile, out var s) && IsSafeCommonStoneNode(loc, order.TargetTile, s),
            GatherOrderKind.ForestFallbackChop or GatherOrderKind.StoneFallbackChip => true,
            _ => false
        };
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. 60 FPS Offscreen Gathering Batch (Called by GrownChildOffscreenSimService)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TryRunOffscreenGatheringBatch(
        GrownChildProfile profile,
        int newTime,
        bool forceAllCadences,
        out int woodAdded,
        out int stoneAdded)
    {
        woodAdded = 0;
        stoneAdded = 0;

        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) || Game1.isLightning)
            return false;

        // Cadence: every 30 in-game minutes during the child's gathering window
        int totalMinutes = (newTime / 100) * 60 + (newTime % 100);
        if (!forceAllCadences && totalMinutes % 30 != 0)
            return false;

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var npcLoc = npc?.currentLocation;
        if (npcLoc != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(npcLoc))
            return false;

        var scheduled = GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(profile, newTime);
        if (!IsGatheringActivityTag(scheduled.ActivityTag))
            return false;

        // Only simulate offscreen gathering once the child has actually reached the target map (or in QA forceAllCadences)
        if (!forceAllCadences
            && (npcLoc == null || !string.Equals(npcLoc.NameOrUniqueName, scheduled.LocationName, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var targetLoc = Game1.getLocationFromName(scheduled.LocationName);
        if (targetLoc != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(targetLoc))
            return false;

        if (!TryGetMaterialNeedForChild(profile, out bool needsWood, out bool needsStone, out _, out _))
            return false;

        ClearActiveOrderForChild(profile.ChildNpcId);

        if (string.Equals(scheduled.ActivityTag, ActivityTagForestWood, StringComparison.OrdinalIgnoreCase))
        {
            if (!needsWood)
                return false;
            int rem = Math.Max(0, MaxDailyWoodGathered - GetDailyWoodGathered(profile.ChildNpcId));
            if (rem <= 0)
                return false;

            int chunk = Math.Min(rem, 4);
            int added = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, chunk);
            if (added <= 0)
                return false;

            _woodGatheredTodayByChild[profile.ChildNpcId] = GetDailyWoodGathered(profile.ChildNpcId) + added;
            woodAdded = added;
            if (HasReachedDailyWoodCap(profile.ChildNpcId))
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            return true;
        }

        if (string.Equals(scheduled.ActivityTag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(scheduled.ActivityTag, ActivityTagMountainStone, StringComparison.OrdinalIgnoreCase))
        {
            if (!needsStone)
                return false;
            int cap = GetDailyStoneCap();
            int rem = Math.Max(0, cap - GetDailyStoneGathered(profile.ChildNpcId));
            if (rem <= 0)
                return false;

            int chunk = Math.Min(rem, IsQuarryBridgeUnlocked() ? 3 : 2);
            int added = profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, chunk);
            if (added <= 0)
                return false;

            _stoneGatheredTodayByChild[profile.ChildNpcId] = GetDailyStoneGathered(profile.ChildNpcId) + added;
            stoneAdded = added;
            if (HasReachedDailyStoneCap(profile.ChildNpcId))
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            return true;
        }

        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 6. Pathing & Skip Helpers
    // ─────────────────────────────────────────────────────────────────────────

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
