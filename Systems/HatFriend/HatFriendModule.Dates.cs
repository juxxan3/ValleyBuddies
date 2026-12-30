using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.HatFriend.Feasts;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// The great days of the real calendar. She looks at the clock of the computer, and on five of them there is a party in the yard;
/// on a few others she does something small. Everything is offered once, and "not now" is always one of the answers.
/// </summary>
internal static partial class HatFriendModule
{
    private const string Refused = ":no", GiftDone = "hatcloud.feast.gift.done";
    private const int FromEvening = 1900, UntilDark = 1800;

    /// <summary>What day it is outside of the game, and what is left of it on this screen.</summary>
    private sealed class RealDay
    {
        public Feast What;
        public int Year;
        public bool IsLate, WaitsForNight;

        /// <summary>Somebody asked for it with an order. It does not count, so the real one still comes on its day.</summary>
        public bool IsTry;
        public double LookedAt = -60000;

        /// <summary>What she has put on the farm: a candle, six eggs, and bows for the animals.</summary>
        public Vector2? Candle;
        public readonly List<(Vector2 At, int Which)> Eggs = new();
        public int Found;
        public HUDMessage? Count;
        public bool HasBows;

        // the fireworks that are seen from the farm, and the friend who came flying
        public readonly FireShow Fires = new();
        public double NextShot = 4000;
        public Caller? Friend;

        public string Key => $"{What}-{Year}";
    }

    // ------------------------------------------------------------------ what day it is
    /// <summary>On a second screen of the same computer nobody knows whose birthday it is.</summary>
    private static bool IsKnown(Feast feast) => feast != Feast.Birthday || Context.ScreenId == 0;

    private static void LookAtCalendar(Here here)
    {
        RealDay day = here.Real;
        if (here.Clock - day.LookedAt < 2000)
            return;
        day.LookedAt = here.Clock;
        string before = day.Key;
        day.IsTry = false;
        day.What = RealDays.Today(out day.Year, out day.IsLate);
        if (!IsKnown(day.What))
            day.What = Feast.None;
        if (day.Key != before && here.Body != null)
            Dress(here);
    }

    /// <summary>What is only a try goes to a list of its own.</summary>
    private static bool IsOnlyATry(Here here) => here.Real.IsTry || RealDays.IsMoved;

    private static bool WasHeld(Here here, string key) => IsOnlyATry(here) ? here.Tried.Contains(key) : here.Home.Feasts.Contains(key);

    /// <summary>Whether there is still a party to go to today.</summary>
    private static bool HasOpenParty(Here here) => RealDays.HasParty(here.Real.What) && !WasHeld(here, here.Real.Key);

    private static MarkedDay? MarkOfToday(Here here)
    {
        DateTime now = RealDays.Now;
        return RealDays.MarkOn(now) is { } mark && Context.ScreenId == 0 && !WasHeld(here, KeyOf(mark, now)) ? mark : null;
    }

    private static string KeyOf(MarkedDay mark, DateTime now) => $"Mark-{mark.Month}-{mark.Day}-{now.Year}";

    /// <summary>What she wants to tell today, if there is something.</summary>
    private static bool HasNews(Here here)
    {
        LookAtCalendar(here);
        RealDay day = here.Real;
        if (HasOpenParty(here))
            return !WasHeld(here, day.Key + Refused) && (!day.WaitsForNight || Game1.timeOfDay >= FromEvening);
        return day.What != Feast.None && !RealDays.HasParty(day.What) && !WasHeld(here, day.Key) && Game1.timeOfDay < 2200 || MarkOfToday(here) != null;
    }

    /// <summary>"Tonight I'll come and get you", she said, and now it is dark.</summary>
    private static bool KeepsHerWord(Here here) => here.Real.WaitsForNight && Game1.timeOfDay is >= FromEvening and < 2400 && !Mishaps.MishapModule.IsOn && HasNews(here);

