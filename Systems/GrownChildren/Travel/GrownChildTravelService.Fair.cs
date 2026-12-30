using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Crafts;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// The Travellers' Fair. If the town past the hills is installed and its meadow is rebuilt, on Sundays the children who
/// travel set up stalls there from nine to five: the guest of the day (once greeted), the children who visited this farm
/// before, and new faces from the road. Each one sells a few goods of home and a hand-made piece or two.
/// The town only lends the place: a map property with the slabs. Whoever stands on a slab with <see cref="FairStallKey"/>
/// in their data gets a stall there and the goods shown on its counter. Single player only, like the visits.
/// </summary>
public sealed partial class GrownChildTravelService
{
    private const string FairMap = "Vientoclaro_Pradera";
    private const string FairSlabs = "VC_Fair";
    private const string FairRuins = "VC_Ruinas";
    private const string FairStallKey = "Juxxan3.Vientoclaro/Puesto";
    private const string FairNpcPrefix = "VB_Child_Fair";
    private const int FairOpens = 900;
    private const int FairCloses = 1700;
    private const int FairKeepers = 4;
    private const int MaxFairFriends = 8;

    private static readonly string[] MadeUpChildren = { "Mara", "Tobi", "Lena", "Pau", "Ines", "Nilo", "Sara", "Bruno", "Alma", "Kai" };

    /// <summary>What a farm brings to a fair: preserves, cheese, cloth, honey, tea, flowers and fruit.</summary>
    private static readonly string[] FairPantry =
    {
        "340", "344", "342", "424", "426", "428", "432", "303", "459", "614", "724", "306", "395", "421", "595", "376", "254", "258", "282", "613",
    };

    private sealed class FairKeeper
    {
        public string Name = string.Empty;
        public string Farmer = string.Empty;
        public string Farm = string.Empty;
        public GrownChildAppearance Look = new();
        public List<TravelGood> Goods = new();
        public int[] Sold = Array.Empty<int>();
        public bool Friend;
        public bool Greeted;
        public TravelGuestNpc? Npc;
    }

    private readonly List<FairKeeper> _fair = new();
    private int _fairDay = -1;
    private bool _fairAnnounced;
    private bool _fairForced;

    private void ResetFairRuntime()
    {
        RemoveFairNpcs();
        _fair.Clear();
        _fairDay = -1;
        _fairAnnounced = false;
        _fairForced = false;
    }

    private void RemoveFairNpcs()
    {
        foreach (FairKeeper keeper in _fair)
        {
            keeper.Npc?.currentLocation?.characters.Remove(keeper.Npc);
            keeper.Npc = null;
        }
    }

