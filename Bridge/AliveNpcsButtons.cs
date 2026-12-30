using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;

namespace ValleyBuddies.Bridge;

/// <summary>
/// v12.1.3 AliveNPCs has two buttons for whoever plays without a keyboard: its phone and the farm computer. They start in the same
/// corner as our companions, who were drawn on top of them and heard the same touch. This only asks where the buttons are, so
/// that on a phone the companions can make room for them. Without AliveNPCs, or if it changes, there is simply nothing to avoid.
/// </summary>
internal static class AliveNpcsButtons
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const int Side = 64;

    private static readonly List<Rectangle> Places = new();
    private static readonly PropertyInfo? Mod = AccessTools.TypeByName("AliveNpcs.ModEntry")?.GetProperty("Instance", Any);
    private static bool _failed;

    /// <summary>The buttons that can be seen now, in pixels of the interface.</summary>
    internal static List<Rectangle> Shown()
    {
        Places.Clear();
        if (_failed || Mod?.GetValue(null) is not { } alive)
            return Places;
        try
        {
            object? phone = Field(Field(alive, "_phone"), "_hudButton"), computer = Field(alive, "_computerHudButton");
            if (phone != null && Property(phone, "IsOn") is true && Property(phone, "Bounds") is Rectangle { IsEmpty: false } bounds)
                Places.Add(bounds);
            // the one of the computer appears little by little when the farmer comes near it
            if (computer != null && Property(computer, "IsOn") is true && Field(computer, "_alpha") is > 0f
                && computer.GetType().GetMethod("Place", Any, null, Type.EmptyTypes, null)?.Invoke(computer, null) is { } box
                && Property(box, "X") is int x && Property(box, "Y") is int y)
            {
                Places.Add(new Rectangle(x, y, Side, Side));
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            ModEntry.ModMonitor?.Log($"The buttons of AliveNPCs could not be found, so the companions may cover them: {ex.Message}", LogLevel.Trace);
        }
        return Places;
    }

    private static object? Field(object? whose, string name) => whose?.GetType().GetField(name, Any)?.GetValue(whose);

    private static object? Property(object whose, string name) => whose.GetType().GetProperty(name, Any)?.GetValue(whose);
}
