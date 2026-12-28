using System;
using System.Collections.Generic;
using StardewModdingAPI;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Keeps the parts of the mod apart from each other. When one of them fails, the others go on, and the log says which one it was
/// and why. The game is not the same in every device, and one thing that is missing must not leave the whole mod without working.
/// </summary>
internal static class Parts
{
    /// <summary>A part may fail in more than one way, but the same words sixty times in each second help nobody.</summary>
    private const int MostTold = 3;

    private static readonly Dictionary<string, HashSet<string>> Told = new();

    /// <summary>Does something that belongs to one part; false when it failed.</summary>
    internal static bool Do(string part, Action what)
    {
        try
        {
            what();
            return true;
        }
        catch (Exception ex)
        {
            Tell(part, ex);
            return false;
        }
    }

    /// <summary>The same, for what is done again and again: what it needs is handed to it, so nothing new is made each time.</summary>
    internal static bool Do<T>(string part, Action<T> what, T with)
    {
        try
        {
            what(with);
            return true;
        }
        catch (Exception ex)
        {
            Tell(part, ex);
            return false;
        }
    }

    private static void Tell(string part, Exception ex)
    {
        Exception first = ex.GetBaseException();
        lock (Told)
        {
            if (!Told.TryGetValue(part, out HashSet<string>? told))
                Told[part] = told = new HashSet<string>();
            if (told.Count >= MostTold || !told.Add($"{first.GetType().Name} {first.TargetSite?.Name}"))
                return;
        }
        ModEntry.ModMonitor?.Log($"One part of the mod failed ({part}), and the rest goes on without it. If you report this, please send the whole log.\n{ex}", LogLevel.Error);
    }
}
