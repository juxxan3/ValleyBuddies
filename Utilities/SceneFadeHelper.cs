using System;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Fades the screen out before a custom scene and gives it back when the scene ends or can't start.
/// </summary>
internal static class SceneFadeHelper
{
    private const float FadeSpeed = 0.02f;

    /// <summary>
    /// Darkens the screen and then runs <paramref name="onDark"/>. The game ignores the keyboard during this fade but the
    /// farmer keeps walking, so the farmer is stopped first; otherwise they could leave the map halfway through it.
    /// </summary>
    internal static void FadeOutThen(Action onDark)
    {
        Game1.player?.Halt();
        Game1.globalFadeToBlack(() => onDark(), FadeSpeed);
    }

    /// <summary>
    /// Clears the screen and then runs <paramref name="onClear"/>. If a map change took over the fade, the game is already
    /// clearing the screen by itself: a second fade would cancel both and leave the farmer frozen on a black screen.
    /// </summary>
    internal static void RestoreScreen(Action? onClear = null)
    {
        if (Game1.fadeToBlack)
        {
            onClear?.Invoke();
            return;
        }

        Game1.globalFadeToClear(() => onClear?.Invoke(), FadeSpeed);
    }
}
