namespace ValleyBuddies.Systems;

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Utilities;

/// <summary>
/// Shared lightweight Stardew Valley parchment UI theme and drawing primitives (v6.7.0).
/// Zero per-frame heap bloat, safe viewport clamping for 720p/Split-Screen/Android,
/// and CJK/font-safe text sanitization with clean "..." ellipsis truncation.
/// </summary>
public static class CompanionUiTheme
{
    public static readonly Color CardFill     = new(252, 241, 214);
    public static readonly Color CardSelected = new(255, 232, 178);
    public static readonly Color CardHover    = new(255, 245, 215);
    public static readonly Color WoodBorder   = new(118, 72, 42);
    public static readonly Color GoldAccent   = new(232, 176, 56);
    public static readonly Color BadgeFill    = new(92, 54, 30);
    public static readonly Color SoftShadow   = new(52, 30, 18, 70);
    public static readonly Color BarBack      = new(68, 42, 24, 185);
    public static readonly Color MoraleGreen  = new(76, 178, 76);
    public static readonly Color MoraleAmber  = new(234, 168, 42);
    public static readonly Color MoraleRed    = new(212, 68, 56);

    public static Color MutedText => Game1.textColor * 0.72f;

    /// <summary>
    /// Safe size clamp that never throws ArgumentException when available space is smaller than min.
    /// </summary>
    public static int ClampSize(int available, int min, int max)
    {
        int safeMax = Math.Max(min, max);
        int safeMin = Math.Min(min, available);
        if (available < min)
            return Math.Max(200, available);
        return Math.Clamp(available, safeMin, safeMax);
    }

    /// <summary>
    /// Draws a clean parchment card panel with a subtle drop shadow and crisp wood/gold border.
    /// </summary>
    public static void DrawCardPanel(SpriteBatch b, Rectangle rect, Color fill, Color border, int borderPx = 2)
    {
        if (b == null || rect.Width <= 0 || rect.Height <= 0) return;
        int bp = Math.Max(1, borderPx);

        // Soft drop shadow
        b.Draw(Game1.staminaRect, new Rectangle(rect.X + 2, rect.Y + 2, rect.Width, rect.Height), SoftShadow);

        // Outer border
        b.Draw(Game1.staminaRect, rect, border);

        // Inner fill
        int innerW = Math.Max(0, rect.Width - bp * 2);
        int innerH = Math.Max(0, rect.Height - bp * 2);
        if (innerW > 0 && innerH > 0)
        {
            b.Draw(Game1.staminaRect, new Rectangle(rect.X + bp, rect.Y + bp, innerW, innerH), fill);
        }
    }

    /// <summary>
    /// Draws a compact rounded-feel pill badge (counters like "3/6", relationship tags, or hotkey digits "1".."7").
    /// </summary>
    public static void DrawPillBadge(SpriteBatch b, Rectangle rect, string text, Color bg, Color fg)
    {
        if (b == null || rect.Width <= 0 || rect.Height <= 0) return;

        // Subtle outer border + fill (cut 1px corners for a crisp pixel-art pill look)
        if (rect.Width >= 6 && rect.Height >= 6)
        {
            b.Draw(Game1.staminaRect, new Rectangle(rect.X + 1, rect.Y, rect.Width - 2, rect.Height), bg);
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y + 1, rect.Width, rect.Height - 2), bg);
        }
        else
        {
            b.Draw(Game1.staminaRect, rect, bg);
        }

        if (string.IsNullOrEmpty(text)) return;

        SpriteFont font = Game1.smallFont;
        string clean = SafeMeasureText(font, text);
        float scale = rect.Height <= 22 ? 0.62f : 0.72f;
        Vector2 sz = font.MeasureString(clean) * scale;

        if (sz.X > rect.Width - 6 && sz.X > 1f)
        {
            float fit = Math.Max(0.48f, (rect.Width - 6) / (sz.X / scale));
            scale = Math.Min(scale, fit);
            sz = font.MeasureString(clean) * scale;
        }

        Vector2 pos = new(
            rect.X + (rect.Width - sz.X) / 2f,
            rect.Y + (rect.Height - sz.Y) / 2f + 1f);

        b.DrawString(font, clean, pos, fg, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.96f);
    }

    /// <summary>
    /// Draws sanitized single-line text safely truncated with "..." so it never overflows maxWidth in any of the 11 languages.
    /// </summary>
    public static void DrawEllipsisText(
        SpriteBatch b,
        SpriteFont font,
        string text,
        Vector2 pos,
        float maxWidth,
        Color color,
        float scale = 1f,
        bool drawShadow = false)
    {
        if (b == null || font == null || string.IsNullOrEmpty(text) || maxWidth <= 8f) return;

        string safe = TruncateWithEllipsis(font, text, maxWidth, scale);
        if (drawShadow)
        {
            b.DrawString(font, safe, new Vector2(pos.X + 1f, pos.Y + 1f), Game1.textShadowColor * 0.35f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.91f);
        }
        b.DrawString(font, safe, pos, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.92f);
    }

    public static string TruncateWithEllipsis(SpriteFont font, string text, float maxWidth, float scale = 1f)
    {
        string clean = SafeMeasureText(font, text);
        if (string.IsNullOrEmpty(clean) || maxWidth <= 8f)
            return string.Empty;

        if (font.MeasureString(clean).X * scale <= maxWidth)
            return clean;

        const string ellipsis = "...";
        float ellipsisW = font.MeasureString(ellipsis).X * scale;
        if (ellipsisW >= maxWidth)
            return ellipsis;

        // Binary search for exact fitting prefix (fast, minimal allocations)
        int lo = 0;
        int hi = clean.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            string slice = clean.Substring(0, mid);
            if (font.MeasureString(slice).X * scale + ellipsisW <= maxWidth)
                lo = mid;
            else
                hi = mid - 1;
        }

        return lo <= 0 ? ellipsis : clean.Substring(0, lo).TrimEnd() + ellipsis;
    }

    /// <summary>
    /// Draws a compact progress bar (used for cave morale/stamina indicators).
    /// </summary>
    public static void DrawProgressBar(SpriteBatch b, Rectangle rect, float ratio, Color fill, Color back)
    {
        if (b == null || rect.Width <= 0 || rect.Height <= 0) return;

        float clamped = Math.Clamp(ratio, 0f, 1f);
        b.Draw(Game1.staminaRect, rect, back);

        int fillW = (int)Math.Round(rect.Width * clamped);
        if (fillW > 0)
        {
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y, fillW, rect.Height), fill);
        }
    }

    /// <summary>
    /// Sanitizes text through FontSafeTextSanitizer and guarantees every glyph is measurable by the active SpriteFont.
    /// </summary>
    public static string SafeMeasureText(SpriteFont font, string? text)
    {
        string sanitized = FontSafeTextSanitizer.Sanitize(text);
        if (string.IsNullOrEmpty(sanitized))
            return string.Empty;

        try
        {
            _ = font.MeasureString(sanitized);
            return sanitized;
        }
        catch
        {
            var chars = sanitized.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] != '\n' && chars[i] != '\r' && !font.Characters.Contains(chars[i]))
                    chars[i] = '?';
            }
            return new string(chars);
        }
    }
}
