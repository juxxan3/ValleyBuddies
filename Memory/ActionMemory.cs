using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Memory;

/// <summary>Persistent per-NPC statistics for the Companion Memory Journal (v6.4.0, 100% save-safe).</summary>
public sealed class CompanionStatsRecord
{
    public int DaysTogether { get; set; }
    public int OutingsCount { get; set; }
    public int PicnicsCount { get; set; }
    public int MineFloorsExplored { get; set; }
    public int FarmTasksHelped { get; set; }
    public int GiftsWitnessed { get; set; }
    public string LastLocationName { get; set; } = string.Empty;
    public string LastActivityDate { get; set; } = string.Empty;
    public int LastDayTogetherTotalDays { get; set; } = -1;
}

/// <summary>Persistent per-save tracking: daily action counts, agreed meetings, NPC job history, and Companion Journal stats.</summary>
public sealed class ActionMemory
{
    private readonly IModHelper _helper;
    private readonly IMonitor   _monitor;
    private SaveData            _data = new();
    private bool                _loadFailed;
    private bool                _loadFailedWarned;
    private bool                _hasExplicitMutation;

    public ActionMemory(IModHelper helper, IMonitor monitor)
    {
        _helper  = helper;
        _monitor = monitor;
    }

    // ── Persistence ───────────────────────────────────────────────

    public void Load()
    {
        if (!Context.IsMainPlayer)
        {
            // v9.3.5 Split-Screen: secondary screens share this singleton with the local Host; never wipe Host's _data!
            if (!Context.IsSplitScreen)
                _data = new SaveData();
            return;
        }

        _loadFailed = false;
        _loadFailedWarned = false;
        _hasExplicitMutation = false;

        try
        {
            _data = _helper.Data.ReadSaveData<SaveData>("ValleyBuddies.Save") ?? new SaveData();
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            _data = new SaveData();
            _monitor.Log($"[ActionMemory] Failed to read SaveData (quarantine enabled to prevent overwriting save): {ex.Message}", LogLevel.Warn);
        }

        _data.DailyActionCounts = new Dictionary<string, int>(
            _data.DailyActionCounts ?? new Dictionary<string, int>(),
            StringComparer.OrdinalIgnoreCase);
        _data.History = new Dictionary<string, List<string>>(
            _data.History ?? new Dictionary<string, List<string>>(),
            StringComparer.OrdinalIgnoreCase);
        _data.Stats = new Dictionary<string, CompanionStatsRecord>(
            _data.Stats ?? new Dictionary<string, CompanionStatsRecord>(),
            StringComparer.OrdinalIgnoreCase);
    }

    public void Save()
    {
        if (!Context.IsMainPlayer)
            return;

        if (_loadFailed && !_hasExplicitMutation)
        {
            if (!_loadFailedWarned)
            {
                _loadFailedWarned = true;
                _monitor.Log("[ActionMemory] Skipping SaveData write because initial load failed (quarantine active to protect player save).", LogLevel.Warn);
            }
            return;
        }

        try { _helper.Data.WriteSaveData("ValleyBuddies.Save", _data); }
        catch (Exception ex) { _monitor.Log("Save failed: " + ex.Message, LogLevel.Warn); }
    }

    public void Clear()
    {
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
            return;
        _data = new SaveData();
        _loadFailed = false;
        _loadFailedWarned = false;
        _hasExplicitMutation = false;
    }

    public void ResetDaily()
    {
        _data.DailyActionCounts.Clear();
    }

    // ── Action count tracking ─────────────────────────────────────

    // ── History ───────────────────────────────────────────────────

    public void RecordEvent(string npcName, string description)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(description))
            return;

        if (!_data.History.TryGetValue(npcName, out var list))
            _data.History[npcName] = list = new List<string>();
        if (list.Count > 20) list.RemoveAt(0);
        list.Add($"[Day {Game1.dayOfMonth}] {description}");
        _hasExplicitMutation = true;
    }

    public List<string> GetRecentEvents(string npcName, int max = 5)
    {
        if (!string.IsNullOrWhiteSpace(npcName) && _data.History.TryGetValue(npcName, out var list) && list.Count > 0)
        {
            int start = Math.Max(0, list.Count - max);
            return list.GetRange(start, list.Count - start);
        }
        return new List<string>();
    }

    // ── Companion Journal Statistics (v6.4.0) ─────────────────────

    private static string FormatCurrentGameDate()
    {
        try
        {
            string season = Game1.CurrentSeasonDisplayName;
            if (string.IsNullOrWhiteSpace(season))
                season = Game1.currentSeason ?? string.Empty;
            return $"{season} {Game1.dayOfMonth}, Y{Game1.year}";
        }
        catch
        {
            return $"Day {Game1.dayOfMonth}, Y{Game1.year}";
        }
    }

    private CompanionStatsRecord GetOrCreateStats(string npcName)
    {
        if (!_data.Stats.TryGetValue(npcName, out var rec) || rec == null)
        {
            rec = new CompanionStatsRecord();
            _data.Stats[npcName] = rec;
        }
        _hasExplicitMutation = true;
        return rec;
    }

    private static void TouchLocationAndDate(CompanionStatsRecord rec, string? locationName)
    {
        if (!string.IsNullOrWhiteSpace(locationName))
            rec.LastLocationName = locationName;
        rec.LastActivityDate = FormatCurrentGameDate();
    }

    public void RecordDayTogether(string npcName, string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        var rec = GetOrCreateStats(npcName);
        int today = Game1.Date?.TotalDays ?? Game1.dayOfMonth;
        if (rec.LastDayTogetherTotalDays != today)
        {
            rec.LastDayTogetherTotalDays = today;
            rec.DaysTogether++;
        }
        TouchLocationAndDate(rec, locationName);
    }

    public void RecordOutingCompleted(string npcName, string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        var rec = GetOrCreateStats(npcName);
        rec.OutingsCount++;
        TouchLocationAndDate(rec, locationName);
    }

    public void RecordPicnicCompleted(string npcName, string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        var rec = GetOrCreateStats(npcName);
        rec.PicnicsCount++;
        TouchLocationAndDate(rec, locationName);
    }

    public void RecordMineFloorExplored(string npcName, string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        var rec = GetOrCreateStats(npcName);
        rec.MineFloorsExplored++;
        TouchLocationAndDate(rec, locationName);
    }

    public void RecordFarmTaskHelped(string npcName, string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        var rec = GetOrCreateStats(npcName);
        rec.FarmTasksHelped++;
        TouchLocationAndDate(rec, locationName);
    }

    public void RecordGiftWitnessed(string npcName, string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        var rec = GetOrCreateStats(npcName);
        rec.GiftsWitnessed++;
        TouchLocationAndDate(rec, locationName);
    }

    public CompanionStatsRecord? GetStats(string npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return null;
        return _data.Stats.TryGetValue(npcName, out var rec) ? rec : null;
    }

    public List<(string NpcName, CompanionStatsRecord Stats)> GetAllStatsSnapshot()
    {
        var result = new List<(string, CompanionStatsRecord)>(_data.Stats.Count);
        foreach (var kv in _data.Stats)
        {
            if (kv.Value != null)
                result.Add((kv.Key, kv.Value));
        }
        return result;
    }

    public HashSet<string> GetAllTrackedNpcNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in _data.Stats.Keys) set.Add(k);
        foreach (var k in _data.History.Keys) set.Add(k);
        return set;
    }

    private sealed class SaveData
    {
        public Dictionary<string, int>                  DailyActionCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>>         History           { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, CompanionStatsRecord> Stats             { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
