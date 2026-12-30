using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren.Legacy;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>
/// The great days of a child who already has a home. Each one waits for its moment, is offered with a cloud over the child, and
/// begins with a click. Whoever runs the farm keeps the album of each child; everything else happens on the screen of their parent.
/// </summary>
internal static class FamilyLife
{
    /// <summary>What another player has lived with their child, or has decided for them.</summary>
    public sealed class Lived
    {
        public string Who { get; set; } = string.Empty;
        public string Moment { get; set; } = string.Empty;
        public string What { get; set; } = string.Empty;
        public string Shop { get; set; } = string.Empty;
        public int Gold { get; set; }
    }

    /// <summary>What they have to have earned to open their own place, and how often they ask for help at it.</summary>
    private const int EarnedForShop = 4000, MarketEvery = 5, YearAfter = 112, QuarrelAfter = 14, NewbornFor = 21;
    internal const int RainAfter = 5;

    /// <summary>They want a shop of their own and ask where it can go. It is not a page of the album.</summary>
    private const string Place = "place";
    private const float Reach = 3.4f, Near = 11f;

    private sealed class Day
    {
        public int Date = -1;
        public readonly Dictionary<string, string> Asks = new(StringComparer.Ordinal);
        public readonly HashSet<string> Done = new(StringComparer.Ordinal), Told = new(StringComparer.Ordinal);
    }

    private static readonly PerScreen<Day> Days = new(static () => new Day());

    internal static bool IsOn => TogetherOptions.Current.FamilyMoments;

    private static Day Today
    {
        get
        {
            Day day = Days.Value;
            return day.Date == Game1.Date.TotalDays ? day : Days.Value = new Day { Date = Game1.Date.TotalDays };
        }
    }

    internal static void Initialize(IModHelper helper)
    {
        FamilyKeepsakes.Initialize(helper);
        TogetherPost.On<Lived>("family.lived", static (_, note) =>
        {
            if (Context.IsMainPlayer)
                Keep(note);
        });
    }

    internal static void NewDay()
    {
        Days.Value = new Day { Date = Game1.Date.TotalDays };
        Stops.Clear();
    }

    internal static void Forget()
    {
        Days.ResetAllScreens();
        Stops.Clear();
    }

    // ------------------------------------------------------------------ what is known of them
    internal static ChildAlbum AlbumOf(GrownChildProfile child) => ChildAlbum.Read(child.Album);

    internal static string ShopName(GrownChildProfile child) => GrownChildBranchSignService.ResolveEffectiveBranchName(child);

    internal static string DateOf(int day)
    {
        day = Math.Max(0, day);
        return I18n.Get("grown_child.scene.date", new { day = day % 28 + 1, season = I18n.Get("grown_child.scene.season." + day / 28 % 4) });
    }

    internal static Dictionary<string, object> TokensFor(Farmer me, GrownChildProfile child, NPC? partner, NPC? mate) => new(StringComparer.Ordinal)
    {
        ["childName"] = child.DisplayName,
        ["partner"] = partner?.displayName ?? string.Empty,
        ["npcName"] = mate?.displayName ?? string.Empty,
        ["playerName"] = me.Name,
        ["parentTitle"] = GrownChildRegistryService.ResolveEffectiveParentTitle(child, me),
        ["grandchild"] = GrownChildLegacyModule.NameOf(me, child),
        ["shop"] = ShopName(child)
    };

    private static NPC? PartnerOf(GrownChildProfile child) => string.IsNullOrWhiteSpace(child.PartnerNpcId) ? null : Game1.getCharacterFromName(child.PartnerNpcId);

    internal static IEnumerable<GrownChildProfile> Mine(Farmer me) =>
        GrownChildRegistryService.Instance.GetAllProfiles().Where(child => child is { IsIndependent: true } && child.OwnerFarmerId == me.UniqueMultiplayerID);

    // ------------------------------------------------------------------ to be kept by whoever runs the farm
    private static void Send(Lived note)
    {
        if (Context.IsMainPlayer)
            Keep(note);
        else
            TogetherPost.Send("family.lived", note);
    }

    internal static void Live(GrownChildProfile child, string moment, string what)
    {
        Today.Done.Add(child.ChildNpcId + moment);
        Today.Asks.Remove(child.ChildNpcId);
        Send(new Lived { Who = child.ChildNpcId, Moment = moment, What = what });
        ChildhoodModule.GiveAlbum(Game1.player);
    }

    internal static void NameShop(GrownChildProfile child, string name) => Send(new Lived { Who = child.ChildNpcId, Shop = name });

    internal static void Earn(GrownChildProfile child, int gold) => Send(new Lived { Who = child.ChildNpcId, Gold = gold });

