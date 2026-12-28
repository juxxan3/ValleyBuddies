using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Puts the changes that a class makes on the game, each one by itself. If the game of this device has one of those methods in
/// another way, only that change is left out, and the log says which one.
/// </summary>
internal sealed class GamePatch
{
    private readonly Harmony _harmony;
    private readonly Type _ours;
    private readonly IMonitor? _monitor;
    private readonly List<string> _missing = new();
    private int _many;

    internal GamePatch(Harmony harmony, Type ours, IMonitor? monitor) => (_harmony, _ours, _monitor) = (harmony, ours, monitor);

    /// <param name="what">The method of the game, for the log.</param>
    /// <param name="prefix">The names of our methods.</param>
    internal bool On(string what, Func<MethodBase?> find, string? prefix = null, string? postfix = null, string? finalizer = null)
    {
        _many++;
        try
        {
            if (find() is { } original)
            {
                _harmony.Patch(original, prefix: Mine(prefix), postfix: Mine(postfix), finalizer: Mine(finalizer));
                return true;
            }
            _missing.Add($"{what} (this game does not have it)");
        }
        catch (Exception ex)
        {
            _missing.Add($"{what} ({ex.GetBaseException().Message})");
        }
        return false;
    }

    private HarmonyMethod? Mine(string? name) => name == null ? null : new HarmonyMethod(_ours, name);

    /// <summary>Writes in the log how it went.</summary>
    internal void Tell()
    {
        _monitor?.Log($"{_ours.Name}: {_many - _missing.Count} of {_many} changes on the game are in place.", LogLevel.Debug);
        foreach (string one in _missing)
            _monitor?.Log($"{_ours.Name} goes on without {one}.", LogLevel.Warn);
    }
}
