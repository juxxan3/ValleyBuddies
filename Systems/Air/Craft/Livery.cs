using System;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>How a vehicle is dressed: its two colors and, all together in a number, what was done to it in the workshop.</summary>
/// <param name="Extra">The color of its drawing, the drawing, the ornament and the trail.</param>
internal readonly record struct Paint(int Main, int Trim, int Extra = 0)
{
    /// <summary>The color of what is drawn over the body.</summary>
    public int Second => Extra & 31;

    public int Pattern => Extra >> 5 & 15;

    public int Charm => Extra >> 9 & 15;

    public int Trail => Extra >> 13 & 15;

    public static int Pack(int second, int pattern, int charm, int trail) => second | pattern << 5 | charm << 9 | trail << 13;

    public Paint WithSecond(int dye) => this with { Extra = Pack(dye, Pattern, Charm, Trail) };

    public Paint WithPattern(int pattern) => this with { Extra = Pack(Second, pattern, Charm, Trail) };

    public Paint WithCharm(int charm) => this with { Extra = Pack(Second, Pattern, charm, Trail) };

    public Paint WithTrail(int trail) => this with { Extra = Pack(Second, Pattern, Charm, trail) };

    /// <summary>What comes from a save or from another computer may be from another version: what is not known is not worn.</summary>
    public static int Clean(int extra)
    {
        var read = new Paint(0, 0, extra);
        return extra >= 0 && extra < 1 << 17 && read.Second < Dyes.Count && read.Pattern < Livery.Count && read.Charm < Charms.Count && read.Trail < Charms.Trails ? extra : 0;
    }
}

/// <summary>
/// The drawings that are painted over the body of a plane or of a kart. What is carved has two dyes that do not exist; here each
/// of its cubes gets the color that it has in the end.
/// </summary>
internal static class Livery
{
    /// <summary>The dyes of what is carved but not painted yet.</summary>
    public const int Body = 250, Detail = 251;

    /// <summary>The names of the drawings, for the texts. The first one is no drawing at all.</summary>
    public static readonly string[] Names = { "plain", "stripes", "bands", "dots", "checks", "hearts", "stars", "waves", "quilt", "flames", "clouds" };

    public static int Count => Names.Length;

    private static readonly string[] Heart = { ".##.##.", "#######", "#######", ".#####.", "..###..", "...#..." };
    private static readonly string[] Star = { "...#...", "...#...", "#######", ".#####.", "..###..", ".##.##.", ".#...#." };
    private static readonly string[] Cloud = { "...##....", ".#####.#.", "#########", "#########", ".#######." };

    /// <summary>The same thing, painted.</summary>
    /// <param name="isSmall">A kart: what is drawn on it is smaller too.</param>
    public static VoxelModel Dress(VoxelModel bare, Paint paint, bool isSmall)
    {
        int nose = 0;
        foreach (VoxelModel.Cube cube in bare.Body)
            nose = Math.Max(nose, cube.Z);
        VoxelModel.Cube Tint(VoxelModel.Cube cube) => cube.Dye switch
        {
            Body => Over(cube, paint, nose, isSmall),
            Detail => cube with { Dye = (byte)paint.Trim },
            _ => cube
        };
        VoxelModel.Cube[] body = Array.ConvertAll(bare.Body, Tint);
        if (paint.Charm > 0)
        {
            VoxelModel.Cube[] charm = Charms.On(paint.Charm, paint.Trim, Charms.PerchOf(bare, isSmall));
            int many = body.Length;
            Array.Resize(ref body, many + charm.Length);
            charm.CopyTo(body, many);
        }
        return bare.Again(body, Array.ConvertAll(bare.Blades, Tint), paint.Trail, paint.Trim);
    }

