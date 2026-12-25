using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Effects;

/// <summary>
/// The sheet of the little things: fireflies that really glow, soap bubbles, notes, paper confetti, snowballs, flat stones,
/// smoke, dandelion seeds, a beetle, a shooting star, a heart, embers and a snowman. Painted once on the CPU; what has to
/// take a color is painted in whites and greys.
/// </summary>
internal static class LittleArt
{
    internal const int Wide = 128, Tall = 224;
    private const int Cell = 16;

    internal static Texture2D Paint()
    {
        var c = new SkyCanvas(Wide, Tall);
        for (int i = 0; i < 8; i++)
        {
            Firefly(c, i * Cell, 0, i);
            Bubble(c, i * Cell, Cell, i);
            Paper(c, i * 8, Cell * 3, i, false);
            Paper(c, 64 + i * 8, Cell * 3, i, true);
            Puff(c, i * Cell, Cell * 6, i);
        }
        Notes(c, Cell * 2);
        for (int i = 0; i < 4; i++)
        {
            Snowball(c, i * Cell, Cell * 4, i);
            SnowBurst(c, 64 + i * Cell, Cell * 4, i);
            Stone(c, i * Cell, Cell * 5, i);
            Crown(c, 64 + i * Cell, Cell * 5, i);
            Seed(c, i * Cell, Cell * 7, i);
            Meteor(c, i * 32, Cell * 9, i);
            Ember(c, 64 + i * Cell, Cell * 11, i);
        }
        Beetle(c, Cell * 8);
        Hearts(c, Cell * 11);
        Snowman(c, 0, Cell * 12);
        return c.Bake();
    }

    // ------------------------------------------------------------------ light
    /// <summary>Light without weight: it is added to what is behind.</summary>
    private static void Glow(SkyCanvas c, int x, int y, Color tone, float strength)
    {
        if (!c.Holds(x, y) || strength <= 0f)
            return;
        ref Color old = ref c.Pixels[y * c.Width + x];
        old = new Color((byte)Math.Min(255f, old.R + tone.R * strength), (byte)Math.Min(255f, old.G + tone.G * strength), (byte)Math.Min(255f, old.B + tone.B * strength), old.A);
    }

