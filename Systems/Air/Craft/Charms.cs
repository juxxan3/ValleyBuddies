using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;
using static ValleyBuddies.Systems.Air.Engine.Dyes;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>
/// What is put on the back of a plane or of a kart, only because it is pretty, and what they leave behind them. Each trade
/// teaches how to make two ornaments and a trail. All the ornaments look back: they are for whoever comes behind.
/// </summary>
internal static class Charms
{
    /// <summary>What one has to know: a skill of the game, <see cref="Anyone"/> or <see cref="Master"/>, that is the last level of any of them.</summary>
    public const int Anyone = -1, Master = -2;

    /// <param name="Skill">In the order of the game: farming, fishing, foraging, mining and combat.</param>
    internal readonly record struct Wish(string Name, int Skill, int Level);

    /// <summary>The ornaments. The first one is none.</summary>
    public static readonly Wish[] All =
    {
        new("none", Anyone, 0), new("flag", Anyone, 0), new("sunflower", 0, 4), new("hen", 0, 8), new("koi", 1, 4), new("octopus", 1, 8), new("owl", 2, 4), new("sprite", 2, 8),
        new("lantern", 3, 4), new("crystal", 3, 8), new("slime", 4, 4), new("bat", 4, 8), new("cloud", Master, 10)
    };

    /// <summary>The trails. The first one is none, and the others are painted by the flights.</summary>
    public static readonly Wish[] Wakes =
    {
        new("none", Anyone, 0), new("puffs", Anyone, 0), new("smoke", Anyone, 0), new("petals", 0, 6), new("bubbles", 1, 6), new("leaves", 2, 6), new("sparks", 3, 6), new("magic", 4, 6), new("rainbow", Master, 10)
    };

    public static int Count => All.Length;

    public static int Trails => Wakes.Length;

    private static readonly Dictionary<(int, int), VoxelModel.Cube[]> Made = new();
    private static readonly Dictionary<VoxelModel, Vector3> Perches = new();

    public static void Forget()
    {
        lock (Made)
        {
            Made.Clear();
            Perches.Clear();
        }
    }

    /// <summary>Where the ornaments stand: on the back, behind whoever sits there.</summary>
    public static Vector3 PerchOf(VoxelModel bare, bool isSmall)
    {
        lock (Made)
        {
            if (Perches.TryGetValue(bare, out Vector3 known))
                return known;
            int z = isSmall ? -13 : -27, top = int.MinValue;
            foreach (VoxelModel.Cube cube in bare.Body)
            {
                if (cube.X == 0 && Math.Abs(cube.Z - z) <= 1)
                    top = Math.Max(top, cube.Y);
            }
            return Perches[bare] = new Vector3(0f, top == int.MinValue ? 8f : top + 1f, z);
        }
    }

    /// <summary>The cubes of an ornament, already in its place.</summary>
    public static VoxelModel.Cube[] On(int charm, int trim, Vector3 perch) =>
        Array.ConvertAll(Of(charm, trim), cube => cube with { X = (sbyte)(cube.X + perch.X), Y = (sbyte)Math.Min(127f, cube.Y + perch.Y), Z = (sbyte)(cube.Z + perch.Z) });

    /// <summary>An ornament alone, to see it before choosing it.</summary>
    public static VoxelModel Alone(int charm, int trim) => new() { Body = Of(charm, trim) };

    private static VoxelModel.Cube[] Of(int charm, int trim)
    {
        // only the flag wears the color of the details
        (int, int) key = (charm, All[charm].Name == "flag" ? trim : 0);
        lock (Made)
        {
            if (!Made.TryGetValue(key, out VoxelModel.Cube[]? made))
            {
                made = Carve(All[charm].Name, trim).Finish();
                bool shines = All[charm].Name is "lantern" or "crystal";
                Made[key] = made = Array.ConvertAll(made, cube => cube with { Glow = shines || cube.Dye == Fire ? byte.MaxValue : cube.Glow });
            }
            return made;
        }
    }

    private static void Eyes(Carver c, int x, int y, int z, int tall = 2)
    {
        c.Box(-x, y, z, -x, y + tall - 1, z, Dark, 0);
        c.Box(x, y, z, x, y + tall - 1, z, Dark, 0);
    }

