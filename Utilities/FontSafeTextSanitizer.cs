using System.Text;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Sanitizes typographic punctuation and rare CJK characters that Stardew Valley bitmap fonts
/// (especially Japanese, Chinese, and Korean) otherwise render as fallback '*' glyphs.
/// </summary>
public static class FontSafeTextSanitizer
{
    private static bool NeedsSanitizing(string text, bool isJa)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsSurrogate(c)
                || c is (>= '\uFE00' and <= '\uFE0F') or '\u200D' or '\u200B' or '\uFEFF'
                    or (>= '\u2300' and <= '\u23FF')
                    or (>= '\u2600' and <= '\u27BF')
                    or (>= '\u2B00' and <= '\u2BFF')
                    or '\u2014' or '\u2013' or '\u2015' or '\u2026' or '\u00B7'
                    or '\u201C' or '\u201D' or '\u2018' or '\u2019'
                    or '\u00A0' or '\u2002' or '\u2003' or '\u2009')
                return true;
            if (isJa && c == '\u6DF9')
                return true;
        }
        return false;
    }

    /// <summary>
    /// Writes a dash the game's fonts can draw, without doubled spaces: "a — b" and "a—b" both read "a - b".
    /// Chinese and Japanese use their own comma instead, and nothing at all after a mark that already closes the phrase.
    /// </summary>
    private static void AppendPause(StringBuilder sb, bool isZhOrJa)
    {
        if (!isZhOrJa)
        {
            if (sb.Length > 0 && sb[^1] is not (' ' or '\n' or '^' or '#'))
                sb.Append(' ');
            sb.Append("- ");
            return;
        }

        while (sb.Length > 0 && sb[^1] == ' ')
            sb.Length--;
        if (sb.Length > 0 && sb[^1] is not ('、' or '。' or '！' or '？' or '，' or '：' or '；' or '\n' or '^' or '#'))
            sb.Append('、');
    }

    public static string Sanitize(string? text, string? langCode = null)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? string.Empty;

        string activeLang = string.IsNullOrWhiteSpace(langCode)
            ? I18n.GetActiveLanguageCode()
            : langCode;

        bool isZhOrJa = activeLang is "zh" or "ja";
        bool isJa = activeLang == "ja";

        // N-09: camino rapido sin asignaciones. Si no hay ningun caracter a sustituir/eliminar, se devuelve la misma instancia.
        if (!NeedsSanitizing(text, isJa))
            return text;

        var sb = new StringBuilder(text.Length + 4);
        bool strippedAnySymbol = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            // Strip UTF-16 surrogate pairs (modern Unicode emojis like 🎒, ⛏️, 🎣, etc.) that render as '□' in SDV bitmap fonts
            if (char.IsSurrogate(c))
            {
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    i++;
                strippedAnySymbol = true;
                continue;
            }

            // Strip variation selectors, zero-width joiners, BOM, and BMP symbol/dingbat blocks unsupported by SDV fonts
            if (c is (>= '\uFE00' and <= '\uFE0F') or '\u200D' or '\u200B' or '\uFEFF'
                or (>= '\u2300' and <= '\u23FF')
                or (>= '\u2600' and <= '\u27BF')
                or (>= '\u2B00' and <= '\u2BFF'))
            {
                strippedAnySymbol = true;
                continue;
            }

            switch (c)
            {
                case '\u2014': // em dash —
                case '\u2013': // en dash –
                case (char)0x2015: // horizontal bar
                case (char)0x00B7: // middle dot
                    AppendPause(sb, isZhOrJa);
                    // The spaces (or the second dash) that follow already belong to this pause
                    while (i + 1 < text.Length && text[i + 1] is ' ' or '\u2014' or '\u2013' or '\u2015')
                        i++;
                    break;
                case '\u2026': // ellipsis …
                    sb.Append("...");
                    break;
                case '\u201C': // “
                case '\u201D': // ”
                    sb.Append(isZhOrJa ? (c == '\u201C' ? '「' : '」') : '"');
                    break;
                case '\u2018': // ‘
                case '\u2019': // ’
                    sb.Append('\'');
                    break;
                case '\u00A0': // non-breaking space
                case '\u2002':
                case '\u2003':
                case '\u2009':
                    sb.Append(' ');
                    break;
                case '\u6DF9': // 淹 -> い (in Japanese SDV font this renders cleanly)
                    if (isJa)
                        sb.Append('い');
                    else
                        sb.Append(c);
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        string result = sb.ToString();
        if (strippedAnySymbol && result.Length > 0 && !char.IsWhiteSpace(text[0]))
        {
            result = result.TrimStart();
        }
        return result;
    }
}
