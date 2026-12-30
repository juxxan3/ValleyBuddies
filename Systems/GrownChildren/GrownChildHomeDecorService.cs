using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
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
public sealed partial class GrownChildHomeDecorService
{
    public static GrownChildHomeDecorService Instance { get; } = new();

    public const string AutoDecorModDataKey = "Juxxan.ValleyBuddies/ChildAutoDecor";
    /// <summary>v9.3.10 (C2c): tags the decorative item the mod itself puts on a child's table (never a player item).</summary>
    public const string AutoDecorHeldModDataKey = "Juxxan.ValleyBuddies/ChildAutoDecorHeld";
    /// <summary>v9.4.0 (Phase 2C): marks a child house already decorated/refreshed with the vignette engine V2 (one-time soft migration).</summary>
    public const string DecorEngineV2Key = "Juxxan.ValleyBuddies/DecorEngineV2";
    private const string DecorPaletteV2Key = "Juxxan.ValleyBuddies/DecorPaletteV2";

    /// <summary>
    /// v9.4.0 (M2): whenever an item enters a player's inventory, strip auto-decor ownership tags so picking up a child's
    /// decorative object or furniture converts it into a plain player item (never deleted by later redecorations). Co-op safe.
    /// </summary>
    public static void OnPlayerInventoryChanged(InventoryChangedEventArgs? e)
    {
        if (e?.Added == null)
            return;
        foreach (Item? item in e.Added)
        {
            if (item?.modData == null)
                continue;
            item.modData.Remove(AutoDecorHeldModDataKey);
            item.modData.Remove(AutoDecorModDataKey);
            item.modData.Remove(GrownChildBuildingCatalogService.StarterDecorModDataKey);
        }
    }

