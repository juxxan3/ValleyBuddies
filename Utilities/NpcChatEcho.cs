using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace ValleyBuddies.Utilities;

/// <summary>
/// The chat copy of what the neighbours say. With bubbles and chat together, a line used to be on screen twice, and it
/// could cover the toolbar and the lowest buttons of a menu. The chat still keeps every line (open it to read them back),
/// but it only pops up for a voice whose bubble cannot be seen, and it steps aside when a menu opens.
/// </summary>
internal static class NpcChatEcho
{
    private const int FadeTicks = 20;

    /// <summary>The lines this mod has on screen right now, for each split-screen player.</summary>
    private static readonly PerScreen<List<ChatMessage>> OnScreen = new(() => new List<ChatMessage>());

    internal static void Add(NPC? speaker, string? speakerName, string? text, Color color)
    {
        if (!Bridge.TextAboveHeadPatches.TryAddDeduplicatedNpcChatMessage(speakerName, text, color))
            return;
        if (string.Equals(ModEntry.Config?.BubbleDisplayMode, "ChatOnly", StringComparison.OrdinalIgnoreCase))
            return;                                 // no bubbles: the chat is the only place to read it

        List<ChatMessage>? messages = Game1.chatBox?.messages;
        if (messages is not { Count: > 0 })
            return;

        ChatMessage line = messages[^1];
        // in the middle of a game nobody reads the chat: the line waits in it for later
        if (Game1.activeClickableMenu == null && !Systems.Games.GameHost.IsOn && !IsBubbleInSight(speaker))
        {
            OnScreen.Value.RemoveAll(shown => shown.timeLeftToDisplay <= 0);
            OnScreen.Value.Add(line);
            return;
        }

        line.timeLeftToDisplay = 0;
        line.alpha = 0f;
    }

    /// <summary>A menu has just opened: the lines still on screen fade out instead of covering its buttons.</summary>
    internal static void StepAside()
    {
        foreach (ChatMessage line in OnScreen.Value)
            line.timeLeftToDisplay = Math.Min(line.timeLeftToDisplay, FadeTicks);
        OnScreen.Value.Clear();
    }

    private static bool IsBubbleInSight(NPC? speaker)
    {
        if (speaker?.currentLocation == null || speaker.currentLocation != Game1.currentLocation)
            return false;
        Point feet = speaker.StandingPixel;
        return Utility.isOnScreen(new Vector2(feet.X, feet.Y - 160), -32);
    }
}