    private static void Keep(Lived note)
    {
        if (GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault(each => each.ChildNpcId == note.Who) is not { } child)
            return;
        if (note.Shop.Length > 0)
            GrownChildBranchSignService.Instance.ApplyBranchNameOnHost(child, note.Shop, ensureSignPlaced: true);
        ChildAlbum album = AlbumOf(child);
        bool isNew = note.Moment == ChildAlbum.Market || note.Moment == ChildAlbum.Shop && !ShopHouse.IsOpen(child) ? album.Set(note.Moment, Game1.Date.TotalDays, note.What) : note.Moment.Length > 0 && album.Add(note.Moment, Game1.Date.TotalDays, note.What);
        if (isNew)
            child.Album = album.Line();
        if (note.Gold > 0)
        {
            int gold = Math.Min(note.Gold, 20000);
            child.SavingsGold += gold;
            child.TotalGoldEarned += gold;
        }
        if (isNew && note.Moment == ChildAlbum.Shop)
        {
            ShopHouse.HasOpened(child);
            ShopBook.Opened(child);
        }
        if (isNew || note.Gold > 0)
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(child);
        ModEntry.ModMonitor?.Log($"[Family] {child.DisplayName}: {note.Moment} {note.What} {(note.Gold > 0 ? $"+{note.Gold}g" : string.Empty)}", LogLevel.Trace);
    }

    // ------------------------------------------------------------------ what each one asks for
    private static string? Wanted(GrownChildProfile child, Farmer me, Day day)
    {
        ChildAlbum album = AlbumOf(child);
        int today = Game1.Date.TotalDays, hour = Game1.timeOfDay;
        bool Is(string moment) => !album.Has(moment) && !day.Done.Contains(child.ChildNpcId + moment);
        if (Utility.isFestivalDay() || hour < 700 || hour >= 2300)
            return null;
        // a small quarrel can wait: the shop goes first, and never two things on one day
        string? last = child.IsMarried && PartnerOf(child) is not null && child.PartnerMarriedOnTotalDay > 0 && today >= child.PartnerMarriedOnTotalDay + QuarrelAfter
            && Is(ChildAlbum.Quarrel) && !day.Done.Any(done => done.StartsWith(child.ChildNpcId, StringComparison.Ordinal)) ? ChildAlbum.Quarrel : null;
        bool isBig = child.TotalGoldEarned >= EarnedForShop && hour >= 800, isOpen = ShopHouse.IsOpen(child), isLived = day.Done.Contains(child.ChildNpcId + ChildAlbum.Shop);
        if (PartnerOf(child) is not null)
        {
            string? theirs = null;
            if (child.IsMarried)
            {
                (int news, int birth) = GrownChildLegacyModule.DaysOf(me, child);
                if (birth > 0 && today <= birth + NewbornFor && Is(ChildAlbum.Birth))
                    theirs = ChildAlbum.Birth;
                else if (news > 0 && birth <= 0 && Is(ChildAlbum.News))
                    theirs = ChildAlbum.News;
            }
            else if (child.CourtshipStage == 3 && Is(ChildAlbum.Ring))
            {
                return ChildAlbum.Ring;         // the wedding does not wait
            }
            else if (child.CourtshipStage is 1 or 2 && child.CourtshipVisitsCompleted >= GrownChildMarriageService.VisitsUntilDate && Is(ChildAlbum.Date))
            {
                theirs = ChildAlbum.Date;
            }
            else if (album.Has(ChildAlbum.Date) && today >= album.DayOf(ChildAlbum.Date) + GrownChildMarriageService.AfterTheDate && hour >= 1700 && Is(ChildAlbum.Supper))
            {
                return ChildAlbum.Supper;
            }
            // while the player has not gone to hear it, the shop does not wait too: one day they ask for one thing and the next day for the other
            if (theirs != null && !(today % 2 == 1 && ShopWaits()))
                return theirs;
        }

        bool WantsPlace() => isBig && today >= child.ShopAsksOn && Is(Place) && ShopHouse.HomeMap(child) != null && !RobinWork.IsBusy();
        bool ShopWaits() => hour < 1800 && ShopHouse.HasLand(child)
            && (ShopHouse.Of(child) is { } mine ? !isOpen && !isLived && hour >= 800 && ShopHouse.IsFinished(mine.House) : WantsPlace());

        if (hour >= 1800)
            return last;
        if (ShopHouse.HasLand(child))
        {
            // first they ask for it, then Robin builds it, and only then there is something to open
            if (ShopHouse.Of(child) is { } shop)
            {
                if (!isOpen)
                    return ShopHouse.IsFinished(shop.House) && hour >= 800 && !isLived ? ChildAlbum.Shop : last;
            }
            else
            {
                if (WantsPlace())
                    return Place;
                if (!isOpen)
                    return last;
            }
        }
        else if (!isOpen)
        {
            return isBig && !isLived ? ChildAlbum.Shop : last;
        }
        if (last != null)
            return last;
        int open = today - album.DayOf(ChildAlbum.Shop);
        if (open >= YearAfter && Is(ChildAlbum.ShopYear))
            return ChildAlbum.ShopYear;
        if (open >= RainAfter && Game1.isRaining && Is(ChildAlbum.Rain))
            return ChildAlbum.Rain;
        int since = today - (album.Has(ChildAlbum.Market) ? album.DayOf(ChildAlbum.Market) : album.DayOf(ChildAlbum.Shop));
        return since >= MarketEvery && !day.Done.Contains(child.ChildNpcId + ChildAlbum.Market) ? ChildAlbum.Market : null;
    }

