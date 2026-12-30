using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>One part of a line that travels to another computer: where it came from, never only the finished words.</summary>
public sealed class LinePiece
{
    /// <summary>A key of the i18n folder.</summary>
    public string? Key { get; set; }
    /// <summary>The English words of a street line, which is how those lines are looked up in every language.</summary>
    public string? Street { get; set; }
    /// <summary>The name of a character, as the game knows it.</summary>
    public string? Npc { get; set; }
    /// <summary>The id of a thing, or "festival:" and the key of a festival.</summary>
    public string? Item { get; set; }
    /// <summary>Words that are the same for everybody: the name of a farmer, a number.</summary>
    public string? Text { get; set; }
    /// <summary>What goes into the gaps of the line.</summary>
    public Dictionary<string, List<LinePiece>>? With { get; set; }
}

/// <summary>A line on its way to another computer. Pieces is null when nobody knows where the line came from.</summary>
public sealed class LineSeed
{
    public string Lang { get; set; } = string.Empty;
    public List<LinePiece>? Pieces { get; set; }
}

/// <summary>
/// v13.0.0 Two people can play together in different languages. What a neighbor says, the notices and the letters used to travel
/// already written, so a player in English read them in Spanish. This remembers where every line came from; the line travels like
/// that, and the other computer says it again in the language of whoever reads it there.
/// </summary>
internal static class SpokenLine
{
    private sealed class Origin
    {
        internal string? Key, Street;
        internal object? Values;
    }

