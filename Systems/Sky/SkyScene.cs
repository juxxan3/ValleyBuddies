using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// The hill from which the two of them look at the sky: the Milky Way, the sea and the village far away, the hill with its
/// grass, a lantern, a telescope and an old tree, with the colors of the season. Painted once, in layers, when it is opened.
/// </summary>
internal sealed class SkyScene : IDisposable
{
    /// <summary>The colors of a night of each season.</summary>
    private sealed record Night(Color[] Air, Color Milk, Color Far, Color Middle, Color Near, Color Light, Color[] Leaves, Color[] Flowers);

    private static readonly Night[] Nights =
    {
        new(new Color[] { new(9, 10, 40), new(24, 24, 78), new(62, 46, 122), new(128, 78, 148), new(214, 132, 166) }, new(226, 176, 236), new(48, 38, 92), new(30, 30, 74), new(20, 30, 54), new(64, 104, 92),
            new Color[] { new(150, 84, 134), new(206, 126, 170), new(242, 180, 206) }, new Color[] { new(255, 190, 222), new(255, 240, 170), new(214, 190, 255) }),
        new(new Color[] { new(6, 12, 42), new(14, 32, 84), new(26, 72, 124), new(58, 128, 150), new(150, 196, 168) }, new(170, 226, 240), new(22, 52, 96), new(14, 40, 72), new(12, 36, 48), new(58, 122, 88),
            new Color[] { new(18, 62, 58), new(34, 96, 70), new(78, 146, 92) }, new Color[] { new(255, 240, 150), new(255, 255, 255), new(255, 150, 130) }),
        new(new Color[] { new(14, 9, 36), new(42, 20, 72), new(98, 38, 96), new(176, 74, 92), new(246, 150, 96) }, new(255, 190, 190), new(74, 34, 82), new(52, 24, 64), new(38, 22, 44), new(140, 84, 60),
            new Color[] { new(120, 44, 40), new(186, 80, 44), new(238, 142, 62) }, new Color[] { new(238, 142, 62), new(210, 80, 50), new(250, 200, 90) }),
        new(new Color[] { new(5, 12, 40), new(12, 34, 86), new(28, 76, 134), new(84, 144, 184), new(186, 222, 232) }, new(190, 232, 255), new(58, 96, 148), new(36, 66, 116), new(150, 180, 214), new(228, 242, 252),
            new Color[] { new(70, 100, 150), new(150, 184, 220), new(236, 246, 255) }, new Color[] { new(255, 255, 255), new(214, 236, 255), new(255, 255, 255) })
    };

    internal readonly int Width, Height;

    /// <summary>Where the sky meets the sea.</summary>
    internal readonly int Horizon;

    /// <summary>The middle of the hill, where the two of them are.</summary>
    internal readonly int Middle;

    internal readonly Season Season;

    internal readonly Texture2D Air, Land, Hill, Grass, Tree, Halo;

    /// <summary>The windows of the village, two by two pixels each.</summary>
    internal readonly List<Point> Windows = new();

    internal readonly Point Lantern, Telescope;

    /// <summary>The top of the tree, that moves with the wind, and where its trunk starts.</summary>
    internal readonly Rectangle Leaves;

    /// <summary>The colors of what falls from the tree.</summary>
    internal Color[] LeafTones => _night.Leaves;

    private readonly Night _night;
    private readonly float[] _ground;

    internal SkyScene(int width, int height, Season season)
    {
        Width = width;
        Height = height;
        Season = season;
        Horizon = (int)(height * 0.715f);
        Middle = width / 2;
        _night = Nights[(int)season];
        _ground = new float[width];
        for (int x = 0; x < width; x++)
        {
            float away = (x - Middle) / (width * 0.5f);
            _ground[x] = height * 0.8f + away * away * height * 0.115f + MathF.Sin(x * 0.045f + 1f) * 1.6f + MathF.Sin(x * 0.11f) * 0.8f;
        }
        Lantern = new Point(Middle + 21, (int)GroundAt(Middle + 21) + 2);
        Telescope = new Point(Middle - 34, (int)GroundAt(Middle - 34) + 3);
        Leaves = new Rectangle((int)(width * 0.74f), 0, width - (int)(width * 0.74f), (int)(height * 0.56f));

        Air = PaintAir();
        Land = PaintLand();
        Hill = PaintHill();
        Grass = PaintGrass();
        Tree = PaintTree();
        Halo = PaintHalo();
    }