    /// <summary>What happens in the shop is only told there, if they have a real one.</summary>
    private static bool HasToWait(GrownChildProfile child, string moment) => moment is ChildAlbum.Market or ChildAlbum.Rain or ChildAlbum.ShopYear && ShopHouse.Standing(child) != null && !ShopHouse.IsIn(child);

    private static string PictureOf(string moment) => moment switch
    {
        Place => "cray:shop",
        ChildAlbum.Date or ChildAlbum.Quarrel => "own:heart",
        ChildAlbum.Supper => "(O)194",
        ChildAlbum.Ring => "(O)460",
        ChildAlbum.News or ChildAlbum.Birth => "(O)174",
        ChildAlbum.Rain => "(O)199",
        ChildAlbum.ShopYear => "(O)221",
        _ => "(O)336"
    };

    internal static void Tick(uint ticks)
    {
        _now = ticks;
        if (ticks % 10 == 0)
            StopForMe(ticks);
        if (ticks % 60 != 30 || !IsOn || !Moment.IsFree || GameHost.IsOn)
            return;
        Farmer me = Game1.player;
        Day day = Today;
        day.Asks.Clear();
        foreach (GrownChildProfile child in Mine(me))
        {
            if (Wanted(child, me, day) is not { } moment || HasToWait(child, moment))
                continue;
            day.Asks[child.ChildNpcId] = moment;
            // a word about it, when there is a while to go and see them; if they have to wait, again in three days
            if (Game1.timeOfDay >= 620 && Game1.timeOfDay < 1900 && day.Told.Add(child.ChildNpcId + moment) && day.Told.Count <= 3 && News.IsNew(me, child.ChildNpcId + moment, 3))
                Game1.addHUDMessage(new HUDMessage(I18n.Get("child.life.hud." + moment, TokensFor(me, child, PartnerOf(child), null)), HUDMessage.newQuest_type) { timeLeft = 7500f });
            if (ticks % 240 == 30 && NpcOf(child) is { } who && ReferenceEquals(who.currentLocation, me.currentLocation) && Vector2.Distance(who.Tile, me.Tile) <= Near)
                CloudThought.Show(who, PictureOf(moment), 4800, moment == ChildAlbum.Quarrel ? CloudMood.Storm : moment == ChildAlbum.Rain ? CloudMood.Rain : CloudMood.Love);
        }
    }

    // ------------------------------------------------------------------ they stop when the farmer comes near
    private const float Meets = 3.2f, Parts = 5.5f;
    private const uint WaitsFor = 540, RestsFor = 1500;
    private static readonly Dictionary<string, (uint Until, uint Again)> Stops = new(StringComparer.Ordinal);
    private static uint _now;

    internal static bool IsWaiting(string id) => Stops.TryGetValue(id, out (uint Until, uint Again) stop) && _now < stop.Until;

    /// <summary>v13.0.0 Whoever has something to tell does not walk past the farmer: they stop for a while and look at them.</summary>
    private static void StopForMe(uint ticks)
    {
        if (!IsOn || !Context.IsMainPlayer || Game1.eventUp || Today.Asks.Count == 0)
            return;
        Farmer me = Game1.player;
        foreach (string id in Today.Asks.Keys)
        {
            if (GrownChildRegistryService.Instance.GetChildNpcCached(id) is not { IsInvisible: false } who || who.isSleeping.Value || !ReferenceEquals(who.currentLocation, me.currentLocation))
                continue;
            float far = Vector2.Distance(who.Tile, me.Tile);
            bool hasStopped = Stops.TryGetValue(id, out (uint Until, uint Again) stop);
            if (hasStopped && ticks < stop.Until)
            {
                if (far > Parts)
                {
                    Stops[id] = (ticks, stop.Again);
                    continue;
                }
            }
            else if (far <= Meets && (!hasStopped || ticks >= stop.Again) && (who.controller != null || who.isMoving())
                && GrownChildControlArbiter.GetActiveOwner(id) is ChildControlOwner.None or ChildControlOwner.HouseholdRoutine or ChildControlOwner.ShopCounter or ChildControlOwner.MultiMapJourney)
            {
                Stops[id] = (ticks + WaitsFor, ticks + WaitsFor + RestsFor);
            }
            else
            {
                continue;
            }
            who.controller = null;
            who.Halt();
            who.faceGeneralDirection(me.Position);
        }
    }

