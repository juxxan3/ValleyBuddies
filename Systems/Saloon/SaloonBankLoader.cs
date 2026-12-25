using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewModdingAPI;

namespace ValleyBuddies.Systems.Saloon;

/// <summary>
/// Modular loader scanning `assets/saloon/{solo,archetypes,venues,duos,trios}/*.json`.
/// Tolerant when optional folders (`duos`, `trios`) are empty or absent; adding future batches
/// requires only dropping new JSON manifests and `i18n` keys without editing C#.
/// </summary>
public sealed class SaloonBankLoader
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly Dictionary<string, List<SaloonSoloEntry>> _soloByNpc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<SaloonSoloEntry>> _archetypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, List<SaloonSoloEntry>>> _venues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<SaloonDuoConversation>> _duosByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SaloonTrioConversation> _trios = new();

    public IReadOnlyDictionary<string, List<SaloonSoloEntry>> SoloByNpc => _soloByNpc;
    public IReadOnlyDictionary<string, List<SaloonSoloEntry>> Archetypes => _archetypes;
    public IReadOnlyDictionary<string, Dictionary<string, List<SaloonSoloEntry>>> Venues => _venues;
    public IReadOnlyDictionary<string, List<SaloonDuoConversation>> DuosByPair => _duosByPair;
    public IReadOnlyList<SaloonTrioConversation> Trios => _trios;

    public int TotalSoloCount { get; private set; }
    public int TotalArchetypeCount { get; private set; }
    public int TotalVenueEntryCount { get; private set; }
    public int TotalDuoCount { get; private set; }
    public int TotalTrioCount { get; private set; }

    public bool IsLoaded => TotalSoloCount > 0 || TotalArchetypeCount > 0 || TotalVenueEntryCount > 0 || TotalDuoCount > 0 || TotalTrioCount > 0;
    public bool HasDuos => TotalDuoCount > 0;
    public bool HasTrios => TotalTrioCount > 0;
    public bool HasVenueBank(string venueKey)
        => !string.IsNullOrWhiteSpace(venueKey) && _venues.TryGetValue(venueKey, out var map) && map.Count > 0;

    public bool TryGetVenueArchetypeEntries(string venueKey, string archetype, out List<SaloonSoloEntry>? entries)
    {
        entries = null;
        if (string.IsNullOrWhiteSpace(venueKey) || !_venues.TryGetValue(venueKey, out var archMap) || archMap.Count == 0)
            return false;

        if (!string.IsNullOrWhiteSpace(archetype) && archMap.TryGetValue(archetype, out var exact) && exact.Count > 0)
        {
            entries = exact;
            return true;
        }

        if (archMap.TryGetValue("chill", out var fallback) && fallback.Count > 0)
        {
            entries = fallback;
            return true;
        }

        return false;
    }

    public static string MakePairKey(string a, string b)
    {
        string left = (a ?? string.Empty).Trim();
        string right = (b ?? string.Empty).Trim();
        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase) <= 0
            ? $"{left}|{right}"
            : $"{right}|{left}";
    }

    public void LoadAll(IModHelper? helper, IMonitor? monitor)
    {
        _soloByNpc.Clear();
        _archetypes.Clear();
        _venues.Clear();
        _duosByPair.Clear();
        _trios.Clear();
        TotalSoloCount = 0;
        TotalArchetypeCount = 0;
        TotalVenueEntryCount = 0;
        TotalDuoCount = 0;
        TotalTrioCount = 0;

        if (helper == null)
            return;

        string rootDir = Path.Combine(helper.DirectoryPath, "assets", "saloon");
        if (!Directory.Exists(rootDir))
        {
            monitor?.Log("[Saloon] Directory 'assets/saloon' not found; modular Saloon banks inactive.", LogLevel.Trace);
            return;
        }

        LoadSoloFolder(Path.Combine(rootDir, "solo"), monitor);
        LoadArchetypesFolder(Path.Combine(rootDir, "archetypes"), monitor);
        LoadVenuesFolder(Path.Combine(rootDir, "venues"), monitor);
        LoadDuosFolder(Path.Combine(rootDir, "duos"), monitor);
        LoadTriosFolder(Path.Combine(rootDir, "trios"), monitor);

        monitor?.Log(
            $"[Saloon] Loaded modular Saloon banks: {TotalSoloCount} solo ({_soloByNpc.Count} NPCs), {TotalArchetypeCount} archetype ({_archetypes.Count} archetypes), {TotalVenueEntryCount} venue ({_venues.Count} venues), {TotalDuoCount} duos, {TotalTrioCount} trios.",
            LogLevel.Info);
    }

    private void LoadSoloFolder(string dir, IMonitor? monitor)
    {
        if (!Directory.Exists(dir))
            return;

        foreach (string path in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string raw = File.ReadAllText(path);
                var pack = JsonSerializer.Deserialize<SaloonSoloPackFile>(raw, JsonOpts);
                if (pack?.Entries == null)
                    continue;

                foreach (var entry in pack.Entries)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Npc) || string.IsNullOrWhiteSpace(entry.TextKey))
                        continue;
                    if (string.IsNullOrWhiteSpace(entry.Id))
                        entry.Id = entry.TextKey;
                    if (entry.Weight <= 0)
                        entry.Weight = 10;

                    string npcKey = entry.Npc.Trim();
                    if (!_soloByNpc.TryGetValue(npcKey, out var list))
                    {
                        list = new List<SaloonSoloEntry>();
                        _soloByNpc[npcKey] = list;
                    }
                    list.Add(entry);
                    TotalSoloCount++;
                }
            }
            catch (Exception ex)
            {
                monitor?.Log($"[Saloon] Failed loading solo bank '{Path.GetFileName(path)}': {ex.Message}", LogLevel.Warn);
            }
        }
    }

    private void LoadArchetypesFolder(string dir, IMonitor? monitor)
    {
        if (!Directory.Exists(dir))
            return;

        foreach (string path in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string raw = File.ReadAllText(path);
                var pack = JsonSerializer.Deserialize<SaloonArchetypePackFile>(raw, JsonOpts);
                if (pack?.Archetypes == null)
                    continue;

                foreach (var kv in pack.Archetypes)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                        continue;

                    string archKey = kv.Key.Trim().ToLowerInvariant();
                    if (!_archetypes.TryGetValue(archKey, out var list))
                    {
                        list = new List<SaloonSoloEntry>();
                        _archetypes[archKey] = list;
                    }

                    foreach (var entry in kv.Value)
                    {
                        if (entry == null || string.IsNullOrWhiteSpace(entry.TextKey))
                            continue;
                        if (string.IsNullOrWhiteSpace(entry.Id))
                            entry.Id = entry.TextKey;
                        if (entry.Weight <= 0)
                            entry.Weight = 10;

                        list.Add(entry);
                        TotalArchetypeCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                monitor?.Log($"[Saloon] Failed loading archetype bank '{Path.GetFileName(path)}': {ex.Message}", LogLevel.Warn);
            }
        }
    }

    private void LoadVenuesFolder(string dir, IMonitor? monitor)
    {
        if (!Directory.Exists(dir))
            return;

        foreach (string path in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string raw = File.ReadAllText(path);
                var pack = JsonSerializer.Deserialize<SaloonVenuePackFile>(raw, JsonOpts);
                if (pack?.Archetypes == null || string.IsNullOrWhiteSpace(pack.Venue))
                    continue;

                string venueKey = pack.Venue.Trim().ToLowerInvariant();
                if (!_venues.TryGetValue(venueKey, out var archMap))
                {
                    archMap = new Dictionary<string, List<SaloonSoloEntry>>(StringComparer.OrdinalIgnoreCase);
                    _venues[venueKey] = archMap;
                }

                foreach (var kv in pack.Archetypes)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                        continue;

                    string archKey = kv.Key.Trim().ToLowerInvariant();
                    if (!archMap.TryGetValue(archKey, out var list))
                    {
                        list = new List<SaloonSoloEntry>();
                        archMap[archKey] = list;
                    }

                    foreach (var entry in kv.Value)
                    {
                        if (entry == null || string.IsNullOrWhiteSpace(entry.TextKey))
                            continue;
                        if (string.IsNullOrWhiteSpace(entry.Id))
                            entry.Id = entry.TextKey;
                        if (entry.Weight <= 0)
                            entry.Weight = 10;

                        list.Add(entry);
                        TotalVenueEntryCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                monitor?.Log($"[Saloon] Failed loading venue bank '{Path.GetFileName(path)}': {ex.Message}", LogLevel.Warn);
            }
        }
    }

    private void LoadDuosFolder(string dir, IMonitor? monitor)
    {
        if (!Directory.Exists(dir))
            return;

        foreach (string path in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string raw = File.ReadAllText(path);
                var pack = JsonSerializer.Deserialize<SaloonDuoPackFile>(raw, JsonOpts);
                if (pack?.Duos == null)
                    continue;

                foreach (var duo in pack.Duos)
                {
                    if (duo == null
                        || string.IsNullOrWhiteSpace(duo.NpcA)
                        || string.IsNullOrWhiteSpace(duo.NpcB)
                        || duo.Turns == null
                        || duo.Turns.Count < 2)
                        continue;

                    if (string.IsNullOrWhiteSpace(duo.Id))
                        duo.Id = $"saloon_duo_{TotalDuoCount + 1}";
                    if (duo.Weight <= 0)
                        duo.Weight = 10;

                    string pairKey = MakePairKey(duo.NpcA, duo.NpcB);
                    if (!_duosByPair.TryGetValue(pairKey, out var list))
                    {
                        list = new List<SaloonDuoConversation>();
                        _duosByPair[pairKey] = list;
                    }
                    list.Add(duo);
                    TotalDuoCount++;
                }
            }
            catch (Exception ex)
            {
                monitor?.Log($"[Saloon] Failed loading duo bank '{Path.GetFileName(path)}': {ex.Message}", LogLevel.Warn);
            }
        }
    }

    private void LoadTriosFolder(string dir, IMonitor? monitor)
    {
        if (!Directory.Exists(dir))
            return;

        foreach (string path in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string raw = File.ReadAllText(path);
                var pack = JsonSerializer.Deserialize<SaloonTrioPackFile>(raw, JsonOpts);
                if (pack?.Trios == null)
                    continue;

                foreach (var trio in pack.Trios)
                {
                    if (trio == null
                        || string.IsNullOrWhiteSpace(trio.NpcA)
                        || string.IsNullOrWhiteSpace(trio.NpcB)
                        || string.IsNullOrWhiteSpace(trio.NpcC)
                        || trio.Turns == null
                        || trio.Turns.Count < 2)
                        continue;

                    if (string.IsNullOrWhiteSpace(trio.Id))
                        trio.Id = $"saloon_trio_{TotalTrioCount + 1}";
                    if (trio.Weight <= 0)
                        trio.Weight = 10;

                    _trios.Add(trio);
                    TotalTrioCount++;
                }
            }
            catch (Exception ex)
            {
                monitor?.Log($"[Saloon] Failed loading trio bank '{Path.GetFileName(path)}': {ex.Message}", LogLevel.Warn);
            }
        }
    }
}
