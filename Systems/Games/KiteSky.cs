using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The hill of the stars, in the light of a day of spring: fields of tulips and a river, the village, the sea and the
/// mountains, clouds that go with the wind and a cherry tree that loses its petals. The kites fly in front of all that.
/// It is painted once, behind the curtain and away from the drawing of the game, one cell for each pixel of the art.
/// </summary>
internal sealed class KiteSky : IDisposable
{
    internal const int Px = 4;

    private const int Winds = 4, CloudKinds = 6;
    private const double WindMs = 210;

    // ------------------------------------------------------------------ the hours
    /// <summary>The colors of a moment of the day. The light is what every color of the ground is multiplied by, and the veil what it is mixed with.</summary>
    private sealed record Hour(Color[] Air, Color[] Clouds, Vector2 SunAt, float SunSize, Color Sun, float Glow, Vector3 Light, Color Veil, float Veiled)
    {
        /// <summary>The same light for whoever is on the hill; none when it is white.</summary>
        internal readonly BlendState? People = Veiled <= 0f ? null : new BlendState
        {
            ColorSourceBlend = Blend.BlendFactor, AlphaSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaDestinationBlend = Blend.InverseSourceAlpha,
            BlendFactor = new Color(Math.Min(1f, Light.X), Math.Min(1f, Light.Y + 0.05f), Math.Min(1f, Light.Z + 0.06f))
        };
    }

    private static readonly Hour Noon = new(
        new Color[] { new(58, 132, 226), new(92, 168, 244), new(142, 204, 252), new(194, 229, 254), new(240, 247, 240) },
        new Color[] { new(146, 172, 224), new(182, 205, 243), new(214, 231, 253), new(240, 248, 255), new(255, 255, 255) },
        new Vector2(0.14f, 0.36f), 0.05f, new(255, 248, 214), 0.6f, new Vector3(1f, 1f, 1f), new(255, 255, 255), 0f);

    private static readonly Hour Dawn = new(
        new Color[] { new(92, 126, 210), new(146, 160, 228), new(222, 178, 218), new(255, 204, 190), new(255, 238, 206) },
        new Color[] { new(160, 142, 202), new(200, 168, 214), new(240, 196, 214), new(255, 226, 222), new(255, 250, 242) },
        new Vector2(0.43f, 0.88f), 0.062f, new(255, 236, 190), 0.8f, new Vector3(1.02f, 0.92f, 0.94f), new(255, 190, 190), 0.12f);

    private static readonly Hour Dusk = new(
        new Color[] { new(66, 74, 160), new(126, 100, 186), new(224, 128, 160), new(255, 172, 122), new(255, 226, 158) },
        new Color[] { new(142, 92, 150), new(190, 114, 158), new(238, 154, 156), new(255, 208, 172), new(255, 242, 212) },
        new Vector2(0.57f, 0.9f), 0.075f, new(255, 220, 140), 0.95f, new Vector3(1.05f, 0.82f, 0.74f), new(255, 140, 92), 0.13f);

    // ------------------------------------------------------------------ the ground, under a white light
    private static readonly Color[] Grass = { new(46, 112, 62), new(66, 142, 66), new(92, 170, 70), new(128, 198, 78), new(176, 226, 102), new(214, 242, 136) };
    private static readonly Color[] Blossom = { new(168, 88, 134), new(210, 118, 160), new(240, 162, 192), new(253, 204, 221), new(255, 239, 244) };
    private static readonly Color[] Leafy = { new(48, 104, 62), new(70, 138, 70), new(104, 172, 84), new(150, 206, 104) };

    internal readonly int Width, Height;

    /// <summary>Where the sky meets the sea, and the middle of the hill, where the two of them are.</summary>
    internal readonly int Horizon, Middle;

    private readonly Hour _hour;
    private readonly SkyKind _sky;
    private readonly float[] _ground;
    private readonly int _shore, _hillTop;
    private readonly Rectangle _treeBox;
    private readonly Point _mill;
    private readonly List<Point> _chimneys = new();
    private readonly List<(int Sheet, float X, float Y, float Size)> _petalHomes = new();
    private readonly Task _work;

    // painted by the worker, and turned into pictures by the game
    private SkyCanvas? _airPaint, _landPaint, _treePaint, _shadePaint, _boatPaint;
    private readonly SkyCanvas?[] _hillPaint = new SkyCanvas?[Winds], _frontPaint = new SkyCanvas?[Winds], _cloudPaint = new SkyCanvas?[CloudKinds];
    private Texture2D? _air, _land, _tree, _shade, _boat;
    private readonly Texture2D?[] _hill = new Texture2D?[Winds], _front = new Texture2D?[Winds], _clouds = new Texture2D?[CloudKinds];

    // ------------------------------------------------------------------ one for each screen
    private static readonly PerScreen<KiteSky?> Last = new();

    /// <summary>The scene for a screen of this size, in pixels of the world, under this sky. The same one is used again while it suits.</summary>
    internal static KiteSky Of(int wide, int tall, SkyKind sky)
    {
        if (Last.Value is { } last)
        {
            if (last.Suits(wide, tall) && last._sky == sky)
                return last;
            last.Dispose();
        }
        return Last.Value = new KiteSky(wide, tall, sky);
    }

    internal static void Forget()
    {
        Last.Value?.Dispose();
        Last.Value = null;
    }

    /// <summary>How the light of the hour falls on people, if it is not white.</summary>
    internal BlendState? People => _hour.People;

    internal bool Suits(int wide, int tall) => Width == (wide + Px - 1) / Px && Height == (tall + Px - 1) / Px;

    private KiteSky(int wide, int tall, SkyKind sky)
    {
        Width = (wide + Px - 1) / Px;
        Height = (tall + Px - 1) / Px;
        _sky = sky;
        _hour = sky == SkyKind.Dawn ? Dawn : sky is SkyKind.Sunset or SkyKind.Night ? Dusk : Noon;
        Horizon = (int)(Height * 0.655f);
        Middle = Width / 2;
        _shore = Horizon + Math.Max(4, (int)(Height * 0.034f));
        _ground = new float[Width];
        for (int x = 0; x < Width; x++)
        {
            float away = (x - Middle) / (Width * 0.5f);
            _ground[x] = Height * 0.785f + away * away * Height * 0.12f + MathF.Sin(x * 0.045f + 1f) * 1.6f + MathF.Sin(x * 0.11f) * 0.8f;
        }
        _hillTop = (int)(Height * 0.785f) - 14;
        _treeBox = new Rectangle((int)(Width * 0.76f), (int)(Height * 0.25f), (int)(Width * 0.27f), (int)(Height * 0.7f));
        _mill = new Point((int)(Width * 0.7f), _shore + (int)(Height * 0.052f) - 12);
        for (int i = 0; i < 34; i++)
            _petalHomes.Add((i % 3, 0.8f + 0.2f * SkyCanvas.Dice(i, 1, 501), 0.34f + 0.26f * SkyCanvas.Dice(i, 2, 501), SkyCanvas.Dice(i, 3, 501)));
        _work = Task.Run(PaintAll);
    }

    public void Dispose()
    {
        // what has not become a picture yet is only memory: the worker ends when it ends
        foreach (Texture2D?[] all in new[] { _hill, _front, _clouds, new[] { _air, _land, _tree, _shade, _boat } })
        {
            foreach (Texture2D? one in all)
                one?.Dispose();
        }
    }

    /// <summary>The height of the hill at a column.</summary>
    internal float GroundAt(int x) => _ground[Math.Clamp(x, 0, Width - 1)];

