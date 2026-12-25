using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Extensions;

namespace ValleyBuddies.Utilities;

/// <summary>
/// A notice at the bottom left of the screen. The game writes its notices on a single line however long they are, so in a
/// small window the end of the sentence ran off the screen. Here a long one is folded into lines of about the same length,
/// inside the same frame made taller, and it stays for as long as it takes to read.
/// </summary>
internal sealed class HudNotice : HUDMessage
{
    private const float Scale = 4f;
    private const int IconBoxWidth = 104, EndCapWidth = 24, ScreenMargin = 16;
    private const int EdgeRows = 8, FrameRows = 24;     // between both edges every row of the frame is alike, so it can stretch
    private const int TextInset = 28;                   // from the outside of the frame to the first line
    private const float ComfortableWidth = 880f, ComfortableLargeWidth = 640f;
    private const float ReadingMsPerPixel = 5.5f;       // by width, not by letters: right for every language

    private readonly float _startTime;
    private string _folded = string.Empty;
    private float _foldedFor = -1f;

    internal HudNotice(string text) : base(text ?? string.Empty)
    {
        timeLeft = _startTime = Math.Max(timeLeft, ReadingTime(message));
    }

    internal HudNotice(string text, int whatType) : base(text ?? string.Empty, whatType)
    {
        timeLeft = _startTime = Math.Max(timeLeft, ReadingTime(message));
    }

    /// <summary>The same as <see cref="Game1.showRedMessage"/>, for a text of any length.</summary>
    internal static void ShowError(string text)
    {
        Game1.addHUDMessage(new HudNotice(text, error_type));
        Game1.playSound("cancel");
    }

    public override void draw(SpriteBatch b, int i, ref int heightUsed)
    {
        Rectangle screen = Game1.graphics.GraphicsDevice.Viewport.GetTitleSafeArea();
        float left = screen.Left + ScreenMargin;
        if (!noIcon && Game1.isOutdoorMapSmallerThanViewport())
            left = Math.Max(left, -Game1.uiViewport.X + ScreenMargin);

        float room = screen.Right - ScreenMargin - left;
        string text = noIcon
            ? Fold(Game1.dialogueFont, Math.Min(ComfortableLargeWidth, room - 32f))
            : Fold(Game1.smallFont, Math.Min(ComfortableWidth, room - IconBoxWidth - EndCapWidth));

        if (messageSubject != null || !text.Contains('\n'))
        {
            base.draw(b, i, ref heightUsed);
            return;
        }

        if (noIcon)
        {
            string whole = message;                     // the game compares notices by their text: it must stay whole
            message = text;
            base.draw(b, i, ref heightUsed);
            message = whole;
            return;
        }

        DrawFoldedFrame(b, text, left, screen.Bottom, ref heightUsed);
    }

    private void DrawFoldedFrame(SpriteBatch b, string text, float left, int screenBottom, ref int heightUsed)
    {
        Vector2 textSize = Game1.smallFont.MeasureString(text);
        int frameHeight = Math.Max((int)(FrameRows * Scale), (int)Math.Ceiling(textSize.Y) + TextInset * 2);
        float top = screenBottom - frameHeight - 16 - heightUsed - 64;
        if (Game1.uiViewport.Width < 1400)
            top -= 48f;
        heightUsed += frameHeight + 16;

        DrawTall(b, new Rectangle(293, 360, 26, FrameRows), left, top, IconBoxWidth, frameHeight);
        DrawTall(b, new Rectangle(319, 360, 1, FrameRows), left + IconBoxWidth, top, textSize.X, frameHeight);
        DrawTall(b, new Rectangle(323, 360, 6, FrameRows), left + IconBoxWidth + textSize.X, top, EndCapWidth, frameHeight);

        if (IconFor(whatType) is { } icon)
        {
            var origin = new Vector2((icon.Source.Width + 1) / 2, icon.Source.Height / 2);
            float pop = Math.Max(0f, (timeLeft - _startTime + 2250f) / 900f);   // it lands with the same bounce as the game's
            b.Draw(icon.Sheet, new Vector2(left + 48f, top + frameHeight / 2f), icon.Source, Color.White * transparency,
                0f, origin, Scale + pop, SpriteEffects.None, 1f);
        }

        Utility.drawTextWithShadow(b, text, Game1.smallFont, new Vector2(left + 99f, top + (frameHeight - textSize.Y) / 2f),
            Game1.textColor * transparency, 1f, 1f, -1, -1, transparency);
    }

    /// <summary>One column of the game's frame, with its top and bottom edges intact and the middle stretched.</summary>
    private void DrawTall(SpriteBatch b, Rectangle source, float x, float y, float width, float height)
    {
        Color color = Color.White * transparency;
        float edge = EdgeRows * Scale, stretchX = width / source.Width;
        var slice = new Rectangle(source.X, source.Y, source.Width, EdgeRows);
        b.Draw(Game1.mouseCursors, new Vector2(x, y), slice, color, 0f, Vector2.Zero, new Vector2(stretchX, Scale), SpriteEffects.None, 1f);
        slice.Y += EdgeRows;
        b.Draw(Game1.mouseCursors, new Vector2(x, y + edge), slice, color, 0f, Vector2.Zero,
            new Vector2(stretchX, (height - edge * 2f) / EdgeRows), SpriteEffects.None, 1f);
        slice.Y += EdgeRows;
        b.Draw(Game1.mouseCursors, new Vector2(x, y + height - edge), slice, color, 0f, Vector2.Zero, new Vector2(stretchX, Scale), SpriteEffects.None, 1f);
    }

    private static (Texture2D Sheet, Rectangle Source)? IconFor(int type) => type switch
    {
        achievement_type => (Game1.mouseCursors, new Rectangle(294, 392, 16, 16)),
        newQuest_type => (Game1.mouseCursors, new Rectangle(403, 496, 5, 14)),
        error_type => (Game1.mouseCursors, new Rectangle(268, 470, 16, 16)),
        stamina_type => (Game1.mouseCursors, new Rectangle(0, 411, 16, 16)),
        health_type => (Game1.mouseCursors, new Rectangle(16, 411, 16, 16)),
        screenshot_type => (Game1.mouseCursors2, new Rectangle(96, 32, 16, 16)),
        _ => null
    };

    private static float ReadingTime(string text) => Game1.smallFont.MeasureString(text).X * ReadingMsPerPixel;

    /// <summary>The text in as few lines as it needs, all of about the same length instead of a full one and a lonely word.</summary>
    private string Fold(SpriteFont font, float width)
    {
        if (Math.Abs(width - _foldedFor) < 1f)
            return _folded;
        _foldedFor = width;

        float whole = font.MeasureString(message).X;
        if (whole <= width)
            return _folded = message;

        string tight = Game1.parseText(message, font, (int)width);
        int lines = CountLines(tight);
        for (float even = whole / lines; even < width; even *= 1.05f)
        {
            string balanced = Game1.parseText(message, font, (int)even);
            if (CountLines(balanced) <= lines)
                return _folded = balanced;
        }
        return _folded = tight;
    }

    private static int CountLines(string text) => text.Split('\n').Length;
}
