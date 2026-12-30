using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.4.0 Dual 60 FPS Offscreen Batch Simulator:
/// Executes EXCLUSIVELY on <c>OnTimeChanged</c> (every 10 in-game minutes, ZERO per-frame work in UpdateTicked).
/// Golden 60 FPS Rule:
/// - If ANY online player is in the child's territory or home interior, this simulator does NOT intervene
///   (full real-time physical A* engine handles everything).
/// - If NO online player is in the child's territory or home interior, pending A* orders are cleared and
///   real crops, fish, forestry resources, and artisan machines advance in lightweight 10-minute batches,
///   saving & syncing the profile at most once per batch if anything actually changed.
/// 100% Host-authoritative, 0 Game1.viewport, 0 Game1.ticks, 0 Harmony patches.
/// </summary>
public sealed class GrownChildOffscreenSimService
{
    public static GrownChildOffscreenSimService Instance { get; } = new();

    private const int MaxWaterPerBatch = 4;
    private const int MaxHarvestPerBatch = 3;
    private const int MaxPlantPerBatch = 2;
    private const int MaxArtisanPerBatch = 2;
    private const int MaxZoneClearPerBatch = 2;
    /// <summary>v9.0.0: offscreen zone clearing runs 07:00-16:30, like the other territory work batches.</summary>
    private const int OffscreenZoneClearingStartTime = 700;

    public sealed class OffscreenSimTickResult
    {
        public int CropsWatered { get; set; }
        public int CropsHarvested { get; set; }
        public int CropsPlanted { get; set; }
        public int SeedsBoughtOffscreen { get; set; }
        public int FishCaught { get; set; }
        public int FishBasketsSold { get; set; }
        public int ForageBasketsSold { get; set; }
        public int ForestryGathered { get; set; }
        public int ZoneObstaclesCleared { get; set; }
        public int WoodAdded { get; set; }
        public int StoneAdded { get; set; }
        public int FiberAdded { get; set; }
        public int ArtisanHarvested { get; set; }
        public int ArtisanReloaded { get; set; }
        public int FishPondsHarvested { get; set; }
        public int RanchAnimalsCared { get; set; }
        public int GoldEarned { get; set; }
        /// <summary>v9.2.2 World-only cleanup (retired plots / relocated idle machines): no profile save needed.</summary>
        public int RetiredPlotsRestored { get; set; }
        public int MachinesRelocated { get; set; }

        public bool AnyChange =>
            CropsWatered > 0
            || CropsHarvested > 0
            || CropsPlanted > 0
            || SeedsBoughtOffscreen > 0
            || FishCaught > 0
            || FishBasketsSold > 0
            || ForageBasketsSold > 0
            || ForestryGathered > 0
            || ZoneObstaclesCleared > 0
            || WoodAdded > 0
            || StoneAdded > 0
            || FiberAdded > 0
            || ArtisanHarvested > 0
            || ArtisanReloaded > 0
            || FishPondsHarvested > 0
            || RanchAnimalsCared > 0;
    }

    private GrownChildOffscreenSimService() { }

    /// <summary>
    /// v9.0.0 Offscreen partner zone help gate: married child, partner NPC physically on the unwatched territory map,
    /// awake, visible, not recruited by a player, and under today's partner cap. A partner on town / shop duty is not
    /// on the territory map, so the location check also covers the duty window.
    /// </summary>
    private static bool IsMarriedPartnerHelpingOffscreen(GrownChildProfile profile, GameLocation terrLoc)
    {
        if (!profile.IsMarried || Game1.isLightning || HasAnyOnlineFarmerInLocation(terrLoc)
            || !GrownChildTerritoryWorkDirector.Instance.CanPartnerClearMoreZoneToday(profile.ChildNpcId))
            return false;

        var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        return partner != null
            && ReferenceEquals(partner.currentLocation, terrLoc)
            && !partner.IsInvisible && !partner.isSleeping.Value
            && GrownChildControlArbiter.GetActiveOwner(partner.Name) != ChildControlOwner.CompanionOrJob;
    }

