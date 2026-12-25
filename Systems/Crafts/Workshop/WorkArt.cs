using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The tools of the hand works, all in one painting, and a way to turn them that keeps their squares straight: a piece is
/// made four times as large without blurring it, turned there and brought back, so it never looks like a tilted sticker.
/// </summary>
internal static class WorkArt
{
    internal const string Asset = "assets/workshop/work_bits.png";

    /// <summary>How many positions a turn has.</summary>
    internal const int Turns = 48;

    internal static readonly Rectangle
        Machine = new(292, 0, 116, 66), Needle = new(477, 106, 7, 30), Foot = new(361, 176, 23, 16), Spool = new(13, 197, 12, 14), SpoolThread = new(0, 197, 12, 14), Cushion = new(308, 139, 34, 26),
        Chalk = new(308, 166, 13, 9),
        Block = new(292, 67, 60, 66), Kettle = new(353, 67, 50, 42), Lid = new(390, 164, 20, 10), Burner = new(296, 176, 46, 17), Gauge = new(409, 63, 42, 42),
        Anvil = new(409, 0, 76, 62), Hammer = new(343, 139, 46, 24), Tack = new(503, 176, 9, 14), TackIn = new(503, 191, 9, 5), TackBent = new(129, 197, 14, 12),
        Shuttle = new(26, 197, 40, 13), ShuttleThread = new(67, 197, 40, 13), Beater = new(34, 176, 150, 18),
        Slab = new(151, 0, 140, 134), Crucible = new(0, 139, 64, 36), Arrow = new(108, 197, 20, 12),
        Oven = new(0, 0, 150, 138), Plate = new(144, 197, 88, 9), Mitt = new(452, 63, 26, 28), Shaker = new(454, 106, 22, 30),
        BasketBack = new(65, 139, 56, 34), BasketFront = new(122, 139, 56, 34), BigNeedle = new(390, 139, 24, 24), Patch = new(343, 176, 17, 17),
        Peg = new(452, 92, 13, 13), PegOn = new(466, 92, 13, 13), Reel = new(486, 108, 26, 24), Bow = new(385, 176, 21, 15),
        Iron = new(269, 139, 38, 31), SkipSign = new(185, 176, 34, 18);

    /// <summary>Of the stars, the first is the hollow where they go, and then copper, silver and gold.</summary>
    internal static readonly Rectangle[]
        Wheel = { new(486, 0, 26, 26), new(486, 27, 26, 26), new(486, 54, 26, 26), new(486, 81, 26, 26) },
        Pins = { new(415, 139, 9, 24), new(425, 139, 9, 24), new(435, 139, 9, 24) },
        LoosePins = { new(445, 139, 9, 22), new(455, 139, 9, 22), new(465, 139, 9, 22) },
        Scissors = { new(409, 106, 44, 31), new(179, 139, 44, 31), new(224, 139, 44, 31) },
        Flames = { new(475, 139, 16, 20), new(492, 139, 16, 20), new(0, 176, 16, 20), new(17, 176, 16, 20) },
        Steam = { new(220, 176, 18, 18), new(239, 176, 18, 18), new(258, 176, 18, 18), new(277, 176, 18, 18) },
        Wool = { new(353, 110, 26, 22), new(380, 110, 26, 22) },
        Glints = { new(475, 160, 15, 15), new(492, 160, 15, 15), new(407, 176, 15, 15), new(423, 176, 15, 15) },
        Stars = { new(439, 176, 15, 15), new(455, 176, 15, 15), new(471, 176, 15, 15), new(487, 176, 15, 15) };

    private static readonly Dictionary<(string Asset, Rectangle Piece, int Step), Texture2D> Turned = new();
    private static readonly Dictionary<string, (Color[] Pixels, int Wide)> Sheets = new(StringComparer.Ordinal);

    internal static Texture2D Sheet => WardrobeModule.Art(Asset);

    /// <summary>The side of the square where a piece fits in any position.</summary>
    internal static int SideOf(Rectangle piece) => (int)MathF.Ceiling(MathF.Sqrt(piece.Width * piece.Width + piece.Height * piece.Height)) + 2;

    internal static int StepOf(float turn) => ((int)MathF.Round(turn / MathF.Tau * Turns) % Turns + Turns) % Turns;

    /// <summary>A piece turned about its middle. The game keeps each one after the first time.</summary>
    /// <param name="asset">The painting it is in.</param>
    internal static Texture2D Of(Rectangle piece, int step, string asset = Asset)
    {
        if (Turned.TryGetValue((asset, piece, step), out Texture2D? known) && !known.IsDisposed)
            return known;
        Color[] large = Double(Double(Read(piece, asset), piece.Width, piece.Height), piece.Width * 2, piece.Height * 2);
        int side = SideOf(piece);
        return Turned[(asset, piece, step)] = CraftRegistry.ToTexture(Spin(large, piece.Width * 4, piece.Height * 4, 4, side, step), side, side);
    }

    /// <summary>A picture that was made larger, turned about its middle and brought back to its size, in a square of this side.</summary>
    /// <param name="times">How many times larger it was made.</param>
    internal static Color[] Spin(Color[] large, int wide, int tall, int times, int side, int step)
    {
        (float sin, float cos) = MathF.SinCos(step * MathF.Tau / Turns);
        var pixels = new Color[side * side];
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                float dx = x + 0.5f - side / 2f, dy = y + 0.5f - side / 2f;
                int u = (int)MathF.Floor((dx * cos + dy * sin) * times + wide / 2f), v = (int)MathF.Floor((dy * cos - dx * sin) * times + tall / 2f);
                if (u >= 0 && v >= 0 && u < wide && v < tall)
                    pixels[y * side + x] = large[v * wide + u];
            }
        }
        return pixels;
    }

    /// <summary>The pixels of a piece. Each painting is brought from the card once.</summary>
    internal static Color[] Read(Rectangle piece, string asset = Asset)
    {
        if (!Sheets.TryGetValue(asset, out (Color[] Pixels, int Wide) all))
        {
            Texture2D sheet = WardrobeModule.Art(asset);
            all = (new Color[sheet.Width * sheet.Height], sheet.Width);
            sheet.GetData(all.Pixels);
            Sheets[asset] = all;
        }
        var pixels = new Color[piece.Width * piece.Height];
        for (int y = 0; y < piece.Height; y++)
            Array.Copy(all.Pixels, (piece.Y + y) * all.Wide + piece.X, pixels, y * piece.Width, piece.Width);
        return pixels;
    }

    /// <summary>Twice as large, rounding the steps of the slanted edges.</summary>
    internal static Color[] Double(Color[] from, int wide, int tall)
    {
        var to = new Color[wide * tall * 4];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                Color here = from[y * wide + x], up = At(x, y - 1), right = At(x + 1, y), left = At(x - 1, y), down = At(x, y + 1);
                int corner = (y * wide * 2 + x) * 2;
                to[corner] = left == up && left != down && up != right ? up : here;
                to[corner + 1] = up == right && up != left && right != down ? right : here;
                to[corner + wide * 2] = down == left && down != right && left != up ? left : here;
                to[corner + wide * 2 + 1] = right == down && right != up && down != left ? down : here;
            }
        }
        return to;

        Color At(int x, int y) => x < 0 || y < 0 || x >= wide || y >= tall ? Color.Transparent : from[y * wide + x];
    }
}
