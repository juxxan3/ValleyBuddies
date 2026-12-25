using System;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// The design bank of the painting table: 90 patterns that fill a whole piece (60 with two dyes and 30 with three), and 76
/// stamps (40 small drawings, the alphabet and the digits) that are laid on it with one dye. Nothing here is stored in a
/// piece: a pattern or a stamp only paints cells, so a piece made with them travels exactly like one painted cell by cell.
/// </summary>
public static class CraftBank
{
    // ── Patterns ─────────────────────────────────────────────────────────────────────────────────────────────

    private const int Kinds = 30;
    public const int PatternCount = Kinds * 3;

    /// <summary>Which of the dyes (0, 1 or, in the last ten kinds, 2) pattern <paramref name="index"/> puts at a cell of a canvas w x h.</summary>
    public static int Pattern(int index, int x, int y, int w, int h)
    {
        int kind = index / 3 % Kinds;
        int s = index % 3 + 1;                  // the size of the pattern: fine, middle, bold
        int p = s + 1;
        int cx = x - w / 2, cy = y - h / 2;
        switch (kind)
        {
            case 0: return y / s % 2;                                                   // stripes across
            case 1: return x / s % 2;                                                   // stripes down
            case 2: return (x + y) / s % 2;                                             // slanted one way
            case 3: return (x - y + 256) / s % 2;                                       // slanted the other way
            case 4: return (x / s + y / s) % 2;                                         // checks
            case 5: return (x + (y / (p + 1) % 2) * ((p + 1) / 2)) % (p + 1) == 0 && y % (p + 1) == 0 ? 1 : 0;   // dots
            case 6: return (y + Math.Abs(x % (2 * p) - p)) / s % 2;                     // zigzag
            case 7: return Math.Abs(x % (2 * p) - p) + Math.Abs(y % (2 * p) - p) < p ? 1 : 0;                     // diamonds
            case 8: return (y + Wave(x, p)) / s % 2;                                    // waves
            case 9: return x % (p + 2) == 0 || y % (p + 2) == 0 ? 1 : 0;                // grid lines
            case 10: return y % (p + 1) == 0 || (x + (y / (p + 1) % 2) * (p + 1)) % (2 * (p + 1)) == 0 ? 1 : 0;  // bricks
            case 11:                                                                    // scales
            {
                int period = 2 * p + 2;
                int row = y / p;
                int dx = (x + (row % 2) * (period / 2)) % period - period / 2;
                int dy = y % p;
                return dx * dx + dy * dy >= (p + 1) * (p + 1) - p ? 1 : 0;
            }
            case 12: return s == 1 ? (x < w / 2 ? 0 : 1) : s == 2 ? (y < h / 2 ? 0 : 1) : (x * h < y * w ? 0 : 1);  // two halves
            case 13:                                                                    // quarters and bands
                return s == 1 ? ((x < w / 2) ^ (y < h / 2) ? 1 : 0)
                    : s == 2 ? (Math.Abs(cy) <= Math.Max(1, h / 6) ? 1 : 0)
                    : (Math.Abs(cx) <= Math.Max(1, w / 6) ? 1 : 0);
            case 14: return Math.Min(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y)) < s ? 1 : 0;                 // a border
            case 15: return Math.Max(Math.Abs(cx), Math.Abs(cy)) / s % 2;               // squares inside squares
            case 16: return (int)(Math.Sqrt(cx * cx + cy * cy) / s) % 2;                // rings
            case 17:                                                                    // a small drawing, repeated
            {
                bool[] cells = Stamps[s == 1 ? 0 : s == 2 ? 1 : 2].Cells;               // heart, star, flower
                int tx = (x + (y / 8 % 2) * 4) % 8, ty = y % 8;
                return tx < 7 && ty < 7 && cells[ty * 7 + tx] ? 1 : 0;
            }
            case 18: return Hash(x, y) % (s + 2) == 0 ? 1 : 0;                          // speckles
            case 19:                                                                    // houndstooth
            {
                const string tooth = "1100" + "0110" + "1111" + "1001";
                return tooth[y / s % 4 * 4 + x / s % 4] - '0';
            }

            // from here on, three dyes
            case 20:                                                                    // a sunset: down, across, slanted
                return Melt(s == 1 ? (y + .5f) / h : s == 2 ? (x + .5f) / w : (x + y + 1f) / (w + h), x, y, w);
            case 21:                                                                    // a glow: from the middle, from a corner, from the inside out
            {
                float dx = s == 2 ? (x + .5f) / w : Math.Abs(x + .5f - w / 2f) / (w / 2f), dy = s == 1 ? Math.Abs(y + .5f - h / 2f) / (h / 2f) : s == 2 ? (y + .5f) / h : 0f;
                return Melt(MathF.Min(1f, MathF.Sqrt(dx * dx + dy * dy)), x, y, w);
            }
            case 22:                                                                    // tartan
            {
                int period = 3 * p + 1, u = x % period, v = y % period;
                if (u == period - 2 || v == period - 2)
                    return 2;
                return u < p && v < p ? 1 : u < p || v < p ? (x + y) % 2 : 0;
            }
            case 23: return x / s % 2 + y / s % 2;                                      // gingham
            case 24:                                                                    // argyle
            {
                int half = p + 1, around = 2 * half;
                if ((x + y) % around == 0 || (x - y + 64 * around) % around == 0)
                    return 2;
                return Math.Abs(x % around - half) + Math.Abs(y % around - half) < half ? 1 : 0;
            }
            case 25:                                                                    // a broad stripe, a narrow one and a thread
            {
                int narrow = Math.Max(1, p - 1), t = (s == 2 ? x : s == 3 ? x + y : y) % (p + narrow + 1);
                return t < p ? 0 : t < p + narrow ? 1 : 2;
            }
            case 26: return (Hash(x, y) % (3 + 2 * s)) switch { 0 => 1, 1 => 2, _ => 0 };   // confetti
            case 27:                                                                    // pinwheels
            {
                int slice = (int)(Math.Atan2(y % (2 * p) - p + .5, x % (2 * p) - p + .5) / Math.PI * 4 + 4) % 8;
                return slice % 2 == 0 ? 0 : slice % 4 == 1 ? 1 : 2;
            }
            case 28: return (y + Wave(x, p)) / s % 3;                                   // waves of three dyes
            default:                                                                    // daisies
            {
                int side = 3 + s, u = (x + y / side % 2 * (side / 2)) % side, v = y % side;
                return u == 1 && v == 1 ? 2 : u == 1 && v < 3 || v == 1 && u < 3 ? 1 : 0;
            }
        }
    }

    /// <summary>How three dyes melt into each other: in small pieces they meet edge to edge, in the larger ones cell by cell.</summary>
    private static int Melt(float along, int x, int y, int w)
    {
        if (w <= 8)
            return Math.Min(2, (int)(along * 3f));
        const string order = "0819" + "C4D5" + "3B2A" + "F7E6";
        char turn = order[y % 4 * 4 + x % 4];
        float t = Math.Clamp(along, 0f, .999f) * 2f, limit = ((turn <= '9' ? turn - '0' : turn - 'A' + 10) + .5f) / 16f;
        int whole = (int)t;
        return Math.Min(2, whole + (t - whole > limit ? 1 : 0));
    }

    private static int Wave(int x, int p)
    {
        int period = 4 * p;
        int t = x % period;
        return t < 2 * p ? t * 2 / p : (period - t) * 2 / p;
    }

    private static int Hash(int x, int y)
    {
        unchecked
        {
            uint n = (uint)(x * 374761393 + y * 668265263);
            n = (n ^ (n >> 13)) * 1274126177;
            return (int)((n ^ (n >> 16)) & 0x7fffffff);
        }
    }

    // ── Stamps ───────────────────────────────────────────────────────────────────────────────────────────────

    public sealed class Stamp
    {
        public readonly int Width, Height;
        public readonly bool[] Cells;

        public Stamp(int width, int height, string cells)
        {
            Width = width;
            Height = height;
            Cells = new bool[width * height];
            for (int i = 0; i < Cells.Length && i < cells.Length; i++)
                Cells[i] = cells[i] == '#';
        }
    }

    /// <summary>Forty small drawings, seven rows of seven each.</summary>
    private static readonly string[][] Drawings =
    {
        new[] { ".##.##.", "#######", "#######", "#######", ".#####.", "..###..", "...#..." },   // heart
        new[] { "...#...", "...#...", "#######", ".#####.", "..###..", ".##.##.", ".#...#." },   // star
        new[] { ".#.#.#.", "..###..", ".##.##.", "..###..", ".#.#.#.", "...#...", "...#..." },   // flower
        new[] { "....##.", "..####.", ".#####.", ".####..", "####...", ".#.....", "#......" },   // leaf
        new[] { "..###..", ".##....", "##.....", "##.....", "##.....", ".##....", "..###.." },   // moon
        new[] { "#..#..#", ".#.#.#.", "..###..", "#######", "..###..", ".#.#.#.", "#..#..#" },   // sun
        new[] { ".......", "..###.#", ".######", "#.#####", ".######", "..###.#", "......." },   // fish
        new[] { "..##...", ".###...", "####...", ".#####.", ".#####.", "..###..", "..#.#.." },   // chick
        new[] { "#.....#", "##...##", "#######", "#.###.#", "#######", ".##.##.", "..###.." },   // cat
        new[] { ".#...#.", ".#.#.#.", "...#...", "..###..", ".#####.", ".#####.", "..#.#.." },   // paw
        new[] { "..####.", "..#..#.", "..#..#.", "..#..#.", ".##.##.", "###.##.", ".#....." },   // note
        new[] { ".......", "..##...", ".####..", "######.", "#######", "#######", "......." },   // cloud
        new[] { "...#...", "...#...", "..###..", ".#####.", ".#####.", ".#####.", "..###.." },   // drop
        new[] { "..###..", ".#####.", "#######", "#######", "..###..", "..###..", "..###.." },   // mushroom
        new[] { "...#...", "..###..", ".#####.", "..###..", ".#####.", "#######", "...#..." },   // tree
        new[] { "..#.#..", "...#...", ".#####.", ".#####.", "..###..", "..###..", "...#..." },   // carrot
        new[] { "....#..", "...#...", ".##.##.", "#######", "#######", ".#####.", "..#.#.." },   // apple
        new[] { "....#..", "...##..", "..#.#..", ".#..#..", "###.###", "###.###", ".#...#." },   // cherry
        new[] { "##...##", "##...##", ".#####.", ".#####.", "##...##", "##...##", "......." },   // bone
        new[] { ".......", "#..#..#", "#.###.#", "#######", "#######", "#######", "......." },   // crown
        new[] { "..###..", "..#.#..", "..###..", "...#...", "#..#..#", "#..#..#", ".#####." },   // anchor
        new[] { ".###...", "#...#..", "#...#..", ".###...", "...#...", "...###.", "...##.." },   // key
        new[] { "...##..", "..##...", ".##....", "#####..", "...##..", "..##...", ".#....." },   // bolt
        new[] { "#..#..#", ".#.#.#.", "..###..", "###.###", "..###..", ".#.#.#.", "#..#..#" },   // snowflake
        new[] { ".#####.", "##.#.##", "#######", ".#####.", "..###..", "...#...", "......." },   // gem
        new[] { "..###..", ".#####.", ".#####.", "#######", "#######", "#######", ".#####." },   // egg
        new[] { ".#...#.", "..#.#..", ".#####.", "#.#.#.#", "#.#.#.#", ".#####.", "...#..." },   // bee
        new[] { "##...##", "###.###", "#######", ".#####.", "#######", "###.###", "##...##" },   // butterfly
        new[] { "...#...", "..###..", ".#####.", "#######", ".#####.", ".#.#.#.", ".#.###." },   // house
        new[] { "...#...", "..###..", ".#####.", "#######", "..###..", "..###..", "..###.." },   // arrow
        new[] { "..###..", "..###..", "#######", "#######", "#######", "..###..", "..###.." },   // plus
        new[] { "..###..", ".#...#.", "#.....#", "#.....#", "#.....#", ".#...#.", "..###.." },   // ring
        new[] { ".#####.", "#######", "#.###.#", "#######", "#.###.#", "##...##", ".#####." },   // smile
        new[] { ".#####.", "#######", "#..#..#", "#######", ".##.##.", ".#####.", ".#.#.#." },   // skull
        new[] { "......#", ".....#.", "....#..", "#..#...", ".##....", ".##....", "#..#..." },   // sword
        new[] { "#######", "#######", "#######", "#######", ".#####.", "..###..", "...#..." },   // shield
        new[] { ".#...#.", "###.###", ".#####.", "###.###", ".#.#.#.", "...#...", "...##.." },   // clover
        new[] { "...#...", "..###..", ".#####.", ".#####.", ".#####.", "#######", "...#..." },   // bell
        new[] { ".......", "#####..", "#######", "#####.#", "#######", "#####..", ".###..." },   // cup
        new[] { "##...##", "###.###", "#######", "###.###", "##...##", ".......", "......." },   // bow
    };

    private const string Letters =
        ".#.#.#####.##.#" + "##.#.###.#.###." + ".###..#..#...##" + "##.#.##.##.###." + "####..##.#..###" + "####..##.#..#.." +
        ".###..#.##.#.##" + "#.##.#####.##.#" + "###.#..#..#.###" + "..#..#..##.#.#." + "#.##.###.#.##.#" + "#..#..#..#..###" +
        "#.########.##.#" + "##.#.##.##.##.#" + ".#.#.##.##.#.#." + "##.#.###.#..#.." + ".#.#.##.####.##" + "##.#.###.#.##.#" +
        ".###...#...###." + "###.#..#..#..#." + "#.##.##.##.####" + "#.##.##.##.#.#." + "#.##.########.#" +"#.##.#.#.#.##.#" +
        "#.##.#.#..#..#." + "###..#.#.#..###" +
        "####.##.##.####" + ".#.##..#..#.###" + "##...#.#.#..###" + "##...#.#...###." + "#.##.####..#..#" + "####..##...###." +
        ".###..####.####" + "###..#.#..#..#." + "####.#####.####" + "####.####..###.";

    public const int DrawingCount = 40;
    public static readonly Stamp[] Stamps = BuildStamps();

    private static Stamp[] BuildStamps()
    {
        int letters = Letters.Length / 15;
        var stamps = new Stamp[DrawingCount + letters];
        for (int i = 0; i < DrawingCount; i++)
            stamps[i] = new Stamp(7, 7, string.Concat(Drawings[i]));
        for (int i = 0; i < letters; i++)
            stamps[DrawingCount + i] = new Stamp(3, 5, Letters.Substring(i * 15, 15));
        return stamps;
    }
}
