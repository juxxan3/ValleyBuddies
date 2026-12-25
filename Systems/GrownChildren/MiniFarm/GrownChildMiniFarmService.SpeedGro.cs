using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.Internal;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.3.13 Real Speed-Gro economy for the grown child's garden, 100% vanilla:
/// the real items <c>(O)465</c> Speed-Gro and <c>(O)466</c> Deluxe Speed-Gro are bought at Pierre's at the live
/// SeedShop price / availability (<see cref="ShopBuilder.GetShopStock(string)"/>, vanilla <c>Data/Shops</c> conditions),
/// stored in <see cref="GrownChildProfile.BackpackItems"/> and applied to the soil BEFORE the seed so vanilla
/// <see cref="HoeDirt.applySpeedIncreases"/> really shortens the crop phases. Profitability is decided by simulating that
/// exact vanilla phase reduction: a unit is only bought / used when it adds at least one extra harvest before the
/// season ends and that harvest is worth comfortably more than the fertilizer.
/// </summary>
public sealed partial class GrownChildMiniFarmService
{
    internal const string SpeedGroQid = "(O)465";
    internal const string DeluxeSpeedGroQid = "(O)466";

    /// <summary>Extra harvest value must reach this multiple of the fertilizer price (comfortable margin, never a loss).</summary>
    private const float SpeedGroProfitMarginFactor = 1.25f;

    /// <summary>Planning horizon (days) where seasons never end: indoor garden pots and all-season territories.</summary>
    private const int SpeedGroLongHorizonDays = 56;

    private static readonly string[] SpeedGroPreferenceOrder = { DeluxeSpeedGroQid, SpeedGroQid };

