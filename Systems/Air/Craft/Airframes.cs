using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;
using static ValleyBuddies.Systems.Air.Engine.Dyes;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>
/// The planes, carved cube by cube. All of them have two seats, one beside the other, because nobody should fly alone. Each one is
/// painted with two colors.
/// </summary>
internal static class Airframes
{
    /// <summary>The planes as they are carved, without any paint, and the ones that are painted already.</summary>
    private static readonly Dictionary<string, VoxelModel> Bare = new(StringComparer.Ordinal);
    private static readonly Dictionary<(string, Paint), VoxelModel> Made = new();

    /// <summary>A plane painted and dressed like this.</summary>
    public static VoxelModel Of(string plane, Paint paint)
    {
        lock (Made)
        {
            if (Made.TryGetValue((plane, paint), out VoxelModel? model))
                return model;
            if (!Bare.TryGetValue(plane, out VoxelModel? bare))
                Bare[plane] = bare = Carve(plane, Livery.Body, Livery.Detail);
            if (Made.Count > 60)
                Made.Clear();
            return Made[(plane, paint)] = Livery.Dress(bare, paint, false);
        }
    }

    public static void Forget()
    {
        lock (Made)
        {
            Made.Clear();
            Bare.Clear();
        }
    }

    private static VoxelModel Carve(string plane, int main, int trim) => plane switch
    {
        "ladybug" => Ladybug(main, trim),
        "swallow" => Swallow(main, trim),
        "manta" => Manta(main, trim),
        "whale" => Whale(main, trim),
        "star" => Star(main, trim),
        _ => Stork(main, trim)
    };

    // ------------------------------------------------------------------ what they share
    /// <summary>Where the two of them sit, on the seats of a cabin whose floor is there.</summary>
    private static (Vector3 Left, Vector3 Right) Seats(float floor, float z) => (new(-7.2f, floor, z), new(7.2f, floor, z));

    private static float Ease(float from, float to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return from + (to - from) * t * t * (3f - 2f * t);
    }

    /// <summary>Two wooden blades with their tips painted, and the axle where they are nailed.</summary>
    private static VoxelModel.Cube[] Propeller(int length, int tip, int hub = Gold)
    {
        Carver c = new();
        for (int k = -length; k <= length; k++)
        {
            int half = Math.Abs(k) < 3 || Math.Abs(k) > length - 1 ? 0 : 1;
            for (int j = -half; j <= half; j++)
                c.Put(k, j, 0, Math.Abs(k) > length - 4 ? tip : Blond, Math.Abs(k) > length - 4 ? 4 : 3 + ((k + j) % 3 == 0 ? 1 : 0));
        }
        c.Ball(0f, 0f, 0.5f, 2.4f, (_, _, _) => (hub, 4));
        return c.Finish();
    }

    /// <summary>A wheel on each side, with its legs.</summary>
    private static void Wheels(Carver c, int from, int x, int y, int z, float r, int legs, int hub)
    {
        c.Pair(new(from, -5, z + 4), new(x - 1, y + 1, z), legs, 3);
        c.Pair(new(from, -5, z - 4), new(x - 1, y + 1, z), legs, 2);
        foreach (int side in new[] { -1, 1 })
        {
            for (int k = 0; k < 3; k++)
            {
                c.Ball(side * (x + k), y, z, 0.6f, r, r, (_, v, w) =>
                {
                    float d = MathF.Sqrt((v - y) * (v - y) + (w - z) * (w - z));
                    return d < 1.8f ? (hub, 4) : d > r - 1.6f ? (Iron, 1) : (Cream, 3);
                });
            }
        }
    }

