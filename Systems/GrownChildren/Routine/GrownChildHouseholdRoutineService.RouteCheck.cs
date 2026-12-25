using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.4.1 A map-by-map route is only real when every map in the middle can be crossed on foot, from the tile where the child
/// arrives to the tile where it leaves. The warp graph alone does not know about closed gates, story barriers of other mods,
/// one-way ledges or fences: a child used to enter such a map and wait at its edge until the evening, every single day.
/// Each crossing is checked once per day (blocked ones again after two in-game hours) with the same A* the child walks with,
/// only for the maps of the route about to be used; a blocked crossing is avoided, or the trip is not started at all.
/// </summary>
public sealed partial class GrownChildHouseholdRoutineService
{
    private const int MaxRouteRepairs = 12;
    private const int BlockedCrossingRecheckTime = 200;
    private const int StallsBeforeAvoidingExit = 3;
    /// <summary>The walker itself accepts an exit from this close, see TickActiveMultiMapJourney.</summary>
    private const float CrossingReachedDistance = 2.5f;

    private static readonly Dictionary<string, (bool Walkable, int CheckedTime)> _mapCrossings = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, int> _exitStallsToday = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _avoidedExitsToday = new(StringComparer.OrdinalIgnoreCase);

    private static void ClearRouteChecks()
    {
        _mapCrossings.Clear();
        _exitStallsToday.Clear();
        _avoidedExitsToday.Clear();
    }

    private static string CrossingKey(string from, string map, string to) => from + ">" + map + ">" + to;

    /// <summary>Shortest route of the graph whose crossings are all walkable; null when there is none.</summary>
    private static List<string>? FindWalkableMapRoute(
        Dictionary<string, List<string>> graph,
        string startMap,
        string destMap,
        GrownChildProfile? profile,
        out bool blockedOnFoot)
    {
        blockedOnFoot = false;
        for (int attempt = 0; attempt < MaxRouteRepairs; attempt++)
        {
            var route = SearchMapRoute(graph, startMap, destMap, useChecks: true);
            if (route == null)
                break;
            if (AreAllCrossingsWalkable(startMap, route, profile))
                return route;
        }
        blockedOnFoot = (_mapCrossings.Count > 0 || _avoidedExitsToday.Count > 0)
            && SearchMapRoute(graph, startMap, destMap, useChecks: false) != null;
        return null;
    }

