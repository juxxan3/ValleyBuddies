using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Inventories;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>One of the things that there are in the back of the shop: how it is written in the book, one of them, and how many there are.</summary>
internal sealed record Kept(string Key, string Kind, Item Item, int Many);

/// <summary>
/// v13.1.0 What a child has put aside for the shop: the very things that they have picked, caught, made or collected, each one with its
/// quality. The shelf of every morning comes out of here. The game keeps it with the farm, and only whoever runs the farm changes it.
/// </summary>
internal static class ShopStore
{
    private const string Stem = "juxxan3.ValleyBuddies/shopstock/", ParcelStem = "juxxan3.ValleyBuddies/shoporder/";

    /// <summary>What does not fit is sold as on any other day.</summary>
    private const int MostOfEach = 10, MostKinds = 14;

    /// <summary>With fewer kinds than these, the child also brings something from the roads of the valley.</summary>
    private const int FewKinds = 5;

    /// <summary>What a shop like theirs sells: what grows, what the animals give, what is caught and what is made with all that.</summary>
    private static readonly int[] Sold =
    {
        SObject.VegetableCategory, SObject.FruitsCategory, SObject.flowersCategory, SObject.GreensCategory, SObject.EggCategory, SObject.MilkCategory, FromTheBarn,
        Truffles, SObject.sellAtFishShopCategory, SObject.FishCategory, SObject.artisanGoodsCategory, SObject.syrupCategory, SObject.CookingCategory, SObject.mineralsCategory, SObject.GemCategory
    };
    private const string Sap = "92";

    /// <summary>Wool, feathers and rabbit feet; and what the pigs find.</summary>
    private const int FromTheBarn = -18, Truffles = -17;
    private static readonly char[] Marks = { '|', ',', ';', ':', '*', '!', '\n' };

    /// <summary>What has already been seen, so that it can still be named and drawn once the last one has been sold.</summary>
    private static readonly Dictionary<string, Item> Known = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Fresh = new(StringComparer.Ordinal), Told = new(StringComparer.Ordinal);

    internal static void Forget()
    {
        Known.Clear();
        Fresh.Clear();
        Told.Clear();
    }

    internal static void NewDay()
    {
        Fresh.Clear();
        Told.Clear();
    }

    private static Inventory? InventoryOf(string key, bool create = false)
    {
        FarmerTeam? team = Game1.player?.team;
        if (team == null)
            return null;
        if (create)
            return team.GetOrCreateGlobalInventory(key);
        return team.globalInventories.TryGetValue(key, out Inventory there) ? there : null;
    }

    /// <summary>Whether anything has ever been put aside for this shop.</summary>
    internal static bool Exists(GrownChildProfile child) => InventoryOf(Stem + child.ChildNpcId) != null;

    // ------------------------------------------------------------------ what each thing is
    private static string From(Item item) => (item as SObject)?.preservedParentSheetIndex.Value ?? string.Empty;

    /// <summary>What it is, how good it is and what it was made from.</summary>
    internal static string KeyOf(Item item) => string.Join('*', item.ItemId, item.Quality.ToString(CultureInfo.InvariantCulture), From(item));

    private static string KindOf(Item item) => item.ItemId + "*" + From(item);

    private static bool CanSell(Item? item) => item is SObject { bigCraftable.Value: false, questItem.Value: false } thing && Array.IndexOf(Sold, thing.Category) >= 0 && thing.ItemId != Sap && thing.Price > 0
        && KindOf(thing).Replace("*", string.Empty).IndexOfAny(Marks) < 0;

    internal static List<Kept> All(GrownChildProfile child) => (InventoryOf(Stem + child.ChildNpcId) ?? Enumerable.Empty<Item>()).Where(static each => each != null)
        .GroupBy(KeyOf).Select(static group => new Kept(group.Key, KindOf(group.First()), group.First(), group.Sum(static each => each.Stack))).ToList();

    /// <summary>One of the things of the book, and how many there are left.</summary>
    internal static (Item Item, int Many) Find(GrownChildProfile child, string key)
    {
        Item? one = null;
        int many = 0;
        foreach (Item? each in InventoryOf(Stem + child.ChildNpcId) ?? Enumerable.Empty<Item?>())
        {
            if (each == null || KeyOf(each) != key)
                continue;
            one ??= each;
            many += each.Stack;
        }
        if (one != null)
        {
            if (!Known.ContainsKey(key))
                Known[key] = one.getOne();
            return (one, many);
        }
        if (!Known.TryGetValue(key, out Item? known))
        {
            string[] part = key.Split('*');
            Known[key] = known = ItemRegistry.Create("(O)" + part[0], 1, part.Length > 1 ? ShopBook.Whole(part[1]) : 0);
        }
        return (known, 0);
    }

