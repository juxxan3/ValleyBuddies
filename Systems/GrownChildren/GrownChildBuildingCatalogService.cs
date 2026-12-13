using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Delegates;
using StardewValley.GameData.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Registers the native Stardew Valley 1.6 Child Cottage building in Robin's Carpenter Shop
/// via pure Data/Buildings AssetRequested (0 Harmony patches, 0 external mod dependencies).
/// Uses BuildingType = null (100% vanilla StardewValley.Buildings.Building) and Maps/Shed + DecoratableLocation
/// so saves remain 100% safe and players can freely redecorate their child's cottage.
/// </summary>
public sealed class GrownChildBuildingCatalogService
{
    public static GrownChildBuildingCatalogService Instance { get; } = new();

    public const string ChildCottageBuildingId = "Juxxan.ValleyBuddies_ChildCottage";
    public const string BigChildCottageBuildingId = "Juxxan.ValleyBuddies_BigChildCottage";
    public const string GameStateQueryHasApprovedChild = "Juxxan.ValleyBuddies_HAS_APPROVED_INDEPENDENT_CHILD";
    public const string CottageFurnishedModDataKey = "Juxxan.ValleyBuddies/ChildCottageFurnished";
    public const string StarterDecorModDataKey = "Juxxan.ValleyBuddies/ChildStarterDecor";
    public const string BigCottageDecorModDataKey = "Juxxan.ValleyBuddies/BigChildCottageDecorated";

    /// <summary>
    /// Verified vanilla SDV 1.6 Cabin exterior textures (Content/Buildings/*.xnb, 80x112 tier-0 cottage SourceRect).
    /// Index 0 is the default building appearance (Log Cabin); indices 1..5 are registered as selectable BuildingSkins in Robin's menu.
    /// </summary>
    public static readonly (string SkinId, string TextureAsset, string NameI18nKey)[] VerifiedCottageSkins =
    {
        (string.Empty, "Buildings\\Log Cabin", "grown_child.cottage.skin.log"),
        ("Juxxan.ValleyBuddies_Cottage_Plank", "Buildings\\Plank Cabin", "grown_child.cottage.skin.plank"),
        ("Juxxan.ValleyBuddies_Cottage_Stone", "Buildings\\Stone Cabin", "grown_child.cottage.skin.stone"),
        ("Juxxan.ValleyBuddies_Cottage_Rustic", "Buildings\\Rustic Cabin", "grown_child.cottage.skin.rustic"),
        ("Juxxan.ValleyBuddies_Cottage_Neighbor", "Buildings\\Neighbor Cabin", "grown_child.cottage.skin.neighbor"),
        ("Juxxan.ValleyBuddies_Cottage_Beach", "Buildings\\Beach Cabin", "grown_child.cottage.skin.beach")
    };

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private bool _queryRegistered;

    private GrownChildBuildingCatalogService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void RegisterGameStateQueries()
    {
        if (_queryRegistered)
            return;

        try
        {
            GameStateQuery.Register(GameStateQueryHasApprovedChild, HandleHasApprovedIndependentChildQuery);
            _queryRegistered = true;
            _monitor?.Log($"[GrownChildren] Registered GameStateQuery '{GameStateQueryHasApprovedChild}'.", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[GrownChildren] Failed to register GameStateQuery '{GameStateQueryHasApprovedChild}': {ex.Message}", LogLevel.Warn);
        }
    }

    private static bool HandleHasApprovedIndependentChildQuery(string[] query, GameStateQueryContext context)
    {
        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return false;

        var profiles = reg.GetAllProfiles();
        int approvedWaiting = 0;
        var assignedIndoors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var profile in profiles)
        {
            if (profile == null) continue;
            if (profile.IsIndependent && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                assignedIndoors.Add(profile.AssignedCottageIndoorsName);
            else if (profile.IndependenceApproved && !profile.IsIndependent)
                approvedWaiting++;
        }

        if (approvedWaiting <= 0)
            return false;

        // Subtract unassigned Child Cottages already placed or under construction across ALL buildable outdoor maps
        int unassignedCottages = 0;
        var buildableLocs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        for (int i = 0; i < buildableLocs.Count; i++)
        {
            var loc = buildableLocs[i];
            if (loc?.buildings == null)
                continue;
            foreach (var b in loc.buildings)
            {
                if (!IsChildCottage(b))
                    continue;
                string? indoorsName = b.GetIndoorsName();
                if (string.IsNullOrWhiteSpace(indoorsName) || !assignedIndoors.Contains(indoorsName))
                    unassignedCottages++;
            }
        }

        return approvedWaiting > unassignedCottages;
    }

    public void InvalidateBuildingsCache()
    {
        try
        {
            _helper?.GameContent.InvalidateCache("Data/Buildings");
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[BuildingCatalog] Failed to invalidate Data/Buildings: {ex.Message}", LogLevel.Trace);
        }
    }

    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo("Data/Buildings"))
            return;

