using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>A dot with a body: a little cube of a plane, or a pixel of whoever sits in it.</summary>
/// <param name="Edge">It gets a dark outline against whatever is behind.</param>
/// <param name="Ball">It is a round puff of cloud, and its color is only how much light it gets, from 0 to 255: the rest comes from the clouds of that hour.</param>
/// <param name="Lit">How much light the lamps give it at night, from 0 to 255.</param>
internal readonly record struct Dot(float X, float Y, float Z, float Side, uint Color, bool Edge, bool Ball = false, byte Lit = Dot.Dim, byte Veil = 0)
{
    /// <summary>With no lamp near, planes and people are still seen a little better than the ground.</summary>
    public const byte Dim = 40;
}

/// <summary>Where a vehicle is and how it is tilted. X and Y are tiles of the sky; Z is its height.</summary>
/// <param name="Pitch">Nose up is positive.</param>
/// <param name="Roll">Right wing down is positive.</param>
internal readonly record struct Pose(Vector3 At, float Heading, float Pitch, float Roll)
{
    /// <summary>Towards its right, its roof and its nose.</summary>
    public (Vector3 Side, Vector3 Up, Vector3 Ahead) Axes
    {
        get
        {
            (float sh, float ch) = MathF.SinCos(Heading);
            (float sp, float cp) = MathF.SinCos(Pitch);
            (float sr, float cr) = MathF.SinCos(Roll);
            Vector3 flatAhead = new(sh, -ch, 0f), flatSide = new(ch, sh, 0f), flatUp = Vector3.UnitZ;
            Vector3 ahead = flatAhead * cp + flatUp * sp, up = flatUp * cp - flatAhead * sp;
            return (flatSide * cr - up * sr, up * cr + flatSide * sr, ahead);
        }
    }

    /// <summary>A point of the vehicle, in the sky.</summary>
    public Vector3 On(Vector3 local, float scale = 1f)
    {
        (Vector3 side, Vector3 up, Vector3 ahead) = Axes;
        return At + (side * local.X + up * local.Y + ahead * local.Z) * (scale / Island.T);
    }
}

/// <summary>
/// Puts the little cubes of a vehicle in the image. The light always comes from above and from the left of whoever looks, as in
/// the whole game.
/// </summary>
internal static class Swarm
{
    /// <summary>The lens as three axes: with them each cube costs nine multiplications. What goes down is as long as the lens stretches it.</summary>
    private readonly record struct Eye(Vector3 Side, Vector3 Down, Vector3 Deep);

    private static Eye Of(in Lens l) => new(
        new Vector3(l.SideX, l.SideY, 0f),
        new Vector3(-l.AheadX * l.SinPitch, -l.AheadY * l.SinPitch, -l.CosPitch) * l.Stretch,
        new Vector3(l.AheadX * l.CosPitch, l.AheadY * l.CosPitch, -l.SinPitch));

    /// <param name="spin">How far the propellers have turned.</param>
    /// <param name="ghost">A memory: the same shape in the pale blue of the clouds.</param>
    /// <param name="near">Closer than this to whoever looks, it comes apart, so nobody covers the way.</param>
    /// <param name="far">From farther than this it is not seen: a plane is lost in the sky long before a great house is.</param>
    /// <param name="around">The light of the lamps of the place where it is.</param>
    /// <returns>How far it is; zero when it is not seen.</returns>
    public static float Add(VoxelModel model, in Pose pose, in Lens lens, float spin, List<Dot> dots, float scale = 1f, bool ghost = false, float near = 0f, float far = 130f, byte around = Dot.Dim)
    {
        (Vector3 side, Vector3 up, Vector3 ahead) = pose.Axes;
        Eye eye = Of(lens);
        var eyeAt = new Vector3(lens.X, lens.Y, lens.High);
        Vector3 from = pose.At - eyeAt;
        float deep = Vector3.Dot(from, eye.Deep), size = scale / Island.T, seem = deep / lens.Nearer;
        if (deep < MathF.Max(1.5f, near - 3f) || seem > far)
            return 0f;
        int veil = ghost ? 8 : near <= 0f ? 0 : (int)Math.Clamp((near - deep) / 3f * 16f, 0f, 16f);

        Span<int> shift = stackalloc int[27];
        Vector3 light = Vector3.Normalize(eye.Side * -0.42f - eye.Down * (0.84f / lens.Stretch) - eye.Deep * 0.36f), seen = Vector3.Normalize(from);
        for (int k = 0; k < 27; k++)
        {
            Vector3 n = side * (k % 3 - 1) + up * (k / 3 % 3 - 1) + ahead * (k / 9 - 1);
            if (n.LengthSquared() < 0.1f)
            {
                shift[k] = 0;
                continue;
            }
            n.Normalize();
            float lit = Vector3.Dot(n, light);
            shift[k] = Vector3.Dot(n, seen) > 0.5f ? 99 : lit > 0.72f ? 1 : lit > -0.05f ? 0 : lit > -0.55f ? -1 : -2;
        }

        int step = seem > 150f ? 7 : seem > 60f ? 2 : 1;            // from far away one of every two, and fatter; and from the horizon, only some
        Span<float> axes = stackalloc float[9];
        Basis(side * size, up * size, ahead * size, eye, axes);
        Put(model.Body, new Vector3(Vector3.Dot(from, eye.Side), Vector3.Dot(from, eye.Down), deep), axes, lens, shift, step, scale, dots, ghost, veil, around);
        foreach (Vector3 axle in model.Blades.Length > 0 ? model.Hubs : Array.Empty<Vector3>())
        {
            Vector3 hub = pose.On(axle, scale) - eyeAt;
            var there = new Vector3(Vector3.Dot(hub, eye.Side), Vector3.Dot(hub, eye.Down), Vector3.Dot(hub, eye.Deep));
            for (int k = 0; k < 2; k++)           // twice: when they spin, the blades are seen double
            {
                (float s, float c) = MathF.SinCos(spin + k * 0.5f);
                Basis((side * c + up * s) * size, (up * c - side * s) * size, ahead * size, eye, axes);
                Put(model.Blades, there, axes, lens, shift, step + k, scale, dots, ghost, veil, around);
            }
        }
        return deep;
    }