    private static IEnumerator? News(Here here)
    {
        if (!HasNews(here))
            return null;
        RealDay day = here.Real;
        if (HasOpenParty(here) && !WasHeld(here, day.Key + Refused) && (!day.WaitsForNight || Game1.timeOfDay >= FromEvening))
            return OfferParty(here);
        if (day.What != Feast.None && !RealDays.HasParty(day.What) && !WasHeld(here, day.Key) && Game1.timeOfDay < 2200)
            return SmallDay(here);
        return MarkOfToday(here) is { } mark ? OwnDay(here, mark) : null;
    }

    private static void Remember(Here here, string key)
    {
        if (IsOnlyATry(here))
        {
            here.Tried.Add(key);
            return;
        }
        List<string> all = here.Home.Feasts;
        if (!all.Contains(key))
            all.Add(key);
        if (all.Count > 40)
            all.RemoveRange(0, all.Count - 40);
        here.Home.Write(Game1.player);
    }

    /// <summary>Somebody who had said "not now" wants to go after all.</summary>
    private static void OpenAgain(Here here)
    {
        here.Real.WaitsForNight = false;
        if (IsOnlyATry(here))
            here.Tried.Remove(here.Real.Key + Refused);
        else
            here.Home.Feasts.Remove(here.Real.Key + Refused);
    }

    /// <summary>After a party that was only to be seen, she looks at the calendar again.</summary>
    private static IEnumerator ThenToday(Here here, IEnumerator party)
    {
        yield return party;
        here.Real = new RealDay();
    }

    /// <summary>Whoever once said no at the door is not alone on these days either.</summary>
    private static bool ComesForToday(Here here)
    {
        LookAtCalendar(here);
        return here.Real.What is Feast.NewYear or Feast.Christmas or Feast.Birthday && !here.Real.IsLate && HasOpenParty(here) && !WasHeld(here, here.Real.Key + Refused) && !here.Done.Contains("door") && !Mishaps.MishapModule.IsOn;
    }

    // ------------------------------------------------------------------ would you like to come?
    private static IEnumerator Approach(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        while (!Moment.IsFree || IsBusy(me))
            yield return null;
        one.IsRoof = false;
        one.Look.Wear("happy", "laugh");
        yield return Fly(here, SpotNear(one.currentLocation, Feet(me), 1.7f, 2.5f), 20f, 6f);
        one.LookAt(Feet(me) - new Vector2(0f, 60f));
        one.Look.Wear("happy", "smile");
        // whoever is walking has time to stop
        double born = here.Clock;
        while ((me.isMoving() || IsBusy(me)) && here.Clock - born < 6000 || !Moment.IsFree)
        {
            if (Vector2.Distance(one.Ground, Feet(me)) > 240f)
                yield return Fly(here, SpotNear(one.currentLocation, Feet(me), 1.7f, 2.5f), 20f, 7f);
            yield return null;
        }
    }

    private static string F(string key, object? tokens = null) => T("feast." + key, tokens);

    private static IEnumerator OfferParty(Here here)
    {
        RealDay day = here.Real;
        HatBody one = here.Body!;
        Feast feast = day.What;
        bool isBack = day.WaitsForNight;
        day.WaitsForNight = false;
        yield return Approach(here);
        one.Look.Wear("happy", "laugh", "raised");
        yield return Hop(here, 1, 26f);
        one.Look.Arms = null;
        if (feast == Feast.Valentine && !isBack)
        {
            yield return OfferValentine(here);
            yield break;
        }
        if (isBack)
            yield return Boxed(here, (F("offer.night"), Glad));
        else
            yield return Boxed(here, Invitation(here));
        yield return Decide(here, isWithHer: feast == Feast.Valentine && here.Done.Contains("feast.her"));
    }

