using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>What the bedtime stories are made of: who they are about, where they go, what happens to them and what they do.</summary>
internal static class StoryShelf
{
    internal static readonly string[] Heroes = { "hen", "cow", "rabbit", "fish", "crab", "octopus", "scarecrow", "pumpkin", "bee" };

    /// <summary>In the order of the paintings; the first painting of the sheet is home.</summary>
    internal static readonly string[] Places = { "mine", "sea", "forest", "clouds", "desert", "fair", "snow", "night" };
    internal static readonly string[] Events = { "treasure", "monster", "fog", "storm", "party", "door", "bear", "star" };

    /// <summary>What the hero does is what the little one learns: they have the names of the personalities of the grown children.</summary>
    internal static readonly string[] Replies = { "adventurous", "cozy", "scholarly", "shy", "playful" };

    /// <summary>What somebody who loves these stories will like when they grow up.</summary>
    internal static string CareerOf(string hero) => hero switch
    {
        "hen" or "cow" or "rabbit" => "Rancher",
        "fish" or "crab" or "octopus" => "Fisher",
        _ => "Farmer"
    };

    internal static string NameOf(string hero) => I18n.Get("story.hero." + hero);

    /// <summary>It does not rain inside a mine, and a star does not fall there.</summary>
    private static bool CanHappen(string what, string place) => (what, place) switch
    {
        ("storm", "mine" or "clouds") => false,
        ("star", "mine") => false,
        ("fog", "clouds") => false,
        _ => true
    };

    /// <summary>Four heroes for tonight, with the one of the last story first. They are the same ones all night long.</summary>
    internal static string[] HeroesFor(Child child, StoryMemory memory)
    {
        Random dice = Dice(child, 1);
        var picked = new List<string>();
        if (memory.LastHero is { } last && Heroes.Contains(last))
            picked.Add(last);
        picked.AddRange(Heroes.Where(each => !picked.Contains(each)).OrderBy(_ => dice.Next()).Take(4 - picked.Count).ToList());
        return picked.ToArray();
    }

    internal static string[] PlacesFor(Child child) => Pick(Places, 4, Dice(child, 2));

    internal static string[] EventsFor(Child child, string place) => Pick(Events.Where(each => CanHappen(each, place)).ToArray(), 4, Dice(child, 3 + Array.IndexOf(Places, place)));

    internal static string[] RepliesFor(Child child, string what) => Pick(Replies, 3, Dice(child, 20 + Array.IndexOf(Events, what)));

    private static string[] Pick(string[] all, int count, Random dice) => all.OrderBy(_ => dice.Next()).Take(count).ToArray();

    private static Random Dice(Child child, int turn) => Utility.CreateDaySaveRandom(turn * 7919, child.Name.Sum(static letter => letter) * 31);
}

/// <summary>The stories that a little one has been told. It goes with them in the save, and they still have it when they grow up.</summary>
internal sealed class StoryMemory
{
    private const string Key = "juxxan3.ValleyBuddies/stories";

    /// <summary>From how many stories on it can be said that a little one likes something.</summary>
    private const int Enough = 3;

    /// <summary>The day of the last one, or -1.</summary>
    internal int Day { get; private set; } = -1;
    internal string? LastHero { get; private set; }

    private readonly Dictionary<string, int> _heroes = new(StringComparer.Ordinal), _replies = new(StringComparer.Ordinal);

    internal int Count => _heroes.Values.Sum();

    /// <summary>The one they asked for most.</summary>
    internal string? Favorite => _heroes.Count == 0 ? null : _heroes.OrderByDescending(static each => each.Value).ThenByDescending(each => each.Key == LastHero).First().Key;

    /// <summary>What they will like to do when they grow up, or null while it is too soon to know.</summary>
    internal string? Career => Count < Enough ? null : _heroes.GroupBy(static each => StoryShelf.CareerOf(each.Key)).OrderByDescending(static each => each.Sum(static one => one.Value)).First().Key;

    /// <summary>What they will be like when they grow up, with the capital letter of the personalities.</summary>
    internal string? Nature => Count < Enough || _replies.Count == 0 ? null : _replies.OrderByDescending(static each => each.Value).First().Key is { Length: > 1 } word ? char.ToUpperInvariant(word[0]) + word[1..] : null;

    internal bool IsFrom(int day) => Day == day;

    internal static StoryMemory Of(Character child)
    {
        var memory = new StoryMemory();
        if (!child.modData.TryGetValue(Key, out string? text) || string.IsNullOrEmpty(text))
            return memory;
        string[] parts = text.Split('|');
        if (parts.Length < 4)
            return memory;
        memory.Day = int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day) ? day : -1;
        memory.LastHero = parts[1].Length > 0 ? parts[1] : null;
        Read(parts[2], memory._heroes, StoryShelf.Heroes);
        Read(parts[3], memory._replies, StoryShelf.Replies);
        return memory;
    }

    internal void Tell(string hero, string reply, int day)
    {
        (Day, LastHero) = (day, hero);
        _heroes[hero] = _heroes.GetValueOrDefault(hero) + 1;
        _replies[reply] = _replies.GetValueOrDefault(reply) + 1;
    }

    internal void Write(Character child) =>
        child.modData[Key] = string.Join('|', Day.ToString(CultureInfo.InvariantCulture), LastHero ?? string.Empty, Line(_heroes), Line(_replies));

    private static void Read(string text, Dictionary<string, int> into, string[] known)
    {
        foreach (string each in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int cut = each.IndexOf('=');
            if (cut > 0 && known.Contains(each[..cut]) && int.TryParse(each.AsSpan(cut + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count > 0)
                into[each[..cut]] = count;
        }
    }

    private static string Line(Dictionary<string, int> counts)
    {
        var line = new StringBuilder();
        foreach (var each in counts)
            line.Append(line.Length > 0 ? "," : string.Empty).Append(each.Key).Append('=').Append(each.Value.ToString(CultureInfo.InvariantCulture));
        return line.ToString();
    }
}
