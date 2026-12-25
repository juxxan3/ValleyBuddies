using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The rays of light that turn slowly behind a finished piece. They are painted once, dot by dot.</summary>
internal static class StageLight
{
    private const int Side = 176, Frames = 6, Rays = 11;

    private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    private static Texture2D? _sheet;

    /// <summary>Paints them beforehand, so that they are ready when they are needed.</summary>
    internal static void Prepare()
    {
        if (_sheet is { IsDisposed: false })
            return;
        var pixels = new Color[Side * Frames * Side];
        const float middle = Side / 2f;
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                float dx = x + 0.5f - middle, dy = y + 0.5f - middle, away = MathF.Sqrt(dx * dx + dy * dy) / middle;
                if (away >= 1f)
                    continue;
                float turn = MathF.Atan2(dy, dx) / MathF.Tau * Rays, dot = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f, fall = (1f - away) * (1f - away * 0.4f);
                for (int frame = 0; frame < Frames; frame++)
                {
                    float place = turn + frame / (float)Frames;
                    place -= MathF.Floor(place);
                    // a ray is strong in its middle and fades towards its sides
                    float ray = 1f - Math.Abs(place - 0.5f) * 2f, strength = fall * (ray > 0.5f ? 0.95f : ray > 0.3f ? 0.5f : 0.16f) + Math.Max(0f, 0.34f - away) * 1.4f;
                    float step = MathF.Floor(strength * 6f + dot) / 6f;
                    int light = (int)(Math.Clamp(step, 0f, 1f) * 255f);
                    pixels[y * Side * Frames + frame * Side + x] = new Color(light, light, light, light / 3);
                }
            }
        }
        _sheet = CraftRegistry.ToTexture(pixels, Side * Frames, Side);
    }

    internal static void Draw(SpriteBatch b, Vector2 middle, float size, Color tint, double now)
    {
        Prepare();
        int frame = (int)(now / 120) % Frames;
        b.Draw(_sheet!, middle, new Rectangle(frame * Side, 0, Side, Side), tint, 0f, new Vector2(Side / 2f, Side / 2f), size, SpriteEffects.None, 1f);
    }
}
