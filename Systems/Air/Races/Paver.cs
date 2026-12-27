using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// Lays a road on a copy of an island: beaten earth of the color of that place, its curbs, planks over the water and a line to start
/// from. What was in the way is not on the copy. The place itself is never touched.
/// </summary>
internal static class Paver
{
    private const int T = Island.T;

    /// <summary>How wide the curb is, and how far its shadow gets, in tiles.</summary>
    private const float Curb = 0.3f, Shadow = 0.5f;

    /// <summary>A road that turns more than this has a curb of two colors; a straight one has only strokes of chalk.</summary>
    private const float Bendy = 0.1f;

    private static readonly uint Red = Ink.Of(226, 68, 58), DarkRed = Ink.Of(176, 40, 44), White = Ink.Of(250, 246, 236), DarkWhite = Ink.Of(206, 200, 196), Black = Ink.Of(48, 44, 58);

    /// <param name="cleared">The tiles where nothing is left standing.</param>
    /// <param name="end">How far along the road the race ends, if it does not end where it begins.</param>
    public static Island Lay(Island from, Turf turf, Track track, HashSet<int> cleared, float end)
    {
        Island island = from.Copy();
        Paint(island, turf, track, EarthOf(from, turf, cleared), end);
        island.Shrink();
        island.Sort(from.Cells.SelectMany(static cell => cell.Pieces).Where(piece => !IsInTheWay(piece, turf, cleared)));
        return island;
    }