    public static bool HasAnyOnlineFarmerInLocation(GameLocation? loc)
    {
        return GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc);
    }

    public void OnReturnedToTitle() { }
    public void OnSaveLoaded() { }
    public void OnDayStarted() { }
    public void OnDayEnding() { }
    public void CancelIfDisabled(ActionsConfig? cfg) { _ = cfg; }

    public void OnTimeChanged(int newTime)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.eventUp)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        // v9.0.0 Bootstrap Foraging parity (09:30-18:00, own window outside the 07:00-16:30 work batches)
        if (newTime >= BootstrapForageStartTime && newTime <= BootstrapForageEndTime && !Game1.isLightning)
        {
            if (RunBootstrapForageBatch(profiles))
                GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
        }

        if (newTime < 700 || newTime > 1630)
            return;

        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc == null)
                continue;

            bool farmerInTerritoryOrHome = GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(profile, terrLoc);
            if (!farmerInTerritoryOrHome)
            {
                // Clear any stale A* orders in this empty map before running the 10-minute batch
                GrownChildMiniFarmService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
                GrownChildRanchService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
                GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);

                RunBatchForProfile(profile, terrLoc, newTime, forceAllCadences: false, coalesceSave: true);
            }
            else
            {
                var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                var npcLoc = npc?.currentLocation;
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;

                // D-2: Keep artisan machines inside owned Shed/Big Shed interiors active while player is outdoors
                // (as long as NO online player is inside that Shed, child is not inside that Shed, and player is not watching child outside territory)
                if (GrownChildTerritoryHelper.CanPerformArtisan(profile)
                    && profile.Territory?.OwnedEstateBuildingIds != null
                    && profile.Territory.OwnedEstateBuildingIds.Count > 0)
                {
                    bool childInTerrOrHome = IsChildInTerritoryOrOwnedInteriors(profile, terrLoc, npcLoc);
                    bool playerWatchingOutside = !childInTerrOrHome && npcLoc != null && HasAnyOnlineFarmerInLocation(npcLoc);
                    if (!playerWatchingOutside)
                    {
                        var shedResult = new OffscreenSimTickResult();
                        int remH = MaxArtisanPerBatch;
                        int remR = MaxArtisanPerBatch;
                        var ownedIds = profile.Territory.OwnedEstateBuildingIds;
                        for (int si = 0; si < ownedIds.Count && (remH > 0 || remR > 0); si++)
                        {
                            var shedLoc = Game1.getLocationFromName(ownedIds[si]);
                            if (shedLoc == null || ReferenceEquals(shedLoc, terrLoc))
                                continue;
                            if (HasAnyOnlineFarmerInLocation(shedLoc) || ReferenceEquals(npcLoc, shedLoc))
                                continue;
                            ProcessArtisanInLocation(shedLoc, profile, owner, ref remH, ref remR, shedResult);
                        }
                        if (shedResult.AnyChange)
                            GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
                    }
                }

                // v13.0.0 The pots inside their cottage. While the player was out on the farm nobody was looking at them, and they
                // stayed without seeds and without water the whole winter.
                if (ModEntry.Config?.EnableIndependentChildMiniFarm != false
                    && npcLoc != null
                    && string.Equals(npcLoc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase)
                    && !HasAnyOnlineFarmerInLocation(npcLoc)
                    && GrownChildMiniFarmService.ShouldUseIndoorPots(terrLoc, profile))
                {
                    var potResult = new OffscreenSimTickResult();
                    RunIndoorPotFarmingBatch(profile, npcLoc, terrLoc, owner, potResult);
                    if (potResult.AnyChange)
                        GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
                }

                if (GrownChildTerritoryHelper.CanPerformFishing(profile)
                    && profile.IsFisher
                    && !Game1.isLightning
                    && newTime >= 800 && newTime <= 1430
                    && IsOffscreenFishingCadenceTick(newTime)
                    && !GrownChildFisherService.Instance.HasReachedDailyFishCap(profile))
                {
                    // Primary Fisher child currently fishing offscreen at Beach / Mountain / Forest while player is on Farm
                    if (npcLoc != null
                        && !ReferenceEquals(npcLoc, terrLoc)
                        && GrownChildFisherService.IsFishingMapForProfile(npcLoc, profile)
                        && !HasAnyOnlineFarmerInLocation(npcLoc))
                    {
                        GrownChildFisherService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
                        var publicCatchResult = new OffscreenSimTickResult();
                        TrySimulateOneFishCatch(profile, npcLoc, owner, publicCatchResult);
                        if (publicCatchResult.AnyChange)
                        {
                            GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
                            if (GrownChildFisherService.Instance.HasReachedDailyFishCap(profile))
                                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                        }
                    }
                    // QA Fix B: a Fisher living on an isolated map with no fishable water, watched live by the player,
                    // stays on a safe in-territory routine (porch / cottage, never a broken walk toward the Beach) and
                    // still gets the same clean backup catch the unobserved batch gives (0 A*, 0 animations).
                    else if (npcLoc != null
                        && IsChildInTerritoryOrOwnedInteriors(profile, terrLoc, npcLoc)
                        && GrownChildFisherService.ResolveBackupFishingLocation(profile, terrLoc) is GameLocation backupLoc
                        && !HasAnyOnlineFarmerInLocation(backupLoc))
                    {
                        GrownChildFisherService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
                        var backupCatchResult = new OffscreenSimTickResult();
                        TrySimulateOneFishCatch(profile, backupLoc, owner, backupCatchResult);
                        if (backupCatchResult.AnyChange)
                            GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
                    }
                }
                // Modular offscreen Forest Wood / Quarry Stone gathering while player is in territory/home
                // and child is away in Forest/Mountain with no online player watching
                if (GrownChildResourceGatheringService.Instance.TryRunOffscreenGatheringBatch(
                    profile, newTime, forceAllCadences: false, out int offWood, out int offStone)
                    && (offWood > 0 || offStone > 0))
                {
                    GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
                }
            }
        }

        // v9.0 One persist + one Co-op broadcast for the whole 10-minute batch of every child
        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
    }

    private const int BootstrapForageStartTime = 930;
    private const int BootstrapForageEndTime = 1800;

    /// <summary>
    /// v9.0.0 Bootstrap Foraging offscreen parity: for every child on its first-goal round that stands on a public valley
    /// map nobody is watching, move at most ONE real wild forage object from that map into its basket per 10-minute
    /// batch (0 A*, 0 animations, 0 invented gold: the basket ships later at sellToStorePrice()). Host-only.
    /// </summary>
    private static bool RunBootstrapForageBatch(IReadOnlyList<GrownChildProfile> profiles)
    {
        bool any = false;
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;
            if ((profile.ForageBasketIds?.Count ?? 0) >= GrownChildEconomyService.MaxForageBasketItems)
                continue;

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            var loc = npc?.currentLocation;
            if (npc == null || loc == null || npc.IsInvisible)
                continue;
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.ValleyForagePick))
                continue;
            if (!GrownChildEconomyService.IsPublicForageableValleyMap(loc.NameOrUniqueName) || HasAnyOnlineFarmerInLocation(loc))
                continue;

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (!GrownChildCareerRegistry.Resolve(profile).NeedsBootstrapForaging(profile, terrLoc))
                continue;

            if (GrownChildEconomyService.Instance.TryPickOneForageOffscreen(profile, loc, npc.Tile))
                any = true;
        }
        return any;
    }

    /// <summary>
    /// QA helper for <c>vb_gc_estate sim_tick [childNpcId]</c>: forces one full offscreen batch
    /// immediately regardless of player presence or time cadence and returns exact counters.
    /// </summary>
    public OffscreenSimTickResult RunImmediateSimTickForQa(GrownChildProfile? profile)
    {
        var result = new OffscreenSimTickResult();
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return result;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
            return result;

        return RunBatchForProfile(profile, terrLoc, Game1.timeOfDay, forceAllCadences: true);
    }

    private static OffscreenSimTickResult RunBatchForProfile(
        GrownChildProfile profile,
        GameLocation terrLoc,
        int newTime,
        bool forceAllCadences,
        bool coalesceSave = false)
    {
        var result = new OffscreenSimTickResult();
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        bool isWinter = string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);
        bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc);

        var npcLive = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var npcLiveLoc = npcLive?.currentLocation;
        bool playerWatchingNpc = npcLiveLoc != null && HasAnyOnlineFarmerInLocation(npcLiveLoc);
        bool childInTerritoryOrHome = IsChildInTerritoryOrOwnedInteriors(profile, terrLoc, npcLiveLoc);
        bool canRunTerritoryWork = forceAllCadences || (!playerWatchingNpc && childInTerritoryOrHome);

        // 1. Farming batch (outdoor plots + IndoorPots in Winter/non-diggable territories)
        bool useIndoorPots = GrownChildMiniFarmService.ShouldUseIndoorPots(terrLoc, profile);
        if (canRunTerritoryWork
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && ModEntry.Config?.EnableIndependentChildMiniFarm != false
            && (allSeason || !isWinter || useIndoorPots))
        {
            RunFarmingBatch(profile, terrLoc, owner, result);
        }

        // 1B. Offscreen Marnie starter animal purchase (ONLY on OPEN Marnie days Wed-Sun, >= 11:00, never Mon/Tue/festival!)
        if (!playerWatchingNpc
            && GrownChildHouseholdRoutineService.IsMarnieOpenToday()
            && (forceAllCadences || newTime >= 1100)
            && GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out string offMarnieKind))
        {
            if (GrownChildRanchService.Instance.CompleteMarnieStarterAnimalPurchase(
                profile, offMarnieKind, npc: null, silentBackground: true, ModEntry.CurrentTick))
            {
                result.RanchAnimalsCared++;
            }
        }

        // 1C. Offscreen guaranteed daily Ranch animal care (pet ALL owned animals, refill troughs, collect & ship produce)
        if (canRunTerritoryWork
            && GrownChildTerritoryHelper.CanPerformRanching(profile)
            && ModEntry.Config?.EnableIndependentChildMiniFarm != false
            && (forceAllCadences || newTime >= 800))
        {
            int ranchActions = GrownChildRanchService.Instance.RunOffscreenDailyRanchCare(terrLoc, profile, ModEntry.CurrentTick);
            if (ranchActions > 0)
                result.RanchAnimalsCared += ranchActions;
        }

        // 2. Fishing batch (every 40 in-game minutes, 08:00-14:30, respecting daily 3/5/7 rod cap and never interrupting live observed fishing!)
        // v9.3.11 (N4): secondary (non-Fisher, Act 3) fishing is territory work: only while the child is really in the
        // territory/home, inside the same 11:00-14:30 window as live play.
        bool secondaryFishingAllowed = profile.IsFisher
            || (canRunTerritoryWork && (forceAllCadences || newTime >= 1100));
        if (GrownChildTerritoryHelper.CanPerformFishing(profile)
            && secondaryFishingAllowed
            && !Game1.isLightning
            && !playerWatchingNpc
            && !GrownChildFisherService.Instance.HasReachedDailyFishCap(profile)
            && (forceAllCadences || (newTime >= 800 && newTime <= 1430 && IsOffscreenFishingCadenceTick(newTime))))
        {
            GameLocation? fishLoc = ResolveOffscreenFishingLocation(profile, terrLoc);
            if (fishLoc != null && !HasAnyOnlineFarmerInLocation(fishLoc))
            {
                GrownChildFisherService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
                TrySimulateOneFishCatch(profile, fishLoc, owner, result);
                if (GrownChildFisherService.Instance.HasReachedDailyFishCap(profile))
                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            }
        }

        // 2B. Offscreen daytime fish basket liquidation:
        // NEVER sell fish while the child is on an external fishing map (Beach/Mountain/Forest),
        // while any online player is in npc.currentLocation, or before 14:30 while still fishing!
        // Fish ONLY liquidate once the child is back in their territory/home (or at DayEnding flush).
        if (profile.FishBasketIds != null && profile.FishBasketIds.Count > 0)
        {
            string npcLocNameForFish = npcLiveLoc?.NameOrUniqueName ?? string.Empty;
            bool onExternalFishingMap = npcLiveLoc != null
                && !ReferenceEquals(npcLiveLoc, terrLoc)
                && GrownChildFisherService.IsFishingMap(npcLocNameForFish);
            bool childInTerritoryOrHomeForFish = ReferenceEquals(npcLiveLoc, terrLoc)
                || (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(npcLocNameForFish, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));
            bool finishedMorningFishing = newTime >= 1430 || GrownChildFisherService.Instance.HasReachedDailyFishCap(profile);

            bool canLiquidateFishOffscreen = forceAllCadences
                || (!onExternalFishingMap
                    && !playerWatchingNpc
                    && childInTerritoryOrHomeForFish
                    && finishedMorningFishing);

            if (canLiquidateFishOffscreen)
            {
                int fishGold = GrownChildEconomyService.Instance.RecordFishBasketSale(
                    terrLoc, null, profile, owner, ModEntry.CurrentTick, forceBubble: false);
                if (fishGold > 0 || profile.FishBasketIds.Count == 0)
                {
                    result.FishBasketsSold++;
                    result.GoldEarned += Math.Max(0, fishGold);
                }
            }
        }

        if (profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0)
        {
            if (canRunTerritoryWork)
            {
                int forageGold = GrownChildEconomyService.Instance.RecordForageBasketSale(
                    terrLoc, null, profile, owner, ModEntry.CurrentTick, forceBubble: false);
                if (forageGold > 0 || profile.ForageBasketIds.Count == 0)
                {
                    result.ForageBasketsSold++;
                    result.GoldEarned += Math.Max(0, forageGold);
                }
            }
        }

        // 3. Forestry batch (every 20 in-game minutes, 09:00-16:00, shared daily cap)
        if (canRunTerritoryWork
            && GrownChildTerritoryHelper.CanPerformForestry(profile)
            && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false
            && (forceAllCadences || (newTime >= 900 && newTime <= 1600 && newTime % 20 == 0))
            && GrownChildTerritoryWorkDirector.Instance.CanGatherMoreForestryToday(profile.ChildNpcId))
        {
            Point anchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
            if (GrownChildTerritoryWorkDirector.TryFindForestryCandidateTile(
                terrLoc, profile, anchor, 0UL, requireAdjacentStand: false, out Vector2 resTile, out _))
            {
                if (GrownChildTerritoryWorkDirector.TryGatherNaturalResourceTile(
                    terrLoc, resTile, profile, null, owner, ModEntry.CurrentTick,
                    playVisualAndAudio: false, out int wood, out int stone, out int fiber))
                {
                    GrownChildTerritoryWorkDirector.Instance.RecordForestryGatherToday(profile.ChildNpcId);
                    result.ForestryGathered++;
                    result.WoodAdded += wood;
                    result.StoneAdded += stone;
                    result.FiberAdded += fiber;
                }
            }
        }

        // 3A. v8.4.0 Expansion zone preparation (every 10 in-game minutes, v9.0.0: 07:00-16:30, own daily cap):
        // clears up to 2 natural obstacles inside TerritoryBounds per batch and stores Wood/Stone/Fiber in the Backpack.
        // A Weeds / tall Grass pick is one 3x3 scythe sweep (same TryClearExpansionZoneObstacle path), still 1 batch slot
        // and 1 daily action; pasture and Blue Grass protections apply identically.
        // Only while the child is in their territory/home and nobody is watching them (0 A*, 0 animations).
        if (canRunTerritoryWork
            && GrownChildTerritoryWorkDirector.IsZonePreparationEligible(profile)
            && (forceAllCadences || (newTime >= OffscreenZoneClearingStartTime && newTime <= GrownChildTerritoryWorkDirector.ZoneClearingEndTime)))
        {
            var director = GrownChildTerritoryWorkDirector.Instance;
            Point zoneAnchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
            for (int c = 0; c < MaxZoneClearPerBatch && director.CanClearMoreZoneObstaclesToday(profile.ChildNpcId); c++)
            {
                if (!GrownChildTerritoryWorkDirector.TryFindZoneClearingCandidate(
                        terrLoc, profile, zoneAnchor, 0UL, requireAdjacentStand: false, out Vector2 obstacleTile, out _))
                    break;
                if (!GrownChildTerritoryWorkDirector.TryClearExpansionZoneObstacle(
                        terrLoc, obstacleTile, profile, null, ModEntry.CurrentTick,
                        playVisualAndAudio: false, out int zWood, out int zStone, out int zFiber))
                    break;

                director.RecordZoneClearToday(profile.ChildNpcId);
                result.ZoneObstaclesCleared++;
                result.WoodAdded += zWood;
                result.StoneAdded += zStone;
                result.FiberAdded += zFiber;
            }

            // v9.0.0 Married partner parity: +1 clear per batch (MaxZoneClearPerBatch + 1) while the partner is also on
            // the territory map (not in town / on shop duty, not recruited), nobody is watching that map, and the
            // partner's own daily cap allows it. Same scanner, same safety rules, materials into the child's Backpack.
            if (IsMarriedPartnerHelpingOffscreen(profile, terrLoc)
                && GrownChildTerritoryWorkDirector.TryFindZoneClearingCandidate(
                    terrLoc, profile, zoneAnchor, 0UL, requireAdjacentStand: false, out Vector2 partnerTile, out _)
                && GrownChildTerritoryWorkDirector.TryClearExpansionZoneObstacle(
                    terrLoc, partnerTile, profile, null, ModEntry.CurrentTick,
                    playVisualAndAudio: false, out int pWood, out int pStone, out int pFiber))
            {
                director.RecordPartnerZoneClearToday(profile.ChildNpcId);
                result.ZoneObstaclesCleared++;
                result.WoodAdded += pWood;
                result.StoneAdded += pStone;
                result.FiberAdded += pFiber;
            }
        }

        // 3B. Modular offscreen Forest Wood / Mountain-Quarry Stone gathering (when no player observes NPC or target map)
        if (!playerWatchingNpc
            && GrownChildResourceGatheringService.Instance.TryRunOffscreenGatheringBatch(
                profile, newTime, forceAllCadences, out int expWood, out int expStone))
        {
            result.WoodAdded += expWood;
            result.StoneAdded += expStone;
        }

        // 4. Artisan batch (harvest up to 2 ready & reload up to 2 idle child-owned machines across territory & owned Sheds)
        if (canRunTerritoryWork && GrownChildTerritoryHelper.CanPerformArtisan(profile))
        {
            RunArtisanBatch(profile, terrLoc, owner, result);
        }

        // 5. Owned Fish Pond batch (harvest ready output in territory; strictly governed by DisabledTasks)
        if (canRunTerritoryWork && GrownChildTerritoryHelper.CanPerformFishPond(profile))
        {
            RunFishPondBatch(profile, terrLoc, owner, result);
        }

        // Persist & sync in a single batch ONLY when real mutations occurred (0 Co-op spam).
        // v9.0 From OnTimeChanged the 3 children's batches share ONE flush at the end of the loop.
        if (result.AnyChange)
        {
            if (coalesceSave)
                GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
            else
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        return result;
    }

    private static void RunFarmingBatch(
        GrownChildProfile profile,
        GameLocation terrLoc,
        Farmer? owner,
        OffscreenSimTickResult result)
    {
        var ownedPlots = GrownChildMiniFarmService.GetOwnedMiniFarmPlots(terrLoc, profile.ChildNpcId);

        // 1A. Water up to 4 dry live owned crops (if not raining in territory)
        if (!terrLoc.IsRainingHere())
        {
            for (int i = 0; i < ownedPlots.Count && result.CropsWatered < MaxWaterPerBatch; i++)
            {
                var hd = ownedPlots[i].Dirt;
                if (hd.crop != null && !hd.crop.dead.Value && hd.state.Value == HoeDirt.dry)
                {
                    hd.state.Value = HoeDirt.watered;
                    result.CropsWatered++;
                }
            }
        }

        // 1B. Harvest up to 3 mature crops the child itself planted (v9.3.11: vanilla quality / stack, D4 economy gate)
        var harvestedCropIds = new List<string>(MaxHarvestPerBatch * 2);
        int plotsHarvested = 0;
        for (int i = 0; i < ownedPlots.Count && plotsHarvested < MaxHarvestPerBatch; i++)
        {
            var hd = ownedPlots[i].Dirt;
            if (!GrownChildMiniFarmService.IsChildHarvestableCrop(hd, profile.ChildNpcId))
                continue;

            Vector2 plotTile = ownedPlots[i].Tile;
            // v9.2.2 Clean zone migration: a retired tile finishes its cycle with this harvest (regrowing plant lifted too)
            bool retiredTile = GrownChildMiniFarmService.IsRetiredMiniFarmTile(terrLoc, profile, (int)plotTile.X, (int)plotTile.Y);
            var entries = GrownChildMiniFarmService.HarvestChildCropVanilla(hd, plotTile, profile, forceRemove: retiredTile, showAnimation: false);
            if (entries.Count == 0)
                continue;
            plotsHarvested++;
            harvestedCropIds.AddRange(entries);
            if (retiredTile && GrownChildMiniFarmService.TryRestoreRetiredMiniFarmTile(terrLoc, profile, plotTile, npc: null, playVisualAndAudio: false))
                result.RetiredPlotsRestored++;
        }

        // 1B2. v9.2.2 + v9.3.1 (P3-20): Restore empty / withered owned plots left on retired tiles (preserve Day 1 seasonal withered look)
        bool includeWithered = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc) || Game1.dayOfMonth != 1;
        result.RetiredPlotsRestored += GrownChildMiniFarmService.RestoreRetiredMiniFarmTiles(
            terrLoc, profile, GrownChildMiniFarmService.MaxRetiredPlotsRestoredPerBatch, includeWithered);

        if (harvestedCropIds.Count > 0)
        {
            // Respect 3-day family gift letter rule in 60 FPS offscreen mode too
            if (owner != null && (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3)
            {
                string giftQid = harvestedCropIds[0];
                harvestedCropIds.RemoveAt(0);
                profile.LastHarvestGiftTotalDay = Game1.Date.TotalDays;
                GrownChildMiniFarmService.QueueHarvestShareLetter(profile, owner, giftQid);
                result.CropsHarvested++;
            }

            // v9.3.6 Real workshop supply: keep real harvested produce in BackpackItems for own crop artisan machines before selling overflow
            for (int hi = harvestedCropIds.Count - 1; hi >= 0; hi--)
            {
                if (GrownChildEstateBuilderService.TryDivertRealCropToBackpackForWorkshop(profile, harvestedCropIds[hi]))
                {
                    harvestedCropIds.RemoveAt(hi);
                    profile.TotalCropsHarvested++;
                    result.CropsHarvested++;
                }
            }

            if (harvestedCropIds.Count > 0)
            {
                int gold = GrownChildEconomyService.Instance.RecordBatchHarvestSale(
                    terrLoc, null, profile, owner, harvestedCropIds, ModEntry.CurrentTick, forceBubble: false);
                result.CropsHarvested += harvestedCropIds.Count;
                result.GoldEarned += gold;
            }
        }

        // 1E. Indoor Garden Pot offscreen batch (Winter or non-diggable territories)
        if (GrownChildMiniFarmService.ShouldUseIndoorPots(terrLoc, profile)
            && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
            if (cottageLoc != null && !HasAnyOnlineFarmerInLocation(cottageLoc))
                RunIndoorPotFarmingBatch(profile, cottageLoc, terrLoc, owner, result);
        }

        // 1C. Disconnected modded territory realistic catalog seed restock (max 1x/day via TryPurchaseRealSeasonalSeeds, exact prices)
        if (GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile)
            && !GrownChildHouseholdRoutineService.CanReachValleyFromLocation(terrLoc.NameOrUniqueName)
            && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile))
        {
            if (GrownChildEconomyService.Instance.TryPurchaseRealSeasonalSeeds(
                null, profile, owner, terrLoc, ModEntry.CurrentTick,
                out int boughtQty, out _, out _, forceForQa: false)
                && boughtQty > 0)
            {
                result.SeedsBoughtOffscreen += boughtQty;
            }
        }

        // 1D. Plant up to 2 safe free plots if maturable seeds exist in SeedInventory
        if (GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile))
        {
            if (GrownChildMiniFarmService.TryPeekOwnedSeasonalSeed(profile, isIndoorPot: false, out _, terrLoc))
            {
                var safeTiles = GrownChildMiniFarmService.GetSafeMiniFarmTiles(terrLoc, profile);
                var planFarmer = owner ?? Game1.MasterPlayer ?? Game1.player;
                // v9.3.13 Same target rule as the live picker: adoptable empty soil, trellis layout, nearest to the garden anchor
                Vector2 plantOrigin = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile).ToVector2();
                bool longHorizon = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc);
                var failedTiles = new HashSet<Point>();

                for (int attempt = 0; attempt < MaxPlantPerBatch * 4 && result.CropsPlanted < MaxPlantPerBatch; attempt++)
                {
                    if (!GrownChildMiniFarmService.TryFindNearestPlantTarget(
                            terrLoc, profile, safeTiles, plantOrigin, pt => failedTiles.Contains(pt),
                            firstMatch: false, out Vector2 tile, out string seedId, out _))
                    {
                        break;
                    }
                    failedTiles.Add(tile.ToPoint());
                    if (!GrownChildMiniFarmService.IsSafeMiniFarmTile(terrLoc, tile, profile))
                        continue;

                    HoeDirt? existingDirt = null;
                    bool hadGrass = false;
                    if (terrLoc.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
                    {
                        if (tf is HoeDirt hd)
                        {
                            if (!GrownChildMiniFarmService.IsOwnedOrAdoptableDirt(terrLoc, tile, hd, profile))
                                continue;
                            if (hd.crop != null && !hd.crop.dead.Value)
                                continue;
                            existingDirt = hd;
                        }
                        else if (tf is Grass)
                        {
                            hadGrass = true;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    string resolvedSeedId = GrownChildMiniFarmService.UnqualifySeedId(Crop.ResolveSeedId(seedId, terrLoc));
                    if (!GrownChildEconomyService.CanSeedMatureBeforeSeasonEnd(
                        resolvedSeedId, Game1.currentSeason, Game1.dayOfMonth, isIndoorPot: false, terrLoc))
                    {
                        continue;
                    }

                    if (!Crop.TryGetData(resolvedSeedId, out _)
                        || !terrLoc.CanPlantSeedsHere(resolvedSeedId, (int)tile.X, (int)tile.Y, isGardenPot: false, out _))
                    {
                        continue;
                    }

                    Crop? newCrop;
                    try { newCrop = new Crop(resolvedSeedId, (int)tile.X, (int)tile.Y, terrLoc); }
                    catch (Exception ex)
                    {
                        ModEntry.ModMonitor?.Log($"[GrownChildren][OffscreenSim] Could not create crop '{resolvedSeedId}' at {tile} in '{terrLoc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
                        continue;
                    }

                    if (!GrownChildMiniFarmService.TryConsumeOwnedSeed(profile, seedId))
                        break;

                    if (existingDirt?.crop != null && existingDirt.crop.dead.Value)
                        existingDirt.destroyCrop(showAnimation: false);
                    else if (hadGrass)
                        terrLoc.terrainFeatures.Remove(tile);

                    bool newlyTilled = existingDirt == null;
                    HoeDirt dirt = existingDirt ?? new HoeDirt(terrLoc.IsRainingHere() ? HoeDirt.watered : HoeDirt.dry, terrLoc);
                    dirt.Location = terrLoc;
                    dirt.Tile = tile;
                    dirt.modData[GrownChildMiniFarmService.MiniFarmOwnerModDataKey] = profile.ChildNpcId;
                    // v9.3.13 Real owned Speed-Gro into the soil before the seed (vanilla applySpeedIncreases uses it below)
                    if (GrownChildMiniFarmService.TryApplyOwnedSpeedGro(profile, dirt, resolvedSeedId, longHorizon))
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    GrownChildHarvestMath.TagChildCrop(newCrop, profile.ChildNpcId);
                    dirt.crop = newCrop;
                    if (planFarmer != null)
                    {
                        try { dirt.applySpeedIncreases(planFarmer); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][OffscreenSim] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                    }
                    if (newlyTilled)
                    {
                        terrLoc.terrainFeatures[tile] = dirt;
                        try { dirt.updateNeighbors(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][OffscreenSim] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                    }

                    result.CropsPlanted++;
                }
            }
        }
    }

    private static bool IsOffscreenFishingCadenceTick(int timeOfDay)
    {
        int totalMinutes = (timeOfDay / 100) * 60 + (timeOfDay % 100);
        return totalMinutes % 40 == 0;
    }

    private static GameLocation? ResolveOffscreenFishingLocation(GrownChildProfile profile, GameLocation terrLoc)
    {
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var npcLoc = npc?.currentLocation;
        if (npcLoc != null && HasAnyOnlineFarmerInLocation(npcLoc))
            return null;

        if (profile.IsFisher)
        {
            if (npcLoc != null
                && GrownChildFisherService.IsFishingMapForProfile(npcLoc, profile)
                && !HasAnyOnlineFarmerInLocation(npcLoc))
            {
                return npcLoc;
            }
            if (GrownChildFisherService.IsFishingMapForProfile(terrLoc, profile)
                && !HasAnyOnlineFarmerInLocation(terrLoc))
            {
                return terrLoc;
            }
            // v9.1.1 (Q06) Isolated territory without water and without a route to the valley: backup catch at the
            // Beach (explained in the Hub guide) instead of a career that silently earns 0g.
            return GrownChildFisherService.ResolveBackupFishingLocation(profile, terrLoc);
        }

        if (GrownChildFisherService.IsFishingMapForProfile(terrLoc, profile)
            || GrownChildFisherService.LocationHasFishableWater(terrLoc))
        {
            return terrLoc;
        }

        return null;
    }

    private static void TrySimulateOneFishCatch(
        GrownChildProfile profile,
        GameLocation fishLoc,
        Farmer? owner,
        OffscreenSimTickResult result)
    {
        if (GrownChildFisherService.Instance.HasReachedDailyFishCap(profile))
            return;

        profile.FishBasketIds ??= new List<string>();
        if (profile.FishBasketIds.Count >= GrownChildFisherService.MaxFishBasket)
            return;

        var (qid, quality, fishName) = GrownChildFisherService.ResolveRealisticCaughtFish(
            fishLoc,
            Game1.IsRainingHere(fishLoc),
            profile.FishingRodTier,
            profile.GrowthStage);

        if (string.IsNullOrWhiteSpace(qid))
            return;

        profile.TotalFishCaught++;
        GrownChildFisherService.Instance.RecordFishCaughtToday(profile.ChildNpcId);
        result.FishCaught++;

        // Respect every-3-day fresh fish gift letter for Mom/Dad even in 60 FPS offscreen mode
        if (owner != null
            && DynamicMailService.Instance != null
            && (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3)
        {
            profile.LastHarvestGiftTotalDay = Game1.Date.TotalDays;
            string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            var tokens = new { fishName, parentTitle, childName = profile.DisplayName };
            string title = I18n.Get("grown_child.fisher.gift_letter.title", tokens);
            string body = I18n.Get($"grown_child.fisher.gift_letter.{g}", tokens);
            DynamicMailService.Instance.QueueLetter(
                profile.ChildNpcId, title, body,
                itemQualifiedId: qid,
                targetPlayerId: owner.UniqueMultiplayerID,
                syncService: ModEntry.MultiplayerSync,
                itemQuality: quality);
            return;
        }

        profile.FishBasketIds.Add($"{qid}|{quality}");
    }

    private static bool IsChildInTerritoryOrOwnedInteriors(GrownChildProfile profile, GameLocation terrLoc, GameLocation? npcLoc)
    {
        if (npcLoc == null)
            return true;
        if (ReferenceEquals(npcLoc, terrLoc))
            return true;

        string locName = npcLoc.NameOrUniqueName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(locName))
            return false;

        if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            && string.Equals(locName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName)
            && string.Equals(locName, profile.AssignedCoopIndoorsName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName)
            && string.Equals(locName, profile.AssignedBarnIndoorsName, StringComparison.OrdinalIgnoreCase))
            return true;

        var ownedIds = profile.Territory?.OwnedEstateBuildingIds;
        if (ownedIds != null)
        {
            for (int i = 0; i < ownedIds.Count; i++)
            {
                if (string.Equals(locName, ownedIds[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    private static void RunIndoorPotFarmingBatch(
        GrownChildProfile profile,
        GameLocation cottageLoc,
        GameLocation terrLoc,
        Farmer? owner,
        OffscreenSimTickResult result)
    {
        GrownChildMiniFarmService.EnsureIndoorGardenPots(cottageLoc, profile);
        var pots = GrownChildMiniFarmService.GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);
        if (pots.Count == 0)
            return;

        // Water dry indoor pots
        for (int i = 0; i < pots.Count && result.CropsWatered < MaxWaterPerBatch; i++)
        {
            var pot = pots[i].Pot;
            var hd = pot.hoeDirt.Value;
            if (hd?.crop != null && !hd.crop.dead.Value && hd.state.Value == HoeDirt.dry)
            {
                hd.state.Value = HoeDirt.watered;
                pot.showNextIndex.Value = true;
                result.CropsWatered++;
            }
        }

        // Harvest ready indoor pots
        // v9.3.11: only pot crops the child planted, vanilla quality / stack, D4 economy gate
        var potHarvestIds = new List<string>(MaxHarvestPerBatch * 2);
        int potsHarvested = 0;
        for (int i = 0; i < pots.Count && potsHarvested < MaxHarvestPerBatch; i++)
        {
            var hd = pots[i].Pot.hoeDirt.Value;
            if (hd == null || !GrownChildMiniFarmService.IsChildHarvestableCrop(hd, profile.ChildNpcId))
                continue;
            var entries = GrownChildMiniFarmService.HarvestChildCropVanilla(hd, pots[i].Tile, profile, forceRemove: false, showAnimation: false);
            if (entries.Count == 0)
                continue;
            potsHarvested++;
            potHarvestIds.AddRange(entries);
        }

        if (potHarvestIds.Count > 0)
        {
            if (owner != null && (Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) >= 3)
            {
                string giftQid = potHarvestIds[0];
                potHarvestIds.RemoveAt(0);
                profile.LastHarvestGiftTotalDay = Game1.Date.TotalDays;
                GrownChildMiniFarmService.QueueHarvestShareLetter(profile, owner, giftQid);
                result.CropsHarvested++;
            }
            // v9.3.6 Real workshop supply: keep real harvested pot produce in BackpackItems for own crop artisan machines before selling overflow
            for (int hi = potHarvestIds.Count - 1; hi >= 0; hi--)
            {
                if (GrownChildEstateBuilderService.TryDivertRealCropToBackpackForWorkshop(profile, potHarvestIds[hi]))
                {
                    potHarvestIds.RemoveAt(hi);
                    profile.TotalCropsHarvested++;
                    result.CropsHarvested++;
                }
            }

            if (potHarvestIds.Count > 0)
            {
                int gold = GrownChildEconomyService.Instance.RecordBatchHarvestSale(
                    terrLoc, null, profile, owner, potHarvestIds, ModEntry.CurrentTick, forceBubble: false);
                result.CropsHarvested += potHarvestIds.Count;
                result.GoldEarned += gold;
            }
        }

        // Plant empty indoor pots if maturable seeds exist
        if (GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile))
        {
            var planFarmer = owner ?? Game1.MasterPlayer ?? Game1.player;
            for (int i = 0; i < pots.Count && result.CropsPlanted < MaxPlantPerBatch; i++)
            {
                var pot = pots[i].Pot;
                var hd = pot.hoeDirt.Value;
                if (hd == null) continue;
                if (hd.crop != null && hd.crop.dead.Value)
                    hd.destroyCrop(showAnimation: false);
                if (hd.crop != null)
                    continue;
                if (!GrownChildMiniFarmService.TryPeekOwnedSeasonalSeed(profile, isIndoorPot: true, out string seedId, terrLoc))
                    break;
                string resolved = GrownChildMiniFarmService.UnqualifySeedId(Crop.ResolveSeedId(seedId, cottageLoc));
                if (!Crop.TryGetData(resolved, out _))
                    continue;
                Crop? newCrop;
                try { newCrop = new Crop(resolved, (int)pots[i].Tile.X, (int)pots[i].Tile.Y, cottageLoc); }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][OffscreenSim] Could not create indoor pot crop '{resolved}' at {pots[i].Tile} in '{cottageLoc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
                    continue;
                }
                if (!GrownChildMiniFarmService.TryConsumeOwnedSeed(profile, seedId))
                    break;
                hd.Location = cottageLoc;
                hd.Tile = pots[i].Tile;
                // v9.3.13 Real owned Speed-Gro into the pot soil before the seed (vanilla applySpeedIncreases uses it below)
                if (GrownChildMiniFarmService.TryApplyOwnedSpeedGro(profile, hd, resolved, longHorizon: true))
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                GrownChildHarvestMath.TagChildCrop(newCrop, profile.ChildNpcId);
                hd.crop = newCrop;
                hd.state.Value = HoeDirt.watered;
                pot.showNextIndex.Value = true;
                if (planFarmer != null)
                {
                    try { hd.applySpeedIncreases(planFarmer); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][OffscreenSim] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                }
                result.CropsPlanted++;
            }
        }
    }

    private static void RunArtisanBatch(
        GrownChildProfile profile,
        GameLocation terrLoc,
        Farmer? owner,
        OffscreenSimTickResult result)
    {
        int remainingHarvest = MaxArtisanPerBatch;
        int remainingReload = MaxArtisanPerBatch;
        ProcessArtisanInLocation(terrLoc, profile, owner, ref remainingHarvest, ref remainingReload, result);

        var ownedBuildings = profile.Territory?.OwnedEstateBuildingIds;
        if ((remainingHarvest > 0 || remainingReload > 0) && ownedBuildings != null && ownedBuildings.Count > 0)
        {
            for (int i = 0; i < ownedBuildings.Count && (remainingHarvest > 0 || remainingReload > 0); i++)
            {
                var interior = Game1.getLocationFromName(ownedBuildings[i]);
                if (interior != null && !ReferenceEquals(interior, terrLoc))
                    ProcessArtisanInLocation(interior, profile, owner, ref remainingHarvest, ref remainingReload, result);
            }
        }
    }

    private static void ProcessArtisanInLocation(
        GameLocation loc,
        GrownChildProfile profile,
        Farmer? owner,
        ref int remainingHarvest,
        ref int remainingReload,
        OffscreenSimTickResult result)
    {
        if (loc.objects == null || loc.objects.Length == 0 || (remainingHarvest <= 0 && remainingReload <= 0))
            return;

        foreach (var kv in loc.objects.Pairs)
        {
            if (remainingHarvest <= 0 && remainingReload <= 0)
                break;

            var obj = kv.Value;
            if (!GrownChildTerritoryHelper.IsChildOwnedMachine(obj, profile.ChildNpcId))
                continue;

            if (remainingHarvest > 0 && obj.readyForHarvest.Value && obj.heldObject.Value != null)
            {
                if (GrownChildTerritoryWorkDirector.TryHarvestArtisanMachine(
                    loc, kv.Key, obj, profile, null, owner, ModEntry.CurrentTick,
                    playVisualAndAudio: false, out int gold))
                {
                    remainingHarvest--;
                    result.ArtisanHarvested++;
                    result.GoldEarned += gold;

                    if (remainingReload > 0
                        && GrownChildEstateBuilderService.TryReloadIdleOwnedArtisanMachine(loc, obj, profile))
                    {
                        remainingReload--;
                        result.ArtisanReloaded++;
                    }
                }
            }
            else if (remainingReload > 0
                && GrownChildEstateBuilderService.CanReloadOwnedArtisanMachine(loc, obj, profile))
            {
                if (GrownChildEstateBuilderService.TryReloadIdleOwnedArtisanMachine(loc, obj, profile))
                {
                    remainingReload--;
                    result.ArtisanReloaded++;
                }
            }
        }

        // v9.2.2 Clean zone migration: displaced outdoor machines left empty (just collected above, or idle) move into
        // the new artisan zones AFTER the scan (never mutating loc.objects while enumerating). Interiors are skipped.
        result.MachinesRelocated += GrownChildEstateBuilderService.RelocateIdleDisplacedArtisanMachines(profile, loc, MaxArtisanPerBatch);
    }

    private static void RunFishPondBatch(
        GrownChildProfile profile,
        GameLocation terrLoc,
        Farmer? owner,
        OffscreenSimTickResult result)
    {
        HarvestOwnedPondsIn(terrLoc);

        // v9.1.1 (Q03) The child's own ponds left on another buildable map (e.g. the Farm after moving to a territory
        // without buildings) are still tended in the batch, but never under the eyes of a player standing on that map.
        var buildable = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        for (int li = 0; li < buildable.Count; li++)
        {
            var loc = buildable[li];
            if (loc == null || ReferenceEquals(loc, terrLoc) || GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc))
                continue;
            HarvestOwnedPondsIn(loc);
        }

        void HarvestOwnedPondsIn(GameLocation loc)
        {
            if (loc.buildings == null || loc.buildings.Count == 0)
                return;
            for (int i = 0; i < loc.buildings.Count; i++)
            {
                if (loc.buildings[i] is not FishPond pond)
                    continue;
                if (!GrownChildEstateBuilderService.IsOwnedEstateBuilding(pond, profile.ChildNpcId))
                    continue;
                if (pond.daysOfConstructionLeft.Value > 0 || pond.output.Value == null)
                    continue;

                if (GrownChildEstateBuilderService.TryHarvestOwnedFishPond(
                    pond, loc, profile, null, owner, ModEntry.CurrentTick,
                    playVisualAndAudio: false, out int gold))
                {
                    result.FishPondsHarvested++;
                    result.GoldEarned += gold;
                }
            }
        }
    }
}