    /// <summary>What she says to invite to each party.</summary>
    private static (string, int)[] Invitation(Here here)
    {
        RealDay day = here.Real;
        var tokens = new { playerName = Game1.player.Name, year = day.Year };
        return day.What switch
        {
            Feast.NewYear => new[] { (F(day.IsLate ? "offer.newyear.late" : "offer.newyear", tokens), Amazed), (F("offer.newyear.2", tokens), Glad) },
            Feast.Birthday => new[] { (F(day.IsLate ? "offer.birthday.late" : "offer.birthday", tokens), day.IsLate ? Sorry : Winks), (F("offer.birthday.2", tokens), Thinks) },
            Feast.Christmas => new[] { (F(day.IsLate ? "offer.christmas.late" : "offer.christmas", tokens), Glad), (F("offer.christmas.2", tokens), Winks) },
            _ => new[] { (F("offer.flowers", tokens), Glad), (F("offer.flowers.2", tokens), Winks) }
        };
    }

    private static IEnumerator Decide(Here here, bool isWithHer)
    {
        RealDay day = here.Real;
        HatBody one = here.Body!;
        bool isDay = Game1.timeOfDay < UntilDark && day.What != Feast.Flowers;
        var answers = new List<(string, string)> { ("cloud_party", F("offer.yes")) };
        if (isDay)
            answers.Add(("cloud_night", F("offer.later")));
        answers.Add(("cloud_notnow", F("offer.no")));
        yield return Asked(here, F("offer.ask"), answers);
        switch (here.Answer)
        {
            case "cloud_party":
                if (isDay)
                    yield return Boxed(here, (F("offer.dark"), Winks));
                yield return Celebrate(here, isWithHer);
                break;
            case "cloud_night":
                day.WaitsForNight = true;
                if (isWithHer)
                    here.Done.Add("feast.her");
                yield return Boxed(here, (F("offer.later.1"), Glad));
                break;
            default:
                Remember(here, day.Key + Refused);
                one.Look.Wear("open", "smile");
                yield return Boxed(here, (F("offer.no.1"), Plain));
                break;
        }
    }

    // ------------------------------------------------------------------ the party, and what comes after it
    private static IEnumerator Celebrate(Here here, bool isWithHer = false)
    {
        while (!Moment.IsFree)
            yield return null;
        RealDay day = here.Real;
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        (Feast feast, int year, string key) = (day.What, day.Year, day.Key);
        me.Halt();
        var room = new FeastRoom(feast, year, day.IsLate, here.Home, one, isWithHer);
        Game1.activeClickableMenu = room;
        one.IsHidden = true;                        // she is already there
        yield return null;
        while (Game1.activeClickableMenu != null)
            yield return null;
        one.IsHidden = false;
        one.Look.Wear("happy", "laugh");
        if (!room.IsHeld)
        {
            // whoever leaves in the middle can still go back today
            Remember(here, key + Refused);
            yield return Boxed(here, (F("offer.half"), Plain));
            yield break;
        }
        Remember(here, key);
        switch (feast)
        {
            case Feast.NewYear:
                yield return Present(here, ItemRegistry.Create("(O)" + (893 + Game1.random.Next(3)), 3), F("gift.newyear"), GiftDone);
                yield return AskWish(here, year);
                break;
            case Feast.Birthday:
                yield return Present(here, ItemRegistry.Create("(H)57"), F("gift.birthday"), GiftDone);
                break;
            case Feast.Christmas when room.Chosen is { } chosen:
                yield return Present(here, chosen, F("gift.christmas"), GiftDone);
                break;
            case Feast.Valentine:
                yield return Present(here, ItemRegistry.Create("(O)595"), F(isWithHer ? "gift.valentine.her" : "gift.valentine"), GiftDone);
                break;
            case Feast.Flowers:
                yield return Present(here, ItemRegistry.Create("(O)421", 12), F("gift.flowers"), GiftDone);
                break;
        }
    }