    public void Dispose()
    {
        Air.Dispose();
        Land.Dispose();
        Hill.Dispose();
        Grass.Dispose();
        Tree.Dispose();
        Halo.Dispose();
    }

    /// <summary>The height of the hill at a column.</summary>
    internal float GroundAt(int x) => _ground[Math.Clamp(x, 0, Width - 1)];

    // ------------------------------------------------------------------ the sky
    private Texture2D PaintAir()
    {
        var c = new SkyCanvas(Width, Height);
        const int tones = 22;
        for (int y = 0; y < Height; y++)
        {
            float level = MathF.Pow(Math.Clamp(y / (float)Horizon, 0f, 1f), 1.35f);
            for (int x = 0; x < Width; x++)
            {
                Color tone = SkyCanvas.Along(_night.Air, SkyCanvas.Step(level, tones, x, y));

                // the Milky Way: a slanted band of light, with dark veins
                float d = y - Horizon * 0.42f + (x - Width * 0.5f) * 0.33f;
                float band = MathF.Exp(-Square(d / (Horizon * 0.21f)));
                float light = 0f;
                if (band > 0.02f)
                {
                    float mist = SkyCanvas.Cloud(x / 26f, y / 18f, 3, 5), vein = SkyCanvas.Cloud(x / 15f + 9f, y / 11f, 11, 4);
                    light = band * Math.Clamp(mist * 1.7f - 0.42f, 0f, 1f) * Math.Clamp(1.25f - MathF.Exp(-Square(d / (Horizon * 0.055f))) * Math.Clamp(vein * 2f - 0.55f, 0f, 1f) * 1.3f, 0f, 1f);
                }
                if (light > 0f)
                    tone = Color.Lerp(tone, _night.Milk, SkyCanvas.Step(light, 7, x, y) * 0.5f);

                // star dust, thicker in the band
                if (y < Horizon && SkyCanvas.Dice(x, y, 21) > 0.988f - 0.05f * light)
                    tone = Color.Lerp(tone, new Color(255, 246, 232), (0.25f + 0.75f * SkyCanvas.Dice(x, y, 22)) * 0.75f);
                c.Pixels[y * Width + x] = tone;
            }
        }
        Moon(c, Width * 0.115f, Height * 0.2f, Height * 0.052f);
        return c.Bake();
    }

    private static float Square(float v) => v * v;

