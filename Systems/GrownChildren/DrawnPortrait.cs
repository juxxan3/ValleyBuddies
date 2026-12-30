using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The portrait of a grown child, made of a drawn head and drawn clothes. The drawings bring no colors: every dot says which material
/// it is and how much light it gets, and here it takes the hair, the skin, the eyes and the clothes of that child.
/// </summary>
internal static class DrawnPortrait
{
    private const int Cell = 64, Wide = Cell * 2, Tall = Cell * 3, Moods = 6;
    private const int Margin = 16, Strip = Cell + Margin * 2;
    private const int GlassesCell = 18, BeardCell = 19;

    // the materials, and where the tones of each one begin: from the light to the shade
    private const int Skin = 0, Hair = 8, Clothes = 16, Second = 24, Iris = 32, Lips = 36, Blush = 40, Whiskers = 42, Mouth = 44, Eye = 48, Tear = 52, Frame = 54, Cream = 55, Nothing = 63;

    private static readonly Color[] CreamTones =
    {
        new(255, 253, 244), new(255, 247, 226), new(247, 232, 202), new(224, 199, 166), new(178, 143, 124), new(124, 86, 86), new(80, 44, 56)
    };

    /// <summary>What goes well with clothes of only one color.</summary>
    private static readonly Color[] Accents =
    {
        new(232, 220, 192), new(216, 168, 72), new(176, 74, 58), new(74, 122, 74), new(58, 78, 122), new(122, 74, 122), new(58, 138, 138)
    };

    private static readonly string[] BoyClothes = { "jacket", "apron", "stripes", "tie", "scarf", "vest", "kerchief", "cloak" };
    private static readonly string[] GirlClothes = { "overalls", "blazer", "pattern", "blouse", "shearling", "straps", "hood", "pinafore" };

    /// <summary>These carry overalls on top, and overalls have the color of the trousers.</summary>
    private static readonly HashSet<string> WithOveralls = new() { "stripes", "overalls", "straps", "pinafore" };

    /// <summary>With this in front of its name, a head can be the portrait that the player chose.</summary>
    internal const string Prefix = "drawn:";

    internal static readonly string[] BoyHeads = { "swept", "tidy", "fluffy", "curls", "spikes", "long", "locks" };
    internal static readonly string[] GirlHeads = { "bob", "wavy", "braid", "straight", "high", "tail", "bun", "updo", "crown", "band", "afro" };

    private sealed class Place
    {
        public float Neck { get; set; }
        public int Chin { get; set; }
        public int At { get; set; }
    }

    private sealed class Measures
    {
        public Dictionary<string, Place> Heads { get; set; } = new();
        public Dictionary<string, Place> Clothes { get; set; } = new();
    }

    private sealed record Drawing(byte[] Tones, byte[] Layers, int Width);

    private static readonly Dictionary<string, Drawing?> Drawings = new();
    private static Measures? _measures;
    private static bool _isMissing;

    /// <summary>The heads that a child can have, with the name that is saved for each one.</summary>
    internal static IEnumerable<string> HeadsFor(bool isMale) => (isMale ? BoyHeads : GirlHeads).Select(static head => Prefix + head);

    internal static bool IsHead(string? portraitId) => portraitId?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    /// <summary>The head whose hair looks most like the hair they chose, by its number in the game.</summary>
    private static string HeadOf(GrownChildAppearance look, bool hasBeard, uint luck)
    {
        // the one that the player chose, unless it is no longer among theirs
        if (IsHead(look.PortraitId) && HeadsFor(look.IsMale).Contains(look.PortraitId))
            return look.PortraitId[Prefix.Length..];

        int hair = look.HairStyle;
        if (look.IsMale)
        {
            return hair switch
            {
                3 or 10 or 40 or 41 => "curls",
                8 or 42 or 49 or 108 or 111 => "spikes",
                1 or 9 or 13 or 15 or 18 or 19 or 31 or 103 or 104 or 109 or 113 => "fluffy",
                16 or 17 or 20 or 21 or >= 24 and <= 30 or >= 33 and <= 39 or 47 or 100 or 101 or 102 or 105 or 106 or 110 or 114 or 115 => "long",
                0 or 2 or 4 or 14 or 23 or 32 or 43 or 48 or 112 or 116 or 117 => hasBeard ? "locks" : "swept",
                <= 107 => "tidy",
                _ => BoyHeads[luck % 3]
            };
        }
        return hair switch
        {
            3 or 40 => "afro",
            16 or 21 or 22 or 37 or 104 => "bun",
            38 or 41 => "band",
            17 or 30 or 34 or 114 => "tail",
            35 => "high",
            26 or 29 or 39 or 47 or 101 or 102 or 115 => "straight",
            24 or 33 or 36 or 100 => "braid",
            105 or 106 => "crown",
            8 or 9 or 14 or 18 or 19 or 27 or 28 or 48 or 103 or 110 or 113 => "wavy",
            >= 49 and <= 55 or 108 or 111 or 112 => "updo",
            <= 117 => "bob",
            _ => GirlHeads[luck % 3]
        };
    }

