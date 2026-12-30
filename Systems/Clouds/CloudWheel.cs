using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Systems.Swim;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// Opens the wheel in the place of the lists of text about a companion. The questions themselves do not change: the wheel
/// answers them like the game's own box would, so everything behind them works the same with or without it.
/// </summary>
internal static class CloudWheel
{
    /// <summary>What stays of a wheel that was just closed, for a moment.</summary>
    private sealed class Leaving
    {
        public CloudWheelMenu Menu = null!;
        public double Since;
    }

    private const double WaitForNextMs = 420;

    private static readonly PerScreen<Leaving?> Left = new();
    private static readonly PerScreen<bool> HudHidden = new();

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool Enabled => TogetherOptions.Current.CloudWheel;

    // ------------------------------------------------------------------ opening
    /// <summary>
    /// Called right after a question about this companion was asked: the wheel takes its place. The last answer is the way
    /// out, unless <paramref name="everyAnswer"/> wants a cloud for it too.
    /// </summary>
    internal static void TakeOver(NPC? who, bool first = false, bool everyAnswer = false)
    {
        if (!Enabled || who == null || Game1.eventUp)
            return;
        if (Game1.activeClickableMenu is not DialogueBox box || box.GetType() != typeof(DialogueBox) || !box.isQuestion || box.characterDialogue != null)
            return;
        if (DevicePieces.AnswersOf(box) is not { Length: > 1 } answers)
            return;
        if (first && SeaBath.IsOn)
        {
            Response last = answers[^1];
            answers = Array.FindAll(answers, answer => ReferenceEquals(answer, last) || answer.responseKey is "chat" or "night_chat");
        }
        List<(string Key, string Whole, Action Do)> extras = first ? Extras(who, answers) : new();
        if (CloudWheelMenu.Room() < 4)
            return;                                 // a window too small for any wheel: the list stays

        CloudWheelMenu? before = null;
        if (Left.Value is { } leaving && Now - leaving.Since < WaitForNextMs + CloudWheelMenu.LeaveMs && ReferenceEquals(leaving.Menu.Who, who))
            before = leaving.Menu;
        Left.Value = null;

        var menu = new CloudWheelMenu(who, DevicePieces.WordsOf(box), answers, everyAnswer, extras, first ? Friends(who) : Array.Empty<NPC>(), before);
        Game1.dialogueUp = false;                   // or the game draws its old box behind
        Game1.objectDialoguePortraitPerson = null;  // the face of that box; it is already in the middle of the wheel
        Game1.activeClickableMenu = menu;
        if (Game1.displayHUD)
        {
            Game1.displayHUD = false;               // the clock and the toolbar come back as soon as it closes
            HudHidden.Value = true;
        }
    }

    /// <summary>Somebody asks the player something: every answer has a cloud, or the game's own list comes out if the player does not want the wheel.</summary>
    internal static void Ask(NPC? who, string question, Response[] answers, GameLocation.afterQuestionBehavior then, NPC? speaker = null)
    {
        if (Game1.currentLocation is not { } here)
            return;
        here.createQuestionDialogue(question, answers, then, speaker);
        TakeOver(who, everyAnswer: true);
    }

    internal static void Ask(string? who, string question, Response[] answers, GameLocation.afterQuestionBehavior then) =>
        Ask(string.IsNullOrWhiteSpace(who) ? null : Game1.getCharacterFromName(who, mustBeVillager: false), question, answers, then);

    /// <summary>What the wheel offers and the list of text did not.</summary>
    private static List<(string Key, string Whole, Action Do)> Extras(NPC who, Response[] answers)
    {
        var extras = new List<(string, string, Action)>();
        if (!Mine(who))
            return extras;
        // in the water there is only one thing to do besides talking: coming out
        if (SeaBath.IsOn)
        {
            extras.Add(("swim_out", I18n.Get("swim.leave"), () => SeaBath.Choose(who)));
            return extras;
        }
        if (SeaBath.CanOffer(who))
            extras.Add(("swim", I18n.Get("swim.go"), () => SeaBath.Choose(who)));
        extras.Add(("affection", I18n.Get("quickbar.affection"), () => NpcActionExecutor.Instance.TriggerQuickAffection(who, Game1.player)));
        if (TogetherOptions.Current.CompanionClothes && WardrobeModule.CanWear(who, out _))
            extras.Add(("wear", I18n.Get("wear.open"), () => DelayedAction.functionAfterDelay(() => FittingMenu.Open(who), 90)));
        if (TogetherOptions.Current.Wishes)
            extras.Add(("sky", I18n.Get("sky.open"), () => SkyMenu.Open(who.Name)));

        // to play: what suits this season, and the stones wherever there is water
        bool asksForStones = Array.Exists(answers, static answer => answer.responseKey == "beach_pebbles");
        List<(string Key, string Whole, Action Do)> games = PlayWheel.Games(who, asksForStones ? GameKind.Stones : null);
        if (games.Count > 2)
            extras.Add(("games", I18n.Get("games.menu"), () => DelayedAction.functionAfterDelay(() => PlayWheel.Open(who), 90)));
        else
            extras.AddRange(games);
        if (OwnKart.Of(Game1.player) != null && DriveHost.CanStart(Game1.currentLocation))
            extras.Add(("kart", I18n.Get("air.drive.menu"), static () => DelayedAction.functionAfterDelay(static () => Parking.Whistle(), 90)));
        return extras;
    }

