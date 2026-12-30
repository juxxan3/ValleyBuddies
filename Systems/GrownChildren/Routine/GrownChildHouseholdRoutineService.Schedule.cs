using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren.Storefront;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildHouseholdRoutineService
{
    private const int CommuterHomeFromValleyTime = 1530;

    /// <summary>
    /// Resolves the exact structured destination for a grown child at the specified timeOfDay.
    /// </summary>
    public ChildScheduledStop ResolveScheduledStop(GrownChildProfile profile, int timeOfDay)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        var farm = Game1.getFarm();
        bool isRaining = farm != null ? Game1.IsRainingHere(farm) : (Game1.isRaining || Game1.isLightning);
        bool isWinter = string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);
        bool isFestivalDay = Utility.isFestivalDay(Game1.dayOfMonth, Game1.season);

        var ownerHouse = owner != null ? Utility.getHomeOfFarmer(owner) : Game1.getLocationFromName("FarmHouse") as FarmHouse;
        Point parentPorchStand = GetSafeFarmHouseFrontGroundTile(farm, owner, null, profile.SlotIndex);
        int siblingOffsetX = profile.SlotIndex == 0 ? 0 : (profile.SlotIndex % 2 == 1 ? 2 : -2) * ((profile.SlotIndex + 1) / 2);

        // ── INDEPENDENT COTTAGE ROUTINE (Stage 2 / 3 / 4) ──
        if (profile.IsIndependent && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            return ResolveIndependentStop(profile, timeOfDay, owner, farm, isRaining, isWinter, isFestivalDay, ownerHouse, parentPorchStand, siblingOffsetX);
        }

        // ── YEAR-1 HOME ROUTINE (v8.6.0: Breakfast with Mom -> 09:00 Chores -> TV/Town, ZERO Idleness!) ──
        string homeMap = string.IsNullOrWhiteSpace(profile.HomeLocationName)
            ? (ownerHouse?.NameOrUniqueName ?? "FarmHouse")
            : profile.HomeLocationName;
        if (string.Equals(homeMap, GrownChildBuildingCatalogService.ChildCottageBuildingId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(homeMap, GrownChildBuildingCatalogService.BigChildCottageBuildingId, StringComparison.OrdinalIgnoreCase))
        {
            homeMap = ownerHouse?.NameOrUniqueName ?? "FarmHouse";
        }

        var homeLoc = Game1.getLocationFromName(homeMap) ?? ownerHouse;
        Point safeHome = homeLoc != null
            ? GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(homeLoc, profile.SlotIndex)
            : new Point(Math.Max(2, profile.OriginalChildTileX), Math.Max(4, profile.OriginalChildTileY));

        if (timeOfDay >= 2130)
            return new ChildScheduledStop(homeMap, safeHome, 2, "bedtime", 2130);

        // 06:00-08:50: Breakfast with Mom/Dad & lively morning inside FarmHouse/Cabin
        if (timeOfDay < 900)
            return new ChildScheduledStop(homeMap, safeHome, 2, "home_morning", 600);

        bool hasOutdoorAnimals = farm?.animals != null && farm.animals.Count() > 0;

        // 09:00-14:30: Stay on Farm caring for parent's crops & animals (NEVER flee north to Backwoods!)
        if (timeOfDay < 1430)
        {
            if ((!isRaining && !isWinter) || hasOutdoorAnimals)
            {
                return new ChildScheduledStop("Farm", parentPorchStand, 2, "year1_parent_chores", 900);
            }
            Point tvSpot = FindTvWatchTile(homeLoc, safeHome);
            return new ChildScheduledStop(homeMap, tvSpot, 0, "home_rainy_tv", 900);
        }

        // 14:30-17:00: Walk back inside FarmHouse/Cabin through the front door to rest, watch TV & stroll indoors
        if (timeOfDay < 1700)
        {
            Point afternoonSpot = FindTvWatchTile(homeLoc, safeHome);
            return new ChildScheduledStop(homeMap, afternoonSpot, afternoonSpot != safeHome ? 0 : 2, "home_afternoon_tv", 1430);
        }

        // 17:00-21:30: Family evening inside FarmHouse/Cabin -> 21:30 bedtime
        Point eveningSpot = FindTvWatchTile(homeLoc, safeHome);
        return new ChildScheduledStop(homeMap, eveningSpot, eveningSpot != safeHome ? 0 : 2, "home_evening", 1700);
    }

    private ChildScheduledStop ResolveIndependentStop(GrownChildProfile profile, int timeOfDay, Farmer? owner, Farm? farm, bool isRaining, bool isWinter, bool isFestivalDay, FarmHouse? ownerHouse, Point parentPorchStand, int siblingOffsetX)
    {
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string terrMap = !string.IsNullOrWhiteSpace(terrLoc?.NameOrUniqueName)
            ? terrLoc.NameOrUniqueName
            : profile.EffectiveTerritoryLocationName;
        bool isExternalTerritory = !StaticValleyMapGraph.ContainsKey(terrMap);
        bool isAllSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc);
        bool terrRaining = terrLoc != null ? Game1.IsRainingHere(terrLoc) : isRaining;

        string cottage = profile.AssignedCottageIndoorsName;
        var cottageLoc = Game1.getLocationFromName(cottage);
        Point safeIndoor = cottageLoc != null
            ? GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex)
            : new Point(6 + (profile.SlotIndex % 2), 7);

        // v9.4.1 "porch" is always a spot of the land the child works on: its own door only when the home stands there
        bool homeOnTerritory = GrownChildTerritoryHelper.IsHomeExteriorOnTerritory(profile);
        Point porch = homeOnTerritory
            ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
            : GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        if (porch == Point.Zero && !homeOnTerritory)
            porch = GrownChildTerritoryHelper.ResolveReachabilitySeedTile(terrLoc, profile);
        if (porch == Point.Zero)
            porch = new Point(Math.Max(4, profile.AssignedCottageTileX + 2), Math.Max(6, profile.AssignedCottageTileY + 3));

        if (timeOfDay >= 2130)
            return new ChildScheduledStop(cottage, safeIndoor, 2, "bedtime", 2130);

        // v8.4.0 External territories (IslandWest, Grampleton Fields, Frontier, Summit Farm, East Scarp, etc.):
        // When connected via DynamicWarpGraph (including the Ginger Island boat bridge), the child works in their
        // territory while still walking/sailing to the valley for Robin errands, seed runs, and sunny weekend visits.
        // Disconnected modded maps safely stay inside their own territory & home with 0 impossible journeys.
        if (isExternalTerritory)
        {
            return ResolveExternalTerritoryStop(profile, timeOfDay, owner, isRaining, isWinter, isFestivalDay, siblingOffsetX, terrLoc, terrMap, isAllSeason, terrRaining, cottage, safeIndoor, homeOnTerritory, porch);
        }

        // v8.9.4 Highest daytime priority for Independent children: depart at 08:00 AM walking map-by-map to Robin's Carpenter Shop (ScienceHouse)
        // Respects real vanilla Robin hours (CLOSED Tue & festivals; Fri 09:00-16:00; other open days 09:00-17:00).
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) && IsRobinDispatchWindowNow(timeOfDay))
        {
            return new ChildScheduledStop("ScienceHouse", new Point(8, 20), 0, "robin_errand", 800);
        }

        // Second highest priority: newly built empty Coop/Barn starter animal purchase at Marnie's Ranch (Wed-Sun 09:00-16:00; CLOSED Mon/Tue!)
        if (string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out _)
            && (IsMarnieDispatchWindowNow(timeOfDay)
                || (IsMarnieOpenNow(timeOfDay)
                    && string.Equals(Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false)?.currentLocation?.NameOrUniqueName, "AnimalShop", StringComparison.OrdinalIgnoreCase))))
        {
            return new ChildScheduledStop("AnimalShop", new Point(12, 16), 0, "shopping_marnie", 800);
        }

        // D-2: Brief physical Shed visit (08:00-09:00) when Act 3 artisan child has Shed machines needing work and a player is in territory
        if (!isFestivalDay
            && profile.IsExpansionActive
            && timeOfDay >= 800 && timeOfDay < 900
            && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && GrownChildTerritoryHelper.CanPerformArtisan(profile)
            && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(terrLoc)
            && GrownChildEstateBuilderService.TryGetShedInteriorNeedingArtisanWork(profile, out string shedIndoors))
        {
            var shedLoc = Game1.getLocationFromName(shedIndoors);
            Point shedSpot = shedLoc != null
                ? GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(shedLoc, profile.SlotIndex)
                : new Point(5, 6);
            return new ChildScheduledStop(shedIndoors, shedSpot, 2, "minifarm_morning", 800);
        }

        // A-1: Morning Indoor Garden Pot window (07:00-09:30) in ANY season when territory requires IndoorPots and pots have work
        if (timeOfDay >= 700 && timeOfDay < 930
            && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && GrownChildMiniFarmService.ShouldUseIndoorPots(terrLoc, profile)
            && GrownChildMiniFarmService.HasPendingIndoorPotWork(cottageLoc, profile))
        {
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_morning", 700);
        }

        // v13.0.0 In the afternoon they are behind the counter of their shop
        if (ShopHouse.CounterStop(profile, timeOfDay) is { } counter)
            return counter;

        // v13.0.0 Before the night, the animals: the last ones come in and the doors are closed. Whoever is far away sets off earlier.
        bool hasShopToday = timeOfDay is >= 1700 and < 1930 && ShopHouse.OpensToday(profile);
        if ((hasShopToday || timeOfDay is >= 1730 and < 2030 || timeOfDay >= 1700 && IsAwayFrom(terrMap, profile)) && GrownChildRanchService.Instance.NeedsEveningRound(profile))
        {
            Point ranch = GrownChildRanchService.GetRanchAnchorTile(profile);
            return new ChildScheduledStop(terrMap, ranch != Point.Zero ? ranch : porch, 2, "ranch_morning", 1700);
        }
        // whoever lives from the sea looks after their garden first, if it needs them
        if (hasShopToday && (!profile.IsFisher || (profile.FishBasketIds?.Count ?? 0) == 0 && GrownChildMiniFarmService.GardenCalls(terrLoc, profile)))
            return ResolveAfterClosing(profile, timeOfDay, terrLoc, terrMap, porch, cottage, safeIndoor, siblingOffsetX, staysIn: isWinter || terrRaining);

        // v9.0.0 New-zone morning shift (06:30-13:00): clear the territory before seed runs, forage, walks or expeditions
        if (TryResolveNewZoneWorkStop(profile, terrLoc, terrMap, porch, timeOfDay, isFestivalDay, out var zoneWork))
            return zoneWork;

        bool canReachMainFarm = string.Equals(terrMap, "Farm", StringComparison.OrdinalIgnoreCase)
            || CanReachValleyFromLocation(terrMap);

        // ── INDEPENDENT FISHER SCHEDULE (v8.3.0: fishes in Rain & Winter too, visits Willy Mon/Thu, returns to territory Bin!) ──
        if (profile.IsFisher)
        {
            return ResolveIndependentFisherStop(profile, timeOfDay, owner, farm, isWinter, isFestivalDay, parentPorchStand, siblingOffsetX, terrLoc, terrMap, terrRaining, cottage, safeIndoor, porch, canReachMainFarm);
        }

        // v8.9.4 Exit cottage at 06:30 so Farmer/Rancher can do quick morning work (06:30-08:00) before departing at 08:00 AM!
        int morningExitTime = 630;
        if (timeOfDay < morningExitTime)
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_morning", 600);

        // v9.0.0 Bootstrap Foraging (Farmer / Rancher / future careers): once the territory work is done
        // (water / harvest / plant) and no affordable seed run is due, forage the valley to earn the first goal.
        if (string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && !GrownChildCareerRegistry.Resolve(profile).HasPendingOutdoorWork(terrLoc, profile)
            && !GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
            && TryResolveBootstrapForageStop(profile, terrLoc, terrMap, porch, timeOfDay, isFestivalDay, canReachMainFarm,
                terrRaining, hasRancherMarnieErrand: true, out var careerBootstrap))
            return careerBootstrap;

        int dow = Game1.dayOfMonth % 7; // 1=Mon, 2=Tue, 3=Wed, 4=Thu, 5=Fri, 6=Sat, 0=Sun
        // v9.1.1 (Q02): a liquidated Rancher (no ranch left, career kept) follows the productive orchard routine
        // (minifarm_morning + seed runs) like a Farmer instead of the "ranch without buildings" branch.
        bool ranchRoutine = profile.IsRancher && !profile.IsLiquidatedRancher;
        bool hasCompletedRanchBuilding = ranchRoutine
            && ((GrownChildRanchService.FindOwnedCoop(profile) is { } ownCoop && ownCoop.daysOfConstructionLeft.Value <= 0)
                || (GrownChildRanchService.FindOwnedBarn(profile) is { } ownBarn && ownBarn.daysOfConstructionLeft.Value <= 0));

        // v8.9.4 Separate Winter (indoor pots + 08:00 AM departure for Winter pot seed trip!) from Rainy Spring/Summer/Fall
        if (isWinter && !isAllSeason)
        {
            if (!isFestivalDay
                && GrownChildTerritoryHelper.CanPerformFarming(profile)
                && timeOfDay >= 800 && timeOfDay <= 1330
                && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
                && !GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick))
            {
                string shopLocW = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
                Point shopTileW = string.Equals(shopLocW, "JojaMart", StringComparison.OrdinalIgnoreCase)
                    ? new Point(10, 23)
                    : new Point(6, 19);
                return new ChildScheduledStop(shopLocW, shopTileW, 0, "shopping_seeds", 800);
            }

            // Rancher without any completed Coop/Barn stays active in Winter: visits Marnie (Wed/Sat, strictly open days), gathers Wood/Stone & explores!
            if (ranchRoutine && !hasCompletedRanchBuilding && !isFestivalDay && !Game1.isLightning)
            {
                bool isMarnieOpenWinter = IsMarnieOpenToday() && (dow is 3 or 6);
                if (isMarnieOpenWinter && timeOfDay >= 800 && timeOfDay < 1200)
                    return new ChildScheduledStop("AnimalShop", new Point(12, 16), 0, "shopping_marnie", 800);
                if (GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                    profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: true,
                    out string rwMap, out Point rwTile, out int rwFace, out string rwTag, out int rwStart))
                {
                    return new ChildScheduledStop(rwMap, rwTile, rwFace, rwTag, isMarnieOpenWinter ? Math.Max(1200, rwStart) : rwStart);
                }
                if (timeOfDay >= 900 && timeOfDay < 1600)
                {
                    var (wMap, wTile, wFacing, wTag) = ResolveWinterOutingStop(profile, siblingOffsetX);
                    return new ChildScheduledStop(wMap, wTile, wFacing, wTag, 900);
                }
            }

            if (timeOfDay < 1030)
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_winter", morningExitTime);
            if (timeOfDay < 1130)
                return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 1030);
            if (!isFestivalDay && !Game1.isLightning
                && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                    profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: false,
                    out string winGMap, out Point winGTile, out int winGFace, out string winGTag, out int winGStart))
            {
                return new ChildScheduledStop(winGMap, winGTile, winGFace, winGTag, winGStart);
            }
            if (timeOfDay < 1230)
                return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 1030);
            if (!isFestivalDay && !Game1.isLightning && timeOfDay < 1600)
            {
                var (wMap, wTile, wFacing, wTag) = ResolveWinterOutingStop(profile, siblingOffsetX);
                return new ChildScheduledStop(wMap, wTile, wFacing, wTag, 1230);
            }
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1600);
        }

        if (terrRaining)
        {
            if (ranchRoutine)
            {
                // Act 3 Rancher with farming multitask can still run to Pierre/Joja for seeds on rainy days!
                if (!isFestivalDay
                    && timeOfDay >= 800 && timeOfDay < 1400
                    && GrownChildTerritoryHelper.CanPerformFarming(profile)
                    && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
                    && !GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick))
                {
                    string shopLocR = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
                    Point shopTileR = string.Equals(shopLocR, "JojaMart", StringComparison.OrdinalIgnoreCase)
                        ? new Point(10, 23)
                        : new Point(6, 19);
                    return new ChildScheduledStop(shopLocR, shopTileR, 0, "shopping_seeds", 800);
                }

                // Rancher without any completed Coop/Barn visits Marnie (open Wed-Sun), gathers Wood/Stone (non-storm), or explores Town on rainy days!
                if (!hasCompletedRanchBuilding && !isFestivalDay && !Game1.isLightning)
                {
                    bool marnieOpenRain = IsMarnieOpenToday();
                    if (marnieOpenRain && timeOfDay >= 830 && timeOfDay < 1230)
                        return new ChildScheduledStop("AnimalShop", new Point(12, 16), 0, "shopping_marnie", 830);
                    if (GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                        profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: true,
                        out string rrMap, out Point rrTile, out int rrFace, out string rrTag, out int rrStart))
                    {
                        return new ChildScheduledStop(rrMap, rrTile, rrFace, rrTag, marnieOpenRain ? Math.Max(1230, rrStart) : rrStart);
                    }
                    if (timeOfDay >= 1230 && timeOfDay < 1630)
                    {
                        var (rMap, rTile, rFacing, rTag) = ResolveWinterOutingStop(profile, siblingOffsetX);
                        return new ChildScheduledStop(rMap, rTile, rFacing, rTag, 1230);
                    }
                    if (timeOfDay < 830)
                        return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_rain", morningExitTime);
                    return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1630);
                }

                if (timeOfDay < 1030)
                    return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_rain", morningExitTime);
                if (timeOfDay < 1330 && !Game1.isLightning)
                    return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 1030);
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1330);
            }

            // Rainy Spring/Summer/Fall Farmer: quick morning garden work (06:30-08:00), depart at 08:00 AM for seeds (arriving ~09:00 AM), then garden until 14:00!
            bool rainNeedsSeeds = !isFestivalDay && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile);
            bool rainReadyLeave = GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick);
            bool rainShopDay = !isFestivalDay && (dow == 1 || dow == 4 || Game1.dayOfMonth == 1) && !rainReadyLeave;

            if ((rainShopDay && timeOfDay >= 800 && timeOfDay < 1330)
                || (rainNeedsSeeds && !rainReadyLeave && timeOfDay >= 800 && timeOfDay < 1400))
            {
                string shopLoc = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
                Point shopTile = string.Equals(shopLoc, "JojaMart", StringComparison.OrdinalIgnoreCase)
                    ? new Point(10, 23)
                    : new Point(6, 19);
                return new ChildScheduledStop(shopLoc, shopTile, 0, "shopping_seeds", 800);
            }

            if ((timeOfDay < 1130 && !Game1.isLightning) || (timeOfDay < 1600 && terrLoc != null && GrownChildMiniFarmService.HasPendingOutdoorGardenWork(terrLoc, profile)))
            {
                Point gardenAnchorRain = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile);
                return new ChildScheduledStop(terrMap, gardenAnchorRain != Point.Zero ? gardenAnchorRain : porch, 2, "minifarm_rain", 630);
            }

            if (!isFestivalDay && !Game1.isLightning
                && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                    profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: false,
                    out string rainGMap, out Point rainGTile, out int rainGFace, out string rainGTag, out int rainGStart))
            {
                return new ChildScheduledStop(rainGMap, rainGTile, rainGFace, rainGTag, rainGStart);
            }

            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_rain_evening", 1600);
        }

        // Sunny non-winter independent day (v8.9.4: 06:30-08:00 morning work -> 08:00 AM departure to reach shop at 09:00 AM -> 10:30-16:00 mini-farm work!)
        // v8.9.9: If a Farmer still has dry owned crops in territory between 08:00 and 08:30 (and no Robin errand), finish watering first!
        bool morningWaterHold = GrownChildTerritoryHelper.CanPerformFarming(profile)
            && timeOfDay >= 800 && timeOfDay < 830
            && terrLoc != null
            && GrownChildMiniFarmService.HasUnwateredOwnedCrops(terrLoc, profile);

        if (timeOfDay < 800 || morningWaterHold)
        {
            if (ranchRoutine)
            {
                if (!hasCompletedRanchBuilding)
                    return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 630);
                Point ranchAnchor = GrownChildRanchService.GetRanchAnchorTile(profile);
                return new ChildScheduledStop(terrMap, ranchAnchor != Point.Zero ? ranchAnchor : porch, 2, "ranch_morning", 630);
            }
            Point gardenAnchorMorning = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile);
            return new ChildScheduledStop(terrMap, gardenAnchorMorning != Point.Zero ? gardenAnchorMorning : porch, 2, "minifarm_morning", 630);
        }

        bool isHelpDay = canReachMainFarm
            && ShopWeek.HelpsParents(profile)
            && (ModEntry.Config?.EnableIndependentChildFarmHelp != false)
            && !GrownChildMiniFarmService.Instance.IsHelpOver(profile.ChildNpcId);

        return ResolveIndependentStopByCareer(profile, timeOfDay, owner, farm, isFestivalDay, parentPorchStand, siblingOffsetX,
            terrLoc, terrMap, cottage, safeIndoor, porch, dow, ranchRoutine, hasCompletedRanchBuilding, isHelpDay);
    }

    /// <summary>v13.0.0 Whoever closes their shop at five sees to the garden first, if it needs anything, and then goes for a walk before supper.</summary>
    private ChildScheduledStop ResolveAfterClosing(
        GrownChildProfile profile, int timeOfDay, GameLocation? terrLoc, string terrMap, Point porch, string cottage, Point safeIndoor, int siblingOffsetX, bool staysIn)
    {
        if (timeOfDay < 1900 && GrownChildMiniFarmService.GardenCalls(terrLoc, profile))
        {
            Point garden = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile);
            return new ChildScheduledStop(terrMap, garden != Point.Zero ? garden : porch, 2, "minifarm_afternoon", 1700);
        }
        if (staysIn)
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1700);
        // whoever is still on the farm at six because the animals or the garden needed them does not set off for a walk that late
        if (timeOfDay >= 1800 && !IsAwayFrom(terrMap, profile))
            return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 1800);
        var (map, tile, facing, tag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: true, siblingOffsetX);
        return new ChildScheduledStop(map, tile, facing, tag, 1700);
    }

    /// <summary>Second half of <see cref="ResolveIndependentStop"/>: the day of each career, hour by hour.</summary>
    private ChildScheduledStop ResolveIndependentStopByCareer(
        GrownChildProfile profile, int timeOfDay, Farmer? owner, Farm? farm, bool isFestivalDay, Point parentPorchStand, int siblingOffsetX,
        GameLocation? terrLoc, string terrMap, string cottage, Point safeIndoor, Point porch, int dow, bool ranchRoutine,
        bool hasCompletedRanchBuilding, bool isHelpDay)
    {
        if (ranchRoutine)
        {
            // Marnie's Ranch (AnimalShop) is closed Mondays & Tuesdays; visit Wed/Sat (dow 3/6) when open and non-festival.
            // v9.1.1 (Q02): with completed buildings, only visit when Marnie can actually serve a real Coop/Barn
            // (no empty visits); the pre-Coop paid errand (120-220g) keeps its own Wed/Sat window.
            bool hasMarnieRanchTarget = !hasCompletedRanchBuilding
                || GrownChildRanchService.TryResolveOwnedRanchBuildingForMarnie(profile, "Coop", out _, out _)
                || GrownChildRanchService.TryResolveOwnedRanchBuildingForMarnie(profile, "Barn", out _, out _);
            bool isMarnieDay = hasMarnieRanchTarget && IsMarnieOpenToday() && (dow == 3 || dow == 6);
            if (isMarnieDay && timeOfDay >= 800 && timeOfDay < 1200)
                return new ChildScheduledStop("AnimalShop", new Point(12, 16), 0, "shopping_marnie", 800);

            // Rancher without any completed Coop/Barn: prioritize gathering Wood (Forest) / Stone (Quarry/Mountain) for their first Coop, then forage/explore!
            if (!hasCompletedRanchBuilding)
            {
                if (!isFestivalDay && !Game1.isLightning && timeOfDay < 900
                    && GrownChildResourceGatheringService.TryGetMaterialNeedForChild(profile, out _, out _, out _, out _))
                {
                    return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 800);
                }
                if (!isFestivalDay && !Game1.isLightning
                    && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                        profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: true,
                        out string r0Map, out Point r0Tile, out int r0Face, out string r0Tag, out int r0Start))
                {
                    return new ChildScheduledStop(r0Map, r0Tile, r0Face, r0Tag, isMarnieDay ? Math.Max(1200, r0Start) : r0Start);
                }
                if (isHelpDay && timeOfDay >= 1100 && timeOfDay < 1330)
                    return new ChildScheduledStop("Farm", parentPorchStand, 2, "farm_help", 1100);
                if (!isFestivalDay && timeOfDay < 1330)
                {
                    var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: false, siblingOffsetX);
                    return new ChildScheduledStop(outMap, outTile, outFacing, outTag, isMarnieDay ? 1200 : 800);
                }
                if (!isFestivalDay && timeOfDay < 1700)
                {
                    var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: true, siblingOffsetX);
                    return new ChildScheduledStop(outMap, outTile, outFacing, outTag, 1330);
                }
                if (isFestivalDay && timeOfDay < 1700)
                    return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 800);
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1700);
            }

            if (timeOfDay < 930)
            {
                Point ranchAnchor = GrownChildRanchService.GetRanchAnchorTile(profile);
                return new ChildScheduledStop(terrMap, ranchAnchor != Point.Zero ? ranchAnchor : porch, 2, "ranch_morning", 800);
            }

            if (!isFestivalDay
                && !isMarnieDay
                && timeOfDay >= 930 && timeOfDay < 1430
                && profile.IsExpansionActive
                && GrownChildTerritoryHelper.CanPerformFarming(profile)
                && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
                && !GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick))
            {
                string shopLocR = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
                Point shopTileR = string.Equals(shopLocR, "JojaMart", StringComparison.OrdinalIgnoreCase)
                    ? new Point(10, 23)
                    : new Point(6, 19);
                return new ChildScheduledStop(shopLocR, shopTileR, 0, "shopping_seeds", 930);
            }

            if (isHelpDay && timeOfDay >= 1100 && timeOfDay < 1430)
                return new ChildScheduledStop("Farm", parentPorchStand, 2, "farm_help", 1100);

            int earlyDepartRanch = isMarnieDay ? 1200 : 1130;
            bool ranchBusyNow = GrownChildRanchService.Instance.HasActivePhysicalOrder(profile.ChildNpcId);
            if (timeOfDay < earlyDepartRanch || (timeOfDay < 1330 && ranchBusyNow) || (isFestivalDay && timeOfDay < 1730))
            {
                Point ranchAnchor = GrownChildRanchService.GetRanchAnchorTile(profile);
                return new ChildScheduledStop(terrMap, ranchAnchor != Point.Zero ? ranchAnchor : porch, 2, "ranch_morning", 1030);
            }

            // v9.3.11 (D3): Act 3 Rancher with fishing unlocked and water at home stays to fish live (11:30-14:30)
            if (GrownChildFisherService.IsSecondaryTerritoryFishingWindowOpen(profile, terrLoc, timeOfDay))
                return new ChildScheduledStop(terrMap, porch, 2, "fishing_spot", earlyDepartRanch);

            // Afternoon modular Wood/Stone gathering expedition (11:30-16:30) when saving materials for Barn or Act 3 builds
            if (!isFestivalDay && !Game1.isLightning
                && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                    profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: false,
                    out string rGatherMap, out Point rGatherTile, out int rGatherFace, out string rGatherTag, out int rGatherStart))
            {
                return new ChildScheduledStop(rGatherMap, rGatherTile, rGatherFace, rGatherTag, Math.Max(earlyDepartRanch, rGatherStart));
            }

            // v8.0.0 Two consecutive outdoor valley outings (11:30-14:30 -> 14:30-17:30)
            if (timeOfDay < 1430)
            {
                var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: false, siblingOffsetX);
                return new ChildScheduledStop(outMap, outTile, outFacing, outTag, earlyDepartRanch);
            }

            if (timeOfDay < 1730)
            {
                var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: true, siblingOffsetX);
                return new ChildScheduledStop(outMap, outTile, outFacing, outTag, 1430);
            }

            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1730);
        }

        // Independent Farmer: depart at 08:00 AM walking map-by-map to SeedShop/JojaMart
        // to arrive naturally right around 09:00 AM (waits outside door if arriving before 09:00 AM)!
        bool needsSeeds = !isFestivalDay && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile);
        bool readyToLeaveShop = GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick);
        bool isShopDay = !isFestivalDay && (dow == 1 || dow == 4 || Game1.dayOfMonth == 1) && !readyToLeaveShop;

        if ((isShopDay && timeOfDay >= 800 && timeOfDay < 1200)
            || (needsSeeds && !readyToLeaveShop && timeOfDay >= 800 && timeOfDay <= 1630))
        {
            string shopLoc = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
            Point shopTile = string.Equals(shopLoc, "JojaMart", StringComparison.OrdinalIgnoreCase)
                ? new Point(10, 23)
                : new Point(6, 19);
            return new ChildScheduledStop(shopLoc, shopTile, 0, "shopping_seeds", 800);
        }

        // 10:30-16:00: Return to territory to hoe, plant newly bought seeds, and water if pending work!
        if (timeOfDay < 1600 && terrLoc != null && GrownChildMiniFarmService.HasPendingOutdoorGardenWork(terrLoc, profile))
        {
            Point gardenAnchorAfternoon = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile);
            return new ChildScheduledStop(terrMap, gardenAnchorAfternoon != Point.Zero ? gardenAnchorAfternoon : porch, 2, "minifarm_afternoon", 1030);
        }

        if (isHelpDay && timeOfDay >= 1100 && timeOfDay < 1430)
        {
            return new ChildScheduledStop("Farm", parentPorchStand, 2, "farm_help", 1100);
        }

        // v8.0.0 Early valley departure once morning farm chores are done (11:30, or 12:00 on shop days)
        bool wasShopScheduleDay = !isFestivalDay && (dow == 1 || dow == 4 || Game1.dayOfMonth == 1);
        int earlyDepartFarmer = wasShopScheduleDay ? 1200 : 1130;
        if (timeOfDay < earlyDepartFarmer || (isFestivalDay && timeOfDay < 1730))
        {
            Point gardenAnchorMidday = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile);
            return new ChildScheduledStop(terrMap, gardenAnchorMidday != Point.Zero ? gardenAnchorMidday : porch, 2, "minifarm_morning", 1030);
        }

        // v9.3.11 (D3): Act 3 Farmer with fishing unlocked and water at home stays to fish live (11:30-14:30)
        if (GrownChildFisherService.IsSecondaryTerritoryFishingWindowOpen(profile, terrLoc, timeOfDay))
            return new ChildScheduledStop(terrMap, porch, 2, "fishing_spot", earlyDepartFarmer);

        // Afternoon modular Wood/Stone gathering expedition (11:30-16:30) when saving materials for Act 3 builds
        if (!isFestivalDay && !Game1.isLightning
            && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: false,
                out string farmerGatherMap, out Point farmerGatherTile, out int farmerGatherFace, out string farmerGatherTag, out int farmerGatherStart))
        {
            return new ChildScheduledStop(farmerGatherMap, farmerGatherTile, farmerGatherFace, farmerGatherTag, Math.Max(earlyDepartFarmer, farmerGatherStart));
        }

        // 11:30/12:00-14:30 (Leg 1) & 14:30-17:30 (Leg 2): Walk map-by-map across rich valley routes & forage!
        if (timeOfDay < 1430)
        {
            var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: false, siblingOffsetX);
            return new ChildScheduledStop(outMap, outTile, outFacing, outTag, earlyDepartFarmer);
        }

        if (timeOfDay < 1730)
        {
            var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: true, siblingOffsetX);
            return new ChildScheduledStop(outMap, outTile, outFacing, outTag, 1430);
        }

        // 17:30+: Begin walking home map-by-map to Farm & Cottage before dinner/bedtime
        return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1730);
    }

    private ChildScheduledStop ResolveExternalTerritoryStop(GrownChildProfile profile, int timeOfDay, Farmer? owner, bool isRaining, bool isWinter, bool isFestivalDay, int siblingOffsetX, GameLocation? terrLoc, string terrMap, bool isAllSeason, bool terrRaining, string cottage, Point safeIndoor, bool homeOnTerritory, Point porch)
    {
        bool canReachValley = CanReachValleyFromLocation(terrMap);

        if (timeOfDay < 630)
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_morning", 600);

        if (canReachValley && !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) && IsRobinDispatchWindowNow(timeOfDay))
        {
            return new ChildScheduledStop("ScienceHouse", new Point(8, 20), 0, "robin_errand", 800);
        }

        if (canReachValley
            && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out _)
            && (IsMarnieDispatchWindowNow(timeOfDay)
                || (IsMarnieOpenNow(timeOfDay)
                    && string.Equals(Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false)?.currentLocation?.NameOrUniqueName, "AnimalShop", StringComparison.OrdinalIgnoreCase))))
        {
            return new ChildScheduledStop("AnimalShop", new Point(12, 16), 0, "shopping_marnie", 800);
        }

        // v13.0.0 In the afternoon they are behind the counter of their shop
        if (ShopHouse.CounterStop(profile, timeOfDay) is { } counter)
            return counter;

        // v9.0.0 New-zone morning shift (06:30-13:00): clear the territory before any valley trip
        if (TryResolveNewZoneWorkStop(profile, terrLoc, terrMap, porch, timeOfDay, isFestivalDay, out var extZoneWork))
            return extZoneWork;

        // Connected seed-shopping run for Farmer / Act 3 farming multitask children (earlier 13:30 cutoff on IslandWest to beat shop closing)
        int extShopCutoff = string.Equals(terrMap, "IslandWest", StringComparison.OrdinalIgnoreCase) ? 1330 : 1530;
        if (canReachValley
            && !isFestivalDay
            && timeOfDay >= 830 && timeOfDay <= extShopCutoff
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
            && !GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick))
        {
            string shopLocName = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
            bool isJojaShop = string.Equals(shopLocName, "JojaMart", StringComparison.OrdinalIgnoreCase);
            Point shopTile = isJojaShop ? new Point(10, 23) : new Point(6, 19);
            return new ChildScheduledStop(shopLocName, shopTile, 0, "shopping_seeds", 830);
        }

        // Connected Willy FishShop rod-upgrade trip for external Fisher children (Mon/Thu morning when rod upgrade is affordable)
        int extDow = Game1.dayOfMonth % 7; // 1=Mon, 4=Thu, 6=Sat, 0=Sun
        int extFishShopCutoff = string.Equals(terrMap, "IslandWest", StringComparison.OrdinalIgnoreCase) ? 1130 : 1200;
        if (canReachValley
            && !isFestivalDay
            && profile.IsFisher
            && (extDow == 1 || extDow == 4)
            && timeOfDay >= 800 && timeOfDay <= extFishShopCutoff
            && GrownChildFisherService.CanAffordNextFishingRodUpgrade(profile))
        {
            return new ChildScheduledStop("FishShop", new Point(5, 7), 0, "willy_shop", 800);
        }

        // v9.0.0 Bootstrap Foraging for connected external territories (all careers): forage the valley once
        // the territory work is done and the Fisher's daily cap / basket is settled.
        bool extFisherFree = !profile.IsFisher
            || ((profile.FishBasketIds?.Count ?? 0) == 0
                && (timeOfDay >= 1430 || GrownChildFisherService.Instance.HasReachedDailyFishCap(profile)));
        if (extFisherFree
            && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && !GrownChildCareerRegistry.Resolve(profile).HasPendingOutdoorWork(terrLoc, profile)
            && TryResolveBootstrapForageStop(profile, terrLoc, terrMap, porch, timeOfDay, isFestivalDay, canReachValley,
                terrRaining, hasRancherMarnieErrand: false, out var extBootstrap))
            return extBootstrap;

        // Modular Forest/Quarry resource gathering for connected external territories (all professions)
        if (canReachValley
            && !isFestivalDay && !Game1.isLightning
            && !GrownChildCareerRegistry.Resolve(profile).HasPendingOutdoorWork(terrLoc, profile))
        {
            bool extEarlyRancher = profile.IsRancher && !profile.IsLiquidatedRancher && GrownChildRanchService.FindOwnedCoop(profile) == null;
            if (GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                profile, timeOfDay, siblingOffsetX, extEarlyRancher,
                out string gMap, out Point gTile, out int gFace, out string gTag, out int gStart))
            {
                return new ChildScheduledStop(gMap, gTile, gFace, gTag, gStart);
            }
        }

        // Sunny weekend afternoon family & town visit (Sat/Sun 15:00-18:30) when connected to the valley
        bool isWeekend = extDow == 6 || extDow == 0;
        if (canReachValley
            && isWeekend
            && !isFestivalDay && !isRaining && !terrRaining
            && timeOfDay >= 1500 && timeOfDay < 1830
            && !GrownChildCareerRegistry.Resolve(profile).HasPendingOutdoorWork(terrLoc, profile))
        {
            Point townSpot = profile.SlotIndex % 2 == 0 ? new Point(30, 67) : new Point(44, 72);
            return new ChildScheduledStop("Town", townSpot, 2, "town_weekend_visit", 1500);
        }

        // v9.4.1 A commuter who ends an afternoon errand in the valley goes straight home instead of crossing back to the
        // far territory for a few minutes. Anything still to be sold there comes first.
        if (!homeOnTerritory && canReachValley && timeOfDay >= CommuterHomeFromValleyTime
            && (profile.FishBasketIds?.Count ?? 0) == 0
            && (profile.HarvestBasketIds?.Count ?? 0) == 0
            && (profile.ForageBasketIds?.Count ?? 0) == 0)
        {
            string whereNow = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId)?.currentLocation?.NameOrUniqueName ?? terrMap;
            bool stillOnTerritory = string.Equals(whereNow, terrMap, StringComparison.OrdinalIgnoreCase)
                || profile.Territory?.OwnedEstateBuildingIds?.Contains(whereNow, StringComparer.OrdinalIgnoreCase) == true;
            if (!stillOnTerritory)
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", CommuterHomeFromValleyTime);
        }

        if (profile.IsFisher)
        {
            if (timeOfDay < 730)
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_morning", 600);
            if (timeOfDay < 1430 && !isFestivalDay && !Game1.isLightning
                && GrownChildTerritoryHelper.CanPerformFishing(profile)
                && !GrownChildFisherService.Instance.HasReachedDailyFishCap(profile))
            {
                var (fishMap, fishTile, fishFacing) = GrownChildFisherService.ResolveDailyFishingSpot(profile);
                if (string.Equals(fishMap, terrMap, StringComparison.OrdinalIgnoreCase) || canReachValley)
                    return new ChildScheduledStop(fishMap, fishTile, fishFacing, "fishing_spot", 730);
            }
            if (timeOfDay < 1730)
                return new ChildScheduledStop(terrMap, porch, 2, "fisher_bin_return", 1430);
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1730);
        }

        if (!isAllSeason && isWinter)
        {
            if (timeOfDay < 1030)
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_winter", 630);
            if (timeOfDay < 1530)
                return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 1030);
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1530);
        }

        // v9.1.1 (Q02): a liquidated Rancher tends the orchard like a Farmer (rain waters it, no idle porch day)
        if (terrRaining && profile.IsRancher && !profile.IsLiquidatedRancher)
        {
            if (timeOfDay < 1030)
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_rain", 630);
            if (timeOfDay < 1400)
                return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 1030);
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1400);
        }

        if (timeOfDay < 1730)
        {
            Point workAnchor = GrownChildCareerRegistry.Resolve(profile).GetWorkAnchorTile(terrLoc, profile);
            string tag = profile.IsRancher && !profile.IsLiquidatedRancher ? "ranch_morning" : "minifarm_morning";
            return new ChildScheduledStop(terrMap, workAnchor != Point.Zero ? workAnchor : porch, 2, tag, 630);
        }

        return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1730);
    }

    private ChildScheduledStop ResolveIndependentFisherStop(GrownChildProfile profile, int timeOfDay, Farmer? owner, Farm? farm, bool isWinter, bool isFestivalDay, Point parentPorchStand, int siblingOffsetX, GameLocation? terrLoc, string terrMap, bool terrRaining, string cottage, Point safeIndoor, Point porch, bool canReachMainFarm)
    {
        int dowFish = Game1.dayOfMonth % 7; // 1=Mon, 4=Thu
        bool isWillyDay = !isFestivalDay && (dowFish == 1 || dowFish == 4);
        bool isHelpDayFish = canReachMainFarm
            && ShopWeek.HelpsParents(profile)
            && (ModEntry.Config?.EnableIndependentChildFarmHelp != false)
            && !GrownChildMiniFarmService.Instance.IsHelpOver(profile.ChildNpcId);

        // v9.3.6 Brief morning Parent Farm watering help (06:30-09:00, INCLUDING festival mornings like Spring 24!)
        // for a Fisher living on Farm before starting their main fishing / porch routine.
        if (string.Equals(terrMap, "Farm", StringComparison.OrdinalIgnoreCase)
            && timeOfDay >= 630 && timeOfDay < 900
            && GrownChildMiniFarmService.HasPendingMorningParentFarmWatering(farm, profile, owner))
        {
            return new ChildScheduledStop("Farm", parentPorchStand, 2, "farm_help", 630);
        }

        int fisherMorningExit = isWillyDay ? 800 : 730;
        if (timeOfDay < fisherMorningExit)
            return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_morning", 600);

        if (isWillyDay && timeOfDay >= 800 && timeOfDay < 1030
            && !GrownChildFisherService.Instance.HasCompletedWillyVisitToday(profile.ChildNpcId))
            return new ChildScheduledStop("FishShop", new Point(5, 6), 0, "visiting_willy", 800);

        // v9.4.1 An Act 3 Fisher fishes until 14:30 and then works the land, so wood and stone for the next building never
        // came home. Two mornings a week (Monday, Thursday) go to the Forest / Quarry / Robin while something is missing.
        if (profile.IsExpansionActive && timeOfDay >= 900 && timeOfDay < 1430 && (Game1.dayOfMonth % 7) is 1 or 4
            && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: true,
                out string fmMap, out Point fmTile, out int fmFace, out string fmTag, out int fmStart))
        {
            return new ChildScheduledStop(fmMap, fmTile, fmFace, fmTag, fmStart);
        }

        if (timeOfDay < 1430)
        {
            // v9.4.1 A thunderstorm is spent inside the cottage, never standing on the porch
            if (Game1.isLightning)
                return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_rain", 730);
            if (isFestivalDay || !GrownChildTerritoryHelper.CanPerformFishing(profile))
                return new ChildScheduledStop(terrMap, porch, 2, "cottage_porch", 730);
            if (GrownChildFisherService.Instance.HasReachedDailyFishCap(profile))
            {
                // v9.0.0 Bootstrap: daily cap done and fish already sold -> forage the valley instead of idling on the porch
                bool fishSold = (profile.FishBasketIds?.Count ?? 0) == 0;
                if (fishSold && TryResolveBootstrapForageStop(profile, terrLoc, terrMap, porch, timeOfDay, isFestivalDay, canReachMainFarm,
                        terrRaining, hasRancherMarnieErrand: false, out var capBootstrap))
                    return capBootstrap;
                return new ChildScheduledStop(terrMap, porch, 2, "fisher_bin_return", 1200);
            }

            var (fishMap, fishTile, fishFacing) = GrownChildFisherService.ResolveDailyFishingSpot(profile);
            return new ChildScheduledStop(fishMap, fishTile, fishFacing, "fishing_spot", isWillyDay ? 1030 : 730);
        }

        bool hasUnsoldFish = profile.FishBasketIds != null && profile.FishBasketIds.Count > 0;

        // v9.3.11 (D6): an Act 3 Fisher comes home after fishing and works the territory live (14:30-17:30):
        // crops, ranch, pond and workshop. A pending seed run still goes first; unsold fish are sold at home first.
        bool needsSeedRunF = profile.IsExpansionActive
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
            && !GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick);
        if (!isFestivalDay
            && timeOfDay >= 1430 && timeOfDay < 1730
            && !(needsSeedRunF && timeOfDay < 1630 && !hasUnsoldFish)
            && profile.IsExpansionActive
            && terrLoc != null
            && (GrownChildTerritoryHelper.CanPerformFarming(profile)
                || GrownChildTerritoryHelper.CanPerformRanching(profile)
                || GrownChildTerritoryHelper.CanPerformFishPond(profile)
                || GrownChildTerritoryHelper.CanPerformArtisan(profile)))
        {
            if (hasUnsoldFish)
                return new ChildScheduledStop(terrMap, porch, 2, "fisher_bin_return", 1430);
            Point fisherGardenAnchor = GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(terrLoc, profile);
            return new ChildScheduledStop(terrMap, fisherGardenAnchor != Point.Zero ? fisherGardenAnchor : porch, 2, "minifarm_afternoon", 1430);
        }

        // v9.0.0 Bootstrap: afternoon foraging round (09:00-18:30) once the fish basket has been sold
        if (!hasUnsoldFish
            && TryResolveBootstrapForageStop(profile, terrLoc, terrMap, porch, timeOfDay, isFestivalDay, canReachMainFarm,
                terrRaining, hasRancherMarnieErrand: false, out var fisherBootstrap))
            return fisherBootstrap;

        if (!isFestivalDay
            && !hasUnsoldFish
            && timeOfDay >= 1430 && timeOfDay < 1630
            && profile.IsExpansionActive
            && GrownChildTerritoryHelper.CanPerformFarming(profile)
            && GrownChildMiniFarmService.NeedsSeedShoppingTrip(terrLoc, profile)
            && !GrownChildMiniFarmService.Instance.IsReadyToLeaveSeedShopNow(profile.ChildNpcId, ModEntry.CurrentTick))
        {
            string shopLocF = GrownChildMiniFarmService.ResolveSeedShopLocation(owner);
            Point shopTileF = string.Equals(shopLocF, "JojaMart", StringComparison.OrdinalIgnoreCase)
                ? new Point(10, 23)
                : new Point(6, 19);
            return new ChildScheduledStop(shopLocF, shopTileF, 0, "shopping_seeds", 1430);
        }

        if (timeOfDay < 1630)
        {
            if (hasUnsoldFish || isFestivalDay || terrRaining || isWinter)
                return new ChildScheduledStop(terrMap, porch, 2, "fisher_bin_return", 1430);
            if (GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: false,
                out string fGatherMap, out Point fGatherTile, out int fGatherFace, out string fGatherTag, out int fGatherStart))
            {
                return new ChildScheduledStop(fGatherMap, fGatherTile, fGatherFace, fGatherTag, Math.Max(1430, fGatherStart));
            }
            if (isHelpDayFish)
                return new ChildScheduledStop("Farm", parentPorchStand, 2, "farm_help", 1430);

            var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: false, siblingOffsetX);
            return new ChildScheduledStop(outMap, outTile, outFacing, outTag, 1430);
        }

        if (timeOfDay < 1730 && !hasUnsoldFish && !isFestivalDay && !terrRaining && !isWinter)
        {
            var (outMap, outTile, outFacing, outTag) = ResolveDailyValleyOutingStops(profile, isSecondLeg: true, siblingOffsetX);
            return new ChildScheduledStop(outMap, outTile, outFacing, outTag, 1630);
        }

        return new ChildScheduledStop(cottage, safeIndoor, 2, "cottage_evening", 1730);
    }

    private static (string Map, Point Tile, int Facing, string Tag) ResolveAfternoonPersonalitySpot(string? personality)
    {
        return (personality ?? "Cozy").Trim() switch
        {
            "Adventurous" => ("Mountain", new Point(19, 26), 2, "outing_mountain"),
            "Scholarly" => ("ArchaeologyHouse", new Point(14, 9), 0, "outing_library"),
            "Playful" => ("Beach", new Point(38, 22), 2, "outing_beach"),
            "Shy" => ("Forest", new Point(70, 50), 2, "outing_forest"),
            _ => ("Town", new Point(30, 62), 2, "outing_town")
        };
    }

    private static Point ValidateOutingDestinationTile(string mapName, Point desired, int siblingOffsetX)
    {
        var loc = Game1.getLocationFromName(mapName);
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return new Point(Math.Max(1, desired.X + siblingOffsetX), Math.Max(1, desired.Y));

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        int maxX = Math.Max(0, mapW - 1);
        int maxY = Math.Max(0, mapH - 1);

        Point clampedDesired = new(Math.Clamp(desired.X, 0, maxX), Math.Clamp(desired.Y, 0, maxY));
        Point shifted = new(Math.Clamp(desired.X + siblingOffsetX, 0, maxX), clampedDesired.Y);

        if (IsStaticPassable(loc, shifted, null))
            return shifted;
        Point? nearShifted = FindNearestStaticPassableTile(loc, shifted, null, maxRadius: 6);
        if (nearShifted.HasValue)
            return nearShifted.Value;
        if (IsStaticPassable(loc, clampedDesired, null))
            return clampedDesired;
        return FindNearestStaticPassableTile(loc, clampedDesired, null, maxRadius: 6) ?? clampedDesired;
    }

    private static (string Map, Point Tile, int Facing, string Tag) ResolveWinterOutingStop(GrownChildProfile profile, int siblingOffsetX)
    {
        int slot = Math.Abs(Game1.dayOfMonth + profile.SlotIndex) % 4;
        var (map, tile, facing) = slot switch
        {
            0 => ("Forest", new Point(70, 50), 2),
            1 => ("Mountain", new Point(48, 28), 2),
            2 => ("Town", new Point(30, 62), 2),
            _ => ("Beach", new Point(38, 22), 2)
        };
        return (map, ValidateOutingDestinationTile(map, tile, siblingOffsetX), facing, "winter_walk");
    }

    /// <summary>
    /// v8.0.0 Deterministic weekly 2-leg valley exploration schedule (Mon-Sun) tailored by
    /// (dayOfMonth + SlotIndex) and personality, including Saturday outdoor friend visits.
    /// Every destination is validated against static passability so children never target water/walls.
    /// </summary>
    // ─────────────────────────────────────────────────────────────────────────
    // v9.0.0 Bootstrap Foraging rounds (all careers, modular via IGrownChildCareerModule.NeedsBootstrapForaging)
    // ─────────────────────────────────────────────────────────────────────────

    private readonly struct BootstrapForageMapChoice
    {
        public BootstrapForageMapChoice(int day, int evalTime, string map, Point tile)
        {
            Day = day;
            EvalTime = evalTime;
            Map = map;
            Tile = tile;
        }

        public int Day { get; }
        public int EvalTime { get; }
        public string Map { get; }
        public Point Tile { get; }
    }

    // v9.0.0 New-zone morning shift: a territory that still has natural obstacles keeps the child working there first
    private const int NewZoneWorkStartTime = GrownChildTerritoryWorkDirector.ZoneClearingStartTime;
    private const int NewZoneWorkEndTime = 1430;
    private const int NewZoneWorkBlockKey = 635;

    /// <summary>
    /// 06:30-14:30 territory preparation shift: while <see cref="GrownChildTerritoryWorkDirector.HasPendingZoneClearingWork"/>
    /// is true (obstacles left inside TerritoryBounds and today's cap not reached), the child stays at the territory work
    /// anchor so the Work Director (or the offscreen batch) clears the area before any seed run, bootstrap forage, valley
    /// walk or Forest/Quarry expedition. Morning crops / animals in that same territory still go first (the Director
    /// yields to them). Never on festivals or storms, never for Fishers (fishing is their primary work away from the
    /// zone; they clear it after returning), and never while a Robin / Marnie errand is already underway.
    /// From 14:30, or as soon as the zone is clear / the daily cap is reached, the regular schedule takes over.
    /// </summary>
    private static bool TryResolveNewZoneWorkStop(GrownChildProfile profile, GameLocation? terrLoc, string terrMap, Point porch,
        int timeOfDay, bool isFestivalDay, out ChildScheduledStop stop)
    {
        stop = default;
        if (terrLoc == null || profile.IsFisher || isFestivalDay || Game1.isLightning)
            return false;
        if (timeOfDay < NewZoneWorkStartTime || timeOfDay >= NewZoneWorkEndTime)
            return false;

        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            || GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out _))
        {
            string? curLoc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false)?.currentLocation?.NameOrUniqueName;
            if (string.Equals(curLoc, "ScienceHouse", StringComparison.OrdinalIgnoreCase)
                || string.Equals(curLoc, "AnimalShop", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!GrownChildTerritoryWorkDirector.Instance.HasPendingZoneClearingWork(terrLoc, profile))
            return false;

        Point anchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        stop = new ChildScheduledStop(terrMap, anchor != Point.Zero ? anchor : porch, 2, "zone_clearing", NewZoneWorkBlockKey);
        return true;
    }

    private static readonly string[] BootstrapForageMaps = { "Forest", "Town", "Mountain", "Beach", "Backwoods" };
    private const int BootstrapForageStartTime = 900;
    private const int BootstrapForageReturnTime = 1700;
    private const int BootstrapForageEndTime = 1830;
    private const int BootstrapForageReturnBasketCount = 12;
    private const int BootstrapForageBlockKey = 905;
    private const int BootstrapForageReturnBlockKey = 1655;

    private readonly Dictionary<string, BootstrapForageMapChoice> _bootstrapForageMapByChild = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Bootstrap round stop for a child still earning its first career goal: forage the public valley map that holds the
    /// most real forage today (sticky until it is emptied, then rotate), and walk back to the territory to ship the
    /// basket once it holds a good batch or at 17:00. Null-free fallbacks: returns false so the regular schedule applies.
    /// </summary>
    private bool TryResolveBootstrapForageStop(
        GrownChildProfile profile,
        GameLocation? terrLoc,
        string terrMap,
        Point porch,
        int timeOfDay,
        bool isFestivalDay,
        bool canReachValley,
        bool terrRaining,
        bool hasRancherMarnieErrand,
        out ChildScheduledStop stop)
    {
        stop = default;
        if (!profile.IsIndependent || isFestivalDay || Game1.isLightning || !canReachValley)
            return false;
        if (timeOfDay < BootstrapForageStartTime || timeOfDay >= BootstrapForageEndTime)
            return false;
        // Priority errands always win (Robin dispatch window / Marnie starter animal purchase)
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) && IsRobinDispatchWindowNow(timeOfDay))
            return false;
        if (GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out _))
            return false;
        if (!GrownChildCareerRegistry.Resolve(profile).NeedsBootstrapForaging(profile, terrLoc))
            return false;

        // v9.0.0 Pacing (Rancher): the paid pre-Coop Marnie errand (120-220g) keeps its own window. Sunny / winter
        // errands run Wed & Sat 08:00-12:00, rainy errands any open day 08:30-12:30, so the round never redirects the
        // child at 09:00 before it reaches AnimalShop. Only where the regular schedule really has that errand stop.
        if (profile.IsRancher && !profile.IsLiquidatedRancher && hasRancherMarnieErrand
            && timeOfDay >= 800 && timeOfDay < 1230
            && IsMarnieOpenToday())
        {
            int dow = Game1.dayOfMonth % 7;
            if (dow == 3 || dow == 6 || terrRaining)
                return false;
        }

        int siblingOffsetX = profile.SlotIndex == 0 ? 0 : (profile.SlotIndex % 2 == 1 ? 2 : -2) * ((profile.SlotIndex + 1) / 2);

        int basket = profile.ForageBasketIds?.Count ?? 0;
        if (basket >= BootstrapForageReturnBasketCount
            || basket >= GrownChildEconomyService.MaxForageBasketItems
            || timeOfDay >= BootstrapForageReturnTime)
        {
            if (basket <= 0)
                return false;
            Point anchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
            stop = new ChildScheduledStop(terrMap, anchor != Point.Zero ? anchor : porch, 2, "bootstrap_forage_return", BootstrapForageReturnBlockKey);
            return true;
        }

        // v9.0.0 Pacing (Rancher): while Wood / Stone for the first Coop are still missing, the Forest / Quarry
        // expedition (own 09:00-16:30 window and daily caps) goes first; once today's cap is reached the child
        // switches to foraging, so material gathering and foraging alternate instead of foraging only.
        if (profile.IsRancher && !profile.IsLiquidatedRancher
            && GrownChildResourceGatheringService.Instance.TryResolveExpeditionStop(
                profile, timeOfDay, siblingOffsetX, isEarlyRancherWindow: true,
                out string gMap, out Point gTile, out int gFace, out string gTag, out int gStart))
        {
            stop = new ChildScheduledStop(gMap, gTile, gFace, gTag, gStart);
            return true;
        }

        if (!TryPickBootstrapForageMap(profile, timeOfDay, out string map, out Point tile))
            return false;
        // Siblings sharing the richest map get separate stand tiles (same offset rule as the daily outings)
        if (siblingOffsetX != 0)
            tile = ValidateOutingDestinationTile(map, tile, siblingOffsetX);
        stop = new ChildScheduledStop(map, tile, 2, "bootstrap_forage", BootstrapForageBlockKey);
        return true;
    }

    private bool TryPickBootstrapForageMap(GrownChildProfile profile, int timeOfDay, out string map, out Point tile)
    {
        map = string.Empty;
        tile = Point.Zero;
        int today = Game1.Date.TotalDays;
        bool hasCurrent = _bootstrapForageMapByChild.TryGetValue(profile.ChildNpcId, out var cur) && cur.Day == today;

        // Same 10-minute block: reuse the decision (0 rescans while the schedule is re-evaluated)
        if (hasCurrent && cur.EvalTime == timeOfDay)
        {
            map = cur.Map;
            tile = cur.Tile;
            return !string.IsNullOrEmpty(map);
        }

        // Sticky: keep the current map while it still has forage (no route flip-flops between maps)
        if (hasCurrent && !string.IsNullOrEmpty(cur.Map)
            && GrownChildEconomyService.CountPickableValleyForage(Game1.getLocationFromName(cur.Map), 1, out _) > 0)
        {
            _bootstrapForageMapByChild[profile.ChildNpcId] = new BootstrapForageMapChoice(today, timeOfDay, cur.Map, cur.Tile);
            map = cur.Map;
            tile = cur.Tile;
            return true;
        }

        int bestCount = 0;
        string bestMap = string.Empty;
        Point bestTile = Point.Zero;
        for (int i = 0; i < BootstrapForageMaps.Length; i++)
        {
            var loc = Game1.getLocationFromName(BootstrapForageMaps[i]);
            if (loc == null)
                continue;
            int count = GrownChildEconomyService.CountPickableValleyForage(loc, 64, out Vector2 first);
            if (count > bestCount && TryFindBootstrapStandTile(loc, first.ToPoint(), out Point stand))
            {
                bestCount = count;
                bestMap = BootstrapForageMaps[i];
                bestTile = stand;
            }
        }

        _bootstrapForageMapByChild[profile.ChildNpcId] = new BootstrapForageMapChoice(today, timeOfDay, bestMap, bestTile);
        map = bestMap;
        tile = bestTile;
        return bestCount > 0;
    }

    /// <summary>
    /// Walkable, non-warp stand tile near a forage object (the object tile itself is blocked), searched in rings up to 4.
    /// Runs only when a new round map is chosen (at most once per 10-minute block per child).
    /// </summary>
    private static bool TryFindBootstrapStandTile(GameLocation loc, Point near, out Point stand)
    {
        stand = Point.Zero;
        var layer = loc.Map?.Layers?.Count > 0 ? loc.Map.Layers[0] : null;
        int w = layer?.LayerWidth ?? 0;
        int h = layer?.LayerHeight ?? 0;
        if (w <= 4 || h <= 4)
            return false;
        for (int r = 1; r <= 4; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
                        continue;
                    var c = new Point(near.X + dx, near.Y + dy);
                    if (c.X < 2 || c.Y < 2 || c.X >= w - 2 || c.Y >= h - 2)
                        continue;
                    if (NpcActionExecutor.IsTileWalkable(loc, c, null, ignoreDynamicCharacters: true, allowWarpTile: false))
                    {
                        stand = c;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private (string Map, Point Tile, int Facing, string Tag) ResolveDailyValleyOutingStops(
        GrownChildProfile profile,
        bool isSecondLeg,
        int siblingOffsetX)
    {
        int dow = Game1.dayOfMonth % 7; // 1=Mon, 2=Tue, 3=Wed, 4=Thu, 5=Fri, 6=Sat, 0=Sun
        int variant = Math.Abs(Game1.dayOfMonth + profile.SlotIndex) % 2;
        string pers = (profile.PersonalityArchetype ?? "Cozy").Trim();

        string map;
        Point rawTile;
        int facing = 2;
        string tag;

        switch (dow)
        {
            case 1: // Monday (after morning shop)
            case 4: // Thursday (after morning shop)
                if (!isSecondLeg)
                {
                    map = "Town";
                    rawTile = variant == 0 ? new Point(30, 62) : new Point(44, 71);
                    tag = "outing_town";
                }
                else
                {
                    map = "Mountain";
                    rawTile = variant == 0 ? new Point(48, 28) : new Point(19, 26);
                    tag = "outing_mountain";
                }
                break;

            case 2: // Tuesday: Forest walk (Marnie / Leah lake & woods)
                if (!isSecondLeg)
                {
                    map = "Forest";
                    rawTile = new Point(70, 50);
                    tag = "outing_forest";
                }
                else if (pers.Equals("Scholarly", StringComparison.OrdinalIgnoreCase))
                {
                    map = "ArchaeologyHouse";
                    rawTile = new Point(14, 9);
                    facing = 0;
                    tag = "outing_library";
                }
                else
                {
                    map = "Forest";
                    rawTile = new Point(90, 40);
                    tag = "outing_forest";
                }
                break;

            case 3: // Wednesday: Mountain -> Town park/Saloon area
                if (!isSecondLeg)
                {
                    map = "Mountain";
                    rawTile = variant == 0 ? new Point(19, 26) : new Point(48, 28);
                    tag = "outing_mountain";
                }
                else
                {
                    map = "Town";
                    rawTile = new Point(44, 71);
                    tag = "outing_town";
                }
                break;

            case 5: // Friday: Beach shoreline & pier -> Town Friday atmosphere
                if (!isSecondLeg)
                {
                    map = "Beach";
                    rawTile = variant == 0 ? new Point(38, 22) : new Point(28, 34);
                    tag = "outing_beach";
                }
                else
                {
                    map = "Town";
                    rawTile = new Point(43, 72);
                    tag = "outing_town";
                }
                break;

            case 6: // Saturday: Dynamic outdoor visit with a valley friend
                return ResolveFriendVisitSpot(profile, isSecondLeg, siblingOffsetX);

            default: // Sunday (0): Forest -> Mountain (or Museum if Scholarly)
                if (!isSecondLeg)
                {
                    map = "Forest";
                    rawTile = new Point(68, 46);
                    tag = "outing_forest";
                }
                else if (pers.Equals("Scholarly", StringComparison.OrdinalIgnoreCase))
                {
                    map = "ArchaeologyHouse";
                    rawTile = new Point(14, 9);
                    facing = 0;
                    tag = "outing_library";
                }
                else
                {
                    map = "Mountain";
                    rawTile = new Point(48, 28);
                    tag = "outing_mountain";
                }
                break;
        }

        // Personality flavor twist on Leg 2 once per 3 days so siblings diverge naturally
        if (isSecondLeg && (Game1.dayOfMonth + profile.SlotIndex) % 3 == 0 && dow != 6)
        {
            var persSpot = ResolveAfternoonPersonalitySpot(pers);
            if (!string.Equals(persSpot.Map, map, StringComparison.OrdinalIgnoreCase))
            {
                map = persSpot.Map;
                rawTile = persSpot.Tile;
                facing = persSpot.Facing;
                tag = persSpot.Tag;
            }
        }

        return (map, ValidateOutingDestinationTile(map, rawTile, siblingOffsetX), facing, tag);
    }

    private static readonly string[] FriendVisitOutdoorMaps = { "Town", "Forest", "Mountain", "Beach" };

    /// <summary>
    /// v8.0.0 Picks a real villager currently outdoors in Town/Forest/Mountain/Beach (works for vanilla & mods)
    /// without entering private interiors, caching the chosen friend per (child, leg) for the day so 10-minute
    /// schedule updates never cause cross-map ping-pong, and filtering out unreachable Beach tide-pool tiles
    /// when the wooden bridge is not yet repaired.
    /// </summary>
    private (string Map, Point Tile, int Facing, string Tag) ResolveFriendVisitSpot(
        GrownChildProfile profile,
        bool isSecondLeg,
        int siblingOffsetX)
    {
        string cacheKey = $"{profile.ChildNpcId}:{(isSecondLeg ? 2 : 1)}";

        static bool IsReachableOutdoorTile(GameLocation loc, Point t)
        {
            if (t.X < 2 || t.Y < 2)
                return false;
            if (loc is Beach beach && !beach.bridgeFixed.Value && t.X >= 58)
                return false;
            return true;
        }

        // Keep the chosen map/friend stable for the entire leg so 10-min updates never abort an active multi-map walk
        if (_dailyFriendVisitByChildLeg.TryGetValue(cacheKey, out var cached))
        {
            var cachedLoc = Game1.getLocationFromName(cached.Map);
            if (cachedLoc?.characters != null)
            {
                var friendNow = cachedLoc.characters.FirstOrDefault(c =>
                    c != null && !c.IsInvisible && !c.isSleeping.Value
                    && string.Equals(c.Name, cached.FriendName, StringComparison.OrdinalIgnoreCase));
                if (friendNow != null && IsReachableOutdoorTile(cachedLoc, friendNow.TilePoint))
                {
                    Point updatedTile = ValidateOutingDestinationTile(cached.Map, new Point(friendNow.TilePoint.X + 1, friendNow.TilePoint.Y), siblingOffsetX);
                    _dailyFriendVisitByChildLeg[cacheKey] = (cached.FriendName, cached.Map, updatedTile);
                    return (cached.Map, updatedTile, 2, "outing_friend");
                }
            }
            return (cached.Map, cached.Tile, 2, "outing_friend");
        }

        var reg = GrownChildRegistryService.Instance;
        var candidates = new List<(string Map, Point Tile, string Name, int Priority)>();

        foreach (string mapName in FriendVisitOutdoorMaps)
        {
            var loc = Game1.getLocationFromName(mapName);
            if (loc?.characters == null)
                continue;

            foreach (var ch in loc.characters)
            {
                if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value)
                    continue;
                if (string.Equals(ch.Name, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (reg.IsPlayerChildNpc(ch) || reg.IsSpouseOfChildOwner(profile, ch))
                    continue;

                Point t = ch.TilePoint;
                if (!IsReachableOutdoorTile(loc, t))
                    continue;

                int priority = 1;
                if (ch.Age == NPC.teen || ch.Age == NPC.child)
                    priority = 3;
                else if (ch.datable.Value)
                    priority = 2;

                candidates.Add((mapName, t, ch.Name, priority));
            }
        }

        if (candidates.Count > 0)
        {
            candidates.Sort((a, b) =>
            {
                int cmp = b.Priority.CompareTo(a.Priority);
                if (cmp != 0) return cmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            int topPool = Math.Min(candidates.Count, 6);
            int idx = Math.Abs(Game1.dayOfMonth + profile.SlotIndex + (isSecondLeg ? 1 : 0)) % topPool;
            var picked = candidates[idx];
            Point standTile = ValidateOutingDestinationTile(picked.Map, new Point(picked.Tile.X + 1, picked.Tile.Y), siblingOffsetX);
            _dailyFriendVisitByChildLeg[cacheKey] = (picked.Name, picked.Map, standTile);
            return (picked.Map, standTile, 2, "outing_friend");
        }

        if (!isSecondLeg)
            return ("Town", ValidateOutingDestinationTile("Town", new Point(30, 62), siblingOffsetX), 2, "outing_town");

        return ("Mountain", ValidateOutingDestinationTile("Mountain", new Point(48, 28), siblingOffsetX), 2, "outing_mountain");
    }

    /// <summary>
    /// Public query used by NpcActionExecutor.ResolveCurrentScheduleDestination (on dismiss)
    /// and QA commands so grown children return cleanly without invoking vanilla TryLoadSchedule().
    /// </summary>
    public bool TryResolveScheduledDestination(NPC? npc, out string targetMap, out Vector2 targetTile, out int targetFacing)
    {
        targetMap = "FarmHouse";
        targetTile = new Vector2(8, 6);
        targetFacing = 2;

        if (npc == null)
            return false;

        if (!GrownChildRegistryService.Instance.TryGetProfile(npc.Name, out var profile) || profile == null)
            return false;

        var stop = ResolveScheduledStop(profile, Game1.timeOfDay);
        var loc = Game1.getLocationFromName(stop.LocationName);
        if (loc == null)
            return false;

        Point tile = ResolveStaticPassableOrNearest(loc, stop.TargetTile, npc, maxRadius: 4);

        targetMap = loc.NameOrUniqueName;
        targetTile = new Vector2(tile.X, tile.Y);
        targetFacing = Math.Clamp(stop.FacingDir, 0, 3);
        return true;
    }

    /// <summary>
    /// Applies the current Host-scheduled stop to a free grown child NPC cleanly without SpaceCore/vanilla schedules.
    /// </summary>
    private static bool IsAwayFrom(string map, GrownChildProfile profile) =>
        GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId)?.currentLocation is { } where
        && !string.Equals(where.NameOrUniqueName, map, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where each child was the last time the clock moved, and how many times it has moved with them on the same tile.</summary>
    private readonly Dictionary<string, (string Map, Point Tile, int Times)> _standing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// v13.0.0 True when the work, or somebody, took the child away from their place and they have been standing there with nothing
    /// to do for half an hour: they go back to their place.
    /// </summary>
    private bool IsLeftBehind(NPC npc, GrownChildProfile profile, ChildScheduledStop stop)
    {
        string map = npc.currentLocation?.NameOrUniqueName ?? string.Empty;
        bool isSame = _standing.TryGetValue(profile.ChildNpcId, out var last) && last.Map == map && last.Tile == npc.TilePoint && npc.controller == null;
        _standing[profile.ChildNpcId] = (map, npc.TilePoint, isSame ? last.Times + 1 : 0);
        if (!isSame || last.Times < 2 || !profile.IsIndependent || !npc.currentLocation!.IsOutdoors)
            return false;
        if (Vector2.Distance(npc.Tile, stop.TargetTile.ToVector2()) <= 6f)
            return false;
        _standing[profile.ChildNpcId] = (map, npc.TilePoint, 0);
        return true;
    }

    /// <summary>v13.0.0 True when the child has set off for a walk but is still at home at an hour when nobody sets off any more.</summary>
    private bool StaysHomeNow(NPC npc, GrownChildProfile profile) =>
        profile.IsIndependent && Game1.timeOfDay is >= 1800 and < 2130
        && !IsAwayFrom(profile.EffectiveTerritoryLocationName, profile)
        && _activeJourneys.TryGetValue(profile.ChildNpcId, out var walk)
        && GrownChildEconomyService.IsPublicForageableValleyMap(walk.FinalMap)
        && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind);

    public void ApplyScheduleStepForChild(NPC npc, GrownChildProfile profile, bool forceReapply = false)
    {
        if (npc == null || profile == null || !Context.IsMainPlayer)
            return;

        try
        {
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.FamilyBondWalk))
            {
                return;
            }

            bool stays = !forceReapply && StaysHomeNow(npc, profile);
            // v9.3.6 (P1-B17-07) Never interrupt an active daytime physical work order (ZoneClearing / MiniFarm / Ranch / Fisher)
            // or ongoing walk with an unforced schedule warp before bedtime (21:30).
            if (!forceReapply
                && Game1.timeOfDay < 2130
                && GrownChildControlArbiter.IsBusyForWarpOrRespawn(profile.ChildNpcId)
                // v13.0.0 A walk to somewhere else ends when it is time to open the shop or to call the animals home
                && !((stays || ShopHouse.IsDue(profile.ChildNpcId) || GrownChildRanchService.Instance.NeedsEveningRound(profile))
                    && GrownChildControlArbiter.GetActiveOwner(profile.ChildNpcId) == ChildControlOwner.MultiMapJourney))
            {
                return;
            }

            // Keep vanilla schedule permanently disabled for grown children so SDV/SpaceCore emit 0 route warnings
            npc.Schedule?.Clear();
            npc.queuedSchedulePaths.Clear();
            npc.followSchedule = false;
            npc.ignoreScheduleToday = true;

            var stop = ResolveScheduledStop(profile, Game1.timeOfDay);
            var targetLoc = Game1.getLocationFromName(stop.LocationName);
            if (targetLoc == null)
                return;

            bool sameMap = npc.currentLocation != null
                && (string.Equals(npc.currentLocation.NameOrUniqueName, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(npc.currentLocation.Name, stop.LocationName, StringComparison.OrdinalIgnoreCase));

            if (stays && sameMap)
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                _lastObservedJourneyPos.Remove(profile.ChildNpcId);
                _lastAppliedScheduleBlock.Remove(profile.ChildNpcId);
                npc.controller = null;
                npc.Halt();
            }

            if (!forceReapply
                && sameMap
                && HasActiveSocialStrollInMap(profile.ChildNpcId, targetLoc.NameOrUniqueName))
            {
                _lastAppliedScheduleBlock[profile.ChildNpcId] = (stop.BlockKey, targetLoc.NameOrUniqueName);
                return;
            }

            if (!forceReapply
                && sameMap
                && _lastAppliedScheduleBlock.TryGetValue(profile.ChildNpcId, out var prev)
                && prev.BlockKey == stop.BlockKey
                && string.Equals(prev.LocationName, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                && !IsLeftBehind(npc, profile, stop))
            {
                return;
            }

            // v9.3.9 Zone-clearing block while the child is already on the territory map: the Work Director picks the
            // nearest obstacle from wherever the child stands, so never walk them back to the door / work anchor first.
            if (!forceReapply
                && sameMap
                && string.Equals(stop.ActivityTag, "zone_clearing", StringComparison.Ordinal))
            {
                _farmScheduleWalk.Remove(profile.ChildNpcId);
                _lastAppliedScheduleBlock[profile.ChildNpcId] = (stop.BlockKey, targetLoc.NameOrUniqueName);
                return;
            }

            Point destTile = ResolveStaticPassableOrNearest(targetLoc, stop.TargetTile, npc, maxRadius: 4);

            if (!sameMap)
            {
                // Preserve Farm forage-basket & fish-basket drop-off before 21:00: do not pull the child inside Cottage/Home
                // while MiniFarmService or FisherService is walking them to the Shipping Bin!
                bool hasPendingBasketToShip = (profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0)
                    || (profile.FishBasketIds != null && profile.FishBasketIds.Count > 0);
                if (!forceReapply
                    && npc.currentLocation != null
                    && string.Equals(npc.currentLocation.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                    && Game1.timeOfDay < 2100
                    && profile.IsIndependent
                    && hasPendingBasketToShip
                    && (string.Equals(targetLoc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(targetLoc.NameOrUniqueName, profile.HomeLocationName, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }
                // v9.4.0 Cooldown guard: if this child's multi-map journey to the SAME destination recently exhausted
                // its intermediate replan budget, respect the 30s cooldown (1800 ticks) before retrying so blocked
                // routes never spin in an infinite abort-restart loop.
                if (!forceReapply
                    && GrownChildNavigationService.Instance.WasJourneyRecentlyExhausted(
                        profile.ChildNpcId,
                        ModEntry.CurrentTick,
                        windowTicks: GrownChildNavigationService.DefaultExhaustedCooldownTicks,
                        targetFinalMap: targetLoc.NameOrUniqueName))
                {
                    return;
                }

                // v8.9.3 Strict Protection: NEVER interrupt an ongoing real multi-map journey headed to the same FinalMap
                // OR carrying an active daytime Robin errand / Marnie starter animal purchase.
                if (!forceReapply
                    && _activeJourneys.TryGetValue(profile.ChildNpcId, out var ongoing))
                {
                    bool sameDest = string.Equals(ongoing.FinalMap, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
                    bool activeRobin = !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) && IsRobinDispatchWindowNow();
                    bool activeMarnieBuy = GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out _) && IsMarnieDispatchWindowNow();
                    if (sameDest || activeRobin || activeMarnieBuy)
                        return;
                }

                // Clear exhausted record only when the destination changed (or on explicit forceReapply), never before retrying the same failed destination
                GrownChildNavigationService.Instance.ClearExhaustedJourney(profile.ChildNpcId);

                _farmScheduleWalk.Remove(profile.ChildNpcId);
                _socialStrollStates.Remove(profile.ChildNpcId);
                GrownChildFisherService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);

                // v8.9.3 Real Multi-Map Walking Engine: NEVER teleport across intermediate maps when a route exists in StaticValleyMapGraph!
                if (npc.currentLocation != null)
                {
                    var graphRoute = BuildBfsMapRoute(npc.currentLocation.NameOrUniqueName, targetLoc.NameOrUniqueName, profile, out bool blockedOnFoot);
                    // v9.4.1 The way exists but is closed today (gate, story barrier, fence): an errand or a walk waits for
                    // another day. Only going back to the own home or land may still use the unobserved hop below.
                    if (blockedOnFoot && !IsProfileHomeInterior(targetLoc, profile)
                        && !string.Equals(targetLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    if (graphRoute != null && graphRoute.Count > 0)
                    {
                        if (TryStartMultiMapJourney(npc, profile, npc.currentLocation, targetLoc, destTile, Math.Clamp(stop.FacingDir, 0, 3), stop.BlockKey))
                        {
                            _lastAppliedScheduleBlock[profile.ChildNpcId] = (stop.BlockKey, targetLoc.NameOrUniqueName);
                        }
                        // Even if a leg momentarily failed to initialize, NEVER skip intermediate maps with ExecuteCrossMapArrival!
                        return;
                    }
                }

                // Fallback ONLY for truly disconnected/modded maps absent from StaticValleyMapGraph.
                // v9.5.0 (M-06): this hop is a warp, so it waits until no online farmer is on the source or destination map
                // (the block is not marked applied, so the next schedule tick retries).
                if (!GrownChildTerritoryHelper.IsWarpUnobserved(npc.currentLocation, targetLoc))
                    return;
                _activeJourneys.Remove(profile.ChildNpcId);
                _lastObservedJourneyPos.Remove(profile.ChildNpcId);
                Point entryTile = ResolveCleanArrivalTile(npc.currentLocation, targetLoc, destTile, profile, npc);
                ExecuteCrossMapArrival(npc, profile, targetLoc, entryTile, destTile, Math.Clamp(stop.FacingDir, 0, 3), playDoorSound: false);
                _lastAppliedScheduleBlock[profile.ChildNpcId] = (stop.BlockKey, targetLoc.NameOrUniqueName);
            }
            else if (npc.controller == null)
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                if (Vector2.Distance(npc.Tile, destTile.ToVector2()) > 2.5f)
                {
                    bool started = GrownChildNavigationService.Instance.TryAssignPath(npc, targetLoc, destTile, avoidOccupiedTiles: true);
                    if (targetLoc is Farm farmWalk)
                    {
                        if (!started && GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(farmWalk, npc, profile, destTile.ToVector2(), ModEntry.CurrentTick))
                        {
                            GrownChildNavigationService.Instance.TryAssignPath(npc, farmWalk, destTile, avoidOccupiedTiles: false);
                        }
                        _farmScheduleWalk[profile.ChildNpcId] = (destTile, npc.Tile, 0);
                    }
                }
                else
                {
                    _farmScheduleWalk.Remove(profile.ChildNpcId);
                    npc.faceDirection(Math.Clamp(stop.FacingDir, 0, 3));
                }
                _lastAppliedScheduleBlock[profile.ChildNpcId] = (stop.BlockKey, targetLoc.NameOrUniqueName);
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Schedule] Schedule step skipped for '{profile?.ChildNpcId}': {ex.Message}", LogLevel.Trace);
        }
    }

    private void ExecuteCrossMapArrival(
        NPC npc,
        GrownChildProfile profile,
        GameLocation targetLoc,
        Point entryTile,
        Point destTile,
        int facingDir,
        bool playDoorSound)
    {
        if (playDoorSound && npc.currentLocation != null)
        {
            try { npc.currentLocation.playSound("doorClose"); } catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Schedule] Door sound skipped: {ex.Message}", LogLevel.Trace); }
        }

        npc.controller = null;
        npc.temporaryController = null;
        npc.Halt();
        Game1.warpCharacter(npc, targetLoc.NameOrUniqueName, new Vector2(entryTile.X, entryTile.Y));

        if (playDoorSound && Game1.currentLocation == targetLoc)
        {
            try { targetLoc.playSound("doorClose"); } catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Schedule] Door sound skipped: {ex.Message}", LogLevel.Trace); }
        }

        if (entryTile != destTile)
        {
            bool started = NpcActionExecutor.TryStartPathTo(npc, targetLoc, destTile, allowWarpExit: false);
            if (targetLoc is Farm farmArrival)
            {
                if (!started && GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(farmArrival, npc, profile, destTile.ToVector2(), ModEntry.CurrentTick))
                {
                    NpcActionExecutor.TryStartPathTo(npc, farmArrival, destTile, allowWarpExit: false);
                }
                _farmScheduleWalk[profile.ChildNpcId] = (destTile, npc.Tile, 0);
            }
        }
        else
        {
            npc.faceDirection(facingDir);
        }
    }

    /// <summary>
    /// v8.9.2 Completes a child's physical errand at Robin's counter in ScienceHouse (paying & starting Big Cottage, Coop, or Barn)
    /// and dispatches them to walk back map-by-map (ScienceHouse -> Mountain -> Backwoods -> Farm -> Cottage).
    /// Also invoked silently by ProcessPendingRobinErrandsBeforeSleep() on DayEnding so approved builds are never lost!
    /// </summary>
    public void CompletePendingRobinErrandAtCounter(NPC? npc, GrownChildProfile profile, ulong gameTick, bool silentBeforeSleep)
    {
        if (!Context.IsMainPlayer || profile == null || string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return;

        string kind = profile.PendingRobinErrandKind.Trim();

        bool startedOk = false;
        bool knownKind = true;
        if (string.Equals(kind, "BigCottage", StringComparison.OrdinalIgnoreCase))
        {
            startedOk = GrownChildEconomyService.Instance.ExecuteRobinBigCottagePaymentAndStart(profile, npc, silentBeforeSleep, gameTick);
        }
        else if (string.Equals(kind, "Coop", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase))
        {
            startedOk = GrownChildRanchService.Instance.ExecuteRobinRanchBuildPaymentAndStart(profile, kind, npc, silentBeforeSleep, gameTick);
        }
        else if (string.Equals(kind, "BigCoop", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "DeluxeCoop", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "BigBarn", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "DeluxeBarn", StringComparison.OrdinalIgnoreCase))
        {
            startedOk = GrownChildRanchService.Instance.ExecuteRobinRanchUpgradePaymentAndStart(profile, kind, npc, silentBeforeSleep, gameTick);
        }
        else
        {
            knownKind = false;
            profile.PendingRobinErrandKind = string.Empty;
        }

        if (startedOk && !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
        {
            profile.PendingRobinErrandKind = string.Empty;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
        else if (!startedOk && !knownKind)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        if (!silentBeforeSleep && npc != null && !npc.IsInvisible)
        {
            DelayedAction.functionAfterDelay(() =>
            {
                try
                {
                    if (!Context.IsWorldReady || !Context.IsMainPlayer || npc == null || npc.IsInvisible)
                        return;
                    ClearScheduleBlockForChild(profile.ChildNpcId);
                    ApplyScheduleStepForChild(npc, profile, forceReapply: true);
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Schedule] Post-errand reschedule skipped: {ex.Message}", LogLevel.Trace);
                }
            }, 2400);
        }
    }

    /// <summary>
    /// v8.9.2 Anti-loss sleep safety net called in ModEntry.OnDayEnding:
    /// if the player goes to sleep on an OPEN Robin day while the child was walking to ScienceHouse,
    /// settles the approved Robin errand cleanly so the upgrade/building is never lost.
    /// On CLOSED Robin days (Tuesdays, festivals) or errands approved after closing time, keeps
    /// PendingRobinErrandKind intact so the child walks naturally at 08:00 -> 09:00 AM on the next open day!
    /// </summary>
    public void ProcessPendingRobinErrandsBeforeSleep()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        bool robinOpenToday = IsRobinOpenToday();
        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
                continue;

            if (profile.IsIndependent)
            {
                if (!robinOpenToday || _robinErrandDeferredToday.Contains(profile.ChildNpcId))
                    continue;
                CompletePendingRobinErrandAtCounter(null, profile, ModEntry.CurrentTick, silentBeforeSleep: true);
            }
            else
            {
                // Cottage was demolished before errand completed -> clear orphaned errand so milestones are never permanently blocked.
                profile.PendingRobinErrandKind = string.Empty;
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }
        }
    }
}