    /// <summary>One wish on a piece of paper, that she reads a year later. It stays on this computer.</summary>
    private static IEnumerator AskWish(Here here, int year)
    {
        HatBody one = here.Body!;
        if (Context.ScreenId != 0)
            yield break;
        yield return Approach(here);
        yield return Asked(here, F("wish.want", new { year }), new[] { ("cloud_wish", F("wish.write")), ("cloud_skip", F("wish.keep")) });
        if (here.Answer != "cloud_wish")
        {
            yield return Boxed(here, (F("wish.kept"), Fond));
            yield break;
        }
        string? wish = null;
        yield return AskWords(here, F("wish.title", new { year }), RealDays.Book.Wishes.GetValueOrDefault(year) ?? string.Empty, 90, words => wish = words);
        if (string.IsNullOrWhiteSpace(wish))
        {
            yield return Boxed(here, (F("wish.kept"), Fond));
            yield break;
        }
        if (!IsOnlyATry(here))
        {
            RealDays.Book.Wishes[year] = wish;
            foreach (int old in RealDays.Book.Wishes.Keys.Where(each => each < year - 5).ToList())
                RealDays.Book.Wishes.Remove(old);
            RealDays.Save();
        }
        one.Look.Wear("happy", "laugh", "raised");
        PuffOut(one);
        yield return Boxed(here, (F("wish.saved"), Fond));
    }

    /// <summary>Something that is written with the keyboard. Nothing, for whoever closes the window.</summary>
    private static IEnumerator AskWords(Here here, string title, string before, int most, Action<string> done)
    {
        while (!Moment.IsFree)
            yield return null;
        bool isWritten = false;
        void Written(string words)
        {
            words = Clean(words, most);
            done(words);
            isWritten = true;
            Game1.exitActiveMenu();
        }
        DevicePieces.AskName(Written, title, before, isLong: true);
        yield return null;
        for (double free = 0; !isWritten && free < 500;)
        {
            free = Moment.IsFree ? free + 16.7 : 0;
            yield return null;
        }
    }

    // ------------------------------------------------------------------ Valentine's Day
    /// <summary>"Hey, do you have a Valentine?" And whoever does not have one, has her.</summary>
    private static IEnumerator OfferValentine(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        RealDay day = here.Real;
        NPC? mate = FeastRoom.PartnerOf(me);
        string? name = mate?.displayName ?? (me.team.GetSpouse(me.UniqueMultiplayerID) is { } id ? Game1.getOnlineFarmers().FirstOrDefault(each => each.UniqueMultiplayerID == id)?.Name : null);
        var answers = new List<(string, string)>();
        if (name != null)
            answers.Add(("cloud_mate", F("valentine.ask.mate", new { mate = name })));
        answers.Add(("cloud_outside", F("valentine.ask.outside")));
        answers.Add(("cloud_nobody", F("valentine.ask.nobody")));
        answers.Add(("cloud_notnow", F("offer.no")));
        yield return Boxed(here, (F("offer.valentine"), Glad));
        yield return Asked(here, F("valentine.ask"), answers);
        switch (here.Answer)
        {
            case "cloud_mate":
                yield return Boxed(here, (F("valentine.mate.1"), Amazed), (F("valentine.mate.2", new { mate = name }), Winks));
                yield return Decide(here, isWithHer: false);
                break;
            case "cloud_outside":
                yield return SomebodyOutside(here);
                break;
            case "cloud_nobody":
                one.Look.Wear("left", "side", "chest");
                yield return Boxed(here, (F("valentine.nobody.1"), Thinks), (F("valentine.nobody.2"), Fond));
                one.Look.Wear("big", "smile", "chest");
                yield return Asked(here, F("valentine.will"), new[] { ("cloud_yes", F("valentine.will.yes")), ("cloud_no", F("valentine.will.no")) });
                one.Look.Arms = null;
                if (here.Answer == "cloud_yes")
                {
                    one.Look.Wear("happy", "laugh", "raised");
                    Scatter(one.currentLocation, () => LittleThings.Hearts(one.currentLocation, one.Ground - new Vector2(0f, one.Height + 120f), 6));
                    Speak(here, F("valentine.will.shout"));
                    yield return Hop(here, 3, 46f);
                    yield return 900.0;
                    yield return Boxed(here, (F("valentine.will.1"), Glad));
                    yield return Decide(here, isWithHer: true);
                }
                else
                {
                    Remember(here, day.Key);
                    yield return Boxed(here, (F("valentine.wont"), Glad));
                    yield return Present(here, ItemRegistry.Create("(O)595"), F("gift.valentine.friend"), GiftDone);
                }
                break;
            default:
                Remember(here, day.Key + Refused);
                yield return Boxed(here, (F("offer.no.1"), Plain));
                break;
        }
    }

