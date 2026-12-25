using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// The stars and the lines between them, drawn the same way in the sky, on the sign that announces a new one and over the
/// pictures that hang on a wall.
/// </summary>
internal static class SkyInk
{
    internal const int Small = 0, Medium = 1, Large = 2;

    private const int Cell = 27, Sizes = 3, Beats = 3, Tones = 2;

    private static Texture2D? _sheet;

    private static Texture2D Sheet
    {
        get
        {
            if (_sheet == null || _sheet.IsDisposed)
                _sheet = Paint();
            return _sheet;
        }
    }

    /// <summary>The size a star of a figure has, so the sky is not a row of equal dots.</summary>
    internal static int SizeOf(int star) => star % 5 == 0 ? Large : star % 3 == 1 ? Small : Medium;

    /// <summary>The wishes are gold; the first times, blue.</summary>
    internal static bool IsCold(string kind) => SkyKinds.TryGet(kind, out SkyMoment moment) && !moment.IsWish;

    /// <summary>The picture a star has at this moment, for whoever draws it among the things of the world. The clock makes it twinkle.</summary>
    internal static (Texture2D Sheet, Rectangle Source) Piece(int size, bool cold, double now, int seed)
    {
        float beat = MathF.Sin((float)now * (0.0021f + seed % 5 * 0.00027f) + seed * 1.9f);
        int frame = beat > 0.45f ? 2 : beat < -0.45f ? 0 : 1;
        return (Sheet, new Rectangle((Math.Clamp(size, 0, Sizes - 1) * Beats + frame) * Cell, cold ? Cell : 0, Cell, Cell));
    }

    /// <summary>One star by its center, on the screen.</summary>
    internal static void Star(SpriteBatch b, Vector2 at, int size, bool cold, float strength, float pixel, double now, int seed, float turn = 0f)
    {
        (Texture2D sheet, Rectangle source) = Piece(size, cold, now, seed);
        b.Draw(sheet, at, source, Color.White * strength, turn, new Vector2(Cell / 2f), pixel, SpriteEffects.None, 1f);
    }

    /// <summary>A star that adds its light to what is behind, for a painting in the dark.</summary>
    internal static void Shine(SpriteBatch b, Vector2 at, int size, bool cold, float strength, float pixel)
    {
        var source = new Rectangle((Math.Clamp(size, 0, Sizes - 1) * Beats + 1) * Cell, cold ? Cell : 0, Cell, Cell);
        b.Draw(Sheet, at, source, new Color(strength, strength, strength, 0f), 0f, new Vector2(Cell / 2f), pixel, SpriteEffects.None, 1f);
    }