    /// <summary>The slabs of the meadow, if the fair can be held right now.</summary>
    private bool FairOpenNow(out GameLocation field, out List<Point> slabs)
    {
        field = null!;
        slabs = new List<Point>();
        if (!IsEnabled || Game1.IsMultiplayer || !Context.IsWorldReady || Game1.timeOfDay < FairOpens || Game1.timeOfDay >= FairCloses)
            return false;
        if (!_fairForced && (Today % 7 != 6 || !IsQuietDay()))
            return false;
        if (Game1.getLocationFromName(FairMap) is not { } meadow || meadow.map == null || meadow.map.Properties.ContainsKey(FairRuins)
            || !meadow.map.Properties.TryGetValue(FairSlabs, out var raw) || meadow.IsRainingHere())
        {
            return false;
        }
        string[] parts = raw.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
                && int.TryParse(parts[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
            {
                slabs.Add(new Point(x + 2, y + 1)); // behind the counter, in the middle of the slab
            }
        }
        field = meadow;
        return slabs.Count > 0;
    }

    private bool GuestIsAtFair(GameLocation field) => _guestNpc?.currentLocation == field;

    private void TickFair()
    {
        if (!FairOpenNow(out GameLocation field, out List<Point> slabs))
        {
            if (_fair.Count > 0)
                RemoveFairNpcs();
            return;
        }
        if (Game1.eventUp)
            return;
        if (_fairDay != Today)
        {
            RemoveFairNpcs();
            BuildFairRoster(Math.Min(FairKeepers, slabs.Count));
            _fairDay = Today;
            _fairAnnounced = false;
        }
        for (int i = 0; i < _fair.Count && i < slabs.Count; i++)
        {
            FairKeeper keeper = _fair[i];
            // The first slab belongs to the guest of the day while they keep a stall
            if (i == 0 && GuestIsAtFair(field))
            {
                if (keeper.Npc != null)
                {
                    keeper.Npc.currentLocation?.characters.Remove(keeper.Npc);
                    keeper.Npc = null;
                }
                continue;
            }
            if (keeper.Npc?.currentLocation == null)
                SpawnFairKeeper(keeper, i, field, slabs[i]);
        }
        if (!_fairAnnounced)
        {
            _fairAnnounced = true;
            Notify("grown_child.travel.fair.hud");
        }
    }

    /// <summary>
    /// The guest of the day keeps the first stall while the fair is open, once the greeting and the letter are done.
    /// True while they are behind the counter: nothing else moves them.
    /// </summary>
    private bool GuestKeepsStall(NPC npc, TravelGuestVisit guest)
    {
        var farm = Game1.getFarm();
        if (!guest.LetterRead || !FairOpenNow(out GameLocation field, out List<Point> slabs))
        {
            if (npc.currentLocation != null && npc.currentLocation != farm && npc.currentLocation.NameOrUniqueName == FairMap)
                SpawnGuest(farm, FindPorchTile(farm)); // the fair is over: back to the farm
            return false;
        }
        if (npc.currentLocation != field)
        {
            SpawnGuest(field, slabs[0]);
            npc = _guestNpc!;
        }
        npc.controller = null;
        npc.Halt();
        if (!Game1.player.currentLocation.Equals(field) || Vector2.Distance(Game1.player.Tile, npc.Tile) > 4f)
            npc.faceDirection(2);
        npc.modData[FairStallKey] = string.Join(' ', guest.Goods
            .Where((g, i) => g.Count > guest.Sold[i] && GetUnitPrice(g) > 0)
            .Select(g => CreateItem(g, 1, guest.Farmer)?.QualifiedItemId ?? string.Empty)
            .Where(id => id.Length > 0).Take(4));
        return true;
    }

    private void BuildFairRoster(int count)
    {
        _fair.Clear();
        var rng = Utility.CreateRandom(Game1.uniqueIDForThisGame, Today * 31.0, 7717.0);
        var friends = _state.FairFriends.OrderBy(_ => rng.Next()).ToList();
        var names = MadeUpChildren.OrderBy(_ => rng.Next()).ToList();
        for (int i = 0; i < count; i++)
        {
            var keeper = new FairKeeper();
            // Old friends first, but always room for one new face
            if (friends.Count > 0 && i < count - 1)
            {
                TravelFairFriend friend = friends[0];
                friends.RemoveAt(0);
                keeper.Name = friend.ChildName;
                keeper.Farmer = friend.Farmer;
                keeper.Farm = friend.Farm;
                keeper.Look = friend.Look.Clone();
                keeper.Friend = true;
            }
            else
            {
                keeper.Name = names[i % names.Count];
                int place = rng.Next(MadeUpFarms.Length);
                keeper.Farmer = MadeUpFarmers[place];
                keeper.Farm = MadeUpFarms[place];
                keeper.Look = RandomLook(rng);
            }
            keeper.Goods = StockFairStall(rng, keeper);
            keeper.Sold = new int[keeper.Goods.Count];
            _fair.Add(keeper);
        }
    }

    private static GrownChildAppearance RandomLook(Random rng)
    {
        bool isMale = rng.Next(2) == 0;
        string[] hair = { "#5A3825", "#2B1B12", "#C98A3B", "#E0C068", "#8C3B2A", "#3A3A46", "#B5562E", "#6E4A8E" };
        string[] eyes = { "#3A7D44", "#3A5FA8", "#6B4A2B", "#4A4A4A", "#2E8B8B" };
        string[] cloth = { "#FFFFFF", "#D94F4F", "#4F8FD9", "#5FB36A", "#E0B040", "#9A6FD0", "#E08A4F", "#4FB3B3" };
        var shirts = GrownChildSpriteBaker.GetAvailableShirtIds().ToList();
        var pants = GrownChildSpriteBaker.GetAvailablePantsIds().ToList();
        return new GrownChildAppearance
        {
            IsMale = isMale,
            Pronouns = "Neutral",
            // the first tones of the game's list are the everyday ones; further down come the fantasy colours
            SkinIndex = rng.Next(Math.Clamp(GrownChildSpriteBaker.GetSkinColorCount(), 1, 6)),
            HairStyle = rng.Next(Math.Max(1, GrownChildSpriteBaker.GetHairStyleCount())),
            HairColorHex = hair[rng.Next(hair.Length)],
            EyeColorHex = eyes[rng.Next(eyes.Length)],
            ShirtId = shirts.Count > 0 ? shirts[rng.Next(shirts.Count)] : GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale),
            ShirtTintHex = cloth[rng.Next(cloth.Length)],
            PantsId = pants.Count > 0 ? pants[rng.Next(pants.Count)] : "0",
            PantsColorHex = cloth[1 + rng.Next(cloth.Length - 1)],
            AccessoryIndex = -1,
            ShoeColorIndex = rng.Next(Math.Max(1, GrownChildSpriteBaker.GetShoeColorCount())),
            PortraitId = string.Empty
        };
    }

