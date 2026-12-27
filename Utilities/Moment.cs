using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>Whether this is a good moment to open something on the screen of the player.</summary>
/// <remarks>
/// SMAPI says that the player is free also while the screen goes dark to change place. A dialogue that opens right then
/// stops the light from coming back (the game waits for it), and everything stays black.
/// </remarks>
internal static class Moment
{
    public static bool IsChangingPlace => Game1.fadeToBlack || Game1.globalFade || Game1.isWarping || Game1.newDay;

    public static bool IsFree => Context.IsPlayerFree && !IsChangingPlace;
}
