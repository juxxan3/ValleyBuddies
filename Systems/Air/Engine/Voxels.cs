using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>The colors the vehicles are painted with: six tones each, from the shadow to the light.</summary>
internal static class Dyes
{
    public const int Wood = 0, Dark = 1, Blond = 2, Clay = 3, Stone = 4, Cool = 5, Cream = 6, Gold = 7, Red = 8, Teal = 9, Blue = 10, Violet = 11,
        Green = 12, Leaf = 13, Orange = 14, Pink = 15, Iron = 16, White = 17, Fire = 18, Night = 19, Cloud = 20;

    private static readonly string[] Table =
    {
        "33130f 5a2916 84431d ab6228 cc8438 e8ab55", "24100f 3d1d16 57301d 744628 8f5d35 ad7b4a", "4a2a1c 7d5231 a87a48 cba064 e5c488 f8e3b0",
        "3f1512 74301d a04a28 c66b37 e29050 f7bd7c", "35292b 62524a 877460 ab977a ccba97 ebdfbe", "2b2a3a 4c4f62 6f7688 96a0ab bcc6c8 e3eae2",
        "54392e 94765a c4a67c e2c99c f5e6c2 fffbe6", "4d260f 8a4d12 c27d17 e9ae2b fbd75a fff3a8", "450f1b 7c1b26 b02f2f d9503c f07c58 ffb48c",
        "0f2b3a 175161 1f7c84 35a8a0 6ccfb9 b6efd2", "17204a 27407f 3767b0 5592d6 86bcec c8e6fa", "2b1442 522770 7d429b a767c0 cb95dc ebc9f2",
        "0d2e2a 155038 23783a 47a338 86cc43 c9ec6e", "0a2a2b 11483a 1c6b3c 35923a 62b840 a8dd57", "4d1a10 8c3714 c45a18 ea8427 fbb04a ffdb8c",
        "4f1438 8c2a55 c54b78 e97a9b f9aabd ffdbe0", "1c1822 332d3a 4e4856 6f6a76 96939c c4c3c6", "5a5068 8f89a3 bdbacb dedde4 f3f2f2 ffffff",
        "6b1a10 b5330f e8651a fba42f ffd95e fff9c4", "0b0f2c 161d4a 24306c 384a92 5a70b8 8ea2dc", "6f93c4 93b4dc b6d0ec d4e5f6 edf5fc ffffff"
    };

    private static readonly uint[] All = Mix();

    /// <summary>How many there are.</summary>
    public static int Count => Table.Length;

    private static uint[] Mix()
    {
        var all = new uint[Table.Length * 6];
        for (int k = 0; k < Table.Length; k++)
            Ink.Row(Table[k]).CopyTo(all, k * 6);
        return all;
    }

    public static uint Of(int dye, int tone) => All[dye * 6 + Math.Clamp(tone, 0, 5)];
}

/// <summary>
/// Something made of little cubes, each the size of a pixel of the game. X goes to the right wing, Y goes up and Z goes to the nose.
/// </summary>
internal sealed class VoxelModel
{
    /// <param name="Way">Where its face looks: one of 27 directions, to know how much light it gets.</param>
    /// <param name="Glow">How much light it gets at night from the lamps that it has near.</param>
    public readonly record struct Cube(sbyte X, sbyte Y, sbyte Z, byte Dye, byte Tone, byte Way, byte Glow = Dot.Dim);

    public Cube[] Body { get; init; } = Array.Empty<Cube>();

    /// <summary>What spins.</summary>
    public Cube[] Blades { get; init; } = Array.Empty<Cube>();

    /// <summary>The axles of what spins.</summary>
    public Vector3[] Hubs { get; init; } = Array.Empty<Vector3>();

    /// <summary>Where whoever drives sits, and whoever goes along.</summary>
    public Vector3 Seat { get; init; }

    public Vector3 Second { get; init; }

    /// <summary>Where the trails come out.</summary>
    public Vector3[] Tips { get; init; } = Array.Empty<Vector3>();

    /// <summary>Lights that shine at night.</summary>
    public Vector3[] Lamps { get; init; } = Array.Empty<Vector3>();

    /// <summary>How far it is from the middle to the ground when it is parked.</summary>
    public float Legs { get; init; }

    /// <summary>What it leaves behind while it moves, and the dye of its smoke.</summary>
    public int Trail { get; init; }

    public int Smoke { get; init; }

