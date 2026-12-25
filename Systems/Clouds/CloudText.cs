using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// Words ready to be drawn in the middle of something. The fonts of each language leave a different space above and below
/// their letters, so a text is centered by the letters themselves and not by the box of the font.
/// </summary>
internal sealed class CloudText
{
    internal string[] Rows { get; }
    internal float Width { get; }
    internal float Height { get; }

    private readonly SpriteFont _font;
    private readonly float[] _widths;
    private readonly float _pitch, _middle, _scale, _top, _bottom;

    private CloudText(SpriteFont font, string[] rows, float scale)
    {
        _font = font;
        _scale = scale;
        Rows = rows;
        _widths = new float[rows.Length];
        (float top, float bottom) = LettersOf(font, rows);
        (_top, _bottom) = (top * scale, bottom * scale);
        _middle = (top + bottom) / 2f * scale;
        _pitch = Math.Min(font.LineSpacing, bottom - top + 13f) * scale;
        for (int i = 0; i < rows.Length; i++)
        {
            _widths[i] = font.MeasureString(rows[i]).X * scale;
            Width = Math.Max(Width, _widths[i]);
        }
        Height = (bottom - top) * scale + (rows.Length - 1) * _pitch;
    }

    /// <summary>Breaks a text in rows of about the same length, no wider than this unless a single word is.</summary>
    internal static CloudText Fit(SpriteFont font, string text, int widest, float scale = 1f)
    {
        string[] rows = CloudLines.Even(text, (int)(widest / scale), 60, 1f, font).Split('\n');
        for (int i = 0; i < rows.Length; i++)
            rows[i] = rows[i].Trim();
        return new CloudText(font, rows, scale);
    }

    /// <summary>The same for a room painted in squares of this many pixels: in a large window its letters grow with it.</summary>
    internal static CloudText InRoom(string text, int widest, int px)
    {
        (SpriteFont font, float scale) = LettersOf(px);
        return Fit(font, text, widest, scale);
    }

    /// <summary>
    /// The letters of the game are made for squares of four pixels. Those of our alphabet are drawn with strokes of two, so
    /// they stay sharp half a size larger; the eastern ones only at whole sizes, with the font of the dialogues in between.
    /// </summary>
    internal static (SpriteFont Font, float Scale) LettersOf(int px)
    {
        float wanted = Math.Max(1f, px / 4f);
        bool isFine = LocalizedContentManager.CurrentLanguageCode is LocalizedContentManager.LanguageCode.ja or LocalizedContentManager.LanguageCode.ko
            or LocalizedContentManager.LanguageCode.zh or LocalizedContentManager.LanguageCode.th or LocalizedContentManager.LanguageCode.mod;
        if (!isFine)
            return (Game1.smallFont, MathF.Floor(wanted * 2f) / 2f);
        return wanted is >= 1.5f and < 2f ? (Game1.dialogueFont, 1f) : (Game1.smallFont, MathF.Floor(wanted));
    }

    internal void Draw(SpriteBatch b, Vector2 center, Color ink)
    {
        float y = center.Y - (Rows.Length - 1) * _pitch / 2f - _middle;
        for (int i = 0; i < Rows.Length; i++)
        {
            b.DrawString(_font, Rows[i], new Vector2(MathF.Round(center.X - _widths[i] / 2f), MathF.Round(y)), ink, 0f, Vector2.Zero, _scale, SpriteEffects.None, 1f);
            y += _pitch;
        }
    }

    private readonly StringBuilder _partial = new();
    private int _partialRow = -1;

    /// <summary>The same with only its first letters, while somebody is still saying it.</summary>
    internal void Draw(SpriteBatch b, Vector2 center, Color ink, int letters) => Draw(b, center, ink, letters, isLetter: false);

    /// <summary>The same as it is written on a letter: every row starts at the left. The corner is that of the first letter.</summary>
    internal void DrawLeft(SpriteBatch b, Vector2 corner, Color ink, int letters = int.MaxValue)
        => Draw(b, new Vector2(corner.X + Width / 2f, corner.Y + Height / 2f), ink, letters, isLetter: true);

    /// <summary>Whether its letters fit between the lines of a ruled paper.</summary>
    internal bool CanStandOn(float step) => _bottom - _top + 5f * _scale <= step;

    /// <summary>Written on a ruled paper: the letters of each row stand on its line. The point is where the first line begins.</summary>
    internal void DrawOn(SpriteBatch b, Vector2 line, float step, Color ink, int letters)
        => Draw(b, new Vector2(line.X + Width / 2f, 0f), ink, letters, isLetter: true, line.Y - _bottom, step);

    private void Draw(SpriteBatch b, Vector2 center, Color ink, int letters, bool isLetter)
        => Draw(b, center, ink, letters, isLetter, center.Y - (Rows.Length - 1) * _pitch / 2f - _middle, _pitch);

    private void Draw(SpriteBatch b, Vector2 center, Color ink, int letters, bool isLetter, float y, float step)
    {
        for (int i = 0; i < Rows.Length && letters > 0; i++)
        {
            string row = Rows[i];
            var at = new Vector2(MathF.Round(center.X - (isLetter ? Width : _widths[i]) / 2f), MathF.Round(y));
            if (letters >= row.Length)
            {
                b.DrawString(_font, row, at, ink, 0f, Vector2.Zero, _scale, SpriteEffects.None, 1f);
            }
            else
            {
                if (_partialRow != i || _partial.Length > letters)
                {
                    _partial.Clear();
                    _partialRow = i;
                }
                while (_partial.Length < letters)
                    _partial.Append(row[_partial.Length]);
                b.DrawString(_font, _partial, at, ink, 0f, Vector2.Zero, _scale, SpriteEffects.None, 1f);
            }
            letters -= row.Length;
            y += step;
        }
    }

    private static readonly Dictionary<(SpriteFont Font, char Letter), (float Top, float Bottom)> Known = new();

    /// <summary>Where the letters start and end inside a line: the capitals of an alphabet, or all the signs of an eastern text.</summary>
    internal static (float Top, float Bottom) LettersOf(SpriteFont font, string[] rows)
    {
        float top = float.MaxValue, bottom = 0f;
        foreach (string row in rows)
        {
            foreach (char c in row)
            {
                if (c < 0x2E80)
                    continue;
                (float a, float z) = LetterOf(font, c);
                top = Math.Min(top, a);
                bottom = Math.Max(bottom, z);
            }
        }
        return bottom > top ? (top, bottom) : LetterOf(font, 'H');
    }

    private static (float Top, float Bottom) LetterOf(SpriteFont font, char letter)
    {
        if (Known.TryGetValue((font, letter), out var known))
            return known;
        known = (0f, font.LineSpacing);
        foreach (SpriteFont.Glyph glyph in font.Glyphs)
        {
            if (glyph.Character != letter)
                continue;
            known = (glyph.Cropping.Y, glyph.Cropping.Y + glyph.BoundsInTexture.Height);
            break;
        }
        return Known[(font, letter)] = known;
    }

    internal static void Forget() => Known.Clear();
}
