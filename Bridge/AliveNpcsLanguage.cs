using System;
using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Bridge;

/// <summary>
/// v12.1.4 The language the neighbors talk in with AliveNPCs. There the player can choose one that the game does not have, such as
/// Thai or Vietnamese, and Valley Buddies kept asking for the language of the game. Now AliveNPCs is asked which one it is.
/// </summary>
internal static class AliveNpcsLanguage
{
    private static readonly MethodInfo? Named = AccessTools.TypeByName("AliveNpcs.Helpers.LanguageHelper")
        ?.GetMethod("GetLanguageName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);

    /// <summary>Its name in English, which is how the AI is told: "Spanish (Español)".</summary>
    internal static string Name
    {
        get
        {
            try
            {
                if (Named?.Invoke(null, null) is string name && !string.IsNullOrWhiteSpace(name))
                    return name;
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.LogOnce($"AliveNPCs did not say which language it talks in, so the one of the game is used: {ex.Message}", LogLevel.Trace);
            }
            return I18n.EnglishNameOf(I18n.GetActiveLanguageCode());
        }
    }
}
