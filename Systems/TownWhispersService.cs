using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

/// <summary>
/// v9.5.0 The town notices things. A villager near the farmer says a short line over their head about what is going on:
/// gold that fell from the sky, a child from another farm visiting, the farmer's own child away on a trip.
/// Single player only, never in events, festivals or menus, a few lines a day and never twice from the same person.
/// No Harmony patch: it only reads the people already standing in the current location, once per second.
/// </summary>
internal static class TownWhispersService
{
    private const int CheckEveryTicks = 60;
    private const int MaxPerDay = 8;
    private const int FirstDelayTicks = 900;
    private const int MinGapTicks = 2400;
    private const int MaxGapTicks = 5400;
    private const float HearingTiles = 7f;
    private const int OddAny = 12, OddSpouse = 8, OddChild = 5, GuestAny = 10, AwayAny = 8, AwayClose = 6;

    private static readonly HashSet<string> SpokeToday = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<NPC> Near = new();
    private static readonly List<int> Topics = new();
    private static int _saidToday;
    private static ulong _nextTick;

    public static void ResetDay()
    {
        SpokeToday.Clear();
        _saidToday = 0;
        _nextTick = 0UL;
    }

    public static void Update(ulong ticks)
    {
        if (ticks % CheckEveryTicks != 0UL || _saidToday >= MaxPerDay)
            return;
        if (!Context.IsWorldReady || Game1.IsMultiplayer || Clouds.TalkAmount.IsSilent || Game1.eventUp || Game1.isFestival() || Game1.activeClickableMenu != null
            || Game1.dialogueUp || Game1.currentMinigame != null || Game1.player == null || Game1.currentLocation == null)
            return;
        if (_nextTick == 0UL)
        {
            _nextTick = ticks + FirstDelayTicks;
            return;
        }
        if (ticks < _nextTick)
            return;

        var player = Game1.player;
        var travel = GrownChildTravelService.Instance;
        string? awayId = travel.FindChildAway();
        Topics.Clear();
        if (MoneyOriginService.IsOdd(player))
        {
            Topics.Add(0);
            Topics.Add(0); // fresh gossip wins twice as often
        }
        if (travel.HasGuestToday)
            Topics.Add(1);
        if (awayId != null)
            Topics.Add(2);
        if (Topics.Count == 0)
        {
            _nextTick = ticks + MinGapTicks;
            return;
        }

        Near.Clear();
        foreach (var npc in Game1.currentLocation.characters)
        {
            if (npc == null || !npc.IsVillager || npc.IsInvisible || npc.isSleeping.Value || npc is TravelGuestNpc
                || string.IsNullOrEmpty(npc.Name) || SpokeToday.Contains(npc.Name)
                || Vector2.Distance(npc.Tile, player.Tile) > HearingTiles
                || NpcActionExecutor.Instance.IsManagedCompanion(npc.Name))
                continue;
            Near.Add(npc);
        }
        if (Near.Count == 0)
            return; // nobody around: look again in a second, the gap is already served

        var speaker = Near[Game1.random.Next(Near.Count)];
        Near.Clear();
        string? line = Compose(speaker, player, Topics[Game1.random.Next(Topics.Count)], awayId);
        if (string.IsNullOrEmpty(line))
            return;
        speaker.showTextAboveHead(line, duration: 4500);
        SpokeToday.Add(speaker.Name);
        _saidToday++;
        _nextTick = ticks + (ulong)Game1.random.Next(MinGapTicks, MaxGapTicks);
    }

    private static string? Compose(NPC npc, Farmer player, int topic, string? awayId)
    {
        bool isChild = GrownChildRegistryService.Instance.TryGetProfile(npc.Name, out _);
        switch (topic)
        {
            case 0:
                if (player.spouse == npc.Name && player.isMarriedOrRoommates())
                    return Pick("whisper.odd.spouse", OddSpouse);
                if (isChild)
                    return Pick("whisper.odd.child", OddChild);
                string who = npc.Name switch { "MarlonFay" => "marlon", "GuntherSilvian" => "gunther", "MorrisTod" => "morris", _ => npc.Name.ToLowerInvariant() };
                string own = $"whisper.odd.npc.{who}";
                if (I18n.Has(own) && Game1.random.NextDouble() < 0.6)
                    return I18n.Get(own);
                return Pick("whisper.odd.any", OddAny);
            case 1:
                return Pick("whisper.guest", GuestAny);
            default:
                if (awayId == null || !GrownChildRegistryService.Instance.TryGetProfile(awayId, out var away) || away == null
                    || string.IsNullOrWhiteSpace(away.DisplayName))
                    return null;
                // v10.0.0 The empty chair: the people closest to the traveller miss them in their own way
                string stem = string.Equals(away.PartnerNpcId, npc.Name, StringComparison.OrdinalIgnoreCase) ? "whisper.away.partner"
                    : isChild ? "whisper.away.sibling"
                    : player.spouse == npc.Name && player.isMarriedOrRoommates() ? "whisper.away.parent"
                    : "whisper.away";
                int count = stem.Length == "whisper.away".Length ? AwayAny : AwayClose;
                return I18n.Get($"{stem}.v{1 + Game1.random.Next(count)}", new { childName = away.DisplayName });
        }
    }

    private static string Pick(string stem, int count) => I18n.Get($"{stem}.v{1 + Game1.random.Next(count)}");
}
