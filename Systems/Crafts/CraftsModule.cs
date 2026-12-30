using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.BigCraftables;
using StardewValley.GameData.Shops;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// Entry point of the hand-made trades. Everything about crafts hangs from here, so the rest of the mod needs one line.
/// To add a trade: write a class that implements <see cref="ICraftTrade"/> and add it in <see cref="Register"/>.
/// The player reaches the tables through the trades bench (sold by the carpenter), a map tile action or the console.
/// </summary>
public static class CraftsModule
{
    /// <summary>Map tile action that opens a painting table: <c>Action juxxan.valleybuddies_Craft &lt;trade&gt;</c>. Any map of any mod can use it.</summary>
    public const string TileAction = "juxxan.valleybuddies_Craft";
    public const string BenchId = "juxxan.valleybuddies_CraftBench";
    private const string BenchTexture = "Mods/juxxan.valleybuddies/CraftBench";
    private const string CountPrefix = "juxxan.valleybuddies/CraftCount.";
    private const int BenchPrice = 1500;
    public const int MaxLevel = 5;

    /// <summary>Pieces signed to reach levels 2, 3, 4 and 5.</summary>
    private static readonly int[] LevelAt = { 3, 8, 15, 25 };

    private static CraftRegistry? _registry;
    private static IMonitor? _monitor;
    private static IModHelper? _helper;

    public static CraftRegistry? Registry => _registry;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        _helper = helper;
        _registry = new CraftRegistry(helper, monitor);
        _registry.AddTrade(new TailorShirtTrade(helper));
        _registry.AddTrade(new TailorPantsTrade(helper));
        _registry.AddTrade(new HatterTrade(helper));
        _registry.AddTrade(new CobblerBootsTrade(helper));
        _registry.AddTrade(new WeaverRugTrade());
        _registry.AddTrade(new JewelerRingTrade());
        _registry.AddTrade(new BakerTreatTrade());
        _registry.AddTrade(new ToymakerTrade());
        _registry.AddTrade(new KitemakerTrade());
        _registry.AddTrade(new GlazierTrade());
        CraftPlay.Register(helper, _registry);
        _registry.Load();
        CraftCooking.Register(helper);
        Workshop.DesignBook.Initialize(helper);

        helper.Events.Content.AssetRequested += _registry.OnAssetRequested;
        helper.Events.Content.AssetRequested += OnBenchAssetRequested;
        helper.Events.Content.AssetsInvalidated += (_, e) =>
        {
            foreach (IAssetName name in e.NamesWithoutLocale)
                CraftArt.Forget(name);
        };
        // Names and descriptions are written into the data in the player's language: write them again when it changes.
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache(asset =>
            asset.NameWithoutLocale.IsEquivalentTo("Data/BigCraftables") || _registry.Trades.Any(t => asset.NameWithoutLocale.IsEquivalentTo(t.DataAsset)));
        helper.Events.GameLoop.SaveLoaded += (_, _) =>
        {
            _registry.ScanWorld();
            _registry.ShareWhatIBring();
        };
        helper.Events.GameLoop.DayStarted += (_, _) => _registry.ScanWorld();
        helper.Events.Multiplayer.PeerConnected += (_, _) => _registry.ScanWorld();
        helper.Events.Multiplayer.ModMessageReceived += _registry.OnModMessageReceived;
        helper.Events.Input.ButtonPressed += OnButtonPressed;

        GameLocation.RegisterTileAction(TileAction, (_, args, _, _) =>
        {
            string wanted = args.Length > 1 ? args[1] : "bench";
            return Open(wanted);
        });

