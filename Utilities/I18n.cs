using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Centralized translation helper providing type-safe, performant access to SMAPI i18n strings,
/// with optional live LanguageOverride support across all bundled i18n/*.json locales.
/// </summary>
public static class I18n
{
    private static readonly Regex TokenPattern = new(@"\{\{\s*([A-Za-z0-9_.-]+)\s*\}\}", RegexOptions.Compiled);
    private static readonly object SyncLock = new();

    private static ITranslationHelper? _translations;
    private static IModHelper? _helper;
    private static Func<string?>? _overrideGetter;
    private static string _explicitOverride = "auto";

    private static string? _loadedOverrideLang;
    private static Dictionary<string, string>? _overrideDict;
    private static Dictionary<string, string>? _defaultDict;
    private static readonly Dictionary<string, Dictionary<string, string>?> _localeCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every language with a file in the folders of the mod, also the ones that players translate and put there themselves.</summary>
    private static HashSet<string> _inFolders = new(StringComparer.Ordinal);

    public static void Configure(IModHelper helper, Func<string?>? languageOverrideGetter = null)
    {
        _helper = helper;
        _translations = helper?.Translation;
        _overrideGetter = languageOverrideGetter;
        _inFolders = FindInFolders(helper?.DirectoryPath);
        lock (SyncLock)
        {
            _loadedOverrideLang = null;
            _overrideDict = null;
            _defaultDict = null;
            _localeCache.Clear();
        }
    }

