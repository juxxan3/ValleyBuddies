using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMiniFarmService
{
    public static int GetMaxMiniFarmTilesForProfile(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile)) return 0;
        // v9.2.0 Colored "crops" zones: allow planting across all painted green crop plots
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            var cropZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops);
            int totalArea = 0;
            for (int i = 0; i < cropZones.Count; i++)
                totalArea += Math.Max(0, cropZones[i].Width * cropZones[i].Height);
            if (totalArea > 0)
                return Math.Max(24, totalArea);
        }
        if (profile.HasCustomMiniFarmZone)
        {
            Rectangle rect = profile.GetCustomMiniFarmRect();
            if (rect != Rectangle.Empty && rect.Width > 0 && rect.Height > 0)
                return Math.Max(24, rect.Width * rect.Height);
        }
        if (profile.BigCottageUpgraded || profile.GrowthStage >= 4) return 24;
        if (profile.GrowthStage >= 3) return 20;
        return 12;
    }

    internal static Vector2 FindNearestShippingBinTile(GameLocation? farm, Vector2 fromTile)
    {
        if (farm == null)
            return Vector2.Zero;

        Vector2 best = Vector2.Zero;
        float bestDistSq = float.MaxValue;

        if (farm.buildings != null)
        {
            foreach (var b in farm.buildings)
            {
                if (b == null || b.daysOfConstructionLeft.Value > 0)
                    continue;
                bool isBin = b is ShippingBin
                    || string.Equals(b.buildingType.Value, "Shipping Bin", StringComparison.OrdinalIgnoreCase);
                if (!isBin)
                    continue;

                Vector2 binCenter = new(b.tileX.Value + 1, b.tileY.Value + 1);
                float dSq = Vector2.DistanceSquared(fromTile, binCenter);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = binCenter;
                }
            }
        }

        // v13.0.0 The bin of the first day is a building like any other: its old place only counts on a farm that has no bin at all
        if (farm is Farm farmLoc && best == Vector2.Zero)
        {
            Vector2 starterBin = farmLoc.GetStarterShippingBinLocation();
            if (starterBin != Vector2.Zero)
            {
                float dSq = Vector2.DistanceSquared(fromTile, starterBin);
                if (dSq < bestDistSq)
                {
                    best = starterBin;
                    bestDistSq = dSq;
                }
            }
        }
        else if (GrownChildTerritoryHelper.IsAllSeasonTerritory(farm))
        {
            // Viewport-free scan of IslandWest Buildings layer for fixed ShippingBin action tile
            var bLayer = farm.map?.GetLayer("Buildings");
            if (bLayer != null)
            {
                for (int y = 0; y < bLayer.LayerHeight; y++)
                {
                    for (int x = 0; x < bLayer.LayerWidth; x++)
                    {
                        string? act = farm.doesTileHaveProperty(x, y, "Action", "Buildings");
                        if (!string.IsNullOrEmpty(act) && act.Contains("ShippingBin", StringComparison.OrdinalIgnoreCase))
                        {
                            Vector2 cand = new(x, y);
                            float dSq = Vector2.DistanceSquared(fromTile, cand);
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                best = cand;
                            }
                        }
                    }
                }
            }
        }

        return best;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Physical Step-by-Step Work Order Picker & Executor (v8.3.0 / v8.9.3)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>A garden of this size is worth looking for farther away, up to so many steps from the door, when the ground in front of the house is no good.</summary>
    private const int DecentGarden = 12, FarGarden = 9;

    /// <summary>A house with grass or rock all around finds fewer plants than this at that distance: then they walk a little more.</summary>
    private const int PoorGarden = 6, LastGarden = 14;

    private static readonly List<(int dx, int dy)>[] GardenOffsets = new List<(int dx, int dy)>[2];
    private static readonly (int Near, int Far)[] GardenRings = new (int Near, int Far)[2];

    /// <summary>How big the garden has to be already for the spot number <paramref name="i"/> not to matter any more.</summary>
    private static int GardenGoal(int i, int near, int far, int most) => i < near ? most : Math.Min(most, i < far ? DecentGarden : PoorGarden);

    /// <summary>
    /// v13.0.0 Where the garden goes, in order: the rows in front of the house and, from <paramref name="near"/> on, the ground around it, ring by ring.
    /// From <paramref name="far"/> on, the ground that is only used when there is almost nothing nearer.
    /// </summary>
    private static List<(int dx, int dy)> GardenSpots(int maxTiles, out int near, out int far)
    {
        int size = maxTiles >= 20 ? 1 : 0;
        if (GardenOffsets[size] is not { } spots)
        {
            spots = EnumerateMiniFarmCandidateOffsets(maxTiles);
            int front = spots.Count;
            AddGardenRing(spots, FarGarden);
            GardenRings[size] = (front, spots.Count);
            AddGardenRing(spots, LastGarden);
            GardenOffsets[size] = spots;
        }
        (near, far) = GardenRings[size];
        return spots;
    }

    private static void AddGardenRing(List<(int dx, int dy)> spots, int reach)
    {
        var known = new HashSet<(int dx, int dy)>(spots);
        var ring = new List<(int dx, int dy)>();
        for (int dy = -5; dy <= reach; dy++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                // never behind the house, where nobody sees it, nor on the way to the door
                if ((dy > 0 || Math.Abs(dx) >= 5) && dx != 0 && !known.Contains((dx, dy)))
                    ring.Add((dx, dy));
            }
        }
        spots.AddRange(ring.OrderBy(static at => at.dx * at.dx + at.dy * at.dy));
    }

    /// <summary>The two rows in front of the doors of a map, where nothing is planted. The house of the child has its own rule.</summary>
    private static List<Rectangle> DoorFronts(GameLocation place)
    {
        var fronts = new List<Rectangle>(place.buildings.Count);
        foreach (Building house in place.buildings)
        {
            if (house == null)
                continue;
            if (house.humanDoor.Value.X >= 0)
                fronts.Add(new Rectangle(house.tileX.Value + house.humanDoor.Value.X - 1, house.tileY.Value + house.humanDoor.Value.Y + 1, 3, 2));
            if (house.animalDoor.Value.X >= 0)
                fronts.Add(new Rectangle(house.tileX.Value + house.animalDoor.Value.X - 1, house.tileY.Value + house.animalDoor.Value.Y + 1, 3, 2));
        }
        return fronts;
    }

    private static bool IsInFrontOfADoor(List<Rectangle> fronts, Point tile)
    {
        for (int i = 0; i < fronts.Count; i++)
        {
            if (fronts[i].Contains(tile))
                return true;
        }
        return false;
    }

    /// <summary>
    /// v13.0.0 How many plants fit in the garden of a child: the soil that is ready and the soil that only has weeds on it. They buy as many seeds as this.
    /// </summary>
    internal static int CountGardenRoom(GameLocation farm, GrownChildProfile profile)
    {
        int most = GetMaxMiniFarmTilesForProfile(profile);
        int room = GetSafeMiniFarmTiles(farm, profile).Count;
        if (room >= most || ModEntry.Config?.AllowGrownChildClearBlockingDebris == false
            || GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile) is var porch && porch == Point.Zero)
            return Math.Min(room, most);
        var fronts = DoorFronts(farm);
        var spots = GardenSpots(most, out int near, out int far);
        for (int i = 0; i < spots.Count && room < GardenGoal(i, near, far, most); i++)
        {
            Point at = new(porch.X + spots[i].dx, porch.Y + spots[i].dy);
            if (IsWeedyGardenSoil(farm, profile, at) && !IsInFrontOfADoor(fronts, at))
                room++;
        }
        return room;
    }

    /// <summary>Good soil of this child with a weed, a twig or a small stone on it.</summary>
    private static bool IsWeedyGardenSoil(GameLocation farm, GrownChildProfile profile, Point at) =>
        GrownChildTerritoryHelper.IsTileInsideTerritory(profile, at)
        && farm.objects.TryGetValue(at.ToVector2(), out var thing)
        && IsClearableNaturalFarmDebris(farm, at.ToVector2(), thing, out _, out _)
        && !farm.isWaterTile(at.X, at.Y)
        && farm.doesTileHaveProperty(at.X, at.Y, "Diggable", "Back") != null
        && !GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, at.X, at.Y)
        && !GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(at.X, at.Y, 1, 1), profile.ChildNpcId, out _);

    private static List<(int dx, int dy)> EnumerateMiniFarmCandidateOffsets(int maxTiles)
    {
        var offsets = new List<(int dx, int dy)>(48);
        // Primary tidy garden rows in front of the cottage: dy = 1..4, dx = -4..4 (skipping doorway path dx=0, dy=1)
        int[] frontDx = { -1, 1, -2, 2, -3, 3, -4, 4, 0 };
        int[] frontDy = maxTiles >= 20 ? new[] { 1, 2, 3, 4 } : new[] { 1, 2, 3 };
        foreach (int dy in frontDy)
        {
            foreach (int dx in frontDx)
            {
                if (dx == 0 && dy == 1)
                    continue; // Keep central doorway step completely clear
                offsets.Add((dx, dy));
            }
        }

        // Side wings & extra front row if cottage front is partially obstructed (guarantees 20-24 Diggable tiles!)
        int[] sideDx = { -3, 3, -4, 4, -5, 5 };
        foreach (int dy in new[] { 0, -1, -2 })
        {
            foreach (int dx in sideDx)
                offsets.Add((dx, dy));
        }
        foreach (int dx in frontDx)
            offsets.Add((dx, 5));

        return offsets;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Custom Mini-Farm Zone Assignment & Walk Anchor (v8.9.5)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// v13.1.0 Ground where a garden can grow. The soil that a hoe opens is always good. The green ground, which is almost everything on some
    /// farms, is good too when the player chose that place by hand: the child digs it up.
    /// </summary>
    private static bool IsGardenGround(GameLocation place, int x, int y, string childNpcId) =>
        place.doesTileHaveProperty(x, y, "Diggable", "Back") != null || IsGreenGround(place, x, y) && IsChosenByHand(childNpcId, x, y);

    private static bool IsGreenGround(GameLocation place, int x, int y) =>
        place.IsOutdoors && place.doesTileHaveProperty(x, y, "Type", "Back") is "Grass" or "Dirt" && place.doesTileHaveProperty(x, y, "Water", "Back") == null;

    private static bool IsChosenByHand(string childNpcId, int x, int y) =>
        GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out GrownChildProfile? profile) && profile != null
        && (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
            ? GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, x, y)
            : profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect().Contains(x, y));

    /// <summary>
    /// Preview validator for the aerial Farm Zone Picker: returns true for tiles that are already
    /// safe mini-farm tiles, for green ground, and for those that contain only clearable natural farm debris / wild Grass.
    /// </summary>
    public static bool IsTileValidForMiniFarmZonePreview(GameLocation? farm, Vector2 tile, string childNpcId)
    {
        if (farm == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;

        if (IsSafeMiniFarmTile(farm, tile, childNpcId))
            return true;

        int x = (int)tile.X;
        int y = (int)tile.Y;
        int mapW = farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerWidth : 80;
        int mapH = farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerHeight : 65;
        if (x < 2 || y < 4 || x >= mapW - 2 || y >= mapH - 2)
            return false;
        if (farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
            return false;
        bool isGreen = farm.doesTileHaveProperty(x, y, "Diggable", "Back") == null;
        if (isGreen && (!IsGreenGround(farm, x, y) || !IsTileLayersPassableViewportFree(farm, x, y)))
            return false;

        foreach (var clump in farm.resourceClumps)
        {
            if (clump != null && clump.occupiesTile(x, y))
                return false;
        }
        Rectangle tilePixelRect = new(x * 64, y * 64, 64, 64);
        foreach (var ltf in farm.largeTerrainFeatures)
        {
            if (ltf != null && ltf.getBoundingBox().Intersects(tilePixelRect))
                return false;
        }
        if (HasBlockingOutdoorFurnitureAt(farm, tilePixelRect))
            return false;

        if (farm.objects.TryGetValue(tile, out var obj) && obj != null)
            return IsClearableNaturalFarmDebris(farm, tile, obj, out _, out _);

        if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
            return tf is Grass
                || (tf is HoeDirt hd && IsOwnedMiniFarmDirt(hd, childNpcId))
                || IsChoppableWildZoneTree(farm, tile, out _);

        return isGreen && !GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(x, y, 1, 1), childNpcId, out _);
    }

    /// <summary>
    /// Returns the walkable Farm anchor tile for the child's mini-farm work:
    /// when a custom zone is assigned, returns the nearest walkable tile on the zone's immediate border;
    /// otherwise falls back to the exterior cottage porch.
    /// </summary>
    public static Point GetMiniFarmWalkAnchorTile(GameLocation? farm, GrownChildProfile? profile)
    {
        Point porch = profile != null
            ? GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile)
            : Point.Zero;

        if (farm == null || profile == null)
            return porch;

        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(farm, profile);

        List<Rectangle> zoneRects;
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            var cropZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops);
            zoneRects = new List<Rectangle>(cropZones.Count);
            for (int zi = 0; zi < cropZones.Count; zi++)
            {
                Rectangle zr = cropZones[zi].ToRectangle();
                if (zr != Rectangle.Empty)
                    zoneRects.Add(zr);
            }
        }
        else if (profile.HasCustomMiniFarmZone)
        {
            Rectangle customRect = profile.GetCustomMiniFarmRect();
            zoneRects = customRect != Rectangle.Empty ? new List<Rectangle>(1) { customRect } : new List<Rectangle>(0);
        }
        else
        {
            zoneRects = new List<Rectangle>(0);
        }

        if (zoneRects.Count == 0)
            return porch;

        Vector2 refPoint = porch != Point.Zero
            ? porch.ToVector2()
            : new Vector2(zoneRects[0].Center.X, zoneRects[0].Bottom);

        Point bestBorder = Point.Zero;
        float bestBorderDist = float.MaxValue;

        for (int zi = 0; zi < zoneRects.Count; zi++)
        {
            Rectangle rect = zoneRects[zi];
            for (int y = rect.Top - 1; y <= rect.Bottom; y++)
            {
                for (int x = rect.Left - 1; x <= rect.Right; x++)
                {
                    bool onPerimeter = x == rect.Left - 1 || x == rect.Right || y == rect.Top - 1 || y == rect.Bottom;
                    if (!onPerimeter)
                        continue;
                    Point cand = new(x, y);
                    if (!farm.isTileOnMap(cand.ToVector2()))
                        continue;
                    if (reachable.Count > 0 && !reachable.Contains(cand))
                        continue;
                    if (!IsLocationTileStaticPassable(farm, cand.X, cand.Y, null, allowFarmGrassAndFlatDirt: true))
                        continue;
                    float dSq = Vector2.DistanceSquared(cand.ToVector2(), refPoint);
                    if (dSq < bestBorderDist)
                    {
                        bestBorderDist = dSq;
                        bestBorder = cand;
                    }
                }
            }
        }

        if (bestBorder != Point.Zero)
            return bestBorder;

        // Fallback to any reachable walkable tile inside the individual crop rectangles
        Point bestInside = Point.Zero;
        float bestInsideDist = float.MaxValue;
        for (int zi = 0; zi < zoneRects.Count; zi++)
        {
            Rectangle rect = zoneRects[zi];
            for (int y = rect.Top; y < rect.Bottom; y++)
            {
                for (int x = rect.Left; x < rect.Right; x++)
                {
                    Point cand = new(x, y);
                    if (reachable.Count > 0 && !reachable.Contains(cand))
                        continue;
                    if (!IsLocationTileStaticPassable(farm, cand.X, cand.Y, null, allowFarmGrassAndFlatDirt: true))
                        continue;
                    float dSq = Vector2.DistanceSquared(cand.ToVector2(), refPoint);
                    if (dSq < bestInsideDist)
                    {
                        bestInsideDist = dSq;
                        bestInside = cand;
                    }
                }
            }
        }

        if (bestInside != Point.Zero)
            return bestInside;

        return porch;
    }

    /// <summary>
    /// Applies (or clears) a custom mini-farm rectangle on a Farmer grown child's profile.
    /// Supports both Host/Singleplayer and Co-op Farmhand (forwards to Host over SMAPI Multiplayer).
    /// </summary>
    public void ApplyMiniFarmZoneAssignment(
        GrownChildProfile? profile,
        Rectangle rect,
        bool clear,
        bool markPrompted,
        Farmer? actingFarmer,
        bool showLocalFeedback)
    {
        if (!Context.IsWorldReady || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return;

        bool isClearing = clear || rect == Rectangle.Empty || rect.Width <= 0 || rect.Height <= 0;

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            if (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                return;

            profile.HasCustomMiniFarmZone = !isClearing;
            profile.MiniFarmZoneX = isClearing ? -1 : rect.X;
            profile.MiniFarmZoneY = isClearing ? -1 : rect.Y;
            profile.MiniFarmZoneWidth = isClearing ? 0 : rect.Width;
            profile.MiniFarmZoneHeight = isClearing ? 0 : rect.Height;
            if (markPrompted)
                profile.FarmZonePrompted = true;

            ModEntry.MultiplayerSync?.SendChildMiniFarmZoneRequest(
                profile.ChildNpcId,
                profile.MiniFarmZoneX,
                profile.MiniFarmZoneY,
                profile.MiniFarmZoneWidth,
                profile.MiniFarmZoneHeight,
                isClearing,
                markPrompted);
        }
        else if (Context.IsMainPlayer)
        {
            // v9.0 Host-authoritative revalidation: never trust a client rectangle that steps on a sibling's
            // territory or mini-farm zone (stale or desynced Farmhand menus included).
            if (!isClearing
                && GrownChildTerritoryHelper.DoesRectOverlapAnyOtherChildZone(
                    profile.EffectiveTerritoryLocationName, rect, profile.ChildNpcId, out string conflictName))
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Rejected mini-farm zone for '{profile.DisplayName}' at {rect}: overlaps '{conflictName}'.", LogLevel.Info);
                string overlapMsg = I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = conflictName });
                bool requesterIsLocal = actingFarmer == null || actingFarmer.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L);
                if (requesterIsLocal)
                {
                    if (showLocalFeedback)
                        HudNotice.ShowError(overlapMsg);
                }
                else
                {
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer!.UniqueMultiplayerID, overlapMsg, isError: true);
                    // Re-sync the authoritative profile so the Farmhand's optimistic local rectangle is rolled back
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                return;
            }

            profile.HasCustomMiniFarmZone = !isClearing;
            profile.MiniFarmZoneX = isClearing ? -1 : rect.X;
            profile.MiniFarmZoneY = isClearing ? -1 : rect.Y;
            profile.MiniFarmZoneWidth = isClearing ? 0 : rect.Width;
            profile.MiniFarmZoneHeight = isClearing ? 0 : rect.Height;
            if (markPrompted)
                profile.FarmZonePrompted = true;

            // Release empty (cropless) owned HoeDirt tiles outside the newly assigned custom rectangle so parent/spouse can reuse them cleanly.
            var farmForCleanup = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (!isClearing && farmForCleanup != null)
            {
                foreach (var (tile, hd) in GetOwnedMiniFarmPlots(farmForCleanup, profile.ChildNpcId))
                {
                    if (hd.crop == null && !rect.Contains((int)tile.X, (int)tile.Y))
                        hd.modData.Remove(MiniFarmOwnerModDataKey);
                }
            }

            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

            _activeWorkOrders.Remove(profile.ChildNpcId);
            _pauseUntilTickByChild.Remove(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

            if (profile.IsIndependent && GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile))
            {
                var npcHost = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                if (npcHost?.currentLocation != null
                    && string.Equals(npcHost.currentLocation.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                    KickstartImmediateGardenRoutine(profile);
            }
        }

        if (!showLocalFeedback)
            return;

        var farmer = actingFarmer ?? Game1.player;
        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, farmer);

        if (isClearing)
        {
            string hudText = I18n.Get("grown_child.farm_zone.cleared_hud", new { childName = profile.DisplayName });
            Game1.addHUDMessage(new HudNotice(hudText, HUDMessage.newQuest_type));
        }
        else
        {
            int validCount = 0;
            if (farm != null)
            {
                for (int y = rect.Top; y < rect.Bottom; y++)
                {
                    for (int x = rect.Left; x < rect.Right; x++)
                    {
                        if (IsTileValidForMiniFarmZonePreview(farm, new Vector2(x, y), profile.ChildNpcId))
                            validCount++;
                    }
                }
            }
            string hudText = I18n.Get("grown_child.farm_zone.confirmed_hud", new
            {
                childName = profile.DisplayName,
                w = rect.Width.ToString(),
                h = rect.Height.ToString(),
                valid = validCount.ToString()
            });
            Game1.addHUDMessage(new HudNotice(hudText, HUDMessage.achievement_type));
        }

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc != null && !npc.IsInvisible && npc.currentLocation != null && npc.currentLocation == Game1.currentLocation)
        {
            if (farmer != null)
                npc.faceGeneralDirection(farmer.Position);
            npc.doEmote(20);
            string bubbleKey = isClearing ? "grown_child.farm_zone.auto_bubble" : "grown_child.farm_zone.confirmed_bubble";
            string bubbleText = I18n.Get(bubbleKey, new { parentTitle, childName = profile.DisplayName });
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, bubbleText, 4600);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, ModEntry.CurrentTick, 4600, isPrioritySpeech: true);
        }
    }

    public static List<Vector2> GetSafeMiniFarmTiles(GameLocation? farm, GrownChildProfile profile)
    {
        int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
        var result = new List<Vector2>(maxTiles);
        if (farm == null || profile == null || !profile.IsIndependent || maxTiles <= 0)
            return result;

        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(farm, profile);

        bool IsReachableCropTile(Point pt)
        {
            return reachable.Count == 0
                || reachable.Contains(pt)
                || GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, pt);
        }

        // v9.2.0 STRICT COLORED "CROPS" ZONES: till/plant strictly inside green crop zones, always keeping entrance margin clear.
        // Pre-existing crops outside still appear in GetOwnedMiniFarmPlots for watering & harvesting (0 crop loss).
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            var cropZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops);
            var seen = new HashSet<Vector2>();
            for (int zi = 0; zi < cropZones.Count; zi++)
            {
                Rectangle zr = cropZones[zi].ToRectangle();
                for (int y = zr.Top; y < zr.Bottom; y++)
                {
                    for (int x = zr.Left; x < zr.Right; x++)
                    {
                        Point pt = new(x, y);
                        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                            continue;
                        Vector2 tile = new(x, y);
                        if (!seen.Add(tile))
                            continue;
                        if (IsSafeMiniFarmTile(farm, tile, profile)
                            && HasAnyPassableGardenNeighbor(farm, pt)
                            && IsReachableCropTile(pt))
                        {
                            result.Add(tile);
                        }
                    }
                }
            }
            return result;
        }

        // v8.9.5/v8.9.6/v8.4.0 STRICT UNLIMITED CUSTOM ZONE (respecting Territory.Bounds & entrance margin!)
        Rectangle customRect = profile.GetCustomMiniFarmRect();
        if (profile.HasCustomMiniFarmZone && customRect != Rectangle.Empty)
        {
            for (int y = customRect.Top; y < customRect.Bottom; y++)
            {
                for (int x = customRect.Left; x < customRect.Right; x++)
                {
                    Point pt = new(x, y);
                    if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                        continue;
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                        continue;
                    Vector2 tile = new(x, y);
                    if (IsSafeMiniFarmTile(farm, tile, profile)
                        && HasAnyPassableGardenNeighbor(farm, pt)
                        && IsReachableCropTile(pt))
                    {
                        result.Add(tile);
                    }
                }
            }
            return result;
        }

        // v9.2.1 If the child has painted colored zones on this map (e.g. ranch + buildings) without any green "crops" zone,
        // NEVER fall back to porch / empty Bounds gap for tilling or planting!
        if (string.Equals(farm.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
            && GrownChildTerritoryHelper.HasColoredZones(profile))
        {
            return result;
        }

        Point porch = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        if (porch != Point.Zero)
        {
            var fronts = DoorFronts(farm);
            var spots = GardenSpots(maxTiles, out int near, out int far);
            for (int i = 0; i < spots.Count; i++)
            {
                if (result.Count >= maxTiles)
                    return result;
                if (result.Count >= GardenGoal(i, near, far, maxTiles))
                    break;

                Point pt = new(porch.X + spots[i].dx, porch.Y + spots[i].dy);
                if (pt == porch || !GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt) || IsInFrontOfADoor(fronts, pt))
                    continue;
                if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, pt.X, pt.Y))
                    continue;
                Vector2 tile = new(pt.X, pt.Y);
                if (IsSafeMiniFarmTile(farm, tile, profile)
                    && HasAnyPassableGardenNeighbor(farm, pt)
                    && IsReachableCropTile(pt))
                {
                    result.Add(tile);
                }
            }
        }

        // If Territory.HasBounds is set and porch offsets yielded fewer than maxTiles, scan inside Territory bounds
        if (result.Count < maxTiles && profile.Territory != null && profile.Territory.HasBounds)
        {
            Rectangle tRect = profile.Territory.GetBoundsRect();
            var existingSet = new HashSet<Vector2>(result);
            for (int y = tRect.Top; y < tRect.Bottom && result.Count < maxTiles; y++)
            {
                for (int x = tRect.Left; x < tRect.Right && result.Count < maxTiles; x++)
                {
                    Point pt = new(x, y);
                    if (pt == porch)
                        continue;
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                        continue;
                    Vector2 tile = new(x, y);
                    if (existingSet.Contains(tile))
                        continue;
                    if (IsSafeMiniFarmTile(farm, tile, profile)
                        && HasAnyPassableGardenNeighbor(farm, pt)
                        && IsReachableCropTile(pt))
                    {
                        result.Add(tile);
                        existingSet.Add(tile);
                    }
                }
            }
        }

        return result;
    }

    public static bool IsSafeMiniFarmTile(GameLocation? farm, Vector2 tile, string childNpcId)
        => IsSafeMiniFarmTileCore(farm, tile, childNpcId, adoptFor: null);

    /// <summary>
    /// v9.3.13 Same as <see cref="IsSafeMiniFarmTile(GameLocation?, Vector2, string)"/>, but empty untagged HoeDirt inside
    /// the child's own Crops zone counts as usable soil (see <see cref="IsAdoptableEmptyDirt"/>).
    /// </summary>
    public static bool IsSafeMiniFarmTile(GameLocation? farm, Vector2 tile, GrownChildProfile? profile)
        => profile != null && IsSafeMiniFarmTileCore(farm, tile, profile.ChildNpcId, adoptFor: profile);

    /// <summary>
    /// v9.3.13 Empty soil someone else tilled inside the child's painted Crops zone (or custom mini-farm rect): no owner
    /// tag (never a sibling's), no crop, no fertilizer (the player's fertilized soil is always respected), nothing on the
    /// tile, on the child's own territory map and outside the companion farm shield. It is adopted (tagged) only when the
    /// child actually plants in it, and from then on behaves exactly like the child's own soil.
    /// </summary>
    internal static bool IsAdoptableEmptyDirt(GameLocation? loc, Vector2 tile, HoeDirt? hd, GrownChildProfile? profile)
    {
        if (loc == null || hd == null || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;
        if (hd.modData.ContainsKey(MiniFarmOwnerModDataKey))
            return false;
        if (hd.crop != null || hd.HasFertilizer())
            return false;
        if (loc.objects.ContainsKey(tile))
            return false;
        if (FarmTaskHelper.IsFarmProtectionActive(loc))
            return false;
        if (!string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
            return false;

        int x = (int)tile.X;
        int y = (int)tile.Y;
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
            return GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, x, y);

        Rectangle customRect = profile.GetCustomMiniFarmRect();
        return profile.HasCustomMiniFarmZone && customRect != Rectangle.Empty && customRect.Contains(x, y);
    }

    /// <summary>v9.3.13 The child's own soil, or empty soil it may adopt (see <see cref="IsAdoptableEmptyDirt"/>).</summary>
    internal static bool IsOwnedOrAdoptableDirt(GameLocation? loc, Vector2 tile, HoeDirt? hd, GrownChildProfile profile)
        => IsOwnedMiniFarmDirt(hd, profile.ChildNpcId) || IsAdoptableEmptyDirt(loc, tile, hd, profile);

    /// <summary>v9.3.13 Raised trellis crop (Green Bean, Hops, Grape and any modded CropData with IsRaised): solid once planted.</summary>
    internal static bool IsRaisedSeed(string? resolvedSeedId)
    {
        return !string.IsNullOrWhiteSpace(resolvedSeedId)
            && Crop.TryGetData(resolvedSeedId, out var data)
            && data != null
            && data.IsRaised;
    }

    /// <summary>
    /// v9.3.13 Trellis layout: raised crops go only on even rows (the odd rows in between stay walkable aisles) with a free
    /// crossing column every 5 tiles, the tile itself keeps a walkable side, and it never takes the last walkable side of
    /// a neighbouring trellis. Pure function of map coordinates + current terrain, identical live and offscreen.
    /// </summary>
    internal static bool IsTrellisLayoutTile(GameLocation farm, Vector2 tile)
    {
        int x = (int)tile.X;
        int y = (int)tile.Y;
        if (y % 2 != 0 || x % 5 == 0)
            return false;

        Point pt = new(x, y);
        if (!HasAnyPassableGardenNeighbor(farm, pt))
            return false;

        for (int i = 0; i < 4; i++)
        {
            Point n = i switch
            {
                0 => new Point(x, y - 1),
                1 => new Point(x + 1, y),
                2 => new Point(x, y + 1),
                _ => new Point(x - 1, y)
            };
            if (farm.terrainFeatures.TryGetValue(new Vector2(n.X, n.Y), out var ntf)
                && ntf is HoeDirt nhd
                && nhd.crop != null
                && nhd.crop.raisedSeeds.Value
                && !HasPassableGardenNeighborExcept(farm, n, pt))
            {
                return false;
            }
        }
        return true;
    }

    private static bool HasPassableGardenNeighborExcept(GameLocation farm, Point tile, Point except)
    {
        for (int i = 0; i < 4; i++)
        {
            Point n = i switch
            {
                0 => new Point(tile.X, tile.Y - 1),
                1 => new Point(tile.X + 1, tile.Y),
                2 => new Point(tile.X, tile.Y + 1),
                _ => new Point(tile.X - 1, tile.Y)
            };
            if (n != except && IsGardenApproachTilePassable(farm, n, null))
                return true;
        }
        return false;
    }

    /// <summary>
    /// v9.3.13 Single planting-candidate rule shared by the live picker, the pending-work check and the offscreen batch:
    /// a safe tile with either empty usable soil (owned / adoptable, no live crop) or bare / grassy ground to till, where
    /// vanilla accepts the seed, and which respects the trellis layout for raised crops.
    /// </summary>
    internal static bool IsPlantCandidateTile(GameLocation farm, GrownChildProfile profile, Vector2 tile, string resolvedSeedId, bool isRaised, out bool needsTill)
    {
        needsTill = false;
        if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
        {
            if (tf is HoeDirt hd)
            {
                if (!IsOwnedOrAdoptableDirt(farm, tile, hd, profile))
                    return false;
                if (hd.crop != null && !hd.crop.dead.Value)
                    return false;
            }
            else if (tf is Grass)
            {
                needsTill = true;
            }
            else
            {
                return false;
            }
        }
        else
        {
            needsTill = true;
        }

        if (isRaised && !IsTrellisLayoutTile(farm, tile))
            return false;

        return Crop.TryGetData(resolvedSeedId, out _)
            && farm.CanPlantSeedsHere(resolvedSeedId, (int)tile.X, (int)tile.Y, isGardenPot: false, out _);
    }

    private static bool IsSafeMiniFarmTileCore(GameLocation? farm, Vector2 tile, string childNpcId, GrownChildProfile? adoptFor)
    {
        if (farm == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;

        int x = (int)tile.X;
        int y = (int)tile.Y;

        int mapW = farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerWidth : 80;
        int mapH = farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerHeight : 65;
        if (x < 2 || y < 4 || x >= mapW - 2 || y >= mapH - 2)
            return false;

        if (farm.isWaterTile(x, y))
            return false;

        // v9.2.1 Never till or plant inside a sibling's territory on the same map
        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(x, y, 1, 1), childNpcId, out _))
            return false;

        if (farm.objects.TryGetValue(tile, out var obj) && obj != null)
            return false;

        // Cheap O(1) terrainFeatures & Diggable checks BEFORE scanning resourceClumps / largeTerrainFeatures / buildings!
        // TerrainFeature rule: NEVER touch Flooring, Trees, FruitTrees, or untagged player HoeDirt!
        // Natural wild Grass on a Diggable tile is allowed (will be cleared/tilled cleanly).
        bool hasOwnedDirtOrGrass = false;
        if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
        {
            if (tf is Grass)
            {
                if (!IsGardenGround(farm, x, y, childNpcId))
                    return false;
                hasOwnedDirtOrGrass = true;
            }
            else if (tf is HoeDirt hd
                && (IsOwnedMiniFarmDirt(hd, childNpcId) || (adoptFor != null && IsAdoptableEmptyDirt(farm, tile, hd, adoptFor))))
            {
                hasOwnedDirtOrGrass = true;
            }
            else
            {
                return false;
            }
        }
        else
        {
            if (!IsGardenGround(farm, x, y, childNpcId))
                return false;
        }

        if (farm.getBuildingAt(tile) != null)
            return false;

        foreach (var clump in farm.resourceClumps)
        {
            if (clump != null && clump.occupiesTile(x, y))
                return false;
        }

        Rectangle tilePixelRect = new(x * 64, y * 64, 64, 64);
        foreach (var ltf in farm.largeTerrainFeatures)
        {
            if (ltf != null && ltf.getBoundingBox().Intersects(tilePixelRect))
                return false;
        }

        if (HasBlockingOutdoorFurnitureAt(farm, tilePixelRect))
            return false;

        if (hasOwnedDirtOrGrass)
            return true;

        if (!IsTileLayersPassableViewportFree(farm, x, y))
            return false;

        return true;
    }

    internal static int CountActivePlantedPlotsInZone(GameLocation? farm, GrownChildProfile profile, List<Vector2> safeTiles)
    {
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            return GetOwnedMiniFarmPlots(farm, profile.ChildNpcId)
                .Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value
                    && GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, (int)p.Tile.X, (int)p.Tile.Y));
        }
        if (profile.HasCustomMiniFarmZone)
        {
            Rectangle customRect = profile.GetCustomMiniFarmRect();
            if (customRect != Rectangle.Empty)
            {
                return GetOwnedMiniFarmPlots(farm, profile.ChildNpcId)
                    .Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value && customRect.Contains((int)p.Tile.X, (int)p.Tile.Y));
            }
        }
        return GetOwnedMiniFarmPlots(farm, profile.ChildNpcId)
            .Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value);
    }

    private static bool HasBlockingOutdoorFurnitureAt(GameLocation loc, Rectangle tilePixelRect)
    {
        if (loc?.furniture == null || loc.furniture.Count == 0)
            return false;
        for (int i = 0; i < loc.furniture.Count; i++)
        {
            var f = loc.furniture[i];
            if (f != null && f.furniture_type.Value != Furniture.rug && f.GetBoundingBox().Intersects(tilePixelRect))
                return true;
        }
        return false;
    }

    private static bool TryGetTileProp(xTile.Tiles.Tile? tile, string key, out string? val)
    {
        val = null;
        if (tile == null)
            return false;
        if (tile.Properties != null && tile.Properties.TryGetValue(key, out var pv))
        {
            val = pv?.ToString();
            return true;
        }
        if (tile.TileIndexProperties != null && tile.TileIndexProperties.TryGetValue(key, out var tpv))
        {
            val = tpv?.ToString();
            return true;
        }
        return false;
    }

    /// <summary>
    /// 100% Game1.viewport-independent map-layer passability check across Back, Buildings, Buildings2,
    /// Water/bridges, and Farm NPCBarrier (works identically on active and off-screen maps).
    /// </summary>
    internal static bool IsTileLayersPassableViewportFree(GameLocation? loc, int x, int y)
    {
        var backLayer = loc?.map?.GetLayer("Back");
        if (loc == null || backLayer == null || x < 0 || y < 0 || x >= backLayer.LayerWidth || y >= backLayer.LayerHeight)
            return false;

        var backTile = backLayer.Tiles[x, y];
        if (backTile == null)
            return false;

        if (loc.IsOutdoors
            && (TryGetTileProp(backTile, "NPCBarrier", out _)
                || loc.doesTileHaveProperty(x, y, "NPCBarrier", "Back") != null))
        {
            return false;
        }

        bool isBridge = false;
        var bLayer = loc.map?.GetLayer("Buildings");
        if (bLayer != null && x < bLayer.LayerWidth && y < bLayer.LayerHeight)
        {
            var bTile = bLayer.Tiles[x, y];
            if (bTile != null
                && TryGetTileProp(bTile, "Passable", out string? bp)
                && !string.Equals(bp, "F", StringComparison.OrdinalIgnoreCase))
            {
                isBridge = true;
            }
        }
        if (!isBridge)
        {
            string? bProp = loc.doesTileHaveProperty(x, y, "Passable", "Buildings");
            if (bProp != null && !string.Equals(bProp, "F", StringComparison.OrdinalIgnoreCase))
                isBridge = true;
        }

        if (!isBridge)
        {
            if (loc.isWaterTile(x, y))
                return false;
            if (TryGetTileProp(backTile, "Passable", out _)
                || TryGetTileProp(backTile, "Water", out _)
                || loc.doesTileHaveProperty(x, y, "Passable", "Back") != null
                || loc.doesTileHaveProperty(x, y, "Water", "Back") != null)
            {
                return false;
            }

            if (bLayer != null && x < bLayer.LayerWidth && y < bLayer.LayerHeight && bLayer.Tiles[x, y] is { } bTile)
            {
                bool passable = TryGetTileProp(bTile, "Shadow", out _)
                    || TryGetTileProp(bTile, "NPCPassable", out _)
                    || loc.doesTileHaveProperty(x, y, "Shadow", "Buildings") != null;
                if (!passable)
                    return false;
            }
        }

        // v9.2.1 Always check Buildings2 even when Buildings has Passable (e.g. bridges with railings/obstacles on Buildings2)
        var b2Layer = loc.map?.GetLayer("Buildings2");
        if (b2Layer != null && x < b2Layer.LayerWidth && y < b2Layer.LayerHeight && b2Layer.Tiles[x, y] is { } b2Tile)
        {
            bool passable2 = (TryGetTileProp(b2Tile, "Passable", out string? bp2) && !string.Equals(bp2, "F", StringComparison.OrdinalIgnoreCase))
                || TryGetTileProp(b2Tile, "Shadow", out _)
                || TryGetTileProp(b2Tile, "NPCPassable", out _);
            if (!passable2)
                return false;
        }

        return true;
    }

    internal static bool IsLocationTileStaticPassable(
        GameLocation? loc,
        int x,
        int y,
        NPC? npc = null,
        bool allowFarmGrassAndFlatDirt = true)
    {
        if (!IsTileLayersPassableViewportFree(loc, x, y))
            return false;

        Vector2 v = new(x, y);
        if (loc!.getBuildingAt(v) is Building bAt && !bAt.isTilePassable(v))
            return false;

        if (loc is Farm farmCheck && farmCheck.GetMainFarmHouse() is { } mainHouse
            && mainHouse.occupiesTile(x, y, true)
            && !mainHouse.isTilePassable(v))
        {
            return false;
        }

        if (loc.objects.TryGetValue(v, out var obj) && obj != null && !obj.isPassable())
        {
            if (obj is not Fence fence || !fence.isGate.Value)
                return false;
        }

        if (loc.terrainFeatures.TryGetValue(v, out var tf) && tf != null)
        {
            if (allowFarmGrassAndFlatDirt && tf is Grass)
            {
                // Natural wild Grass is passable for farm navigation
            }
            else if (tf is HoeDirt hd)
            {
                if (hd.crop != null && hd.crop.raisedSeeds.Value)
                    return false;
            }
            else if (!tf.isPassable(npc))
            {
                return false;
            }
        }

        if (GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, x, y))
            return false;

        Rectangle tileRect = new(x * 64 + 8, y * 64 + 8, 48, 48);
        if (HasBlockingOutdoorFurnitureAt(loc, tileRect))
            return false;

        return true;
    }
}
