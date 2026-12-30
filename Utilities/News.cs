using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>
/// What a farmer has already been told. Something that waits for them to do something is told again now and then, and not
/// every single morning.
/// </summary>
internal static class News
{
    private const string Key = "juxxan3.ValleyBuddies/news";

    /// <summary>Whether this was not told in the last days, and then it counts as told today.</summary>
    internal static bool IsNew(Farmer me, string what, int every)
    {
        int today = Game1.Date.TotalDays;
        what = what.Replace(';', ' ').Replace('=', ' ');
        var told = new Dictionary<string, int>(StringComparer.Ordinal);
        string text = me.modData.TryGetValue(Key, out string? kept) ? kept ?? string.Empty : string.Empty;
        foreach (string one in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] half = one.Split('=');
            if (half.Length == 2 && int.TryParse(half[1], out int day) && day <= today && today - day < 60)
                told[half[0]] = day;
        }
        if (told.TryGetValue(what, out int last) && today - last < every)
            return false;
        told[what] = today;
        me.modData[Key] = string.Join(";", told.Select(static one => $"{one.Key}={one.Value}"));
        return true;
    }
}