    /// <summary>A flat drawing that faces whoever looks, planted on a point of the vehicle and tilted with it: whoever drives it.</summary>
    /// <param name="art">Its pixels, 16 to a row; only the first rows are used.</param>
    public static void Seat(uint[] art, int wide, int rows, Vector3 foot, float roll, in Lens lens, List<Dot> dots, float scale = 1f, byte around = Dot.Dim)
    {
        if (!lens.See(foot.X, foot.Y, foot.Z, out float u, out float v, out float z) || z < 1.6f || z > 60f * lens.Nearer)
            return;
        float texel = lens.Focal / z / Island.T * scale;
        Vector2 at = lens.Tilt(u, v);
        (float sin, float cos) = MathF.SinCos(roll);
        for (int j = 0; j < rows; j++)
        {
            for (int i = 0; i < wide; i++)
            {
                uint c = art[j * wide + i];
                if (c >> 24 < 128)
                    continue;
                float x = (i + 0.5f - wide / 2f) * texel, y = (j + 0.5f - rows) * texel;
                dots.Add(new Dot(at.X + x * cos - y * sin, at.Y + x * sin + y * cos, z, texel * 1.12f, c | Ink.Solid, false, Lit: around));
            }
        }
    }

    /// <summary>A rope between two points of the sky, that hangs a little.</summary>
    public static void Rope(Vector3 from, Vector3 to, uint light, uint dark, in Lens lens, List<Dot> dots)
    {
        float far = Vector3.Distance(from, to);
        int many = Math.Clamp((int)(far * Island.T * 0.7f), 4, 90);
        for (int k = 0; k <= many; k++)
        {
            float t = k / (float)many;
            Vector3 at = Vector3.Lerp(from, to, t) - new Vector3(0f, 0f, far * 0.14f * 4f * t * (1f - t));
            if (!lens.See(at.X, at.Y, at.Z, out float u, out float v, out float z) || z < 1.6f || z > 90f * lens.Nearer)
                continue;
            Vector2 spot = lens.Tilt(u, v);
            dots.Add(new Dot(spot.X, spot.Y, z, lens.Focal / z / Island.T * 1.9f, (k / 2 & 1) == 0 ? light : dark, true));
        }
    }

    private static void Basis(Vector3 x, Vector3 y, Vector3 z, in Eye eye, Span<float> k)
    {
        k[0] = Vector3.Dot(x, eye.Side);
        k[1] = Vector3.Dot(y, eye.Side);
        k[2] = Vector3.Dot(z, eye.Side);
        k[3] = Vector3.Dot(x, eye.Down);
        k[4] = Vector3.Dot(y, eye.Down);
        k[5] = Vector3.Dot(z, eye.Down);
        k[6] = Vector3.Dot(x, eye.Deep);
        k[7] = Vector3.Dot(y, eye.Deep);
        k[8] = Vector3.Dot(z, eye.Deep);
    }

    private static void Put(VoxelModel.Cube[] cubes, Vector3 at, Span<float> k, in Lens lens, Span<int> shift, int step, float scale, List<Dot> dots, bool ghost, int veil, byte around)
    {
        // a little fatter than they are: between two that only touch by a corner, whatever is behind would be seen
        float midX = lens.Wide / 2f, midY = lens.Tall / 2f, grow = scale / Island.T * (step == 1 ? 1.42f : step < 4 ? 2.2f : 4.4f);
        for (int n = 0; n < cubes.Length; n += step)
        {
            ref readonly VoxelModel.Cube c = ref cubes[n];
            int by = shift[c.Way];
            if (by == 99 || ghost && ((c.X * 5 + c.Y * 3 + c.Z * 11) & 15) < veil)
                continue;
            float z = at.Z + c.X * k[6] + c.Y * k[7] + c.Z * k[8];
            if (z < 1f)
                continue;
            float zoom = lens.Focal / z;
            float u = (at.X + c.X * k[0] + c.Y * k[1] + c.Z * k[2]) * zoom, v = (at.Y + c.X * k[3] + c.Y * k[4] + c.Z * k[5]) * zoom;
            uint color = ghost ? Dyes.Of(Dyes.Cloud, c.Tone + by) : Dyes.Of(c.Dye, c.Tone + by);
            dots.Add(new Dot(midX + u * lens.CosRoll - v * lens.SinRoll, midY + u * lens.SinRoll + v * lens.CosRoll, z, zoom * grow, color, !ghost && veil == 0, Lit: Math.Max(c.Glow, around), Veil: ghost ? (byte)0 : (byte)veil));
        }
    }
}
