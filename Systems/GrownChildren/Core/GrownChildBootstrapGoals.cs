using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.0.0 Bootstrap Foraging: read-only "first goal" math shared by the career adapters
/// (<see cref="IGrownChildCareerModule.NeedsBootstrapForaging"/> / <see cref="IGrownChildCareerModule.GetBootstrapGoalReserveGold"/>).
/// - Fisher: Fiberglass Rod (1,800g) while still on the Tier-1 rod.
/// - Farmer: seeds still missing to fill the garden zone (or the 4 winter indoor pots) at the cheapest maturable price.
/// - Rancher: gold for the first Coop, then for its starter animals (garden criterion on non-buildable maps).
/// The garden scan (plots / seeds) is cached per child for one 10-minute game block; savings are always read live.
/// Viewport-free, never per frame, 0 world mutations.
/// </summary>
public static class GrownChildBootstrapGoals
{
    private readonly struct GardenShortfall
    {
        public GardenShortfall(int day, int time, int missingPlots, int unitPrice)
        {
            Day = day;
            Time = time;
            MissingPlots = missingPlots;
            UnitPrice = unitPrice;
        }

        public int Day { get; }
        public int Time { get; }
        public int MissingPlots { get; }
        public int UnitPrice { get; }
    }

    private static readonly Dictionary<string, GardenShortfall> GardenCache = new(StringComparer.OrdinalIgnoreCase);

    // ── Fisher ──

    public static int GetFisherGoalReserveGold(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent)
            return 0;
        int tier = profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier;
        return tier < 2 ? GrownChildFisherService.FiberglassRodCostGold : 0;
    }

    public static bool FisherNeedsBootstrap(GrownChildProfile? profile)
    {
        int goal = GetFisherGoalReserveGold(profile);
        return goal > 0 && profile!.SavingsGold < goal;
    }

    // ── Farmer (garden fill) ──

    /// <summary>Estimated gold to buy the seeds still missing to fill the garden zone; 0 when full or nothing can mature.</summary>
    public static int GetGardenGoalReserveGold(GrownChildProfile? profile, GameLocation? territoryLoc)
    {
        if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return 0;
        var s = GetGardenShortfall(profile, territoryLoc);
        if (s.MissingPlots <= 0 || s.UnitPrice <= 0 || s.UnitPrice == int.MaxValue)
            return 0;
        return s.MissingPlots * s.UnitPrice;
    }

    public static bool GardenNeedsBootstrap(GrownChildProfile? profile, GameLocation? territoryLoc)
    {
        int goal = GetGardenGoalReserveGold(profile, territoryLoc);
        return goal > 0 && profile!.SavingsGold < goal;
    }

    private static GardenShortfall GetGardenShortfall(GrownChildProfile profile, GameLocation? terrLoc)
    {
        int day = Game1.Date.TotalDays;
        int block = Game1.timeOfDay / 10;
        if (GardenCache.TryGetValue(profile.ChildNpcId, out var cached) && cached.Day == day && cached.Time == block)
            return cached;

        var result = new GardenShortfall(day, block, ComputeMissingPlots(profile, terrLoc, out int unitPrice), unitPrice);
        GardenCache[profile.ChildNpcId] = result;
        return result;
    }

    private static int ComputeMissingPlots(GrownChildProfile profile, GameLocation? terrLoc, out int unitPrice)
    {
        unitPrice = int.MaxValue;
        string curSeason = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc);
        bool isWinter = curSeason == "winter";
        bool indoorMode = !allSeason && (isWinter || GrownChildMiniFarmService.ShouldUseIndoorPots(terrLoc, profile));

        int maxPlots;
        int planted = 0;
        if (indoorMode)
        {
            maxPlots = 4;
            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
            {
                var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
                foreach (var (_, pot) in GrownChildMiniFarmService.GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId))
                {
                    var crop = pot.hoeDirt.Value?.crop;
                    if (crop != null && !crop.dead.Value)
                        planted++;
                }
            }
        }
        else
        {
            if (terrLoc == null)
                return 0;
            maxPlots = (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops)
                    || (profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty))
                ? Math.Max(4, GrownChildMiniFarmService.GetSafeMiniFarmTiles(terrLoc, profile).Count)
                : Math.Max(4, GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(profile));
            planted = GrownChildMiniFarmService.CountActivePlantedPlotsInZone(terrLoc, profile, new List<Vector2>());
        }

        int inBag = GrownChildEconomyService.GetMaturableSeasonalSeedsCount(profile, curSeason, Game1.dayOfMonth, indoorMode, terrLoc);
        int missing = Math.Max(0, maxPlots - planted - inBag);
        if (missing <= 0)
            return 0;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        unitPrice = GrownChildEconomyService.GetCheapestMaturableSeasonalSeedPrice(
            curSeason, profile.GrowthStage, Game1.dayOfMonth, indoorMode, isJojaMart: false, owner, terrLoc);
        // Nothing can mature before season end -> no seed goal today (end-of-season saving logic handles it)
        return unitPrice == int.MaxValue ? 0 : missing;
    }

    // ── Rancher (first Coop, then its starter animals) ──

    public static int GetRancherGoalReserveGold(GrownChildProfile? profile, GameLocation? territoryLoc)
    {
        if (profile == null || !profile.IsIndependent)
            return 0;
        if (territoryLoc != null && !territoryLoc.IsBuildableLocation())
            return GetGardenGoalReserveGold(profile, territoryLoc);
        // v9.4.1 An empty Coop / Barn feeds nobody: the bootstrap goal continues until the starter animals are paid.
        // Before this the Rancher stopped foraging the day the Coop was finished and waited whole seasons for a first hen.
        var coop = GrownChildRanchService.FindOwnedCoop(profile);
        if (coop != null)
        {
            return coop.daysOfConstructionLeft.Value > 0
                ? GrownChildRanchService.ChickenCostGold
                : GrownChildRanchService.GetNextAnimalOperatingReserveGold(profile);
        }
        if (profile.CoopRequested
            || string.Equals(profile.PendingRobinErrandKind, "Coop", StringComparison.OrdinalIgnoreCase))
            return 0;
        return GrownChildRanchService.CoopCostGold + GrownChildRobinMaterialsService.EstimateFirstCoopMaterialsGold(profile);
    }

    public static bool RancherNeedsBootstrap(GrownChildProfile? profile, GameLocation? territoryLoc)
    {
        int goal = GetRancherGoalReserveGold(profile, territoryLoc);
        return goal > 0 && profile!.SavingsGold < goal;
    }

    /// <summary>Save-safety: drop the cached garden scans (day end / title).</summary>
    public static void ClearCache() => GardenCache.Clear();
}