    /// <summary>The hole of the cabin, its leather rim, the bench for two with its back and the windshield.</summary>
    /// <param name="half">Half of its width.</param>
    private static void Cabin(Carver c, int half, int z0, int z1, int floor, int top, int bench, int frame = Iron)
    {
        c.Cut(-half, floor, z0, half, top + 14, z1);
        c.Box(-half, floor - 1, z0, half, floor - 1, z1, Dark, 1);
        for (int z = z0 - 1; z <= z1 + 1; z++)
        {
            for (int x = -half - 1; x <= half + 1; x++)
            {
                if (Math.Abs(x) <= half && z >= z0 && z <= z1)
                    continue;
                for (int y = top + 3; y > top - 9; y--)
                {
                    if (!c.Is(x, y, z))
                        continue;
                    c.Put(x, y, z, Dark, 4);
                    break;
                }
            }
        }
        // the bench and its back, with its buttons
        c.Box(-half, floor, z0, half, floor + 2, z0 + 5, bench, 3);
        c.Box(-half, floor, z0, half, top + 2, z0 + 1, (x, y, _) => (bench, y == top + 2 ? 5 : (x + 40) % 6 == 0 && (y & 3) == 1 ? 1 : 3));
        // the windshield is low, so it does not hide the way
        for (int x = -half; x <= half; x++)
        {
            int tall = 6 - x * x / (half * half / 3 + 1);
            for (int y = 0; y < tall; y++)
                c.Put(x, top + y, z1 + 1 + y / 2, y == tall - 1 || Math.Abs(x) == half ? frame : Cloud, y == tall - 1 ? 4 : 3 + (x + y) % 3 / 2);
        }
    }

    /// <summary>Cloth on its ribs, with the tip of another color and a ring near it.</summary>
    private static Carver.Paint Cloth(int main, int trim, int span, float middle, float ring) => (x, _, z) =>
    {
        int side = Math.Abs(x);
        float dx = side - (span - 14), dz = z - middle, d = MathF.Sqrt(dx * dx + dz * dz);
        if (side > span - 4)
            return (trim, 4);
        if (d < ring * 0.45f)
            return (trim, 3);
        if (d < ring && d >= ring * 0.72f)
            return (trim, 4);
        return (main, side % 9 == 4 ? 2 : 3);
    };

    /// <summary>Two eyes that look ahead, with their spark.</summary>
    private static void Eyes(Carver c, float x, float y, float z, float r, int iris)
    {
        foreach (int side in new[] { -1, 1 })
        {
            float cx = side * x;
            c.Ball(cx, y, z, r, (i, j, k) =>
            {
                float dx = (i - cx) * side - r * 0.5f, dy = j - y, dz = k - z - r * 0.55f, d = dx * dx + dy * dy + dz * dz;
                return d < r * r * 0.2f ? (Night, 1) : d < r * r * 0.42f ? (iris, 3) : (White, dy > r * 0.4f ? 5 : 4);
            });
            c.Put((int)MathF.Round(cx + side * r * 0.75f), (int)MathF.Round(y + r * 0.45f), (int)MathF.Round(z + r * 0.7f), White, 5);
        }
    }

    /// <summary>A little heart, painted on something that looks to a side.</summary>
    private static bool IsHeart(float u, float v)
    {
        u = MathF.Abs(u);
        return v <= 0f ? u - v * -1f < 3.2f && u + -v < 3.4f : (u - 1.6f) * (u - 1.6f) + v * v < 3.4f;
    }

