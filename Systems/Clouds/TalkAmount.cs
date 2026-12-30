using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Bridge;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Systems.Memories;
using ValleyBuddies.Systems.Saloon;
using ValleyBuddies.Systems.Tidy;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// How much everybody talks by themselves: the silence between two remarks, how many clouds there are at once and how far the
/// chat climbs. What they answer when you call them is always heard.
/// </summary>
internal static class TalkAmount
{
    private const double AnswersForMs = 9000;               // after you call somebody, what is said is an answer
    private const double RemarkGapMs = 24000;               // in a quiet valley, the silence of whoever lives or walks with you
    private const int NormalClouds = 3, NormalLines = 4, FewLines = 2;
    private const double NewbornMs = 1500;                  // nobody has read a cloud that is younger than this
    private const double BreathMs = 2500;                   // between two remarks that nobody needs
    private const double ChoreGapMs = 22000;                // around half an hour of the game

    private static readonly PerScreen<double> AnswersUntil = new();
    private static readonly PerScreen<Dictionary<string, double>> BornAt = new(() => new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase));
    private static int _ours;
    private static readonly Dictionary<string, double> LastRemark = new(StringComparer.OrdinalIgnoreCase);

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private static string Mode => TogetherOptions.Current.Chatter;

    internal static bool IsSilent => Mode == TogetherOptions.TalkOff;

    /// <summary>What the silence between two remarks is multiplied by.</summary>
    internal static double GapFactor => Mode == TogetherOptions.TalkLittle ? 3.0 : 1.0;

    private static bool IsAnswering => Now < AnswersUntil.Value;

    /// <summary>How many lines of the neighbors the chat shows by itself at the same time.</summary>
    internal static int ChatLines => Mode switch
    {
        TogetherOptions.TalkLots => int.MaxValue,
        TogetherOptions.TalkNormal => NormalLines,
        TogetherOptions.TalkLittle => FewLines,
        _ => IsAnswering ? FewLines : 0
    };

    /// <summary>The farmer has just called somebody: what comes now has been asked for.</summary>
    internal static void Answering() => AnswersUntil.Value = Now + AnswersForMs;

    /// <summary>Something was being talked about in a menu, and it has closed.</summary>
    internal static void MenuChanged(IClickableMenu? before)
    {
        if (before is CloudWheelMenu or DialogueBox)
            Answering();
    }

    /// <summary>Whether a neighbor may start a remark of their own on this map. A conversation that is already going on only stops when nobody has to talk.</summary>
    internal static bool LetsStart(GameLocation place, bool isGoingOn)
    {
        string mode = Mode;
        if (mode == TogetherOptions.TalkOff)
            return false;
        if (mode == TogetherOptions.TalkLots || isGoingOn)
            return true;
        if (MemoryTalk.IsTelling)
            return false;                           // somebody is remembering something with the farmer
        int clouds = 0;
        foreach (NPC who in place.characters)
        {
            if (BubbleBreathingDirector.TimeLeft(who) > CloudSpeech.FarewellMs)
                clouds++;
        }
        return clouds < (mode == TogetherOptions.TalkNormal ? NormalClouds : 1);
    }

    /// <summary>A line of a conversation that the mod has prepared: it is heard whole, also when the room is full.</summary>
    internal static void Say(NPC who, string words, int duration)
    {
        _ours++;
        try
        {
            who.showTextAboveHead(words, duration: duration);
        }
        finally
        {
            _ours--;
        }
    }

    /// <summary>
    /// Whether a room is quiet enough for one more remark that nobody needs: nobody is in the middle of a conversation, there
    /// is one cloud at most, and no other has just been born.
    /// </summary>
    internal static bool IsCalm(GameLocation place)
    {
        string mode = Mode;
        if (mode == TogetherOptions.TalkLots)
            return true;
        if (mode == TogetherOptions.TalkOff || Newborns(BreathMs) > 0)
            return false;
        string map = place.NameOrUniqueName;
        if (AmbientTownBanterService.Instance.HasActiveSessionInLocation(map) || LivingTownVignetteService.Instance.HasActiveSessionInLocation(map) || SaloonAtmosphereService.Instance.HasActiveSessionInLocation(map))
            return false;
        int clouds = 0;
        foreach (NPC who in place.characters)
        {
            if (BubbleBreathingDirector.TimeLeft(who) > CloudSpeech.FarewellMs)
                clouds++;
        }
        return clouds <= 1;
    }

    private static int Newborns(double within)
    {
        double now = Now;
        int many = 0;
        foreach (double born in BornAt.Value.Values)
        {
            if (now >= born && now - born < within)
                many++;
        }
        return many;
    }

    private static bool IsNewborn(NPC who) => BornAt.Value.TryGetValue(who.Name, out double born) && Now >= born && Now - born < NewbornMs;

    /// <summary>v13.0.0 Whoever has just said something does the next small thing of the house in silence.</summary>
    internal static bool SpokeLately(NPC who) => Mode != TogetherOptions.TalkLots && BornAt.Value.TryGetValue(who.Name, out double born) && Now >= born && Now - born < ChoreGapMs;

    /// <summary>
    /// Some words are about to be seen. False when nobody asked for them and the valley has to be quiet; and when there are too
    /// many clouds already, the oldest one drifts away.
    /// </summary>
    internal static bool LetsBegin(NPC speaker)
    {
        if (TidyTalk.IsOffering(speaker))
            return false;                           // they have asked something, and one cloud at a time is enough
        string mode = Mode;
        if (mode == TogetherOptions.TalkLots || !Context.IsWorldReady || Game1.eventUp || GameHost.IsOn || FlightHost.IsOn || !ReferenceEquals(speaker.currentLocation, Game1.currentLocation))
            return true;
        if (mode != TogetherOptions.TalkNormal && !IsAnswering && IsRemark(speaker))
        {
            double now = Now;
            if (mode == TogetherOptions.TalkOff || LastRemark.TryGetValue(speaker.Name, out double last) && now >= last && now - last < RemarkGapMs)
                return false;
            LastRemark[speaker.Name] = now;
        }
        // every ten minutes the game lets a whole room greet at the same time: the first ones are heard, and the others are not
        // born only to die at once
        if (mode == TogetherOptions.TalkNormal && _ours == 0 && !IsAnswering && !IsRemark(speaker) && !IsNewborn(speaker) && Newborns(NewbornMs) >= NormalClouds - 1)
            return false;
        MakeRoom(speaker, mode == TogetherOptions.TalkNormal ? NormalClouds : 1);
        BornAt.Value[speaker.Name] = Now;
        return true;
    }

    /// <summary>What whoever lives or walks with a farmer says without being asked, and what other players hear from their own game.</summary>
    private static bool IsRemark(NPC speaker) =>
        TextAboveHeadPatches.IsApplyingRemoteSpeech
        || NpcActionExecutor.Instance?.IsManagedCompanion(speaker.Name) == true
        || GrownChildRegistryService.Instance.IsPlayerChildNpcName(speaker.Name)
        || speaker.getSpouse() != null;

    /// <summary>What comes now matters more than any remark: the other clouds drift away and leave them the sky.</summary>
    internal static void LeaveTheSkyTo(NPC speaker)
    {
        if (Mode != TogetherOptions.TalkLots)
            MakeRoom(speaker, 1);
    }

    private static void MakeRoom(NPC speaker, int most)
    {
        while (true)
        {
            NPC? oldest = null;
            int least = int.MaxValue, clouds = 0;
            foreach (NPC who in Game1.currentLocation.characters)
            {
                int left = ReferenceEquals(who, speaker) ? 0 : BubbleBreathingDirector.TimeLeft(who);
                if (left <= CloudSpeech.FarewellMs)
                    continue;
                clouds++;
                if (left < least && (most == 1 || !IsNewborn(who)))
                    (oldest, least) = (who, left);
            }
            if (oldest == null || clouds < most || !BubbleBreathingDirector.LetGo(oldest))
                return;
        }
    }

    internal static void Forget()
    {
        AnswersUntil.ResetAllScreens();
        BornAt.ResetAllScreens();
        LastRemark.Clear();
    }
}
