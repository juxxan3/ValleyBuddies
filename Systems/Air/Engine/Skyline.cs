using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>The hours and the weathers that a sky can have.</summary>
/// <remarks><c>Murk</c> is a night when it rains or snows: it has no stars and no moon.</remarks>
internal enum SkyMood { Dawn, Day, Gold, Dusk, Night, Rain, Storm, Snow, Murk }

/// <summary>The light of a sky.</summary>
/// <param name="Tone">What everything is dyed with.</param>
/// <param name="Haze">The color of what is far away, and from where and how fast it gets it.</param>
/// <param name="Lamps">How much the lamps can be seen, from 0 to 256.</param>
internal readonly record struct SkyLight(uint Tone, uint Haze, float From, float Thick, int Lamps)
{
    public static SkyLight Mix(in SkyLight a, in SkyLight b, int k) => new(
        Ink.Mix(a.Tone, b.Tone, k), Ink.Mix(a.Haze, b.Haze, k), a.From + (b.From - a.From) * k / 256f, a.Thick + (b.Thick - a.Thick) * k / 256f, a.Lamps + (b.Lamps - a.Lamps) * k / 256);
}

/// <summary>
/// The horizon of an hour, a weather and a season: the air, the stars, the sun, fat clouds and three rows of hills, in a strip that
/// goes all the way around. And the tones that its clouds have, for the sea of them that is under the islands.
/// </summary>
internal sealed class Skyline
{
    /// <summary>The strip, and the row where the horizon is.</summary>
    public const int Wide = 2560, Tall = 300, Level = 236;

    public readonly uint[] Strip = new uint[Wide * Tall];

    /// <summary>What color each amount of light on a cloud has.</summary>
    public readonly uint[] Cloud = new uint[256];

    public readonly SkyLight Light;

    private readonly uint[] _air, _puff;
    private readonly float _stars;

    /// <summary>The color of a point of the strip. Over it the sky goes on for whoever looks very high, with its own stars.</summary>
    public uint At(int row, int col) => row >= 0 ? Strip[row * Wide + col]
        : _stars > 0f && Grain.Dice(col, row) is var dice && dice < 0.0026f * _stars ? Ink.Mix(_air[0], Ink.Of(226, 230, 255), dice < 0.001f * _stars ? 256 : 130) : _air[0];

    public Skyline(SkyMood mood, int season)
    {
        (string air, string puff, SkyLight light) = Colors(mood);
        Light = light;
        _air = Ink.Row(air);
        _puff = Ink.Row(puff);
        for (int k = 0; k < 256; k++)
        {
            // eleven flat tones: the five of the palette and the ones in between
            float t = MathF.Round(k / 255f * 10f) / 10f * 4f;
            int i = Math.Min(3, (int)t);
            Cloud[k] = Ink.Mix(_puff[i], _puff[i + 1], (int)((t - i) * 256f));
        }
        PaintAir();
        if (mood is SkyMood.Night or SkyMood.Dusk)
            PaintStars(_stars = mood == SkyMood.Night ? 1f : 0.35f);
        PaintSun(mood);
        for (int k = 0; k < 28; k++)
            PaintCloud((int)(k * 397 % Wide + Grain.Dice(k, 9) * 70f), 52 + (int)(Grain.Dice(k, 8) * 124f), 14f + Grain.Dice(k, 7) * 24f, k);
        PaintHills(season);
        PaintBank();
    }

