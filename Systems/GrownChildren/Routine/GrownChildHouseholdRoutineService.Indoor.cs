using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildHouseholdRoutineService
{
    private static Point FindTvWatchTile(GameLocation? homeLoc, Point fallback)
    {
        if (homeLoc is DecoratableLocation decor && decor.furniture != null)
        {
            foreach (var f in decor.furniture)
            {
                if (f is TV)
                {
                    Point tvTile = f.TileLocation.ToPoint();
                    int h = Math.Max(1, f.getTilesHigh());
                    Point front = new(tvTile.X, tvTile.Y + h);
                    if (IsStaticPassable(homeLoc, front, null))
                        return front;
                    Point front2 = new(tvTile.X, tvTile.Y + h + 1);
                    if (IsStaticPassable(homeLoc, front2, null))
                        return front2;
                }
            }
        }
        return fallback;
    }

    /// <summary>
    /// Natural indoor stroll shared by grown children (FarmHouse/Cabin/Cottage) and their married partner (Big Cottage):
    /// every 6-9s (360-540 ticks), picks a distinct walkable tile near furniture/window/open floor (strictly avoiding
    /// FarmHouse kitchenSpot 06:00-08:30 and exit door tiles), walks physically there, turns to look, and occasionally emotes.
    /// </summary>
    public void TickIndoorLivingWanderForNpc(NPC npc, GameLocation homeLoc, string trackerKey, ulong gameTick)
    {
        if (npc == null || homeLoc == null || string.IsNullOrWhiteSpace(trackerKey))
            return;
        if (npc.isSleeping.Value || Game1.timeOfDay >= 2120)
            return;
        if (Game1.dialogueUp && Game1.currentSpeaker == npc)
            return;
        if (GrownChildControlArbiter.IsYieldedToHigherPriority(trackerKey, ChildControlOwner.HouseholdRoutine))
            return;

        if (!_indoorWanderStates.TryGetValue(trackerKey, out var state))
        {
            state = new IndoorWanderState
            {
                TargetTile = Point.Zero,
                TargetFacing = 2,
                NextMoveTick = gameTick + (ulong)Game1.random.Next(120, 240),
                ArrivedEmoted = true
            };
            _indoorWanderStates[trackerKey] = state;
            return;
        }

        // Evaluate watchdog while walking OR when controller dropped before reaching TargetTile (> 1.5 tiles away)
        bool activeUnfinishedWalk = !state.ArrivedEmoted
            && state.TargetTile != Point.Zero
            && Vector2.Distance(npc.Tile, state.TargetTile.ToVector2()) > 1.5f;
        if ((npc.controller != null && state.TargetTile != Point.Zero) || activeUnfinishedWalk)
        {
            GrownChildNavigationService.Instance.TickNavigationWatchdog(
                npc,
                homeLoc,
                state.TargetTile,
                gameTick,
                isIntermediateLeg: false,
                maxExpansions: 2500);
            if (npc.controller != null)
                return;
            if (activeUnfinishedWalk && gameTick < state.NextMoveTick)
                return;
            if (activeUnfinishedWalk)
                GrownChildNavigationService.Instance.ClearWatch(npc.Name, npc);
        }

        if (npc.controller != null)
            return;

        // Just arrived at target spot -> turn toward furniture/window & occasional cozy emote
        if (!state.ArrivedEmoted && state.TargetTile != Point.Zero)
        {
            state.ArrivedEmoted = true;
            npc.faceDirection(Math.Clamp(state.TargetFacing, 0, 3));
            if (Game1.random.NextDouble() < 0.42)
            {
                npc.doEmote(Game1.random.NextDouble() < 0.62 ? 32 : 56);
            }
            state.NextMoveTick = gameTick + (ulong)Game1.random.Next(360, 541);
            return;
        }

        if (gameTick < state.NextMoveTick)
            return;

        if (TryPickIndoorWanderDestination(homeLoc, npc, out Point destTile, out int destFacing))
        {
            // v9.4.0 Unified viewport-free indoor navigation (aligned stack + dynamic entity avoidance + watchdog, preserving SacredTiles v9.4.0)
            bool started = GrownChildNavigationService.Instance.TryAssignPath(
                npc,
                homeLoc,
                destTile,
                avoidOccupiedTiles: true,
                maxExpansions: 2500);
            if (!started)
            {
                started = GrownChildNavigationService.Instance.TryAssignPath(
                    npc,
                    homeLoc,
                    destTile,
                    avoidOccupiedTiles: false,
                    maxExpansions: 2500);
            }

            if (started)
            {
                state.TargetTile = destTile;
                state.TargetFacing = destFacing;
                state.ArrivedEmoted = false;
                state.NextMoveTick = gameTick + (ulong)Game1.random.Next(300, 481);
                return;
            }
        }

        state.NextMoveTick = gameTick + 240UL;
    }

    /// <summary>
    /// Gentle Year-1 front-yard stroll on Farm (09:00-14:30) whenever there are no pending dry crops/unpetted animals:
    /// every 7-10s (420-600 ticks), picks a walkable yard tile 3-6 tiles around parent's porch or near crops/animals,
    /// walks smoothly there, looks around, and occasionally shows a cheerful emote (32/20).
    /// </summary>
    private void TickYear1FarmYardStroll(GameLocation farm, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (npc == null || farm == null || profile == null)
            return;
        if (npc.isSleeping.Value || (Game1.dialogueUp && Game1.currentSpeaker == npc))
            return;
        if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.HouseholdRoutine))
            return;

        if (!_year1YardStrollStates.TryGetValue(profile.ChildNpcId, out var state))
        {
            state = new IndoorWanderState
            {
                TargetTile = Point.Zero,
                TargetFacing = 2,
                NextMoveTick = gameTick + (ulong)Game1.random.Next(240, 420),
                ArrivedEmoted = true
            };
            _year1YardStrollStates[profile.ChildNpcId] = state;
            return;
        }

        bool activeUnfinishedStroll = !state.ArrivedEmoted
            && state.TargetTile != Point.Zero
            && Vector2.Distance(npc.Tile, state.TargetTile.ToVector2()) > 1.5f;
        if ((npc.controller != null && state.TargetTile != Point.Zero) || activeUnfinishedStroll)
        {
            GrownChildNavigationService.Instance.TickNavigationWatchdog(
                npc,
                farm,
                state.TargetTile,
                gameTick,
                isIntermediateLeg: false,
                profile: profile);
            if (npc.controller != null)
                return;
            if (activeUnfinishedStroll && gameTick < state.NextMoveTick)
                return;
            if (activeUnfinishedStroll)
                GrownChildNavigationService.Instance.ClearWatch(npc.Name, npc);
        }

        if (npc.controller != null)
            return;

        if (!state.ArrivedEmoted && state.TargetTile != Point.Zero)
        {
            state.ArrivedEmoted = true;
            npc.faceDirection(Math.Clamp(state.TargetFacing, 0, 3));
            if (Game1.random.NextDouble() < 0.45)
            {
                npc.doEmote(Game1.random.NextDouble() < 0.55 ? 32 : 20);
            }
            state.NextMoveTick = gameTick + (ulong)Game1.random.Next(420, 601);
            return;
        }

        if (gameTick < state.NextMoveTick)
            return;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        Point anchor;
        if (profile.IsIndependent)
        {
            if (!TryResolveOwnYardAnchor(profile, npc, out anchor))
            {
                state.NextMoveTick = gameTick + 360UL;
                return;
            }
        }
        else if (farm is Farm mainFarm)
        {
            anchor = GetSafeFarmHouseFrontGroundTile(mainFarm, owner, npc, profile.SlotIndex);
        }
        else
        {
            return;
        }
        Point chosen = Point.Zero;
        int facing = 2;

        // Try up to 12 gentle candidate tiles 3-6 tiles around parent's front yard (near crops/animals)
        for (int attempt = 0; attempt < 12; attempt++)
        {
            int ox = Game1.random.Next(-6, 7);
            int oy = Game1.random.Next(0, 7);
            Point cand = new(anchor.X + ox, anchor.Y + oy);
            float distFromNow = Vector2.Distance(npc.Tile, cand.ToVector2());
            if (distFromNow < 2.8f || distFromNow > 7.5f)
                continue;
            if (!NpcActionExecutor.IsTileWalkable(farm, cand, npc, ignoreDynamicCharacters: true, allowWarpTile: false))
                continue;

            chosen = cand;
            facing = Game1.random.Next(0, 4);
            break;
        }

        if (chosen != Point.Zero)
        {
            if (GrownChildNavigationService.Instance.TryAssignPath(npc, farm, chosen, avoidOccupiedTiles: true, maxExpansions: 4500))
            {
                state.TargetTile = chosen;
                state.TargetFacing = facing;
                state.ArrivedEmoted = false;
                state.NextMoveTick = gameTick + (ulong)Game1.random.Next(420, 601);
                return;
            }
        }

        state.NextMoveTick = gameTick + 360UL;
    }

    /// <summary>
    /// v9.4.1 Anchor of the own-yard stroll of an independent child: the cottage porch or the coop / barn door, whichever is closer.
    /// False while the child carries something to sell, has an errand, or their scheduled stop is not their own yard on the map they stand on.
    /// </summary>
    private bool TryResolveOwnYardAnchor(GrownChildProfile profile, NPC npc, out Point anchor)
    {
        anchor = Point.Zero;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            || (profile.FishBasketIds?.Count ?? 0) > 0
            || (profile.HarvestBasketIds?.Count ?? 0) > 0
            || (profile.ForageBasketIds?.Count ?? 0) > 0)
            return false;

        var stop = ResolveScheduledStop(profile, Game1.timeOfDay);
        if (!string.Equals(stop.LocationName, npc.currentLocation?.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
            || stop.ActivityTag is not ("cottage_porch" or "ranch_morning" or "minifarm_morning" or "fisher_bin_return"))
            return false;

        Point porch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, npc.currentLocation)
            ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
            : stop.TargetTile;
        Point work = profile.IsRancher ? GrownChildRanchService.GetRanchAnchorTile(profile) : stop.TargetTile;
        bool isNearWork = work != Point.Zero
            && Vector2.Distance(npc.Tile, work.ToVector2()) < Vector2.Distance(npc.Tile, porch.ToVector2());
        anchor = isNearWork ? work : porch;
        return anchor != Point.Zero && Vector2.Distance(npc.Tile, anchor.ToVector2()) <= 12f;
    }

    private static bool TryPickIndoorWanderDestination(GameLocation homeLoc, NPC npc, out Point destTile, out int facingDir)
    {
        destTile = Point.Zero;
        facingDir = 2;

        int mapW = homeLoc.map?.Layers?.Count > 0 ? homeLoc.map.Layers[0].LayerWidth : 15;
        int mapH = homeLoc.map?.Layers?.Count > 0 ? homeLoc.map.Layers[0].LayerHeight : 13;

        Point exitTile = FindIndoorExitTile(homeLoc);
        Point kitchenSpot = Point.Zero;
        bool protectKitchen = false;
        if (homeLoc is FarmHouse fh && Game1.timeOfDay >= 600 && Game1.timeOfDay <= 830)
        {
            kitchenSpot = fh.getKitchenStandingSpot();
            protectKitchen = true;
        }

        // v9.3.3 Door-connected indoor BFS floor set (excludes black void Back.Tiles == null, furniture, warps, and isolated rooms)
        var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(homeLoc);

        bool IsAllowed(Point p)
        {
            if (p.X < 1 || p.Y < 2 || p.X >= mapW - 1 || p.Y >= mapH - 1)
                return false;
            if (indoorReach.Count > 0 && !indoorReach.Contains(p))
                return false;
            if (Vector2.Distance(p.ToVector2(), npc.Tile) < 2.0f || Vector2.Distance(p.ToVector2(), npc.Tile) > 14f)
                return false;
            if (exitTile != Point.Zero && Vector2.Distance(p.ToVector2(), exitTile.ToVector2()) <= 1.6f)
                return false;
            if (protectKitchen && kitchenSpot != Point.Zero && Vector2.Distance(p.ToVector2(), kitchenSpot.ToVector2()) <= 2.2f)
                return false;
            return NpcActionExecutor.IsTileWalkable(homeLoc, p, npc, ignoreDynamicCharacters: false, allowWarpTile: false);
        }

        var candidates = new List<(Point Tile, int Facing)>(16);

        // 1. Prefer points right in front of interesting furniture (TV gets extra weight on rainy/winter days & evenings!)
        if (homeLoc is DecoratableLocation decor && decor.furniture != null)
        {
            bool cozyTvWeather = Game1.isRaining || Game1.isLightning
                || string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase)
                || Game1.timeOfDay >= 1700;

            foreach (var f in decor.furniture)
            {
                if (f == null || f is BedFurniture) continue;
                int fType = f.furniture_type.Value;
                if (fType == Furniture.rug) continue;

                Point fTile = f.TileLocation.ToPoint();
                Point front = new(fTile.X, fTile.Y + Math.Max(1, f.getTilesHigh()));
                Point left = new(fTile.X - 1, fTile.Y);
                Point right = new(fTile.X + Math.Max(1, f.getTilesWide()), fTile.Y);

                if (f is TV && IsAllowed(front))
                {
                    candidates.Add((front, 0));
                    if (cozyTvWeather)
                    {
                        candidates.Add((front, 0));
                        candidates.Add((front, 0));
                    }
                    continue;
                }

                if (IsAllowed(front)) candidates.Add((front, 0));
                if (IsAllowed(left)) candidates.Add((left, 1));
                if (IsAllowed(right)) candidates.Add((right, 3));
            }
        }

        // 2. Also sample open floor spots so empty rooms still feel lively (directly from indoor BFS when available)
        if (indoorReach.Count > 0)
        {
            int added = 0;
            int step = Math.Max(1, indoorReach.Count / 24);
            int idx = 0;
            int offset = Game1.random.Next(step);
            foreach (Point p in indoorReach)
            {
                if (idx++ % step != offset)
                    continue;
                if (IsAllowed(p))
                {
                    candidates.Add((p, Game1.random.Next(0, 4)));
                    if (++added >= 18)
                        break;
                }
            }
        }
        else
        {
            for (int attempt = 0; attempt < 24; attempt++)
            {
                int rx = Game1.random.Next(2, Math.Max(3, mapW - 2));
                int ry = Game1.random.Next(3, Math.Max(4, mapH - 2));
                Point p = new(rx, ry);
                if (IsAllowed(p))
                {
                    candidates.Add((p, Game1.random.Next(0, 4)));
                    if (candidates.Count >= 18)
                        break;
                }
            }
        }

        if (candidates.Count == 0)
            return false;

        var chosen = candidates[Game1.random.Next(candidates.Count)];
        destTile = chosen.Tile;
        facingDir = chosen.Facing;
        return true;
    }

    private void TryGreetParentAtHome(NPC npc, GrownChildProfile profile, Farmer owner, GameLocation homeLoc, ulong gameTick)
    {
        bool isMorning = Game1.timeOfDay < 1200;
        bool isEvening = Game1.timeOfDay >= 1700 && Game1.timeOfDay < 2130;
        if (!isMorning && !isEvening)
            return;

        var tracker = isMorning ? _didMorningGreetingToday : _didEveningGreetingToday;
        if (tracker.Contains(profile.ChildNpcId))
            return;

        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(homeLoc, npc, gameTick))
            return;

        tracker.Add(profile.ChildNpcId);
        npc.faceGeneralDirection(owner.Position);
        npc.doEmote(isMorning ? 32 : 20);

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string key = isMorning
            ? $"grown_child.home.morning.v{Game1.random.Next(1, 4)}"
            : $"grown_child.home.evening.v{Game1.random.Next(1, 4)}";

        string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
        BubbleBreathingDirector.Instance.RecordSpeech(homeLoc, npc, gameTick, 4000, isPrioritySpeech: false);
    }

    private void TickBedtimeRest(NPC npc, GrownChildProfile profile, DecoratableLocation homeLoc, ulong gameTick)
    {
        // Allow BedType.Double ONLY inside the married child's own cottage; NEVER in player's FarmHouse/Cabin!
        bool allowDoubleInOwnCottage = profile.IsMarried
            && GrownChildRegistryService.Instance.IsChildCottageLocation(homeLoc);

        var validBeds = homeLoc.furniture
            .OfType<BedFurniture>()
            .Where(b => b != null && (b.bedType == BedFurniture.BedType.Single
                || b.bedType == BedFurniture.BedType.Child
                || (allowDoubleInOwnCottage && b.bedType == BedFurniture.BedType.Double)))
            .OrderByDescending(b => allowDoubleInOwnCottage && b.bedType == BedFurniture.BedType.Double ? 1 : 0)
            .ThenBy(b => b.TileLocation.X)
            .ThenBy(b => b.TileLocation.Y)
            .ToList();

        if (validBeds.Count == 0)
        {
            if (!_lastSleepEmoteTick.TryGetValue(profile.ChildNpcId, out ulong lastT) || gameTick >= lastT + 300UL)
            {
                _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
                npc.Halt();
                npc.doEmote(24);
            }
            return;
        }

        var chosenBed = allowDoubleInOwnCottage && validBeds[0].bedType == BedFurniture.BedType.Double
            ? validBeds[0]
            : validBeds[profile.SlotIndex % validBeds.Count];
        Point bedSpot = chosenBed.GetBedSpot();
        var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(homeLoc);

        if (!_sentToBedTonight.Contains(profile.ChildNpcId))
        {
            // v9.5.0 (M-05): an active walk onto the mattress finishes (or fails safely) before anything else runs
            var entryStatus = GrownChildBedEntryHelper.Tick(npc, gameTick);
            if (entryStatus == GrownChildBedEntryHelper.BedEntryStatus.InProgress)
                return;
            if (entryStatus != GrownChildBedEntryHelper.BedEntryStatus.None)
            {
                MarkChildRestingForNight(npc, profile, gameTick);
                return;
            }

            // v9.5.0 (M-05): only inside the child's own cottage (never the player's FarmHouse/Cabin bed); a double bed
            // gives the child the LEFT column so the partner takes the RIGHT one.
            bool ownCottage = GrownChildRegistryService.Instance.IsChildCottageLocation(homeLoc);
            Point bedEntryTile = Point.Zero;
            Point inBedTile = Point.Zero;
            if (ownCottage)
            {
                int side = chosenBed.bedType == BedFurniture.BedType.Double
                    ? GrownChildBedEntryHelper.SideLeft
                    : GrownChildBedEntryHelper.SideAuto;
                if (!GrownChildBedEntryHelper.TryResolveBedEntry(homeLoc, chosenBed, side, indoorReach, npc, out bedEntryTile, out inBedTile))
                {
                    bedEntryTile = Point.Zero;
                    inBedTile = Point.Zero;
                }
            }

            if (bedEntryTile != Point.Zero)
            {
                if (npc.TilePoint == bedEntryTile)
                {
                    if (GrownChildBedEntryHelper.TryBeginWalkIntoBed(npc, homeLoc, bedEntryTile, inBedTile, gameTick))
                        return;
                    MarkChildRestingForNight(npc, profile, gameTick);
                    return;
                }

                var entryNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(
                    npc,
                    homeLoc,
                    bedEntryTile,
                    gameTick,
                    isIntermediateLeg: false,
                    profile: profile,
                    maxExpansions: 2500);
                if (entryNav == NavigationWatchdogAction.AbortOrAdvanceLeg)
                {
                    MarkChildRestingForNight(npc, profile, gameTick);
                    return;
                }
                if (npc.controller == null
                    && !GrownChildNavigationService.Instance.TryAssignPath(npc, homeLoc, bedEntryTile, avoidOccupiedTiles: true, maxExpansions: 2500, preserveWatchProgress: true)
                    && !GrownChildNavigationService.Instance.TryAssignPath(npc, homeLoc, bedEntryTile, avoidOccupiedTiles: false, maxExpansions: 2500, preserveWatchProgress: true))
                {
                    // Entry tile unreachable right now: rest beside the bed exactly like before (ZERO teleport)
                    MarkChildRestingForNight(npc, profile, gameTick);
                }
                return;
            }

            Point standTile = homeLoc is FarmHouse fh
                ? NpcActionExecutor.FindBestWalkableIndoorStandTile(fh, bedSpot, maxRadius: 2)
                : (indoorReach.Count > 0
                    ? GrownChildTerritoryHelper.FindNearestValidIndoorTile(homeLoc, bedSpot)
                    : NpcActionExecutor.GetAdjacentWalkableTile(homeLoc, bedSpot, npc.TilePoint, npc));
            if (indoorReach.Count > 0 && (standTile == Point.Zero || !indoorReach.Contains(standTile)))
                standTile = GrownChildTerritoryHelper.FindNearestValidIndoorTile(homeLoc, bedSpot);

            Point walkTarget = standTile != Point.Zero ? standTile : bedSpot;
            float distToTarget = Vector2.Distance(npc.Tile, walkTarget.ToVector2());
            if (distToTarget <= 1.25f || (standTile != Point.Zero && npc.TilePoint == standTile))
            {
                _sentToBedTonight.Add(profile.ChildNpcId);
                GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                npc.controller = null;
                npc.Halt();
                npc.faceDirection(2);
                npc.doEmote(24);
                _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
                return;
            }

            var navAction = GrownChildNavigationService.Instance.TickNavigationWatchdog(
                npc,
                homeLoc,
                walkTarget,
                gameTick,
                isIntermediateLeg: false,
                profile: profile,
                maxExpansions: 2500);

            if (navAction == NavigationWatchdogAction.AbortOrAdvanceLeg)
            {
                // Bed genuinely unreachable (e.g., player blocked bedroom with furniture): rest cleanly in place without teleporting
                _sentToBedTonight.Add(profile.ChildNpcId);
                GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                npc.controller = null;
                npc.Halt();
                npc.faceDirection(2);
                npc.doEmote(24);
                _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
                return;
            }

            if (npc.controller == null)
            {
                bool started = walkTarget != Point.Zero
                    && (GrownChildNavigationService.Instance.TryAssignPath(npc, homeLoc, walkTarget, avoidOccupiedTiles: true, maxExpansions: 2500, preserveWatchProgress: true)
                        || GrownChildNavigationService.Instance.TryAssignPath(npc, homeLoc, walkTarget, avoidOccupiedTiles: false, maxExpansions: 2500, preserveWatchProgress: true));
                if (!started)
                {
                    // No walkable path to the bed -> rest cleanly right where the child stands (ZERO setTileLocation / ZERO teleport)
                    _sentToBedTonight.Add(profile.ChildNpcId);
                    GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                    npc.controller = null;
                    npc.Halt();
                    npc.faceDirection(2);
                    npc.doEmote(24);
                    _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
                }
            }
        }
        else
        {
            if (!_lastSleepEmoteTick.TryGetValue(profile.ChildNpcId, out ulong lastT) || gameTick >= lastT + 360UL)
            {
                _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
                npc.controller = null;
                npc.Halt();
                npc.doEmote(24);
            }
        }
    }

    /// <summary>v9.5.0 (M-05): common "rest for the night where the child stands" ending (ZERO teleport).</summary>
    private void MarkChildRestingForNight(NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        _sentToBedTonight.Add(profile.ChildNpcId);
        GrownChildBedEntryHelper.Clear(npc.Name);
        GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
        npc.controller = null;
        npc.Halt();
        npc.faceDirection(2);
        npc.doEmote(24);
        _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
    }
}
