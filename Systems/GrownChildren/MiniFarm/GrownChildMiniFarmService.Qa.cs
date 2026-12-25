using System;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMiniFarmService
{
    public bool RunQaMiniFarmSubcommand(string subcommand, string? childNpcId, out string report)
    {
        var args = string.IsNullOrWhiteSpace(childNpcId)
            ? new[] { subcommand }
            : new[] { subcommand, childNpcId };
        return RunQaMiniFarmSubcommand(args, out report);
    }

    public bool RunQaMiniFarmSubcommand(string[] args, out string report)
    {
        report = string.Empty;
        string subcommand = args != null && args.Length > 0 ? args[0] : "status";
        string cmd = (subcommand ?? "status").Trim().ToLowerInvariant();

        if (!Context.IsWorldReady)
        {
            report = "Load a save first.";
            return false;
        }

        // Handle `vb_gc_minifarm zone [clear | x y w h] [childNpcId]` (also allowed for Farmhand opening their own child's picker!)
        if (cmd == "zone")
        {
            return RunQaMiniFarmZoneSubcommand(args ?? Array.Empty<string>(), out report);
        }

        if (!Context.IsMainPlayer)
        {
            report = "Host-only command; load a save as Host first.";
            return false;
        }

        string? childNpcId = args != null && args.Length > 1 ? args[1] : null;
        var profile = GrownChildIndependenceService.ResolveTargetProfile(childNpcId);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first with vb_gc_promote_test.";
            return false;
        }

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (farm == null)
        {
            report = "Territory location unavailable.";
            return false;
        }

        if (!profile.IsIndependent)
        {
            report = $"'{profile.DisplayName}' ({profile.ChildNpcId}) does not have a cottage yet. Run 'vb_gc_build_cottage' first.";
            return false;
        }

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);

        switch (cmd)
        {
            case "status":
            {
                var safeTiles = GetSafeMiniFarmTiles(farm, profile);
                var sb = new StringBuilder();
                int maxTiles = GetMaxMiniFarmTilesForProfile(profile);
                string activeOrd = _activeWorkOrders.TryGetValue(profile.ChildNpcId, out var ord)
                    ? $"{ord.Kind}@({ord.TargetTile.X},{ord.TargetTile.Y})"
                    : "none";
                string seedInvStr = (profile.SeedInventory != null && profile.SeedInventory.Count > 0)
                    ? string.Join(", ", profile.SeedInventory.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}x{kv.Value}"))
                    : "empty";
                Rectangle zRect = profile.GetCustomMiniFarmRect();
                string zoneStr = GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
                    ? $"ColoredCrops({GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops).Count})"
                    : (profile.HasCustomMiniFarmZone && zRect != Rectangle.Empty
                        ? $"Custom({zRect.X},{zRect.Y} {zRect.Width}x{zRect.Height})"
                        : "Auto(Porch)");
                sb.AppendLine($"Mini-Farm for '{profile.DisplayName}' ({profile.ChildNpcId}) | Stage={profile.GrowthStage}/4 | Zone={zoneStr} | Prompted={profile.FarmZonePrompted} | ActiveOrder={activeOrd} | Porch=({porch.X},{porch.Y}) | Season={Game1.currentSeason} | ShopToday={ResolveSeedShopLocation(owner)} | SafeTiles={safeTiles.Count}/{maxTiles}");
                sb.AppendLine($"  Economy: Savings={profile.SavingsGold}g | LoanOwed={profile.LoanOwedToParentGold}g | Seeds=[{seedInvStr}] | NeedsSeedShop={NeedsSeedShoppingTrip(farm, profile)}");
                foreach (var t in safeTiles)
                {
                    if (farm.terrainFeatures.TryGetValue(t, out var tf) && tf is HoeDirt hd)
                    {
                        if (hd.crop != null)
                        {
                            string harvestName = ItemRegistry.Create(ItemRegistry.QualifyItemId(hd.crop.indexOfHarvest.Value) ?? $"(O){hd.crop.indexOfHarvest.Value}", 1)?.DisplayName ?? hd.crop.indexOfHarvest.Value;
                            bool growing = !hd.crop.dead.Value && !hd.readyForHarvest();
                            sb.AppendLine($"  - ({t.X},{t.Y}): Crop='{harvestName}' Phase={hd.crop.currentPhase.Value}/{Math.Max(1, hd.crop.phaseDays.Count - 1)} DayOfPhase={hd.crop.dayOfCurrentPhase.Value} Watered={hd.state.Value == HoeDirt.watered} Growing={growing} Ready={hd.readyForHarvest()}");
                        }
                        else
                        {
                            sb.AppendLine($"  - ({t.X},{t.Y}): Tilled owned HoeDirt (awaiting seeds)");
                        }
                    }
                    else
                    {
                        sb.AppendLine($"  - ({t.X},{t.Y}): Empty safe Diggable tile");
                    }
                }

                // Detailed per-tile diagnostics whenever SafeTiles == 0 or TryPickNextMiniFarmOrder returns null
                var previewOrder = npc != null ? TryPickNextMiniFarmOrder(farm, npc, profile, ModEntry.CurrentTick) : null;
                if (safeTiles.Count == 0 || previewOrder == null)
                {
                    sb.AppendLine($"  [Diagnostics] NextOrder={(previewOrder != null ? previewOrder.Kind.ToString() : "null")} | PorchWalkable={NpcActionExecutor.IsTileWalkable(farm, porch, null, ignoreDynamicCharacters: true, allowWarpTile: false)}");
                    if (string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine("    -> Winter season: outdoor planting paused (uses indoor Garden Pots).");
                    }
                    else if (porch != Point.Zero)
                    {
                        int[] dxDiag = maxTiles >= 18 ? new[] { -3, -2, -1, 1, 2, 3 } : new[] { -2, -1, 1, 2 };
                        int[] dyDiag = maxTiles >= 12 ? new[] { 1, 2, 3 } : new[] { 1, 2 };
                        int idx = 0;
                        foreach (int dy in dyDiag)
                        {
                            foreach (int dx in dxDiag)
                            {
                                Vector2 cand = new(porch.X + dx, porch.Y + dy);
                                string reason = DiagnoseMiniFarmCandidateTile(farm, profile, cand, idx++);
                                sb.AppendLine($"    * ({cand.X},{cand.Y}): {reason}");
                            }
                        }
                    }
                }
                report = sb.ToString().TrimEnd();
                return true;
            }

            case "routine":
            {
                if (npc == null)
                {
                    report = $"Grown child NPC '{profile.ChildNpcId}' is not currently spawned.";
                    return false;
                }
                _activeWorkOrders.Remove(profile.ChildNpcId);
                _pauseUntilTickByChild.Remove(profile.ChildNpcId);
                _qaRoutineActiveUntilTick[profile.ChildNpcId] = ModEntry.CurrentTick + 3600UL; // 60s live physical routine

                // Winter or non-diggable farm -> indoor Garden Pots routine inside the child's cottage!
                if (ShouldUseIndoorPots(farm, profile) && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                {
                    var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
                    if (cottageLoc != null)
                    {
                        int potCount = EnsureIndoorGardenPots(cottageLoc, profile);
                        Point safeIndoor = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex);
                        if (npc.currentLocation != cottageLoc)
                            Game1.warpCharacter(npc, cottageLoc.NameOrUniqueName, safeIndoor.ToVector2());
                        var firstPotOrd = TryPickNextIndoorPotOrder(cottageLoc, npc, profile, ModEntry.CurrentTick);
                        if (firstPotOrd != null)
                        {
                            _activeWorkOrders[profile.ChildNpcId] = firstPotOrd;
                            report = $"Started live indoor Garden Pot routine ({potCount} pots) inside '{cottageLoc.NameOrUniqueName}': walking to {firstPotOrd.Kind} @ ({firstPotOrd.TargetTile.X},{firstPotOrd.TargetTile.Y})!";
                            return true;
                        }
                        report = $"All {potCount} indoor Garden Pots in '{cottageLoc.NameOrUniqueName}' are already planted & watered.";
                        return true;
                    }
                }

                if (porch != Point.Zero && (npc.currentLocation != farm || Vector2.Distance(npc.Tile, porch.ToVector2()) > 12f))
                {
                    Game1.warpCharacter(npc, "Farm", porch.ToVector2());
                }
                var firstOrder = TryPickNextMiniFarmOrder(farm, npc, profile, ModEntry.CurrentTick);
                if (firstOrder != null)
                {
                    _activeWorkOrders[profile.ChildNpcId] = firstOrder;
                    report = $"Started live physical step-by-step mini-farm routine for '{profile.DisplayName}': walking to {firstOrder.Kind} @ ({firstOrder.TargetTile.X},{firstOrder.TargetTile.Y})! Use 'vb_gc_warp cottage' to watch.";
                    return true;
                }
                report = $"No pending Harvest/Water/Plant tiles for '{profile.DisplayName}' right now (all plots already planted & watered).";
                return true;
            }

            case "shop":
            {
                string shopLoc = ResolveSeedShopLocation(owner);
                Vector2 spot = string.Equals(shopLoc, "JojaMart", StringComparison.OrdinalIgnoreCase)
                    ? new Vector2(10, 23)
                    : new Vector2(6, 19);
                int spentGold = 0;
                if (npc != null)
                {
                    Game1.warpCharacter(npc, shopLoc, spot);
                    npc.faceDirection(0);
                    profile.HasBoughtSeedsThisSeason = true;
                    profile.LastSeedPurchaseSeason = Game1.currentSeason ?? "spring";
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                    spentGold = GrownChildEconomyService.Instance.TryRecordSeedShopExpenseWithAmount(npc, profile, owner, ModEntry.CurrentTick, forceForQa: true);
                    if (spentGold <= 0)
                    {
                        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                        string line = I18n.Get("grown_child.shop.seeds.v1", new { parentTitle, childName = profile.DisplayName });
                        try { npc.currentLocation?.playSound("coin"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("MiniFarmQa", swallowedEx); }
                        npc.doEmote(32);
                        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);
                    }
                }
                report = $"Sent '{profile.DisplayName}' to '{shopLoc}' counter at ({spot.X},{spot.Y}), recorded seed spend (-{spentGold}g, Savings={profile.SavingsGold}g), and triggered seed-shopping bubble. Use 'vb_gc_warp shop' to watch!";
                return true;
            }

            case "plant":
            {
                if (string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase))
                {
                    report = "Cannot plant outdoor seasonal crops during Winter.";
                    return false;
                }
                if (npc != null && porch != Point.Zero && npc.currentLocation != farm)
                {
                    Game1.warpCharacter(npc, "Farm", new Vector2(porch.X, porch.Y));
                }
                if (npc != null && !TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out _))
                {
                    GrownChildEconomyService.Instance.TryPurchaseRealSeasonalSeeds(npc, profile, owner, farm, ModEntry.CurrentTick, out _, out _, out _, forceForQa: true);
                }
                int planted = 0;
                int maxPlant = GetMaxMiniFarmTilesForProfile(profile);
                if (npc != null)
                {
                    while (TryPlantOnePlot(farm, npc, profile, owner, ModEntry.CurrentTick, out _))
                    {
                        planted++;
                        if (planted >= maxPlant) break;
                    }
                }
                report = planted > 0
                    ? $"Planted {planted} seasonal crop(s) from SeedInventory in '{profile.DisplayName}'s mini-farm (Savings={profile.SavingsGold}g, SeedsLeft={profile.GetTotalSeedsCount()})."
                    : $"Could not plant: '{profile.DisplayName}' has {profile.GetTotalSeedsCount()} seasonal seed(s) and {profile.SavingsGold}g.";
                return planted > 0;
            }

            case "water":
            {
                if (npc != null && porch != Point.Zero && npc.currentLocation != farm)
                {
                    Game1.warpCharacter(npc, "Farm", new Vector2(porch.X, porch.Y));
                }
                int watered = 0;
                int maxWater = GetMaxMiniFarmTilesForProfile(profile);
                if (npc != null)
                {
                    while (TryWaterOnePlot(farm, npc, profile, owner, ModEntry.CurrentTick, out _))
                    {
                        watered++;
                        if (watered >= maxWater) break;
                    }
                }
                report = $"Watered {watered} plot(s) in '{profile.DisplayName}'s mini-farm with watering can overlay.";
                return true;
            }

            case "grow":
            {
                var plots = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId);
                int matured = 0;
                foreach (var (_, hd) in plots)
                {
                    if (hd.crop != null && !hd.crop.dead.Value)
                    {
                        hd.crop.growCompletely();
                        matured++;
                    }
                }
                report = $"Matured {matured} crop(s) in '{profile.DisplayName}'s mini-farm to readyForHarvest().";
                return true;
            }

            default:
                return RunQaMiniFarmLateSubcommand(cmd, args, ref report, profile, farm, npc, owner, porch);
        }
    }

    /// <summary>Second half of <see cref="RunQaMiniFarmSubcommand"/>: harvest, letter, help and clear.</summary>
    private bool RunQaMiniFarmLateSubcommand(string cmd, string[]? args, ref string report, GrownChildProfile profile, GameLocation farm, NPC? npc, Farmer owner, Point porch)
    {
        switch (cmd)
        {
            case "harvest":
            {
                if (npc != null && porch != Point.Zero && npc.currentLocation != farm)
                {
                    Game1.warpCharacter(npc, "Farm", new Vector2(porch.X, porch.Y));
                }
                int harvested = 0;
                int maxHarvest = GetMaxMiniFarmTilesForProfile(profile);
                string lastCrop = string.Empty;
                if (npc != null)
                {
                    while (TryHarvestOnePlot(farm, npc, profile, owner, ModEntry.CurrentTick, forceGift: harvested == 0, forceLetter: false, out string itemId))
                    {
                        harvested++;
                        lastCrop = itemId;
                        if (harvested >= maxHarvest) break;
                    }
                }
                report = harvested > 0
                    ? $"Harvested {harvested} crop(s) (last={lastCrop}) and shared/sold harvest!"
                    : "No ready crops to harvest. Run 'vb_gc_minifarm plant' then 'vb_gc_minifarm grow' first.";
                return harvested > 0;
            }

            case "letter":
            {
                string sampleCropId = (Game1.currentSeason ?? "spring").ToLowerInvariant() switch
                {
                    "summer" => "(O)254",
                    "fall" => "(O)276",
                    _ => "(O)190"
                };
                if (owner != null)
                {
                    QueueHarvestShareLetter(profile, owner, sampleCropId);
                    report = $"Queued family harvest-share letter with 2x {sampleCropId} from '{profile.DisplayName}' for tomorrow's mailbox!";
                    return true;
                }
                report = "Owner farmer not found.";
                return false;
            }

            case "help":
            {
                var parentFarm = Game1.getFarm();
                if (parentFarm == null) { report = "Main Farm not found."; return false; }
                Point parentPorch = GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(parentFarm, owner, npc);
                if (npc != null)
                {
                    Game1.warpCharacter(npc, "Farm", new Vector2(parentPorch.X, parentPorch.Y));
                    int count = PerformParentFarmHelp(parentFarm, npc, profile, owner, ModEntry.CurrentTick, forceForQa: true);
                    report = $"Triggered weekly parent farm-help visit for '{profile.DisplayName}' near ({parentPorch.X},{parentPorch.Y}): watered/petted {count} target(s).";
                    return true;
                }
                report = "Grown child NPC not spawned.";
                return false;
            }

            case "clear":
            {
                var owned = GetOwnedMiniFarmPlots(farm, profile.ChildNpcId);
                foreach (var (tile, _) in owned)
                {
                    farm.terrainFeatures.Remove(tile);
                }
                int potsRemoved = 0;
                if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                {
                    var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
                    if (cottageLoc != null)
                    {
                        foreach (var (ptile, _) in GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId))
                        {
                            cottageLoc.objects.Remove(ptile);
                            potsRemoved++;
                        }
                        ReleaseIndoorPotsProvisioned(cottageLoc, profile.ChildNpcId, potsRemoved);
                    }
                }
                _activeWorkOrders.Remove(profile.ChildNpcId);
                report = $"Cleared {owned.Count} mini-farm plot(s) and {potsRemoved} indoor Garden Pot(s) for '{profile.DisplayName}' (0 player tiles touched).";
                return true;
            }

            default:
                report = "Usage: vb_gc_minifarm <status|zone|shop|plant|water|grow|harvest|letter|help|routine|clear> [args]";
                return false;
        }
    }

    private bool RunQaMiniFarmZoneSubcommand(string[] args, out string report)
    {
        report = string.Empty;
        // Supported forms:
        //   vb_gc_minifarm zone [childNpcId]
        //   vb_gc_minifarm zone clear [childNpcId]
        //   vb_gc_minifarm zone <x> <y> <w> <h> [childNpcId]
        if (args.Length >= 2 && string.Equals(args[1], "clear", StringComparison.OrdinalIgnoreCase))
        {
            string? targetId = args.Length >= 3 ? args[2] : null;
            var profile = GrownChildIndependenceService.ResolveTargetProfile(targetId);
            if (profile == null || !profile.IsIndependent || !profile.IsFarmer)
            {
                report = "No independent Farmer grown child found.";
                return false;
            }
            if (!Context.IsMainPlayer && (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID))
            {
                report = "Only the child's parent or the Host can modify that child's mini-farm zone.";
                return false;
            }
            ApplyMiniFarmZoneAssignment(profile, Rectangle.Empty, clear: true, markPrompted: true, actingFarmer: Game1.player, showLocalFeedback: true);
            report = $"Cleared custom mini-farm zone for '{profile.DisplayName}' (back to automatic cottage porch mode).";
            return true;
        }

        if (args.Length >= 5
            && int.TryParse(args[1], out int zx)
            && int.TryParse(args[2], out int zy)
            && int.TryParse(args[3], out int zw)
            && int.TryParse(args[4], out int zh))
        {
            string? targetId = args.Length >= 6 ? args[5] : null;
            var profile = GrownChildIndependenceService.ResolveTargetProfile(targetId);
            if (profile == null || !profile.IsIndependent || !profile.IsFarmer)
            {
                report = "No independent Farmer grown child found.";
                return false;
            }
            if (!Context.IsMainPlayer && (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID))
            {
                report = "Only the child's parent or the Host can modify that child's mini-farm zone.";
                return false;
            }
            if (zw < 2 || zh < 2)
            {
                report = "Invalid zone dimensions (width and height must be at least 2).";
                return false;
            }
            var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            var rect = new Rectangle(zx, zy, zw, zh);
            int valid = 0;
            for (int y = rect.Top; y < rect.Bottom; y++)
            {
                for (int x = rect.Left; x < rect.Right; x++)
                {
                    if (IsTileValidForMiniFarmZonePreview(farm, new Vector2(x, y), profile.ChildNpcId))
                        valid++;
                }
            }
            ApplyMiniFarmZoneAssignment(profile, rect, clear: false, markPrompted: true, actingFarmer: Game1.player, showLocalFeedback: true);
            report = $"Assigned custom mini-farm zone ({zx},{zy} {zw}x{zh}) for '{profile.DisplayName}' ({valid} valid farmable tile(s)).";
            return true;
        }

        string? openTargetId = args.Length >= 2 ? args[1] : null;
        var openProfile = GrownChildIndependenceService.ResolveTargetProfile(openTargetId);
        if (openProfile == null || !openProfile.IsIndependent || !openProfile.IsFarmer)
        {
            report = "No independent Farmer grown child found. Build a Farmer child's cottage first.";
            return false;
        }

        Game1.activeClickableMenu = new GrownChildFarmZoneMenu(Game1.player, openProfile);
        report = $"Opened aerial Farm Zone Picker for '{openProfile.DisplayName}' ({openProfile.ChildNpcId}).";
        return true;
    }

    private static string DiagnoseMiniFarmCandidateTile(GameLocation farm, GrownChildProfile profile, Vector2 tile, int seedIndex)
    {
        int x = (int)tile.X;
        int y = (int)tile.Y;
        if (!farm.isTileOnMap(tile)) return "off_map";
        if (farm.isWaterTile(x, y)) return "water_tile";
        if (farm.getBuildingAt(tile) is Building b) return $"building({b.buildingType.Value})";
        if (farm.objects.TryGetValue(tile, out var obj) && obj != null) return $"object({obj.Name})";
        foreach (var rc in farm.resourceClumps)
        {
            if (rc != null && rc.occupiesTile(x, y)) return "resource_clump";
        }
        Rectangle r = new(x * 64, y * 64, 64, 64);
        foreach (var ltf in farm.largeTerrainFeatures)
        {
            if (ltf != null && ltf.getBoundingBox().Intersects(r)) return "large_terrain_feature";
        }
        if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
        {
            if (tf is HoeDirt hd)
            {
                if (!IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
                    return "foreign_hoe_dirt";
                if (hd.crop != null && !hd.crop.dead.Value)
                    return hd.readyForHarvest() ? "ready_harvest" : (hd.state.Value == HoeDirt.dry ? "needs_water" : "planted_and_watered");
            }
            else if (tf is not Grass)
            {
                return $"terrain({tf.GetType().Name})";
            }
        }
        if (farm.doesTileHaveProperty(x, y, "Diggable", "Back") == null)
            return "not_diggable";
        if (!IsTileLayersPassableViewportFree(farm, x, y))
            return "impassable";

        if (!HasImmediateWalkableNeighbor(farm, tile.ToPoint())
            && !NpcActionExecutor.IsTileWalkable(farm, tile.ToPoint(), null, ignoreDynamicCharacters: true, allowWarpTile: false))
            return "no_walkable_adjacent_tile";

        string rawSeed = UnqualifySeedId(PickSeasonalSeedId(seedIndex + profile.SlotIndex, profile.GrowthStage));
        string resolved = UnqualifySeedId(Crop.ResolveSeedId(rawSeed, farm));
        if (!Crop.TryGetData(resolved, out _))
            return $"Crop.TryGetData_false(seed={resolved})";
        if (!farm.CanPlantSeedsHere(resolved, x, y, isGardenPot: false, out string denied))
            return $"CanPlantSeedsHere_false(seed={resolved},msg={denied})";

        return $"ready_to_till_or_plant(seed={resolved})";
    }
}