    /// <summary>Their six faces (calm, happy, sad, surprised, tender and serious), then the same with the eyes closed and with the mouth open. Null when the drawings are missing.</summary>
    internal static Color[][]? Paint(string modFolder, GrownChildAppearance look, string id)
    {
        if (Measured(modFolder) is not { } measures)
            return null;

        PaintedPortrait.Wear wear = PaintedPortrait.WearOf(look.AccessoryIndex);
        uint luck = Luck((look.ShirtId ?? string.Empty) + "|" + id);
        string head = HeadOf(look, wear == PaintedPortrait.Wear.Beard, luck);
        string[] wardrobe = look.IsMale ? BoyClothes : GirlClothes;
        string clothes = wardrobe[luck % (uint)wardrobe.Length];
        if (!measures.Heads.TryGetValue(head, out Place? headPlace) || !measures.Clothes.TryGetValue(clothes, out Place? clothesPlace)
            || Read(modFolder, head) is not { } face || Read(modFolder, "clothes") is not { } dress || GrownChildSpriteBaker.SkinTones(look.SkinIndex) is not { } skin)
            return null;

        (Color cloth, Color second) = ClothesColors(look, WithOveralls.Contains(clothes), luck);
        Color[] colors = Palette(skin, GrownChildAppearance.ParseHexColor(look.HairColorHex, new Color(90, 56, 37)),
            GrownChildAppearance.ParseHexColor(look.EyeColorHex, new Color(58, 125, 68)), cloth, second, wear == PaintedPortrait.Wear.Lipstick);

        // the clothes hang from the neck, wherever that head has it
        int toRight = (int)MathF.Round(headPlace.Neck - clothesPlace.Neck), down = headPlace.Chin - clothesPlace.Chin, from = clothesPlace.At * Strip + Margin;
        var sheets = new Color[3][];
        for (int state = 0; state < sheets.Length; state++)
        {
            Color[] sheet = sheets[state] = new Color[Wide * Tall];
            for (int mood = 0; mood < Moods; mood++)
            for (int y = 0; y < Cell; y++)
            for (int x = 0; x < Cell; x++)
            {
                int row = y * face.Width, tone = face.Tones[row + (state * Moods + mood) * Cell + x], layer = face.Layers[row + x], whisker = face.Tones[row + BeardCell * Cell + x];
                if (wear == PaintedPortrait.Wear.Glasses && face.Tones[row + GlassesCell * Cell + x] == Frame && tone is not (>= Iris and < Iris + 3 or >= Eye and < Eye + 4))
                    tone = Frame;
                else if (wear == PaintedPortrait.Wear.Beard && head != "locks" && whisker != Nothing && tone is < Skin + 7 or Blush or Blush + 1)
                    tone = whisker;

                int below = Nothing, belowLayer = -1, clothRow = Math.Min(Cell - 1, y - down), clothAt = x - toRight + Margin;
                if (clothRow >= 0 && clothAt is >= 0 and < Strip)
                {
                    int at = clothRow * dress.Width + from - Margin + clothAt;
                    (below, belowLayer) = (dress.Tones[at], dress.Layers[at]);
                }
                if (tone == Nothing || below != Nothing && belowLayer >= layer)
                    tone = below;
                if (tone != Nothing)
                    sheet[(mood / 2 * Cell + y) * Wide + mood % 2 * Cell + x] = colors[tone];
            }
        }
        return sheets;
    }

    private static uint Luck(string text)
    {
        uint hash = 2166136261;
        foreach (char letter in text)
            hash = (hash ^ letter) * 16777619;
        return hash ^ hash >> 15;
    }

    // ------------------------------------------------------------------ the drawings
    private static Measures? Measured(string modFolder)
    {
        if (_measures != null || _isMissing || string.IsNullOrEmpty(modFolder))
            return _measures;
        try
        {
            _measures = JsonSerializer.Deserialize<Measures>(File.ReadAllText(Path.Combine(modFolder, "assets", "grown_children", "drawn", "faces.json")));
        }
        catch (Exception ex)
        {
            Missing(ex);
        }
        return _measures;
    }