    /// <summary>Somebody on the other side of the screen: she sends the player to tell them, and waits.</summary>
    private static IEnumerator SomebodyOutside(Here here)
    {
        HatBody one = here.Body!;
        yield return Boxed(here, (F("valentine.outside.1"), Fond), (F("valentine.outside.2"), Glad));
        one.Look.Wear("happy", "smile");
        yield return Asked(here, F("valentine.outside.wait"), new[] { ("cloud_told", F("valentine.outside.told")), ("cloud_later", F("valentine.outside.later")) });
        Remember(here, here.Real.Key);
        if (here.Answer == "cloud_told")
        {
            one.Look.Wear("happy", "laugh", "raised");
            yield return Hop(here, 2, 34f);
            one.Look.Arms = null;
            yield return Boxed(here, (F("valentine.told.1"), Amazed), (F("valentine.told.2"), Fond));
        }
        else
        {
            yield return Boxed(here, (F("valentine.later.1"), Glad));
        }
        yield return Present(here, ItemRegistry.Create("(O)595"), F("gift.valentine.outside"), GiftDone);
    }

    // ------------------------------------------------------------------ the birthday, and the calendar
    /// <summary>When is your birthday? The real one.</summary>
    private static IEnumerator AskBirthday(Here here)
    {
        if (Context.ScreenId != 0 || RealDays.HasBirthday)
            yield break;
        HatBody one = here.Body!;
        RealDays.Book.WasAsked = true;
        RealDays.Save();
        one.Look.Wear("big", "smile");
        yield return Asked(here, T("birthday.ask"), new[] { ("cloud_tellday", T("birthday.tell")), ("cloud_skip", T("birthday.skip")) });
        if (here.Answer == "cloud_tellday")
        {
            while (!Moment.IsFree)
                yield return null;
            CalendarRoom room = OpenCalendar(here, isPicking: true, null);
            yield return null;
            while (Game1.activeClickableMenu != null)
                yield return null;
            if (room.IsWritten)
            {
                here.Real.LookedAt = -60000;
                one.Look.Wear("happy", "laugh", "raised");
                PuffOut(one);
                yield return Boxed(here, (T("birthday.written", new { date = RealDays.Written(RealDays.Book.BirthMonth, RealDays.Book.BirthDay) }), Fond));
                one.Look.Arms = null;
                yield break;
            }
        }
        one.Look.Wear("happy", "smile");
        yield return Boxed(here, (T("birthday.fine"), Glad));
    }

    private static CalendarRoom OpenCalendar(Here here, bool isPicking, DateTime? page)
    {
        Game1.player.Halt();
        var room = new CalendarRoom(here.Home, isPicking, here.Body, page);
        Game1.activeClickableMenu = room;
        return room;
    }

    /// <summary>The whole calendar. A day that is marked asks for its name, and then the calendar comes back.</summary>
    private static IEnumerator ShowCalendar(Here here)
    {
        while (!Moment.IsFree)
            yield return null;
        DateTime? page = null;
        while (true)
        {
            CalendarRoom room = OpenCalendar(here, isPicking: false, page);
            yield return null;
            while (Game1.activeClickableMenu != null)
                yield return null;
            here.Real.LookedAt = -60000;
            if (room.Unnamed is not { } mark)
                yield break;
            string? name = null;
            yield return AskWords(here, T("calendar.name", new { date = RealDays.Written(mark.Month, mark.Day) }), mark.Name, 40, words => name = words);
            if (!string.IsNullOrWhiteSpace(name))
                mark.Name = name;
            else if (mark.Name.Length == 0)
                RealDays.Book.Marks.Remove(mark);           // a day without a name says nothing
            RealDays.Save();
            page = room.Page;
        }
    }