    private static HashSet<string> FindInFolders(string? modDir)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(modDir))
            return found;
        foreach (string folder in new[] { Path.Combine(modDir, "i18n"), Path.Combine(modDir, "assets", "locales") })
        {
            if (!Directory.Exists(folder))
                continue;
            foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
                found.Add(Path.GetFileNameWithoutExtension(file));
        }
        found.Remove("default");
        return found;
    }

    /// <summary>What can be chosen in the options: the languages that come with the mod, and after them whatever others are in its folders.</summary>
    public static string[] Choices()
    {
        string[] own = { "auto", "en", "es", "zh", "pt", "ru", "de", "fr", "it", "ja", "ko" };
        return own.Concat(_inFolders.Except(own).Where(static code => NormalizeLanguageCode(code) == code).OrderBy(static code => code, StringComparer.Ordinal)).ToArray();
    }

    /// <summary>The English name of a language, for whoever has to be told which one to speak.</summary>
    public static string EnglishNameOf(string langCode)
    {
        try
        {
            return CultureInfo.GetCultureInfo(langCode).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return langCode;
        }
    }

    public static void SetLanguageOverride(string? langCode)
    {
        string normalized = NormalizeLanguageCode(langCode, allowAuto: true);
        bool changed;
        lock (SyncLock)
        {
            changed = !string.Equals(_explicitOverride, normalized, StringComparison.Ordinal);
            _explicitOverride = normalized;
            if (changed)
            {
                _loadedOverrideLang = null;
                _overrideDict = null;
            }
        }

        AssetLocalizationService.ReloadIfNeeded();
    }

    public static string NormalizeLanguageCode(string? raw, bool allowAuto = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return allowAuto ? "auto" : "en";

        string trimmed = raw.Trim().ToLowerInvariant().Replace('_', '-');
        if (allowAuto && trimmed == "auto")
            return "auto";

        if (trimmed == "zh" || trimmed.StartsWith("zh-"))
            return "zh";

        int dash = trimmed.IndexOf('-');
        string baseLang = dash > 0 ? trimmed[..dash] : trimmed;

        return baseLang switch
        {
            "en" or "es" or "zh" or "pt" or "ru" or "de" or "fr" or "it" or "ja" or "ko" => baseLang,
            _ when _inFolders.Contains(baseLang) => baseLang,
            _ => allowAuto ? "auto" : "en"
        };
    }

    public static string GetActiveLanguageCode()
    {
        string overrideRaw = _explicitOverride;
        if ((string.IsNullOrWhiteSpace(overrideRaw) || overrideRaw == "auto") && _overrideGetter != null)
        {
            overrideRaw = _overrideGetter() ?? "auto";
        }

        string explicitNormalized = NormalizeLanguageCode(overrideRaw, allowAuto: true);
        if (explicitNormalized != "auto")
            return explicitNormalized;

        return ResolveGameLanguageCode();
    }

    private static string ResolveGameLanguageCode()
    {
        switch (LocalizedContentManager.CurrentLanguageCode)
        {
            case LocalizedContentManager.LanguageCode.en: return "en";
            case LocalizedContentManager.LanguageCode.es: return "es";
            case LocalizedContentManager.LanguageCode.zh: return "zh";
            case LocalizedContentManager.LanguageCode.pt: return "pt";
            case LocalizedContentManager.LanguageCode.ru: return "ru";
            case LocalizedContentManager.LanguageCode.de: return "de";
            case LocalizedContentManager.LanguageCode.fr: return "fr";
            case LocalizedContentManager.LanguageCode.it: return "it";
            case LocalizedContentManager.LanguageCode.ja: return "ja";
            case LocalizedContentManager.LanguageCode.ko: return "ko";
        }

        string? locale = _translations?.Locale;
        if (!string.IsNullOrWhiteSpace(locale))
        {
            string normalizedLocale = NormalizeLanguageCode(locale, allowAuto: true);
            if (normalizedLocale != "auto")
                return normalizedLocale;
        }

        return "en";
    }

    private static bool TryGetEffectiveOverrideLang(out string langCode)
    {
        string overrideRaw = _explicitOverride;
        if ((string.IsNullOrWhiteSpace(overrideRaw) || overrideRaw == "auto") && _overrideGetter != null)
        {
            overrideRaw = _overrideGetter() ?? "auto";
        }

        langCode = NormalizeLanguageCode(overrideRaw, allowAuto: true);
        return langCode != "auto" && _helper != null;
    }

    private static string? LookupOverrideRaw(string langCode, string key)
    {
        if (_helper == null) return null;

        lock (SyncLock)
        {
            if (_defaultDict == null)
            {
                _defaultDict = LoadI18nDictionary(_helper.DirectoryPath, "default");
            }

            if (_overrideDict == null || !string.Equals(_loadedOverrideLang, langCode, StringComparison.Ordinal))
            {
                _overrideDict = LoadI18nDictionary(_helper.DirectoryPath, langCode);
                _loadedOverrideLang = langCode;
            }

            if (_overrideDict != null && _overrideDict.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val))
                return val;

            if (_defaultDict != null && _defaultDict.TryGetValue(key, out string? fallbackVal) && !string.IsNullOrWhiteSpace(fallbackVal))
                return fallbackVal;

            return null;
        }
    }

    private static Dictionary<string, string>? LoadI18nDictionary(string modDir, string langCode)
    {
        try
        {
            string filePath = Path.Combine(modDir, "i18n", $"{langCode}.json");
            if (!File.Exists(filePath))
                return null;

            string raw = File.ReadAllText(filePath);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(raw, new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            return parsed != null ? new Dictionary<string, string>(parsed, StringComparer.Ordinal) : null;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[I18n] Failed to load override language '{langCode}': {ex.Message}", LogLevel.Warn);
            return null;
        }
    }

    // N-11: PropertyInfo[] por tipo (los tokens son tipos anonimos estables), evita reflexion por llamada.
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> TokenPropertyCache = new();

    /// <summary>The values that go into a line, whatever they came in: a dictionary or the usual "new { ... }".</summary>
    internal static Dictionary<string, string> ReadTokens(object tokens)
    {
        Dictionary<string, string> lookup;
        if (tokens is IDictionary<string, object?> objDict)
        {
            lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in objDict)
                lookup[kv.Key] = kv.Value?.ToString() ?? string.Empty;
        }
        else if (tokens is IDictionary<string, string> strDict)
        {
            lookup = new Dictionary<string, string>(strDict, StringComparer.OrdinalIgnoreCase);
        }
        else if (tokens is System.Collections.IDictionary anyDict)
        {
            lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry entry in anyDict)
                lookup[entry.Key.ToString() ?? string.Empty] = entry.Value?.ToString() ?? string.Empty;
        }
        else
        {
            var props = TokenPropertyCache.GetOrAdd(tokens.GetType(),
                static t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance));
            lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in props)
            {
                if (!prop.CanRead) continue;
                lookup[prop.Name] = prop.GetValue(tokens)?.ToString() ?? string.Empty;
            }
        }
        return lookup;
    }

    private static string ApplyTokens(string template, object? tokens, string lang)
    {
        if (tokens == null || string.IsNullOrEmpty(template))
            return template;

        Dictionary<string, string> lookup = ReadTokens(tokens);
        string text = TokenPattern.Replace(TextAgreement.Articles(template, lang, lookup), match =>
        {
            string propName = match.Groups[1].Value;
            return lookup.TryGetValue(propName, out string? val) ? InsideSentence(val, template, match.Index, lang) : match.Value;
        });
        return TextAgreement.Finish(text, lang);
    }

    private static readonly ConcurrentDictionary<string, string[]> ParentTitles = new(StringComparer.Ordinal);

    /// <summary>"Oye, papa": in these languages the word that a child uses for its parents has a capital only where a sentence starts.</summary>
    private static string InsideSentence(string value, string template, int at, string lang)
    {
        if (value.Length == 0 || lang is not ("es" or "pt" or "fr" or "it"))
            return value;
        string[] titles = ParentTitles.GetOrAdd(lang, static code => new[] { "grown_child.parent_title.dad", "grown_child.parent_title.mom", "grown_child.parent_title.neutral", "child.title.own.m", "child.title.own.f", "child.title.grand.m", "child.title.grand.f" }
            .Select(who => LookupCachedLocaleRaw(code, who) ?? string.Empty).ToArray());
        if (Array.IndexOf(titles, value) < 0)
            return value;

        int before = at - 1;
        while (before >= 0 && (template[before] is ' ' or '"' or '\'' or '(' or '\u00a1' or '\u00bf' or '\u00ab'))
            before--;
        bool starts = before < 0 || template[before] is '.' or '!' or '?' or '\u2026' or '#' or '^' or '\n' or ':';
        return starts ? value : char.ToLowerInvariant(value[0]) + value[1..];
    }

    /// <summary>The text of a key. The clouds are told what was asked for: that is how a line knows its own mood in any language.</summary>
    public static string Get(string key)
    {
        string text = Find(key);
        Systems.Clouds.CloudMoods.Heard(key, text);
        SpokenLine.FromFile(key, null, text);
        return text;
    }

    public static string Get(string key, object? tokens)
    {
        string text = tokens == null ? Find(key) : Find(key, tokens);
        Systems.Clouds.CloudMoods.Heard(key, text);
        SpokenLine.FromFile(key, tokens, text);
        return text;
    }

    private static string Find(string key)
    {
        string activeLang = GetActiveLanguageCode();
        if (TryGetEffectiveOverrideLang(out string overrideLang))
        {
            string? overridden = LookupOverrideRaw(overrideLang, key);
            if (!string.IsNullOrEmpty(overridden))
                return FontSafeTextSanitizer.Sanitize(overridden, activeLang);
        }

        if (_translations == null) return key;
        var t = _translations.Get(key);
        return t.HasValue() ? FontSafeTextSanitizer.Sanitize(t.ToString(), activeLang) : key;
    }

    private static string Find(string key, object tokens)
    {
        string activeLang = GetActiveLanguageCode();
        if (TryGetEffectiveOverrideLang(out string overrideLang))
        {
            string? overridden = LookupOverrideRaw(overrideLang, key);
            if (!string.IsNullOrEmpty(overridden))
                return FontSafeTextSanitizer.Sanitize(ApplyTokens(overridden, tokens, activeLang), activeLang);
        }

        if (_translations == null) return key;
        var t = _translations.Get(key);
        return t.HasValue() ? FontSafeTextSanitizer.Sanitize(ApplyTokens(t.ToString(), tokens, activeLang), activeLang) : key;
    }

    public static string GetForLanguage(string langCode, string key, object? tokens = null)
    {
        string normalized = NormalizeLanguageCode(langCode, allowAuto: false);
        string? raw = LookupCachedLocaleRaw(normalized, key);
        if (!string.IsNullOrEmpty(raw))
        {
            string rendered = tokens != null ? ApplyTokens(raw, tokens, normalized) : raw;
            return FontSafeTextSanitizer.Sanitize(rendered, normalized);
        }

        return tokens != null ? Get(key, tokens) : Get(key);
    }

    private static string? LookupCachedLocaleRaw(string langCode, string key)
    {
        if (_helper == null) return null;

        lock (SyncLock)
        {
            if (_defaultDict == null)
            {
                _defaultDict = LoadI18nDictionary(_helper.DirectoryPath, "default");
            }

            if (!_localeCache.TryGetValue(langCode, out var dict))
            {
                dict = LoadI18nDictionary(_helper.DirectoryPath, langCode);
                _localeCache[langCode] = dict;
            }

            if (dict != null && dict.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val))
                return val;

            if (_defaultDict != null && _defaultDict.TryGetValue(key, out string? fallbackVal) && !string.IsNullOrWhiteSpace(fallbackVal))
                return fallbackVal;

            return null;
        }
    }

    public static bool Has(string key)
    {
        if (TryGetEffectiveOverrideLang(out string overrideLang))
        {
            if (LookupOverrideRaw(overrideLang, key) != null)
                return true;
        }

        return _translations != null && _translations.Get(key).HasValue();
    }
}
