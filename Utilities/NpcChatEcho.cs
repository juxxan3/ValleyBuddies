using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Utilities;

/// <summary>
/// The chat copy of what the neighbours say. With bubbles and chat together, a line used to be on screen twice, and it
/// could cover the toolbar and the lowest buttons of a menu. The chat still keeps every line (open it to read them back),
/// but it only pops up for a voice whose bubble cannot be seen, it steps aside when a menu opens, and it never climbs up the
/// screen: when there are too many lines, the oldest one fades out.
/// </summary>
internal static class NpcChatEcho
{
    private const int FadeTicks = 20;
    private const ulong HushTicks = 14UL;           // the longest that a line takes to reach the chat by itself

    /// <summary>The lines this mod has on screen right now, for each split-screen player.</summary>
    private static readonly PerScreen<List<ChatMessage>> OnScreen = new(() => new List<ChatMessage>());

    /// <summary>The last line that has been looked at, and whose words must not be seen.</summary>
    private static readonly PerScreen<ChatMessage?> LastSeen = new();
    private static readonly PerScreen<(string Name, ulong Until)> Hushed = new();

    private static bool IsChatOnly => string.Equals(ModEntry.Config?.BubbleDisplayMode, "ChatOnly", StringComparison.OrdinalIgnoreCase);

    internal static void Add(NPC? speaker, string? speakerName, string? text, Color color)
    {
        if (TalkAmount.ChatLines == 0 || !Bridge.TextAboveHeadPatches.TryAddDeduplicatedNpcChatMessage(speakerName, text, color))
            return;
        if (IsChatOnly)
            return;                                 // no bubbles: the chat is the only place to read it

        List<ChatMessage>? messages = Game1.chatBox?.messages;
        if (messages is not { Count: > 0 })
            return;

        ChatMessage line = messages[^1];
        // in the middle of a game nobody reads the chat: the line waits in it for later
        if (Game1.activeClickableMenu == null && !Systems.Games.GameHost.IsOn && !IsBubbleInSight(speaker))
            Show(line);
        else
            Hide(line);
    }

    /// <summary>Without bubbles, the words reach the chat by another way: they are counted here as well.</summary>
    internal static void Watch()
    {
        if (!IsChatOnly || Game1.chatBox?.messages is not { Count: > 0 } messages || ReferenceEquals(messages[^1], LastSeen.Value))
            return;
        int first = messages.Count - 1;
        while (first > 0 && messages.Count - first < 8 && !ReferenceEquals(messages[first - 1], LastSeen.Value))
            first--;
        LastSeen.Value = messages[^1];
        for (int i = first; i < messages.Count; i++)
        {
            if (NeighborIn(messages[i]) is not { } name)
                continue;
            if (Hushed.Value.Name == name && ModEntry.CurrentTick <= Hushed.Value.Until)
                Hide(messages[i]);
            else
                Show(messages[i]);
        }
    }

    /// <summary>These words are not going to be seen over their head, nor in the chat.</summary>
    internal static void Hush(NPC speaker)
    {
        if (IsChatOnly)
            Hushed.Value = (speaker.displayName ?? speaker.Name, ModEntry.CurrentTick + HushTicks);
    }

    /// <summary>A menu has just opened: the lines still on screen fade out instead of covering its buttons.</summary>
    internal static void StepAside()
    {
        foreach (ChatMessage line in OnScreen.Value)
            Fade(line);
        OnScreen.Value.Clear();
    }

    private static void Show(ChatMessage line)
    {
        List<ChatMessage> shown = OnScreen.Value;
        shown.RemoveAll(static old => DevicePieces.TimeLeft(old) <= 0);
        shown.Add(line);
        for (int most = TalkAmount.ChatLines; shown.Count > most; shown.RemoveAt(0))
            Fade(shown[0]);
    }

    private static void Fade(ChatMessage line) => DevicePieces.TimeLeft(line, Math.Min(DevicePieces.TimeLeft(line), FadeTicks));

    private static void Hide(ChatMessage line)
    {
        DevicePieces.Hide(line);
    }

    /// <summary>The neighbor of this map whose name goes before the words.</summary>
    private static string? NeighborIn(ChatMessage line)
    {
        if (Game1.currentLocation == null || line.message is not { Count: > 0 } parts || parts[0].message is not { } start)
            return null;
        foreach (NPC who in Game1.currentLocation.characters)
        {
            string name = who.displayName ?? who.Name;
            if (!string.IsNullOrEmpty(name) && start.Length > name.Length && start[name.Length] == ':' && start.StartsWith(name, StringComparison.Ordinal))
                return name;
        }
        return null;
    }

    private static bool IsBubbleInSight(NPC? speaker)
    {
        if (speaker?.currentLocation == null || speaker.currentLocation != Game1.currentLocation)
            return false;
        Point feet = speaker.StandingPixel;
        return Utility.isOnScreen(new Vector2(feet.X, feet.Y - 160), -32);
    }
}
