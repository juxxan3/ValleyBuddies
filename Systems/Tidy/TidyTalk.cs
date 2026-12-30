using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// Everything that is said before somebody touches your chests. The family offers it by themselves when there is a real mess,
/// and nobody opens a lid until you say yes. The other companions are embarrassed, and want to be paid. And if you leave
/// everything any which way and run off, whoever loves you tells you not to worry.
/// </summary>
internal static class TidyTalk
{
    internal const int Every = 30;                                  // ticks between looks

    private const int FirstHour = 830, LastHour = 1930, HurryFrom = 630, HurryUntil = 2100;
    private const int DaysAfterNo = 3, DaysAfterSilence = 2, HurriesEachDay = 2, HurryRest = 200;
    private const double NearForMs = 1200, LookGapMs = 8000, WaitMs = 24000;
    private const float Reach = 4.3f, ArmsReach = 3.2f, OffersWhenMess = 1.4f;

    /// <summary>How little disorder is enough when it is the farmer who asks.</summary>
    internal const float AskedWhenMess = 0.35f;
    private const float ClockWide = 320f;

    // what a companion who is not of the family asks for
    private const int BasePrice = 60, PriceOfEach = 9, LeastPrice = 100, PlacesAtMost = 3;
    private const float Haggled = 0.75f;

    private sealed class Offer
    {
        public NPC Who = null!;
        public CloudNote Words = null!;
        public double Since, Until;
        public bool IsOver;
        public Rectangle Box;                                       // on the screen
    }

    private sealed class Today
    {
        public Offer? Offer;
        public readonly Dictionary<string, double> Near = new(StringComparer.Ordinal);
        public readonly HashSet<string> Asked = new(StringComparer.Ordinal);
        /// <summary>Who has already been asked for a better price, and what part of it they take now.</summary>
        public readonly Dictionary<string, float> Haggled = new(StringComparer.Ordinal);
        public double LookAt;

        // the chest that is open now, and what was in it
        public Chest? Open;
        public GameLocation? OpenAt;
        public double OpenSince;
        public readonly HashSet<Item> Before = new(ReferenceEqualityComparer.Instance);
        public int Hurries, HurryAfter;
    }

    private static readonly PerScreen<Today> Days = new(() => new Today());

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Forget() => Days.ResetAllScreens();

    private static void Say(NPC who, string words, int ms = 4600) => ModEntry.ConversationBridge.ShowCompanionBubble(who, words, ms);

    /// <summary>What they say once the question has closed, so it is not lost behind it.</summary>
    private static void SayAfter(NPC who, string words, int ms = 4600) => DelayedAction.functionAfterDelay(() =>
    {
        if (Context.IsWorldReady && ReferenceEquals(who.currentLocation, Game1.currentLocation))
            Say(who, words, ms);
    }, 700);

    // ------------------------------------------------------------------ the family offers it
    internal static void Tick()
    {
        Today day = Days.Value;
        if (!TidyModule.IsOn || !TogetherOptions.Current.TidyOffers || Game1.eventUp || !ValleyBuddies.Utilities.Moment.IsFree || Game1.isFestival() || Game1.player is not { currentLocation: { } place } me)
            return;
        LookAtGround(day, place, me);
        double now = Now;
        if (day.Offer != null || TalkAmount.IsSilent || Game1.timeOfDay is < FirstHour or >= LastHour || now < day.LookAt || me.UsingTool)
            return;
        foreach (NPC who in place.characters)
        {
            if (Vector2.Distance(who.Tile, me.Tile) > Reach || !WouldOffer(day, who, me))
            {
                day.Near.Remove(who.Name);
                continue;
            }
            double near = day.Near.GetValueOrDefault(who.Name) + Every * 1000.0 / 60.0;
            day.Near[who.Name] = near;
            if (near < NearForMs || IsInTheMiddleOfSomething(who))
                continue;                                           // what they were saying comes first, and then this
            day.LookAt = now + LookGapMs;
            day.Near.Clear();
            if (TidyModule.Messy(me, OffersWhenMess) is { Count: > 0 } messy)
                Open(day, who, me, messy[0].Place, now);
            return;
        }
    }

