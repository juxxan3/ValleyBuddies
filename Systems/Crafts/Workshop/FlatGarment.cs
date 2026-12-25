using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// Shirts and trousers laid out flat, as whoever cuts them sees them on the table: with their sleeves, their legs, their
/// waistband and their stitches. In the bag they are a handful of squares, and from near that says little.
/// </summary>
internal sealed class FlatGarment
{
    private enum Look { Legs, Skirt, Pleats, Fringe, Dress }

    private sealed record Cut(Look Look, Vector2[] Corners);

    /// <summary>Half of the cloth on the table: the corners are counted from its middle.</summary>
    internal const float Half = 64f;

    private static readonly Color Dark = new(30, 12, 32), Brass = new(255, 214, 96);

    /// <summary>One for each cut of the tailor, in the same order: a new cut needs its corners here as well.</summary>
    private static readonly Cut[] Cuts =
    {
        new(Look.Legs, Of(-27, -50, 27, -50, 35, 50, 9, 50, 0, -8, -9, 50, -35, 50)),                       // trousers
        new(Look.Legs, Of(-30, -32, 30, -32, 42, 34, 8, 34, 0, 2, -8, 34, -42, 34)),                        // shorts
        new(Look.Dress, Of(-19, -52, 19, -52, 16, -18, 46, 52, -46, 52, -16, -18)),                         // long dress
        new(Look.Skirt, Of(-22, -36, 22, -36, 46, 34, 0, 42, -46, 34)),                                     // skirt
        new(Look.Pleats, Of(-24, -34, 24, -34, 45, 36, -45, 36)),                                           // pleated skirt
        new(Look.Legs, Of(-23, -52, 23, -52, 25, 52, 7, 52, 0, -10, -7, 52, -25, 52)),                      // tight
        new(Look.Legs, Of(-28, -48, 28, -48, 50, 42, 42, 50, 13, 50, 0, -4, -13, 50, -42, 50, -50, 42)),    // baggy
        new(Look.Dress, Of(-21, -50, 21, -50, 18, -16, 40, 50, -40, 50, -18, -16)),                         // simple dress
        new(Look.Legs, Of(-30, -50, 30, -50, 42, 50, 11, 50, 0, -4, -11, 50, -42, 50)),                     // relaxed trousers
        new(Look.Legs, Of(-33, -34, 33, -34, 50, 34, 10, 34, 0, 0, -10, 34, -50, 34)),                      // relaxed shorts
        new(Look.Legs, Of(-28, -30, 28, -30, 38, 30, 8, 30, 0, 4, -8, 30, -38, 30)),                        // short shorts
        new(Look.Legs, Of(-30, -32, 30, -32, 46, 26, 30, 38, 9, 30, 0, 2, -9, 30, -30, 38, -46, 26)),       // puffed shorts
        new(Look.Legs, Of(-24, -44, 26, -44, 36, 46, 10, 46, 1, -4, -8, 46, -34, 46, -30, 8, -58, -8, -27, -16)),   // with a tail
        new(Look.Fringe, Of(-24, -34, 24, -34, 46, 36, 30, 22, 16, 44, 0, 24, -16, 44, -30, 22, -46, 36)),  // grass
        new(Look.Fringe, Of(-26, -32, 26, -32, 50, 24, 26, 44, 13, 24, 0, 44, -13, 24, -26, 44, -50, 24)),  // leaves
        new(Look.Legs, Of(-24, -46, 24, -46, 52, 12, 28, 48, 12, 48, 0, 2, -12, 48, -28, 48, -52, 12)),     // balloon
    };

    private FlatGarment(Color[] pixels, int wide, int tall)
    {
        (Pixels, Wide, Tall) = (pixels, wide, tall);
    }

    internal Color[] Pixels { get; }

    internal int Wide { get; }

    internal int Tall { get; }

    private static Vector2[] Of(params int[] numbers)
    {
        var corners = new Vector2[numbers.Length / 2];
        for (int i = 0; i < corners.Length; i++)
            corners[i] = new Vector2(numbers[i * 2], numbers[i * 2 + 1]);
        return corners;
    }

