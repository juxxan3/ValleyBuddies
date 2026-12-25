using System;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// Paints round puffs into a picture, on the CPU: a line around them, light from above, shade below and a crease where two
/// of them meet. Every cloud of the mod comes out of this brush, so they all look like the same sky.
/// </summary>
internal sealed class CloudBrush
{
    private readonly float[] _deepest;
    private readonly float[] _second;

    internal int Width { get; }
    internal int Height { get; }

    /// <summary>The painted picture, after <see cref="Ink"/>.</summary>
    internal Color[] Pixels { get; }

    internal CloudBrush(int width, int height)
    {
        Width = width;
        Height = height;
        _deepest = new float[width * height];
        _second = new float[width * height];
        Pixels = new Color[width * height];
    }

    internal void Clear()
    {
        Array.Clear(_deepest, 0, _deepest.Length);
        Array.Clear(_second, 0, _second.Length);
    }

    /// <summary>One round puff.</summary>
    internal void Puff(float x, float y, float r)
    {
        if (r < 0.9f)
            return;
        int x0 = Math.Max(1, (int)(x - r)), x1 = Math.Min(Width - 2, (int)(x + r) + 1);
        int y0 = Math.Max(1, (int)(y - r)), y1 = Math.Min(Height - 2, (int)(y + r) + 1);
        for (int py = y0; py <= y1; py++)
        {
            float dy = py + 0.5f - y;
            for (int px = x0; px <= x1; px++)
            {
                float dx = px + 0.5f - x;
                float depth = r - MathF.Sqrt(dx * dx + dy * dy);
                if (depth <= 0f)
                    continue;
                int at = py * Width + px;
                if (depth > _deepest[at])
                {
                    _second[at] = _deepest[at];
                    _deepest[at] = depth;
                }
                else if (depth > _second[at])
                {
                    _second[at] = depth;
                }
            }
        }
    }

    /// <summary>A solid part behind the puffs.</summary>
    internal void Block(int x, int y, int width, int height)
    {
        for (int py = Math.Max(0, y); py < Math.Min(Height, y + height); py++)
        {
            for (int px = Math.Max(0, x); px < Math.Min(Width, x + width); px++)
            {
                int at = py * Width + px;
                _deepest[at] = Math.Max(_deepest[at], 6f);
            }
        }
    }

    /// <summary>A round window cut through everything painted so far.</summary>
    internal void Hole(float x, float y, float r)
    {
        for (int py = Math.Max(0, (int)(y - r) - 1); py < Math.Min(Height, (int)(y + r) + 2); py++)
        {
            for (int px = Math.Max(0, (int)(x - r) - 1); px < Math.Min(Width, (int)(x + r) + 2); px++)
            {
                float dx = px + 0.5f - x, dy = py + 0.5f - y;
                if (dx * dx + dy * dy < r * r)
                    _deepest[py * Width + px] = _second[py * Width + px] = 0f;
            }
        }
    }

    /// <summary>Turns the puffs into pixels. Creases are only drawn above <paramref name="creaseRows"/>, away from the words.</summary>
    internal void Ink(CloudInk ink, int creaseRows)
    {
        Color soft = Color.Lerp(ink.Line, ink.Shade, 0.38f), crease = Color.Lerp(ink.Body, ink.Shade, 0.7f);
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int at = y * Width + x;
                if (!Inside(x, y))
                {
                    Pixels[at] = Color.Transparent;
                    continue;
                }

                bool up = Inside(x, y - 1), down = Inside(x, y + 1), left = Inside(x - 1, y), right = Inside(x + 1, y);
                if (!up || !down || !left || !right)
                    Pixels[at] = down && right ? soft : ink.Line;
                else if (!Inside(x, y + 2))
                    Pixels[at] = ink.Deep;
                else if (!Inside(x, y + 3) || !Inside(x + 2, y + 1) || !Inside(x + 1, y + 2))
                    Pixels[at] = ink.Shade;
                else if (!Inside(x, y - 2) || !Inside(x - 1, y - 2))
                    Pixels[at] = ink.Light;
                else if (y < creaseRows && _second[at] > 0f && _deepest[at] - _second[at] < 0.6f)
                    Pixels[at] = crease;
                else
                    Pixels[at] = ink.Body;
            }
        }
    }

    private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _deepest[y * Width + x] > 0f;
}
