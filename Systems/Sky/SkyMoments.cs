using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// Looks at what the player and their companions are living and lights a star when it is worth remembering: the wish a
/// companion has that day, or something that happens to the two of them for the first time.
///
/// Everything runs on the computer of the player who owns the companion and only writes in that player's own data, so it is
/// the same alone, in split screen and online. What only the host knows (a picnic that ends, a date) is told to them.
/// </summary>
internal static class SkyMoments
{
    /// <summary>What the host tells to the owner of a companion.</summary>
    public sealed class Lived
    {
        public string Who { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
    }

    internal const int Every = 15;                                  // ticks between looks

    private const float Reach = 9f, MineReach = 14f;
    private const double WishAfterMs = 28000, FirstWishAfterMs = 80000, ThinkMs = 9000, FirstDelayMs = 2500;
    private const int WishFriendship = 40, FullFriendship = 250;

    /// <summary>The day of the player with one companion.</summary>
    private sealed class Bond
    {
        public double Near, NextThought, Lived, FrameAt;
        public string? Wish;
        public int Gifts = -1;
        public bool Counted, Gave;
        public readonly Dictionary<string, double> Firsts = new(StringComparer.Ordinal);
        public readonly HashSet<int> Floors = new();
    }

    private sealed class Today
    {
        public readonly Dictionary<string, Bond> Bonds = new(StringComparer.Ordinal);

        /// <summary>Photos of what will be a star in a moment, taken while it was happening.</summary>
        public readonly Dictionary<string, string> Photos = new(StringComparer.Ordinal);
        public Vector2 At;
        public double StillFor, LastMs;
        public uint Fish;
        public int Petted;
        public string Place = string.Empty;
        public Item? Held;
        public bool Ate, Started;
    }

    /// <summary>What happened to somebody and still has to be read by their own screen.</summary>
    private readonly record struct Letter(long Owner, string Who, string Kind, double Sent);

    private static readonly PerScreen<Today> Days = new(() => new Today());
    private static readonly List<Letter> Letters = new();

    internal static void Initialize() => TogetherPost.On<Lived>("Lived", (_, note) => Letters.Add(new Letter(Game1.player.UniqueMultiplayerID, note.Who, note.Kind, Now)));

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void NewDay()
    {
        Days.Value = new Today();
        Letters.Clear();
    }

    internal static void Forget()
    {
        Days.ResetAllScreens();
        Letters.Clear();
        SkyMemory.Forget();
        SkyShot.Forget();
    }

