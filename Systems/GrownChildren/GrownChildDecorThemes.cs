using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Career-specific signature decor set (Farmer, Rancher, Fisher) using 100% SDV 1.6.15 verified vanilla IDs.
/// Gives each grown child's home personal story clues matching their vocation.
/// </summary>
public sealed record CareerSignatureSet(
    string CareerKey,
    string WallPropId,
    string WallPropFallbackId,
    string FloorPropId,
    string FloorPropFallbackId,
    string TableHeldPropId);

/// <summary>
/// Full Claude-style interior design theme palette for grown children (Valley Buddies v9.4.0+).
/// 100% verified vanilla SDV 1.6.15 Furniture &amp; Object IDs, multi-room harmonious walls/floors,
/// scaled rugs, unique coffee/tea tables, themed Single/Double beds, dressers, lamp end tables,
/// wall sconces, centrepieces, 3 distinct plants, and 3 distinct held objects (zero bare tables).
/// Strictly excludes all Decorative*Door and Trash furniture.
/// </summary>
public sealed record GrownChildDecorTheme(
    string Id,
    // Multi-room harmonious wallpaper & floor palette
    string LivingWallId,
    string LivingFloorId,
    string BedroomWallId,
    string BedroomFloorId,
    string KitchenWallId,
    string KitchenFloorId,
    // Scaled rugs & entry mat
    string LivingRugLargeId,
    string LivingRugCompactId,
    string DiningRugId,
    string DiningRugLargeId,
    string BedroomRugId,
    string EntryMatId,
    // Themed beds (Single + Double when married)
    string SingleBedId,
    string DoubleBedId,
    // Core living, dining, bedroom & study furnishings
    string CouchId,
    string ArmchairId,
    string StarterTvId,
    string BigTvId,
    string Bookcase1Id,
    string Bookcase2Id,
    string DiningTableId,
    string ChairId,
    string CoffeeTableId,
    string EndTableId,
    string LampEndTableId,
    string DresserId,
    // 3 distinct lived-in surface held objects (zero bare tables)
    string TableHeldItem1,
    string TableHeldItem2,
    string TableHeldItem3,
    // Layered warm lighting & wall accents
    string Lamp1Id,
    string Lamp2Id,
    string WallSconceId,
    string WallAccentId,
    string CentrepieceId,
    string WindowId,
    string Painting1Id,
    string Painting2Id,
    // 3 distinct plants (never repeated in corners)
    string Plant1Id,
    string Plant2Id,
    string Plant3Id,
    string FireplaceId,
    string AccentId)
{
    /// <summary>Primary living-room wallpaper ID (also fallback for single-room Sheds).</summary>
    public string WallId => LivingWallId;
    /// <summary>Primary living-room floor ID (also fallback for single-room Sheds).</summary>
    public string FloorId => LivingFloorId;
    /// <summary>Compact living-room rug ID (3x2) for Shed and tight rooms.</summary>
    public string LivingRugId => LivingRugCompactId;

    /// <summary>Returns the appropriate living-room rug scaled to room size, verified safely at runtime.</summary>
    public string ResolveLivingRugId(bool preferLarge)
    {
        string primary = preferLarge ? LivingRugLargeId : LivingRugCompactId;
        return GrownChildDecorThemes.ResolveSafeFurnitureId(primary, LivingRugCompactId, "(F)1456");
    }

    /// <summary>Returns the themed Single bed ID, validated via ItemRegistry with safe vanilla fallback.</summary>
    public string ResolveSingleBedId() =>
        GrownChildDecorThemes.ResolveSafeFurnitureId(SingleBedId, "(F)2048", "(F)2048");

    /// <summary>Returns the themed Double bed ID, validated via ItemRegistry with safe vanilla fallback.</summary>
    public string ResolveDoubleBedId() =>
        GrownChildDecorThemes.ResolveSafeFurnitureId(DoubleBedId, "(F)2052", "(F)2058");

    /// <summary>Returns the wallpaper ID for a given room role (with automatic fallback to LivingWallId).</summary>
    public string ResolveWallForRole(InteriorRoomRole role) => role switch
    {
        InteriorRoomRole.Bedroom => string.IsNullOrWhiteSpace(BedroomWallId) ? LivingWallId : BedroomWallId,
        InteriorRoomRole.Kitchen => string.IsNullOrWhiteSpace(KitchenWallId) ? LivingWallId : KitchenWallId,
        _ => LivingWallId
    };

    /// <summary>Returns the floor ID for a given room role (with automatic fallback to LivingFloorId).</summary>
    public string ResolveFloorForRole(InteriorRoomRole role) => role switch
    {
        InteriorRoomRole.Bedroom => string.IsNullOrWhiteSpace(BedroomFloorId) ? LivingFloorId : BedroomFloorId,
        InteriorRoomRole.Kitchen => string.IsNullOrWhiteSpace(KitchenFloorId) ? LivingFloorId : KitchenFloorId,
        _ => LivingFloorId
    };
}

