using System;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;
using static ValleyBuddies.Systems.Air.Engine.Dyes;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>
/// What is built for the planes, carved like them: the little strip of the towns with its hut and its lamps, and the windsock,
/// that turns with the wind and therefore goes apart.
/// </summary>
internal static class Fieldworks
{
    /// <summary>The size of a strip, in tiles.</summary>
    public const int Cols = 5, Rows = 3;

    /// <summary>How high the boards are, and where the pole of the windsock stands and how high it is, in cubes from the middle of the strip.</summary>
    public const int Deck = 4;
    public static readonly Vector3 Pole = new(-35f, 34f, 17f);

    /// <summary>Where the rope of a cloud is tied: on the pole of the windsock of a strip, and on the top of a post.</summary>
    public static readonly Vector3 StripKnot = new(-35f, 31f, 17f), PostKnot = new(-1f, 23f, -1f);

    /// <summary>Where the rope comes out of the cloud: at the front and under it.</summary>
    public static readonly Vector3 CushionKnot = new(0f, -15f, -11f);

    private static VoxelModel? _strip, _post, _cushion;
    private static readonly VoxelModel?[] Socks = new VoxelModel?[4];

    /// <summary>A post with a bell and a lamp, for where there is no room for anything else.</summary>
    public static VoxelModel Post => _post ??= CarvePost();

    /// <summary>The cloud that is tied to it, with its eyes closed. Its middle is on top, where the plane stands.</summary>
    public static VoxelModel Cushion => _cushion ??= CarveCushion();

    /// <summary>The boards, painted with a big cloud to be seen from above, a hut for whoever waits and four lamps.</summary>
    public static VoxelModel Strip => _strip ??= CarveStrip();

    /// <summary>The windsock, full or lazy: from 0 to 3.</summary>
    public static VoxelModel Sock(int swing) => Socks[swing & 3] ??= CarveSock(swing & 3);

    private static bool InCloud(int x, int z, float larger)
    {
        // three balls and a flat base, looking south
        static bool Ball(float x, float z, float cx, float cz, float r) => (x - cx) * (x - cx) + (z - cz) * (z - cz) <= r * r;
        return z >= -9f - larger && (Ball(x, z, 0f, 2f, 9.5f + larger) || Ball(x, z, -11f, -3f, 6.8f + larger) || Ball(x, z, 11.5f, -2.5f, 7.4f + larger) || MathF.Abs(x) < 12f && z < -2f && z >= -9f - larger);
    }

