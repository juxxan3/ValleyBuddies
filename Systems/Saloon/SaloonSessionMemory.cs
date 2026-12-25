using System;
using System.Collections.Generic;
using StardewValley;

namespace ValleyBuddies.Systems.Saloon;

/// <summary>
/// Two-tier anti-repetition memory for Stardrop Saloon &amp; multi-venue Co-op atmosphere:
/// 1. `VisitSeenByLoc`: per-location visit sets guaranteeing zero repeats during a single visit while unseen lines remain,
///    without Co-op farmers in different venues resetting each other's memory.
/// 2. `RollingRecentNights`: remembers the last 3 nights of the current session so consecutive nights feel fresh.
/// </summary>
public sealed class SaloonSessionMemory
{
    public const int RollingNightsCapacity = 3;
    private const string DefaultLocationKey = "Saloon";

    private readonly Dictionary<string, HashSet<string>> _visitSeenByLoc = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tonightAccumulatedIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<HashSet<string>> _rollingRecentNights = new();

    public int VisitSeenCount
    {
        get
        {
            int total = 0;
            foreach (var set in _visitSeenByLoc.Values)
                total += set.Count;
            return total;
        }
    }

    public int RollingNightBucketsCount => _rollingRecentNights.Count;

    private static string NormalizeLocKey(string? locationKey)
        => string.IsNullOrWhiteSpace(locationKey) ? DefaultLocationKey : locationKey;

    public bool HasSeenThisVisit(string? id)
        => HasSeenThisVisit(DefaultLocationKey, id);

    public bool HasSeenThisVisit(string? locationKey, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;
        return _visitSeenByLoc.TryGetValue(NormalizeLocKey(locationKey), out var set) && set.Contains(id);
    }

    public bool HasSeenRecently(string? id)
        => HasSeenRecently(DefaultLocationKey, id);

    public bool HasSeenRecently(string? locationKey, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        if (HasSeenThisVisit(locationKey, id))
            return true;

        foreach (var bucket in _rollingRecentNights)
        {
            if (bucket.Contains(id))
                return true;
        }

        return false;
    }

    public void RecordShown(string? id)
        => RecordShown(DefaultLocationKey, id);

    public void RecordShown(string? locationKey, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        string key = NormalizeLocKey(locationKey);
        if (!_visitSeenByLoc.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _visitSeenByLoc[key] = set;
        }
        set.Add(id);
        _tonightAccumulatedIds.Add(id);
    }

    /// <summary>
    /// Resets per-visit memory for a specific venue (or all venues when <paramref name="locationKey"/> is null).
    /// </summary>
    public void ResetVisit(string? locationKey = null)
    {
        if (string.IsNullOrWhiteSpace(locationKey))
            _visitSeenByLoc.Clear();
        else
            _visitSeenByLoc.Remove(locationKey);
    }

    /// <summary>
    /// Rolls today's shown IDs into the 3-night ring buffer and clears tonight's visit memory.
    /// Safe to call at `OnDayEnding` and `OnDayStarted` (idempotent if nothing was spoken).
    /// </summary>
    public void AdvanceNight()
    {
        if (_tonightAccumulatedIds.Count > 0)
        {
            _rollingRecentNights.Enqueue(new HashSet<string>(_tonightAccumulatedIds, StringComparer.OrdinalIgnoreCase));
            while (_rollingRecentNights.Count > RollingNightsCapacity)
                _rollingRecentNights.Dequeue();
            _tonightAccumulatedIds.Clear();
        }
        _visitSeenByLoc.Clear();
    }

    /// <summary>
    /// Full reset on return to title or save load.
    /// </summary>
    public void ResetSession()
    {
        _visitSeenByLoc.Clear();
        _tonightAccumulatedIds.Clear();
        _rollingRecentNights.Clear();
    }

    public bool TryPickWeightedFresh<T>(IReadOnlyList<T> items, Func<T, string> idSelector, Func<T, int> weightSelector, out T selected)
        => TryPickWeightedFresh(DefaultLocationKey, items, idSelector, weightSelector, out selected);

    /// <summary>
    /// Weighted selection honoring both anti-repeat tiers for a specific venue:
    /// Tier A: unseen this visit on <paramref name="locationKey"/> AND unseen in the last 3 nights.
    /// Tier B: unseen this visit on <paramref name="locationKey"/> (never repeats during the same evening visit).
    /// Tier C: full fallback only after exhausting every eligible entry in the pool.
    /// </summary>
    public bool TryPickWeightedFresh<T>(string? locationKey, IReadOnlyList<T> items, Func<T, string> idSelector, Func<T, int> weightSelector, out T selected)
    {
        if (items == null || items.Count == 0)
        {
            selected = default!;
            return false;
        }

        string locKey = NormalizeLocKey(locationKey);
        var strictFresh = new List<T>(items.Count);
        var visitFresh = new List<T>(items.Count);

        for (int i = 0; i < items.Count; i++)
        {
            T item = items[i];
            string id = idSelector(item);
            if (!HasSeenThisVisit(locKey, id))
            {
                visitFresh.Add(item);
                if (!HasSeenRecently(locKey, id))
                    strictFresh.Add(item);
            }
        }

        IReadOnlyList<T> pool = strictFresh.Count > 0
            ? strictFresh
            : (visitFresh.Count > 0 ? visitFresh : items);

        int totalWeight = 0;
        for (int i = 0; i < pool.Count; i++)
            totalWeight += Math.Max(1, weightSelector(pool[i]));

        if (totalWeight <= 0)
        {
            selected = pool[Game1.random.Next(pool.Count)];
            return true;
        }

        int roll = Game1.random.Next(totalWeight);
        int accum = 0;
        for (int i = 0; i < pool.Count; i++)
        {
            accum += Math.Max(1, weightSelector(pool[i]));
            if (roll < accum)
            {
                selected = pool[i];
                return true;
            }
        }

        selected = pool[pool.Count - 1];
        return true;
    }
}
