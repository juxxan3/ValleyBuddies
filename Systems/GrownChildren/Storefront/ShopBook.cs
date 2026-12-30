using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Inventories;
using StardewValley.Network;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>What a neighbour comes for.</summary>
internal enum Errand { Buys, WantsAdvice, IsShort, BringsLunch }

/// <summary>A neighbour who comes to the shop today: when they go through the door, what they take from the shelf and whether they sit down for a while.</summary>
internal sealed record Visit(string Who, int At, int Item, int Seat, Errand Errand)
{
    /// <summary>They only look, or they take something that the player has left there to be sold.</summary>
    internal const int Nothing = -1, Yours = 100;

    /// <summary>How many minutes after coming in they pay. Whoever needs help waits for somebody to notice.</summary>
    internal int Pays => Errand switch { Errand.Buys => 20, Errand.BringsLunch => 9, _ => 62 };

    internal string Line() => string.Join(',', Who, ShopBook.Number(At), ShopBook.Number(Item), ShopBook.Number(Seat), ShopBook.Number((int)Errand));

    internal static Visit? Read(string text)
    {
        string[] part = text.Split(',');
        return part.Length == 5 ? new Visit(part[0], ShopBook.Whole(part[1]), ShopBook.Whole(part[2]), ShopBook.Whole(part[3]), (Errand)ShopBook.Whole(part[4])) : null;
    }
}

/// <summary>
/// The accounts of a shop: who comes today, what has been sold, what is owed to the player and what has been ordered. Whoever
/// runs the farm writes them on the farm, where the other players can read them.
/// </summary>
internal sealed class ShopBook
{
    /// <summary>What a player has done in a shop.</summary>
    public sealed class Note
    {
        public string Who { get; set; } = string.Empty;
        public string What { get; set; } = string.Empty;
        public string Item { get; set; } = string.Empty;
        public int Many { get; set; }
        public int Gold { get; set; }
    }

    private const string Key = "juxxan3.ValleyBuddies/shops", BoxStem = "juxxan3.ValleyBuddies/shop/";

    private const int OpensAt = 560, Noon = 745, ClosesAt = 1030, MostForYours = 1000, MostFriends = 5;

    public string Child = string.Empty;
    public int Day = -1;

    /// <summary>Neighbours served since it opened, and today.</summary>
    public int Total, Today;
    public int Takings;

    /// <summary>What belongs to the player and has not been paid yet, how many things it was and who took them.</summary>
    public int Owed, OwedMany;
    public List<string> Buyers = new();

    public string Order = string.Empty;
    public int OrderMany, OrderDay;
    public List<Visit> Visits = new();

    /// <summary>What there is on the shelf today, in the order of its places. It all comes from <see cref="ShopStore"/>.</summary>
    public List<string> Shelf = new();

    private static string _read = string.Empty;
    private static List<ShopBook> _all = new();
    private static readonly HashSet<string> Served = new(StringComparer.Ordinal);
    private static int _time = -1;

    internal static string Number(int one) => one.ToString(CultureInfo.InvariantCulture);
    internal static int Whole(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int one) ? one : 0;

    // ------------------------------------------------------------------ on the farm
    private string Line() => string.Join('|', Child, Number(Day), Number(Total), Number(Today), Number(Takings), Number(Owed), Number(OwedMany), string.Join(',', Buyers), Order, Number(OrderMany), Number(OrderDay),
        string.Empty, string.Join(';', Visits.Select(static each => each.Line())), string.Join(',', Shelf));

