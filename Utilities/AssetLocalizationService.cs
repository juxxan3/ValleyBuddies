using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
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
        string lang = I18n.GetActiveLanguageCode();

        if (lang == "es")
            return FontSafeTextSanitizer.Sanitize(!string.IsNullOrWhiteSpace(esText) ? esText : (enText ?? string.Empty), lang);

        if (lang == "en")
            return FontSafeTextSanitizer.Sanitize(!string.IsNullOrWhiteSpace(enText) ? enText : (esText ?? string.Empty), lang);

        if (!string.IsNullOrWhiteSpace(enText))
        {
            EnsureLoadedForLanguage(lang);

            Dictionary<string, string>? exact;
            Dictionary<string, string>? trimmed;
            lock (SyncLock)
            {
                exact = string.Equals(_loadedLang, lang, StringComparison.Ordinal) ? _exactMap : null;
                trimmed = string.Equals(_loadedLang, lang, StringComparison.Ordinal) ? _trimmedMap : null;
            }

            if (exact != null && exact.TryGetValue(enText, out string? translated) && !string.IsNullOrWhiteSpace(translated))
                return FontSafeTextSanitizer.Sanitize(translated, lang);

            string trimmedKey = enText.Trim();
            if (trimmed != null && trimmedKey.Length > 0 && trimmed.TryGetValue(trimmedKey, out string? trimmedTranslated) && !string.IsNullOrWhiteSpace(trimmedTranslated))
                return FontSafeTextSanitizer.Sanitize(trimmedTranslated, lang);
        }

        return FontSafeTextSanitizer.Sanitize(!string.IsNullOrWhiteSpace(enText) ? enText : (esText ?? string.Empty), lang);
    }

    public static string[] ResolveList(IReadOnlyList<string>? enList, IReadOnlyList<string>? esList = null)
    {
        int enCount = enList?.Count ?? 0;
        int esCount = esList?.Count ?? 0;
        int count = Math.Max(enCount, esCount);
        if (count == 0)
            return Array.Empty<string>();

        var result = new string[count];
        for (int i = 0; i < count; i++)
        {
            string? enItem = i < enCount ? enList![i] : null;
            string? esItem = i < esCount ? esList![i] : null;
            result[i] = Resolve(enItem, esItem);
        }
        return result;
    }

    public static string? ResolveChoice(Dictionary<string, string>? map)
    {
        if (map == null || map.Count == 0)
            return null;

        string lang = I18n.GetActiveLanguageCode();
        if (map.TryGetValue(lang, out string? direct) && !string.IsNullOrWhiteSpace(direct))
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

    /// <summary>Raw farm name (language-neutral), or the generic localized label when unnamed.</summary>
    public static string ResolveFarmNameOrDefault(string? rawFarmName, string? langCode)
        => string.IsNullOrWhiteSpace(rawFarmName) ? GetFarmDefaultLabel(langCode) : rawFarmName.Trim();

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
