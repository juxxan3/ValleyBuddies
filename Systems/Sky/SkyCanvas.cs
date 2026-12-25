using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// A small canvas painted on the CPU, one cell for each pixel of the art, with what a night sky needs: soft noise, dice that
/// always fall the same way, and the checkered shading with which the game's own art goes from one tone to the next.
/// </summary>
internal sealed class SkyCanvas
{
    private static readonly int[] Checker = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    internal readonly int Width, Height;
    internal readonly Color[] Pixels;

    internal SkyCanvas(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new Color[width * height];
    }

    internal Texture2D Bake()
    {
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, Width, Height);
        texture.SetData(Pixels);
        return texture;
    }

    // ------------------------------------------------------------------ dice and noise
    /// <summary>A repeatable number between 0 and 1 for a cell.</summary>
    internal static float Dice(int x, int y, int seed)
    {
        uint n = unchecked((uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 982451653u);
        n = unchecked((n ^ (n >> 13)) * 1274126177u);
        return ((n ^ (n >> 16)) & 0xffff) / 65535f;
    }

    internal static float Noise(float x, float y, int seed)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float fx = x - xi, fy = y - yi;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float top = Dice(xi, yi, seed) * (1f - fx) + Dice(xi + 1, yi, seed) * fx, low = Dice(xi, yi + 1, seed) * (1f - fx) + Dice(xi + 1, yi + 1, seed) * fx;
        return top * (1f - fy) + low * fy;
    }

    /// <summary>Noise over noise: clouds.</summary>
    internal static float Cloud(float x, float y, int seed, int layers)
    {
        float sum = 0f, weight = 0.5f, all = 0f;
        for (int i = 0; i < layers; i++)
        {
            sum += Noise(x, y, seed + i) * weight;
            all += weight;
            x *= 2f;
            y *= 2f;
            weight *= 0.5f;
        }
        return sum / all;
    }

    /// <summary>The threshold of the checkered shading at a cell, between 0 and 1.</summary>
    internal static float Check(int x, int y) => (Checker[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f;

    /// <summary>The color at a height of a ladder of tones, from 0 to 1.</summary>
    internal static Color Along(Color[] tones, float level)
    {
        level = Math.Clamp(level, 0f, 0.9999f) * (tones.Length - 1);
        int i = (int)level;
        return Color.Lerp(tones[i], tones[i + 1], level - i);
    }

    /// <summary>A strength in this many flat tones, with a checkered edge between them.</summary>
    internal static float Step(float value, int tones, int x, int y) => MathF.Floor(value * tones + Check(x, y)) / tones;

    // ------------------------------------------------------------------ painting
    internal bool Holds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    internal void Put(int x, int y, Color tone)
    {
        if (Holds(x, y))
            Pixels[y * Width + x] = tone;
    }

    /// <summary>Paints over what there is; where there is nothing, what is painted stays translucent.</summary>
    internal void Mix(int x, int y, Color tone, float strength)
    {
        if (!Holds(x, y) || strength <= 0f)
            return;
        strength = Math.Min(1f, strength);
        ref Color old = ref Pixels[y * Width + x];
        float keep = 1f - strength;
        old = new Color((byte)(tone.R * strength + old.R * keep), (byte)(tone.G * strength + old.G * keep), (byte)(tone.B * strength + old.B * keep), (byte)(255f * strength + old.A * keep));
    }

    internal void Block(int x, int y, int width, int height, Color tone)
    {
        for (int py = y; py < y + height; py++)
        {
            for (int px = x; px < x + width; px++)
                Put(px, py, tone);
        }
    }

    internal void Disc(float cx, float cy, float r, Color tone)
    {
        for (int y = (int)MathF.Floor(cy - r); y <= cy + r; y++)
        {
            for (int x = (int)MathF.Floor(cx - r); x <= cx + r; x++)
            {
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) < r * r)
                    Put(x, y, tone);
            }
        }
    }

    internal void Line(float ax, float ay, float bx, float by, Color tone, float strength = 1f)
    {
        int steps = (int)MathF.Max(MathF.Abs(ax - bx), MathF.Abs(ay - by)) + 1;
        for (int i = 0; i <= steps; i++)
            Mix((int)MathF.Round(ax + (bx - ax) * i / steps), (int)MathF.Round(ay + (by - ay) * i / steps), tone, strength);
    }

    /// <summary>A soft light around a point.</summary>
    internal void Glow(float cx, float cy, float r, Color tone, float strength, float power, int tones, float squash = 1f)
    {
        for (int y = Math.Max(0, (int)(cy - r)); y < Math.Min(Height, cy + r); y++)
        {
            for (int x = Math.Max(0, (int)(cx - r)); x < Math.Min(Width, cx + r); x++)
            {
                float dx = x - cx, dy = (y - cy) * squash, d = MathF.Sqrt(dx * dx + dy * dy) / r;
                if (d < 1f)
                    Mix(x, y, tone, Step(MathF.Pow(1f - d, power), tones, x, y) * strength);
            }
        }
    }

    internal static Color Shade(Color tone, float by) =>
        new((byte)Math.Clamp(tone.R * by, 0f, 255f), (byte)Math.Clamp(tone.G * by, 0f, 255f), (byte)Math.Clamp(tone.B * by, 0f, 255f));
}
