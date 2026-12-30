using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;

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

    /// <summary>
    /// v9.3.11 Single harvest gate shared by live, offscreen, indoor-pot and partner harvests:
    /// a ready, living crop that THIS child planted (<see cref="GrownChildHarvestMath.ChildCropOwnerModDataKey"/>; a crop a
    /// player replanted in the child's soil never qualifies) and only while the child economy is on (D4: with the economy
    /// disabled nothing is harvested, every crop stays in the field for the player).
    /// </summary>
    public static bool IsChildHarvestableCrop(HoeDirt? hd, string? childNpcId)
    {
        return hd?.crop != null
            && !hd.crop.dead.Value
            && GrownChildHarvestMath.IsChildPlantedCrop(hd, childNpcId)
            && GrownChildEconomyService.IsEconomyEnabled()
            && hd.readyForHarvest();
    }

    /// <summary>
    /// v9.3.11 (D7) Harvests a ready child crop exactly like vanilla <c>Crop.harvest</c> (quality from real fertilizer and the
    /// child's stage, real stack / extra harvest) and applies the vanilla regrow or removal. Returns the real units as
    /// <c>qid|quality</c> entries (index 0 is the main harvest). Host-only; never allocates per frame (one call per harvest).
    /// </summary>
    internal static List<string> HarvestChildCropVanilla(HoeDirt hd, Vector2 tile, GrownChildProfile profile, bool forceRemove, bool showAnimation)
    {
        var entries = new List<string>(4);
        if (hd?.crop == null || profile == null)
            return entries;

        // what the child has learned alone, or what they have seen at home when it is more
        int learned = Math.Max(GrownChildHarvestMath.GetChildFarmingLevelEquivalent(profile), Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false)?.FarmingLevel ?? 0);
        GrownChildHarvestMath.RollVanillaHarvest(hd.crop, hd, tile, learned, entries);
        if (hd.crop.RegrowsAfterHarvest() && !forceRemove)
        {
            int regrowDays = hd.crop.GetData()?.RegrowDays ?? 4;
            hd.crop.fullyGrown.Value = true;
            hd.crop.dayOfCurrentPhase.Value = Math.Max(1, regrowDays);
        }
        else
        {
            hd.destroyCrop(showAnimation);
        }
        return entries;
    }

    /// <summary>
    /// v9.3.11 Keeps each real harvested unit (with its quality) for the child's own crop machines when there is
    /// workshop demand, otherwise puts it in the persistent harvest basket for the physical Shipping Bin walk.
    /// </summary>
    internal static void StoreHarvestEntries(GrownChildProfile profile, List<string> entries, int startIndex = 0)
    {
        if (profile == null || entries == null)
            return;
        for (int i = Math.Max(0, startIndex); i < entries.Count; i++)
        {
            string entry = entries[i];
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            if (GrownChildEstateBuilderService.TryDivertRealCropToBackpackForWorkshop(profile, entry))
            {
                profile.TotalCropsHarvested++;
                continue;
            }
            profile.HarvestBasketIds ??= new List<string>();
            profile.HarvestBasketIds.Add(entry);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.2.2 Clean Zone Migration ("Finish -> Harvest -> Clean") for retired mini-farm tiles
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Upper bound of retired plots restored per 10-minute offscreen batch (keeps each batch light).</summary>
    internal const int MaxRetiredPlotsRestoredPerBatch = 6;

    /// <summary>
    /// v9.2.2 A "retired" mini-farm tile on <paramref name="terrLoc"/>: inside the house-entrance / mailbox safety
    /// margin, or outside every green <c>crops</c> zone once crop zones exist on the child's territory map.
    /// Crops already growing there are still watered and harvested (0 loss), but the tile is never replanted and its
    /// owned HoeDirt is restored to clean ground as soon as it is empty.
    /// </summary>
    public static bool IsRetiredMiniFarmTile(GameLocation? terrLoc, GrownChildProfile? profile, int tx, int ty)
    {
        if (terrLoc == null || profile == null)
            return false;
        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(terrLoc, profile, tx, ty))
            return true;
        if (!string.Equals(terrLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
            || !GrownChildTerritoryHelper.HasColoredZones(profile))
        {
            return false;
        }
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
            return !GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, tx, ty);

        // v9.3.2 (Fix 1): 1-to-1 parity with GetSafeMiniFarmTiles (Zones.cs:506-536):
        // when only non-crop zones (e.g. ranch/artisan) are painted, a classic custom mini-farm rectangle remains active.
        Rectangle customRect = profile.GetCustomMiniFarmRect();
        if (profile.HasCustomMiniFarmZone
            && customRect != Rectangle.Empty
            && customRect.Contains(tx, ty)
            && GrownChildTerritoryHelper.IsTileInsideTerritory(profile, new Point(tx, ty)))
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// v9.2.2 True when <paramref name="hd"/> is this child's own HoeDirt on a retired tile, already empty (or withered),
    /// with no object of any kind on top: it can be restored to clean ground without touching anything else.
    /// </summary>
    public static bool IsRetiredDirtReadyForCleanup(GameLocation? terrLoc, GrownChildProfile? profile, Vector2 tile, HoeDirt? hd, bool includeWithered = true)
    {
        if (terrLoc == null || profile == null || hd == null || !IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
            return false;
        if (hd.crop != null && !(includeWithered && hd.crop.dead.Value))
            return false;
        if (terrLoc.objects.ContainsKey(tile))
            return false;
        return IsRetiredMiniFarmTile(terrLoc, profile, (int)tile.X, (int)tile.Y);
    }

    /// <summary>
    /// v9.2.2 Host-only: removes this child's empty (or withered) HoeDirt from a retired tile, restoring clean ground.
    /// Never touches untagged / player HoeDirt, nor any tile with an object on it. Live: soft hoe swing + "dirtyHit".
    /// </summary>
    public static bool TryRestoreRetiredMiniFarmTile(
        GameLocation? terrLoc,
        GrownChildProfile? profile,
        Vector2 tile,
        NPC? npc,
        bool playVisualAndAudio,
        bool includeWithered = true)
    {
        if (!Context.IsMainPlayer || terrLoc == null || profile == null)
            return false;
        if (!terrLoc.terrainFeatures.TryGetValue(tile, out var tf) || tf is not HoeDirt hd)
            return false;
        if (!IsRetiredDirtReadyForCleanup(terrLoc, profile, tile, hd, includeWithered))
            return false;

        if (playVisualAndAudio)
        {
            try
            {
                if (npc != null)
                    ToolAnimationService.PlayHoeSwing(terrLoc, npc, tile.ToPoint(), playSound: false);
                if (Game1.soundBank != null && Game1.soundBank.Exists("dirtyHit"))
                    terrLoc.playSound("dirtyHit", tile);
            }
            catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarm", swallowedEx); }
        }

        terrLoc.terrainFeatures.Remove(tile);
        NpcActionExecutor.InvalidateWalkabilityTile(terrLoc, tile.ToPoint());
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][ZoneMigration] Restored retired plot of '{profile.DisplayName}' at {terrLoc.NameOrUniqueName}({(int)tile.X},{(int)tile.Y}).",
            LogLevel.Trace);
        return true;
    }

    /// <summary>
    /// v9.2.2 Host-only batch: restores up to <paramref name="maxCount"/> retired empty (or withered) owned plots on
    /// <paramref name="terrLoc"/> (0 A*, 0 animations). Used by the offscreen batch and the day-start sweep.
    /// </summary>
    public static int RestoreRetiredMiniFarmTiles(GameLocation? terrLoc, GrownChildProfile? profile, int maxCount, bool includeWithered = true)
    {
        if (!Context.IsMainPlayer || terrLoc == null || profile == null || maxCount <= 0)
            return 0;

        int restored = 0;
        var plots = GetOwnedMiniFarmPlots(terrLoc, profile.ChildNpcId);
        for (int i = 0; i < plots.Count && restored < maxCount; i++)
        {
            if (TryRestoreRetiredMiniFarmTile(terrLoc, profile, plots[i].Tile, npc: null, playVisualAndAudio: false, includeWithered))
                restored++;
        }
        return restored;
    }

    private ChildPhysicalWorkOrder? TryPickNextMiniFarmOrder(GameLocation farm, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        // v9.3.11 (D4): with the economy disabled the basket is kept intact (never shipped for 0g)
        int basketCount = GrownChildEconomyService.IsEconomyEnabled() ? (profile.HarvestBasketIds?.Count ?? 0) : 0;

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
                && IsChildHarvestableCrop(p.Dirt, profile.ChildNpcId)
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

        // Priority 2C (v9.2.2): restore empty owned dirt left on retired tiles (outside green crops zones or in the
        // house-entrance margin) to clean ground with a soft hoe swing. Reuses the ClearDeadCrop walk + arrival path.
        var retiredPlot = ownedPlots
            .Where(p => IsRetiredDirtReadyForCleanup(farm, profile, p.Tile, p.Dirt)
                && !IsWorkTileTemporarilySkipped(profile.ChildNpcId, p.Tile.ToPoint(), gameTick))
            .OrderBy(p => Vector2.DistanceSquared(npc.Tile, p.Tile))
            .FirstOrDefault();
        if (retiredPlot.Dirt != null)
        {
            return new ChildPhysicalWorkOrder
            {
                Kind = ChildWorkOrderKind.ClearDeadCrop,
                TargetTile = retiredPlot.Tile,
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
            bool hasCustomZone = GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
                || (profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty);
            bool hasOwnedSeed = TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out _, farm);
            List<Vector2>? safeTiles = (hasOwnedSeed || !hasCustomZone) ? GetSafeMiniFarmTiles(farm, profile) : null;

            if (hasOwnedSeed && safeTiles != null)
            {
                // 3A / 3B (v9.3.13): nearest empty owned-or-adoptable soil first (till -> pause -> plant flows naturally),
                // else the nearest bare / grassy ground to hoe; raised trellis seeds only on trellis-layout tiles.
                if (TryFindNearestPlantTarget(
                        farm, profile, safeTiles, npc.Tile,
                        pt => IsWorkTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick),
                        firstMatch: false, out Vector2 plantTile, out string plantSeedId, out bool needsTill))
                {
                    return new ChildPhysicalWorkOrder
                    {
                        Kind = needsTill ? ChildWorkOrderKind.Till : ChildWorkOrderKind.Plant,
                        TargetTile = plantTile,
                        SeedSlotIndex = Math.Max(0, safeTiles.IndexOf(plantTile)),
                        SeedId = plantSeedId,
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
            // v9.3.7 / v9.3.9 Defer to the TerritoryWorkDirector's wavefront BFS clearing session when it is actively eligible
            // on this map right now so MiniFarm never competes with or causes back-and-forth ping-pong during zone clearing.
            bool deferClearingToWorkDirector = string.Equals(farm.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                && GrownChildTerritoryWorkDirector.IsZonePreparationEligible(profile)
                && Game1.timeOfDay >= GrownChildTerritoryWorkDirector.ZoneClearingStartTime
                && Game1.timeOfDay <= GrownChildTerritoryWorkDirector.ZoneClearingEndTime
                && GrownChildTerritoryWorkDirector.Instance.CanClearMoreZoneObstaclesToday(profile.ChildNpcId);

            if (!deferClearingToWorkDirector
                && (hasCustomZone || (safeTiles != null && safeTiles.Count < maxTiles))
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

    /// <summary>
    /// v9.3.13 Shared planting target search (live picker, pending-work check, offscreen batch). Tries the best owned seed;
    /// when that is a raised trellis seed with no trellis-layout tile left, falls back to the best owned flat seed.
    /// Empty usable soil wins over ground that still needs the hoe; within each group the nearest tile to
    /// <paramref name="origin"/> wins (<paramref name="firstMatch"/> returns the first valid one, for yes/no checks).
    /// </summary>
    internal static bool TryFindNearestPlantTarget(
        GameLocation farm,
        GrownChildProfile profile,
        List<Vector2> safeTiles,
        Vector2 origin,
        Func<Point, bool>? isSkipped,
        bool firstMatch,
        out Vector2 tile,
        out string seedId,
        out bool needsTill)
    {
        tile = Vector2.Zero;
        seedId = string.Empty;
        needsTill = false;
        if (farm == null || profile == null || safeTiles == null || safeTiles.Count == 0)
            return false;
        if (!TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out string primary, farm))
            return false;

        if (TryFindNearestPlantTargetForSeed(farm, profile, safeTiles, origin, isSkipped, firstMatch, primary, out tile, out needsTill))
        {
            seedId = primary;
            return true;
        }

        if (IsRaisedSeed(UnqualifySeedId(Crop.ResolveSeedId(primary, farm)))
            && TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out string flat, farm, excludeRaised: true)
            && TryFindNearestPlantTargetForSeed(farm, profile, safeTiles, origin, isSkipped, firstMatch, flat, out tile, out needsTill))
        {
            seedId = flat;
            return true;
        }
        return false;
    }

    private static bool TryFindNearestPlantTargetForSeed(
        GameLocation farm,
        GrownChildProfile profile,
        List<Vector2> safeTiles,
        Vector2 origin,
        Func<Point, bool>? isSkipped,
        bool firstMatch,
        string seedId,
        out Vector2 tile,
        out bool needsTill)
    {
        tile = Vector2.Zero;
        needsTill = false;
        string resolved = UnqualifySeedId(Crop.ResolveSeedId(seedId, farm));
        if (string.IsNullOrWhiteSpace(resolved) || !Crop.TryGetData(resolved, out _))
            return false;
        bool raised = IsRaisedSeed(resolved);

        float bestSoil = float.MaxValue;
        float bestTill = float.MaxValue;
        Vector2 soilTile = Vector2.Zero;
        Vector2 tillTile = Vector2.Zero;
        for (int i = 0; i < safeTiles.Count; i++)
        {
            Vector2 t = safeTiles[i];
            float d = Vector2.DistanceSquared(origin, t);
            // Once empty soil is found, ground needing the hoe can no longer win: only nearer soil matters
            if (bestSoil < float.MaxValue && d >= bestSoil)
                continue;
            // Bare / grassy ground can only ever be a hoe target: skip it when a nearer one is already known
            if (bestSoil == float.MaxValue && d >= bestTill && !firstMatch
                && (!farm.terrainFeatures.TryGetValue(t, out var tfQuick) || tfQuick is not HoeDirt))
            {
                continue;
            }
            if (isSkipped != null && isSkipped(t.ToPoint()))
                continue;
            if (!IsPlantCandidateTile(farm, profile, t, resolved, raised, out bool till))
                continue;

            if (firstMatch)
            {
                tile = t;
                needsTill = till;
                return true;
            }
            if (till)
            {
                if (d < bestTill)
                {
                    bestTill = d;
                    tillTile = t;
                }
            }
            else if (d < bestSoil)
            {
                bestSoil = d;
                soilTile = t;
            }
        }

        if (bestSoil < float.MaxValue)
        {
            tile = soilTile;
            return true;
        }
        if (bestTill < float.MaxValue)
        {
            tile = tillTile;
            needsTill = true;
            return true;
        }
        return false;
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

        if (profile.HarvestBasketIds != null && profile.HarvestBasketIds.Count > 0 && GrownChildEconomyService.IsEconomyEnabled())
            return true;

        var ownedPlots = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId);
        if (ownedPlots.Any(p => IsChildHarvestableCrop(p.Dirt, profile.ChildNpcId)))
            return true;
        if (ownedPlots.Any(p => p.Dirt.crop != null && p.Dirt.crop.dead.Value))
            return true;
        if (ownedPlots.Any(p => IsRetiredDirtReadyForCleanup(farm, profile, p.Tile, p.Dirt)))
            return true;
        if (!farm.IsRainingHere()
            && ownedPlots.Any(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value && p.Dirt.state.Value == HoeDirt.dry))
            return true;

        if (!GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile))
            return false;

        // v9.3.13 Same candidate rule (and same per-tile retry skips) as the live picker, so "pending garden work" never
        // claims planting the picker would refuse (seed / tile mismatch used to trip the Director's anti-livelock).
        var safeTiles = GetSafeMiniFarmTiles(farm, profile);
        ulong nowTick = ModEntry.CurrentTick;
        if (safeTiles.Count > 0
            && TryFindNearestPlantTarget(
                farm, profile, safeTiles, Vector2.Zero,
                pt => Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, pt, nowTick),
                firstMatch: true, out _, out _, out _))
        {
            return true;
        }

        int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
        bool hasCustomZone = GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
            || (profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty);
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

    /// <summary>
    /// v13.0.0 Whether the garden needs the child right now: something to pick, something dry, or seeds in the bag and a place for them.
    /// Weeds can wait, so they do not count.
    /// </summary>
    internal static bool GardenCalls(GameLocation? farm, GrownChildProfile profile)
    {
        if (farm == null || !GrownChildTerritoryHelper.CanPerformFarming(profile) || !IsAllSeasonTerritory(farm) && Game1.season == Season.Winter)
            return false;
        bool isDry = !farm.IsRainingHere();
        foreach (var (_, dirt) in GetOwnedMiniFarmPlots(farm, profile.ChildNpcId))
        {
            if (IsChildHarvestableCrop(dirt, profile.ChildNpcId) || isDry && dirt.crop is { } crop && !crop.dead.Value && dirt.state.Value == HoeDirt.dry)
                return true;
        }
        return GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile)
            && TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out _, farm)
            && TryFindNearestPlantTarget(farm, profile, GetSafeMiniFarmTiles(farm, profile), Vector2.Zero, isSkipped: null, firstMatch: true, out _, out _, out _);
    }

    /// <summary>v13.0.0 When a child who has come to help their parents found nothing left to do, and how long they still stay to keep them company.</summary>
    private readonly Dictionary<string, int> _helpDoneAt = new(StringComparer.OrdinalIgnoreCase);
    private const int HelpStay = 40;

    internal bool IsHelpOver(string childNpcId) =>
        _helpDoneAt.TryGetValue(childNpcId, out int since) && Utility.CalculateMinutesBetweenTimes(since, Game1.timeOfDay) >= HelpStay;

    private static bool TryPickMiniFarmCandidateDebrisTile(GameLocation farm, GrownChildProfile profile, Vector2 npcTile, out Vector2 debrisTile, ulong gameTick = 0UL)
    {
        debrisTile = Vector2.Zero;
        int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
        if (farm == null || profile == null || !profile.IsIndependent || maxTiles <= 0)
            return false;

        bool existenceOnly = npcTile == Vector2.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(farm, profile);

        bool IsReachableDebrisTile(Point pt)
        {
            return reachable.Count == 0
                || reachable.Contains(pt)
                || GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, pt);
        }

        // v9.2.1 Priority 1: Green "crops" colored zones (clear strictly inside painted crop zones, respecting entrance margin, siblings, and BFS)
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            var cropZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops);
            float bestAccessibleDistSq = float.MaxValue;
            Vector2 bestAccessible = Vector2.Zero;
            bool foundAccessible = false;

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
                        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(x, y, 1, 1), profile.ChildNpcId, out _))
                            continue;
                        if (!IsReachableDebrisTile(pt))
                            continue;
                        if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                            continue;
                        Vector2 tile = new(x, y);
                        if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
                            continue;
                        if (!IsGardenGround(farm, x, y, profile.ChildNpcId))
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
                        bool hasAdj = HasImmediateWalkableNeighbor(farm, pt);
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
            }

            if (foundAccessible)
            {
                debrisTile = bestAccessible;
                return true;
            }
            return found;
        }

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
                    Point pt = new(x, y);
                    if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                        continue;
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                        continue;
                    if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(x, y, 1, 1), profile.ChildNpcId, out _))
                        continue;
                    if (!IsReachableDebrisTile(pt))
                        continue;
                    Vector2 tile = new(x, y);
                    if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                        continue;
                    if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
                        continue;
                    if (!IsGardenGround(farm, x, y, profile.ChildNpcId))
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
                    bool hasAdj = HasImmediateWalkableNeighbor(farm, pt);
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

        // v9.2.1 If colored zones exist on this map without any green "crops" zone, do not clear debris around porch/gap
        if (string.Equals(farm.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
            && GrownChildTerritoryHelper.HasColoredZones(profile))
        {
            return false;
        }

        Point porch = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        if (porch == Point.Zero)
            return false;

        var fronts = DoorFronts(farm);
        var spots = GardenSpots(maxTiles, out int near, out int far);

        for (int i = 0; i < spots.Count; i++)
        {
            // v13.0.0 The ground farther away only matters when the garden in front of the house is too small
            if ((i == near || i == far) && (found || GetSafeMiniFarmTiles(farm, profile).Count >= GardenGoal(i, near, far, maxTiles)))
                break;
            Vector2 tile = new(porch.X + spots[i].dx, porch.Y + spots[i].dy);
            int x = (int)tile.X;
            int y = (int)tile.Y;
            Point pt = new(x, y);
            if (IsInFrontOfADoor(fronts, pt))
                continue;
            if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                continue;
            if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                continue;
            if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(x, y, 1, 1), profile.ChildNpcId, out _))
                continue;
            if (!IsReachableDebrisTile(pt))
                continue;
            if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                continue;
            if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y))
                continue;
            if (!IsGardenGround(farm, x, y, profile.ChildNpcId))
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

    /// <summary>
    /// v9.3.6 True when an independent child living on <c>Farm</c> (any career: Farmer, Rancher, or Fisher)
    /// can perform a brief morning watering round (06:30-09:00, including festival mornings) on dry player crops
    /// near <c>FarmHouse</c> or their cottage while <c>EnableIndependentChildFarmHelp</c> is enabled and it is not raining.
    /// Zero LINQ allocations; stops on the first matching dry crop.
    /// </summary>
    public static bool HasPendingMorningParentFarmWatering(Farm? farm, GrownChildProfile? profile, Farmer? owner)
    {
        if (farm == null || profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;
        if (ModEntry.Config?.EnableIndependentChildFarmHelp == false)
            return false;
        if (!string.Equals(profile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase))
            return false;
        if (farm.IsRainingHere() || string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
            return false;
        if (Game1.timeOfDay < 630 || Game1.timeOfDay >= 900)
            return false;

        var inst = Instance;
        int wateredSoFar = inst._helpWaterCountToday.TryGetValue(profile.ChildNpcId, out int wc) ? wc : 0;
        if (wateredSoFar >= 6)
            return false;

        Point parentPorch = GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(farm, owner, null);
        Point cottagePorch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, farm)
            ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
            : Point.Zero;

        const float maxRadiusSq = 24f * 24f;
        bool farmProtectionOn = FarmTaskHelper.IsFarmProtectionActive(farm);
        ulong curTick = ModEntry.CurrentTick;

        foreach (var kv in farm.terrainFeatures.Pairs)
        {
            if (kv.Value is not HoeDirt hd
                || hd.crop == null
                || hd.crop.dead.Value
                || hd.state.Value != HoeDirt.dry
                || hd.modData.ContainsKey(MiniFarmOwnerModDataKey))
            {
                continue;
            }
            if (inst.IsWorkTileTemporarilySkipped(profile.ChildNpcId, kv.Key.ToPoint(), curTick))
                continue;
            if (farm.objects.TryGetValue(kv.Key, out var obj) && (FarmTaskHelper.IsProtectedPlayerObject(obj) || farmProtectionOn))
                continue;

            bool nearParent = parentPorch != Point.Zero && Vector2.DistanceSquared(kv.Key, parentPorch.ToVector2()) <= maxRadiusSq;
            bool nearCottage = cottagePorch != Point.Zero && Vector2.DistanceSquared(kv.Key, cottagePorch.ToVector2()) <= maxRadiusSq;
            if (nearParent || nearCottage)
                return true;
        }

        return false;
    }

    private ChildPhysicalWorkOrder? TryPickNextParentFarmHelpOrder(
        Farm farm,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        Point anchor,
        ulong gameTick,
        bool waterOnly = false,
        Point? secondaryAnchor = null,
        float maxCropRadius = 18f)
    {
        int wateredSoFar = _helpWaterCountToday.TryGetValue(profile.ChildNpcId, out int wc) ? wc : 0;
        int pettedSoFar = _helpPetCountToday.TryGetValue(profile.ChildNpcId, out int pc) ? pc : 0;

        // 1. Up to 6 dry player crops near parent's FarmHouse or child's cottage (strictly skipping owned mini-farm & protected objects)
        if (!farm.IsRainingHere() && wateredSoFar < 6)
        {
            bool farmProtectionOn = FarmTaskHelper.IsFarmProtectionActive(farm);
            float maxRadiusSq = maxCropRadius * maxCropRadius;
            Point secAnchor = secondaryAnchor ?? Point.Zero;
            Vector2 bestTile = Vector2.Zero;
            float bestDistSq = float.MaxValue;
            bool found = false;

            foreach (var kv in farm.terrainFeatures.Pairs)
            {
                if (kv.Value is not HoeDirt hd
                    || hd.crop == null
                    || hd.crop.dead.Value
                    || hd.state.Value != HoeDirt.dry
                    || hd.modData.ContainsKey(MiniFarmOwnerModDataKey))
                {
                    continue;
                }
                if (IsWorkTileTemporarilySkipped(profile.ChildNpcId, kv.Key.ToPoint(), gameTick))
                    continue;
                if (farm.objects.TryGetValue(kv.Key, out var obj) && (FarmTaskHelper.IsProtectedPlayerObject(obj) || farmProtectionOn))
                    continue;

                bool nearPrimary = anchor != Point.Zero && Vector2.DistanceSquared(kv.Key, anchor.ToVector2()) <= maxRadiusSq;
                bool nearSecondary = secAnchor != Point.Zero && Vector2.DistanceSquared(kv.Key, secAnchor.ToVector2()) <= maxRadiusSq;
                if (!nearPrimary && !nearSecondary)
                    continue;

                float dSq = Vector2.DistanceSquared(npc.Tile, kv.Key);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestTile = kv.Key;
                    found = true;
                }
            }

            if (found)
            {
                return new ChildPhysicalWorkOrder
                {
                    Kind = ChildWorkOrderKind.HelpWater,
                    TargetTile = bestTile,
                    StartedTick = gameTick,
                    LastTile = npc.Tile
                };
            }
        }

        if (waterOnly)
            return null;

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
        if (farm == null || profile == null || !profile.IsIndependent)
            return false;

        var scanRects = new List<Rectangle>(4);
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            var cropZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops);
            for (int zi = 0; zi < cropZones.Count; zi++)
            {
                Rectangle zr = cropZones[zi].ToRectangle();
                if (zr != Rectangle.Empty)
                    scanRects.Add(zr);
            }
        }
        else if (profile.HasCustomMiniFarmZone)
        {
            Rectangle customRect = profile.GetCustomMiniFarmRect();
            if (customRect != Rectangle.Empty)
                scanRects.Add(customRect);
        }

        if (scanRects.Count == 0)
            return false;

        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(farm, profile);
        bool existenceOnly = npcTile == Vector2.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;
        float bestAccessibleDistSq = float.MaxValue;
        Vector2 bestAccessible = Vector2.Zero;
        bool foundAccessible = false;

        for (int ri = 0; ri < scanRects.Count; ri++)
        {
            Rectangle rect = scanRects[ri];
            for (int y = rect.Top; y < rect.Bottom; y++)
            {
                for (int x = rect.Left; x < rect.Right; x++)
                {
                    Point pt = new(x, y);
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                        continue;
                    if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, new Rectangle(x, y, 1, 1), profile.ChildNpcId, out _))
                        continue;
                    if (reachable.Count > 0 && !reachable.Contains(pt) && !GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, pt))
                        continue;
                    Vector2 tile = new(x, y);
                    if (gameTick > 0UL && Instance.IsWorkTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                        continue;
                    if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
                        continue;
                    if (!IsGardenGround(farm, x, y, profile.ChildNpcId))
                        continue;
                    if (!IsChoppableWildZoneTree(farm, tile, out _))
                        continue;

                    if (existenceOnly)
                    {
                        treeTile = tile;
                        return true;
                    }

                    float dSq = Vector2.DistanceSquared(npcTile, tile);
                    bool hasAdj = HasImmediateWalkableNeighbor(farm, pt);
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
        int ready = plots.Count(p => IsChildHarvestableCrop(p.Dirt, profile.ChildNpcId));
        return (safe, planted, watered, ready);
    }
}
