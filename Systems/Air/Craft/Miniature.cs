using System;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>
/// Something carved in cubes, drawn as the game draws everything on its maps: from the south and from above, one dot for each
/// cube, with its dark outline.
/// </summary>
internal sealed class Miniature
{
    public readonly int Wide, Tall;

    /// <summary>The finished drawing. The middle of what was carved is at <see cref="Middle"/>.</summary>
    public readonly uint[] Page;

    public readonly Point Middle;

    private readonly float[] _near;

    /// <summary>The page with its lines. It is kept, because what moves is drawn many times in a second.</summary>
    private uint[]? _lined;

    public Miniature(int wide, int tall, Point middle)
    {
        (Wide, Tall, Middle) = (wide, tall, middle);
        Page = new uint[wide * tall];
        _near = new float[wide * tall];
    }

    public void Clear()
    {
        Array.Clear(Page);
        Array.Fill(_near, float.MinValue);
    }

    /// <param name="heading">Where it looks: 0 is north, and it grows to the east.</param>
    /// <param name="shift">Where its middle is, in cubes from the middle of the page: to the right, up and to the north.</param>
    /// <param name="spin">How far its propellers have turned.</param>
    public void Add(VoxelModel model, float heading, Vector3 shift = default, float spin = 0f, float scale = 1f, float pitch = 0f, float roll = 0f)
    {
        (Vector3 side, Vector3 up, Vector3 ahead) = new Pose(Vector3.Zero, heading, pitch, roll).Axes;
        Put(model.Body, side, up, ahead, shift, scale);
        if (model.Blades.Length == 0)
            return;
        (float s, float c) = MathF.SinCos(spin);
        foreach (Vector3 hub in model.Hubs)
        {
            Vector3 at = side * hub.X + up * hub.Y + ahead * hub.Z;
            Put(model.Blades, side * c + up * s, up * c - side * s, ahead, shift + new Vector3(at.X, at.Z, -at.Y) * scale, scale);
        }
    }

    // the map is seen as if the ground and the walls had the same height on the screen: up and north are both up
    private void Put(VoxelModel.Cube[] cubes, Vector3 side, Vector3 up, Vector3 ahead, Vector3 shift, float scale)
    {
        Span<int> tone = stackalloc int[27];
        Vector3 light = Vector3.Normalize(new Vector3(-0.42f, 0.5f, 0.84f)), eye = Vector3.Normalize(new Vector3(0f, 1f, 1f));
        for (int k = 0; k < 27; k++)
        {
            Vector3 n = side * (k % 3 - 1) + up * (k / 3 % 3 - 1) + ahead * (k / 9 - 1);
            if (n.LengthSquared() < 0.1f)
            {
                tone[k] = 0;
                continue;
            }
            n.Normalize();
            float lit = Vector3.Dot(n, light);
            tone[k] = Vector3.Dot(n, eye) < -0.4f ? 99 : lit > 0.72f ? 1 : lit > 0f ? 0 : lit > -0.55f ? -1 : -2;
        }
        bool plain = scale == 1f && MathF.Abs(side.X) > 0.999f && MathF.Abs(up.Z) > 0.999f;
        foreach (ref readonly VoxelModel.Cube cube in cubes.AsSpan())
        {
            int by = tone[cube.Way];
            if (by == 99)
                continue;
            Vector3 at = (side * cube.X + up * cube.Y + ahead * cube.Z) * scale;
            float x = at.X + shift.X + Middle.X, high = at.Z + shift.Y, south = at.Y - shift.Z, y = south - high + Middle.Y, near = high + south;
            uint color = Dyes.Of(cube.Dye, cube.Tone + by);
            int px = (int)MathF.Floor(x + 0.5f), py = (int)MathF.Floor(y + 0.5f);
            Dot(px, py, near, color);
            // the side that looks south is under the one that looks up; and what is turned leaves no holes
            Dot(px, py + 1, near - 0.5f, plain ? Dyes.Of(cube.Dye, cube.Tone + by - 1) : color);
            if (!plain)
                Dot(px + 1, py, near - 0.6f, color);
        }
    }

    private void Dot(int x, int y, float near, uint color)
    {
        if ((uint)x >= (uint)Wide || (uint)y >= (uint)Tall)
            return;
        int at = y * Wide + x;
        if (near <= _near[at])
            return;
        _near[at] = near;
        Page[at] = color;
    }

    /// <summary>A flat drawing over it: whoever is sitting, seen from the front.</summary>
    /// <param name="foot">Where it is planted, in cubes as in <see cref="Add"/>.</param>
    public void Plant(uint[] art, int wide, int rows, Vector3 foot)
    {
        for (int j = 0; j < rows; j++)
        {
            for (int i = 0; i < wide; i++)
            {
                uint c = art[j * wide + i];
                if (c >> 24 >= 128)
                    Dot((int)(foot.X + Middle.X - wide / 2f) + i, (int)(Middle.Y - foot.Z - foot.Y) - rows + j, foot.Y - foot.Z + rows - j, c | Ink.Solid);
            }
        }
    }

    /// <summary>A dot through which one sees what is behind, with the same thing at both sides of it, is only a hole of the grid.</summary>
    private void Mend()
    {
        Span<int> around = stackalloc int[] { -1, 1, -Wide, Wide };
        for (int y = 1; y < Tall - 1; y++)
        {
            for (int x = 1; x < Wide - 1; x++)
            {
                int at = y * Wide + x, over = 0, best = -1;
                foreach (int by in around)
                {
                    if (_near[at + by] <= _near[at] + 2.5f)
                        continue;
                    over++;
                    if (best < 0 || _near[at + by] < _near[best])
                        best = at + by;
                }
                if (over >= 3)
                    (_near[at], Page[at]) = (_near[best], Page[best]);
            }
        }
    }

    /// <summary>The dark line around everything, and also where something stands in front of something else.</summary>
    /// <param name="line">Its color, when it is not the one of wood.</param>
    public void Outline(uint line = 0)
    {
        const float step = 7f;
        Mend();
        if (line == 0)
            line = Dyes.Of(Dyes.Dark, 0);
        uint[] with = _lined ??= new uint[Page.Length];
        Page.CopyTo(with, 0);
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                int at = y * Wide + x;
                float near = _near[at], most = float.MinValue;
                if (x > 0)
                    most = MathF.Max(most, _near[at - 1]);
                if (x < Wide - 1)
                    most = MathF.Max(most, _near[at + 1]);
                if (y > 0)
                    most = MathF.Max(most, _near[at - Wide]);
                if (y < Tall - 1)
                    most = MathF.Max(most, _near[at + Wide]);
                if (near == float.MinValue)
                {
                    if (most > float.MinValue)
                        with[at] = line;
                }
                else if (most - near > step)
                {
                    with[at] = Ink.Shade(Page[at], 150);
                }
            }
        }
        with.CopyTo(Page, 0);
    }
}