    // ------------------------------------------------------------------ what others tell
    /// <summary>Something that only one computer knows has happened to a player and a companion: a picnic, a date.</summary>
    internal static void Tell(Farmer? owner, string who, string kind)
    {
        if (owner == null || !TogetherOptions.Current.Wishes)
            return;
        Letters.Add(new Letter(owner.UniqueMultiplayerID, who, kind, Now));
        if (owner.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
            TogetherPost.Send("Lived", new Lived { Who = who, Kind = kind }, owner.UniqueMultiplayerID);
    }

    /// <summary>
    /// The best of a moment comes before it is told: its photo is taken already, around a place of the world, and waits for
    /// the star. Nothing is done if that star shines already.
    /// </summary>
    internal static void Shoot(Farmer me, NPC who, string kind, Vector2 middle)
    {
        if (!TogetherOptions.Current.Wishes || !TogetherOptions.Current.StarPhotos || SkyMemory.Of(me, who.Name) is var page && (page.IsFull || page.Has(kind)))
            return;
        string key = who.Name + "/" + kind;
        SkyShot.Ask(who, photo =>
        {
            if (photo != null)
                Days.Value.Photos[key] = photo;
        }, middle);
    }

    /// <summary>Whether this could become a star for the two of them today: the wish of the day, or something that they have never done.</summary>
    internal static bool Awaits(Farmer me, NPC who, string kind)
    {
        if (!TogetherOptions.Current.Wishes || !SkyKinds.TryGet(kind, out SkyMoment moment))
            return false;
        SkyPage page = SkyMemory.Of(me, who.Name);
        return moment.IsWish ? WishOf(who.Name)?.Key == kind && page.WishDay != Game1.Date.TotalDays : !page.IsFull && !page.Has(kind);
    }

    /// <summary>The photo for a star, when it was not taken on the map. It waits until what it shows is told.</summary>
    internal static void Bring(NPC who, string kind, Color[] small)
    {
        if (TogetherOptions.Current.StarPhotos)
            Days.Value.Photos[who.Name + "/" + kind] = SkyShot.Pack(small);
    }

    // ------------------------------------------------------------------ what the player is asked
    /// <summary>The wish of today of a companion, if they have one.</summary>
    internal static SkyMoment? WishOf(string who) =>
        TogetherOptions.Current.Wishes && Days.Value.Bonds.TryGetValue(who, out Bond? bond) && bond.Wish != null && SkyKinds.TryGet(bond.Wish, out SkyMoment wish) ? wish : null;

    /// <summary>Whether the wish of today already came true.</summary>
    internal static bool IsWishDone(string who) => SkyMemory.Of(Game1.player, who).WishDay == Game1.Date.TotalDays;

    /// <summary>The player touches the thought of a companion: they say it aloud.</summary>
    internal static bool AskAbout(NPC who)
    {
        if (WishOf(who.Name) is not { } wish || IsWishDone(who.Name))
            return false;
        who.faceGeneralDirection(Game1.player.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
        Say(who, I18n.Get("sky.say." + (1 + Game1.random.Next(3)), new { wish = Capital(wish.Text), playerName = NameFor(who) }));
        return true;
    }

    internal static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    private static string NameFor(NPC who) => GrownChildRegistryService.ResolveFarmerAddressName(who, Game1.player);

    private static void Say(NPC who, string line) => ModEntry.ConversationBridge.ShowCompanionBubble(who, line, 4600);

    // ------------------------------------------------------------------ looking
    internal static void Tick()
    {
        if (!TogetherOptions.Current.Wishes || Game1.eventUp || Game1.player is not { currentLocation: { } place } me)
            return;
        Today day = Days.Value;
        double now = Now, past = Math.Clamp(now - day.LastMs, 0, 600);
        day.LastMs = now;

        bool samePlace = day.Place == place.NameOrUniqueName;
        float step = samePlace ? Vector2.Distance(day.At, me.Position) : 0f;
        day.At = me.Position;
        day.Place = place.NameOrUniqueName;
        day.StillFor = step < 1f && samePlace ? day.StillFor + past : 0;
        bool walking = step > 12f, riding = me.isRidingHorse();
        var doing = new SkyKinds.Doing(place, day.StillFor > 900, walking, walking && me.running && !riding && step > 50f, riding, me.IsSitting());
        string? instant = Instant(me, place, day, samePlace);

        float reach = place is MineShaft or VolcanoDungeon ? MineReach : Reach;
        foreach (NPC who in KeepsakesModule.MyCompanionsHere(me, reach))
        {
            if (!day.Bonds.TryGetValue(who.Name, out Bond? bond))
                day.Bonds[who.Name] = bond = new Bond();
            bond.Near += past;
            SkyPage page = SkyMemory.Of(me, who.Name);

            string? gift = GiftTo(me, who, bond, day.Held);
            if (Wishing(me, who, bond, page, doing, instant, gift, past, now))
                continue;
            FirstTimes(me, who, bond, page, place, past);
            if (page.IsFull && !page.Framed)
                GiveFrame(me, who, bond, page, now);
        }

        ReadLetters(me, place, day, now);
        day.Held = me.ActiveItem;
    }

    /// <summary>What has just happened in one instant: a fish, a caress, a bite.</summary>
    private static string? Instant(Farmer me, GameLocation place, Today day, bool samePlace)
    {
        string? happened = null;
        uint fish = me.stats.FishCaught;
        if (day.Started && fish > day.Fish)
            happened = "fish";
        day.Fish = fish;

        int petted = 0;
        foreach (FarmAnimal animal in place.animals.Values)
        {
            if (animal.wasPet.Value)
                petted++;
        }
        int today = Game1.Date.TotalDays;
        foreach (NPC someone in place.characters)
        {
            if (someone is Pet pet && pet.lastPetDay.TryGetValue(me.UniqueMultiplayerID, out int last) && last == today)
                petted++;
        }
        if (day.Started && samePlace && petted > day.Petted)
            happened = "pet";
        day.Petted = petted;

        if (me.isEating && !day.Ate)
            happened = "eat";
        day.Ate = me.isEating;
        day.Started = true;
        return happened;
    }

    /// <summary>A gift that was given since the last look, as the wish it could be.</summary>
    private static string? GiftTo(Farmer me, NPC who, Bond bond, Item? held)
    {
        int gifts = me.friendshipData.TryGetValue(who.Name, out Friendship? friendship) ? friendship.GiftsToday : 0;
        bool given = bond.Gifts >= 0 && gifts > bond.Gifts;
        bond.Gifts = gifts;
        if (!given || held == null)
            return null;
        int taste = who.getGiftTasteForThisItem(held);
        if (bond.Wish == "flower")
            return held.Category == StardewValley.Object.flowersCategory && taste != NPC.gift_taste_hate ? "flower" : null;
        return taste is NPC.gift_taste_love or NPC.gift_taste_like or NPC.gift_taste_stardroptea ? "gift" : null;
    }

    // ------------------------------------------------------------------ the wish of the day
    /// <summary>True when the wish came true right now.</summary>
    private static bool Wishing(Farmer me, NPC who, Bond bond, SkyPage page, in SkyKinds.Doing doing, string? instant, string? gift, double past, double now)
    {
        if (page.WishDay == Game1.Date.TotalDays)
            return false;
        if (bond.Wish == null)
        {
            if (bond.Near >= (page.Has("walk") ? WishAfterMs : FirstWishAfterMs) && ValleyBuddies.Utilities.Moment.IsFree && Game1.timeOfDay < 2300 && Choose(me, who, page, doing) is { } chosen)
            {
                bond.Wish = chosen.Key;
                bond.NextThought = now + FirstDelayMs;
            }
            return false;
        }

        if (!SkyKinds.TryGet(bond.Wish, out SkyMoment wish))
            return false;
        bool done = instant == wish.Key || gift == wish.Key;
        if (wish.Key == "mine" && doing.Place is MineShaft shaft)
        {
            bond.Floors.Add(shaft.mineLevel);
            done = bond.Floors.Count >= 3;
        }
        if (wish.Needs > 0)
        {
            bond.Lived = SkyKinds.IsHappening(wish.Key, me, doing) ? bond.Lived + past : Math.Max(0, bond.Lived - past * 0.25);
            done = bond.Lived >= wish.Needs;
        }
        if (done)
        {
            ComeTrue(me, who, page, wish);
            return true;
        }

        if (now >= bond.NextThought && ValleyBuddies.Utilities.Moment.IsFree && !CloudSpeech.IsTalking(who))
        {
            CloudThought.Show(who, wish.Picture, (int)ThinkMs, wish.Mood);
            bond.NextThought = now + 55000 + Game1.random.Next(35000);
        }
        return false;
    }

    /// <summary>One wish for today. The same day of the same game always brings the same dice, so loading again changes nothing.</summary>
    private static SkyMoment? Choose(Farmer me, NPC who, SkyPage page, in SkyKinds.Doing doing)
    {
        Random dice = Utility.CreateDaySaveRandom(Game1.hash.GetDeterministicHashCode(who.Name));
        SkyMoment? best = null;
        double most = 0;
        foreach (SkyMoment wish in SkyKinds.Every)
        {
            double luck = dice.NextDouble();
            if (!wish.IsWish || !SkyKinds.CanComeTrue(wish, me, who) || SkyKinds.IsHappening(wish.Key, me, doing))
                continue;
            double weight = (0.35 + luck) * (page.Has(wish.Key) ? 0.12 : 1.0) * (wish.IsLovedBy(who.Name) ? 1.7 : 1.0) * (wish.Key is "rain" or "snow" ? 1.3 : 1.0);
            if (weight > most)
                (most, best) = (weight, wish);
        }
        return best;
    }

    private static void ComeTrue(Farmer me, NPC who, SkyPage page, SkyMoment wish)
    {
        page.WishDay = Game1.Date.TotalDays;
        CloudThought.Let(who.Name);
        me.changeFriendship(WishFriendship, who);
        Light(me, who, page, wish);
        string line = I18n.Get("sky.thanks." + (1 + Game1.random.Next(4)), new { playerName = NameFor(who) });
        DelayedAction.functionAfterDelay(() =>
        {
            if (Context.IsWorldReady && !Game1.eventUp && ReferenceEquals(who.currentLocation, Game1.player.currentLocation))
                Say(who, line);
        }, 2600);
    }

    // ------------------------------------------------------------------ the first times
    private static void FirstTimes(Farmer me, NPC who, Bond bond, SkyPage page, GameLocation place, double past)
    {
        if (!bond.Counted && bond.Near >= 60000)
        {
            bond.Counted = true;
            if (page.LastDay != Game1.Date.TotalDays)
            {
                page.Days++;
                page.LastDay = Game1.Date.TotalDays;
                page.Seasons |= 1 << (int)Game1.season;
                SkyMemory.Keep(me, page);
            }
        }
        if (page.IsFull || !ValleyBuddies.Utilities.Moment.IsFree || StarBirth.IsBusy)
            return;

        me.friendshipData.TryGetValue(who.Name, out Friendship? friendship);
        bool couple = friendship != null && (friendship.IsDating() || friendship.IsEngaged());
        // the big days come whenever they come; of the small ones, one a day
        if (friendship is { } bondOfTwo && bondOfTwo.IsMarried() && !bondOfTwo.RoommateMarriage && After("wedding", bond, page, past)
            || couple && After("couple", bond, page, past)
            || who.isBirthday() && After("birthday", bond, page, past)
            || NpcActionExecutor.Instance.GetEveningResolution(who.Name) == EveningResolutionState.Camping && After("camp", bond, page, past))
        {
            Light(me, who, page, Remember(bond));
            return;
        }
        if (bond.Gave)
            return;
        if (After("walk", bond, page, past)
            || page.Has("walk") && (HandInHand.HeldFor(me, who.Name) > 0 && After("hand", bond, page, past)
                || Game1.timeOfDay >= 2200 && place.IsOutdoors && After("night", bond, page, past)
                || page.Days >= 10 && After("tendays", bond, page, past)
                || page.Seasons == 15 && After("seasons", bond, page, past)))
            Light(me, who, page, Remember(bond));
    }

    private static SkyMoment? _due;

    /// <summary>Lets a first time run. True once it has lasted long enough to be remembered.</summary>
    private static bool After(string key, Bond bond, SkyPage page, double past)
    {
        if (page.Has(key) || !SkyKinds.TryGet(key, out SkyMoment moment))
            return false;
        double lived = bond.Firsts.GetValueOrDefault(key) + past;
        bond.Firsts[key] = lived;
        _due = moment;
        return lived >= moment.Needs;
    }

    private static SkyMoment Remember(Bond bond)
    {
        bond.Gave = true;
        return _due!;
    }

    private static void ReadLetters(Farmer me, GameLocation place, Today day, double now)
    {
        for (int i = Letters.Count - 1; i >= 0; i--)
        {
            Letter letter = Letters[i];
            if (now - letter.Sent > 20000)
            {
                Letters.RemoveAt(i);
                continue;
            }
            if (letter.Owner != me.UniqueMultiplayerID || !ValleyBuddies.Utilities.Moment.IsFree || StarBirth.IsBusy)
                continue;
            Letters.RemoveAt(i);
            NPC? who = Game1.getCharacterFromName(letter.Who, mustBeVillager: false);
            if (who == null || !ReferenceEquals(who.currentLocation, place) || !SkyKinds.TryGet(letter.Kind, out SkyMoment moment))
                continue;
            SkyPage page = SkyMemory.Of(me, who.Name);
            bool wished = day.Bonds.TryGetValue(who.Name, out Bond? bond) && bond.Wish == letter.Kind && page.WishDay != Game1.Date.TotalDays;
            if (wished)
                ComeTrue(me, who, page, moment);
            else if (!moment.IsWish && !page.IsFull && !page.Has(moment.Key))
                Light(me, who, page, moment);
            return;
        }
    }

    // ------------------------------------------------------------------ a star is born
    private static void Light(Farmer me, NPC who, SkyPage page, SkyMoment moment)
    {
        if (page.IsFull)
        {
            page.Extra++;
            SkyMemory.Keep(me, page);
            StarBirth.Begin(who, page, SkyFigure.Full, moment);
            return;
        }

        int number = page.Stars.Count;
        page.Stars.Add(new SkyStar(moment.Key, Game1.Date.TotalDays, Game1.timeOfDay, PlaceOf(me.currentLocation)));
        SkyMemory.Keep(me, page);
        if (page.IsFull)
            me.changeFriendship(FullFriendship, who);

        string name = who.Name;
        void Born(string? photo)
        {
            if (photo != null && TogetherOptions.Current.StarPhotos)
                SkyMemory.KeepPhoto(me, name, number, photo);
            StarBirth.Begin(who, page, number, moment);
        }
        if (Days.Value.Photos.Remove(name + "/" + moment.Key, out string? taken))
            Born(taken);
        else
            SkyShot.Ask(who, Born);
        ModEntry.ModMonitor?.Log($"[Sky] {me.Name} and {name}: star {number + 1} ({moment.Key}) in {me.currentLocation.NameOrUniqueName}", LogLevel.Trace);
    }

    /// <summary>
    /// The twelfth star ends the figure, and the companion had it framed. The gift waits until its song is over; if the day
    /// ends before, it is given the next time they are together.
    /// </summary>
    private static void GiveFrame(Farmer me, NPC who, Bond bond, SkyPage page, double now)
    {
        if (StarBirth.IsBusy || !ValleyBuddies.Utilities.Moment.IsFree || CloudSpeech.IsTalking(who))
            return;
        if (bond.FrameAt <= 0)
            bond.FrameAt = now + 900;
        if (now < bond.FrameAt)
            return;
        page.Framed = true;
        SkyMemory.Keep(me, page);
        who.faceGeneralDirection(me.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
        Say(who, I18n.Get("sky.full.say", new { playerName = NameFor(who) }));
        SkyFrame.Give(me, who.Name);
    }

    /// <summary>Lights a star at once, for the test commands.</summary>
    internal static void LightNow(NPC who, string kind)
    {
        if (SkyKinds.TryGet(kind, out SkyMoment moment))
            Light(Game1.player, who, SkyMemory.Of(Game1.player, who.Name), moment);
    }

    /// <summary>Gives a companion this wish at once, for the test commands.</summary>
    internal static void WishNow(NPC who, string kind)
    {
        if (!Days.Value.Bonds.TryGetValue(who.Name, out Bond? bond))
            Days.Value.Bonds[who.Name] = bond = new Bond();
        bond.Wish = kind;
        bond.Lived = 0;
        bond.NextThought = Now;
        SkyMemory.Of(Game1.player, who.Name).WishDay = -1;
    }

    /// <summary>The map whose name will be written under the photo: the mine and not one of its floors, the farm and not one of its barns.</summary>
    private static string PlaceOf(GameLocation place) => place switch
    {
        MineShaft shaft => shaft.mineLevel > 120 ? "SkullCave" : "Mine",
        VolcanoDungeon => "IslandNorth",
        _ => place.ParentBuilding != null ? "Farm" : place.Name ?? "Farm"
    };
}
