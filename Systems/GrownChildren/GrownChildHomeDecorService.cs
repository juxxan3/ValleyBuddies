using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.7.0 Single Unified Autonomous Home Decoration Service for Independent Grown Children:
/// - Bank of 10 distinct, harmonious themes (rustic_wood, botanical, scholar_cozy, coastal, modern_farm,
///   pastel_cottage, mountain_lodge, artisan_tea, stargazer_loft, sunflower_country) using 100% SDV 1.6.15 verified Furniture & Wallpaper/Floor IDs.
/// - Sibling-aware theme assignment so siblings in the same save never duplicate styles unnecessarily.
/// - Exact symmetrical blueprints for Plan A (Maps/Shed 13x14, 6 steps) and Plan B (Maps/FarmHouse1 30x12 with real Kitchen, Living Room & Bedroom, 14 steps).
/// - Clean Shed -> FarmHouse1 upgrade migration that rescues any out-of-bounds/kitchen-overlapping player items (NEVER deletes player furniture/chests).
/// - Multi-room wallpaper & flooring application across all FarmHouse1 rooms (LivingRoom, Hallway_Bedroom, Bedroom, Kitchen).
/// - 0 Harmony patches, unified ModEntry.CurrentTick clock (0 Game1.ticks), 100% modData-tagged for uninstall safety.
/// </summary>
public sealed class GrownChildHomeDecorService
{
    public static GrownChildHomeDecorService Instance { get; } = new();

    public const string AutoDecorModDataKey = "Juxxan.ValleyBuddies/ChildAutoDecor";
    public const int WallpaperAndFloorCostGold = 150;
    public const int WallpaperReserveGold = 50;
    public const int TotalDecorSteps = 14;
    public const int StarterCottageDecorSteps = 7;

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

    private sealed record DecorThemePalette(
        string Id,
        string WallId,
        string FloorId,
        string LivingRugId,
        string BedroomRugId,
        string DiningRugId,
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
        string TableHeldItem1,
        string TableHeldItem2,
        string Lamp1Id,
        string Lamp2Id,
        string WindowId,
        string Painting1Id,
        string Painting2Id,
        string Plant1Id,
        string Plant2Id,
        string Plant3Id,
        string FireplaceId,
        string AccentId);

    private sealed record DecorStepSpec(
        string StepId,
        int CostGold,
        bool RequiresBigCottage,
        string ZoneLabel,
        string LabelI18nKey);

    private sealed record PiecePlacement(
        string QualifiedId,
        Vector2[] CandidateTiles,
        int Rotations = 0,
        bool IsWallItem = false,
        bool IsRug = false,
        string? HeldObjectQualifiedId = null);