    private static Cut CutOf(Bench bench)
    {
        int cuts = bench.Trade is ICraftTwoWays two ? two.Cuts : Cuts.Length;
        return Cuts[Math.Clamp(bench.Design.Mold % cuts, 0, Cuts.Length - 1)];
    }

    /// <summary>The way of the scissors around trousers, skirts and dresses, counted from the middle of the cloth.</summary>
    internal static IReadOnlyList<Vector2> Around(Bench bench) => CutOf(bench).Corners;

    /// <summary>The garment as large as it fits, never larger than it is cut; nothing for what is not sewn.</summary>
    internal static FlatGarment? Lay(Bench bench, int mostWide, int mostTall) => bench.Trade.Key switch
    {
        "pants" => Legs(bench, mostWide, mostTall),
        "shirt" => Shirt(bench, mostWide, mostTall),
        _ => null,
    };

    internal static bool Holds(IReadOnlyList<Vector2> corners, float x, float y)
    {
        bool isIn = false;
        for (int i = 0, j = corners.Count - 1; i < corners.Count; j = i++)
        {
            if (corners[i].Y > y != corners[j].Y > y && x < (corners[j].X - corners[i].X) * (y - corners[i].Y) / (corners[j].Y - corners[i].Y) + corners[i].X)
                isIn = !isIn;
        }
        return isIn;
    }

    /// <summary>A little towards white, or towards the dark.</summary>
    private static Color Tone(Color color, float way) => way >= 0f ? Color.Lerp(color, Color.White, way) : Color.Lerp(color, Dark, -way);

