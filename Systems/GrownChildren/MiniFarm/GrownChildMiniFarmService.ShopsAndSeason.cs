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
    public bool IsReadyToLeaveSeedShopNow(string? childNpcId, ulong gameTick)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;
        return _shopDoneTickByChild.TryGetValue(childNpcId, out ulong doneTick) && gameTick >= doneTick + 900UL;
    }

    public static bool IsAllSeasonTerritory(GameLocation? loc)
        => GrownChildTerritoryHelper.IsAllSeasonTerritory(loc);

    public static bool TryPeekOwnedSeasonalSeed(GrownChildProfile? profile, bool isIndoorPot, out string seedId, GameLocation? territoryLoc = null)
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
        if (existing.Count >= 4)
            return existing.Count;

        int mapW = cottageLoc.map?.Layers?.Count > 0 ? cottageLoc.map.Layers[0].LayerWidth : 13;
        int mapH = cottageLoc.map?.Layers?.Count > 0 ? cottageLoc.map.Layers[0].LayerHeight : 14;
        bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(cottageLoc);
        Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(cottageLoc);
        var decor = cottageLoc as DecoratableLocation;

        int minX = isFh1 ? 12 : 1;
        int maxX = isFh1 ? 16 : Math.Min(4, Math.Max(2, mapW - 3));
        int minY = isFh1 ? 8 : 7;
        int maxY = isFh1 ? Math.Min(10, mapH - 2) : Math.Min(9, Math.Max(7, mapH - 3));

        bool IsSpotFreeForPot(int x, int y)
        {
            if (x < 1 || y < 4 || x > mapW - 2 || y > mapH - 2)
                return false;
            if (isFh1 && (x <= 6 || x >= 17))
                return false;
            Vector2 tile = new(x, y);
            if (cottageLoc.objects.ContainsKey(tile))
                return false;
            if (exitTile != Point.Zero && Math.Abs(x - exitTile.X) <= 1 && y >= exitTile.Y - 3)
                return false;
            if (!IsTileLayersPassableViewportFree(cottageLoc, x, y))
                return false;
            if (decor != null)
            {
                Rectangle tileRect = new(x * 64, y * 64, 64, 64);
                foreach (var f in decor.furniture)
                {
                    if (f == null) continue;
                    if (f is BedFurniture && Vector2.Distance(f.TileLocation, tile) <= 2.5f)
                        return false;
                    if (f.furniture_type.Value != Furniture.rug && f.boundingBox.Value.Intersects(tileRect))
                        return false;
                }
            }
            return true;
        }

        // E-4: Place pots outside the northern furniture band (y=4..5): y=8..9, x=1..4 in Shed; y=9..10, x=12..16 in FarmHouse1
        int[] prefRows = isFh1 ? new[] { 9, 10, 8, 7 } : new[] { 8, 9, 7, 10 };
        int placed = existing.Count;

        foreach (int rowY in prefRows)
        {
            if (placed >= 4) break;
            if (rowY < minY || rowY > maxY) continue;
            for (int x = minX; x <= maxX && placed < 4; x++)
            {
                if (!IsSpotFreeForPot(x, rowY))
                    continue;
                bool hasAdjacentWalkable = IsTileLayersPassableViewportFree(cottageLoc, x, rowY - 1)
                    || IsTileLayersPassableViewportFree(cottageLoc, x, rowY + 1)
                    || IsTileLayersPassableViewportFree(cottageLoc, x + 1, rowY);
                if (!hasAdjacentWalkable)
                    continue;

                Vector2 tile = new(x, rowY);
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
                NpcActionExecutor.InvalidateWalkabilityTile(cottageLoc, new Point(x, rowY));
                placed++;
            }
        }

        return placed;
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
            if (hd.crop != null && !hd.crop.dead.Value && (hd.readyForHarvest() || hd.state.Value == HoeDirt.dry))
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
        for (int i = 0; i < pots.Count; i++)
        {
            var (tile, pot) = pots[i];
            var hd = pot.hoeDirt.Value;
            if (hd?.crop != null && !hd.crop.dead.Value)
                continue;
            cottageLoc.objects.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(cottageLoc, tile.ToPoint());
        }
    }

    private static ChildPhysicalWorkOrder? TryPickNextIndoorPotOrder(GameLocation cottageLoc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        var pots = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);
        if (pots.Count == 0)
            return null;

        // 1. Harvest ready indoor pot crops
        var ready = pots
            .Where(p => p.Pot.hoeDirt.Value?.crop != null && p.Pot.hoeDirt.Value.readyForHarvest())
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
                    pot.hoeDirt.Value.crop = new Crop(resolvedSeedId, (int)order.TargetTile.X, (int)order.TargetTile.Y, cottageLoc);
                    TryConsumeOwnedSeed(profile, seedId);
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
                if (hd.crop == null || !hd.readyForHarvest())
                    return;

                string rawHarvestId = hd.crop.indexOfHarvest.Value ?? "400";
                string qualifiedId = ItemRegistry.QualifyItemId(rawHarvestId) ?? $"(O){rawHarvestId}";
                try
                {
                    cottageLoc.playSound("harvest", order.TargetTile);
                    npc.doEmote(20);
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

                if (hd.crop.RegrowsAfterHarvest())
                {
                    int regrowDays = hd.crop.GetData()?.RegrowDays ?? 4;
                    hd.crop.fullyGrown.Value = true;
                    hd.crop.dayOfCurrentPhase.Value = Math.Max(1, regrowDays);
                }
                else
                {
                    hd.destroyCrop(showAnimation: true);
                }

                bool dueForGift = (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3;
                if (dueForGift && owner != null)
                {
                    DeliverHarvestShareToParent(cottageLoc, npc, profile, owner, qualifiedId, gameTick, forceLetter: false);
                }
                else
                {
                    // A-1/A-3: Store indoor pot harvest in persistent HarvestBasketIds to ship at exterior Shipping Bin (or DayEnding flush)
                    profile.HarvestBasketIds ??= new List<string>();
                    profile.HarvestBasketIds.Add(qualifiedId);
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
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
                            Game1.addHUDMessage(new HUDMessage(reply, HUDMessage.achievement_type));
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
                        Game1.addHUDMessage(new HUDMessage(reply, HUDMessage.newQuest_type));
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
        string fullPayload = $"{bodyText}%item id {qualifiedCropId} 2 %%[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);
    }
}