    private static Carver Carve(string charm, int trim)
    {
        var c = new Carver(48, 40, 48, 4);
        switch (charm)
        {
            case "flag":
                c.Rod(new(0, 0, 0), new(0, 15, 0), Blond, 4);
                c.Ball(0f, 16f, 0f, 1.3f, static (_, _, _) => (Gold, 4));
                for (int k = 0; k <= 11; k++)
                {
                    int x = (int)MathF.Round(MathF.Sin(k * 0.6f) * 1.1f), half = (11 - k) * 4 / 11;
                    for (int y = 11 - half; y <= 11 + half; y++)
                        c.Put(x, y, -1 - k, k % 5 == 3 ? White : trim, 4);
                }
                break;

            case "sunflower":
                c.Hull(-3, 3, static _ => (3.4f, 2.2f, 1.6f), static (_, y, _) => (Clay, y > 2 ? 4 : 3));
                c.Rod(new(0, 3, 0), new(0, 9, 0), Leaf, 3);
                c.Pair(new(1, 5, 0), new(4, 7, 0), Leaf, 4);
                Disc(c, 0f, 13f, 5.4f, static (x, y, d) => d < 2.4f ? (Dark, (x + y & 1) == 0 ? 2 : 3) : (Gold, d > 4.4f && (x * 3 + y * 5 & 3) == 0 ? 2 : d > 4f ? 3 : 4));
                break;

            case "hen":
                c.Ball(0f, 0.4f, 0f, 5.6f, 1.6f, 5.6f, static (x, _, z) => (Gold, (x * 3 + z & 3) == 0 ? 2 : 3));
                c.Ball(0f, 4.6f, 0.4f, 3.8f, 3.4f, 4.8f, static (x, y, z) => (White, Math.Abs(x) > 2 && y < 6 && z > -2 ? 3 : 4));
                c.Box(0, 6, 4, 0, 9, 6, White, 5);
                c.Ball(0f, 8.6f, -3f, 2.4f, 2.6f, 2.2f, static (_, _, _) => (White, 5));
                c.Box(0, 11, -4, 0, 12, -2, Red, 3);
                c.Box(0, 8, -6, 0, 8, -5, Orange, 4);
                c.Put(0, 7, -5, Red, 3);
                Eyes(c, 1, 9, -5, 1);
                break;

            case "koi":
                c.Rod(new(0, 0, 0), new(0, 15, 0), Blond, 4);
                c.Ball(0f, 16f, 0f, 1.3f, static (_, _, _) => (Gold, 4));
                c.Ball(0f, 11.5f, -6.4f, 2.4f, 3f, 5.8f, static (x, y, z) => z > -2 ? (White, 4) : y < 10 ? (White, 5) : ((z + 40) / 2 % 2 == 0 ? Red : Orange, 4));
                for (int k = 0; k <= 4; k++)
                {
                    for (int y = -k; y <= k; y++)
                        c.Put(0, 12 + y, -11 - k, Red, k > 2 && (y & 1) == 0 ? 2 : 4);
                }
                c.Box(-2, 12, -2, -2, 13, -2, Dark, 0);
                c.Box(2, 12, -2, 2, 13, -2, Dark, 0);
                break;

            case "octopus":
                for (int k = 0; k < 8; k++)
                {
                    (float s, float cos) = MathF.SinCos(k * MathF.Tau / 8f + 0.39f);
                    c.Rod(new(s * 3f, 3f, cos * 3f), new(s * 5.4f, 0f, cos * 5.4f), Pink, 3, 2);
                    c.Rod(new(s * 5.4f, 0f, cos * 5.4f), new(s * 7f, 1f, cos * 7f), Pink, 4);
                }
                c.Ball(0f, 7.4f, 0f, 4.8f, 5.2f, 4.6f, static (x, y, z) => (Pink, (x * 5 + y * 3 + z * 7 & 15) == 0 ? 2 : y > 9 ? 4 : 3));
                foreach (int side in new[] { -1, 1 })
                    c.Ball(side * 2.2f, 7f, -4f, 1.6f, static (_, _, _) => (White, 5));
                Eyes(c, 2, 6, -6);
                break;

            case "owl":
                c.Ball(0f, 5.4f, 0f, 4.4f, 5.6f, 3.8f, static (x, y, z) => z < -1 && Math.Abs(x) < 3 && y < 7 ? (Blond, (x + y & 1) == 0 ? 3 : 4) : (Wood, (y & 1) == 0 && Math.Abs(x) > 2 ? 2 : 3));
                c.Pair(new(3, 10, 0), new(4, 12, 0), Wood, 2);
                foreach (int side in new[] { -1, 1 })
                    c.Ball(side * 2f, 8f, -3.2f, 1.7f, static (_, _, _) => (White, 5));
                Eyes(c, 2, 8, -5, 1);
                c.Box(0, 6, -5, 0, 7, -4, Orange, 4);
                c.Pair(new(1, 0, -3), new(2, 0, -4), Orange, 3);
                break;

            case "sprite":
                c.Ball(0f, 5f, 0f, 4.6f, 4.8f, 4.2f, static (x, y, z) => (Green, y > 7 ? 5 : Math.Abs(x) > 3 || z > 2 ? 3 : 4));
                c.Rod(new(0, 9, 0), new(0, 12, 0), Leaf, 2);
                c.Box(1, 12, 0, 3, 13, 0, Leaf, 4);
                Eyes(c, 2, 5, -4);
                c.Pair(new(4, 5, 0), new(7, 8, 0), Dark, 1);
                c.Pair(new(2, 0, 0), new(2, 1, 0), Dark, 1);
                break;

            case "lantern":
                c.Box(-3, 0, -3, 3, 1, 3, Iron, 2);
                c.Box(-2, 2, -2, 2, 7, 2, static (_, y, _) => (Fire, y is 4 or 5 ? 5 : 4));
                foreach (int x in new[] { -3, 3 })
                {
                    foreach (int z in new[] { -3, 3 })
                        c.Box(x, 2, z, x, 7, z, Iron, 2);
                }
                for (int k = 0; k < 3; k++)
                    c.Box(-3 + k, 8 + k, -3 + k, 3 - k, 8 + k, 3 - k, Iron, 3);
                c.Rod(new(-1, 11, 0), new(-1, 13, 0), Gold, 4);
                c.Rod(new(1, 11, 0), new(1, 13, 0), Gold, 4);
                c.Put(0, 13, 0, Gold, 5);
                break;

            case "crystal":
                c.Ball(0f, 0.6f, 0f, 5f, 2f, 4.4f, static (x, _, z) => (Cool, (x + z & 1) == 0 ? 1 : 2));
                Spike(c, 0, 0, 13, 2.3f, Violet);
                Spike(c, -3, 1, 8, 1.7f, Blue);
                Spike(c, 3, 1, 9, 1.7f, Teal);
                break;

            case "slime":
                c.Ball(0f, 3f, 0f, 5.8f, 4.6f, 5.2f, static (x, y, z) => (Green, y > 5 ? 5 : y < 1 ? 3 : (x * 3 + z * 5 & 15) == 0 ? 5 : 4));
                c.Rod(new(0, 7, 0), new(0, 9, 0), Green, 3);
                c.Ball(0f, 10.4f, 0f, 1.5f, static (_, _, _) => (Gold, 4));
                Eyes(c, 2, 3, -5);
                c.Box(-1, 2, -5, 1, 2, -5, Dark, 1);
                break;

            case "bat":
                c.Rod(new(0, 0, 0), new(0, 5, 0), Iron, 3);
                c.Ball(0f, 8f, 0f, 3.2f, 3.2f, 2.8f, static (_, y, _) => (Violet, y > 9 ? 3 : 2));
                c.Pair(new(2, 11, 0), new(3, 13, 0), Violet, 2);
                for (int k = 0; k <= 7; k++)
                {
                    int top = 10 + (k < 4 ? k : 7 - k) , low = 6 + (k % 3 == 1 ? 2 : k % 3 == 2 ? 1 : 0) + k / 3;
                    foreach (int side in new[] { -1, 1 })
                        c.Box(side * (3 + k), low, 0, side * (3 + k), top, 0, Violet, k % 3 == 0 ? 1 : 2);
                }
                c.Box(-2, 8, -3, -1, 9, -3, Gold, 5);
                c.Box(1, 8, -3, 2, 9, -3, Gold, 5);
                c.Put(-1, 6, -3, White, 5);
                c.Put(1, 6, -3, White, 5);
                break;

            case "cloud":
                (int, int) Soft(int x, int y, int z) => (Cloud, y < 2 ? 3 : y > 5 ? 5 : 4);
                c.Ball(-4f, 3f, 0f, 3.2f, Soft);
                c.Ball(4f, 3f, 0f, 3.2f, Soft);
                c.Ball(0f, 4.6f, 0f, 4.8f, Soft);
                c.Ball(0f, 9f, 0f, 6.6f, 0.9f, 6f, static (x, _, z) => (Gold, (x + z) % 3 == 0 ? 3 : 4));
                c.Ball(0f, 10.6f, 0f, 3.5f, 2.6f, 3.3f, static (x, y, z) => y < 11 ? (Red, 3) : (Gold, (x + z) % 3 == 0 ? 4 : 5));
                Eyes(c, 2, 4, -5);
                c.Put(-3, 3, -4, Pink, 4);
                c.Put(3, 3, -4, Pink, 4);
                c.Put(0, 3, -5, Dark, 1);
                break;
        }
        return c;
    }