    /// <summary>
    /// v9.3.10 (C2c / A3d): before the mod removes a piece of the child's furniture, anything the PLAYER left on it (an
    /// item on a table that the mod did not place) and any storage-furniture contents go to the shared Lost and Found,
    /// so nothing is deleted together with the furniture. Host-only.
    /// </summary>
    internal static int RescuePlayerItemsFromFurniture(Furniture? f, string? childNpcId)
    {
        if (f == null || !Context.IsMainPlayer)
            return 0;

        int rescued = 0;
        if (f.heldObject.Value is StardewValley.Object held)
        {
            bool isModDecorItem = held.modData != null
                && held.modData.TryGetValue(AutoDecorHeldModDataKey, out string? heldOwner)
                && string.Equals(heldOwner, childNpcId, StringComparison.OrdinalIgnoreCase);
            if (!isModDecorItem)
            {
                // a lamp the player set on the table takes its light glow with it
                if (held is Furniture heldFurniture && heldFurniture.lightSource != null)
                {
                    try { heldFurniture.removeLights(); }
                    catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Held light removal skipped: {vbEx.Message}", LogLevel.Trace); }
                }
                f.heldObject.Value = null;
                GrownChildRanchService.ReturnItemToSharedLostAndFound(held);
                rescued++;
            }
        }

        if (f is StorageFurniture storage && storage.heldItems != null && storage.heldItems.Count > 0)
        {
            var stored = storage.heldItems.Where(it => it != null).ToList();
            storage.heldItems.Clear();
            for (int i = 0; i < stored.Count; i++)
            {
                GrownChildRanchService.ReturnItemToSharedLostAndFound(stored[i]);
                rescued++;
            }
        }

        if (rescued > 0)
        {
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Decor] Returned {rescued} player item(s) held by '{f.QualifiedItemId}' to the Lost and Found before removing it.",
                LogLevel.Info);
        }
        return rescued;
    }
    public const int WallpaperAndFloorCostGold = 150;
    public const int WallpaperReserveGold = 50;
    public const int TotalDecorSteps = 14;
    public const int StarterCottageDecorSteps = 7;

    public static readonly string[] AllThemeIds = GrownChildDecorThemes.AllThemeIds;

    private sealed record DecorStepSpec(
        string StepId,
        int CostGold,
        bool RequiresBigCottage,
        string ZoneLabel,
        string LabelI18nKey);

    // Themes are defined in GrownChildDecorThemes (10 Claude-style palettes + 3 career signature sets, 100% SDV 1.6.15 verified).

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
    /// <summary>Days between two pieces of furniture while each one costs more than a tenth of the savings.</summary>
    private const int CostlyPieceWaitDays = 3;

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

    public static GameLocation? ResolveHomeInteriorLocation(
        GrownChildProfile? profile,
        out bool isExistingHouse,
        out Building? cottageBuilding)
    {
        isExistingHouse = false;
        cottageBuilding = null;
        if (profile == null || !profile.IsIndependent)
            return null;

        if (UsesExistingPlayerHouse(profile))
        {
            isExistingHouse = true;
            if (string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                return null;
            var loc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
            if (loc == null || loc.IsOutdoors || loc.map == null || loc.furniture == null)
                return null;
            return loc;
        }

        cottageBuilding = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottageBuilding == null || cottageBuilding.daysOfConstructionLeft.Value > 0)
            return null;
        return cottageBuilding.GetIndoors() as DecoratableLocation;
    }

    public void OnDayStarted()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !IsDecorEnabled())
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent)
                continue;
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;

            EnsureThemeAssigned(profile, persist: true);

            // v9.4.0 (Phase 2C) + v9.5.0 (dynamic layouts): one-time morning migration of already decorated homes — legacy
            // pre-V2 cottages and every home that has no layout plan yet — to a new seeded, BFS-validated plan.
            // Only by day (OnDayStarted) and only when NO online farmer (host or farmhand) is inside that house;
            // otherwise it waits for the next morning. Only this child's mod decor moves; player items are rescued.
            var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out _);
            bool needsV2 = !isExistingHouse && homeLoc?.modData != null && !homeLoc.modData.ContainsKey(DecorEngineV2Key);
            bool needsPlan = !HasAssignedLayoutPlan(profile);
            if (homeLoc != null && isExistingHouse && !GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(homeLoc))
                EnsureThemedBedInHome(homeLoc, profile, GrownChildDecorThemes.GetOrDefault(profile.DecorThemeId), isExistingHouse: true);
            if (homeLoc != null
                && (profile.InstalledDecorStepIds?.Count ?? 0) > 0
                && (needsV2 || needsPlan))
            {
                if (GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(homeLoc))
                {
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren][Decor][LayoutMigration] '{profile.DisplayName}': a farmer is inside '{homeLoc.NameOrUniqueName}', layout migration postponed to the next morning.",
                        LogLevel.Trace);
                }
                else
                {
                    bool migrated = RefreshExistingAutoDecor(
                        profile,
                        out string migrationReport,
                        logPrefix: "[GrownChildren][Decor][LayoutMigration]",
                        newLayout: true,
                        applyWalls: !isExistingHouse && profile.AppliedWallpaperAndFloor);
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren][Decor][LayoutMigration] One-time layout migration for '{profile.DisplayName}' ({(migrated ? "new plan committed" : "previous layout kept")}): {migrationReport}",
                        LogLevel.Info);
                    continue;
                }
            }

            if (!isExistingHouse && profile.AppliedWallpaperAndFloor)
                RefreshLegacyPaletteOnce(profile, homeLoc);

            TryInstallNextDecorStep(profile, bypassCooldown: false, freeForQa: false, out _);
        }
    }

    /// <summary>
    /// v9.4.1 One-time repaint of homes decorated with the first palettes. A wallpaper changed by the player is never touched:
    /// it only runs while the room still shows exactly the old wallpaper of the child's theme.
    /// </summary>
    private static void RefreshLegacyPaletteOnce(GrownChildProfile profile, GameLocation? homeLoc)
    {
        if (homeLoc is not DecoratableLocation decor || decor.modData.ContainsKey(DecorPaletteV2Key))
            return;

        bool isLegacy = false;
        foreach (string wallId in decor.appliedWallpaper.Values)
            isLegacy |= GrownChildDecorThemes.IsLegacyLivingWall(profile.DecorThemeId, wallId);

        if (isLegacy && !ApplyWallpaperAndFloorAllRooms(decor, GrownChildDecorThemes.GetOrDefault(profile.DecorThemeId), out string error))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Palette refresh skipped for '{profile.DisplayName}': {error}", LogLevel.Trace);
            return;
        }
        decor.modData[DecorPaletteV2Key] = "1";
        if (isLegacy)
            ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] '{profile.DisplayName}' repainted the cottage with the new '{profile.DecorThemeId}' palette.", LogLevel.Info);
    }

    private static void MarkDecorEngineV2(GameLocation? homeLoc)
    {
        if (homeLoc?.modData != null)
            homeLoc.modData[DecorEngineV2Key] = "1";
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

        if (!string.IsNullOrWhiteSpace(profile.DecorThemeId) && GrownChildDecorThemes.HasTheme(profile.DecorThemeId))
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

        // v9.3.10 (C2h): deterministic pick from the child's id (stable across processes, unlike string.GetHashCode), so the
        // host and every farmhand preview the same theme; only the host ever writes it into the shared profile.
        uint seed = 2166136261;
        string idForSeed = profile.ChildNpcId ?? string.Empty;
        for (int i = 0; i < idForSeed.Length; i++)
            seed = (seed ^ char.ToLowerInvariant(idForSeed[i])) * 16777619;
        int pickIdx = (seed % 100) < 60 ? 0 : (int)((seed / 100) % (uint)pool.Length);
        string picked = pool[pickIdx];

        if (!Context.IsMainPlayer)
            return picked;

        profile.DecorThemeId = picked;

        if (persist)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        return profile.DecorThemeId;
    }

    public static string GetLocalizedThemeName(string? themeId)
    {
        string clean = !string.IsNullOrWhiteSpace(themeId) && GrownChildDecorThemes.HasTheme(themeId)
            ? themeId.ToLowerInvariant()
            : GrownChildDecorThemes.DefaultThemeId;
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
        if (GrownChildDecorThemes.TryGetTheme(clean, out var found))
        {
            resolvedThemeId = found.Id;
            return true;
        }
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Multi-Room Wallpaper & Floor Application (Universal: Shed, FarmHouse1, IslandFarmHouse & Modded DecoratableLocations)
    // ─────────────────────────────────────────────────────────────────────────

    private static InteriorRoomRole ResolveDecorZoneRole(
        string zoneId,
        IReadOnlyDictionary<string, InteriorRoomRole> scannedRoles)
    {
        if (scannedRoles.TryGetValue(zoneId, out var scannedRole))
            return scannedRole;

        if (zoneId.Contains("Hall", StringComparison.OrdinalIgnoreCase)
            || zoneId.Contains("Corridor", StringComparison.OrdinalIgnoreCase)
            || zoneId.Contains("Landing", StringComparison.OrdinalIgnoreCase))
        {
            return InteriorRoomRole.Hallway;
        }
        if (zoneId.Contains("Kitchen", StringComparison.OrdinalIgnoreCase)
            || zoneId.Contains("Pantry", StringComparison.OrdinalIgnoreCase))
        {
            return InteriorRoomRole.Kitchen;
        }
        if (zoneId.Contains("Bed", StringComparison.OrdinalIgnoreCase)
            || zoneId.Contains("Master", StringComparison.OrdinalIgnoreCase)
            || zoneId.Contains("Nursery", StringComparison.OrdinalIgnoreCase)
            || zoneId.Contains("Dorm", StringComparison.OrdinalIgnoreCase))
        {
            return InteriorRoomRole.Bedroom;
        }

        return InteriorRoomRole.LivingRoom;
    }

    private static bool ApplyWallpaperAndFloorAllRooms(GameLocation? loc, GrownChildDecorTheme palette, out string error)
    {
        error = string.Empty;
        if (loc is not DecoratableLocation decor)
        {
            // Safe no-op for non-DecoratableLocation interiors (e.g. generic modded GameLocation)
            error = "Location is not a DecoratableLocation; wallpaper/floor skipped safely.";
            return false;
        }

        try
        {
            // Refresh room WallIDs / FloorIDs from the live map (critical right after Shed -> FarmHouse1 upgrade!)
            try { decor.ReadWallpaperAndFloorTileData(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            // 1. Apply harmonious LivingRoom base globally with null (covers Shed 1-room & any unrecognized room)
            decor.SetWallpaper(palette.LivingWallId, null);
            decor.SetFloor(palette.LivingFloorId, null);

            // 2. Scan geometry universally so FarmHouse1, IslandFarmHouse, and any multi-room modded DecoratableLocation
            //    gets harmonious per-room contrast (Kitchen / LivingRoom / Hallway / Bedroom) automatically!
            var blueprint = GrownChildInteriorGeometryScanner.Scan(decor);
            bool hasMultiWallZones = decor.wallpaperIDs != null && decor.wallpaperIDs.Count > 1;
            bool hasMultiFloorZones = decor.floorIDs != null && decor.floorIDs.Count > 1;

            if (decor.wallpaperIDs != null)
            {
                foreach (string wallZone in decor.wallpaperIDs)
                {
                    if (string.IsNullOrWhiteSpace(wallZone))
                        continue;

                    string wallId = hasMultiWallZones
                        ? palette.ResolveWallForRole(ResolveDecorZoneRole(wallZone, blueprint.WallZoneRoles))
                        : palette.LivingWallId;
                    decor.SetWallpaper(wallId, wallZone);
                }
            }
            if (decor.floorIDs != null)
            {
                foreach (string floorZone in decor.floorIDs)
                {
                    if (string.IsNullOrWhiteSpace(floorZone))
                        continue;

                    string floorId = hasMultiFloorZones
                        ? palette.ResolveFloorForRole(ResolveDecorZoneRole(floorZone, blueprint.FloorZoneRoles))
                        : palette.LivingFloorId;
                    decor.SetFloor(floorId, floorZone);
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
        var palette = GrownChildDecorThemes.GetOrDefault(themeId);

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

        MarkDecorEngineV2(decor);
        profile.AppliedWallpaperAndFloor = true;
        if (chargeSavings)
        {
            profile.SavingsGold = Math.Max(0, profile.SavingsGold - WallpaperAndFloorCostGold);
            string detail = I18n.Get("grown_child.decor.step.wallpaper_floor");
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                -WallpaperAndFloorCostGold,
                "buy_decor",
                LedgerWords.Of("grown_child.decor.step.wallpaper_floor"),
                notifyParentIfSale: false);
            NotifyParentDecorUpdate(profile, detail);
        }
        else
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        report = $"Applied '{themeId}' multi-room wallpaper (Living={palette.LivingWallId}, Bed={palette.BedroomWallId}, Kitchen={palette.KitchenWallId}) & floor (Living={palette.LivingFloorId}, Bed={palette.BedroomFloorId}, Kitchen={palette.KitchenFloorId}) across '{decor.NameOrUniqueName}'.";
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
        // v9.3.10 (C2b): only the auto-decor pieces that are physically present now are re-installed afterwards; pieces
        // the player already took away are never regenerated for free.
        int removedAutoPieces = 0;
        foreach (var f in modOwnedToRemove)
        {
            if (IsAutoDecorOfChild(f, profile.ChildNpcId))
                removedAutoPieces++;
            // v9.3.10 (C2c): an item the player left on the piece goes to the Lost and Found instead of vanishing
            RescuePlayerItemsFromFurniture(f, profile.ChildNpcId);
            decor.furniture.Remove(f);
        }

        // 2. Player-Safe Rescue: relocate any remaining player furniture or placed objects (chests, machines, pots)
        //    that ended up out of bounds, on unpassable tiles, on FarmHouse1's kitchen counters/fridge, or on the dividing wall!
        if (isFh1)
        {
            RescueMisplacedPlayerFurniture(decor, mapW, mapH);
            RescueMisplacedPlayerObjects(decor, mapW, mapH);
        }

        // 3. Paint all FarmHouse1 rooms with the child's multi-room theme & ensure themed bed sits cleanly in the Bedroom!
        string themeId = EnsureThemeAssigned(profile, persist: false);
        var palette = GrownChildDecorThemes.GetOrDefault(themeId);
        EnsureBedInMigratedBedroom(decor, profile, isFh1, palette);

        if (profile.AppliedWallpaperAndFloor)
        {
            ApplyWallpaperAndFloorAllRooms(decor, palette, out _);
        }

        var unlockedSnapshot = (profile.InstalledDecorStepIds ?? new List<string>()).ToList();
        int reinstalledPieces = 0;
        if (unlockedSnapshot.Count > 0 && removedAutoPieces > 0)
        {
            reinstalledPieces = ReinstallSpecificSteps(decor, profile, palette, unlockedSnapshot, isBig: true, maxPieces: removedAutoPieces);
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Decor] Migrated '{profile.DisplayName}' cottage interior to '{decor.NameOrUniqueName}' (FarmHouse1={isFh1}, Theme={themeId}, UnlockedSteps={unlockedSnapshot.Count}, ReinstalledPieces={reinstalledPieces}/{removedAutoPieces}, PlayerItemsPreserved=100%).",
            LogLevel.Info);
    }

    /// <summary>
    /// v9.3.10 (C2d): undoes a partially installed decor step: removes every piece added since the snapshot and puts
    /// back any starter placeholder that was replaced during the attempt. Player furniture is never in the diff
    /// (the decor engine only adds its own pieces and only removes its own starter placeholders).
    /// </summary>
    private static void RollbackPartialDecorStep(GameLocation homeLoc, HashSet<Furniture> furnitureBefore)
    {
        var current = new HashSet<Furniture>(homeLoc.furniture, ReferenceEqualityComparer.Instance);
        var added = homeLoc.furniture.Where(f => f != null && !furnitureBefore.Contains(f)).ToList();
        for (int i = 0; i < added.Count; i++)
            homeLoc.furniture.Remove(added[i]);

        foreach (var original in furnitureBefore)
        {
            if (original == null || current.Contains(original))
                continue;
            homeLoc.furniture.Add(original);
        }
    }

    private static bool IsAutoDecorOfChild(Furniture f, string childNpcId)
    {
        return f?.modData != null
            && f.modData.TryGetValue(AutoDecorModDataKey, out string? oid)
            && string.Equals(oid, childNpcId, StringComparison.OrdinalIgnoreCase);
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
        // v9.3.10 (C2f): a lit piece (lamp, sconce, window, fish tank) takes its light glow along instead of leaving it
        // floating at the old tile; an unlit piece stays unlit (addLights() would switch it on).
        bool wasLit = f.lightSource != null;
        if (wasLit)
        {
            try { f.removeLights(); }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Light removal skipped for '{f.QualifiedItemId}': {vbEx.Message}", LogLevel.Trace); }
        }
        f.TileLocation = newTile;
        f.boundingBox.Value = new Rectangle((int)newTile.X * 64, (int)newTile.Y * 64, w, h);
        f.updateDrawPosition();
        if (wasLit)
        {
            try { f.addLights(); }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] Light refresh skipped for '{f.QualifiedItemId}': {vbEx.Message}", LogLevel.Trace); }
        }
    }

    private static void EnsureBedInMigratedBedroom(
        DecoratableLocation decor,
        GrownChildProfile profile,
        bool isFh1,
        GrownChildDecorTheme? palette = null)
    {
        var activePalette = palette ?? GrownChildDecorThemes.GetOrDefault(EnsureThemeAssigned(profile, persist: false));
        EnsureThemedBedInHome(decor, profile, activePalette, isExistingHouse: false, isFh1Hint: isFh1);
    }

    /// <summary>
    /// Ensures the child's home has a themed Single (unmarried) or Double (married) bed validated via
    /// <see cref="GrownChildDecorThemes.IsValidVanillaFurnitureId"/>. 100% player-safe: NEVER removes or replaces
    /// a player-placed bed (only upgrades/replaces beds tagged with StarterDecorModDataKey or AutoDecorModDataKey).
    /// </summary>
    internal static void EnsureThemedBedInHome(
        GameLocation? homeLoc,
        GrownChildProfile profile,
        GrownChildDecorTheme palette,
        bool isExistingHouse,
        bool? isFh1Hint = null,
        Vector2? preferredBedTile = null)
    {
        if (!Context.IsMainPlayer || homeLoc?.furniture == null || profile == null)
            return;

        bool wantsDouble = profile.IsMarried;
        string desiredBedQid = wantsDouble ? palette.ResolveDoubleBedId() : palette.ResolveSingleBedId();
        var existingBed = homeLoc.furniture.OfType<BedFurniture>().FirstOrDefault(b => b != null);

        if (existingBed != null)
        {
            // Never alter or delete a player-placed bed!
            bool isModOwnedBed = IsModOwnedDecor(existingBed, profile.ChildNpcId);
            if (!isModOwnedBed)
                return;

            bool matchesType = wantsDouble
                ? existingBed.bedType == BedFurniture.BedType.Double
                : existingBed.bedType == BedFurniture.BedType.Single;
            if (matchesType && string.Equals(existingBed.QualifiedItemId, desiredBedQid, StringComparison.OrdinalIgnoreCase))
                return;

            if (isExistingHouse)
            {
                SwapBroughtBed(homeLoc, profile, palette, desiredBedQid, existingBed);
                return;
            }

            // Only replace the mod-owned bed after creating and finding a clear slot for the themed replacement
            if (homeLoc is not DecoratableLocation decorForSwap)
                return;

            if (ItemRegistry.Create(desiredBedQid, allowNull: true) is not BedFurniture themedBed)
                return;

            int tw = Math.Max(wantsDouble ? 3 : 2, Math.Max(themedBed.getTilesWide(), themedBed.boundingBox.Width / 64));
            int th = Math.Max(3, Math.Max(themedBed.getTilesHigh(), themedBed.boundingBox.Height / 64));
            bool isFh1 = isFh1Hint ?? GrownChildBuildingCatalogService.IsFarmHouse1Layout(decorForSwap);

            int mapW = decorForSwap.map?.Layers?.Count > 0 ? decorForSwap.map.Layers[0].LayerWidth : 30;
            int mapH = decorForSwap.map?.Layers?.Count > 0 ? decorForSwap.map.Layers[0].LayerHeight : 12;
            var candidates = BuildThemedBedCandidates(decorForSwap, isFh1, wantsDouble, existingBed.TileLocation, profile);
            for (int i = 0; i < candidates.Count; i++)
            {
                Vector2 spot = candidates[i];
                if (isFh1 && IsTileInvalidInFarmHouse1(decorForSwap, (int)spot.X, (int)spot.Y, tw, th, mapW, mapH, isWall: false))
                    continue;
                Rectangle probe = new((int)spot.X * 64, (int)spot.Y * 64, tw * 64, th * 64);
                if (!IsFloorRectClear(decorForSwap, (int)spot.X, (int)spot.Y, tw, th, probe, isPlacingRug: false, ignore: existingBed))
                    continue;

                RescuePlayerItemsFromFurniture(existingBed, profile.ChildNpcId);
                decorForSwap.furniture.Remove(existingBed);

                themedBed.TileLocation = spot;
                themedBed.boundingBox.Value = probe;
                themedBed.updateDrawPosition();
                themedBed.modData[GrownChildBuildingCatalogService.StarterDecorModDataKey] = "true";
                decorForSwap.furniture.Add(themedBed);
                return;
            }
            return;
        }

        if (isExistingHouse)
        {
            TryBringBedToExistingHouse(homeLoc, profile, palette, desiredBedQid);
            return;
        }
        if (homeLoc is not DecoratableLocation decor)
            return;

        bool isFh1Place = isFh1Hint ?? GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);
        int placeW = wantsDouble ? 3 : 2;
        int placeH = 3;
        int placeMapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : 30;
        int placeMapH = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerHeight : 12;
        var bedSpots = BuildThemedBedCandidates(decor, isFh1Place, wantsDouble, preferredExistingTile: preferredBedTile, profile);

        for (int i = 0; i < bedSpots.Count; i++)
        {
            Vector2 spot = bedSpots[i];
            if (isFh1Place && IsTileInvalidInFarmHouse1(decor, (int)spot.X, (int)spot.Y, placeW, placeH, placeMapW, placeMapH, isWall: false))
                continue;
            Rectangle probe = new((int)spot.X * 64, (int)spot.Y * 64, placeW * 64, placeH * 64);
            if (IsFloorRectClear(decor, (int)spot.X, (int)spot.Y, placeW, placeH, probe, isPlacingRug: false))
            {
                GrownChildBuildingCatalogService.TryAddStarterFurniture(decor, desiredBedQid, spot);
                return;
            }
        }
    }

    private static List<Vector2> BuildThemedBedCandidates(
        DecoratableLocation decor,
        bool isFh1,
        bool wantsDouble,
        Vector2? preferredExistingTile,
        GrownChildProfile? profile = null)
    {
        var list = new List<Vector2>(14);
        void AddUnique(Vector2 v)
        {
            if (!list.Contains(v))
                list.Add(v);
        }

        if (preferredExistingTile.HasValue)
        {
            if (wantsDouble && preferredExistingTile.Value.X > 1)
                AddUnique(new Vector2(preferredExistingTile.Value.X - 1, preferredExistingTile.Value.Y));
            AddUnique(preferredExistingTile.Value);
        }

        // v9.5.0: the bed is part of the child's layout plan (B/C/D); legacy plan A keeps the proven spots below.
        var plan = ResolveLayoutPlan(profile);
        if (!plan.IsLegacy)
        {
            int planMapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : (isFh1 ? 30 : 13);
            InteriorLayoutKind planKind = isFh1
                ? InteriorLayoutKind.FarmHouse1MultiRoom
                : GrownChildInteriorGeometryScanner.Scan(decor).LayoutKind;
            AddPlanBedCandidates(planKind, planMapW, wantsDouble, plan, AddUnique);
        }

        if (isFh1)
        {
            if (wantsDouble)
            {
                AddUnique(new Vector2(23, 4));
                AddUnique(new Vector2(24, 4));
                AddUnique(new Vector2(22, 4));
                AddUnique(new Vector2(25, 4));
                AddUnique(new Vector2(21, 4));
            }
            else
            {
                AddUnique(new Vector2(24, 4));
                AddUnique(new Vector2(23, 4));
                AddUnique(new Vector2(25, 4));
                AddUnique(new Vector2(22, 4));
            }
            return list;
        }

        // Check universal scanner Bedroom room for custom/relocated layouts before falling back to Shed spots
        var blueprint = GrownChildInteriorGeometryScanner.Scan(decor);
        var bedRoom = blueprint.FindPrimaryRoom(InteriorRoomRole.Bedroom);
        if (bedRoom != null && bedRoom.Bounds != Rectangle.Empty && blueprint.LayoutKind != InteriorLayoutKind.ShedSingleRoom)
        {
            int topY = bedRoom.Bounds.Top;
            int centerX = bedRoom.Bounds.Left + Math.Max(0, (bedRoom.Bounds.Width - (wantsDouble ? 3 : 2)) / 2);
            AddUnique(new Vector2(centerX, topY));
            AddUnique(new Vector2(bedRoom.Bounds.Left + 1, topY));
            AddUnique(new Vector2(Math.Max(1, bedRoom.Bounds.Right - (wantsDouble ? 3 : 2)), topY));
        }

        if (wantsDouble)
        {
            AddUnique(new Vector2(9, 4));
            AddUnique(new Vector2(8, 4));
            AddUnique(new Vector2(10, 4));
        }
        else
        {
            AddUnique(new Vector2(10, 4));
            AddUnique(new Vector2(9, 4));
            AddUnique(new Vector2(8, 4));
        }

        return list;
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
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
        {
            report = "Child is not independent yet.";
            return false;
        }
        if (chargeSavings && !IsDecorEnabled())
        {
            report = "EnableChildFullHomeDecoration is disabled.";
            return false;
        }

        var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out var cottage);
        if (homeLoc == null)
        {
            report = isExistingHouse
                ? "Existing house interior location is not ready."
                : "Child cottage interior is not ready.";
            return false;
        }

        profile.InstalledDecorStepIds ??= new List<string>();
        string themeId = EnsureThemeAssigned(profile, persist: false);
        var palette = GrownChildDecorThemes.GetOrDefault(themeId);

        // Organic cadence: 1 piece per morning whenever savings allow (v8.9.3 reduced from 2 days -> 1 day)
        if (!bypassCooldown
            && _lastDecorTotalDayByChild.TryGetValue(profile.ChildNpcId, out int lastDay)
            && (Game1.Date.TotalDays - lastDay) < 1)
        {
            report = "Decor 1-day pacing cooldown active.";
            return false;
        }

        // First milestone: Wallpaper & Flooring (150g + operating reserve) — cottage only; existing houses preserve player walls/floors!
        if (!isExistingHouse && !profile.AppliedWallpaperAndFloor)
        {
            int wallReserve = chargeSavings
                ? Math.Max(WallpaperReserveGold, GetOperatingReserveGold(profile)) + GrownChildEconomyService.GetCommittedConstructionGold(profile)
                : 0;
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

        DecoratableLocation? decor = homeLoc as DecoratableLocation;
        bool isBig = isExistingHouse
            || profile.BigCottageUpgraded
            || GrownChildBuildingCatalogService.IsBigChildCottage(cottage)
            || (decor != null && GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor));

        int installedCount = profile.InstalledDecorStepIds.Count;
        if (!isBig && !allowStarterCapOverride && installedCount >= StarterCottageDecorSteps)
        {
            report = $"Starter Cottage decor complete ({installedCount}/{StarterCottageDecorSteps}); saving for Big Cottage!";
            return false;
        }

        // v9.5.0 (dynamic layouts): the very first decoration picks this child's seeded plan and moves the starter bed /
        // placeholders to it (by day; never while a farmer is inside unless it is an explicit QA command). Validated by
        // BFS and rolled back to the starter layout if nothing fits.
        if (installedCount == 0 && !HasAssignedLayoutPlan(profile)
            && (allowStarterCapOverride || !GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(homeLoc)))
        {
            RefreshExistingAutoDecor(profile, out string firstLayoutReport, "[GrownChildren][Decor][FirstLayout]", newLayout: true, applyWalls: false);
            ModEntry.ModMonitor?.Log($"[GrownChildren][Decor][FirstLayout] {firstLayoutReport}", LogLevel.Trace);
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        // v9.3.11 (D5): decor also keeps approved-but-unpaid construction money (Big Cottage / Coop / Barn) untouched
        int operatingReserve = chargeSavings
            ? GetOperatingReserveGold(profile) + GrownChildEconomyService.GetCommittedConstructionGold(profile)
            : 0;

        foreach (var step in DecorSteps)
        {
            if (profile.InstalledDecorStepIds.Contains(step.StepId, StringComparer.OrdinalIgnoreCase))
                continue;
            if (step.RequiresBigCottage && !isBig)
                continue;
            if (chargeSavings && profile.SavingsGold < step.CostGold + operatingReserve)
                continue;
            // v9.4.1: furniture is a treat, it never swallows most of the savings
            if (chargeSavings && !GrownChildEconomyService.CanAffordOptionalPurchase(profile, step.CostGold, GrownChildEconomyService.FurnitureSavingsPercent))
                continue;
            // v9.4.1: after a piece that weighs on the purse the child waits some days before the next one; small ones still come daily
            if (chargeSavings && !bypassCooldown && step.CostGold * 10L > profile.SavingsGold
                && _lastDecorTotalDayByChild.TryGetValue(profile.ChildNpcId, out int lastPieceDay)
                && Game1.Date.TotalDays - lastPieceDay < CostlyPieceWaitDays)
            {
                continue;
            }

            // v9.3.10 (C2d) / v9.4.0 (Phase 2B): "all or nothing" atomic Claude vignette placement — snapshot the furniture list
            // so a step whose required vignette pieces do not fit completely is rolled back cleanly and not charged.
            var furnitureBefore = new HashSet<Furniture>(homeLoc.furniture, ReferenceEqualityComparer.Instance);
            var outcome = TryInstallDecorStepViaVignettes(
                homeLoc,
                profile,
                palette,
                step.StepId,
                isExistingHouse,
                isBig);

            // v8.9.2 / v9.3.4 Strict physical verification: never charge or announce a TV unless a real TV object was placed
            bool tvMissing = string.Equals(step.StepId, "step_08_living_tv", StringComparison.OrdinalIgnoreCase)
                && !homeLoc.furniture.Any(f => f is TV && !furnitureBefore.Contains(f));

            if (outcome.RequiredExpected <= 0 || outcome.RequiredPlaced < outcome.RequiredExpected || outcome.PlacedCount <= 0 || tvMissing)
            {
                if (outcome.PlacedCount > 0 || homeLoc.furniture.Count != furnitureBefore.Count)
                {
                    RollbackPartialDecorStep(homeLoc, furnitureBefore);
                    if (isExistingHouse)
                        GrownChildTerritoryHelper.InvalidateReachabilityCache(homeLoc.NameOrUniqueName);
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren][Decor] Step '{step.StepId}' for '{profile.DisplayName}' only fit {outcome.RequiredPlaced}/{outcome.RequiredExpected} required piece(s) in '{homeLoc.NameOrUniqueName}': rolled back (not charged), trying the next eligible step.",
                        LogLevel.Trace);
                }
                continue;
            }

            if (isExistingHouse)
                GrownChildTerritoryHelper.InvalidateReachabilityCache(homeLoc.NameOrUniqueName);

            profile.InstalledDecorStepIds.Add(step.StepId);
            MarkDecorEngineV2(homeLoc);
            _lastDecorTotalDayByChild[profile.ChildNpcId] = Game1.Date.TotalDays;

            string stepLabel = I18n.Get(step.LabelI18nKey);
            if (chargeSavings)
            {
                profile.SavingsGold = Math.Max(0, profile.SavingsGold - step.CostGold);
                GrownChildEconomyService.Instance.RecordLedgerTransaction(
                    profile,
                    -step.CostGold,
                    "buy_decor",
                    LedgerWords.Of(step.LabelI18nKey),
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

            report = $"Installed '{step.StepId}' ({step.ZoneLabel}) [{string.Join(", ", outcome.PlacedLog)}] in '{homeLoc.NameOrUniqueName}' ({profile.InstalledDecorStepIds.Count}/{TotalDecorSteps}).";
            return true;
        }

        report = $"No eligible decor step available right now ({profile.InstalledDecorStepIds.Count}/{TotalDecorSteps}, BigCottage={isBig}, ExistingHouse={isExistingHouse}, Savings={profile.SavingsGold}g).";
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
                int maxPlots = terrLoc != null
                    && (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
                        || (profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty))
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

            // v9.4.1 The next planting is always kept aside, also while the garden is full or resting in winter: otherwise
            // the reserve vanished the day everything was planted, the purse was emptied on extras and the next season
            // started without a single coin for seeds (odd jobs and loan requests).
            if (profile.IsFarmer)
            {
                string replantSeason = Game1.IsWinter && !allSeason ? "spring" : (Game1.IsWinter ? "summer" : (Game1.currentSeason ?? "spring"));
                int replantSeed = GrownChildEconomyService.GetCheapestSeasonalSeedPrice(replantSeason, isJojaMart: false, owner);
                int gardenPlots = Math.Max(4, GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(profile));
                reserve = Math.Max(reserve, Math.Clamp(gardenPlots * replantSeed, MinReplantReserveGold, MaxReplantReserveGold));
            }
        }

        // 2. Rancher Coop reserve (after wallpaper/floor is applied or in an existing house) + starter animal purchase reserve (all ranching professions)
        if (profile.IsRancher && (profile.AppliedWallpaperAndFloor || UsesExistingPlayerHouse(profile))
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

        // 3. Fisher Fiberglass Rod reserve (after wallpaper/floor or in an existing house + 2 basic furniture steps)
        if (profile.IsFisher && (profile.AppliedWallpaperAndFloor || UsesExistingPlayerHouse(profile))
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
    /// <summary>Gold a farmer always keeps for the next planting (v9.4.1).</summary>
    private const int MinReplantReserveGold = 250;
    private const int MaxReplantReserveGold = 1000;

    private static int ReinstallSpecificSteps(
        DecoratableLocation decor,
        GrownChildProfile profile,
        GrownChildDecorTheme palette,
        IReadOnlyList<string> stepIds,
        bool isBig,
        int maxPieces)
    {
        int placedTotal = 0;
        var orderedSet = new HashSet<string>(stepIds, StringComparer.OrdinalIgnoreCase);

        foreach (var step in DecorSteps)
        {
            // v9.3.10 (C2b): never re-create more pieces than were physically removed right before the reinstall
            if (placedTotal >= maxPieces)
                break;
            if (!orderedSet.Contains(step.StepId))
                continue;
            if (step.RequiresBigCottage && !isBig)
                continue;

            var outcome = TryInstallDecorStepViaVignettes(
                decor,
                profile,
                palette,
                step.StepId,
                isExistingHouse: false,
                isBigLayout: isBig,
                maxPieces: maxPieces - placedTotal);
            placedTotal += outcome.PlacedCount;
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

        var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out _);
        if (homeLoc == null)
        {
            report = isExistingHouse ? "Existing house interior not found." : "Cottage interior not found.";
            return 0;
        }

        var toRemove = homeLoc.furniture
            .Where(f => f != null
                && f.modData != null
                && f.modData.TryGetValue(AutoDecorModDataKey, out string? oid)
                && string.Equals(oid, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var f in toRemove)
        {
            // v9.3.10 (C2c): an item the player left on the piece goes to the Lost and Found instead of vanishing
            RescuePlayerItemsFromFurniture(f, profile.ChildNpcId);
            homeLoc.furniture.Remove(f);
        }

        if (isExistingHouse && toRemove.Count > 0)
            GrownChildTerritoryHelper.InvalidateReachabilityCache(homeLoc.NameOrUniqueName);

        if (resetStepProgress)
        {
            profile.InstalledDecorStepIds.Clear();
            if (!isExistingHouse)
                profile.AppliedWallpaperAndFloor = false;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        report = $"Removed {toRemove.Count} auto-decorated piece(s) from '{homeLoc.NameOrUniqueName}' (0 player furniture touched).";
        return toRemove.Count;
    }

    // v9.4.0 Phase 2B: All room/vignette placements live in GrownChildHomeDecorService.Vignettes.cs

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

        // v9.3.10 (C2g): solid pieces never land on a farmer or a character standing inside the cottage
        if (!isPlacingRug)
        {
            Rectangle tileRect = new(tx, ty, tilesW, tilesH);
            foreach (var farmer in decor.farmers)
            {
                if (farmer != null && tileRect.Contains(farmer.TilePoint))
                    return false;
            }
            if (decor.characters != null)
            {
                for (int i = 0; i < decor.characters.Count; i++)
                {
                    var ch = decor.characters[i];
                    if (ch != null && tileRect.Contains(ch.TilePoint))
                        return false;
                }
            }
        }

        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.3.4 Dynamic BFS-Safe Placement Engine for Existing Houses (UsesExistingHouse == true)
    // ─────────────────────────────────────────────────────────────────────────

    private static readonly Point[] ExistingCardinalOffsets =
    {
        new(0, 1), new(1, 0), new(-1, 0), new(0, -1)
    };

    /// <summary>
    /// Verifies that placing a solid furniture footprint <c>[tx..tx+tw-1] x [ty..ty+th-1]</c> leaves all remaining
    /// tiles of <paramref name="indoorReach"/> in a single 4-connected BFS component (never blocking hallways/rooms).
    /// </summary>
    private static bool PreservesIndoorConnectivity(
        HashSet<Point> indoorReach,
        int tx,
        int ty,
        int tilesW,
        int tilesH,
        Point exitTile)
    {
        int footprintCount = tilesW * tilesH;
        int expectedRemaining = indoorReach.Count - footprintCount;
        if (expectedRemaining <= 0)
            return false;

        bool IsBlocked(Point p) => p.X >= tx && p.X < tx + tilesW && p.Y >= ty && p.Y < ty + tilesH;

        Point start = Point.Zero;
        int bestDistSq = int.MaxValue;
        foreach (Point p in indoorReach)
        {
            if (IsBlocked(p))
                continue;
            if (exitTile == Point.Zero)
            {
                start = p;
                break;
            }
            int dx = p.X - exitTile.X;
            int dy = p.Y - exitTile.Y;
            int dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                start = p;
            }
        }
        if (start == Point.Zero)
            return false;

        var visited = new HashSet<Point>(expectedRemaining) { start };
        var queue = new Queue<Point>(expectedRemaining);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            Point cur = queue.Dequeue();
            for (int i = 0; i < ExistingCardinalOffsets.Length; i++)
            {
                Point next = new(cur.X + ExistingCardinalOffsets[i].X, cur.Y + ExistingCardinalOffsets[i].Y);
                if (IsBlocked(next) || visited.Contains(next) || !indoorReach.Contains(next))
                    continue;
                visited.Add(next);
                queue.Enqueue(next);
            }
        }

        return visited.Count == expectedRemaining;
    }

    private static void NotifyParentDecorUpdate(GrownChildProfile profile, string itemLabel)
    {
        GrownChildEconomyService.Instance.QueueChildNewsToShare(profile, itemLabel);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.4.0 Phase 2C — QA Preview / Refresh (Vignette Engine V2) & Soft Migration
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Removes ONLY mod-owned decor (AutoDecorModDataKey / StarterDecorModDataKey) from the house, rescuing any player item
    /// resting on it first. Never moves or deletes player furniture, chests, machines, rugs or placed objects.
    /// Vanilla starter windows (solely StarterDecorModDataKey) are kept as baseline cottage fixtures (Shed has no window step).
    /// </summary>
    private static int ClearAllModDecorForQa(GameLocation homeLoc, GrownChildProfile profile, out Vector2? previousBedTile)
    {
        previousBedTile = null;
        if (homeLoc.furniture == null)
            return 0;

        bool existingHouse = UsesExistingPlayerHouse(profile);
        var toRemove = new List<Furniture>();
        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            var f = homeLoc.furniture[i];
            if (f?.modData == null)
                continue;
            // v9.5.0: only THIS child's auto decor (IsAutoDecorOfChild) — a sibling's pieces in a shared house are never touched
            bool isAuto = IsAutoDecorOfChild(f, profile.ChildNpcId);
            // Starter placeholders only exist in the mod's own cottages; in a player's existing house they are player property.
            bool isStarter = !existingHouse && f.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey);
            if (!isAuto && !isStarter)
                continue;
            if (!isAuto && isStarter && f.furniture_type.Value == Furniture.window)
                continue;
            if (f is BedFurniture && !previousBedTile.HasValue)
                previousBedTile = f.TileLocation;
            toRemove.Add(f);
        }

        int removed = 0;
        for (int i = 0; i < toRemove.Count; i++)
        {
            var f = toRemove[i];
            RescuePlayerItemsFromFurniture(f, profile.ChildNpcId);
            if (homeLoc.furniture.Remove(f))
                removed++;
        }
        return removed;
    }

    private static GrownChildProfile? ResolvePreviewTargetProfile(string? childArg)
    {
        if (!string.IsNullOrWhiteSpace(childArg))
            return GrownChildIndependenceService.ResolveTargetProfile(childArg);

        var current = Game1.currentLocation;
        GrownChildProfile? firstWithHouse = null;
        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (p == null || !p.IsIndependent)
                continue;
            var loc = ResolveHomeInteriorLocation(p, out _, out _);
            if (loc == null)
                continue;
            firstWithHouse ??= p;
            if (current != null && (ReferenceEquals(loc, current)
                || (string.Equals(loc.NameOrUniqueName, current.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(loc.mapPath?.Value ?? string.Empty, current.mapPath?.Value ?? string.Empty, StringComparison.OrdinalIgnoreCase))))
            {
                return p;
            }
        }
        return firstWithHouse ?? GrownChildIndependenceService.ResolveTargetProfile(null);
    }

    private bool RunDecorPreview(GrownChildProfile profile, string themeId, GrownChildDecorTheme palette, bool forceWalls, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }
        if (profile == null || !profile.IsIndependent)
        {
            report = "Child is not independent yet.";
            return false;
        }

        var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out var cottage);
        if (homeLoc == null)
        {
            report = isExistingHouse ? "Existing house interior location not found." : "Cottage interior DecoratableLocation not found.";
            return false;
        }

        var blueprint = GrownChildInteriorGeometryScanner.Scan(homeLoc, profile.ChildNpcId);
        if (!blueprint.IsValid)
        {
            report = $"Interior blueprint unsupported/invalid for '{homeLoc.NameOrUniqueName}'.";
            return false;
        }

        int removed = ClearAllModDecorForQa(homeLoc, profile, out Vector2? previousBedTile);

        bool appliedWalls = false;
        if (!isExistingHouse || forceWalls)
        {
            if (homeLoc is DecoratableLocation decorWalls)
            {
                ApplyWallpaperAndFloorAllRooms(decorWalls, palette, out _);
                appliedWalls = true;
            }
        }

        EnsureThemedBedInHome(homeLoc, profile, palette, isExistingHouse, isFh1Hint: null, preferredBedTile: previousBedTile);

        bool isBig = isExistingHouse
            || profile.BigCottageUpgraded
            || GrownChildBuildingCatalogService.IsBigChildCottage(cottage)
            || (homeLoc is DecoratableLocation decorBig && GrownChildBuildingCatalogService.IsFarmHouse1Layout(decorBig))
            || blueprint.LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom;

        int eligibleSteps = 0;
        int installedSteps = 0;
        var failedSteps = new List<string>();

        foreach (var step in DecorSteps)
        {
            if (step.RequiresBigCottage && !isBig)
                continue;
            eligibleSteps++;
            var furnitureBefore = new HashSet<Furniture>(homeLoc.furniture, ReferenceEqualityComparer.Instance);
            var outcome = TryInstallDecorStepViaVignettes(homeLoc, profile, palette, step.StepId, isExistingHouse, isBig);
            bool tvMissing = string.Equals(step.StepId, "step_08_living_tv", StringComparison.OrdinalIgnoreCase)
                && !homeLoc.furniture.Any(f => f is TV && !furnitureBefore.Contains(f));
            if (outcome.RequiredExpected <= 0 || outcome.RequiredPlaced < outcome.RequiredExpected || outcome.PlacedCount <= 0 || tvMissing)
            {
                RollbackPartialDecorStep(homeLoc, furnitureBefore);
                failedSteps.Add(step.StepId);
            }
            else
            {
                installedSteps++;
            }
        }

        if (isExistingHouse)
            GrownChildTerritoryHelper.InvalidateReachabilityCache(homeLoc.NameOrUniqueName);

        if (GrownChildMiniFarmService.GetOwnedIndoorPots(homeLoc, profile.ChildNpcId).Count > 0)
            GrownChildMiniFarmService.EnsureIndoorGardenPots(homeLoc, profile);

        MarkDecorEngineV2(homeLoc);

        string roomsDesc = blueprint.Rooms.Count > 0
            ? string.Join(", ", blueprint.Rooms.Select(r => $"{r.RoomId}:{r.Role}"))
            : "none";
        Furniture? centre = homeLoc.furniture.FirstOrDefault(f => f != null && f.modData != null && f.modData.ContainsKey(AutoDecorModDataKey)
            && string.Equals(f.QualifiedItemId, palette.CentrepieceId, StringComparison.OrdinalIgnoreCase));
        string centreDesc = centre != null
            ? $"{palette.CentrepieceId}@({(int)centre.TileLocation.X},{(int)centre.TileLocation.Y})"
            : $"not placed ({palette.CentrepieceId})";
        var potsNow = GrownChildMiniFarmService.GetOwnedIndoorPots(homeLoc, profile.ChildNpcId);
        string potsDesc = potsNow.Count > 0
            ? string.Join(" ", potsNow.Select(p => $"({(int)p.Tile.X},{(int)p.Tile.Y})"))
            : "none";
        string wallDesc = appliedWalls ? "Applied" : (isExistingHouse ? "Preserved(existing house)" : "Skipped");

        report = $"Preview theme '{themeId}' ({GetLocalizedThemeName(themeId)}) on '{profile.DisplayName}' house '{homeLoc.NameOrUniqueName}'"
            + $" | Layout={blueprint.LayoutKind} ({blueprint.MapWidth}x{blueprint.MapHeight})"
            + $" | Rooms=[{roomsDesc}]"
            + $" | Steps={installedSteps}/{eligibleSteps} eligible (of {TotalDecorSteps})"
            + (failedSteps.Count > 0 ? $" failed=[{string.Join(",", failedSteps)}]" : string.Empty)
            + $" | CentrepieceId={centreDesc}"
            + $" | IndoorPot={potsDesc}"
            + $" | Walls={wallDesc}"
            + $" | RemovedOldModPieces={removed}"
            + " | PlayerFurnitureTouched=0";
        return true;
    }

    /// <summary>
    /// v9.4.0 (Phase 2C) / v9.5.0 (dynamic layouts): cleanly re-decorates a child house with the vignette V2 engine,
    /// preserving its DecorThemeId and exactly its already earned InstalledDecorStepIds. With <paramref name="newLayout"/>
    /// the layout generation is bumped and the seeded plans are tried in order; each attempt is validated (every earned step
    /// re-fits + full-house BFS targets) and rolled back if it fails, so the previous furniture survives when nothing fits.
    /// Only this child's mod-owned pieces are removed (player items rescued to the Lost and Found). Host-only.
    /// Used by `vb_gc_decor refresh`, theme changes, the first decoration and the one-time morning layout migration.
    /// </summary>
    private static bool RefreshExistingAutoDecor(
        GrownChildProfile profile,
        out string report,
        string logPrefix = "[GrownChildren][Decor]",
        bool newLayout = true,
        bool applyWalls = true)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return false;
        }
        if (!profile.IsIndependent)
        {
            report = $"'{profile.DisplayName}' does not have a cottage yet.";
            return false;
        }

        var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out var cottage);
        if (homeLoc == null)
        {
            report = isExistingHouse ? "Existing house interior not found." : "Cottage interior not found.";
            return false;
        }

        string themeId = EnsureThemeAssigned(profile, persist: false);
        var palette = GrownChildDecorThemes.GetOrDefault(themeId);
        var stepSnapshot = (profile.InstalledDecorStepIds ?? new List<string>()).ToList();

        bool isBig = isExistingHouse
            || profile.BigCottageUpgraded
            || GrownChildBuildingCatalogService.IsBigChildCottage(cottage)
            || (homeLoc is DecoratableLocation decorBig && GrownChildBuildingCatalogService.IsFarmHouse1Layout(decorBig))
            || GrownChildInteriorGeometryScanner.Scan(homeLoc, profile.ChildNpcId).LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom;

        var wanted = new HashSet<string>(stepSnapshot, StringComparer.OrdinalIgnoreCase);
        int eligibleSteps = CountEligibleEarnedSteps(wanted, isBig);

        // Transaction snapshot: the exact furniture list + every reachability target of the house as it is now.
        var furnitureSnapshot = homeLoc.furniture.Where(f => f != null).ToList();
        var baselineTargets = EvaluateLayoutTargets(homeLoc, profile.ChildNpcId);
        string previousPlanId = profile.DecorLayoutPlanId ?? string.Empty;
        char? previousPlan = HasAssignedLayoutPlan(profile) ? ResolveLayoutPlan(profile).Id : null;

        bool appliedWalls = false;
        // Economy: a re-layout only RE-TINTS walls/floors the child already paid for (150g milestone); it never gifts them
        if (applyWalls && !isExistingHouse && profile.AppliedWallpaperAndFloor && homeLoc is DecoratableLocation decor)
        {
            if (ApplyWallpaperAndFloorAllRooms(decor, palette, out _))
                appliedWalls = true;
        }

        List<char> planOrder;
        if (newLayout)
        {
            profile.DecorLayoutGeneration = Math.Max(0, profile.DecorLayoutGeneration) + 1;
            planOrder = BuildLayoutPlanOrder(profile, previousPlan);
        }
        else
        {
            planOrder = new List<char> { ResolveLayoutPlan(profile).Id };
        }

        LayoutPassResult? committed = null;
        int removed = -1;
        var rejected = new List<string>(planOrder.Count);
        for (int i = 0; i < planOrder.Count; i++)
        {
            profile.DecorLayoutPlanId = planOrder[i].ToString();
            var pass = RunLayoutPass(homeLoc, profile, palette, isExistingHouse, isBig, wanted);
            if (removed < 0)
                removed = pass.Removed;

            string reason;
            bool stepsOk = pass.ReinstalledSteps >= eligibleSteps;
            if (!stepsOk)
            {
                reason = $"steps {pass.ReinstalledSteps}/{eligibleSteps}";
            }
            else if (!AreLayoutTargetsPreserved(baselineTargets, EvaluateLayoutTargets(homeLoc, profile.ChildNpcId), out string failedKey))
            {
                reason = $"bfs {failedKey}";
            }
            else
            {
                committed = pass;
                break;
            }

            rejected.Add($"{planOrder[i]}({reason})");
            RestoreFurnitureSnapshot(homeLoc, furnitureSnapshot);
        }

        if (committed == null)
        {
            // Nothing fit: the house keeps its previous furniture untouched (snapshot restored above).
            profile.DecorLayoutPlanId = string.IsNullOrWhiteSpace(previousPlanId) ? "A" : previousPlanId;
        }

        if (isExistingHouse)
            GrownChildTerritoryHelper.InvalidateReachabilityCache(homeLoc.NameOrUniqueName);

        if (GrownChildMiniFarmService.GetOwnedIndoorPots(homeLoc, profile.ChildNpcId).Count > 0)
            GrownChildMiniFarmService.EnsureIndoorGardenPots(homeLoc, profile);

        MarkDecorEngineV2(homeLoc);

        // (AppliedWallpaperAndFloor is only ever set by the paid TryApplyWallpaperAndFloor milestone)
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        var potsNow = GrownChildMiniFarmService.GetOwnedIndoorPots(homeLoc, profile.ChildNpcId);
        string potsDesc = potsNow.Count > 0
            ? string.Join(" ", potsNow.Select(p => $"({(int)p.Tile.X},{(int)p.Tile.Y})"))
            : "none";
        string wallDesc = appliedWalls ? "Applied" : (isExistingHouse ? "Preserved(existing house)" : "Skipped");

        report = $"Refreshed '{profile.DisplayName}' house '{homeLoc.NameOrUniqueName}' (EngineV2)"
            + $" | Theme={themeId}"
            + $" | Plan={profile.DecorLayoutPlanId} Gen={profile.DecorLayoutGeneration}"
            + (committed == null ? " (no plan fit: previous furniture restored)" : string.Empty)
            + (rejected.Count > 0 ? $" rejected=[{string.Join(",", rejected)}]" : string.Empty)
            + $" | RemovedOldModPieces={Math.Max(0, removed)}"
            + $" | ReinstalledSteps={(committed?.ReinstalledSteps ?? 0)}/{stepSnapshot.Count}"
            + (committed != null && committed.MissedSteps.Count > 0 ? $" missed=[{string.Join(",", committed.MissedSteps)}]" : string.Empty)
            + $" | Pieces={(committed?.PlacedPieces ?? 0)}"
            + $" | Walls={wallDesc}"
            + $" | IndoorPot={potsDesc}"
            + " | PlayerFurnitureTouched=0";
        ModEntry.ModMonitor?.Log($"{logPrefix} {report}", committed == null ? LogLevel.Debug : LogLevel.Trace);
        return committed != null;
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
                var pal = GrownChildDecorThemes.GetOrDefault(id);
                lines.Add($"  {i + 1,2}. {id,-18} -> {GetLocalizedThemeName(id)} (LivingW/F={pal.LivingWallId}/{pal.LivingFloorId}, BedW/F={pal.BedroomWallId}/{pal.BedroomFloorId}, KitchenF={pal.KitchenFloorId}, Rug={pal.LivingRugLargeId}, Table={pal.CoffeeTableId}, Bed={pal.DoubleBedId})");
            }
            report = string.Join(Environment.NewLine, lines);
            return true;
        }

        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        if (sub == "preview")
        {
            if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
            string rawTheme = args.Length > 1 ? args[1] : string.Empty;
            if (!TryResolveThemeId(rawTheme, out string resolvedTheme))
            {
                report = $"Invalid theme '{rawTheme}'. Usage: vb_gc_decor preview <1..{AllThemeIds.Length}|themeId> [childNpcId] [--force-walls]";
                return false;
            }
            bool forceWalls = args.Any(a => string.Equals(a, "--force-walls", StringComparison.OrdinalIgnoreCase));
            string? previewChildArg = null;
            for (int ai = 2; ai < args.Length; ai++)
            {
                string a = args[ai];
                if (string.IsNullOrWhiteSpace(a) || a.StartsWith("--", StringComparison.Ordinal))
                    continue;
                previewChildArg = a;
                break;
            }
            var previewProfile = ResolvePreviewTargetProfile(previewChildArg);
            if (previewProfile == null)
            {
                report = "No promoted grown child with a house found. Promote one first.";
                return false;
            }
            if (!previewProfile.IsIndependent)
            {
                report = $"'{previewProfile.DisplayName}' does not have a cottage yet.";
                return false;
            }
            var previewPalette = GrownChildDecorThemes.GetOrDefault(resolvedTheme);
            return RunDecorPreview(previewProfile, resolvedTheme, previewPalette, forceWalls, out report);
        }

        if (sub == "refresh")
        {
            if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
            string? refreshChildArg = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : null;
            var refreshProfile = GrownChildIndependenceService.ResolveTargetProfile(refreshChildArg);
            if (refreshProfile == null)
            {
                report = "No promoted grown child found. Promote one first.";
                return false;
            }
            return RefreshExistingAutoDecor(refreshProfile, out report);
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
                var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out var cottage);
                bool isBig = isExistingHouse
                    || profile.BigCottageUpgraded
                    || GrownChildBuildingCatalogService.IsBigChildCottage(cottage)
                    || (homeLoc is DecoratableLocation decLoc && GrownChildBuildingCatalogService.IsFarmHouse1Layout(decLoc));
                string layoutDesc;
                if (isExistingHouse)
                {
                    int bfsCount = homeLoc != null ? GrownChildTerritoryHelper.GetReachableIndoorTiles(homeLoc).Count : 0;
                    layoutDesc = $"ExistingHouse ({homeLoc?.NameOrUniqueName ?? profile.AssignedCottageIndoorsName}, {bfsCount} BFS floor tiles)";
                }
                else
                {
                    bool isFh1 = homeLoc is DecoratableLocation d && GrownChildBuildingCatalogService.IsFarmHouse1Layout(d);
                    layoutDesc = isFh1 ? "FarmHouse1 (30x12 + Real Kitchen)" : "Shed (13x14)";
                }
                string wallDesc = isExistingHouse ? "Preserved (ExistingHouse)" : profile.AppliedWallpaperAndFloor.ToString();
                int maxNow = isBig ? TotalDecorSteps : StarterCottageDecorSteps;
                report = $"'{profile.DisplayName}' ({profile.ChildNpcId}) | Theme={themeId} ({themeName}) | Layout={layoutDesc} | Wallpaper&Floor={wallDesc} | Installed={profile.InstalledDecorStepIds?.Count ?? 0}/{TotalDecorSteps} (CurrentMax={maxNow}) | LayoutPlan={(HasAssignedLayoutPlan(profile) ? profile.DecorLayoutPlanId : "A(legacy, unassigned)")} Gen={profile.DecorLayoutGeneration} | Savings={profile.SavingsGold}g";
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

                var homeLoc = ResolveHomeInteriorLocation(profile, out bool isExistingHouse, out _);
                if (homeLoc == null)
                {
                    report = isExistingHouse
                        ? "Existing house interior location not found."
                        : "Cottage interior DecoratableLocation not found.";
                    return false;
                }

                if (!isExistingHouse && homeLoc is not DecoratableLocation)
                {
                    report = "Cottage interior DecoratableLocation not found.";
                    return false;
                }

                // v9.5.0: a theme change re-lays the WHOLE house with a new seeded plan (transactional; only this child's
                // decor is replaced, player items rescued, previous furniture restored if no plan fits).
                string previousTheme = profile.DecorThemeId ?? string.Empty;
                profile.DecorThemeId = resolvedTheme;
                bool relaid = RefreshExistingAutoDecor(profile, out string relayoutReport, "[GrownChildren][Decor][ThemeChange]", newLayout: true, applyWalls: true);
                if (!relaid && !string.IsNullOrWhiteSpace(previousTheme))
                {
                    // The previous furniture was restored: keep the theme (and cottage walls/floors) consistent with it
                    profile.DecorThemeId = previousTheme;
                    if (!isExistingHouse && profile.AppliedWallpaperAndFloor && homeLoc is DecoratableLocation decorRevert)
                        ApplyWallpaperAndFloorAllRooms(decorRevert, GrownChildDecorThemes.GetOrDefault(previousTheme), out _);
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }

                report = relaid
                    ? $"Switched '{profile.DisplayName}' decor theme -> '{resolvedTheme}' ({GetLocalizedThemeName(resolvedTheme)}) with a new layout. {relayoutReport}"
                    : $"Theme '{resolvedTheme}' could not be laid out in '{homeLoc.NameOrUniqueName}' without blocking a path; kept theme '{profile.DecorThemeId}'. {relayoutReport}";
                return relaid;
            }

            case "step":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                return TryInstallNextDecorStep(profile, bypassCooldown: true, freeForQa: true, out report);
            }

            case "all":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                if (!UsesExistingPlayerHouse(profile) && !profile.AppliedWallpaperAndFloor)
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
                report = "Usage: vb_gc_decor <status|list|preview <1..10|themeId> [childNpcId] [--force-walls]|refresh [childNpcId]|theme <1..10|themeId>|step|all|clear_auto> [childNpcId]";
                return false;
        }
    }
}