    internal static NPC? NpcOf(GrownChildProfile child) => Game1.getCharacterFromName(child.ChildNpcId, mustBeVillager: false);

    // ------------------------------------------------------------------ a click
    private static GrownChildProfile? At(Vector2 world)
    {
        if (!IsOn || Today.Asks.Count == 0 || !Context.IsPlayerFree)
            return null;
        Farmer me = Game1.player;
        foreach (GrownChildProfile child in Mine(me))
        {
            if (!Today.Asks.ContainsKey(child.ChildNpcId) || NpcOf(child) is not { IsInvisible: false } who || !ReferenceEquals(who.currentLocation, me.currentLocation) || Vector2.Distance(who.Tile, me.Tile) > Reach)
                continue;
            if (TogetherModule.IsOn(who.Position, world) || ReferenceEquals(CloudThought.At(world), who))
                return child;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } child || !Today.Asks.TryGetValue(child.ChildNpcId, out string? moment))
            return false;
        Open(child, moment);
        return true;
    }

    internal static void Open(GrownChildProfile child, string moment)
    {
        Farmer me = Game1.player;
        if (NpcOf(child) is not { } who)
            return;
        CloudThought.Let(who.Name);
        me.Halt();
        if (moment == Place)
        {
            AskForPlace(me, child, who);
            return;
        }
        NPC? mate = me.getSpouse(), partner = PartnerOf(child);
        Game1.activeClickableMenu = new LifeScene(moment, me, child, who, partner, mate);
    }

    /// <summary>Whether they want to tell something to this player today.</summary>
    internal static bool IsAsking(GrownChildProfile child) => IsOn && Today.Asks.ContainsKey(child.ChildNpcId);

    internal static void OpenAsked(GrownChildProfile child)
    {
        if (Today.Asks.TryGetValue(child.ChildNpcId, out string? moment))
            Open(child, moment);
    }

    // ------------------------------------------------------------------ a shop of their own
    /// <summary>Beside their home, wherever the player wants, in a few days, or not for now. Whoever sold at home until today only lacks the building.</summary>
    private static void AskForPlace(Farmer me, GrownChildProfile child, NPC who)
    {
        Dictionary<string, object> tokens = TokensFor(me, child, PartnerOf(child), null);
        bool hasName = AlbumOf(child).Has(ChildAlbum.Shop) && !string.IsNullOrWhiteSpace(child.BranchCustomName) && child.ShopOpenedOn <= 0;
        Response[] answers = new[] { "child", "me", "later", "not" }.Select(key => new Response("shop_place_" + key, I18n.Get("shop.child.place." + key, tokens))).ToArray();
        Game1.currentLocation.createQuestionDialogue(I18n.Get(hasName ? "shop.child.place.again" : "shop.child.place.ask", tokens), answers, (_, key) => DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsPlayerFree)
                return;
            switch (key)
            {
                case "shop_place_me":
                    Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(me, child, ShopHouse.Kind, at => Build(at), () => Build(null));
                    break;
                case "shop_place_child":
                    Build(null);
                    break;
                case "shop_place_later":
                    Leave("later");
                    break;
                case "shop_place_not":
                    Leave("not");
                    break;
            }
        }, 120), who);
        CloudWheel.TakeOver(who, everyAnswer: true);

        void Build(Point? at)
        {
            Settled();
            ShopHouse.Send(child, "build", at);
            ModEntry.ConversationBridge.ShowCompanionBubble(who, I18n.Get("shop.child.place.thanks", tokens), 4600);
            who.doEmote(Character.happyEmote);
        }

        void Leave(string what)
        {
            Settled();
            ShopHouse.Send(child, what);
            ModEntry.ConversationBridge.ShowCompanionBubble(who, I18n.Get("shop.child.place.answer." + what, tokens), 4200);
        }

        void Settled()
        {
            Today.Done.Add(child.ChildNpcId + Place);
            Today.Asks.Remove(child.ChildNpcId);
        }
    }

    /// <summary>The player gets the grandchild to sleep for the first time.</summary>
    internal static CradleRoom? Rock(Farmer me, GrownChildProfile child) => NpcOf(child) is { } who
        ? new CradleRoom(me, GrownChildLegacyModule.LittleOf(me, child), who, isFirst: true, () => GrownChildLegacyModule.Live(me, child, ChildAlbum.Night), isGrandchild: true)
        : null;
}
