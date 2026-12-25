using System;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Bridge;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>Breaks a line for a cloud: no word is ever cut in two, and the rows end up about the same length.</summary>
internal static class CloudLines
{
    /// <summary>The widest a single word may stretch a cloud, in world pixels.</summary>
    private const int LongestWord = 380;

    /// <summary>The widest a long line may stretch it: a cloud lies down, it never stands up like a tower.</summary>
    private const int LongestLine = 350;

    internal static string Balance(string text, int width, float scale, SpriteFont font)
    {
        return Even(text, Math.Max(width, Math.Min(LongestLine, LyingDown(text, scale, font))), 120, scale, font);
    }

    /// <summary>Rows of about the same length, no wider than this unless a single word is.</summary>
    internal static string Even(string text, int width, int narrowest, float scale, SpriteFont font)
    {
        int word = WidestWord(text, scale, font);
        width = Math.Max(width, word);
        string best = TextAboveHeadPatches.WrapToCompactBubble(text, width, scale, font);
        int rows = Rows(best);
        if (rows < 2)
            return best;

        // the narrowest width that still needs the same number of rows
        int narrow = Math.Max(narrowest, word), wide = width;
        while (wide - narrow > 6)
        {
            int middle = (narrow + wide) / 2;
            string tried = TextAboveHeadPatches.WrapToCompactBubble(text, middle, scale, font);
            if (Rows(tried) > rows)
            {
                narrow = middle;
            }
            else
            {
                wide = middle;
                best = tried;
            }
        }
        return best;
    }

    /// <summary>The width that makes these words about two and a half times wider than tall.</summary>
    private static int LyingDown(string text, float scale, SpriteFont font)
    {
        try
        {
            Microsoft.Xna.Framework.Vector2 size = font.MeasureString(text) * scale;
            return (int)MathF.Sqrt(size.X * size.Y * 2.5f);
        }
        catch (ArgumentException)
        {
            return 0;       // a letter this font does not have: the usual wrap deals with it
        }
    }

    private static int Rows(string text)
    {
        int rows = 1;
        foreach (char c in text)
        {
            if (c == '\n')
                rows++;
        }
        return rows;
    }

    /// <summary>The widest word of a text that separates its words. Chinese and Japanese do not, and break anywhere.</summary>
    private static int WidestWord(string text, float scale, SpriteFont font)
    {
        float widest = 0f;
        int from = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                if (text[i] >= 0x2E80 && text[i] is < (char)0xAC00 or > (char)0xD7A3)
                    return 0;
                continue;
            }
            if (i > from)
            {
                try
                {
                    widest = Math.Max(widest, font.MeasureString(text.Substring(from, i - from)).X * scale);
                }
                catch (ArgumentException)
                {
                    // a letter this font does not have: the usual wrap deals with it
                }
            }
            from = i + 1;
        }
        return Math.Min(LongestWord, (int)MathF.Ceiling(widest) + 1);
    }
}
