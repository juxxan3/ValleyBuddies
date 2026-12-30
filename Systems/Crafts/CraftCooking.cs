using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Objects;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// Free cooking: a kind of dish (bread, soup, pizza, cake...) plus ANY object as the ingredient, and a second one if wanted.
/// It uses the game's own flavoured objects (like jelly or wine): the dish keeps the id of its ingredient, the game writes
/// the name in every language, and the colour is read from the ingredient's own drawing, so it works with anything, from
/// the game or from another mod. The drawing is one of 1,008 designs (see <see cref="CookDesigns"/>): the kind of dish,
/// the crockery the cook picks, and a garnish that depends on the second ingredient.
/// Price and energy are worked out here, on every computer, so a dish that travels is rebuilt from a few short facts.
/// No patches: entries in Data/Objects and one texture drawn in code.
/// </summary>
public static class CraftCooking
{
    public const string TradeKey = "cook";
    public const int TypeCount = CookDesigns.TypeCount;
    public const int PlateCount = CookDesigns.PlateCount;
    private const string IdPrefix = "juxxan.valleybuddies_Dish";
    internal const string StringsName = "Strings/juxxan.valleybuddies_Cook";
    private const string MakerKey = "juxxan.valleybuddies/Cook.Maker";
    private const string ExtraKey = "juxxan.valleybuddies/Cook.Extra";
    public const string BurntId = "juxxan.valleybuddies_BurntDish";
    public const string TextureName = "Mods/juxxan.valleybuddies/Dishes";
    public const string FlourId = "(O)246";
    private const string WirePrefix = "VBK";
    private const int FlourPrice = 50;
    private const int MaxFillingPrice = 5000;

    // The sheet: two sprites per design side by side, then the burnt lump and the pot of the kitchen table
    private const int SheetColumns = 64;
    private const int BurntSprite = CookDesigns.Count * 2;
    public const int PotSprite = BurntSprite + 1;
    private const int SpriteCount = PotSprite + 2;

    private static readonly int[] TypesByLevel = { 4, 8, 13, 18, TypeCount };
    private static readonly Dictionary<string, Color> ColorCache = new();
    private static bool _colorFailureLogged;

    public static void Register(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache(asset =>
            asset.NameWithoutLocale.IsEquivalentTo(StringsName) || asset.NameWithoutLocale.IsEquivalentTo("Data/Objects"));
        helper.Events.Content.AssetsInvalidated += (_, _) => ColorCache.Clear();
    }

    // ── What a dish is ───────────────────────────────────────────────────────────────────────────────────────

    public static bool IsDish(Item? item) => item is SObject && item.ItemId.StartsWith(IdPrefix, StringComparison.Ordinal) && DesignOf(item) >= 0;

    /// <summary>The design of a dish, from 0, or -1.</summary>
    private static int DesignOf(Item item)
        => int.TryParse(item.ItemId.AsSpan(IdPrefix.Length), out int number) && number >= 1 && number <= CookDesigns.Count ? number - 1 : -1;

    /// <summary>Anything plain and worth something can go inside: a fish, a flower, a stone. Not another dish, not a flavoured or unique thing.</summary>
    public static bool CanBeFilling(Item? item)
    {
        return item != null
            && item.GetType() == typeof(SObject)
            && item is SObject obj
            && item.TypeDefinitionId == "(O)"
            && !string.IsNullOrEmpty(item.ItemId)
            && !item.ItemId.StartsWith(IdPrefix, StringComparison.Ordinal)
            && item.ItemId != BurntId
            && item.QualifiedItemId != FlourId
            && obj.Price > 0
            && !obj.IsRecipe
            && !obj.questItem.Value
            && !obj.specialItem
            && obj.canBeTrashed()
            && obj.heldObject.Value == null
            && string.IsNullOrEmpty(obj.preservedParentSheetIndex.Value)
            && CraftsModule.Registry?.TryRead(item.ItemId, out _, out _, out _) != true;
    }

