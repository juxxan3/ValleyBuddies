using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>Something that is being made: in which machine, what it will be, and the day on which it can be sold.</summary>
internal sealed record Brew(int At, Item Item, int Ready)
{
    internal int DaysLeft => Math.Max(1, Ready - Game1.Date.TotalDays);
}

/// <summary>
/// v13.2.0 The workshop beside the counter: three barrels and three jars, and two more machines for whoever has animals or lives from the sea.
/// Every morning the child fills the ones that are free with what the shop has too much of, and what comes out goes on the shelf. What each
/// thing turns into, and how long it takes, is asked to the machines of the game.
/// </summary>
internal static class ShopWork
{
    private const string Stem = "juxxan3.ValleyBuddies/shopwork/", AtKey = "juxxan3.ValleyBuddies/workAt", ReadyKey = "juxxan3.ValleyBuddies/workReady";
    private const string Barrel = "(BC)12", Jar = "(BC)15", Press = "(BC)16", Mixer = "(BC)24", Smoker = "(BC)FishSmoker";

    /// <summary>How many things go into a machine at once with two people and with one, how many are left for whoever wants them fresh, and after how many days without a buyer all of them are used.</summary>
    private const int Batch = 5, BatchAlone = 3, StayFresh = 3, WaitsLong = 4;

    /// <summary>With this many of the same thing in the shop, something else is made first.</summary>
    private const int Enough = 5;

    /// <summary>A day of the machines of the game, in minutes.</summary>
    private const float DayLasts = 1600f;

    private static readonly string[] Usual = { Barrel, Barrel, Barrel, Jar, Jar, Jar }, Ranch = { Barrel, Barrel, Barrel, Jar, Jar, Jar, Press, Mixer }, Sea = { Barrel, Barrel, Barrel, Jar, Jar, Jar, Smoker, Smoker };

    /// <summary>A barrel, a jar and a barrel again: when there is little fruit, there is some of each.</summary>
    private static readonly int[] Turns = { 0, 3, 1, 4, 2, 5, 6, 7 };

    /// <summary>Where each machine stands and where its foot is, in squares of the painting.</summary>
    private static readonly (float X, float Y, float Foot)[] Spots =
    {
        (242f, 48f, 80f), (263f, 48f, 80f), (284f, 48f, 80f), (245f, 86f, 142.1f), (265f, 86f, 142.1f), (285f, 86f, 142.1f), (262f, 157f, 189f), (283f, 157f, 189f)
    };

    /// <summary>The blackboard of the workshop: three places for the barrels, and three below them for the jars.</summary>
    private static readonly float[] Columns = { 265f, 279f, 293f }, Rows = { 25f, 38.5f };

    /// <summary>What grows by the roads and can be used here when the shop has nothing better.</summary>
    private static readonly Dictionary<Season, string[]> Wild = new()
    {
        [Season.Spring] = new[] { "296", "20", "16", "18" }, [Season.Summer] = new[] { "396", "398" }, [Season.Fall] = new[] { "410", "406" }, [Season.Winter] = new[] { "414", "416", "412" }
    };

    private static readonly Dictionary<string, (Item One, int Days)?> Made = new(StringComparer.Ordinal);

    internal static void Forget() => Made.Clear();

    private static string[] MachinesOf(GrownChildProfile child) => ShopHouse.CareerOf(child) switch { "rancher" => Ranch, "fisher" => Sea, _ => Usual };

    private static Inventory? RoomOf(string child, bool create = false) => ShopStore.InventoryOf(Stem + child, create);

    /// <summary>What there is in the machines right now.</summary>
    internal static List<Brew> All(GrownChildProfile child)
    {
        var all = new List<Brew>();
        foreach (Item? each in RoomOf(child.ChildNpcId) ?? Enumerable.Empty<Item?>())
        {
            if (each != null && each.modData.TryGetValue(AtKey, out string? at) && each.modData.TryGetValue(ReadyKey, out string? ready))
                all.Add(new Brew(ShopBook.Whole(at), each, ShopBook.Whole(ready)));
        }
        return all;
    }