    // ------------------------------------------------------------------ midnight, for whoever is playing
    /// <summary>The last ten seconds of the year, over whatever the player is doing, and the first ones of the next.</summary>
    /// <param name="isOverMenu">Drawn after the open menu, because what is drawn with the clock stays behind it.</param>
    internal static void DrawHud(SpriteBatch b, bool isOverMenu)
    {
        Here here = Screens.Value;
        if (!IsOn || isOverMenu != Game1.activeClickableMenu is not null || !here.Home.Lives || Game1.activeClickableMenu is FeastRoom || RealDays.IsHidden(Feast.NewYear))
            return;
        DateTime now = RealDays.Now;
        double left = (new DateTime(now.Year, 12, 31).AddDays(1) - now).TotalSeconds, past = (now - new DateTime(now.Year, 1, 1)).TotalSeconds;
        bool isBefore = now is { Month: 12, Day: 31 } && left <= 10, isAfter = now is { Month: 1, Day: 1 } && past < 9;
        if (!isBefore && !isAfter)
            return;
        string words = isBefore ? Math.Ceiling(left).ToString("0", CultureInfo.InvariantCulture) : F("hud.newyear", new { year = now.Year });
        double since = isBefore ? 1 - left % 1 : past;
        float grown = 1f + 0.35f * MathF.Max(0f, 1f - (float)since * 4f), seen = isBefore ? 1f : (float)Math.Clamp((9 - past) / 1.5, 0, 1);
        SpriteFont font = Game1.dialogueFont;
        Vector2 size = font.MeasureString(words), middle = new(Game1.uiViewport.Width / 2f, 150f);
        float large = (isBefore ? 2.4f : 1.7f) * grown;
        DuoInk.Soft(b, middle, size.X * large * 1.7f + 120f, 220f, new Color(30, 22, 70), 0.55f * seen);
        for (int i = 0; i < 4; i++)
            b.DrawString(font, words, middle + new Vector2(i % 2 == 0 ? -4f : 4f, i < 2 ? -4f : 4f), new Color(60, 24, 60) * seen, 0f, size / 2f, large, SpriteEffects.None, 1f);
        b.DrawString(font, words, middle, new Color(255, 232, 150) * seen, 0f, size / 2f, large, SpriteEffects.None, 1f);
        if (isBefore)
        {
            if (here.Done.Add("count" + words))
                Game1.playSound("smallSelect");
            return;
        }
        if (here.Done.Add("midnight"))
            LiveSound.Once(FeastRoom.ChimeCue, 0.9f);
        Color[] tones = FireShow.Party;
        for (int i = 0; i < 70; i++)
        {
            float t = (float)past - i % 10 * 0.12f;
            if (t < 0f)
                continue;
            float x = middle.X + (i * 97 % 900 - 450f) + MathF.Sin(t * 3f + i) * 14f, y = middle.Y - 170f + t * (70f + i * 31 % 60);
            b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)y, (int)(t * 6f + i) % 2 == 0 ? 8 : 4, (int)(t * 6f + i) % 2 == 0 ? 4 : 8), tones[i % tones.Length] * (seen * Math.Clamp(5f - t, 0f, 1f)));
        }
    }

    // ------------------------------------------------------------------ what is seen on the farm
    private static void TickReal(Here here)
    {
        RealDay day = here.Real;
        GameLocation place = Game1.currentLocation;
        // whoever had come with her does not stay behind if something gets in the middle
        if (here.Doing != "feast")
            day.Friend = null;
        if (place is not Farm)
            return;
        FindEggs(here, place);
        // on the two great nights, somebody far away has fireworks
        bool isNight = Game1.timeOfDay is >= 2000 and < 2430 && !Game1.isRaining && day.What is Feast.NewYear or Feast.Birthday && here.Home.Lives;
        if (isNight && here.Clock > day.NextShot && Moment.IsFree)
        {
            day.NextShot = here.Clock + Any(3200f, 9000f);
            float x = Any(30f, 290f), y = Any(16f, 44f);
            Color[] tones = FireShow.Party;
            int tone = Game1.random.Next(tones.Length);
            day.Fires.Add(here.Clock, new Vector2(x + Any(-12f, 12f), 130f), new Vector2(x, y), (FireShow.Kind)Game1.random.Next(3), tones[tone], tones[(tone + 2) % tones.Length], Any(16f, 26f));
        }
        day.Fires.Tick(here.Clock, 0.45f);
    }

    /// <summary>High over the farm, as if they were far away: they stay on the window when the view moves.</summary>
    private static void DrawFires(SpriteBatch b, Here here)
    {
        if (here.Real.Fires.IsOver || Game1.currentLocation is not Farm)
            return;
        float wide = Game1.viewport.Width / 320f, tall = Game1.viewport.Height / 180f;
        here.Real.Fires.Draw(b, here.Clock, at => new Vector2(at.X * wide, at.Y * tall), 4, 0.72f);
    }

    // ------------------------------------------------------------------ the console
    /// <summary>To try each of the days without waiting for it.</summary>
    private static string OrderDate(Here here, string[] args)
    {
        string what = args.Length > 1 ? args[1] : string.Empty;
        switch (args[0])
        {
            case "date":
                DateTime now = DateTime.Now;
                if (what.Length == 0)
                {
                    RealDays.SetClock(null);
                    here.Real = new RealDay();
                    return "She looks at the real clock again.";
                }
                string[] parts = what.Split('/');
                if (parts.Length < 2 || !int.TryParse(parts[0], out int day) || !int.TryParse(parts[1], out int month) || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2024, month))
                    return "Write the day and the month, for example: vb_hatcloud date 31/12 23:58";
                int year = parts.Length > 2 && int.TryParse(parts[2], out int named) ? Math.Clamp(named, 2017, 2100) : now.Year;
                TimeSpan hour = args.Length > 2 && TimeSpan.TryParse(args[2], CultureInfo.InvariantCulture, out TimeSpan told) ? told : now.TimeOfDay;
                RealDays.SetClock(RealDays.On(year, month, day) + hour);
                here.Real = new RealDay();
                here.Tried.Clear();
                here.Done.RemoveWhere(static done => done.StartsWith("count", StringComparison.Ordinal) || done is "midnight" or "door");
                return $"For her it is {RealDays.Now.ToString("f", CultureInfo.InvariantCulture)}: {RealDays.Today(out _, out _)}.";
            case "party" or "day":
                if (!Enum.TryParse(what, ignoreCase: true, out Feast feast) || feast == Feast.None)
                    return "One of these: " + string.Join(", ", Enum.GetNames<Feast>().Skip(1));
                if (here.Body == null)
                    return "She is not here.";
                here.Real = new RealDay { What = feast, Year = RealDays.Now.Year + (feast == Feast.NewYear ? 1 : 0), LookedAt = here.Clock + 3600000, IsTry = true };
                here.Tried.RemoveWhere(each => each.StartsWith(here.Real.Key, StringComparison.Ordinal));
                Dress(here);
                bool isWithHer = args.Length > 2 && args[2] == "her", isNow = args[0] == "party" && RealDays.HasParty(feast);
                Begin(here, "feast", isNow ? ThenToday(here, Celebrate(here, isWithHer)) : RealDays.HasParty(feast) ? OfferParty(here) : SmallDay(here));
                return $"Today is {feast}.";
            default:
                if (here.Body == null)
                    return "She is not here.";
                Begin(here, "feast", what == "pick" ? AskBirthday(here) : ShowCalendar(here));
                return "The calendar.";
        }
    }
}