    /// <summary>The same thing with other cubes: painted, dressed up or with snow on it.</summary>
    public VoxelModel Again(Cube[] body, Cube[]? blades = null, int? trail = null, int? smoke = null) => new()
    {
        Body = body, Blades = blades ?? Blades, Hubs = Hubs, Seat = Seat, Second = Second, Tips = Tips, Lamps = Lamps, Legs = Legs, Trail = trail ?? Trail, Smoke = smoke ?? Smoke
    };

    /// <summary>Lights its lamps: at night whatever they have around is seen, and what is made of light shines by itself.</summary>
    /// <param name="reach">How far their light gets, in cubes.</param>
    public VoxelModel Lit(float reach)
    {
        for (int k = 0; k < Body.Length; k++)
        {
            Cube cube = Body[k];
            float most = cube.Dye == Dyes.Fire ? 1f : 0f;
            foreach (Vector3 lamp in Lamps)
                most = MathF.Max(most, 1f - Vector3.Distance(lamp, new Vector3(cube.X, cube.Y, cube.Z)) / reach);
            Body[k] = cube with { Glow = (byte)(Dot.Dim + (255 - Dot.Dim) * most * (2f - most)) };
        }
        return this;
    }
}

/// <summary>The workshop where they are carved: a block of air where little cubes are put one by one.</summary>
internal sealed class Carver
{
    private readonly int W, H, D, Ox, Oy, Oz;

    private readonly byte[] _dye;       // 0 is air
    private readonly byte[] _tone;

    /// <summary>The color of a point: dye and tone.</summary>
    public delegate (int Dye, int Tone) Paint(int x, int y, int z);

    /// <summary>The block has its middle in the middle of what is wide and deep; a plane fits in the usual one.</summary>
    /// <param name="under">How much of its height is under the middle.</param>
    public Carver(int wide = 120, int high = 80, int deep = 120, int under = 34)
    {
        (W, H, D, Ox, Oy, Oz) = (wide, high, deep, wide / 2, under, deep / 2);
        _dye = new byte[W * H * D];
        _tone = new byte[W * H * D];
    }

    private int At(int x, int y, int z) => ((y + Oy) * D + z + Oz) * W + x + Ox;

    private bool Fits(int x, int y, int z) => (uint)(x + Ox) < W && (uint)(y + Oy) < H && (uint)(z + Oz) < D;

    public void Put(int x, int y, int z, int dye, int tone)
    {
        if (!Fits(x, y, z))
            return;
        _dye[At(x, y, z)] = (byte)(dye + 1);
        _tone[At(x, y, z)] = (byte)Math.Clamp(tone, 0, 5);
    }

    public bool Is(int x, int y, int z) => Fits(x, y, z) && _dye[At(x, y, z)] != 0;