/// <summary>
/// Single source of truth for Valley Buddies' 10 Claude-style grown child interior themes,
/// 3 vocation signature prop sets (Farmer, Rancher, Fisher), visual blacklist guard, and
/// runtime vanilla furniture validation against Stardew Valley 1.6.15 Data/Furniture.
/// </summary>
public static class GrownChildDecorThemes
{
    public const string DefaultThemeId = "rustic_wood";

    /// <summary>Exact 10 preserved ThemeIds (0 changes in i18n or save compatibility).</summary>
    public static readonly string[] AllThemeIds =
    {
        "rustic_wood",
        "botanical",
        "scholar_cozy",
        "coastal",
        "modern_farm",
        "pastel_cottage",
        "mountain_lodge",
        "artisan_tea",
        "stargazer_loft",
        "sunflower_country"
    };

    /// <summary>
    /// Absolute visual blacklist (Claude + author rule): never spawn fake interior doors or trash furniture.
    /// </summary>
    private static readonly string[] BlacklistedIdTokens =
    {
        "DecorativeDoor",
        "DecorativeRetroDoor",
        "DecorativeWizardDoor",
        "DecorativeJunimoDoor",
        "DecorativeJojaDoor",
        "Trash"
    };

    /// <summary>
    /// v9.4.1 Living-room wallpapers used before the palettes were chosen by looking at the real textures (a snowy field for
    /// the coastal theme, pizza for the scholar one...). Homes that still show exactly that wallpaper get the new palette.
    /// </summary>
    private static readonly Dictionary<string, string> LegacyLivingWallByTheme = new(StringComparer.OrdinalIgnoreCase)
    {
        ["botanical"] = "40",
        ["scholar_cozy"] = "60",
        ["coastal"] = "45",
        ["modern_farm"] = "7",
        ["pastel_cottage"] = "35",
        ["artisan_tea"] = "17",
        ["sunflower_country"] = "28"
    };

    public static bool IsLegacyLivingWall(string? themeId, string? wallId) =>
        themeId != null && wallId != null && LegacyLivingWallByTheme.TryGetValue(themeId, out string? legacy) && legacy == wallId;

