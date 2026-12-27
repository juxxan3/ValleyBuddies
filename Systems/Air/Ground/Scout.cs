using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>
/// The hat cloud looks for a good spot for a strip: flat, open, with nothing above it and near where people live. Never where the
/// neighbors walk, before a door or where somebody stands today, and never where one could not go around it. In the towns it is
/// demanding; where there is little room it asks for less and less, until something fits.
/// </summary>
internal static class Scout
{
    private const byte Shut = 0, Walkable = 1, Free = 2;

    /// <summary>
    /// What it asks for: only grass; bare earth too; a little nearer to the doors; on stones; a corner that is only open at its front;
    /// and, if there is nothing else, where the way gets narrow but one can still go by.
    /// </summary>
    private const int Choosy = 0, Earthy = 1, Near = 2, Stony = 3, Tight = 4, Narrow = 5;

    /// <summary>How far apart two spots are, to be worth choosing between them; and how long the ways of the neighbors can be looked for, in milliseconds.</summary>
    private const int Apart = 13, Patience = 110;

    /// <summary>What is not there every day, or is not there yet: the road of the bus, the tracks of the train, a theater, a beach house, a contest.</summary>
    private static readonly (string Place, Rectangle Area)[] Reserved =
    {
        ("BusStop", new(0, 5, 400, 6)), ("Desert", new(0, 23, 400, 6)), ("Railroad", new(0, 39, 400, 7)),
        ("Town", new(46, 11, 15, 17)), ("Town", new(84, 41, 27, 15)), ("Town", new(51, 65, 5, 6)), ("Town", new(57, 68, 17, 5)),
        ("Forest", new(53, 2, 7, 6)), ("Forest", new(83, 97, 24, 12)), ("Forest", new(63, 43, 11, 5)), ("Beach", new(11, 3, 16, 5)),
        ("IslandSouth", new(9, 15, 26, 16)), ("IslandNorth", new(31, 52, 4, 3)), ("IslandNorth", new(32, 64, 9, 10)),
        ("IslandWest", new(71, 29, 10, 13)), ("IslandWest", new(90, 38, 2, 2)), ("IslandWest", new(95, 30, 3, 4))
    };