    // ------------------------------------------------------------------ the stork
    /// <summary>A biplane of cloth and pale wood, with the beak, the eyes and the long legs of the bird that brings good news.</summary>
    private static VoxelModel Stork(int main, int trim)
    {
        Carver c = new();
        c.Hull(-40, 22, static t => (t < 0.5f ? Ease(2.4f, 15.6f, t / 0.5f) : Ease(15.6f, 11f, (t - 0.72f) / 0.28f), t < 0.5f ? Ease(2.8f, 8.6f, t / 0.5f) : Ease(8.6f, 8f, (t - 0.72f) / 0.28f), Ease(5f, 1f, t / 0.5f)),
            (x, y, z) => y < -1 ? (Blond, (z + 60) % 7 == 0 ? 2 : 3 + (y & 1)) : y <= 1 ? (trim, 3) : (main, (z + 60) % 11 == 0 ? 2 : y > 6 ? 4 : 3));
        // the engine, and the beak that comes out of the middle of the propeller
        c.Ball(0f, 1f, 22f, 11.4f, 8.6f, 4.5f, (x, y, z) => (Iron, z > 24 ? 2 : (x + y) % 3 == 0 ? 2 : 3));
        c.Hull(27, 47, static t => (4.4f * (1f - t) + 0.7f, 3.8f * (1f - t) + 0.7f, 1f - t * 2.4f), static (_, y, z) => (Orange, z > 42 ? 1 : y > 1 ? 4 : y == -1 ? 1 : 3));
        Eyes(c, 10f, 7.4f, 18f, 3.6f, Blue);
        Cabin(c, 13, -12, 5, 1, 8, Red);

        // the wings, held by posts and crossed wires
        const int span = 48;
        c.Wing(span, 2, static t => (-1f - t * 1.5f, 13f - t * t * 5f, -4f + t * 3f), Cloth(main, trim, span, 5f, 6f), 9);
        c.Wing(span, 2, static t => (6f - t * 1.5f, 20f - t * t * 5f, 25f + t * 2f), Cloth(main, trim, span, 12f, 6f));
        foreach (int x in new[] { 17, 38 })
        {
            float low = -4f + x / 48f * 3f, up = 25f + x / 48f * 2f;
            c.Pair(new(x, low, 2), new(x, up, 8), Blond, 4);
            c.Pair(new(x, low, 11), new(x, up, 17), Blond, 4);
        }
        c.Pair(new(17, -3, 11), new(38, 26, 17), Iron, 4);
        c.Pair(new(17, 25, 17), new(38, -2, 11), Iron, 4);
        c.Pair(new(9, 8, 8), new(13, 25, 10), Blond, 4);

        // the tail, with a heart
        c.Wing(17, 2, static t => (-43f + t * 2f, -33f + t * 1f, 5f), (x, _, _) => (Math.Abs(x) > 13 ? trim : main, Math.Abs(x) % 6 == 3 ? 2 : 3));
        c.Box(0, 6, -44, 1, 24, -30, (_, y, z) => IsHeart(z + 37.5f, y - 16f) ? (White, 5) : (trim, z < -42 || y > 22 ? 4 : 3));
        c.Cut(0, 18, -33, 1, 24, -30);
        c.Cut(0, 21, -36, 1, 24, -34);

        // long legs, red as they should be
        Wheels(c, 8, 13, -21, 8, 5f, Red, Gold);
        c.Rod(new(-12, -21, 8), new(12, -21, 8), Iron, 3);
        c.Rod(new(0, 2, -36), new(0, -5, -41), Iron, 2);
        (Vector3 left, Vector3 right) = Seats(4f, -8f);
        return new VoxelModel
        {
            Body = c.Finish(), Blades = Propeller(17, trim), Hubs = new[] { new Vector3(0f, 1f, 27f) }, Seat = left, Second = right, Legs = 26f,
            Tips = new[] { new Vector3(-span, -1f, 2f), new Vector3(span, -1f, 2f) }, Lamps = new[] { new Vector3(-10f, -3f, 24f), new Vector3(10f, -3f, 24f) }
        }.Lit(11f);
    }