        helper.ConsoleCommands.Add("vb_craft",
            "Open the painting table of a hand-made trade, the trades bench or the Book of Trades. Usage: vb_craft ["
            + string.Join("|", _registry.Trades.Select(t => t.Key)) + "|cook|bench|book|orders]. 'cook' cooks what you hold.",
            (_, args) =>
            {
                // Testers only: "vb_craft luck 0-3" decides the quality of the next piece or batch
                if (args.Length > 1 && string.Equals(args[0], "luck", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[1], out int luck))
                {
                    _forcedQuality = Math.Clamp(luck, 0, ForcedLoss);
                    monitor.Log($"[Crafts] The next piece or batch comes out with quality {_forcedQuality}.", LogLevel.Info);
                    return;
                }
                if (!Context.IsWorldReady || !Open(args.Length > 0 ? args[0] : "bench"))
                    monitor.Log("[Crafts] Load a save first, and name a trade that exists.", LogLevel.Info);
            });
    }

    private static bool Open(string wanted)
    {
        if (_registry == null)
            return false;
        if (string.Equals(wanted, "bench", StringComparison.OrdinalIgnoreCase))
        {
            OpenBench();
            return true;
        }
        if (string.Equals(wanted, "book", StringComparison.OrdinalIgnoreCase))
        {
            OpenBook();
            return true;
        }
        if (string.Equals(wanted, "orders", StringComparison.OrdinalIgnoreCase))
        {
            Workshop.OrderBoard.Open();
            return true;
        }
        if (string.Equals(wanted, "price", StringComparison.OrdinalIgnoreCase))
        {
            Workshop.PriceCounter.Open();
            return true;
        }

        if (string.Equals(wanted, CraftCooking.TradeKey, StringComparison.OrdinalIgnoreCase))
        {
            CraftCooking.Open();
            return true;
        }

        ICraftTrade? trade = _registry.FindTrade(wanted);
        if (trade != null)
            OpenTable(trade);
        return trade != null;
    }

    /// <summary>Opens the painting table for one trade.</summary>
    public static void OpenTable(ICraftTrade trade)
    {
        Workshop.WorkTable.Open(trade);
    }

    // ── Levels ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Pieces of one trade this player has signed. It lives on the player, so it is theirs in every farm they join.</summary>
    public static int Made(Farmer who, ICraftTrade trade) => MadeByKey(who, trade.Key);

    /// <summary>Same count for trades that are not painted on a table (cooking).</summary>
    public static int MadeByKey(Farmer who, string tradeKey)
        => who.modData.TryGetValue(CountPrefix + tradeKey, out string? text) && int.TryParse(text, out int made) ? Math.Max(0, made) : 0;

    public static void SetMadeByKey(Farmer who, string tradeKey, int made) => who.modData[CountPrefix + tradeKey] = Math.Max(0, made).ToString();

    public static int LevelFor(int made) => 1 + LevelAt.Count(at => made >= at);

    /// <summary>Molds open at a level: half of them to start with (four at least), and an even share more per level until all are open at the top.</summary>
    public static int MoldsAt(int level, ICraftTrade trade)
    {
        int all = Math.Max(1, trade is ICraftTwoWays two ? two.Cuts : trade.MoldCount);
        int start = Math.Min(all, Math.Max(4, all / 2));
        int steps = Math.Clamp(level, 1, MaxLevel) - 1;
        return start + (all - start) * steps / (MaxLevel - 1);
    }

    public static int MoldsOpen(Farmer who, ICraftTrade trade) => MoldsAt(LevelFor(Made(who, trade)), trade);

    /// <summary>Pieces left to the next level, or 0 at the top.</summary>
    public static int LeftToNext(int made)
    {
        int level = LevelFor(made);
        return level >= MaxLevel ? 0 : LevelAt[level - 1] - made;
    }

    /// <summary>Pieces that have to be made to reach a level.</summary>
    public static int PiecesFor(int level) => level <= 1 ? 0 : LevelAt[Math.Min(level, MaxLevel) - 2];

    /// <summary>How much of the way from one level to the next has been walked, from 0 to 1.</summary>
    public static float WayToNext(int made)
    {
        int left = LeftToNext(made), start = PiecesFor(LevelFor(made));
        return left == 0 ? 1f : (made - start) / (float)(made - start + left);
    }

    /// <summary>Fine finish: from level 3 a careful hand sometimes saves the material (1 in 5, and 2 in 5 at level 5).</summary>
    public static double KeepMaterialChance(int level) => level >= MaxLevel ? .4 : level >= 3 ? .2 : 0;

    /// <summary>Odds that a piece is spoiled while it is being made: about one in eight for a beginner, almost never for a master.</summary>
    public static double SpoilChance(int level) => Math.Clamp(level, 1, MaxLevel) switch { 1 => .12, 2 => .09, 3 => .06, 4 => .03, _ => .01 };

    /// <summary>The same for a piece worked by hand with this care (0 to 1): a careful hand spoils a quarter of what a careless one does.</summary>
    public static double SpoilChance(int level, double care) => SpoilChance(level) * (1 - .75 * Math.Clamp(care, 0, 1));

    /// <summary>What came out of the work on one piece.</summary>
    public sealed class Work
    {
        public Item? Piece;
        public bool Spoiled;
        public bool KeptMaterial;
        public int LevelNow;
        public bool LeveledUp;
        public bool NewMold;
        public bool Master => Quality == CraftDesign.MasterQuality;
        /// <summary>0 ordinary, 1 silver, 2 gold, 3 masterpiece.</summary>
        public int Quality;
    }

    /// <summary>
    /// Odds of a fine piece at each level (1 to 5). A masterpiece is rare on purpose: one piece in a hundred for a master,
    /// none at all for a beginner. Gold is three in a hundred at best, silver about one in seven.
    /// </summary>
    private static readonly double[] MasterOdds = { 0, 0, .0025, .005, .01 };
    private static readonly double[] GoldOdds = { 0, .01, .02, .025, .03 };
    private static readonly double[] SilverOdds = { .04, .06, .09, .12, .15 };

    public static double QualityOdds(int level, int quality)
    {
        int i = Math.Clamp(level, 1, MaxLevel) - 1;
        return quality switch
        {
            CraftDesign.MasterQuality => MasterOdds[i],
            CraftDesign.GoldQuality => GoldOdds[i],
            CraftDesign.SilverQuality => SilverOdds[i],
            _ => 0,
        };
    }

    /// <summary>For testers ("vb_craft luck 3"): the next piece or batch comes out with this quality. 4 is a piece that is lost; -1 leaves it to luck.</summary>
    private static int _forcedQuality = -1;
    private const int ForcedLoss = 4;

    /// <summary>For testers too: a batch that burns whole.</summary>
    internal static bool TakeForcedLoss()
    {
        if (_forcedQuality != ForcedLoss)
            return false;
        _forcedQuality = -1;
        return true;
    }

    /// <summary>
    /// Rolls how well a piece comes out at this level: 0 ordinary, 1 silver, 2 gold, 3 masterpiece. Work done by hand with
    /// care (0 to 1) makes silver and gold up to twice as likely, and a masterpiece half as much again: it goes on being rare.
    /// </summary>
    public static int RollQuality(int level, double care = 0)
    {
        care = Math.Clamp(care, 0, 1);
        if (_forcedQuality >= 0)
        {
            int forced = Math.Min(_forcedQuality, CraftDesign.MasterQuality);
            _forcedQuality = -1;
            return forced;
        }

        double roll = Game1.random.NextDouble();
        for (int quality = CraftDesign.MasterQuality; quality >= CraftDesign.SilverQuality; quality--)
        {
            double odds = QualityOdds(level, quality) * (quality == CraftDesign.MasterQuality ? 1 + .5 * care : 1 + care);
            if (roll < odds)
                return quality;
            roll -= odds;
        }
        return 0;
    }
    private const string MasterPrefix = "juxxan.valleybuddies/CraftMaster.";

    /// <summary>Masterpieces of one trade this player has made.</summary>
    public static int Masterpieces(Farmer who, string tradeKey)
        => who.modData.TryGetValue(MasterPrefix + tradeKey, out string? text) && int.TryParse(text, out int made) ? Math.Max(0, made) : 0;

    public static void CountMasterpiece(Farmer who, string tradeKey) => who.modData[MasterPrefix + tradeKey] = (Masterpieces(who, tradeKey) + 1).ToString();

    internal const string LastPrefix = "juxxan.valleybuddies/CraftLast.";

    /// <summary>The last piece of a trade this player finished, or null before the first one. The workshop shows it in its place.</summary>
    public static CraftDesign? LastOf(Farmer who, ICraftTrade trade)
    {
        if (who.modData.TryGetValue(LastPrefix + trade.Key, out string? code) && CraftDesign.TryDecode(code, trade.MoldCount, trade.Width, trade.Height, out CraftDesign last))
            return last;
        // those who already had pieces from before: the newest that carries their name
        string maker = CraftRecord.Clean(who.Name), farm = CraftRecord.Clean(who.farmName.Value);
        CraftRecord? known = Made(who, trade) > 0 ? _registry?.DesignsOf(trade).FirstOrDefault(record => record.Maker == maker && record.Farm == farm) : null;
        return known != null && CraftDesign.TryDecode(known.Code, trade.MoldCount, trade.Width, trade.Height, out CraftDesign old) ? old : null;
    }

    /// <summary>
    /// Makes one piece: it may be spoiled (the material is lost, the design stays on the table), a careful hand may save
    /// the material, and the work counts toward the level. The table shows the result and hands over the piece.
    /// Returns null if the material is missing.
    /// </summary>
    /// <param name="care">How well the hands did their part, from 0 to 1. With 0 the odds are the plain ones of the level.</param>
    public static Work? Make(ICraftTrade trade, CraftDesign design, double care = 0)
    {
        Farmer who = Game1.player;
        if (_registry == null || !who.Items.ContainsId(trade.MaterialId))
            return null;

        int madeBefore = Made(who, trade);
        int levelBefore = LevelFor(madeBefore);
        var work = new Work { LevelNow = levelBefore };
        bool isLost = _forcedQuality >= 0 ? _forcedQuality == ForcedLoss : Game1.random.NextDouble() < SpoilChance(levelBefore, care);
        if (isLost)
        {
            _forcedQuality = -1;
            work.Spoiled = true;
            who.Items.ReduceId(trade.MaterialId, 1);
            return work;
        }

        // Quality is luck that grows with skill; the masterpiece stays rare even for a master (see MasterOdds)
        design.Quality = RollQuality(levelBefore, care);
        work.Quality = design.Quality;
        if (work.Master)
            who.modData[MasterPrefix + trade.Key] = (Masterpieces(who, trade.Key) + 1).ToString();
        string code = design.Encode();
        string id = CraftRegistry.MakeId(trade, code);
        _registry.Ensure(id, code, who.Name, who.farmName.Value);
        _registry.Share(id);
        work.Piece = ItemRegistry.Create(trade.Qualifier + id);
        _registry.Stamp(work.Piece);

        work.KeptMaterial = Game1.random.NextDouble() < KeepMaterialChance(levelBefore);
        if (!work.KeptMaterial)
            who.Items.ReduceId(trade.MaterialId, 1);
        who.modData[CountPrefix + trade.Key] = (madeBefore + 1).ToString();
        who.modData[LastPrefix + trade.Key] = code;
        work.LevelNow = LevelFor(madeBefore + 1);
        work.LeveledUp = work.LevelNow > levelBefore;
        work.NewMold = MoldsAt(work.LevelNow, trade) > MoldsAt(levelBefore, trade);
        _monitor?.Log($"[Crafts] Signed {id} ({trade.Key}); made {madeBefore + 1}, level {work.LevelNow}.", LogLevel.Trace);
        return work;
    }

    // ── Book of Trades ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The book with every trade: the level reached, what the next one opens and the last pieces.</summary>
    public static void OpenBook() => Workshop.TradesBook.Open();

    // ── Trades bench ─────────────────────────────────────────────────────────────────────────────────────────

    private static void OnBenchAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo("Data/BigCraftables"))
        {
            e.Edit(asset => asset.AsDictionary<string, BigCraftableData>().Data[BenchId] = new BigCraftableData
            {
                Name = BenchId,
                DisplayName = I18n.Get("crafts.bench.name"),
                Description = I18n.Get("crafts.bench.desc"),
                Price = BenchPrice,
                Fragility = 0,
                CanBePlacedIndoors = true,
                CanBePlacedOutdoors = true,
                Texture = BenchTexture,
                SpriteIndex = 0,
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Shops"))
        {
            e.Edit(asset =>
            {
                if (asset.AsDictionary<string, ShopData>().Data.TryGetValue("Carpenter", out ShopData? shop) && shop.Items != null
                    && shop.Items.All(i => i.Id != BenchId))
                {
                    shop.Items.Add(new ShopItemData { Id = BenchId, ItemId = "(BC)" + BenchId, Price = BenchPrice });
                }
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo(BenchTexture))
        {
            e.LoadFromModFile<Texture2D>("assets/workshop/bench.png", AssetLoadPriority.Exclusive);
        }
    }

    /// <summary>Using the bench opens the choice of trades. No patch: the action button is read here.</summary>
    private static void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!ValleyBuddies.Utilities.Moment.IsFree || !ValleyBuddies.Utilities.PhoneScreen.IsAction(e.Button) || Game1.player.ActiveObject?.QualifiedItemId == "(BC)" + BenchId)
            return;

        GameLocation where = Game1.currentLocation;
        // The game's own grab tile is the player's own tile unless they stand flush against the bench:
        // the tile right in front counts too, so keyboard, gamepad and touch players need no pixel-perfect step.
        Vector2 ahead = Game1.player.Tile + Game1.player.FacingDirection switch
        {
            0 => new Vector2(0, -1),
            1 => new Vector2(1, 0),
            2 => new Vector2(0, 1),
            _ => new Vector2(-1, 0),
        };
        // a finger touches the bench or the picture of its upper half, and it is for nothing else
        Vector2[] tiles = ValleyBuddies.Utilities.PhoneScreen.IsTap(e.Button) ? new[] { e.Cursor.Tile, e.Cursor.Tile + Vector2.UnitY } : new[] { e.Cursor.GrabTile, Game1.player.GetGrabTile(), ahead };
        foreach (Vector2 tile in tiles)
        {
            if (where.Objects.TryGetValue(tile, out StardewValley.Object? thing) && thing.QualifiedItemId == "(BC)" + BenchId
                && Vector2.Distance(tile, Game1.player.Tile) <= 2.2f)
            {
                _helper?.Input.Suppress(e.Button);
                OpenBench();
                return;
            }
        }
    }

    /// <summary>The bench is the door of the workshop, where every trade has its place.</summary>
    private static void OpenBench() => Workshop.ShopRoom.Open();
}
