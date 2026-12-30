using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using StardewModdingAPI;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Extensible localization layer for narrative JSON assets under assets/locales/{lang}.json.
/// Maps exact English templates to localized strings on demand with safe fallback to EN/ES.
/// </summary>
public static class AssetLocalizationService
{
    private static readonly object SyncLock = new();
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static IModHelper? _helper;
    private static IMonitor? _monitor;
    private static string? _loadedLang;
    private static Dictionary<string, string>? _exactMap;
    private static Dictionary<string, string>? _trimmedMap;

    public static void Initialize(IModHelper helper, IMonitor? monitor = null)
    {
        _helper = helper;
        _monitor = monitor;
        ReloadIfNeeded();
    }

    public static void ReloadIfNeeded()
    {
        lock (SyncLock)
        {
            _loadedLang = null;
            _exactMap = null;
            _trimmedMap = null;
        }
    }

    public static string Resolve(string? enText, string? esText = null)
    {
        string line = Find(enText, esText);
        SpokenLine.FromStreet(enText, line);
        return line;
    }

    private static string Find(string? enText, string? esText)
    {
        string lang = I18n.GetActiveLanguageCode();

        if (lang == "en")
            return FontSafeTextSanitizer.Sanitize(!string.IsNullOrWhiteSpace(enText) ? enText : (esText ?? string.Empty), lang);

        if (FromOverlay(enText, lang) is { } translated)
            return FontSafeTextSanitizer.Sanitize(translated, lang);

        // Spanish travels with the line itself; assets/locales/es.json only carries the ones that were written again
        if (lang == "es" && !string.IsNullOrWhiteSpace(esText))
            return FontSafeTextSanitizer.Sanitize(esText, lang);

        return FontSafeTextSanitizer.Sanitize(!string.IsNullOrWhiteSpace(enText) ? enText : (esText ?? string.Empty), lang);
    }

    /// <summary>What assets/locales/{lang}.json says for this English line, or nothing.</summary>
    private static string? FromOverlay(string? enText, string lang)
    {
        if (string.IsNullOrWhiteSpace(enText))
            return null;

        EnsureLoadedForLanguage(lang);

        Dictionary<string, string>? exact;
        Dictionary<string, string>? trimmed;
        lock (SyncLock)
        {
            exact = string.Equals(_loadedLang, lang, StringComparison.Ordinal) ? _exactMap : null;
            trimmed = string.Equals(_loadedLang, lang, StringComparison.Ordinal) ? _trimmedMap : null;
        }

        if (exact != null && exact.TryGetValue(enText, out string? translated) && !string.IsNullOrWhiteSpace(translated))
            return translated;

        return trimmed != null && trimmed.TryGetValue(enText.Trim(), out string? trimmedTranslated) && !string.IsNullOrWhiteSpace(trimmedTranslated) ? trimmedTranslated : null;
    }

    public static string? ResolveChoice(Dictionary<string, string>? map)
    {
        if (map == null || map.Count == 0)
            return null;

        string lang = I18n.GetActiveLanguageCode();
        if (lang != "es" && map.TryGetValue(lang, out string? direct) && !string.IsNullOrWhiteSpace(direct))
            return FontSafeTextSanitizer.Sanitize(direct, lang);

        map.TryGetValue("en", out string? enVal);
        map.TryGetValue("es", out string? esVal);

        string resolved = Resolve(enVal, esVal);
        if (!string.IsNullOrWhiteSpace(resolved))
            return resolved;

        foreach (var val in map.Values)
        {
            if (!string.IsNullOrWhiteSpace(val))
                return FontSafeTextSanitizer.Sanitize(val, lang);
        }

        return null;
    }

    // ───── Localized fallbacks for narrative asset tokens ({farm}, {farmer}, {taskA}/{taskB}, {pet}) ─────
    // Backed by i18n/*.json (11/11 parity) so no asset service hardcodes EN/ES/ZH-only literals.

    /// <summary>Generic "the farm" label in the requested language (used when the farm has no name).</summary>
    public static string GetFarmDefaultLabel(string? langCode)
        => I18n.GetForLanguage(I18n.NormalizeLanguageCode(langCode), "asset.token.farm_default");

    /// <summary>Full farm label ("X Farm" / "a Fazenda X" / "X农场"...), or the generic label when unnamed.</summary>
    public static string FormatFarmLabel(string? rawFarmName, string? langCode)
    {
        if (string.IsNullOrWhiteSpace(rawFarmName))
            return GetFarmDefaultLabel(langCode);
        return I18n.GetForLanguage(I18n.NormalizeLanguageCode(langCode), "asset.token.farm_named", new { farmName = rawFarmName.Trim() });
    }