    private static VoxelModel CarveStrip()
    {
        Carver c = new();
        for (int x = -40; x < 40; x++)
        {
            for (int z = -24; z < 24; z++)
            {
                bool rim = x is -40 or 39 || z is -24 or 23, corner = (x < -38 || x > 37) && (z < -22 || z > 21);
                if (corner && (x is -40 or 39) && (z is -24 or 23))
                    continue;
                int board = (z + 24) / 6, grain = (x * 7 + board * 31) % 23;
                for (int y = 0; y < Deck; y++)
                {
                    if (y < Deck - 1)
                        c.Put(x, y, z, Dark, y == 0 ? 1 : 2);
                    else if (rim)
                        c.Put(x, y, z, Red, (x + z & 7) < 4 ? 3 : 4);
                    else if (InCloud(x + 3, z, 0f))
                        c.Put(x, y, z, White, (z + 24) % 6 == 0 ? 3 : 4);
                    else if (InCloud(x + 3, z, 1.6f))
                        c.Put(x, y, z, Blue, 4);
                    else
                        c.Put(x, y, z, Blond, (z + 24) % 6 == 0 ? 1 : (x + board * 13 + 40) % 27 == 0 ? 2 : grain < 3 ? 2 : 3);
                }
            }
        }

        // the hut: boards, a window to the south with a light inside, and a roof with stripes
        const int hx = 32, hz = 16;
        c.Box(hx - 7, Deck, hz - 6, hx + 7, Deck + 17, hz + 6, (x, y, z) => (Wood, (x + 60) % 4 == 0 && z == hz - 6 || (z + 60) % 4 == 0 && Math.Abs(x - hx) == 7 ? 2 : y == Deck ? 1 : 3));
        c.Box(hx - 4, Deck + 7, hz - 7, hx + 4, Deck + 14, hz - 6, (x, y, _) => x == hx - 4 || x == hx + 4 || y == Deck + 7 || y == Deck + 14 ? (Cream, 4) : x == hx || y == Deck + 11 ? (Cream, 3) : (Fire, 5));
        c.Box(hx - 5, Deck + 5, hz - 8, hx + 5, Deck + 6, hz - 7, Blond, 4);
        c.Put(hx - 3, Deck + 7, hz - 8, Pink, 4);
        c.Put(hx - 1, Deck + 7, hz - 8, Gold, 4);
        c.Put(hx + 1, Deck + 7, hz - 8, Red, 4);
        c.Put(hx + 3, Deck + 7, hz - 8, Pink, 4);
        for (int k = 0; k <= 9; k++)
            c.Box(hx - 9, Deck + 18 + (k + 1) / 2, hz - 9 + k, hx + 9, Deck + 18 + (k + 1) / 2, hz + 9 - k, (x, _, _) => ((x - hx + 45) / 3 % 2 == 0 ? Red : Cream, k > 6 ? 4 : 3));
        c.Ball(hx, Deck + 25, hz, 1.6f, static (_, _, _) => (Gold, 5));

        // the pole of the windsock, with its rings
        int px = (int)Pole.X, pz = (int)Pole.Z;
        c.Box(px - 1, Deck, pz - 1, px, (int)Pole.Y, pz, (_, y, _) => (y / 6 % 2 == 0 ? White : Red, 4));
        c.Box(px - 3, Deck, pz - 3, px + 2, Deck + 1, pz + 2, Stone, 3);
        c.Ball(px, Pole.Y + 1f, pz, 1.7f, static (_, _, _) => (Gold, 5));

        // a lamp in each corner that is free
        foreach ((int lx, int lz) in new[] { (-37, -21), (36, -21), (12, 20) })
        {
            c.Box(lx - 1, Deck, lz - 1, lx + 1, Deck + 1, lz + 1, Iron, 2);
            c.Box(lx, Deck + 2, lz, lx, Deck + 7, lz, Iron, 3);
            c.Box(lx - 1, Deck + 8, lz - 1, lx + 1, Deck + 11, lz + 1, (_, y, _) => y == Deck + 11 ? (Iron, 2) : (Fire, 5));
        }
        return new VoxelModel
        {
            Body = c.Finish(), Lamps = new[] { new Vector3(-37f, Deck + 9f, -21f), new Vector3(36f, Deck + 9f, -21f), new Vector3(12f, Deck + 9f, 20f), new Vector3(hx, Deck + 10f, hz - 7f) }
        }.Lit(34f);
    }

    private static VoxelModel CarveSock(int swing)
    {
        Carver c = new();
        for (int k = 0; k <= 17; k++)
        {
            float t = k / 17f, r = 3.4f - t * 1.5f, down = swing switch { 0 => t * t * 9f, 1 => t * t * 5f + MathF.Sin(t * 5f), 2 => t * t * 3f, _ => t * t * 6f - MathF.Sin(t * 5f) };
            for (int y = -4; y <= 4; y++)
            {
                for (int x = -4; x <= 4; x++)
                {
                    float d = x * x + y * y;
                    if (d <= r * r && (d > (r - 1.2f) * (r - 1.2f) || k == 17))
                        c.Put(x, (int)MathF.Round(y - down), k + 1, k / 4 % 2 == 0 ? Red : White, y > 1 ? 5 : y < -1 ? 3 : 4);
                }
            }
        }
        return new VoxelModel { Body = c.Finish() };
    }