    private static Drawing? Read(string modFolder, string name)
    {
        if (Drawings.TryGetValue(name, out Drawing? known))
            return known;
        Drawing? drawing = null;
        try
        {
            using var stream = File.OpenRead(Path.Combine(modFolder, "assets", "grown_children", "drawn", name + ".png"));
            using var picture = Texture2D.FromStream(Game1.graphics.GraphicsDevice, stream);
            Color[] dots = Pixels.Read<Color>(picture);
            drawing = new Drawing(dots.Select(static dot => (byte)(dot.R / 4)).ToArray(), dots.Select(static dot => (byte)(dot.G / 80)).ToArray(), picture.Width);
        }
        catch (Exception ex)
        {
            Missing(ex);
        }
        return Drawings[name] = drawing;
    }

    private static void Missing(Exception ex)
    {
        if (!_isMissing)
            ModEntry.ModMonitor?.Log($"[GrownChildPortraits] The drawings of the portraits could not be read, so the older ones are used: {ex.Message}", LogLevel.Warn);
        _isMissing = true;
    }

    // ------------------------------------------------------------------ the colors of the clothes
    /// <summary>The color that is seen most on their shirt, and the one that goes with it.</summary>
    private static (Color Cloth, Color Second) ClothesColors(GrownChildAppearance look, bool hasOveralls, uint luck)
    {
        // without hair, nothing falls over the shirt
        GrownChildAppearance plain = look.Clone();
        (plain.HairStyle, plain.AccessoryIndex) = (52, -1);
        Color[] doll = GrownChildSpriteBaker.Instance.GetOrBakePixels(plain);
        Color[] skin = GrownChildSpriteBaker.SkinTones(look.SkinIndex) ?? Array.Empty<Color>();
        int top = look.IsMale ? 15 : 16;
        var groups = new List<(double A, double B, List<Color> Dots)>();
        for (int y = top; y < top + 7; y++)
        for (int x = 4; x < 12; x++)
        {
            Color dot = doll[y * GrownChildSpriteBaker.SheetWidth + x];
            // the line around them says nothing
            if (dot.A < 200 || Math.Max(dot.R, Math.Max(dot.G, dot.B)) < 60 || skin.Any(tone => Math.Abs(tone.R - dot.R) + Math.Abs(tone.G - dot.G) + Math.Abs(tone.B - dot.B) < 24))
                continue;
            (_, double a, double b) = Lab(dot);
            int same = groups.FindIndex(group => Math.Sqrt((group.A - a) * (group.A - a) + (group.B - b) * (group.B - b)) < 17);
            if (same < 0)
                groups.Add((a, b, new List<Color> { dot }));
            else
                groups[same].Dots.Add(dot);
        }

        groups.Sort(static (one, other) => other.Dots.Count.CompareTo(one.Dots.Count));
        Color cloth = groups.Count > 0 ? Lit(groups[0].Dots) : GrownChildAppearance.ParseHexColor(look.ShirtTintHex, new Color(74, 120, 181));
        if (hasOveralls)
        {
            Color trousers = GrownChildAppearance.ParseHexColor(look.PantsColorHex, new Color(46, 79, 122));
            if (Away(trousers, cloth) > 30)
                return (cloth, trousers);
        }
        if (groups.Count > 1 && groups[1].Dots.Count >= 5 && Lit(groups[1].Dots) is var other && Away(other, cloth) > 30)
            return (cloth, other);
        for (int i = 0; i < Accents.Length; i++)
        {
            Color accent = Accents[(luck / 8 + i) % Accents.Length];
            if (Away(accent, cloth) > 55)
                return (cloth, accent);
        }
        return (cloth, Accents[0]);
    }

    /// <summary>The color of a cloth where the light reaches it.</summary>
    private static Color Lit(List<Color> dots)
    {
        double middle = dots.Average(static dot => dot.R + dot.G + dot.B);
        List<Color> light = dots.Where(dot => dot.R + dot.G + dot.B >= middle).ToList();
        return new Color((int)light.Average(static dot => dot.R), (int)light.Average(static dot => dot.G), (int)light.Average(static dot => dot.B));
    }

    private static double Away(Color one, Color other)
    {
        (double l, double a, double b) = Lab(one);
        (double l2, double a2, double b2) = Lab(other);
        return Math.Sqrt((l - l2) * (l - l2) + (a - a2) * (a - a2) + (b - b2) * (b - b2));
    }

