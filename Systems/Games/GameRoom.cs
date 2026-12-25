using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Walking;

namespace ValleyBuddies.Systems.Games;

/// <summary>Looks for a place to play around the farmer: a clear field, or a shore with water in front of it.</summary>
internal static class GameRoom
{
    /// <summary>
    /// A shore: where each one stands, where the stones go, and for each of the two how far the water is and how many tiles of
    /// it there are.
    /// </summary>
    internal readonly record struct Shore(Point Stand, Point Mate, Point Way, int Gap, int Run, int MateGap, int MateRun);

    private const int Reach = 11;

    // ------------------------------------------------------------------ the ground
    /// <summary>
    /// The tiles where the farmer can walk to from where they are, in this piece of the map. On the maps of the game the water
    /// far from the shore can be stepped on, because nobody can get there: so it is never enough to ask about one tile.
    /// </summary>
    private static bool[,] Within(GameLocation place, NPC who, Point home, Rectangle piece)
    {
        var reached = new bool[piece.Width, piece.Height];
        if (!piece.Contains(home))
            return reached;
        var next = new Queue<Point>();
        reached[home.X - piece.X, home.Y - piece.Y] = true;
        next.Enqueue(home);
        while (next.TryDequeue(out Point at))
        {
            for (int side = 0; side < 4; side++)
            {
                var tile = new Point(at.X + (side == 1 ? 1 : side == 3 ? -1 : 0), at.Y + (side == 2 ? 1 : side == 0 ? -1 : 0));
                if (!piece.Contains(tile) || reached[tile.X - piece.X, tile.Y - piece.Y] || !IsGround(place, who, tile))
                    continue;
                reached[tile.X - piece.X, tile.Y - piece.Y] = true;
                next.Enqueue(tile);
            }
        }
        return reached;
    }

    /// <summary>Solid ground: water only counts with a bridge or a pier on it.</summary>
    private static bool IsGround(GameLocation place, NPC who, Point tile) =>
        NpcActionExecutor.IsTileWalkable(place, tile, who) && (!place.isWaterTile(tile.X, tile.Y) || place.hasTileAt(tile.X, tile.Y, "Buildings"));

    // ------------------------------------------------------------------ a clear field
    /// <summary>The first of these sizes that fits: away from the games of the others, or among them if nothing else is left.</summary>
    internal static Rectangle? Field(GameLocation place, NPC who, Vector2 near, params Point[] sizes)
    {
        bool isShared = GameFloor.IsShared(place);
        foreach (Point size in sizes)
        {
            if (Field(place, who, near, size.X, size.Y, isShared) is { } room)
                return room;
        }
        if (!isShared)
            return null;
        foreach (Point size in sizes)
        {
            if (Field(place, who, near, size.X, size.Y, isAlone: false) is { } room)
                return room;
        }
        return null;
    }

    /// <summary>
    /// The nearest field of this size where one can stand anywhere, in tiles. Under the trees, behind a house or among people it
    /// is worse, because the game would be hidden.
    /// </summary>
    private static Rectangle? Field(GameLocation place, NPC who, Vector2 near, int wide, int tall, bool isAlone)
    {
        var home = new Point((int)(near.X / 64f), (int)(near.Y / 64f));
        int left = home.X - Reach - wide / 2, top = home.Y - Reach - tall / 2, across = Reach * 2 + wide + 1, down = Reach * 2 + tall + 1;
        var hard = new int[across + 1, down + 1];
        var hidden = new int[across + 1, down + 1];
        bool[,] covered = Covered(place, left, top, across, down), reached = Within(place, who, home, new Rectangle(left, top, across, down));
        for (int y = 0; y < down; y++)
        {
            for (int x = 0; x < across; x++)
            {
                bool free = reached[x, y] && IsGround(place, who, new Point(left + x, top + y)) && !Stride.Tender(place, Middle(new Point(left + x, top + y))) && !(isAlone && GameFloor.Has(place, left + x, top + y));
                hard[x + 1, y + 1] = (free ? 0 : 1) + hard[x, y + 1] + hard[x + 1, y] - hard[x, y];
                hidden[x + 1, y + 1] = (covered[x, y] ? 1 : 0) + hidden[x, y + 1] + hidden[x + 1, y] - hidden[x, y];
            }
        }

        static int Sum(int[,] all, int x, int y, int w, int h) => all[x + w, y + h] - all[x, y + h] - all[x + w, y] + all[x, y];

        Rectangle? best = null;
        float least = float.MaxValue;
        for (int y = 0; y + tall <= down; y++)
        {
            for (int x = 0; x + wide <= across; x++)
            {
                if (Sum(hard, x, y, wide, tall) > 0)
                    continue;
                var middle = new Vector2(left + x + wide / 2f, top + y + tall / 2f);
                float cost = Vector2.Distance(middle, near / 64f) + Sum(hidden, x, y, wide, tall) * 0.9f + Crowd(place, who, new Rectangle(left + x, top + y, wide, tall)) * 2f;
                if (cost < least)
                    (best, least) = (new Rectangle(left + x, top + y, wide, tall), cost);
            }
        }
        // under a whole wood nothing would be seen
        return least < wide * tall * 0.9f * 0.4f + Reach ? best : null;
    }

    private static Vector2 Middle(Point tile) => new(tile.X * 64 + 32, tile.Y * 64 + 32);

