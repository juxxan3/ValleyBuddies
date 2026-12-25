using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The toys: walls of snow and of straw that break piece by piece, water balloons, the snow that stays on a head, leaves that
/// turn while they fall and the heap they make. Each sheet is painted on the CPU the first time somebody plays with it.
/// </summary>
internal static class GameInk
{
    internal enum Toy { SnowWall, StrawWall, SnowCap, SnowBody, Balloon, Burst, Puddle, Leaf, Acorn, Heap, Fish, Digit }

    /// <summary>The leaves of the sheet: a row for each tree, and the golden one at the end.</summary>
    internal const int LeafKinds = 4, LeafTurns = 4, GoldenLeaf = 3;

    private static readonly (int Wide, int Tall, int Pictures, int Rows)[] Sizes =
    {
        (28, 38, 4, 1), (28, 38, 4, 1), (22, 20, 4, 1), (34, 18, 1, 1), (12, 15, 4, 1), (40, 34, 6, 1), (44, 20, 4, 1), (15, 15, LeafTurns, LeafKinds), (11, 12, 1, 1), (100, 60, 6, 1), (16, 12, 1, 1), (9, 11, 10, 1)
    };

    private static readonly Texture2D?[] Painted = new Texture2D?[Sizes.Length];

    internal static void Forget()
    {
        for (int i = 0; i < Painted.Length; i++)
        {
            Painted[i]?.Dispose();
            Painted[i] = null;
        }
        KiteInk.Forget();
    }

    internal static Texture2D Of(Toy toy) => Painted[(int)toy] is { IsDisposed: false } done ? done : Paint(toy);

    internal static Rectangle Source(Toy toy, int picture = 0, int row = 0)
    {
        (int wide, int tall, int pictures, int rows) = Sizes[(int)toy];
        return new Rectangle(Math.Clamp(picture, 0, pictures - 1) * wide, Math.Clamp(row, 0, rows - 1) * tall, wide, tall);
    }

    /// <summary>One picture by its center.</summary>
    internal static void Draw(SpriteBatch b, Toy toy, int picture, Vector2 center, Color tone, float scale = 4f, float turn = 0f, float depth = 1f, int row = 0, bool flip = false)
    {
        Rectangle source = Source(toy, picture, row);
        b.Draw(Of(toy), new Vector2(MathF.Round(center.X), MathF.Round(center.Y)), source, tone, turn, new Vector2(source.Width / 2f, source.Height / 2f), scale, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);
    }

    /// <summary>One picture standing on a point of the ground.</summary>
    internal static void Stand(SpriteBatch b, Toy toy, int picture, Vector2 foot, Color tone, float scale = 4f, float depth = 1f, int row = 0, bool flip = false)
    {
        Rectangle source = Source(toy, picture, row);
        b.Draw(Of(toy), new Vector2(MathF.Round(foot.X), MathF.Round(foot.Y)), source, tone, 0f, new Vector2(source.Width / 2f, source.Height), scale, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);
    }

    private static Texture2D Paint(Toy toy)
    {
        (int wide, int tall, int pictures, int rows) = Sizes[(int)toy];
        var c = new SkyCanvas(wide * pictures, tall * rows);
        for (int row = 0; row < rows; row++)
        {
            for (int i = 0; i < pictures; i++)
            {
                int x = i * wide, y = row * tall;
                switch (toy)
                {
                    case Toy.SnowWall: Wall(c, x, i, false); break;
                    case Toy.StrawWall: Wall(c, x, i, true); break;
                    case Toy.SnowCap: Cap(c, x, i); break;
                    case Toy.SnowBody: Body(c, x); break;
                    case Toy.Balloon: Balloon(c, x, i); break;
                    case Toy.Burst: Burst(c, x, i); break;
                    case Toy.Puddle: Puddle(c, x, i); break;
                    case Toy.Leaf: Leaf(c, x, y, row, i); break;
                    case Toy.Acorn: Stamp(c, x, y, CraftArt.FromRows(11, 12, AcornTones, AcornRows), 11, 12); break;
                    case Toy.Heap: Heap(c, x, i); break;
                    case Toy.Fish: Stamp(c, x, y, CraftArt.FromRows(16, 12, FishTones, FishRows), 16, 12); break;
                    case Toy.Digit: Digit(c, x, i); break;
                }
            }
        }
        return Painted[(int)toy] = c.Bake();
    }

