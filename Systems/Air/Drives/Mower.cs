using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Races;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>
/// The weeds that close the way of whoever goes on foot. They do not stop the kart: it goes through them and cuts them, and leaves
/// the same as the scythe. The grass that the animals eat is not touched.
/// </summary>
internal static class Mower
{
    /// <summary>How near the kart has to be to a tile to reach what grows on it, in tiles.</summary>
    private const float Reach = Racer.Radius + 0.12f;

    /// <summary>How much of its pace it keeps after each one.</summary>
    private const float Keeps = 0.975f;

    /// <summary>The tiles of a place where there are weeds.</summary>
    internal static HashSet<Point> Of(GameLocation place)
    {
        var weeds = new HashSet<Point>();
        foreach ((Vector2 tile, StardewValley.Object thing) in place.objects.Pairs)
        {
            if (thing.IsWeeds())
                weeds.Add(new Point((int)tile.X, (int)tile.Y));
        }
        return weeds;
    }

    /// <summary>Cuts what the kart touches. Over what is under it when it jumps, it just goes.</summary>
    /// <returns>How many weeds it has cut.</returns>
    internal static int Cut(GameLocation place, HashSet<Point> weeds, Farmer who, Racer kart, Chase chase, Motes motes)
    {
        if (weeds.Count == 0 || kart.IsUp)
            return 0;
        int many = 0, col = (int)MathF.Floor(kart.At.X), row = (int)MathF.Floor(kart.At.Y);
        for (int y = row - 1; y <= row + 1; y++)
        {
            for (int x = col - 1; x <= col + 1; x++)
            {
                float dx = MathF.Max(0f, MathF.Max(x - kart.At.X, kart.At.X - x - 1f)), dy = MathF.Max(0f, MathF.Max(y - kart.At.Y, kart.At.Y - y - 1f));
                if (dx * dx + dy * dy > Reach * Reach || !weeds.Remove(new Point(x, y)))
                    continue;
                Piece? drawn = PieceAt(chase.Island, x, y);
                if (drawn != null)
                    drawn.IsGone = true;
                var tile = new Vector2(x, y);
                if (!place.objects.TryGetValue(tile, out StardewValley.Object? weed) || !weed.IsWeeds())
                    continue;
                int before = place.debris.Count;
                weed.cutWeed(who);
                place.objects.Remove(tile);
                Collect(place, before, who);
                motes.Burst(chase.SpotOf(new Vector2(x + 0.5f, y + 0.6f), 0.45f), 11, 3.1f, 0.62f, 0.13f, DyesOf(drawn), fall: 6.5f);
                kart.Move *= Keeps;
                many++;
            }
        }
        return many;
    }

    /// <summary>What falls goes straight to the backpack, since the kart would leave it behind. What does not fit stays on the ground.</summary>
    private static void Collect(GameLocation place, int from, Farmer who)
    {
        for (int k = place.debris.Count - 1; k >= from; k--)
        {
            Debris fallen = place.debris[k];
            if (fallen.item != null && who.couldInventoryAcceptThisItem(fallen.item) && fallen.collect(who))
                place.debris.RemoveAt(k);
        }
    }

    /// <summary>The drawing of a weed in the world that stands.</summary>
    private static Piece? PieceAt(Island island, int x, int y)
    {
        foreach (Island.Cell cell in island.Cells)
        {
            foreach (Piece piece in cell.Pieces)
            {
                if (piece is { IsGone: false, Shape: Shape.Stand, Half: <= 0.51f, High: <= 1.02f } && MathF.Abs(piece.X - x - 0.5f) < 0.02f && MathF.Abs(piece.Foot - y - 1f) < 0.02f)
                    return piece;
            }
        }
        return null;
    }

    /// <summary>Its bits have its own colors.</summary>
    private static uint[] DyesOf(Piece? weed)
    {
        uint[] dots = weed?.Art.Art[2].Where(static c => c >> 24 >= 200).ToArray() ?? Array.Empty<uint>();
        return dots.Length < 6 ? new[] { Dyes.Of(Dyes.Leaf, 3), Dyes.Of(Dyes.Leaf, 5), Dyes.Of(Dyes.Green, 4) } : Enumerable.Range(0, 6).Select(k => dots[(k * 2 + 1) * dots.Length / 12]).ToArray();
    }
}