    private static bool WouldOffer(Today day, NPC who, Farmer me) =>
        who.IsVillager && !day.Asked.Contains(who.Name) && TidyModule.IsFamily(who, me) && TidyModule.IsFree(who, me)
        && TidyMarks.AnswerTo(me, who.Name) == TidyMarks.Answer.None && TidyMarks.AskFrom(me, who.Name) <= Game1.Date.TotalDays;

    private static bool IsInTheMiddleOfSomething(NPC who) =>
        who.IsEmoting || !Utility.isOnScreen(who.Position, 0) || BubbleBreathingDirector.HasActiveBubble(who) || CloudThought.IsThinking(who.Name) || Offering.IsOpen(who);

    private static void Open(Today day, NPC who, Farmer me, GameLocation place, double now)
    {
        day.Asked.Add(who.Name);
        string words = TidyPlan.HasChests(place)
            ? TidyWords.Any("tidy.ask", 3, new { playerName = TidyWords.NameFor(who, me), where = TidyPlaces.Where(place) })
            : I18n.Get("tidy.ask.ground", new { playerName = TidyWords.NameFor(who, me) });
        TalkAmount.LeaveTheSkyTo(who);
        day.Offer = new Offer { Who = who, Words = new CloudNote(who, words, CloudMood.Sunny, 420), Since = now, Until = now + CloudNote.TimeFor(words) + WaitMs };
        who.faceTowardFarmerForPeriod((int)CloudNote.TimeFor(words) + 3000, 5, false, me);
        BubbleBreathingDirector.Instance.RecordSpeech(who.currentLocation, who, ModEntry.CurrentTick, (int)CloudNote.TimeFor(words) + 4000, isPrioritySpeech: true);
        ModEntry.ModMonitor?.Log($"[Tidy] {who.Name} offers to tidy up ({place.NameOrUniqueName}).", LogLevel.Trace);
    }

    /// <summary>Whether they are waiting for an answer: until then they do not talk about anything else.</summary>
    internal static bool IsOffering(NPC who) => Days.Value.Offer is { IsOver: false } offer && ReferenceEquals(offer.Who, who);

    /// <summary>Makes somebody offer it at once, for the tests.</summary>
    internal static bool OfferNow(NPC who)
    {
        if (TidyModule.Messy(Game1.player, OffersWhenMess) is not { Count: > 0 } messy)
            return false;
        Open(Days.Value, who, Game1.player, messy[0].Place, Now);
        return true;
    }

    /// <summary>
    /// A click on whoever is offering it, or on whoever is at it right now. <paramref name="isFree"/> is whether there is
    /// nothing else under the pointer.
    /// </summary>
    internal static bool Answer(ICursorPosition cursor, bool isFree)
    {
        Farmer me = Game1.player;
        Today day = Days.Value;
        if (day.Offer is { IsOver: false } offer && Now - offer.Since > 300 && ReferenceEquals(offer.Who.currentLocation, me.currentLocation)
            && Vector2.Distance(offer.Who.Tile, me.Tile) <= ArmsReach && (IsOn(offer.Who, cursor) || isFree && IsIn(offer.Box, cursor)))
        {
            Close(offer);
            Question(offer.Who, me, isAsked: false);
            return true;
        }
        if (!TidyModule.IsOn)
            return false;
        foreach (NPC who in Game1.currentLocation.characters)
        {
            if (TidyShow.IsWorking(who) && Vector2.Distance(who.Tile, me.Tile) <= ArmsReach && IsOn(who, cursor) && IsMine(who, me))
            {
                HowIsItGoing(who, me);
                return true;
            }
        }
        return false;
    }

    /// <summary>The same for whoever the farmer has walked up to on a phone, where there is no pointer to look at any more.</summary>
    internal static bool Meets(NPC who)
    {
        Farmer me = Game1.player;
        if (Days.Value.Offer is { IsOver: false } offer && ReferenceEquals(offer.Who, who))
        {
            Close(offer);
            Question(who, me, isAsked: false);
            return true;
        }
        if (!TidyModule.IsOn || !TidyShow.IsWorking(who) || !IsMine(who, me))
            return false;
        HowIsItGoing(who, me);
        return true;
    }

