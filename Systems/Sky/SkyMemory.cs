using System;
using System.Collections.Generic;
using System.Globalization;
using StardewValley;

namespace ValleyBuddies.Systems.Sky;

/// <summary>One moment that became a star: what it was, when and where.</summary>
internal sealed record SkyStar(string Kind, int Day, int Time, string Place);

/// <summary>The sky of one companion: the stars in the order they were born and what is counted for the next ones.</summary>
internal sealed class SkyPage
{
    internal string Who { get; }
    internal List<SkyStar> Stars { get; } = new();

    /// <summary>The small stars that keep arriving once the figure is complete.</summary>
    internal int Extra;

    /// <summary>Days walked together, the last of them, and the seasons in which it happened (one bit each).</summary>
    internal int Days, LastDay = -1, Seasons;

    /// <summary>The last day on which a wish came true.</summary>
    internal int WishDay = -1;

    /// <summary>Whether the companion already gave the painting of the complete figure.</summary>
    internal bool Framed;

    internal bool IsFull => Stars.Count >= SkyFigure.Full;

    internal SkyPage(string who) => Who = who;

    internal bool Has(string kind)
    {
        foreach (SkyStar star in Stars)
        {
            if (star.Kind == kind)
                return true;
        }
        return false;
    }
}

/// <summary>
/// Where the skies are kept: in the player's own mod data, as the photos of the album are. It is saved with the game, every
/// player of the farm receives it, and whoever takes the mod away loses nothing else.
/// </summary>
internal static class SkyMemory
{
    private const string PagePrefix = "juxxan.valleybuddies/Sky.", PhotoPrefix = "juxxan.valleybuddies/SkyPhoto.";

    private static readonly Dictionary<(long, string), (string Raw, SkyPage Page)> Read = new();

    /// <summary>The sky of a companion; an empty one when there is none yet.</summary>
    internal static SkyPage Of(Farmer farmer, string who)
    {
        farmer.modData.TryGetValue(PagePrefix + who, out string? raw);
        raw ??= string.Empty;
        if (Read.TryGetValue((farmer.UniqueMultiplayerID, who), out var known) && string.Equals(known.Raw, raw, StringComparison.Ordinal))
            return known.Page;
        SkyPage page = Parse(who, raw);
        Read[(farmer.UniqueMultiplayerID, who)] = (raw, page);
        return page;
    }

    /// <summary>Everybody who has at least one star with this player, from the oldest sky to the newest.</summary>
    internal static List<string> Known(Farmer farmer)
    {
        var known = new List<(string Who, int Day, int Time)>();
        foreach (string key in farmer.modData.Keys)
        {
            if (!key.StartsWith(PagePrefix, StringComparison.Ordinal))
                continue;
            SkyPage page = Of(farmer, key[PagePrefix.Length..]);
            if (page.Stars.Count > 0)
                known.Add((page.Who, page.Stars[0].Day, page.Stars[0].Time));
        }
        known.Sort((a, b) => a.Day != b.Day ? a.Day.CompareTo(b.Day) : a.Time != b.Time ? a.Time.CompareTo(b.Time) : string.CompareOrdinal(a.Who, b.Who));
        return known.ConvertAll(entry => entry.Who);
    }

    internal static void Keep(Farmer farmer, SkyPage page)
    {
        string raw = Write(page);
        farmer.modData[PagePrefix + page.Who] = raw;
        Read[(farmer.UniqueMultiplayerID, page.Who)] = (raw, page);
    }

    internal static string? PhotoOf(Farmer farmer, string who, int star) =>
        farmer.modData.TryGetValue($"{PhotoPrefix}{who}.{star}", out string? photo) && photo.Length > 0 ? photo : null;

    internal static void KeepPhoto(Farmer farmer, string who, int star, string photo) => farmer.modData[$"{PhotoPrefix}{who}.{star}"] = photo;

    /// <summary>Takes a sky away with its photos (for the test commands).</summary>
    internal static void Erase(Farmer farmer, string who)
    {
        farmer.modData.Remove(PagePrefix + who);
        for (int star = 0; star < SkyFigure.Full; star++)
            farmer.modData.Remove($"{PhotoPrefix}{who}.{star}");
        Read.Remove((farmer.UniqueMultiplayerID, who));
    }

    internal static void Forget() => Read.Clear();

    // ------------------------------------------------------------------ as text: "extra,days,lastDay,seasons,wishDay,framed|kind,day,time,place|..."
    private static string Write(SkyPage page)
    {
        var parts = new List<string> { FormattableString.Invariant($"{page.Extra},{page.Days},{page.LastDay},{page.Seasons},{page.WishDay},{(page.Framed ? 1 : 0)}") };
        foreach (SkyStar star in page.Stars)
            parts.Add(FormattableString.Invariant($"{star.Kind},{star.Day},{star.Time},{star.Place.Replace('|', ' ').Replace(',', ' ')}"));
        return string.Join('|', parts);
    }

    private static SkyPage Parse(string who, string raw)
    {
        var page = new SkyPage(who);
        if (raw.Length == 0)
            return page;
        string[] parts = raw.Split('|');
        string[] counts = parts[0].Split(',');
        page.Extra = Number(counts, 0, 0);
        page.Days = Number(counts, 1, 0);
        page.LastDay = Number(counts, 2, -1);
        page.Seasons = Number(counts, 3, 0);
        page.WishDay = Number(counts, 4, -1);
        page.Framed = Number(counts, 5, 0) == 1;
        for (int i = 1; i < parts.Length && page.Stars.Count < SkyFigure.Full; i++)
        {
            string[] star = parts[i].Split(',');
            if (star.Length == 4)
                page.Stars.Add(new SkyStar(star[0], Number(star, 1, 0), Number(star, 2, 600), star[3]));
        }
        return page;
    }

    private static int Number(string[] from, int at, int otherwise) =>
        at < from.Length && int.TryParse(from[at], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : otherwise;
}
