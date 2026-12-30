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
    private const string Stem = "juxxan3.ValleyBuddies/shopstock/", ParcelStem = "juxxan3.ValleyBuddies/shoporder/", GiftStem = "juxxan3.ValleyBuddies/shopgift/";

    /// <summary>What does not fit is sold as on any other day.</summary>
    private const int MostOfEach = 10, MostKinds = 20;

    /// <summary>What nobody has bought after so many days is sold in town. Some days before that, it is the offer.</summary>
    internal const int SoldInTownAfter = 7;
    private const int OnOfferAfter = 4;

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

    internal static Inventory? InventoryOf(string key, bool create = false)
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

    internal static string KindOf(Item item) => item.ItemId + "*" + From(item);

    /// <summary>What can be given to the shop: anything that somebody could buy there.</summary>
    internal static bool CanGive(Item? item) => ShopBook.CanSell(item) && KindOf(item!).Replace("*", string.Empty).IndexOfAny(Marks) < 0;

    internal static bool CanSell(Item? item) => item is SObject { bigCraftable.Value: false, questItem.Value: false } thing && Array.IndexOf(Sold, thing.Category) >= 0 && thing.ItemId != Sap && thing.Price > 0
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
            int quality = part.Length > 1 ? ShopBook.Whole(part[1]) : 0;
            Known[key] = known = (part.Length > 2 && part[2].Length > 0 ? ShopWork.Again(part[0] + "*" + part[2], part[2], quality) : null) ?? ItemRegistry.Create("(O)" + part[0], 1, quality);
        }
        return (known, 0);
    }

    // ------------------------------------------------------------------ what comes in
    /// <summary>How many of these stay in the shop. The rest is sold as on any other day.</summary>
    /// <param name="from">Nothing for what the child has gathered, or where something special comes from. All of a present stays.</param>
    internal static int Put(GrownChildProfile child, Item? item, string from = "")
    {
        bool isGift = from == ShopBook.Gift;
        if (!Context.IsMainPlayer || !FamilyLife.IsOn || !(isGift ? CanGive(item) : CanSell(item)) || ShopHouse.Of(child) == null || InventoryOf(Stem + child.ChildNpcId, create: true) is not { } stock)
            return 0;
        string key = KeyOf(item!), kind = KindOf(item!);
        List<Item> there = stock.Where(static each => each != null).ToList();
        int many = isGift ? item!.Stack : Math.Min(item!.Stack, MostOfEach - there.Where(each => KindOf(each) == kind).Sum(static each => each.Stack));
        if (many <= 0)
            return 0;
        if (there.FirstOrDefault(each => KeyOf(each) == key && each.Stack + many <= each.maximumStackSize()) is { } same)
        {
            same.Stack += many;
        }
        else
        {
            if (!isGift && there.All(each => KindOf(each) != kind) && there.Select(KindOf).Distinct().Count() >= MostKinds)
            {
                // the kind that has waited longest and is not on the shelf today is sold somewhere else
                if (there.Where(each => !ShopBook.IsOnShelf(child, KeyOf(each))).OrderByDescending(each => ShopBook.WaitOf(child, KeyOf(each))).FirstOrDefault() is not { } oldest)
                    return 0;
                stock.Remove(oldest);
                SellOff(child, new List<Item> { oldest });
            }
            Item one = item.getOne();
            one.Stack = many;
            stock.Add(one);
        }
        ShopBook.Tell(child, key, from);
        ShopBook.Offer(child, key);
        if (from.Length == 0)
            Fresh.Add(child.ChildNpcId);
        return many;
    }

    // ------------------------------------------------------------------ what the shop has been given
    internal static Inventory? Gifts(GrownChildProfile child, bool create = false) => InventoryOf(GiftStem + child.ChildNpcId, create);

    internal static StardewValley.Network.NetMutex? GiftLock(GrownChildProfile child) => Game1.player?.team?.GetOrCreateGlobalInventoryMutex(GiftStem + child.ChildNpcId);

    /// <summary>The child puts it with everything else. The money of what is sold is theirs.</summary>
    internal static void Receive(GrownChildProfile child)
    {
        if (!Context.IsMainPlayer || !FamilyLife.IsOn || Gifts(child) is not { Count: > 0 } given || GiftLock(child)?.IsLocked() == true)
            return;
        var rest = new List<Item>();
        foreach (Item each in given.Where(static each => each != null).ToArray())
        {
            int many = each.Stack, stays = Put(child, each, ShopBook.Gift);
            given.Remove(each);
            if (stays >= many)
                continue;
            each.Stack = many - stays;
            rest.Add(each);
        }
        SellOff(child, rest);
    }

    /// <summary>What nobody has bought in a whole week is sold in town.</summary>
    internal static void ClearOut(GrownChildProfile child, ShopBook book)
    {
        if (InventoryOf(Stem + child.ChildNpcId) is not { } stock)
            return;
        List<Item> old = stock.Where(each => each != null && book.WaitOf(KeyOf(each)) >= SoldInTownAfter).ToList();
        if (old.Count == 0)
            return;
        foreach (Item each in old)
            stock.Remove(each);
        int gold = SellOff(child, old);
        (book.OldDay, book.OldMany, book.OldGold) = (Game1.Date.TotalDays, old.Sum(static each => each.Stack), gold);
        book.OldKey = old.Select(KeyOf).Distinct().Count() == 1 ? KeyOf(old[0]) : string.Empty;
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

    /// <summary>
    /// What goes on the shelf today: different things first, and only then the same one with another quality. What has just been made, found or
    /// given goes before the rest, and after it what has waited longest. One of them is the offer.
    /// </summary>
    internal static List<string> Choose(GrownChildProfile child, ShopBook book, ICollection<string> before)
    {
        Random dice = Utility.CreateDaySaveRandom(child.SlotIndex * 31 + 7, 53);
        List<Kept> all = All(child).OrderByDescending(each => (book.IsNew(each.Key) ? 100 : 0) + (before.Contains(each.Key) ? 0 : 25) + book.WaitOf(each.Key) * 10 + dice.Next(20)).ToList();
        List<string> first = all.GroupBy(static each => each.Kind).Select(static group => group.First().Key).ToList();
        List<string> shelf = first.Concat(all.Select(static each => each.Key).Where(key => !first.Contains(key))).Take(ShopShelf.Kinds).ToList();
        if (shelf.Count > 0)
        {
            int longest = shelf.Max(book.WaitOf);
            int offer = longest >= OnOfferAfter ? shelf.FindIndex(key => book.WaitOf(key) == longest) : (Game1.Date.TotalDays * 7 + child.SlotIndex) % shelf.Count;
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

    /// <summary>A neighbour takes one, or several when there is a lot of it. If somebody has already bought the last of what they wanted, they choose something else.</summary>
    internal static Item? SellOne(GrownChildProfile child, string wanted)
    {
        List<Kept> all = All(child);
        Kept? one = all.FirstOrDefault(each => each.Key == wanted) ?? all.OrderByDescending(static each => each.Many).FirstOrDefault();
        if (one == null)
            return null;
        Item sold = one.Item.getOne();
        int many = one.Many <= MostOfEach ? 1 : Math.Clamp(ShopBook.MostPerVisit / Math.Max(1, ShopShelf.PriceOf(sold, false)), 1, Math.Min(MostOfEach, one.Many - MostOfEach + 1));
        sold.Stack = Take(child.ChildNpcId, one.Key, many);
        return sold.Stack > 0 ? sold : null;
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
        left.AddRange(Empty(GiftStem + id));
        left.AddRange(ShopWork.Close(id));
        if (child != null)
            SellOff(child, left);
        return Empty(ParcelStem + id);
    }

    /// <summary>What comes back is what they were paid for it.</summary>
    internal static int SellOff(GrownChildProfile child, List<Item> things)
    {
        int gold = things.Sum(static each => GrownChildHarvestMath.GetNeutralSellPrice(each) * Math.Max(1, each.Stack));
        if (gold <= 0)
            return 0;
        child.SavingsGold += gold;
        child.TotalGoldEarned += gold;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(child, gold, "sale_shop", LedgerWords.Things(things.GroupBy(static each => each.QualifiedItemId).ToDictionary(static group => group.Key, static group => group.Sum(static each => each.Stack))));
        return gold;
    }
}