    private static bool IsMine(NPC who, Farmer me) =>
        NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out var with) ? with.FarmerId == me.UniqueMultiplayerID : TidyModule.IsFamily(who, me);

    private static bool IsOn(NPC who, ICursorPosition cursor)
    {
        Vector2 tile = cursor.GrabTile;
        bool isTouched = DevicePieces.WasMouseVisible
            ? TogetherModule.IsOn(who.Position, cursor.AbsolutePixels)
            : who.GetBoundingBox().Intersects(new Rectangle((int)tile.X * 64, (int)tile.Y * 64, 64, 64));
        return isTouched && MakeWay.IsFor(who, cursor);
    }

    private static bool IsIn(Rectangle box, ICursorPosition cursor) =>
        DevicePieces.WasMouseVisible && box.Contains((int)cursor.AbsolutePixels.X - Game1.viewport.X, (int)cursor.AbsolutePixels.Y - Game1.viewport.Y);

    // ------------------------------------------------------------------ asking them
    /// <summary>The farmer asks somebody to do it: the family says yes, and the others name their price.</summary>
    internal static void Ask(NPC who)
    {
        Farmer me = Game1.player;
        if (TidyShow.IsWorking(who))
        {
            HowIsItGoing(who, me);
            return;
        }
        bool isFamily = TidyModule.IsFamily(who, me);
        if (!isFamily && !TidyPlaces.IsTheirs(me.currentLocation, me))
        {
            Say(who, I18n.Get("tidy.far"));
            return;
        }
        if (Messy(me).Count == 0)
            AllIsWell(who, me);
        else if (isFamily || TidyMarks.IsOwed(me, who.Name))
            Question(who, me, isAsked: true);
        else
            Deal(who, me, DealLine(who, me));
    }

    /// <summary>Whether somebody of the family can be asked right now, for the questions that already exist.</summary>
    internal static bool CanBeAsked(NPC who, Farmer me) => TidyModule.IsOn && TidyModule.IsFamily(who, me) && TidyModule.IsFree(who, me);

    /// <summary>Whether there is anything to put in order at all, when it is the farmer who asks.</summary>
    internal static List<(GameLocation Place, int Things, int Moves)> Messy(Farmer me) => TidyModule.Messy(me, AskedWhenMess);

    /// <summary>There is nothing to do, but the notebook can be looked at all the same.</summary>
    private static void AllIsWell(NPC who, Farmer me)
    {
        if (!TidyPlaces.Of(me).Exists(static place => place.IsActiveLocation() && TidyPlan.AllChests(place) > 0))
        {
            Say(who, I18n.Get("tidy.nochests"));
            return;
        }
        var answers = new List<Response> { new("tidy_plan", I18n.Get("tidy.answer.book")) };
        AddHabit(answers, who, me);
        answers.Add(new Response("tidy_no", I18n.Get("tidy.answer.fine")));
        Game1.currentLocation.createQuestionDialogue(I18n.Get("tidy.already"), answers.ToArray(), (_, key) =>
        {
            if (key != "tidy_no")
                Reply(who, me, key, isAsked: true);
        }, who);
        CloudWheel.TakeOver(who, everyAnswer: true);
    }

    /// <summary>Whether they do it on their own, which only the family offers.</summary>
    private static void AddHabit(List<Response> answers, NPC who, Farmer me)
    {
        if (!TidyModule.IsFamily(who, me))
            return;
        answers.Add(TidyMarks.AnswerTo(me, who.Name) == TidyMarks.Answer.Always
            ? new Response("tidy_onlyasked", I18n.Get("tidy.answer.onlyasked"))
            : new Response("tidy_always", I18n.Get("tidy.answer.always")));
    }

    private static void Question(NPC who, Farmer me, bool isAsked)
    {
        var answers = new List<Response>
        {
            new("tidy_yes", I18n.Get("tidy.answer.yes")),
            new("tidy_plan", I18n.Get("tidy.answer.plan"))
        };
        AddHabit(answers, who, me);
        answers.Add(new Response("tidy_later", I18n.Get("tidy.answer.later")));
        if (!isAsked)
            answers.Add(new Response("tidy_never", I18n.Get("tidy.answer.never")));

        string words = TidyMarks.IsOwed(me, who.Name) ? I18n.Get("tidy.owed") : I18n.Get("tidy.question", new { playerName = TidyWords.NameFor(who, me) });
        Game1.currentLocation.createQuestionDialogue(words, answers.ToArray(), (_, key) => Reply(who, me, key, isAsked), who);
        CloudWheel.TakeOver(who, everyAnswer: true);
    }

    private static void Reply(NPC who, Farmer me, string key, bool isAsked)
    {
        switch (key)
        {
            case "tidy_yes":
                if (TidyMarks.AnswerTo(me, who.Name) == TidyMarks.Answer.Never)
                    TidyMarks.Remember(me, who.Name, TidyMarks.Answer.None);
                Begin(who, me, "tidy.reply.yes.v" + Game1.random.Next(1, 4));
                break;
            case "tidy_plan":
                DelayedAction.functionAfterDelay(() => TidyMenu.Open(who, me), 90);
                break;
            case "tidy_always":
                TidyMarks.Remember(me, who.Name, TidyMarks.Answer.Always);
                if (Messy(me).Count > 0)
                    Begin(who, me, "tidy.reply.always");
                else
                    SayAfter(who, I18n.Get("tidy.reply.always"));
                break;
            case "tidy_onlyasked":
                TidyMarks.NotUntil(me, who.Name, Game1.Date.TotalDays + DaysAfterNo);
                SayAfter(who, I18n.Get("tidy.reply.onlyasked"));
                break;
            case "tidy_never":
                TidyMarks.Remember(me, who.Name, TidyMarks.Answer.Never);
                SayAfter(who, I18n.Get("tidy.reply.never"));
                break;
            default:
                if (!isAsked)
                    TidyMarks.NotUntil(me, who.Name, Game1.Date.TotalDays + DaysAfterNo);
                SayAfter(who, I18n.Get("tidy.reply.later"));
                break;
        }
    }

    /// <summary>They get to work wherever it is needed.</summary>
    internal static void Begin(NPC who, Farmer me, string key, List<string>? places = null, int price = 0)
    {
        SayAfter(who, I18n.Get(key, new { playerName = TidyWords.NameFor(who, me) }), 3600);
        TidyModule.Order(new TidyOrder { Who = who.Name, Farmer = me.UniqueMultiplayerID, Way = TidyWay.Asked, Places = places ?? new List<string>(), Price = price });
    }

    private static void HowIsItGoing(NPC who, Farmer me)
    {
        (int moved, int left) = TidyShow.CountOf(who);
        var answers = new List<Response>
        {
            new("tidy_go", I18n.Get("tidy.answer.go")),
            new("tidy_stop", I18n.Get("tidy.answer.stop"))
        };
        bool isCompanion = NpcActionExecutor.Instance.TryGetCompanionInfo(who.Name, out _);
        if (isCompanion)
            answers.Add(new Response("tidy_other", I18n.Get("tidy.answer.other")));
        string words = moved + left == 0 ? I18n.Get("tidy.how.busy") : left <= 2 ? I18n.Get("tidy.how.almost") : I18n.Get(moved < 2 ? "tidy.how.start" : "tidy.how", new { moved, left });
        Game1.currentLocation.createQuestionDialogue(words, answers.ToArray(), (_, key) =>
        {
            switch (key)
            {
                case "tidy_stop":
                    TidyModule.Stop(who);
                    break;
                case "tidy_other":
                    CloudWheel.OpenFor(who);
                    break;
                default:
                    who.doEmote(CloudWheel.IsRomantic(who) ? 20 : 32);
                    break;
            }
        }, who);
        CloudWheel.TakeOver(who, everyAnswer: true);
    }

    // ------------------------------------------------------------------ a deal
    /// <summary>What they say when somebody asks them to put their hands in other people's things.</summary>
    private static string DealLine(NPC who, Farmer me)
    {
        string own = "tidy.deal." + who.Name;
        var tokens = new { playerName = TidyWords.NameFor(who, me) };
        return I18n.Has(own) ? I18n.Get(own, tokens) : I18n.Get("tidy.deal." + NpcPersonalityDialogueService.GetPersonalityArchetype(who), tokens);
    }

    /// <summary>What it costs: more the more there is to move, and less for a good friend.</summary>
    internal static int PriceOf(NPC who, Farmer me, int things)
    {
        int hearts = Math.Clamp(me.getFriendshipHeartLevelForNPC(who.Name), 0, 10);
        float price = (BasePrice + things * PriceOfEach) * (1f - hearts * 0.04f);
        if (me.friendshipData.TryGetValue(who.Name, out Friendship? bond) && bond.IsDating())
            price *= 0.5f;
        float cut = Days.Value.Haggled.GetValueOrDefault(who.Name, 1f);
        return (int)MathF.Round(Math.Max(LeastPrice, price) * cut / 10f) * 10;
    }

    private static void Deal(NPC who, Farmer me, string words)
    {
        List<(GameLocation Place, int Things, int Moves)> messy = Messy(me);
        if (messy.Count == 0)
            return;
        Today day = Days.Value;
        var answers = new List<Response>();
        var deals = new Dictionary<string, (List<string> Places, int Price)>(StringComparer.Ordinal);
        int all = 0;
        for (int i = 0; i < messy.Count; i++)
        {
            all += messy[i].Things;
            if (messy.Count == 1 || i >= PlacesAtMost)
                continue;
            int price = PriceOf(who, me, messy[i].Things);
            string key = "tidy_place_" + i;
            deals[key] = (new List<string> { messy[i].Place.NameOrUniqueName }, price);
            answers.Add(new Response(key, I18n.Get("tidy.deal.place", new { where = TidyPlaces.Where(messy[i].Place), price })));
        }
        int whole = PriceOf(who, me, all);
        deals["tidy_all"] = (messy.ConvertAll(static one => one.Place.NameOrUniqueName), whole);
        answers.Add(new Response("tidy_all", I18n.Get(messy.Count == 1 ? "tidy.deal.yes" : "tidy.deal.all", new { price = whole })));
        if (!day.Haggled.ContainsKey(who.Name))
            answers.Add(new Response("tidy_less", I18n.Get("tidy.deal.less")));
        answers.Add(new Response("tidy_plan", I18n.Get("tidy.answer.plan")));
        answers.Add(new Response("tidy_no", I18n.Get("tidy.deal.no")));

        Game1.currentLocation.createQuestionDialogue(words, answers.ToArray(), (_, key) =>
        {
            if (key == "tidy_less")
            {
                // the better they know you, the easier it is
                bool isAgreed = Game1.random.NextDouble() < 0.35 + 0.05 * Math.Min(10, me.getFriendshipHeartLevelForNPC(who.Name));
                day.Haggled[who.Name] = isAgreed ? Haggled : 1f;
                DelayedAction.functionAfterDelay(() => Deal(who, me, I18n.Get(isAgreed ? "tidy.less.ok" : "tidy.less.no")), 90);
            }
            else if (key == "tidy_plan")
            {
                DelayedAction.functionAfterDelay(() => TidyMenu.Open(who, me), 90);
            }
            else if (deals.TryGetValue(key, out var deal))
            {
                Pay(who, me, deal.Places, deal.Price);
            }
            else
            {
                SayAfter(who, I18n.Get("tidy.reply.later"));
            }
        }, who);
        CloudWheel.TakeOver(who, everyAnswer: true);
    }

    private static void Pay(NPC who, Farmer me, List<string> places, int price)
    {
        if (!CoopWalletHelper.TrySpendFarmerMoney(me, price))
        {
            SayAfter(who, I18n.Get("tidy.poor", new { price }));
            return;
        }
        Game1.playSound("purchase");
        Begin(who, me, TidyModule.HandsOf(who, me) == 1 ? "tidy.reply.full" : "tidy.reply.deal", places, price);
    }

    // ------------------------------------------------------------------ from the notebook
    /// <summary>What they ask for to do everything there is in the notebook: nothing if they are of the family, or have been paid already.</summary>
    internal static int PriceInBook(NPC who, Farmer me, int things) =>
        things == 0 || TidyModule.IsFamily(who, me) || TidyMarks.IsOwed(me, who.Name) ? 0 : PriceOf(who, me, things);

    /// <summary>The farmer has seen the plan and likes it.</summary>
    internal static void FromTheBook(NPC who, Farmer me)
    {
        List<(GameLocation Place, int Things, int Moves)> messy = Messy(me);
        int things = 0;
        foreach (var (_, many, _) in messy)
            things += many;
        if (things == 0)
            return;
        List<string> places = messy.ConvertAll(static one => one.Place.NameOrUniqueName);
        int price = PriceInBook(who, me, things);
        if (price > 0)
            Pay(who, me, places, price);
        else
            Begin(who, me, "tidy.reply.yes.v" + Game1.random.Next(1, 4), places);
    }

    // ------------------------------------------------------------------ in a hurry
    /// <summary>What whoever loves you says when they see how you have left everything.</summary>
    internal static string CalmDown(NPC who, Farmer farmer, bool isGround = false)
    {
        bool isRomantic = farmer.friendshipData.TryGetValue(who.Name, out Friendship? bond) && (bond.IsMarried() || bond.IsEngaged()) && !bond.IsRoommate();
        string kind = TidyModule.IsChild(who) ? "child" : isRomantic ? "love" : "friend";
        return I18n.Get($"tidy.hurry.{kind}.{(farmer.IsMale ? "m" : "f")}", new { parentTitle = TidyWords.NameFor(who, farmer), what = I18n.Get(isGround ? "tidy.hurry.ground" : "tidy.hurry.chests") });
    }

    private static Chest? ChestOf(IClickableMenu? menu) => menu is ItemGrabMenu page ? DevicePieces.ChestOf(page) : null;

    /// <summary>A page has opened or closed: how long a chest was open, and how much was thrown into it.</summary>
    internal static void MenuChanged(IClickableMenu? now)
    {
        Today day = Days.Value;
        Chest? chest = ChestOf(now);
        if (chest != null && ReferenceEquals(chest, day.Open))
            return;                                                 // the game opens the page again each time that something is moved
        if (day.Open != null)
            Closed(day);
        if (chest == null || !TidyModule.IsOn || !TogetherOptions.Current.TidyOffers || !Context.IsWorldReady || Game1.eventUp)
            return;
        day.Open = chest;
        day.OpenAt = Game1.currentLocation;
        day.OpenSince = Now;
        day.Before.Clear();
        foreach (Item? thing in chest.Items)
        {
            if (thing != null)
                day.Before.Add(thing);
        }
    }

    private static void Closed(Today day)
    {
        (Chest chest, GameLocation? place, double open) = (day.Open!, day.OpenAt, Now - day.OpenSince);
        day.Open = null;
        Farmer me = Game1.player;
        if (place == null || !chest.playerChest.Value || !TidyModule.IsOn || !TogetherOptions.Current.TidyOffers || !TidyPlaces.IsTheirs(place, me))
            return;
        var fresh = new List<Item>();
        foreach (Item? thing in chest.Items)
        {
            if (thing != null && !day.Before.Contains(thing))
                fresh.Add(thing);
        }
        day.Before.Clear();
        if (fresh.Count < 4 || open > 5000 + fresh.Count * 1800)
            return;
        TidyPlan plan = TidyPlan.Of(place);
        int spot = plan.Spots.FindIndex(one => ReferenceEquals(one.Chest, chest)), wrong = 0;
        if (spot < 0)
            return;
        foreach (Item thing in fresh)
            wrong += plan.IsInPlace(thing, spot) ? 0 : 1;
        if (wrong >= 3 || TidySorter.Scattered(chest.Items) >= 4)
            Hurry(day, me, place, isGround: false);
    }

    /// <summary>Several things that the farmer has thrown on the ground, and is walking away from.</summary>
    private static void LookAtGround(Today day, GameLocation place, Farmer me)
    {
        if (day.Hurries < HurriesEachDay && Game1.timeOfDay >= day.HurryAfter && place.debris.Count >= 3 && DroppedIn(place, me) >= 3 && TidyPlaces.IsTheirs(place, me))
            Hurry(day, me, place, isGround: true);
    }

    /// <summary>The farmer has gone through a door.</summary>
    internal static void Left(GameLocation place)
    {
        Farmer me = Game1.player;
        if (TidyModule.IsOn && TogetherOptions.Current.TidyOffers && !Game1.eventUp && place.debris.Count >= 3)
            LookAtGround(Days.Value, place, me);
    }

    private static int DroppedIn(GameLocation place, Farmer me)
    {
        int dropped = 0;
        foreach (var (what, tile) in TidyGround.In(place))
        {
            if (what.DroppedByPlayerID.Value == me.UniqueMultiplayerID && (!ReferenceEquals(place, me.currentLocation) || Vector2.Distance(tile, me.Tile) > 5f))
                dropped++;
        }
        return dropped;
    }

    private static void Hurry(Today day, Farmer me, GameLocation place, bool isGround)
    {
        if (day.Hurries >= HurriesEachDay || Game1.timeOfDay < day.HurryAfter || Game1.timeOfDay is < HurryFrom or >= HurryUntil || Game1.isFestival())
            return;
        NPC? helper = null;
        float closest = float.MaxValue;
        foreach (NPC who in TidyModule.FamilyOf(me))
        {
            if (!TidyModule.IsFree(who, me) || TidyMarks.AnswerTo(me, who.Name) == TidyMarks.Answer.Never)
                continue;
            float far = (ReferenceEquals(who.currentLocation, place) ? Vector2.Distance(who.Tile, me.Tile) : 1000f) + (TidyModule.IsChild(who) ? 6f : 0f);
            if (far < closest)
                (helper, closest) = (who, far);
        }
        if (helper == null)
            return;
        day.Hurries++;
        day.HurryAfter = Utility.ModifyTime(Game1.timeOfDay, HurryRest * 60 / 100);
        if (day.Offer is { IsOver: false } offer)
            Close(offer);
        // from another room it is heard all the same
        bool isHere = ReferenceEquals(helper.currentLocation, Game1.currentLocation);
        if (!isHere)
            Game1.addHUDMessage(new HudNotice(helper.displayName + ": " + CalmDown(helper, me, isGround), HUDMessage.newQuest_type));
        TidyModule.Order(new TidyOrder { Who = helper.Name, Farmer = me.UniqueMultiplayerID, Way = TidyWay.Hurry, Places = new List<string> { place.NameOrUniqueName }, IsGround = isGround, IsTold = !isHere });
    }

    // ------------------------------------------------------------------ drawing
    private static void Close(Offer offer)
    {
        if (offer.IsOver)
            return;
        offer.IsOver = true;
        offer.Words.Leave(Now);
    }

    internal static void Draw(SpriteBatch b)
    {
        Today day = Days.Value;
        if (day.Offer is not { } offer)
            return;
        double now = Now;
        Farmer me = Game1.player;
        NPC who = offer.Who;
        if (!ReferenceEquals(who.currentLocation, me.currentLocation) || who.IsInvisible || offer.Words.IsGone(now))
        {
            day.Offer = null;
            return;
        }
        if (!offer.IsOver && (now > offer.Until || Game1.eventUp || TidyShow.IsWorking(who) || Vector2.Distance(who.Tile, me.Tile) > 11f || Game1.activeClickableMenu != null && now - offer.Since > 900))
        {
            // nobody insists: another day
            if (now > offer.Until)
                TidyMarks.NotUntil(me, who.Name, Game1.Date.TotalDays + DaysAfterSilence);
            Close(offer);
        }

        Vector2 head = CloudSpeech.HeadOf(who);
        float half = offer.Words.Width / 2f, wide = Game1.viewport.Width;
        var middle = new Vector2(Math.Clamp(head.X, half + 48f, Math.Max(half + 48f, wide - half - 24f)), Math.Max(offer.Words.Height / 2f + 44f, head.Y - offer.Words.Height / 2f - 44f));
        if (middle.X + half > wide - ClockWide && middle.Y - offer.Words.Height / 2f < 300f)
            middle.X = Math.Max(half + 48f, wide - ClockWide - half);           // the clock of the game would cover it
        offer.Words.Draw(b, middle, head + new Vector2(0f, 6f), now);
        offer.Box = new Rectangle((int)(middle.X - half), (int)(middle.Y - offer.Words.Height / 2f), offer.Words.Width, offer.Words.Height);

        float grown = (float)Math.Clamp((now - offer.Since - 200) / 260, 0, 1), back = grown - 1f, swell = 1f + 2.7f * back * back * back + 1.7f * back * back;
        if (offer.IsOver || swell <= 0f)
            return;
        // a crate at the corner of the cloud, and the key that answers under it
        Vector2 corner = middle + new Vector2(-half - 6f, -offer.Words.Height / 2f - 6f + MathF.Sin((float)now * 0.004f) * 3f);
        TidyShow.DrawCrate(b, corner, 4f * swell);
        if (offer.Words.IsBeingSaid)
            return;
        Duo.DuoModule.DrawCap(b, KeyLabel.ForAction(), middle + new Vector2(half - 6f, offer.Words.Height / 2f + 10f), 0.8f, 1f);
    }
}
