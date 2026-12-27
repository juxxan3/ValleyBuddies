using System;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>Chance that always comes out the same, for whatever is painted dot by dot.</summary>
internal static class Grain
{
    /// <summary>A number from 0 to 1 for each point.</summary>
    public static float Dice(int x, int y)
    {
        unchecked
        {
            uint n = (uint)x * 374761393u + (uint)y * 668265263u + 1376312589u;
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xffff) / 65535f;
        }
    }

    /// <summary>The same, in soft clouds of that size. With <paramref name="cells"/>, the pattern starts over after that many of them.</summary>
    public static float Cloud(float x, float y, float size, int seed = 0, int cells = 0)
    {
        x /= size;
        y /= size;
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        float u = x - i, v = y - j;
        u = u * u * (3f - 2f * u);
        v = v * v * (3f - 2f * v);
        int i1 = i + 1, j1 = j + 1;
        if (cells > 0)
        {
            i = Wrap(i, cells);
            j = Wrap(j, cells);
            i1 = Wrap(i1, cells);
            j1 = Wrap(j1, cells);
        }
        seed *= 131;
        float a = Dice(i + seed, j), b = Dice(i1 + seed, j), c = Dice(i + seed, j1), d = Dice(i1 + seed, j1);
        return a + (b - a) * u + (c - a + (a - b - c + d) * u) * v;
    }

    /// <summary>From 0 to 1 between those two limits, without corners.</summary>
    public static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static int Wrap(int value, int size)
    {
        value %= size;
        return value < 0 ? value + size : value;
    }
}

/// <summary>Colors the way the screen keeps them: alpha, blue, green and red in one number.</summary>
internal static class Ink
{
    public const uint Solid = 0xff000000u;

    public static uint Of(int r, int g, int b) => Solid | (uint)b << 16 | (uint)g << 8 | (uint)r;

    /// <summary>A row of tones written as in any drawing program: "3f86d8 4f98e2".</summary>
    public static uint[] Row(string tones) => Array.ConvertAll(tones.Split(' '), static each =>
    {
        uint rgb = Convert.ToUInt32(each, 16);
        return Solid | (rgb & 255) << 16 | rgb & 0xff00 | rgb >> 16;
    });

    /// <summary>With less light; 256, the same.</summary>
    public static uint Shade(uint c, int k) => Solid | ((c & 0xff00ff) * (uint)k >> 8 & 0xff00ff) | ((c & 0xff00) * (uint)k >> 8 & 0xff00);

    /// <summary>From one color to another; 0 is the first and 256 the second.</summary>
    public static uint Mix(uint a, uint b, int k)
    {
        uint t = (uint)k, s = 256 - t;
        return Solid | (((a & 0xff00ff) * s + (b & 0xff00ff) * t) >> 8 & 0xff00ff) | (((a & 0xff00) * s + (b & 0xff00) * t) >> 8 & 0xff00);
    }

    public static uint Lighten(uint c, uint by) =>
        c & Solid | Math.Min(255, (c >> 16 & 255) + by) << 16 | Math.Min(255, (c >> 8 & 255) + by) << 8 | Math.Min(255, (c & 255) + by);

    /// <summary>A color put on top of another, as the game does it.</summary>
    public static uint Over(uint c, uint under)
    {
        uint a = c >> 24;
        if (a == 255 || under >> 24 == 0)
            return c;
        if (a == 0)
            return under;
        uint k = 255 - a;
        uint r = Math.Min(255, (c & 255) + (under & 255) * k / 255);
        uint g = Math.Min(255, (c >> 8 & 255) + (under >> 8 & 255) * k / 255);
        uint b = Math.Min(255, (c >> 16 & 255) + (under >> 16 & 255) * k / 255);
        return Math.Max(a, under >> 24) << 24 | b << 16 | g << 8 | r;
    }

    /// <summary>Dyed with another color, as the game dyes its drawings.</summary>
    public static uint Dyed(uint c, uint dye) =>
        c & Solid | (c >> 16 & 255) * (dye >> 16 & 255) / 255 << 16 | (c >> 8 & 255) * (dye >> 8 & 255) / 255 << 8 | (c & 255) * (dye & 255) / 255;
}