    private static ShopBook? Read(string line)
    {
        string[] part = line.Split('|');
        if (part.Length < 13 || part[0].Length == 0)
            return null;
        var book = new ShopBook
        {
            Child = part[0], Day = Whole(part[1]), Total = Whole(part[2]), Today = Whole(part[3]), Takings = Whole(part[4]), Owed = Whole(part[5]), OwedMany = Whole(part[6]),
            Buyers = part[7].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(), Order = part[8], OrderMany = Whole(part[9]), OrderDay = Whole(part[10])
        };
        book.Visits.AddRange(part[12].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Visit.Read).OfType<Visit>());
        if (part.Length > 13)
            book.Shelf.AddRange(part[13].Split(',', StringSplitOptions.RemoveEmptyEntries));
        return book;
    }

    private static List<ShopBook> All
    {
        get
        {
            string text = Context.IsWorldReady && Game1.getFarm().modData.TryGetValue(Key, out string? line) ? line : string.Empty;
            if (text != _read)
                (_read, _all) = (text, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Read).OfType<ShopBook>().ToList());
            return _all;
        }
    }

    internal static ShopBook? Of(GrownChildProfile child) => All.FirstOrDefault(each => each.Child == child.ChildNpcId);

    private bool Shows(string key) => Shelf.Any(each => ShopShelf.Plain(each) == key);

    internal static bool IsOnShelf(GrownChildProfile child, string key) => Of(child)?.Shows(key) == true;

    /// <summary>What has just come in goes on the shelf today, if there is a free place.</summary>
    internal static void Offer(GrownChildProfile child, string key)
    {
        if (Of(child) is not { } book || book.Day != Game1.Date.TotalDays || book.Shelf.Count >= ShopShelf.Kinds || book.Shows(key))
            return;
        book.Shelf.Add(key);
        Write();
    }

    private static void Write()
    {
        List<ShopBook> all = All;
        string text = string.Join('\n', all.Select(static each => each.Line()));
        if (text.Length == 0)
            Game1.getFarm().modData.Remove(Key);
        else
            Game1.getFarm().modData[Key] = text;
        (_read, _all) = (text, all);
    }

    /// <summary>What the player leaves in the shop to be sold. The game keeps it with the farm.</summary>
    internal static Inventory? Box(GrownChildProfile child, bool create = false) => BoxOf(child.ChildNpcId, create);

    private static Inventory? BoxOf(string child, bool create = false)
    {
        FarmerTeam? team = Game1.player?.team;
        if (team == null)
            return null;
        if (create)
            return team.GetOrCreateGlobalInventory(BoxStem + child);
        return team.globalInventories.TryGetValue(BoxStem + child, out Inventory box) ? box : null;
    }

    /// <summary>Only one player at a time has the box open, and nothing is sold from it meanwhile.</summary>
    internal static NetMutex? LockOf(GrownChildProfile child) => Game1.player?.team?.GetOrCreateGlobalInventoryMutex(BoxStem + child.ChildNpcId);

    /// <summary>What can be left there: things that are grown, made or caught.</summary>
    internal static bool CanSell(Item? item) => item is StardewValley.Object { bigCraftable.Value: false, questItem.Value: false } thing && thing.heldObject.Value == null && thing.maximumStackSize() > 1 && thing.sellToStorePrice() > 0;

    /// <summary>What a neighbour pays for one of them.</summary>
    internal static int PriceOfYours(Item item, long owner) => Math.Max(1, (int)Math.Ceiling(item.sellToStorePrice(owner) * 1.1f));

    // ------------------------------------------------------------------ notes
    internal static void Initialize() => TogetherPost.On<Note>("shop.book", static (_, note) =>
    {
        if (Context.IsMainPlayer)
            Keep(note);
    });

    internal static void Forget()
    {
        (_read, _all, _time) = (string.Empty, new List<ShopBook>(), -1);
        Served.Clear();
        ShopStore.Forget();
    }

    internal static void Send(GrownChildProfile child, string what, string item = "", int many = 0, int gold = 0)
    {
        var note = new Note { Who = child.ChildNpcId, What = what, Item = item, Many = many, Gold = gold };
        if (Context.IsMainPlayer)
            Keep(note);
        else
            TogetherPost.Send("shop.book", note);
    }

    private static void Keep(Note note)
    {
        if (All.FirstOrDefault(each => each.Child == note.Who) is not { } book || ShopHouse.Find(note.Who) is not { } child)
            return;
        switch (note.What)
        {
            case "bought":
                ShopStore.Take(note.Who, note.Item, note.Many);
                break;
            case "paid":
                (book.Owed, book.OwedMany) = (Math.Max(0, book.Owed - note.Gold), Math.Max(0, book.OwedMany - note.Many));
                book.Buyers.Clear();
                break;
            case "order":
                ShopStore.SetAside(child, note.Item, note.Many);
                (book.Order, book.OrderMany, book.OrderDay) = (note.Item.Split('*')[0], note.Many, Game1.Date.TotalDays);
                break;
            case "picked":
                ShopStore.HandOver(note.Who);
                (book.Order, book.OrderMany) = (string.Empty, 0);
                break;
        }
        Write();
        if (note.Gold > 0 && note.What is "bought" or "order")
            FamilyLife.Earn(child, note.Gold);
    }

    // ------------------------------------------------------------------ whoever runs the farm
    internal static void NewDay()
    {
        PayMe();
        if (!Context.IsMainPlayer)
            return;
        Served.Clear();
        ShopStore.NewDay();
        _time = -1;
        var stand = new HashSet<string>(StringComparer.Ordinal);
        foreach (GrownChildProfile child in GrownChildRegistryService.Instance.GetAllProfiles().Where(static each => each != null).ToArray())
        {
            if (ShopHouse.Standing(child) is not { } shop)
            {
                // while it is being built, Robin is there every morning
                if (ShopHouse.Of(child) is { } site && !ShopHouse.IsFinished(site.House))
                    RobinWork.Send(site.House);
                continue;
            }
            stand.Add(child.ChildNpcId);
            ShopHouse.Dress(shop.House, child);
            ShopHouse.Remember(shop.House, child);
            ShopBook? book = Of(child);
            bool hadShelves = book != null && !ShopStore.Exists(child);
            if (book == null)
                All.Add(book = new ShopBook { Child = child.ChildNpcId });
            book.Settle(child);
            (book.Day, book.Today) = (Game1.Date.TotalDays, 0);
            book.Shelf.Clear();
            ShopStore.Morning(child, hadShelves);
            book.Shelf = ShopStore.Choose(child);
            book.Visits = ShopHouse.IsOpen(child) ? Plan(child, shop.Place, OpensAt, -1) : new List<Visit>();
            if (book.Visits.Count > 0)
                ModEntry.ModMonitor?.Log($"[Shop] {child.DisplayName}: {string.Join(", ", book.Visits.Select(static each => $"{each.Who} {each.At / 60}:{each.At % 60:00} {each.Item} {each.Errand}"))}", LogLevel.Trace);
        }
        // a shop that is not there any more gives back what was left in it, and also what had been ordered and paid
        foreach (ShopBook book in All.Where(each => !stand.Contains(each.Child) && (ShopHouse.Find(each.Child) is not { } child || ShopHouse.Of(child) == null)).ToArray())
        {
            List<Item> paid = ShopStore.Close(book.Child, ShopHouse.Find(book.Child));
            if (paid.Count == 0 && book.OrderMany > 0)
                paid.Add(ItemRegistry.Create("(O)" + book.Order, book.OrderMany));
            foreach (Item item in paid)
                Game1.player.team.returnedDonations.Add(item);
            (book.Order, book.OrderMany) = (string.Empty, 0);
            if (BoxOf(book.Child) is { } box)
            {
                foreach (Item item in box.Where(static each => each != null).ToArray())
                {
                    box.Remove(item);
                    Game1.player.team.returnedDonations.Add(item);
                }
            }
            book.Visits.Clear();
            if (book.Owed <= 0)
                All.Remove(book);
        }
        Write();
    }

    /// <summary>The child counts the money of the day before.</summary>
    private void Settle(GrownChildProfile child)
    {
        int gold = Takings;
        Takings = 0;
        if (gold <= 0)
            return;
        child.SavingsGold += gold;
        child.TotalGoldEarned += gold;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(child, gold, "sale_shop", I18n.Get("grown_child.ledger.kind.sale_shop"));
    }

    /// <summary>What the shop has sold for the player is paid the next morning, on their own screen.</summary>
    private static void PayMe()
    {
        Farmer me = Game1.player;
        foreach (GrownChildProfile child in FamilyLife.Mine(me).ToArray())
        {
            if (Of(child) is not { Owed: > 0 } book)
                continue;
            (int gold, int many, List<string> buyers) = (book.Owed, book.OwedMany, book.Buyers.ToList());
            Send(child, "paid", many: many, gold: gold);
            me.Money += gold;
            foreach (NPC friend in buyers.Select(static name => Game1.getCharacterFromName(name)).Where(static who => who != null))
                me.changeFriendship(8, friend);
            string notice = I18n.Get("shop.child.hud.sold", new { childName = child.DisplayName, many, gold });
            DelayedAction.functionAfterDelay(() =>
            {
                Game1.addHUDMessage(new HUDMessage(notice, HUDMessage.newQuest_type) { timeLeft = 7000f });
                Game1.playSound("purchaseClick");
            }, 1500);
        }
    }

    /// <summary>On the opening day the neighbours come as soon as the ribbon has been cut.</summary>
    internal static void Opened(GrownChildProfile child)
    {
        if (!Context.IsMainPlayer || ShopHouse.Standing(child) is not { } shop)
            return;
        ShopBook? book = Of(child);
        if (book == null)
        {
            All.Add(book = new ShopBook { Child = child.ChildNpcId, Day = Game1.Date.TotalDays });
            ShopStore.Morning(child, hadShelves: false);
        }
        if (book.Shelf.Count == 0)
            book.Shelf = ShopStore.Choose(child);
        int now = (int)SchoolHours.Minutes(Game1.timeOfDay) + 12;
        book.Visits = now > ClosesAt - 60 ? new List<Visit>() : Plan(child, shop.Place, now, Math.Clamp((ClosesAt - now) / 45, 2, 9));
        Write();
    }

    private static readonly string[] Folk = { "Lewis", "Evelyn", "Gus", "Robin", "Marnie", "Caroline", "Jodi", "Willy", "Pam", "Demetrius", "Linus", "Pierre", "Clint", "Leah", "Elliott", "Harvey", "Emily", "Sam", "Penny", "Kent" };
    private static readonly string[] Little = { "Vincent", "Jas" };

    /// <summary>Neighbours who live their own life: nobody who is married to a player, walks with one or shares the home of the child.</summary>
    internal static IEnumerable<string> FolkFor(GrownChildProfile child) => Folk.Where(name => name != child.PartnerNpcId && Game1.getCharacterFromName(name) is { IsInvisible: false } who && who.Sprite?.Texture != null
        && Game1.getAllFarmers().All(each => each.spouse != name) && GrownChildControlArbiter.GetActiveOwner(name) != ChildControlOwner.CompanionOrJob);

    private static List<Visit> Plan(GrownChildProfile child, GameLocation place, int from, int many)
    {
        var plan = new List<Visit>();
        if (Utility.isFestivalDay() || !FamilyLife.IsOn)
            return plan;
        ChildAlbum album = FamilyLife.AlbumOf(child);
        bool isWet = place.IsRainingHere() || place.IsLightningHere(), isOpening = many > 0;
        // the first rainy day nobody comes in, and the child tells about it
        if (!isOpening && isWet && !album.Has(ChildAlbum.Rain) && Game1.Date.TotalDays - album.DayOf(ChildAlbum.Shop) >= FamilyLife.RainAfter)
            return plan;
        Random dice = Utility.CreateDaySaveRandom(child.SlotIndex * 17 + 3, 823);
        if (!isOpening)
            many = isWet ? 3 + dice.Next(2) : 6 + dice.Next(3);
        // on a day with class Penny and the little ones are busy
        bool hasClass = SchoolHours.Today() != null;
        List<string> folk = FolkFor(child).Where(name => name != "Penny" || !hasClass).OrderBy(_ => dice.Next()).ToList();
        many = Math.Min(many, folk.Count);
        if (many == 0)
            return plan;
        List<Ware> wares = ShopShelf.Look(child);
        List<Item> goods = wares.Select(static each => each.Item).ToList();
        int[] left = wares.Select(static each => each.Left - 1).ToArray();                     // there is always one of each for the player
        // most of them come in the afternoon, when the child is there
        int early = isOpening ? 0 : many / 3;
        // now and then whoever shares their life comes with lunch and stays for a while
        int lunch = child.IsMarried && !isOpening && dice.NextDouble() < 0.45 ? 800 + dice.Next(40) : -1;
        if (lunch > 0)
            plan.Add(new Visit(child.PartnerNpcId, lunch, Visit.Nothing, 1, Errand.BringsLunch));
        int seatFree = 0, advice = many >= 4 && dice.NextDouble() < 0.55 ? 1 + dice.Next(many - 1) : -1;
        for (int i = 0; i < many; i++)
        {
            (int start, int end, int turn, int turns) = isOpening ? (from, ClosesAt, i, many) : i < early ? (from, Noon, i, early) : (Noon, ClosesAt - 10, i - early, many - early);
            float every = (end - start) / (float)turns;
            int at = start + (int)(every * turn) + dice.Next(Math.Max(1, (int)(every / 2f)));
            NPC who = Game1.getCharacterFromName(folk[i]);
            int item = Visit.Nothing;
            if (i == advice || dice.NextDouble() < 0.9)
                item = i != advice && dice.NextDouble() < 0.4 ? Visit.Yours : Enumerable.Range(0, goods.Count).Where(each => left[each] > 0).OrderBy(each => LifeScene.RankOf(who, goods[each])).ThenBy(_ => dice.Next()).DefaultIfEmpty(Visit.Nothing).First();
            if (item is >= 0 and < Visit.Yours)
                left[item]--;
            int seat = at >= seatFree && dice.NextDouble() < 0.4 ? dice.Next(2) : -1;
            if (seat == 1 && lunch > 0 && at > lunch - 90 && at < lunch + 90)
                seat = -1;
            if (seat >= 0)
                seatFree = at + 90;
            plan.Add(new Visit(folk[i], at, item, seat, i == advice ? Errand.WantsAdvice : Errand.Buys));
        }
        // now and then a little one comes after class with not enough money
        string kid = Little[dice.Next(2)];
        if (!isWet && !hasClass && dice.NextDouble() < 0.24 && from < 900 && Game1.getCharacterFromName(kid) is { IsInvisible: false })
            plan.Add(new Visit(kid, 930 + dice.Next(40), Array.FindIndex(left, static each => each > 0), -1, Errand.IsShort));
        return plan;
    }

    /// <summary>Those who have already paid, one after another.</summary>
    internal static void Tick(uint ticks)
    {
        if (!Context.IsMainPlayer)
            return;
        if (ticks % 60 == 0)
            ShopHouse.KeepBehind();
        if (Game1.timeOfDay == _time)
            return;
        _time = Game1.timeOfDay;
        Serve(SchoolHours.Minutes(_time));
    }

    /// <summary>Whoever has not come yet comes even if the player goes to bed early.</summary>
    internal static void EndDay()
    {
        if (Context.IsMainPlayer)
            Serve(float.MaxValue);
    }

    private static void Serve(float now)
    {
        bool isNew = false;
        foreach (ShopBook book in All.ToArray())
        {
            if (book.Day != Game1.Date.TotalDays || ShopHouse.Find(book.Child) is not { } child || ShopHouse.Of(child) == null)
                continue;
            foreach (Visit visit in book.Visits)
            {
                if (now < visit.At + visit.Pays || !Served.Add(book.Child + "/" + visit.Who + visit.At))
                    continue;
                isNew = true;
                if (visit.Item == Visit.Nothing)
                    continue;
                if (visit.Item != Visit.Yours || !book.SellYours(child, visit.Who))
                {
                    // with nothing left in the shop they only come to look
                    if (ShopStore.SellOne(child, visit.Item >= 0 && visit.Item < book.Shelf.Count ? ShopShelf.Plain(book.Shelf[visit.Item]) : string.Empty) is not { } sold)
                        continue;
                    book.Takings += ShopShelf.PriceOf(sold, false);
                }
                book.Today++;
                book.Total++;
            }
        }
        if (isNew)
            Write();
    }

    private bool SellYours(GrownChildProfile child, string buyer)
    {
        if (LockOf(child)?.IsLocked() == true || Box(child) is not { } box || box.Where(CanSell).OrderBy(static each => each.QualifiedItemId, StringComparer.Ordinal).ToList() is not { Count: > 0 } things)
            return false;
        Item one = things[(Total + Day) % things.Count];
        int price = PriceOfYours(one, child.OwnerFarmerId), many = Math.Clamp(MostForYours / price, 1, Math.Min(one.Stack, 10));
        if (one.Stack <= many)
            box.Remove(one);
        else
            one.Stack -= many;
        Owed += price * many;
        OwedMany += many;
        if (!Buyers.Contains(buyer) && Buyers.Count < MostFriends)
            Buyers.Add(buyer);
        ModEntry.ModMonitor?.Log($"[Shop] {buyer} took {many} x {one.DisplayName} of the player from {child.DisplayName}: {price * many}g", LogLevel.Trace);
        return true;
    }
}