    // ------------------------------------------------------------------ where a strip does not fit
    private static VoxelModel CarvePost()
    {
        Carver c = new(48, 56, 48, 6);
        // some stones around its foot, with a flower that nobody has planted
        foreach ((int x, int z, float r, int tone) in new[] { (-4, -2, 2.4f, 3), (0, -4, 2.2f, 2), (4, -2, 2.6f, 3), (3, 3, 2.3f, 2), (-3, 3, 2.5f, 3) })
            c.Ball(x, 0f, z, r + 0.5f, r, r, (i, j, _) => (Stone, j < 1 ? tone - 1 : i < x ? tone + 1 : tone));
        c.Cut(-12, -6, -12, 12, -1, 12);
        c.Box(8, 0, -3, 8, 3, -3, Leaf, 3);
        c.Put(7, 1, -3, Leaf, 4);
        c.Put(9, 2, -3, Leaf, 4);
        c.Box(7, 4, -3, 9, 4, -3, Pink, 4);
        c.Box(8, 5, -3, 8, 5, -3, Pink, 5);
        c.Put(8, 4, -4, Gold, 5);

        // the post, with the rings of the windsock, a rope around its neck and a ball on top
        c.Box(-2, 1, -2, 1, 27, 1, static (_, y, _) => ((y + 1) / 6 % 2 == 0 ? White : Red, 4));
        c.Box(-3, 20, -3, 2, 24, 2, static (x, y, z) => (Blond, (y & 1) == 0 ? 2 : (x + z & 3) == 0 ? 3 : 4));
        c.Ball(-0.5f, 29.4f, -0.5f, 2.3f, static (_, y, _) => (Gold, y > 29 ? 5 : 4));

        // to one side the bell, and to the other the lamp
        c.Box(-12, 16, -1, 11, 17, 0, static (x, y, _) => (Wood, y == 17 ? 4 : (x & 3) == 0 ? 2 : 3));
        c.Box(-10, 14, -1, -9, 15, 0, Iron, 2);
        c.Ball(-9.5f, 11.4f, -0.5f, 2.7f, 2.9f, 2.7f, static (_, y, _) => (Gold, y > 12 ? 5 : 4));
        c.Ball(-9.5f, 9f, -0.5f, 3.8f, 0.6f, 3.8f, static (_, _, _) => (Gold, 3));
        c.Box(-10, 7, -1, -9, 8, 0, Iron, 1);
        c.Box(8, 14, -1, 9, 15, 0, Iron, 2);
        c.Box(7, 8, -2, 10, 13, 1, static (_, y, _) => y is 8 or 13 ? (Iron, 2) : (Fire, 5));
        return new VoxelModel { Body = c.Finish(), Lamps = new[] { new Vector3(9f, 10f, -1f) } }.Lit(26f);
    }

    private static VoxelModel CarveCushion()
    {
        Carver c = new(96, 48, 72, 30);
        ReadOnlySpan<(float X, float Y, float Z, float Wide, float High, float Deep)> puffs = stackalloc (float, float, float, float, float, float)[]
        {
            (0f, -8f, 0f, 25f, 9.5f, 14f), (-18f, -7.5f, -3f, 12f, 8.5f, 11f), (18f, -8f, -2f, 12.5f, 9f, 11.5f), (-9f, -7f, -8f, 11f, 9f, 8.5f), (9f, -7f, -8.5f, 11f, 9.4f, 8.5f),
            (-7f, -6.5f, 8f, 12f, 8.6f, 9f), (10f, -7f, 8f, 12f, 8.6f, 8.5f), (-25f, -8f, 4f, 7.5f, 6.5f, 7.5f), (26f, -8.5f, 3f, 7f, 6f, 7f)
        };
        foreach ((float px, float py, float pz, float wide, float high, float deep) in puffs)
        {
            c.Ball(px, py, pz, wide, high, deep, (x, y, _) => (Cloud, y > -3 ? 5 : y > -8 ? 4 : y > -12 ? 3 : 2));
        }
        c.Cut(-47, 1, -35, 47, 16, 35);                             // flat on top, for the wheels

        // she sleeps while she waits: two eyes, a mouth, and her cheeks
        int Skin(int x, int y)
        {
            int z = -34;
            while (z < 0 && !c.Is(x, y, z))
                z++;
            return z;
        }
        foreach (int side in new[] { -1, 1 })
        {
            foreach ((int x, int y) in new[] { (4, -4), (5, -5), (6, -5), (7, -4) })
                c.Put(x * side, y, Skin(x * side, y), Dark, 0);
            for (int x = 8; x <= 10; x++)
            {
                c.Put(x * side, -7, Skin(x * side, -7), Pink, 4);
                c.Put(x * side, -8, Skin(x * side, -8), Pink, 4);
            }
        }
        foreach ((int x, int y) in new[] { (-1, -7), (0, -8), (1, -7) })
            c.Put(x, y, Skin(x, y), Dark, 0);
        // the ribbon with which she is tied
        for (int x = -4; x <= 4; x++)
        {
            for (int y = -14; y <= -11; y++)
            {
                if (Math.Abs(y + 12.5f) < 0.6f + Math.Abs(x) * 0.45f && c.Is(x, y, Skin(x, y)))
                    c.Put(x, y, Skin(x, y) - 1, Red, x == 0 ? 2 : y > -13 ? 4 : 3);
            }
        }
        return new VoxelModel { Body = c.Finish() };
    }