    // 100% verified against Stardew Valley 1.6.15 Data/Furniture.json (645 entries) and Data/Objects.json (807 entries)
    private static readonly Dictionary<string, GrownChildDecorTheme> ThemesById = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rustic_wood"] = new GrownChildDecorTheme(
            Id: "rustic_wood",
            LivingWallId: "11", LivingFloorId: "1",
            BedroomWallId: "101", BedroomFloorId: "18",
            KitchenWallId: "96", KitchenFloorId: "9",
            LivingRugLargeId: "(F)2802",          // Large Cottage Rug (4x3)
            LivingRugCompactId: "(F)1456",        // Patchwork Rug (3x2)
            DiningRugId: "(F)1618",               // Red Cottage Rug (3x2)
            DiningRugLargeId: "(F)2798",          // Large Red Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)1742",              // Burlap Rug (2x2)
            EntryMatId: "(F)1755",                // Bamboo Mat (2x1)
            SingleBedId: "(F)2048",               // Bed (2x3)
            DoubleBedId: "(F)2052",               // Double Bed (3x3)
            CouchId: "(F)536",                    // Woodsy Couch
            ArmchairId: "(F)312",                 // Brown Armchair
            StarterTvId: "(F)1466",               // Budget TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)1283",               // Artist Bookcase
            Bookcase2Id: "(F)ShortBookcase",      // Short Bookcase
            DiningTableId: "(F)1120",             // Oak Table
            ChairId: "(F)18",                     // Country Chair
            CoffeeTableId: "(F)1216",             // Oak Tea-Table
            EndTableId: "(F)1391",                // Oak End Table
            LampEndTableId: "(F)OakLampEndTable", // Oak Lamp End Table
            DresserId: "(F)704",                  // Oak Dresser
            TableHeldItem1: "(O)395",             // Coffee
            TableHeldItem2: "(O)421",             // Sunflower
            TableHeldItem3: "(O)216",             // Bread
            Lamp1Id: "(F)1443",                   // Country Lamp
            Lamp2Id: "(F)1751",                   // Candle Lamp
            WallSconceId: "(F)2734",              // Wall Sconce
            WallAccentId: "(F)WallClock",         // Wall Clock
            CentrepieceId: "(F)1280",             // China Cabinet
            WindowId: "(F)1682",                  // Carved Window
            Painting1Id: "(F)1541",               // 'A Night On Eco-Hill'
            Painting2Id: "(F)1543",               // 'Pathways'
            Plant1Id: "(F)1376",                  // House Plant
            Plant2Id: "(F)1747",                  // S. Pine
            Plant3Id: "(F)1384",                  // House Plant
            FireplaceId: "(F)1798",               // Stove Fireplace
            AccentId: "(F)1369"),                 // Decorative Lantern

        ["botanical"] = new GrownChildDecorTheme(
            Id: "botanical",
            LivingWallId: "62", LivingFloorId: "17",
            BedroomWallId: "74", BedroomFloorId: "35",
            KitchenWallId: "96", KitchenFloorId: "9",
            LivingRugLargeId: "(F)2784",          // Large Green Rug (4x3)
            LivingRugCompactId: "(F)1623",        // Green Cottage Rug (3x2)
            DiningRugId: "(F)2488",               // Light Green Rug (3x2)
            DiningRugLargeId: "(F)2802",          // Large Cottage Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)SquareJunimoRug",   // Square Junimo Rug (2x2)
            EntryMatId: "(F)SmallJunimoMat",      // Small Junimo Mat (2x1)
            SingleBedId: "(F)2176",               // Tropical Bed (2x3)
            DoubleBedId: "(F)JunimoBed",          // Junimo Bed (3x3)
            CouchId: "(F)432",                    // Green Couch
            ArmchairId: "(F)300",                 // Green Armchair
            StarterTvId: "(F)1680",               // Floor TV
            BigTvId: "(F)2326",                   // Tropical TV
            Bookcase1Id: "(F)JunimoBookcase",     // Junimo Bookcase
            Bookcase2Id: "(F)ShortBookcase",      // Short Bookcase
            DiningTableId: "(F)JunimoTable",      // Junimo Table
            ChairId: "(F)6",                      // Birch Chair
            CoffeeTableId: "(F)1220",             // Birch Tea-Table
            EndTableId: "(F)JunimoEndTable",      // Junimo End Table
            LampEndTableId: "(F)BirchLampEndTable",
            DresserId: "(F)JunimoDresser",        // Junimo Dresser
            TableHeldItem1: "(O)614",             // Green Tea
            TableHeldItem2: "(O)591",             // Tulip
            TableHeldItem3: "(O)340",             // Honey
            Lamp1Id: "(F)JunimoLamp",             // Junimo Lamp
            Lamp2Id: "(F)1443",                   // Country Lamp
            WallSconceId: "(F)2736",              // Wall Sconce
            WallAccentId: "(F)1960",              // Indoor Hanging Basket
            CentrepieceId: "(F)1971",             // Butterfly Hutch
            WindowId: "(F)1614",                  // Basic Window
            Painting1Id: "(F)2419",               // Foliage Print
            Painting2Id: "(F)1602",               // 'Little Tree'
            Plant1Id: "(F)LeafyPlant",            // Leafy Plant
            Plant2Id: "(F)1748",                  // Bonsai Tree
            Plant3Id: "(F)TallHousePlant",        // Tall House Plant
            FireplaceId: "(F)JunimoFireplace",    // Junimo Fireplace
            AccentId: "(F)1363"),                 // Table Plant

        ["scholar_cozy"] = new GrownChildDecorTheme(
            Id: "scholar_cozy",
            LivingWallId: "104", LivingFloorId: "16",
            BedroomWallId: "103", BedroomFloorId: "1",
            KitchenWallId: "88", KitchenFloorId: "7",
            LivingRugLargeId: "(F)2794",          // Old World Rug (4x3)
            LivingRugCompactId: "(F)1461",        // Dark Rug (3x2)
            DiningRugId: "(F)1451",               // Red Rug (3x2)
            DiningRugLargeId: "(F)2798",          // Large Red Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)1777",              // Woodcut Rug (2x2)
            EntryMatId: "(F)1755",                // Bamboo Mat (2x1)
            SingleBedId: "(F)BluePinstripeBed",   // Blue Pinstripe Bed (2x3)
            DoubleBedId: "(F)2186",               // Deluxe Red Double Bed (3x3)
            CouchId: "(F)528",                    // Wizard Couch
            ArmchairId: "(F)294",                 // Red Armchair
            StarterTvId: "(F)1466",               // Budget TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)1285",               // Luxury Bookcase
            Bookcase2Id: "(F)1289",               // Dark Bookcase
            DiningTableId: "(F)1126",             // Mahogany Table
            ChairId: "(F)9",                      // Mahogany Chair
            CoffeeTableId: "(F)1222",             // Mahogany Tea-Table
            EndTableId: "(F)1397",                // Mahogany End Table
            LampEndTableId: "(F)MahoganyLampEndTable",
            DresserId: "(F)719",                  // Mahogany Dresser
            TableHeldItem1: "(O)253",             // Triple Shot Espresso
            TableHeldItem2: "(O)595",             // Fairy Rose
            TableHeldItem3: "(O)220",             // Chocolate Cake
            Lamp1Id: "(F)1449",                   // Classic Lamp
            Lamp2Id: "(F)1751",                   // Candle Lamp
            WallSconceId: "(F)2738",              // Wall Sconce
            WallAccentId: "(F)1402",              // Calendar
            CentrepieceId: "(F)UprightPiano",     // Upright Piano
            WindowId: "(F)1678",                  // Ornate Window
            Painting1Id: "(F)1676",               // World Map
            Painting2Id: "(F)1565",               // Calico Falls
            Plant1Id: "(F)1380",                  // House Plant
            Plant2Id: "(F)1748",                  // Bonsai Tree
            Plant3Id: "(F)1385",                  // House Plant
            FireplaceId: "(F)1866",               // Elegant Fireplace
            AccentId: "(F)1366"),                 // Globe

        ["coastal"] = new GrownChildDecorTheme(
            Id: "coastal",
            LivingWallId: "98", LivingFloorId: "50",
            BedroomWallId: "68", BedroomFloorId: "24",
            KitchenWallId: "102", KitchenFloorId: "9",
            LivingRugLargeId: "(F)2790",          // Icy Rug (4x3)
            LivingRugCompactId: "(F)1737",        // Nautical Rug (3x2)
            DiningRugId: "(F)1978",               // Snowy Rug (3x2)
            DiningRugLargeId: "(F)2794",          // Old World Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)1228",              // Oceanic Rug (3x2)
            EntryMatId: "(F)1755",                // Bamboo Mat (2x1)
            SingleBedId: "(F)MidnightBeachBed",   // Midnight Beach Bed (2x3)
            DoubleBedId: "(F)2502",               // Fisher Double Bed (3x3)
            CouchId: "(F)416",                    // Blue Couch
            ArmchairId: "(F)288",                 // Blue Armchair
            StarterTvId: "(F)1680",               // Floor TV
            BigTvId: "(F)2326",                   // Tropical TV
            Bookcase1Id: "(F)ShortBookcase",      // Short Bookcase
            Bookcase2Id: "(F)1283",               // Artist Bookcase
            DiningTableId: "(F)1124",             // Birch Table
            ChairId: "(F)21",                     // Breakfast Chair
            CoffeeTableId: "(F)724",              // Coffee Table
            EndTableId: "(F)1395",                // Birch End Table
            LampEndTableId: "(F)BirchLampEndTable",
            DresserId: "(F)714",                  // Birch Dresser
            TableHeldItem1: "(O)394",             // Rainbow Shell
            TableHeldItem2: "(O)593",             // Summer Spangle
            TableHeldItem3: "(O)392",             // Nautilus Shell
            Lamp1Id: "(F)1445",                   // Box Lamp
            Lamp2Id: "(F)1447",                   // Modern Lamp
            WallSconceId: "(F)2740",              // Wall Sconce
            WallAccentId: "(F)2418",              // Lifesaver
            CentrepieceId: "(F)2322",             // Small Fish Tank
            WindowId: "(F)1673",                  // Porthole
            Painting1Id: "(F)2421",               // 'Boat'
            Painting2Id: "(F)1675",               // Anchor
            Plant1Id: "(F)1294",                  // Indoor Palm
            Plant2Id: "(F)1388",                  // House Plant
            Plant3Id: "(F)1390",                  // House Plant
            FireplaceId: "(F)1794",               // Stone Fireplace
            AccentId: "(F)1367"),                 // Model Ship

        ["modern_farm"] = new GrownChildDecorTheme(
            Id: "modern_farm",
            LivingWallId: "100", LivingFloorId: "35",
            BedroomWallId: "75", BedroomFloorId: "50",
            KitchenWallId: "96", KitchenFloorId: "22",
            LivingRugLargeId: "(F)2875",          // Modern Rug (5x4)
            LivingRugCompactId: "(F)1978",        // Snowy Rug (3x2)
            DiningRugId: "(F)1618",               // Red Cottage Rug (3x2)
            DiningRugLargeId: "(F)2802",          // Large Cottage Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)1777",              // Woodcut Rug (2x2)
            EntryMatId: "(F)RetroMat",            // Retro Mat (2x1)
            SingleBedId: "(F)BluePinstripeBed",   // Blue Pinstripe Bed (2x3)
            DoubleBedId: "(F)2192",               // Modern Double Bed (3x3)
            CouchId: "(F)520",                    // Dark Couch
            ArmchairId: "(F)306",                 // Yellow Armchair
            StarterTvId: "(F)1466",               // Budget TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)1287",               // Modern Bookcase
            Bookcase2Id: "(F)ShortBookcase",      // Short Bookcase
            DiningTableId: "(F)1132",             // Modern Table
            ChairId: "(F)91",                     // Metal Chair
            CoffeeTableId: "(F)1224",             // Modern Tea-Table
            EndTableId: "(F)1399",                // Modern End Table
            LampEndTableId: "(F)WalnutLampEndTable",
            DresserId: "(F)709",                  // Walnut Dresser
            TableHeldItem1: "(O)395",             // Coffee
            TableHeldItem2: "(O)421",             // Sunflower
            TableHeldItem3: "(O)223",             // Cookie
            Lamp1Id: "(F)1447",                   // Modern Lamp
            Lamp2Id: "(F)1445",                   // Box Lamp
            WallSconceId: "(F)2748",              // Wall Sconce
            WallAccentId: "(F)WallClock",         // Wall Clock
            CentrepieceId: "(F)RadioDesk",        // Radio Desk
            WindowId: "(F)1749",                  // Metal Window
            Painting1Id: "(F)1604",               // 'Blue City'
            Painting2Id: "(F)1844",               // 'Clouds'
            Plant1Id: "(F)FancyHousePlant1",      // Fancy House Plant 1
            Plant2Id: "(F)FancyHousePlant3",      // Fancy House Plant 3
            Plant3Id: "(F)1389",                  // House Plant
            FireplaceId: "(F)1792",               // Brick Fireplace
            AccentId: "(F)1364"),                 // Decorative Bowl

        ["pastel_cottage"] = new GrownChildDecorTheme(
            Id: "pastel_cottage",
            LivingWallId: "99", LivingFloorId: "50",
            BedroomWallId: "7", BedroomFloorId: "19",
            KitchenWallId: "97", KitchenFloorId: "48",
            LivingRugLargeId: "(F)JunimoRug",     // Junimo Rug (4x3)
            LivingRugCompactId: "(F)1909",        // Fruit Salad Rug (3x2)
            DiningRugId: "(F)1623",               // Green Cottage Rug (3x2)
            DiningRugLargeId: "(F)2790",          // Icy Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)SquareJunimoRug",   // Square Junimo Rug (2x2)
            EntryMatId: "(F)SmallJunimoMat",      // Small Junimo Mat (2x1)
            SingleBedId: "(F)2048",               // Bed (2x3)
            DoubleBedId: "(F)2064",               // Strawberry Double Bed (3x3)
            CouchId: "(F)440",                    // Yellow Couch
            ArmchairId: "(F)76",                  // Pink Plush Seat
            StarterTvId: "(F)RetroTV",            // Retro TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)JunimoBookcase",     // Junimo Bookcase
            Bookcase2Id: "(F)ShortBookcase",      // Short Bookcase
            DiningTableId: "(F)1124",             // Birch Table
            ChairId: "(F)85",                     // Cute Chair
            CoffeeTableId: "(F)1146",             // Candy Table
            EndTableId: "(F)1400",                // Grandmother End Table
            LampEndTableId: "(F)BirchLampEndTable",
            DresserId: "(F)714",                  // Birch Dresser
            TableHeldItem1: "(O)221",             // Pink Cake
            TableHeldItem2: "(O)595",             // Fairy Rose
            TableHeldItem3: "(O)402",             // Sweet Pea
            Lamp1Id: "(F)1445",                   // Box Lamp
            Lamp2Id: "(F)1758",                   // Ornate Lamp
            WallSconceId: "(F)2750",              // Wall Sconce
            WallAccentId: "(F)1745",              // L. Light String
            CentrepieceId: "(F)1733",             // Junimo Plush
            WindowId: "(F)1614",                  // Basic Window
            Painting1Id: "(F)1907",               // Strawberry Decal
            Painting2Id: "(F)1567",               // Needlepoint Flower
            Plant1Id: "(F)FancyHousePlant2",      // Fancy House Plant 2
            Plant2Id: "(F)JunimoFlower",          // Junimo Flower
            Plant3Id: "(F)1378",                  // House Plant
            FireplaceId: "(F)1792",               // Brick Fireplace
            AccentId: "(F)1764"),                 // Futan Rabbit

        ["mountain_lodge"] = new GrownChildDecorTheme(
            Id: "mountain_lodge",
            LivingWallId: "19", LivingFloorId: "1",
            BedroomWallId: "63", BedroomFloorId: "16",
            KitchenWallId: "88", KitchenFloorId: "10",
            LivingRugLargeId: "(F)2798",          // Large Red Rug (4x3)
            LivingRugCompactId: "(F)1451",        // Red Rug (3x2)
            DiningRugId: "(F)1456",               // Patchwork Rug (3x2)
            DiningRugLargeId: "(F)2794",          // Old World Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)1742",              // Burlap Rug (2x2)
            EntryMatId: "(F)1755",                // Bamboo Mat (2x1)
            SingleBedId: "(F)2048",               // Bed (2x3)
            DoubleBedId: "(F)2496",               // Wild Double Bed (3x3)
            CouchId: "(F)512",                    // Brown Couch
            ArmchairId: "(F)312",                 // Brown Armchair
            StarterTvId: "(F)1466",               // Budget TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)1283",               // Artist Bookcase
            Bookcase2Id: "(F)1285",               // Luxury Bookcase
            DiningTableId: "(F)1122",             // Walnut Table
            ChairId: "(F)3",                      // Walnut Chair
            CoffeeTableId: "(F)727",              // Stone Slab
            EndTableId: "(F)1393",                // Walnut End Table
            LampEndTableId: "(F)WalnutLampEndTable",
            DresserId: "(F)709",                  // Walnut Dresser
            TableHeldItem1: "(O)395",             // Coffee
            TableHeldItem2: "(O)408",             // Hazelnut
            TableHeldItem3: "(O)244",             // Roots Platter
            Lamp1Id: "(F)1443",                   // Country Lamp
            Lamp2Id: "(F)1751",                   // Candle Lamp
            WallSconceId: "(F)2812",              // Wall Sconce
            WallAccentId: "(F)2634",              // Decorative Axe
            CentrepieceId: "(F)1671",             // Bear Statue
            WindowId: "(F)1682",                  // Carved Window
            Painting1Id: "(F)1753",               // Miner's Crest
            Painting2Id: "(F)2423",               // 'Vista'
            Plant1Id: "(F)1747",                  // S. Pine
            Plant2Id: "(F)1296",                  // Manicured Pine
            Plant3Id: "(F)1384",                  // House Plant
            FireplaceId: "(F)1794",               // Stone Fireplace
            AccentId: "(F)2814"),                 // Squirrel Figurine

        ["artisan_tea"] = new GrownChildDecorTheme(
            Id: "artisan_tea",
            LivingWallId: "55", LivingFloorId: "17",
            BedroomWallId: "54", BedroomFloorId: "52",
            KitchenWallId: "100", KitchenFloorId: "9",
            LivingRugLargeId: "(F)LargeRetroRug", // Large Retro Rug (4x3)
            LivingRugCompactId: "(F)2488",        // Light Green Rug (3x2)
            DiningRugId: "(F)RetroRug",           // Retro Rug (3x2)
            DiningRugLargeId: "(F)2794",          // Old World Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)RetroSquareRug",    // Retro Square Rug (2x2)
            EntryMatId: "(F)RetroMat",            // Retro Mat (2x1)
            SingleBedId: "(F)2176",               // Tropical Bed (2x3)
            DoubleBedId: "(F)RetroBed",           // Retro Bed (3x3)
            CouchId: "(F)RetroCouch",             // Retro Couch
            ArmchairId: "(F)73",                  // Green Plush Seat
            StarterTvId: "(F)RetroTV",            // Retro TV
            BigTvId: "(F)2326",                   // Tropical TV
            Bookcase1Id: "(F)RetroBookcase",      // Retro Bookcase
            Bookcase2Id: "(F)ShortBookcase",      // Short Bookcase
            DiningTableId: "(F)RetroTable",       // Retro Table
            ChairId: "(F)RetroChair",             // Retro Chair
            CoffeeTableId: "(F)1218",             // Walnut Tea-Table
            EndTableId: "(F)RetroEndTable",       // Retro End Table
            LampEndTableId: "(F)OakLampEndTable",
            DresserId: "(F)RetroDresser",         // Retro Dresser
            TableHeldItem1: "(O)614",             // Green Tea
            TableHeldItem2: "(O)340",             // Honey
            TableHeldItem3: "(O)232",             // Rice Pudding
            Lamp1Id: "(F)RetroLamp",              // Retro Lamp
            Lamp2Id: "(F)1443",                   // Country Lamp
            WallSconceId: "(F)2734",              // Wall Sconce
            WallAccentId: "(F)RetroBanner",       // Retro Banner
            CentrepieceId: "(F)RetroCabinet",     // Retro Cabinet
            WindowId: "(F)1678",                  // Ornate Window
            Painting1Id: "(F)1848",               // 'Three Trees'
            Painting2Id: "(F)WallClock",          // Wall Clock
            Plant1Id: "(F)1748",                  // Bonsai Tree
            Plant2Id: "(F)FancyHousePlant4",      // Fancy House Plant 4
            Plant3Id: "(F)RetroPlant",            // Retro Plant
            FireplaceId: "(F)RetroFireplace",     // Retro Fireplace
            AccentId: "(F)RetroRadio"),           // Retro Radio

        ["stargazer_loft"] = new GrownChildDecorTheme(
            Id: "stargazer_loft",
            LivingWallId: "42", LivingFloorId: "2",
            BedroomWallId: "107", BedroomFloorId: "36",
            KitchenWallId: "64", KitchenFloorId: "22",
            LivingRugLargeId: "(F)StarryMoonRug", // Starry Moon Rug (5x3)
            LivingRugCompactId: "(F)1664",        // Mystic Rug (3x2)
            DiningRugId: "(F)SwirlRug",           // Swirl Rug (3x2)
            DiningRugLargeId: "(F)2794",          // Old World Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)RuneRug",           // Rune Rug (2x2)
            EntryMatId: "(F)1755",                // Bamboo Mat (2x1)
            SingleBedId: "(F)MidnightBeachBed",   // Midnight Beach Bed (2x3)
            DoubleBedId: "(F)2058",               // Starry Double Bed (3x3)
            CouchId: "(F)528",                    // Wizard Couch
            ArmchairId: "(F)288",                 // Blue Armchair
            StarterTvId: "(F)1680",               // Floor TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)WizardBookcase",     // Wizard Bookcase
            Bookcase2Id: "(F)ShortWizardBookcase",// Short Wizard Bookcase
            DiningTableId: "(F)WizardTable",      // Wizard Table
            ChairId: "(F)131",                    // Crystal Chair
            CoffeeTableId: "(F)1138",             // Diviner Table
            EndTableId: "(F)WizardEndTable",      // Wizard End Table
            LampEndTableId: "(F)MahoganyLampEndTable",
            DresserId: "(F)WizardDresser",        // Wizard Dresser
            TableHeldItem1: "(O)395",             // Coffee
            TableHeldItem2: "(O)66",              // Amethyst
            TableHeldItem3: "(O)84",              // Frozen Tear
            Lamp1Id: "(F)WizardLamp",             // Wizard Lamp
            Lamp2Id: "(F)1449",                   // Classic Lamp
            WallSconceId: "(F)2738",              // Wall Sconce
            WallAccentId: "(F)SmallStackedElixirShelf", // Small Stacked Elixir Shelf
            CentrepieceId: "(F)WizardStudy",      // Wizard Study
            WindowId: "(F)TriangleWindow",        // Triangle Window
            Painting1Id: "(F)1914",               // Night Sky Decal #1
            Painting2Id: "(F)1846",               // '1000 Years From Now'
            Plant1Id: "(F)FancyHousePlant5",      // Fancy House Plant 5
            Plant2Id: "(F)1385",                  // House Plant
            Plant3Id: "(F)1382",                  // House Plant
            FireplaceId: "(F)WizardFireplace",    // Wizard Fireplace
            AccentId: "(F)1368"),                 // Small Crystal

        ["sunflower_country"] = new GrownChildDecorTheme(
            Id: "sunflower_country",
            LivingWallId: "52", LivingFloorId: "17",
            BedroomWallId: "71", BedroomFloorId: "35",
            KitchenWallId: "96", KitchenFloorId: "9",
            LivingRugLargeId: "(F)DesertRug",     // Desert Rug (4x3)
            LivingRugCompactId: "(F)1618",        // Red Cottage Rug (3x2)
            DiningRugId: "(F)1456",               // Patchwork Rug (3x2)
            DiningRugLargeId: "(F)2802",          // Large Cottage Rug (4x3) symmetric dining rug
            BedroomRugId: "(F)1742",              // Burlap Rug (2x2)
            EntryMatId: "(F)SmallJunimoMat",      // Small Junimo Mat (2x1)
            SingleBedId: "(F)2048",               // Bed (2x3)
            DoubleBedId: "(F)2508",               // Birch Double Bed (3x3)
            CouchId: "(F)440",                    // Yellow Couch
            ArmchairId: "(F)306",                 // Yellow Armchair
            StarterTvId: "(F)1466",               // Budget TV
            BigTvId: "(F)1468",                   // Plasma TV
            Bookcase1Id: "(F)1283",               // Artist Bookcase
            Bookcase2Id: "(F)ShortBookcase",      // Short Bookcase
            DiningTableId: "(F)1134",             // Pub Table
            ChairId: "(F)18",                     // Country Chair
            CoffeeTableId: "(F)1128",             // Sun Table
            EndTableId: "(F)1391",                // Oak End Table
            LampEndTableId: "(F)OakLampEndTable",
            DresserId: "(F)704",                  // Oak Dresser
            TableHeldItem1: "(O)421",             // Sunflower
            TableHeldItem2: "(O)340",             // Honey
            TableHeldItem3: "(O)211",             // Pancakes
            Lamp1Id: "(F)1445",                   // Box Lamp
            Lamp2Id: "(F)1443",                   // Country Lamp
            WallSconceId: "(F)2736",              // Wall Sconce
            WallAccentId: "(F)2425",              // Wall Basket
            CentrepieceId: "(F)WineTable",        // Wine Table
            WindowId: "(F)1614",                  // Basic Window
            Painting1Id: "(F)1557",               // 'Sun #44'
            Painting2Id: "(F)1550",               // 'Vanilla Villa'
            Plant1Id: "(F)1307",                  // Dried Sunflowers
            Plant2Id: "(F)1376",                  // House Plant
            Plant3Id: "(F)1383",                  // House Plant
            FireplaceId: "(F)1798",               // Stove Fireplace
            AccentId: "(F)1365")                  // Futan Bear
    };

    private static readonly Dictionary<string, CareerSignatureSet> CareerSignatures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Farmer"] = new CareerSignatureSet(
            CareerKey: "Farmer",
            WallPropId: "(F)2632",                // Decorative Pitchfork (1x3 painting)
            WallPropFallbackId: "(F)2425",        // Wall Basket (2x2 painting)
            FloorPropId: "(F)1306",               // Leah's Sculpture (1x1 decor, non-plant, unused by any theme)
            FloorPropFallbackId: "(F)1298",       // Standing Geode (1x1 decor, non-plant, unused by any theme)
            TableHeldPropId: "(O)240"),           // Farmer's Lunch

        ["Rancher"] = new CareerSignatureSet(
            CareerKey: "Rancher",
            WallPropId: "(F)CowDecal",            // Cow Decal (3x2 painting)
            WallPropFallbackId: "(F)ChickenDecal",// Chicken Decal (3x2 painting)
            FloorPropId: "(F)1305",               // Chicken Statue (1x1 decor)
            FloorPropFallbackId: "(F)1299",       // Obsidian Vase (1x1 decor, non-plant, unused by any theme)
            TableHeldPropId: "(O)424"),           // Cheese

        ["Fisher"] = new CareerSignatureSet(
            CareerKey: "Fisher",
            WallPropId: "(F)MountedTrout_Painting", // Mounted Trout (3x2 painting)
            WallPropFallbackId: "(F)HangingFish",   // Hanging Fish (1x2 painting)
            FloorPropId: "(F)2322",                 // Small Fish Tank (2x1 fishtank)
            FloorPropFallbackId: "(F)1300",         // Singing Stone (1x1 decor, non-plant, unused by any theme)
            TableHeldPropId: "(O)394")              // Rainbow Shell
    };

    public static bool HasTheme(string? themeId) =>
        !string.IsNullOrWhiteSpace(themeId) && ThemesById.ContainsKey(themeId);

    public static bool TryGetTheme(string? themeId, out GrownChildDecorTheme theme)
    {
        if (!string.IsNullOrWhiteSpace(themeId) && ThemesById.TryGetValue(themeId, out var found))
        {
            theme = found;
            return true;
        }
        theme = ThemesById[DefaultThemeId];
        return false;
    }

    public static GrownChildDecorTheme GetOrDefault(string? themeId)
    {
        return !string.IsNullOrWhiteSpace(themeId) && ThemesById.TryGetValue(themeId, out var found)
            ? found
            : ThemesById[DefaultThemeId];
    }

    public static CareerSignatureSet GetCareerSignature(GrownChildProfile? profile)
    {
        if (profile != null)
        {
            if (profile.IsFisher)
                return CareerSignatures["Fisher"];
            if (profile.IsRancher)
                return CareerSignatures["Rancher"];
        }
        return CareerSignatures["Farmer"];
    }

    public static CareerSignatureSet GetCareerSignature(string? careerPath)
    {
        if (!string.IsNullOrWhiteSpace(careerPath) && CareerSignatures.TryGetValue(careerPath.Trim(), out var found))
            return found;
        return CareerSignatures["Farmer"];
    }

    /// <summary>Returns true if <paramref name="qualifiedId"/> matches the absolute visual blacklist (fake doors / trash).</summary>
    public static bool IsBlacklistedFurnitureId(string? qualifiedId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedId))
            return true;

        for (int i = 0; i < BlacklistedIdTokens.Length; i++)
        {
            if (qualifiedId.Contains(BlacklistedIdTokens[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Runtime guard: verifies that <paramref name="qualifiedId"/> is not blacklisted and actually exists
    /// in SDV 1.6.15's <c>Data/Furniture</c> / <see cref="ItemRegistry"/> so no broken error item can ever spawn.
    /// </summary>
    public static bool IsValidVanillaFurnitureId(string? qualifiedId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedId) || IsBlacklistedFurnitureId(qualifiedId))
            return false;

        string normalized = qualifiedId.StartsWith("(F)", StringComparison.OrdinalIgnoreCase)
            ? qualifiedId
            : "(F)" + qualifiedId;
        string rawId = normalized.Substring(3);

        try
        {
            if (ItemRegistry.Exists(normalized))
                return true;

            if (Game1.content != null)
            {
                var furnData = Game1.content.Load<Dictionary<string, string>>("Data\\Furniture");
                if (furnData != null && furnData.ContainsKey(rawId))
                    return true;
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][DecorThemes] Furniture validation skipped for '{qualifiedId}': {ex.Message}", LogLevel.Trace);
        }

        return false;
    }

    /// <summary>Returns the first valid non-blacklisted furniture qualified ID among primary, secondary, and guaranteed fallback.</summary>
    public static string ResolveSafeFurnitureId(string? primaryQid, string? secondaryQid, string guaranteedFallbackQid)
    {
        if (IsValidVanillaFurnitureId(primaryQid))
            return primaryQid!;
        if (IsValidVanillaFurnitureId(secondaryQid))
            return secondaryQid!;
        return guaranteedFallbackQid;
    }

    /// <summary>Runtime guard for table held objects (<c>(O)...</c>).</summary>
    public static bool IsValidVanillaObjectId(string? qualifiedId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedId))
            return false;

        string normalized = qualifiedId.StartsWith("(O)", StringComparison.OrdinalIgnoreCase)
            ? qualifiedId
            : "(O)" + qualifiedId;
        try
        {
            return ItemRegistry.Exists(normalized);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][DecorThemes] Object validation skipped for '{qualifiedId}': {ex.Message}", LogLevel.Trace);
            return false;
        }
    }
}