    // ------------------------------------------------------------------ the ladybug
    /// <summary>Round, slow and stubborn. It opens its shell to fly, and under it are the thinnest wings.</summary>
    private static VoxelModel Ladybug(int main, int trim)
    {
        Carver c = new();
        (int Dye, int Tone) Spots(float u, float v, int tone)
        {
            foreach ((float su, float sv, float r) in new[] { (9f, 6f, 3.6f), (4f, -8f, 3.2f), (13f, -9f, 3.4f), (15f, 3f, 2.6f), (7f, -19f, 3f), (17f, -18f, 2.6f) })
            {
                float a = MathF.Abs(u) - su, b = v - sv;
                if (a * a + b * b < r * r)
                    return (trim, 1);
            }
            return (main, tone);
        }
        c.Ball(0f, 0f, -4f, 18.5f, 12f, 25f, (x, y, z) => y < -4 ? (Iron, (z + 60) % 6 == 0 ? 0 : 1) : y < -2 ? (Dark, 3) : Math.Abs(x) < 1 && z < -6 ? (trim, 1) : Spots(x, z, y > 8 ? 4 : 3));
        // the head, with its cheeks, its eyes and two feelers that shine
        c.Ball(0f, 1f, 20f, 13f, 9.6f, 9.5f, (x, y, _) => Math.Abs(x) > 8 && y is > -3 and < 3 ? (Pink, 3) : (Iron, y > 6 ? 2 : 1));
        Eyes(c, 7.2f, 4f, 25.5f, 3.8f, Green);
        c.Pair(new(4, 10, 21), new(7, 18, 25), Iron, 2);
        c.Pair(new(7, 18, 25), new(12, 20, 28), Iron, 2);
        c.Ball(12.5f, 20.5f, 28.5f, 2f, static (_, _, _) => (Gold, 5));
        c.Ball(-12.5f, 20.5f, 28.5f, 2f, static (_, _, _) => (Gold, 5));
        Cabin(c, 13, -14, 4, 0, 9, Cream);

        // the shell, open like two hands
        for (int side = -1; side <= 1; side += 2)
        {
            for (int k = 0; k <= 30; k++)
            {
                float t = k / 30f, out_ = 16f + MathF.Sin(t * 1.5f) * 25f, up = 5f + (1f - MathF.Cos(t * 1.45f)) * 23f, half = 18f * MathF.Sqrt(MathF.Max(0f, 1f - (t - 0.35f) * (t - 0.35f) / 0.46f));
                for (int z = (int)(-8f - half); z <= -8f + half; z++)
                {
                    (int dye, int tone) = Spots(4f + t * 15f, z + 6f, t > 0.75f ? 4 : 3);
                    bool rim = z <= -8f - half + 1.2f || z >= -8f + half - 1.2f || k == 30;
                    for (int thick = 0; thick < 3; thick++)
                        c.Put((int)MathF.Round(side * out_), (int)MathF.Round(up) - thick, z, thick == 2 ? Dark : rim ? trim : dye, thick == 2 ? 2 : rim ? 2 : tone);
                }
            }
        }
        // the wings of underneath, with their veins
        const int span = 50;
        c.Wing(span, 1, static t => (-14f - t * 3f + t * t * 8f, 9f + t * 2f - t * t * t * 16f, 1f + t * 5f), static (x, _, z) => (Cloud, (Math.Abs(x) * 2 + z + 60) % 13 == 0 || Math.Abs(x) % 11 == 0 ? 1 : 4), 15);
        // two little engines, one on each wing
        foreach (int side in new[] { -1, 1 })
            c.Ball(side * 30f, 5f, 8f, 4.2f, 4.2f, 7f, (_, y, z) => z > 12 ? (Gold, 4) : y > 6 ? (main, 4) : (Iron, 2));

        Wheels(c, 9, 12, -16, 4, 4.6f, Iron, Gold);
        c.Ball(0f, -13f, -24f, 1.6f, 2.6f, 2.6f, static (_, _, _) => (Iron, 1));
        c.Rod(new(0, -7, -22), new(0, -12, -24), Iron, 2);
        (Vector3 left, Vector3 right) = Seats(4f, -10f);
        return new VoxelModel
        {
            Body = c.Finish(), Blades = Propeller(11, Gold), Hubs = new[] { new Vector3(-30f, 5f, 16f), new Vector3(30f, 5f, 16f) }, Seat = left, Second = right, Legs = 20.6f,
            Tips = new[] { new Vector3(-span, 5f, -8f), new Vector3(span, 5f, -8f) }, Lamps = new[] { new Vector3(-12.5f, 20.5f, 28.5f), new Vector3(12.5f, 20.5f, 28.5f) }
        }.Lit(11f);
    }