    private static (string Air, string Puff, SkyLight Light) Colors(SkyMood mood) => mood switch
    {
        SkyMood.Dawn => ("5a76c8 7a8ed6 a0a4e0 ccb2dc f0bcc8 ffd0b4 ffe6c4", "a48cc4 c8a0c4 ecbcc4 ffdcc8 fff4e0", new(Ink.Of(255, 234, 224), Ink.Of(244, 208, 206), 70f, 0.75f, 20)),
        SkyMood.Gold => ("3a4a8c 6a5a9e a86a9e e08a8e f8b088 ffd69a ffe8b8", "9a5a86 c87a8c f0a088 ffc89a ffe6c0", new(Ink.Of(255, 216, 182), Ink.Of(250, 192, 158), 74f, 0.75f, 70)),
        SkyMood.Dusk => ("1c2258 2c2e70 48408a 6e529a 985f9c c0709a e08c98", "3c3470 5a4484 865694 b46c98 dc8e9c", new(Ink.Of(178, 158, 212), Ink.Of(146, 102, 156), 66f, 0.75f, 190)),
        SkyMood.Night => ("0c1236 121a46 1a2658 24346c 32467e 42588e 526a9c", "202c62 2c3c78 3c5090 526aa8 7088c0", new(Ink.Of(106, 120, 192), Ink.Of(46, 58, 110), 60f, 0.7f, 256)),
        SkyMood.Murk => ("0f1530 151d3c 1d2748 283456 344264 42506f 505e7a", "222c4a 2e3a5a 3e4a6a 505d7c 65728e", new(Ink.Of(104, 116, 172), Ink.Of(50, 60, 96), 40f, 1.2f, 256)),
        SkyMood.Rain => ("54667e 60748c 6e8298 7e92a6 90a2b4 a2b2c0 b4c2cc", "5c6c80 72849a 8a9cb0 a4b4c4 c0ccd6", new(Ink.Of(180, 194, 212), Ink.Of(156, 172, 188), 34f, 1.5f, 60)),
        SkyMood.Storm => ("2a2e44 343a54 424a66 525a78 646e8a 78829c 8c96ac", "30364c 3e4660 505a76 68728e 848ea6", new(Ink.Of(138, 146, 180), Ink.Of(104, 114, 138), 28f, 1.7f, 170)),
        SkyMood.Snow => ("8ea8c8 9eb6d2 aec4dc bed0e4 cedcec dee8f2 ecf2f8", "9cb2d0 b4c8e0 cedcee e6eef8 ffffff", new(Ink.Of(234, 241, 252), Ink.Of(218, 230, 242), 36f, 1.4f, 20)),
        _ => ("3f86d8 4f98e2 62aaea 7abdf0 96cff4 b4e0f6 d2eef8", "88aede a6c6ea c6def4 e4f1fb ffffff", new(Ink.Of(255, 255, 255), Ink.Of(196, 222, 242), 84f, 0.75f, 0))
    };

