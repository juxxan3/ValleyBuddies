using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The book of designs: the sketches somebody chose to keep and every piece that has been made or seen on this computer, all
/// of them ready to be laid on the table again. A design is also a line of text that can be sent to a friend.
/// </summary>
internal static class DesignBook
{
    private const string Key = "crafts-sketches", TextPrefix = "VBC-";
    private const int MostKept = 90;

    /// <summary>One leaf of the book.</summary>
    /// <param name="Kept">Its place among the sketches kept by hand, or -1 for a piece that was made.</param>
    internal sealed record Leaf(CraftDesign Design, CraftRecord? Record, int Kept);

    private static Dictionary<string, List<string>>? _kept;
    private static IModHelper? _helper;

    internal static void Initialize(IModHelper helper) => _helper = helper;

    private static List<string> KeptOf(ICraftTrade trade)
    {
        if (_kept == null)
        {
            try
            {
                _kept = _helper?.Data.ReadGlobalData<Dictionary<string, List<string>>>(Key);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[Crafts] The book of sketches could not be read; a new one begins. {ex.Message}", LogLevel.Warn);
            }
            _kept ??= new Dictionary<string, List<string>>();
        }
        if (!_kept.TryGetValue(trade.Key, out List<string>? kept) || kept == null)
            _kept[trade.Key] = kept = new List<string>();
        return kept;
    }

    private static void Write() => _helper?.Data.WriteGlobalData(Key, _kept);

    /// <summary>Every leaf of a trade: first the sketches, the last one on top; then what has been made.</summary>
    internal static List<Leaf> Of(ICraftTrade trade)
    {
        var leaves = new List<Leaf>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<string> kept = KeptOf(trade);
        for (int i = kept.Count - 1; i >= 0; i--)
        {
            if (Read(trade, kept[i]) is { } design && seen.Add(Plain(design)))
                leaves.Add(new Leaf(design, null, i));
        }
        foreach (CraftRecord record in CraftsModule.Registry?.DesignsOf(trade) ?? Enumerable.Empty<CraftRecord>())
        {
            if (Read(trade, record.Code) is { } design && seen.Add(Plain(design)))
                leaves.Add(new Leaf(design, record, -1));
        }
        return leaves;
    }

    /// <summary>The code of a design as it was drawn: how well a piece came out is not part of the drawing.</summary>
    private static string Plain(CraftDesign design)
    {
        CraftDesign sketch = design.Clone();
        sketch.Quality = 0;
        return sketch.Encode();
    }

    private static CraftDesign? Read(ICraftTrade trade, string? code)
    {
        if (!CraftDesign.TryDecode(code, trade.MoldCount, trade.Width, trade.Height, out CraftDesign design))
            return null;
        design.Quality = 0;
        return design;
    }

    /// <summary>Keeps a sketch. False when that same drawing is already there.</summary>
    internal static bool Keep(ICraftTrade trade, CraftDesign design)
    {
        List<string> kept = KeptOf(trade);
        string code = Plain(design);
        if (kept.Contains(code))
            return false;
        if (kept.Count >= MostKept)
            kept.RemoveAt(0);
        kept.Add(code);
        Write();
        return true;
    }

    internal static void TearOut(ICraftTrade trade, int place)
    {
        List<string> kept = KeptOf(trade);
        if (place < 0 || place >= kept.Count)
            return;
        kept.RemoveAt(place);
        Write();
    }

    /// <summary>What was on the table when its maker went away.</summary>
    internal static CraftDesign? LeftOn(ICraftTrade trade)
    {
        KeptOf(trade);
        return _kept!.TryGetValue("left." + trade.Key, out List<string>? left) && left is { Count: > 0 } ? Read(trade, left[0]) : null;
    }

    /// <summary>The drawing stays on the table until its maker comes back.</summary>
    internal static void LeaveOn(ICraftTrade trade, CraftDesign design, bool isPainted)
    {
        KeptOf(trade);
        string key = "left." + trade.Key, code = isPainted ? Plain(design) : string.Empty;
        string before = _kept!.TryGetValue(key, out List<string>? left) && left is { Count: > 0 } ? left[0] : string.Empty;
        if (before == code)
            return;
        if (isPainted)
            _kept[key] = new List<string> { code };
        else
            _kept.Remove(key);
        Write();
    }

    internal static string ToText(ICraftTrade trade, CraftDesign design) => TextPrefix + trade.IdLetter + "-" + Plain(design);

    /// <summary>Reads a design somebody sent.</summary>
    /// <param name="other">The trade it belongs to, when it is not this one.</param>
    internal static CraftDesign? FromText(ICraftTrade trade, string? text, out ICraftTrade? other)
    {
        other = null;
        text = text?.Trim();
        if (text == null || text.Length < TextPrefix.Length + 3 || text.Length > 5000 || !text.StartsWith(TextPrefix, StringComparison.Ordinal) || text[TextPrefix.Length + 1] != '-')
            return null;
        char letter = text[TextPrefix.Length];
        if (letter != trade.IdLetter)
        {
            other = CraftsModule.Registry?.Trades.FirstOrDefault(t => t.IdLetter == letter);
            return null;
        }
        return Read(trade, text[(TextPrefix.Length + 2)..]);
    }
}
