using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMiniFarmService
{
    public void FlushAllPendingBinSalesBeforeSleep()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.ChildNpcId))
            {
                FlushPendingBinSaleIfAny(profile, ModEntry.CurrentTick);
                if (profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0)
                {
                    var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
                    var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                    var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                    GrownChildEconomyService.Instance.RecordForageBasketSale(farm, npc, profile, owner, ModEntry.CurrentTick, forceBubble: false);
                }
            }
        }
    }

    /// <summary>
    /// v9.3.11: a crop already taken out of the basket for a walk to the bin goes back into its owner's basket
    /// whenever the order is dropped without a sale (GMCM toggle, economy off) - a real unit is never lost.
    /// </summary>
    private void ReturnPendingSellCropsToBaskets()
    {
        if (_activeWorkOrders.Count == 0)
            return;
        var reg = GrownChildRegistryService.Instance;
        foreach (var kv in _activeWorkOrders)
        {
            var ord = kv.Value;
            if (ord == null || ord.Kind != ChildWorkOrderKind.SellAtBin || string.IsNullOrWhiteSpace(ord.PendingSellCropId))
                continue;
            if (reg.TryGetProfile(kv.Key, out var owner) && owner != null)
            {
                owner.HarvestBasketIds ??= new List<string>();
                owner.HarvestBasketIds.Add(ord.PendingSellCropId);
            }
            ord.PendingSellCropId = string.Empty;
        }
    }

    private void FlushPendingBinSaleIfAny(GrownChildProfile profile, ulong gameTick)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return;
        // v9.3.11 (D4): never empty the basket for 0g while the economy is disabled; the real units are kept
        if (!GrownChildEconomyService.IsEconomyEnabled())
        {
            ReturnPendingSellCropsToBaskets();
            return;
        }

        var batch = new List<string>();
        if (profile.HarvestBasketIds != null && profile.HarvestBasketIds.Count > 0)
        {
            batch.AddRange(profile.HarvestBasketIds);
            profile.HarvestBasketIds.Clear();
        }
        if (_activeWorkOrders.TryGetValue(profile.ChildNpcId, out var ord)
            && ord.Kind == ChildWorkOrderKind.SellAtBin
            && !string.IsNullOrWhiteSpace(ord.PendingSellCropId))
        {
            batch.Add(ord.PendingSellCropId);
            ord.PendingSellCropId = string.Empty;
        }

        if (batch.Count == 0)
            return;

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        GrownChildEconomyService.Instance.RecordBatchHarvestSale(farm, npc, profile, owner, batch, gameTick, forceBubble: false);
    }

    private void TickPhysicalWorkOrder(
        GameLocation farm,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ChildPhysicalWorkOrder order,
        ulong gameTick)
    {
        // Keep animal target tile synced while walking toward a moving farm animal
        if (order.Kind is ChildWorkOrderKind.HelpPet or ChildWorkOrderKind.Year1HelpPet)
        {
            if (farm.animals == null || !farm.animals.TryGetValue(order.TargetAnimalId, out var liveAnimal) || liveAnimal == null || liveAnimal.wasPet.Value)
            {
                _activeWorkOrders.Remove(profile.ChildNpcId);
                return;
            }
            order.TargetTile = liveAnimal.Tile;
        }

        float dist = Vector2.Distance(npc.Tile, order.TargetTile);
        if (!order.UseLongWalk
            && (order.Kind is ChildWorkOrderKind.SellAtBin or ChildWorkOrderKind.SellForageAtBin or ChildWorkOrderKind.ReturnToCottage || dist > 14f))
        {
            order.UseLongWalk = true;
        }
        bool isLongFarmWalk = order.UseLongWalk;
        float reachDist = order.Kind is ChildWorkOrderKind.SellAtBin or ChildWorkOrderKind.SellForageAtBin
            ? 2.6f
            : (order.Kind == ChildWorkOrderKind.ReturnToCottage
                ? 2.4f
                : (order.Kind is ChildWorkOrderKind.Water or ChildWorkOrderKind.Harvest or ChildWorkOrderKind.Plant or ChildWorkOrderKind.Till or ChildWorkOrderKind.ClearDeadCrop
                    ? 1.95f
                    : 1.85f));

        // Auto-open Farm gates while walking across Farm (especially carrying basket to Shipping Bin!)
        NpcActionExecutor.AutoOpenNearbyGate(farm, npc);

        // Step C: Arrived physically beside the target tile -> halt, turn toward tile, execute real animation + effect!
        bool canReachStuckWater = order.Kind == ChildWorkOrderKind.Water && order.StuckTicks >= 40 && dist <= 2.25f;
        if (dist <= reachDist || canReachStuckWater)
        {
            npc.controller = null;
            npc.temporaryController = null;
            npc.Halt();
            npc.faceGeneralDirection(new Vector2(order.TargetTile.X * 64f + 32f, order.TargetTile.Y * 64f + 32f));

            bool transitionedOrder = ExecutePhysicalWorkOrderOnArrival(farm, npc, profile, owner, order, gameTick, out bool gardenStepOk);
            if (IsGardenSessionKind(order.Kind) && profile.IsIndependent)
            {
                // v9.3.13 A garden step that could not run (tile changed, seed cannot mature, CanPlantSeedsHere) is never
                // re-picked at once, so the planting session below can never spin on the same tile.
                if (!gardenStepOk && order.Kind is ChildWorkOrderKind.Till or ChildWorkOrderKind.Plant or ChildWorkOrderKind.Water or ChildWorkOrderKind.Harvest)
                    MarkWorkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 180UL);
                NoteGardenSessionStep(profile.ChildNpcId, gardenStepOk, gameTick);
            }
            if (!transitionedOrder)
            {
                _activeWorkOrders.Remove(profile.ChildNpcId);
                ulong pause = order.Kind == ChildWorkOrderKind.Till
                    ? PostTillPauseTicks
                    : (order.Kind == ChildWorkOrderKind.ChopZoneTree
                        ? PostChopSwingPauseTicks
                        : (order.Kind is ChildWorkOrderKind.HelpWater or ChildWorkOrderKind.HelpPet
                            or ChildWorkOrderKind.Year1HelpWater or ChildWorkOrderKind.Year1HelpPet
                            ? PostHelpActionPauseTicks
                            : PostGardenActionPauseTicks));
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + pause;
            }
            return;
        }

        // Step B: Walking physically toward TargetTile (only advance waypoint when <= 1.25f so Hilltop cliff/stair corners are never cut early!)
        if (isLongFarmWalk && order.Waypoints.Count > 0 && Vector2.Distance(npc.Tile, order.ActiveWaypoint.ToVector2()) <= 1.25f)
        {
            order.StuckTicks = 0;
            order.LastTile = npc.Tile;
            StartNextLongFarmWalkSegment(farm, npc, order);
            return;
        }

        if (Vector2.Distance(npc.Tile, order.LastTile) < 0.15f)
        {
            order.StuckTicks += 10;
        }
        else
        {
            order.StuckTicks = 0;
            order.LastTile = npc.Tile;
        }

        // Always run NavigationService watchdog while work order is active (even if controller dropped to null)
        Point watchGoal = order.ActiveWaypoint != Point.Zero ? order.ActiveWaypoint : order.TargetTile.ToPoint();
        GrownChildNavigationService.Instance.TickNavigationWatchdog(
            npc,
            farm,
            watchGoal,
            gameTick,
            isIntermediateLeg: false,
            profile: profile,
            maxExpansions: 4500);

        // Compute approach tiles lazily ONLY when initiating/re-planning a path or recovering from stall (0 wasted allocations while walking smoothly!)
        List<Point>? approachTiles = null;
        if (!order.PathRequested || npc.controller == null || order.StuckTicks >= 45)
        {
            approachTiles = ResolveGardenWorkApproachTiles(farm, npc, order.TargetTile.ToPoint(), order.Kind);
        }

        if (!order.PathRequested || npc.controller == null)
        {
            if (isLongFarmWalk)
            {
                PlanLongFarmWalkWaypointsFromCandidates(farm, npc, approachTiles!, order);
            }
            else
            {
                bool pathStarted = false;
                for (int i = 0; i < approachTiles!.Count; i++)
                {
                    if (NpcActionExecutor.TryStartPathTo(npc, farm, approachTiles[i], allowWarpExit: false))
                    {
                        pathStarted = true;
                        break;
                    }
                }
                order.PathRequested = true;

                if (!pathStarted)
                {
                    // v8.9.9: Escalate immediately to Full-Map A* across ALL 4 cardinal sides + crop tile
                    // instead of stalling and leaving dry crops unwatered in large 176+ tile zones!
                    order.UseLongWalk = true;
                    PlanLongFarmWalkWaypointsFromCandidates(farm, npc, approachTiles, order);

                    if (npc.controller == null && TryClearBlockingNaturalDebrisForChild(farm, npc, profile, order.TargetTile, gameTick))
                    {
                        order.StuckTicks = 0;
                        order.PathRequested = false;
                        PlanLongFarmWalkWaypointsFromCandidates(farm, npc, approachTiles, order);
                    }
                }
            }
        }

        // Stuck >= 45 ticks -> try clearing blocking natural twigs/stones/weeds around child or escalating to Full-Map A*!
        if (order.StuckTicks >= 45)
        {
            if (TryClearBlockingNaturalDebrisForChild(farm, npc, profile, order.TargetTile, gameTick))
            {
                order.StuckTicks = 0;
                order.PathRequested = false;
                PlanLongFarmWalkWaypointsFromCandidates(farm, npc, approachTiles!, order);
                return;
            }
            if (order.StuckTicks is 60 or 120)
            {
                order.UseLongWalk = true;
                int altIdx = Math.Min(approachTiles!.Count - 1, (order.StuckTicks / 60) % Math.Max(1, approachTiles.Count));
                Point altGoal = approachTiles.Count > 0 ? approachTiles[altIdx] : order.TargetTile.ToPoint();
                PlanLongFarmWalkWaypoints(farm, npc, altGoal, order);
            }
        }

        // Safety timeout so an unreachable tile never freezes the child (generous 2400 ticks = 40s for full-Farm Shipping Bin walks;
        // >= 210 stuck ticks allows NavigationService Tier 1 detour [90t] + Tier 2 TemporaryPassThrough [150t] to resolve blockers first!)
        ulong maxOrderTicks = isLongFarmWalk ? 2400UL : OrderTimeoutTicks;
        int maxStuckTicks = isLongFarmWalk ? 240 : 210;
        if (gameTick >= order.StartedTick + maxOrderTicks || order.StuckTicks >= maxStuckTicks)
        {
            npc.controller = null;
            npc.Halt();
            GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
            if (order.Kind == ChildWorkOrderKind.SellAtBin)
            {
                // Safety credit only if Shipping Bin was genuinely unreachable after exhausting bridges/gates/debris
                FlushPendingBinSaleIfAny(profile, gameTick);
            }
            else if (order.Kind == ChildWorkOrderKind.SellForageAtBin)
            {
                if (GrownChildEconomyService.IsEconomyEnabled())
                {
                    GrownChildEconomyService.Instance.RecordForageBasketSale(farm, npc, profile, owner, gameTick, forceBubble: false);
                }
                else if (profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0)
                {
                    profile.ForageBasketIds.Clear();
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
            }
            else if (order.Kind is ChildWorkOrderKind.Water or ChildWorkOrderKind.Harvest or ChildWorkOrderKind.Plant or ChildWorkOrderKind.Till
                or ChildWorkOrderKind.ClearDeadCrop or ChildWorkOrderKind.ClearDebris or ChildWorkOrderKind.ChopZoneTree
                or ChildWorkOrderKind.HelpWater or ChildWorkOrderKind.Year1HelpWater)
            {
                ulong skipDuration = order.Kind is ChildWorkOrderKind.ClearDeadCrop or ChildWorkOrderKind.ClearDebris or ChildWorkOrderKind.ChopZoneTree
                    or ChildWorkOrderKind.HelpWater or ChildWorkOrderKind.Year1HelpWater ? 300UL : 180UL;
                MarkWorkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + skipDuration);
            }
            if (IsGardenSessionKind(order.Kind) && profile.IsIndependent)
                NoteGardenSessionStep(profile.ChildNpcId, succeeded: false, gameTick);
            _activeWorkOrders.Remove(profile.ChildNpcId);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 20UL;
        }
    }

    private bool IsWorkTileTemporarilySkipped(string childNpcId, Point tile, ulong gameTick)
    {
        if (!_temporarilySkippedWorkTiles.TryGetValue(childNpcId, out var map))
            return false;
        if (!map.TryGetValue(tile, out ulong untilTick))
            return false;
        if (gameTick >= untilTick)
        {
            map.Remove(tile);
            return false;
        }
        return true;
    }

    private void MarkWorkTileTemporarilySkipped(string childNpcId, Point tile, ulong untilTick)
    {
        if (!_temporarilySkippedWorkTiles.TryGetValue(childNpcId, out var map))
        {
            map = new Dictionary<Point, ulong>();
            _temporarilySkippedWorkTiles[childNpcId] = map;
        }
        map[tile] = untilTick;
    }

    /// <summary>
    /// v8.9.9 Evaluates ALL 4 cardinal sides (South, East, West, North) plus the crop tile itself when flat,
    /// explicitly treating Grass and non-trellis HoeDirt as passable so a Grass patch beside a crop
    /// NEVER prevents a child from watering, harvesting, planting, or tilling!
    /// </summary>
    private static List<Point> ResolveGardenWorkApproachTiles(GameLocation farm, NPC npc, Point targetTile, ChildWorkOrderKind kind)
    {
        var candidates = new List<Point>(5);
        Point[] cardinals =
        {
            new(targetTile.X, targetTile.Y + 1), // South
            new(targetTile.X + 1, targetTile.Y), // East
            new(targetTile.X - 1, targetTile.Y), // West
            new(targetTile.X, targetTile.Y - 1)  // North
        };

        foreach (var pt in cardinals)
        {
            if (IsGardenApproachTilePassable(farm, pt, npc))
                candidates.Add(pt);
        }

        // Sort nearest to NPC first so the child always approaches from the closest open side
        candidates.Sort((a, b) =>
        {
            int da = (a.X - npc.TilePoint.X) * (a.X - npc.TilePoint.X) + (a.Y - npc.TilePoint.Y) * (a.Y - npc.TilePoint.Y);
            int db = (b.X - npc.TilePoint.X) * (b.X - npc.TilePoint.X) + (b.Y - npc.TilePoint.Y) * (b.Y - npc.TilePoint.Y);
            return da.CompareTo(db);
        });

        // For flat garden work (Water/Harvest/Plant/Till/ClearDeadCrop/HelpWater), also allow standing directly on the crop tile itself if flat
        if (kind is ChildWorkOrderKind.Water or ChildWorkOrderKind.Harvest or ChildWorkOrderKind.Plant or ChildWorkOrderKind.Till or ChildWorkOrderKind.ClearDeadCrop
            or ChildWorkOrderKind.HelpWater or ChildWorkOrderKind.Year1HelpWater)
        {
            if (IsGardenApproachTilePassable(farm, targetTile, npc))
                candidates.Add(targetTile);
        }

        if (candidates.Count == 0)
        {
            Point fallback = NpcActionExecutor.GetAdjacentWalkableTile(farm, targetTile, npc.TilePoint, npc);
            candidates.Add(fallback != Point.Zero ? fallback : targetTile);
        }

        return candidates;
    }

    private static bool HasAnyPassableGardenNeighbor(GameLocation farm, Point tile)
    {
        return IsGardenApproachTilePassable(farm, new Point(tile.X, tile.Y + 1), null)
            || IsGardenApproachTilePassable(farm, new Point(tile.X + 1, tile.Y), null)
            || IsGardenApproachTilePassable(farm, new Point(tile.X - 1, tile.Y), null)
            || IsGardenApproachTilePassable(farm, new Point(tile.X, tile.Y - 1), null);
    }

    private static bool IsGardenApproachTilePassable(GameLocation farm, Point tile, NPC? npc)
    {
        if (farm?.Map?.Layers == null || farm.Map.Layers.Count == 0)
            return false;
        int w = farm.Map.Layers[0].LayerWidth;
        int h = farm.Map.Layers[0].LayerHeight;
        if (tile.X < 1 || tile.Y < 1 || tile.X >= w - 1 || tile.Y >= h - 1)
            return false;

        return IsLocationTileStaticPassable(farm, tile.X, tile.Y, npc, allowFarmGrassAndFlatDirt: true);
    }

    private static void PlanLongFarmWalkWaypointsFromCandidates(GameLocation farm, NPC npc, List<Point> candidates, ChildPhysicalWorkOrder order)
    {
        for (int i = 0; i < candidates.Count; i++)
        {
            var fullPath = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(farm, npc.TilePoint, candidates[i], npc, maxExpansions: 8500);
            if (fullPath != null && fullPath.Count > 1)
            {
                order.Waypoints.Clear();
                order.ActiveWaypoint = candidates[i];
                order.PathRequested = true;
                const int Stride = 10;
                for (int s = Stride; s < fullPath.Count - 1; s += Stride)
                    order.Waypoints.Enqueue(fullPath[s]);
                order.Waypoints.Enqueue(fullPath[^1]);
                StartNextLongFarmWalkSegment(farm, npc, order, fullPath);
                return;
            }
        }

        Point fallback = candidates.Count > 0 ? candidates[0] : order.TargetTile.ToPoint();
        PlanLongFarmWalkWaypoints(farm, npc, fallback, order);
    }

    private static void PlanLongFarmWalkWaypoints(GameLocation farm, NPC npc, Point goalTile, ChildPhysicalWorkOrder order)
    {
        order.Waypoints.Clear();
        order.ActiveWaypoint = goalTile;
        order.PathRequested = true;

        var fullPath = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(farm, npc.TilePoint, goalTile, npc, maxExpansions: 8500);
        if (fullPath != null && fullPath.Count > 1)
        {
            const int Stride = 10;
            for (int i = Stride; i < fullPath.Count - 1; i += Stride)
                order.Waypoints.Enqueue(fullPath[i]);
            order.Waypoints.Enqueue(fullPath[^1]);
            StartNextLongFarmWalkSegment(farm, npc, order, fullPath);
        }
        else
        {
            order.Waypoints.Enqueue(goalTile);
            NpcActionExecutor.TryStartPathTo(npc, farm, goalTile, allowWarpExit: false);
        }
    }

    private static void StartNextLongFarmWalkSegment(GameLocation farm, NPC npc, ChildPhysicalWorkOrder order, List<Point>? fullPath = null)
    {
        Point wp = order.Waypoints.Count > 0 ? order.Waypoints.Dequeue() : order.TargetTile.ToPoint();
        order.ActiveWaypoint = wp;
        order.PathRequested = true;

        npc.controller = null;
        npc.temporaryController = null;

        List<Point>? seg = null;
        if (fullPath != null && fullPath.Count > 1)
        {
            int sIdx = fullPath.FindIndex(p => p == npc.TilePoint);
            int gIdx = fullPath.FindIndex(p => p == wp);
            if (sIdx >= 0 && gIdx > sIdx)
            {
                seg = new List<Point>(gIdx - sIdx + 1);
                for (int i = sIdx; i <= gIdx; i++) seg.Add(fullPath[i]);
            }
        }
        seg ??= GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(farm, npc.TilePoint, wp, npc, maxExpansions: 4500);

        if (seg != null && seg.Count > 1)
        {
            GrownChildNavigationService.Instance.TryAssignPath(
                npc,
                farm,
                seg[^1],
                avoidOccupiedTiles: false,
                maxExpansions: 4500,
                speed: 2,
                precomputedPath: seg,
                preserveWatchProgress: true);
        }
        else if (!GrownChildNavigationService.Instance.TryAssignPath(npc, farm, wp, avoidOccupiedTiles: true, maxExpansions: 4500))
        {
            NpcActionExecutor.TryStartPathTo(npc, farm, wp, allowWarpExit: false);
        }
    }

    private bool ExecutePhysicalWorkOrderOnArrival(
        GameLocation farm,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ChildPhysicalWorkOrder order,
        ulong gameTick,
        out bool gardenStepOk)
    {
        gardenStepOk = true;
        switch (order.Kind)
        {
            case ChildWorkOrderKind.Till:
                gardenStepOk = ExecuteTillAtTile(farm, npc, profile, order.TargetTile);
                return false;

            case ChildWorkOrderKind.Plant:
                gardenStepOk = ExecutePlantAtTile(farm, npc, profile, owner, order.TargetTile, order.SeedSlotIndex, gameTick, order.SeedId);
                return false;

            case ChildWorkOrderKind.Water:
                gardenStepOk = ExecuteWaterAtTile(farm, npc, profile, owner, order.TargetTile, gameTick);
                return false;

            case ChildWorkOrderKind.Harvest:
            {
                gardenStepOk = ExecuteHarvestAtTile(farm, npc, profile, owner, order.TargetTile, gameTick, forceGift: false, forceLetter: false, out var harvestEntries);
                if (gardenStepOk && harvestEntries.Count > 0)
                {
                    // v9.3.6 Real workshop supply / v8.4.0 persistent basket; v9.3.11 every real unit keeps its harvest quality
                    StoreHarvestEntries(profile, harvestEntries);
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                return false;
            }

            case ChildWorkOrderKind.ClearDeadCrop:
            {
                if (farm.terrainFeatures.TryGetValue(order.TargetTile, out var tfDead)
                    && tfDead is HoeDirt hdDead
                    && IsOwnedMiniFarmDirt(hdDead, profile.ChildNpcId))
                {
                    if (hdDead.crop != null && hdDead.crop.dead.Value)
                    {
                        try
                        {
                            farm.playSound("cut", order.TargetTile);
                            Vector2 leafPx = new(order.TargetTile.X * 64f + 16f, order.TargetTile.Y * 64f + 16f);
                            farm.temporarySprites.Add(new TemporaryAnimatedSprite(12, leafPx, Color.SaddleBrown, 6, false, 65f)
                            {
                                scale = 0.9f,
                                layerDepth = Math.Clamp((leafPx.Y + 32f) / 10000f, 0.001f, 0.999f)
                            });
                        }
                        catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
                        hdDead.destroyCrop(showAnimation: true);
                    }

                    // v9.2.2 Clean zone migration: a now-empty owned plot on a retired tile is restored to clean ground
                    TryRestoreRetiredMiniFarmTile(farm, profile, order.TargetTile, npc, playVisualAndAudio: true);
                }
                return false;
            }

            case ChildWorkOrderKind.ClearDebris:
            {
                if (farm.objects.TryGetValue(order.TargetTile, out var debrisObj)
                    && IsClearableNaturalFarmDebris(farm, order.TargetTile, debrisObj, out bool isTwig, out bool isStone))
                {
                    if (!isTwig && !isStone)
                    {
                        // v9.3.7 Unified 3x3 scythe sweep for weeds (identical to partner & ZoneClearing!)
                        int swept = GrownChildTerritoryWorkDirector.ExecuteUnifiedScytheSweep3x3(
                            farm, order.TargetTile, profile, npc, playVisualAndAudio: true, out int fiberAdded, respectZoneBounds: false);
                        if (swept == 0)
                        {
                            farm.objects.Remove(order.TargetTile);
                            NpcActionExecutor.InvalidateWalkabilityTile(farm, order.TargetTile.ToPoint());
                            fiberAdded = 1;
                        }
                        if (fiberAdded > 0)
                        {
                            profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiberAdded);
                            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        }
                        return false;
                    }

                    try
                    {
                        if (isTwig)
                        {
                            ToolAnimationService.PlayAxeSwing(farm, npc, order.TargetTile.ToPoint(), playSound: false);
                            farm.playSound("woodWhack", order.TargetTile);
                        }
                        else if (isStone)
                        {
                            ToolAnimationService.PlayPickaxeSwing(farm, npc, order.TargetTile.ToPoint());
                            farm.playSound("stoneCrack", order.TargetTile);
                        }
                    }
                    catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
                    farm.objects.Remove(order.TargetTile);
                    NpcActionExecutor.InvalidateWalkabilityTile(farm, order.TargetTile.ToPoint());
                }
                else if (farm.terrainFeatures.TryGetValue(order.TargetTile, out var tfGrass) && tfGrass is Grass)
                {
                    // v9.3.7 Unified 3x3 scythe sweep for tall grass (identical to partner & ZoneClearing!)
                    int swept = GrownChildTerritoryWorkDirector.ExecuteUnifiedScytheSweep3x3(
                        farm, order.TargetTile, profile, npc, playVisualAndAudio: true, out int fiberAdded, respectZoneBounds: false);
                    if (swept > 0 && fiberAdded > 0)
                    {
                        profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiberAdded);
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    }
                }
                return false;
            }

            case ChildWorkOrderKind.ChopZoneTree:
            {
                if (ModEntry.Config?.AllowGrownChildClearBlockingDebris == false)
                    return false;
                // Strict guard: ONLY chop wild untappeable Trees strictly inside the player's green crops zones or customRect!
                int tx = (int)order.TargetTile.X;
                int ty = (int)order.TargetTile.Y;
                bool inColoredCrops = GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, tx, ty);
                Rectangle customRect = profile.GetCustomMiniFarmRect();
                bool inCustomRect = profile.HasCustomMiniFarmZone && customRect != Rectangle.Empty && customRect.Contains(tx, ty);
                if (!inColoredCrops && !inCustomRect)
                    return false;

                if (IsChoppableWildZoneTree(farm, order.TargetTile, out Tree? tree) && tree != null)
                {
                    try
                    {
                        ToolAnimationService.PlayAxeSwing(farm, npc, order.TargetTile.ToPoint(), playSound: true);
                        tree.shake(order.TargetTile, doEvenIfStillShaking: true);
                    }
                    catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }

                    if (tree.health.Value > 20f)
                        tree.health.Value = 10f;
                    tree.health.Value -= 2.5f;
                    if (!tree.stump.Value && tree.health.Value <= 0f)
                    {
                        if (tree.growthStage.Value >= Tree.treeStage)
                        {
                            try
                            {
                                farm.playSound("treecrack", order.TargetTile);
                                farm.playSound("treethud", order.TargetTile);
                            }
                            catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
                            tree.stump.Value = true;
                            tree.health.Value = 5f;
                        }
                        else
                        {
                            try { farm.playSound("woodWhack", order.TargetTile); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
                            farm.terrainFeatures.Remove(order.TargetTile);
                            NpcActionExecutor.InvalidateWalkabilityTile(farm, order.TargetTile.ToPoint());
                        }
                    }
                    else if (tree.stump.Value && tree.health.Value <= 0f)
                    {
                        try { farm.playSound("woodWhack", order.TargetTile); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
                        farm.terrainFeatures.Remove(order.TargetTile);
                        NpcActionExecutor.InvalidateWalkabilityTile(farm, order.TargetTile.ToPoint());
                    }
                }
                return false;
            }

            case ChildWorkOrderKind.SellAtBin:
            {
                var batch = new List<string>();
                bool economyOn = GrownChildEconomyService.IsEconomyEnabled();
                if (economyOn && profile.HarvestBasketIds != null && profile.HarvestBasketIds.Count > 0)
                {
                    batch.AddRange(profile.HarvestBasketIds);
                    profile.HarvestBasketIds.Clear();
                }
                if (!string.IsNullOrWhiteSpace(order.PendingSellCropId))
                {
                    if (economyOn)
                    {
                        batch.Add(order.PendingSellCropId);
                    }
                    else
                    {
                        // v9.3.11 (D4): economy switched off mid-walk -> the real unit goes back to the basket, never sold for 0g
                        profile.HarvestBasketIds ??= new List<string>();
                        profile.HarvestBasketIds.Add(order.PendingSellCropId);
                    }
                    order.PendingSellCropId = string.Empty;
                }

                if (batch.Count > 0)
                {
                    GrownChildEconomyService.Instance.RecordBatchHarvestSale(farm, npc, profile, owner, batch, gameTick, forceBubble: true);
                }

                // Walk physically back toward the child's mini-farm zone (or cottage porch) after shipping!
                Point gardenReturn = GetMiniFarmWalkAnchorTile(farm, profile);
                if (gardenReturn != Point.Zero && Vector2.Distance(npc.Tile, gardenReturn.ToVector2()) > 4.5f)
                {
                    order.Kind = ChildWorkOrderKind.ReturnToCottage;
                    order.TargetTile = gardenReturn.ToVector2();
                    order.StartedTick = gameTick;
                    order.LastTile = npc.Tile;
                    order.StuckTicks = 0;
                    order.PathRequested = false;
                    order.Waypoints.Clear();
                    return true;
                }
                return false;
            }

            case ChildWorkOrderKind.SellForageAtBin:
            {
                if (GrownChildEconomyService.IsEconomyEnabled())
                {
                    GrownChildEconomyService.Instance.RecordForageBasketSale(farm, npc, profile, owner, gameTick, forceBubble: true);
                }
                else if (profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0)
                {
                    profile.ForageBasketIds.Clear();
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }

                Point homeAnchor = GrownChildCareerRegistry.Resolve(profile).GetWorkAnchorTile(farm, profile);
                if (homeAnchor == Point.Zero && GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, farm))
                    homeAnchor = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);

                if (homeAnchor != Point.Zero && Vector2.Distance(npc.Tile, homeAnchor.ToVector2()) > 4.5f)
                {
                    order.Kind = ChildWorkOrderKind.ReturnToCottage;
                    order.TargetTile = homeAnchor.ToVector2();
                    order.StartedTick = gameTick;
                    order.LastTile = npc.Tile;
                    order.StuckTicks = 0;
                    order.PathRequested = false;
                    order.Waypoints.Clear();
                    return true;
                }
                return false;
            }

            case ChildWorkOrderKind.ReturnToCottage:
                npc.faceDirection(2);
                return false;

            case ChildWorkOrderKind.HelpWater:
            case ChildWorkOrderKind.Year1HelpWater:
            {
                if (farm.terrainFeatures.TryGetValue(order.TargetTile, out var tf)
                    && tf is HoeDirt hd
                    && hd.crop != null
                    && !hd.crop.dead.Value
                    && hd.state.Value == HoeDirt.dry
                    && !hd.modData.ContainsKey(MiniFarmOwnerModDataKey))
                {
                    ToolAnimationService.PlayWateringCanPour(farm, npc, order.TargetTile.ToPoint());
                    hd.state.Value = HoeDirt.watered;
                    _helpWaterCountToday[profile.ChildNpcId] = (_helpWaterCountToday.TryGetValue(profile.ChildNpcId, out int c) ? c : 0) + 1;
                    if (order.Kind == ChildWorkOrderKind.Year1HelpWater)
                        RecordYear1ChoresBubble(farm, npc, profile, owner, gameTick);
                    else
                        RecordParentFarmHelpProgress(farm, npc, profile, owner, gameTick);
                }
                return false;
            }

            case ChildWorkOrderKind.HelpPet:
            case ChildWorkOrderKind.Year1HelpPet:
            {
                if (farm.animals != null && farm.animals.TryGetValue(order.TargetAnimalId, out var animal) && animal != null && !animal.wasPet.Value)
                {
                    animal.wasPet.Value = true;
                    animal.happiness.Value = (byte)Math.Min(255, animal.happiness.Value + 32);
                    animal.friendshipTowardFarmer.Value = Math.Min(1000, animal.friendshipTowardFarmer.Value + 15);
                    animal.doEmote(20);
                    npc.doEmote(20);
                    _helpPetCountToday[profile.ChildNpcId] = (_helpPetCountToday.TryGetValue(profile.ChildNpcId, out int c) ? c : 0) + 1;
                    if (order.Kind == ChildWorkOrderKind.Year1HelpPet)
                        RecordYear1ChoresBubble(farm, npc, profile, owner, gameTick);
                    else
                        RecordParentFarmHelpProgress(farm, npc, profile, owner, gameTick);
                }
                return false;
            }
        }

        return false;
    }

    private void RecordYear1ChoresBubble(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        if (!_didYear1ChoresBubbleToday.Contains(profile.ChildNpcId)
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
        {
            _didYear1ChoresBubbleToday.Add(profile.ChildNpcId);
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string key = $"grown_child.year1.chores.v{Game1.random.Next(1, 4)}";
            string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
            npc.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);
            BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4500, isPrioritySpeech: false);
        }
    }

    private void RecordParentFarmHelpProgress(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        if (profile.LastFarmHelpTotalDay != Game1.Date.TotalDays)
        {
            profile.LastFarmHelpTotalDay = Game1.Date.TotalDays;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        if (!_didHelpBubbleToday.Contains(profile.ChildNpcId)
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
        {
            _didHelpBubbleToday.Add(profile.ChildNpcId);
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string key = $"grown_child.farmhelp.v{Game1.random.Next(1, 3)}";
            string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
            npc.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);
            BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4500, isPrioritySpeech: false);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Safe Blocking Natural Farm Debris Clearing (v8.3.0)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Safely clears a single blocking natural twig, small stone, or weed on Farm around a stuck grown child
    /// (or blocking their cottage porch). Strictly protects ALL player objects, chests, fences, machines,
    /// sprinklers, crops, paths, trees, bushes, resource clumps, and the child's own mini-farm items.
    /// </summary>
    public static bool TryClearBlockingNaturalDebrisForChild(
        GameLocation? farm,
        NPC? npc,
        GrownChildProfile? profile,
        Vector2 goalTile,
        ulong gameTick)
    {
        if (!Context.IsMainPlayer || farm == null || npc == null || profile == null)
            return false;
        if (ModEntry.Config?.AllowGrownChildClearBlockingDebris == false)
            return false;
        if (npc.currentLocation != farm)
            return false;

        var candidates = new List<Vector2>(12);
        Point center = npc.TilePoint;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                candidates.Add(new Vector2(center.X + dx, center.Y + dy));
            }
        }

        // Also inspect the exact cottage porch exit tiles if the child is right beside their cottage door
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        if (porch != Point.Zero && Vector2.Distance(npc.Tile, porch.ToVector2()) <= 3.5f)
        {
            Vector2[] porchTiles =
            {
                new(porch.X, porch.Y),
                new(porch.X, porch.Y + 1),
                new(porch.X - 1, porch.Y),
                new(porch.X + 1, porch.Y)
            };
            foreach (var pt in porchTiles)
            {
                if (!candidates.Contains(pt))
                    candidates.Add(pt);
            }
        }

        candidates.Sort((a, b) => Vector2.DistanceSquared(a, goalTile).CompareTo(Vector2.DistanceSquared(b, goalTile)));

        foreach (Vector2 tile in candidates)
        {
            if (!farm.objects.TryGetValue(tile, out var obj) || obj == null)
                continue;
            if (!IsClearableNaturalFarmDebris(farm, tile, obj, out bool isTwig, out bool isStone))
                continue;

            npc.faceGeneralDirection(new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f));
            ClearDebrisTileForChild(farm, npc, profile, tile, isTwig, isStone);

            if (!Instance._didDebrisBubbleToday.Contains(profile.ChildNpcId)
                && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
            {
                Instance._didDebrisBubbleToday.Add(profile.ChildNpcId);
                string line = I18n.Get("grown_child.routine.cleared_obstacle");
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3200);
                BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 3200, isPrioritySpeech: false);
            }

            return true;
        }

        return false;
    }

    /// <summary>One natural weed, twig or small stone out of the child's way, with its swing; what it gives goes to the child's backpack.</summary>
    internal static void ClearDebrisTileForChild(GameLocation farm, NPC npc, GrownChildProfile profile, Vector2 tile, bool isTwig, bool isStone)
    {
        // v9.3.9 Weeds on the child's own territory map use the same unified 3x3 scythe sweep as ZoneClearing
        // (twigs / stones stay single-tile; any other map keeps the safe single-weed removal below).
        if (!isTwig && !isStone
            && string.Equals(farm.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            int swept = GrownChildTerritoryWorkDirector.ExecuteUnifiedScytheSweep3x3(
                farm, tile, profile, npc, playVisualAndAudio: true, out int sweptFiber, respectZoneBounds: false);
            if (swept > 0)
            {
                if (sweptFiber > 0)
                {
                    profile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, sweptFiber);
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                return;
            }
        }

        try
        {
            if (isTwig)
            {
                ToolAnimationService.PlayAxeSwing(farm, npc, tile.ToPoint());
            }
            else if (isStone)
            {
                ToolAnimationService.PlayPickaxeSwing(farm, npc, tile.ToPoint());
            }
            else
            {
                farm.playSound("cut", tile);
            }
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }

        farm.objects.Remove(tile);
        NpcActionExecutor.InvalidateWalkabilityTile(farm, tile.ToPoint());
        profile.AddMaterialToBackpack(isTwig ? GrownChildProfile.MaterialWood : isStone ? GrownChildProfile.MaterialStone : GrownChildProfile.MaterialFiber, 1);
    }

    internal static bool HasImmediateWalkableNeighbor(GameLocation farm, Point tile)
    {
        Point[] dirs =
        {
            new(tile.X + 1, tile.Y),
            new(tile.X - 1, tile.Y),
            new(tile.X, tile.Y + 1),
            new(tile.X, tile.Y - 1)
        };
        foreach (Point nb in dirs)
        {
            if (IsLocationTileStaticPassable(farm, nb.X, nb.Y, null, allowFarmGrassAndFlatDirt: true))
                return true;
        }
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Day-1 Season-Wither Heartfelt Sad Scene (v8.9.6)
    // ─────────────────────────────────────────────────────────────────────────

    private static void PositionNpcNearTile(NPC npc, GameLocation farm, Vector2 tile)
    {
        if (Vector2.Distance(npc.Tile, tile) > 1.8f)
        {
            Point adj = NpcActionExecutor.GetAdjacentWalkableTile(farm, tile.ToPoint(), npc.TilePoint, npc);
            if (Vector2.Distance(npc.Tile, adj.ToVector2()) <= 6f)
            {
                NpcActionExecutor.TryStartPathTo(npc, farm, adj, allowWarpExit: false);
            }
        }
        npc.faceGeneralDirection(new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Concrete Tile Executors (Strict IsOwnedMiniFarmDirt Guarded)
    // ─────────────────────────────────────────────────────────────────────────

    private bool ExecuteTillAtTile(GameLocation farm, NPC npc, GrownChildProfile profile, Vector2 tile)
    {
        if (!IsAllSeasonTerritory(farm) && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!IsSafeMiniFarmTile(farm, tile, profile))
            return false;

        if (farm.terrainFeatures.TryGetValue(tile, out var existingTf) && existingTf != null)
        {
            if (existingTf is HoeDirt hd)
                return IsOwnedOrAdoptableDirt(farm, tile, hd, profile);
            if (existingTf is Grass)
                farm.terrainFeatures.Remove(tile);
            else
                return false;
        }

        npc.faceGeneralDirection(new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f));
        ToolAnimationService.PlayHoeSwing(farm, npc, tile.ToPoint());

        var dirt = new HoeDirt(farm.IsRainingHere() ? HoeDirt.watered : HoeDirt.dry, farm)
        {
            Location = farm,
            Tile = tile
        };
        dirt.modData[MiniFarmOwnerModDataKey] = profile.ChildNpcId;
        farm.terrainFeatures[tile] = dirt;
        try { dirt.updateNeighbors(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }

        return true;
    }

    private bool ExecutePlantAtTile(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, Vector2 tile, int seedSlotIndex, ulong gameTick, string? preferredSeedId = null)
    {
        bool allSeason = IsAllSeasonTerritory(farm);
        if (!allSeason && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!IsSafeMiniFarmTile(farm, tile, profile))
            return false;

        HoeDirt? existingDirt = null;
        bool hadGrass = false;
        if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
        {
            if (tf is HoeDirt hd)
            {
                if (!IsOwnedOrAdoptableDirt(farm, tile, hd, profile))
                    return false;
                if (hd.crop != null && !hd.crop.dead.Value)
                    return false;
                existingDirt = hd;
            }
            else if (tf is Grass)
            {
                hadGrass = true;
            }
            else
            {
                return false;
            }
        }

        // v9.3.13 Plant the seed the picker chose for this tile (trellis layout aware) while it is still owned
        string seedId;
        if (!string.IsNullOrWhiteSpace(preferredSeedId) && HasOwnedSeed(profile, preferredSeedId))
            seedId = preferredSeedId;
        else if (!TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out seedId, farm))
            return false;
        var planFarmer = owner ?? Game1.MasterPlayer ?? Game1.player;
        string resolvedSeedId = UnqualifySeedId(Crop.ResolveSeedId(seedId, farm));
        if (!GrownChildEconomyService.CanSeedMatureBeforeSeasonEnd(resolvedSeedId, Game1.currentSeason, Game1.dayOfMonth, isIndoorPot: false, farm))
            return false;
        if (!Crop.TryGetData(resolvedSeedId, out _)
            || !farm.CanPlantSeedsHere(resolvedSeedId, (int)tile.X, (int)tile.Y, isGardenPot: false, out _))
        {
            return false;
        }
        if (IsRaisedSeed(resolvedSeedId) && !IsTrellisLayoutTile(farm, tile))
            return false;

        Crop? newCrop;
        try { newCrop = new Crop(resolvedSeedId, (int)tile.X, (int)tile.Y, farm); }
        catch (Exception ex) { GrownChildDiag.Ignored("MiniFarm", ex); return false; }

        if (!TryConsumeOwnedSeed(profile, seedId))
            return false;

        if (existingDirt?.crop != null && existingDirt.crop.dead.Value)
            existingDirt.destroyCrop(showAnimation: false);
        else if (hadGrass)
            farm.terrainFeatures.Remove(tile);

        bool newlyTilled = existingDirt == null;
        HoeDirt dirt = existingDirt ?? new HoeDirt(farm.IsRainingHere() ? HoeDirt.watered : HoeDirt.dry, farm);
        dirt.Location = farm;
        dirt.Tile = tile;
        dirt.modData[MiniFarmOwnerModDataKey] = profile.ChildNpcId;
        // v9.3.13 Real owned Speed-Gro goes into the soil BEFORE the seed, so vanilla applySpeedIncreases below uses it
        if (TryApplyOwnedSpeedGro(profile, dirt, resolvedSeedId, longHorizon: allSeason))
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        GrownChildHarvestMath.TagChildCrop(newCrop, profile.ChildNpcId);
        dirt.crop = newCrop;
        if (planFarmer != null)
        {
            try { dirt.applySpeedIncreases(planFarmer); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
        }
        if (newlyTilled)
        {
            ToolAnimationService.PlayHoeSwing(farm, npc, tile.ToPoint());
            farm.terrainFeatures[tile] = dirt;
            try { dirt.updateNeighbors(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
        }

        try
        {
            farm.playSound("seeds", tile);
            // Gentle seed/soil sprinkle particle on planting
            Vector2 seedPixel = new(tile.X * 64f + 16f, tile.Y * 64f + 16f);
            farm.temporarySprites.Add(new TemporaryAnimatedSprite(12, seedPixel, Color.Tan, 6, false, 65f)
            {
                scale = 0.85f,
                layerDepth = Math.Clamp((seedPixel.Y + 32f) / 10000f, 0.001f, 0.999f)
            });
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }

        if (!_didPlantBubbleToday.Contains(profile.ChildNpcId)
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
        {
            _didPlantBubbleToday.Add(profile.ChildNpcId);
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string key = $"grown_child.minifarm.plant.v{Game1.random.Next(1, 3)}";
            string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3800);
            BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 3800, isPrioritySpeech: false);
        }

        return true;
    }

    private bool ExecuteWaterAtTile(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, Vector2 tile, ulong gameTick)
    {
        if (!farm.terrainFeatures.TryGetValue(tile, out var tf) || tf is not HoeDirt hd)
            return false;
        if (!IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
            return false;
        if (hd.crop == null || hd.crop.dead.Value || hd.state.Value != HoeDirt.dry)
            return false;

        ToolAnimationService.PlayWateringCanPour(farm, npc, tile.ToPoint());
        hd.state.Value = HoeDirt.watered;

        if (!_didWaterBubbleToday.Contains(profile.ChildNpcId)
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
        {
            _didWaterBubbleToday.Add(profile.ChildNpcId);
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string key = $"grown_child.minifarm.water.v{Game1.random.Next(1, 3)}";
            string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3800);
            BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 3800, isPrioritySpeech: false);
        }

        return true;
    }

    private bool ExecuteHarvestAtTile(
        GameLocation farm,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        Vector2 tile,
        ulong gameTick,
        bool forceGift,
        bool forceLetter,
        out List<string> harvestedEntries)
    {
        harvestedEntries = new List<string>(0);

        if (!farm.terrainFeatures.TryGetValue(tile, out var tf) || tf is not HoeDirt hd)
            return false;
        if (!IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
            return false;
        // v9.3.11 only a ready crop the child itself planted, and only with the economy on (D4)
        if (!IsChildHarvestableCrop(hd, profile.ChildNpcId))
            return false;

        try
        {
            farm.playSound("harvest", tile);
            npc.doEmote(20);
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }

        // v9.2.2 Clean zone migration: on a retired tile the crop finishes its cycle with this harvest (sale credited
        // below, 0 loss); a regrowing plant is lifted too so it never stays trapped outside the zones or at the door.
        // v9.3.11 (D7): vanilla quality / stack / extra harvest, one qid|quality entry per real unit.
        bool retiredTile = IsRetiredMiniFarmTile(farm, profile, (int)tile.X, (int)tile.Y);
        harvestedEntries = HarvestChildCropVanilla(hd, tile, profile, forceRemove: retiredTile, showAnimation: true);

        if (retiredTile)
            TryRestoreRetiredMiniFarmTile(farm, profile, tile, npc, playVisualAndAudio: true);

        bool dueForGift = forceGift || (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3;
        if (dueForGift && owner != null && harvestedEntries.Count > 0)
        {
            // The parent receives exactly 1 real unit (the main harvest, with its quality); the rest is the child's
            string giftEntry = harvestedEntries[0];
            harvestedEntries.RemoveAt(0);
            DeliverHarvestShareToParent(farm, npc, profile, owner, giftEntry, gameTick, forceLetter);
        }

        return true;
    }

    // Immediate QA helpers (strictly guarded with IsOwnedMiniFarmDirt)
    private bool TryPlantOnePlot(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick, out Vector2 plantedTile)
    {
        plantedTile = Vector2.Zero;
        if (!IsAllSeasonTerritory(farm) && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
            return false;

        var safeTiles = GetSafeMiniFarmTiles(farm, profile);
        for (int i = 0; i < safeTiles.Count; i++)
        {
            Vector2 tile = safeTiles[i];
            if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf is HoeDirt hd)
            {
                if (!IsOwnedOrAdoptableDirt(farm, tile, hd, profile))
                    continue;
                if (hd.crop != null && !hd.crop.dead.Value)
                    continue;
            }

            PositionNpcNearTile(npc, farm, tile);
            if (ExecutePlantAtTile(farm, npc, profile, owner, tile, i, gameTick))
            {
                plantedTile = tile;
                return true;
            }
        }
        return false;
    }

    private bool TryWaterOnePlot(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick, out Vector2 wateredTile)
    {
        wateredTile = Vector2.Zero;
        foreach (var (tile, hd) in GetOwnedMiniFarmPlots(farm, profile.ChildNpcId))
        {
            if (!IsOwnedMiniFarmDirt(hd, profile.ChildNpcId) || hd.crop == null || hd.crop.dead.Value || hd.state.Value != HoeDirt.dry)
                continue;
            PositionNpcNearTile(npc, farm, tile);
            if (ExecuteWaterAtTile(farm, npc, profile, owner, tile, gameTick))
            {
                wateredTile = tile;
                return true;
            }
        }
        return false;
    }

    private bool TryHarvestOnePlot(
        GameLocation farm,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ulong gameTick,
        bool forceGift,
        bool forceLetter,
        out string harvestedItemId)
    {
        harvestedItemId = string.Empty;
        foreach (var (tile, hd) in GetOwnedMiniFarmPlots(farm, profile.ChildNpcId))
        {
            if (!IsOwnedMiniFarmDirt(hd, profile.ChildNpcId) || !IsChildHarvestableCrop(hd, profile.ChildNpcId))
                continue;

            string rawHarvestId = hd.crop?.indexOfHarvest.Value ?? string.Empty;
            harvestedItemId = ItemRegistry.QualifyItemId(rawHarvestId) ?? rawHarvestId;
            PositionNpcNearTile(npc, farm, tile);
            if (ExecuteHarvestAtTile(farm, npc, profile, owner, tile, gameTick, forceGift, forceLetter, out var entries))
            {
                if (entries.Count > 0)
                    GrownChildEconomyService.Instance.RecordBatchHarvestSale(farm, npc, profile, owner, entries, gameTick);
                return true;
            }
        }
        return false;
    }

    private void DeliverHarvestShareToParent(
        GameLocation currentLoc,
        NPC npc,
        GrownChildProfile profile,
        Farmer owner,
        string qualifiedCropId,
        ulong gameTick,
        bool forceLetter)
    {
        profile.LastHarvestGiftTotalDay = Game1.Date.TotalDays;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        // v9.3.11 (D7): the gift is the real harvested unit with its real quality ("qid|quality")
        GrownChildHarvestMath.TryParseEntry(qualifiedCropId, out string giftQid, out int giftQuality);
        if (string.IsNullOrWhiteSpace(giftQid))
            return;
        qualifiedCropId = giftQid;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        Item? sampleItem = ItemRegistry.Create(qualifiedCropId, 1, giftQuality, allowNull: true);
        string cropName = sampleItem?.DisplayName ?? qualifiedCropId;

        bool ownerStandingClose = !forceLetter
            && owner.currentLocation != null
            && ReferenceEquals(owner.currentLocation, npc.currentLocation)
            && Vector2.Distance(owner.Tile, npc.Tile) <= 5f;

        if (ownerStandingClose && sampleItem != null)
        {
            bool delivered = false;
            if (owner.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
            {
                delivered = owner.addItemToInventoryBool(sampleItem, makeActiveObject: false);
            }
            else if (ModEntry.MultiplayerSync != null && Game1.getOnlineFarmers().Any(f => f.UniqueMultiplayerID == owner.UniqueMultiplayerID))
            {
                ModEntry.MultiplayerSync.SendGathered(owner.UniqueMultiplayerID, sampleItem, npc.Name);
                delivered = true;
            }

            if (delivered)
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                string line = I18n.Get("grown_child.minifarm.harvest_hand", new
                {
                    parentTitle,
                    childName = profile.DisplayName,
                    cropName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);
                BubbleBreathingDirector.Instance.RecordSpeech(currentLoc, npc, gameTick, 4500, isPrioritySpeech: true);
                return;
            }
        }

        QueueHarvestShareLetter(profile, owner, qualifiedCropId, cropName);
    }

    // Immediate QA helper for `vb_gc_minifarm help`
    private int PerformParentFarmHelp(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick, bool forceForQa)
    {
        if (farm == null || npc == null || profile == null)
            return 0;

        Point anchor = farm is Farm mainFarm
            ? GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, owner, npc)
            : GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        bool farmProtectionOn = FarmTaskHelper.IsFarmProtectionActive(farm);
        int actionsDone = 0;

        if (!farm.IsRainingHere())
        {
            var dryPlayerCrops = farm.terrainFeatures.Pairs
                .Where(kv => kv.Value is HoeDirt hd
                    && hd.crop != null
                    && !hd.crop.dead.Value
                    && hd.state.Value == HoeDirt.dry
                    && !hd.modData.ContainsKey(MiniFarmOwnerModDataKey)
                    && Vector2.Distance(kv.Key, anchor.ToVector2()) <= 18f)
                .OrderBy(kv => Vector2.Distance(kv.Key, npc.Tile))
                .Take(6)
                .ToList();

            foreach (var (tile, tf) in dryPlayerCrops)
            {
                if (tf is HoeDirt hd)
                {
                    if (farm.objects.TryGetValue(tile, out var obj) && FarmTaskHelper.IsProtectedPlayerObject(obj))
                        continue;
                    if (farmProtectionOn && farm.objects.ContainsKey(tile))
                        continue;

                    if (actionsDone == 0)
                        PositionNpcNearTile(npc, farm, tile);
                    npc.faceGeneralDirection(new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f));
                    ToolAnimationService.PlayWateringCanPour(farm, npc, tile.ToPoint());
                    hd.state.Value = HoeDirt.watered;
                    actionsDone++;
                }
            }
        }

        if (farm.animals != null)
        {
            var unpetted = farm.animals.Values
                .Where(a => a != null && !a.wasPet.Value && Vector2.Distance(a.Tile, anchor.ToVector2()) <= 20f)
                .OrderBy(a => GrownChildRanchService.IsOwnedChildAnimal(a, profile.ChildNpcId) ? 1 : 0)
                .ThenBy(a => Vector2.Distance(a.Tile, npc.Tile))
                .Take(3)
                .ToList();

            foreach (var animal in unpetted)
            {
                if (actionsDone == 0)
                    PositionNpcNearTile(npc, farm, animal.Tile);
                animal.wasPet.Value = true;
                animal.happiness.Value = (byte)Math.Min(255, animal.happiness.Value + 32);
                animal.friendshipTowardFarmer.Value = Math.Min(1000, animal.friendshipTowardFarmer.Value + 15);
                animal.doEmote(20);
                actionsDone++;
            }
        }

        profile.LastFarmHelpTotalDay = Game1.Date.TotalDays;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        if (actionsDone > 0 || forceForQa)
        {
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string key = $"grown_child.farmhelp.v{Game1.random.Next(1, 3)}";
            string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
            npc.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);
            BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4500, isPrioritySpeech: false);
        }

        return actionsDone;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Status Inspection & Full QA Suite (vb_gc_minifarm <subcommand>)
    // ─────────────────────────────────────────────────────────────────────────
}
