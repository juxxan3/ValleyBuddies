using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMiniFarmService
{
    public bool IsReadyToLeaveSeedShopNow(string? childNpcId, ulong gameTick)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;
        return _shopDoneTickByChild.TryGetValue(childNpcId, out ulong doneTick) && gameTick >= doneTick + 900UL;
    }

    public static bool IsAllSeasonTerritory(GameLocation? loc)
        => GrownChildTerritoryHelper.IsAllSeasonTerritory(loc);

    public static bool TryPeekOwnedSeasonalSeed(GrownChildProfile? profile, bool isIndoorPot, out string seedId, GameLocation? territoryLoc = null, bool excludeRaised = false)
    {
        seedId = string.Empty;
        if (profile?.SeedInventory == null || profile.SeedInventory.Count == 0)
            return false;

        bool allSeason = IsAllSeasonTerritory(territoryLoc);
        string curSeason = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        string seasonKey = isIndoorPot
            ? "winter"
            : (allSeason && curSeason == "winter" ? "summer" : curSeason);
        var allowed = allSeason ? null : GrownChildEconomyService.GetAllowedSeedIdsForSeason(seasonKey);
        string[] preferred = GrownChildEconomyService.GetPreferredSeedCatalog(seasonKey, profile.GrowthStage);

        // Prefer highest-value owned seasonal seeds that can genuinely mature before season end!
        string bestSeed = string.Empty;
        int bestPrice = -1;
        foreach (var kv in profile.SeedInventory)
        {
            if (kv.Value <= 0) continue;
            string clean = UnqualifySeedId(kv.Key);
            if (allowed != null && !allowed.Contains(clean)) continue;
            if (excludeRaised && IsRaisedSeed(clean)) continue;
            if (!isIndoorPot && !GrownChildEconomyService.CanSeedMatureBeforeSeasonEnd(clean, seasonKey, Game1.dayOfMonth, isIndoorPot: false, territoryLoc))
                continue;
            if (allSeason && territoryLoc != null && !territoryLoc.CanPlantSeedsHere(clean, 0, 0, isGardenPot: false, out _))
                continue;
            int price = GrownChildEconomyService.GetRealSeedUnitPrice(clean, isJojaMart: false, owner: null);
            if (price > bestPrice)
            {
                bestPrice = price;
                bestSeed = clean;
            }
        }
        if (!string.IsNullOrEmpty(bestSeed))
        {
            seedId = bestSeed;
            return true;
        }

        // Fallback to preferred catalog order (still enforcing maturity for outdoor planting)
        foreach (string pref in preferred)
        {
            string clean = UnqualifySeedId(pref);
            if (excludeRaised && IsRaisedSeed(clean))
                continue;
            if (profile.SeedInventory.TryGetValue(clean, out int qty) && qty > 0
                && (isIndoorPot || GrownChildEconomyService.CanSeedMatureBeforeSeasonEnd(clean, seasonKey, Game1.dayOfMonth, isIndoorPot: false, territoryLoc))
                && (!allSeason || territoryLoc == null || territoryLoc.CanPlantSeedsHere(clean, 0, 0, isGardenPot: false, out _)))
            {
                seedId = clean;
                return true;
            }
        }

        return false;
    }

    /// <summary>v9.3.13 True when the child still owns at least one unit of this seed.</summary>
    internal static bool HasOwnedSeed(GrownChildProfile? profile, string? rawSeedId)
    {
        if (profile?.SeedInventory == null || string.IsNullOrWhiteSpace(rawSeedId))
            return false;
        string clean = UnqualifySeedId(rawSeedId);
        foreach (var kv in profile.SeedInventory)
        {
            if (kv.Value > 0 && string.Equals(UnqualifySeedId(kv.Key), clean, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static bool TryConsumeOwnedSeed(GrownChildProfile profile, string rawSeedId)
    {
        if (profile?.SeedInventory == null)
            return false;
        string clean = UnqualifySeedId(rawSeedId);
        foreach (var key in profile.SeedInventory.Keys.ToList())
        {
            if (string.Equals(UnqualifySeedId(key), clean, StringComparison.OrdinalIgnoreCase)
                && profile.SeedInventory[key] > 0)
            {
                int next = profile.SeedInventory[key] - 1;
                if (next <= 0)
                    profile.SeedInventory.Remove(key);
                else
                    profile.SeedInventory[key] = next;
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns true when an independent Farmer needs to walk to Pierre's / JojaMart to buy real seeds:
    /// has unplanted mini-farm plots (or indoor pots in Winter), 0 valid seasonal seeds in SeedInventory,
    /// enough SavingsGold for at least 1 seed, and the seed shop is open during business hours.
    /// </summary>
    public static bool NeedsSeedShoppingTrip(GameLocation? farm, GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return false;

        string curSeason = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        bool allSeason = IsAllSeasonTerritory(farm);
        bool isWinter = curSeason == "winter";
        bool isIndoorMode = !allSeason && (isWinter || ShouldUseIndoorPots(farm, profile));

        if (GrownChildEconomyService.GetMaturableSeasonalSeedsCount(profile, curSeason, Game1.dayOfMonth, isIndoorMode, farm) > 0)
            return false;

        // v8.3.0 Do NOT walk pointlessly to Pierre's/JojaMart if no outdoor seed can mature before season end!
        if (!GrownChildEconomyService.HasAnyMaturableSeedInCatalog(curSeason, profile.GrowthStage, Game1.dayOfMonth, isIndoorMode, farm))
            return false;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string shopLoc = ResolveSeedShopLocation(owner);
        bool isJoja = string.Equals(shopLoc, "JojaMart", StringComparison.OrdinalIgnoreCase);

        // Pierre closes on Wednesdays (unless CC complete); JojaMart is open daily 09:00-23:00
        if (!isJoja && Game1.dayOfMonth % 7 == 3 && Game1.MasterPlayer?.hasCompletedCommunityCenter() != true)
            return false;

        int cheapest = GrownChildEconomyService.GetCheapestMaturableSeasonalSeedPrice(
            curSeason, profile.GrowthStage, Game1.dayOfMonth, isIndoorMode, isJoja, owner, farm);
        if (cheapest == int.MaxValue || profile.SavingsGold < cheapest)
            return false;

        int plantedNow;
        int capacity;
        if (isIndoorMode)
        {
            if (string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                return false;
            var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
            plantedNow = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId)
                .Count(p => p.Pot.hoeDirt.Value?.crop != null && !p.Pot.hoeDirt.Value.crop.dead.Value);
            capacity = 4;
        }
        else
        {
            if (farm == null || !GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile))
                return false;

            var safeTiles = GetSafeMiniFarmTiles(farm, profile);
            plantedNow = CountActivePlantedPlotsInZone(farm, profile, safeTiles);
            capacity = Math.Max(1, safeTiles.Count);
        }

        if (plantedNow >= capacity)
            return false;

        // v9.0.0 Bootstrap pacing: while still earning the garden's first goal, a garden that already grows something
        // only walks to the shop once it can buy a useful batch (min(4, empty plots) at the cheapest maturable price),
        // never for a single seed. An empty garden keeps the 1-seed threshold so it gets planted right away.
        // (Seeds in the bag are 0 here: the early return above already handled them.)
        if (plantedNow > 0 && GrownChildBootstrapGoals.GardenNeedsBootstrap(profile, farm))
        {
            int batch = Math.Min(4, capacity - plantedNow);
            if (profile.SavingsGold < (long)cheapest * batch)
                return false;
        }

        return true;
    }

    public void ArmSeasonWitherSadEvent(GrownChildProfile? profile, int deadCount)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId) || deadCount <= 0)
            return;
        _seasonWitherLossByChild[profile.ChildNpcId] = deadCount;
        _pendingSeasonWitherByChild[profile.ChildNpcId] = deadCount;
        _seasonWitherEarliestTick = ModEntry.CurrentTick + 140UL;
    }

    public static string ResolveSeedShopLocation(Farmer? owner = null)
    {
        var master = Game1.MasterPlayer ?? owner ?? Game1.player;
        if (master == null)
            return "SeedShop";

        bool isJojaRoute = master.hasOrWillReceiveMail("JojaMember");
        if (isJojaRoute)
            return "JojaMart";

        bool isWednesday = (Game1.dayOfMonth % 7) == 3;
        bool ccDone = master.hasCompletedCommunityCenter() || master.hasOrWillReceiveMail("ccIsComplete");
        if (isWednesday && !ccDone)
            return "JojaMart";

        return "SeedShop";
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Main Host Tick (every 10 ticks for smooth physical walking on Farm; 0 idle overhead)
    // ─────────────────────────────────────────────────────────────────────────

    public static bool ShouldUseIndoorPots(GameLocation? farm, GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return false;
        if (profile.Territory?.UsesExistingHouse == true || IsAllSeasonTerritory(farm))
            return false;
        if (string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
            return true;
        if (farm == null)
            return false;

        int safeTiles = GetSafeMiniFarmTiles(farm, profile).Count;
        int ownedPlots = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId).Count;
        bool allowDebris = ModEntry.Config?.AllowGrownChildClearBlockingDebris != false;
        bool hasClearableDebris = allowDebris
            && TryPickMiniFarmCandidateDebrisTile(farm, profile, Vector2.Zero, out _);
        bool hasChoppableTree = allowDebris
            && profile.HasCustomMiniFarmZone
            && TryPickCustomZoneTreeTile(farm, profile, Vector2.Zero, out _);

        return safeTiles == 0 && ownedPlots == 0 && !hasClearableDebris && !hasChoppableTree;
    }

    public static List<(Vector2 Tile, IndoorPot Pot)> GetOwnedIndoorPots(GameLocation? cottageLoc, string childNpcId)
    {
        var list = new List<(Vector2, IndoorPot)>();
        if (cottageLoc == null || string.IsNullOrWhiteSpace(childNpcId))
            return list;

        foreach (var kv in cottageLoc.objects.Pairs)
        {
            if (kv.Value is IndoorPot pot
                && pot.modData != null
                && pot.modData.TryGetValue(MiniFarmOwnerModDataKey, out string? oid)
                && string.Equals(oid, childNpcId, StringComparison.OrdinalIgnoreCase))
            {
                list.Add((kv.Key, pot));
            }
        }

        return list;
    }

    public static int EnsureIndoorGardenPots(GameLocation cottageLoc, GrownChildProfile profile)
    {
        if (!Context.IsMainPlayer || cottageLoc == null || profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return 0;

        var existing = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);
        // v9.3.10 (C2a): pots are provisioned once (counter in the interior's modData). A pot the player takes away is
        // never regenerated for free; only pots the mod itself removed (spring cleanup / QA clear) are re-provisioned.
        int provisioned = ReadIndoorPotsProvisioned(cottageLoc, profile.ChildNpcId, existing.Count);

        // v9.4.0 (Phase 2B): Universal geometry-aware 2x2 corner/wall-edge greenhouse nook via GrownChildInteriorGeometryScanner.
        // Works on Shed (13x14), FarmHouse1 (30x12), relocated cottages, IslandFarmHouse, and any modded expansion house.
        var blueprint = GrownChildInteriorGeometryScanner.Scan(cottageLoc, profile.ChildNpcId);
        if (!blueprint.IsValid || blueprint.ReachableFloor.Count < 8)
            return existing.Count;

        // 1. Gently relocate any empty legacy child-owned pots stranded in mid-floor (NEVER touch living crops or player pots!)
        RelocateLegacyCenterEmptyIndoorPots(cottageLoc, profile.ChildNpcId, blueprint, existing);
        existing = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);

        if (existing.Count >= 4 || provisioned >= 4)
            return existing.Count;

        int needed = Math.Min(4 - existing.Count, 4 - provisioned);
        if (needed <= 0)
            return existing.Count;

        var chosenTiles = SelectIndoorPotNookTiles(cottageLoc, profile.ChildNpcId, blueprint, needed, existing);
        // v9.4.0 (A4): primary filter enforces Manhattan >= 3 from decorative plants; extreme fallback only if no clean tile exists at all
        if (chosenTiles.Count == 0 && needed > 0)
            chosenTiles = SelectIndoorPotNookTiles(cottageLoc, profile.ChildNpcId, blueprint, needed, existing, null, toleratePlantProximity: true);
        int placed = existing.Count;
        int newlyPlaced = 0;

        for (int i = 0; i < chosenTiles.Count && placed < 4 && newlyPlaced < needed; i++)
        {
            Point pt = chosenTiles[i];
            Vector2 tile = pt.ToVector2();
            if (cottageLoc.objects.ContainsKey(tile))
                continue;

            var pot = new IndoorPot(tile);
            pot.TileLocation = tile;
            pot.modData[MiniFarmOwnerModDataKey] = profile.ChildNpcId;
            if (pot.hoeDirt.Value != null)
            {
                pot.hoeDirt.Value.Location = cottageLoc;
                pot.hoeDirt.Value.Tile = tile;
                pot.hoeDirt.Value.modData[MiniFarmOwnerModDataKey] = profile.ChildNpcId;
            }
            cottageLoc.objects[tile] = pot;
            NpcActionExecutor.InvalidateWalkabilityTile(cottageLoc, pt);
            placed++;
            newlyPlaced++;
        }

        if (newlyPlaced > 0)
            WriteIndoorPotsProvisioned(cottageLoc, profile.ChildNpcId, provisioned + newlyPlaced);

        return placed;
    }

    private static bool IsPotTileValidForGreenhouseNook(
        GameLocation loc,
        InteriorBlueprintMap bp,
        Point pt,
        HashSet<Point>? ignoreExistingChildPots = null,
        bool allowPlantProximity = false)
    {
        if (!bp.ReachableFloor.Contains(pt))
            return false;
        if (bp.SacredTiles.Contains(pt) || bp.PlayerProtectedTiles.Contains(pt))
            return false;
        if (bp.ExitTile != Point.Zero && Math.Abs(pt.X - bp.ExitTile.X) <= 1 && Math.Abs(pt.Y - bp.ExitTile.Y) <= 3)
            return false;

        Vector2 v = pt.ToVector2();
        if (loc.objects.ContainsKey(v) && (ignoreExistingChildPots == null || !ignoreExistingChildPots.Contains(pt)))
            return false;
        if (loc.terrainFeatures != null && loc.terrainFeatures.ContainsKey(v))
            return false;
        if (!IsTileLayersPassableViewportFree(loc, pt.X, pt.Y))
            return false;

        // Avoid ALL rugs (player or child), all solid furniture, and keep breathing room around beds
        Rectangle tileRect = new(pt.X * 64, pt.Y * 64, 64, 64);
        if (loc.furniture != null)
        {
            for (int i = 0; i < loc.furniture.Count; i++)
            {
                var f = loc.furniture[i];
                if (f == null)
                    continue;
                int ft = f.furniture_type.Value;
                if (ft is Furniture.painting or Furniture.window or Furniture.sconce)
                    continue;
                if (f is BedFurniture && Vector2.Distance(f.TileLocation, v) <= 2.5f)
                    return false;
                if (f.boundingBox.Value.Intersects(tileRect))
                    return false;
            }

            // v9.4.0 (A4): primary filter — every greenhouse-nook pot tile keeps Manhattan >= 3 from decorative plants
            if (!allowPlantProximity)
            {
                for (int i = 0; i < loc.furniture.Count; i++)
                {
                    var pf = loc.furniture[i];
                    if (pf == null)
                        continue;
                    if (!GrownChildHomeDecorService.IsDecorativePlantId(pf.QualifiedItemId))
                        continue;
                    int plantDist = Math.Abs(pt.X - (int)pf.TileLocation.X) + Math.Abs(pt.Y - (int)pf.TileLocation.Y);
                    if (plantDist < 3)
                        return false;
                }
            }
        }

        // Never place on top of a farmer or character standing inside
        foreach (var farmer in loc.farmers)
        {
            if (farmer != null && farmer.TilePoint == pt)
                return false;
        }
        if (loc.characters != null)
        {
            for (int i = 0; i < loc.characters.Count; i++)
            {
                if (loc.characters[i] != null && loc.characters[i].TilePoint == pt)
                    return false;
            }
        }

        return true;
    }

    private static int CountAdjacentSolidWalls(IReadOnlySet<Point> reachableFloor, Point p)
    {
        int walls = 0;
        if (!reachableFloor.Contains(new Point(p.X, p.Y - 1))) walls++;
        if (!reachableFloor.Contains(new Point(p.X, p.Y + 1))) walls++;
        if (!reachableFloor.Contains(new Point(p.X - 1, p.Y))) walls++;
        if (!reachableFloor.Contains(new Point(p.X + 1, p.Y))) walls++;
        return walls;
    }

    private static bool AreAllBlockTilesWaterableAndConnected(
        GameLocation loc,
        InteriorBlueprintMap bp,
        IReadOnlyList<Point> blockTiles,
        HashSet<Point>? ignoreExistingPots = null)
    {
        var blockSet = new HashSet<Point>(blockTiles);
        var walkable = new HashSet<Point>(bp.ReachableFloor);

        foreach (var kv in loc.objects.Pairs)
        {
            Point op = kv.Key.ToPoint();
            if (ignoreExistingPots != null && ignoreExistingPots.Contains(op))
                continue;
            walkable.Remove(op);
        }
        if (loc.furniture != null)
        {
            for (int i = 0; i < loc.furniture.Count; i++)
            {
                var f = loc.furniture[i];
                if (f == null)
                    continue;
                int ft = f.furniture_type.Value;
                if (ft is Furniture.rug or Furniture.painting or Furniture.window or Furniture.sconce)
                    continue;
                int fx = (int)f.TileLocation.X;
                int fy = (int)f.TileLocation.Y;
                int fw = Math.Max(1, Math.Max(f.getTilesWide(), f.boundingBox.Width / 64));
                int fh = Math.Max(1, Math.Max(f.getTilesHigh(), f.boundingBox.Height / 64));
                for (int dx = 0; dx < fw; dx++)
                {
                    for (int dy = 0; dy < fh; dy++)
                        walkable.Remove(new Point(fx + dx, fy + dy));
                }
            }
        }

        // First find the currently door-connected component before placing the block
        Point seed = bp.EntrySeedTile;
        if (!walkable.Contains(seed))
            seed = walkable.FirstOrDefault(p => !blockSet.Contains(p));
        if (seed == Point.Zero || blockSet.Contains(seed))
            return false;

        Point[] dirs = { new(0, 1), new(1, 0), new(-1, 0), new(0, -1) };

        HashSet<Point> FloodFill(bool excludeBlock)
        {
            var vis = new HashSet<Point>(walkable.Count) { seed };
            var q = new Queue<Point>(walkable.Count);
            q.Enqueue(seed);
            while (q.Count > 0)
            {
                Point cur = q.Dequeue();
                for (int i = 0; i < dirs.Length; i++)
                {
                    Point n = new(cur.X + dirs[i].X, cur.Y + dirs[i].Y);
                    if (vis.Contains(n) || !walkable.Contains(n))
                        continue;
                    if (excludeBlock && blockSet.Contains(n))
                        continue;
                    vis.Add(n);
                    q.Enqueue(n);
                }
            }
            return vis;
        }

        var beforeComp = FloodFill(excludeBlock: false);
        var afterComp = FloodFill(excludeBlock: true);

        // Connectivity check: removing blockTiles must not split the door-connected floor
        int blockedInBefore = 0;
        for (int i = 0; i < blockTiles.Count; i++)
        {
            if (beforeComp.Contains(blockTiles[i]))
                blockedInBefore++;
        }
        if (afterComp.Count != beforeComp.Count - blockedInBefore)
            return false;

        // Every pot in the block must have at least 1 reachable walkable neighbor outside the block (so child/spouse can water it!)
        for (int i = 0; i < blockTiles.Count; i++)
        {
            Point pt = blockTiles[i];
            bool canWater = false;
            for (int d = 0; d < dirs.Length; d++)
            {
                if (afterComp.Contains(new Point(pt.X + dirs[d].X, pt.Y + dirs[d].Y)))
                {
                    canWater = true;
                    break;
                }
            }
            if (!canWater)
                return false;
        }

        return true;
    }

    private static List<Point> SelectIndoorPotNookTiles(
        GameLocation loc,
        string childNpcId,
        InteriorBlueprintMap bp,
        int needed,
        List<(Vector2 Tile, IndoorPot Pot)> existingPots,
        HashSet<Point>? ignoreExistingPots = null,
        bool toleratePlantProximity = false)
    {
        var result = new List<Point>(needed);
        if (needed <= 0)
            return result;

        // If some child pots are ALREADY sitting cleanly in a corner/wall-edge nook, cluster remaining pots right next to them!
        var anchoredExisting = new List<Point>();
        for (int i = 0; i < existingPots.Count; i++)
        {
            Point ep = existingPots[i].Tile.ToPoint();
            if (ignoreExistingPots != null && ignoreExistingPots.Contains(ep))
                continue;
            anchoredExisting.Add(ep);
        }

        int ScoreBlock(IReadOnlyList<Point> block)
        {
            int wallTouchTiles = 0;
            int cornerTouchCount = 0;
            int roomBonus = 0;
            int clusterBonus = 0;
            int minExitDist = int.MaxValue;

            for (int i = 0; i < block.Count; i++)
            {
                Point p = block[i];
                int w = CountAdjacentSolidWalls(bp.ReachableFloor, p);
                if (w > 0) wallTouchTiles++;
                if (w >= 2) cornerTouchCount++;

                var room = bp.FindRoomContaining(p);
                if (room != null)
                {
                    // Prefer Kitchen/Study/Side corners over the middle of LivingRoom or Bedroom
                    roomBonus += room.Role switch
                    {
                        InteriorRoomRole.Kitchen => 45,
                        InteriorRoomRole.StudyOrExtra => 35,
                        InteriorRoomRole.Bedroom => -10,
                        InteriorRoomRole.Hallway => -60,
                        InteriorRoomRole.EntryZone => -80,
                        _ => 0
                    };
                }

                if (bp.ExitTile != Point.Zero)
                    minExitDist = Math.Min(minExitDist, Math.Abs(p.X - bp.ExitTile.X) + Math.Abs(p.Y - bp.ExitTile.Y));

                for (int e = 0; e < anchoredExisting.Count; e++)
                {
                    int d = Math.Abs(p.X - anchoredExisting[e].X) + Math.Abs(p.Y - anchoredExisting[e].Y);
                    if (d == 1) clusterBonus += 120;
                    else if (d == 2) clusterBonus += 45;
                }
            }

            // Must hug at least one wall or corner (never float in mid-room!)
            if (wallTouchTiles == 0 && anchoredExisting.Count == 0)
                return int.MinValue;

            // Bonus for staying away from FarmHouse1 central living room (x=7..17, y=4..10)
            int layoutBonus = 0;
            if (bp.LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom)
            {
                bool inKitchenSwCorner = block.All(p => p.X <= 4 && p.Y >= 8);
                bool inBedroomSeCorner = block.All(p => p.X >= 26 && p.Y >= 8);
                if (inKitchenSwCorner) layoutBonus += 220;
                else if (inBedroomSeCorner) layoutBonus += 120;
            }
            else if (bp.LayoutKind == InteriorLayoutKind.ShedSingleRoom)
            {
                bool inShedSeCorner = block.All(p => p.X >= bp.MapWidth - 4 && p.Y >= bp.MapHeight - 4);
                if (inShedSeCorner) layoutBonus += 200;
            }

            int score = cornerTouchCount * 160 + wallTouchTiles * 65 + roomBonus + clusterBonus + layoutBonus + Math.Min(minExitDist, 12) * 8;
            if (toleratePlantProximity && loc.furniture != null)
            {
                // Strong penalty used only by the extreme tiny-map fallback: clean tiles remain strongly preferred.
                int minPlantDist = int.MaxValue;
                for (int i = 0; i < block.Count; i++)
                {
                    Point p = block[i];
                    for (int fi = 0; fi < loc.furniture.Count; fi++)
                    {
                        var pf = loc.furniture[fi];
                        if (pf == null || !GrownChildHomeDecorService.IsDecorativePlantId(pf.QualifiedItemId))
                            continue;
                        int d = Math.Abs(p.X - (int)pf.TileLocation.X) + Math.Abs(p.Y - (int)pf.TileLocation.Y);
                        if (d < minPlantDist)
                            minPlantDist = d;
                    }
                }
                if (minPlantDist < 3)
                    score -= 5000 * (3 - minPlantDist);
            }
            return score;
        }

        // Priority 1: Compact 2x2 greenhouse corner block (when needing 3..4 pots or placing fresh)
        if (needed >= 2)
        {
            List<Point>? best2x2 = null;
            int bestScore = int.MinValue;

            foreach (Point p in bp.ReachableFloor)
            {
                Point[] quad = { p, new(p.X + 1, p.Y), new(p.X, p.Y + 1), new(p.X + 1, p.Y + 1) };
                bool allOk = true;
                for (int i = 0; i < 4; i++)
                {
                    if (!IsPotTileValidForGreenhouseNook(loc, bp, quad[i], ignoreExistingPots, toleratePlantProximity))
                    {
                        allOk = false;
                        break;
                    }
                }
                if (!allOk)
                    continue;

                int score = ScoreBlock(quad);
                if (score <= bestScore || score == int.MinValue)
                    continue;
                if (!AreAllBlockTilesWaterableAndConnected(loc, bp, quad, ignoreExistingPots))
                    continue;

                bestScore = score;
                best2x2 = new List<Point>(quad);
            }

            if (best2x2 != null)
            {
                for (int i = 0; i < Math.Min(needed, best2x2.Count); i++)
                    result.Add(best2x2[i]);
                return result;
            }
        }

        // Priority 2: Compact 2x1 / 1x2 wall-hugging pair (for tight custom rooms)
        if (needed >= 2)
        {
            List<Point>? bestPair = null;
            int bestScore = int.MinValue;
            Point[] pairOffsets = { new(1, 0), new(0, 1) };

            foreach (Point p in bp.ReachableFloor)
            {
                if (!IsPotTileValidForGreenhouseNook(loc, bp, p, ignoreExistingPots, toleratePlantProximity))
                    continue;
                for (int oi = 0; oi < pairOffsets.Length; oi++)
                {
                    Point p2 = new(p.X + pairOffsets[oi].X, p.Y + pairOffsets[oi].Y);
                    if (!IsPotTileValidForGreenhouseNook(loc, bp, p2, ignoreExistingPots, toleratePlantProximity))
                        continue;
                    Point[] pair = { p, p2 };
                    int score = ScoreBlock(pair);
                    if (score <= bestScore || score == int.MinValue)
                        continue;
                    if (!AreAllBlockTilesWaterableAndConnected(loc, bp, pair, ignoreExistingPots))
                        continue;
                    bestScore = score;
                    bestPair = new List<Point>(pair);
                }
            }

            if (bestPair != null)
            {
                result.AddRange(bestPair);
                if (result.Count >= needed)
                    return result;
            }
        }

        // Priority 3: Fill any remaining slots with best wall-hugging / clustered tiles (strictly never mid-floor)
        var pickedSet = new HashSet<Point>(result);
        while (result.Count < needed)
        {
            Point bestSingle = Point.Zero;
            int bestScore = int.MinValue;
            foreach (Point p in bp.ReachableFloor)
            {
                if (pickedSet.Contains(p) || !IsPotTileValidForGreenhouseNook(loc, bp, p, ignoreExistingPots, toleratePlantProximity))
                    continue;
                var trial = new List<Point>(result) { p };
                int score = ScoreBlock(new[] { p });
                if (score <= bestScore || score == int.MinValue)
                    continue;
                if (!AreAllBlockTilesWaterableAndConnected(loc, bp, trial, ignoreExistingPots))
                    continue;
                bestScore = score;
                bestSingle = p;
            }
            if (bestSingle == Point.Zero)
                break;
            result.Add(bestSingle);
            pickedSet.Add(bestSingle);
        }

        return result;
    }

    /// <summary>
    /// Smoothly migrates legacy center-of-room empty child-owned Garden Pots into a compact 2x2 corner greenhouse nook.
    /// 100% player-safe and crop-safe: NEVER touches player pots and NEVER moves a pot holding a living crop.
    /// </summary>
    private static void RelocateLegacyCenterEmptyIndoorPots(
        GameLocation loc,
        string childNpcId,
        InteriorBlueprintMap bp,
        List<(Vector2 Tile, IndoorPot Pot)> existingPots)
    {
        if (existingPots.Count == 0)
            return;

        var movableEmpty = new List<(Vector2 Tile, IndoorPot Pot)>();
        for (int i = 0; i < existingPots.Count; i++)
        {
            var (tile, pot) = existingPots[i];
            // Never move any pot with a living crop!
            if (pot.hoeDirt.Value?.crop != null && !pot.hoeDirt.Value.crop.dead.Value)
                continue;
            // v9.4.0 (M4): a Tea Sapling planted in the pot lives in pot.bush.Value, not in hoeDirt.crop
            if (pot.bush.Value != null)
                continue;

            Point pt = tile.ToPoint();
            bool touchesWall = CountAdjacentSolidWalls(bp.ReachableFloor, pt) > 0;
            bool inLegacyFh1Center = bp.LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom && pt.X >= 11 && pt.X <= 16 && pt.Y <= 9;
            bool inLegacyShedCenter = bp.LayoutKind == InteriorLayoutKind.ShedSingleRoom && pt.X >= 1 && pt.X <= 4 && pt.Y == 8;
            bool overlapsRug = loc.furniture != null && loc.furniture.Any(f =>
                f != null && f.furniture_type.Value == Furniture.rug
                && f.boundingBox.Value.Intersects(new Rectangle(pt.X * 64, pt.Y * 64, 64, 64)));

            if (!touchesWall || inLegacyFh1Center || inLegacyShedCenter || overlapsRug)
                movableEmpty.Add((tile, pot));
        }

        if (movableEmpty.Count == 0)
            return;

        var ignoreSet = new HashSet<Point>(movableEmpty.Select(m => m.Tile.ToPoint()));
        var newSpots = SelectIndoorPotNookTiles(loc, childNpcId, bp, movableEmpty.Count, existingPots, ignoreSet);
        if (newSpots.Count < movableEmpty.Count)
            return;

        // Verify none of the destinations collide with the old spots we haven't removed yet
        for (int i = 0; i < movableEmpty.Count; i++)
            loc.objects.Remove(movableEmpty[i].Tile);

        for (int i = 0; i < movableEmpty.Count; i++)
        {
            Point dst = newSpots[i];
            Vector2 dstVec = dst.ToVector2();
            var pot = movableEmpty[i].Pot;
            pot.TileLocation = dstVec;
            if (pot.hoeDirt.Value != null)
            {
                pot.hoeDirt.Value.Location = loc;
                pot.hoeDirt.Value.Tile = dstVec;
            }
            loc.objects[dstVec] = pot;
            NpcActionExecutor.InvalidateWalkabilityTile(loc, movableEmpty[i].Tile.ToPoint());
            NpcActionExecutor.InvalidateWalkabilityTile(loc, dst);
        }
    }

    /// <summary>
    /// v9.3.10 (A1b): a child-tagged machine / Garden Pot that LEFT an interior (picked up by a player) stops counting
    /// as the child's: its owner tag is cleared on the very instance the player now carries, so wherever it is placed
    /// later it is a normal player item. A same-location move (instance still in the list) keeps the tag. Local
    /// instance data only (the picking client owns the carried item), so this is not gated to the host.
    /// </summary>
    internal static void OnIndoorChildObjectsRemoved(GameLocation loc, IEnumerable<KeyValuePair<Vector2, StardewValley.Object>> removed)
    {
        if (loc == null || loc.IsOutdoors || removed == null)
            return;

        foreach (var kv in removed)
        {
            var obj = kv.Value;
            if (obj?.modData == null || !obj.modData.ContainsKey(MiniFarmOwnerModDataKey))
                continue;
            if (loc.objects.TryGetValue(kv.Key, out var stillThere) && ReferenceEquals(stillThere, obj))
                continue;
            bool movedWithinLocation = false;
            foreach (var other in loc.objects.Values)
            {
                if (ReferenceEquals(other, obj)) { movedWithinLocation = true; break; }
            }
            if (movedWithinLocation)
                continue;

            string owner = obj.modData[MiniFarmOwnerModDataKey];
            obj.modData.Remove(MiniFarmOwnerModDataKey);
            if (obj is IndoorPot pot && pot.hoeDirt.Value?.modData != null)
                pot.hoeDirt.Value.modData.Remove(MiniFarmOwnerModDataKey);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Ownership] '{obj.QualifiedItemId}' left '{loc.NameOrUniqueName}' ({kv.Key.X},{kv.Key.Y}); it no longer belongs to child '{owner}'.",
                LogLevel.Trace);
        }
    }

    private static string IndoorPotsProvisionedKey(string childNpcId) => $"{MiniFarmOwnerModDataKey}/PotsProvisioned/{childNpcId}";

    /// <summary>
    /// v9.3.10 (C2a): how many Garden Pots were already handed out for free in this interior. Legacy interiors (no counter
    /// yet) that already hold the child's pots count as fully provisioned, so pots taken before the update are not refilled.
    /// </summary>
    private static int ReadIndoorPotsProvisioned(GameLocation loc, string childNpcId, int existingCount)
    {
        if (loc.modData.TryGetValue(IndoorPotsProvisionedKey(childNpcId), out string? raw)
            && int.TryParse(raw, out int value))
            return Math.Clamp(value, 0, 4);
        return existingCount > 0 ? 4 : 0;
    }

    private static void WriteIndoorPotsProvisioned(GameLocation loc, string childNpcId, int value)
    {
        loc.modData[IndoorPotsProvisionedKey(childNpcId)] = Math.Clamp(value, 0, 4).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>v9.3.10 (C2a): the mod itself removed <paramref name="removedCount"/> of the child's pots: they may be provisioned again.</summary>
    internal static void ReleaseIndoorPotsProvisioned(GameLocation loc, string childNpcId, int removedCount)
    {
        if (loc == null || string.IsNullOrWhiteSpace(childNpcId) || removedCount <= 0)
            return;
        int current = loc.modData.TryGetValue(IndoorPotsProvisionedKey(childNpcId), out string? raw) && int.TryParse(raw, out int v) ? v : 4;
        WriteIndoorPotsProvisioned(loc, childNpcId, current - removedCount);
    }

    public static bool HasPendingIndoorPotWork(GameLocation? cottageLoc, GrownChildProfile? profile)
    {
        if (cottageLoc == null || profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return false;

        var pots = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);
        if (pots.Count == 0)
            return TryPeekOwnedSeasonalSeed(profile, isIndoorPot: true, out _);

        for (int i = 0; i < pots.Count; i++)
        {
            var hd = pots[i].Pot.hoeDirt.Value;
            if (hd == null) continue;
            if (IsChildHarvestableCrop(hd, profile.ChildNpcId)
                || (hd.crop != null && !hd.crop.dead.Value && hd.state.Value == HoeDirt.dry))
                return true;
            if ((hd.crop == null || hd.crop.dead.Value) && TryPeekOwnedSeasonalSeed(profile, isIndoorPot: true, out _))
                return true;
        }

        return false;
    }

    public static void CleanupEmptyIndoorPotsOnSpring(GameLocation? cottageLoc, string? childNpcId)
    {
        if (cottageLoc == null || string.IsNullOrWhiteSpace(childNpcId))
            return;

        var pots = GetOwnedIndoorPots(cottageLoc, childNpcId);
        int removed = 0;
        for (int i = 0; i < pots.Count; i++)
        {
            var (tile, pot) = pots[i];
            var hd = pot.hoeDirt.Value;
            if (hd?.crop != null && !hd.crop.dead.Value)
                continue;
            // v9.4.0 (M4): never delete a pot holding a player's Tea Sapling (pot.bush.Value)
            if (pot.bush.Value != null)
                continue;
            cottageLoc.objects.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(cottageLoc, tile.ToPoint());
            removed++;
        }
        // v9.3.10 (C2a): pots stored away by the child in spring are provisioned again next winter
        ReleaseIndoorPotsProvisioned(cottageLoc, childNpcId, removed);
    }

    private static ChildPhysicalWorkOrder? TryPickNextIndoorPotOrder(GameLocation cottageLoc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        var pots = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);
        if (pots.Count == 0)
            return null;

        // 1. Harvest ready indoor pot crops
        var ready = pots
            .Where(p => IsChildHarvestableCrop(p.Pot.hoeDirt.Value, profile.ChildNpcId))
            .OrderBy(p => Vector2.DistanceSquared(npc.Tile, p.Tile))
            .FirstOrDefault();
        if (ready.Pot != null)
        {
            return new ChildPhysicalWorkOrder
            {
                Kind = ChildWorkOrderKind.PotHarvest,
                LocationName = cottageLoc.NameOrUniqueName,
                TargetTile = ready.Tile,
                StartedTick = gameTick,
                LastTile = npc.Tile
            };
        }

        // 2. Water dry indoor pot crops
        var dry = pots
            .Where(p => p.Pot.hoeDirt.Value?.crop != null
                && !p.Pot.hoeDirt.Value.crop.dead.Value
                && p.Pot.hoeDirt.Value.state.Value == HoeDirt.dry)
            .OrderBy(p => Vector2.DistanceSquared(npc.Tile, p.Tile))
            .FirstOrDefault();
        if (dry.Pot != null)
        {
            return new ChildPhysicalWorkOrder
            {
                Kind = ChildWorkOrderKind.PotWater,
                LocationName = cottageLoc.NameOrUniqueName,
                TargetTile = dry.Tile,
                StartedTick = gameTick,
                LastTile = npc.Tile
            };
        }

        // 3. Plant empty indoor pots (strictly consuming real SeedInventory!)
        if (TryPeekOwnedSeasonalSeed(profile, isIndoorPot: true, out _))
        {
            for (int i = 0; i < pots.Count; i++)
            {
                var (tile, pot) = pots[i];
                if (pot.hoeDirt.Value == null)
                    continue;
                if (pot.hoeDirt.Value.crop != null && !pot.hoeDirt.Value.crop.dead.Value)
                    continue;

                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.PotPlant,
                    LocationName = cottageLoc.NameOrUniqueName,
                    TargetTile = tile,
                    SeedSlotIndex = i,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        return null;
    }

    private void TickIndoorPotWorkOrder(
        GameLocation cottageLoc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ChildPhysicalWorkOrder order,
        ulong gameTick)
    {
        float dist = Vector2.Distance(npc.Tile, order.TargetTile);
        if (dist <= 1.85f)
        {
            npc.controller = null;
            npc.temporaryController = null;
            npc.Halt();
            npc.faceGeneralDirection(new Vector2(order.TargetTile.X * 64f + 32f, order.TargetTile.Y * 64f + 32f));

            ExecuteIndoorPotOrderOnArrival(cottageLoc, npc, profile, owner, order, gameTick);
            _activeWorkOrders.Remove(profile.ChildNpcId);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + PostGardenActionPauseTicks;
            return;
        }

        if (Vector2.Distance(npc.Tile, order.LastTile) < 0.15f)
            order.StuckTicks += 10;
        else
        {
            order.StuckTicks = 0;
            order.LastTile = npc.Tile;
        }

        if (!order.PathRequested || npc.controller == null)
        {
            Point adj = NpcActionExecutor.GetAdjacentWalkableTile(cottageLoc, order.TargetTile.ToPoint(), npc.TilePoint, npc);
            NpcActionExecutor.TryStartPathTo(npc, cottageLoc, adj, allowWarpExit: false);
            order.PathRequested = true;
        }

        if (gameTick >= order.StartedTick + OrderTimeoutTicks || order.StuckTicks >= 120)
        {
            npc.controller = null;
            npc.Halt();
            _activeWorkOrders.Remove(profile.ChildNpcId);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
        }
    }

    private void ExecuteIndoorPotOrderOnArrival(
        GameLocation cottageLoc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ChildPhysicalWorkOrder order,
        ulong gameTick)
    {
        if (!cottageLoc.objects.TryGetValue(order.TargetTile, out var obj) || obj is not IndoorPot pot || pot.hoeDirt.Value == null)
            return;

        switch (order.Kind)
        {
            case ChildWorkOrderKind.PotPlant:
            {
                if (pot.hoeDirt.Value.crop != null && pot.hoeDirt.Value.crop.dead.Value)
                    pot.hoeDirt.Value.destroyCrop(showAnimation: false);
                if (pot.hoeDirt.Value.crop != null)
                    return;

                if (!TryPeekOwnedSeasonalSeed(profile, isIndoorPot: true, out string seedId))
                    return;
                string resolvedSeedId = UnqualifySeedId(Crop.ResolveSeedId(seedId, cottageLoc));
                if (!Crop.TryGetData(resolvedSeedId, out _))
                    return;

                try
                {
                    pot.hoeDirt.Value.Location = cottageLoc;
                    pot.hoeDirt.Value.Tile = order.TargetTile;
                    var potCrop = new Crop(resolvedSeedId, (int)order.TargetTile.X, (int)order.TargetTile.Y, cottageLoc);
                    GrownChildHarvestMath.TagChildCrop(potCrop, profile.ChildNpcId);
                    // v9.3.13 Real owned Speed-Gro into the pot soil before the seed (never over existing fertilizer)
                    bool speedGroApplied = TryApplyOwnedSpeedGro(profile, pot.hoeDirt.Value, resolvedSeedId, longHorizon: true);
                    pot.hoeDirt.Value.crop = potCrop;
                    TryConsumeOwnedSeed(profile, seedId);
                    var potFarmer = owner ?? Game1.MasterPlayer ?? Game1.player;
                    if (pot.hoeDirt.Value.HasFertilizer() && potFarmer != null)
                        pot.hoeDirt.Value.applySpeedIncreases(potFarmer);
                    if (speedGroApplied)
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    cottageLoc.playSound("seeds", order.TargetTile);
                }
                catch (Exception ex) { GrownChildDiag.Ignored("MiniFarm", ex); return; }

                if (!_didPlantBubbleToday.Contains(profile.ChildNpcId)
                    && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(cottageLoc, npc, gameTick))
                {
                    _didPlantBubbleToday.Add(profile.ChildNpcId);
                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                    string key = $"grown_child.minifarm.plant.v{Game1.random.Next(1, 3)}";
                    string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3800);
                    BubbleBreathingDirector.Instance.RecordSpeech(cottageLoc, npc, gameTick, 3800, isPrioritySpeech: false);
                }
                break;
            }

            case ChildWorkOrderKind.PotWater:
            {
                if (pot.hoeDirt.Value.crop == null || pot.hoeDirt.Value.crop.dead.Value || pot.hoeDirt.Value.state.Value != HoeDirt.dry)
                    return;

                ToolAnimationService.PlayWateringCanPour(cottageLoc, npc, order.TargetTile.ToPoint());
                pot.Water();

                if (!_didWaterBubbleToday.Contains(profile.ChildNpcId)
                    && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(cottageLoc, npc, gameTick))
                {
                    _didWaterBubbleToday.Add(profile.ChildNpcId);
                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                    string key = $"grown_child.minifarm.water.v{Game1.random.Next(1, 3)}";
                    string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3800);
                    BubbleBreathingDirector.Instance.RecordSpeech(cottageLoc, npc, gameTick, 3800, isPrioritySpeech: false);
                }
                break;
            }

            case ChildWorkOrderKind.PotHarvest:
            {
                var hd = pot.hoeDirt.Value;
                // v9.3.11 only a ready crop the child itself planted, and only with the economy on (D4)
                if (!IsChildHarvestableCrop(hd, profile.ChildNpcId))
                    return;

                try
                {
                    cottageLoc.playSound("harvest", order.TargetTile);
                    npc.doEmote(20);
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

                // v9.3.11 (D7): vanilla quality / stack / extra harvest (garden pots use the pot's real fertilizer)
                var potEntries = HarvestChildCropVanilla(hd, order.TargetTile, profile, forceRemove: false, showAnimation: true);
                if (potEntries.Count == 0)
                    break;

                bool dueForGift = (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3;
                int firstToStore = 0;
                if (dueForGift && owner != null)
                {
                    DeliverHarvestShareToParent(cottageLoc, npc, profile, owner, potEntries[0], gameTick, forceLetter: false);
                    firstToStore = 1;
                }
                // v9.3.6 Real workshop supply / A-1/A-3 persistent HarvestBasketIds shipped at the exterior Shipping Bin
                StoreHarvestEntries(profile, potEntries, firstToStore);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                break;
            }
        }
    }

    private void TryTriggerPendingSeasonWitherScene(ulong gameTick)
    {
        if (Game1.player == null || Game1.currentLocation == null)
            return;
        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
            || Game1.fadeToBlack || Game1.globalFade || Game1.paused || Game1.currentMinigame != null
            || Game1.chatBox?.isActive() == true
            || GrownChildApproachService.Instance.HasActiveApproach)
            return;
        if (Game1.currentLocation == null || (!Game1.currentLocation.IsOutdoors && Game1.currentLocation is not (FarmHouse or DecoratableLocation)) || Game1.currentLocation.afterQuestion != null)
            return;

        var localFarmer = Game1.player;
        var reg = GrownChildRegistryService.Instance;

        foreach (var kv in _pendingSeasonWitherByChild.ToList())
        {
            string childId = kv.Key;
            int deadCount = kv.Value;
            if (_seasonWitherShownToday.Contains(childId))
            {
                _pendingSeasonWitherByChild.Remove(childId);
                continue;
            }
            if (!reg.TryGetProfile(childId, out var profile) || profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            {
                _pendingSeasonWitherByChild.Remove(childId);
                continue;
            }
            if (profile.OwnerFarmerId != localFarmer.UniqueMultiplayerID && Game1.IsMultiplayer)
                continue;
            if (reg.HasBlockingMilestonePending(profile))
                continue;

            _pendingSeasonWitherByChild.Remove(childId);
            GrownChildApproachService.Instance.RequestApproachAndSpeak(
                profile,
                localFarmer,
                onArrived: () =>
                {
                    if (!Context.IsWorldReady || _seasonWitherShownToday.Contains(childId))
                        return;
                    ShowSeasonWitherSadDialogue(profile, localFarmer, deadCount);
                },
                onCancelled: () =>
                {
                    if (!_seasonWitherShownToday.Contains(childId))
                    {
                        _pendingSeasonWitherByChild[childId] = deadCount;
                        _seasonWitherEarliestTick = ModEntry.CurrentTick + 120UL;
                    }
                });
            return;
        }
    }

    public void ShowSeasonWitherSadDialogue(GrownChildProfile profile, Farmer owner, int deadCount)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;

        _seasonWitherShownToday.Add(profile.ChildNpcId);
        _pendingSeasonWitherByChild.Remove(profile.ChildNpcId);

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            deadCount = Math.Max(1, deadCount).ToString(),
            savings = profile.SavingsGold.ToString("N0")
        };

        string sadSpeech = I18n.Get("grown_child.season_wither.sad_speech", tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.season_wither.question", tokens);
            var options = new List<Response>(2);
            bool canLend = profile.LoanOwedToParentGold == 0 && owner.Money >= GrownChildEconomyService.ParentLoanAmountGold;
            if (canLend)
            {
                options.Add(new Response("wither_lend_1000", I18n.Get("grown_child.season_wither.opt_lend", tokens)));
            }
            options.Add(new Response("wither_encourage", I18n.Get("grown_child.season_wither.opt_encourage", tokens)));

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, options.ToArray(), (Farmer who, string answer) =>
            {
                Farmer activeFarmer = who ?? owner ?? Game1.player;
                var liveNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

                if (string.Equals(answer, "wither_lend_1000", StringComparison.OrdinalIgnoreCase))
                {
                    if (activeFarmer.Money >= GrownChildEconomyService.ParentLoanAmountGold && profile.LoanOwedToParentGold == 0)
                    {
                        // v9.0 Single loan path: the canonical decision handler charges the lender (Host locally,
                        // Farmhand on its client + Host confirmation/refund), credits the child, records the
                        // "loan_from_parent" ledger entry and grants the friendship bonus. Legacy "parent_loan"
                        // entries in older saves keep their stored label.
                        bool lent = GrownChildEconomyService.Instance.ApplyParentLoanDecision(
                            profile.ChildNpcId,
                            "approve_parent_loan_1000",
                            activeFarmer.UniqueMultiplayerID,
                            showFeedbackToLocalPlayer: false);
                        if (lent && Context.IsMainPlayer)
                        {
                            profile.LowFundsSinceTotalDay = 0;
                            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        }

                        try
                        {
                            Game1.playSound("coin");
                            liveNpc?.doEmote(20);
                        }
                        catch (Exception ex)
                        {
                            ModEntry.ModMonitor?.Log($"[GrownChildren][Loan] wither loan feedback failed: {ex.Message}", LogLevel.Trace);
                        }

                        string reply = I18n.Get("grown_child.season_wither.reply_lend", tokens);
                        if (liveNpc != null)
                            Game1.DrawDialogue(new Dialogue(liveNpc, null, $"{reply}$h"));
                        else
                        {
                            Game1.addHUDMessage(new HudNotice(reply, HUDMessage.achievement_type));
                            DelayedAction.functionAfterDelay(() => NpcActionExecutor.EnsurePlayerControlReleased(activeFarmer, Game1.currentLocation), 180);
                        }
                    }
                    else
                    {
                        DelayedAction.functionAfterDelay(() => NpcActionExecutor.EnsurePlayerControlReleased(activeFarmer, Game1.currentLocation), 180);
                    }
                }
                else if (string.Equals(answer, "wither_encourage", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (liveNpc != null)
                        {
                            liveNpc.doEmote(20);
                            activeFarmer.changeFriendship(60, liveNpc);
                        }
                    }
                    catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                    string reply = I18n.Get("grown_child.season_wither.reply_encourage", tokens);
                    if (liveNpc != null)
                        Game1.DrawDialogue(new Dialogue(liveNpc, null, $"{reply}$h"));
                    else
                    {
                        Game1.addHUDMessage(new HudNotice(reply, HUDMessage.newQuest_type));
                        DelayedAction.functionAfterDelay(() => NpcActionExecutor.EnsurePlayerControlReleased(activeFarmer, Game1.currentLocation), 180);
                    }
                }
                else
                {
                    DelayedAction.functionAfterDelay(() => NpcActionExecutor.EnsurePlayerControlReleased(activeFarmer, Game1.currentLocation), 220);
                }
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(28);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{sadSpeech}$s"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Seed Shop Visit
    // ─────────────────────────────────────────────────────────────────────────

    private void TickSeedShopVisit(NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        var shopLoc = npc.currentLocation;
        if (shopLoc == null) return;

        bool isJoja = string.Equals(shopLoc.NameOrUniqueName, "JojaMart", StringComparison.OrdinalIgnoreCase);
        Point counterTile = isJoja ? new Point(10, 23) : new Point(6, 19);

        // Walk physically up to Pierre's / JojaMart's counter first before completing the purchase!
        if (Vector2.Distance(npc.Tile, counterTile.ToVector2()) > 2.5f)
        {
            if (npc.controller == null)
            {
                NpcActionExecutor.TryStartPathTo(npc, shopLoc, counterTile, allowWarpExit: false);
            }
            return;
        }

        npc.faceDirection(0); // Face counter / Pierre / cashier

        bool bought = GrownChildEconomyService.Instance.TryPurchaseRealSeasonalSeeds(
            npc, profile, owner, GrownChildTerritoryHelper.ResolveTerritoryLocation(profile), gameTick, out int qty, out _, out _, forceForQa: false);

        if (bought && qty > 0)
        {
            _didShopBubbleToday.Add(profile.ChildNpcId);
            _shopDoneTickByChild[profile.ChildNpcId] = gameTick;
            return;
        }

        if (!_shopDoneTickByChild.ContainsKey(profile.ChildNpcId))
            _shopDoneTickByChild[profile.ChildNpcId] = gameTick;

        if (_didShopBubbleToday.Contains(profile.ChildNpcId))
            return;

        bool anyPlayerNearby = Game1.getOnlineFarmers().Any(f =>
            f?.currentLocation != null
            && string.Equals(f.currentLocation.NameOrUniqueName, shopLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
            && Vector2.Distance(f.Tile, npc.Tile) <= 10f);

        if (!anyPlayerNearby)
            return;

        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(shopLoc, npc, gameTick))
            return;

        _didShopBubbleToday.Add(profile.ChildNpcId);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string key = $"grown_child.shop.seeds.v{Game1.random.Next(1, 4)}";
        string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
        try { shopLoc.playSound("coin"); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        npc.doEmote(32);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4200);
        BubbleBreathingDirector.Instance.RecordSpeech(shopLoc, npc, gameTick, 4200, isPrioritySpeech: false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Safe Mini-Garden Discovery & Double-Shielded Tile Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static string PickSeasonalSeedId(int seedIndex, int growthStage = 2)
    {
        bool useStage3 = growthStage >= 3;
        string[] pool = (Game1.currentSeason ?? "spring").ToLowerInvariant() switch
        {
            "summer" => useStage3 ? Stage3SummerSeedIds : SummerSeedIds,
            "fall" => useStage3 ? Stage3FallSeedIds : FallSeedIds,
            _ => useStage3 ? Stage3SpringSeedIds : SpringSeedIds
        };

        return pool[Math.Abs(seedIndex) % pool.Length];
    }

    public static void QueueHarvestShareLetter(GrownChildProfile profile, Farmer owner, string qualifiedCropId, string? cropDisplayName = null)
    {
        var mail = DynamicMailService.Instance;
        if (mail == null || profile == null || owner == null)
            return;
        // v9.3.11 accepts a basket entry "qid|quality" (the mail attachment itself is always quality 0 in vanilla)
        if (!GrownChildHarvestMath.TryParseEntry(qualifiedCropId, out string parsedQid, out _))
            return;
        qualifiedCropId = parsedQid;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string? cropName = cropDisplayName;
        if (string.IsNullOrWhiteSpace(cropName))
        {
            cropName = ItemRegistry.Create(qualifiedCropId, 1)?.DisplayName ?? qualifiedCropId;
        }

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            cropName
        };

        string title = I18n.Get("grown_child.mail.harvest_title", tokens);
        string bodyText = I18n.Get("grown_child.mail.harvest_body", tokens);

        string safeId = new string(profile.ChildNpcId.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        string mailId = $"ValleyBuddies_ChildHarvest_{safeId}_Y{Game1.year}_{Game1.currentSeason}_D{Game1.dayOfMonth}_{Game1.random.Next(100, 999)}";
        // v9.3.11: exactly the 1 real unit taken from the harvest (vanilla mail attachments carry no quality)
        string fullPayload = $"{bodyText}%item id {qualifiedCropId} 1 %%[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);
    }
}
