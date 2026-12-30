using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// What is said around the school: the wheel in class and by the river, the lunch, the thing they borrow to show it to the others,
/// what they tell when they come home, and what Penny says about them.
/// </summary>
internal static class SchoolTalk
{
    private const string LentKey = "juxxan3.ValleyBuddies/lent";
    private const int SpecialEvery = 8;

    private sealed class Day
    {
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);
        public bool HasBegun;
        public readonly Dictionary<string, Item> Lent = new(StringComparer.Ordinal);

        /// <summary>What Penny wants to talk about, and about whom.</summary>
        public (string Child, string Moment)? Asks;
    }

    private static readonly PerScreen<Day> Days = new(static () => new Day());

    private static string T(string key, object? tokens = null) => tokens == null ? I18n.Get("child.school." + key) : I18n.Get("child.school." + key, tokens);

    // ------------------------------------------------------------------ a new day
    internal static void NewDay()
    {
        Days.Value = new Day();
        GiveBack(Game1.player);
    }

    /// <summary>What is said about them in the valley on a day with class. Guests hear about the class a moment later than whoever runs the farm.</summary>
    private static void Morning(SchoolRoll roll)
    {
        List<Pupil> mine = roll.Pupils.Where(static one => !one.IsGrandchild && one.Kid.IsMine).ToList();
        if (mine.Count == 0)
            return;
        // one of the three has something to say about them today
        Random dice = Utility.CreateDaySaveRandom(Game1.player.UniqueMultiplayerID % 1000, 631);
        Pupil about = mine[dice.Next(mine.Count)];
        if (about.Kid.Own is not { } child || SchoolBook.Of(child) is not { } book)
            return;
        // the first days it is good to know that a lunch can be packed
        if (book.Classes < 2)
            DelayedAction.functionAfterDelay(() => Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hud.lunch", new { childName = about.Name, time = Game1.getTimeOfDayString((int)roll.Hours.Leave / 60 * 100 + (int)roll.Hours.Leave % 60) }), HUDMessage.newQuest_type) { timeLeft = 9000f }), 4000);
        if (book.Classes < 1)
            return;
        bool isPennyHome = Game1.player.spouse == "Penny";
        (string name, int many) = dice.Next(10) switch { < 6 when !isPennyHome => ("Penny", 8), < 8 => ("Vincent", 5), _ => ("Jas", 5) };
        if (Game1.getCharacterFromName(name) is { } who)
            who.CurrentDialogue.Push(new Dialogue(who, null, T($"npc.{name.ToLowerInvariant()}.v{1 + dice.Next(many)}", about.Kid.Words(Game1.player))));
    }

    internal static void EndDay()
    {
        // whatever was still at school comes back before the day is saved
        foreach (Item thing in Days.Value.Lent.Values)
            Return(Game1.player, thing);
        Days.Value.Lent.Clear();
        Game1.player.modData.Remove(LentKey);
    }

    private static void Return(Farmer me, Item thing)
    {
        if (!me.addItemToInventoryBool(thing))
            me.team.returnedDonations.Add(thing);
    }

    // ------------------------------------------------------------------ in class, by the river and on the way
    internal static void Open(Kid kid, KidPuppet body, SchoolStep step, bool isMorning)
    {
        Farmer me = Game1.player;
        me.Halt();
        bool isClass = step == SchoolStep.Class;
        if (!kid.IsMine && !isClass)
        {
            body.Cheer();
            body.Say(I18n.Get("child.hello.other.v" + (1 + Game1.random.Next(3)), kid.Words(me)));
            return;
        }
        var answers = new List<string>();
        if (isClass)
            answers.Add("learn");
        if (kid.IsMine)
        {
            answers.Add("walk");
            if (Game1.timeOfDay < 1930)
                answers.Add("ride");
            if (!isClass)
                answers.Add("hug");
        }
        answers.Add("leave");
        Ask(kid, body, T(isClass ? "ask.class" : step == SchoolStep.Plays ? "ask.river" : isMorning ? "ask.morning" : "ask.home", kid.Words(me)), answers, key => key == "walk" && isMorning && !isClass ? "walk.school" : key);
    }

    /// <summary>The same wheel of clouds as at home.</summary>
    internal static void Ask(Kid kid, NPC body, string question, List<string> answers, Func<string, string> words)
    {
        CloudThought.Let(body.Name);
        Game1.currentLocation.createQuestionDialogue(question, answers.Select(key => new Response("kid_" + key, I18n.Get("child.talk." + words(key)))).ToArray(),
            (_, key) => DelayedAction.functionAfterDelay(() => KidTalk.Do(kid, body, key), 120), body);
        CloudWheel.TakeOver(body, everyAnswer: true);
    }

    internal static void Learn(Kid kid, NPC body)
    {
        int lesson = SchoolLesson.Of(SchoolBook.Today);
        if (body is KidPuppet one)
            one.Stay(3600);
        body.faceDirection(2);
        CloudThought.Show(body, SchoolLesson.PictureOf(lesson), 1200, CloudMood.Sunny);
        ModEntry.ConversationBridge.ShowCompanionBubble(body, T("learn.v" + (1 + Game1.random.Next(3)), new { topic = SchoolLesson.Topic(lesson) }), 3600);
    }

    // ------------------------------------------------------------------ before leaving home
    private static bool IsStillHome(Child child) => SchoolDays.HasNotLeft && SchoolDays.PupilOf(child.Name) is { IsGone: false };

    /// <summary>Now and then everybody has to bring something from home.</summary>
    internal static bool WantsToBorrow(Child child) => IsStillHome(child) && SchoolBook.Of(child).Classes >= 2 && !Days.Value.Lent.ContainsKey(child.Name)
        && Utility.CreateDaySaveRandom(child.Name.Sum(static letter => letter), 619).NextDouble() < 0.24;

    private static bool CanLend(Item? item) => item is StardewValley.Object { bigCraftable.Value: false, questItem.Value: false } thing && thing.heldObject.Value == null && thing.maximumStackSize() > 1;

    /// <summary>How to lend something is only told once; after that, with nothing to lend, a click is a click as always.</summary>
    internal static bool HasSaidHow(Child child) => !CanLend(Game1.player.CurrentItem) && !Days.Value.Done.Add("how" + child.Name);

    internal static void Borrow(Child child, Action done)
    {
        Farmer me = Game1.player;
        Item? thing = me.CurrentItem;
        if (!CanLend(thing))
        {
            child.Halt();
            child.faceDirection(2);
            ModEntry.ConversationBridge.ShowCompanionBubble(child, T("lend.how", Kid.Of(child).Words(me)), 4200);
            return;
        }
        Confirm(child, T("lend.ask", new { childName = child.displayName, item = thing!.DisplayName }), () =>
        {
            if (Take(me, thing) is not { } one)
                return;
            Days.Value.Lent[child.Name] = one;
            me.modData[LentKey] = string.Create(CultureInfo.InvariantCulture, $"{one.QualifiedItemId}|{one.Quality}");
            Thank(child, "lend.thanks");
            done();
        });
    }

    /// <summary>If the game was closed while something was at school, it is not lost.</summary>
    private static void GiveBack(Farmer me)
    {
        if (!me.modData.TryGetValue(LentKey, out string? text))
            return;
        me.modData.Remove(LentKey);
        string[] part = text.Split('|');
        if (part.Length == 2 && ItemRegistry.Create(part[0], 1, Pupil.Whole(part[1]), allowNull: true) is { } thing)
            Return(me, thing);
    }

    /// <summary>With something to eat in the hand, a click before they leave gives them their lunch.</summary>
    internal static bool TryLunch(Child child)
    {
        Farmer me = Game1.player;
        if (me.CurrentItem is not StardewValley.Object { Edibility: > 0, bigCraftable.Value: false } food || !IsStillHome(child) || SchoolBook.Of(child).HasLunch || !Days.Value.Done.Add("lunch" + child.Name + food.QualifiedItemId))
            return false;
        child.Halt();
        if (food.HasContextTag("alcohol_item") || food.QualifiedItemId is "(O)395" or "(O)253" or "(O)349" or "(O)351" or "(O)772" or "(O)773" or "(O)879")
        {
            child.faceDirection(2);
            ModEntry.ConversationBridge.ShowCompanionBubble(child, T("lunch.no", Kid.Of(child).Words(me)), 3600);
            return true;
        }
        Confirm(child, T("lunch.ask", new { childName = child.displayName, item = food.DisplayName }), () =>
        {
            if (Take(me, food) is not { } one)
                return;
            SchoolDays.Send(child.Name, SchoolDays.Lunch, one.QualifiedItemId);
            me.changeFriendship(15, child);
            Thank(child, "lunch.thanks");
        });
        return true;
    }

    private static Item? Take(Farmer me, Item from)
    {
        if (!me.Items.Contains(from))
            return null;
        Item one = from.getOne();
        one.Stack = 1;
        from.Stack--;
        if (from.Stack <= 0)
            me.removeItemFromInventory(from);
        Game1.playSound("dwop");
        return one;
    }

    private static void Confirm(Child child, string question, Action yes)
    {
        Game1.player.Halt();
        Game1.currentLocation.createQuestionDialogue(question, DevicePieces.YesOrNo(Game1.currentLocation), (_, key) =>
        {
            if (key == "Yes")
                yes();
        }, child);
    }

    private static void Thank(Child child, string key)
    {
        child.faceDirection(2);
        child.jumpWithoutSound();
        child.doEmote(Character.heartEmote, false);
        ModEntry.ConversationBridge.ShowCompanionBubble(child, T(key, Kid.Of(child).Words(Game1.player)), 3400);
    }

    // ------------------------------------------------------------------ back home
    /// <summary>They have been in class today and have not told anything yet.</summary>
    internal static bool HasNews(Child child) => Game1.timeOfDay < 2300 && !SchoolDays.IsAway(child.Name) && SchoolBook.Of(child) is var book && book.Last == SchoolBook.Today && book.Told != SchoolBook.Today;

    /// <summary>What happened today at school that needs a longer talk.</summary>
    internal static string? DueAtHome(Child child) => SchoolBook.Of(child) is { Classes: >= 5 } book && !ChildAlbum.Of(child).Has(ChildAlbum.Friends) && SchoolBook.Today - book.Special >= SpecialEvery ? ChildAlbum.Friends : null;

    private static string KindOf(Item thing) => thing.Category switch
    {
        StardewValley.Object.GemCategory or StardewValley.Object.mineralsCategory => "gem",
        StardewValley.Object.FishCategory => "fish",
        StardewValley.Object.CookingCategory => "food",
        StardewValley.Object.flowersCategory => "flower",
        StardewValley.Object.monsterLootCategory => "monster",
        StardewValley.Object.EggCategory or StardewValley.Object.MilkCategory or StardewValley.Object.sellAtPierresAndMarnies => "animal",
        _ => thing is StardewValley.Object { Type: "Arch" } ? "relic" : "other"
    };

    private static string MealOf(string id)
    {
        if (ItemRegistry.GetData(id) is not { } data)
            return "other";
        bool isSweet = data.RawData is StardewValley.GameData.Objects.ObjectData { ContextTags: { } tags } && tags.Any(static tag => tag is "food_sweet" or "food_cake" or "food_bakery");
        return isSweet || data.ItemId is "220" or "221" or "222" or "223" or "232" or "233" or "234" or "243" or "608" or "611" or "612" or "604" or "651" or "731" ? "sweet"
            : data.Category == StardewValley.Object.CookingCategory ? "dish" : data.Category == StardewValley.Object.FruitsCategory ? "fruit" : "other";
    }

    private static readonly Dictionary<Season, string[]> Found = new()
    {
        [Season.Spring] = new[] { "18", "22", "16", "770", "535", "80" },
        [Season.Summer] = new[] { "402", "396", "398", "770", "535", "86" },
        [Season.Fall] = new[] { "404", "406", "408", "770", "535", "80" },
        [Season.Winter] = new[] { "418", "414", "283", "416", "535", "86" }
    };

    /// <summary>What they learned, what happened with the others, how the lunch was, and sometimes something in the pocket.</summary>
    internal static void Tell(Child child, Action done)
    {
        Farmer me = Game1.player;
        Kid kid = Kid.Of(child);
        SchoolBook book = SchoolBook.Of(child);
        Random dice = Utility.CreateDaySaveRandom(child.Name.Sum(static letter => letter), 641);
        var pages = new List<string> { SchoolLesson.Fact(SchoolLesson.Of(SchoolBook.Today)), T("tell.v" + (1 + (book.Classes + child.Name.Length) % 14), kid.Words(me)) };
        Item? present = null;
        if (Days.Value.Lent.Remove(child.Name, out Item? lent))
        {
            string kind = KindOf(lent);
            pages.Add(T("tell.lent." + kind, new { title = kid.TitleOf(me), item = lent.DisplayName }));
            me.modData.Remove(LentKey);
            if (kind != "food")
                present = lent;
            foreach (string name in new[] { "Penny", "Vincent", "Jas" })
            {
                if (me.friendshipData.ContainsKey(name) && Game1.getCharacterFromName(name) is { } who)
                    me.changeFriendship(20, who);
            }
        }
        string meal = book.HasLunch ? MealOf(book.Lunch) : string.Empty;
        if (meal.Length > 0)
            pages.Add(T("tell.lunch." + meal, new { title = kid.TitleOf(me), item = ItemRegistry.GetData(book.Lunch)?.DisplayName ?? string.Empty }));
        if (present == null && dice.NextDouble() < (meal.Length > 0 ? 0.6 : 0.3))
        {
            string[] ids = Found[Game1.season];
            present = ItemRegistry.Create("(O)" + ids[dice.Next(ids.Length)], 1);
            if (present.ItemId == "770")
                present.Stack = 3;
            pages.Add(T("tell.gift", new { title = kid.TitleOf(me), item = present.DisplayName }));
        }
        SchoolDays.Send(child.Name, SchoolDays.Told);
        done();
        child.Halt();
        child.faceDirection(2);
        me.Halt();
        Game1.multipleDialogues(pages.Select(page => child.displayName + ": " + page).ToArray());
        Game1.afterDialogues = () =>
        {
            child.doEmote(Character.heartEmote, false);
            me.changeFriendship(15, child);
            if (present != null)
                me.addItemByMenuIfNecessary(present);
        };
    }

    // ------------------------------------------------------------------ what Penny wants to say
    internal static string? DueAtClass(Child child)
    {
        ChildAlbum album = ChildAlbum.Of(child);
        SchoolBook book = SchoolBook.Of(child);
        int left = 55 + Math.Clamp(ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56, 1, 112) - child.daysOld.Value;
        if (left <= 5 && book.Classes >= 1 && !album.Has(ChildAlbum.Diploma))
            return ChildAlbum.Diploma;
        return book.Classes >= 9 && !album.Has(ChildAlbum.Essay) && SchoolBook.Today - book.Special >= SpecialEvery ? ChildAlbum.Essay : null;
    }

    internal static void Tick(SchoolRoll roll, GameLocation place, uint ticks)
    {
        Day day = Days.Value;
        if (ticks % 60 != 0)
            return;
        if (!day.HasBegun)
        {
            day.HasBegun = true;
            Morning(roll);
        }
        float now = SchoolDays.Clock;
        day.Asks = null;
        if (now >= SchoolHours.Minutes(roll.Hours.End) || Game1.timeOfDay < 700)
            return;
        foreach (Pupil one in roll.Pupils)
        {
            if (one.IsGrandchild || one.IsGone || one.Kid is not { IsMine: true, Own: { } child } || DueAtClass(child) is not { } moment || day.Done.Contains(moment + one.Id))
                continue;
            if (day.Done.Add("told" + moment + one.Id) && Utilities.News.IsNew(Game1.player, moment + one.Id, 3))
                Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hud." + moment, new { childName = one.Name }), HUDMessage.newQuest_type) { timeLeft = 8000f });
            if (one.LegAt(roll.Hours, now) is not { Step: SchoolStep.Class } || SchoolDays.Teacher(place) is not { } penny)
                continue;
            day.Asks = (one.Id, moment);
            if (ticks % 240 == 0)
                CloudThought.Show(penny, "cray:" + moment, 4600, CloudMood.Sunny);
            return;
        }
    }

    private static NPC? PennyAt(Vector2 world)
    {
        if (Days.Value.Asks == null || Game1.currentLocation == null || SchoolDays.Teacher(Game1.currentLocation) is not { } penny || Vector2.Distance(penny.Tile, Game1.player.Tile) > 4.4f)
            return null;
        return TogetherModule.IsOn(penny.Position, world) || ReferenceEquals(CloudThought.At(world), penny) ? penny : null;
    }

    internal static bool IsUnder(Vector2 world) => PennyAt(world) != null;

    internal static bool PressPenny(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? PennyAt(world) : null) ?? PennyAt(tile * 64f + new Vector2(32f))) is not { } penny || Days.Value.Asks is not { } asks || ChildhoodModule.Find(asks.Child) is not { } child)
            return false;
        CloudThought.Let(penny.Name);
        Game1.player.Halt();
        Open(child, asks.Moment);
        return true;
    }

    internal static void Open(Child child, string moment)
    {
        Farmer me = Game1.player;
        Game1.activeClickableMenu = new LittleScene(moment, me, Kid.Of(child), null, what =>
        {
            Days.Value.Done.Add(moment + child.Name);
            Days.Value.Asks = null;
            SchoolDays.Send(child.Name, SchoolDays.Special);
            ChildhoodModule.Finish(child, moment, what);
            Item paper = FamilyKeepsakes.Drawing(moment, child.displayName);
            DelayedAction.functionAfterDelay(() => me.addItemByMenuIfNecessaryElseHoldUp(paper), 500);
        });
    }
}