    private static void Halo(SkyCanvas c, float cx, float cy, float r, Color tone, float strength, float power)
    {
        for (int y = (int)(cy - r); y <= cy + r; y++)
        {
            for (int x = (int)(cx - r); x <= cx + r; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy) / r;
                if (d < 1f)
                    Glow(c, x, y, tone, SkyCanvas.Step(MathF.Pow(1f - d, power) * strength, 6, x, y));
            }
        }
    }

    private static void Firefly(SkyCanvas c, int left, int top, int i)
    {
        float light = MathF.Sin(MathF.PI * (i + 0.5f) / 8f);
        Halo(c, left + 8, top + 8, 3f + 5f * light, new Color(196, 232, 84), 0.25f + 0.55f * light, 1.5f);
        c.Block(left + 7, top + 7, 2, 2, Color.Lerp(new Color(120, 132, 40), new Color(255, 255, 196), light));
    }

    private static void Ember(SkyCanvas c, int left, int top, int i)
    {
        Color hot = i switch { 0 => new Color(255, 236, 150), 1 => new Color(255, 190, 84), 2 => new Color(246, 128, 48), _ => new Color(190, 66, 34) };
        Halo(c, left + 8, top + 8, 5.5f - i, hot, 0.55f - i * 0.1f, 1.6f);
        c.Block(left + 7, top + 7, i < 2 ? 2 : 1, i < 3 ? 2 : 1, hot);
    }

    /// <summary>A shooting star on its way down to the right, 32 by 32.</summary>
    private static void Meteor(SkyCanvas c, int left, int top, int i)
    {
        const float hx = 25f, hy = 23f;
        for (float t = 0f; t < 1f; t += 0.02f)
        {
            float x = left + hx - t * 24f, y = top + hy - t * 20f, light = MathF.Pow(1f - t, 1.4f);
            if (SkyCanvas.Dice((int)(t * 50f), i, 5) < 0.12f + t * 0.35f)
                continue;
            Glow(c, (int)x, (int)y, Color.Lerp(new Color(255, 250, 220), new Color(130, 160, 255), t), light);
            Glow(c, (int)x, (int)y + 1, new Color(150, 180, 255), light * 0.55f);
            Glow(c, (int)x - 1, (int)y, new Color(150, 180, 255), light * 0.35f);
        }
        Halo(c, left + hx, top + hy, 6.5f, new Color(255, 240, 190), 0.8f, 1.5f);
        int arm = i % 2 == 0 ? 3 : 2;
        for (int a = -arm; a <= arm; a++)
        {
            Glow(c, left + (int)hx + a, top + (int)hy, Color.White, 1f - Math.Abs(a) * 0.22f);
            Glow(c, left + (int)hx, top + (int)hy + a, Color.White, 1f - Math.Abs(a) * 0.22f);
        }
        c.Block(left + (int)hx, top + (int)hy, 1, 1, Color.White);
    }

    // ------------------------------------------------------------------ soap, paper and music
    private static void Bubble(SkyCanvas c, int left, int top, int i)
    {
        float cx = left + 8f, cy = top + 8f;
        if (i == 7)
        {
            for (int drop = 0; drop < 7; drop++)
            {
                float way = drop * MathF.Tau / 7f + 0.4f;
                c.Put((int)(cx + MathF.Cos(way) * 6.8f), (int)(cy + MathF.Sin(way) * 6.8f), new Color(150, 190, 225, 190));
            }
            return;
        }
        float r = i == 6 ? 6.6f : 5.5f + (i % 2 == 0 ? 0f : 0.35f);
        for (int y = top; y < top + Cell; y++)
        {
            for (int x = left; x < left + Cell; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy), way = MathF.Atan2(dy, dx) + i * 0.7f;
                if (d <= r && d > r - 1.05f && (i != 6 || SkyCanvas.Dice(x, y, 9) > 0.45f))
                {
                    float hue = (MathF.Sin(way * 2f) + 1f) / 2f;
                    Color rim = hue < 0.5f ? Color.Lerp(new Color(255, 176, 224), new Color(164, 222, 255), hue * 2f) : Color.Lerp(new Color(164, 222, 255), new Color(255, 246, 178), hue * 2f - 1f);
                    c.Put(x, y, rim * 0.86f);
                }
                else if (d < r - 1f && i < 6)
                {
                    c.Put(x, y, new Color(26, 34, 46, 14));
                }
            }
        }
        if (i < 6)
        {
            c.Put(left + 5, top + 5, Color.White);
            c.Put(left + 6, top + 4, Color.White);
            c.Put(left + 5, top + 6, Color.White * 0.7f);
            c.Put(left + 10, top + 11, Color.White * 0.6f);
        }
    }

    /// <summary>A little paper, or a curled ribbon, that turns in the air. The tint gives it its color.</summary>
    private static void Paper(SkyCanvas c, int left, int top, int i, bool ribbon)
    {
        if (ribbon)
        {
            for (int y = 0; y < 7; y++)
            {
                float wave = MathF.Sin(y * 0.95f + i * MathF.Tau / 8f);
                int x = left + 3 + (int)MathF.Round(wave * 2f);
                float light = 0.72f + 0.28f * MathF.Cos(y * 0.95f + i * MathF.Tau / 8f);
                c.Block(x, top + y, 2, 1, new Color(light, light, light));
            }
            return;
        }
        int[] tall = { 4, 3, 2, 1, 2, 3, 4, 3 };
        float[] shade = { 1f, 0.94f, 0.84f, 0.7f, 0.62f, 0.7f, 0.8f, 0.92f };
        int h = tall[i], first = top + (8 - h) / 2;
        for (int y = 0; y < h; y++)
        {
            float tone = shade[i] - (y == h - 1 && h > 1 ? 0.12f : 0f);
            c.Block(left + 1 + (h - 1 - y) / 2, first + y, 5, 1, new Color(tone, tone, tone));
        }
    }

    private static void Notes(SkyCanvas c, int top)
    {
        Shape(c, 0, top, 4, 2, "....w...", "....ww..", "....www.", "....w.ww", "....w..w", "....w..w", "....w.w.", ".wwww...", "wwwww...", "wwwwg...", ".wgg....");
        Shape(c, 16, top, 2, 2, "...wwwwwwwww", "...wwwwwwwww", "...w.......w", "...w.......w", "...w.......w", "...w.......w", ".www.....www", "wwww....wwww", "wwwg....wwwg", ".gg......gg.");
        Shape(c, 32, top, 5, 2, "....w", "....w", "....w", "....w", "....w", "....w", "....w", ".wwww", "wwwww", "wwwwg", ".wgg.");
        Shape(c, 48, top, 3, 2, "...wwwwwww", "...wwwwwww", "...w.....w", "...wwwwwww", "...w.....w", "...w.....w", ".www...www", "wwww..wwww", "wwwg..wwwg", ".gg....gg.");
        Line(c, new Rectangle(0, top, 64, Cell), new Color(52, 52, 66));
    }

    /// <summary>White is the body, grey its shadow; the outline comes after.</summary>
    private static void Shape(SkyCanvas c, int left, int top, int x, int y, params string[] rows)
    {
        for (int r = 0; r < rows.Length; r++)
        {
            for (int i = 0; i < rows[r].Length; i++)
            {
                if (rows[r][i] != '.')
                    c.Put(left + x + i, top + y + r, rows[r][i] == 'w' ? Color.White : new Color(190, 190, 206));
            }
        }
    }

    /// <summary>Draws a dark line around whatever there is in a part of the sheet.</summary>
    private static void Line(SkyCanvas c, Rectangle part, Color tone)
    {
        var old = (Color[])c.Pixels.Clone();
        for (int y = part.Y; y < part.Bottom; y++)
        {
            for (int x = part.X; x < part.Right; x++)
            {
                if (old[y * c.Width + x].A == 0 && (Solid(x - 1, y) || Solid(x + 1, y) || Solid(x, y - 1) || Solid(x, y + 1)))
                    c.Put(x, y, tone);
            }
        }

        bool Solid(int x, int y) => part.Contains(x, y) && old[y * c.Width + x].A > 127;
    }

    // ------------------------------------------------------------------ snow, stones, water
    private static readonly Color SnowLight = new(255, 255, 255), SnowMid = new(222, 234, 250), SnowDark = new(172, 194, 232), SnowLine = new(110, 134, 188);

    /// <summary>A ball of snow lit from above and from the left.</summary>
    private static void Ball(SkyCanvas c, float cx, float cy, float r, float tall = 1f)
    {
        for (int y = (int)(cy - r * tall - 1); y <= cy + r * tall + 1; y++)
        {
            for (int x = (int)(cx - r - 1); x <= cx + r + 1; x++)
            {
                float dx = (x + 0.5f - cx) / r, dy = (y + 0.5f - cy) / (r * tall), d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > 1f)
                    continue;
                float light = 0.62f - dx * 0.42f - dy * 0.55f - d * d * 0.18f + (SkyCanvas.Check(x, y) - 0.5f) * 0.2f;
                c.Put(x, y, d > 1f - 1.05f / r && dx + dy > -0.55f ? SnowLine : light > 0.66f ? SnowLight : light > 0.26f ? SnowMid : SnowDark);
            }
        }
    }

    private static void Snowball(SkyCanvas c, int left, int top, int i)
    {
        Ball(c, left + 8f, top + 8f, 4.6f);
        // two dimples that go around as it turns
        float way = i * MathF.PI / 2f;
        c.Put((int)(left + 8 + MathF.Cos(way) * 2.2f), (int)(top + 8 + MathF.Sin(way) * 2.2f), SnowDark);
        c.Put((int)(left + 8 - MathF.Cos(way) * 1.4f), (int)(top + 8 - MathF.Sin(way) * 1.4f), SnowMid);
    }

    private static void SnowBurst(SkyCanvas c, int left, int top, int i)
    {
        for (int bit = 0; bit < 13; bit++)
        {
            float way = bit * MathF.Tau / 13f + SkyCanvas.Dice(bit, 0, 3) * 0.5f, far = (1.6f + SkyCanvas.Dice(bit, 1, 3) * 2f) * (i + 1f), fall = i * i * 0.28f;
            float x = left + 8 + MathF.Cos(way) * far, y = top + 8 + MathF.Sin(way) * far * 0.85f + fall, r = (2.4f - i * 0.55f) * (0.6f + SkyCanvas.Dice(bit, 2, 3) * 0.6f);
            if (x < left + 1 || x > left + 14 || y < top + 1 || y > top + 14)
                continue;
            if (r > 1f)
                c.Disc(x, y, r, bit % 3 == 0 ? SnowDark : SnowMid);
            c.Put((int)x, (int)y, Color.White);
        }
    }

    private static void Stone(SkyCanvas c, int left, int top, int i)
    {
        string[] rows = i % 2 == 0
            ? new[] { "...ooooo...", ".oolllllmoo.", "olllllmmmmmo", "ommmmmmmmddo", ".oodddddooo.", "...ooooo...." }
            : new[] { "............", "..ooooooo...", ".ollllllmmo.", "ommmmmmmmddo", ".ooodddooo..", "............" };
        Color[] cells = CraftArt.FromRows(12, 6, "o2E3448 lB2BCCE m8590A8 d5A6480", rows);
        for (int y = 0; y < 6; y++)
        {
            for (int x = 0; x < 12; x++)
            {
                if (cells[y * 12 + x].A != 0)
                    c.Put(left + 2 + x, top + 5 + y, cells[y * 12 + x]);
            }
        }
        int spot = 4 + i * 2;
        c.Put(left + spot, top + 7, new Color(224, 232, 242));
    }

    /// <summary>The little crown of water a stone leaves where it touches.</summary>
    private static void Crown(SkyCanvas c, int left, int top, int i)
    {
        Color deep = new(96, 168, 232), clear = new(176, 224, 255);
        int[] tall = { 3, 7, 6, 2 };
        for (int s = -3; s <= 3; s++)
        {
            int h = Math.Max(0, tall[i] - Math.Abs(Math.Abs(s) - 2) * 2 + (s & 1));
            int x = left + 8 + s * (i + 2) / 2 - (s < 0 ? 0 : 1);
            for (int y = 0; y < h; y++)
            {
                if (i == 3 && y == 0 || i == 2 && y < h - 3)
                    continue;       // it has already left the water
                c.Put(x, top + 13 - y, y == h - 1 ? Color.White : y > h / 2 ? clear : deep);
            }
        }
        for (int x = -3 - i; x <= 3 + i; x++)
        {
            if ((x + i) % 2 == 0 || i < 2)
                c.Put(left + 7 + x, top + 14, i < 3 ? clear : new Color(176, 224, 255) * 0.6f);
        }
    }

    // ------------------------------------------------------------------ smoke, seeds, a beetle, hearts
    /// <summary>Smoke, steam, dust or breath: the tint decides.</summary>
    private static void Puff(SkyCanvas c, int left, int top, int i)
    {
        float grow = MathF.Sqrt((i + 1f) / 6f), gone = Math.Max(0f, (i - 3.4f) / 4f);
        var lobes = new (float X, float Y, float R)[] { (0f, 0.4f, 4.6f), (-3.1f, 1.4f, 3.1f), (3.2f, 1.2f, 3.2f), (-1.4f, -2.2f, 3.2f), (2f, -1.8f, 2.8f) };
        for (int y = top; y < top + Cell; y++)
        {
            for (int x = left; x < left + Cell; x++)
            {
                float inside = -1f, light = 0f;
                foreach ((float lx, float ly, float lr) in lobes)
                {
                    float dx = x + 0.5f - (left + 8f + lx * grow), dy = y + 0.5f - (top + 8f + ly * grow), r = lr * grow, d = 1f - MathF.Sqrt(dx * dx + dy * dy) / r;
                    if (d > inside)
                    {
                        inside = d;
                        light = -dx * 0.5f / r - dy * 0.7f / r;
                    }
                }
                if (inside <= 0f || SkyCanvas.Noise(x * 0.55f, y * 0.55f, 31) + (0.5f - inside) * 0.35f < gone * 1.25f)
                    continue;
                float tone = light + (SkyCanvas.Check(x, y) - 0.5f) * 0.3f > -0.2f ? 1f : 0.84f;
                c.Put(x, y, new Color(tone, tone, tone * 1.02f) * (1f - gone * 0.45f));
            }
        }
    }

    private static void Seed(SkyCanvas c, int left, int top, int i)
    {
        int lean = i switch { 0 => 0, 1 => 1, 2 => 0, _ => -1 };
        for (int ray = -3; ray <= 3; ray++)
            c.Line(left + 8 + lean, top + 8, left + 8 + lean * 2 + ray * 1.4f, top + 3 + Math.Abs(ray) * 0.6f, Color.White, 0.8f);
        for (int ray = -2; ray <= 2; ray++)
            c.Put((int)(left + 8 + lean * 2 + ray * 2.1f), (int)(top + 3 + Math.Abs(ray) * 0.9f), Color.White);
        c.Line(left + 8 + lean, top + 8, left + 8, top + 12, new Color(214, 206, 178));
        c.Block(left + 7, top + 12, 2, 2, new Color(132, 92, 58));
    }

    private static void Beetle(SkyCanvas c, int top)
    {
        for (int i = 0; i < 4; i++)
        {
            Color[] cells = CraftArt.FromRows(12, 9, "o2A1620 rD8433A R8E2230 kFFB49C w3A2632",
                "............",
                "...oooooo...",
                "..orrkkrroo.",
                ".orkrrorrwwo",
                ".orrrrorwwwo",
                ".oRrorrRwwo.",
                ".oRRRRRRooo.",
                i % 2 == 0 ? "..o.oo.oo..." : "...oo.oo.o..",
                i % 2 == 0 ? ".o...o...o.." : "..o...o...o.");
            for (int y = 0; y < 9; y++)
            {
                for (int x = 0; x < 12; x++)
                {
                    if (cells[y * 12 + x].A != 0)
                        c.Put(i * Cell + 2 + x, top + 5 + y, cells[y * 12 + x]);
                }
            }
        }
    }

    private static void Hearts(SkyCanvas c, int top)
    {
        for (int i = 0; i < 4; i++)
        {
            // two sizes: it beats
            string[] rows = i % 2 == 0
                ? new[] { ".oo.oo.", "ohhohho", "ohLhhho", "ohhhhdo", ".ohhdo.", "..odo..", "...o..." }
                : new[] { ".ooo.ooo.", "ohhhohhho", "ohLLhhhho", "ohLhhhhdo", "ohhhhhddo", ".ohhhddo.", "..ohddo..", "...odo...", "....o...." };
            int wide = rows[0].Length;
            Color[] cells = CraftArt.FromRows(wide, rows.Length, "o7A1F3E hF0567E LFFD2E0 dC2335E", rows);
            for (int y = 0; y < rows.Length; y++)
            {
                for (int x = 0; x < wide; x++)
                {
                    if (cells[y * wide + x].A != 0)
                        c.Put(i * Cell + 8 - wide / 2 + x, top + 8 - rows.Length / 2 + y, cells[y * wide + x]);
                }
            }
        }
    }

    // ------------------------------------------------------------------ the snowman
    /// <summary>24 by 32, with a scarf, a carrot and the straw hat of a farmer.</summary>
    private static void Snowman(SkyCanvas c, int left, int top)
    {
        Color twig = new(110, 72, 48), coal = new(44, 40, 60), straw = new(232, 190, 104), strawDark = new(176, 122, 58), red = new(214, 66, 70), redDark = new(150, 36, 58);
        c.Line(left + 6, top + 20, left + 1, top + 15, twig);
        c.Line(left + 2, top + 16, left + 1, top + 18, twig);
        c.Line(left + 18, top + 20, left + 23, top + 14, twig);
        c.Line(left + 21, top + 16, left + 23, top + 17, twig);
        Ball(c, left + 12f, top + 23f, 8.4f, 0.94f);
        Ball(c, left + 12f, top + 11.5f, 5.9f);
        c.Block(left + 6, top + 16, 12, 2, red);
        c.Block(left + 7, top + 18, 10, 1, redDark);
        c.Block(left + 14, top + 18, 3, 5, red);
        c.Block(left + 14, top + 22, 3, 1, redDark);
        c.Block(left + 16, top + 18, 1, 5, redDark);
        c.Put(left + 10, top + 10, coal);
        c.Put(left + 10, top + 11, coal);
        c.Put(left + 14, top + 10, coal);
        c.Put(left + 14, top + 11, coal);
        c.Block(left + 11, top + 12, 4, 1, new Color(240, 138, 48));
        c.Put(left + 11, top + 13, new Color(204, 96, 34));
        c.Put(left + 9, top + 13, coal);
        c.Put(left + 10, top + 14, coal);
        c.Put(left + 12, top + 15, coal);
        c.Put(left + 14, top + 14, coal);
        c.Put(left + 11, top + 21, coal);
        c.Put(left + 11, top + 25, coal);
        c.Block(left + 4, top + 7, 16, 1, straw);
        c.Block(left + 5, top + 8, 14, 1, strawDark);
        c.Block(left + 8, top + 3, 8, 4, straw);
        c.Block(left + 9, top + 2, 6, 1, straw);
        c.Block(left + 8, top + 6, 8, 1, red);
        c.Block(left + 14, top + 3, 2, 3, strawDark);
        c.Put(left + 10, top + 3, new Color(250, 224, 158));
        c.Put(left + 11, top + 4, new Color(250, 224, 158));
    }
}
