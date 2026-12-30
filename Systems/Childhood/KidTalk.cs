using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>What can be done with a little one after saying hello: the wheel of clouds, with things for their age.</summary>
internal static class KidTalk
{
    private static readonly PerScreen<HashSet<string>> Today = new(static () => new(StringComparer.Ordinal));

    internal static void NewDay() => Today.Value.Clear();

    /// <summary>The first click of the day is the hello of the game; this comes after it.</summary>
    private static Child? At(Vector2 world)
    {
        if (!ChildhoodModule.IsOn || Game1.currentLocation is not FarmHouse house || Game1.player.CurrentItem is StardewValley.Objects.Hat)
            return null;
        Farmer me = Game1.player;
        foreach (Child child in ChildhoodModule.Mine(house, me))
        {
            if (child.Age < 2 || child.isInCrib() || Vector2.Distance(child.Tile, me.Tile) > 2.4f || !TogetherModule.IsOn(child.Position, world))
                continue;
            if (child.hat.Value == null || me.friendshipData.TryGetValue(child.Name, out Friendship? known) && known.TalkedToToday)
                return me.friendshipData.TryGetValue(child.Name, out Friendship? friend) && friend.TalkedToToday ? child : null;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } child)
            return false;
        child.Halt();
        if (SchoolTalk.TryLunch(child))
            return true;
        Open(Kid.Of(child), child);
        return true;
    }

    internal static void Open(Kid kid, NPC body)
    {
        Farmer me = Game1.player;
        bool isHome = Game1.currentLocation is FarmHouse;
        var answers = new List<Response>();
        if (kid.Walks)
        {
            // on a day of class they can also be walked there
            if (kid.IsMine && SchoolDays.PupilOf(kid.Id) is { IsGone: false } && SchoolDays.HasNotLeft)
                answers.Add(new Response("kid_walk", I18n.Get("child.talk.walk.school")));
            if (Game1.timeOfDay < 1930)
                answers.Add(Answer("ride"));
            if (isHome && Game1.timeOfDay < 2200)
                answers.Add(Answer("hide"));
        }
        else if (kid.Look.Crawls)
        {
            answers.Add(Answer("peek"));
        }
        if (body is KidPuppet { IsInCrib: true })
            answers.Add(Answer("rock"));
        else
            answers.Add(Answer("hug"));
        answers.Add(Answer("album"));
        answers.Add(Answer("leave"));
        CloudThought.Let(body.Name);
        me.Halt();
        Game1.currentLocation.createQuestionDialogue(I18n.Get(kid.Walks ? "child.talk.walks" : body is KidPuppet { IsInCrib: true } ? "child.talk.crib" : "child.talk.crawls", kid.Words(me)), answers.ToArray(),
            (_, key) => DelayedAction.functionAfterDelay(() => Do(kid, body, key), 120), body);
        CloudWheel.TakeOver(body, everyAnswer: true);

        static Response Answer(string key) => new("kid_" + key, I18n.Get("child.talk." + key));
    }

    /// <summary>A click on whoever walks by the side of the player.</summary>
    internal static void OpenOnTheWay(Kid kid, KidPuppet body)
    {
        Game1.player.Halt();
        body.Stay(1500);
        SchoolTalk.Ask(kid, body, I18n.Get("child.talk.way", kid.Words(Game1.player)), new List<string> { "ride", "hug", "home", "leave" }, static key => key);
    }

    internal static void Do(Kid kid, NPC body, string key)
    {
        if (!StardewModdingAPI.Context.IsPlayerFree)
            return;
        Farmer me = Game1.player;
        switch (key)
        {
            case "kid_ride":
                Shoulders.Start(kid);
                Grandchildren.LookAgain();
                break;
            case "kid_walk":
                Shoulders.Start(kid, isOnFoot: true);
                break;
            case "kid_home":
                Shoulders.Stop();
                break;
            case "kid_learn":
                SchoolTalk.Learn(kid, body);
                break;
            case "kid_hide":
                HideAndSeek.Start(kid);
                break;
            case "kid_album":
                Game1.activeClickableMenu = new AlbumRoom(kid.Id);
                break;
            case "kid_rock":
                Game1.activeClickableMenu = new CradleRoom(me, kid.Look, kid.Parent is { } parent ? GrownChildren.Stage.FamilyLife.NpcOf(parent) : EveningModule.Nearby(me), isFirst: false, static () => { }, kid.IsGrandchild);
                break;
            case "kid_peek":
                Cheer(kid, body, "peek", 10);
                break;
            case "kid_hug":
                Cheer(kid, body, "hug", 12);
                break;
        }
    }

    /// <summary>A little game that ends in laughter: hearts, a jump and a few words.</summary>
    private static void Cheer(Kid kid, NPC body, string what, int points)
    {
        Farmer me = Game1.player;
        me.faceGeneralDirection(body.Position + new Vector2(32f));
        bool isFirst = Today.Value.Add(kid.Id + what);
        if (isFirst)
            Shoulders.Befriend(kid, points);
        string words = I18n.Get($"child.{what}.v{1 + Game1.random.Next(3)}", kid.Words(me));
        if (body is KidPuppet one)
        {
            one.Cheer(2200);
            one.Say(words);
        }
        else
        {
            body.Halt();
            body.faceDirection(2);
            body.jumpWithoutSound();
            ModEntry.ConversationBridge.ShowCompanionBubble(body, words, 3200);
        }
        body.doEmote(Character.heartEmote, false);
        Game1.playSound("dwop");
        Game1.playSound("give_gift");
    }
}