    // ------------------------------------------------------------------ what comes in
    /// <summary>How many of these stay in the shop. The rest is sold as on any other day.</summary>
    internal static int Put(GrownChildProfile child, Item? item)
    {
        if (!Context.IsMainPlayer || !FamilyLife.IsOn || !CanSell(item) || ShopHouse.Of(child) == null || InventoryOf(Stem + child.ChildNpcId, create: true) is not { } stock)
            return 0;
        string key = KeyOf(item!), kind = KindOf(item!);
        List<Item> there = stock.Where(static each => each != null).ToList();
        int many = Math.Min(item!.Stack, MostOfEach - there.Where(each => KindOf(each) == kind).Sum(static each => each.Stack));
        if (many <= 0)
            return 0;
        if (there.FirstOrDefault(each => KeyOf(each) == key) is { } same)
        {
            same.Stack += many;
        }
        else
        {
            if (there.All(each => KindOf(each) != kind) && there.Select(KindOf).Distinct().Count() >= MostKinds)
            {
                // the kind that has waited longest and is not on the shelf today is sold somewhere else
                if (there.FirstOrDefault(each => !ShopBook.IsOnShelf(child, KeyOf(each))) is not { } oldest)
                    return 0;
                stock.Remove(oldest);
                SellOff(child, new List<Item> { oldest });
            }
            Item one = item.getOne();
            one.Stack = many;
            stock.Add(one);
        }
        ShopBook.Offer(child, key);
        Fresh.Add(child.ChildNpcId);
        return many;
    }

    /// <summary>The same for a whole basket, where each thing is written with its id and its quality. What comes back is what the shop does not need.</summary>
    internal static List<string> Put(GrownChildProfile child, IReadOnlyList<string> basket)
    {
        if (!Context.IsMainPlayer || !FamilyLife.IsOn || ShopHouse.Of(child) == null)
            return basket.ToList();
        var rest = new List<string>(basket.Count);
        foreach (string entry in basket)
        {
            if (!GrownChildHarvestMath.TryParseEntry(entry, out string id, out int quality) || Put(child, ItemRegistry.Create(id, 1, quality, allowNull: true)) == 0)
                rest.Add(entry);
        }
        return rest;
    }

    /// <summary>Once a day they say that a part of it is for the shop.</summary>
    internal static void Say(GrownChildProfile child, NPC? who, GameLocation? place, ulong tick)
    {
        if (who == null || place == null || !ReferenceEquals(Game1.currentLocation, place) || !Fresh.Contains(child.ChildNpcId) || Told.Contains(child.ChildNpcId) || !BubbleBreathingDirector.Instance.CanStartAmbientSpeech(place, who, tick))
            return;
        Told.Add(child.ChildNpcId);
        ModEntry.ConversationBridge.ShowCompanionBubble(who!, I18n.Get("shop.child.store.v" + (1 + Game1.Date.TotalDays % 3), FamilyLife.TokensFor(Game1.player, child, null, null)), 4200);
        BubbleBreathingDirector.Instance.RecordSpeech(place, who, tick, 4200, isPrioritySpeech: false);
    }

    /// <summary>
    /// Before the first customer comes. A shop that was open before this version starts with what it had on the shelves, and while there are
    /// few kinds the child brings what grows by the roads or what the sea leaves on the beach.
    /// </summary>
    internal static void Morning(GrownChildProfile child, bool hadShelves)
    {
        List<string> ids = hadShelves ? Goods.Usual(child, ShopShelf.Kinds) : new List<string>();
        int kinds = All(child).Select(static each => each.Kind).Distinct().Count();
        if (!hadShelves && kinds < FewKinds)
            ids = Goods.FromTheRoad(child).Take(FewKinds - kinds).ToList();
        Random dice = Utility.CreateDaySaveRandom(child.SlotIndex * 31 + 11, 57);
        foreach (string id in ids)
            Put(child, ItemRegistry.Create("(O)" + id, 2 + dice.Next(3)));
        Fresh.Remove(child.ChildNpcId);
    }

