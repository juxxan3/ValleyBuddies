using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// What is lived with the children while they are little: the night they cry, the first word, the first steps. Each one is offered
/// with a cloud over the child and begins with a click. Whoever runs the farm keeps the album; the rest happens on the computer of
/// each player.
/// </summary>
internal static class ChildhoodModule
{
    /// <summary>A page of the album of a child.</summary>
    public sealed class Lived
    {
        public string Who { get; set; } = string.Empty;
        public string Moment { get; set; } = string.Empty;
        public string What { get; set; } = string.Empty;
    }

    /// <summary>From which day of their life a baby may say a word, and until which one the first steps are still the first ones.</summary>
    private const int TalksFrom = 34, WalksFrom = 55, WalksUntil = 60;
    private const string DrawnKey = "juxxan3.ValleyBuddies/drawn";

    /// <summary>What happens on many days, and is not kept in the album: something to bring to class, and what they tell when they come back.</summary>
    private const string Lend = "lend", News = "told";
    private const int CriesFrom = 2000, ParentGoesAt = 2140;
    private const float Reach = 3.6f;

    private sealed class Day
    {
        public int Date = -1;

        /// <summary>What each child of the house asks for right now.</summary>
        public readonly Dictionary<string, string> Asks = new(StringComparer.Ordinal);

