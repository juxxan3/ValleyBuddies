using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v13.0.0 What is written beside every amount in the savings book of a child. The ids of the things and of the lines are kept
/// instead of finished words, so each player reads the book in their own language, also when two people play together.
/// </summary>
internal static class LedgerWords
{
    /// <summary>True when the words say which things they are ("3 eggs"), and not only what was done ("Helped at the ranch").</summary>
    internal static bool NamesThings(string? words) => !string.IsNullOrWhiteSpace(words) && char.IsDigit(words[0]);

    private const char Next = ';', Many = '*', Line = '#', Then = '>', Gap = '|';
    private const string Animal = "A:";
    private const int Most = 300;

    private static readonly Dictionary<string, string> Said = new(StringComparer.Ordinal);
    private static string _lang = string.Empty;

    // ------------------------------------------------------------------ writing
    internal static string Thing(string id, int many = 1) => many.ToString(CultureInfo.InvariantCulture) + Many + (ItemRegistry.QualifyItemId(id) ?? id);

    /// <summary>The three things that there are most of.</summary>
    internal static string Things(IEnumerable<KeyValuePair<string, int>> things) =>
        string.Join(Next, things.Where(static each => each.Value > 0).OrderByDescending(static each => each.Value).Take(3).Select(static each => Thing(each.Key, each.Value)));

    internal static string Animals(IEnumerable<KeyValuePair<string, int>> kinds) =>
        string.Join(Next, kinds.OrderByDescending(static each => each.Value).Take(3).Select(static each => each.Value.ToString(CultureInfo.InvariantCulture) + Many + Animal + each.Key));

    /// <summary>A line of the i18n folder. What goes into a gap is another line when it starts with #.</summary>
    internal static string Of(string key, params (string Name, string Value)[] gaps) => Line + key + string.Concat(gaps.Select(static each => Gap + each.Name + "=" + each.Value));

    /// <summary>"A building: a shed". The second part is a line or a thing.</summary>
    internal static string Pair(string key, string second) => Line + key + Then + second;

    // ------------------------------------------------------------------ reading
    internal static string Read(ChildLedgerEntry entry) => Read(entry.DetailText, entry.Kind);

    /// <summary>An older book has finished words in it, and those stay as they are.</summary>
    internal static string Read(string? words, string? kind)
    {
        if (string.IsNullOrWhiteSpace(words))
            return I18n.Get("grown_child.ledger.kind." + kind);
        string lang = I18n.GetActiveLanguageCode();
        if (lang != _lang || Said.Count > Most)
        {
            Said.Clear();
            _lang = lang;
        }
        if (!Said.TryGetValue(words, out string? said))
            Said[words] = said = string.Join(": ", words[0] == Line ? words.Split(Then).Select(Say) : new[] { Say(words) });
        return said;
    }

    private static string Say(string words)
    {
        if (words.Length > 0 && words[0] == Line)
        {
            string[] part = words[1..].Split(Gap);
            if (part.Length == 1)
                return I18n.Get(part[0]);
            return I18n.Get(part[0], part.Skip(1).Select(static each => each.Split('=', 2)).Where(static each => each.Length == 2)
                .ToDictionary(static each => each[0], static each => Say(each[1]), StringComparer.OrdinalIgnoreCase));
        }
        string[] things = words.Split(Next);
        return things.All(IsThing) ? List(things) : words;
    }

    private static bool IsThing(string one)
    {
        int cut = one.IndexOf(Many);
        return cut > 0 && one.Take(cut).All(static each => each is >= '0' and <= '9') && cut + 1 < one.Length && (one[cut + 1] == '(' || one.AsSpan(cut + 1).StartsWith(Animal, StringComparison.Ordinal));
    }

    /// <summary>White eggs and brown eggs are two things with one name, so they are counted together.</summary>
    private static string List(string[] things)
    {
        var all = new List<(string Name, int Many)>(things.Length);
        foreach (string one in things)
        {
            int cut = one.IndexOf(Many);
            string name = NameOf(one[(cut + 1)..]);
            int many = int.TryParse(one[..cut], NumberStyles.None, CultureInfo.InvariantCulture, out int said) ? said : 1, at = all.FindIndex(each => each.Name == name);
            if (at < 0)
                all.Add((name, many));
            else
                all[at] = (name, all[at].Many + many);
        }
        return all is [(var only, 1)] ? only : string.Join(", ", all.Select(static each => $"{each.Many}x {each.Name}"));
    }

    private static string NameOf(string id) => id.StartsWith(Animal, StringComparison.Ordinal)
        ? DevicePieces.AnimalName(id[Animal.Length..]) ?? I18n.Get("grown_child.ledger.kind.buy_animals")
        : ItemRegistry.GetDataOrErrorItem(id).DisplayName;
}
