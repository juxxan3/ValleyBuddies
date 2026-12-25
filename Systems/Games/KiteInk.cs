using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Duo;

namespace ValleyBuddies.Systems.Games;

/// <summary>The kites: ten shapes, each neighbor with the one they would choose, in their own two colors.</summary>
internal static class KiteInk
{
    private enum Shape { Diamond, Butterfly, Koi, Bird, Cat, Star, Bat, Flower, Frog, Heart }

    /// <summary>A kite that is ready to fly: its picture and the colors of its tail.</summary>
    internal readonly record struct Kite(Texture2D Texture, Color Light, Color Deep);

    private static readonly Dictionary<string, Shape> Favorites = new(StringComparer.Ordinal)
    {
        ["Abigail"] = Shape.Bat, ["Krobus"] = Shape.Bat, ["Elliott"] = Shape.Koi, ["Willy"] = Shape.Koi, ["Gus"] = Shape.Koi, ["Emily"] = Shape.Bird, ["Harvey"] = Shape.Bird, ["Shane"] = Shape.Bird, ["Leo"] = Shape.Bird, ["Haley"] = Shape.Flower,
        ["Caroline"] = Shape.Flower, ["Evelyn"] = Shape.Flower, ["Jodi"] = Shape.Flower, ["Sandy"] = Shape.Flower, ["Leah"] = Shape.Butterfly, ["Jas"] = Shape.Butterfly, ["Maru"] = Shape.Star, ["Sam"] = Shape.Star, ["Wizard"] = Shape.Star, ["Alex"] = Shape.Star,
        ["Kent"] = Shape.Star, ["Sebastian"] = Shape.Frog, ["Demetrius"] = Shape.Frog, ["Vincent"] = Shape.Frog, ["Penny"] = Shape.Heart, ["Pam"] = Shape.Heart, ["Marnie"] = Shape.Cat, ["Pierre"] = Shape.Cat
    };

    // only the left half of each one: the other half is its mirror
    private static readonly string[][] Halves =
    {
        new[]
        {
            ".........o", "........ob", ".......obl", "......oblb", ".....oblbb", "....oblbbb", "...oblbbbb", "..oblbbbbb", ".oblbbbbbb", "oooooooooo", ".odddddddd", ".odddddddd",
            "..oddddddd", "..oddddddd", "...odddddd", "...odddddd", "....oddddd", "....oddddd", ".....odddd", ".....odddd", "......oddd", ".......odd", "........od", ".........o"
        },
        new[]
        {
            ".ooo......", "olllo....o", "olbbbo..ok", "olbbbbo.ok", "obbaabbook", "obbaabbbok", "obbbbbbbok", ".obbbbbbok", "..obbbbbok", "...oobbbok", "...oddddok", "..oddaddok", "..oddaddok", "..oddddook", "...oddo.ok", "....oo..ok", ".........o"
        },
        new[]
        {
            ".......ooo", "......obbb", ".....obwwb", ".....obkwb", "....obbbbb", ".oo.obbbbb", "oddoobdbdb", "odddobbbbb", ".oddobdbdb", "..ooobbbbb", "....obdbdb", "....obbbbb",
            ".....obdbd", ".....obbbb", "......obdb", "......obbb", ".......obb", ".....ooobb", "....oddobb", "...odddodb", "...oddo.od", "....oo...o"
        },
        new[]
        {
            "..........oo", ".........obb", ".........obw", "oo.......obk", "olooo....obb", "olbbboooooba", ".olbbbbbbbaa", ".oolbbbbbbbb", "..obddbbbbbb", "...oddddbbbb", "....oodddddb", "......oodddd", "........obbb", "........obbb", ".........obb", ".........odd", "........oddo", ".......oddo.", "........oo.."
        },
        new[]
        {
            ".o........", "obo.....oo", "obbo...obb", "obabo.obbb", "obaabobbbb", "obbbbbbbbb", "olbbbbbbbb", "olbbkkbbbb", "obbbkwbbbb", "obbbkkbbbb", "obbbbbbbba", "ollbbbbbba", "olbbbbbkbk", ".obbbbbbkk", "..obbbbbbb", "...ooobbbb", "......oooo"
        },
        new[]
        {
            ".........o", "........ob", "........ob", ".......obb", ".......obl", "......obbl", "oooooobbll", "obbbbbbbll", ".oblbbbbbl", "..oblbbkbb", "...obbbkbb", "....obbbbb", "....obbbba", "...obbbbbb", "...obbbbdd", "..obbbddoo", "..obbdo...", ".obddo....", ".odoo.....", "..o......."
        },
        new[]
        {
            ".......o..", "......ob.o", ".....obbob", "oo...obbbb", "obo..obabb", "obboo.obbb", "obbbboobbw", ".obbbbbbbb", ".obdbbbbbb", "..obdbbbbb", "..obodbbbb", "...o.obdbb", ".....o.obb", ".......obd", "........ob", ".........o"
        },
        new[]
        {
            "......oooo", ".....obbbb", "....oblbbb", ".oooobbbbb", "obbbbobbbb", "oblbbbobbb", "obbbbbboaa", "obbbbboaaa", ".obbbboakk", "..ooobbaaa", ".obbbboaaa", "oblbbbboaa", "obbbbbobbb", "obbbbobbbb", ".oooobbbbb", "....oblbbb", ".....obbbb", "......oooo"
        },
        new[]
        {
            "..ooo.....", ".obbbo....", "obwwbbo.oo", "obwkbbbobb", "obwwbbbbbb", ".obbbbbbbb", ".olbbbbbbb", "olbbbbbbbb", "olbbbbbbbb", "obbkbbbbbb", ".obbkkkkkk", ".obbaaaaaa", "..obaaaaaa", "...oooaaaa", "......oooo"
        },
        new[]
        {
            "..oooo....", ".obbbbo...", "obllbbbo..", "oblbbbbbo.", "olbbbbbbbo", "obbbbbbbbb", "obbbbbbbbb", ".obbbbbbbb", ".obbbbbbbb", "..obbbbbbb", "...obbbbbb", "....odbbbb", ".....odbbb", "......oddb", ".......odd", "........od", ".........o"
        }
    };