    /// <summary>A square of a drawing, to choose it.</summary>
    public static uint[] Swatch(int pattern, Paint paint, int side)
    {
        const byte top = 16;                                // a cube that looks up
        var art = new uint[side * side];
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                var cube = new VoxelModel.Cube((sbyte)(x - side / 2), 0, (sbyte)(side / 2 - y), Body, 3, top);
                cube = Over(cube, paint.WithPattern(pattern), side / 2 + 1, true);
                bool isRim = (x == 0 || x == side - 1) && (y == 0 || y == side - 1);
                art[y * side + x] = isRim ? 0 : Dyes.Of(cube.Dye, cube.Tone + (y == 0 ? 1 : y == side - 1 ? -1 : 0));
            }
        }
        return art;
    }

    private static VoxelModel.Cube Over(in VoxelModel.Cube cube, Paint paint, int nose, bool isSmall)
    {
        VoxelModel.Cube plain = cube with { Dye = (byte)paint.Main }, drawn = cube with { Dye = (byte)paint.Second };
        // on what looks up one draws towards the nose; on what looks to a side, towards the sky
        int i = cube.Way % 3 - 1, j = cube.Way / 3 % 3 - 1;
        bool isSide = j == 0 && i != 0, isFront = j == 0 && i == 0;
        int flat = isSide ? cube.Z : cube.X, up = isSide || isFront ? cube.Y : cube.Z, across = isSide ? cube.Y : cube.X;
        switch (paint.Pattern)
        {
            case 1:
                return Mod(Math.Abs(across) + (isSmall ? 1 : 2), isSmall ? 6 : 10) < (isSmall ? 3 : 4) ? drawn : plain;
            case 2:
                return Mod(cube.Z, isSmall ? 7 : 12) < (isSmall ? 3 : 5) ? drawn : plain;
            case 3:
            {
                int cell = isSmall ? 6 : 9, row = Div(up, cell);
                float dx = Mod(flat + (row & 1) * cell / 2, cell) - (cell - 1) / 2f, dy = Mod(up, cell) - (cell - 1) / 2f, r = isSmall ? 1.9f : 2.9f;
                return dx * dx + dy * dy < r * r ? drawn : plain;
            }
            case 4:
            {
                int cell = isSmall ? 4 : 6;
                return (Div(flat, cell) + Div(up, cell) & 1) == 0 ? drawn : plain;
            }
            case 5:
                return Stamp(Heart, flat, up, isSmall ? 8 : 11, isSmall ? 7 : 10) ? drawn : plain;
            case 6:
                return Stamp(Star, flat, up, isSmall ? 8 : 11, isSmall ? 8 : 11) ? drawn : plain;
            case 7:
                return Mod(across + (int)MathF.Round(MathF.Sin(cube.Z * (isSmall ? 0.7f : 0.42f)) * (isSmall ? 1.5f : 2.6f)), isSmall ? 6 : 9) < (isSmall ? 2 : 3) ? drawn : plain;
            case 8:
            {
                int cell = isSmall ? 5 : 8, a = Mod(flat, cell), b = Mod(up, cell);
                float dice = Grain.Dice(Div(flat, cell) + 40, Div(up, cell) + 70);
                VoxelModel.Cube patch = dice < 0.36f ? plain : dice < 0.76f ? drawn : cube with { Dye = (byte)paint.Trim };
                // the stitches
                return (a == 0 || b == 0) && (a + b & 1) == 0 ? patch with { Tone = (byte)Math.Max(0, patch.Tone - 2) } : patch;
            }
            case 9:
            {
                int wide = isSmall ? 7 : 11, fold = Math.Abs(Mod(across, wide) - wide / 2);
                float long_ = (isSmall ? 8f : 26f) + (wide / 2f - fold) * (isSmall ? 2.4f : 3.4f), deep = nose - cube.Z;
                return deep > long_ ? plain : long_ - deep < (isSmall ? 1.5f : 2.5f) ? drawn with { Tone = 5 } : drawn with { Tone = (byte)Math.Max((int)cube.Tone, deep < long_ * 0.5f ? 4 : 3) };
            }
            case 10:
                return Stamp(Cloud, flat, up, isSmall ? 11 : 15, isSmall ? 8 : 11) ? drawn : plain;
            default:
                return plain;
        }
    }

    /// <summary>A small drawing that is repeated: each row begins where the other one is in the middle.</summary>
    private static bool Stamp(string[] art, int flat, int up, int wide, int tall)
    {
        int row = Div(up, tall), x = Mod(flat + (row & 1) * wide / 2 + art[0].Length / 2, wide), y = art.Length - 1 - Mod(up, tall);
        return y >= 0 && x < art[0].Length && art[y][x] == '#';
    }

    private static int Mod(int value, int by) => (value % by + by) % by;

    private static int Div(int value, int by) => (value - Mod(value, by)) / by;
}