    // ------------------------------------------------------------------ what the machines make
    /// <summary>What comes out of a machine with one of these inside, and in how many days. Nothing if the machine does not take it.</summary>
    private static (Item One, int Days)? Try(string machine, Item one)
    {
        string key = machine + "/" + ShopStore.KeyOf(one);
        if (Made.TryGetValue(key, out var known))
            return known;
        (Item, int)? made = null;
        try
        {
            made = machine == Smoker ? Smoke(one) : Through(machine, one);
        }
        catch (Exception problem)
        {
            ModEntry.ModMonitor?.Log($"[Shop] {machine} could not be used with {one.Name}: {problem.Message}", LogLevel.Trace);
        }
        return Made[key] = made;
    }

    private static (Item, int)? Through(string id, Item one)
    {
        if (ItemRegistry.Create(id, 1, 0, allowNull: true) is not SObject machine || machine.GetMachineData() is not { } data || data.AdditionalConsumedItems is { Count: > 0 })
            return null;
        Item inside = one.getOne();
        if (!machine.OutputMachine(data, null, inside, Game1.player, null, probe: false, heldObjectOnly: false) || machine.heldObject.Value is not { } made || !ShopStore.CanSell(made))
            return null;
        return (made, Math.Max(1, (int)MathF.Ceiling(machine.MinutesUntilReady / DayLasts)));
    }

    private static (Item, int)? Smoke(Item one)
    {
        if (one is not SObject { Category: SObject.FishCategory } fish || ItemRegistry.Create("(O)SmokedFish", 1, fish.Quality, allowNull: true) is not SObject smoked)
            return null;
        smoked.preserve.Value = SObject.PreserveType.SmokedFish;
        smoked.preservedParentSheetIndex.Value = fish.ItemId;
        (smoked.Name, smoked.Price) = ("Smoked " + fish.Name, fish.Price * 2);
        return (smoked, 1);
    }

    /// <summary>Something made with fruit that is not there any more, with its name and its colour.</summary>
    internal static Item? Again(string kind, string from, int quality)
    {
        if (ItemRegistry.Create("(O)" + from, 1, 0, allowNull: true) is not { } fruit)
            return null;
        foreach (string machine in new[] { Barrel, Jar, Smoker })
        {
            if (Try(machine, fruit) is not { } made || ShopStore.KindOf(made.One) != kind)
                continue;
            Item again = made.One.getOne();
            again.Quality = quality;
            return again;
        }
        return null;
    }

    // ------------------------------------------------------------------ every morning
    /// <summary>What is ready goes on sale. What does not fit is sold in town.</summary>
    internal static void Finish(GrownChildProfile child, ShopBook book)
    {
        if (!Context.IsMainPlayer || RoomOf(child.ChildNpcId) is not { } room)
            return;
        foreach (Brew each in All(child).Where(static each => each.Ready <= Game1.Date.TotalDays).ToArray())
        {
            room.Remove(each.Item);
            each.Item.modData.Remove(AtKey);
            each.Item.modData.Remove(ReadyKey);
            int many = each.Item.Stack, stays = ShopStore.Put(child, each.Item, ShopBook.Handmade);
            if (stays > 0)
                (book.MadeDay, book.MadeKey) = (Game1.Date.TotalDays, ShopStore.KeyOf(each.Item));
            if (stays >= many)
                continue;
            each.Item.Stack = many - stays;
            ShopStore.SellOff(child, new List<Item> { each.Item });
        }
    }

