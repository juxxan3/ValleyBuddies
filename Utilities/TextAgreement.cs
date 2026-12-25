using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Makes a sentence agree with the words and numbers that are put into it, so nobody reads "1 day(s)", "a Amethyst",
/// "este Máscara dorada" or "리아이(가)". Translators keep writing the usual shorthand; this class resolves it:
/// <list type="bullet">
/// <item>"{{n}} day(s)", "{{n}} Tag(e)", "{{n}} giorno/i", "{{n}} item(ns)": by the number before it.</item>
/// <item>"a {{item}}" in English and "este / un / el / del / nuevo {{item}}" in Spanish: by the word that goes in.</item>
/// <item>"이(가)", "을(를)", "은(는)", "와(과)", "(으)로" in Korean: by the last syllable before it.</item>
/// </list>
/// A shorthand that has nothing to agree with stays as it was written.
/// </summary>
internal static class TextAgreement
{
    private const string Thing = "itemName|giftName|fishName|rodName|item|building|buildingName";

    private static readonly Regex EnglishArticle = new(@"\b(?<a>[Aa])n?(?<gap> \{\{\s*(?<token>[A-Za-z0-9_.-]+)\s*\}\})", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SpanishArticle = new(@"\b(?<a>[Ee]ste|[Ee]se|[Uu]n|[Ee]l|[Dd]el|[Aa]l|[Nn]uevo)(?<gap> \{\{\s*(?<token>" + Thing + @")\s*\}\})", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Plural = new(@"(?<=\p{L})(?:\((?<p>s|es|e|en|n|er|x|ns|is|ões)\)|/(?<p>i)(?!\p{L}))", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex KoreanParticle = new(@"이\(가\)|을\(를\)|은\(는\)|와\(과\)|과\(와\)|\(이\)가|\(을\)를|\(은\)는|\(으\)로", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // ------------------------------------------------------------------ before the tokens go in
    /// <summary>Articles look at the word that is about to take the place of the token next to them.</summary>
    internal static string Articles(string template, string lang, IReadOnlyDictionary<string, string> values)
    {
        Regex? article = lang switch
        {
            "en" => EnglishArticle,
            "es" => SpanishArticle,
            _ => null
        };
        if (article == null || template.IndexOf(" {{", StringComparison.Ordinal) < 0)
            return template;

        return article.Replace(template, match =>
        {
            if (!values.TryGetValue(match.Groups["token"].Value, out string? word) || string.IsNullOrWhiteSpace(word))
                return match.Value;
            string written = match.Groups["a"].Value;
            string agreed = lang == "en" ? written + (SoundsLikeVowel(word) ? "n" : string.Empty) : SpanishForm(written, word);
            return agreed + match.Groups["gap"].Value;
        });
    }

    // ------------------------------------------------------------------ once the tokens are in
    internal static string Finish(string text, string lang)
    {
        if (lang == "ko")
            return text.IndexOf(')') < 0 ? text : KoreanParticle.Replace(text, match => Particle(text, match));
        if (text.IndexOf('(') < 0 && (lang != "it" || text.IndexOf('/') < 0))
            return text;

        StringBuilder? done = null;
        int copied = 0;
        foreach (Match match in Plural.Matches(text))
        {
            if (!TryNumberBefore(text, match.Index, out bool one, lang))
                continue;

            string ending = match.Groups["p"].Value;
            int stem = match.Index;
            string put;
            switch (ending)
            {
                case "i":                       // giorno/i
                    stem = one ? stem : stem - 1;
                    put = one ? string.Empty : "i";
                    break;
                case "s" when lang == "de":     // entfernte(s) Gebäude: the ending belongs to the singular
                    put = one ? "s" : string.Empty;
                    break;
                case "ns" or "is":              // item(ns), animal(is): the last letter gives way
                    stem = one ? stem : stem - 1;
                    put = one ? string.Empty : ending;
                    break;
                case "ões":                     // plantação(ões)
                    stem = one ? stem : stem - 2;
                    put = one ? string.Empty : ending;
                    break;
                default:
                    put = one ? string.Empty : ending;
                    break;
            }

            done ??= new StringBuilder(text.Length);
            done.Append(text, copied, stem - copied).Append(put);
            copied = match.Index + match.Length;
        }

        return done == null ? text : done.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The nearest whole number before a word, inside the same sentence.</summary>
    private static bool TryNumberBefore(string text, int index, out bool one, string lang)
    {
        one = false;
        for (int i = index - 1; i >= 0 && index - i < 80; i--)
        {
            char c = text[i];
            if (char.IsDigit(c))
            {
                int end = i + 1;
                while (i > 0 && (char.IsDigit(text[i - 1]) || (text[i - 1] is '.' or ',' && i > 1 && char.IsDigit(text[i - 2]))))
                    i--;
                if (!long.TryParse(text.Substring(i, end - i).Replace(".", string.Empty).Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out long number))
                    return false;
                one = number == 1 || (number == 0 && lang is "fr" or "pt");
                return true;
            }
            if (c is '.' or '!' or '?' or '^' or '\n' or ';' or '#')
                return false;
        }
        return false;
    }

    // ------------------------------------------------------------------ English
    private static bool SoundsLikeVowel(string word)
    {
        string w = word.TrimStart('"', '\'', ' ');
        if (w.Length == 0 || !"aeiouAEIOU".Contains(w[0]))
            return false;
        return !(w.StartsWith("uni", StringComparison.OrdinalIgnoreCase) || w.StartsWith("use", StringComparison.OrdinalIgnoreCase)
            || w.StartsWith("eu", StringComparison.OrdinalIgnoreCase) || w.StartsWith("one ", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ Spanish
    private static readonly HashSet<string> SpanishMasculineInA = new(StringComparer.Ordinal)
        { "ectoplasma", "mapa", "mapamundi", "sistema", "planeta", "dia", "clima", "tema", "poema", "drama", "salvavidas", "tirachinas", "as" };
    private static readonly HashSet<string> SpanishSingularInS = new(StringComparer.Ordinal)
        { "salvavidas", "tirachinas", "as", "pararrayos", "espantapajaros", "cazatesoros", "creacebos", "sacacorchos", "abrelatas", "paraguas", "anis", "cactus", "trilobites", "kris", "tres" };
    private static readonly HashSet<string> SpanishFeminine = new(StringComparer.Ordinal)
        { "base", "carne", "ciudad", "clave", "col", "coliflor", "flor", "foto", "imagen", "leche", "llave", "luz", "mano", "miel", "moto", "nieve", "noche", "nube", "nuez", "piel", "raiz", "red", "sal", "sarten", "señal", "torre", "voz" };
    /// <summary>Feminine words that begin with a stressed "a" keep "el" and "un": el agua, un hacha.</summary>
    private static readonly HashSet<string> SpanishStressedA = new(StringComparer.Ordinal)
        { "agua", "aguila", "ala", "alga", "alma", "ancla", "anfora", "arma", "arpa", "ave", "hacha" };

    private static string SpanishForm(string article, string thing)
    {
        string word = FirstWord(thing);
        if (word.Length == 0)
            return article;

        bool plural = word.EndsWith('s') && !SpanishSingularInS.Contains(word);
        string single = !plural ? word
            : word.EndsWith("ces", StringComparison.Ordinal) ? word[..^3] + "z"
            : word.EndsWith("es", StringComparison.Ordinal) && !SpanishFeminine.Contains(word[..^1]) ? word[..^2]
            : word[..^1];
        bool feminine = SpanishFeminine.Contains(single)
            || (single.EndsWith('a') && !SpanishMasculineInA.Contains(single))
            || single.EndsWith("cion", StringComparison.Ordinal) || single.EndsWith("sion", StringComparison.Ordinal)
            || single.EndsWith("dad", StringComparison.Ordinal) || single.EndsWith("tad", StringComparison.Ordinal);
        if (!feminine && !plural)
            return article;

        bool capital = char.IsUpper(article[0]);
        bool keepsEl = feminine && !plural && SpanishStressedA.Contains(single);
        string agreed = article.ToLowerInvariant() switch
        {
            "este" => plural ? (feminine ? "estas" : "estos") : "esta",
            "ese" => plural ? (feminine ? "esas" : "esos") : "esa",
            "nuevo" => plural ? (feminine ? "nuevas" : "nuevos") : "nueva",
            "un" => plural ? (feminine ? "unas" : "unos") : keepsEl ? "un" : "una",
            "el" => plural ? (feminine ? "las" : "los") : keepsEl ? "el" : "la",
            "del" => plural ? (feminine ? "de las" : "de los") : keepsEl ? "del" : "de la",
            "al" => plural ? (feminine ? "a las" : "a los") : keepsEl ? "al" : "a la",
            _ => article
        };
        return capital ? char.ToUpperInvariant(agreed[0]) + agreed[1..] : agreed;
    }

    /// <summary>The noun of the name, in lower case and without accents ("Gran árbol" is judged by "arbol").</summary>
    private static string FirstWord(string thing)
    {
        foreach (string part in thing.Split(new[] { ' ', '-', '/', '(', '"' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var plain = new StringBuilder(part.Length);
            foreach (char c in part.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (c == '\u0303')
                {
                    if (plain.Length > 0 && plain[^1] == 'n')
                        plain[^1] = 'ñ';
                }
                else if (char.IsLetter(c))
                {
                    plain.Append(c);
                }
            }
            string word = plain.ToString();
            if (word.Length > 0 && word is not ("gran" or "mini" or "super"))
                return word;
        }
        return string.Empty;
    }

    // ------------------------------------------------------------------ Korean
    private static string Particle(string text, Match match)
    {
        int i = match.Index - 1;
        while (i >= 0 && (char.IsWhiteSpace(text[i]) || "\"'”’)]}>".Contains(text[i])))
            i--;
        if (i < 0)
            return match.Value;

        bool closed = EndsClosed(text[i], out bool endsInL);
        return match.Value switch
        {
            "이(가)" or "(이)가" => closed ? "이" : "가",
            "을(를)" or "(을)를" => closed ? "을" : "를",
            "은(는)" or "(은)는" => closed ? "은" : "는",
            "와(과)" or "과(와)" => closed ? "과" : "와",
            _ => closed && !endsInL ? "으로" : "로"
        };
    }

    /// <summary>Whether a syllable, a digit or a Latin letter is read with a final consonant in Korean.</summary>
    private static bool EndsClosed(char c, out bool endsInL)
    {
        endsInL = false;
        if (c is >= '\uAC00' and <= '\uD7A3')
        {
            int final = (c - 0xAC00) % 28;
            endsInL = final == 8;
            return final != 0;
        }
        if (char.IsDigit(c))
        {
            endsInL = c is '1' or '7' or '8';
            return c is '0' or '1' or '3' or '6' or '7' or '8';
        }
        char low = char.ToLowerInvariant(c);
        endsInL = low == 'l';
        return low is 'b' or 'c' or 'k' or 'l' or 'm' or 'n' or 'p' or 't';
    }
}
