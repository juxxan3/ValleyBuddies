using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>What has gone well today, noticed along the way: it is what can be written on a paper and kept in the jar.</summary>
internal static class GoodDays
{
    internal const string Fish = "fish", Crop = "crop", Find = "find", Gift = "gift", Talk = "talk", Love = "love", Mine = "mine", Level = "level", Money = "money", Animals = "animals",
        Rain = "rain", Snow = "snow", Party = "party", Cloud = "cloud", Here = "here";

    private sealed class Seen
    {
        public int Date = -1, Deepest, FromFloor, TrashAt = -1;
        public uint Money;
        public bool WasAtParty;
        public readonly Dictionary<string, Item> Best = new(StringComparer.Ordinal);
    }

    private static readonly PerScreen<Seen> Screens = new(static () => new Seen());

    internal static void Forget() => Screens.ResetAllScreens();

    internal static void NewDay() => Screens.Value = new Seen
    {
        Date = Game1.Date.TotalDays,
        Money = Game1.player.totalMoneyEarned,
        FromFloor = Game1.player.deepestMineLevel
    };

    private static Seen Now
    {
        get
        {
            if (Screens.Value.Date != Game1.Date.TotalDays)
                NewDay();
            return Screens.Value;
        }
    }

    /// <summary>Once in a while: where the player is.</summary>
    internal static void Watch()
    {
        Seen seen = Now;
        if (Game1.currentLocation is MineShaft shaft && shaft.mineLevel < 77377)
            seen.Deepest = Math.Max(seen.Deepest, shaft.mineLevel);
        seen.WasAtParty |= Game1.isFestival();
    }

    /// <summary>Something new in the bag, and where it came from.</summary>
    /// <returns>What kind of thing it is, or null for one that does not matter.</returns>
    internal static string? Got(InventoryChangedEventArgs e)
    {
        if (!e.IsLocalPlayer || Game1.activeClickableMenu != null)
            return null;
        string? last = null;
        foreach (Item item in e.Added.Concat(e.QuantityChanged.Where(static change => change.NewSize > change.OldSize).Select(static change => change.Item)))
        {
            if (item is not SObject thing || thing.bigCraftable.Value)
                continue;
            if (thing.Category == SObject.junkCategory)
            {
                last = "trash";
                continue;
            }
            string? kind = thing.Category switch
            {
                SObject.FishCategory => Fish,
                SObject.FruitsCategory or SObject.VegetableCategory or SObject.flowersCategory when Game1.currentLocation is { IsFarm: true } or { IsGreenhouse: true } => Crop,
                SObject.GreensCategory or SObject.GemCategory or SObject.mineralsCategory => Find,
                _ => thing.Type == "Arch" ? Find : null
            };
            if (kind == null)
                continue;
            last = kind;
            Dictionary<string, Item> best = Now.Best;
            if (!best.TryGetValue(kind, out Item? before) || before.sellToStorePrice() < item.sellToStorePrice())
                best[kind] = item.getOne();
        }
        return last;
    }

    internal static bool HasTalkedToday => Game1.player.friendshipData.Values.Any(static friend => friend.TalkedToToday);

    /// <summary>What can be kept from today: the most different things first, and always something, even on a day when nothing happened.</summary>
    internal static List<GoodDay> ForToday()
    {
        Farmer me = Game1.player;
        Seen seen = Now;
        var found = new List<GoodDay>();
        void Add(string kind, string what = "") => found.Add(new GoodDay { Date = Game1.Date.TotalDays, Kind = kind, What = what });

        if (me.getSpouse() is { } partner)
            Add(Love, partner.Name);
        if (me.newLevels.Count > 0)
            Add(Level);
        if (seen.Deepest > seen.FromFloor)
            Add(Mine, (seen.Deepest > 120 ? seen.Deepest - 120 : seen.Deepest).ToString(CultureInfo.InvariantCulture));
        foreach (string kind in new[] { Fish, Crop, Find })
        {
            if (seen.Best.TryGetValue(kind, out Item? item))
                Add(kind, item.QualifiedItemId);
        }
        string? given = me.friendshipData.Pairs.Where(static pair => pair.Value.GiftsToday > 0).OrderByDescending(static pair => pair.Value.Points).Select(static pair => pair.Key).FirstOrDefault();
        if (given != null)
            Add(Gift, given);
        string? friend = me.friendshipData.Pairs.Where(pair => pair.Value.TalkedToToday && pair.Key != me.spouse && pair.Key != given && Game1.getCharacterFromName(pair.Key) != null)
            .OrderByDescending(static pair => pair.Value.Points).Select(static pair => pair.Key).FirstOrDefault();
        if (friend != null)
            Add(Talk, friend);
        if (seen.WasAtParty)
            Add(Party);
        if (me.totalMoneyEarned > seen.Money + 500)
            Add(Money, (me.totalMoneyEarned - seen.Money).ToString(CultureInfo.InvariantCulture));
        if (Game1.getFarm().getAllFarmAnimals().Any(static animal => animal.wasPet.Value))
            Add(Animals);
        if (Game1.isRaining)
            Add(Rain);
        else if (Game1.isSnowing)
            Add(Snow);

        // four papers at most, and the last one is for a quiet day
        var dice = new Random((int)(Game1.uniqueIDForThisGame % 100000) + Game1.Date.TotalDays * 31);
        while (found.Count > 3)
            found.RemoveAt(found.Count > 5 ? dice.Next(3, found.Count) : dice.Next(found.Count));
        Add(found.Count < 3 && dice.Next(2) == 0 ? Cloud : Here);
        if (found.Count < 3)
            Add(found[^1].Kind == Cloud ? Here : Cloud);
        return found;
    }

    /// <summary>The words that go on the paper.</summary>
    internal static string Tell(GoodDay day, HatHome home)
    {
        string what = day.Kind switch
        {
            Fish or Crop or Find => ItemRegistry.GetDataOrErrorItem(day.What).DisplayName,
            Gift or Talk or Love => NPC.GetDisplayName(day.What),
            Money => int.TryParse(day.What, out int gold) ? Utility.getNumberWithCommas(gold) : day.What,
            Cloud => home.ShownName,
            _ => day.What
        };
        return I18n.Get("hatcloud.jar.fact." + day.Kind, new { what });
    }

    internal static string DateOf(GoodDay day)
    {
        int year = day.Date / 112 + 1;
        string date = FamilyLife.DateOf(day.Date);
        return year == Game1.year ? date : I18n.Get("hatcloud.jar.date", new { date, year });
    }
}