    /// <summary>Two or three goods of home and one or two hand-made pieces, signed by the child.</summary>
    private static List<TravelGood> StockFairStall(Random rng, FairKeeper keeper)
    {
        var goods = new List<TravelGood>();
        foreach (string id in FairPantry.OrderBy(_ => rng.Next()).Take(2 + rng.Next(2)))
        {
            int roll = rng.Next(10);
            goods.Add(new TravelGood { Id = id, Count = 2 + rng.Next(9), Quality = roll >= 9 ? 2 : roll >= 6 ? 1 : 0 });
        }
        var trades = CraftBook?.Trades.OrderBy(_ => rng.Next()).Take(1 + rng.Next(2)).ToList() ?? new List<ICraftTrade>();
        foreach (ICraftTrade trade in trades)
        {
            if (MakeFairPiece(rng, trade, keeper.Name, keeper.Farm) is { } piece)
                goods.Add(piece);
        }
        return goods.Where(g => GetUnitPrice(g) > 0 && CreateItem(g, 1, keeper.Farmer) != null).ToList();
    }

    /// <summary>A piece of the road: one mold, one pattern of the bank in two dyes, and now and then a lucky day.</summary>
    private static TravelGood? MakeFairPiece(Random rng, ICraftTrade trade, string maker, string farm)
    {
        if (trade.MoldCount <= 0 || trade.Width <= 0 || trade.Height <= 0)
            return null;
        int mold = rng.Next(trade.MoldCount);
        Color[] shape = trade.GetMold(mold);
        CraftDesign design = CraftDesign.Blank(mold, trade.Width, trade.Height);
        if (shape.Length < design.Cells.Length)
            return null;
        int pattern = rng.Next(CraftBank.PatternCount);
        byte first = (byte)(1 + rng.Next(CraftDesign.DyeCount - 1));
        byte second = (byte)(1 + rng.Next(CraftDesign.DyeCount - 1));
        if (second == first)
            second = (byte)(first % (CraftDesign.DyeCount - 1) + 1);
        bool any = false;
        for (int i = 0; i < design.Cells.Length; i++)
        {
            if (shape[i].A == 0)
                continue;
            design.Cells[i] = CraftBank.Pattern(pattern, i % trade.Width, i / trade.Width, trade.Width, trade.Height) == 0 ? first : second;
            any = true;
        }
        if (!any)
            return null;
        int luck = rng.Next(100);
        design.Quality = luck >= 97 ? CraftDesign.GoldQuality : luck >= 88 ? CraftDesign.SilverQuality : 0;
        string code = design.Encode();
        return code.Length > MaxCraftCodeChars
            ? null
            : new TravelGood { Id = CraftRegistry.MakeId(trade, code), Count = 1, Code = code, Maker = maker, Farm = farm };
    }

    private void SpawnFairKeeper(FairKeeper keeper, int slot, GameLocation field, Point tile)
    {
        string id = FairNpcPrefix + slot.ToString(CultureInfo.InvariantCulture);
        _helper?.GameContent.InvalidateCache($"Characters/{id}");
        var bank = GrownChildPortraitBankService.Instance;
        if (!DrawnPortrait.IsHead(keeper.Look.PortraitId) && !bank.TryGetEntry(keeper.Look.PortraitId, out _))
            keeper.Look.PortraitId = bank.RankPortraitsForAppearance(keeper.Look).FirstOrDefault(p => !p.IsCustomUserFile)?.Id ?? string.Empty;
        var npc = new TravelGuestNpc(new AnimatedSprite($"Characters/{id}", 0, 16, 32), new Vector2(tile.X * 64f, tile.Y * 64f), field.NameOrUniqueName, id)
        {
            displayName = keeper.Name,
            SimpleNonVillagerNPC = true,
            Portrait = bank.LoadOrFallbackPortrait(new GrownChildProfile { ChildNpcId = id, Appearance = keeper.Look })
        };
        field.addCharacter(npc);
        npc.faceDirection(2);
        keeper.Npc = npc;
        ShowFairGoods(keeper);
    }

    /// <summary>What is left goes on the counter: the town draws it.</summary>
    private static void ShowFairGoods(FairKeeper keeper)
    {
        if (keeper.Npc == null)
            return;
        keeper.Npc.modData[FairStallKey] = string.Join(' ', keeper.Goods
            .Where((g, i) => g.Count > keeper.Sold[i])
            .Select(g => CreateItem(g, 1, keeper.Farmer)?.QualifiedItemId ?? string.Empty)
            .Where(id => id.Length > 0).Take(4));
    }