    /// <summary>What goes on the shelf today: different things first, and only then the same one with another quality. One of them is the offer.</summary>
    internal static List<string> Choose(GrownChildProfile child)
    {
        Random dice = Utility.CreateDaySaveRandom(child.SlotIndex * 31 + 7, 53);
        List<Kept> all = All(child).OrderBy(_ => dice.Next()).ToList();
        List<string> first = all.GroupBy(static each => each.Kind).Select(static group => group.OrderByDescending(static each => each.Many).First().Key).ToList();
        List<string> shelf = first.Concat(all.Select(static each => each.Key).Where(key => !first.Contains(key))).Take(ShopShelf.Kinds).ToList();
        if (shelf.Count > 0)
        {
            int offer = (Game1.Date.TotalDays * 7 + child.SlotIndex) % shelf.Count;
            shelf[offer] = ShopShelf.Offered(shelf[offer]);
        }
        return shelf;
    }

    /// <summary>Where most of it comes from, if it can be told: the garden, the animals, the sea or the roads of the valley.</summary>
    internal static string? Origin(GrownChildProfile child)
    {
        string PlaceOf(Item item) => item.Category switch
        {
            SObject.VegetableCategory or SObject.FruitsCategory or SObject.flowersCategory => "garden",
            SObject.EggCategory or SObject.MilkCategory or FromTheBarn or Truffles => "animals",
            SObject.FishCategory or SObject.sellAtFishShopCategory => "sea",
            SObject.GreensCategory => "wild",
            SObject.artisanGoodsCategory => child.IsFisher ? "sea" : child.IsRancher ? "animals" : "garden",
            _ => string.Empty
        };
        List<Kept> all = All(child);
        int many = all.Sum(static each => each.Many);
        var most = all.GroupBy(each => PlaceOf(each.Item)).Select(static group => (Place: group.Key, Many: group.Sum(static each => each.Many))).OrderByDescending(static each => each.Many).FirstOrDefault();
        return !string.IsNullOrEmpty(most.Place) && most.Many * 10 >= many * 6 ? most.Place : null;
    }

    // ------------------------------------------------------------------ what goes out
    internal static int Take(string child, string key, int many)
    {
        if (InventoryOf(Stem + child) is not { } stock)
            return 0;
        int left = many;
        foreach (Item each in stock.Where(each => each != null && KeyOf(each) == key).ToArray())
        {
            int now = Math.Min(left, each.Stack);
            if (now >= each.Stack)
                stock.Remove(each);
            else
                each.Stack -= now;
            left -= now;
            if (left <= 0)
                break;
        }
        return many - left;
    }

    /// <summary>A neighbour takes one. If somebody has already bought the last of what they wanted, they choose something else.</summary>
    internal static Item? SellOne(GrownChildProfile child, string wanted)
    {
        List<Kept> all = All(child);
        Kept? one = all.FirstOrDefault(each => each.Key == wanted) ?? all.OrderByDescending(static each => each.Many).FirstOrDefault();
        if (one == null)
            return null;
        Item sold = one.Item.getOne();
        return Take(child.ChildNpcId, one.Key, 1) > 0 ? sold : null;
    }

    // ------------------------------------------------------------------ what has been ordered
    /// <summary>It is paid, so it waits apart until the player comes for it.</summary>
    internal static void SetAside(GrownChildProfile child, string key, int many)
    {
        if (InventoryOf(ParcelStem + child.ChildNpcId, create: true) is not { } parcel)
            return;
        Item one = Find(child, key).Item.getOne();
        Take(child.ChildNpcId, key, many);
        one.Stack = many;
        parcel.Add(one);
    }

    internal static Item? Ordered(string child) => InventoryOf(ParcelStem + child)?.FirstOrDefault(static each => each != null);

    internal static void HandOver(string child) => Empty(ParcelStem + child);

    private static List<Item> Empty(string key)
    {
        var all = new List<Item>();
        if (InventoryOf(key) is { } there)
        {
            all.AddRange(there.Where(static each => each != null));
            foreach (Item each in all)
                there.Remove(each);
        }
        return all;
    }

    // ------------------------------------------------------------------ the shop is not there any more
    /// <summary>The child sells what was left at the usual price. What the player had already paid comes back in the list.</summary>
    internal static List<Item> Close(string id, GrownChildProfile? child)
    {
        List<Item> left = Empty(Stem + id);
        if (child != null)
            SellOff(child, left);
        return Empty(ParcelStem + id);
    }

    private static void SellOff(GrownChildProfile child, List<Item> things)
    {
        int gold = things.Sum(static each => GrownChildHarvestMath.GetNeutralSellPrice(each) * Math.Max(1, each.Stack));
        if (gold <= 0)
            return;
        child.SavingsGold += gold;
        child.TotalGoldEarned += gold;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(child, gold, "sale_shop", LedgerWords.Things(things.GroupBy(static each => each.QualifiedItemId).ToDictionary(static group => group.Key, static group => group.Sum(static each => each.Stack))));
    }
}