        /// <summary>What has already been done today, so that it is not asked for again.</summary>
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);
        public bool IsTold;
    }

    private static readonly PerScreen<Day> Days = new(static () => new Day());

    internal static bool IsOn => TogetherOptions.Current.ChildMoments;

    private static Day Today
    {
        get
        {
            Day day = Days.Value;
            return day.Date == Game1.Date.TotalDays ? day : Days.Value = new Day { Date = Game1.Date.TotalDays };
        }
    }

    internal static void Initialize(IModHelper helper) => TogetherPost.On<Lived>("child.lived", static (_, note) =>
    {
        if (Context.IsMainPlayer)
            Keep(note);
    });

    internal static void NewDay() => Days.Value = new Day { Date = Game1.Date.TotalDays };

    internal static void Forget() => Days.ResetAllScreens();

    // ------------------------------------------------------------------ the album
    /// <summary>Something has been lived with a child for the first time.</summary>
    internal static void Live(Child child, string moment, string what = "")
    {
        if (moment != ChildAlbum.Drawing && ChildAlbum.Of(child).Has(moment))
            return;
        var note = new Lived { Who = child.Name, Moment = moment, What = what };
        if (Context.IsMainPlayer)
            Keep(note);
        else
            TogetherPost.Send("child.lived", note);
    }

    private static void Keep(Lived note)
    {
        if (Find(note.Who) is not { } child)
            return;
        if (note.Moment == ChildAlbum.Drawing)
            child.modData[DrawnKey] = string.Join(',', DrawnBy(child).Append(note.What).Distinct());
        ChildAlbum album = ChildAlbum.Of(child);
        if (!album.Add(note.Moment, Game1.Date.TotalDays, note.What))
            return;
        album.Write(child);
        ModEntry.ModMonitor?.Log($"[Childhood] A new page for {child.Name}: {note.Moment} {note.What}", LogLevel.Trace);
    }

    /// <summary>A little one of any house of the farm.</summary>
    internal static Child? Find(string name)
    {
        Child? found = null;
        Utility.ForEachLocation(place =>
        {
            if (place is FarmHouse)
                found = place.characters.OfType<Child>().FirstOrDefault(each => each.Name == name);
            return found == null;
        });
        return found;
    }

    /// <summary>The heroes of the stories that this child has already drawn.</summary>
    private static string[] DrawnBy(Child child) => child.modData.TryGetValue(DrawnKey, out string? text) ? text.Split(',', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();

    /// <summary>The morning after a story, whoever it was about is on a paper.</summary>
    private static string? ToDraw(Child child) => StoryMemory.Of(child) is { LastHero: { } hero } memory && memory.Day < Game1.Date.TotalDays && !DrawnBy(child).Contains(hero) ? hero : null;

    // ------------------------------------------------------------------ whose they are, and what they ask for
    /// <summary>The children of this farmer, or of whoever they are married to, of any age, that are in this house.</summary>
    internal static IEnumerable<Child> Mine(FarmHouse house, Farmer me)
    {
        foreach (NPC somebody in house.characters)
        {
            if (somebody is Child { IsInvisible: false } child && IsOf(child, me, house))
                yield return child;
        }
    }

    internal static bool IsOf(Child child, Farmer me, FarmHouse? house = null)
    {
        house ??= child.currentLocation as FarmHouse;
        long id = me.UniqueMultiplayerID;
        long? other = me.team.GetSpouse(id);
        return child.idOfParent.Value == id || house?.OwnerId == id || other != null && (child.idOfParent.Value == other || house?.OwnerId == other);
    }

    private static string? Wanted(Child child, Day day)
    {
        ChildAlbum album = ChildAlbum.Of(child);
        string? moment = child.Age switch
        {
            0 or 1 => Game1.timeOfDay >= CriesFrom && child.daysOld.Value >= 1 && (!album.Has(ChildAlbum.Night) || IsBadNight(child)) ? ChildAlbum.Night : null,
            2 => !album.Has(ChildAlbum.Word) && child.daysOld.Value >= TalksFrom && Game1.timeOfDay is >= 700 and < 1800 ? ChildAlbum.Word : null,
            _ => !album.Has(ChildAlbum.Steps) && child.daysOld.Value <= WalksUntil ? Game1.timeOfDay < 1850 ? ChildAlbum.Steps : null : WantedOnFoot(child, album)
        };
        return moment != null && !day.Done.Contains(child.Name + moment) ? moment : null;
    }

    /// <summary>What a child who already walks asks for, from the most urgent to the least.</summary>
    private static string? WantedOnFoot(Child child, ChildAlbum album)
    {
        int now = Game1.timeOfDay, week = Game1.dayOfMonth % 7, walking = child.daysOld.Value - WalksFrom, whole = Math.Max(8, ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56);
        if (now >= 2000 && Game1.isLightning && (!album.Has(ChildAlbum.Storm) || IsBadNight(child)))
            return ChildAlbum.Storm;
        if (!album.Has(ChildAlbum.School) && walking >= Math.Min(6, whole / 4) && now is >= 700 and < 1400 && SchoolDays.Roll != null)
            return ChildAlbum.School;
        if (now < 1100 && SchoolTalk.WantsToBorrow(child))
            return Lend;
        if (SchoolTalk.HasNews(child))
            return SchoolTalk.DueAtHome(child) ?? News;
        if (!album.Has(ChildAlbum.Tooth) && walking >= Math.Min(12, whole / 2) && now is >= 1700 and < 2200)
            return ChildAlbum.Tooth;
        if (now is >= 600 and < 1800 && ToDraw(child) != null)
            return ChildAlbum.Drawing;
        return album.Has(ChildAlbum.School) && album.DayOf(ChildAlbum.School) < Game1.Date.TotalDays && week == 4 && now is >= 1400 and < 2000 ? ChildAlbum.Homework : null;
    }

    /// <summary>After the first one there is a night like this now and then, the same one for everybody.</summary>
    private static bool IsBadNight(Child child) => Utility.CreateDaySaveRandom(child.Name.Sum(static letter => letter) * 17, 611).NextDouble() < 0.24;

    /// <summary>Whether some child is asking for something right now.</summary>
    internal static bool IsAsking => Today.Asks.Count > 0;

    internal static void Tick(uint ticks)
    {
        if (ticks % 30 != 0 || !IsOn || Game1.currentLocation is not FarmHouse house || !Moment.IsFree || GameHost.IsOn)
            return;
        Farmer me = Game1.player;
        Day day = Today;
        day.Asks.Clear();
        foreach (Child child in Mine(house, me))
        {
            if (Wanted(child, day) is not { } moment)
                continue;
            day.Asks[child.Name] = moment;
            if (ticks % 240 != 0)
                continue;
            CloudThought.Show(child, moment switch { ChildAlbum.Night => "(O)186", ChildAlbum.Word => "own:talk", ChildAlbum.Steps => "own:steps", News => "own:talk", _ => "cray:" + moment }, 4600, moment switch { ChildAlbum.Night => CloudMood.Sad, ChildAlbum.Storm => CloudMood.Storm, _ => CloudMood.Sunny });
            if (moment == ChildAlbum.Night)
                Night(house, child, me, day);
            else if (!day.IsTold && Utilities.News.IsNew(me, child.Name + moment, 3))
                Tell(day, "child.hud." + moment, child);
        }
    }

    private static void Tell(Day day, string key, Child child)
    {
        day.IsTold = true;
        Game1.addHUDMessage(new HUDMessage(I18n.Get(key, new { childName = child.displayName }), HUDMessage.newQuest_type) { timeLeft = 7000f });
    }

    /// <summary>The first time it is always the player's turn. Other nights, if the player takes long, the other parent goes.</summary>
    private static void Night(FarmHouse house, Child child, Farmer me, Day day)
    {
        if (!day.IsTold)
            Tell(day, "child.hud.night", child);
        if (Game1.timeOfDay < ParentGoesAt || !ChildAlbum.Of(child).Has(ChildAlbum.Night) || EveningModule.AtHome(house) is not { } mate)
            return;
        day.Done.Add(child.Name + ChildAlbum.Night);
        CloudThought.Let(child.Name);
        ModEntry.ConversationBridge.ShowCompanionBubble(mate, EveningModule.Turned("child.night.mate", 3, new { childName = child.displayName, playerName = EveningModule.NameFor(mate, me) }), 5200);
    }

    // ------------------------------------------------------------------ a click
    private static Child? At(Vector2 world)
    {
        if (!IsOn || Game1.currentLocation is not FarmHouse house || Today.Asks.Count == 0)
            return null;
        Vector2 feet = Game1.player.Tile;
        foreach (Child child in Mine(house, Game1.player))
        {
            if (!Today.Asks.ContainsKey(child.Name) || Vector2.Distance(child.Tile, feet) > Reach + (child.Age < 2 ? 1f : 0f))
                continue;
            // a baby is touched by touching any part of the cradle
            if (child.Age < 2 ? new Rectangle((int)child.Position.X - 72, (int)child.Position.Y - 72, 208, 176).Contains(world) : TogetherModule.IsOn(child.Position, world))
                return child;
            if (ReferenceEquals(CloudThought.At(world), child))
                return child;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } child || !Today.Asks.TryGetValue(child.Name, out string? moment))
            return false;
        // something to eat in the hand is first of all their lunch
        if (moment == Lend && SchoolTalk.TryLunch(child))
            return true;
        if (moment == Lend && SchoolTalk.HasSaidHow(child))
            return false;
        Open(child, moment);
        return true;
    }

    internal static void Open(Child child, string moment)
    {
        Farmer me = Game1.player;
        switch (moment)
        {
            case ChildAlbum.Drawing:
                GiveDrawing(child, me);
                return;
            case Lend:
                CloudThought.Let(child.Name);
                SchoolTalk.Borrow(child, () => Today.Done.Add(child.Name + Lend));
                return;
            case News:
                CloudThought.Let(child.Name);
                SchoolTalk.Tell(child, () => Today.Done.Add(child.Name + News));
                return;
        }
        NPC? mate = moment != ChildAlbum.Night ? EveningModule.Nearby(me) : Game1.currentLocation is FarmHouse house ? EveningModule.AtHome(house) : null;
        CloudThought.Let(child.Name);
        me.Halt();
        if (!me.friendshipData.ContainsKey(child.Name))
            me.friendshipData.Add(child.Name, new Friendship(250));
        Game1.activeClickableMenu = moment switch
        {
            ChildAlbum.Night => new CradleRoom(me, Little.Of(child), mate, !ChildAlbum.Of(child).Has(ChildAlbum.Night), () => Finish(child, moment)),
            ChildAlbum.Word => new WordRoom(me, Little.Of(child), mate, word => Finish(child, moment, word)),
            ChildAlbum.Steps => new StepsRoom(me, Little.Of(child), mate, () => Finish(child, moment)),
            _ => new LittleScene(moment, me, Kid.Of(child), mate, what => Finish(child, moment, what))
        };
    }

    /// <summary>A real drawing, to hang on a real wall.</summary>
    private static void GiveDrawing(Child child, Farmer me)
    {
        if (ToDraw(child) is not { } hero)
            return;
        CloudThought.Let(child.Name);
        child.Halt();
        child.faceDirection(2);
        child.jumpWithoutSound();
        Game1.playSound("dwop");
        ModEntry.ConversationBridge.ShowCompanionBubble(child, I18n.Get("child.drawing.give", new { what = I18n.Get("child.keep." + hero), title = Kid.Of(child).TitleOf(me) }), 4200);
        Finish(child, ChildAlbum.Drawing, hero);
        me.addItemByMenuIfNecessaryElseHoldUp(GrownChildren.Stage.FamilyKeepsakes.Drawing(hero, child.displayName));
    }

    internal static void Finish(Child child, string moment, string what = "")
    {
        Day day = Today;
        day.Asks.Remove(child.Name);
        if (!day.Done.Add(child.Name + moment))
            return;
        Farmer me = Game1.player;
        me.changeFriendship(20, child);
        // whoever could stay in bed is grateful for it
        if (moment == ChildAlbum.Night && me.getSpouse() is { } mate)
            me.changeFriendship(15, mate);
        Live(child, moment, what);
        if (moment == ChildAlbum.Friends)
        {
            SchoolDays.Send(child.Name, SchoolDays.Special);
            me.addItemByMenuIfNecessaryElseHoldUp(GrownChildren.Stage.FamilyKeepsakes.Drawing(ChildAlbum.Friends, child.displayName));
        }
        // after the first day of school they stay there until the class is over
        if (moment == ChildAlbum.School)
            SchoolDays.Send(child.Name, SchoolDays.Here_, at: Math.Max(1100, Game1.timeOfDay));
        if (moment == ChildAlbum.Homework && what.StartsWith('3'))
            Reward(child, me);
        GiveAlbum(me);
    }

    /// <summary>With all the answers right, there is a drawing of the family for the wall.</summary>
    private static void Reward(Child child, Farmer me)
    {
        string kind = new[] { "home", "mom", "dad", "grandpa" }[Utility.CreateDaySaveRandom(child.Name.Length).Next(4)];
        Item drawing = GrownChildren.Stage.FamilyKeepsakes.Drawing(kind, child.displayName);
        DelayedAction.functionAfterDelay(() => me.addItemByMenuIfNecessaryElseHoldUp(drawing), 500);
    }

    /// <summary>The first time there is something to remember, the family gets its album.</summary>
    internal static void GiveAlbum(Farmer me)
    {
        if (GrownChildren.Stage.FamilyKeepsakes.AlbumFor(me) is not { } album)
            return;
        DelayedAction.functionAfterDelay(() =>
        {
            if (!me.addItemToInventoryBool(album))
                Game1.createItemDebris(album, me.getStandingPosition(), 2, me.currentLocation);
            Game1.playSound("getNewSpecialItem");
            if (Context.IsPlayerFree)
                Game1.drawObjectDialogue(I18n.Get("child.album.given"));
        }, 900);
    }
}