    // ------------------------------------------------------------------ the hangar
    /// <summary>The size of the hangar, in tiles, and how high the top of its roof is, in cubes.</summary>
    public const int HangarCols = 10, HangarRows = 5, HangarTall = 82;

    /// <summary>Where the middle of its gate is and how wide it is, in cubes from the middle of the hangar.</summary>
    public const int GateX = -6, GateHalf = 43;

    /// <summary>Its small door: the tile of its front row.</summary>
    public const int DoorCol = 8;

    /// <summary>Where the pole of its windsock ends.</summary>
    public static readonly Vector3 HangarPole = new(-56f, 94f, 24f);

    private const int Front = -38, Back = 38, Side = 77;
    private static VoxelModel? _hangar;

    /// <summary>The great hangar of the farm, with its gate open.</summary>
    public static VoxelModel Hangar => _hangar ??= CarveHangar();

    private static int Arch(float x) => (int)(40f + 36f * MathF.Sqrt(MathF.Max(0f, 1f - x * x / (82f * 82f))));

    /// <summary>Whether a point of the front is open: the gate, that ends in an arch.</summary>
    /// <param name="more">How much larger than it is.</param>
    public static bool InGate(int x, int y, int more = 0)
    {
        float u = (x - GateX) / (float)(GateHalf + more);
        return y >= 0 && MathF.Abs(u) < 1f && y < 28f + (23f + more) * MathF.Sqrt(1f - u * u);
    }