    /// <param name="island">The same place already raised, to know which tiles have the same height.</param>
    /// <param name="isPost">It is not for a strip but for a post, that takes up one tile: it can be nearer to everything.</param>
    /// <returns>The corners of the best spots, the best one first.</returns>
    public static List<Point> Look(GameLocation place, Island? island, int most = 6, bool isPost = false)
    {
        int cols = place.Map.Layers[0].LayerWidth, rows = place.Map.Layers[0].LayerHeight;
        (int wide, int tall) = Strip.SizeOf(isPost);
        int edge = isPost ? 2 : 3;
        var kind = new byte[cols * rows];
        var ground = new string?[cols * rows];
        int grass = 0, free = 0;
        List<Rectangle> kept = Reserved.Where(each => each.Place == place.NameOrUniqueName).Select(static each => each.Area).ToList();
        if (place is Forest forest && forest.GetTravelingMerchantCartTile() is var cart)
            kept.Add(new Rectangle(cart.X - 1, cart.Y - 3, 11, 7));
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                byte is_ = KindOf(place, x, y);
                if (is_ == Free && kept.Exists(each => each.Contains(x, y)))
                    is_ = Walkable;
                string? type = is_ == Shut ? null : place.doesTileHaveProperty(x, y, "Type", "Back");
                kind[y * cols + x] = is_;
                ground[y * cols + x] = type;
                free += is_ == Free ? 1 : 0;
                grass += is_ == Free && type == "Grass" ? 1 : 0;
            }
        }

        bool isGreen = grass * 100 > free * 14;
        List<(Point At, bool IsDoor)> doors = Doors(place, cols, rows);
        List<Point> stops = Stops(place);
        List<int> starts = Starts(place, kind, cols, rows);
        bool[] reached = Reach(starts, kind, cols, rows, null), ways = Ways(place, doors, stops, cols, rows);
        byte[] leaves = Leaves(place, cols, rows);
        Vector2 heart = doors.Count > 2 ? new Vector2((float)doors.Average(static each => each.At.X), (float)doors.Average(static each => each.At.Y)) : new Vector2(cols / 2f, rows / 2f);

        var chosen = new List<Point>();
        for (int ease = Choosy; ease <= Narrow && chosen.Count < (ease == Earthy ? 3 : 1); ease++)
        {
            var good = new List<(Point At, float Score)>();
            for (int y = edge; y < rows - tall - edge; y++)
            {
                for (int x = edge; x < cols - wide - edge; x++)
                {
                    if (Suits(x, y, ease) && Score(x, y, ease) is { } score)
                        good.Add((new Point(x, y), score));
                }
            }
            foreach ((Point at, _) in good.OrderByDescending(static each => each.Score))
            {
                if (chosen.Count == most)
                    break;
                if (chosen.TrueForAll(each => Math.Abs(each.X - at.X) + Math.Abs(each.Y - at.Y) >= Apart) && (ease < Tight || !Splits(at, ease == Tight ? 1 : 0)))
                    chosen.Add(at);
            }
        }
        return chosen;

        // where there is grass, whatever is bare earth is a path that people have made
        bool IsPath(int at) => kind[at] != Shut && (ground[at] is "Stone" or "Wood" || isGreen && ground[at] != "Grass");

        // everything under it is free and flat, and around it one can walk
        bool Suits(int x, int y, int ease)
        {
            for (int j = -1; j <= tall; j++)
            {
                for (int i = -1; i <= wide; i++)
                {
                    int at = (y + j) * cols + x + i;
                    if (i < 0 || j < 0 || i == wide || j == tall)
                    {
                        if (kind[at] == Shut && (ease < Tight || j == tall && i >= 0 && i < wide))
                            return false;
                        continue;
                    }
                    if (kind[at] != Free || ways[at] || ease == Choosy && IsPath(at) || ease < Stony && ground[at] is "Stone" or "Wood")
                        return false;
                    if (island != null && island.High.Length == kind.Length && island.High[at] != island.High[y * cols + x])
                        return false;
                }
            }
            return reached[(y + tall) * cols + x + (isPost ? 0 : 1)];
        }

        float? Score(int x, int y, int ease)
        {
            var middle = new Vector2(x + wide / 2f, y + tall / 2f);
            float less = ease >= Near ? 1.4f : 0f, halfWide = wide / 2f, halfTall = tall / 2f;
            foreach ((Point at, bool isDoor) in doors)
            {
                // a door needs room before it; a sign or a mailbox, only that one can get to it
                float dx = MathF.Abs(at.X + 0.5f - middle.X) + less, dy = MathF.Abs(at.Y + 0.5f - middle.Y) + less;
                if (isDoor ? dx < halfWide + 3.5f && dy < halfTall + 3.5f : dx < halfWide + 1.7f + less && dy < halfTall + 1.7f + less)
                    return null;
            }
            foreach (Point stop in stops)
            {
                if (MathF.Abs(stop.X + 0.5f - middle.X) < halfWide + 1.1f && MathF.Abs(stop.Y + 0.5f - middle.Y) < halfTall + 1.1f)
                    return null;
            }
            int open = 0, all = 0;
            float way = 9f;
            for (int j = -6; j <= 6; j++)
            {
                for (int i = -7; i <= 7; i++)
                {
                    int tx = (int)middle.X + i, ty = (int)middle.Y + j;
                    if (tx < 0 || ty < 0 || tx >= cols || ty >= rows)
                        continue;
                    int at = ty * cols + tx;
                    all++;
                    open += kind[at] == Shut ? 0 : 1;
                    if (ways[at] || IsPath(at))
                        way = MathF.Min(way, MathF.Sqrt(i * i + j * j));
                }
            }
            int hidden = isPost && kind[(y + tall) * cols + x] != Free ? 3 : 0;         // whoever gets off should be seen too
            for (int j = 0; j < tall; j++)
            {
                for (int i = 0; i < wide; i++)
                    hidden += leaves[(y + j) * cols + x + i];
            }
            if (hidden > (isPost ? 0 : 4) && ease < Stony)
                return null;
            return open * 3f / all - MathF.Abs(way - (isPost ? 2.5f : 4.5f)) * 0.12f - Vector2.Distance(middle, heart) / MathF.Max(cols, rows) * 1.6f - hidden * 0.16f;
        }

        // whether somewhere could not be reached any more with a strip there, and as many tiles around it as said
        bool Splits(Point corner, int around)
        {
            var taken = new Rectangle(corner.X - around, corner.Y - around, wide + 2 * around, tall + 2 * around);
            bool[] left = Reach(starts, kind, cols, rows, taken);
            int lost = 0;
            for (int k = 0; k < reached.Length; k++)
                lost += reached[k] && !left[k] ? 1 : 0;
            return lost > taken.Width * taken.Height + 2;
        }
    }

    /// <summary>What the trees and the bushes would hide of a strip that were behind them. A tree can be cut; a bush stays there forever.</summary>
    private static byte[] Leaves(GameLocation place, int cols, int rows)
    {
        var leaves = new byte[cols * rows];
        void Cover(TerrainFeature plant, byte much)
        {
            Rectangle over = plant.getRenderBounds();
            for (int y = Math.Max(0, over.Top / 64); y < Math.Min(rows, over.Bottom / 64); y++)
            {
                for (int x = Math.Max(0, over.Left / 64); x < Math.Min(cols, over.Right / 64); x++)
                    leaves[y * cols + x] = Math.Max(leaves[y * cols + x], much);
            }
        }
        foreach (TerrainFeature plant in place.terrainFeatures.Values)
        {
            if (plant is Tree or FruitTree)
                Cover(plant, 1);
        }
        foreach (LargeTerrainFeature plant in place.largeTerrainFeatures)
        {
            if (plant is Bush)
                Cover(plant, 3);
        }
        return leaves;
    }

    private static byte KindOf(GameLocation place, int x, int y)
    {
        var tile = new Vector2(x, y);
        if (place.isWaterTile(x, y) || !place.hasTileAt(x, y, "Back") || place.doesTileHaveProperty(x, y, "Passable", "Back") != null)
            return Shut;
        bool wall = place.hasTileAt(x, y, "Buildings");
        if (wall && place.doesTileHaveProperty(x, y, "Passable", "Buildings") == null && place.doesTileHaveProperty(x, y, "Shadow", "Buildings") == null)
            return Shut;
        if (place.IsTileOccupiedBy(tile, ~(CollisionMask.Characters | CollisionMask.Farmers | CollisionMask.Flooring)))
            return Shut;
        return wall || place.hasTileAt(x, y, "Front") || place.hasTileAt(x, y, "AlwaysFront") || place.terrainFeatures.ContainsKey(tile) ? Walkable : Free;
    }

    /// <summary>Where one goes in and out, and whatever can be touched.</summary>
    private static List<(Point At, bool IsDoor)> Doors(GameLocation place, int cols, int rows)
    {
        var all = new List<(Point, bool)>();
        foreach (Warp warp in place.warps)
            all.Add((new Point(warp.X, warp.Y), true));
        foreach (Point door in place.doors.Keys)
            all.Add((door, true));
        foreach (Building building in place.buildings)
        {
            Point door = building.getPointForHumanDoor();
            if (building.GetIndoors() != null && door.X >= 0)
                all.Add((door, true));
        }
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                if (place.hasTileAt(x, y, "Buildings") && place.doesTileHaveProperty(x, y, "Action", "Buildings") is { } action)
                    all.Add((new Point(x, y), action.Contains("Warp", StringComparison.OrdinalIgnoreCase) || action.Contains("Door", StringComparison.OrdinalIgnoreCase)));
            }
        }
        return all;
    }

    /// <summary>Where the neighbors stop today.</summary>
    private static List<Point> Stops(GameLocation place)
    {
        var all = new List<Point>();
        Utility.ForEachVillager(who =>
        {
            if (who.Schedule != null)
            {
                foreach (SchedulePathDescription stop in who.Schedule.Values)
                {
                    if (stop.targetLocationName == place.NameOrUniqueName && !all.Contains(stop.targetTile))
                        all.Add(stop.targetTile);
                }
            }
            return true;
        });
        return all;
    }

    /// <summary>
    /// Where the neighbors walk: the game is asked for the way from each exit and each door to all the others, and to where somebody
    /// stops today. A strip is solid, and nobody would know how to go around it.
    /// </summary>
    private static bool[] Ways(GameLocation place, List<(Point At, bool IsDoor)> doors, List<Point> stops, int cols, int rows)
    {
        var ways = new bool[cols * rows];
        var ends = new List<Point>();
        foreach ((Point at, bool isDoor) in doors)
        {
            var end = new Point(Math.Clamp(at.X, 0, cols - 1), Math.Clamp(at.Y, 0, rows - 1));
            if (isDoor && ends.TrueForAll(each => Math.Abs(each.X - end.X) + Math.Abs(each.Y - end.Y) > 4))
                ends.Add(end);
        }
        var clock = Stopwatch.StartNew();
        for (int k = 0; k < ends.Count; k++)
        {
            foreach (Point to in ends.Skip(k + 1))
                Walk(ends[k], to);
        }
        foreach (Point stop in stops)
        {
            if (ends.Count > 0)
                Walk(ends.MinBy(each => Math.Abs(each.X - stop.X) + Math.Abs(each.Y - stop.Y)), stop);
        }
        return ways;

        void Walk(Point from, Point to)
        {
            if (clock.ElapsedMilliseconds > Patience)
                return;
            foreach (Point step in PathFindController.findPathForNPCSchedules(from, to, place, 30000, null) ?? new Stack<Point>())
            {
                if (step.X >= 0 && step.Y >= 0 && step.X < cols && step.Y < rows)
                    ways[step.Y * cols + step.X] = true;
            }
        }
    }

    /// <summary>Whether one can be on that tile today.</summary>
    internal static bool CanStand(GameLocation place, Point tile) =>
        tile.X >= 0 && tile.Y >= 0 && tile.X < place.Map.Layers[0].LayerWidth && tile.Y < place.Map.Layers[0].LayerHeight && KindOf(place, tile.X, tile.Y) != Shut;

    /// <summary>
    /// From where one starts to walk there: its exits, its doors and wherever one appears on coming from another place. There are places
    /// that one enters in some other way of their own; of those, only its widest piece of ground is taken.
    /// </summary>
    private static List<int> Starts(GameLocation place, byte[] kind, int cols, int rows)
    {
        var starts = new List<int>();
        void Add(int x, int y)
        {
            if (x >= 0 && y >= 0 && x < cols && y < rows && kind[y * cols + x] != Shut)
                starts.Add(y * cols + x);
        }
        foreach (Warp warp in place.warps)
        {
            for (int k = 0; k < 9; k++)
                Add(Math.Clamp(warp.X, 0, cols - 1) + k % 3 - 1, Math.Clamp(warp.Y, 0, rows - 1) + k / 3 - 1);
        }
        foreach (Point door in place.doors.Keys)
            Add(door.X, door.Y + 1);
        foreach (GameLocation other in Game1.locations)
        {
            foreach (Warp warp in other.warps)
            {
                if (warp.TargetName == place.NameOrUniqueName)
                    Add(warp.TargetX, warp.TargetY);
            }
        }
        if (Reach(starts, kind, cols, rows, null).Count(static each => each) > 24)
            return starts;

        var seen = new bool[kind.Length];
        int most = 0;
        for (int k = 0; k < kind.Length; k++)
        {
            if (seen[k] || kind[k] == Shut)
                continue;
            bool[] piece = Reach(new List<int> { k }, kind, cols, rows, null);
            int size = 0;
            for (int at = 0; at < piece.Length; at++)
            {
                seen[at] |= piece[at];
                size += piece[at] ? 1 : 0;
            }
            if (size > most)
                (most, starts) = (size, new List<int> { k });
        }
        return starts;
    }

    /// <summary>Everywhere one can walk to from there.</summary>
    /// <param name="taken">Something that is not there yet.</param>
    private static bool[] Reach(List<int> starts, byte[] kind, int cols, int rows, Rectangle? taken)
    {
        var reached = new bool[cols * rows];
        var next = new Queue<int>();
        void Step(int x, int y)
        {
            if (x < 0 || y < 0 || x >= cols || y >= rows || reached[y * cols + x] || kind[y * cols + x] == Shut || taken is { } area && area.Contains(x, y))
                return;
            reached[y * cols + x] = true;
            next.Enqueue(y * cols + x);
        }
        foreach (int start in starts)
            Step(start % cols, start / cols);
        while (next.TryDequeue(out int at))
        {
            int x = at % cols, y = at / cols;
            Step(x - 1, y);
            Step(x + 1, y);
            Step(x, y - 1);
            Step(x, y + 1);
        }
        return reached;
    }
}