    private static readonly Dictionary<(int Shape, Color Light, Color Deep), Texture2D> Painted = new();
    private static Texture2D? _bow;

    /// <summary>A bow for the tail, in greys: each kite gives it its color.</summary>
    internal static Texture2D Bow
    {
        get
        {
            if (_bow is not { IsDisposed: false })
            {
                _bow = new Texture2D(Game1.graphics.GraphicsDevice, 9, 5);
                _bow.SetData(CraftArt.FromRows(9, 5, "o4A3450 wFFFFFF gD8D4E4 dA8A0BC", new[] { "oo.....oo", "owoo.oowo", "owggogwdo", "ogoo.oodo", "oo.....oo" }));
            }
            return _bow;
        }
    }

    internal static void Forget()
    {
        _bow?.Dispose();
        _bow = null;
        foreach (Texture2D kite in Painted.Values)
            kite.Dispose();
        Painted.Clear();
    }

    /// <summary>The kite of a neighbor. Whoever has none of their own flies the classic one.</summary>
    internal static Kite Of(NPC who)
    {
        DuoArt art = DuoArts.Of(who);
        return Paint(Favorites.TryGetValue(who.Name, out Shape shape) ? shape : Shape.Diamond, art.Light, art.Deep);
    }

    /// <summary>The kite of the farmer: the classic one, of the colors they wear.</summary>
    internal static Kite Of(Farmer me)
    {
        Color cloth = me.GetPantsColor(), hair = me.hairstyleColor.Value;
        return Paint(Shape.Diamond, Lively(cloth), Lively(hair));
    }

    /// <summary>Against the grass and the snow a dark or a grey color would not be seen.</summary>
    private static Color Lively(Color tone)
    {
        float most = Math.Max(tone.R, Math.Max(tone.G, tone.B)) / 255f, least = Math.Min(tone.R, Math.Min(tone.G, tone.B)) / 255f, middle = (most + least) / 2f;
        float Push(byte part)
        {
            float value = part / 255f;
            if (most - least < 0.16f)
                value = middle;                                     // a grey stays a grey
            else
                value = middle + (value - middle) * 1.35f;
            return most < 0.72f ? value * 0.72f / Math.Max(0.2f, most) : value;
        }
        return new Color(Math.Clamp(Push(tone.R), 0f, 1f), Math.Clamp(Push(tone.G), 0f, 1f), Math.Clamp(Push(tone.B), 0f, 1f));
    }

    private static Kite Paint(Shape shape, Color light, Color deep)
    {
        var key = ((int)shape, light, deep);
        if (!Painted.TryGetValue(key, out Texture2D? kite) || kite.IsDisposed)
        {
            string[] half = Halves[(int)shape];
            int wide = half[0].Length * 2, tall = half.Length;
            var rows = new string[tall];
            for (int y = 0; y < tall; y++)
            {
                char[] row = new char[wide];
                for (int x = 0; x < wide; x++)
                {
                    char dot = x < wide / 2 ? half[y][x] : half[y][wide - 1 - x];
                    // the classic one changes its color at each side of the sticks
                    if (shape == Shape.Diamond && x >= wide / 2)
                        dot = dot switch { 'b' => 'd', 'd' => 'b', 'l' => 'd', _ => dot };
                    row[x] = dot;
                }
                rows[y] = new string(row);
            }
            Color line = Sky.SkyCanvas.Shade(Color.Lerp(deep, new Color(40, 24, 60), 0.55f), 0.62f), shine = Color.Lerp(light, Color.White, 0.55f);
            string tones = $"o{Hex(line)} b{Hex(light)} l{Hex(shine)} d{Hex(deep)} wFFFFFF k2A2038 aFFDC66";
            kite = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
            kite.SetData(CraftArt.FromRows(wide, tall, tones, rows));
            Painted[key] = kite;
        }
        return new Kite(kite, light, deep);
    }

    private static string Hex(Color tone) => $"{tone.R:X2}{tone.G:X2}{tone.B:X2}";
}
