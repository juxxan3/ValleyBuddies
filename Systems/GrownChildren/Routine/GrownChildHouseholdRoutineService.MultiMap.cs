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
    public bool HasActiveMultiMapJourney(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _activeJourneys.ContainsKey(childNpcId);
    }

    public string GetActiveJourneySummary(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeJourneys.TryGetValue(childNpcId, out var j))
            return string.Empty;

        var legs = new List<string>();
        if (!string.IsNullOrWhiteSpace(j.CurrentNextMap))
            legs.Add(j.CurrentNextMap);
        foreach (var m in j.RemainingMaps)
            legs.Add(m);
        return legs.Count > 0 ? string.Join(" -> ", legs) : j.FinalMap;
    }

    public bool TryGetActiveJourneySummary(string? childNpcId, out string finalDestinationMap, out int remainingHops)
    {
        finalDestinationMap = string.Empty;
        remainingHops = 0;
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeJourneys.TryGetValue(childNpcId, out var j))
            return false;

        finalDestinationMap = !string.IsNullOrWhiteSpace(j.FinalMap) ? j.FinalMap : j.CurrentNextMap;
        remainingHops = (!j.WalkingToFinalTile && !string.IsNullOrWhiteSpace(j.CurrentNextMap) ? 1 : 0) + j.RemainingMaps.Count;
        return !string.IsNullOrWhiteSpace(finalDestinationMap);
    }

    public JourneyDebugInfo GetActiveJourneyDebugInfo(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeJourneys.TryGetValue(childNpcId, out var j))
            return new JourneyDebugInfo(false, 0, 0, string.Empty, string.Empty, false);

        var legs = new List<string>();
        if (!j.WalkingToFinalTile && !string.IsNullOrWhiteSpace(j.CurrentNextMap))
            legs.Add(j.CurrentNextMap);
        foreach (var m in j.RemainingMaps)
            legs.Add(m);

        return new JourneyDebugInfo(
            Active: true,
            WaypointsCount: j.CurrentMapWaypoints.Count + (j.ActiveWaypoint != Point.Zero ? 1 : 0),
            RemainingMapsCount: legs.Count,
            RemainingMapsSummary: legs.Count > 0 ? string.Join(" -> ", legs) : j.FinalMap,
            CurrentNextMap: j.CurrentNextMap,
            WaitingAtClosedDoor: j.WaitingAtClosedDoor);
    }

    public bool HasPendingDoorTransition(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId)
            && (_pendingDoorTransitions.ContainsKey(childNpcId) || _activeJourneys.ContainsKey(childNpcId));
    }

    internal bool HasPendingSingleDoorTransition(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _pendingDoorTransitions.ContainsKey(childNpcId);
    }

    /// <summary>
    /// Verified in Stardew Valley 1.6.15+ IL: Game1.UpdateLocations iterates Utility.ForEachLocation(..., includeInteriors: true)
    /// and invokes updateEvenIfFarmerIsntHere -> updateCharacters -> npc.update -> controller.update every frame.
    /// Returns true for all standard locations and instanced building interiors so we NEVER double-step NPC movement.
    /// </summary>
    private static bool IsLocationUpdatedByGame1(GameLocation? loc)
    {
        if (loc == null)
            return false;
        if (ReferenceEquals(loc, Game1.currentLocation))
            return true;
        if (loc.ParentBuilding != null)
            return true;
        var locs = Game1.locations;
        if (locs != null)
        {
            for (int i = 0; i < locs.Count; i++)
            {
                if (ReferenceEquals(locs[i], loc))
                    return true;
            }
        }
        return false;
    }

    public static bool IsMarnieOpenToday()
    {
        if (!Context.IsWorldReady || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return false;
        int dow = Game1.dayOfMonth % 7; // 0=Sun, 1=Mon, 2=Tue, 3=Wed, 4=Thu, 5=Fri, 6=Sat
        return dow is 0 or 3 or 4 or 5 or 6; // Open Wed-Sun; CLOSED Mon & Tue
    }

    public static bool IsMarnieOpenNow(int? timeOfDayOverride = null)
    {
        int t = timeOfDayOverride ?? Game1.timeOfDay;
        return IsMarnieOpenToday() && t >= 900 && t < 1600;
    }

    public static bool IsMarnieDispatchWindowNow(int? timeOfDayOverride = null)
    {
        int t = timeOfDayOverride ?? Game1.timeOfDay;
        return IsMarnieOpenToday() && t >= 800 && t < 1530;
    }

    public static bool IsRobinOpenToday()
    {
        if (!Context.IsWorldReady || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return false;
        int dow = Game1.dayOfMonth % 7; // Closed Tuesdays (aerobics)
        return dow != 2;
    }

    public static int GetRobinClosingTimeToday()
    {
        int dow = Game1.dayOfMonth % 7;
        return dow == 5 ? 1600 : 1700; // Fri 09:00-16:00; Mon/Wed/Thu/Sat/Sun 09:00-17:00
    }

    public static bool IsRobinOpenNow(int? timeOfDayOverride = null)
    {
        int t = timeOfDayOverride ?? Game1.timeOfDay;
        return IsRobinOpenToday() && t >= 900 && t < GetRobinClosingTimeToday();
    }

    public static bool IsRobinStillOpenLaterToday(int? timeOfDayOverride = null)
    {
        int t = timeOfDayOverride ?? Game1.timeOfDay;
        return IsRobinOpenToday() && t < GetRobinClosingTimeToday();
    }

    public static bool IsRobinDispatchWindowNow(int? timeOfDayOverride = null)
    {
        int t = timeOfDayOverride ?? Game1.timeOfDay;
        return IsRobinOpenToday() && t >= 800 && t < GetRobinClosingTimeToday();
    }

    private static bool IsShopDoorClosedBeforeOpening(string? nextMapName, int timeOfDay)
    {
        if (string.IsNullOrWhiteSpace(nextMapName) || timeOfDay >= 900)
            return false;

        return nextMapName.Equals("SeedShop", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("JojaMart", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("AnimalShop", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("ScienceHouse", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("FishShop", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsShopClosedForEntryNow(string? nextMapName, int timeOfDay)
    {
        if (string.IsNullOrWhiteSpace(nextMapName))
            return false;

        bool isShop = nextMapName.Equals("SeedShop", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("JojaMart", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("AnimalShop", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("ScienceHouse", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("ArchaeologyHouse", StringComparison.OrdinalIgnoreCase)
            || nextMapName.Equals("FishShop", StringComparison.OrdinalIgnoreCase);
        if (!isShop)
            return false;

        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return true;

        if (nextMapName.Equals("SeedShop", StringComparison.OrdinalIgnoreCase))
        {
            if (Game1.dayOfMonth % 7 == 3 && Game1.MasterPlayer?.hasCompletedCommunityCenter() != true)
                return true;
            return timeOfDay >= 1700;
        }
        if (nextMapName.Equals("AnimalShop", StringComparison.OrdinalIgnoreCase))
            return !IsMarnieOpenToday() || timeOfDay >= 1600;
        if (nextMapName.Equals("ArchaeologyHouse", StringComparison.OrdinalIgnoreCase))
            return timeOfDay >= 1800;
        if (nextMapName.Equals("ScienceHouse", StringComparison.OrdinalIgnoreCase))
            return !IsRobinOpenToday() || timeOfDay >= GetRobinClosingTimeToday();
        if (nextMapName.Equals("JojaMart", StringComparison.OrdinalIgnoreCase))
            return timeOfDay >= 2300;
        if (nextMapName.Equals("FishShop", StringComparison.OrdinalIgnoreCase))
        {
            if (Game1.dayOfMonth % 7 == 6 && !Game1.isRaining && !Game1.isLightning)
                return true; // Willy closes on sunny Saturdays
            return timeOfDay >= 1700;
        }

        return false;
    }

    private void StepJourneyNpcAtNaturalSpeed(string childId, NPC npc, GameLocation loc)
    {
        string mapKey = loc.NameOrUniqueName ?? string.Empty;
        Vector2 curPos = npc.Position;
        bool alreadyMovedByGame = _lastObservedJourneyPos.TryGetValue(childId, out var prev)
            && string.Equals(prev.Map, mapKey, StringComparison.OrdinalIgnoreCase)
            && Vector2.DistanceSquared(prev.Pos, curPos) > 0.01f;

        if (!alreadyMovedByGame)
        {
            NpcActionExecutor.StepNpcControllerIfLocationUnattended(npc, loc);
        }

        _lastObservedJourneyPos[childId] = (mapKey, npc.Position);
    }

    private void TickPendingDoorTransition(NPC npc, GrownChildProfile profile, PendingDoorTransition tx, ulong gameTick)
    {
        if (npc.currentLocation == null
            || (!string.IsNullOrWhiteSpace(tx.SourceLocationName)
                && !string.Equals(npc.currentLocation.NameOrUniqueName, tx.SourceLocationName, StringComparison.OrdinalIgnoreCase)))
        {
            _pendingDoorTransitions.Remove(profile.ChildNpcId);
            _lastAppliedScheduleBlock.Remove(profile.ChildNpcId);
            npc.controller = null;
            npc.Halt();
            return;
        }

        float dist = Vector2.Distance(npc.Tile, tx.DoorTile.ToVector2());
        float arriveThreshold = tx.IsFarmBorderWalk ? 1.45f : 1.5f;
        bool playerWatching = GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(npc.currentLocation);
        ulong maxTicks = tx.MaxTimeoutTicks > 0 ? tx.MaxTimeoutTicks : (npc.currentLocation.IsOutdoors ? 1800UL : 600UL);
        bool timedOut = gameTick >= tx.StartedTick + maxTicks;
        bool genuinelyTrapped = tx.StuckTicks >= 300;
        bool playerLeftMap = !playerWatching;

        // NEVER warp mid-Farm on a short timer while a player is watching: only allow rescue if genuinely trapped with 0 movement for >= 300 ticks!
        if (dist <= arriveThreshold || playerLeftMap || (timedOut && (!playerWatching || genuinelyTrapped)))
        {
            _pendingDoorTransitions.Remove(profile.ChildNpcId);
            var targetLoc = Game1.getLocationFromName(tx.TargetLocationName);
            if (targetLoc != null)
            {
                bool playDoor = !tx.IsFarmBorderWalk && !playerLeftMap;
                ExecuteCrossMapArrival(npc, profile, targetLoc, tx.EntryTile, tx.DestTile, tx.FacingDir, playDoorSound: playDoor);
            }
            return;
        }

        if (Vector2.Distance(npc.Tile, tx.LastTile) < 0.1f)
            tx.StuckTicks += 10;
        else
        {
            tx.StuckTicks = 0;
            tx.LastTile = npc.Tile;
        }

        if (npc.controller == null || tx.StuckTicks >= 40)
        {
            if (tx.StuckTicks >= 40 && npc.currentLocation is Farm f)
            {
                GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(f, npc, profile, tx.DoorTile.ToVector2(), gameTick);
                tx.StuckTicks = 0;
            }
            NpcActionExecutor.TryStartPathTo(npc, npc.currentLocation, tx.DoorTile, allowWarpExit: false);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.9.0 Real Multi-Map BFS Walking Engine (ZERO Mid-Journey Teleports!)
    // ─────────────────────────────────────────────────────────────────────────

    // ─────────────────────────────────────────────────────────────────────────
    // v8.4.0 Dynamic Outdoor Warp Graph (daily-cached, 0 per-tick scanning)
    // + Ginger Island Maritime Bridge (IslandSouth <-> Beach)
    // ─────────────────────────────────────────────────────────────────────────

    private static Dictionary<string, HashSet<string>>? _dynamicOutdoorWarpGraph;
    private static readonly Dictionary<string, bool> _valleyReachabilityCache = new(StringComparer.OrdinalIgnoreCase);
    private static int _dynamicGraphBuiltTotalDay = -1;
    private static bool _dynamicGraphBoatState;

    internal static void InvalidateDynamicWarpGraphCache()
    {
        _dynamicOutdoorWarpGraph = null;
        _valleyReachabilityCache.Clear();
        _dynamicGraphBuiltTotalDay = -1;
        _dynamicGraphBoatState = false;
    }

    public static bool IsGingerIslandBoatUnlocked()
    {
        var master = Game1.MasterPlayer;
        return master != null
            && (master.hasOrWillReceiveMail("willyBoatFixed")
                || master.hasOrWillReceiveMail("Island_UpgradeHouse"));
    }

    private static bool IsExcludedDungeonOrUnsafeMap(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;
        return name.Contains("Mine", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Skull", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Volcano", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Underground", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Sewer", StringComparison.OrdinalIgnoreCase)
            || name.Contains("BugLand", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Witch", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, HashSet<string>> GetOrBuildDynamicOutdoorWarpGraph()
    {
        int today = Context.IsWorldReady ? Game1.Date.TotalDays : -1;
        bool boatUnlocked = Context.IsWorldReady && IsGingerIslandBoatUnlocked();
        if (_dynamicOutdoorWarpGraph != null
            && _dynamicGraphBuiltTotalDay == today
            && _dynamicGraphBoatState == boatUnlocked)
        {
            return _dynamicOutdoorWarpGraph;
        }

        var graph = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        void AddDirectedDynamicEdge(string from, string to)
        {
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)
                || string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (!graph.TryGetValue(from, out var sf))
            {
                sf = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                graph[from] = sf;
            }
            sf.Add(to);
        }

        var outdoorLocs = new Dictionary<string, GameLocation>(StringComparer.OrdinalIgnoreCase);
        if (Game1.locations != null)
        {
            for (int i = 0; i < Game1.locations.Count; i++)
            {
                var loc = Game1.locations[i];
                if (loc == null || !loc.IsOutdoors)
                    continue;
                string name = loc.NameOrUniqueName;
                if (IsExcludedDungeonOrUnsafeMap(name))
                    continue;
                outdoorLocs[name] = loc;
            }
        }

        foreach (var kv in outdoorLocs)
        {
            var loc = kv.Value;
            if (loc.warps == null || loc.warps.Count == 0)
                continue;

            string fromName = kv.Key;
            for (int wi = 0; wi < loc.warps.Count; wi++)
            {
                var w = loc.warps[wi];
                if (w == null || string.IsNullOrWhiteSpace(w.TargetName))
                    continue;
                if (outdoorLocs.TryGetValue(w.TargetName, out var targetLoc))
                {
                    AddDirectedDynamicEdge(fromName, targetLoc.NameOrUniqueName);
                }
            }
        }

        if (boatUnlocked && outdoorLocs.ContainsKey("IslandSouth") && outdoorLocs.ContainsKey("Beach"))
        {
            AddDirectedDynamicEdge("IslandSouth", "Beach");
            AddDirectedDynamicEdge("Beach", "IslandSouth");
        }

        _dynamicOutdoorWarpGraph = graph;
        _dynamicGraphBuiltTotalDay = today;
        _dynamicGraphBoatState = boatUnlocked;
        _valleyReachabilityCache.Clear();
        return graph;
    }

    public static bool CanReachValleyFromLocation(string? locationName)
    {
        if (string.IsNullOrWhiteSpace(locationName))
            return false;

        string clean = locationName.Trim();
        if (StaticValleyMapGraph.ContainsKey(clean))
            return true;

        _ = GetOrBuildDynamicOutdoorWarpGraph();
        if (_valleyReachabilityCache.TryGetValue(clean, out bool cached))
            return cached;

        var outbound = BuildBfsMapRoute(clean, "Town", profile: null);
        var inbound = outbound != null && outbound.Count > 0 ? BuildBfsMapRoute("Town", clean, profile: null) : null;
        bool reachable = outbound != null && outbound.Count > 0 && inbound != null && inbound.Count > 0;
        _valleyReachabilityCache[clean] = reachable;
        return reachable;
    }

    /// <summary>
    /// QA diagnostic entry point for <c>vb_gc_territory route &lt;fromMap&gt; &lt;toMap&gt;</c>.
    /// </summary>
    public static List<string>? ComputeDynamicMapRouteForQa(string startMap, string destMap, GrownChildProfile? profile = null)
    {
        return BuildBfsMapRoute(startMap, destMap, profile);
    }

    private static List<string>? BuildBfsMapRoute(string startMap, string destMap, GrownChildProfile? profile)
    {
        if (string.IsNullOrWhiteSpace(startMap) || string.IsNullOrWhiteSpace(destMap))
            return null;
        if (string.Equals(startMap, destMap, StringComparison.OrdinalIgnoreCase))
            return new List<string>();

        var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void AddDirectedEdge(string from, string to)
        {
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) return;
            if (!graph.TryGetValue(from, out var lf)) { lf = new List<string>(); graph[from] = lf; }
            if (!lf.Contains(to, StringComparer.OrdinalIgnoreCase)) lf.Add(to);
        }
        void AddEdge(string a, string b)
        {
            AddDirectedEdge(a, b);
            AddDirectedEdge(b, a);
        }

        foreach (var kv in StaticValleyMapGraph)
        {
            foreach (string nb in kv.Value)
                AddEdge(kv.Key, nb);
        }

        // Merge daily-cached directed dynamic outdoor warps (modded farms + Ginger Island + maritime boat bridge)
        var dynGraph = GetOrBuildDynamicOutdoorWarpGraph();
        foreach (var kv in dynGraph)
        {
            foreach (string nb in kv.Value)
                AddDirectedEdge(kv.Key, nb);
        }

        // Dynamic personal home / cottage / estate building links to the child's territory outdoor map
        if (profile != null)
        {
            string terrMap = profile.EffectiveTerritoryLocationName;
            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                AddEdge(profile.AssignedCottageIndoorsName, terrMap);
            if (!string.IsNullOrWhiteSpace(profile.HomeLocationName))
                AddEdge(profile.HomeLocationName, profile.IsIndependent ? terrMap : "Farm");

            var ownedIndoors = profile.Territory?.OwnedEstateBuildingIds;
            if (ownedIndoors != null)
            {
                for (int i = 0; i < ownedIndoors.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(ownedIndoors[i]))
                        AddEdge(ownedIndoors[i], terrMap);
                }
            }
        }
        AddEdge("FarmHouse", "Farm");

        var queue = new Queue<string>();
        var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { startMap };
        queue.Enqueue(startMap);

        bool found = false;
        while (queue.Count > 0)
        {
            string cur = queue.Dequeue();
            if (string.Equals(cur, destMap, StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                break;
            }
            if (!graph.TryGetValue(cur, out var neighbors))
                continue;
            foreach (string nb in neighbors)
            {
                if (visited.Add(nb))
                {
                    parent[nb] = cur;
                    queue.Enqueue(nb);
                }
            }
        }

        if (!found)
            return null;

        var route = new List<string>();
        string node = destMap;
        while (!string.Equals(node, startMap, StringComparison.OrdinalIgnoreCase))
        {
            route.Add(node);
            if (!parent.TryGetValue(node, out string? prev) || prev == null)
                return null;
            node = prev;
        }
        route.Reverse();
        return route;
    }

    /// <summary>
    /// v8.9.1 Public entry point allowing MiniFarm/Economy services to dispatch a real physical
    /// map-by-map walking journey (e.g., Farm -> BusStop -> Town -> SeedShop) immediately when needed.
    /// </summary>
    public bool TryStartDirectMultiMapWalk(
        NPC? npc,
        GrownChildProfile? profile,
        string targetMapName,
        Point targetTile,
        int targetFacing = 0,
        int blockKey = 930)
    {
        if (!Context.IsMainPlayer || npc == null || profile == null || npc.currentLocation == null || string.IsNullOrWhiteSpace(targetMapName))
            return false;

        if (_activeJourneys.TryGetValue(profile.ChildNpcId, out var existing)
            && string.Equals(existing.FinalMap, targetMapName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var targetLoc = Game1.getLocationFromName(targetMapName);
        if (targetLoc == null)
            return false;

        if (string.Equals(npc.currentLocation.NameOrUniqueName, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return true;

        _farmScheduleWalk.Remove(profile.ChildNpcId);
        _pendingDoorTransitions.Remove(profile.ChildNpcId);

        if (TryStartMultiMapJourney(npc, profile, npc.currentLocation, targetLoc, targetTile, Math.Clamp(targetFacing, 0, 3), blockKey))
        {
            _lastAppliedScheduleBlock[profile.ChildNpcId] = (blockKey, targetLoc.NameOrUniqueName);
            return true;
        }
        return false;
    }

    private bool TryStartMultiMapJourney(
        NPC npc,
        GrownChildProfile profile,
        GameLocation startLoc,
        GameLocation targetLoc,
        Point finalTile,
        int finalFacing,
        int blockKey)
    {
        var route = BuildBfsMapRoute(startLoc.NameOrUniqueName, targetLoc.NameOrUniqueName, profile);
        if (route == null || route.Count == 0)
            return false;

        var journey = new ActiveMultiMapJourney
        {
            FinalMap = targetLoc.NameOrUniqueName,
            FinalTile = finalTile,
            FinalFacing = finalFacing,
            BlockKey = blockKey,
            CurrentMap = startLoc.NameOrUniqueName ?? string.Empty,
            LegStartedTick = ModEntry.CurrentTick,
            LastTile = npc.Tile,
            StuckTicks = 0,
            ReplanCount = 0,
            PathRequested = false,
            WalkingToFinalTile = false
        };

        foreach (string mapName in route)
            journey.RemainingMaps.Enqueue(mapName);

        if (!BeginNextJourneyLeg(npc, profile, startLoc, journey, ModEntry.CurrentTick))
            return false;

        _activeJourneys[profile.ChildNpcId] = journey;
        return true;
    }

    private static bool BeginNextJourneyLeg(
        NPC npc,
        GrownChildProfile profile,
        GameLocation currentLoc,
        ActiveMultiMapJourney journey,
        ulong gameTick)
    {
        if (journey.RemainingMaps.Count == 0)
            return false;

        string nextMap = journey.RemainingMaps.Dequeue();
        var nextLoc = Game1.getLocationFromName(nextMap);
        if (nextLoc == null)
            return false;

        if (!TryResolveExitTileToAdjacentMap(currentLoc, nextLoc, profile, npc, out Point exitTile))
            return false;

        journey.CurrentMap = currentLoc.NameOrUniqueName ?? string.Empty;
        journey.CurrentNextMap = nextLoc.NameOrUniqueName;
        journey.CurrentExitTile = exitTile;
        journey.WalkingToFinalTile = false;
        journey.LegStartedTick = gameTick;
        journey.LastTile = npc.Tile;
        journey.StuckTicks = 0;
        journey.ReplanCount = 0;
        journey.LocalUnwedgeCount = 0;
        journey.PathRequested = false;

        PlanWaypointsAndStartSegment(npc, profile, currentLoc, exitTile, journey, gameTick);
        return true;
    }

    private static void PlanWaypointsAndStartSegment(
        NPC npc,
        GrownChildProfile profile,
        GameLocation currentLoc,
        Point mapGoal,
        ActiveMultiMapJourney journey,
        ulong gameTick)
    {
        journey.CurrentMapWaypoints.Clear();
        journey.ActiveWaypoint = mapGoal;

        var fullPath = ComputeFullMapAStarPath(currentLoc, npc.TilePoint, mapGoal, npc);
        if (fullPath != null && fullPath.Count > 1)
        {
            // Larger stride on spacious outdoor maps (Farm/territories) reduces mid-walk pauses & re-alignments
            int waypointStride = currentLoc.IsOutdoors ? 22 : 14;
            for (int i = waypointStride; i < fullPath.Count - 1; i += waypointStride)
                journey.CurrentMapWaypoints.Enqueue(fullPath[i]);
            journey.CurrentMapWaypoints.Enqueue(fullPath[^1]);
        }
        else
        {
            journey.ReplanCount++;
            journey.PathRequested = true; // Prevent 6x/sec 12,000-node A* storm while stuck; wait for StuckTicks >= 50
            // Never blindly enqueue an unreachable mapGoal directly into PathFindController (prevents cliff-clipping!)
            return;
        }

        StartNextWaypointSegment(npc, profile, currentLoc, journey, fullPath, gameTick);
    }

    private static void AssignAStarPathController(NPC npc, GameLocation loc, List<Point> segPath)
    {
        var stack = new Stack<Point>(segPath.Count);
        for (int i = segPath.Count - 1; i >= 1; i--)
            stack.Push(segPath[i]);

        // Perpendicular axis alignment before 90-degree turns so cliff/stair corners are NEVER clipped diagonally!
        Point startTile = segPath[0];
        Point firstStep = segPath[1];
        int stepDx = firstStep.X - startTile.X;
        int stepDy = firstStep.Y - startTile.Y;
        Rectangle bbox = npc.GetBoundingBox();
        Rectangle startRect = new(startTile.X * 64, startTile.Y * 64, 64, 64);
        startRect.Inflate(-2, 0);
        bool needsPerpendicularAlign =
            (stepDx != 0 && (bbox.Top < startRect.Top || bbox.Bottom > startRect.Bottom)) ||
            (stepDy != 0 && (bbox.Left < startRect.Left || bbox.Right > startRect.Right));
        if (needsPerpendicularAlign && GetStaticTileMoveCost(loc, startTile.X, startTile.Y, npc, allowGoalOverride: false) >= 0)
        {
            stack.Push(startTile);
        }

        npc.Halt();
        npc.speed = 2;
        npc.addedSpeed = 0;
        npc.controller = new StardewValley.Pathfinding.PathFindController(stack, loc, npc, segPath[^1])
        {
            nonDestructivePathing = true
        };
    }

    private static void StartNextWaypointSegment(
        NPC npc,
        GrownChildProfile profile,
        GameLocation currentLoc,
        ActiveMultiMapJourney journey,
        List<Point>? precomputedFullPath,
        ulong gameTick)
    {
        Point targetWp = journey.CurrentMapWaypoints.Count > 0
            ? journey.CurrentMapWaypoints.Dequeue()
            : (journey.WalkingToFinalTile ? journey.FinalTile : journey.CurrentExitTile);

        journey.ActiveWaypoint = targetWp;
        journey.PathRequested = true;

        npc.controller = null;
        npc.temporaryController = null;

        // v8.9.10 Always build the PathFindController stack directly from our 100% viewport-independent full-map A*
        // (checks Back/Buildings/Buildings2/TileIndexProperties without Game1.viewport, identical on active & unattended maps!)
        bool started = false;
        var segPath = ExtractOrComputeSegmentPath(currentLoc, npc.TilePoint, targetWp, npc, precomputedFullPath);
        if (segPath != null && segPath.Count > 1)
        {
            AssignAStarPathController(npc, currentLoc, segPath);
            started = true;
        }

        if (!started && currentLoc is Farm curFarm)
        {
            if (GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(curFarm, npc, profile, targetWp.ToVector2(), gameTick))
            {
                var retryPath = ComputeFullMapAStarPath(curFarm, npc.TilePoint, targetWp, npc);
                if (retryPath != null && retryPath.Count > 1)
                {
                    AssignAStarPathController(npc, curFarm, retryPath);
                }
            }
        }
    }

    private static List<Point>? ExtractOrComputeSegmentPath(
        GameLocation loc,
        Point start,
        Point goal,
        NPC npc,
        List<Point>? fullPath)
    {
        if (fullPath != null && fullPath.Count > 1)
        {
            int startIdx = fullPath.FindIndex(p => p == start);
            int goalIdx = fullPath.FindIndex(p => p == goal);
            if (startIdx >= 0 && goalIdx > startIdx)
            {
                var slice = new List<Point>(goalIdx - startIdx + 1);
                for (int i = startIdx; i <= goalIdx; i++)
                    slice.Add(fullPath[i]);
                return slice;
            }
        }
        return ComputeFullMapAStarPath(loc, start, goal, npc);
    }

    private void TickActiveMultiMapJourney(NPC npc, GrownChildProfile profile, ActiveMultiMapJourney journey, ulong gameTick)
    {
        var currentLoc = npc.currentLocation;
        if (currentLoc == null)
        {
            _activeJourneys.Remove(profile.ChildNpcId);
            _lastObservedJourneyPos.Remove(profile.ChildNpcId);
            return;
        }

        bool onFinalMap = string.Equals(currentLoc.NameOrUniqueName, journey.FinalMap, StringComparison.OrdinalIgnoreCase);

        // If an external warp (event, festival, marriage, sleep, QA) moved the child off the active leg's map,
        // abort the stale journey cleanly so the next schedule tick re-routes from the real current location.
        if (!onFinalMap
            && !string.IsNullOrWhiteSpace(journey.CurrentMap)
            && !string.Equals(currentLoc.NameOrUniqueName, journey.CurrentMap, StringComparison.OrdinalIgnoreCase))
        {
            _activeJourneys.Remove(profile.ChildNpcId);
            _lastObservedJourneyPos.Remove(profile.ChildNpcId);
            _lastAppliedScheduleBlock.Remove(profile.ChildNpcId);
            npc.controller = null;
            npc.Halt();
            return;
        }

        // 1. Inside FinalMap: walk waypoint-by-waypoint physically all the way to FinalTile (ZERO teleport!)
        if (onFinalMap)
        {
            float distFinal = Vector2.Distance(npc.Tile, journey.FinalTile.ToVector2());
            if (distFinal <= 2.2f)
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                npc.Halt();
                npc.controller = null;
                npc.faceDirection(journey.FinalFacing);
                return;
            }

            if (!journey.WalkingToFinalTile)
            {
                journey.CurrentMap = currentLoc.NameOrUniqueName ?? string.Empty;
                journey.WalkingToFinalTile = true;
                journey.LegStartedTick = gameTick;
                journey.LastTile = npc.Tile;
                journey.StuckTicks = 0;
                PlanWaypointsAndStartSegment(npc, profile, currentLoc, journey.FinalTile, journey, gameTick);
                return;
            }

            TickCurrentMapWaypoints(npc, profile, currentLoc, journey.FinalTile, journey, gameTick);
            return;
        }

        // 2. Intermediate Map: walk waypoint-by-waypoint all the way to the REAL border/door exit tile (ZERO mid-Farm teleport!)
        float distExit = Vector2.Distance(npc.Tile, journey.CurrentExitTile.ToVector2());
        bool isWatchedOutdoorExit = currentLoc.IsOutdoors
            && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(currentLoc);
        float exitTriggerDist = isWatchedOutdoorExit ? 1.45f : 2.35f;
        if (distExit <= exitTriggerDist)
        {
            // Abort cleanly if the target shop is closed all day (festival / Wednesday Pierre's) or already past closing hours.
            if (IsShopClosedForEntryNow(journey.CurrentNextMap, Game1.timeOfDay))
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                _lastObservedJourneyPos.Remove(profile.ChildNpcId);
                _lastAppliedScheduleBlock.Remove(profile.ChildNpcId);
                npc.controller = null;
                npc.Halt();
                return;
            }

            // v8.9.4 Natural waiting outside closed shop doors before 09:00 AM (SeedShop, JojaMart, AnimalShop, ScienceHouse):
            // Stand calmly facing North (0) in front of the entrance until 09:00 AM, then walk straight inside!
            if (IsShopDoorClosedBeforeOpening(journey.CurrentNextMap, Game1.timeOfDay))
            {
                journey.WaitingAtClosedDoor = true;
                journey.StuckTicks = 0;
                journey.LegStartedTick = gameTick;
                journey.LastTile = npc.Tile;
                if (npc.controller != null)
                {
                    npc.controller = null;
                    npc.Halt();
                }
                npc.faceDirection(0);
                return;
            }
            journey.WaitingAtClosedDoor = false;

            var nextLoc = Game1.getLocationFromName(journey.CurrentNextMap);
            if (nextLoc == null)
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                return;
            }

            bool isBoatLeg = IsMaritimeBridgeEdge(currentLoc.NameOrUniqueName, nextLoc.NameOrUniqueName);
            bool playDoorSound = !isBoatLeg && (!currentLoc.IsOutdoors || !nextLoc.IsOutdoors);
            if (isBoatLeg && Game1.currentLocation == currentLoc)
            {
                try { currentLoc.playSound("waterSlosh"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MultiMap", swallowedEx); }
                if (BubbleBreathingDirector.Instance.CanStartAmbientSpeech(currentLoc, npc, gameTick))
                {
                    var ownerRef = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, ownerRef);
                    int boatVar = Game1.random.Next(1, 4);
                    string line = I18n.Get($"grown_child.territory.boat_trip.v{boatVar}", new { parentTitle, childName = profile.DisplayName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
                    BubbleBreathingDirector.Instance.RecordSpeech(currentLoc, npc, gameTick, 3600, isPrioritySpeech: false);
                }
            }
            else if (playDoorSound && Game1.currentLocation == currentLoc)
            {
                try { currentLoc.playSound("doorClose"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MultiMap", swallowedEx); }
            }

            Point entryTile = ResolveEntryTileFromAdjacentMap(currentLoc, nextLoc, profile, npc, out int entryFacing);
            npc.controller = null;
            npc.temporaryController = null;
            npc.Halt();
            npc.speed = 2;
            npc.addedSpeed = 0;
            Game1.warpCharacter(npc, nextLoc.NameOrUniqueName, entryTile.ToVector2());
            npc.speed = 2;
            npc.addedSpeed = 0;
            npc.faceDirection(entryFacing);

            if (isBoatLeg && Game1.currentLocation == nextLoc)
            {
                try { nextLoc.playSound("waterSlosh"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MultiMap", swallowedEx); }
            }
            else if (playDoorSound && Game1.currentLocation == nextLoc)
            {
                try { nextLoc.playSound("doorClose"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MultiMap", swallowedEx); }
            }

            _lastObservedJourneyPos[profile.ChildNpcId] = (nextLoc.NameOrUniqueName ?? string.Empty, npc.Position);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Travel] '{profile.DisplayName}' crossed {currentLoc.NameOrUniqueName} -> {nextLoc.NameOrUniqueName} @ ({entryTile.X},{entryTile.Y}) dir={entryFacing} [Final={journey.FinalMap}, Remaining={journey.RemainingMaps.Count}].",
                LogLevel.Trace);

            if (journey.RemainingMaps.Count > 0)
            {
                // v8.9.9/v8.3.0: If returning onto Farm before 21:00 carrying physically picked valley forageables
                // or caught fish (and heading into ChildCottage / FarmHouse), pause the final indoor leg on Farm
                // so MiniFarmService / FisherService walks the child physically to the Shipping Bin first!
                bool hasPendingFarmBinBasket = (profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0)
                    || (profile.FishBasketIds != null && profile.FishBasketIds.Count > 0);
                if ((nextLoc is Farm
                        || string.Equals(nextLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                    && Game1.timeOfDay < 2100
                    && profile.IsIndependent
                    && hasPendingFarmBinBasket
                    && GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(profile, nextLoc)
                    && (string.Equals(journey.FinalMap, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(journey.FinalMap, profile.HomeLocationName, StringComparison.OrdinalIgnoreCase)))
                {
                    _activeJourneys.Remove(profile.ChildNpcId);
                    _lastAppliedScheduleBlock.Remove(profile.ChildNpcId);
                    return;
                }

                if (!BeginNextJourneyLeg(npc, profile, nextLoc, journey, gameTick))
                {
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren][Travel] '{profile.DisplayName}' could not resolve next leg from {nextLoc.NameOrUniqueName} toward {journey.FinalMap}; holding position cleanly.",
                        LogLevel.Trace);
                    _activeJourneys.Remove(profile.ChildNpcId);
                }
            }
            else
            {
                // Entered FinalMap -> keep journey alive so FinalMap ALSO walks waypoint-by-waypoint + unattended!
                if (Vector2.Distance(npc.Tile, journey.FinalTile.ToVector2()) <= 2.0f)
                {
                    _activeJourneys.Remove(profile.ChildNpcId);
                    npc.faceDirection(journey.FinalFacing);
                }
                else
                {
                    journey.CurrentMap = nextLoc.NameOrUniqueName ?? string.Empty;
                    journey.WalkingToFinalTile = true;
                    journey.LegStartedTick = gameTick;
                    journey.LastTile = npc.Tile;
                    journey.StuckTicks = 0;
                    journey.ReplanCount = 0;
                    PlanWaypointsAndStartSegment(npc, profile, nextLoc, journey.FinalTile, journey, gameTick);
                }
            }
            return;
        }

        TickCurrentMapWaypoints(npc, profile, currentLoc, journey.CurrentExitTile, journey, gameTick);
    }

    private void TickCurrentMapWaypoints(
        NPC npc,
        GrownChildProfile profile,
        GameLocation currentLoc,
        Point mapGoal,
        ActiveMultiMapJourney journey,
        ulong gameTick)
    {
        // Auto-open nearby Farm gates so fenced yards never block a walking child!
        NpcActionExecutor.AutoOpenNearbyGate(currentLoc, npc);

        // Advance seamlessly to next waypoint only once truly close to the corner/waypoint (<= 1.25f) so cliff/stair corners are never cut early!
        if (journey.CurrentMapWaypoints.Count > 0
            && Vector2.Distance(npc.Tile, journey.ActiveWaypoint.ToVector2()) <= 1.25f)
        {
            journey.StuckTicks = 0;
            journey.LastTile = npc.Tile;
            StartNextWaypointSegment(npc, profile, currentLoc, journey, precomputedFullPath: null, gameTick);
            return;
        }

        // Track genuine movement progress — ANY movement >= 0.12 tiles resets stuck, replan & leg timers so a walking NPC NEVER times out!
        bool stationary = Vector2.Distance(npc.Tile, journey.LastTile) < 0.12f;
        if (stationary)
            journey.StuckTicks += 10;
        else
        {
            if (Vector2.Distance(npc.Tile, journey.LastTile) >= 1.0f)
                journey.LocalUnwedgeCount = 0;
            journey.StuckTicks = 0;
            journey.ReplanCount = 0;
            journey.LegStartedTick = gameTick;
            journey.LastTile = npc.Tile;
        }

        // v8.9.10 Local same-map anti-wedging rescue (NEVER cross-map teleport, and high tolerance while a player is watching on Farm!):
        bool playerWatchingMap = GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(currentLoc);
        bool standingOnSolid = GetStaticTileMoveCost(currentLoc, npc.TilePoint.X, npc.TilePoint.Y, npc, allowGoalOverride: false) < 0;
        bool nearFinalGoal = journey.WalkingToFinalTile && Vector2.Distance(npc.Tile, journey.FinalTile.ToVector2()) <= 4.5f;
        bool shouldSolidRescue = standingOnSolid && journey.StuckTicks >= (playerWatchingMap ? 60 : 40);
        bool shouldStuckRescue = !nearFinalGoal
            && journey.LocalUnwedgeCount < 2
            && journey.ReplanCount >= (playerWatchingMap ? 6 : 3)
            && journey.StuckTicks >= (playerWatchingMap ? 80 : 30);
        if (shouldSolidRescue || shouldStuckRescue)
        {
            int rescueRadius = playerWatchingMap ? 2 : 3;
            Point? safeLocal = FindNearestStaticPassableTile(currentLoc, npc.TilePoint, npc, maxRadius: rescueRadius);
            if (safeLocal.HasValue && safeLocal.Value != npc.TilePoint)
            {
                npc.controller = null;
                npc.temporaryController = null;
                npc.Halt();
                npc.setTileLocation(safeLocal.Value.ToVector2());
                journey.StuckTicks = 0;
                journey.LocalUnwedgeCount++;
                if (shouldSolidRescue)
                    journey.ReplanCount = 0;
                journey.LastTile = safeLocal.Value.ToVector2();
                PlanWaypointsAndStartSegment(npc, profile, currentLoc, mapGoal, journey, gameTick);
                return;
            }
        }

        // Prevent 6/sec A* replan storm when already stopped at a snapped best-effort tile:
        // if stationary with null controller, wait until StuckTicks >= 50 before replanning!
        bool needsInitialOrNextSegment = !journey.PathRequested
            || (npc.controller == null && (!stationary || journey.CurrentMapWaypoints.Count > 0));

        if (needsInitialOrNextSegment || journey.StuckTicks >= 50)
        {
            if (journey.StuckTicks >= 50 && currentLoc is Farm curFarm)
            {
                GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(curFarm, npc, profile, journey.ActiveWaypoint.ToVector2(), gameTick);
            }

            if (journey.StuckTicks >= 50)
            {
                journey.StuckTicks = 0;
                journey.ReplanCount++;

                // If snapped/best-effort goal in FinalMap is within 4.5 tiles after 6 replans (or blocked after 18 replans), release cleanly!
                if (journey.WalkingToFinalTile
                    && ((journey.ReplanCount >= 6 && Vector2.Distance(npc.Tile, journey.FinalTile.ToVector2()) <= 4.5f)
                        || journey.ReplanCount >= 18))
                {
                    _activeJourneys.Remove(profile.ChildNpcId);
                    npc.Halt();
                    npc.controller = null;
                    npc.faceDirection(journey.FinalFacing);
                    return;
                }

                // Recompute full-map waypoints cleanly from current tile (NEVER teleport!)
                PlanWaypointsAndStartSegment(npc, profile, currentLoc, mapGoal, journey, gameTick);
                return;
            }

            if (journey.CurrentMapWaypoints.Count > 0 && Vector2.Distance(npc.Tile, journey.ActiveWaypoint.ToVector2()) <= 1.6f)
            {
                StartNextWaypointSegment(npc, profile, currentLoc, journey, precomputedFullPath: null, gameTick);
            }
            else
            {
                PlanWaypointsAndStartSegment(npc, profile, currentLoc, mapGoal, journey, gameTick);
            }
        }
    }
}
