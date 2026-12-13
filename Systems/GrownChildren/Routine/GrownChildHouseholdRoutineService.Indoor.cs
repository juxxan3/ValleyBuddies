using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Config;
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

        // Still actively walking to current indoor spot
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
            bool started = NpcActionExecutor.TryStartPathTo(npc, homeLoc, destTile, allowWarpExit: false);
            if (!started)
            {
                // v8.9.6 FarmHouse1 cross-room A* fallback (reliably navigates the (18..19,9) dividing doorway between living room & bedroom!)
                var indoorPath = ComputeFullMapAStarPath(homeLoc, npc.TilePoint, destTile, npc, maxExpansions: 2500);
                if (indoorPath != null && indoorPath.Count > 1)
                {
                    var stack = new Stack<Point>(indoorPath.Count - 1);
                    for (int i = indoorPath.Count - 1; i >= 1; i--)
                        stack.Push(indoorPath[i]);
                    npc.Halt();
                    npc.controller = new StardewValley.Pathfinding.PathFindController(stack, homeLoc, npc, destTile)
                    {
                        nonDestructivePathing = true
                    };
                    started = true;
                }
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
    private void TickYear1FarmYardStroll(Farm farm, NPC npc, GrownChildProfile profile, ulong gameTick)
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
        Point anchor = GetSafeFarmHouseFrontGroundTile(farm, owner, npc, profile.SlotIndex);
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
            if (NpcActionExecutor.TryStartPathTo(npc, farm, chosen, allowWarpExit: false))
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

        bool IsAllowed(Point p)
        {
            if (p.X < 1 || p.Y < 2 || p.X >= mapW - 1 || p.Y >= mapH - 1)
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

        // 2. Also sample open floor spots so empty rooms still feel lively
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

        if (!_sentToBedTonight.Contains(profile.ChildNpcId))
        {
            Point standTile = homeLoc is FarmHouse fh
                ? NpcActionExecutor.FindBestWalkableIndoorStandTile(fh, bedSpot, maxRadius: 2)
                : NpcActionExecutor.GetAdjacentWalkableTile(homeLoc, bedSpot, npc.TilePoint, npc);

            float dist = Vector2.Distance(npc.Tile, bedSpot.ToVector2());
            if (dist <= 2.3f || npc.TilePoint == standTile)
            {
                _sentToBedTonight.Add(profile.ChildNpcId);
                npc.controller = null;
                npc.Halt();
                if (allowDoubleInOwnCottage && chosenBed.bedType == BedFurniture.BedType.Double && homeLoc.isTileOnMap(bedSpot.ToVector2()))
                {
                    // Left side of Double bed for the married child; right side (bedSpot.X + 1) reserved for their partner
                    npc.setTileLocation(bedSpot.ToVector2());
                }
                npc.faceDirection(2);
                npc.doEmote(24);
                _lastSleepEmoteTick[profile.ChildNpcId] = gameTick;
            }
            else if (npc.controller == null)
            {
                bool started = NpcActionExecutor.TryStartPathTo(npc, homeLoc, standTile, allowWarpExit: false);
                if (!started)
                {
                    // FarmHouse1 cross-room A* fallback (reliably navigates the (18..19,9) dividing doorway to bedroom!)
                    var bedPath = ComputeFullMapAStarPath(homeLoc, npc.TilePoint, standTile, npc, maxExpansions: 2500);
                    if (bedPath != null && bedPath.Count > 1)
                    {
                        var stack = new Stack<Point>(bedPath.Count - 1);
                        for (int i = bedPath.Count - 1; i >= 1; i--)
                            stack.Push(bedPath[i]);
                        npc.Halt();
                        npc.controller = new StardewValley.Pathfinding.PathFindController(stack, homeLoc, npc, standTile)
                        {
                            nonDestructivePathing = true
                        };
                        started = true;
                    }
                }

                if (!started)
                {
                    _sentToBedTonight.Add(profile.ChildNpcId);
                    npc.Halt();
                    if (allowDoubleInOwnCottage && chosenBed.bedType == BedFurniture.BedType.Double && homeLoc.isTileOnMap(bedSpot.ToVector2()))
                    {
                        npc.setTileLocation(bedSpot.ToVector2());
                    }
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
}