    private static void Moon(SkyCanvas c, float cx, float cy, float r)
    {
        c.Glow(cx, cy, r * 4f, new Color(255, 240, 206), 0.42f, 2.4f, 7);
        for (int y = (int)(cy - r) - 1; y <= cy + r + 1; y++)
        {
            for (int x = (int)(cx - r) - 1; x <= cx + r + 1; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy), ex = dx - r * 0.52f, ey = dy + r * 0.3f;
                if (d < r && MathF.Sqrt(ex * ex + ey * ey) > r * 0.86f)
                    c.Put(x, y, d < r - 1.1f ? new Color(255, 250, 222) : new Color(240, 222, 170));
            }
        }
    }

    // ------------------------------------------------------------------ far away
    private Texture2D PaintLand()
    {
        var c = new SkyCanvas(Width, Height);
        int shore = Horizon + (int)(Height * 0.035f);

        // the sea, with what is left of the light
        Color glow = _night.Air[^1], deep = _night.Air[2];
        for (int y = Horizon; y < shore + 3; y++)
        {
            float t = (y - Horizon) / (float)(shore + 3 - Horizon) * 0.75f;
            Color water = SkyCanvas.Shade(Color.Lerp(glow, deep, t), 0.86f);
            for (int x = 0; x < Width; x++)
                c.Put(x, y, SkyCanvas.Dice(x / 3, y, 31) > 0.8f ? Color.Lerp(water, new Color(255, 240, 220), 0.35f) : water);
        }

        // mountains at both sides
        for (int x = 0; x < Width; x++)
        {
            float u = MathF.Abs(x / (float)Width - 0.46f) * 2f;
            float up = MathF.Pow(Math.Max(0f, u - 0.32f), 1.25f) * Height * 0.2f + (SkyCanvas.Noise(x / 11f, 0.5f, 5) - 0.5f) * 7f * Math.Min(1f, u * 1.6f);
            int top = (int)(Horizon + 3 - up);
            for (int y = Math.Max(0, top); y < shore + 4; y++)
                c.Put(x, y, y == top ? SkyCanvas.Shade(_night.Far, 1.12f) : _night.Far);
        }

        // the woods between the village and the hill
        for (int x = 0; x < Width; x++)
        {
            float up = 3f + 5f * SkyCanvas.Noise(x / 5f, 0.2f, 15) + 6f * SkyCanvas.Noise(x / 23f, 0.7f, 16) * MathF.Abs(x / (float)Width - 0.5f) * 2f;
            int top = (int)(shore + 4 - up * 0.55f) + 3;
            for (int y = top; y < Height; y++)
                c.Put(x, y, SkyCanvas.Shade(_night.Middle, y == top ? 1.18f : 0.94f));
        }
        Village(c, (int)(Width * 0.12f), shore + 3);
        return c.Bake();
    }

    private void Village(SkyCanvas c, int left, int ground)
    {
        Color wall = SkyCanvas.Shade(_night.Middle, 0.96f), roof = SkyCanvas.Shade(_night.Middle, 0.72f);
        void House(int x, int width, int height, params int[] windows)
        {
            x += left;
            c.Block(x, ground - height + 1, width, height, wall);
            for (int j = 0; j <= width / 2; j++)
                c.Block(x - 1 + j, ground - height - j, Math.Max(1, width + 2 - j * 2), 1, roof);
            for (int i = 0; i < windows.Length; i += 2)
                Windows.Add(new Point(x + windows[i], ground - windows[i + 1] - 1));
        }

        House(0, 9, 6, 2, 3, 6, 3);
        House(12, 7, 5, 2, 2);
        House(22, 12, 8, 2, 3, 8, 3, 5, 6);
        House(37, 8, 5, 3, 2);
        House(48, 10, 7, 2, 3, 7, 3);

        // the clock tower
        c.Block(left + 62, ground - 19, 6, 20, SkyCanvas.Shade(_night.Middle, 0.9f));
        for (int j = 0; j < 5; j++)
            c.Block(left + 61 + j, ground - 20 - j, Math.Max(1, 8 - j * 2), 1, SkyCanvas.Shade(_night.Middle, 0.66f));
        Windows.Add(new Point(left + 64, ground - 17));
    }

    // ------------------------------------------------------------------ the hill
    private Texture2D PaintHill()
    {
        var c = new SkyCanvas(Width, Height);
        for (int x = 0; x < Width; x++)
        {
            float top = _ground[x];
            for (int y = (int)top; y < Height; y++)
            {
                float below = y - top, lit = SkyCanvas.Step(Math.Max(0f, 1f - below / 9f) * 0.85f, 4, x, y);
                c.Put(x, y, Color.Lerp(SkyCanvas.Shade(_night.Near, 1f - 0.25f * Math.Min(1f, below / 40f)), _night.Light, lit));
            }
            Blades(c, x, (int)top - 1, 4.2f, 41, 0.35f, 0.62f);
        }

        // flowers, leaves or snow on the grass
        for (int i = 0; i < 46; i++)
        {
            int x = (int)(SkyCanvas.Dice(i, 1, 61) * Width);
            float top = GroundAt(x);
            int y = (int)top + 2 + (int)(MathF.Pow(SkyCanvas.Dice(i, 2, 61), 1.6f) * (Height - top - 4));
            Color tone = _night.Flowers[i % 3];
            c.Put(x, y, tone);
            if (i % 3 == 0)
                c.Put(x + 1, y, SkyCanvas.Shade(tone, 0.8f));
        }

        // the telescope
        Color wood = new(44, 34, 60), brass = new(150, 118, 92);
        foreach (int foot in new[] { -4, 0, 4 })
            c.Line(Telescope.X, Telescope.Y - 9, Telescope.X + foot, Telescope.Y, wood);
        for (int i = 0; i < 15; i++)
        {
            int x = Telescope.X - 7 + i, y = Telescope.Y - 8 - (int)(i * 0.55f), thick = i < 11 ? 3 : 4;
            for (int k = 0; k < thick; k++)
                c.Put(x, y - k, k == thick - 1 ? brass : i % 5 == 0 ? new Color(214, 170, 90) : SkyCanvas.Shade(wood, 1.5f));
        }

        // the lantern
        Color iron = new(92, 60, 44);
        c.Put(Lantern.X - 1, Lantern.Y - 9, iron);
        c.Put(Lantern.X, Lantern.Y - 10, iron);
        c.Put(Lantern.X + 1, Lantern.Y - 9, iron);
        for (int j = 0; j < 7; j++)
        {
            c.Put(Lantern.X - 2, Lantern.Y - 8 + j, iron);
            c.Put(Lantern.X + 2, Lantern.Y - 8 + j, iron);
            for (int k = -1; k <= 1; k++)
                c.Put(Lantern.X + k, Lantern.Y - 8 + j, j is >= 1 and <= 5 ? new Color(104, 84, 84) : iron);
        }
        return c.Bake();
    }

    private void Blades(SkyCanvas c, int x, int foot, float longest, int seed, float bald, float dark)
    {
        float dice = SkyCanvas.Dice(x, 7, seed);
        if (dice <= bald)
            return;
        int blades = 1 + (int)(dice * longest);
        for (int j = 0; j < blades; j++)
            c.Put(x, foot - j, SkyCanvas.Shade(_night.Light, (dark + (1f - dark) * j / blades) * (0.8f + 0.2f * SkyCanvas.Dice(x, j, 4))));
    }

    /// <summary>The grass in front of whoever sits on the hill.</summary>
    private Texture2D PaintGrass()
    {
        var c = new SkyCanvas(Width, Height);
        for (int x = Middle - 24; x < Middle + 19; x++)
        {
            int foot = (int)GroundAt(x) + 7;
            for (int y = (int)GroundAt(x) + 4; y < foot; y++)
                c.Put(x, y, SkyCanvas.Shade(_night.Light, 0.66f));
            Blades(c, x, (int)GroundAt(x) + 4, 5.4f, 88, 0.12f, 0.66f);
        }
        return c.Bake();
    }

    private Texture2D PaintHalo()
    {
        int r = (int)(Height * 0.17f);
        var c = new SkyCanvas(r * 2, r * 2);
        c.Glow(r, r, r, new Color(255, 190, 110), 0.62f, 1.7f, 5, 1.25f);
        return c.Bake();
    }

    // ------------------------------------------------------------------ the tree
    private Texture2D PaintTree()
    {
        var c = new SkyCanvas(Width, Height);
        bool bare = Season == Season.Winter;
        Color bark = SkyCanvas.Shade(_night.Near, bare ? 0.24f : 0.5f);
        var edge = new Color((byte)Math.Min(255, bark.R * 1.75f + 8f), (byte)Math.Min(255, bark.G * 1.75f + 8f), (byte)Math.Min(255, bark.B * 1.75f + 8f));
        float size = Height / 180f;

        (float X, float Y, float Way) Branch(float x, float y, float way, float length, float thick, float thin, bool snow, int seed)
        {
            int steps = Math.Max(2, (int)length);
            for (int i = 0; i < steps; i++)
            {
                float r = MathHelper.Lerp(thick, thin, i / (float)steps);
                c.Disc(x, y, Math.Max(0.7f, r), bark);
                if (r > 1.3f)
                    c.Put((int)(x - r * 0.55f), (int)y, edge);
                if (snow && MathF.Abs(MathF.Cos(way)) > 0.35f)
                {
                    int top = (int)(y - Math.Max(0.7f, r));
                    c.Put((int)x, top - 1, new Color(196, 220, 244));
                    c.Put((int)x, top, new Color(236, 246, 255));
                }
                x += MathF.Cos(way);
                y -= MathF.Sin(way);
                way += (SkyCanvas.Dice(i / 3, seed, 9) - 0.5f) * 0.16f;
            }
            return (x, y, way);
        }

        int foot = (int)(Width * 0.945f);
        var trunk = Branch(foot, (int)GroundAt(foot) + 6, MathF.PI / 2f + 0.06f, Height * 0.4f, 5.2f * size, 3.6f * size, false, 3);
        if (bare)
        {
            void Grow(float x, float y, float way, float length, float thick, int more, int seed)
            {
                var tip = Branch(x, y, way, length, thick, thick * 0.55f, true, seed);
                if (more <= 0)
                    return;
                Grow(tip.X, tip.Y, tip.Way + 0.5f * (0.8f + 0.5f * SkyCanvas.Dice(seed, 0, 5)), length * (0.66f + 0.12f * SkyCanvas.Dice(seed, 0, 6)), thick * 0.58f, more - 1, seed * 2);
                Grow(tip.X, tip.Y, tip.Way - 0.42f * (0.8f + 0.5f * SkyCanvas.Dice(seed, 1, 5)), length * (0.66f + 0.12f * SkyCanvas.Dice(seed, 1, 6)), thick * 0.58f, more - 1, seed * 2 + 1);
            }
            Grow(trunk.X, trunk.Y, MathF.PI / 2f + 0.95f, Height * 0.24f, 2.7f * size, 3, 11);
            Grow(trunk.X, trunk.Y, MathF.PI / 2f + 0.3f, Height * 0.26f, 2.7f * size, 3, 12);
            Grow(trunk.X, trunk.Y, MathF.PI / 2f - 0.55f, Height * 0.2f, 2.7f * size, 3, 13);
            Grow(trunk.X, trunk.Y, MathF.PI / 2f + 1.5f, Height * 0.16f, 2.7f * size, 3, 14);
            return c.Bake();
        }

        Branch(trunk.X, trunk.Y, MathF.PI / 2f + 0.95f, Height * 0.26f, 2.6f * size, 1f, false, 11);
        Branch(trunk.X, trunk.Y, MathF.PI / 2f + 0.25f, Height * 0.24f, 2.6f * size, 1f, false, 12);
        Branch(trunk.X, trunk.Y, MathF.PI / 2f - 0.6f, Height * 0.2f, 2.6f * size, 1f, false, 13);

        // the leaves, in the tones of the night
        Color air = _night.Air[1];
        Color Dim(Color leaf, float own, float night) => new((byte)(leaf.R * own + air.R * night), (byte)(leaf.G * own + air.G * night), (byte)(leaf.B * own + air.B * night));
        Color dark = Dim(_night.Leaves[0], 0.62f, 0.3f), mid = Dim(_night.Leaves[1], 0.62f, 0.28f), light = Dim(_night.Leaves[2], 0.66f, 0.22f);
        float Thick(int x, int y)
        {
            float ex = (x - Width) / (Width * 0.235f), ey = (y - Height * 0.13f) / (Height * 0.4f);
            return 1f - MathF.Sqrt(ex * ex + ey * ey) + (SkyCanvas.Cloud(x / 9f, y / 7f, 131, 3) - 0.5f) * 0.95f;
        }
        for (int y = 0; y < Leaves.Bottom + 6; y++)
        {
            for (int x = Leaves.X - 14; x < Width; x++)
            {
                float thick = Thick(x, y), leaf = SkyCanvas.Noise(x / 2.1f, y / 1.7f, 140);
                if (thick <= 0.1f)
                {
                    if (thick > -0.1f && leaf > 0.8f)
                        c.Put(x, y, mid);
                    continue;
                }
                if (Thick(x, y + 2) <= 0.1f)
                {
                    c.Put(x, y, SkyCanvas.Shade(dark, 0.8f));
                    continue;
                }
                float tone = SkyCanvas.Cloud(x / 7f + 3f, y / 6f + 1.6f, 133, 2) * 0.62f + leaf * 0.38f + (Height * 0.13f - y) / (Height * 0.4f) * 0.16f + (SkyCanvas.Check(x, y) - 0.5f) * 0.1f;
                c.Put(x, y, tone < 0.47f ? dark : tone > 0.6f ? light : mid);
            }
        }
        return c.Bake();
    }

    // ------------------------------------------------------------------ the figure of a complete constellation
    /// <summary>The faint painting that shows between the lines once the twelve stars are there.</summary>
    internal static Texture2D PaintFigure(SkyFigure figure, float unit)
    {
        var c = new SkyCanvas((int)(SkyFigure.Wide * unit) + 2, (int)(SkyFigure.Tall * unit) + 2);
        foreach (int[] stroke in figure.Strokes)
        {
            if (stroke.Length < 4 || stroke[0] != stroke[^1])
                continue;
            float top = float.MaxValue, low = 0f;
            foreach (int star in stroke)
            {
                top = Math.Min(top, figure.Stars[star].Y * unit);
                low = Math.Max(low, figure.Stars[star].Y * unit);
            }
            for (int y = (int)top; y <= low; y++)
            {
                for (int x = 0; x < c.Width; x++)
                {
                    if (!IsInside(figure, stroke, (x + 0.5f) / unit, (y + 0.5f) / unit))
                        continue;
                    float strength = 0.3f + 0.2f * (1f - (y - top) / Math.Max(1f, low - top)) + 0.32f * (SkyCanvas.Cloud(x / 9f, y / 9f, 77, 3) - 0.5f);
                    c.Mix(x, y, figure.Glow, SkyCanvas.Step(strength, 8, x, y));
                }
            }
        }
        return c.Bake();
    }

    private static bool IsInside(SkyFigure figure, int[] stroke, float x, float y)
    {
        bool inside = false;
        for (int i = 1; i < stroke.Length; i++)
        {
            Vector2 a = figure.Stars[stroke[i - 1]], z = figure.Stars[stroke[i]];
            if (a.Y > y != z.Y > y && x < (z.X - a.X) * (y - a.Y) / (z.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }
}