    /// <summary>The companions of this player, without <paramref name="but"/>.</summary>
    internal static List<NPC> Companions(NPC but) => Friends(but);

    private static bool Mine(NPC who) => NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out var info) && (info.FarmerId == 0 || info.FarmerId == Game1.player.UniqueMultiplayerID);

    /// <summary>The other companions of this player.</summary>
    private static List<NPC> Friends(NPC who)
    {
        var friends = new List<NPC>();
        if (!Mine(who))
            return friends;
        foreach (CompanionHudSnapshot snapshot in NpcActionExecutor.Instance.GetCompanionHudSnapshots(Game1.player.UniqueMultiplayerID))
        {
            if (snapshot.PrimaryNpc != null && !ReferenceEquals(snapshot.PrimaryNpc, who) && friends.Count < 4)
                friends.Add(snapshot.PrimaryNpc);
        }
        return friends;
    }

    /// <summary>Opens the wheel of another companion.</summary>
    internal static void OpenFor(NPC who)
    {
        DelayedAction.functionAfterDelay(() =>
        {
            if (Context.IsWorldReady && !Game1.eventUp && Game1.activeClickableMenu == null)
                NpcActionExecutor.Instance.ShowFollowerActionMenu(who, Game1.player);
        }, 60);
    }

    // ------------------------------------------------------------------ what the wheel asks about somebody
    internal static bool IsFollowing(NPC who) => NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out var info) && info.IsFollowing;

    internal static bool IsRomantic(NPC who) => Game1.player.friendshipData.TryGetValue(who.Name, out Friendship? friendship) && (friendship.IsDating() || friendship.IsMarried());

    /// <summary>The hearts with somebody and how many there can be; none for who has no friendship.</summary>
    internal static int Hearts(NPC who, out int most)
    {
        most = 0;
        if (!Game1.player.friendshipData.TryGetValue(who.Name, out Friendship? friendship))
            return 0;
        int hearts = friendship.Points / NPC.friendshipPointsPerHeartLevel;
        most = Math.Max(hearts, Utility.GetMaximumHeartsForCharacter(who));
        if (who.datable.Value && !friendship.IsDating() && !friendship.IsMarried())
            most = Math.Max(hearts, 8);
        most = Math.Min(most, 14);
        return Math.Min(hearts, most);
    }

    /// <summary>The options that open another wheel: the person in the middle stays between one and the next.</summary>
    internal static bool OpensAnother(string key) => key is "games" or "work_submenu" or "activities_submenu" or "night_activities_submenu" or "invite_date" or "cave_tactics" or "chop_trees" or "fetch_chest"
        or "tidy_chests" or "vb_tidy_chests" or "tidy_less" or "tidy_other";

    // ------------------------------------------------------------------ closing
    internal static void Leave(CloudWheelMenu menu)
    {
        Left.Value = new Leaving { Menu = menu, Since = Now };
        if (!menu.Continues)
            ShowHud();
    }

    /// <summary>Whoever closes the wheel, and however, the clock and the toolbar come back.</summary>
    internal static void Watch()
    {
        if (!HudHidden.Value || Game1.activeClickableMenu is CloudWheelMenu)
            return;
        bool another = Left.Value is { } leaving && leaving.Menu.Continues && Now - leaving.Since < WaitForNextMs && Game1.activeClickableMenu == null;
        if (!another)
            ShowHud();
    }

    private static void ShowHud()
    {
        if (!HudHidden.Value)
            return;
        HudHidden.Value = false;
        Game1.displayHUD = true;
    }

    /// <summary>The clouds going back after the wheel is closed. The game is not waiting for them.</summary>
    internal static void DrawLeaving(SpriteBatch b)
    {
        if (Left.Value is not { } leaving)
            return;
        double since = Now - leaving.Since;
        double stays = leaving.Menu.Continues && Game1.activeClickableMenu == null ? WaitForNextMs : 0;
        if (since < 0 || since > stays + CloudWheelMenu.LeaveMs || Game1.activeClickableMenu != null)
        {
            Left.Value = null;
            return;
        }
        leaving.Menu.DrawLeaving(b, since, since < stays, since - stays, Now);
    }

    internal static void Reset()
    {
        ShowHud();
        Left.ResetAllScreens();
        HudHidden.ResetAllScreens();
    }
}