    private static readonly byte[] Checker = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    private void PaintAir() => Parallel.For(0, Tall, y =>
    {
        float t = Math.Clamp(y / (float)(Level + 6), 0f, 1f) * (_air.Length - 1);
        int k = (int)t;
        for (int x = 0; x < Wide; x++)
            Strip[y * Wide + x] = _air[Math.Min(_air.Length - 1, k + (t - k > (Checker[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f ? 1 : 0))];
    });

    private void PaintStars(float share)
    {
        // a river of small ones, and the big ones anywhere
        for (int k = 0; k < 2600 * share; k++)
        {
            int x = (int)(Grain.Dice(k, 3) * Wide);
            float river = 92f + MathF.Sin(x / (float)Wide * MathF.Tau * 2f + 0.6f) * 58f, spread = Grain.Dice(k, 4) - Grain.Dice(k, 6);
            int y = k % 3 == 0 ? (int)(MathF.Pow(Grain.Dice(k, 5), 1.3f) * (Level - 36)) : (int)(river + spread * 46f);
            if (y < 0 || y >= Level - 14)
                continue;
            float shine = Grain.Dice(k, 7);
            Blend(x, y, Ink.Of(226, 230, 255), k % 3 == 0 ? shine > 0.6f ? 256 : 150 : 40 + (int)(shine * 90f));
            if (k % 3 != 0 || shine < 0.93f)
                continue;
            foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                Blend(x + dx, y + dy, Ink.Of(190, 204, 255), 120);
        }
    }

    /// <summary>The sun when it comes out and when it goes down, and the moon.</summary>
    private void PaintSun(SkyMood mood)
    {
        if (mood is SkyMood.Rain or SkyMood.Storm or SkyMood.Snow or SkyMood.Dusk or SkyMood.Murk)
            return;
        (float heading, float up, float r, uint core, uint glow) = mood switch
        {
            SkyMood.Dawn => (0.25f, 46f, 15f, Ink.Of(255, 252, 226), Ink.Of(255, 226, 178)),
            SkyMood.Gold => (0.75f, 38f, 18f, Ink.Of(255, 244, 196), Ink.Of(255, 188, 116)),
            SkyMood.Night => (0.36f, 132f, 13f, Ink.Of(246, 246, 226), Ink.Of(142, 160, 218)),
            _ => (0.45f, 162f, 13f, Ink.Of(255, 254, 236), Ink.Of(236, 246, 252)) // no higher: all of its glow has to fit in the strip
        };
        int cx = (int)(heading * Wide), cy = Level - (int)up;
        float reach = r * 5.5f;
        for (int y = (int)(cy - reach); y <= cy + reach; y++)
        {
            for (int x = (int)(cx - reach); x <= cx + reach; x++)
            {
                float dx = x - cx, dy = y - cy, d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < r)
                {
                    bool bite = mood == SkyMood.Night && (dx - 6f) * (dx - 6f) + (dy + 4f) * (dy + 4f) < r * r * 0.72f;
                    Blend(x, y, bite ? glow : core, bite ? 70 : 256);
                    continue;
                }
                float left = 1f - (d - r) / (reach - r);
                if (left > 0f)
                    Blend(x, y, glow, (int)(MathF.Floor(left * 6f + (Checker[(y & 3) * 4 + (x & 3)] - 7.5f) / 16f) / 6f * 170f));
            }
        }
    }

    private void Blend(int x, int y, uint color, int k)
    {
        if (y < 0 || y >= Tall || k <= 0)
            return;
        int at = y * Wide + Grain.Wrap(x, Wide);
        Strip[at] = Ink.Mix(Strip[at], color, Math.Min(256, k));
    }

    private void PaintCloud(int cx, int cy, float r, int seed)
    {
        int n = 5 + (int)(Grain.Dice(seed, 21) * 4f);
        Span<Vector3> balls = stackalloc Vector3[9];
        for (int k = 0; k < n; k++)
        {
            float t = k / (float)(n - 1) * 2f - 1f, fat = 1f - t * t;
            balls[k] = new Vector3(cx + t * r * 2f, cy - fat * r * 0.5f + Grain.Dice(k, seed + 30) * r * 0.22f, r * (0.38f + fat * 0.42f + Grain.Dice(k, seed + 50) * 0.16f));
        }
        for (int y = (int)(cy - r * 1.7f); y < cy + r * 0.3f; y++)
        {
            if (y < 0 || y >= Tall)
                continue;
            for (int x = (int)(cx - r * 3f); x < cx + r * 3f; x++)
            {
                float light = -1f;
                for (int k = 0; k < n; k++)
                {
                    float dx = (x - balls[k].X) / balls[k].Z, dy = (y - balls[k].Y) / balls[k].Z, d = dx * dx + dy * dy;
                    if (d < 1f)
                        light = MathF.Max(light, (0.62f - dy * 0.5f - dx * 0.2f) * (1f - d * 0.25f));
                }
                if (light >= 0f)
                    Strip[y * Wide + Grain.Wrap(x, Wide)] = _puff[Math.Clamp((int)(light * 5.2f), 0, 4)];
            }
        }
    }

    /// <summary>Where the sea of clouds ends: the last heaps, out of which the hills come, and nothing but clouds below.</summary>
    private void PaintBank()
    {
        uint low = Ink.Mix(Cloud[136], Light.Haze, 212);
        for (int y = Level; y < Tall; y++)
            Array.Fill(Strip, low, y * Wide, Wide);
        for (int k = 0; k < 420; k++)
        {
            float cx = Grain.Dice(k, 91) * Wide, r = 4f + Grain.Dice(k, 92) * 9f, cy = Level + 2f - Grain.Dice(k, 93) * 2f + r * 0.2f;
            for (int y = (int)(cy - r); y < Level + 2; y++)
            {
                for (int x = (int)(cx - r); x <= cx + r; x++)
                {
                    float dx = (x + 0.5f - cx) / r, dy = (y + 0.5f - cy) / r;
                    if (dx * dx + dy * dy < 1f)
                        Strip[y * Wide + Grain.Wrap(x, Wide)] = Ink.Mix(_puff[dy < -0.55f ? 4 : dy < -0.1f ? 3 : 2], Light.Haze, 118);
                }
            }
        }
    }

    private void PaintHills(int season)
    {
        uint near = season switch { 1 => Ink.Of(78, 150, 88), 2 => Ink.Of(190, 124, 74), 3 => Ink.Of(196, 216, 234), _ => Ink.Of(98, 164, 112) };
        near = Ink.Dyed(near, Light.Tone);
        for (int f = 0; f < 3; f++)
        {
            uint hill = Ink.Mix(near, Light.Haze, f switch { 0 => 196, 1 => 128, _ => 44 }), rim = Ink.Mix(hill, _puff[4], 34);
            for (int x = 0; x < Wide; x++)
            {
                float a = x / (float)Wide * MathF.Tau, h = f switch { 0 => 40f, 1 => 23f, _ => 9f };
                h += MathF.Sin(a * (5 + f * 4) + f) * (13f - f * 4f) + MathF.Sin(a * (13 + f * 7) + f * 2f) * (8f - f * 2f) + MathF.Sin(a * 41f + f) * (2.5f - f * 0.5f);
                int top = Math.Max(0, Level - (int)MathF.Max(2f, h));
                for (int y = top; y < Tall; y++)
                    Strip[y * Wide + x] = y - top < 3 ? rim : hill;
            }
        }
    }
}

/// <summary>What the clouds are made of: how much light each point of them gets. The color is put by the sky that they are in.</summary>
/// <remarks>Everything here is painted once, the first time that it is needed, and from then on only read.</remarks>
internal static class CloudStuff
{
    /// <summary>Side of the piece of sea that repeats, and how many of its dots a tile has.</summary>
    public const int SeaSide = 1024, SeaDots = 8, SeaLevels = 4;

