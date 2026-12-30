using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// What grown children say on their own. Each personality talks in its own way and about its own things, and what they say goes
/// with their life: the season, the rain, their work, who they live with. How many lines there are of each thing is counted from the texts.
/// </summary>
internal static class GrownChildVoice
{
    private const string Root = "grown_child.voice.";
    private static readonly Dictionary<string, int> Counted = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Queue<string>> Heard = new(StringComparer.Ordinal);

    internal static string MannerOf(GrownChildProfile who) =>
        (who.PersonalityArchetype ?? string.Empty).Trim().ToLowerInvariant() is "adventurous" or "cozy" or "scholarly" or "shy" or "playful" ? who.PersonalityArchetype!.Trim().ToLowerInvariant() : "cozy";

    private static int Many(string group)
    {
        if (Counted.TryGetValue(group, out int many))
            return many;
        while (I18n.Has(Root + group + ".v" + (many + 1)))
            many++;
        // before the texts are loaded there is nothing to count
        if (many > 0)
            Counted[group] = many;
        return many;
    }

    // ------------------------------------------------------------------ what they have to talk about
    private static bool HasShop(GrownChildProfile who) => FamilyLife.AlbumOf(who).Has(ChildAlbum.Shop);

    private static string? BabyOf(GrownChildProfile who) => Game1.GetPlayer(who.OwnerFarmerId) is { } elder ? Kid.Of(elder, who)?.Name : null;