    /// <summary>Kinds of dish open at a level: four to start with, all twenty-four for a master.</summary>
    public static int TypesAt(int level) => TypesByLevel[Math.Clamp(level, 1, CraftsModule.MaxLevel) - 1];

    /// <summary>The level at which a kind of dish (1..24) is learned.</summary>
    public static int LevelOfType(int type) => 1 + TypesByLevel.Count(open => type > open);

    /// <summary>The garnish a second ingredient gives: leaves for greens, slices for fruit, cream for milk and eggs...</summary>
    public static int GarnishOf(Item? extra)
    {
        if (extra == null)
            return 0;
        switch (extra.Category)
        {
            case SObject.VegetableCategory:
            case SObject.GreensCategory:
                return 1;
            case SObject.FruitsCategory:
                return 2;
            case SObject.FishCategory:
                return 3;
            case SObject.EggCategory:
            case SObject.MilkCategory:
                return 4;
            case SObject.flowersCategory:
                return 5;
            case SObject.GemCategory:
            case SObject.mineralsCategory:
            case SObject.metalResources:
                return 6;
            default:
                // Anything else still gets one, always the same for the same thing on every computer
                return 1 + extra.ItemId.Sum(c => c) % (CookDesigns.GarnishCount - 1);
        }
    }

    /// <summary>Builds a dish from its facts. Returns null if an ingredient does not exist on this computer or cannot be cooked.</summary>
    /// <param name="type">Kind of dish, 1..24.</param>
    /// <param name="plate">Crockery, 0..5.</param>
    /// <param name="extraId">A second ingredient, or empty. It adds to the name, the price and the energy, and sets the garnish.</param>
    public static SObject? Create(int type, int plate, string fillingId, string? extraId, int count, string? maker = null)
    {
        if (type < 1 || type > TypeCount || plate < 0 || plate >= PlateCount || !TryMakeFilling(fillingId, out SObject? filling))
            return null;
        SObject? extra = null;
        if (!string.IsNullOrEmpty(extraId) && (extraId == fillingId || !TryMakeFilling(extraId, out extra)))
            return null;

        int design = CookDesigns.Number(type, plate, GarnishOf(extra));
        var dish = new ColoredObject(IdPrefix + (design + 1), Math.Max(1, count), ColorOf(filling!));
        dish.preservedParentSheetIndex.Value = fillingId;
        string strings = StringsName.Replace('/', '\\');
        string format = $"[LocalizedText {strings}:Form{type} %PRESERVED_DISPLAY_NAME]";
        if (extra != null)
        {
            // Two tokens side by side: a name with spaces inside another token would be cut at the first space
            format += $"[LocalizedText {strings}:And][ItemName (O){extraId}]";
            dish.modData[ExtraKey] = extraId;
        }
        string signature = CleanMaker(maker);
        if (signature.Length > 0)
        {
            format += $" ({signature})";
            dish.modData[MakerKey] = signature;
        }
        dish.displayNameFormat = format;
        // Dishes of different makers or ingredients never merge into one stack
        dish.Name = $"{IdPrefix}{design + 1}.{fillingId}.{extraId}.{signature}";

        int inside = Math.Min(MaxFillingPrice, Math.Max(1, filling!.Price)) + (extra != null ? Math.Min(MaxFillingPrice, Math.Max(1, extra.Price)) : 0);
        dish.Price = Math.Max(60, (int)Math.Round((inside + FlourPrice) * 1.15f));
        int energy = Math.Max(0, filling.Edibility) + Math.Max(0, extra?.Edibility ?? 0);
        dish.Edibility = energy > 0 ? (int)Math.Round(energy * 1.25f) + 12 : 10;
        return dish;
    }

    private static bool TryMakeFilling(string? id, out SObject? filling)
    {
        filling = !string.IsNullOrEmpty(id) && ItemRegistry.Exists("(O)" + id) ? ItemRegistry.Create("(O)" + id, 1, 0, allowNull: true) as SObject : null;
        if (filling != null && CanBeFilling(filling))
            return true;
        filling = null;
        return false;
    }