    /// <summary>Where somebody stands this far from the middle, in pixels of the world from the corner of the screen.</summary>
    internal Vector2 Spot(float aside)
    {
        int x = Middle + (int)(aside / Px);
        return new Vector2(Middle * Px + aside, ((int)GroundAt(x) + 7) * Px);
    }

    // ------------------------------------------------------------------ painting
    private void PaintAll()
    {
        _airPaint = PaintAir();
        _landPaint = Lit(PaintLand());
        _treePaint = Lit(PaintTree());
        _shadePaint = PaintShade();
        _boatPaint = Lit(PaintBoat());
        for (int i = 0; i < CloudKinds; i++)
        {
            float size = i < 2 ? 1f : i < 4 ? 0.64f : 0.4f, unit = Height / 180f;
            _cloudPaint[i] = Cumulus((int)(118 * size * unit), (int)(46 * size * unit), 11 + i * 7, i < 4 ? 0f : 0.22f);
        }
        for (int i = 0; i < Winds; i++)
        {
            _hillPaint[i] = Lit(PaintHill(i * MathF.Tau / Winds));
            _frontPaint[i] = Lit(PaintFront(i * MathF.Tau / Winds));
        }
    }

    /// <summary>What the worker has painted becomes pictures, the first time they are needed.</summary>
    private void Bake()
    {
        if (_air != null)
            return;
        _work.Wait();
        _land = _landPaint!.Bake();
        _tree = _treePaint!.Bake();
        _shade = _shadePaint!.Bake();
        _boat = _boatPaint!.Bake();
        for (int i = 0; i < CloudKinds; i++)
            _clouds[i] = _cloudPaint[i]!.Bake();
        for (int i = 0; i < Winds; i++)
        {
            _hill[i] = _hillPaint[i]!.Bake();
            _front[i] = _frontPaint[i]!.Bake();
        }
        _air = _airPaint!.Bake();
        _airPaint = _landPaint = _treePaint = _shadePaint = _boatPaint = null;
        Array.Clear(_hillPaint);
        Array.Clear(_frontPaint);
        Array.Clear(_cloudPaint);
    }

    /// <summary>The light of the hour over what was painted under a white one.</summary>
    private SkyCanvas Lit(SkyCanvas c)
    {
        if (ReferenceEquals(_hour, Noon))
            return c;
        for (int i = 0; i < c.Pixels.Length; i++)
        {
            Color p = c.Pixels[i];
            if (p.A < 255)
                continue;
            var lit = new Color((byte)Math.Min(255f, p.R * _hour.Light.X), (byte)Math.Min(255f, p.G * _hour.Light.Y), (byte)Math.Min(255f, p.B * _hour.Light.Z));
            c.Pixels[i] = Color.Lerp(lit, _hour.Veil, _hour.Veiled);
        }
        return c;
    }

    private static float Bell(float v) => MathF.Exp(-v * v);

    /// <summary>What is far away takes the color of the air.</summary>
    private Color Hazy(Color tone, float haze) => Color.Lerp(tone, new Color(206, 230, 246), haze);

    // ------------------------------------------------------------------ the sky
    private SkyCanvas PaintAir()
    {
        var c = new SkyCanvas(Width, Horizon + 6);
        for (int y = 0; y < c.Height; y++)
        {
            float level = MathF.Pow(Math.Clamp(y / (float)Horizon, 0f, 1f), 1.15f);
            for (int x = 0; x < Width; x++)
            {
                Color tone = SkyCanvas.Along(_hour.Air, SkyCanvas.Step(level, 26, x, y));
                // thin clouds very high, combed by the wind
                float high = SkyCanvas.Cloud(x / 70f + y / 60f, y / 7f, 51, 4), where = Bell((y / (float)Horizon - 0.34f) * 3.4f);
                float thin = Math.Clamp((high - 0.53f) * 4.2f, 0f, 1f) * where;
                if (thin > 0.02f)
                    tone = Color.Lerp(tone, _hour.Clouds[4], SkyCanvas.Step(thin, 5, x, y) * 0.4f);
                c.Pixels[y * Width + x] = tone;
            }
        }

        float sx = Width * _hour.SunAt.X, sy = Horizon * _hour.SunAt.Y, r = Height * _hour.SunSize;
        c.Glow(sx, sy, Height * 0.72f, _hour.Sun, _hour.Glow, 2f, 11);
        c.Glow(sx, sy, r * 3f, new Color(255, 252, 232), 0.55f, 1.4f, 5);
        c.Disc(sx, sy, r, new Color(255, 253, 238));

        // a bank of clouds over the sea, half lost in the haze
        float unit = Height / 180f;
        for (int i = 0; i < 9; i++)
        {
            int wide = (int)((34 + 40 * SkyCanvas.Dice(i, 1, 301)) * unit), tall = (int)((11 + 13 * SkyCanvas.Dice(i, 2, 301)) * unit);
            Stamp(c, Cumulus(wide, tall, 90 + i * 5, 0.42f), (int)(Width * (i / 8.5f)) - wide / 2 + (int)(14 * SkyCanvas.Dice(i, 3, 301)), Horizon - tall + 1 - (int)(3 * SkyCanvas.Dice(i, 4, 301)));
        }
        return c;
    }

    private static void Stamp(SkyCanvas onto, SkyCanvas what, int left, int top)
    {
        for (int y = 0; y < what.Height; y++)
        {
            for (int x = 0; x < what.Width; x++)
            {
                Color tone = what.Pixels[y * what.Width + x];
                if (tone.A > 0)
                    onto.Put(left + x, top + y, tone);
            }
        }
    }

