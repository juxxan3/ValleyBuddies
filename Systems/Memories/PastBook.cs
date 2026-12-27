using System;
using System.Collections.Generic;
using System.Globalization;
using StardewValley;

namespace ValleyBuddies.Systems.Memories;

/// <summary>Something that a neighbor has lived with a farmer and may bring up again.</summary>
internal sealed class Past
{
    /// <summary>A scene of the game or of any other mod, or a star of their sky.</summary>
    internal const string Scene = "scene", Star = "star";

    internal string Kind = Scene, Key = string.Empty, Place = string.Empty;

    /// <summary>When it was. The day of a scene from before this mod could see it is not known.</summary>
    internal int Day = -1, Time = 600;

    /// <summary>How many times they have brought it up, and the last day of them.</summary>
    internal int Told, LastTold = -1;

    /// <summary>The number of its photo, if one could be taken.</summary>
    internal int Photo = -1;
}

/// <summary>What one neighbor remembers of a farmer, from the oldest to the newest.</summary>
internal sealed class PastPage
{
    internal string Who { get; }
    internal List<Past> Things { get; } = new();
    internal int LastTold = -1;

    internal PastPage(string who) => Who = who;

    internal Past? Find(string kind, string key)
    {
        foreach (Past thing in Things)
        {
            if (thing.Kind == kind && string.Equals(thing.Key, key, StringComparison.Ordinal))
                return thing;
        }
        return null;
    }
}

/// <summary>
/// Where the memories are kept: in the player's own mod data, like the skies. They are saved with the game, everybody has
/// their own in a farm of several, and whoever takes the mod away loses nothing else.
/// </summary>
internal static class PastBook
{
    private const string PagePrefix = "juxxan.valleybuddies/Past.", PhotoPrefix = "juxxan.valleybuddies/PastPhoto.", PhotoCount = "juxxan.valleybuddies/PastPhotos";
    private const int MostThings = 28, MostPhotos = 14;

    private static readonly Dictionary<(long, string), (string Raw, PastPage Page)> Read = new();

    internal static PastPage Of(Farmer me, string who)
    {
        me.modData.TryGetValue(PagePrefix + who, out string? raw);
        raw ??= string.Empty;
        if (Read.TryGetValue((me.UniqueMultiplayerID, who), out var known) && string.Equals(known.Raw, raw, StringComparison.Ordinal))
            return known.Page;
        PastPage page = Parse(who, raw);
        Read[(me.UniqueMultiplayerID, who)] = (raw, page);
        return page;
    }

    internal static void Keep(Farmer me, PastPage page)
    {
        while (page.Things.Count > MostThings)
            page.Things.RemoveAt(0);
        string raw = Write(page);
        me.modData[PagePrefix + page.Who] = raw;
        Read[(me.UniqueMultiplayerID, page.Who)] = (raw, page);
    }

    /// <summary>Keeps a photo and gives back its number. There is room for a few: the oldest one goes away.</summary>
    internal static int KeepPhoto(Farmer me, string photo)
    {
        int number = me.modData.TryGetValue(PhotoCount, out string? raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ? count : 0;
        me.modData[PhotoPrefix + number.ToString(CultureInfo.InvariantCulture)] = photo;
        me.modData.Remove(PhotoPrefix + (number - MostPhotos).ToString(CultureInfo.InvariantCulture));
        me.modData[PhotoCount] = (number + 1).ToString(CultureInfo.InvariantCulture);
        return number;
    }

    internal static string? PhotoOf(Farmer me, int number) =>
        number >= 0 && me.modData.TryGetValue(PhotoPrefix + number.ToString(CultureInfo.InvariantCulture), out string? photo) && photo.Length > 0 ? photo : null;

    internal static void Forget() => Read.Clear();

    // ------------------------------------------------------------------ as text: "lastTold|kind,key,place,day,time,told,lastTold,photo|..."
    private static string Write(PastPage page)
    {
        var parts = new List<string> { page.LastTold.ToString(CultureInfo.InvariantCulture) };
        foreach (Past thing in page.Things)
            parts.Add(FormattableString.Invariant($"{thing.Kind},{Uri.EscapeDataString(thing.Key)},{Uri.EscapeDataString(thing.Place)},{thing.Day},{thing.Time},{thing.Told},{thing.LastTold},{thing.Photo}"));
        return string.Join('|', parts);
    }

    private static PastPage Parse(string who, string raw)
    {
        var page = new PastPage(who);
        if (raw.Length == 0)
            return page;
        string[] parts = raw.Split('|');
        page.LastTold = Number(parts[0], -1);
        for (int i = 1; i < parts.Length; i++)
        {
            string[] piece = parts[i].Split(',');
            if (piece.Length < 8)
                continue;
            page.Things.Add(new Past
            {
                Kind = piece[0],
                Key = Uri.UnescapeDataString(piece[1]),
                Place = Uri.UnescapeDataString(piece[2]),
                Day = Number(piece[3], -1),
                Time = Number(piece[4], 600),
                Told = Number(piece[5], 0),
                LastTold = Number(piece[6], -1),
                Photo = Number(piece[7], -1)
            });
        }
        return page;
    }

    private static int Number(string text, int otherwise) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : otherwise;
}
