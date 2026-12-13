using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildEconomyService
{
    /// <summary>
    /// v8.9.7 Exact Stardew Valley 1.6 vanilla sale price helper (0 artificial floors, 0 fake multipliers):
    /// rolls realistic quality based on growth stage (farmer without profession bonus), creates the real
    /// Item via ItemRegistry.Create(qualifiedItemId, 1, quality), and returns sample.sellToStorePrice() + DisplayName.
    /// </summary>
    public static int ResolveExactItemSalePrice(
        string qualifiedItemId,
        int growthStage,
        out string displayName,
        out int quality,
        int? explicitQuality = null)
    {
        displayName = I18n.Get("grown_child.ledger.kind.sale_crop");
        if (explicitQuality.HasValue)
        {
            quality = explicitQuality.Value is 0 or 1 or 2 or 4 ? explicitQuality.Value : 0;
        }
        else
        {
            double roll = Game1.random.NextDouble();
            if (growthStage >= 4)
                quality = roll < 0.28 ? 2 : (roll < 0.70 ? 1 : 0);
            else if (growthStage >= 3)
                quality = roll < 0.12 ? 2 : (roll < 0.45 ? 1 : 0);
            else
                quality = roll < 0.22 ? 1 : 0;
        }

        if (string.IsNullOrWhiteSpace(qualifiedItemId))
            return 0;

        try
        {
            string qid = ItemRegistry.QualifyItemId(qualifiedItemId) ?? qualifiedItemId;
            Item? sample = ItemRegistry.Create(qid, 1, quality, allowNull: true);
            if (sample != null)
            {
                if (!string.IsNullOrWhiteSpace(sample.DisplayName))
                    displayName = sample.DisplayName;
                int exactStorePrice = sample.sellToStorePrice();
                if (exactStorePrice > 0)
                    return exactStorePrice;
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Could not resolve store price for '{qualifiedItemId}': {ex.Message}", LogLevel.Trace);
        }

        return 0;
    }

    /// <summary>
    /// v8.9.3/v8.9.7 Batch harvest sale credited when the Farmer child physically walks their full basket
    /// to the nearest Shipping Bin on Farm (or flushed silently on DayEnding if the player sleeps first).
    /// Uses 100% exact Stardew Valley vanilla sellToStorePrice() for every harvested unit.
    /// </summary>
    public int RecordBatchHarvestSale(
        GameLocation? farm,
        NPC? npc,
        GrownChildProfile profile,
        Farmer? owner,
        IReadOnlyList<string> qualifiedCropIds,
        ulong gameTick,
        bool forceBubble = false)
    {
        if (!Context.IsMainPlayer || profile == null || !IsEconomyEnabled() || qualifiedCropIds == null || qualifiedCropIds.Count == 0)
            return 0;

        int totalEarned = 0;
        var cropCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (string qid in qualifiedCropIds)
        {
            if (string.IsNullOrWhiteSpace(qid))
                continue;

            int exactPrice = ResolveExactItemSalePrice(qid, profile.GrowthStage, out string cropName, out _);
            if (exactPrice <= 0)
                continue;

            totalEarned += exactPrice;
            cropCounts[cropName] = (cropCounts.TryGetValue(cropName, out int prev) ? prev : 0) + 1;
        }

        int totalCount = cropCounts.Values.Sum();
        if (totalEarned <= 0 || totalCount <= 0)
            return 0;

        profile.SavingsGold += totalEarned;
        profile.TotalGoldEarned += totalEarned;
        profile.TotalCropsHarvested += totalCount;

        string detailText;
        if (cropCounts.Count == 1)
        {
            var only = cropCounts.First();
            detailText = only.Value > 1 ? $"{only.Value}x {only.Key}" : only.Key;
        }
        else
        {
            detailText = $"{totalCount}x {I18n.Get("grown_child.ledger.kind.sale_crop")}";
        }

        EvaluateGrowthStageProgression(profile, announce: true);
        RecordLedgerTransaction(profile, totalEarned, "sale_crop", detailText, notifyParentIfSale: true);

        if (npc != null && farm != null)
        {
            try
            {
                if (Game1.currentLocation == farm)
                {
                    farm.playSound("Ship");
                    farm.playSound("coin");
                }
                npc.doEmote(20);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Crop sale feedback failed for '{npc.Name}': {ex.Message}", LogLevel.Trace);
            }

            if (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
            {
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get("grown_child.economy.sold_crops", new
                {
                    gold = totalEarned.ToString("N0"),
                    savings = profile.SavingsGold.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
                BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4400, isPrioritySpeech: forceBubble);
            }
        }

        ArmBigCottageUpgradePromptIfEligible();
        return totalEarned;
    }

    public int RecordHarvestSale(
        GameLocation? farm,
        NPC? npc,
        GrownChildProfile profile,
        Farmer? owner,
        string qualifiedCropId,
        ulong gameTick,
        bool forceBubble = false)
    {
        if (!Context.IsMainPlayer || profile == null || !IsEconomyEnabled())
            return 0;

        int earned = ResolveExactItemSalePrice(qualifiedCropId, profile.GrowthStage, out string cropDisplayName, out _);
        if (earned <= 0)
            return 0;

        profile.SavingsGold += earned;
        profile.TotalGoldEarned += earned;
        profile.TotalCropsHarvested++;

        EvaluateGrowthStageProgression(profile, announce: true);
        RecordLedgerTransaction(profile, earned, "sale_crop", cropDisplayName, notifyParentIfSale: true);

        if (npc != null && farm != null)
        {
            try
            {
                Vector2 bin = GrownChildMiniFarmService.FindNearestShippingBinTile(farm, npc.Tile);
                if (bin != Vector2.Zero && Vector2.Distance(npc.Tile, bin) <= 18f)
                {
                    npc.faceGeneralDirection(bin * 64f);
                }
                if (Game1.currentLocation == farm)
                    farm.playSound("coin");
                npc.doEmote(20);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Single crop sale feedback failed for '{npc.Name}': {ex.Message}", LogLevel.Trace);
            }

            if (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
            {
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get("grown_child.economy.sold_crops", new
                {
                    gold = earned.ToString("N0"),
                    savings = profile.SavingsGold.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4200);
                BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4200, isPrioritySpeech: forceBubble);
            }
        }

        ArmBigCottageUpgradePromptIfEligible();
        return earned;
    }

    /// <summary>
    /// v8.3.0 Ships all real fish physically caught in profile.FishBasketIds at their exact Stardew Valley
    /// Item.sellToStorePrice() preserving each fish's real quality (0 artificial floors).
    /// </summary>
    public int RecordFishBasketSale(
        GameLocation? farm,
        NPC? npc,
        GrownChildProfile profile,
        Farmer? owner,
        ulong gameTick,
        bool forceBubble)
    {
        if (!Context.IsMainPlayer || profile == null || !IsEconomyEnabled())
            return 0;
        if (profile.FishBasketIds == null || profile.FishBasketIds.Count == 0)
            return 0;

        var rawItems = new List<string>(profile.FishBasketIds);
        profile.FishBasketIds.Clear();

        var resolvedFish = new List<(string DisplayName, int UnitPrice)>(rawItems.Count);
        foreach (string entry in rawItems)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            string[] parts = entry.Split('|');
            string qid = parts[0].Trim();
            int quality = (parts.Length > 1 && int.TryParse(parts[1], out int q)) ? Math.Clamp(q, 0, 4) : 0;

            try
            {
                var sample = ItemRegistry.Create(qid, 1, quality, allowNull: true);
                if (sample == null)
                    continue;
                int unitPrice = Math.Max(0, sample.sellToStorePrice());
                if (unitPrice <= 0)
                    continue;
                string disp = sample.DisplayName ?? sample.Name ?? qid;
                resolvedFish.Add((disp, unitPrice));
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Could not resolve basket fish '{qid}': {ex.Message}", LogLevel.Trace);
            }
        }

        // SDV 1.6 Fish Smoker effect: double sell price on the top 3 most valuable fish sold per day
        // v9.1.1 (Q10): no phantom bonus if the player picked up the child's Fish Smoker
        bool hasFishSmoker = profile.PurchasedItemIds != null
            && profile.PurchasedItemIds.Contains("fisher_fish_smoker", StringComparer.OrdinalIgnoreCase)
            && GrownChildFisherService.HasPhysicalOwnedCatalogMachine(profile, smoker: true);
        int alreadySmokedToday = !string.IsNullOrWhiteSpace(profile.ChildNpcId)
            && _smokedFishSoldTodayByChild.TryGetValue(profile.ChildNpcId, out int sc) ? sc : 0;
        int smokerSlotsLeft = hasFishSmoker ? Math.Max(0, 3 - alreadySmokedToday) : 0;
        if (smokerSlotsLeft > 0 && resolvedFish.Count > 1)
            resolvedFish.Sort((a, b) => b.UnitPrice.CompareTo(a.UnitPrice));

        int totalEarned = 0;
        int smokedNow = 0;
        var countsByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < resolvedFish.Count; i++)
        {
            var fish = resolvedFish[i];
            int finalPrice = fish.UnitPrice;
            if (smokerSlotsLeft > 0)
            {
                finalPrice = fish.UnitPrice * 2;
                smokerSlotsLeft--;
                smokedNow++;
            }
            totalEarned += finalPrice;
            countsByName[fish.DisplayName] = countsByName.TryGetValue(fish.DisplayName, out int c) ? c + 1 : 1;
        }

        if (smokedNow > 0 && !string.IsNullOrWhiteSpace(profile.ChildNpcId))
            _smokedFishSoldTodayByChild[profile.ChildNpcId] = alreadySmokedToday + smokedNow;

        if (totalEarned <= 0)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return 0;
        }

        string detailText = string.Join(", ", countsByName
            .OrderByDescending(kv => kv.Value)
            .Take(3)
            .Select(kv => $"{kv.Value}x {kv.Key}"));

        profile.SavingsGold += totalEarned;
        profile.TotalGoldEarned += totalEarned;
        EvaluateGrowthStageProgression(profile, announce: true);
        RecordLedgerTransaction(profile, totalEarned, "sale_fish", detailText, notifyParentIfSale: true);

        if (npc != null && farm != null)
        {
            try
            {
                if (Game1.currentLocation == farm)
                {
                    farm.playSound("Ship");
                    farm.playSound("coin");
                }
                npc.doEmote(20);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Fish sale feedback failed for '{npc.Name}': {ex.Message}", LogLevel.Trace);
            }

            if (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
            {
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
                string line = I18n.Get($"grown_child.fisher.sold_fish.{g}", new
                {
                    gold = totalEarned.ToString("N0"),
                    savings = profile.SavingsGold.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
                BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4400, isPrioritySpeech: forceBubble);
            }
        }

        ArmBigCottageUpgradePromptIfEligible();
        return totalEarned;
    }

    public static HashSet<string> GetAllowedSeedIdsForSeason(string? season)
    {
        return (season ?? Game1.currentSeason ?? "spring").Trim().ToLowerInvariant() switch
        {
            "summer" => new HashSet<string>(new[] { "481", "479", "484", "486", "483" }, StringComparer.OrdinalIgnoreCase),
            "fall"   => new HashSet<string>(new[] { "493", "490", "491", "489", "483" }, StringComparer.OrdinalIgnoreCase),
            "winter" => new HashSet<string>(new[] { "472", "477", "474", "745", "478", "481", "479", "484", "486", "483", "493", "490", "491", "489" }, StringComparer.OrdinalIgnoreCase),
            _        => new HashSet<string>(new[] { "472", "477", "474", "745", "478" }, StringComparer.OrdinalIgnoreCase)
        };
    }

    public static string[] GetPreferredSeedCatalog(string? season, int growthStage)
    {
        string s = (season ?? Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        bool stage3 = growthStage >= 3;
        return s switch
        {
            "summer" => stage3 ? SummerCatalogStage3 : SummerCatalogStage2,
            "fall"   => stage3 ? FallCatalogStage3   : FallCatalogStage2,
            "winter" => WinterIndoorCatalog,
            _        => stage3 ? SpringCatalogStage3 : SpringCatalogStage2
        };
    }

    public static int GetRealSeedUnitPrice(string unqualifiedSeedId, bool isJojaMart, Farmer? owner)
    {
        string clean = GrownChildMiniFarmService.UnqualifySeedId(unqualifiedSeedId);
        int basePrice = FallbackSeedPrices.TryGetValue(clean, out int fb) ? fb : 40;
        try
        {
            string qid = ItemRegistry.QualifyItemId(clean) ?? $"(O){clean}";
            Item? item = ItemRegistry.Create(qid, 1);
            if (item != null && item.salePrice() > 0)
            {
                basePrice = item.salePrice();
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Could not resolve seed price for '{clean}', using fallback {basePrice}g: {ex.Message}", LogLevel.Trace);
        }

        if (isJojaMart)
        {
            bool isJojaMember = owner?.hasOrWillReceiveMail("JojaMember") == true
                || Game1.MasterPlayer?.hasOrWillReceiveMail("JojaMember") == true;
            if (!isJojaMember)
                basePrice = (int)Math.Round(basePrice * 1.25);
        }
        return Math.Max(10, basePrice);
    }

    private readonly Dictionary<string, int> _lastSavingNextSeasonBubbleDayByChild = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// v8.3.0 Realistic Crop Maturity Engine (100% driven by Stardew Valley 1.6 Crop.TryGetData):
    /// Returns true ONLY when the seed can mature before the season ends (or survives into the next season,
    /// such as Summer -> Fall Wheat), or when planted inside an Indoor Garden Pot (never withers).
    /// </summary>
    public static bool CanSeedMatureBeforeSeasonEnd(string rawSeedId, string? season, int dayOfMonth, bool isIndoorPot, GameLocation? territoryLoc = null)
    {
        if (string.IsNullOrWhiteSpace(rawSeedId))
            return false;
        if (isIndoorPot || GrownChildTerritoryHelper.IsAllSeasonTerritory(territoryLoc))
            return true;

        string normSeason = (season ?? Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        if (normSeason == "winter")
            return false;

        Season curSeasonEnum = normSeason switch
        {
            "summer" => Season.Summer,
            "fall" => Season.Fall,
            _ => Season.Spring
        };
        Season nextSeasonEnum = curSeasonEnum switch
        {
            Season.Spring => Season.Summer,
            Season.Summer => Season.Fall,
            _ => Season.Winter
        };

        int clampedDay = Math.Clamp(dayOfMonth, 1, 28);
        int daysRemainingInSeason = Math.Max(0, 28 - clampedDay);

        string cleanSeedId = GrownChildMiniFarmService.UnqualifySeedId(Crop.ResolveSeedId(rawSeedId, territoryLoc ?? Game1.getFarm()));
        if (string.IsNullOrWhiteSpace(cleanSeedId)
            || !Crop.TryGetData(cleanSeedId, out var cropData)
            || cropData == null)
        {
            return false;
        }

        if (cropData.Seasons == null || !cropData.Seasons.Contains(curSeasonEnum))
            return false;

        int growthDays = 0;
        if (cropData.DaysInPhase != null)
        {
            foreach (int phaseDays in cropData.DaysInPhase)
            {
                if (phaseDays > 0 && phaseDays < 99999)
                    growthDays += phaseDays;
            }
        }
        if (growthDays <= 0)
            growthDays = 6;

        bool survivesNextSeason = nextSeasonEnum != Season.Winter
            && cropData.Seasons.Contains(nextSeasonEnum);
        int availableWindowDays = survivesNextSeason
            ? daysRemainingInSeason + 28
            : daysRemainingInSeason;

        return growthDays <= availableWindowDays;
    }

    public static bool HasAnyMaturableSeedInCatalog(string? season, int growthStage, int dayOfMonth, bool isIndoorPot, GameLocation? territoryLoc = null)
    {
        if (isIndoorPot || GrownChildTerritoryHelper.IsAllSeasonTerritory(territoryLoc))
            return true;

        string[] catalog = GetPreferredSeedCatalog(season, growthStage);
        foreach (string sid in catalog)
        {
            string clean = GrownChildMiniFarmService.UnqualifySeedId(sid);
            if (string.Equals(clean, "486", StringComparison.OrdinalIgnoreCase) && growthStage < 3)
                continue;
            if (CanSeedMatureBeforeSeasonEnd(clean, season, dayOfMonth, isIndoorPot: false, territoryLoc))
                return true;
        }
        return false;
    }

    public static int GetCheapestMaturableSeasonalSeedPrice(
        string? season,
        int growthStage,
        int dayOfMonth,
        bool isIndoorPot,
        bool isJojaMart = false,
        Farmer? owner = null,
        GameLocation? territoryLoc = null)
    {
        bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(territoryLoc);
        string effectiveSeason = allSeason && string.Equals(season, "winter", StringComparison.OrdinalIgnoreCase)
            ? "summer"
            : (season ?? Game1.currentSeason ?? "spring");
        string[] catalog = GetPreferredSeedCatalog(effectiveSeason, growthStage);
        int cheapest = int.MaxValue;
        foreach (string sid in catalog)
        {
            string clean = GrownChildMiniFarmService.UnqualifySeedId(sid);
            if (string.Equals(clean, "486", StringComparison.OrdinalIgnoreCase) && growthStage < 3)
                continue;
            if (!CanSeedMatureBeforeSeasonEnd(clean, effectiveSeason, dayOfMonth, isIndoorPot, territoryLoc))
                continue;
            int p = GetRealSeedUnitPrice(clean, isJojaMart, owner);
            if (p < cheapest)
                cheapest = p;
        }
        return cheapest;
    }

    public static int GetMaturableSeasonalSeedsCount(GrownChildProfile? profile, string? season, int dayOfMonth, bool isIndoorPot, GameLocation? territoryLoc = null)
    {
        if (profile?.SeedInventory == null || profile.SeedInventory.Count == 0)
            return 0;

        bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(territoryLoc);
        string lookupSeason = isIndoorPot
            ? "winter"
            : (allSeason ? "winter" : (season ?? Game1.currentSeason ?? "spring"));
        var allowed = allSeason ? null : GetAllowedSeedIdsForSeason(lookupSeason);
        int total = 0;
        foreach (var kv in profile.SeedInventory)
        {
            if (kv.Value <= 0)
                continue;
            string clean = GrownChildMiniFarmService.UnqualifySeedId(kv.Key);
            if (allowed != null && !allowed.Contains(clean))
                continue;
            if (!CanSeedMatureBeforeSeasonEnd(clean, season, dayOfMonth, isIndoorPot, territoryLoc))
                continue;
            total += kv.Value;
        }
        return total;
    }

    public static string GetNextSeasonName(string? season)
    {
        return (season ?? Game1.currentSeason ?? "spring").Trim().ToLowerInvariant() switch
        {
            "spring" => "summer",
            "summer" => "fall",
            "fall" => "winter",
            _ => "spring"
        };
    }

    public void TryEmitSavingForNextSeasonBubble(
        GameLocation? loc,
        NPC? npc,
        GrownChildProfile? profile,
        Farmer? owner,
        ulong gameTick,
        bool forceBubble = false)
    {
        if (loc == null || npc == null || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return;

        int today = Game1.Date.TotalDays;
        if (!forceBubble
            && _lastSavingNextSeasonBubbleDayByChild.TryGetValue(profile.ChildNpcId, out int lastDay)
            && lastDay == today)
        {
            return;
        }

        bool playerNearby = forceBubble || Game1.getOnlineFarmers().Any(f =>
            f?.currentLocation != null
            && ReferenceEquals(f.currentLocation, loc)
            && Vector2.Distance(f.Tile, npc.Tile) <= 14f);
        if (!playerNearby)
            return;

        if (!forceBubble && !BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            return;

        _lastSavingNextSeasonBubbleDayByChild[profile.ChildNpcId] = today;
        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string line = I18n.Get($"grown_child.economy.saving_for_next_season.{g}", new
        {
            parentTitle,
            childName = profile.DisplayName,
            savings = profile.SavingsGold.ToString("N0")
        });
        npc.doEmote(32);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4400, isPrioritySpeech: forceBubble);
    }

    public static int GetCheapestSeasonalSeedPrice(string? season = null, bool isJojaMart = false, Farmer? owner = null)
    {
        string[] catalog = GetPreferredSeedCatalog(season, growthStage: 2);
        int cheapest = int.MaxValue;
        foreach (string sid in catalog)
        {
            int p = GetRealSeedUnitPrice(sid, isJojaMart, owner);
            if (p < cheapest) cheapest = p;
        }
        return cheapest == int.MaxValue ? 20 : cheapest;
    }

    public bool TryRecordSeedShopExpense(NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        return TryPurchaseRealSeasonalSeeds(npc, profile, owner, GrownChildTerritoryHelper.ResolveTerritoryLocation(profile), gameTick, out _, out int spent, out _, forceForQa: false) && spent > 0;
    }

    public int TryRecordSeedShopExpenseWithAmount(NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick, bool forceForQa = false)
    {
        TryPurchaseRealSeasonalSeeds(npc, profile, owner, GrownChildTerritoryHelper.ResolveTerritoryLocation(profile), gameTick, out _, out int spent, out _, forceForQa: forceForQa);
        return spent;
    }

    /// <summary>
    /// v8.9.0 Faithful real-price seed shopping in Pierre's (SeedShop) or JojaMart:
    /// buys ONLY what profile.SavingsGold can actually pay for, stocks profile.SeedInventory,
    /// deducts exact gold into RecentLedger, and never conjures free seeds.
    /// </summary>
    public bool TryPurchaseRealSeasonalSeeds(
        NPC? npc,
        GrownChildProfile profile,
        Farmer? owner,
        GameLocation? farm,
        ulong gameTick,
        out int boughtQty,
        out int totalSpent,
        out string seedSummary,
        bool forceForQa = false)
    {
        boughtQty = 0;
        totalSpent = 0;
        seedSummary = string.Empty;

        if (!Context.IsMainPlayer || profile == null || !IsEconomyEnabled())
            return false;
        if (!forceForQa && _didSeedSpendToday.Contains(profile.ChildNpcId))
            return false;

        string curSeason = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(farm);
        bool isWinter = curSeason == "winter";
        bool isIndoorMode = !allSeason && (isWinter || GrownChildMiniFarmService.ShouldUseIndoorPots(farm, profile));
        bool isJoja = npc?.currentLocation != null
            && string.Equals(npc.currentLocation.NameOrUniqueName, "JojaMart", StringComparison.OrdinalIgnoreCase);

        int maxPlots = isIndoorMode
            ? 4
            : (farm != null && profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty
                ? Math.Max(4, GrownChildMiniFarmService.GetSafeMiniFarmTiles(farm, profile).Count)
                : Math.Max(4, GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(profile)));
        int alreadyPlanted = 0;
        if (isIndoorMode && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
            alreadyPlanted = GrownChildMiniFarmService.GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId)
                .Count(p => p.Pot.hoeDirt.Value?.crop != null && !p.Pot.hoeDirt.Value.crop.dead.Value);
        }
        else if (farm != null)
        {
            alreadyPlanted = GrownChildMiniFarmService.CountActivePlantedPlotsInZone(farm, profile, new List<Vector2>());
        }

        profile.SeedInventory ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int alreadyInBag = GetMaturableSeasonalSeedsCount(profile, curSeason, Game1.dayOfMonth, isIndoorMode, farm);
        int needed = Math.Max(0, maxPlots - alreadyPlanted - alreadyInBag);
        if (needed <= 0 && !forceForQa)
            return false;

        int desiredQty = Math.Clamp(needed > 0 ? needed : 2, 1, Math.Max(4, maxPlots));
        string catalogSeason = isIndoorMode
            ? "winter"
            : (allSeason && isWinter ? "summer" : curSeason);
        string[] catalog = GetPreferredSeedCatalog(catalogSeason, profile.GrowthStage);

        // v8.3.0/v8.4.0 Strict Realistic Maturity Filter + High-Value Profit Priority:
        // Only consider seeds that can genuinely mature before season end (or all-season on IslandWest / Indoor Pots).
        var pricedCatalog = catalog
            .Select((sid, idx) => (SeedId: GrownChildMiniFarmService.UnqualifySeedId(sid), Price: GetRealSeedUnitPrice(sid, isJoja, owner), Order: idx))
            .Where(x => CanSeedMatureBeforeSeasonEnd(x.SeedId, catalogSeason, Game1.dayOfMonth, isIndoorPot: isIndoorMode, territoryLoc: farm)
                && (!allSeason || farm == null || farm.CanPlantSeedsHere(x.SeedId, 0, 0, isGardenPot: false, out _)))
            .OrderByDescending(x => x.Price)
            .ThenBy(x => x.Order)
            .ToList();

        if (pricedCatalog.Count == 0)
        {
            // No outdoor seed can mature before season end -> save gold for Day 1 of the next season!
            TryEmitSavingForNextSeasonBubble(npc?.currentLocation, npc, profile, owner, gameTick, forceBubble: forceForQa);
            return false;
        }

        var boughtCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        bool starfruitAllowed = profile.GrowthStage >= 3 && profile.SavingsGold >= 1200;

        foreach (var entry in pricedCatalog)
        {
            if (boughtQty >= desiredQty)
                break;
            if (string.Equals(entry.SeedId, "486", StringComparison.OrdinalIgnoreCase) && !starfruitAllowed)
                continue;
            if (profile.SavingsGold < entry.Price)
                continue;

            int canAfford = profile.SavingsGold / entry.Price;
            int remainingNeeded = desiredQty - boughtQty;
            int take = Math.Min(canAfford, remainingNeeded);
            if (take <= 0)
                continue;

            int spend = take * entry.Price;
            profile.SavingsGold -= spend;
            totalSpent += spend;
            boughtQty += take;
            profile.SeedInventory[entry.SeedId] = (profile.SeedInventory.TryGetValue(entry.SeedId, out int cur) ? cur : 0) + take;
            boughtCounts[entry.SeedId] = (boughtCounts.TryGetValue(entry.SeedId, out int bc) ? bc : 0) + take;
        }

        if (boughtQty <= 0)
        {
            // Cannot afford even 1 seed -> realistic bubble, NEVER gift free seeds!
            if (npc?.currentLocation != null && (forceForQa || !_didCantAffordBubbleToday.Contains(profile.ChildNpcId)))
            {
                _didCantAffordBubbleToday.Add(profile.ChildNpcId);
                if (forceForQa || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(npc.currentLocation, npc, gameTick))
                {
                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                    string sadLine = I18n.Get("grown_child.economy.cant_afford_seeds", new
                    {
                        savings = profile.SavingsGold.ToString("N0"),
                        parentTitle,
                        childName = profile.DisplayName
                    });
                    npc.doEmote(28);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, sadLine, 4400);
                    BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4400, isPrioritySpeech: forceForQa);
                }
            }
            ArmParentLoanOrRepaymentIfEligible();
            return false;
        }

        _didSeedSpendToday.Add(profile.ChildNpcId);
        profile.HasBoughtSeedsThisSeason = true;
        profile.LastSeedPurchaseSeason = curSeason;

        var topEntry = boughtCounts.OrderByDescending(kv => kv.Value).First();
        string primarySeedName = topEntry.Key;
        try
        {
            Item? sample = ItemRegistry.Create(ItemRegistry.QualifyItemId(topEntry.Key) ?? $"(O){topEntry.Key}", 1);
            if (!string.IsNullOrWhiteSpace(sample?.DisplayName))
                primarySeedName = sample.DisplayName;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Could not resolve seed display name for '{topEntry.Key}': {ex.Message}", LogLevel.Trace);
        }

        if (boughtCounts.Count == 1)
        {
            seedSummary = $"{boughtQty}x {primarySeedName}";
        }
        else
        {
            string seasonLabel = I18n.Get($"grown_child.season.{curSeason}");
            seedSummary = I18n.Get("grown_child.economy.seeds_mixed_summary", new
            {
                qty = boughtQty.ToString(),
                season = seasonLabel
            });
        }

        RecordLedgerTransaction(profile, -totalSpent, "buy_seeds", seedSummary, notifyParentIfSale: false);

        try { npc?.currentLocation?.playSound("coin"); }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Seed purchase sound failed: {ex.Message}", LogLevel.Trace);
        }

        if (npc?.currentLocation != null && (forceForQa || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(npc.currentLocation, npc, gameTick)))
        {
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string line = I18n.Get("grown_child.economy.bought_seeds_real", new
            {
                qty = boughtQty.ToString(),
                seedName = primarySeedName,
                gold = totalSpent.ToString("N0"),
                savings = profile.SavingsGold.ToString("N0"),
                parentTitle,
                childName = profile.DisplayName
            });
            npc.doEmote(32);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4400, isPrioritySpeech: forceForQa);
        }

        return true;
    }

    public bool TryPerformAutonomousPurchase(GrownChildProfile profile, bool bypassCooldown, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent || !IsEconomyEnabled())
        {
            report = "Economy disabled or child is not independent yet.";
            return false;
        }

        profile.PurchasedItemIds ??= new List<string>();

        if (!bypassCooldown && (Game1.Date.TotalDays - profile.LastAutonomousPurchaseTotalDay) < 3)
        {
            report = "Autonomous purchase cooldown (3 days) active.";
            return false;
        }

        // Try unpurchased affordable milestones in order; if one cannot be placed safely (e.g. crowded Farm), skip to next affordable item!
        var catalog = GetCatalogForProfile(profile);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        AutonomousPurchaseItem? boughtItem = null;
        string placementDetail = string.Empty;
        string? lastPlacementFailure = null;

        foreach (var item in catalog)
        {
            if (profile.PurchasedItemIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
                continue;
            // Prioritize Iridium Rod (7,500g at Willy's) before parent_gift_milestone (4,500g) for Stage 3+ Fisher at Tier 2
            if (string.Equals(item.Id, "parent_gift_milestone", StringComparison.OrdinalIgnoreCase)
                && profile.IsFisher
                && profile.GrowthStage >= 3
                && profile.FishingRodTier == 2
                && profile.SavingsGold < item.CostGold + GrownChildFisherService.IridiumRodCostGold)
            {
                continue;
            }
            if (profile.SavingsGold < item.CostGold)
                continue;

            if (ExecutePurchaseInWorld(profile, owner, item, out string detail))
            {
                boughtItem = item;
                placementDetail = detail;
                break;
            }
            lastPlacementFailure = $"Could not safely place '{item.Id}' ({detail})";
        }

        if (boughtItem == null)
        {
            if (!string.IsNullOrEmpty(lastPlacementFailure))
                report = $"'{profile.DisplayName}': {lastPlacementFailure}.";
            else
                report = CountActiveCatalogPurchases(profile) >= catalog.Length
                    ? $"'{profile.DisplayName}' has already purchased all {catalog.Length} personal milestones!"
                    : $"'{profile.DisplayName}' needs more savings ({profile.SavingsGold}g) for the next item.";
            return false;
        }

        var nextItem = boughtItem;

        profile.SavingsGold = Math.Max(0, profile.SavingsGold - nextItem.CostGold);
        profile.PurchasedItemIds.Add(nextItem.Id);
        profile.LastAutonomousPurchaseTotalDay = Game1.Date.TotalDays;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string itemName = I18n.Get(nextItem.LabelI18nKey);
        string ledgerKind = nextItem.Id == "parent_gift_milestone" ? "buy_gift" : "buy_decor";
        RecordLedgerTransaction(profile, -nextItem.CostGold, ledgerKind, itemName, notifyParentIfSale: false);
        string announceText = I18n.Get($"grown_child.economy.bought.{nextItem.Id}", new
        {
            parentTitle,
            childName = profile.DisplayName,
            itemName,
            cost = nextItem.CostGold.ToString(),
            savings = profile.SavingsGold.ToString()
        });

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc != null)
        {
            npc.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, announceText, 4800);
        }

        // Zero HUD toast spam: queue warm walk-over news so the child walks over to tell Mom/Dad in person!
        QueueChildNewsToShare(profile, itemName);
        report = $"'{profile.DisplayName}' bought '{nextItem.Id}' ({itemName}) for {nextItem.CostGold}g -> {placementDetail}. Remaining savings: {profile.SavingsGold}g.";
        return true;
    }

    private static bool ExecutePurchaseInWorld(
        GrownChildProfile profile,
        Farmer? owner,
        AutonomousPurchaseItem item,
        out string detail)
    {
        detail = string.Empty;
        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);

        switch (item.Id)
        {
            case "garden_scarecrow":
                if (farm == null) { detail = "Farm not found"; return false; }
                return TryPlaceMiniFarmObjectSafely(farm, profile, "(BC)8", isBigCraftable: true, out detail);

            case "garden_sprinkler":
                if (farm == null) { detail = "Farm not found"; return false; }
                return TryPlaceMiniFarmObjectSafely(farm, profile, "(O)621", isBigCraftable: false, out detail);

            case "rancher_mayo_machine":
                return TryPlaceRancherMachineSafely(profile, "(BC)24", preferBarn: false, out detail);

            case "rancher_cheese_press":
                return TryPlaceRancherMachineSafely(profile, "(BC)16", preferBarn: true, out detail);

            case "fisher_worm_bin":
                if (farm == null) { detail = "Farm not found"; return false; }
                return TryPlaceMiniFarmObjectSafely(farm, profile, "(BC)154", isBigCraftable: true, out detail);

            case "fisher_fish_smoker":
            {
                if (farm == null) { detail = "Farm not found"; return false; }
                string smokerQid = ItemRegistry.Create("(BC)FishSmoker", 1, allowNull: true) != null
                    ? "(BC)FishSmoker"
                    : "(BC)12";
                return TryPlaceMiniFarmObjectSafely(farm, profile, smokerQid, isBigCraftable: true, out detail);
            }

            case "parent_gift_milestone":
                return SendParentGiftMilestoneLetter(profile, owner, out detail);

            default:
                detail = "unknown item id";
                return false;
        }
    }

    /// <summary>v9.1.1 (Q05) Catalog id of a mini-farm equipment object bought by the child (empty for anything else).</summary>
    private static string ResolveCatalogIdForEquipment(StardewValley.Object obj)
    {
        return obj.QualifiedItemId switch
        {
            "(BC)8" => "garden_scarecrow",
            "(O)621" => "garden_sprinkler",
            "(BC)154" => "fisher_worm_bin",
            "(BC)FishSmoker" or "(BC)12" => "fisher_fish_smoker",
            _ => string.Empty
        };
    }

    /// <summary>
    /// v9.1.1 (Q05) Host-only, after a territory map change: the child's own Scarecrow / Sprinkler (and Fisher Worm Bin /
    /// Smoker) left on <paramref name="oldLoc"/> are re-placed near the new mini-farm on <paramref name="newLoc"/> with the
    /// same safe placement rules as a purchase. When no safe tile exists there, the item is "returned": its catalog cost
    /// is refunded to the child and the purchase flag cleared, so it is bought again once the new plot exists.
    /// Any held output (bait, smoked fish) is sold for the child first.
    /// </summary>
    internal static void RelocateOrReturnGardenEquipment(
        GrownChildProfile profile,
        GameLocation oldLoc,
        GameLocation newLoc,
        out int movedCount,
        out int returnedCount,
        out int refundedGold)
    {
        movedCount = 0;
        returnedCount = 0;
        refundedGold = 0;
        if (!Context.IsMainPlayer || profile == null || oldLoc?.objects == null || newLoc == null || ReferenceEquals(oldLoc, newLoc))
            return;

        var mine = new List<(Vector2 Tile, StardewValley.Object Obj, string CatalogId)>(4);
        foreach (var kv in oldLoc.objects.Pairs)
        {
            var obj = kv.Value;
            if (obj?.modData == null
                || !obj.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? oid)
                || !string.Equals(oid, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase)
                || obj.modData.ContainsKey(GrownChildEstateBuilderService.PatioMachineModDataKey))
            {
                continue;
            }
            string catalogId = ResolveCatalogIdForEquipment(obj);
            if (!string.IsNullOrEmpty(catalogId))
                mine.Add((kv.Key, obj, catalogId));
        }

        for (int i = 0; i < mine.Count; i++)
        {
            var (tile, obj, catalogId) = mine[i];
            if (obj.heldObject.Value is StardewValley.Object held && held is not StardewValley.Objects.Chest)
            {
                int heldGold = 0;
                try { heldGold = Math.Max(0, held.sellToStorePrice()) * Math.Max(1, held.Stack); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Held output value fallback on move: {ex.Message}", LogLevel.Trace); }
                if (heldGold > 0)
                {
                    profile.SavingsGold += heldGold;
                    profile.TotalGoldEarned += heldGold;
                    refundedGold += heldGold;
                }
                obj.heldObject.Value = null;
            }

            oldLoc.objects.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(oldLoc, tile.ToPoint());

            if (TryPlaceMiniFarmObjectSafely(newLoc, profile, obj.QualifiedItemId, obj.bigCraftable.Value, out string detail))
            {
                movedCount++;
                ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Moved '{profile.DisplayName}''s {catalogId} {oldLoc.NameOrUniqueName}({tile.X},{tile.Y}) -> {detail}.", LogLevel.Info);
                continue;
            }

            int cost = 0;
            foreach (var catalog in new[] { PurchaseCatalog, RancherPurchaseCatalog, FisherPurchaseCatalog })
            {
                var entry = catalog.FirstOrDefault(c => string.Equals(c.Id, catalogId, StringComparison.OrdinalIgnoreCase));
                if (entry != null)
                {
                    cost = entry.CostGold;
                    break;
                }
            }
            profile.PurchasedItemIds?.RemoveAll(id => string.Equals(id, catalogId, StringComparison.OrdinalIgnoreCase));
            profile.SavingsGold += cost;
            refundedGold += cost;
            returnedCount++;
            ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Returned '{profile.DisplayName}''s {catalogId} from '{oldLoc.NameOrUniqueName}' (no safe tile on '{newLoc.NameOrUniqueName}'): +{cost}g, will be bought again later.", LogLevel.Info);
        }

        if (refundedGold > 0)
        {
            Instance.RecordLedgerTransaction(profile, refundedGold, "equipment_returned",
                I18n.Get("grown_child.ledger.kind.equipment_returned"), notifyParentIfSale: false);
        }
    }

    private static bool TryPlaceMiniFarmObjectSafely(
        GameLocation farm,
        GrownChildProfile profile,
        string qualifiedId,
        bool isBigCraftable,
        out string detail)
    {
        detail = "no safe Farm tile near mini-farm";
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        Rectangle customRect = profile.GetCustomMiniFarmRect();
        bool useCustomZone = profile.HasCustomMiniFarmZone && customRect != Rectangle.Empty;

        if (!useCustomZone && porch == Point.Zero)
            return false;

        var candidates = new List<Vector2>(36);
        if (useCustomZone)
        {
            // v8.9.5 Custom Zone placement:
            // - Sprinkler (!isBigCraftable): prefer the exact center of the chosen rectangle first, then interior, then 1-tile immediate border.
            // - Scarecrow (isBigCraftable): prefer the 1-tile immediate border around the chosen rectangle first (saving crop slots), then center/interior.
            var interior = new List<Vector2>(customRect.Width * customRect.Height);
            var border = new List<Vector2>(2 * (customRect.Width + customRect.Height) + 4);
            Vector2 center = new(customRect.Left + (customRect.Width - 1) * 0.5f, customRect.Top + (customRect.Height - 1) * 0.5f);

            for (int y = customRect.Top; y < customRect.Bottom; y++)
            {
                for (int x = customRect.Left; x < customRect.Right; x++)
                    interior.Add(new Vector2(x, y));
            }
            interior.Sort((a, b) => Vector2.DistanceSquared(a, center).CompareTo(Vector2.DistanceSquared(b, center)));

            for (int y = customRect.Top - 1; y <= customRect.Bottom; y++)
            {
                for (int x = customRect.Left - 1; x <= customRect.Right; x++)
                {
                    bool onBorder = x == customRect.Left - 1 || x == customRect.Right || y == customRect.Top - 1 || y == customRect.Bottom;
                    if (onBorder)
                        border.Add(new Vector2(x, y));
                }
            }
            border.Sort((a, b) => Vector2.DistanceSquared(a, center).CompareTo(Vector2.DistanceSquared(b, center)));

            if (isBigCraftable)
            {
                candidates.AddRange(border);
                candidates.AddRange(interior);
            }
            else
            {
                candidates.AddRange(interior);
                candidates.AddRange(border);
            }
        }
        else
        {
            // Candidate ring adjacent to automatic mini-farm (never blocking the exact porch door column porch.X, porch.Y)
            var offsets = new[]
            {
                new Point(-3, 1), new Point(3, 1), new Point(-3, 2), new Point(3, 2),
                new Point(-2, 1), new Point(2, 1), new Point(-1, 2), new Point(1, 2),
                new Point(-2, 3), new Point(2, 3), new Point(-1, 3), new Point(1, 3)
            };
            foreach (var off in offsets)
                candidates.Add(new Vector2(porch.X + off.X, porch.Y + off.Y));
        }

        Point mainHouseEntry = farm is Farm mainFarm ? mainFarm.GetMainFarmHouseEntry() : Point.Zero;
        Vector2 shippingBinTile = GrownChildMiniFarmService.FindNearestShippingBinTile(farm, porch != Point.Zero ? porch.ToVector2() : Vector2.Zero);

        foreach (var tile in candidates)
        {
            if (porch != Point.Zero && (int)tile.X == porch.X && (int)tile.Y >= porch.Y && (int)tile.Y <= porch.Y + 1)
                continue;

            int x = (int)tile.X;
            int y = (int)tile.Y;
            if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || farm.getBuildingAt(tile) != null)
                continue;
            if (mainHouseEntry != Point.Zero && Math.Abs(x - mainHouseEntry.X) <= 1 && y >= mainHouseEntry.Y && y <= mainHouseEntry.Y + 2)
                continue;
            if (shippingBinTile != Vector2.Zero && Vector2.DistanceSquared(tile, shippingBinTile) <= 2.25f)
                continue;
            if (farm.warps != null && farm.warps.Any(w => w != null && Math.Abs(w.X - x) <= 1 && Math.Abs(w.Y - y) <= 1))
                continue;
            bool blocksBuildingDoor = false;
            if (farm.buildings != null)
            {
                foreach (var b in farm.buildings)
                {
                    if (b == null) continue;
                    int hx = b.tileX.Value + b.humanDoor.X;
                    int hy = b.tileY.Value + b.humanDoor.Y + 1;
                    if (b.humanDoor.X >= 0 && Math.Abs(x - hx) <= 1 && y >= hy - 1 && y <= hy + 1)
                    {
                        blocksBuildingDoor = true;
                        break;
                    }
                    int ax = b.tileX.Value + b.animalDoor.X;
                    int ay = b.tileY.Value + b.animalDoor.Y + 1;
                    if (b.animalDoor.X >= 0 && Math.Abs(x - ax) <= 1 && y >= ay - 1 && y <= ay + 1)
                    {
                        blocksBuildingDoor = true;
                        break;
                    }
                }
            }
            if (blocksBuildingDoor)
                continue;
            if (farm.resourceClumps != null && farm.resourceClumps.Any(rc => rc != null && rc.occupiesTile(x, y)))
                continue;
            if (farm.objects.ContainsKey(tile) || farm.largeTerrainFeatures.Any(ltf => ltf != null && ltf.getBoundingBox().Contains(x * 64 + 32, y * 64 + 32)))
                continue;
            if (farm.IsTileOccupiedBy(tile, CollisionMask.Buildings | CollisionMask.Furniture | CollisionMask.Objects))
                continue;
            if (farm.terrainFeatures.TryGetValue(tile, out var tf))
            {
                // Allow placing on empty owned HoeDirt only if no crop is growing there; never touch player terrain features
                if (tf is StardewValley.TerrainFeatures.HoeDirt hd)
                {
                    if (!hd.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? ownerId)
                        || !string.Equals(ownerId, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase)
                        || hd.crop != null)
                        continue;
                }
                else
                {
                    continue;
                }
            }
            if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(farm, x, y))
                continue;

            Item? created = ItemRegistry.Create(qualifiedId, 1, allowNull: true);
            if (created is not StardewValley.Object obj)
                return false;

            obj.TileLocation = tile;
            obj.modData[GrownChildMiniFarmService.MiniFarmOwnerModDataKey] = profile.ChildNpcId;
            farm.objects[tile] = obj;
            NpcActionExecutor.InvalidateWalkabilityTile(farm, new Point(x, y));
            detail = $"{qualifiedId} on Farm @ ({x},{y})";
            return true;
        }

        return false;
    }

    private static bool TryPlaceRancherMachineSafely(
        GrownChildProfile profile,
        string qualifiedBigCraftableId,
        bool preferBarn,
        out string detail)
    {
        detail = "no free indoor tile in cottage or ranch building";
        var targetLocations = new List<GameLocation>();

        var primaryRanch = preferBarn
            ? GrownChildRanchService.FindOwnedBarn(profile)
            : GrownChildRanchService.FindOwnedCoop(profile);
        var secondaryRanch = preferBarn
            ? GrownChildRanchService.FindOwnedCoop(profile)
            : GrownChildRanchService.FindOwnedBarn(profile);
        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);

        if (primaryRanch != null && primaryRanch.daysOfConstructionLeft.Value <= 0 && primaryRanch.GetIndoors() is GameLocation loc1)
            targetLocations.Add(loc1);
        if (cottage != null && cottage.daysOfConstructionLeft.Value <= 0 && cottage.GetIndoors() is GameLocation locC)
            targetLocations.Add(locC);
        if (secondaryRanch != null && secondaryRanch.daysOfConstructionLeft.Value <= 0 && secondaryRanch.GetIndoors() is GameLocation loc2)
            targetLocations.Add(loc2);

        foreach (var loc in targetLocations)
        {
            var backLayer = loc.map?.GetLayer("Back");
            if (backLayer == null)
                continue;

            int mapW = backLayer.LayerWidth;
            int mapH = backLayer.LayerHeight;
            bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(loc);
            bool isAnimalHouse = loc is AnimalHouse;
            Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(loc);
            int startY = isAnimalHouse ? 5 : 4; // Keep row y=4 in Coops/Barns clear in front of troughs, hay hoppers & incubators!

            for (int y = startY; y <= Math.Max(startY, mapH - 2); y++)
            {
                for (int x = 1; x <= Math.Max(2, mapW - 2); x++)
                {
                    if (isFh1 && ((x <= 6 && y <= 5) || x is 18 or 19))
                        continue;
                    if (exitTile != Point.Zero
                        ? (Math.Abs(x - exitTile.X) <= 1 && y >= exitTile.Y - 3)
                        : (y >= mapH - 4 && Math.Abs(x - (mapW / 2)) <= 2))
                        continue;

                    Vector2 tile = new(x, y);
                    if (!loc.isTileOnMap(tile))
                        continue;
                    if (loc.warps != null && loc.warps.Any(w => w != null && Math.Abs(w.X - x) <= 1 && Math.Abs(w.Y - y) <= 1))
                        continue;
                    if (isAnimalHouse
                        && (loc.doesTileHaveProperty(x, y, "Trough", "Back") != null
                            || loc.doesTileHaveProperty(x, y - 1, "Trough", "Back") != null
                            || loc.doesTileHaveProperty(x, y - 1, "Action", "Buildings") != null))
                        continue;
                    if (loc.doesTileHaveProperty(x, y, "NoFurniture", "Back") != null)
                        continue;
                    if (loc.objects.ContainsKey(tile) || loc.terrainFeatures.ContainsKey(tile))
                        continue;
                    if (loc.IsTileOccupiedBy(tile, CollisionMask.Buildings | CollisionMask.Furniture | CollisionMask.Objects | CollisionMask.Characters | CollisionMask.Farmers))
                        continue;
                    // Viewport-free layer check (also rejects null Back void tiles & Buildings2 walls!)
                    if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, x, y))
                        continue;
                    // Check loc.furniture on ALL GameLocations (including AnimalHouse, which does not inherit DecoratableLocation!)
                    Rectangle tileRect = new(x * 64, y * 64, 64, 64);
                    if (loc.furniture != null && loc.furniture.Any(f => f != null && f.GetBoundingBox().Intersects(tileRect)))
                        continue;

                    Item? created = ItemRegistry.Create(qualifiedBigCraftableId, 1, allowNull: true);
                    if (created is not StardewValley.Object obj)
                        return false;

                    obj.TileLocation = tile;
                    obj.modData[GrownChildRanchService.RanchOwnerModDataKey] = profile.ChildNpcId;
                    loc.objects[tile] = obj;
                    NpcActionExecutor.InvalidateWalkabilityTile(loc, new Point(x, y));
                    detail = $"{qualifiedBigCraftableId} in {loc.NameOrUniqueName} @ ({x},{y})";
                    return true;
                }
            }
        }

        return false;
    }

    private static bool SendParentGiftMilestoneLetter(GrownChildProfile profile, Farmer? owner, out string detail)
    {
        detail = "DynamicMailService unavailable";
        if (DynamicMailService.Instance == null)
            return false;

        string giftQid = (profile.PersonalityArchetype ?? "Cozy") switch
        {
            "Adventurous" => "(O)72",  // Diamond
            "Scholarly" => "(O)253",   // Triple Shot Espresso
            _ => "(O)220"              // Chocolate Cake
        };

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string giftName = ItemRegistry.Create(giftQid, 1)?.DisplayName ?? giftQid;
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            itemName = giftName
        };

        string title = I18n.Get("grown_child.economy.mail_gift_title", tokens);
        string body = I18n.Get("grown_child.economy.mail_gift_body", tokens);

        DynamicMailService.Instance.QueueLetter(
            profile.ChildNpcId,
            title,
            body,
            itemQualifiedId: giftQid,
            targetPlayerId: owner?.UniqueMultiplayerID ?? 0L,
            syncService: ModEntry.MultiplayerSync);

        detail = $"queued heartfelt milestone letter with {giftQid} ({giftName}) for {owner?.Name ?? "Player"}";
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // C) Stage Progression (Stage 2 -> 3 -> 4)
    // ─────────────────────────────────────────────────────────────────────────
}