    /// <summary>Something round and flat that looks back.</summary>
    private static void Disc(Carver c, float cx, float cy, float r, Func<int, int, float, (int Dye, int Tone)> paint)
    {
        for (int y = (int)(cy - r); y <= cy + r; y++)
        {
            for (int x = (int)(cx - r); x <= cx + r; x++)
            {
                float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d > r)
                    continue;
                (int dye, int tone) = paint(x, y, d);
                c.Put(x, y, -1, dye, tone);
                c.Put(x, y, 0, dye, Math.Max(0, tone - 1));
            }
        }
    }

    private static void Spike(Carver c, int x, int z, int tall, float r, int dye)
    {
        for (int y = 0; y <= tall; y++)
        {
            float now = y > tall - 4 ? r * (tall - y) / 4f : r;
            c.Ball(x, y, z, MathF.Max(0.6f, now), 0.6f, MathF.Max(0.6f, now), (i, j, _) => (dye, j > tall - 3 ? 5 : i < x ? 4 : i > x ? 2 : 3));
        }
    }

    // ------------------------------------------------------------------ the pieces of the workshop
    /// <summary>A piece on its own, as it comes out of the drawer.</summary>
    public static VoxelModel Piece(string name)
    {
        var c = new Carver(48, 40, 48, 14);
        switch (name)
        {
            case "motor":
                c.Hull(-6, 5, static _ => (5.4f, 5.4f, 0f), static (x, y, z) => (Iron, z % 3 == 0 ? 1 : x + y > 3 ? 4 : 3));
                for (int k = 0; k < 6; k++)
                {
                    (float s, float cos) = MathF.SinCos(k * MathF.Tau / 6f);
                    c.Ball(s * 6.2f, cos * 6.2f, -1f, 1.6f, static (_, _, _) => (Orange, 4));
                }
                c.Box(-9, -1, -8, 9, 0, -8, static (x, _, _) => Math.Abs(x) > 7 ? (Red, 4) : (Blond, 4));
                c.Ball(0f, 0f, -8f, 1.8f, static (_, _, _) => (Gold, 5));
                break;
            case "wings":
                c.Hull(-9, 9, static _ => (4.2f, 4.2f, 0f), static (x, y, z) => Math.Abs(z) == 9 ? (Blond, x * x + y * y < 5 ? 2 : 4) : (Red, (x + y & 3) == 0 ? 2 : 3));
                c.Box(-10, -5, -7, -2, -4, 7, static (x, _, z) => (Red, z == -7 || z == 7 ? 5 : (x & 3) == 0 ? 3 : 4));
                break;
            case "wheels":
                for (int z = -2; z <= 1; z++)
                    c.Ball(0f, 0f, z, 8.4f, 8.4f, 0.6f, static (x, y, _) => MathF.Sqrt(x * x + y * y) is var d && d < 2.2f ? (Gold, 4) : d > 5.6f ? (Green, (x * 3 + y * 5 & 7) == 0 ? 5 : 3) : x == 0 || y == 0 ? (Wood, 3) : (Blond, 4));
                break;
            case "frame":
                foreach ((int y, bool turned) in new[] { (-4, false), (-1, true), (2, false) })
                {
                    for (int k = -1; k <= 1; k++)
                    {
                        if (turned)
                            c.Box(-9, y, k * 5 - 1, 9, y + 1, k * 5 + 1, static (x, _, _) => (Wood, Math.Abs(x) == 9 ? 5 : x % 5 == 0 ? 3 : 4));
                        else
                            c.Box(k * 5 - 1, y, -9, k * 5 + 1, y + 1, 9, static (_, _, z) => (Blond, Math.Abs(z) == 9 ? 5 : z % 5 == 0 ? 3 : 4));
                    }
                }
                break;
            default:
                // a shell that has kept all the wind of the beach
                for (int k = 0; k < 26; k++)
                {
                    float t = k / 25f, a = t * 11f, r = 5.6f * (1f - t) + 0.9f;
                    int dye = k / 2 % 2 == 0 ? Pink : Cream;
                    c.Ball(-5f + t * 13f, MathF.Cos(a) * 1.4f * (1f - t), MathF.Sin(a) * 1.4f * (1f - t), r * 0.5f, r, r, (_, y, _) => (dye, y > 1 ? 5 : y < -2 ? 3 : 4));
                }
                c.Ball(-6f, -1f, -4f, 2f, 3f, 2f, static (_, _, _) => (Red, 2));
                break;
        }
        return new VoxelModel { Body = c.Finish().ToArray() };
    }
}
