using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// QA Fix B (v9.1.1): crisp <see cref="Game1.smallFont"/> text for every grown-child menu. Replaces
/// <c>Utility.drawTextWithShadow(..., Game1.smallFont, ...)</c>, whose 3 offset shadow passes blur the bitmap font,
/// with a single pixel-snapped <see cref="SpriteBatch.DrawString(SpriteFont, string, Vector2, Color)"/> plus an
/// optional clean 1px shadow. 0 allocations per call.
/// </summary>
internal static class GrownChildUiText
{
    public static void DrawSmall(SpriteBatch b, string? text, Vector2 position, Color color, float scale = 1f, bool shadow = true)
    {
        if (b == null || string.IsNullOrEmpty(text))
            return;

        var pos = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));
        if (shadow)
        {
            Color shadowColor = Game1.textShadowColor * (color.A / 255f);
            b.DrawString(Game1.smallFont, text, pos + Vector2.One, shadowColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
        b.DrawString(Game1.smallFont, text, pos, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>
    /// Generic menu helper entry point: <see cref="Game1.smallFont"/> goes through <see cref="DrawSmall"/>;
    /// any other font (dialogueFont titles) keeps the vanilla shadowed text.
    /// </summary>
    public static void Draw(SpriteBatch b, string? text, SpriteFont font, Vector2 position, Color color, float scale = 1f)
    {
        if (b == null || string.IsNullOrEmpty(text))
            return;
        if (font == null || ReferenceEquals(font, Game1.smallFont))
        {
            DrawSmall(b, text, position, color, scale);
            return;
        }
        Utility.drawTextWithShadow(b, text, font, position, color, scale);
    }
}