    /// <summary>Breadth-first search over (arrived from, map) pairs, so a map can be usable from one side and not from another.</summary>
    private static List<string>? SearchMapRoute(Dictionary<string, List<string>> graph, string startMap, string destMap, bool useChecks)
    {
        var queue = new Queue<(string From, string Map)>();
        var parent = new Dictionary<string, (string From, string Map)>(StringComparer.OrdinalIgnoreCase);
        var first = (From: string.Empty, Map: startMap);
        queue.Enqueue(first);
        parent[CrossingKey(string.Empty, startMap, string.Empty)] = first;

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (string.Equals(cur.Map, destMap, StringComparison.OrdinalIgnoreCase))
            {
                var route = new List<string>();
                var node = cur;
                while (node.From.Length > 0)
                {
                    route.Add(node.Map);
                    node = parent[CrossingKey(node.From, node.Map, string.Empty)];
                }
                route.Reverse();
                return route;
            }
            if (!graph.TryGetValue(cur.Map, out var neighbors))
                continue;

            foreach (string next in neighbors)
            {
                if (string.Equals(next, cur.From, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, startMap, StringComparison.OrdinalIgnoreCase))
                    continue;
                string key = CrossingKey(cur.Map, next, string.Empty);
                if (parent.ContainsKey(key))
                    continue;
                if (useChecks
                    && (_avoidedExitsToday.Contains(CrossingKey(string.Empty, cur.Map, next))
                        || (cur.From.Length > 0 && IsKnownBlockedCrossing(CrossingKey(cur.From, cur.Map, next)))))
                    continue;
                parent[key] = cur;
                queue.Enqueue((cur.Map, next));
            }
        }
        return null;
    }

    private static bool IsKnownBlockedCrossing(string key)
        => _mapCrossings.TryGetValue(key, out var known) && !known.Walkable
            && Game1.timeOfDay >= known.CheckedTime && Game1.timeOfDay - known.CheckedTime < BlockedCrossingRecheckTime;

    private static bool AreAllCrossingsWalkable(string startMap, List<string> route, GrownChildProfile? profile)
    {
        GrownChildProfile? walker = null;
        NPC? npc = null;
        for (int i = 0; i + 1 < route.Count; i++)
        {
            string from = i == 0 ? startMap : route[i - 1];
            string key = CrossingKey(from, route[i], route[i + 1]);
            if (_mapCrossings.TryGetValue(key, out var known) && known.Walkable)
                continue;

            if (walker == null && !TryResolveRouteWalker(profile, out walker, out npc))
                return true;
            bool walkable = IsCrossingWalkable(from, route[i], route[i + 1], walker!, npc!);
            _mapCrossings[key] = (walkable, Game1.timeOfDay);
            if (!walkable)
            {
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][Travel] '{route[i]}' cannot be crossed on foot today from '{from}' to '{route[i + 1]}'; looking for another way.",
                    LogLevel.Trace);
                return false;
            }
        }
        return true;
    }

    /// <summary>Any grown child can test a crossing: the result depends on the map, not on who walks it.</summary>
    private static bool TryResolveRouteWalker(GrownChildProfile? preferred, out GrownChildProfile? walker, out NPC? npc)
    {
        walker = preferred;
        npc = preferred != null ? Game1.getCharacterFromName(preferred.ChildNpcId, mustBeVillager: false) : null;
        if (npc != null)
            return true;

        var all = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < all.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(all[i]?.ChildNpcId))
                continue;
            npc = Game1.getCharacterFromName(all[i].ChildNpcId, mustBeVillager: false);
            if (npc == null)
                continue;
            walker = all[i];
            return true;
        }
        return false;
    }

    private static bool IsCrossingWalkable(string fromMap, string map, string toMap, GrownChildProfile profile, NPC npc)
    {
        var from = Game1.getLocationFromName(fromMap);
        var loc = Game1.getLocationFromName(map);
        var to = Game1.getLocationFromName(toMap);
        // Interiors are tiny and always lead back to their own door; unknown maps keep the previous behavior
        if (from == null || to == null || loc?.map == null || !loc.IsOutdoors)
            return true;

        Point entry = ResolveEntryTileFromAdjacentMap(from, loc, profile, npc, out _);
        if (!TryResolveExitTileToAdjacentMap(loc, to, profile, npc, out Point exit))
            return false;
        if (Vector2.Distance(entry.ToVector2(), exit.ToVector2()) <= CrossingReachedDistance)
            return true;

        var path = ComputeFullMapAStarPath(loc, entry, exit, npc, out bool outOfBudget);
        if (outOfBudget)
            return true; // Huge map: not proven blocked, the walker replans on the way
        return path != null && path.Count > 0
            && Vector2.Distance(path[^1].ToVector2(), exit.ToVector2()) <= CrossingReachedDistance;
    }

    /// <summary>
    /// Barriers the static check cannot see (an animal or a machine of another mod standing in the way): after the same child
    /// gave up several times in front of the same outdoor exit, that exit is avoided until tomorrow.
    /// </summary>
    private static void RegisterStalledExit(string childNpcId, ActiveMultiMapJourney journey)
    {
        if (journey.WalkingToFinalTile || string.IsNullOrWhiteSpace(journey.CurrentMap) || string.IsNullOrWhiteSpace(journey.CurrentNextMap)
            || Game1.getLocationFromName(journey.CurrentNextMap)?.IsOutdoors != true)
            return;

        string exit = CrossingKey(string.Empty, journey.CurrentMap, journey.CurrentNextMap);
        string key = childNpcId + exit;
        int stalls = _exitStallsToday.TryGetValue(key, out int before) ? before + 1 : 1;
        _exitStallsToday[key] = stalls;
        if (stalls < StallsBeforeAvoidingExit || !_avoidedExitsToday.Add(exit))
            return;

        _valleyReachabilityCache.Clear();
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Travel] The way from '{journey.CurrentMap}' to '{journey.CurrentNextMap}' stays blocked; avoiding it until tomorrow.",
            LogLevel.Trace);
    }
}