    // ------------------------------------------------------------------ the palette
    private static Color[] Palette(Color[] skin, Color hair, Color eyes, Color cloth, Color second, bool hasLipstick)
    {
        var p = new Color[64];
        SkinTones(skin).CopyTo(p, Skin);
        Tones(Mix(hair, Color.Black, 0.06), isHair: true).CopyTo(p, Hair);
        Tones(cloth).CopyTo(p, Clothes);
        Tones(second).CopyTo(p, Second);
        CreamTones.CopyTo(p, Cream);

        (double l, double c, double h) = Lch(eyes);
        if (c > 8)
            c = Math.Max(c, 30);
        double middle = Math.Min(Math.Max(l, 38), 62);
        p[Iris] = Make(Math.Min(88, middle + 24), c * 0.95, h);
        p[Iris + 1] = Make(middle, c * 1.15, h);
        p[Iris + 2] = Make(middle * 0.45, c * 0.8, Turn(h, 300, 14));

        (l, c, h) = Lch(p[Skin + 1]);
        bool isDark = l < 62;
        p[Lips] = Make(l - (isDark ? 9 : 15), Math.Min(60, c + 20), Turn(h, 30, 26));
        p[Lips + 1] = Make(l - (isDark ? 17 : 27), Math.Min(62, c + 22), Turn(h, 26, 34));
        p[Lips + 2] = Make(l - (isDark ? 30 : 44), Math.Min(56, c + 16), Turn(h, 20, 40));
        if (hasLipstick)
        {
            p[Lips] = Make(Math.Min(62, l - 6), 62, 18);
            p[Lips + 1] = Make(Math.Min(48, l - 16), 64, 16);
            p[Lips + 2] = Make(Math.Min(32, l - 26), 50, 8);
        }
        p[Blush] = Make(l - (l > 60 ? 5 : 1), c + (l > 60 ? 12 : 8), Turn(h, 18, 26));
        p[Blush + 1] = Make(l - 9, c + 15, Turn(h, 18, 28));
        p[Whiskers] = Mix(p[Hair + 3], p[Skin + 1], 0.34);
        p[Whiskers + 1] = Mix(p[Hair + 5], p[Skin + 5], 0.25);
        p[Mouth] = new Color(92, 18, 30);
        p[Mouth + 1] = new Color(196, 72, 74);
        p[Mouth + 2] = new Color(255, 250, 240);
        p[Mouth + 3] = new Color(214, 200, 204);
        p[Eye] = new Color(250, 250, 255);
        p[Eye + 1] = new Color(188, 194, 222);
        p[Eye + 2] = Mix(p[Hair + 6], new Color(40, 10, 34), 0.55);
        p[Eye + 3] = Mix(p[Skin + 5], p[Hair + 6], 0.35);
        p[Tear] = new Color(150, 214, 255);
        p[Tear + 1] = new Color(232, 250, 255);
        p[Frame] = new Color(104, 62, 46);
        return p;
    }

    /// <summary>The seven tones of a skin, from the three that the game has for it.</summary>
    private static Color[] SkinTones(Color[] skin)
    {
        Color dark = skin[0], middle = skin[1], light = Mix(skin[2], new Color(255, 226, 188), 0.22);
        (double l, double c, double h) = Lch(light);
        return new[]
        {
            Make(Math.Min(97, l + 6), c * 0.8, Turn(h, 90, 8)), light, Mix(light, middle, 0.34), Mix(light, middle, 0.68), Mix(middle, dark, 0.12), Mix(middle, dark, 0.55), Mix(middle, dark, 0.93)
        };
    }

    /// <summary>
    /// Seven tones of a material, from the light to the shade. The light leans to yellow and the shade to purple, or to blue when it is
    /// green, and the color stays just as strong: brown hair shines orange and never gray.
    /// </summary>
    private static Color[] Tones(Color color, bool isHair = false)
    {
        (double l0, double c0, double h0) = Lch(color);
        bool isGray = c0 < 7;
        double strength = Math.Min(1, c0 / Strongest(l0, h0));
        if (!isGray)
            strength = Math.Max(strength, h0 is > 25 and < 100 ? strength * 0.55 + 0.32 : strength * 0.7 + 0.15);
        double high = Math.Min(95, isHair ? Math.Max(l0 + 25, l0 < 26 ? 48 : 57) : Math.Max(l0 + 27, l0 < 26 ? 54 : 64)), low = Math.Max(6, Math.Min(l0 * 0.34, 15));
        var tones = new Color[7];
        for (int i = 0; i < tones.Length; i++)
        {
            double l = i <= 2 ? l0 + (high - l0) * (2 - i) / 2 : l0 + (low - l0) * Math.Pow((i - 2) / 4.0, 0.9), up = l - l0, c, h;
            if (isGray)
                (c, h) = (c0 * (up > 0 ? 1 : 1.2) + (i > 2 ? 5 : 0), c0 > 3 ? h0 : 300);
            else
            {
                h = up >= 0
                    ? Turn(h0, 82, (h0 is > 75 or < 20 ? 0.55 : 0.12) * up + Math.Max(0, l - 60) * (h0 is >= 20 and <= 75 ? 0.5 : 0))
                    : Turn(h0, h0 is > 105 and < 250 ? 270 : 335, 0.85 * -up);
                c = Math.Min(strength * Strongest(l, h) * (up > 0 ? 1 - 0.0045 * up : 1), c0 * 2.1 + 8);
            }
            tones[i] = Make(l, c, h);
        }
        return tones;
    }