    // ------------------------------------------------------------------ the swallow
    /// <summary>Thin, fast and elegant, with its wings like a new moon and its tail in two.</summary>
    private static VoxelModel Swallow(int main, int trim)
    {
        Carver c = new();
        c.Hull(-42, 34, static t => (t < 0.52f ? Ease(1.8f, 15f, t / 0.52f) : Ease(15f, 1.6f, (t - 0.66f) / 0.36f), t < 0.52f ? Ease(2f, 8f, t / 0.52f) : Ease(8f, 1.8f, (t - 0.64f) / 0.38f), Ease(4f, 1f, t / 0.5f)),
            (x, y, z) =>
            {
                if (z > 16 && y < 2)
                    return (Clay, y < -3 ? 4 : 3);                         // its throat is the color of brick
                if (y < 0)
                    return (trim, y < -4 ? 5 : 4);
                return (main, y > 6 ? 4 : (x * 3 + z * 5 & 15) == 0 ? 4 : 3);
            });
        Eyes(c, 7.6f, 5f, 23f, 2.6f, Dark);
        c.Hull(33, 41, static t => (2.4f * (1f - t) + 0.5f, 1.8f * (1f - t) + 0.5f, 0.6f), static (_, _, _) => (Gold, 4));
        Cabin(c, 12, -13, 3, 1, 8, Dark);

        // like a scythe: narrow, long and thrown back
        const int span = 56;
        (float Back, float Front, float Up) Shape(float t) => (-9f - t * t * 27f + MathF.Max(0f, t - 0.8f) * 12f, 14f - MathF.Pow(t, 1.7f) * 42f, 3f + MathF.Sin(t * 2.6f) * 6f);
        c.Wing(span, 2, Shape, (x, y, z) =>
        {
            float t = Math.Abs(x) / (float)span;
            (float back, float front, _) = Shape(t);
            bool feather = z < back + (front - back) * 0.45f;
            return feather ? (main, (Math.Abs(x) + (int)(z * 0.5f)) % 5 == 0 ? 1 : 2) : z > front - 2f ? (trim, 4) : (main, 3);
        }, 10);
        // the tail of the good luck
        for (int side = -1; side <= 1; side += 2)
        {
            for (int k = 0; k <= 22; k++)
            {
                float t = k / 22f, x = side * (2f + t * t * 15f), z = -38f - t * 21f, half = 4.4f * (1f - t * 0.8f);
                for (int i = (int)MathF.Round(x - half); i <= x + half; i++)
                {
                    c.Put(i, 5, (int)MathF.Round(z), main, Math.Abs(i - x) < 0.8f ? 4 : 2);
                    c.Put(i, 4, (int)MathF.Round(z), trim, 3);
                }
            }
        }
        c.Box(0, 6, -42, 0, 15, -33, (_, y, z) => (main, y > 13 ? 4 : 3));
        c.Cut(0, 11, -35, 0, 15, -33);
        Wheels(c, 7, 11, -15, 8, 4.2f, Iron, trim);
        c.Rod(new(0, 2, -36), new(0, -4, -39), Iron, 2);
        (Vector3 left, Vector3 right) = Seats(3f, -9f);
        return new VoxelModel
        {
            Body = c.Finish(), Blades = Propeller(16, Gold), Hubs = new[] { new Vector3(0f, 0.6f, 37f) }, Seat = left, Second = right, Legs = 19.2f,
            Tips = new[] { new Vector3(-span, 4f, -34f), new Vector3(span, 4f, -34f) }, Lamps = new[] { new Vector3(-span + 2f, 4f, -30f), new Vector3(span - 2f, 4f, -30f) }
        }.Lit(11f);
    }