    private bool LoadFairSprite(AssetRequestedEventArgs e)
    {
        if (_fair.Count == 0 || !string.IsNullOrEmpty(e.Name.LocaleCode))
            return false;
        for (int i = 0; i < _fair.Count; i++)
        {
            string id = FairNpcPrefix + i.ToString(CultureInfo.InvariantCulture);
            if (!e.NameWithoutLocale.IsEquivalentTo($"Characters/{id}"))
                continue;
            var look = _fair[i].Look;
            e.LoadFrom(() => GrownChildSpriteBaker.Instance.CreatePreviewTexture(look, id), AssetLoadPriority.Medium);
            return true;
        }
        return false;
    }

    /// <summary>True if the one spoken to keeps a stall of the fair (not the guest of the day, who has their own talk).</summary>
    private bool TalkAtFair(NPC npc)
    {
        FairKeeper? keeper = _fair.FirstOrDefault(k => k.Npc == npc);
        if (keeper == null)
            return false;
        var tokens = new { childName = keeper.Name, farmer = keeper.Farmer, farm = keeper.Farm };
        bool left = keeper.Goods.Where((g, i) => g.Count > keeper.Sold[i]).Any();
        if (!left)
        {
            Say(npc, "fair.soldout", tokens);
            return true;
        }
        if (!keeper.Greeted)
        {
            keeper.Greeted = true;
            Say(npc, keeper.Friend ? "fair.greet.friend" : "fair.greet.new", tokens, () => Next("fair", () => OpenFairShop(keeper)));
            return true;
        }
        OpenFairShop(keeper);
        return true;
    }

    private void OpenFairShop(FairKeeper keeper)
    {
        if (keeper.Npc == null)
            return;
        var stock = new Dictionary<ISalable, ItemStockInformation>();
        var index = new Dictionary<ISalable, int>();
        for (int i = 0; i < keeper.Goods.Count; i++)
        {
            int left = keeper.Goods[i].Count - keeper.Sold[i];
            int price = GetUnitPrice(keeper.Goods[i]);
            if (left <= 0 || price <= 0 || CreateItem(keeper.Goods[i], 1, keeper.Farmer) is not { } item)
                continue;
            stock[item] = new ItemStockInformation(price, left, stockMode: StardewValley.GameData.Shops.LimitedStockMode.None);
            index[item] = i;
        }
        Game1.activeClickableMenu = new ShopMenu("VB_TravelGuest", stock, 0, null, (salable, _, count, _) =>
        {
            if (index.TryGetValue(salable, out int i))
            {
                keeper.Sold[i] = Math.Min(keeper.Goods[i].Count, keeper.Sold[i] + count);
                ShowFairGoods(keeper);
            }
            return false;
        })
        {
            portraitTexture = keeper.Npc.Portrait,
            potraitPersonDialogue = Game1.parseText(T("fair.shop"), Game1.dialogueFont, 304)
        };
    }

    /// <summary>A child who stayed at this farm comes back to the fair on other Sundays.</summary>
    private void RememberFairFriend(TravelGuestVisit guest)
    {
        _state.FairFriends.RemoveAll(f => f.ChildName == guest.ChildName && f.Farm == guest.Farm);
        _state.FairFriends.Add(new TravelFairFriend { ChildName = guest.ChildName, Farmer = guest.Farmer, Farm = guest.Farm, Look = guest.Look.Clone() });
        while (_state.FairFriends.Count > MaxFairFriends)
            _state.FairFriends.RemoveAt(0);
    }

    /// <summary>
    /// The farms where a child of this family stayed, oldest first and each one once, for the town's Wall of Friends:
    /// "farm|farmer|1" for the farm of another player, "farm|farmer|0" for a made-up one. Names only, as the passport shows them.
    /// </summary>
    public string[] FriendFarmsForTown()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();
        foreach (TravelStamp stamp in _state.Passport)
        {
            if (stamp.Crown || string.IsNullOrWhiteSpace(stamp.Farm) || !seen.Add(stamp.Farm + "|" + stamp.Farmer))
                continue;
            lines.Add($"{stamp.Farm.Replace('|', ' ')}|{stamp.Farmer.Replace('|', ' ')}|{(stamp.Real ? "1" : "0")}");
        }
        return lines.ToArray();
    }

    private string DescribeFair()
    {
        bool open = FairOpenNow(out _, out List<Point> slabs);
        return $"fair open={open} forced={_fairForced} slabs={slabs.Count} friends={_state.FairFriends.Count}"
            + string.Concat(_fair.Select((k, i) => $"\n  stall {i}: {k.Name} of {k.Farm} friend={k.Friend} at={k.Npc?.currentLocation?.Name} {k.Npc?.TilePoint}"
                + $" goods={string.Join(",", k.Goods.Select((g, n) => $"{g.Id}x{g.Count - k.Sold[n]}@{GetUnitPrice(g)}"))}"));
    }
}