    private static VoxelModel CarveHangar()
    {
        Carver c = new(176, 124, 104, 4);
        static bool InDoor(int x, int y, int more = 0) => x >= 50 - more && x <= 62 + more && y < 29 + more;

        // boards over a row of stones, with the corners painted
        static (int, int) Wall(int along, int y, int top, bool corner)
        {
            if (y < 5)
                return (Stone, (along + 400 + (y / 3 & 1) * 5) % 10 == 0 || y == 4 ? 1 : Grain.Dice((along + 400 + (y / 3 & 1) * 5) / 10, y / 3 + 7) > 0.6f ? 3 : 2);
            if (corner || y > top - 4)
                return (Cream, y == top - 3 ? 2 : 4);
            int board = (along + 400) / 7;
            return (Clay, (along + 400) % 7 == 0 ? 1 : (y + board * 17) % 34 == 0 ? 1 : Grain.Dice(board, 5) > 0.62f ? 3 : 2);
        }
        for (int x = -Side; x <= Side; x++)
        {
            int top = Arch(x);
            for (int y = 0; y <= top; y++)
            {
                if (!InGate(x, y) && !InDoor(x, y))
                {
                    (int dye, int tone) = Wall(x, y, top, Math.Abs(x) > Side - 4);
                    c.Box(x, y, Front, x, y, Front + 2, dye, tone);
                }
                (int other, int shade) = Wall(x, y, top, Math.Abs(x) > Side - 4);
                c.Box(x, y, Back - 2, x, y, Back, other, shade);
            }
        }
        for (int z = Front; z <= Back; z++)
        {
            for (int y = 0; y <= 41; y++)
            {
                (int dye, int tone) = Wall(z, y, 60, z < Front + 4 || z > Back - 4);
                c.Put(-Side, y, z, dye, tone);
                c.Put(-Side + 1, y, z, dye, tone);
                c.Put(Side, y, z, dye, tone);
                c.Put(Side - 1, y, z, dye, tone);
            }
        }
        // windows on the sides, with somebody's lamp inside
        foreach (int at in new[] { -16, 14 })
        {
            foreach (int side in new[] { -1, 1 })
            {
                c.Box(side < 0 ? -Side - 1 : Side, 15, at - 8, side < 0 ? -Side : Side + 1, 31, at + 8, (_, y, z) => y is 15 or 31 || Math.Abs(z - at) == 8 ? (Cream, 4) : y == 23 || z == at ? (Cream, 3) : (Fire, 5));
                c.Box(side < 0 ? -Side - 3 : Side, 12, at - 9, side < 0 ? -Side : Side + 3, 14, at + 9, (_, y, z) => y == 14 ? (Grain.Dice(z + 90, side + 3) > 0.5f ? (Pink, 4) : (Leaf, 4)) : (Blond, 3));
            }
        }

        Porch(c);
        Gate(c, InDoor);
        Sign(c);

        // the roof, with a cloud so large that one finds home from the other side of the valley
        for (int x = -82; x <= 82; x++)
        {
            int high = Arch(x);
            for (int z = Front - 5; z <= Back + 4; z++)
            {
                bool rim = z <= Front - 4 || z >= Back + 3 || Math.Abs(x) >= 81;
                float u = x / 3.1f, w = (z - 1f) / 3.1f;
                int row = (z + 60) / 5, tile = (x + 200 + (row & 1) * 4) / 8;
                (int dye, int tone) = rim ? (Cream, 4) : InCloud((int)MathF.Round(u), (int)MathF.Round(w), 0f) ? (White, (z + 60) % 5 == 0 ? 3 : 4) : InCloud((int)MathF.Round(u), (int)MathF.Round(w), 1.1f) ? (Blue, 4)
                    : (Red, (z + 60) % 5 == 0 ? 2 : (x + 200 + (row & 1) * 4) % 8 == 0 ? 2 : Grain.Dice(tile, row) > 0.7f ? 4 : 3);
                c.Box(x, high + 1, z, x, high + 3, z, dye, tone);
            }
        }
        int px = (int)HangarPole.X, pz = (int)HangarPole.Z;
        c.Box(px - 1, Arch(px), pz - 1, px, (int)HangarPole.Y, pz, static (_, y, _) => (y / 6 % 2 == 0 ? White : Red, 4));
        c.Ball(px, HangarPole.Y + 1f, pz, 1.7f, static (_, _, _) => (Gold, 5));

        return new VoxelModel { Body = c.Finish(), Lamps = new[] { new Vector3(-53f, 41f, Front - 5f), new Vector3(43f, 41f, Front - 5f), new Vector3(56f, 20f, Front - 2f), new Vector3(GateX, 44f, Front + 12f) } }.Lit(46f);
    }

    /// <summary>What is seen of the inside: a floor, and at the back a wall with a shelf, a window and an old propeller.</summary>
    private static void Porch(Carver c)
    {
        const int back = Front + 30;
        c.Box(GateX - GateHalf - 3, 0, Front, GateX + GateHalf + 3, 0, back, static (x, _, z) => (Blond, (z + 60) % 6 == 0 ? 0 : Math.Abs(x - GateX) < 2 && (z & 7) < 5 ? 4 : z > Front + 14 ? 1 : 2));
        c.Box(GateX - GateHalf - 3, 1, back, GateX + GateHalf + 3, 56, back, static (x, y, _) =>
        {
            int u = x - GateX;
            if (Math.Abs(u) <= 15 && y is >= 22 and <= 44)
                return Math.Abs(u) == 15 || y is 22 or 44 || u == 0 || y == 33 ? (Wood, 3) : (Blue, y > 36 ? 5 : 4);
            // a shelf with its cans of paint
            if (Math.Abs(u) is >= 20 and <= 38 && y is >= 18 and <= 26)
                return y == 18 ? (Blond, 2) : (Math.Abs(u) - 20) % 5 < 4 && y < 23 + (Math.Abs(u) - 20) / 5 % 2 ? (new[] { Red, Teal, Gold, Violet }[(Math.Abs(u) - 20) / 5 % 4], 2) : (Dark, 1);
            return (Dark, (x + 80) % 7 == 0 ? 0 : y > 48 ? 0 : 1);
        });
        c.Box(GateX - GateHalf - 3, 1, Front + 3, GateX - GateHalf - 3, 56, back, static (_, _, z) => (Dark, (z + 80) % 7 == 0 ? 0 : 1));
        c.Box(GateX + GateHalf + 3, 1, Front + 3, GateX + GateHalf + 3, 56, back, static (_, _, z) => (Dark, (z + 80) % 7 == 0 ? 0 : 1));
        // a lamp hangs from the beam
        c.Rod(new Vector3(GateX, 52f, Front + 12f), new Vector3(GateX, 47f, Front + 12f), Iron, 2);
        c.Ball(GateX, 45f, Front + 12f, 2.6f, static (_, y, _) => y > 45 ? (Red, 3) : (Fire, 5));
    }