    // ------------------------------------------------------------------ the manta
    /// <summary>A single wing that thinks it is a fish. It has no engine: the air carries it, and it is heard as one hears a shell.</summary>
    private static VoxelModel Manta(int main, int trim)
    {
        Carver c = new();
        const int span = 58;
        (float Back, float Front) Edge(float t) => (-24f + MathF.Sin(t * 1.9f) * 19f - t * t * 6f, 24f - t * 14f - MathF.Pow(t, 3f) * 21f);
        float Curve(float t) => MathF.Sin(t * 3.4f) * 5f - t * 2f;
        for (int x = -span; x <= span; x++)
        {
            float t = Math.Abs(x) / (float)span;
            (float back, float front) = Edge(t);
            for (int z = (int)MathF.Round(back); z <= front; z++)
            {
                float along = Math.Clamp((z - back) / MathF.Max(1f, front - back), 0f, 1f), fat = MathF.Sin(along * MathF.PI) * (1f - t) * 8f + 1f;
                float up = Curve(t);
                for (int y = (int)MathF.Round(up - fat * 0.7f); y <= up + fat; y++)
                {
                    bool top = y > up;
                    if (!top)
                    {
                        c.Put(x, y, z, White, Math.Abs(x) is > 7 and < 16 && z % 5 == 0 && z is > -8 and < 12 ? 2 : 4);
                        continue;
                    }
                    float a = Math.Abs(x) - 21f, b = z - 1f, d = a * a + b * b * 0.7f;
                    int spot = d < 26f ? 1 : (Math.Abs(x) * 7 + (z + 60) * 13) % 47 < 2 && t > 0.2f ? 2 : 0;
                    bool rim = z >= front - 1.4f || z <= back + 1f;
                    c.Put(x, y, z, spot > 0 || rim ? trim : main, spot == 2 ? 4 : spot == 1 ? 4 : rim ? 3 : y > up + fat - 1.5f && t < 0.5f ? 4 : 3);
                }
            }
        }
        // the two curls beside its mouth
        c.Pair(new(8, 1, 22), new(10, 1, 31), main, 3, 3);
        c.Pair(new(10, 1, 31), new(6, 0, 36), main, 4, 2);
        Eyes(c, 13.5f, 3f, 20f, 2.6f, Gold);
        c.Box(-14, 1, -16, 14, 7, 6, (x, y, z) => (main, y > 5 ? 4 : 3));
        Cabin(c, 13, -15, 4, 2, 7, White, Gold);
        for (int k = 0; k <= 36; k++)
        {
            float t = k / 36f;
            int z = -22 - k, y = (int)MathF.Round(MathF.Sin(t * 5f) * 1.8f);
            c.Put(0, y, z, main, 2);
            if (t < 0.6f)
            {
                c.Put(1, y, z, main, 3);
                c.Put(-1, y, z, main, 3);
            }
        }
        c.Box(0, 2, -34, 0, 9, -27, (_, y, _) => (trim, y > 7 ? 5 : 3));
        // it lands on two skids, like a sled
        foreach (int side in new[] { -1, 1 })
        {
            c.Rod(new(side * 12, -10, -14), new(side * 12, -10, 14), Blond, 4, 2);
            c.Rod(new(side * 12, -10, 14), new(side * 12, -7, 18), Blond, 4, 2);
            c.Rod(new(side * 12, -9, -8), new(side * 9, -2, -8), Gold, 3);
            c.Rod(new(side * 12, -9, 8), new(side * 9, -2, 8), Gold, 3);
        }
        (Vector3 left, Vector3 right) = Seats(4f, -11f);
        return new VoxelModel
        {
            Body = c.Finish(), Seat = left, Second = right, Legs = 10.5f,
            Tips = new[] { new Vector3(-span, -4f, -16f), new Vector3(span, -4f, -16f) }, Lamps = new[] { new Vector3(-21f, 6f, 1f), new Vector3(21f, 6f, 1f) }
        }.Lit(11f);
    }