    public void Cut(int x0, int y0, int z0, int x1, int y1, int z1)
    {
        for (int y = y0; y <= y1; y++)
        {
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (Fits(x, y, z))
                        _dye[At(x, y, z)] = 0;
                }
            }
        }
    }

    public void Box(int x0, int y0, int z0, int x1, int y1, int z1, int dye, int tone = 3) => Box(x0, y0, z0, x1, y1, z1, (_, _, _) => (dye, tone));

    public void Box(int x0, int y0, int z0, int x1, int y1, int z1, Paint paint)
    {
        for (int y = y0; y <= y1; y++)
        {
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    (int dye, int tone) = paint(x, y, z);
                    Put(x, y, z, dye, tone);
                }
            }
        }
    }

    /// <summary>A long body from the tail to the nose: an ellipse at every step.</summary>
    /// <param name="round">Half width, half height and height of the middle at that point (0 is the tail and 1 the nose).</param>
    public void Hull(int from, int to, Func<float, (float Wide, float High, float Mid)> round, Paint paint)
    {
        for (int z = from; z <= to; z++)
        {
            (float a, float b, float mid) = round((z - from) / (float)Math.Max(1, to - from));
            if (a < 0.4f || b < 0.4f)
                continue;
            for (int y = (int)MathF.Floor(mid - b); y <= (int)MathF.Ceiling(mid + b); y++)
            {
                for (int x = -(int)MathF.Ceiling(a); x <= (int)MathF.Ceiling(a); x++)
                {
                    float u = x / a, v = (y - mid) / b;
                    if (u * u + v * v > 1.02f)
                        continue;
                    (int dye, int tone) = paint(x, y, z);
                    Put(x, y, z, dye, tone);
                }
            }
        }
    }

    public void Ball(float cx, float cy, float cz, float r, Paint paint) => Ball(cx, cy, cz, r, r, r, paint);

    public void Ball(float cx, float cy, float cz, float rx, float ry, float rz, Paint paint)
    {
        for (int y = (int)(cy - ry) - 1; y <= cy + ry + 1; y++)
        {
            for (int z = (int)(cz - rz) - 1; z <= cz + rz + 1; z++)
            {
                for (int x = (int)(cx - rx) - 1; x <= cx + rx + 1; x++)
                {
                    float u = (x - cx) / rx, v = (y - cy) / ry, w = (z - cz) / rz;
                    if (u * u + v * v + w * w > 1.02f)
                        continue;
                    (int dye, int tone) = paint(x, y, z);
                    Put(x, y, z, dye, tone);
                }
            }
        }
    }

    /// <summary>A wing: at each distance from the middle, where it begins and ends, how high it is and what color it has.</summary>
    /// <param name="shape">With x from 0 to 1 from the middle: the back edge, the front edge and the height.</param>
    public void Wing(int span, int thick, Func<float, (float Back, float Front, float Up)> shape, Paint paint, int from = 0)
    {
        for (int x = -span; x <= span; x++)
        {
            if (Math.Abs(x) < from)
                continue;
            (float back, float front, float up) = shape(Math.Abs(x) / (float)span);
            for (int z = (int)MathF.Round(back); z <= (int)MathF.Round(front); z++)
            {
                for (int k = 0; k < thick; k++)
                {
                    int y = (int)MathF.Round(up) + k;
                    if (k > 0 && (z <= back || z >= front) && thick > 2)
                        continue;
                    (int dye, int tone) = paint(x, y, z);
                    Put(x, y, z, dye, tone);
                }
            }
        }
    }

    public void Rod(Vector3 a, Vector3 b, int dye, int tone = 3, int thick = 1)
    {
        int n = (int)MathF.Ceiling(MathF.Max(MathF.Max(MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y)), MathF.Abs(a.Z - b.Z)));
        for (int k = 0; k <= n; k++)
        {
            Vector3 p = Vector3.Lerp(a, b, k / (float)Math.Max(1, n));
            for (int i = 0; i < thick; i++)
            {
                for (int j = 0; j < thick; j++)
                    Put((int)MathF.Round(p.X) + i, (int)MathF.Round(p.Y), (int)MathF.Round(p.Z) + j, dye, tone);
            }
        }
    }

    /// <summary>The same on both sides.</summary>
    public void Pair(Vector3 a, Vector3 b, int dye, int tone = 3, int thick = 1)
    {
        Rod(a, b, dye, tone, thick);
        Rod(new Vector3(-a.X - (thick - 1), a.Y, a.Z), new Vector3(-b.X - (thick - 1), b.Y, b.Z), dye, tone, thick);
    }

    /// <summary>A wheel that rolls towards the nose.</summary>
    public void Wheel(int x, float y, float z, float r, int wide, Paint paint) =>
        Ball(x, y, z, Math.Max(0.6f, wide / 2f), r, r, paint);

    /// <summary>Keeps the cubes that can be seen, and where each of them looks.</summary>
    public VoxelModel.Cube[] Finish()
    {
        var all = new List<VoxelModel.Cube>();
        for (int y = -Oy; y < H - Oy; y++)
        {
            for (int z = -Oz; z < D - Oz; z++)
            {
                for (int x = -Ox; x < W - Ox; x++)
                {
                    if (!Is(x, y, z) || Is(x + 1, y, z) && Is(x - 1, y, z) && Is(x, y + 1, z) && Is(x, y - 1, z) && Is(x, y, z + 1) && Is(x, y, z - 1))
                        continue;
                    int at = At(x, y, z);
                    all.Add(new VoxelModel.Cube((sbyte)x, (sbyte)y, (sbyte)z, (byte)(_dye[at] - 1), _tone[at], WayOf(x, y, z)));
                }
            }
        }
        return all.ToArray();
    }

    private byte WayOf(int x, int y, int z)
    {
        int nx = 0, ny = 0, nz = 0;
        for (int k = 0; k < 27; k++)
        {
            int i = k % 3 - 1, j = k / 3 % 3 - 1, l = k / 9 - 1;
            if (Is(x + i, y + j, z + l))
                continue;
            nx += i;
            ny += j;
            nz += l;
        }
        float most = MathF.Max(1f, MathF.Max(Math.Abs(nx), MathF.Max(Math.Abs(ny), Math.Abs(nz)))) * 0.5f;
        return (byte)(Sign(nx, most) + 1 + (Sign(ny, most) + 1) * 3 + (Sign(nz, most) + 1) * 9);
    }

    private static int Sign(int value, float limit) => value > limit ? 1 : value < -limit ? -1 : 0;
}
