using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData.Shops;
using StardewValley.Menus;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>Something that is on sale today: what it costs, how many are left and how it is written in the book.</summary>
internal sealed record Ware(Item Item, int Price, int Left, bool IsOffer, string Key);

/// <summary>
/// The two upper boards of the shelf: what the child sells today, out of what they have put aside in <see cref="ShopStore"/>. Prices are always
/// a little higher than what the player gets for the same thing.
/// </summary>
internal static class ShopShelf
{
    /// <summary>How many different things there are on the shelf.</summary>
    internal const int Kinds = 10;

    /// <summary>How many of the same thing can be ordered for the next day.</summary>
    internal const int Bulk = 10;

    /// <summary>The offer of the day has a mark before its name.</summary>
    private const char Mark = '!';

    internal static string Offered(string key) => Mark + key;

    internal static string Plain(string marked) => marked.TrimStart(Mark);

    private static readonly PerScreen<Dictionary<string, (int Until, List<Ware> Wares)>> Seen = new(static () => new Dictionary<string, (int, List<Ware>)>(StringComparer.Ordinal));

    internal static void Forget() => Seen.ResetAllScreens();

    internal static void LookAgain() => Seen.Value.Clear();

    internal static int PriceOf(Item item, bool isOffer)
    {
        int sells = item.sellToStorePrice(), plain = item is StardewValley.Object thing ? thing.Price : sells;
        int usual = (int)Math.Ceiling(Math.Max(sells * 1.1f + 1f, plain * 1.25f) / 5f) * 5;
        return isOffer ? Math.Max(sells + 2, (int)(usual * 0.8f)) : usual;
    }

    internal static List<Ware> Of(GrownChildProfile child)
    {
        Dictionary<string, (int Until, List<Ware> Wares)> seen = Seen.Value;
        if (seen.TryGetValue(child.ChildNpcId, out var known) && Game1.ticks < known.Until && known.Until - Game1.ticks <= 60)
            return known.Wares;
        List<Ware> wares = Look(child);
        seen[child.ChildNpcId] = (Game1.ticks + 60, wares);
        return wares;
    }

    /// <summary>The same, looked at right now.</summary>
    internal static List<Ware> Look(GrownChildProfile child) => (ShopBook.Of(child)?.Shelf ?? new List<string>()).Select(marked =>
    {
        string key = Plain(marked);
        bool isOffer = marked.Length != key.Length;
        (Item item, int many) = ShopStore.Find(child, key);
        return new Ware(item, PriceOf(item, isOffer), many, isOffer, key);
    }).ToList();

    /// <summary>What the player has left there and can be seen on the lowest board.</summary>
    internal static List<Item> Yours(GrownChildProfile child) => ShopBook.Box(child)?.Where(ShopBook.CanSell).Take(5).ToList() ?? new List<Item>();

    internal static void DrawIcon(SpriteBatch b, Item item, Vector2 middle, float size, float layer, float alpha = 1f) =>
        item.drawInMenu(b, middle - new Vector2(32f), size / 4f, alpha, layer, StackDrawType.Hide, Color.White, false);

    // ------------------------------------------------------------------ buying
    /// <param name="first">What was pointed at on the shelf goes first.</param>
    internal static void Open(GrownChildProfile child, Item? first = null)
    {
        LookAgain();
        var stock = new Dictionary<ISalable, ItemStockInformation>();
        var known = new Dictionary<ISalable, Ware>();
        foreach (Ware ware in Of(child).Where(static each => each.Left > 0).OrderByDescending(each => each.Item.ItemId == first?.ItemId).ThenByDescending(static each => each.IsOffer))
        {
            Item one = ware.Item.getOne();
            stock[one] = new ItemStockInformation(ware.Price, ware.Left, stockMode: LimitedStockMode.None);
            known[one] = ware;
        }
        if (stock.Count == 0)
        {
            Game1.drawObjectDialogue(I18n.Get("shop.child.empty"));
            return;
        }
        NPC? keeper = ShopFolk.Keeper(child);
        Random dice = Utility.CreateDaySaveRandom(Game1.timeOfDay / 100, 61);
        string line = "v" + (1 + dice.Next(child.OwnerFarmerId == Game1.player.UniqueMultiplayerID ? 4 : 3));
        if (keeper is not (null or Passerby) && dice.Next(2) == 0 && ShopStore.Origin(child) is { } origin)
            line = "from." + origin;
        string words = I18n.Get("shop.child.menu." + (keeper != null ? line : ShopWeek.Of(child).Today ? "nobody" : "dayoff"), FamilyLife.TokensFor(Game1.player, child, null, null));
        Game1.activeClickableMenu = new ShopMenu("VB_ChildShop", stock, 0, null, (salable, _, count, _) =>
        {
            if (known.TryGetValue(salable, out Ware? ware))
            {
                ShopBook.Send(child, "bought", ware.Key, count, ware.Price * count);
                LookAgain();
            }
            return false;
        })
        {
            portraitTexture = keeper?.Portrait,
            potraitPersonDialogue = Game1.parseText(words, Game1.dialogueFont, 304)
        };
    }
}