    // ------------------------------------------------------------------ the whale
    /// <summary>A whale of cloth full of warm air, and a little boat that hangs from it. It is in no hurry at all.</summary>
    private static VoxelModel Whale(int main, int trim)
    {
        Carver c = new();
        c.Hull(-46, 50, static t => (t < 0.55f ? Ease(2.6f, 25f, t / 0.55f) : Ease(25f, 11f, (t - 0.7f) / 0.32f), t < 0.55f ? Ease(2.4f, 18f, t / 0.55f) : Ease(18f, 9f, (t - 0.7f) / 0.32f), t < 0.5f ? Ease(30f, 25f, t / 0.5f) : 25f),
            (x, y, z) =>
            {
                float belly = 21f - MathF.Max(0f, z - 10f) * 0.05f;
                if (y < belly)
                    return (trim, (x + 60) % 4 == 0 && z > -14 ? 2 : 4);
                if (y < belly + 1f && z > 18)
                    return (Night, 2);                                    // its smile
                return (main, (z + 60) % 12 == 0 ? 2 : y > 36 ? 4 : 3);
            });
        Eyes(c, 20f, 25f, 30f, 3f, Blue);
        // the tail, its fins and the little cloud that it breathes
        for (int side = -1; side <= 1; side += 2)
        {
            for (int k = 0; k <= 22; k++)
            {
                float t = k / 22f, half = 6.5f * MathF.Sin(MathF.Min(1f, t * 1.2f + 0.25f) * 2.6f) + 1f;
                for (int z = (int)(-49f - t * 6f - half * 0.6f); z <= -49f - t * 6f + half; z++)
                {
                    int x = (int)MathF.Round(side * (1f + t * 23f)), y = (int)MathF.Round(31f + t * t * 5f);
                    c.Put(x, y, z, main, t > 0.85f ? 4 : 3);
                    c.Put(x, y - 1, z, trim, 3);
                }
            }
            for (int k = 0; k <= 18; k++)
            {
                float t = k / 18f, half = 5f * (1f - t * 0.7f);
                for (int z = (int)(12f - t * 12f - half); z <= 12f - t * 12f + half; z++)
                {
                    c.Put((int)MathF.Round(side * (22f + t * 16f)), (int)MathF.Round(16f - t * 6f), z, main, 3);
                    c.Put((int)MathF.Round(side * (22f + t * 16f)), (int)MathF.Round(15f - t * 6f), z, trim, 3);
                }
            }
        }
        // the boat
        c.Hull(-34, 14, static t => (t < 0.3f ? Ease(11.6f, 16f, t / 0.3f) : Ease(16f, 1.2f, (t - 0.6f) / 0.42f), 7f + MathF.Max(0f, t - 0.75f) * 8f, -21f + MathF.Max(0f, t - 0.75f) * 7f),
            static (_, y, z) => y > -18 ? (Blond, 4) : (Wood, y % 3 == 0 ? 2 : (z + 60) % 13 == 0 ? 2 : 3));
        c.Cut(-13, -24, -31, 13, -12, -2);
        c.Box(-13, -25, -31, 13, -25, -2, Dark, 2);
        c.Box(-13, -24, -27, 13, -21, -22, Red, 3);
        c.Box(-13, -24, -28, 13, -15, -28, static (x, y, _) => (Red, y == -15 ? 5 : (x + 60) % 6 == 0 ? 2 : 3));
        foreach ((int x, int z, int up) in new[] { (15, -26, 14), (15, -6, 10), (7, 9, 9) })
            c.Pair(new(x, -16, z), new(Math.Min(x, 13), up, z + 6), Gold, 3);
        foreach (int z in new[] { -34, 15 })
        {
            c.Rod(new(0, -16, z), new(0, -8, z), Iron, 2);
            c.Box(-2, -11, z - 2, 2, -7, z + 2, static (_, y, _) => y is -11 or -7 ? (Iron, 2) : (Fire, 5));
        }
        c.Rod(new(0, -21, -34), new(0, -21, -38), Iron, 3, 2);
        (Vector3 left, Vector3 right) = Seats(-21f, -23f);
        return new VoxelModel
        {
            Body = c.Finish(), Blades = Propeller(9, Gold), Hubs = new[] { new Vector3(0f, -21f, -39f) }, Seat = left, Second = right, Legs = 29f,
            Tips = new[] { new Vector3(-24f, 36f, -55f), new Vector3(24f, 36f, -55f) }, Lamps = new[] { new Vector3(0f, -9f, 15f), new Vector3(0f, -9f, -34f) }
        }.Lit(24f);                                     // two lanterns for a whole boat
    }

