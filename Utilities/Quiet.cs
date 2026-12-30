using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using StardewModdingAPI;

namespace ValleyBuddies.Utilities;

/// <summary>
/// For the small things that may fail without spoiling anything: the game goes on, and the log says once what happened and where.
/// </summary>
internal static class Quiet
{
    private static readonly ConcurrentDictionary<string, string> Told = new();

    internal static void Note(Exception what, [CallerMemberName] string where = "", [CallerLineNumber] int line = 0)
    {
        string said = $"{what.GetType().Name}: {what.Message}";
        if (Told.TryAdd($"{where}:{line}", said))
            ModEntry.ModMonitor?.Log($"[Quiet] {where}, line {line}: {said}", LogLevel.Trace);
    }
}
