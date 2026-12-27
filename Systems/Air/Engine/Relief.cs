using System;
using System.Collections.Generic;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>
/// The maps of the game are flat, but whoever drew them put cliffs, steps and edges on them. This finds the height that every tile
/// must have so that all of those drawings are true at once, or almost: where they contradict each other, the most win.
/// </summary>
internal sealed class Relief
{
    [Flags]
    public enum Drop : byte { None = 0, North = 1, South = 2, West = 4, East = 8 }

    private const int Rounds = 26, Sweeps = 70;

    /// <summary>More than this many heights is a mistake, not a mountain.</summary>
    private const int Most = 40;

    /// <summary>How high the south edge of each tile is, and how much it climbs until the north one.</summary>
    public readonly sbyte[] High, Climb;

    /// <summary>How many of the cliffs ended up as they are drawn, from 0 to 1.</summary>
    public float Right { get; private set; } = 1f;

    private readonly int _cols, _rows;

    /// <param name="drops">Through which sides of each tile the ground falls away.</param>
    /// <param name="wet">Which ones are water, that is always level.</param>
    /// <param name="floor">Which ones have ground.</param>
    public Relief(int cols, int rows, Lay[] lays, Drop[] drops, bool[] wet, bool[] floor)
    {
        (_cols, _rows) = (cols, rows);
        High = new sbyte[cols * rows];
        Climb = new sbyte[cols * rows];
        if (Array.TrueForAll(lays, static each => each is not (Lay.Face or Lay.Falls)))
            return;                                     // a map without cliffs is flat
        float[] h = Solve(lays, drops, wet, floor);
        Settle(h, lays, wet);
    }

    private static bool Rises(Lay lay) => lay is Lay.Face or Lay.Falls or Lay.Stair;

    /// <summary>
    /// Every tile is tied to the ones around it: the one above a cliff is one higher, and the rest are level. The ties that cannot be
    /// kept get weaker round after round, until the ones that are left can all be kept.
    /// </summary>
    private float[] Solve(Lay[] lays, Drop[] drops, bool[] wet, bool[] floor)
    {
        int w = _cols + 2, n = w * (_rows + 2);         // with a border of nothing all around
        float[] rise = new float[n], up = new float[n], side = new float[n];
        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                int t = y * _cols + x, at = (y + 1) * w + x + 1;
                Lay lay = lays[t];
                bool face = lay is Lay.Face or Lay.Falls, solid = floor[t] || Rises(lay);
                rise[at] = Rises(lay) ? 1f : 0f;
                if (y > 0)
                {
                    float tie = face ? 5f : lay == Lay.Stair ? 0.4f : 1f;
                    if ((drops[t] & Drop.North) != 0 || (drops[t - _cols] & Drop.South) != 0)
                        tie = 0f;
                    if (wet[t] && wet[t - _cols] && !face)
                        tie = 4f;
                    up[at] = solid ? tie : tie * 0.3f;
                }
                if (x < _cols - 1)
                {
                    bool here = Rises(lay), there = Rises(lays[t + 1]);
                    float tie = here != there ? 0f : here ? 0.12f : 1f;
                    if ((drops[t] & Drop.East) != 0 || (drops[t + 1] & Drop.West) != 0)
                        tie = 0f;
                    if (wet[t] && wet[t + 1])
                        tie = 4f;
                    side[at] = solid ? tie : tie * 0.3f;
                }
            }
        }

        var h = new float[n];
        float[] upNow = (float[])up.Clone(), sideNow = (float[])side.Clone(), share = new float[n];
        const float still = 1e-4f, push = 1.75f;
        for (int round = 0; round < Rounds; round++)
        {
            for (int at = w; at < n - w; at++)
                share[at] = push / (upNow[at] + upNow[at + w] + sideNow[at] + sideNow[at - 1] + still);
            int sweeps = round == 0 ? Sweeps * 5 : Sweeps;
            for (int sweep = 0; sweep < sweeps * 2; sweep++)
            {
                // half of the tiles each time, like a checkerboard
                for (int y = 1; y <= _rows; y++)
                {
                    int row = y * w;
                    for (int at = row + 1 + ((y + sweep) & 1); at <= row + _cols; at += 2)
                    {
                        float old = h[at], upTie = upNow[at], downTie = upNow[at + w], east = sideNow[at], west = sideNow[at - 1];
                        float sum = old * still + upTie * (h[at - w] - rise[at]) + downTie * (h[at + w] + rise[at + w]) + east * h[at + 1] + west * h[at - 1];
                        h[at] = old + sum * share[at] - old * push;
                    }
                }
            }
            float soft = MathF.Max(0.02f, 0.6f * MathF.Pow(0.75f, round));
            for (int y = 1; y <= _rows; y++)
            {
                for (int at = y * w + 1; at <= y * w + _cols; at++)
                {
                    upNow[at] = up[at] / MathF.Max(MathF.Abs(h[at - w] - h[at] - rise[at]), soft);
                    sideNow[at] = side[at] / MathF.Max(MathF.Abs(h[at + 1] - h[at]), soft);
                }
            }
        }

        var all = new float[_cols * _rows];
        for (int y = 0; y < _rows; y++)
            Array.Copy(h, (y + 1) * w + 1, all, y * _cols, _cols);
        return all;
    }

    /// <summary>To whole tiles, with the most common water at a whole height and the lowest ground at zero.</summary>
    private void Settle(float[] h, Lay[] lays, bool[] wet)
    {
        var water = new List<float>();
        for (int k = 0; k < h.Length; k++)
        {
            if (wet[k])
                water.Add(h[k]);
        }
        float zero = 0f;
        if (water.Count > 0)
        {
            water.Sort();
            zero = water[water.Count / 2];
        }
        var level = new int[h.Length];
        for (int k = 0; k < h.Length; k++)
            level[k] = (int)MathF.Round(h[k] - zero);

        // the lowest height that covers something, so a loose tile in a corner does not raise the whole island
        var sorted = (int[])level.Clone();
        Array.Sort(sorted);
        int low = sorted[sorted.Length / 200], top = sorted[^(1 + sorted.Length / 200)];
        if (top - low > Most)
        {
            Right = 0f;
            return;
        }

        int faces = 0, wrong = 0;
        for (int k = 0; k < level.Length; k++)
        {
            level[k] = Math.Clamp(level[k] - low, 0, Most);
            if (k < _cols)
                continue;
            if (lays[k] is Lay.Face or Lay.Falls)
            {
                faces++;
                if (Math.Clamp(level[k - _cols], 0, Most) - level[k] != 1)
                    wrong++;
            }
        }
        Right = faces == 0 ? 1f : 1f - wrong / (float)faces;
        for (int k = 0; k < level.Length; k++)
        {
            High[k] = (sbyte)level[k];
            if (Rises(lays[k]))
                Climb[k] = (sbyte)(k < _cols ? lays[k] == Lay.Stair ? 0 : 1 : Math.Clamp(level[k - _cols] - level[k], 0, 1));
        }
    }
}