    private static int Crowd(GameLocation place, NPC who, Rectangle field)
    {
        int people = 0;
        foreach (NPC somebody in place.characters)
        {
            if (!ReferenceEquals(somebody, who) && !somebody.IsInvisible && field.Contains(somebody.TilePoint))
                people++;
        }
        foreach (Farmer farmer in place.farmers)
        {
            if (!farmer.IsLocalPlayer && field.Contains(farmer.TilePoint))
                people++;
        }
        return people;
    }

    /// <summary>The tiles that treetops, roofs and whatever the map draws in front would hide.</summary>
    private static bool[,] Covered(GameLocation place, int left, int top, int across, int down)
    {
        var covered = new bool[across, down];
        void Mark(int x, int y, int wide, int tall)
        {
            for (int py = Math.Max(0, y - top); py < Math.Min(down, y - top + tall); py++)
            {
                for (int px = Math.Max(0, x - left); px < Math.Min(across, x - left + wide); px++)
                    covered[px, py] = true;
            }
        }

        for (int y = 0; y < down; y++)
        {
            for (int x = 0; x < across; x++)
                covered[x, y] = place.hasTileAt(left + x, top + y, "AlwaysFront") || place.hasTileAt(left + x, top + y, "Front");
        }
        foreach (var pair in place.terrainFeatures.Pairs)
        {
            if (pair.Value is Tree { stump.Value: false } tree && tree.growthStage.Value >= 5 || pair.Value is FruitTree { stump.Value: false } fruit && fruit.growthStage.Value >= 4)
                Mark((int)pair.Key.X - 1, (int)pair.Key.Y - 5, 3, 5);
        }
        foreach (Building building in place.buildings)
            Mark(building.tileX.Value, building.tileY.Value - 3, building.tilesWide.Value, 3);
        return covered;
    }

    // ------------------------------------------------------------------ by the water
    /// <summary>
    /// A place on the shore for two, with the longest stretch of water in front. Level is better than up or down, because the
    /// jumps of the stone are seen from the side.
    /// </summary>
    internal static Shore? FindShore(GameLocation place, NPC who, Vector2 near)
    {
        const int across = 10, down = 8, beyond = 15;
        var home = new Point((int)(near.X / 64f), (int)(near.Y / 64f));
        var piece = new Rectangle(home.X - across - beyond, home.Y - down - beyond, (across + beyond) * 2 + 1, (down + beyond) * 2 + 1);
        bool[,]? covered = null, reached = null;                    // only looked for if there is water at all

        bool IsHidden(int x, int y) => (covered ??= Covered(place, piece.X, piece.Y, piece.Width, piece.Height))[x - piece.X, y - piece.Y];

        // on foot, and not behind a roof where nobody would see who throws: from the shoes to the hair
        bool Suits(Point feet) => (reached ??= Within(place, who, home, piece))[feet.X - piece.X, feet.Y - piece.Y]
            && !Stride.Tender(place, Middle(feet)) && !IsHidden(feet.X, feet.Y) && !IsHidden(feet.X, feet.Y - 1) && !GameFloor.Has(place, feet.X, feet.Y);

        // how far the water is from somebody, and how much of it can be seen from there
        (int Gap, int Run) Water(Point stand, Point way)
        {
            int gap = place.isTileFishable(stand.X + way.X, stand.Y + way.Y) ? 1 : place.isTileFishable(stand.X + way.X * 2, stand.Y + way.Y * 2) ? 2 : 0;
            if (gap == 0)
                return (0, 0);
            int run = 0, longest = way.X != 0 ? 13 : 9;
            while (run < longest && place.isTileFishable(stand.X + way.X * (gap + run), stand.Y + way.Y * (gap + run)) && !IsHidden(stand.X + way.X * (gap + run), stand.Y + way.Y * (gap + run)))
                run++;
            return (gap, run);
        }

        Shore? best = null;
        float most = 0f;
        for (int dy = -down; dy <= down; dy++)
        {
            for (int dx = -across; dx <= across; dx++)
            {
                var stand = new Point(home.X + dx, home.Y + dy);
                float far = MathF.Sqrt(dx * dx + dy * dy);
                for (int side = 0; side < 4; side++)
                {
                    var way = new Point(side == 1 ? 1 : side == 3 ? -1 : 0, side == 2 ? 1 : side == 0 ? -1 : 0);
                    (int gap, int run) = Water(stand, way);
                    if (run < 5 || !Suits(stand))
                        continue;
                    // the other one at the side, on the shore too: with a tile between them nobody hides anybody
                    for (int seat = 0; seat < 4; seat++)
                    {
                        int apart = seat < 2 ? 2 : 1, hand = seat % 2 == 0 ? 1 : -1;
                        var mate = new Point(stand.X + way.Y * hand * apart, stand.Y + way.X * hand * apart);
                        (int mateGap, int mateRun) = Water(mate, way);
                        if (mateRun < 5 || !Suits(mate))
                            continue;
                        float worth = Math.Min(run, mateRun) * 1.1f + (way.X != 0 ? 3f : 0f) + (apart == 2 ? 1.2f : 0f) - far * 0.75f - (gap + mateGap) * 0.35f - Math.Abs(run - mateRun) * 0.15f;
                        if (best == null || worth > most)
                            (best, most) = (new Shore(stand, mate, way, gap, run, mateGap, mateRun), worth);
                    }
                }
            }
        }
        return best;
    }

    /// <summary>Whether there is a shore good enough close by, to offer the game.</summary>
    internal static bool HasShore(GameLocation place, NPC who, Vector2 near) => FindShore(place, who, near) != null;
}