    /// <summary>"How is everything at {farm}?": people say "in Italian, alla fattoria", "in Portuguese, na Fazenda", and never "a la" or "em a".</summary>
    private static readonly Regex ItalianFarm = new(@"\b(?<w>[Aa]|[Dd]i|[Dd]a|[Ii]n|[Ss]u) la (?=fattoria\b)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PortugueseFarm = new(@"\b(?<w>[Ee]m|[Dd]e|[Pp]or|[Aa]|[Nn]a|[Dd]a|[Pp]ela|[Aa\u00e0]) a (?=[Ff]azenda\b)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex RussianFarm = new(@"(?:\bферм\w*|\bимени\w+),?\s+[""']?$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private const string RussianWord = "ферма ";

    private static string JoinFarm(string text)
    {
        if (text.Contains(" la fattoria", StringComparison.Ordinal))
            text = ItalianFarm.Replace(text, static m => m.Groups["w"].Value switch { "a" => "alla ", "A" => "Alla ", "di" => "della ", "Di" => "Della ", "da" => "dalla ", "Da" => "Dalla ", "in" => "nella ", "In" => "Nella ", "su" => "sulla ", _ => "Sulla " });
        else if (text.Contains("azenda", StringComparison.Ordinal))
            text = PortugueseFarm.Replace(text, static m => m.Groups["w"].Value switch { "em" => "na ", "Em" => "Na ", "de" => "da ", "De" => "Da ", "por" => "pela ", "Por" => "Pela ", "a" => "\u00e0 ", "A" => "\u00c0 ", var other => other + " " });
        return text;
    }

    /// <summary>
    /// Puts a token into a line. "la granja Luna" becomes "La granja Luna" where it opens a sentence; the names people chose
    /// for themselves stay as they were written.
    /// </summary>
    public static string PutToken(string text, string token, string? value)
    {
        value ??= string.Empty;
        if (value.Length == 0 || !char.IsLower(value[0]) || !string.Equals(token, "{farm}", StringComparison.OrdinalIgnoreCase))
            return text.Replace(token, value, StringComparison.OrdinalIgnoreCase);

        string capital = char.ToUpperInvariant(value[0]) + value[1..];
        bool isRussian = value.StartsWith(RussianWord, StringComparison.Ordinal);
        string put = value;
        for (int at = text.IndexOf(token, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(token, at + put.Length, StringComparison.OrdinalIgnoreCase))
        {
            // in Russian the word changes with the sentence, so many lines already bring it: "на ферме {farm}"
            put = isRussian && RussianFarm.IsMatch(text[..at]) ? value[RussianWord.Length..] : OpensSentence(text, at) ? capital : value;
            text = string.Concat(text.AsSpan(0, at), put, text.AsSpan(at + token.Length));
        }
        return JoinFarm(text);
    }

    private static bool OpensSentence(string text, int at)
    {
        bool mark = false;
        for (int i = at - 1; i >= 0; i--)
        {
            char letter = text[i];
            if (letter is '\u00a1' or '\u00bf')
                mark = true;
            else if (letter == '.')
                return mark || i == 0 || text[i - 1] != '.'; // "Well... the farm" goes on, "Well. The farm" does not
            else if (!char.IsWhiteSpace(letter) && letter is not ('"' or '\'' or '('))
                return letter is '!' or '?';
        }
        return true;
    }

    public static string GetFarmerFallback(string? langCode)
        => I18n.GetForLanguage(I18n.NormalizeLanguageCode(langCode), "asset.token.farmer_default");

    public static string GetChoresFallback(string? langCode)
        => I18n.GetForLanguage(I18n.NormalizeLanguageCode(langCode), "asset.token.chores_default");

    public static string GetPetFallback(string? langCode)
        => I18n.GetForLanguage(I18n.NormalizeLanguageCode(langCode), "asset.token.pet_default");

    private static void EnsureLoadedForLanguage(string lang)
    {
        if (_helper == null || string.IsNullOrWhiteSpace(lang))
            return;

        lock (SyncLock)
        {
            if (string.Equals(_loadedLang, lang, StringComparison.Ordinal))
                return;

            _loadedLang = lang;
            _exactMap = null;
            _trimmedMap = null;

            try
            {
                string localePath = Path.Combine(_helper.DirectoryPath, "assets", "locales", $"{lang}.json");
                if (!File.Exists(localePath))
                {
                    // Logged once per language switch (cached via _loadedLang): explains English fallback in bug reports.
                    _monitor?.Log($"[AssetLocalization] No assets/locales/{lang}.json overlay bundled; narrative bubbles fall back to English for '{lang}'.", LogLevel.Debug);
                    return;
                }

                string raw = File.ReadAllText(localePath);
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(raw, JsonOpts);
                if (parsed == null || parsed.Count == 0)
                    return;

                var exact = new Dictionary<string, string>(parsed.Count, StringComparer.Ordinal);
                var trimmed = new Dictionary<string, string>(parsed.Count, StringComparer.Ordinal);
                foreach (var (key, value) in parsed)
                {
                    if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
                        continue;

                    exact[key] = value;
                    string tk = key.Trim();
                    if (!trimmed.ContainsKey(tk))
                        trimmed[tk] = value;
                }

                _exactMap = exact;
                _trimmedMap = trimmed;
                _monitor?.Log($"[AssetLocalization] Loaded {exact.Count} localized asset lines for '{lang}'.", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[AssetLocalization] Failed loading assets/locales/{lang}.json: {ex.Message}", LogLevel.Warn);
            }
        }
    }
}