    private delegate bool Hole(int x, int y, int more = 0);

    /// <summary>The frame of the gate, its leaf open to one side, the small door with its awning and a lantern at each side.</summary>
    private static void Gate(Carver c, Hole door)
    {
        for (int x = GateX - GateHalf - 5; x <= GateX + GateHalf + 5; x++)
        {
            for (int y = 0; y < 58; y++)
            {
                if (InGate(x, y, 4) && !InGate(x, y))
                    c.Box(x, y, Front - 1, x, y, Front + 1, Cream, InGate(x, y, 1) ? 2 : 4);
            }
        }
        c.Box(-76, 1, Front - 3, -53, 46, Front - 2, static (x, y, _) =>
        {
            bool rim = x < -73 || x > -56 || y < 4 || y > 43 || y is 23 or 24, brace = Math.Abs((x + 76) / 23f - (y % 23) / 22f) < 0.1f;
            return rim || brace ? (Cream, 4) : (Red, (x + 80) % 5 == 0 ? 2 : 3);
        });
        c.Box(-77, 48, Front - 2, -50, 49, Front - 1, Iron, 3);

        for (int x = 47; x <= 65; x++)
        {
            for (int y = 0; y < 33; y++)
            {
                if (door(x, y, 3) && !door(x, y))
                    c.Box(x, y, Front - 1, x, y, Front + 1, Cream, 4);
            }
        }
        c.Box(50, 0, Front + 1, 62, 28, Front + 2, static (x, y, _) =>
            (x - 56) * (x - 56) + (y - 20) * (y - 20) <= 16 ? (Fire, 5) : (x - 56) * (x - 56) + (y - 20) * (y - 20) <= 27 ? (Cream, 4) : x == 60 && y is 11 or 12 ? (Gold, 5) : (Teal, x is 50 or 62 || y == 28 || y == 8 ? 2 : 3));
        c.Box(48, 0, Front - 4, 64, 0, Front - 1, Stone, 3);
        for (int k = 0; k <= 6; k++)
            c.Box(45, 38 - k / 2, Front - 1 - k, 67, 38 - k / 2, Front - 1 - k, static (x, _, _) => ((x - 45) / 4 % 2 == 0 ? Red : Cream, 4));

        foreach (int x in new[] { -53, 43 })
        {
            c.Box(x - 1, 46, Front - 5, x, 46, Front - 1, Iron, 3);
            c.Box(x - 2, 38, Front - 7, x + 1, 44, Front - 4, static (_, y, _) => y is 38 or 44 ? (Iron, 2) : (Fire, 5));
        }
        // a window with flowers at the end of the wall
        c.Box(68, 14, Front - 1, 75, 28, Front, static (x, y, _) => x is 68 or 75 || y is 14 or 28 ? (Cream, 4) : y == 21 ? (Cream, 3) : (Fire, 5));
        c.Box(67, 11, Front - 3, 76, 13, Front - 1, static (x, y, _) => y == 13 ? (x % 3 == 0 ? (Gold, 5) : x % 3 == 1 ? (Leaf, 4) : (Pink, 4)) : (Blond, 3));
    }