    // ------------------------------------------------------------------ light, strength and hue of a color (CIE Lab)
    private static (double L, double A, double B) Lab(Color color)
    {
        static double Line(byte value) => value / 255.0 is var v && v > 0.04045 ? Math.Pow((v + 0.055) / 1.055, 2.4) : v / 12.92;
        static double Root(double value) => value > 0.008856 ? Math.Cbrt(value) : 7.787 * value + 16 / 116.0;
        double r = Line(color.R), g = Line(color.G), b = Line(color.B);
        double x = Root((0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047), y = Root(0.2126 * r + 0.7152 * g + 0.0722 * b), z = Root((0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883);
        return (116 * y - 16, 500 * (x - y), 200 * (y - z));
    }

    private static (double L, double C, double H) Lch(Color color)
    {
        (double l, double a, double b) = Lab(color);
        double hue = Math.Atan2(b, a) * 180 / Math.PI;
        return (l, Math.Sqrt(a * a + b * b), hue < 0 ? hue + 360 : hue);
    }

    /// <summary>The red, green and blue of a color, which may fall outside of what a screen can show.</summary>
    private static (double R, double G, double B) Shown(double l, double c, double h)
    {
        static double Back(double value) => value * value * value is var cube && cube > 0.008856 ? cube : (value - 16 / 116.0) / 7.787;
        static double Curve(double value) => value > 0.0031308 ? 1.055 * Math.Pow(value, 1 / 2.4) - 0.055 : 12.92 * value;
        double a = c * Math.Cos(h * Math.PI / 180), b = c * Math.Sin(h * Math.PI / 180), y = (l + 16) / 116;
        double x = Back(y + a / 500) * 0.95047, z = Back(y - b / 200) * 1.08883;
        y = Back(y);
        return (Curve(3.2406 * x - 1.5372 * y - 0.4986 * z), Curve(-0.9689 * x + 1.8758 * y + 0.0415 * z), Curve(0.0557 * x - 0.2040 * y + 1.0570 * z));
    }

    private static Color Make(double l, double c, double h)
    {
        while (true)
        {
            (double r, double g, double b) = Shown(l, c, h);
            if (c < 2 || Math.Min(r, Math.Min(g, b)) > -0.02 && Math.Max(r, Math.Max(g, b)) < 1.02)
                return new Color((int)Math.Round(Math.Clamp(r, 0, 1) * 255), (int)Math.Round(Math.Clamp(g, 0, 1) * 255), (int)Math.Round(Math.Clamp(b, 0, 1) * 255));
            c *= 0.94;
        }
    }

    /// <summary>The strongest color that a screen can show with that light and that hue.</summary>
    private static double Strongest(double l, double h)
    {
        double least = 0, most = 150;
        for (int i = 0; i < 12; i++)
        {
            double middle = (least + most) / 2;
            (double r, double g, double b) = Shown(l, middle, h);
            if (Math.Min(r, Math.Min(g, b)) > -0.004 && Math.Max(r, Math.Max(g, b)) < 1.004)
                least = middle;
            else
                most = middle;
        }
        return Math.Max(1, least);
    }

    private static double Turn(double hue, double towards, double much)
    {
        double way = ((towards - hue + 180) % 360 + 360) % 360 - 180;
        return ((hue + Math.Sign(way) * Math.Min(Math.Abs(way), much)) % 360 + 360) % 360;
    }

    private static Color Mix(Color one, Color other, double much) =>
        new((int)Math.Round(one.R + (other.R - one.R) * much), (int)Math.Round(one.G + (other.G - one.G) * much), (int)Math.Round(one.B + (other.B - one.B) * much));
}