    private static bool IsAway(GrownChildProfile who, out bool isIsland)
    {
        string home = who.EffectiveTerritoryLocationName;
        isIsland = string.Equals(home, "IslandWest", StringComparison.OrdinalIgnoreCase);
        return who.IsIndependent && !isIsland && !string.IsNullOrWhiteSpace(home) && !string.Equals(home, "Farm", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasWork(GrownChildProfile who) => who.IsIndependent && (!who.IsRancher || GrownChildRanchService.HasCompletedCoop(who));

    private static string WorkOf(GrownChildProfile who) => GrownChildCareerRegistry.Resolve(who).CareerI18nSlug;

    internal static object Words(GrownChildProfile who, Farmer? elder)
    {
        string title = GrownChildRegistryService.ResolveEffectiveParentTitle(who, elder), other = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(who, elder, out _);
        NPC? partner = string.IsNullOrWhiteSpace(who.PartnerNpcId) ? null : Game1.getCharacterFromName(who.PartnerNpcId, mustBeVillager: false);
        return new
        {
            parentTitle = title,
            spouseParentTitle = string.IsNullOrWhiteSpace(other) ? title : other,
            childName = string.IsNullOrWhiteSpace(who.DisplayName) ? who.SourceChildName : who.DisplayName,
            partnerName = partner?.displayName ?? who.PartnerNpcId ?? string.Empty,
            babyName = BabyOf(who) ?? string.Empty,
            location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(GrownChildTerritoryHelper.ResolveTerritoryLocation(who), who.EffectiveTerritoryLocationName),
            savings = who.SavingsGold.ToString()
        };
    }

    // ------------------------------------------------------------------ when the player talks to them
    /// <summary>The same number for the same child and the same day, on every computer.</summary>
    private static int Dice(GrownChildProfile who, int day, int most)
    {
        uint hash = 2166136261;
        foreach (char letter in who.ChildNpcId)
            hash = (hash ^ letter) * 16777619;
        hash = (hash ^ (uint)day) * 16777619;
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;
        return (int)(hash % (uint)Math.Max(1, most));
    }

    /// <summary>What they say this day. All that can be said now goes in one row, shuffled for each child, so nothing comes back before the rest was heard.</summary>
    internal static string Daily(GrownChildProfile who, Farmer? elder, int day)
    {
        string manner = MannerOf(who), season = ((Season)(day / 28 % 4)).ToString().ToLowerInvariant();
        bool isToday = day == Game1.Date.TotalDays, isWet = isToday && (Game1.isRaining || Game1.isLightning) && !Game1.isSnowing;
        bool isAway = IsAway(who, out bool isIsland);
        if (isWet && Many(manner + ".rain") > 0 && Dice(who, day, 2) == 0)
            return Line(who, elder, manner + ".rain", day);

        var groups = new List<string> { "any", season };
        if (HasWork(who))
            groups.Add("work." + WorkOf(who));
        if (who.IsIndependent)
            groups.Add("home");
        if (who.IsMarried && !string.IsNullOrWhiteSpace(who.PartnerNpcId))
            groups.Add("partner");
        if (BabyOf(who) != null)
            groups.Add("baby");
        if (HasShop(who))
            groups.Add("shop");
        if (!string.IsNullOrWhiteSpace(GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(who, elder, out _)))
            groups.Add("parent");
        if (isAway)
            groups.Add("far");
        if (isIsland)
            groups.Add("island");

        List<(int Place, string Key)> row = groups
            .SelectMany(group => Enumerable.Range(1, Many(manner + "." + group)).Select(number => $"{manner}.{group}.v{number}"))
            .Select(key => (Dice(who, Seed(key), 1 << 20), key))
            .OrderBy(static line => line.Item1).ThenBy(static line => line.key, StringComparer.Ordinal).ToList();
        return row.Count == 0 ? string.Empty : I18n.Get(Root + row[day % row.Count].Key, Words(who, elder)) + Face(who, row[day % row.Count].Key);
    }

    /// <summary>The face they make: each line always has the same one, and each child has their own ways.</summary>
    private static string Face(GrownChildProfile who, string key)
    {
        string[] faces = MannerOf(who) switch
        {
            "adventurous" => new[] { "$h", "$h", "$u", "$neutral" },
            "scholarly" => new[] { "$neutral", "$h", "$neutral", "$u" },
            "shy" => new[] { "$neutral", "$l", "$neutral", "$h" },
            "playful" => new[] { "$h", "$l", "$h", "$u" },
            _ => new[] { "$l", "$h", "$h", "$neutral" }
        };
        return faces[Dice(who, Seed(key) ^ 77, faces.Length)];
    }

    /// <summary>A number for a word that is the same on every computer (the one of .NET changes each time the game starts).</summary>
    private static int Seed(string word)
    {
        uint hash = 2166136261;
        foreach (char letter in word)
            hash = (hash ^ letter) * 16777619;
        return (int)(hash & 0x7FFFFFFF);
    }

    /// <summary>One line of a group; the next day, the next one.</summary>
    internal static string Line(GrownChildProfile who, Farmer? elder, string group, int day)
    {
        int many = Many(group);
        return many == 0 ? string.Empty : I18n.Get($"{Root}{group}.v{1 + (Dice(who, 0, many) + day * (many % 3 == 0 ? 1 : 3)) % many}", Words(who, elder)) + "$h";
    }

    // ------------------------------------------------------------------ what they say in passing
    private static string Fresh(GrownChildProfile who, IReadOnlyList<string> keys)
    {
        if (!Heard.TryGetValue(who.ChildNpcId, out Queue<string>? heard))
            Heard[who.ChildNpcId] = heard = new Queue<string>();
        List<string> left = keys.Where(key => !heard.Contains(key)).ToList();
        string chosen = left.Count > 0 ? left[Game1.random.Next(left.Count)] : keys[Game1.random.Next(keys.Count)];
        heard.Enqueue(chosen);
        while (heard.Count > 24)
            heard.Dequeue();
        return chosen;
    }

    private static void Add(List<string> keys, string group, int from = 1)
    {
        int many = Many(group);
        for (int i = from; i <= many; i++)
            keys.Add($"{Root}{group}.v{i}");
    }

    /// <summary>What they say about a present. The game keeps it in one line separated by slashes, so none may slip in.</summary>
    internal static string Gift(GrownChildProfile who, string taste) => I18n.Get($"{Root}{MannerOf(who)}.gift.{taste}").Replace('/', '-');

    /// <summary>When the player walks by.</summary>
    internal static string Hello(GrownChildProfile who)
    {
        var keys = new List<string>();
        Add(keys, MannerOf(who) + ".hello");
        return keys.Count == 0 ? string.Empty : Fresh(who, keys);
    }

    /// <summary>What they say aloud while they do their things. The first line of each weather is only for outside.</summary>
    internal static string Aloud(GrownChildProfile who, GameLocation place, string? spot, string? mood)
    {
        bool isAway = IsAway(who, out bool isIsland), isOut = place.IsOutdoors;
        var groups = new List<(string Name, int Weight, int From)> { (MannerOf(who) + ".alone", 34, 1) };
        if (spot != null)
            groups.Add(("near." + spot, 22, 1));
        if (mood != null)
            groups.Add(("now." + mood, 18, isOut ? 1 : 2));
        if (HasWork(who))
            groups.Add(("busy." + WorkOf(who), 12, 1));
        if (who.IsMarried && !string.IsNullOrWhiteSpace(who.PartnerNpcId))
            groups.Add(("love", 14, 1));
        if (!who.IsIndependent)
            groups.Add(("family", 10, 1));
        if (who.IsIndependent && who.SavingsGold > 0)
            groups.Add(("coins", 3, 1));
        if (isAway)
            groups.Add(("away", 12, 1));
        if (isIsland)
            groups.Add(("sea", 14, 1));

        int roll = Game1.random.Next(groups.Sum(static group => group.Weight));
        foreach ((string name, int weight, int from) in groups)
        {
            if ((roll -= weight) >= 0)
                continue;
            var keys = new List<string>();
            Add(keys, name, from);
            if (keys.Count > 0)
                return Fresh(who, keys);
        }
        return Hello(who);
    }
}