    /// <summary>The burst of light in which something shines for the first time; <paramref name="t"/> goes from 0 to 1.</summary>
    internal static void Nova(SpriteBatch b, Vector2 at, float t, float strength)
    {
        if (_nova == null || _nova.IsDisposed)
            _nova = PaintNova();
        int picture = Math.Clamp((int)(t * NovaPictures), 0, NovaPictures - 1);
        b.Draw(_nova, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), new Rectangle(picture * NovaCell, 0, NovaCell, NovaCell), new Color(strength, strength, strength, 0f), 0f, new Vector2(NovaCell / 2f), 4f, SpriteEffects.None, 1f);
    }

    private const int NovaCell = 88, NovaPictures = 8;
    private static Texture2D? _nova;

    private static Texture2D PaintNova()
    {
        var c = new SkyCanvas(NovaCell * NovaPictures, NovaCell);
        for (int picture = 0; picture < NovaPictures; picture++)
        {
            float t = picture / (NovaPictures - 1f), left = 1f - t, r = 12f + 30f * (1f - left * left), cx = picture * NovaCell + NovaCell / 2f, cy = NovaCell / 2f;
            for (int y = 0; y < NovaCell; y++)
            {
                for (int x = picture * NovaCell; x < (picture + 1) * NovaCell; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy) / r;
                    if (d > 1.15f)
                        continue;
                    float core = MathF.Pow(Math.Max(0f, 1f - d * (0.9f + t)), 1.6f) * (1f - t * 0.55f), ring = MathF.Exp(-MathF.Pow((d - 0.88f) / 0.12f, 2f)) * left * 0.75f;
                    float strength = SkyCanvas.Step(Math.Min(1f, core + ring), 6, x, y);
                    c.Mix(x, y, Color.Lerp(new Color(255, 206, 130), Color.White, Math.Clamp(core * 1.5f, 0f, 1f)), strength);
                }
            }
            for (int ray = 0; ray < 8; ray++)
            {
                float way = ray * MathF.PI / 4f, length = r * (ray % 2 == 0 ? 1.05f : 0.62f);
                for (float i = 1f; i < length; i++)
                    c.Mix((int)(cx + MathF.Cos(way) * i), (int)(cy + MathF.Sin(way) * i), Color.White, (1f - i / length) * (1f - t * 0.75f));
            }
        }
        return c.Bake();
    }

    /// <summary>One square of the art.</summary>
    internal static void Dot(SpriteBatch b, Vector2 at, Color tone, float pixel) =>
        b.Draw(Game1.staminaRect, at, null, tone, 0f, Vector2.Zero, pixel, SpriteEffects.None, 1f);

    /// <summary>
    /// A line of squares from star to star, both in squares from <paramref name="corner"/>. <paramref name="shown"/> is how much
    /// of it is there already; a light that runs along it is where <paramref name="light"/> says, from 0 to 1.
    /// </summary>
    internal static void Line(SpriteBatch b, Vector2 corner, Vector2 from, Vector2 to, float pixel, Color tone, float shown, bool dotted, float light = -1f)
    {
        int steps = (int)MathF.Max(MathF.Abs(to.X - from.X), MathF.Abs(to.Y - from.Y)) + 1;
        int last = (int)(steps * Math.Clamp(shown, 0f, 1f));
        for (int i = 0; i <= last; i++)
        {
            if (dotted && i % 4 > 1)
                continue;
            float t = i / (float)steps, near = light < 0f ? 0f : Math.Max(0f, 1f - MathF.Abs(t - light) * 5f);
            var at = new Vector2(MathF.Round(from.X + (to.X - from.X) * t), MathF.Round(from.Y + (to.Y - from.Y) * t));
            Dot(b, corner + at * pixel, near > 0f ? Color.Lerp(tone, Color.White, near) : tone, pixel);
        }
    }

    internal static void Forget()
    {
        _sheet?.Dispose();
        _sheet = null;
        _nova?.Dispose();
        _nova = null;
    }

    private static Texture2D Paint()
    {
        var c = new SkyCanvas(Cell * Sizes * Beats, Cell * Tones);
        for (int tone = 0; tone < Tones; tone++)
        {
            Color glow = tone == 0 ? new Color(255, 206, 108) : new Color(128, 176, 255), ray = tone == 0 ? new Color(255, 248, 220) : new Color(226, 240, 255);
            for (int size = 0; size < Sizes; size++)
            {
                for (int beat = 0; beat < Beats; beat++)
                {
                    int cx = (size * Beats + beat) * Cell + Cell / 2, cy = tone * Cell + Cell / 2;
                    float r = 4.4f + size * 3f + (beat - 1) * 0.6f;
                    c.Glow(cx, cy, r, glow, 0.62f, 2.1f, 4);
                    int length = 2 + size * 2 + beat - 1;
                    for (int i = 1; i <= length; i++)
                    {
                        float strength = 1f - i / (length + 1.2f);
                        c.Mix(cx + i, cy, ray, strength);
                        c.Mix(cx - i, cy, ray, strength);
                        c.Mix(cx, cy + i, ray, strength);
                        c.Mix(cx, cy - i, ray, strength);
                        if (size == Small || i > length / 2)
                            continue;
                        c.Mix(cx + i, cy + i, ray, strength * 0.5f);
                        c.Mix(cx - i, cy + i, ray, strength * 0.5f);
                        c.Mix(cx + i, cy - i, ray, strength * 0.5f);
                        c.Mix(cx - i, cy - i, ray, strength * 0.5f);
                    }
                    c.Put(cx, cy, Color.White);
                    if (size == Small)
                        continue;
                    c.Put(cx + 1, cy, Color.White);
                    c.Put(cx - 1, cy, Color.White);
                    c.Put(cx, cy + 1, Color.White);
                    c.Put(cx, cy - 1, Color.White);
                }
            }
        }
        return c.Bake();
    }
}
