using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildHouseholdRoutineService
{
    private const float SocialStrollMaxDetectRadiusTiles = 36f;
    private const float SocialStrollArriveRadiusTiles = 2.6f;
    private const float SocialStrollPartnerLeftRadiusTiles = 5.0f;
    private const float SocialStrollReplanMoveThresholdTiles = 3.5f;
    private const ulong SocialStrollMinReplanIntervalTicks = 45UL;
    private const int SocialStrollMaxStuckTicks = 240;
    private const ulong SocialStrollWalkTimeoutTicks = 540UL;
    private const ulong SocialStrollScenicWalkTimeoutTicks = 420UL;
    private const ulong SocialStrollScenicRescanTicks = 120UL;
    private const int SocialStrollAStarMaxExpansions = 4000;
    private const float SocialStrollVisiblePlayerRadiusTiles = 22f;

    private sealed class SocialStrollState
    {
        public string LocationName { get; set; } = string.Empty;
        public string TargetNpcName { get; set; } = string.Empty;
        public Point LastRoutedTargetTile { get; set; } = Point.Zero;
        public Point ScenicGoalTile { get; set; } = Point.Zero;
        public HashSet<string> VisitedNpcNamesToday { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string LastVisitedNpcName { get; set; } = string.Empty;
        public ulong ChatStartedTick { get; set; }
        public ulong LingerUntilTick { get; set; }
        public ulong NextPickTick { get; set; }
        public ulong LastReplanTick { get; set; }
        public ulong NextScenicRescanTick { get; set; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong WalkStartedTick { get; set; }
        public bool HasGreetedCurrentTarget { get; set; }
    }

    private readonly Dictionary<string, SocialStrollState> _socialStrollStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastStrollChatVariantByChild = new(StringComparer.OrdinalIgnoreCase);

    private static bool IsValleySocialStrollMap(string? mapName)
    {
        return mapName is "Town" or "Beach" or "Forest" or "Mountain";
    }

    private bool HasActiveSocialStrollInMap(string? childNpcId, string? locationName)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(locationName))
            return false;
        if (!IsValleySocialStrollMap(locationName))
            return false;
        if (!_socialStrollStates.TryGetValue(childNpcId, out var state))
            return false;
        if (!string.Equals(state.LocationName, locationName, StringComparison.OrdinalIgnoreCase))
            return false;
        return !string.IsNullOrWhiteSpace(state.TargetNpcName)
            || state.ScenicGoalTile != Point.Zero
            || state.LingerUntilTick > 0UL;
    }

    /// <summary>
    /// v8.3.0 Dynamic NPC-to-NPC Valley Social Stroll engine (Host-only, every 15 ticks, 0 Game1.ticks, 0 Game1.viewport):
    /// While free on Town, Beach, Forest, or Mountain, grown children actively seek nearby outdoor villagers,
    /// walk to them naturally (speed = 2), share a conversation, and smoothly rotate to another villager
    /// once the neighbor leaves or after ~16-24 seconds (with a gentle scenic stroll fallback if nobody is outside).
    /// Immediately yields whenever GrownChildControlArbiter reports any higher-priority owner.
    /// </summary>
    private void TickValleySocialStroll(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.eventUp || Game1.paused)
            return;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return;

        var profiles = reg.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            string childId = profile.ChildNpcId;

            if (Game1.timeOfDay >= 2040)
            {
                _socialStrollStates.Remove(childId);
                continue;
            }

            var npc = Game1.getCharacterFromName(childId, mustBeVillager: false);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            {
                _socialStrollStates.Remove(childId);
                continue;
            }

            var loc = npc.currentLocation;
            string locName = loc.NameOrUniqueName ?? string.Empty;
            if (!IsValleySocialStrollMap(locName))
            {
                _socialStrollStates.Remove(childId);
                continue;
            }

            // Strict single-arbiter yield: NEVER fight Forage(60), MultiMapJourney(50), SiblingPlay(70), Approach(90), Companion(100), etc.!
            // Also yield during an independent Fisher's active fishing shift (07:30-14:30) while their basket still has room,
            // so SocialStroll never pulls them off the pier during the brief 2-3s breather between casts!
            bool inActiveFishingShift = profile.IsIndependent
                && profile.IsFisher
                && GrownChildFisherService.IsFishingMap(locName)
                && Game1.timeOfDay >= 730 && Game1.timeOfDay <= 1430
                && !Game1.isLightning
                && !GrownChildFisherService.Instance.HasReachedDailyFishCap(profile);

            if (inActiveFishingShift || GrownChildControlArbiter.GetActiveOwner(childId) != ChildControlOwner.None)
            {
                if (_socialStrollStates.TryGetValue(childId, out var yieldedState))
                {
                    yieldedState.TargetNpcName = string.Empty;
                    yieldedState.ScenicGoalTile = Point.Zero;
                    yieldedState.LingerUntilTick = 0UL;
                    yieldedState.HasGreetedCurrentTarget = false;
                    yieldedState.StuckTicks = 0;
                    yieldedState.NextPickTick = gameTick + 45UL;
                }
                continue;
            }

            if (!_socialStrollStates.TryGetValue(childId, out var state)
                || !string.Equals(state.LocationName, locName, StringComparison.OrdinalIgnoreCase))
            {
                state = new SocialStrollState
                {
                    LocationName = locName,
                    LastTile = npc.Tile,
                    NextPickTick = gameTick + 30UL
                };
                _socialStrollStates[childId] = state;
            }

            // A) Lingering and chatting next to the reached villager
            if (state.LingerUntilTick > 0UL)
            {
                NPC? chatTarget = FindVillagerInLocation(loc, state.TargetNpcName);
                bool targetStillHere = chatTarget != null
                    && !chatTarget.IsInvisible
                    && !chatTarget.isSleeping.Value
                    && chatTarget.currentLocation == loc
                    && Vector2.Distance(npc.Tile, chatTarget.Tile) <= SocialStrollPartnerLeftRadiusTiles;

                if (!targetStillHere || gameTick >= state.LingerUntilTick)
                {
                    state.TargetNpcName = string.Empty;
                    state.LastRoutedTargetTile = Point.Zero;
                    state.LingerUntilTick = 0UL;
                    state.HasGreetedCurrentTarget = false;
                    state.StuckTicks = 0;
                    state.NextPickTick = gameTick + 30UL;
                }
                else if (chatTarget != null && npc.controller == null)
                {
                    npc.faceGeneralDirection(chatTarget.Position);
                }
                continue;
            }

            // B) Actively walking toward a chosen villager target
            if (!string.IsNullOrWhiteSpace(state.TargetNpcName))
            {
                NPC? targetNpc = FindVillagerInLocation(loc, state.TargetNpcName);
                bool targetValid = targetNpc != null
                    && !targetNpc.IsInvisible
                    && !targetNpc.isSleeping.Value
                    && targetNpc.currentLocation == loc
                    && !(loc is Beach beachWalk && !beachWalk.bridgeFixed.Value && targetNpc.TilePoint.X >= 58);

                if (!targetValid || targetNpc == null)
                {
                    // Target entered a building or left the map -> stop cleanly and immediately pick the next neighbor!
                    npc.controller = null;
                    npc.temporaryController = null;
                    npc.Halt();
                    state.TargetNpcName = string.Empty;
                    state.LastRoutedTargetTile = Point.Zero;
                    state.HasGreetedCurrentTarget = false;
                    state.StuckTicks = 0;
                    state.NextPickTick = gameTick + 15UL;
                    continue;
                }

                float dist = Vector2.Distance(npc.Tile, targetNpc.Tile);
                if (dist <= SocialStrollArriveRadiusTiles)
                {
                    npc.controller = null;
                    npc.temporaryController = null;
                    npc.Halt();
                    npc.faceGeneralDirection(targetNpc.Position);

                    state.VisitedNpcNamesToday.Add(targetNpc.Name);
                    state.LastVisitedNpcName = targetNpc.Name;
                    state.ChatStartedTick = gameTick;
                    state.LingerUntilTick = gameTick + (ulong)Game1.random.Next(960, 1441); // ~16-24s
                    state.StuckTicks = 0;

                    if (!state.HasGreetedCurrentTarget)
                    {
                        state.HasGreetedCurrentTarget = true;
                        TryTriggerSocialStrollConversation(profile, npc, targetNpc, loc, gameTick);
                    }
                    continue;
                }

                if (Vector2.Distance(npc.Tile, state.LastTile) < 0.12f)
                    state.StuckTicks += 15;
                else
                {
                    state.StuckTicks = 0;
                    state.LastTile = npc.Tile;
                }

                var socialNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(
                    npc,
                    loc,
                    targetNpc.TilePoint,
                    gameTick,
                    isIntermediateLeg: false,
                    profile: profile,
                    maxExpansions: SocialStrollAStarMaxExpansions);

                if (socialNav == NavigationWatchdogAction.AbortOrAdvanceLeg
                    || state.StuckTicks >= SocialStrollMaxStuckTicks
                    || gameTick >= state.WalkStartedTick + SocialStrollWalkTimeoutTicks)
                {
                    GrownChildNavigationService.Instance.ClearWatch(childId, npc);
                    npc.controller = null;
                    npc.temporaryController = null;
                    npc.Halt();
                    state.VisitedNpcNamesToday.Add(targetNpc.Name);
                    state.LastVisitedNpcName = targetNpc.Name;
                    state.TargetNpcName = string.Empty;
                    state.LastRoutedTargetTile = Point.Zero;
                    state.HasGreetedCurrentTarget = false;
                    state.StuckTicks = 0;
                    state.NextPickTick = gameTick + 30UL;
                    continue;
                }

                bool targetMovedFar = state.LastRoutedTargetTile != Point.Zero
                    && Vector2.Distance(targetNpc.Tile, state.LastRoutedTargetTile.ToVector2()) > SocialStrollReplanMoveThresholdTiles
                    && gameTick >= state.LastReplanTick + SocialStrollMinReplanIntervalTicks;

                if (npc.controller == null || targetMovedFar)
                {
                    if (!TryRouteChildToVillager(loc, npc, targetNpc, state, gameTick))
                    {
                        state.VisitedNpcNamesToday.Add(targetNpc.Name);
                        state.LastVisitedNpcName = targetNpc.Name;
                        state.TargetNpcName = string.Empty;
                        state.LastRoutedTargetTile = Point.Zero;
                        state.HasGreetedCurrentTarget = false;
                        state.NextPickTick = gameTick + 30UL;
                    }
                }
                continue;
            }

            // C) Gentle scenic stroll fallback when no villagers were outside (re-scans for villagers every ~120 ticks)
            if (state.ScenicGoalTile != Point.Zero)
            {
                if (gameTick >= state.NextScenicRescanTick)
                {
                    state.NextScenicRescanTick = gameTick + SocialStrollScenicRescanTicks;
                    NPC? newlySpotted = TryPickNextSocialTarget(loc, npc, profile, state);
                    if (newlySpotted != null && TryBeginWalkToSocialTarget(loc, npc, newlySpotted, state, gameTick))
                        continue;
                }

                float scenicDist = Vector2.Distance(npc.Tile, state.ScenicGoalTile.ToVector2());
                if (scenicDist <= 2.2f)
                {
                    npc.controller = null;
                    npc.temporaryController = null;
                    npc.Halt();
                    npc.faceDirection(Game1.random.Next(4));
                    state.ScenicGoalTile = Point.Zero;
                    state.StuckTicks = 0;
                    state.NextPickTick = gameTick + (ulong)Game1.random.Next(240, 421);
                    continue;
                }

                if (Vector2.Distance(npc.Tile, state.LastTile) < 0.12f)
                    state.StuckTicks += 15;
                else
                {
                    state.StuckTicks = 0;
                    state.LastTile = npc.Tile;
                }

                var scenicNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(
                    npc,
                    loc,
                    state.ScenicGoalTile,
                    gameTick,
                    isIntermediateLeg: false,
                    profile: profile,
                    maxExpansions: SocialStrollAStarMaxExpansions);

                if (scenicNav == NavigationWatchdogAction.AbortOrAdvanceLeg
                    || state.StuckTicks >= SocialStrollMaxStuckTicks
                    || gameTick >= state.WalkStartedTick + SocialStrollScenicWalkTimeoutTicks)
                {
                    GrownChildNavigationService.Instance.ClearWatch(childId, npc);
                    npc.controller = null;
                    npc.temporaryController = null;
                    npc.Halt();
                    state.ScenicGoalTile = Point.Zero;
                    state.StuckTicks = 0;
                    state.NextPickTick = gameTick + 120UL;
                }
                else if (npc.controller == null)
                {
                    GrownChildNavigationService.Instance.TryAssignPath(
                        npc,
                        loc,
                        state.ScenicGoalTile,
                        avoidOccupiedTiles: true,
                        maxExpansions: SocialStrollAStarMaxExpansions,
                        preserveWatchProgress: true);
                }
                continue;
            }

            // D) Idle -> pick next outdoor villager or scenic stroll tile
            if (gameTick < state.NextPickTick)
                continue;

            NPC? pickedVillager = TryPickNextSocialTarget(loc, npc, profile, state);
            if (pickedVillager != null && TryBeginWalkToSocialTarget(loc, npc, pickedVillager, state, gameTick))
                continue;

            // No reachable outdoor villager right now -> stroll gently to a nearby scenic passable tile
            if (!TryStartScenicValleyStroll(loc, npc, state, gameTick))
            {
                state.NextPickTick = gameTick + SocialStrollScenicRescanTicks;
            }
        }
    }

    private NPC? TryPickNextSocialTarget(GameLocation loc, NPC childNpc, GrownChildProfile profile, SocialStrollState state)
    {
        if (loc.characters == null || loc.characters.Count == 0)
            return null;

        var reg = GrownChildRegistryService.Instance;
        bool beachBridgeBroken = loc is Beach beach && !beach.bridgeFixed.Value;

        var allEligible = new List<(NPC Villager, float DistSq, bool Visited)>(8);
        foreach (var cand in loc.characters)
        {
            if (cand == null || ReferenceEquals(cand, childNpc))
                continue;
            if (cand.IsInvisible || cand.isSleeping.Value || !cand.IsVillager || !cand.CanSocialize)
                continue;
            if (cand.Age == NPC.child)
                continue;
            if (reg.IsPlayerChildOrNonRomanticDependent(cand))
                continue;
            if (beachBridgeBroken && cand.TilePoint.X >= 58)
                continue;

            float dSq = Vector2.DistanceSquared(childNpc.Tile, cand.Tile);
            if (dSq > SocialStrollMaxDetectRadiusTiles * SocialStrollMaxDetectRadiusTiles)
                continue;

            if (IsVillagerClaimedBySiblingStroll(profile.ChildNpcId, state.LocationName, cand.Name))
                continue;

            Point? standCheck = FindNearestStaticPassableTile(loc, cand.TilePoint, childNpc, maxRadius: 2);
            if (!standCheck.HasValue)
                continue;

            bool visited = state.VisitedNpcNamesToday.Contains(cand.Name);
            allEligible.Add((cand, dSq, visited));
        }

        if (allEligible.Count == 0)
            return null;

        var unvisited = allEligible.Where(x => !x.Visited).OrderBy(x => x.DistSq).ToList();
        if (unvisited.Count > 0)
        {
            int pickPool = Math.Min(3, unvisited.Count);
            return unvisited[Game1.random.Next(pickPool)].Villager;
        }

        // Everyone currently outside has been visited -> reset rotation (keeping immediate previous excluded if >= 2 neighbors)
        state.VisitedNpcNamesToday.Clear();
        var rotated = allEligible
            .Where(x => allEligible.Count < 2 || !string.Equals(x.Villager.Name, state.LastVisitedNpcName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.DistSq)
            .ToList();
        if (rotated.Count == 0)
            rotated = allEligible.OrderBy(x => x.DistSq).ToList();

        int rotPool = Math.Min(3, rotated.Count);
        return rotated[Game1.random.Next(rotPool)].Villager;
    }

    private bool IsVillagerClaimedBySiblingStroll(string selfChildId, string locName, string villagerName)
    {
        foreach (var kv in _socialStrollStates)
        {
            if (string.Equals(kv.Key, selfChildId, StringComparison.OrdinalIgnoreCase))
                continue;
            var other = kv.Value;
            if (string.Equals(other.LocationName, locName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(other.TargetNpcName, villagerName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryBeginWalkToSocialTarget(GameLocation loc, NPC childNpc, NPC targetNpc, SocialStrollState state, ulong gameTick)
    {
        state.TargetNpcName = targetNpc.Name;
        state.ScenicGoalTile = Point.Zero;
        state.LingerUntilTick = 0UL;
        state.HasGreetedCurrentTarget = false;
        state.StuckTicks = 0;
        state.LastTile = childNpc.Tile;
        state.WalkStartedTick = gameTick;

        if (Vector2.Distance(childNpc.Tile, targetNpc.Tile) <= SocialStrollArriveRadiusTiles)
        {
            state.LastRoutedTargetTile = targetNpc.TilePoint;
            return true;
        }

        if (TryRouteChildToVillager(loc, childNpc, targetNpc, state, gameTick))
            return true;

        state.VisitedNpcNamesToday.Add(targetNpc.Name);
        state.LastVisitedNpcName = targetNpc.Name;
        state.TargetNpcName = string.Empty;
        state.LastRoutedTargetTile = Point.Zero;
        return false;
    }

    private static bool TryRouteChildToVillager(GameLocation loc, NPC childNpc, NPC targetNpc, SocialStrollState state, ulong gameTick)
    {
        Point targetPt = targetNpc.TilePoint;
        Point standTile = ResolveAdjacentSocialStandTile(loc, targetPt, childNpc);
        if (standTile == Point.Zero)
            return false;

        bool assigned = GrownChildNavigationService.Instance.TryAssignPath(
            childNpc,
            loc,
            standTile,
            avoidOccupiedTiles: true,
            maxExpansions: SocialStrollAStarMaxExpansions);
        if (!assigned)
        {
            assigned = GrownChildNavigationService.Instance.TryAssignPath(
                childNpc,
                loc,
                standTile,
                avoidOccupiedTiles: false,
                maxExpansions: SocialStrollAStarMaxExpansions);
        }
        if (!assigned)
            return false;

        state.LastRoutedTargetTile = targetPt;
        state.LastReplanTick = gameTick;
        return childNpc.controller != null;
    }

    private static Point ResolveAdjacentSocialStandTile(GameLocation loc, Point targetPt, NPC childNpc)
    {
        Point best = Point.Zero;
        int bestDistSq = int.MaxValue;
        Point[] cardinals =
        {
            new(targetPt.X + 1, targetPt.Y),
            new(targetPt.X - 1, targetPt.Y),
            new(targetPt.X, targetPt.Y + 1),
            new(targetPt.X, targetPt.Y - 1),
            new(targetPt.X + 2, targetPt.Y),
            new(targetPt.X - 2, targetPt.Y),
            new(targetPt.X, targetPt.Y + 2),
            new(targetPt.X, targetPt.Y - 2)
        };

        bool beachBridgeBroken = loc is Beach beach && !beach.bridgeFixed.Value;
        foreach (var pt in cardinals)
        {
            if (beachBridgeBroken && pt.X >= 58)
                continue;
            if (!IsStaticPassable(loc, pt, childNpc))
                continue;
            int dSq = (pt.X - childNpc.TilePoint.X) * (pt.X - childNpc.TilePoint.X)
                + (pt.Y - childNpc.TilePoint.Y) * (pt.Y - childNpc.TilePoint.Y);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = pt;
            }
        }

        if (best != Point.Zero)
            return best;

        Point? fallback = FindNearestStaticPassableTile(loc, targetPt, childNpc, maxRadius: 2);
        return fallback ?? Point.Zero;
    }

    private static bool TryStartScenicValleyStroll(GameLocation loc, NPC childNpc, SocialStrollState state, ulong gameTick)
    {
        if (loc.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        bool beachBridgeBroken = loc is Beach beach && !beach.bridgeFixed.Value;
        int maxAllowedX = beachBridgeBroken ? Math.Min(mapW - 3, 55) : mapW - 3;

        for (int attempt = 0; attempt < 12; attempt++)
        {
            double angle = Game1.random.NextDouble() * Math.PI * 2.0;
            double radius = 8.0 + Game1.random.NextDouble() * 8.0;
            int tx = Math.Clamp(childNpc.TilePoint.X + (int)Math.Round(Math.Cos(angle) * radius), 2, Math.Max(2, maxAllowedX));
            int ty = Math.Clamp(childNpc.TilePoint.Y + (int)Math.Round(Math.Sin(angle) * radius), 2, Math.Max(2, mapH - 3));
            Point candidate = new(tx, ty);

            if (!IsStaticPassable(loc, candidate, childNpc))
                continue;

            var path = ComputeFullMapAStarPath(
                loc,
                childNpc.TilePoint,
                candidate,
                childNpc,
                maxExpansions: SocialStrollAStarMaxExpansions,
                softBlockedEntities: GrownChildNavigationService.CollectDynamicEntityTiles(loc, childNpc, candidate));
            if (path == null || path.Count <= 2)
                continue;

            if (GrownChildNavigationService.Instance.TryAssignPath(
                childNpc,
                loc,
                candidate,
                avoidOccupiedTiles: false,
                maxExpansions: SocialStrollAStarMaxExpansions,
                precomputedPath: path))
            {
                state.ScenicGoalTile = candidate;
                state.TargetNpcName = string.Empty;
                state.LastTile = childNpc.Tile;
                state.StuckTicks = 0;
                state.WalkStartedTick = gameTick;
                state.NextScenicRescanTick = gameTick + SocialStrollScenicRescanTicks;
                return true;
            }
        }

        return false;
    }

    private static NPC? FindVillagerInLocation(GameLocation loc, string? npcName)
    {
        if (loc?.characters == null || string.IsNullOrWhiteSpace(npcName))
            return null;

        for (int i = 0; i < loc.characters.Count; i++)
        {
            var ch = loc.characters[i];
            if (ch != null && string.Equals(ch.Name, npcName, StringComparison.OrdinalIgnoreCase))
                return ch;
        }
        return null;
    }

    private void TryTriggerSocialStrollConversation(
        GrownChildProfile profile,
        NPC childNpc,
        NPC targetNpc,
        GameLocation loc,
        ulong gameTick)
    {
        bool anyPlayerVisible = false;
        foreach (var farmer in Game1.getOnlineFarmers())
        {
            if (farmer?.currentLocation != null
                && ReferenceEquals(farmer.currentLocation, loc)
                && Vector2.Distance(farmer.Tile, childNpc.Tile) <= SocialStrollVisiblePlayerRadiusTiles)
            {
                anyPlayerVisible = true;
                break;
            }
        }

        if (!anyPlayerVisible)
            return;
        if (Game1.dialogueUp && (Game1.currentSpeaker == childNpc || Game1.currentSpeaker == targetNpc))
            return;
        if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(childNpc.Name)
            || AmbientTownBanterService.Instance.IsNpcInActiveBanter(targetNpc.Name))
        {
            return;
        }
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, childNpc, gameTick))
            return;

        // 1. Prefer a rich 3-turn villager <-> child banter session (14 scripts mixed anti-repetitively, ~40s cooldown)
        if (AmbientTownBanterService.Instance.TryTriggerStrollVillagerBanter(profile, childNpc, targetNpc, loc, gameTick))
            return;

        if (ModEntry.Config?.EnableVillagerChildRecognition == false || ModEntry.Config?.EnablePassByGreetings == false)
            return;

        // 2. Fallback when 3-turn banter is on cooldown: crisp 2-line greeting exchange using grown_child.stroll_chat.*
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string farmerName = owner?.displayName ?? owner?.Name ?? "Farmer";
        string villagerDisplay = targetNpc.displayName ?? targetNpc.Name;

        int variant = Game1.random.Next(1, 10);
        if (_lastStrollChatVariantByChild.TryGetValue(profile.ChildNpcId, out int prevVar) && variant == prevVar)
            variant = (variant % 9) + 1;
        _lastStrollChatVariantByChild[profile.ChildNpcId] = variant;

        var openTokens = new
        {
            villagerName = villagerDisplay,
            childName = profile.DisplayName,
            parentTitle
        };
        var replyTokens = new
        {
            childName = profile.DisplayName,
            farmerName
        };

        string openLine = I18n.Get($"grown_child.stroll_chat.child_open.v{variant}", openTokens);
        childNpc.faceGeneralDirection(targetNpc.Position);
        childNpc.doEmote(Game1.random.Next(2) == 0 ? 32 : 20);
        ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, openLine, 3800);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, childNpc, gameTick, 3800, isPrioritySpeech: false);

        string capturedTargetName = targetNpc.Name;
        string capturedChildId = profile.ChildNpcId;
        string capturedLocName = loc.NameOrUniqueName ?? string.Empty;
        int capturedVariant = variant;

        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || Game1.fadeToBlack)
                return;
            var liveLoc = Game1.getLocationFromName(capturedLocName);
            if (liveLoc == null)
                return;
            var liveVillager = FindVillagerInLocation(liveLoc, capturedTargetName);
            var liveChild = FindVillagerInLocation(liveLoc, capturedChildId);
            if (liveVillager == null || liveVillager.IsInvisible || liveVillager.isSleeping.Value)
                return;
            if (Game1.dialogueUp && Game1.currentSpeaker == liveVillager)
                return;

            if (liveVillager.controller == null && liveChild != null)
            {
                liveVillager.faceGeneralDirection(liveChild.Position);
            }

            string replyLine = I18n.Get($"grown_child.stroll_chat.villager_reply.v{capturedVariant}", replyTokens);
            liveVillager.doEmote(Game1.random.Next(2) == 0 ? 20 : 32);
            ModEntry.ConversationBridge.ShowCompanionBubble(liveVillager, replyLine, 3800);
            BubbleBreathingDirector.Instance.RecordSpeech(liveLoc, liveVillager, ModEntry.CurrentTick, 3800, isPrioritySpeech: false);
        }, 1300);
    }
}