    /// <summary>
    /// A white cloud of good weather: a flat floor and round towers over it. Every puff is a ball, and the light comes from
    /// above and from the left.
    /// </summary>
    private SkyCanvas Cumulus(int wide, int tall, int seed, float haze)
    {
        wide = Math.Max(14, wide);
        tall = Math.Max(7, tall);
        var c = new SkyCanvas(wide, tall);
        var puffs = new List<(float X, float Y, float R)>();
        float floor = tall - 1.5f;
        int towers = 2 + (int)(SkyCanvas.Dice(seed, 0, 201) * 2.4f), tallest = (int)(SkyCanvas.Dice(seed, 9, 201) * towers);
        for (int t = 0; t < towers; t++)
        {
            float middle = wide * (0.24f + 0.52f * t / Math.Max(1f, towers - 1f)) + (SkyCanvas.Dice(seed, t, 202) - 0.5f) * wide * 0.1f;
            float high = (tall - 3f) * (t == tallest ? 0.8f : 0.36f + 0.26f * SkyCanvas.Dice(seed, t, 203));
            for (int i = 0; i < 9; i++)
            {
                float up = i / 8f, r = tall * (0.27f - 0.12f * up) * (0.82f + 0.36f * SkyCanvas.Dice(seed + i, t, 204));
                puffs.Add((middle + (SkyCanvas.Dice(seed + i, t, 205) - 0.5f) * tall * (0.95f - 0.6f * up), floor - r * 0.5f - up * (high - r * 0.4f), r));
            }
        }
        for (float x = wide * 0.09f; x < wide * 0.93f; x += tall * 0.17f)
        {
            float edge = 1f - MathF.Abs(x / wide * 2f - 1f), r = tall * (0.07f + 0.12f * MathF.Sqrt(edge)) * (0.8f + 0.5f * SkyCanvas.Dice((int)x, seed, 206));
            puffs.Add((x, floor - r * 0.55f, r));
        }

        var light = Vector3.Normalize(new Vector3(-0.46f, -0.78f, 0.42f));
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                float best = -1f, lit = 0f;
                foreach ((float px, float py, float r) in puffs)
                {
                    float dx = x + 0.5f - px, dy = y + 0.5f - py, inside = r * r - dx * dx - dy * dy;
                    if (inside <= 0f)
                        continue;
                    // the lower puffs are nearer
                    float z = MathF.Sqrt(inside), near = z + py * 0.55f;
                    if (near <= best)
                        continue;
                    best = near;
                    lit = (dx * light.X + dy * light.Y + z * light.Z) / r;
                }
                if (best < 0f || y > floor + 0.6f * MathF.Sin(x * 0.5f + seed))
                    continue;
                float level = 0.56f + 0.44f * lit - 0.3f * MathF.Pow(y / (float)tall, 2.2f) + (SkyCanvas.Cloud(x / 4.5f, y / 3.5f, seed + 7, 2) - 0.5f) * 0.18f + (SkyCanvas.Check(x, y) - 0.5f) * 0.09f;
                int tone = level > 0.74f ? 4 : level > 0.56f ? 3 : level > 0.36f ? 2 : level > 0.2f ? 1 : 0;
                Color shown = _hour.Clouds[tone];
                c.Put(x, y, haze > 0f ? Color.Lerp(shown, _hour.Air[3], haze) : shown);
            }
        }
        return c;
    }

    /// <summary>The shadow of a cloud on the ground.</summary>
    private SkyCanvas PaintShade()
    {
        int wide = (int)(Width * 0.34f), tall = (int)(Height * 0.1f);
        var c = new SkyCanvas(wide, tall);
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                float dx = (x + 0.5f) / wide * 2f - 1f, dy = (y + 0.5f) / tall * 2f - 1f, in_ = 1f - MathF.Sqrt(dx * dx + dy * dy) + (SkyCanvas.Cloud(x / 16f, y / 6f, 77, 3) - 0.5f) * 0.6f;
                float dark = SkyCanvas.Step(Math.Clamp(in_ * 2.4f, 0f, 1f), 3, x, y) * 0.2f;
                if (dark > 0f)
                    c.Pixels[y * wide + x] = new Color(10, 24, 54) * dark;
            }
        }
        return c;
    }

    // ------------------------------------------------------------------ the valley
    private SkyCanvas PaintLand()
    {
        var c = new SkyCanvas(Width, Height);
        Sea(c);
        Peaks(c);
        Foothills(c);
        Fields(c);
        River(c);
        Woods(c);
        Village(c, (int)(Width * 0.115f), _shore + (int)(Height * 0.048f));
        Farm(c);
        return c;
    }

    private void Sea(SkyCanvas c)
    {
        float sun = Width * _hour.SunAt.X;
        for (int y = Horizon; y <= _shore + 2; y++)
        {
            float t = (y - Horizon) / (float)(_shore - Horizon);
            for (int x = 0; x < Width; x++)
            {
                Color water = Color.Lerp(new Color(190, 230, 246), new Color(66, 152, 214), SkyCanvas.Step(Math.Clamp(t * 1.15f, 0f, 1f), 5, x, y));
                float shine = Bell((x - sun) / (10f + t * 12f)) * (_hour.SunAt.Y > 0.6f ? 1f : 0.3f);
                if (SkyCanvas.Dice(x / 4, y, 31) > 0.86f - 0.5f * shine)
                    water = Color.Lerp(water, new Color(255, 250, 228), 0.5f + 0.4f * shine);
                c.Put(x, y, water);
            }
        }
    }

    /// <summary>The peaks at both sides, each with its face to the sun, its face in the shade and what is left of the snow.</summary>
    private void Peaks(SkyCanvas c)
    {
        (float X, float Up, float Slope)[] peaks =
        {
            (-0.02f, 0.2f, 0.95f), (0.075f, 0.275f, 1.15f), (0.17f, 0.2f, 1f), (0.255f, 0.115f, 0.85f), (0.325f, 0.05f, 0.6f),
            (0.68f, 0.05f, 0.6f), (0.76f, 0.115f, 0.8f), (0.845f, 0.19f, 1f), (0.935f, 0.25f, 1.1f), (1.03f, 0.2f, 0.95f)
        };
        for (int x = 0; x < Width; x++)
        {
            float top = 0f, rough = (SkyCanvas.Noise(x / 5f, 0.4f, 5) - 0.5f) * 5f + (SkyCanvas.Noise(x / 2.2f, 0.9f, 6) - 0.5f) * 2f;
            int mine = -1;
            for (int i = 0; i < peaks.Length; i++)
            {
                float up = peaks[i].Up * Height - MathF.Abs(x - peaks[i].X * Width) * peaks[i].Slope;
                if (up > top)
                    (top, mine) = (up, i);
            }
            if (mine < 0)
                continue;
            float high = peaks[mine].Up * Height;
            top += rough * Math.Min(1f, top / 14f) * (top > high - 3f ? 0.3f : 1f);
            int first = (int)(_shore + 1 - top);
            for (int y = first; y <= _shore + 2; y++)
            {
                float below = y - (_shore + 1 - high), edge = peaks[mine].X * Width + (SkyCanvas.Noise(below / 4f, mine, 17) - 0.42f) * below * 0.62f;
                bool sunny = x < edge;
                float crag = SkyCanvas.Noise((x + below * (sunny ? 0.8f : -0.8f)) / 4.4f, below / 9f, 23 + mine);
                Color rock = sunny ? crag > 0.55f ? new Color(172, 190, 222) : new Color(150, 170, 208) : crag > 0.6f ? new Color(118, 140, 188) : new Color(100, 122, 174);
                float snow = high * 0.36f + (SkyCanvas.Noise(x / 2.6f, mine * 3f, 29) - 0.5f) * high * 0.34f;
                if (below < snow)
                    rock = sunny ? new Color(255, 255, 255) : new Color(206, 222, 248);
                c.Put(x, y, Hazy(rock, 0.2f + 0.34f * Math.Clamp(below / Math.Max(1f, high), 0f, 1f)));
            }
        }
    }

    /// <summary>Round green hills between the mountains and the valley, with the crest full of trees.</summary>
    private void Foothills(SkyCanvas c)
    {
        for (int x = 0; x < Width; x++)
        {
            float side = MathF.Abs(x / (float)Width - 0.5f) * 2f;
            float back = (3f + 15f * SkyCanvas.Noise(x / 27f, 0.3f, 41)) * Math.Clamp((side - 0.34f) * 2.6f, 0f, 1f) * (Height / 180f);
            float near = (1.5f + 7f * SkyCanvas.Noise(x / 17f, 0.8f, 43)) * Math.Clamp((side - 0.16f) * 2.4f, 0.12f, 1f) * (Height / 180f);
            float leaf = SkyCanvas.Noise(x / 1.7f, 0.5f, 44) * 1.8f;
            for (int y = (int)(_shore + 2 - back - leaf); y <= _shore + 3; y++)
                c.Put(x, y, Hazy(SkyCanvas.Noise(x / 2.3f, y / 1.9f, 45) > 0.52f ? new Color(112, 168, 128) : new Color(86, 144, 116), 0.24f));
            for (int y = (int)(_shore + 3 - near - leaf * 0.7f); y <= _shore + 3; y++)
                c.Put(x, y, Hazy(SkyCanvas.Noise(x / 2.1f, y / 1.7f, 46) > 0.5f ? new Color(122, 186, 104) : new Color(92, 156, 90), 0.1f));
        }
    }

    /// <summary>How near something of the valley is, from its row: 0 at the shore of the sea.</summary>
    private float Near(int y) => y - _shore + 0.5f;

    private static float RowOf(float near) => MathF.Log(near / 2.1f + 1f) * 3.3f;

    /// <summary>The valley, divided in fields that open like a fan from the horizon.</summary>
    private void Fields(SkyCanvas c)
    {
        for (int y = _shore + 2; y < Height; y++)
        {
            float d = Near(y), row = RowOf(d);
            int band = (int)row;
            bool starts = (int)RowOf(d - 1f) != band;
            float size = 1.5f + 1.2f * SkyCanvas.Dice(band, 3, 61), start = SkyCanvas.Dice(band, 4, 61) * 7f + 100f, wide = size * (d + 7f);
            for (int x = 0; x < Width; x++)
            {
                if (y > _ground[x] + 4f)
                    continue;
                float column = (x + (SkyCanvas.Noise(y / 5f, band, 63) - 0.5f) * 2f - Middle) / wide + start;
                int cell = (int)MathF.Floor(column);
                float along = column - cell;
                Color tone;
                if (along * wide < 1f + d * 0.03f || starts && d > 6f && SkyCanvas.Dice(x / 2, y, 65) > 0.12f)
                    tone = SkyCanvas.Dice(x, y, 66) > 0.5f ? new Color(84, 142, 72) : new Color(68, 122, 66);
                else
                    tone = Field(cell, band, along, wide, x, y);
                tone = SkyCanvas.Shade(tone, 0.95f + 0.1f * SkyCanvas.Noise(x / 19f, y / 6f, 67));
                c.Put(x, y, Hazy(tone, 0.34f * MathF.Exp(-d / 9f)));
            }
        }
    }

    /// <summary>The colors of a field, by rows: grass, tulips, rape or earth that has just been worked.</summary>
    private static Color Field(int cell, int band, float along, float wide, int x, int y)
    {
        float dice = SkyCanvas.Dice(cell, band, 62);
        (Color One, Color Two) = dice switch
        {
            < 0.17f => (new Color(156, 210, 98), new Color(146, 202, 92)),
            < 0.33f => (new Color(126, 188, 84), new Color(118, 180, 80)),
            < 0.47f => (new Color(250, 142, 178), new Color(112, 176, 84)),
            < 0.58f => (new Color(236, 92, 84), new Color(104, 166, 78)),
            < 0.72f => (new Color(252, 222, 96), new Color(240, 202, 74)),
            < 0.82f => (new Color(172, 124, 82), new Color(126, 178, 80)),
            < 0.92f => (new Color(188, 146, 232), new Color(108, 170, 84)),
            _ => (new Color(255, 246, 236), new Color(120, 180, 88))
        };
        int rows = Math.Max(2, (int)(wide / 4.2f));
        if (dice < 0.33f || wide / rows < 2.4f)
            return dice < 0.33f ? SkyCanvas.Noise(x / 3f, y / 1.6f, 64) > 0.55f ? One : Two : Color.Lerp(One, Two, 0.3f);
        float at = along * rows;
        return at - MathF.Floor(at) < 0.58f ? SkyCanvas.Dice(x, y, 68) > 0.82f ? Color.Lerp(One, Color.White, 0.25f) : One : Two;
    }

    private float RiverAt(float near) => Width * 0.555f + MathF.Sin(near * 0.21f + 0.4f) * (1.5f + near * 0.42f) + near * 0.35f;

    private void River(SkyCanvas c)
    {
        for (int y = _shore + 1; y < Height; y++)
        {
            float d = Near(y), middle = RiverAt(d), half = 0.9f + d * 0.12f;
            for (int x = (int)(middle - half - 2f); x <= middle + half + 2f; x++)
            {
                if (x < 0 || x >= Width || y > _ground[x] + 4f)
                    continue;
                float off = MathF.Abs(x + 0.5f - middle);
                if (off > half + 1.2f)
                    continue;
                c.Put(x, y, off > half ? new Color(214, 204, 150) : x < middle - half * 0.3f ? new Color(176, 226, 246) : SkyCanvas.Dice(x / 2, y, 71) > 0.8f ? new Color(224, 246, 252) : new Color(104, 186, 232));
            }
        }
    }

    private void Woods(SkyCanvas c)
    {
        int many = (int)(110 * Width / 320f);
        for (int i = 0; i < many; i++)
        {
            float d = 2f + MathF.Pow(i / (float)many, 1.5f) * Height * 0.17f;
            int x = (int)(SkyCanvas.Dice(i, 1, 81) * Width), y = _shore + (int)d;
            if (MathF.Abs(x - RiverAt(d)) < 3f + d * 0.2f || y > GroundAt(x) + 3f || x > Width * 0.09f && x < Width * 0.33f && d < Height * 0.08f)
                continue;
            Bush(c, x, y, 1.1f + d * 0.085f, SkyCanvas.Dice(i, 2, 81) > 0.72f ? Blossom : Leafy, i);
        }
    }

    /// <summary>A round tree seen from far away, with its shadow at its right.</summary>
    private static void Bush(SkyCanvas c, int x, int y, float r, Color[] tones, int seed)
    {
        for (int k = 0; k <= (int)(r * 1.6f); k++)
            c.Mix(x + k, y + 1, new Color(30, 62, 48), 0.4f);
        c.Put(x, y, new Color(112, 80, 58));
        float cy = y - r * 1.05f;
        for (int py = (int)(cy - r - 1f); py <= cy + r; py++)
        {
            for (int px = (int)(x - r - 1f); px <= x + r + 1f; px++)
            {
                float dx = (px + 0.5f - x - 0.5f) / r, dy = (py + 0.5f - cy) / r, d = dx * dx + dy * dy + (SkyCanvas.Dice(px, py, seed) - 0.5f) * 0.3f;
                if (d > 1f)
                    continue;
                float lit = 0.5f - dx * 0.34f - dy * 0.46f + (SkyCanvas.Dice(px, py, seed + 3) - 0.5f) * 0.3f;
                c.Put(px, py, tones[Math.Clamp((int)(lit * tones.Length), 0, tones.Length - 1)]);
            }
        }
    }

    private void Village(SkyCanvas c, int left, int ground)
    {
        Color red = new(204, 88, 72), blue = new(86, 122, 190), brown = new(156, 102, 74), green = new(92, 150, 112), cream = new(250, 234, 198), tan = new(226, 190, 144), white = new(246, 244, 238);
        void House(int x, int y, int wide, int tall, Color wall, Color roof, bool smokes, params int[] windows)
        {
            x += left;
            y += ground;
            for (int k = 0; k < wide + 3; k++)
                c.Mix(x + k + 1, y + 1, new Color(30, 62, 48), 0.36f);
            c.Block(x, y - tall + 1, wide, tall, wall);
            c.Block(x + wide - 2, y - tall + 1, 2, tall, SkyCanvas.Shade(wall, 0.82f));
            c.Block(x, y, wide, 1, SkyCanvas.Shade(wall, 0.7f));
            int high = Math.Max(3, wide / 3);
            for (int j = 0; j < high; j++)
            {
                int inset = high - 1 - j;
                c.Block(x - 1 + inset / 2, y - tall - inset, wide + 2 - inset / 2 * 2, 1, SkyCanvas.Shade(roof, j == 0 ? 0.78f : j % 2 == 0 ? 1f : 1.12f));
            }
            for (int i = 0; i < windows.Length; i += 2)
            {
                c.Block(x + windows[i], y - windows[i + 1], 2, 2, new Color(104, 164, 214));
                c.Put(x + windows[i], y - windows[i + 1], new Color(224, 246, 255));
            }
            if (!smokes)
                return;
            c.Block(x + wide - 4, y - tall - high - 1, 2, 3, new Color(150, 96, 84));
            _chimneys.Add(new Point(x + wide - 3, y - tall - high - 2));
        }

        House(4, -7, 9, 5, tan, brown, false, 2, 3, 6, 3);
        House(19, -6, 11, 6, cream, green, true, 2, 4, 7, 4);
        House(37, -7, 9, 5, white, blue, false, 2, 3, 6, 3);

        // the clock tower
        c.Block(left + 32, ground - 15, 5, 14, new Color(222, 214, 206));
        c.Block(left + 35, ground - 15, 2, 14, new Color(186, 178, 186));
        for (int j = 0; j < 5; j++)
            c.Block(left + 31 + j, ground - 16 - j, Math.Max(1, 7 - j * 2), 1, j == 0 ? new Color(64, 92, 160) : blue);
        c.Block(left + 33, ground - 13, 3, 3, new Color(255, 252, 232));
        c.Put(left + 34, ground - 12, new Color(70, 60, 80));

        House(-3, 2, 11, 6, cream, red, true, 2, 4, 7, 4);
        House(13, 3, 13, 7, white, red, false, 2, 5, 5, 5, 9, 5);
        House(31, 3, 10, 6, tan, blue, true, 2, 4, 6, 4);
        House(46, 1, 12, 6, cream, brown, false, 2, 4, 8, 4);
        foreach ((int x, int y, int kind) in new[] { (10, 4, 1), (28, 5, 0), (43, 4, 1), (61, 3, 0), (-8, 4, 0), (16, -5, 0), (49, -5, 1) })
            Bush(c, left + x, ground + y, 2.6f, kind == 1 ? Blossom : Leafy, 700 + x);
    }

    private void Farm(SkyCanvas c)
    {
        int x = _mill.X, y = _shore + (int)(Height * 0.052f);
        // the mill: its sails turn while the scene is seen
        for (int j = 0; j < 12; j++)
        {
            int half = 2 + j / 5;
            c.Block(x - half, y - 11 + j, half * 2 + 1, 1, new Color(240, 230, 210));
            c.Block(x + half - 1, y - 11 + j, 2, 1, new Color(204, 190, 176));
        }
        for (int j = 0; j < 3; j++)
            c.Block(x - 2 + j / 2, y - 12 - j, Math.Max(1, 5 - j / 2 * 2), 1, new Color(170, 92, 74));
        c.Block(x - 1, y - 3, 2, 4, new Color(130, 86, 64));

        // the barn and the silo
        int bx = x + 12, by = y + 3;
        c.Block(bx, by - 7, 14, 8, new Color(206, 74, 64));
        c.Block(bx + 11, by - 7, 3, 8, new Color(168, 56, 56));
        for (int j = 0; j < 5; j++)
            c.Block(bx - 1 + j, by - 8 - j, 16 - j * 2, 1, j == 0 ? new Color(102, 74, 82) : new Color(134, 100, 104));
        c.Block(bx + 4, by - 5, 5, 6, new Color(250, 240, 226));
        c.Line(bx + 4, by - 5, bx + 8, by, new Color(206, 74, 64));
        c.Line(bx + 8, by - 5, bx + 4, by, new Color(206, 74, 64));
        c.Block(bx + 17, by - 11, 4, 12, new Color(214, 216, 222));
        c.Block(bx + 19, by - 11, 2, 12, new Color(174, 178, 194));
        c.Block(bx + 17, by - 13, 4, 2, new Color(190, 84, 72));

        // cows
        for (int i = 0; i < 5; i++)
        {
            int cx = x - 16 + (int)(SkyCanvas.Dice(i, 1, 91) * 26f), cy = y + 5 + (int)(SkyCanvas.Dice(i, 2, 91) * 5f);
            if (cy > GroundAt(cx) - 1f || MathF.Abs(cx - RiverAt(Near(cy))) < 5f)
                continue;
            c.Block(cx, cy - 1, 4, 2, i % 2 == 0 ? new Color(255, 252, 244) : new Color(178, 118, 78));
            c.Put(cx + 1, cy - 1, new Color(74, 56, 60));
            c.Put(cx + 4, cy - 2, i % 2 == 0 ? new Color(255, 236, 224) : new Color(150, 96, 66));
            c.Put(cx, cy + 1, new Color(90, 72, 66));
            c.Put(cx + 3, cy + 1, new Color(90, 72, 66));
        }
    }

    // ------------------------------------------------------------------ the hill
    /// <summary>How much a blade of this length bends at a place, for a picture of the wind.</summary>
    private static int Bend(int x, int y, float wind, float length) => (int)MathF.Round((MathF.Sin(wind + x * 0.055f + y * 0.12f) * 0.9f - 0.55f) * Math.Min(2.2f, length * 0.26f));

    private SkyCanvas PaintHill(float wind)
    {
        var c = new SkyCanvas(Width, Height - _hillTop);
        for (int x = 0; x < Width; x++)
        {
            float top = _ground[x];
            for (int y = (int)top; y < Height; y++)
            {
                float below = (y - top) / (Height * 0.21f), light = 0.86f - below * 0.62f + (SkyCanvas.Cloud(x / 30f, y / 8f, 71, 3) - 0.5f) * 0.62f;
                if (y - top < 2f)
                    light += 0.2f;
                c.Put(x, y - _hillTop, SkyCanvas.Along(Grass, SkyCanvas.Step(Math.Clamp(light, 0f, 0.92f), 8, x, y)));
            }
        }

        // tufts, larger the nearer they are
        for (int row = 0; ; row++)
        {
            float down = row * 3.6f + row * row * 0.12f;
            if (down > Height * 0.24f)
                break;
            int step = 6 + row / 2;
            for (int i = 0; i * step < Width; i++)
            {
                if (SkyCanvas.Dice(i, row, 73) > 0.62f)
                    continue;
                int x = i * step + (int)(SkyCanvas.Dice(i, row, 74) * step), y = (int)(GroundAt(x) + down + SkyCanvas.Dice(i, row, 75) * 3f);
                Tuft(c, x, y - _hillTop, 2.4f + row * 0.42f, wind, SkyCanvas.Dice(i, row, 76) > 0.42f, x + y);
            }
        }
        // the crest
        for (int x = 0; x < Width; x++)
        {
            float dice = SkyCanvas.Dice(x, 7, 41);
            if (dice < 0.3f)
                continue;
            int tall = 1 + (int)(dice * 4.4f), bend = Bend(x, 0, wind, tall + 2f);
            for (int j = 0; j < tall; j++)
                c.Put(x + (int)MathF.Round(bend * j / (float)Math.Max(1, tall)), (int)_ground[x] - 1 - j - _hillTop, j >= tall - 1 ? Grass[5] : Grass[4]);
        }

        // flowers, by families, larger the nearer they are
        int flowers = (int)(150 * Width / 320f);
        for (int i = 0; i < flowers; i++)
        {
            float down = MathF.Pow(i / (float)flowers, 1.25f) * Height * 0.2f;
            int x = (int)(SkyCanvas.Dice(i, 1, 61) * Width), y = (int)(GroundAt(x) + down) + 1;
            bool small = down < Height * 0.055f;
            // nothing grows over the shoes of the two of them
            if (Math.Abs(x - Middle) < 36 && down > 2f && down < 14f)
                continue;
            int kind = (int)(SkyCanvas.Noise(x / 26f, y / 11f, 62) * 5.2f + SkyCanvas.Dice(i, 2, 61) * 1.4f) % Flowers.Length;
            Flower(c, small ? Buds[kind] : Flowers[kind], x, y - _hillTop, Bend(x, y, wind, small ? 4f : 9f));
        }
        Telescope(c);
        return c;
    }

    private static void Tuft(SkyCanvas c, int x, int y, float tall, float wind, bool light, int seed)
    {
        int bend = Bend(x, y, wind, tall);
        Color foot = light ? Grass[3] : Grass[1], tip = light ? Grass[5] : Grass[2];
        for (int blade = -1; blade <= 1; blade++)
        {
            int length = (int)(tall * (blade == 0 ? 1f : 0.66f) * (0.8f + 0.4f * SkyCanvas.Dice(seed, blade, 77)));
            for (int j = 0; j < length; j++)
            {
                float t = j / (float)Math.Max(1, length);
                c.Put(x + blade + (int)MathF.Round((blade * 1.3f + bend) * t * t), y - j, t > 0.62f ? tip : foot);
            }
        }
    }

    private sealed record Plant(int Wide, int Tall, Color[] Pixels);

    private static Plant Grown(string palette, params string[] rows) => new(rows[0].Length, rows.Length, CraftArt.FromRows(rows[0].Length, rows.Length, palette + " s4f9a4a S2f7443", rows));

    private const string TulipPink = "LffdbeaMff8fb8Dd4568e", TulipRed = "Lff9a86Mee4b4bDb02a44", TulipYellow = "Lfff6b0Mffd23eDe08f1f";

    private static readonly string[] TulipRows =
    {
        ".M.L.M.",
        ".MLLMD.",
        ".MLLMD.",
        ".MMMMD.",
        "..MMD..",
        "...s...",
        "s..s...",
        "ss.s.S.",
        ".ss.SS.",
        "..ssS..",
        "...s..."
    };

    private static string Spaced(string packed) => string.Concat(packed[..7], " ", packed[7..14], " ", packed[14..21]);

    private static readonly Plant[] Flowers =
    {
        Grown(Spaced(TulipPink), TulipRows),
        Grown("wffffff We3dcf5 yffd54a Ye59a20",
            "..w.w..",
            ".wwwww.",
            ".wwyww.",
            "wwyYyww",
            ".wwywW.",
            ".WwwwW.",
            "..W.W..",
            "...s...",
            "...s.S.",
            ".s.sSS.",
            "..ssS.."),
        Grown(Spaced(TulipRed), TulipRows),
        Grown("Lfff3a6 Mffd23e De79a1e",
            "..LLM..",
            ".LMMMD.",
            "LMLMMMD",
            "LMMMMMD",
            ".MMMDD.",
            "..DDD..",
            "...s...",
            "...s...",
            ".s.s.S.",
            "..ssS.."),
        Grown("Lcfe3ff M7fa6ff D4a62d6 yffe27a",
            "..L.M..",
            ".LMLMD.",
            ".MMyMD.",
            "..MyyM.",
            ".MDMDD.",
            "..D.D..",
            "...s...",
            "...s.S.",
            ".s.sSS.",
            "..ssS.."),
        Grown(Spaced(TulipYellow), TulipRows)
    };

    /// <summary>The same families, seen from farther.</summary>
    private static readonly Plant[] Buds =
    {
        Grown(Spaced(TulipPink), "L.M", "MMD", ".s.", ".s."),
        Grown("wffffff yffd54a", ".w.", "wyw", ".w.", ".s."),
        Grown(Spaced(TulipRed), "L.M", "MMD", ".s.", ".s."),
        Grown("Lfff3a6 Mffd23e", "LM", "MM", "s."),
        Grown("Lcfe3ff M7fa6ff yffe27a", ".L.", "MyM", ".M.", ".s."),
        Grown(Spaced(TulipYellow), "L.M", "MMD", ".s.", ".s.")
    };

    private static void Flower(SkyCanvas c, Plant plant, int x, int foot, int bend, float shade = 1f, int larger = 1)
    {
        for (int py = 0; py < plant.Tall * larger; py++)
        {
            float up = (plant.Tall * larger - 1 - py) / (float)Math.Max(1, plant.Tall * larger - 1);
            int off = (int)MathF.Round(bend * up);
            for (int px = 0; px < plant.Wide * larger; px++)
            {
                Color tone = plant.Pixels[py / larger * plant.Wide + px / larger];
                if (tone.A > 0)
                    c.Put(x - plant.Wide * larger / 2 + px + off, foot - plant.Tall * larger + 1 + py, shade < 1f ? SkyCanvas.Shade(tone, shade) : tone);
            }
        }
    }

    /// <summary>The telescope of the nights, waiting for the next one.</summary>
    private void Telescope(SkyCanvas c)
    {
        int tx = Middle - 66, ty = (int)GroundAt(tx) + 6 - _hillTop;
        Color wood = new(122, 82, 58), dark = new(84, 54, 48), brass = new(246, 200, 104), tube = new(74, 92, 150);
        for (int k = 0; k < 10; k++)
            c.Mix(tx - 3 + k, ty + 1, new Color(30, 62, 48), 0.3f);
        foreach (int foot in new[] { -5, 5, 0 })
            c.Line(tx, ty - 11, tx + foot, ty, foot == 0 ? dark : wood);
        for (int i = 0; i < 18; i++)
        {
            int x = tx - 8 + i, y = ty - 10 - (int)(i * 0.55f), thick = i < 13 ? 3 : 4;
            for (int k = 0; k < thick; k++)
                c.Put(x, y - k, i is 0 or 1 or 12 or 13 or 17 ? brass : k == thick - 1 ? new Color(126, 148, 206) : tube);
        }
    }

    /// <summary>The grass over the shoes of the two of them, and what grows at the feet of whoever looks.</summary>
    private SkyCanvas PaintFront(float wind)
    {
        var c = new SkyCanvas(Width, Height - _hillTop);
        for (int x = Middle - 46; x < Middle + 46; x++)
        {
            float dice = SkyCanvas.Dice(x, 9, 88);
            if (dice < 0.64f)
                continue;
            int foot = (int)GroundAt(x) + 8 + (int)(SkyCanvas.Dice(x, 10, 88) * 4f) - _hillTop, tall = 2 + (int)((dice - 0.6f) * 9f), bend = Bend(x, foot, wind, tall + 2f);
            for (int j = 0; j < tall; j++)
                c.Put(x + (int)MathF.Round(bend * j / (float)tall), foot - j, j > tall * 0.6f ? Grass[4] : Grass[2]);
        }

        // dark blades and large flowers in the corners, close to the eyes
        int low = c.Height;
        for (int side = 0; side < 2; side++)
        {
            for (int i = 0; i < (int)(Width * 0.24f); i++)
            {
                float dice = SkyCanvas.Dice(i, side, 89), fade = 1f - i / (Width * 0.24f);
                int x = side == 0 ? i : Width - 1 - i, tall = (int)((5f + 17f * dice) * fade * Height / 180f), bend = Bend(x, 3, wind, tall * 1.2f);
                for (int j = 0; j < tall; j++)
                {
                    float t = j / (float)Math.Max(1, tall);
                    c.Put(x + (int)MathF.Round(bend * t * t * 1.6f), low - 1 - j, t > 0.7f ? Grass[1] : SkyCanvas.Shade(Grass[0], 0.8f));
                }
            }
            for (int i = 0; i < 5; i++)
            {
                float dice = SkyCanvas.Dice(i, side, 93);
                int x = (int)(Width * (0.015f + 0.036f * i + 0.012f * dice)), up = (int)((14f - i * 3f + 5f * dice) * Height / 180f);
                x = side == 0 ? x : Width - 1 - x;
                int bend = Bend(x, 3, wind, 9f) * 2;
                for (int j = 0; j < up; j++)
                    c.Block(x + (int)MathF.Round(bend * 0.5f * j / Math.Max(1, up)), low - 1 - j, 2, 1, new Color(40, 100, 60));
                Flower(c, Flowers[(i * 2 + side * 3) % Flowers.Length], x + bend / 2, low - up, bend / 2, 1f, 2);
            }
        }
        return c;
    }

    // ------------------------------------------------------------------ the cherry tree
    private SkyCanvas PaintTree()
    {
        var c = new SkyCanvas(_treeBox.Width, _treeBox.Height);
        float unit = Height / 180f;
        int foot = (int)(Width * 0.895f), low = (int)GroundAt(foot) + 6;
        Color bark = new(98, 62, 62), edge = new(150, 102, 88), dark = new(70, 42, 52);

        (float X, float Y, float Way) Branch(float x, float y, float way, float length, float thick, float thin, int seed)
        {
            for (int i = 0; i < (int)length; i++)
            {
                float r = MathHelper.Lerp(thick, thin, i / length);
                int lx = (int)x - _treeBox.X, ly = (int)y - _treeBox.Y;
                c.Disc(lx, ly, Math.Max(0.7f, r), bark);
                if (r > 1.4f)
                {
                    c.Put((int)(lx - r * 0.6f), ly, edge);
                    c.Put((int)(lx + r * 0.7f), ly, dark);
                }
                x += MathF.Cos(way);
                y -= MathF.Sin(way);
                way += (SkyCanvas.Dice(i / 3, seed, 9) - 0.5f) * 0.18f;
            }
            return (x, y, way);
        }

        for (int k = -9; k < 16; k++)
            c.Mix(foot + k - _treeBox.X, low - _treeBox.Y + 1 + (k > 8 ? 1 : 0), new Color(24, 56, 44), 0.34f);
        for (int root = -1; root <= 1; root += 2)
            Branch(foot + root * 2f * unit, low - 1f, root > 0 ? -0.25f : MathF.PI + 0.25f, 5f * unit, 1.8f * unit, 0.8f, 5 + root);
        var trunk = Branch(foot, low, MathF.PI / 2f + 0.1f, Height * 0.17f, 4.4f * unit, 2.9f * unit, 3);
        Branch(trunk.X, trunk.Y, MathF.PI / 2f + 0.85f, Height * 0.15f, 2.3f * unit, 1f, 11);
        Branch(trunk.X, trunk.Y, MathF.PI / 2f + 0.1f, Height * 0.17f, 2.3f * unit, 1f, 12);
        Branch(trunk.X, trunk.Y, MathF.PI / 2f - 0.75f, Height * 0.15f, 2.2f * unit, 1f, 13);

        // the blossom: balls of flowers around the branches
        var puffs = new List<(float X, float Y, float R)>();
        float cx = foot - Height * 0.012f - _treeBox.X, cy = Height * 0.485f - _treeBox.Y, rx = Width * 0.088f, ry = Height * 0.135f;
        for (int i = 0; i < 26; i++)
        {
            float way = i * 2.39996f, far = MathF.Sqrt((i + 0.4f) / 26f);
            puffs.Add((cx + MathF.Cos(way) * far * rx, cy + MathF.Sin(way) * far * ry * (MathF.Sin(way) > 0f ? 0.72f : 1f), Height * (0.052f + 0.026f * SkyCanvas.Dice(i, 4, 141))));
        }
        var light = Vector3.Normalize(new Vector3(-0.5f, -0.76f, 0.42f));
        for (int y = 0; y < c.Height; y++)
        {
            for (int x = 0; x < c.Width; x++)
            {
                float best = -1f, lit = 0f, rim = 0f;
                float wx = x + 0.5f + (SkyCanvas.Noise(x / 1.8f, y / 1.8f, 145) - 0.5f) * 3.4f, wy = y + 0.5f + (SkyCanvas.Noise(x / 1.8f, y / 1.8f, 146) - 0.5f) * 3.4f;
                foreach ((float px, float py, float r) in puffs)
                {
                    float dx = wx - px, dy = wy - py, inside = r * r - dx * dx - dy * dy;
                    if (inside <= 0f)
                        continue;
                    float z = MathF.Sqrt(inside), near = z + py * 0.4f;
                    if (near <= best)
                        continue;
                    best = near;
                    lit = (dx * light.X + dy * light.Y + z * light.Z) / r;
                    rim = inside / (r * r);
                }
                if (best < 0f)
                    continue;
                float level = 0.5f + 0.4f * lit - 0.34f * (y - cy) / (ry * 1.6f) + (SkyCanvas.Dice(x, y, 147) - 0.5f) * 0.3f + (SkyCanvas.Noise(x / 2.4f, y / 2f, 148) - 0.5f) * 0.34f;
                // between two balls, near the bottom, the branches are seen
                if (rim < 0.12f && y > cy && SkyCanvas.Noise(x / 2.2f, y / 2.2f, 149) > 0.5f)
                    continue;
                c.Put(x, y, Blossom[level > 0.8f ? 4 : level > 0.58f ? 3 : level > 0.36f ? 2 : level > 0.16f ? 1 : 0]);
            }
        }
        return c;
    }

    private static readonly string[] BoatRows =
    {
        ".....fff.....",
        ".....tff.....",
        ".....tl......",
        "....rtll.....",
        "...rrtlll....",
        "...rrtllls...",
        "..rrrtllls...",
        "..rrrtlllls..",
        ".rrrdtlllls..",
        ".rrddtllllss.",
        ".....t.......",
        "hhhhhhhhhhhhh",
        ".hbbbbbbbbbh.",
        "..hhhhhhhhh.."
    };

    private static SkyCanvas PaintBoat()
    {
        var c = new SkyCanvas(BoatRows[0].Length, BoatRows.Length);
        Color[] pixels = CraftArt.FromRows(c.Width, c.Height, "tA47050 lFFFFFF sC4D4EE rF27A62 dC95450 hA45C42 bE2A070 fFFD24A", BoatRows);
        pixels.CopyTo(c.Pixels, 0);
        return c;
    }

    // ------------------------------------------------------------------ how it is seen
    private static void Put(SpriteBatch b, Texture2D picture, float x, float y, Rectangle? source = null, Color? tone = null) =>
        b.Draw(picture, new Vector2(x * Px, y * Px), source, tone ?? Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);

    private static void Dot(SpriteBatch b, float x, float y, Color tone, int wide = 1, int tall = 1) =>
        b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(x) * Px, (int)MathF.Round(y) * Px, wide * Px, tall * Px), tone);

    /// <summary>Everything that is behind the two of them.</summary>
    internal void DrawBack(SpriteBatch b, double now)
    {
        Bake();
        Put(b, _air!, 0, 0);
        DrawClouds(b, now);
        Put(b, _land!, 0, 0);
        DrawValley(b, now);
        int wind = WindNow(now);
        Put(b, _hill[wind]!, 0, _hillTop);
        for (int i = 0; i < 2; i++)
        {
            // the shadow of a cloud goes over the fields and climbs the hill
            float lap = Width * 1.5f, x = lap - (float)((now * (0.0075 + i * 0.0021) + i * lap * 0.55) % lap) - _shade!.Width * 0.6f;
            Put(b, _shade, MathF.Round(x), Horizon + Height * (0.07f + 0.13f * i));
        }
        DrawTree(b, now);
    }

    /// <summary>Between the two pictures of the wind there is a breath: gusts come and go.</summary>
    private static int WindNow(double now)
    {
        double t = now / WindMs + Math.Sin(now * 0.0007) * 2.2;
        return (int)(((long)Math.Floor(t) % Winds + Winds) % Winds);
    }

    private void DrawClouds(SpriteBatch b, double now)
    {
        // from the farthest to the nearest: kind, height, pace and where each one starts
        (int Kind, float Y, double Pace, float From)[] sky =
        {
            (4, 0.6f, 0.0011, 0.1f), (5, 0.52f, 0.0013, 0.62f), (4, 0.66f, 0.001, 0.86f), (5, 0.44f, 0.0015, 0.32f),
            (2, 0.3f, 0.0026, 0.74f), (3, 0.17f, 0.003, 0.2f), (2, 0.36f, 0.0024, 0.45f), (0, 0.02f, 0.0046, 0.52f), (1, 0.1f, 0.0042, 0.02f)
        };
        foreach ((int kind, float y, double pace, float from) in sky)
        {
            Texture2D cloud = _clouds[kind]!;
            float lap = Width + cloud.Width + 20f, x = Width + 10f - (float)((now * pace + from * lap) % lap);
            Put(b, cloud, MathF.Round(x), MathF.Round(Horizon * y));
        }
    }

    private void DrawValley(SpriteBatch b, double now)
    {
        // the sea sparkles
        for (int i = 0; i < 26; i++)
        {
            float beat = MathF.Sin((float)now * (0.0021f + 0.0013f * SkyCanvas.Dice(i, 1, 401)) + i * 2.3f);
            if (beat > 0.35f)
                Dot(b, Width * (0.3f + 0.4f * SkyCanvas.Dice(i, 2, 401)), Horizon + 1 + (int)(SkyCanvas.Dice(i, 3, 401) * (_shore - Horizon - 1)), Color.White * beat, beat > 0.8f ? 2 : 1);
        }

        // a sailing boat that is in no hurry
        float boat = MathF.Round(Width * (0.7f - 0.34f * (float)((now * 0.0000085 + 0.2) % 1)));
        int deck = Horizon + 3 + (MathF.Sin((float)now * 0.0016f) > 0.5f ? 1 : 0);
        Put(b, _boat!, boat, deck - _boat!.Height);
        for (int j = 0; j < 3; j++)
            Dot(b, boat + 3 + (j + (int)(now / 420)) % 2, deck + 1 + j, Color.White * (0.5f - j * 0.13f), 5 - j);

        // smoke of the kitchens
        for (int i = 0; i < _chimneys.Count; i++)
        {
            for (int k = 0; k < 4; k++)
            {
                float t = (float)((now / 3600 + k / 4.0 + i * 0.37) % 1);
                Dot(b, _chimneys[i].X - t * t * 9f + MathF.Sin(t * 7f + i) * 1.2f, _chimneys[i].Y - t * 11f, Color.White * (0.75f * (1f - t)), t > 0.35f ? 2 : 1, t > 0.6f ? 2 : 1);
            }
        }

        // the sails of the mill
        float turn = (float)(now * 0.0009 % Math.Tau);
        for (int arm = 0; arm < 4; arm++)
        {
            float way = turn + arm * MathHelper.PiOver2;
            for (int i = 1; i <= 8; i++)
            {
                var at = new Vector2(_mill.X + MathF.Cos(way) * i, _mill.Y + MathF.Sin(way) * i);
                Dot(b, at.X, at.Y, new Color(132, 92, 72));
                if (i > 2)
                    Dot(b, at.X - MathF.Sin(way) * 1.2f, at.Y + MathF.Cos(way) * 1.2f, i % 2 == 0 ? Color.White : new Color(232, 226, 218));
            }
        }

        // birds: a flock that crosses far away
        double lap = now % 26000;
        if (lap < 17000)
        {
            float x = Width * (1.08f - 1.25f * (float)(lap / 17000)), y = Horizon * (0.46f + 0.05f * MathF.Sin((float)(now / 26000 % 1 * 40)));
            for (int i = 0; i < 7; i++)
            {
                int rank = (i + 1) / 2, side = i % 2 == 0 ? 1 : -1;
                Bird(b, x + rank * 7f, y + rank * side * 4f + MathF.Sin((float)now * 0.002f + i) * 1.4f, (int)(now / 110 + i * 1.7) % 4);
            }
        }
    }

    private static void Bird(SpriteBatch b, float x, float y, int flap)
    {
        Color tone = new(255, 255, 255), dark = new(170, 190, 226);
        int up = flap == 0 ? -1 : flap == 2 ? 1 : 0;
        Dot(b, x - 2, y + up, tone);
        Dot(b, x - 1, y, tone);
        Dot(b, x, y, dark);
        Dot(b, x + 1, y, tone);
        Dot(b, x + 2, y + up, tone);
    }

    private void DrawTree(SpriteBatch b, double now)
    {
        // the wind moves the top more than the trunk, in whole pixels of the art
        const int strip = 3;
        for (int y = 0; y < _treeBox.Height; y += strip)
        {
            float loose = Math.Clamp(1f - y / (_treeBox.Height * 0.62f), 0f, 1f);
            float sway = (MathF.Sin((float)now * 0.0013f + y * 0.045f) * 1.25f - 0.4f) * loose;
            Put(b, _tree!, _treeBox.X + MathF.Round(sway), _treeBox.Y + y, new Rectangle(0, y, _treeBox.Width, Math.Min(strip, _treeBox.Height - y)));
        }
    }

    /// <summary>Everything that is nearer than the two of them.</summary>
    internal void DrawFront(SpriteBatch b, double now)
    {
        Bake();
        Put(b, _front[WindNow(now + 320)]!, 0, _hillTop);
        for (int i = 0; i < 3; i++)
        {
            // butterflies around the flowers
            float t = (float)now * (0.00034f + i * 0.00007f) + i * 2.1f, side = i == 1 ? 0.2f : 0.74f + i * 0.05f;
            var at = new Vector2(Width * (side + 0.1f * MathF.Sin(t * 1.7f)), Height * (0.87f + 0.045f * MathF.Sin(t * 3.1f)));
            var source = new Rectangle((i == 0 ? 256 : i == 1 ? 192 : 128) + (int)(now / 90 + i) % 4 * 16, 96, 16, 16);
            b.Draw(Game1.content.Load<Texture2D>("TileSheets\\critters"), at * Px, source, Color.White, 0f, new Vector2(8f), Px, MathF.Cos(t * 1.7f) > 0f ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 1f);
        }
    }

    /// <summary>The petals of the cherry tree, and the wind that takes them.</summary>
    internal void DrawWind(SpriteBatch b, double now)
    {
        for (int i = 0; i < _petalHomes.Count; i++)
        {
            (int sheet, float hx, float hy, float size) = _petalHomes[i];
            double lap = 6200 + size * 3600, t = (now / lap + i * 0.137) % 1;
            float x = (float)(hx - t * (1.02 + 0.3 * size)), y = hy + (float)(t * t * 0.44) + MathF.Sin((float)t * 19f + i) * 0.022f;
            int face = (int)(now / 130 + i * 3) % 4;
            Color tone = Blossom[2 + sheet];
            Dot(b, x * Width, y * Height, tone, face is 0 or 1 ? 2 : 1, face is 1 or 2 ? 2 : 1);
        }

        // a stroke of wind with a curl, now and then
        for (int i = 0; i < 2; i++)
        {
            double lap = 5200 + i * 1700, t = now / lap + i * 0.5;
            int turn = (int)Math.Floor(t);
            float s = (float)(t - turn) * 1.5f, high = Horizon * (0.24f + 0.5f * SkyCanvas.Dice(turn, i, 451)), knot = 0.32f + 0.3f * SkyCanvas.Dice(turn, i, 452);
            for (int k = 0; k < 46; k++)
            {
                float at = s - k * 0.0062f;
                if (at is < 0f or > 1f)
                    continue;
                float x = Width * (1.02f - 1.1f * at), y = high + MathF.Sin(at * 8f + turn) * 4f, curl = Math.Clamp((at - knot) / 0.17f, 0f, 1f) * MathF.Tau;
                x -= MathF.Sin(curl) * -7f;
                y -= (1f - MathF.Cos(curl)) * 6f;
                Dot(b, x, y, Color.White * (0.6f * (1f - k / 46f) * Math.Min(1f, Math.Min(at, 1f - at) * 9f)), 2);
            }
        }
    }
}