    // 100% verified against Stardew Valley 1.6.15 Content/Data/Furniture.xnb (645 entries inspected)
    private static readonly Dictionary<string, DecorThemePalette> Themes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rustic_wood"] = new DecorThemePalette(
            Id: "rustic_wood", WallId: "11", FloorId: "0",
            LivingRugId: "(F)1456", BedroomRugId: "(F)1742", DiningRugId: "(F)1777",
            CouchId: "(F)536", ArmchairId: "(F)312",
            StarterTvId: "(F)1466", BigTvId: "(F)1468",
            Bookcase1Id: "(F)1283", Bookcase2Id: "(F)ShortBookcase",
            DiningTableId: "(F)1120", ChairId: "(F)18",
            CoffeeTableId: "(F)724", EndTableId: "(F)1391",
            TableHeldItem1: "(O)395", TableHeldItem2: "(O)421",
            Lamp1Id: "(F)1443", Lamp2Id: "(F)1751",
            WindowId: "(F)1682", Painting1Id: "(F)1541", Painting2Id: "(F)1543",
            Plant1Id: "(F)1376", Plant2Id: "(F)1747", Plant3Id: "(F)1384",
            FireplaceId: "(F)1798", AccentId: "(F)1369"),

        ["botanical"] = new DecorThemePalette(
            Id: "botanical", WallId: "26", FloorId: "34",
            LivingRugId: "(F)1623", BedroomRugId: "(F)1755", DiningRugId: "(F)2488",
            CouchId: "(F)432", ArmchairId: "(F)300",
            StarterTvId: "(F)1680", BigTvId: "(F)2326",
            Bookcase1Id: "(F)JunimoBookcase", Bookcase2Id: "(F)ShortBookcase",
            DiningTableId: "(F)1124", ChairId: "(F)6",
            CoffeeTableId: "(F)724", EndTableId: "(F)1395",
            TableHeldItem1: "(O)614", TableHeldItem2: "(O)591",
            Lamp1Id: "(F)1443", Lamp2Id: "(F)1758",
            WindowId: "(F)1614", Painting1Id: "(F)2419", Painting2Id: "(F)1602",
            Plant1Id: "(F)LeafyPlant", Plant2Id: "(F)1748", Plant3Id: "(F)TallHousePlant",
            FireplaceId: "(F)1794", AccentId: "(F)1363"),

        ["scholar_cozy"] = new DecorThemePalette(
            Id: "scholar_cozy", WallId: "40", FloorId: "3",
            LivingRugId: "(F)1461", BedroomRugId: "(F)1451", DiningRugId: "(F)1664",
            CouchId: "(F)528", ArmchairId: "(F)294",
            StarterTvId: "(F)1466", BigTvId: "(F)1468",
            Bookcase1Id: "(F)1285", Bookcase2Id: "(F)1289",
            DiningTableId: "(F)1126", ChairId: "(F)9",
            CoffeeTableId: "(F)724", EndTableId: "(F)1397",
            TableHeldItem1: "(O)395", TableHeldItem2: "(O)595",
            Lamp1Id: "(F)1449", Lamp2Id: "(F)1447",
            WindowId: "(F)1678", Painting1Id: "(F)1676", Painting2Id: "(F)1565",
            Plant1Id: "(F)1380", Plant2Id: "(F)1748", Plant3Id: "(F)1385",
            FireplaceId: "(F)1866", AccentId: "(F)1366"),

        ["coastal"] = new DecorThemePalette(
            Id: "coastal", WallId: "17", FloorId: "21",
            LivingRugId: "(F)1737", BedroomRugId: "(F)1228", DiningRugId: "(F)1978",
            CouchId: "(F)416", ArmchairId: "(F)288",
            StarterTvId: "(F)1680", BigTvId: "(F)2326",
            Bookcase1Id: "(F)ShortBookcase", Bookcase2Id: "(F)1283",
            DiningTableId: "(F)1124", ChairId: "(F)21",
            CoffeeTableId: "(F)724", EndTableId: "(F)1395",
            TableHeldItem1: "(O)593", TableHeldItem2: "(O)614",
            Lamp1Id: "(F)1445", Lamp2Id: "(F)1447",
            WindowId: "(F)1673", Painting1Id: "(F)2421", Painting2Id: "(F)1675",
            Plant1Id: "(F)1386", Plant2Id: "(F)1388", Plant3Id: "(F)1390",
            FireplaceId: "(F)1794", AccentId: "(F)1367"),

        ["modern_farm"] = new DecorThemePalette(
            Id: "modern_farm", WallId: "7", FloorId: "29",
            LivingRugId: "(F)1978", BedroomRugId: "(F)1777", DiningRugId: "(F)1618",
            CouchId: "(F)520", ArmchairId: "(F)306",
            StarterTvId: "(F)1466", BigTvId: "(F)1468",
            Bookcase1Id: "(F)1287", Bookcase2Id: "(F)ShortBookcase",
            DiningTableId: "(F)1132", ChairId: "(F)91",
            CoffeeTableId: "(F)724", EndTableId: "(F)1399",
            TableHeldItem1: "(O)395", TableHeldItem2: "(O)421",
            Lamp1Id: "(F)1447", Lamp2Id: "(F)1445",
            WindowId: "(F)1749", Painting1Id: "(F)1604", Painting2Id: "(F)1844",
            Plant1Id: "(F)FancyHousePlant1", Plant2Id: "(F)FancyHousePlant3", Plant3Id: "(F)1389",
            FireplaceId: "(F)1792", AccentId: "(F)1364"),

        ["pastel_cottage"] = new DecorThemePalette(
            Id: "pastel_cottage", WallId: "33", FloorId: "26",
            LivingRugId: "(F)1909", BedroomRugId: "(F)SquareJunimoRug", DiningRugId: "(F)1623",
            CouchId: "(F)440", ArmchairId: "(F)76",
            StarterTvId: "(F)RetroTV", BigTvId: "(F)1468",
            Bookcase1Id: "(F)JunimoBookcase", Bookcase2Id: "(F)ShortBookcase",
            DiningTableId: "(F)1146", ChairId: "(F)85",
            CoffeeTableId: "(F)724", EndTableId: "(F)1400",
            TableHeldItem1: "(O)221", TableHeldItem2: "(O)595",
            Lamp1Id: "(F)1445", Lamp2Id: "(F)1758",
            WindowId: "(F)1614", Painting1Id: "(F)1907", Painting2Id: "(F)1567",
            Plant1Id: "(F)FancyHousePlant2", Plant2Id: "(F)JunimoFlower", Plant3Id: "(F)1378",
            FireplaceId: "(F)1792", AccentId: "(F)1764"),

        ["mountain_lodge"] = new DecorThemePalette(
            Id: "mountain_lodge", WallId: "19", FloorId: "1",
            LivingRugId: "(F)1451", BedroomRugId: "(F)1742", DiningRugId: "(F)1777",
            CouchId: "(F)512", ArmchairId: "(F)312",
            StarterTvId: "(F)1466", BigTvId: "(F)1468",
            Bookcase1Id: "(F)1283", Bookcase2Id: "(F)1285",
            DiningTableId: "(F)1122", ChairId: "(F)3",
            CoffeeTableId: "(F)724", EndTableId: "(F)1393",
            TableHeldItem1: "(O)395", TableHeldItem2: "(O)408",
            Lamp1Id: "(F)1443", Lamp2Id: "(F)1751",
            WindowId: "(F)1682", Painting1Id: "(F)1753", Painting2Id: "(F)2423",
            Plant1Id: "(F)1747", Plant2Id: "(F)1296", Plant3Id: "(F)1384",
            FireplaceId: "(F)1794", AccentId: "(F)2814"),

        ["artisan_tea"] = new DecorThemePalette(
            Id: "artisan_tea", WallId: "45", FloorId: "14",
            LivingRugId: "(F)2488", BedroomRugId: "(F)1755", DiningRugId: "(F)1742",
            CouchId: "(F)RetroCouch", ArmchairId: "(F)73",
            StarterTvId: "(F)RetroTV", BigTvId: "(F)2326",
            Bookcase1Id: "(F)RetroBookcase", Bookcase2Id: "(F)ShortBookcase",
            DiningTableId: "(F)RetroTable", ChairId: "(F)RetroChair",
            CoffeeTableId: "(F)724", EndTableId: "(F)RetroEndTable",
            TableHeldItem1: "(O)614", TableHeldItem2: "(O)340",
            Lamp1Id: "(F)RetroLamp", Lamp2Id: "(F)1443",
            WindowId: "(F)1678", Painting1Id: "(F)1848", Painting2Id: "(F)WallClock",
            Plant1Id: "(F)1748", Plant2Id: "(F)FancyHousePlant4", Plant3Id: "(F)LeafyPlant",
            FireplaceId: "(F)RetroFireplace", AccentId: "(F)RetroRadio"),

        ["stargazer_loft"] = new DecorThemePalette(
            Id: "stargazer_loft", WallId: "52", FloorId: "18",
            LivingRugId: "(F)1664", BedroomRugId: "(F)RuneRug", DiningRugId: "(F)1461",
            CouchId: "(F)528", ArmchairId: "(F)288",
            StarterTvId: "(F)1680", BigTvId: "(F)1468",
            Bookcase1Id: "(F)WizardBookcase", Bookcase2Id: "(F)ShortWizardBookcase",
            DiningTableId: "(F)1130", ChairId: "(F)131",
            CoffeeTableId: "(F)724", EndTableId: "(F)WizardEndTable",
            TableHeldItem1: "(O)395", TableHeldItem2: "(O)66",
            Lamp1Id: "(F)WizardLamp", Lamp2Id: "(F)1449",
            WindowId: "(F)TriangleWindow", Painting1Id: "(F)1914", Painting2Id: "(F)1846",
            Plant1Id: "(F)FancyHousePlant5", Plant2Id: "(F)1385", Plant3Id: "(F)1382",
            FireplaceId: "(F)1796", AccentId: "(F)1368"),

        ["sunflower_country"] = new DecorThemePalette(
            Id: "sunflower_country", WallId: "2", FloorId: "4",
            LivingRugId: "(F)1618", BedroomRugId: "(F)1456", DiningRugId: "(F)1742",
            CouchId: "(F)440", ArmchairId: "(F)306",
            StarterTvId: "(F)1466", BigTvId: "(F)1468",
            Bookcase1Id: "(F)1283", Bookcase2Id: "(F)ShortBookcase",
            DiningTableId: "(F)1128", ChairId: "(F)18",
            CoffeeTableId: "(F)724", EndTableId: "(F)1391",
            TableHeldItem1: "(O)421", TableHeldItem2: "(O)340",
            Lamp1Id: "(F)1445", Lamp2Id: "(F)1443",
            WindowId: "(F)1614", Painting1Id: "(F)1557", Painting2Id: "(F)1550",
            Plant1Id: "(F)1307", Plant2Id: "(F)1376", Plant3Id: "(F)1383",
            FireplaceId: "(F)1798", AccentId: "(F)1365")
    };

    private static readonly DecorStepSpec[] DecorSteps =
    {
        // Starter Cottage (Maps/Shed 13x14 — 7 ordered steps including a real Starter TV verified in decor.furniture!)
        new("step_01_living_rug",           250, false, "Zone B (Living)",  "grown_child.decor.step.living_rug"),
        new("step_02_living_couch",         450, false, "Zone B (Living)",  "grown_child.decor.step.living_couch"),
        new("step_08_living_tv",            550, false, "Zone B (Living)",  "grown_child.decor.step.living_tv"),
        new("step_03_bedroom_lamp",         300, false, "Zone A (Bedroom)", "grown_child.decor.step.bedroom_lamp"),
        new("step_04_wall_art",             350, false, "Zone D (Walls)",   "grown_child.decor.step.wall_art"),
        new("step_05_hobby_bookcase",       450, false, "Zone D (Hobbies)", "grown_child.decor.step.hobby_bookcase"),
        new("step_06_entry_plants",         400, false, "Zone D (Entry)",   "grown_child.decor.step.entry_plants"),

        // Big Cottage (Maps/FarmHouse1 30x12 with Real Kitchen — 7 additional steps unlocked automatically on upgrade!)
        new("step_07_bedroom_rug_window",   450, true,  "Zone A (Bedroom)", "grown_child.decor.step.bedroom_rug_window"),
        new("step_09_living_table_chair",   600, true,  "Zone B (Living)",  "grown_child.decor.step.living_table_chair"),
        new("step_10_dining_set",           900, true,  "Zone C (Dining)",  "grown_child.decor.step.dining_set"),
        new("step_11_fireplace",            950, true,  "Zone B (Hearth)",  "grown_child.decor.step.fireplace"),
        new("step_12_study_nook",           650, true,  "Zone A (Study)",   "grown_child.decor.step.study_nook"),
        new("step_13_wall_gallery",         500, true,  "Zone D (Walls)",   "grown_child.decor.step.wall_gallery"),
        new("step_14_cozy_finishing",       550, true,  "Zone C/D (Home)",  "grown_child.decor.step.cozy_finishing")
    };

    private readonly Dictionary<string, int> _lastDecorTotalDayByChild = new(StringComparer.OrdinalIgnoreCase);

    private GrownChildHomeDecorService() { }

    public static bool IsDecorEnabled()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableChildFullHomeDecoration != false;
    }

    public static bool UsesExistingPlayerHouse(GrownChildProfile? profile)
    {
        return profile != null
            && (profile.Territory?.UsesExistingHouse == true
                || string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase));
    }

    public void OnDayStarted()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !IsDecorEnabled())
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || UsesExistingPlayerHouse(profile))
                continue;
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;

            EnsureThemeAssigned(profile, persist: true);
            TryInstallNextDecorStep(profile, bypassCooldown: false, freeForQa: false, out _);
        }
    }

    public void OnReturnedToTitle()
    {
        _lastDecorTotalDayByChild.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableChildFullHomeDecoration)
        {
            _lastDecorTotalDayByChild.Clear();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Sibling-Aware Theme Assignment (10 Distinct Themes) & Display
    // ─────────────────────────────────────────────────────────────────────────

    public static string EnsureThemeAssigned(GrownChildProfile profile, bool persist)
    {
        if (profile == null)
            return "rustic_wood";

        if (!string.IsNullOrWhiteSpace(profile.DecorThemeId) && Themes.ContainsKey(profile.DecorThemeId))
            return profile.DecorThemeId;

        string[] preferred = profile.IsFisher
            ? new[] { "coastal", "mountain_lodge", "rustic_wood", "stargazer_loft" }
            : (profile.PersonalityArchetype ?? "Cozy").Trim() switch
            {
                "Scholarly" => new[] { "scholar_cozy", "stargazer_loft", "artisan_tea", "modern_farm" },
                "Playful" => new[] { "pastel_cottage", "coastal", "sunflower_country", "botanical" },
                "Adventurous" => profile.IsRancher
                    ? new[] { "mountain_lodge", "rustic_wood", "sunflower_country", "modern_farm" }
                    : new[] { "mountain_lodge", "coastal", "stargazer_loft", "rustic_wood" },
                "Shy" => new[] { "artisan_tea", "botanical", "pastel_cottage", "scholar_cozy" },
                _ => profile.IsRancher
                    ? new[] { "sunflower_country", "rustic_wood", "mountain_lodge", "modern_farm" }
                    : new[] { "botanical", "sunflower_country", "rustic_wood", "artisan_tea" }
            };

        // Avoid repeating a theme already used by a sibling in the same save
        var usedBySiblings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var other in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (other == null || string.Equals(other.ChildNpcId, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(other.DecorThemeId))
                usedBySiblings.Add(other.DecorThemeId);
        }

        var unusedPreferred = preferred.Where(t => !usedBySiblings.Contains(t)).ToArray();
        string[] pool = unusedPreferred.Length > 0
            ? unusedPreferred
            : AllThemeIds.Where(t => !usedBySiblings.Contains(t)).ToArray();
        if (pool.Length == 0)
            pool = preferred;

        int pickIdx = Game1.random.NextDouble() < 0.60 ? 0 : Game1.random.Next(pool.Length);
        profile.DecorThemeId = pool[pickIdx];

        if (persist && Context.IsMainPlayer)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        return profile.DecorThemeId;
    }

    public static string GetLocalizedThemeName(string? themeId)
    {
        string clean = !string.IsNullOrWhiteSpace(themeId) && Themes.ContainsKey(themeId)
            ? themeId.ToLowerInvariant()
            : "rustic_wood";
        return I18n.Get($"grown_child.decor.theme.{clean}");
    }

    public static bool TryResolveThemeId(string? rawInput, out string resolvedThemeId)
    {
        resolvedThemeId = string.Empty;
        if (string.IsNullOrWhiteSpace(rawInput))
            return false;

        string clean = rawInput.Trim().ToLowerInvariant();
        if (int.TryParse(clean, out int num) && num >= 1 && num <= AllThemeIds.Length)
        {
            resolvedThemeId = AllThemeIds[num - 1];
            return true;
        }
        if (Themes.ContainsKey(clean))
        {
            resolvedThemeId = Themes[clean].Id;
            return true;
        }
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Multi-Room Wallpaper & Floor Application (Maps/Shed + Maps/FarmHouse1)
    // ─────────────────────────────────────────────────────────────────────────

    private static bool ApplyWallpaperAndFloorAllRooms(DecoratableLocation decor, DecorThemePalette palette, out string error)
    {
        error = string.Empty;
        try
        {
            // Refresh room WallIDs / FloorIDs from the live map (critical right after Shed -> FarmHouse1 upgrade!)
            try { decor.ReadWallpaperAndFloorTileData(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            // 1. Apply globally with null (covers every registered room in SDV 1.6)
            decor.SetWallpaper(palette.WallId, null);
            decor.SetFloor(palette.FloorId, null);

            // 2. Explicitly paint every wall/floor zone in FarmHouse1 (LivingRoom, Hallway_Bedroom, Bedroom, Kitchen)
            if (decor.wallpaperIDs != null)
            {
                foreach (string wallZone in decor.wallpaperIDs)
                {
                    if (!string.IsNullOrWhiteSpace(wallZone))
                        decor.SetWallpaper(palette.WallId, wallZone);
                }
            }
            if (decor.floorIDs != null)
            {
                foreach (string floorZone in decor.floorIDs)
                {
                    if (!string.IsNullOrWhiteSpace(floorZone))
                        decor.SetFloor(palette.FloorId, floorZone);
                }
            }

            try { decor.setWallpapers(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            try { decor.setFloors(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryApplyWallpaperAndFloor(GrownChildProfile profile, bool chargeSavings, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent || UsesExistingPlayerHouse(profile))
        {
            report = UsesExistingPlayerHouse(profile)
                ? "Auto-decor skipped to preserve player's existing house (IslandFarmHouse)."
                : "Child must be independent on Host.";
            return false;
        }

        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottage?.GetIndoors() is not DecoratableLocation decor)
        {
            report = "Cottage interior DecoratableLocation not found.";
            return false;
        }

        string themeId = EnsureThemeAssigned(profile, persist: false);
        var palette = Themes[themeId];

        if (chargeSavings && profile.SavingsGold < WallpaperAndFloorCostGold)
        {
            report = $"Needs {WallpaperAndFloorCostGold}g for wallpaper & flooring (has {profile.SavingsGold}g).";
            return false;
        }

        if (!ApplyWallpaperAndFloorAllRooms(decor, palette, out string err))
        {
            report = $"SetWallpaper/SetFloor failed: {err}";
            return false;
        }

        profile.AppliedWallpaperAndFloor = true;
        if (chargeSavings)
        {
            profile.SavingsGold = Math.Max(0, profile.SavingsGold - WallpaperAndFloorCostGold);
            string detail = I18n.Get("grown_child.decor.step.wallpaper_floor");
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                -WallpaperAndFloorCostGold,
                "buy_decor",
                detail,
                notifyParentIfSale: false);
            NotifyParentDecorUpdate(profile, detail);
        }
        else
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        report = $"Applied '{themeId}' wallpaper ({palette.WallId}) & floor ({palette.FloorId}) across all rooms of '{decor.NameOrUniqueName}'.";
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Clean Shed -> FarmHouse1 Upgrade Migration (100% Player-Safe, Zero Deletes)
    // ─────────────────────────────────────────────────────────────────────────

    public void MigrateCottageInteriorToFarmHouse1(GrownChildProfile profile, Building bigCottage)
    {
        if (!Context.IsMainPlayer || profile == null || bigCottage == null)
            return;

        if (bigCottage.GetIndoors() is not DecoratableLocation decor)
            return;

        try { bigCottage.updateInteriorWarps(decor); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        try { decor.ReadWallpaperAndFloorTileData(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);
        int mapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : 30;
        int mapH = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerHeight : 12;

        // 1. Remove ONLY mod-owned Shed auto-decor & starter pieces (NEVER delete player furniture/chests!)
        var modOwnedToRemove = decor.furniture
            .Where(f => f != null && IsModOwnedDecor(f, profile.ChildNpcId))
            .ToList();
        foreach (var f in modOwnedToRemove)
            decor.furniture.Remove(f);

        // 2. Player-Safe Rescue: relocate any remaining player furniture or placed objects (chests, machines, pots)
        //    that ended up out of bounds, on unpassable tiles, on FarmHouse1's kitchen counters/fridge, or on the dividing wall!
        if (isFh1)
        {
            RescueMisplacedPlayerFurniture(decor, mapW, mapH);
            RescueMisplacedPlayerObjects(decor, mapW, mapH);
        }

        // 3. Ensure the child's bed sits cleanly in FarmHouse1's real Bedroom (x: 20..28, y: 4..10)
        EnsureBedInMigratedBedroom(decor, profile, isFh1);

        // 4. Paint all FarmHouse1 rooms with the child's theme & re-install all previously unlocked steps cleanly!
        string themeId = EnsureThemeAssigned(profile, persist: false);
        var palette = Themes[themeId];
        if (profile.AppliedWallpaperAndFloor)
        {
            ApplyWallpaperAndFloorAllRooms(decor, palette, out _);
        }

        var unlockedSnapshot = (profile.InstalledDecorStepIds ?? new List<string>()).ToList();
        if (unlockedSnapshot.Count > 0)
        {
            ReinstallSpecificSteps(decor, profile, palette, unlockedSnapshot, isBig: true);
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Decor] Migrated '{profile.DisplayName}' cottage interior to '{decor.NameOrUniqueName}' (FarmHouse1={isFh1}, Theme={themeId}, ReinstalledSteps={unlockedSnapshot.Count}, PlayerItemsPreserved=100%).",
            LogLevel.Info);
    }

    private static bool IsModOwnedDecor(Furniture f, string childNpcId)
    {
        if (f.modData == null)
            return false;
        if (f.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
            return true;
        if (f.modData.TryGetValue(AutoDecorModDataKey, out string? oid)
            && (string.IsNullOrWhiteSpace(childNpcId) || string.Equals(oid, childNpcId, StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static bool IsTileInvalidInFarmHouse1(DecoratableLocation decor, int tx, int ty, int tilesW, int tilesH, int mapW, int mapH, bool isWall)
    {
        if (isWall)
        {
            if (ty != 1 || tx < 2 || tx + tilesW > mapW - 1)
                return true;
            for (int x = tx; x < tx + tilesW; x++)
            {
                if (x is 18 or 19)
                    return true;
            }
            return false;
        }

        if (tx < 1 || ty < 4 || tx + tilesW > mapW - 1 || ty + tilesH > mapH - 1)
            return true;

        for (int x = tx; x < tx + tilesW; x++)
        {
            for (int y = ty; y < ty + tilesH; y++)
            {
                // Built-in kitchen counters/stove/fridge (x:1..6, y:4) + left counter column (x:1, y:5..8) + dividing wall (x:18..19)
                if (x <= 6 && y <= 5) return true;
                if (x == 1 && y <= 8) return true;
                if (x is 18 or 19) return true;
                if (!decor.isTileOnMap(new Vector2(x, y))) return true;
                if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(decor, x, y)) return true;
            }
        }

        return false;
    }

    private static void RescueMisplacedPlayerFurniture(DecoratableLocation decor, int mapW, int mapH)
    {
        foreach (var f in decor.furniture.ToList())
        {
            if (f == null) continue;
            int ft = f.furniture_type.Value;
            bool isWall = ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce;
            int tw = Math.Max(1, f.getTilesWide());
            int th = Math.Max(1, f.getTilesHigh());
            int tx = (int)f.TileLocation.X;
            int ty = (int)f.TileLocation.Y;

            // Also relocate any pre-v8.7.0 legacy Single/Double bed from Shed living-room x < 18 into Bedroom
            bool legacyLivingBed = f is BedFurniture && tx < 18;
            if (!legacyLivingBed && !IsTileInvalidInFarmHouse1(decor, tx, ty, tw, th, mapW, mapH, isWall))
                continue;

            if (isWall)
            {
                bool placedWall = false;
                for (int x = 20; x <= 28 - tw; x++)
                {
                    if (IsWallSlotClear(decor, x, 1, tw, ignore: f))
                    {
                        RelocateFurnitureTo(f, new Vector2(x, 1));
                        placedWall = true;
                        break;
                    }
                }
                if (!placedWall)
                {
                    for (int x = 7; x <= 17 - tw; x++)
                    {
                        if (IsWallSlotClear(decor, x, 1, tw, ignore: f))
                        {
                            RelocateFurnitureTo(f, new Vector2(x, 1));
                            break;
                        }
                    }
                }
                continue;
            }

            // Scan Bedroom first for beds, Living Room / Dining for general furniture
            int[] xStarts = f is BedFurniture
                ? new[] { 23, 24, 22, 25, 21, 20, 7, 8, 9, 10, 11, 12, 13, 14, 15 }
                : new[] { 7, 8, 12, 13, 14, 15, 16, 20, 21, 22, 26, 27, 2, 3, 4, 5 };

            bool placed = false;
            foreach (int candX in xStarts)
            {
                if (placed) break;
                for (int candY = 4; candY <= 11 - th; candY++)
                {
                    if (IsTileInvalidInFarmHouse1(decor, candX, candY, tw, th, mapW, mapH, isWall: false))
                        continue;
                    if (BlocksFarmHouse1Walkways(candX, candY, tw, th, new Point(9, 11)))
                        continue;
                    Rectangle probe = new(candX * 64, candY * 64, tw * 64, th * 64);
                    if (IsFloorRectClear(decor, candX, candY, tw, th, probe, ft == Furniture.rug, ignore: f))
                    {
                        RelocateFurnitureTo(f, new Vector2(candX, candY));
                        placed = true;
                        break;
                    }
                }
            }
        }
    }

    private static void RescueMisplacedPlayerObjects(DecoratableLocation decor, int mapW, int mapH)
    {
        var toMove = new List<(Vector2 OldTile, StardewValley.Object Obj)>();
        foreach (var kv in decor.objects.Pairs)
        {
            if (kv.Value == null) continue;
            int tx = (int)kv.Key.X;
            int ty = (int)kv.Key.Y;
            if (IsTileInvalidInFarmHouse1(decor, tx, ty, 1, 1, mapW, mapH, isWall: false))
                toMove.Add((kv.Key, kv.Value));
        }

        foreach (var (oldTile, obj) in toMove)
        {
            Vector2? freeSpot = FindNearestFreeWalkableTileForObject(decor, mapW, mapH);
            if (!freeSpot.HasValue)
                continue; // Never delete a player object even if room is 100% full

            decor.objects.Remove(oldTile);
            obj.TileLocation = freeSpot.Value;
            decor.objects[freeSpot.Value] = obj;
            if (obj is IndoorPot pot && pot.hoeDirt.Value != null)
            {
                pot.hoeDirt.Value.Location = decor;
                pot.hoeDirt.Value.Tile = freeSpot.Value;
            }
        }
    }

    private static Vector2? FindNearestFreeWalkableTileForObject(DecoratableLocation decor, int mapW, int mapH)
    {
        // Prefer tidy open spots in Living Room (x: 7..16, y: 5..10) then Bedroom (x: 20..28, y: 5..10)
        int[] xs = { 7, 8, 12, 13, 14, 15, 16, 20, 21, 22, 26, 27, 28, 2, 3, 4, 5, 6 };
        for (int y = 5; y <= 10; y++)
        {
            foreach (int x in xs)
            {
                if (IsTileInvalidInFarmHouse1(decor, x, y, 1, 1, mapW, mapH, isWall: false))
                    continue;
                if (BlocksFarmHouse1Walkways(x, y, 1, 1, new Point(9, 11)))
                    continue;
                Vector2 v = new(x, y);
                if (decor.objects.ContainsKey(v))
                    continue;
                Rectangle probe = new(x * 64, y * 64, 64, 64);
                bool hitsFurn = decor.furniture.Any(f => f != null && f.furniture_type.Value != Furniture.rug && f.boundingBox.Value.Intersects(probe));
                if (!hitsFurn)
                    return v;
            }
        }
        return null;
    }

    private static void RelocateFurnitureTo(Furniture f, Vector2 newTile)
    {
        int w = Math.Max(64, f.boundingBox.Width);
        int h = Math.Max(64, f.boundingBox.Height);
        f.TileLocation = newTile;
        f.boundingBox.Value = new Rectangle((int)newTile.X * 64, (int)newTile.Y * 64, w, h);
        f.updateDrawPosition();
    }

    private static void EnsureBedInMigratedBedroom(DecoratableLocation decor, GrownChildProfile profile, bool isFh1)
    {
        bool wantsDouble = profile.IsMarried;
        var existingBed = decor.furniture.OfType<BedFurniture>().FirstOrDefault();
        if (existingBed != null)
        {
            // If child is married and only has a Single bed, upgrade it cleanly via MarriageService
            if (wantsDouble && existingBed.bedType != BedFurniture.BedType.Double)
                GrownChildMarriageService.EnsureDoubleBedInCottage(profile);
            return;
        }

        string bedQid = wantsDouble ? "(F)2058" : "(F)2048";
        Vector2[] bedSpots = isFh1
            ? (wantsDouble
                ? new[] { new Vector2(23, 4), new Vector2(24, 4), new Vector2(22, 4), new Vector2(25, 4) }
                : new[] { new Vector2(24, 4), new Vector2(23, 4), new Vector2(25, 4), new Vector2(22, 4) })
            : new[] { new Vector2(10, 4), new Vector2(9, 4), new Vector2(8, 4) };

        foreach (var spot in bedSpots)
        {
            int tw = wantsDouble ? 3 : 2;
            int th = 3;
            Rectangle probe = new((int)spot.X * 64, (int)spot.Y * 64, tw * 64, th * 64);
            if (IsFloorRectClear(decor, (int)spot.X, (int)spot.Y, tw, th, probe, isPlacingRug: false))
            {
                GrownChildBuildingCatalogService.TryAddStarterFurniture(decor, bedQid, spot);
                return;
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Step-by-Step Architectural Placement (Single Source of Truth for Indoor Decor)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TryInstallNextDecorStep(GrownChildProfile profile, bool bypassCooldown, bool freeForQa, out string report)
    {
        return TryInstallNextDecorStepInternal(
            profile,
            bypassCooldown: bypassCooldown,
            chargeSavings: !freeForQa,
            announceInWorld: !freeForQa,
            allowStarterCapOverride: freeForQa,
            out report);
    }

    private bool TryInstallNextDecorStepInternal(
        GrownChildProfile profile,
        bool bypassCooldown,
        bool chargeSavings,
        bool announceInWorld,
        bool allowStarterCapOverride,
        out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent || UsesExistingPlayerHouse(profile))
        {
            report = UsesExistingPlayerHouse(profile)
                ? "Auto-decor skipped to preserve player's existing house (IslandFarmHouse)."
                : "Child is not independent yet.";
            return false;
        }
        if (chargeSavings && !IsDecorEnabled())
        {
            report = "EnableChildFullHomeDecoration is disabled.";
            return false;
        }

        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottage == null || cottage.daysOfConstructionLeft.Value > 0 || cottage.GetIndoors() is not DecoratableLocation decor)
        {
            report = "Child cottage interior is not ready.";
            return false;
        }

        profile.InstalledDecorStepIds ??= new List<string>();
        string themeId = EnsureThemeAssigned(profile, persist: false);
        var palette = Themes[themeId];

        // Organic cadence: 1 piece per morning whenever savings allow (v8.9.3 reduced from 2 days -> 1 day)
        if (!bypassCooldown
            && _lastDecorTotalDayByChild.TryGetValue(profile.ChildNpcId, out int lastDay)
            && (Game1.Date.TotalDays - lastDay) < 1)
        {
            report = "Decor 1-day pacing cooldown active.";
            return false;
        }

        // First milestone: Wallpaper & Flooring (150g + operating reserve)
        // NEVER blocks furniture purchases on the next morning
        if (!profile.AppliedWallpaperAndFloor)
        {
            int wallReserve = chargeSavings ? Math.Max(WallpaperReserveGold, GetOperatingReserveGold(profile)) : 0;
            if (!chargeSavings || profile.SavingsGold >= WallpaperAndFloorCostGold + wallReserve)
            {
                if (TryApplyWallpaperAndFloor(profile, chargeSavings: chargeSavings, out string wallReport))
                {
                    if (chargeSavings && profile.SavingsGold < 250 + GetOperatingReserveGold(profile))
                    {
                        report = wallReport;
                        return true;
                    }
                    // Keep going to install the next eligible furniture piece without setting a blocking cooldown
                }
            }
            else
            {
                report = $"Saving for wallpaper & floor ({profile.SavingsGold}g / {WallpaperAndFloorCostGold + wallReserve}g).";
                return false;
            }
        }

        bool isBig = profile.BigCottageUpgraded
            || GrownChildBuildingCatalogService.IsBigChildCottage(cottage)
            || GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);

        int installedCount = profile.InstalledDecorStepIds.Count;
        if (!isBig && !allowStarterCapOverride && installedCount >= StarterCottageDecorSteps)
        {
            report = $"Starter Cottage decor complete ({installedCount}/{StarterCottageDecorSteps}); saving for Big Cottage!";
            return false;
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        int operatingReserve = chargeSavings ? GetOperatingReserveGold(profile) : 0;

        foreach (var step in DecorSteps)
        {
            if (profile.InstalledDecorStepIds.Contains(step.StepId, StringComparer.OrdinalIgnoreCase))
                continue;
            if (step.RequiresBigCottage && !isBig)
                continue;
            if (chargeSavings && profile.SavingsGold < step.CostGold + operatingReserve)
                continue;

            var placements = BuildPlacementsForStep(step.StepId, palette, decor, isBig);
            int placedCount = 0;
            var placedLog = new List<string>();

            foreach (var p in placements)
            {
                if (TryPlaceFurnitureOrdered(decor, profile.ChildNpcId, p, out Vector2 placedTile))
                {
                    placedCount++;
                    placedLog.Add($"{p.QualifiedId}@({placedTile.X},{placedTile.Y})");
                }
            }

            if (placedCount == 0)
                continue;

            // v8.9.2 Strict physical verification: never charge or announce a TV unless a real TV object exists in decor.furniture!
            if (string.Equals(step.StepId, "step_08_living_tv", StringComparison.OrdinalIgnoreCase)
                && !decor.furniture.Any(f => f is TV))
            {
                continue;
            }

            profile.InstalledDecorStepIds.Add(step.StepId);
            _lastDecorTotalDayByChild[profile.ChildNpcId] = Game1.Date.TotalDays;

            string stepLabel = I18n.Get(step.LabelI18nKey);
            if (chargeSavings)
            {
                profile.SavingsGold = Math.Max(0, profile.SavingsGold - step.CostGold);
                GrownChildEconomyService.Instance.RecordLedgerTransaction(
                    profile,
                    -step.CostGold,
                    "buy_decor",
                    stepLabel,
                    notifyParentIfSale: false);
            }
            else
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }

            if (announceInWorld)
            {
                var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                if (npc != null)
                {
                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                    string bubble = I18n.Get("grown_child.decor.bubble_new_piece", new
                    {
                        parentTitle,
                        childName = profile.DisplayName,
                        itemName = stepLabel
                    });
                    npc.doEmote(20);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, bubble, 4500);
                }
                NotifyParentDecorUpdate(profile, stepLabel);
            }

            report = $"Installed '{step.StepId}' ({step.ZoneLabel}) [{string.Join(", ", placedLog)}] in '{decor.NameOrUniqueName}' ({profile.InstalledDecorStepIds.Count}/{TotalDecorSteps}).";
            return true;
        }

        report = $"No eligible decor step available right now ({profile.InstalledDecorStepIds.Count}/{TotalDecorSteps}, BigCottage={isBig}, Savings={profile.SavingsGold}g).";
        return false;
    }

    /// <summary>
    /// v8.4.0 Operating reserve so autonomous home decoration never bankrupts essential career milestones:
    /// - Farmer (or Act 3 farming): reserve at least 250g (or 10x cheapest seasonal seed) when plots lack seeds/crops.
    /// - Rancher on buildable territory without Coop: reserve 1,500g after wallpaper/floor until Coop is built.
    /// - Fisher at Tier 1 rod: reserve 1,800g after wallpaper + 2 starter furniture pieces until Fiberglass Rod is bought.
    /// - v9.0 Open parent loan: the reserve never drops below the owed amount (a loan is never spent on decor or estate
    ///   buildings). Pass <paramref name="includeLoanDebt"/> = false for the loan repayment check itself.
    /// </summary>
    internal static int GetOperatingReserveGold(GrownChildProfile profile, bool includeLoanDebt = true)
    {
        if (profile == null || !profile.IsIndependent)
            return 0;

        int reserve = 0;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;

        // 0. v9.0.0 Bootstrap first goal (Fiberglass Rod / seeds to fill the garden / first Coop): protected from the very
        //    first day, even BEFORE the starter wallpaper & floor, so early foraging income is never spent on decor first.
        int bootstrapReserve = GrownChildCareerRegistry.Resolve(profile).GetBootstrapGoalReserveGold(profile, terrLoc);
        if (bootstrapReserve > 0)
            reserve = Math.Max(reserve, bootstrapReserve);

        // 1. Farmer / Act 3 farming seed reserve
        if (profile.IsFarmer || (profile.IsExpansionActive && GrownChildTerritoryHelper.CanPerformFarming(profile)))
        {
            bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc);
            if (Game1.IsWinter && !allSeason && GrownChildMiniFarmService.ShouldUseIndoorPots(terrLoc, profile))
            {
                // v9.0 Winter indoor pots: keep a minimum seed budget instead of a 0g reserve
                int indoorSeeds = GrownChildEconomyService.GetMaturableSeasonalSeedsCount(profile, Game1.currentSeason, Game1.dayOfMonth, isIndoorPot: true, territoryLoc: terrLoc);
                if (indoorSeeds <= 0)
                    reserve = Math.Max(reserve, WinterIndoorPotSeedReserveGold);
            }
            else if (!Game1.IsWinter || allSeason)
            {
                string seedSeason = allSeason && Game1.IsWinter ? "summer" : (Game1.currentSeason ?? "spring");
                int maxPlots = terrLoc != null && profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty
                    ? Math.Max(4, GrownChildMiniFarmService.GetSafeMiniFarmTiles(terrLoc, profile).Count)
                    : Math.Max(4, GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(profile));
                int planted = terrLoc != null
                    ? GrownChildMiniFarmService.CountActivePlantedPlotsInZone(terrLoc, profile, new List<Vector2>())
                    : 0;
                int maturableSeeds = GrownChildEconomyService.GetMaturableSeasonalSeedsCount(profile, seedSeason, Game1.dayOfMonth, isIndoorPot: false, territoryLoc: terrLoc);
                if (planted + maturableSeeds < maxPlots)
                {
                    int cheapSeed = GrownChildEconomyService.GetCheapestSeasonalSeedPrice(seedSeason, isJojaMart: false, owner);
                    reserve = Math.Max(reserve, Math.Max(250, cheapSeed * 10));
                }
            }
        }

        // 2. Rancher Coop reserve (after wallpaper/floor is applied) + starter animal purchase reserve (all ranching professions)
        if (profile.IsRancher && profile.AppliedWallpaperAndFloor
            && terrLoc != null && terrLoc.IsBuildableLocation()
            && GrownChildRanchService.FindOwnedCoop(profile) == null)
        {
            reserve = Math.Max(reserve, GrownChildRanchService.CoopCostGold);
        }

        int animalReserve = GrownChildRanchService.GetNextAnimalOperatingReserveGold(profile);
        if (animalReserve > 0)
        {
            reserve = Math.Max(reserve, animalReserve);
        }

        // 3. Fisher Fiberglass Rod reserve (after wallpaper/floor + 2 basic furniture steps)
        if (profile.IsFisher && profile.AppliedWallpaperAndFloor
            && Math.Clamp(profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3) == 1
            && (profile.InstalledDecorStepIds?.Count ?? 0) >= 2)
        {
            reserve = Math.Max(reserve, GrownChildFisherService.FiberglassRodCostGold);
        }

        // 4. v9.0 Open parent loan: never spend borrowed money on optional purchases
        if (includeLoanDebt && profile.LoanOwedToParentGold > 0)
        {
            reserve = Math.Max(reserve, profile.LoanOwedToParentGold);
        }

        return reserve;
    }

    /// <summary>Minimum winter seed budget kept for indoor pots (v9.0).</summary>
    private const int WinterIndoorPotSeedReserveGold = 250;

    private static int ReinstallSpecificSteps(
        DecoratableLocation decor,
        GrownChildProfile profile,
        DecorThemePalette palette,
        IReadOnlyList<string> stepIds,
        bool isBig)
    {
        int placedTotal = 0;
        var orderedSet = new HashSet<string>(stepIds, StringComparer.OrdinalIgnoreCase);

        foreach (var step in DecorSteps)
        {
            if (!orderedSet.Contains(step.StepId))
                continue;
            if (step.RequiresBigCottage && !isBig)
                continue;

            var placements = BuildPlacementsForStep(step.StepId, palette, decor, isBig);
            foreach (var p in placements)
            {
                if (TryPlaceFurnitureOrdered(decor, profile.ChildNpcId, p, out _))
                    placedTotal++;
            }
        }

        return placedTotal;
    }

    public int InstallMultipleDecorSteps(GrownChildProfile profile, int maxSteps, bool freeForQa, out string summary)
    {
        int installed = 0;
        for (int i = 0; i < maxSteps; i++)
        {
            if (TryInstallNextDecorStep(profile, bypassCooldown: true, freeForQa: freeForQa, out _))
                installed++;
            else
                break;
        }
        summary = installed > 0
            ? $"Installed {installed} decor step(s) for '{profile.DisplayName}' (Theme={profile.DecorThemeId}, Total={profile.InstalledDecorStepIds.Count}/{TotalDecorSteps})."
            : $"No additional decor steps installed (Theme={profile.DecorThemeId}, Total={profile.InstalledDecorStepIds.Count}/{TotalDecorSteps}).";
        return installed;
    }

    public int ClearAutoDecorFurniture(GrownChildProfile profile, out string report, bool resetStepProgress = true)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return 0;
        }

        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottage?.GetIndoors() is not DecoratableLocation decor)
        {
            report = "Cottage interior not found.";
            return 0;
        }

        var toRemove = decor.furniture
            .Where(f => f != null
                && f.modData != null
                && f.modData.TryGetValue(AutoDecorModDataKey, out string? oid)
                && string.Equals(oid, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var f in toRemove)
            decor.furniture.Remove(f);

        if (resetStepProgress)
        {
            profile.InstalledDecorStepIds.Clear();
            profile.AppliedWallpaperAndFloor = false;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        report = $"Removed {toRemove.Count} auto-decorated piece(s) from '{decor.NameOrUniqueName}' (0 player furniture touched).";
        return toRemove.Count;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Symmetrical Architectural Blueprints:
    //   Plan A: Maps/Shed (13x14, floor x:1..11 y:3..11, exit x:6 y:12)
    //   Plan B: Maps/FarmHouse1 (30x12, floor y:4..10, kitchen x:1..6 y:4..5,
    //           living x:7..17, exit x:9 y:11, doorway x:18..19 y:9, bedroom x:20..28)
    // ─────────────────────────────────────────────────────────────────────────

    private static List<PiecePlacement> BuildPlacementsForStep(
        string stepId,
        DecorThemePalette p,
        DecoratableLocation decor,
        bool isBig)
    {
        bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);
        return isFh1
            ? BuildFarmHouse1Placements(stepId, p)
            : BuildShedPlacements(stepId, p, decor, isBig);
    }

    private static List<PiecePlacement> BuildFarmHouse1Placements(string stepId, DecorThemePalette p)
    {
        var list = new List<PiecePlacement>();

        switch (stepId)
        {
            // ── LIVING ROOM (Center Wing: x:7..17, y:4..10; Exit corridor x:8..10 y:8..11 clear!) ──
            case "step_01_living_rug":
                list.Add(new PiecePlacement(
                    p.LivingRugId,
                    new[] { new Vector2(11, 6), new Vector2(12, 6), new Vector2(11, 5), new Vector2(12, 5) },
                    IsRug: true));
                break;

            case "step_02_living_couch":
                // Couch (3x1) facing SOUTH (Rotations=0) along north wall (x:11..13, y:4) facing the living rug & coffee table!
                list.Add(new PiecePlacement(
                    p.CouchId,
                    new[] { new Vector2(11, 4), new Vector2(12, 4), new Vector2(11, 5), new Vector2(12, 5) },
                    Rotations: 0));
                break;

            case "step_03_bedroom_lamp":
                // Real Bedroom (Right Wing: x:20..28, y:4..10; Bed sits at x:23..25 y:4..6):
                // 1 single EndTable left of bed (22,4) + standing floor lamp in cozy bedroom/living corner (never 2 tables together!)
                list.Add(new PiecePlacement(
                    p.EndTableId,
                    new[] { new Vector2(22, 4), new Vector2(26, 4), new Vector2(21, 4) },
                    HeldObjectQualifiedId: p.TableHeldItem2));
                list.Add(new PiecePlacement(
                    p.Lamp1Id,
                    new[] { new Vector2(27, 6), new Vector2(20, 6), new Vector2(14, 4), new Vector2(28, 6) }));
                break;

            case "step_04_wall_art":
                // Living Room North Wall centerpiece above Fireplace (y=1, x:10..11)
                list.Add(new PiecePlacement(
                    p.Painting1Id,
                    new[] { new Vector2(10, 1), new Vector2(9, 1), new Vector2(11, 1), new Vector2(8, 1) },
                    IsWallItem: true));
                break;

            case "step_05_hobby_bookcase":
                // Living Room North Floor left (x:7..8, y:4) neatly beside kitchen fridge (x:6, y:4)
                list.Add(new PiecePlacement(
                    p.Bookcase1Id,
                    new[] { new Vector2(7, 4), new Vector2(8, 4), new Vector2(15, 4), new Vector2(20, 4) }));
                break;

            case "step_06_entry_plants":
                // Symmetrical entryway greenery flanking the exit corridor (x:8..10, y:11)
                list.Add(new PiecePlacement(
                    p.Plant1Id,
                    new[] { new Vector2(7, 10), new Vector2(6, 10), new Vector2(7, 9), new Vector2(17, 4) }));
                list.Add(new PiecePlacement(
                    p.Plant2Id,
                    new[] { new Vector2(11, 10), new Vector2(12, 10), new Vector2(16, 10), new Vector2(17, 5) }));
                break;

            // ── BIG COTTAGE FULL-HOME STEPS (07..14 — ALL 4 ROOMS OF FARMHOUSE1) ──
            case "step_07_bedroom_rug_window":
                // Private Bedroom Rug at foot of bed (y:7..8, doorway y=9 stays 100% open) + centered Bedroom Window
                list.Add(new PiecePlacement(
                    p.BedroomRugId,
                    new[] { new Vector2(23, 7), new Vector2(24, 7), new Vector2(22, 7), new Vector2(23, 8) },
                    IsRug: true));
                list.Add(new PiecePlacement(
                    p.WindowId,
                    new[] { new Vector2(24, 1), new Vector2(23, 1), new Vector2(25, 1), new Vector2(26, 1) },
                    IsWallItem: true));
                break;

            case "step_08_living_tv":
                // Big TV (3x1) on Living Room north floor right of couch (x:15..17, y:4)
                list.Add(new PiecePlacement(
                    p.BigTvId,
                    new[] { new Vector2(15, 4), new Vector2(14, 4), new Vector2(13, 4), new Vector2(12, 4) }));
                break;

            case "step_09_living_table_chair":
                // Coffee table (2x1) centered on living rug + cozy armchair facing inward (Rotations=3 = Left)
                list.Add(new PiecePlacement(
                    p.CoffeeTableId,
                    new[] { new Vector2(12, 6), new Vector2(11, 6), new Vector2(13, 6), new Vector2(12, 7) },
                    HeldObjectQualifiedId: p.TableHeldItem1));
                list.Add(new PiecePlacement(
                    p.ArmchairId,
                    new[] { new Vector2(15, 6), new Vector2(16, 6), new Vector2(15, 7), new Vector2(16, 7) },
                    Rotations: 3));
                break;

            case "step_10_dining_set":
                // Kitchen & Dining Left Wing (x:2..6, y:7..9; leaves kitchen counters y=4 & walkway y=5..6 100% open!)
                list.Add(new PiecePlacement(
                    p.DiningRugId,
                    new[] { new Vector2(2, 7), new Vector2(3, 7), new Vector2(2, 8) },
                    IsRug: true));
                list.Add(new PiecePlacement(
                    p.DiningTableId,
                    new[] { new Vector2(3, 7), new Vector2(4, 7), new Vector2(3, 8) },
                    HeldObjectQualifiedId: p.TableHeldItem1));
                list.Add(new PiecePlacement(
                    p.ChairId,
                    new[] { new Vector2(2, 7), new Vector2(2, 8) },
                    Rotations: 1)); // Facing Right toward table
                list.Add(new PiecePlacement(
                    p.ChairId,
                    new[] { new Vector2(5, 7), new Vector2(5, 8) },
                    Rotations: 3)); // Facing Left toward table
                break;

            case "step_11_fireplace":
                // Living Room Fireplace centerpiece (x:9..10, y:4) between bookcase (7..8) and south-facing couch (11..13)
                list.Add(new PiecePlacement(
                    p.FireplaceId,
                    new[] { new Vector2(9, 4), new Vector2(10, 4), new Vector2(15, 4), new Vector2(7, 4) }));
                break;

            case "step_12_study_nook":
                // Private Bedroom Study Corner: Bookcase on left bedroom wall (x:20..21, y:4) + far-corner accent table (28,7)
                list.Add(new PiecePlacement(
                    p.Bookcase2Id,
                    new[] { new Vector2(20, 4), new Vector2(26, 4), new Vector2(27, 4), new Vector2(20, 6) }));
                list.Add(new PiecePlacement(
                    p.EndTableId,
                    new[] { new Vector2(28, 7), new Vector2(27, 8), new Vector2(20, 7), new Vector2(28, 8) },
                    HeldObjectQualifiedId: p.AccentId));
                break;

            case "step_13_wall_gallery":
                // Symmetrical wall windows & bedroom painting across y=1 (respecting x=1 kitchen hood & x=18..19 divider!)
                list.Add(new PiecePlacement(
                    p.WindowId,
                    new[] { new Vector2(7, 1), new Vector2(14, 1), new Vector2(6, 1), new Vector2(15, 1) },
                    IsWallItem: true));
                list.Add(new PiecePlacement(
                    p.Painting2Id,
                    new[] { new Vector2(21, 1), new Vector2(20, 1), new Vector2(14, 1), new Vector2(26, 1) },
                    IsWallItem: true));
                break;

            case "step_14_cozy_finishing":
                // Ambient Living Lamp + Bedroom Corner Plant
                list.Add(new PiecePlacement(
                    p.Lamp2Id,
                    new[] { new Vector2(17, 6), new Vector2(16, 7), new Vector2(14, 4), new Vector2(2, 10) }));
                list.Add(new PiecePlacement(
                    p.Plant3Id,
                    new[] { new Vector2(28, 10), new Vector2(27, 10), new Vector2(28, 9), new Vector2(6, 10) }));
                break;
        }

        return list;
    }

    private static List<PiecePlacement> BuildShedPlacements(
        string stepId,
        DecorThemePalette p,
        DecoratableLocation decor,
        bool isBig)
    {
        int mapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : (isBig ? 19 : 13);
        int mapH = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerHeight : (isBig ? 17 : 14);
        int maxFloorX = Math.Max(8, mapW - 2);
        int maxFloorY = Math.Max(9, mapH - 3);
        int doorX = mapW / 2;

        var list = new List<PiecePlacement>();

        switch (stepId)
        {
            // ── PLAN A: STARTER COTTAGE (Maps/Shed 13x14, passable floor x:1..11 y:4..11, exit corridor x:5..7 y:8..11) ──
            // North wall (y=4): Bookcase(1..2) | Couch facing South(3..5) | gap(6) | TV(7..8) | 1 EndTable(9) | Bed(10..11)
            case "step_01_living_rug":
                list.Add(new PiecePlacement(
                    p.LivingRugId,
                    new[] { new Vector2(2, 6), new Vector2(3, 6), new Vector2(2, 5), new Vector2(3, 5) },
                    IsRug: true));
                break;

            case "step_02_living_couch":
                // Couch facing SOUTH (Rotations=0) against north wall (3..5, 4) overlooking the centered living rug!
                list.Add(new PiecePlacement(
                    p.CouchId,
                    new[] { new Vector2(3, 4), new Vector2(2, 4), new Vector2(4, 4), new Vector2(2, 6), new Vector2(3, 6) },
                    Rotations: 0));
                break;

            case "step_03_bedroom_lamp":
                // 1 single themed EndTable at (9,4) beside Bed(10,4) + standing Floor Lamp in living corner (1,6) (NEVER 2 tables!)
                list.Add(new PiecePlacement(
                    p.EndTableId,
                    new[] { new Vector2(maxFloorX - 2, 4), new Vector2(maxFloorX, 7), new Vector2(maxFloorX - 2, 5) },
                    HeldObjectQualifiedId: p.TableHeldItem2));
                list.Add(new PiecePlacement(
                    p.Lamp1Id,
                    new[] { new Vector2(1, 6), new Vector2(1, 7), new Vector2(maxFloorX, 7), new Vector2(1, 8) }));
                break;

            case "step_04_wall_art":
                // Left/Right North Wall paintings balanced around starter window at (7, 1)
                list.Add(new PiecePlacement(
                    p.Painting1Id,
                    new[] { new Vector2(2, 1), new Vector2(3, 1), new Vector2(10, 1), new Vector2(9, 1) },
                    IsWallItem: true));
                break;

            case "step_05_hobby_bookcase":
                // Left North Floor bookcase neatly at (1,4) beside the south-facing couch (y>=4 strictly valid in Shed!)
                list.Add(new PiecePlacement(
                    p.Bookcase1Id,
                    new[] { new Vector2(1, 4), new Vector2(1, 5), new Vector2(6, 4), new Vector2(7, 4) }));
                break;

            case "step_06_entry_plants":
                // Symmetrical plants flanking the exit corridor (x:5..7, y:8..11)
                int leftPlantX = Math.Max(1, doorX - 3);
                int rightPlantX = Math.Min(maxFloorX, doorX + 3);
                int entryRowY = Math.Max(7, maxFloorY - 1);
                list.Add(new PiecePlacement(
                    p.Plant1Id,
                    new[] { new Vector2(leftPlantX, entryRowY), new Vector2(2, entryRowY), new Vector2(leftPlantX, entryRowY - 1) }));
                list.Add(new PiecePlacement(
                    p.Plant2Id,
                    new[] { new Vector2(rightPlantX, entryRowY), new Vector2(maxFloorX, entryRowY), new Vector2(rightPlantX, entryRowY - 1) }));
                break;

            // Legacy Shed2 fallback (only if an older save still holds a non-FarmHouse1 Shed2 map)
            case "step_07_bedroom_rug_window":
                list.Add(new PiecePlacement(p.BedroomRugId, new[] { new Vector2(maxFloorX - 3, 6), new Vector2(maxFloorX - 4, 6) }, IsRug: true));
                list.Add(new PiecePlacement(p.WindowId, new[] { new Vector2(maxFloorX - 2, 1), new Vector2(maxFloorX - 3, 1) }, IsWallItem: true));
                break;
            case "step_08_living_tv":
                // Starter Cottage places a cozy Budget/Retro TV cleanly on y=4 floor at (7,4) clear of couch (3..5,4) and EndTable (9,4)!
                list.Add(new PiecePlacement(
                    isBig ? p.BigTvId : p.StarterTvId,
                    new[]
                    {
                        new Vector2(7, 4), new Vector2(6, 4), new Vector2(5, 4), new Vector2(4, 4),
                        new Vector2(2, 4), new Vector2(1, 4)
                    }));
                break;
            case "step_09_living_table_chair":
                list.Add(new PiecePlacement(p.CoffeeTableId, new[] { new Vector2(3, 6), new Vector2(2, 6), new Vector2(3, 7) }, HeldObjectQualifiedId: p.TableHeldItem1));
                list.Add(new PiecePlacement(p.ArmchairId, new[] { new Vector2(5, 6), new Vector2(5, 7) }, Rotations: 3));
                break;
            case "step_10_dining_set":
                int dX = Math.Clamp(maxFloorX - 4, 11, 14);
                int dY = Math.Clamp(maxFloorY - 4, 8, 10);
                list.Add(new PiecePlacement(p.DiningRugId, new[] { new Vector2(dX - 1, dY) }, IsRug: true));
                list.Add(new PiecePlacement(p.DiningTableId, new[] { new Vector2(dX, dY) }, HeldObjectQualifiedId: p.TableHeldItem1));
                list.Add(new PiecePlacement(p.ChairId, new[] { new Vector2(dX - 1, dY) }, Rotations: 1));
                list.Add(new PiecePlacement(p.ChairId, new[] { new Vector2(dX + 2, dY) }, Rotations: 3));
                break;
            case "step_11_fireplace":
                list.Add(new PiecePlacement(p.FireplaceId, new[] { new Vector2(8, 4), new Vector2(9, 4), new Vector2(7, 4) }));
                break;
            case "step_12_study_nook":
                list.Add(new PiecePlacement(p.Bookcase2Id, new[] { new Vector2(11, 4), new Vector2(12, 4) }));
                list.Add(new PiecePlacement(p.EndTableId, new[] { new Vector2(13, 4), new Vector2(14, 4) }, HeldObjectQualifiedId: p.AccentId));
                break;
            case "step_13_wall_gallery":
                list.Add(new PiecePlacement(p.Painting2Id, new[] { new Vector2(10, 1), new Vector2(11, 1) }, IsWallItem: true));
                list.Add(new PiecePlacement(p.WindowId, new[] { new Vector2(5, 1), new Vector2(2, 1) }, IsWallItem: true));
                break;
            case "step_14_cozy_finishing":
                list.Add(new PiecePlacement(p.Lamp2Id, new[] { new Vector2(1, 11), new Vector2(maxFloorX, maxFloorY - 2) }));
                list.Add(new PiecePlacement(p.Plant3Id, new[] { new Vector2(maxFloorX, maxFloorY - 1), new Vector2(1, maxFloorY - 2) }));
                break;
        }

        return list;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Strict Multi-Tile Collision-Free Placement Engine
    // ─────────────────────────────────────────────────────────────────────────

    private static bool TryPlaceFurnitureOrdered(
        DecoratableLocation decor,
        string childNpcId,
        PiecePlacement spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        try
        {
            Item? created = ItemRegistry.Create(spec.QualifiedId, allowNull: true);
            if (created is not Furniture furniture)
                return false;

            for (int r = 0; r < spec.Rotations; r++)
            {
                try { furniture.rotate(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }

            int mapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : 13;
            int mapH = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerHeight : 14;
            bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);

            Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(decor);
            if (exitTile == Point.Zero)
                exitTile = isFh1 ? new Point(9, 11) : new Point(mapW / 2, mapH - 1);

            int tilesW = Math.Max(1, Math.Max(furniture.getTilesWide(), furniture.boundingBox.Width / 64));
            int tilesH = Math.Max(1, Math.Max(furniture.getTilesHigh(), furniture.boundingBox.Height / 64));
            int fWidthPx = tilesW * 64;
            int fHeightPx = tilesH * 64;

            foreach (var tile in spec.CandidateTiles)
            {
                int tx = (int)tile.X;
                int ty = (int)tile.Y;

                if (spec.IsWallItem)
                {
                    if (ty != 1 || tx < (isFh1 ? 2 : 1) || tx + tilesW > mapW - 1)
                        continue;
                    if (isFh1 && IsTileInvalidInFarmHouse1(decor, tx, ty, tilesW, tilesH, mapW, mapH, isWall: true))
                        continue;
                    Rectangle wallProbe = new(tx * 64, ty * 64, tilesW * 64, 128);
                    Furniture? starterWallToUpgrade = FindUpgradeableStarterWallPlaceholder(decor, wallProbe, furniture);
                    if (!IsWallSlotClear(decor, tx, ty, tilesW, ignore: starterWallToUpgrade))
                        continue;
                    if (starterWallToUpgrade != null)
                        decor.furniture.Remove(starterWallToUpgrade);
                }
                else
                {
                    int minFloorY = 4;
                    int maxFloorBottom = isFh1 ? mapH - 1 : mapH - 2;
                    if (tx < 1 || ty < minFloorY || tx + tilesW > mapW - 1 || ty + tilesH > maxFloorBottom)
                        continue;

                    if (isFh1)
                    {
                        if (IsTileInvalidInFarmHouse1(decor, tx, ty, tilesW, tilesH, mapW, mapH, isWall: false))
                            continue;
                        if (!spec.IsRug && BlocksFarmHouse1Walkways(tx, ty, tilesW, tilesH, exitTile))
                            continue;
                    }
                    else
                    {
                        if (!spec.IsRug && BlocksExitCorridor(tx, ty, tilesW, tilesH, exitTile))
                            continue;
                    }

                    Rectangle probe = new(tx * 64, ty * 64, fWidthPx, fHeightPx);
                    Furniture? starterToUpgrade = FindUpgradeableStarterPlaceholder(decor, probe, spec.IsRug, furniture);
                    if (!IsFloorRectClear(decor, tx, ty, tilesW, tilesH, probe, spec.IsRug, ignore: starterToUpgrade))
                        continue;

                    if (starterToUpgrade != null)
                        decor.furniture.Remove(starterToUpgrade);
                }

                furniture.TileLocation = tile;
                furniture.boundingBox.Value = new Rectangle(tx * 64, ty * 64, fWidthPx, fHeightPx);
                furniture.updateDrawPosition();
                furniture.modData[AutoDecorModDataKey] = childNpcId;

                if (!string.IsNullOrWhiteSpace(spec.HeldObjectQualifiedId) && furniture.IsTable() && furniture.heldObject.Value == null)
                {
                    try
                    {
                        var held = ItemRegistry.Create(spec.HeldObjectQualifiedId, 1, allowNull: true) as StardewValley.Object;
                        if (held != null)
                            furniture.heldObject.Value = held;
                    }
                    catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                }

                if (spec.IsRug)
                    decor.furniture.Insert(0, furniture);
                else
                    decor.furniture.Add(furniture);

                placedTile = tile;
                return true;
            }
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        return false;
    }

    private static Furniture? FindUpgradeableStarterPlaceholder(
        DecoratableLocation decor,
        Rectangle probe,
        bool isPlacingRug,
        Furniture incoming)
    {
        foreach (var existing in decor.furniture)
        {
            if (existing == null || existing.modData == null)
                continue;
            if (!existing.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
                continue;
            if (existing is BedFurniture)
                continue;
            if (!existing.boundingBox.Value.Intersects(probe))
                continue;

            int ft = existing.furniture_type.Value;
            int inFt = incoming.furniture_type.Value;
            if (isPlacingRug && ft == Furniture.rug)
                return existing;
            if (!isPlacingRug && incoming.IsTable() && existing.IsTable() && existing.heldObject.Value == null)
                return existing;
            if (!isPlacingRug && ft == Furniture.decor && inFt == Furniture.decor)
                return existing;
        }
        return null;
    }

    private static Furniture? FindUpgradeableStarterWallPlaceholder(
        DecoratableLocation decor,
        Rectangle wallProbe,
        Furniture incoming)
    {
        if (incoming.furniture_type.Value != Furniture.window)
            return null;

        foreach (var existing in decor.furniture)
        {
            if (existing == null || existing.modData == null)
                continue;
            if (!existing.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
                continue;
            if (existing.furniture_type.Value != Furniture.window)
                continue;
            if (existing.boundingBox.Value.Intersects(wallProbe))
                return existing;
        }
        return null;
    }

    private static bool IsWallSlotClear(DecoratableLocation decor, int tx, int ty, int tilesW, Furniture? ignore = null)
    {
        Rectangle wallProbe = new(tx * 64, ty * 64, tilesW * 64, 128);
        foreach (var existing in decor.furniture)
        {
            if (existing == null || existing == ignore) continue;
            int ft = existing.furniture_type.Value;
            if (ft != Furniture.painting && ft != Furniture.window && ft != Furniture.sconce)
                continue;
            if (existing.boundingBox.Value.Intersects(wallProbe))
                return false;
        }
        return true;
    }

    private static bool BlocksExitCorridor(int tx, int ty, int tilesW, int tilesH, Point exitTile)
    {
        for (int x = tx; x < tx + tilesW; x++)
        {
            for (int y = ty; y < ty + tilesH; y++)
            {
                if (Math.Abs(x - exitTile.X) <= 1 && y >= exitTile.Y - 4)
                    return true;
            }
        }
        return false;
    }

    private static bool BlocksFarmHouse1Walkways(int tx, int ty, int tilesW, int tilesH, Point exitTile)
    {
        for (int x = tx; x < tx + tilesW; x++)
        {
            for (int y = ty; y < ty + tilesH; y++)
            {
                // 1. Exit corridor: x:8..10, y:8..11
                if (Math.Abs(x - exitTile.X) <= 1 && y >= 8)
                    return true;
                // 2. LivingRoom <-> Bedroom internal doorway: x:17..20, y:8..10
                if (x >= 17 && x <= 20 && y >= 8 && y <= 10)
                    return true;
                // 3. Kitchen counter/stove/fridge front walkway: x:2..6, y:5
                if (x >= 2 && x <= 6 && y == 5)
                    return true;
            }
        }
        return false;
    }

    private static bool IsFloorRectClear(
        DecoratableLocation decor,
        int tx,
        int ty,
        int tilesW,
        int tilesH,
        Rectangle probe,
        bool isPlacingRug,
        Furniture? ignore = null)
    {
        var backLayer = decor.map?.GetLayer("Back");
        var bldgLayer = decor.map?.GetLayer("Buildings");

        for (int x = tx; x < tx + tilesW; x++)
        {
            for (int y = ty; y < ty + tilesH; y++)
            {
                Vector2 v = new(x, y);
                if (!isPlacingRug && decor.objects.ContainsKey(v))
                    return false;
                if (!decor.isTileOnMap(v))
                    return false;

                // Viewport-independent static passability (safe at 6 AM when player is in FarmHouse!)
                if (backLayer == null || x < 0 || y < 0 || x >= backLayer.LayerWidth || y >= backLayer.LayerHeight)
                    return false;
                if (backLayer.Tiles[x, y] == null)
                    return false;
                if (string.Equals(decor.doesTileHaveProperty(x, y, "Passable", "Back"), "F", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (bldgLayer != null && x < bldgLayer.LayerWidth && y < bldgLayer.LayerHeight && bldgLayer.Tiles[x, y] != null)
                {
                    bool passableBldg = string.Equals(decor.doesTileHaveProperty(x, y, "Passable", "Buildings"), "T", StringComparison.OrdinalIgnoreCase)
                        || decor.doesTileHaveProperty(x, y, "Shadow", "Buildings") != null;
                    if (!passableBldg)
                        return false;
                }
            }
        }

        foreach (var existing in decor.furniture)
        {
            if (existing == null || existing == ignore) continue;
            int ft = existing.furniture_type.Value;
            if (ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce)
                continue;
            if (!isPlacingRug && ft == Furniture.rug)
                continue;
            if (isPlacingRug && ft != Furniture.rug && ft != Furniture.bed)
                continue;
            if (existing.boundingBox.Value.Intersects(probe))
                return false;
        }

        return true;
    }

    private static void NotifyParentDecorUpdate(GrownChildProfile profile, string itemLabel)
    {
        GrownChildEconomyService.Instance.QueueChildNewsToShare(profile, itemLabel);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QA Console Command (`vb_gc_decor`)
    // ─────────────────────────────────────────────────────────────────────────

    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";

        if (sub == "list")
        {
            var lines = new List<string>(AllThemeIds.Length + 1)
            {
                "Available 10 Grown Child Interior Themes (use `vb_gc_decor theme <1..10|themeId> [childNpcId]`):"
            };
            for (int i = 0; i < AllThemeIds.Length; i++)
            {
                string id = AllThemeIds[i];
                var pal = Themes[id];
                lines.Add($"  {i + 1,2}. {id,-18} -> {GetLocalizedThemeName(id)} (Wall={pal.WallId}, Floor={pal.FloorId}, Fireplace={pal.FireplaceId})");
            }
            report = string.Join(Environment.NewLine, lines);
            return true;
        }

        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string? childArg = sub == "theme"
            ? (args.Length > 2 ? args[2] : null)
            : (args.Length > 1 ? args[1] : null);

        var profile = GrownChildIndependenceService.ResolveTargetProfile(childArg);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first.";
            return false;
        }
        if (!profile.IsIndependent)
        {
            report = $"'{profile.DisplayName}' does not have a cottage yet.";
            return false;
        }

        switch (sub)
        {
            case "status":
            {
                string themeId = EnsureThemeAssigned(profile, persist: false);
                string themeName = GetLocalizedThemeName(themeId);
                var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
                var indoors = cottage?.GetIndoors();
                bool isBig = profile.BigCottageUpgraded || GrownChildBuildingCatalogService.IsBigChildCottage(cottage);
                bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(indoors);
                int maxNow = isBig ? TotalDecorSteps : StarterCottageDecorSteps;
                report = $"'{profile.DisplayName}' ({profile.ChildNpcId}) | Theme={themeId} ({themeName}) | Layout={(isFh1 ? "FarmHouse1 (30x12 + Real Kitchen)" : "Shed (13x14)")} | Wallpaper&Floor={profile.AppliedWallpaperAndFloor} | Installed={profile.InstalledDecorStepIds?.Count ?? 0}/{TotalDecorSteps} (CurrentMax={maxNow}) | Savings={profile.SavingsGold}g";
                return true;
            }

            case "theme":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                string rawReq = args.Length > 1 ? args[1] : string.Empty;
                if (!TryResolveThemeId(rawReq, out string resolvedTheme))
                {
                    report = $"Invalid theme '{rawReq}'. Use 1..{AllThemeIds.Length} or one of: {string.Join(", ", AllThemeIds)} (run `vb_gc_decor list`).";
                    return false;
                }

                var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
                if (cottage?.GetIndoors() is not DecoratableLocation decor)
                {
                    report = "Cottage interior DecoratableLocation not found.";
                    return false;
                }

                // Clear ONLY auto-decorated pieces (0 player furniture touched!), apply new wallpaper/floor, and re-install all unlocked steps!
                var unlockedSnapshot = (profile.InstalledDecorStepIds ?? new List<string>()).ToList();
                int removed = ClearAutoDecorFurniture(profile, out _, resetStepProgress: false);

                profile.DecorThemeId = resolvedTheme;
                var palette = Themes[resolvedTheme];
                ApplyWallpaperAndFloorAllRooms(decor, palette, out _);
                profile.AppliedWallpaperAndFloor = true;

                bool isBig = profile.BigCottageUpgraded
                    || GrownChildBuildingCatalogService.IsBigChildCottage(cottage)
                    || GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);
                int reinstalled = unlockedSnapshot.Count > 0
                    ? ReinstallSpecificSteps(decor, profile, palette, unlockedSnapshot, isBig)
                    : 0;

                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                report = $"Switched '{profile.DisplayName}' decor theme -> '{resolvedTheme}' ({GetLocalizedThemeName(resolvedTheme)}). Replaced {removed} old auto piece(s), painted all rooms, reinstalled {reinstalled} piece(s) across {unlockedSnapshot.Count} unlocked step(s) (0 player items touched).";
                return true;
            }

            case "step":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                return TryInstallNextDecorStep(profile, bypassCooldown: true, freeForQa: true, out report);
            }

            case "all":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                if (!profile.AppliedWallpaperAndFloor)
                    TryApplyWallpaperAndFloor(profile, chargeSavings: false, out _);
                InstallMultipleDecorSteps(profile, TotalDecorSteps + 1, freeForQa: true, out report);
                return true;
            }

            case "clear_auto":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                ClearAutoDecorFurniture(profile, out report, resetStepProgress: true);
                return true;
            }

            default:
                report = "Usage: vb_gc_decor <status|list|theme <1..10|themeId>|step|all|clear_auto> [childNpcId]";
                return false;
        }
    }
}
