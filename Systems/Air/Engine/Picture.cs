using System;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>A drawing and its small copies, for when it is seen from far away.</summary>
internal sealed class Picture
{
    public const int Levels = 4;

    /// <summary>The alpha of a dot that shines at night, like a window with somebody at home.</summary>
    public const uint Glow = 254;

    public readonly uint[][] Art = new uint[Levels][];
    public readonly int[] Wide = new int[Levels], Tall = new int[Levels];

    public Picture(uint[] art, int wide, int tall)
    {
        Art[0] = art;
        Wide[0] = wide;
        Tall[0] = tall;
        for (int n = 1; n < Levels; n++)
            Shrink(n);
    }

    /// <summary>Each small copy has half the side: a dot is there when at least two of its four are.</summary>
    private void Shrink(int n)
    {
        int w = Wide[n - 1], h = Tall[n - 1], half = Wide[n] = Math.Max(1, (w + 1) / 2), high = Tall[n] = Math.Max(1, (h + 1) / 2);
        uint[] from = Art[n - 1], to = Art[n] = new uint[half * high];
        for (int y = 0; y < high; y++)
        {
            for (int x = 0; x < half; x++)
            {
                uint r = 0, g = 0, b = 0, count = 0, glow = 0;
                for (int k = 0; k < 4; k++)
                {
                    int px = x * 2 + (k & 1), py = y * 2 + (k >> 1);
                    if (px >= w || py >= h)
                        continue;
                    uint c = from[py * w + px];
                    if (c >> 24 < 128)
                        continue;
                    r += c & 255;
                    g += c >> 8 & 255;
                    b += c >> 16 & 255;
                    count++;
                    glow += c >> 24 == Glow ? 1u : 0u;
                }
                if (count >= 2)
                    to[y * half + x] = (glow * 2 >= count ? Glow : 255u) << 24 | b / count << 16 | g / count << 8 | r / count;
            }
        }
    }
}