    /// <summary>The colour a dish takes from its main ingredient: read from the ingredient's own drawing, whatever it is.</summary>
    public static Color ColorOf(Item filling)
    {
        if (ColorCache.TryGetValue(filling.QualifiedItemId, out Color known))
            return known;
        Color color = (KnownColors.TryGetValue(filling.ItemId, out Color fixedColor) ? fixedColor : ColorOfSprite(filling)) ?? TailoringMenu.GetDyeColor(filling) ?? new Color(214, 160, 96);
        ColorCache[filling.QualifiedItemId] = color;
        return color;
    }

    /// <summary>Ingredients whose drawing is mostly their jar, jug or sack: the colour of what is inside.</summary>
    private static readonly Dictionary<string, Color> KnownColors = new()
    {
        ["184"] = new Color(250, 244, 228), ["186"] = new Color(250, 244, 228),      // milk
        ["436"] = new Color(246, 240, 226), ["438"] = new Color(246, 240, 226),      // goat milk
        ["306"] = new Color(248, 238, 196), ["307"] = new Color(248, 238, 196), ["308"] = new Color(96, 70, 120),   // mayonnaise, duck, void
        ["245"] = new Color(252, 250, 244), ["246"] = new Color(244, 228, 190), ["423"] = new Color(250, 246, 232), // sugar, flour, rice
        ["247"] = new Color(232, 200, 72), ["419"] = new Color(196, 150, 96),        // oil, vinegar
        ["340"] = new Color(240, 170, 40), ["724"] = new Color(196, 110, 40),        // honey, maple syrup
        ["395"] = new Color(120, 78, 52), ["253"] = new Color(110, 70, 46),          // coffee, espresso
        ["348"] = new Color(150, 40, 92), ["350"] = new Color(240, 150, 58),         // wine, juice
        ["167"] = new Color(98, 54, 40), ["903"] = new Color(236, 194, 98),          // cola, ginger ale
        ["342"] = new Color(134, 170, 78), ["814"] = new Color(58, 48, 92),          // pickles, squid ink
        ["416"] = new Color(214, 234, 246),                                          // snow yam
    };