    /// <summary>Over the gate, the cloud with the straw hat spreads its wings.</summary>
    private static void Sign(Carver c)
    {
        const int cx = GateX, cy = 63, z = Front - 1;
        c.Box(cx - 27, cy - 7, z, cx + 27, cy + 6, z, static (x, y, _) => x is GateX - 27 or GateX + 27 || y is 56 or 69 ? (Wood, 2) : (Blond, y == 63 ? 2 : 3));
        for (int side = -1; side <= 1; side += 2)
        {
            for (int row = 0; row < 3; row++)
                c.Box(side > 0 ? cx + 7 : cx - 23 + row * 4, cy + 2 - row * 3, z - 1, side > 0 ? cx + 23 - row * 4 : cx - 7, cy + 4 - row * 3, z - 1, (_, y, _) => (White, y == cy + 2 - row * 3 ? 3 : 5));
        }
        for (int x = -12; x <= 12; x++)
        {
            for (int y = -7; y <= 13; y++)
            {
                bool body = y >= -5 && ((x * x + (y - 1) * (y - 1)) <= 40 || (x + 7) * (x + 7) + (y + 2) * (y + 2) <= 15 || (x - 7) * (x - 7) + (y + 2) * (y + 2) <= 15);
                bool brim = x * x / 72f + (y - 6) * (y - 6) / 3f <= 1f, crown = y >= 6 && x * x / 20f + (y - 6) * (y - 6) / 34f <= 1f;
                if (body)
                    c.Box(cx + x, cy + y, z - 2, cx + x, cy + y, z - 1, White, y < -3 ? 3 : 5);
                if (brim || crown)
                    c.Box(cx + x, cy + y, z - 3, cx + x, cy + y, z - 1, crown && y is 7 or 8 ? Red : Gold, brim && y < 6 ? 2 : 4);
            }
        }
        foreach (int x in new[] { -3, 3 })
        {
            c.Box(cx + x, cy, z - 3, cx + x, cy + 1, z - 3, Dark, 0);
            c.Box(cx + x + Math.Sign(x), cy - 2, z - 3, cx + x + Math.Sign(x) * 2, cy - 2, z - 3, Pink, 4);
        }
        c.Box(cx - 1, cy - 2, z - 3, cx + 1, cy - 2, z - 3, Dark, 0);
    }

    // ------------------------------------------------------------------ the garage
    /// <summary>The size of the garage, in tiles.</summary>
    public const int GarageCols = 4, GarageRows = 3;

    private static VoxelModel? _garage;

    /// <summary>The garage of the karts: a gate that is always open, a wheel over it and a roof with a cloud.</summary>
    public static VoxelModel Garage => _garage ??= CarveGarage();

