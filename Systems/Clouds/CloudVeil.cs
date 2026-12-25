using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// The dusk that falls around the clouds of a menu: clear in the middle and dark at the edges, with the checkered shading of
/// the game's own art, and the small things of the season floating in it.
/// </summary>
internal static class CloudVeil
{
    private const int Pixel = 4, Tones = 12;

    private static readonly int[] Checker = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    private static readonly Dictionary<(Point Size, SkyKind Sky), Texture2D> Painted = new();

    internal static void Draw(SpriteBatch b, SkyKind sky, float strength, double now)
    {
        if (strength <= 0f)
            return;
        var size = new Point(Game1.uiViewport.Width / Pixel + 1, Game1.uiViewport.Height / Pixel + 1);
        if (!Painted.TryGetValue((size, sky), out Texture2D? veil) || veil.IsDisposed)
        {
            if (Painted.Count > 5)
                Forget();
            Painted[(size, sky)] = veil = Paint(size, sky);
        }
        b.Draw(veil, new Rectangle(0, 0, size.X * Pixel, size.Y * Pixel), Color.White * strength);
        Motes(b, sky, strength, now);
    }

    internal static void Forget()
    {
        foreach (Texture2D veil in Painted.Values)
            veil.Dispose();
        Painted.Clear();
    }

    private static Color ToneOf(SkyKind sky) => sky switch
    {
        SkyKind.Dawn => new Color(44, 30, 66),
        SkyKind.Sunset => new Color(56, 22, 50),
        SkyKind.Night => new Color(7, 9, 34),
        SkyKind.Rain => new Color(18, 26, 48),
        SkyKind.Storm => new Color(12, 12, 32),
        SkyKind.Snow => new Color(30, 42, 78),
        SkyKind.Cave => new Color(10, 7, 16),
        SkyKind.Home => new Color(44, 20, 22),
        _ => new Color(20, 26, 66)
    };

    private static Texture2D Paint(Point size, SkyKind sky)
    {
        Color tone = ToneOf(sky);
        var steps = new Color[Tones + 1];
        for (int i = 0; i <= Tones; i++)
            steps[i] = tone * (0.26f + 0.68f * i / Tones);

        var pixels = new Color[size.X * size.Y];
        float cx = size.X / 2f, cy = size.Y * 0.44f;
        for (int y = 0; y < size.Y; y++)
        {
            for (int x = 0; x < size.X; x++)
            {
                float dx = (x - cx) / (size.X * 0.56f), dy = (y - cy) / (size.Y * 0.66f);
                float far = Math.Clamp((MathF.Sqrt(dx * dx + dy * dy) - 0.12f) / 0.88f, 0f, 1f);
                float level = far * far * (3f - 2f * far) * Tones;
                int step = (int)level;
                if (level - step > (Checker[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f)
                    step++;
                pixels[y * size.X + x] = steps[Math.Min(step, Tones)];
            }
        }
        var veil = new Texture2D(Game1.graphics.GraphicsDevice, size.X, size.Y);
        veil.SetData(pixels);
        return veil;
    }

    private static float Dice(int n) => (n * 7919 + 104729) % 997 / 997f;

    /// <summary>Petals in spring, fireflies at night, flakes in the snow... They need no memory: the clock says where they are.</summary>
    private static void Motes(SpriteBatch b, SkyKind sky, float strength, double now)
    {
        CloudBit bit = sky switch
        {
            SkyKind.Rain or SkyKind.Storm => CloudBit.Drop,
            SkyKind.Snow => CloudBit.Flake,
            SkyKind.Night or SkyKind.Cave or SkyKind.Home => CloudBit.Dot,
            _ => Game1.season switch { Season.Spring => CloudBit.Petal, Season.Fall => CloudBit.Leaf, Season.Winter => CloudBit.FlakeSmall, _ => CloudBit.Star }
        };
        bool falls = bit is CloudBit.Drop or CloudBit.Flake or CloudBit.FlakeSmall or CloudBit.Petal or CloudBit.Leaf;
        int w = Game1.uiViewport.Width, h = Game1.uiViewport.Height, count = bit == CloudBit.Drop ? 46 : 22;
        for (int i = 0; i < count; i++)
        {
            float speed = bit == CloudBit.Drop ? 0.5f + Dice(i) * 0.25f : falls ? 0.028f + Dice(i) * 0.03f : 0.012f + Dice(i) * 0.014f;
            float way = (float)((now * speed + Dice(i + 60) * (h + 60)) % (h + 60)) - 30f;
            float sway = bit == CloudBit.Drop ? -way * 0.18f : MathF.Sin((float)now * (0.0006f + Dice(i + 9) * 0.0006f) + i * 2.1f) * 34f;
            var at = new Vector2(Dice(i + 200) * (w + 80f) - 20f + sway, falls ? way : h - way);
            float blink = falls ? 0.75f : 0.35f + 0.65f * MathF.Max(0f, MathF.Sin((float)now * 0.0021f + i * 1.7f));
            float turn = bit is CloudBit.Petal or CloudBit.Leaf ? MathF.Sin((float)now * 0.0016f + i) * 1.4f : bit == CloudBit.Drop ? 0.18f : 0f;
            CloudBits.Draw(b, bit, at, Color.White * (blink * strength * 0.85f), bit == CloudBit.Drop ? 2f : 3f, turn);
        }
    }
}