    private const int Most = 400, Shortest = 4;
    private const string Festival = "festival:";
    private static readonly Dictionary<string, Origin> Known = new(StringComparer.Ordinal);
    private static readonly Queue<string> Order = new();
    private static readonly object Door = new();
    private static readonly Regex Amount = new(@"^(\d+x )(.+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Gap = new(@"\{\{?\w+\}?\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static Dictionary<string, string>? _things;
    private static string _thingsIn = string.Empty;

    // ------------------------------------------------------------------ what is remembered
    internal static void FromFile(string key, object? values, string text)
    {
        if (text.Length > 0 && Context.IsMultiplayer)
            Remember(text, key, null, values);
    }

    internal static void FromStreet(string? english, string text)
    {
        if (text.Length > 0 && !string.IsNullOrWhiteSpace(english) && Context.IsMultiplayer)
            Remember(text, null, english, null);
    }

    private static void Remember(string text, string? key, string? street, object? values)
    {
        lock (Door)
        {
            if (!Known.TryGetValue(text, out Origin? origin))
            {
                Known[text] = origin = new Origin();
                Order.Enqueue(text);
                if (Order.Count > Most)
                    Known.Remove(Order.Dequeue());
            }
            origin.Key = key;
            origin.Street = street;
            origin.Values = values;
        }
    }

    internal static void Forget()
    {
        lock (Door)
        {
            Known.Clear();
            Order.Clear();
            _things = null;
        }
    }

    // ------------------------------------------------------------------ to the others
    internal static LineSeed SeedOf(string? text)
    {
        var seed = new LineSeed { Lang = I18n.GetActiveLanguageCode() };
        if (string.IsNullOrWhiteSpace(text))
            return seed;
        lock (Door)
            seed.Pieces = Cut(text, 0);
        return seed;
    }

    /// <summary>The same for a name that goes alone: a thing, a neighbor.</summary>
    internal static LineSeed SeedOfName(string? name)
    {
        var seed = new LineSeed { Lang = I18n.GetActiveLanguageCode() };
        if (string.IsNullOrWhiteSpace(name))
            return seed;
        lock (Door)
            seed.Pieces = Value(name, 0);
        return seed;
    }

    /// <summary>A line can be two or three lines joined, like a letter and its title: the longest one that is known comes first.</summary>
    private static List<LinePiece>? Cut(string text, int depth)
    {
        if (Known.TryGetValue(text, out Origin? whole) && whole.Key != null)
            return new List<LinePiece> { Piece(whole, depth) };
        if (Street(text, depth) is { } street)
            return new List<LinePiece> { street };
        if (depth > 3)
            return null;

        string? best = null;
        int at = -1;
        foreach ((string line, Origin origin) in Known)
        {
            if (origin.Key == null || line.Length < Shortest || line.Length >= text.Length || line.Length <= (best?.Length ?? 0))
                continue;
            int found = text.IndexOf(line, StringComparison.Ordinal);
            if (found < 0 || (found > 0 && char.IsLetterOrDigit(text[found - 1])) || (found + line.Length < text.Length && char.IsLetterOrDigit(text[found + line.Length])))
                continue;
            best = line;
            at = found;
        }
        if (best == null)
            return null;

        var pieces = new List<LinePiece>();
        Rest(pieces, text[..at], depth);
        pieces.Add(Piece(Known[best], depth));
        Rest(pieces, text[(at + best.Length)..], depth);
        return pieces;
    }

    private static void Rest(List<LinePiece> pieces, string text, int depth)
    {
        if (text.Length == 0)
            return;
        if (text.Any(char.IsLetter) && Cut(text, depth + 1) is { } more)
            pieces.AddRange(more);
        else
            pieces.Add(new LinePiece { Text = text });
    }

    private static LinePiece Piece(Origin origin, int depth)
    {
        var piece = new LinePiece { Key = origin.Key, Street = origin.Street };
        if (origin.Values != null && I18n.ReadTokens(origin.Values) is { Count: > 0 } values)
            piece.With = values.ToDictionary(static pair => pair.Key, pair => Value(pair.Value, depth + 1), StringComparer.OrdinalIgnoreCase);
        return piece;
    }

    /// <summary>What was put into a gap: another line, a neighbor, a thing, or words that stay as they are.</summary>
    private static List<LinePiece> Value(string value, int depth)
    {
        if (depth < 4 && value.Length > 0)
        {
            if (Known.TryGetValue(value, out Origin? line) && (line.Key != null || Gap.Matches(value).Count == 0))
                return new List<LinePiece> { Piece(line, depth) };
            if (value.Any(char.IsLetter) && !Game1.getAllFarmers().Any(who => who?.Name == value))
            {
                if (NeighborCalled(value) is { } who)
                    return new List<LinePiece> { new() { Npc = who } };
                if (Things().TryGetValue(value, out string? id))
                    return new List<LinePiece> { new() { Item = id } };
                if (Amounts(value) is { } several)
                    return several;
            }
        }
        return new List<LinePiece> { new() { Text = value } };
    }

    /// <summary>"3x Daffodil, 1x Leek": the numbers stay and the names are said again.</summary>
    private static List<LinePiece>? Amounts(string value)
    {
        var pieces = new List<LinePiece>();
        foreach (string part in value.Split(", "))
        {
            Match one = Amount.Match(part);
            if (!one.Success || !Things().TryGetValue(one.Groups[2].Value, out string? id))
                return null;
            pieces.Add(new LinePiece { Text = (pieces.Count > 0 ? ", " : string.Empty) + one.Groups[1].Value });
            pieces.Add(new LinePiece { Item = id });
        }
        return pieces;
    }

    /// <summary>A street line is remembered with its gaps open. This finds the one that these words were made from.</summary>
    private static LinePiece? Street(string text, int depth)
    {
        foreach ((string shape, Origin origin) in Known)
        {
            if (origin.Street == null)
                continue;
            if (string.Equals(shape, text, StringComparison.Ordinal))
                return new LinePiece { Street = origin.Street };
            if (shape.IndexOf('{') < 0 || Fill(shape, text) is not { } filled)
                continue;
            return new LinePiece { Street = origin.Street, With = filled.ToDictionary(static pair => pair.Key, pair => Value(pair.Value, depth + 1), StringComparer.OrdinalIgnoreCase) };
        }
        return null;
    }

    private static Dictionary<string, string>? Fill(string shape, string text)
    {
        var filled = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int read = 0, from = 0;
        string? open = null;
        foreach (Match gap in Gap.Matches(shape))
        {
            if (!Step(shape.AsSpan(from, gap.Index - from), last: false))
                return null;
            open = gap.Value;
            from = gap.Index + gap.Length;
        }
        return Step(shape.AsSpan(from), last: true) ? filled : null;

        bool Step(ReadOnlySpan<char> words, bool last)
        {
            int at = open == null ? (text.AsSpan(read).StartsWith(words, StringComparison.Ordinal) ? 0 : -1)
                : last ? (text.AsSpan(read).EndsWith(words, StringComparison.Ordinal) ? text.Length - read - words.Length : -1)
                : words.Length == 0 ? -1 : text.AsSpan(read).IndexOf(words, StringComparison.Ordinal);
            if (at < 0 || (open == null && last && read + words.Length != text.Length))
                return false;
            if (open != null)
            {
                string value = text.Substring(read, at);
                if (value.Length == 0 || (filled.TryGetValue(open, out string? before) && !string.Equals(before, value, StringComparison.OrdinalIgnoreCase)))
                    return false;
                filled[open] = value;
            }
            read += at + words.Length;
            return true;
        }
    }

    private static string? NeighborCalled(string name)
    {
        string? found = null;
        Utility.ForEachVillager(who =>
        {
            if (!string.Equals(who.displayName, name, StringComparison.Ordinal))
                return true;
            found = who.Name;
            return false;
        });
        return found;
    }

    private static Dictionary<string, string> Things()
    {
        string lang = LocalizedContentManager.CurrentLanguageString;
        if (_things != null && _thingsIn == lang)
            return _things;
        _thingsIn = lang;
        _things = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string id in Game1.objectData.Keys)
        {
            if (ItemRegistry.GetData("(O)" + id)?.DisplayName is { Length: > 1 } name)
                _things.TryAdd(name, "(O)" + id);
        }
        foreach ((string key, string name) in DataLoader.Festivals_FestivalDates(Game1.temporaryContent))
        {
            if (name is { Length: > 1 })
                _things.TryAdd(name, Festival + key);
        }
        return _things;
    }

    private static string NameOf(string id) =>
        !id.StartsWith(Festival, StringComparison.Ordinal) ? ItemRegistry.GetDataOrErrorItem(id).DisplayName
        : DataLoader.Festivals_FestivalDates(Game1.temporaryContent).TryGetValue(id[Festival.Length..], out string? name) ? name : string.Empty;

    // ------------------------------------------------------------------ from the others
    /// <summary>The line in the language of this computer. When nobody knows where it came from, only whoever reads the same language gets it.</summary>
    internal static string? InMyWords(LineSeed? seed, string asSent, bool orNothing)
    {
        if (seed == null || seed.Lang.Length == 0 || seed.Lang == I18n.GetActiveLanguageCode())
            return asSent;
        if (seed.Pieces is { Count: > 0 } pieces && (!orNothing || IsKnown(pieces)) && Say(pieces) is { Length: > 0 } said)
            return said;
        return orNothing ? null : asSent;
    }

    /// <summary>A name before the line is fine. Half a sentence that nobody can translate is not.</summary>
    private static bool IsKnown(List<LinePiece> pieces) => pieces.Sum(static piece => piece.Text?.Count(char.IsLetter) ?? 0) <= 24;

    private static string? Say(List<LinePiece> pieces)
    {
        var said = new System.Text.StringBuilder();
        foreach (LinePiece piece in pieces)
        {
            string? part = piece.Text ?? (piece.Key != null ? SayKey(piece) : piece.Street != null ? SayStreet(piece) : piece.Npc != null ? NPC.GetDisplayName(piece.Npc)
                : piece.Item != null ? NameOf(piece.Item) : null);
            if (part == null)
                return null;
            said.Append(part);
        }
        return said.ToString();
    }

    private static Dictionary<string, string> Values(LinePiece piece)
        => piece.With?.ToDictionary(static pair => pair.Key, static pair => Say(pair.Value) ?? string.Empty, StringComparer.OrdinalIgnoreCase) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static string? SayKey(LinePiece piece)
        => !I18n.Has(piece.Key!) ? null : piece.With == null ? I18n.Get(piece.Key!) : I18n.Get(piece.Key!, Values(piece));

    private static string SayStreet(LinePiece piece)
    {
        string line = AssetLocalizationService.Resolve(piece.Street);
        foreach ((string gap, string value) in Values(piece))
        {
            bool isFarm = string.Equals(gap, "{farm}", StringComparison.OrdinalIgnoreCase);
            line = AssetLocalizationService.PutToken(line, gap, isFarm ? AssetLocalizationService.FormatFarmLabel(Game1.MasterPlayer?.farmName?.Value ?? Game1.player?.farmName?.Value, I18n.GetActiveLanguageCode()) : value);
        }
        return line;
    }
}