    /// <summary>The machines that are free are filled with what the shop has too much of, and with what has waited too long for a buyer.</summary>
    internal static void Fill(GrownChildProfile child, ShopBook book)
    {
        if (!Context.IsMainPlayer || RoomOf(child.ChildNpcId, create: true) is not { } room)
            return;
        string[] machines = MachinesOf(child);
        int batch = child.IsMarried ? Batch : BatchAlone;
        List<Brew> all = All(child);
        HashSet<int> busy = all.Select(static each => each.At).ToHashSet();
        HashSet<string> making = all.Select(static each => ShopStore.KindOf(each.Item)).ToHashSet(StringComparer.Ordinal), gathered = new(StringComparer.Ordinal);
        foreach (int at in Turns)
        {
            if (at >= machines.Length || busy.Contains(at))
                continue;
            string machine = machines[at];
            List<Kept> stock = ShopStore.All(child);
            var choice = (from kept in stock
                          let many = Math.Min(batch, book.WaitOf(kept.Key) >= WaitsLong ? kept.Many : kept.Many - StayFresh)
                          where many > 0
                          let made = Try(machine, kept.Item)
                          where made != null
                          let gain = GainOf(kept.Item, made.Value.One) * many * (making.Contains(ShopStore.KindOf(made.Value.One)) || ManyOf(stock, made.Value.One) >= Enough ? 0.4f : 1f)
                          where gain > 0f
                          orderby gain descending
                          select (Of: (Kept?)kept, Many: many, Made: made.Value)).FirstOrDefault();
            if (choice.Of is { } used)
            {
                ShopStore.Take(child.ChildNpcId, used.Key, choice.Many);
            }
            else
            {
                // nothing in the shop can be used here: once a day for each kind of machine, some fruit from the roads of the valley
                if (machine is not (Barrel or Jar) || !gathered.Add(machine) || FromTheRoad(child, machine, making) is not { } wild)
                    continue;
                choice = (null, wild.Many, wild.Made);
            }
            Item product = choice.Made.One.getOne();
            product.Stack = Math.Max(1, choice.Made.One.Stack) * choice.Many;
            product.modData[AtKey] = ShopBook.Number(at);
            product.modData[ReadyKey] = ShopBook.Number(Game1.Date.TotalDays + choice.Made.Days);
            making.Add(ShopStore.KindOf(product));
            room.Add(product);
        }
    }

    private static int ManyOf(List<Kept> stock, Item made)
    {
        string kind = ShopStore.KindOf(made);
        return stock.Where(each => each.Kind == kind).Sum(static each => each.Many);
    }

    /// <summary>How much more it is worth once it has been made.</summary>
    private static float GainOf(Item before, Item after) => GrownChildHarvestMath.GetNeutralSellPrice(after) * Math.Max(1, after.Stack) - GrownChildHarvestMath.GetNeutralSellPrice(before);

    private static (int Many, (Item One, int Days) Made)? FromTheRoad(GrownChildProfile child, string machine, HashSet<string> making)
    {
        string[] fruit = Wild[Game1.season];
        (int, (Item, int))? other = null;
        for (int i = 0; i < fruit.Length; i++)
        {
            string id = fruit[(Game1.Date.TotalDays + child.SlotIndex + i) % fruit.Length];
            if (ItemRegistry.Create("(O)" + id, 1, 0, allowNull: true) is not SObject one || Try(machine, one) is not { } made)
                continue;
            int many = Math.Clamp(200 / Math.Max(1, one.Price), 1, 4);
            // something that is not being made in another machine goes first
            if (!making.Contains(ShopStore.KindOf(made.One)))
                return (many, made);
            other ??= (many, made);
        }
        return other;
    }

    /// <summary>The shop is not there any more: what was being made comes out.</summary>
    internal static List<Item> Close(string child)
    {
        var all = new List<Item>();
        if (RoomOf(child) is not { } room)
            return all;
        all.AddRange(room.Where(static each => each != null));
        foreach (Item each in all)
        {
            room.Remove(each);
            each.modData.Remove(AtKey);
            each.modData.Remove(ReadyKey);
        }
        return all;
    }

    // ------------------------------------------------------------------ what can be asked
    /// <summary>The machine under the cursor, or its place on the blackboard.</summary>
    internal static int At(GrownChildProfile child, Vector2 world)
    {
        Vector2 at = world / 4f;
        // the jars are in front of the barrels
        for (int i = MachinesOf(child).Length - 1; i >= 0; i--)
        {
            (float x, float y, _) = Spots[i];
            if (at.X >= x && at.X < x + 16f && at.Y >= y + 7f && at.Y < y + 32f)
                return i;
        }
        for (int i = 0; i < 6; i++)
        {
            if (Math.Abs(at.X - Columns[i % 3]) <= 7f && Math.Abs(at.Y - Rows[i / 3]) <= 6.5f)
                return i;
        }
        return -1;
    }

    /// <summary>The machine in front of whoever has no mouse.</summary>
    internal static int Nearest(GrownChildProfile child, Point tile)
    {
        int first = tile.Y < 6 ? 0 : tile.Y < 10 ? 3 : 6;
        string[] machines = MachinesOf(child);
        if (first >= machines.Length)
            return -1;
        return Enumerable.Range(first, Math.Min(3, machines.Length - first)).OrderBy(i => Math.Abs(Spots[i].X - tile.X * 16f)).First();
    }