    // ------------------------------------------------------------------ trousers, skirts and dresses
    private static FlatGarment Legs(Bench bench, int mostWide, int mostTall)
    {
        Cut cut = CutOf(bench);
        float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
        foreach (Vector2 corner in cut.Corners)
            (left, top, right, bottom) = (Math.Min(left, corner.X), Math.Min(top, corner.Y), Math.Max(right, corner.X), Math.Max(bottom, corner.Y));
        float size = Math.Min(1f, Math.Min((mostWide - 2) / (right - left), (mostTall - 2) / (bottom - top)));
        int wide = (int)MathF.Round((right - left) * size) + 2, tall = (int)MathF.Round((bottom - top) * size) + 2;
        Color[] cells = bench.Cells();
        int side = bench.Side, cloth = bench.Wide * side;
        var pixels = new Color[wide * tall];
        bool In(int x, int y) => x > 0 && y > 0 && x < wide - 1 && y < tall - 1 && Holds(cut.Corners, (x - 0.5f) / size + left, (y - 0.5f) / size + top);

        float half = (cut.Corners[1].X - cut.Corners[0].X) / 2f, high = bottom - top, band = MathF.Round(Math.Max(3f, 8f * size)), hem = MathF.Round(Math.Max(2f, 5f * size));
        bool isDress = cut.Look == Look.Dress;
        float belt = isDress ? (cut.Corners[2].Y - top) * size : 0f, crotch = cut.Look == Look.Legs ? Crotch(cut) : 0f;
        for (int y = 1; y < tall - 1; y++)
        {
            for (int x = 1; x < wide - 1; x++)
            {
                if (!In(x, y))
                    continue;
                float u = (x - 0.5f) / size + left, v = (y - 0.5f) / size + top, down = (v - top) / high;
                // the very cloth of the table, if it is there; its colors if not
                int cx = Math.Clamp((int)((u + Half) / (2f * Half) * cloth), 0, cloth - 1), cy = Math.Clamp((int)((v + Half) / (2f * Half) * cloth), 0, cloth - 1);
                Color color = bench.Cloth.Length == cloth * cloth ? bench.Cloth[cy * cloth + cx] : cells[Math.Clamp(cy / side, 0, bench.Tall - 1) * bench.Wide + Math.Clamp(cx / side, 0, bench.Wide - 1)];
                float tone = 0f;
                switch (cut.Look)
                {
                    case Look.Legs:
                        // the seam in the middle and the crease of each leg
                        if (x == (int)MathF.Round((0f - left) * size) && v < crotch && y > band)
                            tone = -0.34f;
                        else if (MathF.Abs(MathF.Abs(u) - (half * 0.55f + down * 9f)) < 0.5f / size && y > band && (y & 3) != 0)
                            tone = 0.16f;
                        break;
                    case Look.Skirt or Look.Dress when y > (isDress ? belt : band):
                        for (int k = -1; k <= 1; k++)
                        {
                            float fold = k * (0.45f * half + down * 14f) + (k == 0 ? MathF.Sin(down * 5f) * 2f : 0f);
                            if (MathF.Abs(u - fold) < 0.5f / size)
                                tone = -0.24f;
                            else if (MathF.Abs(u - fold + 1f / size) < 0.5f / size)
                                tone = 0.14f;
                        }
                        break;
                    case Look.Pleats when y > band:
                        float pleat = u / (half * 0.42f * (1f + down * 0.9f)) + 20f, part = pleat - MathF.Floor(pleat);
                        tone = part < 0.14f ? -0.36f : part < 0.5f ? -0.10f : part > 0.88f ? 0.12f : 0f;
                        break;
                    case Look.Fringe when y > band:
                        float blade = u / (3.2f * (1f + down * 0.8f)) + 40f, edge = blade - MathF.Floor(blade);
                        tone = edge < 0.3f ? -0.32f : ((int)blade & 1) == 0 ? 0.08f : 0f;
                        break;
                }
                if (!isDress && y <= band)
                    tone = y == (int)band ? -0.42f : -0.10f;
                if (isDress && MathF.Abs(y - belt) <= Math.Max(1f, 2f * size))
                    tone = MathF.Abs(y - belt) < 0.6f ? -0.4f : -0.22f;
                // the hem, with its stitches
                if (cut.Look != Look.Fringe && !In(x, y + (int)hem) && In(x, y + (int)hem - 1) && In(x - 2, y + (int)hem - 1) && In(x + 2, y + (int)hem - 1))
                    tone = (x & 3) < 2 ? 0.42f : -0.12f;
                tone += Edge(In, x, y);
                pixels[y * wide + x] = Tone(color, tone);
            }
        }
        if (!isDress)
        {
            // the button and the loops of the belt
            int middle = (int)MathF.Round((0f - left) * size), large = size > 0.8f ? 3 : 2, line = 2 + Math.Max(0, ((int)band - large) / 2);
            foreach (float at in new[] { -0.62f, 0.62f })
            {
                int x = (int)MathF.Round((half * at + cut.Corners[0].X + half - left) * size) + 1;
                for (int y = 1; y <= band; y++)
                {
                    if (In(x, y))
                        pixels[y * wide + x] = Tone(pixels[y * wide + x], -0.4f);
                }
            }
            for (int y = 0; y < large; y++)
            {
                for (int x = 0; x < large; x++)
                    pixels[(line - 1 + y) * wide + middle - large / 2 + x] = x + y == 0 ? new Color(255, 246, 200) : x + y == 2 * large - 2 ? new Color(150, 84, 16) : Brass;
            }
        }
        Outline(pixels, wide, tall);
        return new FlatGarment(pixels, wide, tall);
    }

    /// <summary>How far down the seam goes: to the highest corner between the legs.</summary>
    private static float Crotch(Cut cut)
    {
        float highest = float.MaxValue;
        for (int i = 2; i < cut.Corners.Length; i++)
        {
            if (MathF.Abs(cut.Corners[i].X) < 6f)
                highest = Math.Min(highest, cut.Corners[i].Y);
        }
        return highest;
    }