    private static bool IsInTheWay(Piece piece, Turf turf, HashSet<int> cleared)
    {
        if (piece.Shape is Shape.House or Shape.Cloud)
            return false;
        int y = (int)MathF.Floor(piece.Foot - 0.4f);
        bool IsCleared(int x) => turf.Inside(x, y) && !Turf.IsHard(turf.At(x, y)) && cleared.Contains(y * turf.Cols + x);
        if (piece.Shape != Shape.Fence)
            return IsCleared((int)MathF.Floor(piece.X));
        // a stretch of a fence takes several tiles, and one of them is enough to cross the track
        for (int x = (int)MathF.Floor(piece.X - piece.Half + 0.1f); x < piece.X + piece.Half - 0.1f; x++)
        {
            if (IsCleared(x))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The color of the paths of that place, a little darker, as earth that many wheels have pressed. If it has none, the one of what
    /// the road goes over, like the sand of a beach; and if that is grass, the one of the paths of the valley.
    /// </summary>
    private static uint EarthOf(Island island, Turf turf, HashSet<int> cleared)
    {
        uint[] small = island.Ground[Island.Levels - 1];
        uint? Mean(IEnumerable<int> tiles, Floor floor)
        {
            long r = 0, g = 0, b = 0, many = 0;
            foreach (int tile in tiles)
            {
                uint c = tile < small.Length ? small[tile] : 0;
                if (turf.Floors[tile] != floor || turf.Lots[tile] != Lot.Open || c >> 24 is Island.Water or Island.Nothing or 0)
                    continue;
                uint red = c & 255, green = c >> 8 & 255, blue = c >> 16 & 255;
                // what is green is grass, whatever the map says; snow is neither green nor brown, and it is fine
                if (red * 100 < green * 104 && green * 100 > blue * 115)
                    continue;
                (r, g, b, many) = (r + red, g + green, b + blue, many + 1);
            }
            return many < 14 ? null : Ink.Of((int)(r / many), (int)(g / many), (int)(b / many));
        }
        return Ink.Shade(Mean(Enumerable.Range(0, turf.Lots.Length), Floor.Earth) ?? Mean(cleared, Floor.Plain) ?? Ink.Of(222, 174, 112), 240);
    }

    private static void Paint(Island island, Turf turf, Track track, uint earth, float end)
    {
        // how far each dot is from the middle of the road, to the right or to the left, and at what height of it
        int left = int.MaxValue, top = int.MaxValue, right = 0, low = 0, rows = island.Rows * T, cols = island.Cols * T;
        for (int k = 0; k < track.Count; k++)
        {
            int reach = (int)((track.Half[k] + Shadow) * T) + 2;
            (left, top) = (Math.Min(left, (int)(track.Line[k].X * T) - reach), Math.Min(top, (int)(track.Line[k].Y * T) - reach));
            (right, low) = (Math.Max(right, (int)(track.Line[k].X * T) + reach), Math.Max(low, (int)(track.Line[k].Y * T) + reach));
        }
        (left, top, right, low) = (Math.Max(0, left), Math.Max(0, top), Math.Min(cols, right), Math.Min(rows, low));
        int wide = right - left, tall = low - top;
        if (wide <= 0 || tall <= 0)
            return;
        var aside = new float[wide * tall];
        var along = new float[wide * tall];
        Array.Fill(aside, 99f);
        int last = track.Closed ? track.Count : track.Count - 1;
        for (int k = 0; k < last; k++)
        {
            Vector2 a = track.Line[k] * T, way = track.Line[track.Index(k + 1)] * T - a;
            float length = MathF.Max(0.01f, way.LengthSquared());
            int reach = (int)((track.Half[k] + Shadow) * T) + 1;
            for (int y = Math.Max(top, (int)(MathF.Min(a.Y, a.Y + way.Y)) - reach); y < Math.Min(low, (int)(MathF.Max(a.Y, a.Y + way.Y)) + reach); y++)
            {
                for (int x = Math.Max(left, (int)(MathF.Min(a.X, a.X + way.X)) - reach); x < Math.Min(right, (int)(MathF.Max(a.X, a.X + way.X)) + reach); x++)
                {
                    float px = x + 0.5f - a.X, py = y + 0.5f - a.Y, t = Math.Clamp((px * way.X + py * way.Y) / length, 0f, 1f), dx = px - way.X * t, dy = py - way.Y * t;
                    float far = MathF.Sqrt(dx * dx + dy * dy) / T;
                    int at = (y - top) * wide + x - left;
                    if (far < MathF.Abs(aside[at]))
                        (aside[at], along[at]) = (way.X * py - way.Y * px < 0f ? -far : far, k + t);
                }
            }
        }

        uint[] ground = island.Ground[0];
        uint[] tones = { Ink.Shade(earth, 238), Ink.Shade(earth, 247), earth, Ink.Mix(earth, White, 26) };
        float step = track.Length / last;
        Parallel.For(0, tall, j =>
        {
            for (int i = 0; i < wide; i++)
            {
                int at = j * wide + i;
                float side = aside[at], far = MathF.Abs(side);
                if (far > Track.Most + Shadow)
                    continue;
                int k = track.Index((int)MathF.Round(along[at])), x = i + left, y = j + top, here = y * cols + x;
                float half = track.Half[k], s = along[at] * step, bend = track.Bend[k];
                uint was = ground[here];
                bool isWater = was >> 24 == Island.Water;
                if (far > half + Shadow || was >> 24 == Island.Nothing)
                    continue;
                uint tone;
                int dice = (int)(Grain.Dice(x, y) * 3f);
                if (far > half + Curb)
                {
                    if (isWater)
                        continue;
                    tone = Ink.Shade(was, 206);
                }
                else if (far > half)
                {
                    bool isEven = ((int)(s / 1.5f) & 1) == 0, isLow = far > half + Curb * 0.62f;
                    if (MathF.Abs(bend) > Bendy)
                        tone = isEven ? isLow ? DarkRed : Red : isLow ? DarkWhite : White;
                    else if (isEven)
                        tone = isLow ? DarkWhite : White;
                    else if (isWater)
                        continue;
                    else
                        tone = Ink.Shade(was, 226);
                }
                else if (s < 1.5f && track.Closed || s >= end && s < end + 1.5f)
                {
                    tone = ((int)(s / 0.375f) + (int)((side + 12f) / 0.375f) & 1) == 0 ? White : Black;
                }
                else if (isWater)
                {
                    float plank = s * 2f % 1f;
                    tone = plank < 0.1f ? Ink.Of(96, 58, 36) : Ink.Of(158 + dice * 5 + ((int)(s * 2f) % 3) * 6, 108 + dice * 4 + ((int)(s * 2f) % 3) * 5, 64);
                }
                else
                {
                    Floor floor = turf.Floors[y / T * turf.Cols + x / T];
                    uint road = tones[(int)(Grain.Cloud(x, y, 11f, 9) * 3.99f)];
                    // a square of stone or a bridge is already a road: it only gets some dust
                    tone = floor is Floor.Stone or Floor.Wood ? Ink.Mix(was, road, 70) : Ink.Mix(was, road, 214);
                    if ((far > half - 0.7f && far < half - 0.45f || far is > 0.5f and < 0.76f) && dice < 2)
                        tone = Ink.Shade(tone, 232);
                }
                ground[here] = tone | 0xff000000u;
            }
        });
    }
}