        e.Edit(asset =>
        {
            var dict = asset.AsDictionary<string, BuildingData>().Data;
            dict[ChildCottageBuildingId] = BuildChildCottageData(dict);
            dict[BigChildCottageBuildingId] = BuildBigChildCottageData(dict);
        });
    }

    private static BuildingData BuildChildCottageData(IDictionary<string, BuildingData> existingBuildings)
    {
        existingBuildings.TryGetValue("Cabin", out var vanillaCabin);
        existingBuildings.TryGetValue("Shed", out var vanillaShed);

        Point size = vanillaCabin != null && vanillaCabin.Size.X > 0 && vanillaCabin.Size.Y > 0
            ? vanillaCabin.Size
            : new Point(5, 3);

        // Anchor HumanDoor on the bottom front wall row (Y = Size.Y - 1, e.g. (2, 2) on 5x3) with a clean solid footprint
        // so 1 tile south of HumanDoor == (tileX + 2, tileY + 3) == Building.updateInteriorWarps() exit target,
        // strictly outside the building footprint (never inside tileY .. tileY + tilesHigh - 1).
        int doorX = vanillaCabin != null && vanillaCabin.HumanDoor.X >= 0 && vanillaCabin.HumanDoor.X < size.X
            ? vanillaCabin.HumanDoor.X
            : 2;
        Point humanDoor = new(doorX, Math.Max(0, size.Y - 1));

        Rectangle sourceRect = vanillaCabin != null && vanillaCabin.SourceRect.Width > 0 && vanillaCabin.SourceRect.Height > 0
            ? vanillaCabin.SourceRect
            : new Rectangle(0, 0, 80, 112);

        string indoorMap = !string.IsNullOrWhiteSpace(vanillaShed?.IndoorMap)
            ? vanillaShed.IndoorMap
            : "Shed";

        string indoorMapType = !string.IsNullOrWhiteSpace(vanillaShed?.IndoorMapType)
            ? vanillaShed.IndoorMapType
            : "StardewValley.Locations.DecoratableLocation";

        var skins = new List<BuildingSkin>();
        for (int i = 1; i < VerifiedCottageSkins.Length; i++)
        {
            var entry = VerifiedCottageSkins[i];
            skins.Add(new BuildingSkin
            {
                Id = entry.SkinId,
                Name = I18n.Get(entry.NameI18nKey),
                Texture = entry.TextureAsset,
                ShowAsSeparateConstructionEntry = false
            });
        }

        return new BuildingData
        {
            Name = I18n.Get("grown_child.cottage.name"),
            Description = I18n.Get("grown_child.cottage.desc"),
            Texture = VerifiedCottageSkins[0].TextureAsset,
            SourceRect = sourceRect,
            Size = size,
            HumanDoor = humanDoor,
            CollisionMap = null,
            AdditionalPlacementTiles = vanillaCabin?.AdditionalPlacementTiles,
            DrawOffset = vanillaCabin?.DrawOffset ?? Vector2.Zero,
            SortTileOffset = vanillaCabin?.SortTileOffset ?? 0f,
            BuildMenuDrawOffset = vanillaCabin?.BuildMenuDrawOffset ?? Point.Zero,
            DrawShadow = true,
            FadeWhenBehind = true,
            BuildingType = null, // Strictly vanilla StardewValley.Buildings.Building for 100% save-safety
            Builder = "Robin",
            BuildCost = 5000,
            BuildDays = 2,
            BuildCondition = GameStateQueryHasApprovedChild,
            BuildMaterials = new List<BuildingMaterial>
            {
                new() { ItemId = "(O)388", Amount = 150 },
                new() { ItemId = "(O)390", Amount = 50 }
            },
            IndoorMap = indoorMap,
            IndoorMapType = indoorMapType,
            Skins = skins
        };
    }

    /// <summary>
    /// Upgraded Child Cottage (paid from the grown child's own savings):
    /// Uses verified Tier-2 Cabin exterior SourceRect (160, 0, 80, 112) from 240x112 vanilla Cabin sheets,
    /// preserves the exact SkinId chosen by the player, and expands interior in-place to Maps/FarmHouse1 (30x12 DecoratableLocation
    /// with a real built-in vanilla Kitchen, Living Room, and private Bedroom).
    /// BuildingType = null guarantees 100% vanilla StardewValley.Buildings.Building save-safety.
    /// </summary>
    private static BuildingData BuildBigChildCottageData(IDictionary<string, BuildingData> existingBuildings)
    {
        existingBuildings.TryGetValue("Cabin", out var vanillaCabin);

        Point size = vanillaCabin != null && vanillaCabin.Size.X > 0 && vanillaCabin.Size.Y > 0
            ? vanillaCabin.Size
            : new Point(5, 3);

        // Anchor HumanDoor on the bottom front wall row (Y = Size.Y - 1, e.g. (2, 2) on 5x3) with a clean solid footprint
        // so 1 tile south of HumanDoor == (tileX + 2, tileY + 3) == Building.updateInteriorWarps() exit target,
        // strictly outside the building footprint (never inside tileY .. tileY + tilesHigh - 1).
        int doorX = vanillaCabin != null && vanillaCabin.HumanDoor.X >= 0 && vanillaCabin.HumanDoor.X < size.X
            ? vanillaCabin.HumanDoor.X
            : 2;
        Point humanDoor = new(doorX, Math.Max(0, size.Y - 1));

        // Verified across all 6 vanilla Cabin XNB textures (each 240x112 = 3 tiers of 80x112): Tier 2 sits at X=160.
        Rectangle tier2SourceRect = new(160, 0, 80, 112);

        // Verified SDV 1.6.15 Maps/FarmHouse1 (30x12): real Kitchen (Action:kitchen -> GameLocation.ActivateKitchen safe on DecoratableLocation),
        // Warp = 9 12 Farm 64 15 (auto-rewritten by Building.updateInteriorWarps), multi-room WallIDs/FloorIDs.
        const string indoorMap = "FarmHouse1";
        const string indoorMapType = "StardewValley.Locations.DecoratableLocation";

        var skins = new List<BuildingSkin>();
        for (int i = 1; i < VerifiedCottageSkins.Length; i++)
        {
            var entry = VerifiedCottageSkins[i];
            skins.Add(new BuildingSkin
            {
                Id = entry.SkinId,
                Name = I18n.Get(entry.NameI18nKey),
                Texture = entry.TextureAsset,
                ShowAsSeparateConstructionEntry = false
            });
        }

        return new BuildingData
        {
            Name = I18n.Get("grown_child.big_cottage.name"),
            Description = I18n.Get("grown_child.big_cottage.desc"),
            Texture = VerifiedCottageSkins[0].TextureAsset,
            SourceRect = tier2SourceRect,
            Size = size,
            HumanDoor = humanDoor,
            CollisionMap = null,
            AdditionalPlacementTiles = vanillaCabin?.AdditionalPlacementTiles,
            DrawOffset = vanillaCabin?.DrawOffset ?? Vector2.Zero,
            SortTileOffset = vanillaCabin?.SortTileOffset ?? 0f,
            BuildMenuDrawOffset = vanillaCabin?.BuildMenuDrawOffset ?? Point.Zero,
            DrawShadow = true,
            FadeWhenBehind = true,
            BuildingType = null, // Strictly vanilla StardewValley.Buildings.Building
            BuildingToUpgrade = ChildCottageBuildingId,
            Builder = "Robin",
            BuildCost = 0,
            BuildDays = 2,
            BuildCondition = "FALSE", // Triggered exclusively when the child pays from their own SavingsGold
            IndoorMap = indoorMap,
            IndoorMapType = indoorMapType,
            Skins = skins
        };
    }

    public static bool IsChildCottage(Building? building)
    {
        if (building == null)
            return false;
        string bt = building.buildingType.Value ?? string.Empty;
        return string.Equals(bt, ChildCottageBuildingId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(bt, BigChildCottageBuildingId, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBigChildCottage(Building? building)
    {
        return building != null
            && string.Equals(building.buildingType.Value, BigChildCottageBuildingId, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFarmHouse1Layout(GameLocation? loc)
    {
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;
        int w = loc.map.Layers[0].LayerWidth;
        int h = loc.map.Layers[0].LayerHeight;
        return w >= 26 && h <= 14;
    }

    /// <summary>
    /// v8.7.0 No-op: GrownChildHomeDecorService is now the single interior architect for Big Cottage (FarmHouse1).
    /// Preserves method signature for save &amp; caller compatibility.
    /// </summary>
    public static bool EnsureBigCottageExtraDecor(Building? building)
    {
        if (!Context.IsMainPlayer)
            return false;
        if (building?.GetIndoors() is DecoratableLocation decor && !decor.modData.ContainsKey(BigCottageDecorModDataKey))
        {
            decor.modData[BigCottageDecorModDataKey] = "true";
        }
        return false;
    }

    /// <summary>
    /// v8.4.0 Furnishes a newly completed Starter Child Cottage (Maps/Shed) with 6 cozy vanilla starter pieces
    /// tagged with StarterDecorModDataKey (Single Bed, 1 single bedside End Table, centered Living Rug, north Window,
    /// corner Plant, and reading Chair), preserving player-placed furniture and IslandFarmHouse 100%.
    /// </summary>
    public static bool EnsureCottageStarterFurniture(Building? building)
    {
        if (building == null || !Context.IsMainPlayer)
            return false;

        GameLocation? indoors = building.GetIndoors();
        if (indoors is not DecoratableLocation decor)
            return false;
        if (string.Equals(decor.NameOrUniqueName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase))
            return false;

        if (decor.furniture.Count > 0 || decor.modData.ContainsKey(CottageFurnishedModDataKey))
            return false;

        int mapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : 13;
        int mapH = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerHeight : 14;

        if (IsFarmHouse1Layout(decor))
        {
            // Direct FarmHouse1 layout (bedroom wing x:20..28, y:4..10)
            TryAddStarterFurniture(decor, "(F)1742", new Vector2(24, 7), insertAtZero: true); // Small bedside rug
            TryAddStarterFurniture(decor, "(F)2048", new Vector2(24, 4));                     // Single Bed in Bedroom
            TryAddStarterFurniture(decor, "(F)1391", new Vector2(22, 4));                     // Single Oak End Table beside bed
            TryAddStarterFurniture(decor, "(F)1616", new Vector2(24, 1));                     // Centered bedroom window
            TryAddStarterFurniture(decor, "(F)1376", new Vector2(7, 10));                     // Entry corner plant
        }
        else
        {
            // Maps/Shed (13x14): passable floor x:1..11, y:4..11; exit corridor x:5..7, y:8..11
            int maxX = Math.Clamp(mapW - 2, 7, 11);
            int bedX = Math.Clamp(maxX - 1, 8, 10);

            // 1. Living-zone rug centered at (2,6) placed first so furniture renders cleanly above it
            TryAddStarterFurniture(decor, "(F)1742", new Vector2(2, 6), insertAtZero: true);
            // 2. Single Bed (BedType.Single — NEVER Double) in top-right bedroom corner (10,4)
            TryAddStarterFurniture(decor, "(F)2048", new Vector2(bedX, 4));
            // 3. Single bedside Oak End Table at (9,4) immediately left of bed (never 2 tables!)
            TryAddStarterFurniture(decor, "(F)1391", new Vector2(Math.Max(7, bedX - 1), 4));
            // 4. North wall window at (7,1), leaving (2,1) and (10,1) open for paintings
            if (mapH >= 8)
            {
                TryAddStarterFurniture(decor, "(F)1616", new Vector2(Math.Clamp(7, 4, maxX - 2), 1));
            }
            // 5. Cozy corner houseplant at (1,9), clear of living area and exit corridor (x:5..7, y:8..11)
            TryAddStarterFurniture(decor, "(F)1376", new Vector2(1, Math.Clamp(mapH - 5, 7, 9)));
            // 6. Small wooden reading chair at (10,8) facing south/center, clear of bed and exit corridor
            TryAddStarterFurniture(decor, "(F)18", new Vector2(bedX, 8));
        }

        decor.modData[CottageFurnishedModDataKey] = "true";
        return true;
    }

    internal static Furniture? TryAddStarterFurniture(DecoratableLocation loc, string qualifiedId, Vector2 tile, bool insertAtZero = false)
    {
        try
        {
            Item? created = ItemRegistry.Create(qualifiedId, allowNull: true);
            if (created is not Furniture furniture)
                return null;

            int fW = Math.Max(64, furniture.boundingBox.Width);
            int fH = Math.Max(64, furniture.boundingBox.Height);
            furniture.TileLocation = tile;
            furniture.boundingBox.Value = new Rectangle((int)tile.X * 64, (int)tile.Y * 64, fW, fH);
            furniture.updateDrawPosition();
            furniture.modData[StarterDecorModDataKey] = "true";

            if (insertAtZero)
                loc.furniture.Insert(0, furniture);
            else
                loc.furniture.Add(furniture);

            return furniture;
        }
        catch (Exception ex) { GrownChildDiag.Ignored("BuildingCatalog", ex); return null; }
    }
}