    private static readonly Lazy<byte[][]> Deep = new(PaintSea);
    private static readonly Lazy<Picture[]> Fat = new(PaintPuffs);
    private static readonly Lazy<Picture> Running = new(PaintFalls);

    /// <summary>The water that falls from the edge of an island.</summary>
    public static Picture Falls => Running.Value;

    /// <summary>The sea of clouds seen from above, with its small copies.</summary>
    public static byte[][] Sea => Deep.Value;

    /// <summary>Loose clouds, all of them different.</summary>
    public static Picture[] Puffs => Fat.Value;

    private static readonly Lazy<byte[]> Rippled = new(PaintRipples);

    /// <summary>The surface of the water, 256 by 256 dots that repeat: which of the five tones of the waves goes in each one.</summary>
    public static byte[] Ripples => Rippled.Value;

    /// <summary>Short crests that lean the same way, darker hollows between them, and no two alike.</summary>
    private static byte[] PaintRipples()
    {
        const int side = 256;
        var art = new byte[side * side];
        Parallel.For(0, side, y =>
        {
            for (int x = 0; x < side; x++)
            {
                float slow = Grain.Cloud(x, y * 2f, 32f, 61, 8), lean = Grain.Cloud(x + y * 0.5f, y * 4f, 16f, 63, 16) * 0.7f + Grain.Cloud(x, y * 4f, 8f, 65, 32) * 0.3f;
                float crest = 1f - MathF.Abs(lean * 2f - 1f);
                art[y * side + x] = (byte)(crest > 0.93f && slow > 0.4f ? 4 : crest > 0.84f && slow > 0.3f ? 3 : slow < 0.3f ? 1 : 2);
            }
        });
        return art;
    }