    // ------------------------------------------------------------------ shirts
    private static FlatGarment Shirt(Bench bench, int mostWide, int mostTall)
    {
        // the body is the painted square; the sleeves go on with its colors
        int cell = Math.Clamp(Math.Min((int)((mostWide - 2) / 13.2f), (mostTall - 2) / bench.Tall), 2, 16);
        float body = cell * bench.Wide / 2f, reach = 2.6f * cell;
        int wide = (int)MathF.Ceiling((body + reach) * 2f) + 2, tall = cell * bench.Tall + 2;
        Color[] cells = bench.Cells();
        var pixels = new Color[wide * tall];
        var sleeve = new[] { new Vector2(body - 1f, 0f), new Vector2(body + reach, 2.5f * cell), new Vector2(body + 1.25f * cell, 4.3f * cell), new Vector2(body - 1f, 2.9f * cell) };
        float middle = wide / 2f;

        Color? At(int x, int y)
        {
            if (x < 0 || y < 1 || x >= wide || y >= tall - 1)
                return null;
            float u = x + 0.5f - middle, v = y - 0.5f, beyond = MathF.Abs(u) - body;
            if (beyond < 0f)
            {
                Color inside = cells[Math.Clamp((int)(v / cell), 0, bench.Tall - 1) * bench.Wide + Math.Clamp((int)((u + body) / cell), 0, bench.Wide - 1)];
                if (inside.A != 0)
                    return inside;
                beyond = 0f;
            }
            if (!Holds(sleeve, MathF.Abs(u), v))
                return null;
            int column = Math.Clamp((int)(beyond / cell), 0, bench.Wide / 2 - 1), row = Math.Clamp((int)((v - beyond * 0.7f) / cell), 0, bench.Tall - 1);
            for (int i = 0; i < bench.Wide / 2; i++)
            {
                int way = (column + i) % (bench.Wide / 2);
                Color near = cells[row * bench.Wide + (u < 0f ? way : bench.Wide - 1 - way)];
                if (near.A != 0)
                    return near;
            }
            return null;
        }

        bool In(int x, int y) => At(x, y) != null;
        for (int y = 1; y < tall - 1; y++)
        {
            for (int x = 1; x < wide - 1; x++)
            {
                if (At(x, y) is not { } color)
                    continue;
                float u = MathF.Abs(x + 0.5f - middle), v = y - 0.5f, tone = ((x + y) & 1) == 0 ? 0.03f : -0.03f;
                // where the sleeve is sewn on, its cuff and the hem
                if (MathF.Abs(u - body) < 0.6f && v < 2.9f * cell)
                    tone = -0.34f;
                else if (u > body && ((u - body - reach) * 1.8f + (v - 2.5f * cell) * 1.35f) / 2.25f is var cuff && cuff > -0.42f * cell - 0.7f)
                    tone = cuff < -0.42f * cell + 0.3f ? -0.4f : -0.13f;
                else if (u < body - 1f && y == tall - 2 - Math.Max(2, cell / 2))
                    tone = (x & 3) < 2 ? 0.36f : -0.12f;
                tone += Edge(In, x, y);
                pixels[y * wide + x] = Tone(color, tone);
            }
        }
        Outline(pixels, wide, tall);
        return new FlatGarment(pixels, wide, tall);
    }

    // ------------------------------------------------------------------ both
    /// <summary>The light comes from above, on the left.</summary>
    private static float Edge(Func<int, int, bool> isIn, int x, int y)
    {
        if (!isIn(x, y - 1) || !isIn(x - 1, y))
            return 0.24f;
        return !isIn(x + 1, y) || !isIn(x, y + 1) ? -0.30f : !isIn(x + 2, y) || !isIn(x, y + 2) ? -0.14f : 0f;
    }

    private static void Outline(Color[] pixels, int wide, int tall)
    {
        var filled = new bool[pixels.Length];
        for (int i = 0; i < filled.Length; i++)
            filled[i] = pixels[i].A != 0;
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                if (filled[y * wide + x])
                    continue;
                int near = x > 0 && filled[y * wide + x - 1] ? y * wide + x - 1 : x < wide - 1 && filled[y * wide + x + 1] ? y * wide + x + 1
                    : y > 0 && filled[(y - 1) * wide + x] ? (y - 1) * wide + x : y < tall - 1 && filled[(y + 1) * wide + x] ? (y + 1) * wide + x : -1;
                if (near >= 0)
                    pixels[y * wide + x] = Tone(pixels[near], -0.84f);
            }
        }
    }
}
