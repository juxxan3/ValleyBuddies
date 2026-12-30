namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.8.0 Modular Marriage &amp; Domestic Dialogue Bank (140 localized everyday lines):
/// - 12 Vanilla marriage candidates + Krobus (4 unique home lines each = 52)
/// - 8 SVE marriage candidates (Sophia, Claire, Lance, Olivia, Victor, Wizard, Scarlett, Apples: 3 each = 24)
/// - Seasonal, weather, early-morning, quiet-night, and roommate home pools (44)
/// - Married couple stroll lines across Town, Beach, Forest, Farm + Roommate variants (20)
/// Uses per-pair non-repeating rotation history so spouses never feel repetitive.
/// </summary>
public sealed class SpouseDomesticDialogueBank
{
    public static SpouseDomesticDialogueBank Instance { get; } = new();

    private const int RecentHistoryDepth = 12;

    private static readonly Dictionary<string, int> PersonalHomeCounts = new(StringComparer.OrdinalIgnoreCase)
    {
        // 12 Vanilla + Krobus (4 each = 52)
        ["Abigail"] = 4,
        ["Alex"] = 4,
        ["Elliott"] = 4,
        ["Emily"] = 4,
        ["Haley"] = 4,
        ["Harvey"] = 4,
        ["Leah"] = 4,
        ["Maru"] = 4,
        ["Penny"] = 4,
        ["Sam"] = 4,
        ["Sebastian"] = 4,
        ["Shane"] = 4,
        ["Krobus"] = 4,
        // 8 SVE marriageables (3 each = 24)
        ["Sophia"] = 3,
        ["Claire"] = 3,
        ["Lance"] = 3,
        ["Olivia"] = 3,
        ["Victor"] = 3,
        ["Wizard"] = 3,
        ["Scarlett"] = 3,
        ["Apples"] = 3
    };

    private readonly Dictionary<string, Queue<string>> _recentKeysByPair = new(StringComparer.OrdinalIgnoreCase);

    private SpouseDomesticDialogueBank() { }

    public void ResetAll()
    {
        _recentKeysByPair.Clear();
    }

    /// <summary>
    /// Picks a fresh, non-repeating everyday home line tailored to character, season, weather, time of day, and roommate status.
    /// </summary>
    public string? TryPickHomeLine(Farmer farmer, NPC spouse, bool isRoommate)
    {
        if (farmer == null || spouse == null)
            return null;

        var candidates = new List<string>(24);
        string npcLower = spouse.Name.Trim().ToLowerInvariant();

        // 1. Personal character home lines (weighted twice so character personality shines)
        if (PersonalHomeCounts.TryGetValue(spouse.Name, out int personalCount))
        {
            for (int i = 1; i <= personalCount; i++)
            {
                string key = $"spouse.voice.home.{npcLower}.v{i}";
                candidates.Add(key);
                candidates.Add(key);
            }
        }

        if (isRoommate)
        {
            for (int i = 1; i <= 8; i++)
                candidates.Add($"spouse.voice.roommate.home.v{i}");
        }
        else
        {
            // 2. Weather-specific cozy lines
            if (Game1.isLightning)
            {
                for (int i = 1; i <= 4; i++)
                    candidates.Add($"spouse.voice.weather.storm.v{i}");
            }
            else if (Game1.isRaining)
            {
                for (int i = 1; i <= 4; i++)
                    candidates.Add($"spouse.voice.weather.rain.v{i}");
            }
            else if (Game1.isSnowing)
            {
                for (int i = 1; i <= 4; i++)
                    candidates.Add($"spouse.voice.weather.snow.v{i}");
            }

            // 3. Time-of-day lines (early morning or quiet night)
            if (Game1.timeOfDay <= 900)
            {
                for (int i = 1; i <= 4; i++)
                    candidates.Add($"spouse.voice.time.morning.v{i}");
            }
            else if (Game1.timeOfDay >= 2000)
            {
                for (int i = 1; i <= 4; i++)
                    candidates.Add($"spouse.voice.time.night.v{i}");
            }

            // 4. Current season lines
            string season = (Game1.currentSeason ?? "spring").ToLowerInvariant();
            if (season is "spring" or "summer" or "fall" or "winter")
            {
                for (int i = 1; i <= 4; i++)
                    candidates.Add($"spouse.voice.season.{season}.v{i}");
            }
        }

        return PickAndFormat(farmer, spouse, candidates);
    }

    /// <summary>
    /// Picks a fresh, non-repeating outdoor stroll line for a married spouse or roommate accompanying the player.
    /// </summary>
    public string? TryPickMarriedWalkLine(Farmer farmer, NPC spouse, GameLocation loc, bool isRoommate)
    {
        if (farmer == null || spouse == null || loc == null)
            return null;

        var candidates = new List<string>(8);

        if (isRoommate)
        {
            for (int i = 1; i <= 4; i++)
                candidates.Add($"spouse.voice.walk.roommate.v{i}");
        }
        else
        {
            string locName = loc.NameOrUniqueName ?? loc.Name ?? string.Empty;
            string bucket;
            if (loc is Beach || locName.Contains("Beach", StringComparison.OrdinalIgnoreCase) || locName.Contains("Island", StringComparison.OrdinalIgnoreCase))
                bucket = "beach";
            else if (loc is Forest || loc is Woods || loc is Mountain || locName.Contains("Forest", StringComparison.OrdinalIgnoreCase) || locName.Contains("Woods", StringComparison.OrdinalIgnoreCase))
                bucket = "forest";
            else if (loc is Farm || locName.Contains("Farm", StringComparison.OrdinalIgnoreCase))
                bucket = "farm";
            else
                bucket = "town";

            for (int i = 1; i <= 4; i++)
                candidates.Add($"spouse.voice.walk.{bucket}.v{i}");
        }

        return PickAndFormat(farmer, spouse, candidates);
    }

    private string? PickAndFormat(Farmer farmer, NPC spouse, List<string> candidates)
    {
        candidates.RemoveAll(key => !LineMoment.Fits(key, spouse));
        if (candidates.Count == 0)
            return null;

        string pairKey = $"{farmer.UniqueMultiplayerID}|{spouse.Name}";
        if (!_recentKeysByPair.TryGetValue(pairKey, out var recent))
        {
            recent = new Queue<string>(RecentHistoryDepth);
            _recentKeysByPair[pairKey] = recent;
        }

        var fresh = new List<string>(candidates.Count);
        foreach (string key in candidates)
        {
            if (!recent.Contains(key))
                fresh.Add(key);
        }

        List<string> pool = fresh.Count > 0 ? fresh : candidates;
        string chosenKey = pool[Game1.random.Next(pool.Count)];

        recent.Enqueue(chosenKey);
        while (recent.Count > RecentHistoryDepth)
            recent.Dequeue();

        string playerName = farmer.displayName ?? farmer.Name;
        string npcName = spouse.displayName ?? spouse.Name;
        string farmName = Game1.MasterPlayer?.farmName?.Value ?? farmer.farmName?.Value ?? "Stardew";

        string text = I18n.Get(chosenKey, new { playerName, npcName, farmName });
        if (string.IsNullOrWhiteSpace(text) || text == chosenKey)
            return null;

        return text;
    }
}