    private static int _speedGroPriceCacheDay = -1;
    private static readonly Dictionary<string, int> _speedGroShopPriceToday = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True for the Speed-Gro backpack keys (kept out of artisan machine inputs and produce counts).</summary>
    public static bool IsSpeedGroBackpackKey(string? key)
    {
        return !string.IsNullOrWhiteSpace(key)
            && (string.Equals(key, SpeedGroQid, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DeluxeSpeedGroQid, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Live Pierre's (SeedShop) price for a Speed-Gro item today, or -1 when vanilla does not sell it today
    /// (the shop data conditions decide: e.g. Deluxe Speed-Gro from Year 2). Built at most once per in-game day.
    /// </summary>
    internal static int GetSpeedGroShopPriceToday(string qid)
    {
        int today = Game1.Date.TotalDays;
        if (_speedGroPriceCacheDay != today)
        {
            _speedGroPriceCacheDay = today;
            _speedGroShopPriceToday.Clear();
            try
            {
                foreach (var kv in ShopBuilder.GetShopStock("SeedShop"))
                {
                    if (kv.Key is Item item && IsSpeedGroBackpackKey(item.QualifiedItemId) && kv.Value != null && kv.Value.Price > 0)
                        _speedGroShopPriceToday[item.QualifiedItemId] = kv.Value.Price;
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][SpeedGro] SeedShop stock could not be read today: {ex.Message}", LogLevel.Trace);
            }
        }
        return _speedGroShopPriceToday.TryGetValue(qid, out int price) ? price : -1;
    }

    /// <summary>Value of the fertilizer for the profitability check: today's shop price, else its vanilla store price.</summary>
    private static int GetSpeedGroReferenceCost(string qid)
    {
        int price = GetSpeedGroShopPriceToday(qid);
        if (price > 0)
            return price;
        try
        {
            Item? sample = ItemRegistry.Create(qid, 1, allowNull: true);
            if (sample != null && sample.salePrice() > 0)
                return sample.salePrice();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][SpeedGro] Could not resolve price for '{qid}': {ex.Message}", LogLevel.Trace);
        }
        return qid == DeluxeSpeedGroQid ? 150 : 100;
    }

    /// <summary>Vanilla growth-speed boost of a fertilizer item (read from <see cref="HoeDirt.GetFertilizerSpeedBoost"/>).</summary>
    private static float GetVanillaFertilizerSpeedBoost(string qid)
    {
        var probe = new HoeDirt();
        probe.fertilizer.Value = qid;
        return probe.GetFertilizerSpeedBoost();
    }

    /// <summary>Exact copy of the vanilla phase-reduction loop in <see cref="HoeDirt.applySpeedIncreases"/> (no profession / paddy bonus).</summary>
    private static int SimulateVanillaGrowthDays(List<int> daysInPhase, float boost)
    {
        var phases = new List<int>(daysInPhase);
        int total = 0;
        for (int i = 0; i < phases.Count; i++)
            total += Math.Max(0, phases[i]);
        if (boost <= 0f || phases.Count == 0)
            return total;

        int toRemove = (int)Math.Ceiling(total * boost);
        int passes = 0;
        while (toRemove > 0 && passes < 3)
        {
            for (int j = 0; j < phases.Count; j++)
            {
                if ((j > 0 || phases[j] > 1) && phases[j] != 99999 && phases[j] > 0)
                {
                    phases[j]--;
                    toRemove--;
                }
                if (toRemove <= 0)
                    break;
            }
            passes++;
        }

        int reduced = 0;
        for (int i = 0; i < phases.Count; i++)
            reduced += Math.Max(0, phases[i]);
        return reduced;
    }

    private static int CountHarvestsInHorizon(int growDays, int regrowDays, int horizonDays)
    {
        if (growDays <= 0 || growDays > horizonDays)
            return 0;
        if (regrowDays > 0)
            return 1 + (horizonDays - growDays) / regrowDays;
        return horizonDays / growDays;
    }

    /// <summary>Days left for a crop planted today: rest of this season plus every following season the crop also grows in.</summary>
    private static int GetSpeedGroHorizonDays(CropData data, bool longHorizon)
    {
        if (longHorizon)
            return SpeedGroLongHorizonDays;

        int horizon = Math.Max(0, 28 - Game1.dayOfMonth);
        Season season = Game1.season;
        for (int k = 0; k < 3; k++)
        {
            season = (Season)(((int)season + 1) % 4);
            if (data.Seasons == null || !data.Seasons.Contains(season))
                break;
            horizon += 28;
        }
        return horizon;
    }

    /// <summary>
    /// Extra gold a Speed-Gro unit is expected to earn on one plot of this seed: (extra harvests it makes possible before
    /// the horizon) x (harvest store value), minus the extra seed each additional replant needs for single-harvest crops.
    /// </summary>
    internal static int EstimateSpeedGroExtraValue(string? resolvedSeedId, string fertilizerQid, bool longHorizon)
    {
        if (string.IsNullOrWhiteSpace(resolvedSeedId) || !Crop.TryGetData(resolvedSeedId, out CropData? data) || data?.DaysInPhase == null || data.DaysInPhase.Count == 0)
            return 0;

        int horizon = GetSpeedGroHorizonDays(data, longHorizon);
        int baseDays = SimulateVanillaGrowthDays(data.DaysInPhase, 0f);
        int fastDays = SimulateVanillaGrowthDays(data.DaysInPhase, GetVanillaFertilizerSpeedBoost(fertilizerQid));
        int extraHarvests = CountHarvestsInHorizon(fastDays, data.RegrowDays, horizon) - CountHarvestsInHorizon(baseDays, data.RegrowDays, horizon);
        if (extraHarvests <= 0)
            return 0;

        double perHarvest = EstimateHarvestValue(resolvedSeedId, data);
        if (perHarvest <= 0)
            return 0;
        if (data.RegrowDays <= 0)
            perHarvest -= GrownChildEconomyService.GetRealSeedUnitPrice(resolvedSeedId, isJojaMart: false, owner: null);

        return Math.Max(0, (int)Math.Floor(extraHarvests * perHarvest));
    }

    /// <summary>
    /// v9.4.1 Gold one seed bought today is expected to earn on its plot, seed price already paid: one harvest for
    /// single-harvest crops, every regrowth before the horizon for the others. 0 or less = not a good buy today.
    /// </summary>
    internal static int EstimateSeedProfit(string? resolvedSeedId, int seedPrice, bool longHorizon)
    {
        if (string.IsNullOrWhiteSpace(resolvedSeedId) || !Crop.TryGetData(resolvedSeedId, out CropData? data) || data?.DaysInPhase == null || data.DaysInPhase.Count == 0)
            return 0;

        int growDays = SimulateVanillaGrowthDays(data.DaysInPhase, 0f);
        int harvests = CountHarvestsInHorizon(growDays, data.RegrowDays, GetSpeedGroHorizonDays(data, longHorizon));
        if (data.RegrowDays <= 0)
            harvests = Math.Min(1, harvests);
        return (int)Math.Floor(harvests * EstimateHarvestValue(resolvedSeedId, data)) - seedPrice;
    }

    /// <summary>Store value of one average harvest (normal quality) of this crop, 0 when it cannot be valued.</summary>
    private static double EstimateHarvestValue(string resolvedSeedId, CropData data)
    {
        int unitValue = 0;
        try
        {
            if (!string.IsNullOrWhiteSpace(data.HarvestItemId)
                && ItemRegistry.Create(data.HarvestItemId, 1, allowNull: true) is StardewValley.Object produce)
            {
                unitValue = produce.sellToStorePrice();
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][SpeedGro] Could not value harvest of '{resolvedSeedId}': {ex.Message}", LogLevel.Trace);
        }
        if (unitValue <= 0)
            return 0;

        double avgStack = Math.Max(1.0, (data.HarvestMinStack + Math.Max(data.HarvestMinStack, data.HarvestMaxStack)) / 2.0)
            + Math.Clamp(data.ExtraHarvestChance, 0.0, 0.9);
        return unitValue * avgStack;
    }

    /// <summary>True when one unit of this fertilizer on this seed pays back comfortably more than it costs.</summary>
    internal static bool IsSpeedGroWorthwhile(string? resolvedSeedId, string fertilizerQid, bool longHorizon)
    {
        int cost = GetSpeedGroReferenceCost(fertilizerQid);
        return cost > 0 && EstimateSpeedGroExtraValue(resolvedSeedId, fertilizerQid, longHorizon) >= cost * SpeedGroProfitMarginFactor;
    }

    /// <summary>
    /// Applies one owned Speed-Gro to soil that is about to receive <paramref name="resolvedSeedId"/> (call BEFORE the crop
    /// is set and <see cref="HoeDirt.applySpeedIncreases"/> runs). Never replaces any fertilizer already in the soil
    /// (the player's or the child's previous one, which vanilla keeps for the next crop). One unit is consumed only when
    /// it is really applied. Returns true when the profile changed (caller saves it).
    /// </summary>
    internal static bool TryApplyOwnedSpeedGro(GrownChildProfile? profile, HoeDirt? dirt, string? resolvedSeedId, bool longHorizon)
    {
        if (profile == null || dirt == null || string.IsNullOrWhiteSpace(resolvedSeedId) || dirt.HasFertilizer())
            return false;
        if (profile.BackpackItems == null || profile.BackpackItems.Count == 0)
            return false;

        for (int i = 0; i < SpeedGroPreferenceOrder.Length; i++)
        {
            string qid = SpeedGroPreferenceOrder[i];
            if (profile.GetMaterialCountInBackpack(qid) <= 0)
                continue;
            if (!IsSpeedGroWorthwhile(resolvedSeedId, qid, longHorizon))
                continue;
            if (!dirt.CanApplyFertilizer(qid))
                return false;
            if (!profile.ConsumeMaterialFromBackpack(qid, 1))
                continue;
            dirt.fertilizer.Value = qid;
            return true;
        }
        return false;
    }
}