    internal static void Stamp(SkyCanvas c, int x, int y, Color[] pixels, int wide, int tall)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].A > 0)
                c.Put(x + i % wide, y + i / wide, pixels[i]);
        }
        _ = tall;
    }

    // ------------------------------------------------------------------ the figures of the board
    private static readonly string[] DigitRows =
    {
        ".#####. ...##.. .#####. .#####. ....### ####### .#####. ####### .#####. .#####.",
        "####### ..###.. ####### ####### ...#### ####### ####### ####### ####### #######",
        "##...## .####.. ##...## ##...## ..##.## ##..... ##..... .....## ##...## ##...##",
        "##...## ...##.. .....## ....### .##..## ######. ######. ....### ##...## ##...##",
        "##...## ...##.. ...###. ..####. ##...## ####### ####### ....##. .#####. #######",
        "##...## ...##.. ..###.. ....### ####### .....## ##...## ...###. ##...## .######",
        "##...## ...##.. .###... ##...## ####### ##...## ##...## ...##.. ##...## .....##",
        "####### .###### ####### ####### .....## ####### ####### ..###.. ####### #######",
        ".#####. .###### ####### .#####. .....## .#####. .#####. ..##... .#####. .#####."
    };

    /// <summary>A fat figure with a dark line around it, in greys, so that each player has it in their own color.</summary>
    private static void Digit(SkyCanvas c, int left, int digit)
    {
        bool In(int x, int y) => x is >= 0 and < 7 && y is >= 0 and < 9 && DigitRows[y][digit * 8 + x] == '#';
        for (int y = -1; y <= 9; y++)
        {
            for (int x = -1; x <= 7; x++)
            {
                if (In(x, y))
                    c.Put(left + x + 1, y + 1, !In(x, y - 1) ? Color.White : !In(x, y + 1) ? new Color(196, 188, 204) : new Color(236, 232, 238));
                else if (In(x - 1, y) || In(x + 1, y) || In(x, y - 1) || In(x, y + 1) || In(x - 1, y - 1) || In(x + 1, y - 1) || In(x - 1, y + 1) || In(x + 1, y + 1))
                    c.Put(left + x + 1, y + 1, new Color(66, 48, 82));
            }
        }
    }

    // ------------------------------------------------------------------ balls with a line around them
    private readonly record struct Tones(Color Line, Color Light, Color Body, Color Shade, Color Deep);

    private static readonly Tones Snow = new(new Color(94, 112, 168), Color.White, new Color(236, 243, 255), new Color(196, 212, 242), new Color(154, 176, 222));
    private static readonly Tones Straw = new(new Color(110, 66, 26), new Color(255, 230, 146), new Color(240, 192, 84), new Color(212, 148, 56), new Color(164, 104, 40));
    private static readonly Tones Water = new(new Color(38, 84, 160), new Color(236, 250, 255), new Color(150, 214, 250), new Color(92, 170, 238), new Color(60, 128, 210));

    /// <summary>Paints whatever this function says is inside, with light from above and a line around it.</summary>
    private static void Solid(SkyCanvas c, int left, int top, int wide, int tall, Tones tone, Func<int, int, bool> inside)
    {
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                if (!inside(x, y))
                    continue;
                Color ink;
                if (!inside(x, y - 1) || !inside(x, y + 1) || !inside(x - 1, y) || !inside(x + 1, y))
                    ink = tone.Line;
                else if (!inside(x, y + 2) || !inside(x + 2, y + 1))
                    ink = tone.Deep;
                else if (!inside(x, y + 4) || !inside(x + 3, y + 2))
                    ink = tone.Shade;
                else if (!inside(x, y - 2) || !inside(x - 2, y - 1))
                    ink = tone.Light;
                else
                    ink = tone.Body;
                c.Put(left + x, top + y, ink);
            }
        }
    }

    private static bool InDisc(float x, float y, float cx, float cy, float rx, float ry) => (x + 0.5f - cx) * (x + 0.5f - cx) / (rx * rx) + (y + 0.5f - cy) * (y + 0.5f - cy) / (ry * ry) < 1f;

    // ------------------------------------------------------------------ the walls
    /// <summary>
    /// A wall that goes away from who looks: its top, and the end that faces the camera. It loses the blocks of the top first,
    /// then half of itself, and at last it is a heap.
    /// </summary>
    private static void Wall(SkyCanvas c, int left, int state, bool straw)
    {
        Tones t = straw ? Straw : Snow;
        if (state == 3)
        {
            Solid(c, left, 18, 28, 20, t, (x, y) => InDisc(x, y, 14f, 14f, 12.5f, 5.2f) || InDisc(x, y, 9f, 10.5f, 6f, 4.4f) || InDisc(x, y, 18f, 9.5f, 5.4f, 4.2f));
            Fleck(c, left, 24, 28, 12, straw);
            return;
        }

        int high = state == 0 ? 15 : state == 1 ? 12 : 7, back = 36 - 13 - high;
        // the top
        for (int y = back; y < 36 - high; y++)
        {
            for (int x = 3; x < 25; x++)
            {
                bool rim = x is 3 or 24 || y == back;
                c.Put(left + x, y, rim ? t.Line : y == back + 1 || x == 4 ? t.Light : (y - back) % 6 == 0 ? t.Shade : t.Body);
            }
        }
        // the end that is seen
        for (int y = 36 - high; y < 37; y++)
        {
            for (int x = 3; x < 25; x++)
            {
                int course = (y - (36 - high)) / 5, seam = course % 2 == 0 ? 10 : 6;
                bool line = x is 3 or 24 || y == 36, joint = (y - (36 - high)) % 5 == 4 || (x - 3) % seam == seam - 1;
                c.Put(left + x, y, line ? t.Line : joint ? t.Deep : y == 36 - high ? t.Light : (y - (36 - high)) % 5 == 0 ? t.Body : t.Shade);
            }
        }
        if (straw)
        {
            // the strings of the bales
            for (int y = back + 1; y < 36; y++)
            {
                c.Put(left + 9, y, new Color(196, 70, 58));
                c.Put(left + 18, y, new Color(196, 70, 58));
            }
            for (int i = 0; i < 34; i++)
            {
                int x = 4 + (int)(SkyCanvas.Dice(i, state, 3) * 19f), y = back + 1 + (int)(SkyCanvas.Dice(i, state, 7) * (34 - back));
                c.Put(left + x, y, i % 3 == 0 ? t.Light : i % 3 == 1 ? t.Deep : t.Body);
            }
            // loose straws around it
            for (int i = 0; i < 8; i++)
                c.Line(left + (i % 2 == 0 ? 3 : 24), back + 4 + i * 3, left + (i % 2 == 0 ? 1 : 26), back + 2 + i * 3, t.Shade);
        }
        else
        {
            // round corners, as snow has
            foreach ((int x, int y) in new[] { (3, back), (24, back), (3, 36), (24, 36) })
                c.Put(left + x, y, Color.Transparent);
            c.Put(left + 4, back, t.Line);
            c.Put(left + 4, back + 1, t.Line);
            c.Put(left + 23, back + 1, t.Line);
            c.Put(left + 4, 35, t.Line);
            c.Put(left + 23, 35, t.Line);
            Fleck(c, left, back + 3, 28, 30 - back, false);
        }

        // what the hits took away
        if (state == 1)
        {
            Bite(c, left, 21f, back + 1f, 6.4f, 4.6f, t);
            Bite(c, left, 6f, 27f, 3.6f, 3f, t);
        }
        else if (state == 2)
        {
            Bite(c, left, 7f, back + 1f, 6f, 4.4f, t);
            Bite(c, left, 22f, back + 8f, 5.6f, 4.8f, t);
            Bite(c, left, 13f, 33f, 3f, 2.4f, t);
        }
    }

    private static void Bite(SkyCanvas c, int left, float cx, float cy, float rx, float ry, Tones t)
    {
        for (int y = (int)(cy - ry) - 1; y <= cy + ry + 1; y++)
        {
            for (int x = (int)(cx - rx) - 1; x <= cx + rx + 1; x++)
            {
                if (!c.Holds(left + x, y) || c.Pixels[y * c.Width + left + x].A == 0)
                    continue;
                if (InDisc(x, y, cx, cy, rx - 1.2f, ry - 1.2f))
                    c.Put(left + x, y, y < cy ? Color.Transparent : t.Deep);
                else if (InDisc(x, y, cx, cy, rx, ry))
                    c.Put(left + x, y, t.Line);
            }
        }
    }

    private static void Fleck(SkyCanvas c, int left, int top, int wide, int tall, bool straw)
    {
        for (int i = 0; i < 16; i++)
        {
            int x = left + 4 + (int)(SkyCanvas.Dice(i, 31, top) * (wide - 8)), y = top + (int)(SkyCanvas.Dice(i, 77, top) * tall);
            if (c.Holds(x, y) && c.Pixels[y * c.Width + x] is { A: 255 } old && old != (straw ? Straw : Snow).Line)
                c.Put(x, y, i % 2 == 0 ? (straw ? Straw.Light : Snow.Light) : straw ? Straw.Deep : Snow.Shade);
        }
    }

    // ------------------------------------------------------------------ what a snowball leaves
    /// <summary>The row of the picture of the snow where the hair begins.</summary>
    internal const int HairRow = 13;

    /// <summary>
    /// The snow on somebody's head: more each time. It takes the shape of the head it lies on, thick on the top and thin at
    /// the sides, so that the face is always seen.
    /// </summary>
    private static void Cap(SkyCanvas c, int left, int size)
    {
        float wide = size switch { 0 => 5.2f, 1 => 7.2f, 2 => 8.8f, _ => 9.8f }, tall = size switch { 0 => 4f, 1 => 5.4f, 2 => 7f, _ => 8.4f };
        Solid(c, left, 0, 22, 20, Snow, (x, y) =>
        {
            // the head itself is not of snow
            if (y >= HairRow && InDisc(x, y, 11f, HairRow + 9.6f, 9.4f, 8.6f))
                return false;
            return y < 18 && (InDisc(x, y, 11f, HairRow + 1.6f, wide, tall)
                || size > 0 && InDisc(x, y, 8.2f, HairRow - 3.4f - size * 0.5f, 3.4f + size * 0.3f, 2.6f + size * 0.3f)
                || size > 1 && InDisc(x, y, 13.6f, HairRow - 5f - size * 0.4f, 3.4f + size * 0.2f, 2.8f + size * 0.2f)
                || size > 2 && InDisc(x, y, 10.6f, HairRow - 8.4f, 3.1f, 2.9f));
        });
    }

    /// <summary>From the neck down, a snowman: a ball of snow with two sticks for arms, a scarf and three buttons of coal.</summary>
    private static void Body(SkyCanvas c, int left)
    {
        Color bark = new(96, 58, 34), wood = new(156, 100, 56), red = new(224, 66, 82), dark = new(146, 32, 56), gold = new(255, 214, 120), coal = new(44, 40, 66);
        foreach (int side in new[] { -1, 1 })
        {
            int At(int x) => left + 17 + side * x - (side < 0 ? 1 : 0);
            c.Line(At(8), 9, At(15), 4, bark);
            c.Line(At(8), 8, At(15), 3, wood);
            c.Line(At(13), 5, At(13), 2, wood);
            c.Line(At(12), 6, At(15), 7, bark);
        }
        Solid(c, left + 5, 0, 24, 18, Snow, (x, y) => InDisc(x, y, 12f, 9.4f, 11.2f, 8.4f));
        for (int x = 10; x < 24; x++)
        {
            int low = x is 10 or 23 ? 0 : 1;
            c.Put(left + x, low, dark);
            c.Put(left + x, low + 1, red);
            c.Put(left + x, low + 2, x % 4 < 2 ? gold : red);
            c.Put(left + x, low + 3, dark);
        }
        c.Block(left + 20, 4, 3, 6, red);
        c.Block(left + 20, 7, 3, 1, gold);
        c.Block(left + 20, 10, 3, 1, dark);
        foreach (int y in new[] { 6, 9, 12 })
            c.Block(left + 16, y, 2, 2, coal);
    }

    // ------------------------------------------------------------------ water
    /// <summary>A balloon full of water: it trembles while it flies. In greys, so it can be of any color.</summary>
    private static void Balloon(SkyCanvas c, int left, int i)
    {
        float rx = i switch { 1 => 5.3f, 3 => 4.4f, _ => 4.9f }, ry = i switch { 1 => 4.9f, 3 => 5.8f, _ => 5.4f };
        var grey = new Tones(new Color(92, 86, 104), Color.White, new Color(226, 226, 232), new Color(186, 184, 196), new Color(142, 138, 156));
        Solid(c, left, 0, 12, 15, grey, (x, y) => InDisc(x, y, 6f, 6.4f, rx, ry) || y is 12 or 13 && x is >= 5 and <= 6);
        c.Put(left + 4, 4, Color.White);
        c.Put(left + 3, 5, Color.White);
        c.Put(left + 4, 13, grey.Line);
        c.Put(left + 7, 13, grey.Line);
    }

    /// <summary>What a balloon does when it breaks.</summary>
    private static void Burst(SkyCanvas c, int left, int i)
    {
        float t = (i + 0.5f) / 6f, reach = 5f + 14f * MathF.Sqrt(t);
        if (i < 3)
        {
            float r = 4f + i * 3.4f;
            Solid(c, left, 0, 40, 34, Water, (x, y) =>
            {
                float dx = x + 0.5f - 20f, dy = (y + 0.5f - 18f) * 1.15f, way = MathF.Atan2(dy, dx), far = MathF.Sqrt(dx * dx + dy * dy);
                float spike = r + (i + 1) * 2.1f * MathF.Pow(MathF.Abs(MathF.Cos(way * 4f + 0.4f)), 3f);
                return far < spike && (i < 2 || far > r * 0.55f);
            });
        }
        for (int k = 0; k < 11; k++)
        {
            float way = k * MathF.Tau / 11f + SkyCanvas.Dice(k, 5, 1) * 0.5f, far = reach * (0.75f + 0.45f * SkyCanvas.Dice(k, 9, 2));
            int size = i < 2 ? 1 : i < 5 ? 2 : 1, x = Math.Clamp((int)(20f + MathF.Cos(way) * far), 1, 38 - size), y = Math.Clamp((int)(16f + MathF.Sin(way) * far * 0.72f + t * t * 7f), 0, 30 - size);
            c.Block(left + x, y, size, size + 1, k % 3 == 0 ? Water.Light : Water.Body);
            c.Block(left + x, y + size + 1, size, 1, Water.Deep);
        }
        if (i < 3)
            return;
        // a fine rain is what is left of it
        for (int k = 0; k < 26 - i * 2; k++)
        {
            float way = SkyCanvas.Dice(k, 15, 3) * MathF.Tau, far = reach * (0.2f + 0.75f * SkyCanvas.Dice(k, 19, i));
            int x = Math.Clamp((int)(20f + MathF.Cos(way) * far), 0, 39), y = Math.Clamp((int)(16f + MathF.Sin(way) * far * 0.7f + t * 8f), 0, 32);
            c.Put(left + x, y, k % 2 == 0 ? Water.Light : Water.Body);
            c.Put(left + x, y + 1, Water.Shade);
        }
    }

    private static void Puddle(SkyCanvas c, int left, int i)
    {
        // the ground gets dark first; the water in the middle keeps a piece of the sky
        float grow = 0.4f + 0.2f * i;
        bool In(float px, float py, float size)
        {
            float loose = (Sky.SkyCanvas.Noise(px / 3.4f, py / 2.4f, 87) - 0.5f) * 3.4f;
            px += loose;
            py += loose * 0.5f;
            return InDisc(px, py, 22f, 10.5f, 19f * size, 7.4f * size) || InDisc(px, py, 22f + 11f * grow, 8f, 8.6f * size, 4.6f * size) || InDisc(px, py, 22f - 12f * grow, 13f, 8.2f * size, 4.2f * size);
        }
        for (int y = 0; y < 20; y++)
        {
            for (int x = 0; x < 44; x++)
            {
                if (!In(x, y, grow))
                    continue;
                if (!In(x, y, grow * 0.8f))
                {
                    c.Mix(left + x, y, new Color(26, 34, 62), Sky.SkyCanvas.Dice(x, y, 88) > 0.24f ? 0.3f : 0.16f);
                    continue;
                }
                bool shore = !In(x, y - 1, grow * 0.8f);
                c.Mix(left + x, y, shore ? new Color(34, 62, 108) : Color.Lerp(new Color(52, 108, 168), new Color(104, 178, 226), Math.Clamp((y - 5f) / 10f, 0f, 1f)), shore ? 0.6f : 0.56f);
            }
        }
        foreach ((int x, int y, int wide) in new[] { (15, 9, 5), (13, 11, 3), (24, 12, 6), (31, 8, 3) })
        {
            if (In(x, y, grow * 0.7f) && In(x + wide, y, grow * 0.7f))
                c.Block(left + x, y, wide, 1, new Color(198, 226, 240, 226));
        }
    }

    private const string FishTones = "o35507A bF2A24A lFFD28A dC9702E wFFFFFF k22222E fE0702E";
    private static readonly string[] FishRows =
    {
        "................",
        ".....fff........",
        "....offfo.......",
        "..oollllloo..oo.",
        ".olllbbbbbbo.ofo",
        "olwkbbbbbbbbofbo",
        "olkkbbbdbbbbbbo.",
        "olbbbbbbdbbbdbo.",
        ".obbbbbbbbbdofbo",
        "..ooddddddoo.ofo",
        "....ooffoo...oo.",
        "................"
    };

    // ------------------------------------------------------------------ the leaves
    private static readonly string[] LeafTones =
    {
        "o6E1E1C lFF8A5C bE4502E dB4301F s8A2A1C",
        "o7A3A12 lFFC45E bF2922E dCC6A1E s8C4A16",
        "o6A4A14 lF6DE7E bD9B03C dB2862A s7E5C1C",
        "o9A6A10 lFFFFD8 bFFDC5A dF0B02E sB8841A"
    };

    private static readonly string[][] LeafRows =
    {
        new[]
        {
            // a maple
            ".......o.......",
            "......olo......",
            "..o...olo...o..",
            ".olo.olblo.obo.",
            ".olbooblboobbo.",
            "..olbblblbbbo..",
            "oo.obblblbbdo.o",
            "olbbbblblbbddbo",
            ".oolbblblbddoo.",
            "...olbbsbbdo...",
            "..olbbbsbddbo..",
            ".olbbooosoodbo.",
            "..ooo..os.oooo.",
            ".......os......",
            ".......oo......"
        },
        new[]
        {
            // an oak
            "......ooo......",
            ".....olbbo.....",
            "...ooolbdooo...",
            "..olbbbbbbbdo..",
            "..olbblblbddo..",
            "...oobblbboo...",
            "..olbbblbbbdo..",
            ".olbbbblbbbddo.",
            "..oobblblbboo..",
            "...olbblbbdo...",
            "..olbbblbbbdo..",
            "...ooobsbooo...",
            "......oso......",
            ".......so......",
            ".......oo......"
        },
        new[]
        {
            // a beech
            ".......oo......",
            "......olbo.....",
            ".....olbbdo....",
            "....olblbbdo...",
            "...olbblbbbdo..",
            "...obblblbbdo..",
            "..olbbblbblbdo.",
            "..olblblblbbdo.",
            "..obbblblbbbdo.",
            "...olbblbbbdo..",
            "...obbblbbddo..",
            "....obbsbbdo...",
            ".....oosdoo....",
            ".......so......",
            ".......oo......"
        }
    };

    private const string AcornTones = "o4A2A14 cA8743C C8A5828 bE0A860 lF6D49A dB87C3C";
    private static readonly string[] AcornRows =
    {
        ".....oo....",
        "....oco....",
        "..ooccCoo..",
        ".ocCcCcCCo.",
        ".occCcCcCo.",
        ".ooooooooo.",
        "..olbbbdo..",
        "..olbbbdo..",
        "..obbbbdo..",
        "...obbdo...",
        "....odo....",
        ".....o....."
    };

    /// <summary>The leaf from the front, of three quarters, on its edge and from behind: the way it turns while it falls.</summary>
    private static void Leaf(SkyCanvas c, int left, int top, int kind, int turn)
    {
        Color[] flat = CraftArt.FromRows(15, 15, LeafTones[kind], LeafRows[kind % LeafRows.Length]);
        float thin = turn switch { 0 => 1f, 2 => 0.3f, _ => 0.68f };
        for (int y = 0; y < 15; y++)
        {
            for (int x = 0; x < 15; x++)
            {
                float from = (x + 0.5f - 7.5f) / thin + 7.5f;
                if (turn == 3)
                    from = 15f - from;
                int px = (int)MathF.Floor(from);
                if (px is < 0 or > 14 || flat[y * 15 + px] is not { A: 255 } tone)
                    continue;
                c.Put(left + x, top + y, turn is 2 or 3 ? SkyCanvas.Shade(tone, 0.86f) : tone);
            }
        }
    }

    /// <summary>With how many pixels of the screen the heap is drawn, the same as the leaves it is made of; and the row where it touches the ground.</summary>
    internal const float HeapScale = 3f, HeapFoot = 53f;

    /// <summary>A heap of leaves, larger each time, made of the very same leaves that fall.</summary>
    private static void Heap(SkyCanvas c, int left, int size)
    {
        float wide = 14f + size * 5.8f, tall = 9f + size * 6.6f;
        const float foot = HeapFoot;
        var flat = new Color[LeafKinds - 1][];
        for (int kind = 0; kind < flat.Length; kind++)
            flat[kind] = CraftArt.FromRows(15, 15, LeafTones[kind], LeafRows[kind]);

        // what is behind, so nothing of the ground is seen through it
        for (int y = 0; y < foot; y++)
        {
            for (int x = 0; x < 100; x++)
            {
                if (InDisc(x, y, 50f, foot, wide - 3f, tall - 3f))
                    c.Put(left + x, y, new Color(118, 48, 26));
            }
        }
        int rows = 4 + size * 3;
        for (int row = 0; row <= rows; row++)
        {
            // from the top, at the back, to the foot of it
            float down = row / (float)rows, reach = wide * MathF.Sqrt(Math.Max(0f, 1f - (1f - down) * (1f - down))), y = foot - 5f - (tall - 6f) * (1f - down);
            int many = Math.Max(1, (int)(reach * 2f / 6.5f));
            for (int k = 0; k <= many; k++)
            {
                float side = many == 0 ? 0f : k / (float)many * 2f - 1f;
                int dice = row * 31 + k + size * 401;
                float x = 50f + side * Math.Max(0f, reach - 4f) + (SkyCanvas.Dice(dice, 1, 11) - 0.5f) * 5f, high = y + (SkyCanvas.Dice(dice, 2, 17) - 0.5f) * 4f - (1f - side * side) * 1.5f;
                float light = 0.7f + 0.3f * down + 0.12f * (0.5f - side * 0.5f) + (SkyCanvas.Dice(dice, 3, 5) - 0.5f) * 0.16f;
                Pile(c, left, (int)x, (int)high, flat[(int)(SkyCanvas.Dice(dice, 4, 23) * 2.99f)], (int)(SkyCanvas.Dice(dice, 5, 29) * 7.99f), Math.Min(1.05f, light));
            }
        }
    }

    /// <summary>A leaf of the heap, turned to one of eight sides.</summary>
    private static void Pile(SkyCanvas c, int left, int cx, int cy, Color[] leaf, int turn, float light)
    {
        for (int y = 0; y < 15; y++)
        {
            for (int x = 0; x < 15; x++)
            {
                (int px, int py) = (turn & 3) switch { 0 => (x, y), 1 => (y, 14 - x), 2 => (14 - x, 14 - y), _ => (14 - y, x) };
                if (turn > 3)
                    px = 14 - px;
                int tx = cx + x - 7, ty = cy + y - 7;
                if (leaf[py * 15 + px].A == 255 && tx is >= 0 and < 100 && ty is >= 0 and < 60)
                    c.Put(left + tx, ty, SkyCanvas.Shade(leaf[py * 15 + px], light));
            }
        }
    }
}