    /// <summary>The main colour of a drawing: the outline and the dull pixels count little, the vivid ones count most.</summary>
    private static Color? ColorOfSprite(Item item)
    {
        try
        {
            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId);
            Texture2D texture = data.GetTexture();
            Rectangle source = data.GetSourceRect();
            if (data.IsErrorItem || source.Width <= 0 || source.Height <= 0 || !texture.Bounds.Contains(source))
                return null;
            var pixels = new Color[source.Width * source.Height];
            texture.GetData(0, source, pixels, 0, pixels.Length);

            // Pixels are sorted by hue into twelve groups, plus one for greys. The heaviest group wins, so a strawberry
            // is red and not the brown that red fruit and green leaves would give if mixed.
            const int groups = 13;
            Span<long> red = stackalloc long[groups], green = stackalloc long[groups], blue = stackalloc long[groups], weightOf = stackalloc long[groups];
            foreach (Color pixel in pixels)
            {
                int high = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
                if (pixel.A < 200 || high < 110)
                    continue;
                int vivid = high - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
                int group = groups - 1;
                int weight = high >= 200 ? 10 : 5;
                if (vivid >= 36)
                {
                    float hue = high == pixel.R ? (pixel.G - pixel.B) / (float)vivid
                        : high == pixel.G ? 2f + (pixel.B - pixel.R) / (float)vivid
                        : 4f + (pixel.R - pixel.G) / (float)vivid;
                    group = (int)(((hue + 6f) % 6f) * 2f) % (groups - 1);
                    weight = (4 + vivid / 8) * (high * high) / (255 * 64) + 1;     // light, vivid pixels are the food; dark ones its outline
                }
                red[group] += pixel.R * weight;
                green[group] += pixel.G * weight;
                blue[group] += pixel.B * weight;
                weightOf[group] += weight;
            }
            int best = 0;
            for (int i = 1; i < groups; i++)
            {
                if (weightOf[i] > weightOf[best])
                    best = i;
            }
            // corn is yellow and beets are purple, however many leaves are drawn around them: the game knows when a thing is not green
            static bool IsLeaf(long red, long green, long blue) => green * 100 > red * 108 && green > blue;
            if (IsLeaf(red[best], green[best], blue[best]) && TailoringMenu.GetDyeColor(item) is { } dye && !IsLeaf(dye.R, dye.G, dye.B))
            {
                int under = -1;
                for (int i = 0; i < groups; i++)
                {
                    if (weightOf[i] > 0 && !IsLeaf(red[i], green[i], blue[i]) && (under < 0 || weightOf[i] > weightOf[under]))
                        under = i;
                }
                // a stalk or a shadow is not enough
                if (under >= 0 && weightOf[under] * 8 >= weightOf[best])
                    best = under;
            }
            long total = weightOf[best];
            if (total == 0)
                return null;

            // Food should not look like mud: lift dark results to a clear tone, keeping the hue
            float r = red[best] / (float)total, g = green[best] / (float)total, b = blue[best] / (float)total;
            float top = Math.Max(r, Math.Max(g, b));
            float lift = top < 170f ? 170f / Math.Max(1f, top) : 1f;
            return new Color((int)Math.Min(255f, r * lift), (int)Math.Min(255f, g * lift), (int)Math.Min(255f, b * lift));
        }
        catch (Exception ex)
        {
            if (!_colorFailureLogged)
            {
                _colorFailureLogged = true;
                ModEntry.ModMonitor?.Log($"[Cooking] Could not read the colour of {item.QualifiedItemId}; using the dye colour instead. {ex.Message}", LogLevel.Trace);
            }
            return null;
        }
    }

    /// <summary>What a batch gone wrong leaves behind.</summary>
    public static SObject CreateBurnt(int count) => (SObject)ItemRegistry.Create("(O)" + BurntId, Math.Max(1, count));

    /// <summary>Odds that one dish burns: one in five for a beginner, almost never for a master.</summary>
    public static double BurnChance(int level) => Math.Clamp(level, 1, CraftsModule.MaxLevel) switch { 1 => .20, 2 => .15, 3 => .10, 4 => .06, _ => .02 };

    private static string CleanMaker(string? maker)
    {
        if (string.IsNullOrWhiteSpace(maker))
            return string.Empty;
        string clean = new string(maker.Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim();
        return clean.Length > 20 ? clean[..20].Trim() : clean;
    }

    // ── Travel: a few short facts in one plain id ────────────────────────────────────────────────────────────

    private const int MaxWireLength = 40;
    private const int WireHead = 5; // kind (2 digits) + crockery (1 digit) + length of the first ingredient (2 digits)

    private static string ExtraOf(Item dish) => dish.modData.TryGetValue(ExtraKey, out string? extra) ? extra : string.Empty;

    private static bool IsPlain(string id) => id.All(c => c < 128 && char.IsLetterOrDigit(c));

    /// <summary>
    /// A dish can travel if its ingredients have plain ids (letters and digits). The whole dish then fits in one plain id:
    /// "VBK" + kind (2 digits) + crockery (1 digit) + length of the first ingredient (2 digits) + first ingredient + second, if any.
    /// </summary>
    public static bool CanTravel(Item? item)
        => IsDish(item) && item is SObject dish && dish.preservedParentSheetIndex.Value is { Length: > 0 and < 100 } filling
            && IsPlain(filling) && IsPlain(ExtraOf(dish)) && WirePrefix.Length + WireHead + filling.Length + ExtraOf(dish).Length <= MaxWireLength;

    public static string ToWireId(Item dish)
    {
        string filling = ((SObject)dish).preservedParentSheetIndex.Value ?? string.Empty;
        int design = Math.Max(0, DesignOf(dish));
        int type = design / CookDesigns.PerType + 1;
        int plate = design % CookDesigns.PerType / CookDesigns.GarnishCount;
        return $"{WirePrefix}{type:00}{plate}{filling.Length:00}{filling}{ExtraOf(dish)}";
    }

    public static bool IsWireId(string? id) => id != null && id.Length > WirePrefix.Length + WireHead && id.Length <= MaxWireLength
        && id.StartsWith(WirePrefix, StringComparison.Ordinal)
        && id.Skip(WirePrefix.Length).Take(WireHead).All(c => c >= '0' && c <= '9');

    public static SObject? FromWireId(string id, int count, string? maker = null)
    {
        if (!IsWireId(id))
            return null;
        int at = WirePrefix.Length;
        int type = (id[at] - '0') * 10 + (id[at + 1] - '0');
        int plate = id[at + 2] - '0';
        int length = (id[at + 3] - '0') * 10 + (id[at + 4] - '0');
        int start = at + WireHead;
        if (length < 1 || start + length > id.Length)
            return null;
        return Create(type, plate, id.Substring(start, length), id[(start + length)..], count, maker);
    }

    // ── Cooking at the bench ─────────────────────────────────────────────────────────────────────────────────

    public static int Made(Farmer who) => CraftsModule.MadeByKey(who, TradeKey);

    /// <summary>Opens the kitchen, where everything is done by hand.</summary>
    public static void Open() => Workshop.KitchenRoom.Open();

    /// <summary>What came out of one batch.</summary>
    public sealed class Batch
    {
        public SObject? Dish;
        public int Burnt;
        public int FlourSaved;
        public int LevelNow;
        public bool LeveledUp;
        public bool NewForm;
        /// <summary>A signature dish: the whole batch came out with the best quality.</summary>
        public bool Master => Quality == SObject.bestQuality;
        /// <summary>The quality of the whole batch, as the game counts it: 0 ordinary, 1 silver, 2 gold, 4 signature dish.</summary>
        public int Quality;
    }

    /// <summary>
    /// Works out one batch: how many dishes burn, how much flour a careful hand saves, and the level reached.
    /// It spends the flour and counts the work; the ingredients are taken by the table, which holds them.
    /// Returns null if this cannot be cooked.
    /// </summary>
    /// <param name="care">How well the hands did their work, from 0 to 1: less is burnt, and it comes out better.</param>
    public static Batch? CookBatch(Farmer who, int type, int plate, string fillingId, string? extraId, int count, float care = 0f)
    {
        count = Math.Min(count, who.Items.CountId(FlourId));
        if (count <= 0 || Create(type, plate, fillingId, extraId, 1, who.Name) == null)
            return null;

        int madeBefore = Made(who);
        int levelBefore = CraftsModule.LevelFor(madeBefore);
        var batch = new Batch();
        double burn = CraftsModule.TakeForcedLoss() ? 1 : BurnChance(levelBefore) * (1 - 0.75 * Math.Clamp(care, 0f, 1f));
        // Fine finish: a careful hand saves some flour (same odds as the other trades)
        double keep = CraftsModule.KeepMaterialChance(levelBefore);
        for (int i = 0; i < count; i++)
        {
            if (Game1.random.NextDouble() < burn)
                batch.Burnt++;
            else if (keep > 0 && Game1.random.NextDouble() < keep)
                batch.FlourSaved++;
        }

        int good = count - batch.Burnt;
        batch.Dish = good > 0 ? Create(type, plate, fillingId, extraId, good, who.Name) : null;
        // The batch comes out silver, gold or, very rarely, a signature dish: same luck and same odds as the other trades
        if (batch.Dish != null)
        {
            int rolled = CraftsModule.RollQuality(levelBefore, care);
            batch.Quality = rolled == CraftDesign.MasterQuality ? SObject.bestQuality : rolled;
            batch.Dish.Quality = batch.Quality;
            if (batch.Master)
                CraftsModule.CountMasterpiece(who, TradeKey);
        }
        if (count > batch.FlourSaved)
            who.Items.ReduceId(FlourId, count - batch.FlourSaved);
        // One batch counts as one piece of work, whatever its size: levels are earned by cooking often, not by one big pot.
        // A batch where everything burnt teaches nothing.
        if (good > 0)
            CraftsModule.SetMadeByKey(who, TradeKey, madeBefore + 1);
        batch.LevelNow = CraftsModule.LevelFor(Made(who));
        batch.LeveledUp = batch.LevelNow > levelBefore;
        batch.NewForm = TypesAt(batch.LevelNow) > TypesAt(levelBefore);
        return batch;
    }

    // ── Data and drawing ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Where a sprite of the sheet is.</summary>
    public static Rectangle SourceOf(int sprite)
        => new(sprite % SheetColumns * CookDesigns.Side, sprite / SheetColumns * CookDesigns.Side, CookDesigns.Side, CookDesigns.Side);

    /// <summary>The first of the two sprites of a design (the second is the part that takes colour).</summary>
    public static int SpriteOf(int type, int plate, int garnish) => CookDesigns.Number(type, plate, garnish) * 2;

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo("Data/Objects"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, ObjectData>().Data;
                string plain = I18n.Get("crafts.cook.plain");
                string description = I18n.Get("crafts.cook.desc");
                for (int design = 0; design < CookDesigns.Count; design++)
                {
                    data[IdPrefix + (design + 1)] = new ObjectData
                    {
                        Name = IdPrefix + (design + 1),
                        DisplayName = plain,
                        Description = description,
                        Type = "Cooking",
                        Category = SObject.CookingCategory,
                        Price = 60,
                        Edibility = 10,
                        Texture = TextureName,
                        SpriteIndex = design * 2,
                        ColorOverlayFromNextIndex = true,
                        ExcludeFromRandomSale = true,
                        ExcludeFromFishingCollection = true,
                        ExcludeFromShippingCollection = true,
                    };
                }
                data[BurntId] = new ObjectData
                {
                    Name = BurntId,
                    DisplayName = I18n.Get("crafts.cook.burnt.name"),
                    Description = I18n.Get("crafts.cook.burnt.desc"),
                    Type = "Basic",
                    Category = SObject.junkCategory,
                    Price = 1,
                    Edibility = -300,
                    Texture = TextureName,
                    SpriteIndex = BurntSprite,
                    ExcludeFromRandomSale = true,
                    ExcludeFromFishingCollection = true,
                    ExcludeFromShippingCollection = true,
                };
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo(StringsName))
        {
            // The game fills {0} with the name of the ingredient, in the language of whoever looks at the dish
            e.LoadFrom(() =>
            {
                var strings = Enumerable.Range(1, TypeCount).ToDictionary(type => $"Form{type}", type => I18n.Get($"crafts.cook.form.{type}", new { filling = "{0}" }));
                strings["And"] = I18n.Get("crafts.cook.and");
                // the labels that a grown child writes with the name of the player
                foreach (string kind in new[] { "farmer", "rancher", "fisher" })
                    strings["Label_" + kind] = I18n.Get("grown_child.scene.life.year.label." + kind, new { playerName = "{0}" });
                return strings;
            }, AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFrom(BuildSheet, AssetLoadPriority.Exclusive);
        }
    }

    /// <summary>Every design, two sprites each (the dish, and in white the part that takes the colour of the ingredient).</summary>
    private static Texture2D BuildSheet()
    {
        const int side = CookDesigns.Side;
        int width = SheetColumns * side;
        int height = (SpriteCount + SheetColumns - 1) / SheetColumns * side;
        var sheet = new Color[width * height];
        var dish = new Color[side * side];
        var filling = new Color[side * side];
        for (int design = 0; design < CookDesigns.Count; design++)
        {
            CookDesigns.Build(design, dish, filling);
            Blit(dish, design * 2);
            Blit(filling, design * 2 + 1);
        }
        Blit(CookDesigns.Burnt, BurntSprite);
        CookDesigns.BuildPot(dish, filling);
        Blit(dish, PotSprite);
        Blit(filling, PotSprite + 1);
        return CraftRegistry.ToTexture(sheet, width, height);

        void Blit(Color[] sprite, int index)
        {
            Rectangle at = SourceOf(index);
            for (int y = 0; y < side; y++)
                Array.Copy(sprite, y * side, sheet, (at.Y + y) * width + at.X, side);
        }
    }
}
