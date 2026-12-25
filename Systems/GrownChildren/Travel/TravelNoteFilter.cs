using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v10.0.0 The few handwritten lines a farmer may add to the letter a travelling child carries to another player's farm.
/// The same rules run three times: when the note is written, on the server, and again on the computer that receives it.
/// Only letters, digits, spaces and plain punctuation survive, so there is no room for mail, dialogue or markup commands;
/// links, contact details, long numbers and a list of rude words in the mod's languages send the whole note back.
/// It is a best effort, not a guarantee: the host can also hide every note, or send the visitor away and block that farm.
/// </summary>
internal static class TravelNoteFilter
{
    public const int MaxLength = 120;
    private const int MaxDigits = 4;
    /// <summary>Plain punctuation, the Spanish opening marks and the full-width marks of Japanese and Chinese.</summary>
    private const string Punctuation = ".,!?'-:;()\u00A1\u00BF\u3002\u3001\uFF01\uFF1F\uFF0C\uFF1A\uFF1B\uFF08\uFF09";

    /// <summary>Stems matched at the start of a word.</summary>
    private static readonly string[] Starts =
    {
        "fuck", "fuk", "shit", "bitch", "cunt", "nigg", "faggot", "fagot", "whore", "slut", "rapist", "pedo", "porn", "boob", "dickhead",
        "asshole", "bastard", "retard", "suicid",
        "puta", "puto", "mierd", "pendej", "cabron", "cojon", "joder", "jodid", "co\u00F1o", "maric", "culer", "ching", "verga",
        "merde", "putain", "salop", "connard", "encul",
        "scheiss", "scheis", "arschloch", "fotze", "wichser", "fick",
        "cazzo", "stronz", "vaffancul", "minchia",
        "caralh", "foder", "fodas", "buceta", "viado",
        "\u0445\u0443\u0439", "\u0445\u0443\u0435", "\u043F\u0438\u0437\u0434", "\u0435\u0431\u0430\u0442", "\u0435\u0431\u0430\u043D",
        "\u0431\u043B\u044F\u0434", "\u0431\u043B\u044F\u0442", "\u043C\u0443\u0434\u0430\u043A", "\u0433\u043E\u0432\u043D"
    };

    /// <summary>Whole words only (they are part of innocent longer words).</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "ass", "dick", "dicks", "cock", "cocks", "sex", "sexo", "sexy", "nude", "nudes", "penis", "vagina", "pene", "tetas", "anal", "rape",
        "nazi", "nazis", "hitler", "kkk", "kys", "zorra", "pinche", "nique", "hure", "troia", "porra", "foda", "merda", "muerete", "matate",
        "\u0441\u0443\u043A\u0430", "http", "https", "www"
    };

    /// <summary>Found anywhere, spaces ignored: scripts without word breaks, and places to be contacted outside the game.</summary>
    private static readonly string[] Anywhere =
    {
        "killyourself", "discord", "instagram", "whatsapp", "telegram", "snapchat", "tiktok", "onlyfans", "paypal", "facebook", "twitter",
        "\u6B7B\u306D", "\u6BBA\u3059", "\uC528\uBC1C", "\uC2DC\uBC1C", "\uBCD1\uC2E0", "\uC886", "\u64CD\u4F60", "\u50BB\u903C", "\u5988\u7684"
    };

    /// <summary>Keeps what may travel: letters, digits, single spaces and plain punctuation, up to the length limit.</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        var sb = new StringBuilder(MaxLength);
        foreach (char c in raw.Normalize(NormalizationForm.FormC))
        {
            if (sb.Length >= MaxLength)
                break;
            if (char.IsLetterOrDigit(c) || Punctuation.IndexOf(c) >= 0)
                sb.Append(c);
            else if (char.IsWhiteSpace(c) && sb.Length > 0 && sb[^1] != ' ')
                sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>True when the cleaned note has something to say and nothing that should not travel.</summary>
    public static bool IsAcceptable(string? cleaned)
    {
        if (string.IsNullOrEmpty(cleaned) || cleaned.Length > MaxLength || !string.Equals(cleaned, Clean(cleaned), StringComparison.Ordinal))
            return false;

        int digits = 0;
        bool hasLetter = false;
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (char.IsDigit(c))
                digits++;
            hasLetter |= char.IsLetter(c);
            // "name.com": a dot glued between two letters is an address, not the end of a sentence
            if (c == '.' && i > 0 && i + 1 < cleaned.Length && char.IsLetterOrDigit(cleaned[i - 1]) && char.IsLetter(cleaned[i + 1]))
                return false;
        }
        if (!hasLetter || digits > MaxDigits)
            return false;

        string folded = Fold(cleaned);
        var joined = new StringBuilder(folded.Length);
        var spelled = new StringBuilder();
        foreach (string token in folded.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            joined.Append(token);
            if (IsRude(token))
                return false;
            // "f u c k": single letters in a row are read together
            if (token.Length == 1)
                spelled.Append(token);
            else
            {
                if (spelled.Length > 2 && IsRude(spelled.ToString()))
                    return false;
                spelled.Clear();
            }
        }
        if (spelled.Length > 2 && IsRude(spelled.ToString()))
            return false;

        string all = joined.ToString();
        foreach (string piece in Anywhere)
        {
            if (all.Contains(piece, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static bool IsRude(string token)
    {
        if (Matches(token))
            return true;
        // "fuuuuck": a stretched word is read again with every run of the same letter pressed into one
        string squeezed = Squeeze(token, out bool stretched);
        if (!stretched)
            return false;
        if (Words.Contains(squeezed))
            return true;
        foreach (string stem in Starts)
        {
            if (squeezed.StartsWith(Squeeze(stem, out _), StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool Matches(string token)
    {
        if (Words.Contains(token))
            return true;
        foreach (string stem in Starts)
        {
            if (token.StartsWith(stem, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string Squeeze(string token, out bool stretched)
    {
        stretched = false;
        var sb = new StringBuilder(token.Length);
        int run = 0;
        foreach (char c in token)
        {
            run = sb.Length > 0 && sb[^1] == c ? run + 1 : 1;
            if (run == 1)
                sb.Append(c);
            stretched |= run >= 3;
        }
        return sb.ToString();
    }

    /// <summary>Lower case, accents off (the Spanish n with tilde stays), digits read as the letters they imitate, the rest as spaces.</summary>
    private static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char raw in text.ToLowerInvariant().Replace("\u00DF", "ss").Replace('\u00F1', '\u0001').Normalize(NormalizationForm.FormD))
        {
            char c = raw switch { '\u0001' => '\u00F1', '0' => 'o', '1' => 'i', '3' => 'e', '4' => 'a', '5' => 's', '7' => 't', _ => raw };
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                // Only Latin letters lose their accents: in Cyrillic, Japanese or Korean the mark is part of the letter
                if (sb.Length == 0 || sb[^1] >= '\u0250')
                    sb.Append(c);
                continue;
            }
            sb.Append(char.IsLetter(c) ? c : ' ');
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