    // ------------------------------------------------------------------ the star
    /// <summary>A star that fell on somebody's field, with a bench for two and more hurry than anything else in the sky.</summary>
    private static VoxelModel Star(int main, int trim)
    {
        Carver c = new();
        c.Hull(-30, 40, static t => (t < 0.35f ? Ease(9f, 15.4f, t / 0.35f) : Ease(15.4f, 1f, (t - 0.55f) / 0.46f), t < 0.35f ? Ease(6.4f, 8.4f, t / 0.35f) : Ease(8.4f, 1f, (t - 0.55f) / 0.46f), 1f),
            (x, y, z) => y is 0 or 1 ? (trim, 4) : z > 30 ? (trim, 3) : (main, y > 6 ? 5 : y < -4 ? 2 : (z + 60) % 14 == 0 ? 2 : 4));
        Cabin(c, 13, -13, 4, 1, 8, Night, Gold);

        // short wings, like the points of a star
        const int span = 40;
        c.Wing(span, 3, static t => (-20f - t * 9f, 12f - t * 38f, 0f + t * 2f), (x, _, z) =>
        {
            float t = Math.Abs(x) / 40f, front = 12f - t * 38f;
            return z > front - 3f || Math.Abs(x) > 37 ? (trim, 4) : (Math.Abs(x) - 24f) * (Math.Abs(x) - 24f) + (z + 16f) * (z + 16f) < 22f ? (trim, 5) : (main, Math.Abs(x) % 8 == 0 ? 3 : 4);
        }, 10);
        // the engines, one on each side of the back
        foreach (int side in new[] { -1, 1 })
        {
            c.Ball(side * 15f, 5f, -20f, 5f, 5f, 12f, static (_, y, z) => z < -28 ? (Fire, 2) : (Iron, y > 7 ? 5 : z % 6 == 0 ? 2 : 4));
            c.Ball(side * 15f, 5f, -31f, 4f, 4f, 2.2f, static (_, _, _) => (Fire, 4));
        }
        // the star of the tail, that is what everybody sees when it goes past
        for (int y = -16; y <= 16; y++)
        {
            for (int x = -16; x <= 16; x++)
            {
                float a = MathF.Atan2(x, y), d = MathF.Sqrt(x * x + y * y), wave = MathF.Abs((a / MathF.Tau * 5f + 10.5f) % 1f - 0.5f) * 2f, r = 6.6f + wave * 8.6f;
                if (d > r)
                    continue;
                for (int z = -36; z <= -33; z++)
                    c.Put(x, y + 1, z, d > r - 1.8f ? Orange : trim, d > r - 1.8f ? 3 : d < 4f ? 5 : 4);
            }
        }
        // it smiles at whoever comes behind
        foreach (int side in new[] { -1, 1 })
        {
            c.Box(side * 3, 2, -37, side * 3, 3, -37, Night, 1);
            c.Put(side, -1, -37, Night, 1);
        }
        c.Put(0, -1, -37, Night, 1);
        Wheels(c, 8, 11, -14, 2, 4.2f, Gold, White);
        c.Rod(new(0, -4, -24), new(0, -13, -27), Gold, 3);
        (Vector3 left, Vector3 right) = Seats(4f, -9f);
        return new VoxelModel
        {
            Body = c.Finish(), Seat = left, Second = right, Legs = 18.2f,
            Tips = new[] { new Vector3(-15f, 5f, -33f), new Vector3(15f, 5f, -33f) }, Lamps = new[] { new Vector3(0f, 1f, 40f), new Vector3(0f, 1f, -37f) }
        }.Lit(20f);                                     // a star has more light than anyone
    }
}