    internal static bool IsBusy(GrownChildProfile child, int at) => All(child).Any(each => each.At == at);

    /// <summary>What the machine is, what there is inside and how much is left.</summary>
    internal static (string Title, string Text) Words(GrownChildProfile child, int at)
    {
        string title = ItemRegistry.GetDataOrErrorItem(MachinesOf(child)[at]).DisplayName;
        if (All(child).FirstOrDefault(each => each.At == at) is not { } brew)
            return (title, I18n.Get("shop.child.work.empty", new { childName = child.DisplayName }));
        return (title, I18n.Get(brew.DaysLeft == 1 ? "shop.child.work.tomorrow" : "shop.child.work.days", new { item = brew.Item.DisplayName, many = brew.Item.Stack, days = brew.DaysLeft }));
    }

    // ------------------------------------------------------------------ what it looks like
    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private static Vector2 Place(float x, float y) => Game1.GlobalToLocal(Game1.viewport, new Vector2(x, y) * 4f);

    internal static void Draw(SpriteBatch b, GrownChildProfile child)
    {
        string[] machines = MachinesOf(child);
        List<Brew> all = All(child);
        for (int i = 0; i < machines.Length; i++)
        {
            (float x, float y, float foot) = Spots[i];
            bool isWorking = all.Exists(each => each.At == i);
            ParsedItemData what = ItemRegistry.GetDataOrErrorItem(machines[i]);
            Rectangle piece = what.GetSourceRect(isWorking && machines[i] == Smoker ? 1 : 0);
            Vector2 at = Place(x, y);
            // the same little dance as the machines of the farm
            float turn = (float)(Now / 1000.0 * 6.0 + i * 3.7) % 10f, stretch = isWorking ? MathF.Abs(turn - 5f) * 4f : 0f;
            var box = new Rectangle((int)(at.X - stretch / 2f), (int)(at.Y - stretch / 2f), (int)(64f + stretch), (int)(128f + stretch / 2f));
            b.Draw(what.GetTexture(), box, piece, Color.White, 0f, Vector2.Zero, SpriteEffects.None, foot * 4f / 10000f);
            if (isWorking && machines[i] is Barrel or Smoker)
                Rise(b, x + 8f, y + (machines[i] == Smoker ? 8f : 12f), foot + 0.2f, i, machines[i] == Smoker);
        }
        for (int i = 0; i < 6; i++)
        {
            if (all.Find(each => each.At == i) is { } brew)
                Note(b, brew, Place(Columns[i % 3], Rows[i / 3]));
        }
    }

    /// <summary>Bubbles over a barrel, and smoke over the fish.</summary>
    private static void Rise(SpriteBatch b, float x, float y, float foot, int which, bool isSmoke)
    {
        for (int i = 0; i < 3; i++)
        {
            float way = (float)((Now / (isSmoke ? 2600.0 : 1900.0) + i / 3.0 + which * 0.23) % 1.0);
            Vector2 at = Place(x - 1f + MathF.Sin(way * 5f + i * 2.4f + which) * 3f, y - way * (isSmoke ? 13f : 9f));
            int size = isSmoke && way > 0.3f ? 8 : 4;
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X / 4 * 4, (int)at.Y / 4 * 4, size, size), null, (isSmoke ? new Color(211, 211, 211) : new Color(255, 236, 190)) * (0.6f * MathF.Sin(way * MathF.PI)), 0f, Vector2.Zero, SpriteEffects.None, foot * 4f / 10000f);
        }
    }

    /// <summary>On the blackboard: what will come out, and a line of chalk for each day that is left.</summary>
    private static void Note(SpriteBatch b, Brew brew, Vector2 middle)
    {
        ShopShelf.DrawIcon(b, brew.Item, middle + new Vector2(0f, -5f), 2.2f, 0.0002f, 0.92f);
        int days = Math.Min(brew.DaysLeft, 7);
        for (int i = 0; i < days; i++)
            b.Draw(Game1.staminaRect, new Rectangle((int)(middle.X - days * 3f + i * 6f) + 1, (int)middle.Y + 13, 3, 7), null, ShopInside.Chalk * 0.9f, 0f, Vector2.Zero, SpriteEffects.None, 0.0003f);
    }
}