    /// <summary>Hundreds of fat balls of cloud, big ones below and small ones on top of them, looked at from above.</summary>
    private static byte[][] PaintSea()
    {
        const int side = SeaSide, balls = 2600;
        var h = new float[side * side];
        for (int k = 0; k < balls; k++)
        {
            float size = MathF.Pow(1f - k / (float)balls, 1.7f), r = 9f + size * 74f, cx = Grain.Dice(k, 301) * side, cy = Grain.Dice(k, 302) * side;
            float lift = h[(int)cy * side + (int)cx] * 0.72f - r * 0.35f;
            for (int y = (int)(cy - r); y <= cy + r; y++)
            {
                float dy = y + 0.5f - cy;
                for (int x = (int)(cx - r); x <= cx + r; x++)
                {
                    float dx = x + 0.5f - cx, d = r * r - dx * dx - dy * dy;
                    if (d <= 0f)
                        continue;
                    int at = Grain.Wrap(y, side) * side + Grain.Wrap(x, side);
                    h[at] = MathF.Max(h[at], lift + MathF.Sqrt(d));
                }
            }
        }
        var sea = new byte[SeaLevels][];
        sea[0] = new byte[side * side];
        Parallel.For(0, side, y =>
        {
            for (int x = 0; x < side; x++)
            {
                // each ball has its light above and to the left, as everything in the game, and the hollows are in the shadow
                float a = h[Grain.Wrap(y - 3, side) * side + Grain.Wrap(x - 2, side)], b = h[Grain.Wrap(y + 3, side) * side + Grain.Wrap(x + 2, side)], here = h[y * side + x];
                float slope = Math.Clamp((b - a) / 9f, -1.3f, 1.3f);
                sea[0][y * side + x] = (byte)Math.Clamp(104f + slope * 62f + (here - 34f) * 1.5f, 0f, 255f);
            }
        });
        for (int n = 1; n < SeaLevels; n++)
        {
            int w = side >> n;
            byte[] from = sea[n - 1], to = sea[n] = new byte[w * w];
            for (int y = 0; y < w; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * 2 * w * 2 + x * 2;
                    to[y * w + x] = (byte)((from[i] + from[i + 1] + from[i + w * 2] + from[i + w * 2 + 1]) >> 2);
                }
            }
        }
        return sea;
    }

    /// <summary>Threads of water, each one with its foam at its own height. It repeats in both directions.</summary>
    private static Picture PaintFalls()
    {
        const int wide = 64, tall = 64;
        uint[] tones = Ink.Row("3a7fb4 4d95c8 66add8 86c6e6 b4def2 e6f6fd");
        var art = new uint[wide * tall];
        for (int x = 0; x < wide; x++)
        {
            float thread = Grain.Dice(x / 2, 41), start = Grain.Dice(x / 2, 43) * tall;
            for (int y = 0; y < tall; y++)
            {
                float run = Grain.Wrap(y - (int)start, tall) / (float)tall, foam = Grain.Cloud(x, y, 8f, 47, 8);
                float light = 0.6f + thread * 1.6f + (run < 0.4f ? (0.4f - run) * 5f * thread : 0f) + foam * 1.7f;
                art[y * wide + x] = tones[Math.Clamp((int)light, 0, tones.Length - 1)];
            }
        }
        return new Picture(art, wide, tall);
    }

    private static Picture[] PaintPuffs()
    {
        var all = new Picture[12];
        Parallel.For(0, all.Length, seed => all[seed] = Puff(seed));
        return all;
    }

    private static Picture Puff(int seed)
    {
        int wide = 104 + (int)(Grain.Dice(seed, 71) * 40f), tall = 58 + (int)(Grain.Dice(seed, 72) * 18f), n = 13;
        var art = new uint[wide * tall];
        Span<Vector3> balls = stackalloc Vector3[13];
        for (int k = 0; k < n; k++)
        {
            // big ones in the middle, small ones around
            float t = (k + 0.5f) / n * 2f - 1f, fat = 1f - t * t, r = 7f + fat * tall * 0.27f + Grain.Dice(k, seed + 50) * 5f;
            balls[k] = new Vector3(wide / 2f + t * (wide / 2f - r - 1f), tall - r * 0.92f - fat * (tall - r * 2f) * (0.25f + Grain.Dice(k, seed + 30) * 0.7f), r);
        }
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                float light = -1f, near = -1f;
                for (int k = 0; k < n; k++)
                {
                    float dx = (x - balls[k].X) / balls[k].Z, dy = (y - balls[k].Y) / balls[k].Z, d = dx * dx + dy * dy;
                    if (d >= 1f)
                        continue;
                    float up = MathF.Sqrt(1f - d);
                    if (up * balls[k].Z + (k * 7 % 5) <= near)
                        continue;
                    near = up * balls[k].Z + (k * 7 % 5);
                    light = 0.5f - dy * 0.42f - dx * 0.16f + up * 0.22f;
                }
                if (near < 0f)
                    continue;
                light -= Math.Max(0f, (y - tall * 0.62f) / tall) * 0.7f;          // the belly is in the shadow
                uint v = (uint)Math.Clamp(light * 255f, 0f, 255f);
                art[y * wide + x] = Ink.Solid | v << 16 | v << 8 | v;
            }
        }
        return new Picture(art, wide, tall);
    }
}