    private static VoxelModel CarveGarage()
    {
        const int front = -22, back = 22, side = 30, gate = 19;
        Carver c = new(96, 84, 72, 4);
        static int Top(int x) => 30 + (int)(18f * (1f - MathF.Pow(MathF.Abs(x) / 36f, 1.5f)));
        static bool Open(int x, int y, int more) => Math.Abs(x) <= gate + more && y <= 25 + more && (Math.Abs(x) <= gate - 5 + more || y <= 25 + more - (Math.Abs(x) - (gate - 5 + more)));
        static (int, int) Wall(int along, int y) => y < 4 ? (Stone, (along + 80 + (y / 2 & 1) * 4) % 8 == 0 ? 1 : 2) : (Cream, (along + 80) % 6 == 0 ? 2 : Grain.Dice((along + 80) / 6, 8) > 0.6f ? 4 : 3);

        for (int x = -side; x <= side; x++)
        {
            for (int y = 0; y <= Top(x); y++)
            {
                if (!Open(x, y, 0))
                {
                    (int dye, int tone) = Open(x, y, 2) ? (Teal, Open(x, y, 1) ? 2 : 4) : Math.Abs(x) > side - 3 ? (Teal, 3) : Wall(x, y);
                    c.Box(x, y, Open(x, y, 2) ? front - 1 : front, x, y, front + 2, dye, tone);
                }
                (int other, int shade) = Wall(x, y);
                c.Box(x, y, back - 1, x, y, back, other, shade);
            }
        }
        for (int z = front; z <= back; z++)
        {
            for (int y = 0; y <= Top(side); y++)
            {
                (int dye, int tone) = z < front + 3 || z > back - 3 ? (Teal, 3) : Math.Abs(z) <= 7 && y is >= 12 and <= 23 ? (Math.Abs(z) == 7 || y is 12 or 23 || z == 0 || y == 18 ? (Wood, 3) : (Fire, 5)) : Wall(z, y);
                c.Box(-side, y, z, -side + 1, y, z, dye, tone);
                c.Box(side - 1, y, z, side, y, z, dye, tone);
            }
        }

        // inside: a floor with a drop of oil, and a wall with wheels and tools
        c.Box(-gate - 2, 0, front, gate + 2, 0, front + 18, static (x, _, z) => (x - 5) * (x - 5) + (z + 12) * (z + 12) * 2 < 14 ? (Dark, 1) : (Stone, (x + 60) % 9 == 0 || (z + 60) % 9 == 0 ? 1 : 2));
        c.Box(-gate - 2, 1, front + 18, gate + 2, 28, front + 18, static (x, y, _) =>
        {
            foreach (int cx in new[] { -11, 0 })
            {
                int far = (x - cx) * (x - cx) + (y - 19) * (y - 19);
                if (far <= 20)
                    return far <= 2 ? (Gold, 4) : far <= 8 ? (Blond, 2) : (Iron, 1);
            }
            return x is 10 or 14 && y is >= 13 and <= 22 ? (Iron, y > 19 ? 4 : 3) : y == 24 ? (Blond, 2) : (Dark, (x + 60) % 6 == 0 ? 0 : 1);
        });
        c.Box(-gate - 2, 1, front + 3, -gate - 2, 28, front + 18, Dark, 1);
        c.Box(gate + 2, 1, front + 3, gate + 2, 28, front + 18, Dark, 1);

        // the wheel over the gate, with its two wings of wind
        c.Ball(0f, 36f, front - 2, 6.6f, 6.6f, 1.2f, static (x, y, _) =>
        {
            float far = MathF.Sqrt(x * x + (y - 36) * (y - 36));
            return far < 1.8f ? (Gold, 5) : far > 4.7f ? (Iron, 1) : Math.Abs(x) < 1 || Math.Abs(y - 36) < 1 ? (Blond, 2) : (Blond, 4);
        });
        for (int k = 0; k < 3; k++)
        {
            c.Box(-15 + k * 2, 38 - k * 3, front - 1, -8, 39 - k * 3, front - 1, White, k == 0 ? 5 : 4);
            c.Box(8, 38 - k * 3, front - 1, 15 - k * 2, 39 - k * 3, front - 1, White, k == 0 ? 5 : 4);
        }

        // the roof
        for (int x = -side - 4; x <= side + 4; x++)
        {
            int high = Top(x);
            for (int z = front - 4; z <= back + 3; z++)
            {
                bool rim = z <= front - 3 || z >= back + 2 || Math.Abs(x) >= side + 3;
                int u = (int)MathF.Round(x / 1.35f), w = (int)MathF.Round((z - 1f) / 1.35f), row = (z + 60) / 4;
                (int dye, int tone) = rim ? (White, 4) : InCloud(u, w, 0f) ? (White, (z + 60) % 4 == 0 ? 3 : 4) : InCloud(u, w, 1.2f) ? (Blue, 4) : (Teal, (z + 60) % 4 == 0 ? 1 : (x + 80 + (row & 1) * 3) % 6 == 0 ? 2 : 3);
                c.Box(x, high + 1, z, x, high + 2, z, dye, tone);
            }
        }

        // a lantern at each side, two old wheels and a can that somebody has not closed
        foreach (int x in new[] { -25, 25 })
        {
            c.Box(x, 25, front - 4, x, 25, front - 1, Iron, 3);
            c.Box(x - 1, 19, front - 5, x + 1, 24, front - 3, static (_, y, _) => y is 19 or 24 ? (Iron, 2) : (Fire, 5));
        }
        for (int k = 0; k < 3; k++)
            c.Ball(26f, 1.2f + k * 2.6f, front - 6, 4.2f, 1.4f, 4.2f, (x, y, z) => (x - 26) * (x - 26) + (z - front + 6) * (z - front + 6) < 4 ? (Dark, 0) : (Iron, y % 3 == 0 ? 0 : 1));
        c.Box(-28, 0, front - 6, -24, 5, front - 3, static (_, y, _) => y == 5 ? (Red, 4) : (Iron, y == 3 ? 4 : 3));
        c.Box(-28, 3, front - 7, -27, 5, front - 7, Red, 3);
        return new VoxelModel { Body = c.Finish(), Lamps = new[] { new Vector3(-25f, 21f, front - 4f), new Vector3(25f, 21f, front - 4f), new Vector3(0f, 18f, front + 10f) } }.Lit(32f);
    }

    public static void Forget()
    {
        _strip = _post = _cushion = _hangar = _garage = null;
        Array.Clear(Socks);
    }
}
