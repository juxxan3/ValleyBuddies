using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMiniFarmService
{
    /// <summary>
    /// Strict double-shield predicate: returns true ONLY when a HoeDirt explicitly carries
    /// this exact grown child's MiniFarmOwnerModDataKey. Prevents ever altering any player crop.
    /// </summary>
    public static bool IsOwnedMiniFarmDirt(HoeDirt? hd, string childNpcId)
    {
        return hd != null
            && !string.IsNullOrWhiteSpace(childNpcId)
            && hd.modData.TryGetValue(MiniFarmOwnerModDataKey, out string? ownerId)
            && string.Equals(ownerId, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    private ChildPhysicalWorkOrder? TryPickNextMiniFarmOrder(GameLocation farm, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        int basketCount = profile.HarvestBasketIds?.Count ?? 0;

        // Priority 0: Full basket (>= 8 harvested crops) -> walk physically to the nearest Shipping Bin on Farm!
        if (basketCount >= 8)
        {
            Vector2 binTileFull = FindNearestShippingBinTile(farm, npc.Tile);
            if (binTileFull != Vector2.Zero)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.SellAtBin,
                    TargetTile = binTileFull,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
            FlushPendingBinSaleIfAny(profile, gameTick);
        }

        // Priority 1: Harvest ready crops into the child's harvest basket (STRICTLY owned mini-farm dirt)
        var ownedPlots = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId);
        var readyPlot = ownedPlots
            .Where(p => IsOwnedMiniFarmDirt(p.Dirt, profile.ChildNpcId)
                && p.Dirt.crop != null
                && p.Dirt.readyForHarvest()
                && !IsWorkTileTemporarilySkipped(profile.ChildNpcId, p.Tile.ToPoint(), gameTick))
            .OrderBy(p => Vector2.DistanceSquared(npc.Tile, p.Tile))
            .FirstOrDefault();
        if (readyPlot.Dirt != null)
        {
            return new ChildPhysicalWorkOrder
            {
                Kind = ChildWorkOrderKind.Harvest,
                TargetTile = readyPlot.Tile,
                StartedTick = gameTick,
                LastTile = npc.Tile
            };
        }

        // Priority 1B: Finished harvesting all ready crops & carrying >= 1 crop in basket -> carry basket physically to Shipping Bin!
        if (basketCount > 0)
        {
            Vector2 binTile = FindNearestShippingBinTile(farm, npc.Tile);
            if (binTile != Vector2.Zero)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.SellAtBin,
                    TargetTile = binTile,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
            FlushPendingBinSaleIfAny(profile, gameTick);
        }

        // Priority 2: Water ALL dry owned live crops on non-rainy days (STRICT priority over ClearDeadCrop / Plant / Till / ClearDebris / ChopZoneTree!)
        if (!farm.IsRainingHere())
        {
            var allDryPlots = ownedPlots
                .Where(p => IsOwnedMiniFarmDirt(p.Dirt, profile.ChildNpcId)
                    && p.Dirt.crop != null
                    && !p.Dirt.crop.dead.Value
                    && p.Dirt.state.Value == HoeDirt.dry)
                .OrderBy(p => Vector2.DistanceSquared(npc.Tile, p.Tile))
                .ToList();
            if (allDryPlots.Count > 0)
            {
                var dryPlot = allDryPlots.FirstOrDefault(p => !IsWorkTileTemporarilySkipped(profile.ChildNpcId, p.Tile.ToPoint(), gameTick));
                if (dryPlot.Dirt == null)
                    dryPlot = allDryPlots[0];
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.Water,
                    TargetTile = dryPlot.Tile,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        // Priority 2B (v8.9.6): Physically clear withered/dead crops from owned mini-farm dirt (e.g. after season change)
        var deadPlot = ownedPlots
            .Where(p => IsOwnedMiniFarmDirt(p.Dirt, profile.ChildNpcId)
                && p.Dirt.crop != null
                && p.Dirt.crop.dead.Value
                && !IsWorkTileTemporarilySkipped(profile.ChildNpcId, p.Tile.ToPoint(), gameTick))
            .OrderBy(p => Vector2.DistanceSquared(npc.Tile, p.Tile))
            .FirstOrDefault();
        if (deadPlot.Dirt != null)
        {
            return new ChildPhysicalWorkOrder
            {
                Kind = ChildWorkOrderKind.ClearDeadCrop,
                TargetTile = deadPlot.Tile,
                StartedTick = gameTick,
                LastTile = npc.Tile
            };
        }

        // Priority 3: 2-step visible mini-farm planting (STRICTLY consumes real SeedInventory — zero free seeds!)
        // v8.9.5 Guard: newly moved-in Farmer waits until parent answers the farm-zone question before tilling random ground!
        bool qaForcedNow = _qaRoutineActiveUntilTick.TryGetValue(profile.ChildNpcId, out ulong qaUntilNow) && gameTick < qaUntilNow;
        if (!GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile) && !qaForcedNow)
            return null;

        if (IsAllSeasonTerritory(farm) || !string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
        {
            int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
            bool hasCustomZone = profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty;
            bool hasOwnedSeed = TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out string ownedSeedId, farm);
            List<Vector2>? safeTiles = (hasOwnedSeed || !hasCustomZone) ? GetSafeMiniFarmTiles(farm, profile) : null;

            if (hasOwnedSeed && safeTiles != null)
            {
                string resolvedSeedId = UnqualifySeedId(Crop.ResolveSeedId(ownedSeedId, farm));

                // 3A: Plant on already-tilled owned HoeDirt first so till -> pause 35 ticks -> plant flows naturally!
                for (int i = 0; i < safeTiles.Count; i++)
                {
                    Vector2 tile = safeTiles[i];
                    if (IsWorkTileTemporarilySkipped(profile.ChildNpcId, tile.ToPoint(), gameTick))
                        continue;
                    if (!farm.terrainFeatures.TryGetValue(tile, out var tf) || tf is not HoeDirt hd || !IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
                        continue;
                    if (hd.crop != null && !hd.crop.dead.Value)
                        continue;

                    if (!Crop.TryGetData(resolvedSeedId, out _)
                        || !farm.CanPlantSeedsHere(resolvedSeedId, (int)tile.X, (int)tile.Y, isGardenPot: false, out _))
                    {
                        continue;
                    }

                    return new ChildPhysicalWorkOrder
                    {
                        Kind = ChildWorkOrderKind.Plant,
                        TargetTile = tile,
                        SeedSlotIndex = i,
                        StartedTick = gameTick,
                        LastTile = npc.Tile
                    };
                }

                // 3B: Till any untouched Diggable mini-farm tile with the Hoe!
                for (int i = 0; i < safeTiles.Count; i++)
                {
                    Vector2 tile = safeTiles[i];
                    if (IsWorkTileTemporarilySkipped(profile.ChildNpcId, tile.ToPoint(), gameTick))
                        continue;
                    if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
                    {
                        if (tf is HoeDirt)
                            continue;
                        if (tf is not Grass)
                            continue;
                    }

                    if (!Crop.TryGetData(resolvedSeedId, out _)
                        || !farm.CanPlantSeedsHere(resolvedSeedId, (int)tile.X, (int)tile.Y, isGardenPot: false, out _))
                    {
                        continue;
                    }

                    return new ChildPhysicalWorkOrder
                    {
                        Kind = ChildWorkOrderKind.Till,
                        TargetTile = tile,
                        SeedSlotIndex = i,
                        StartedTick = gameTick,
                        LastTile = npc.Tile
                    };
                }
            }
            else if (!hasOwnedSeed && GrownChildEconomyService.IsEligibleForParentLoanRequest(profile))
            {
                // Out of seasonal seeds & operating funds -> arm heartfelt 1,000g parent loan check!
                GrownChildEconomyService.Instance.ArmParentLoanOrRepaymentIfEligible();
            }

            // Priority 4: Proactively clear natural twigs/stones/weeds/grass/wild trees covering candidate mini-farm tiles
            if ((hasCustomZone || (safeTiles != null && safeTiles.Count < maxTiles))
                && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false)
            {
                if (TryPickMiniFarmCandidateDebrisTile(farm, profile, npc.Tile, out Vector2 debrisTile, gameTick))
                {
                    return new ChildPhysicalWorkOrder
                    {
                        Kind = ChildWorkOrderKind.ClearDebris,
                        TargetTile = debrisTile,
                        StartedTick = gameTick,
                        LastTile = npc.Tile
                    };
                }

                if (hasCustomZone && TryPickCustomZoneTreeTile(farm, profile, npc.Tile, out Vector2 treeTile, gameTick))
                {
                    return new ChildPhysicalWorkOrder
                    {
                        Kind = ChildWorkOrderKind.ChopZoneTree,
                        TargetTile = treeTile,
                        StartedTick = gameTick,
                        LastTile = npc.Tile
                    };
                }
            }
        }

        return null;
    }

    public static bool HasUnwateredOwnedCrops(GameLocation? farm, GrownChildProfile? profile)
    {
        if (farm == null || profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return false;
        if ((!IsAllSeasonTerritory(farm) && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase)) || farm.IsRainingHere())
            return false;

        foreach (var (_, dirt) in GetOwnedMiniFarmPlots(farm, profile.ChildNpcId))
        {
            if (dirt.crop != null && !dirt.crop.dead.Value && dirt.state.Value == HoeDirt.dry)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns true if an independent Farmer child still has outdoor mini-farm work (harvest/water/plant/clear)
    /// so the scheduler can keep them briefly on Farm during sunny 14:00-16:00 catch-up hours.
    /// </summary>
    public static bool HasPendingOutdoorGardenWork(GameLocation? farm, GrownChildProfile? profile)
    {
        if (farm == null || profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return false;
        if (!IsAllSeasonTerritory(farm) && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
            return false;

        if (profile.HarvestBasketIds != null && profile.HarvestBasketIds.Count > 0)
            return true;

        var ownedPlots = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId);
        if (ownedPlots.Any(p => p.Dirt.crop != null && p.Dirt.readyForHarvest()))
            return true;
        if (ownedPlots.Any(p => p.Dirt.crop != null && p.Dirt.crop.dead.Value))
            return true;
        if (!farm.IsRainingHere()
            && ownedPlots.Any(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value && p.Dirt.state.Value == HoeDirt.dry))
            return true;

        if (!GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile))
            return false;

        var safeTiles = GetSafeMiniFarmTiles(farm, profile);
        int planted = ownedPlots.Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value);
        if (planted < safeTiles.Count && TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out _, farm))
            return true;

        int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
        bool hasCustomZone = profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty;
        if ((hasCustomZone || safeTiles.Count < maxTiles)
            && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false)
        {
            if (TryPickMiniFarmCandidateDebrisTile(farm, profile, Vector2.Zero, out _))
                return true;
            if (hasCustomZone && TryPickCustomZoneTreeTile(farm, profile, Vector2.Zero, out _))
                return true;
        }

        return false;
    }

    private static bool TryPickMiniFarmCandidateDebrisTile(GameLocation farm, GrownChildProfile profile, Vector2 npcTile, out Vector2 debrisTile, ulong gameTick = 0UL)
    {
        debrisTile = Vector2.Zero;
        int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
        if (farm == null || profile == null || !profile.IsIndependent || maxTiles <= 0)
            return false;

        bool existenceOnly = npcTile == Vector2.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;

        Rectangle customRect = profile.GetCustomMiniFarmRect();
        if (profile.HasCustomMiniFarmZone && customRect != Rectangle.Empty)
        {
            // v8.9.5 STRICT CUSTOM ZONE: NEVER clear garden debris outside the player's chosen rectangle!
            // Prefer outer/accessible tiles with an adjacent walkable tile so dense overgrown zones clear cleanly from outside in!
            float bestAccessibleDistSq = float.MaxValue;
            Vector2 bestAccessible = Vector2.Zero;
            bool foundAccessible = false;

            for (int y = customRect.Top; y < customRect.Bottom; y++)
            {
                for (int x = customRect.Left; x < customRect.Right; x++)
                {
                    if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, new Point(x, y)))
                        continue;
                    Vector2 tile = new(x, y);
                    if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, new Point(x, y), gameTick))
                        continue;
                    if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
                        continue;
                    if (farm.doesTileHaveProperty(x, y, "Diggable", "Back") == null)
                        continue;

                    bool isClearableObj = farm.objects.TryGetValue(tile, out var obj) && obj != null
                        && IsClearableNaturalFarmDebris(farm, tile, obj, out _, out _);
                    bool isNaturalGrass = !farm.objects.ContainsKey(tile)
                        && farm.terrainFeatures.TryGetValue(tile, out var tf)
                        && tf is Grass;

                    if (!isClearableObj && !isNaturalGrass)
                        continue;

                    if (existenceOnly)
                    {
                        debrisTile = tile;
                        return true;
                    }

                    float dSq = Vector2.DistanceSquared(npcTile, tile);
                    bool hasAdj = HasImmediateWalkableNeighbor(farm, tile.ToPoint());
                    if (hasAdj)
                    {
                        if (!foundAccessible || dSq < bestAccessibleDistSq)
                        {
                            bestAccessibleDistSq = dSq;
                            bestAccessible = tile;
                            foundAccessible = true;
                        }
                    }
                    else if (!found || dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        debrisTile = tile;
                        found = true;
                    }
                }
            }
            if (foundAccessible)
            {
                debrisTile = bestAccessible;
                return true;
            }
            return found;
        }

        Point porch = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        if (porch == Point.Zero)
            return false;

        var candidates = EnumerateMiniFarmCandidateOffsets(maxTiles);

        foreach (var (dx, dy) in candidates)
        {
            Vector2 tile = new(porch.X + dx, porch.Y + dy);
            int x = (int)tile.X;
            int y = (int)tile.Y;
            if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, new Point(x, y), gameTick))
                continue;
            if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y))
                continue;
            if (farm.doesTileHaveProperty(x, y, "Diggable", "Back") == null)
                continue;

            bool isClearableObj = farm.objects.TryGetValue(tile, out var obj) && obj != null
                && IsClearableNaturalFarmDebris(farm, tile, obj, out _, out _);
            bool isNaturalGrass = !farm.objects.ContainsKey(tile)
                && farm.terrainFeatures.TryGetValue(tile, out var tf)
                && tf is Grass;

            if (!isClearableObj && !isNaturalGrass)
                continue;

            if (existenceOnly)
            {
                debrisTile = tile;
                return true;
            }

            float dSq = Vector2.DistanceSquared(npcTile, tile);
            if (!found || dSq < bestDistSq)
            {
                bestDistSq = dSq;
                debrisTile = tile;
                found = true;
            }
        }

        return found;
    }

    private ChildPhysicalWorkOrder? TryPickNextYear1ParentChoreOrder(
        Farm farm,
        NPC npc,
        GrownChildProfile profile,
        Point parentPorch,
        ulong gameTick)
    {
        int wateredSoFar = _helpWaterCountToday.TryGetValue(profile.ChildNpcId, out int wc) ? wc : 0;
        int pettedSoFar = _helpPetCountToday.TryGetValue(profile.ChildNpcId, out int pc) ? pc : 0;

        // 1. Water up to 12 dry player crops within 28 tiles of FarmHouse porch (NEVER harvest player crops!)
        if (!farm.IsRainingHere() && wateredSoFar < 12)
        {
            bool farmProtectionOn = FarmTaskHelper.IsFarmProtectionActive(farm);
            var dryCrop = farm.terrainFeatures.Pairs
                .Where(kv => kv.Value is HoeDirt hd
                    && hd.crop != null
                    && !hd.crop.dead.Value
                    && hd.state.Value == HoeDirt.dry
                    && !hd.modData.ContainsKey(MiniFarmOwnerModDataKey)
                    && Vector2.Distance(kv.Key, parentPorch.ToVector2()) <= 28f
                    && !(farm.objects.TryGetValue(kv.Key, out var obj) && (FarmTaskHelper.IsProtectedPlayerObject(obj) || farmProtectionOn)))
                .OrderBy(kv => Vector2.DistanceSquared(npc.Tile, kv.Key))
                .FirstOrDefault();

            if (dryCrop.Value != null)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.Year1HelpWater,
                    LocationName = "Farm",
                    TargetTile = dryCrop.Key,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        // 2. Pet up to 6 unpetted outdoor farm animals on Farm
        if (farm.animals != null && pettedSoFar < 6)
        {
            var animal = farm.animals.Values
                .Where(a => a != null && !a.wasPet.Value && Vector2.Distance(a.Tile, parentPorch.ToVector2()) <= 30f)
                .OrderBy(a => Vector2.DistanceSquared(npc.Tile, a.Tile))
                .FirstOrDefault();

            if (animal != null)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.Year1HelpPet,
                    LocationName = "Farm",
                    TargetTile = animal.Tile,
                    TargetAnimalId = animal.myID.Value,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        return null;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Indoor Garden Pots (Winter & Non-Diggable Farms — v8.5.0)
    // ─────────────────────────────────────────────────────────────────────────

    private ChildPhysicalWorkOrder? TryPickNextParentFarmHelpOrder(
        Farm farm,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        Point anchor,
        ulong gameTick)
    {
        int wateredSoFar = _helpWaterCountToday.TryGetValue(profile.ChildNpcId, out int wc) ? wc : 0;
        int pettedSoFar = _helpPetCountToday.TryGetValue(profile.ChildNpcId, out int pc) ? pc : 0;

        // 1. Up to 6 dry player crops near parent's FarmHouse (strictly skipping owned mini-farm & protected objects)
        if (!farm.IsRainingHere() && wateredSoFar < 6)
        {
            bool farmProtectionOn = FarmTaskHelper.IsFarmProtectionActive(farm);
            var dryCrop = farm.terrainFeatures.Pairs
                .Where(kv => kv.Value is HoeDirt hd
                    && hd.crop != null
                    && !hd.crop.dead.Value
                    && hd.state.Value == HoeDirt.dry
                    && !hd.modData.ContainsKey(MiniFarmOwnerModDataKey)
                    && Vector2.Distance(kv.Key, anchor.ToVector2()) <= 18f
                    && !(farm.objects.TryGetValue(kv.Key, out var obj) && (FarmTaskHelper.IsProtectedPlayerObject(obj) || farmProtectionOn)))
                .OrderBy(kv => Vector2.DistanceSquared(npc.Tile, kv.Key))
                .FirstOrDefault();

            if (dryCrop.Value != null)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.HelpWater,
                    TargetTile = dryCrop.Key,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        // 2. Up to 3 unpetted outdoor farm animals near parent's FarmHouse (prioritize parent's animals over child's own)
        if (farm.animals != null && pettedSoFar < 3)
        {
            var animal = farm.animals.Values
                .Where(a => a != null && !a.wasPet.Value && Vector2.Distance(a.Tile, anchor.ToVector2()) <= 20f)
                .OrderBy(a => GrownChildRanchService.IsOwnedChildAnimal(a, profile.ChildNpcId) ? 1 : 0)
                .ThenBy(a => Vector2.DistanceSquared(npc.Tile, a.Tile))
                .FirstOrDefault();

            if (animal != null)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.HelpPet,
                    TargetTile = animal.Tile,
                    TargetAnimalId = animal.myID.Value,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        return null;
    }

    public static bool IsClearableNaturalFarmDebris(
        GameLocation farm,
        Vector2 tile,
        StardewValley.Object? obj,
        out bool isTwig,
        out bool isStone)
    {
        isTwig = false;
        isStone = false;

        if (farm == null || obj == null)
            return false;

        // 1. NEVER touch protected player objects (chests, fences, sprinklers, torches, signs, machines, furniture, heldObject, or anything ever in inventory)
        if (FarmTaskHelper.IsProtectedPlayerObject(obj))
            return false;
        if (obj.bigCraftable.Value || obj.heldObject.Value != null || obj.HasBeenInInventory)
            return false;

        // 2. NEVER touch child's own mini-farm scarecrow / sprinkler
        if (obj.modData.ContainsKey(MiniFarmOwnerModDataKey))
            return false;

        // 3. NEVER touch any tile containing terrain features (HoeDirt/crops/Flooring/Trees/FruitTrees), buildings, clumps, or bushes
        if (farm.terrainFeatures.ContainsKey(tile))
            return false;
        if (farm.getBuildingAt(tile) != null)
            return false;
        int x = (int)tile.X;
        int y = (int)tile.Y;
        foreach (var clump in farm.resourceClumps)
        {
            if (clump != null && clump.occupiesTile(x, y))
                return false;
        }
        Rectangle rect = new(x * 64, y * 64, 64, 64);
        foreach (var ltf in farm.largeTerrainFeatures)
        {
            if (ltf != null && ltf.getBoundingBox().Intersects(rect))
                return false;
        }

        // 4. Strictly natural farm debris ONLY: natural weeds, twigs (294/295), or plain rocks
        // (farm 343/450/668/670 and plain gray mine-style rocks 32/34/36/38/40/42 used by modded farms).
        // NEVER touch Hilltop quarry ore/gem/geode/mystic nodes (Category -999, Name="Stone" with distinct ItemIds) or crafted stone "(O)390".
        bool isWeed = obj.IsWeeds();
        isTwig = obj.IsTwig() || obj.ItemId is "294" or "295";
        isStone = obj.ItemId is "343" or "450" or "668" or "670" or "32" or "34" or "36" or "38" or "40" or "42";

        return isWeed || isTwig || isStone;
    }

    /// <summary>
    /// v8.9.6 Returns true ONLY for wild common untappeable Tree instances (NEVER FruitTree, NEVER tapped/fertilized/rare specialty trees).
    /// Used exclusively inside the player's explicitly chosen custom mini-farm rectangle.
    /// </summary>
    public static bool IsChoppableWildZoneTree(GameLocation? farm, Vector2 tile, out Tree? tree)
    {
        tree = null;
        if (farm == null)
            return false;
        if (farm.objects.ContainsKey(tile))
            return false;
        if (farm.terrainFeatures.TryGetValue(tile, out var tf)
            && tf is Tree t
            && !t.tapped.Value
            && !t.falling.Value
            && !t.fertilized.Value
            && t.treeType.Value is not ("6" or "7" or "8" or "9" or "10" or "11" or "12" or "13"))
        {
            tree = t;
            return true;
        }
        return false;
    }

    private static bool TryPickCustomZoneTreeTile(GameLocation farm, GrownChildProfile profile, Vector2 npcTile, out Vector2 treeTile, ulong gameTick = 0UL)
    {
        treeTile = Vector2.Zero;
        if (farm == null || profile == null || !profile.IsIndependent || !profile.HasCustomMiniFarmZone)
            return false;

        Rectangle customRect = profile.GetCustomMiniFarmRect();
        if (customRect == Rectangle.Empty)
            return false;

        bool existenceOnly = npcTile == Vector2.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;
        float bestAccessibleDistSq = float.MaxValue;
        Vector2 bestAccessible = Vector2.Zero;
        bool foundAccessible = false;

        for (int y = customRect.Top; y < customRect.Bottom; y++)
        {
            for (int x = customRect.Left; x < customRect.Right; x++)
            {
                Vector2 tile = new(x, y);
                if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, new Point(x, y), gameTick))
                    continue;
                if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
                    continue;
                if (farm.doesTileHaveProperty(x, y, "Diggable", "Back") == null)
                    continue;
                if (!IsChoppableWildZoneTree(farm, tile, out _))
                    continue;

                if (existenceOnly)
                {
                    treeTile = tile;
                    return true;
                }

                float dSq = Vector2.DistanceSquared(npcTile, tile);
                bool hasAdj = HasImmediateWalkableNeighbor(farm, tile.ToPoint());
                if (hasAdj)
                {
                    if (!foundAccessible || dSq < bestAccessibleDistSq)
                    {
                        bestAccessibleDistSq = dSq;
                        bestAccessible = tile;
                        foundAccessible = true;
                    }
                }
                else if (!found || dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    treeTile = tile;
                    found = true;
                }
            }
        }
        if (foundAccessible)
        {
            treeTile = bestAccessible;
            return true;
        }
        return found;
    }

    public static List<(Vector2 Tile, HoeDirt Dirt)> GetOwnedMiniFarmPlots(GameLocation? farm, string childNpcId)
    {
        var plots = new List<(Vector2, HoeDirt)>();
        if (farm == null || string.IsNullOrWhiteSpace(childNpcId))
            return plots;

        foreach (var kv in farm.terrainFeatures.Pairs)
        {
            if (kv.Value is HoeDirt hd && IsOwnedMiniFarmDirt(hd, childNpcId))
            {
                plots.Add((kv.Key, hd));
            }
        }

        return plots;
    }

    public static (int SafeTiles, int Planted, int Watered, int ReadyToHarvest) GetMiniFarmCounts(GameLocation? farm, GrownChildProfile? profile)
    {
        if (farm == null || profile == null || !profile.IsIndependent)
            return (0, 0, 0, 0);

        int safe = GetSafeMiniFarmTiles(farm, profile).Count;
        var plots = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId);
        int planted = plots.Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value);
        int watered = plots.Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value && p.Dirt.state.Value == HoeDirt.watered);
        int ready = plots.Count(p => p.Dirt.crop != null && p.Dirt.readyForHarvest());
        return (safe, planted, watered, ready);
    }
}
