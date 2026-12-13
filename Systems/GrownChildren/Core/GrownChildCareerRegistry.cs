using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// O(1) registry of pluggable grown child career modules.
/// Ships with lightweight adapters delegating directly to Farmer (MiniFarm) and Rancher (Ranch)
/// with zero duplicated logic, while allowing future careers to plug in with a single RegisterModule call.
/// </summary>
public static class GrownChildCareerRegistry
{
    private static readonly IGrownChildCareerModule DefaultFarmerModule = new FarmerCareerModuleAdapter();
    private static readonly IGrownChildCareerModule DefaultRancherModule = new RancherCareerModuleAdapter();
    private static readonly IGrownChildCareerModule DefaultFisherModule = new FisherCareerModuleAdapter();

    private static readonly List<IGrownChildCareerModule> Modules = new()
    {
        DefaultFarmerModule,
        DefaultRancherModule,
        DefaultFisherModule
    };

    private static readonly List<string> RegisteredCareerIds = new()
    {
        DefaultFarmerModule.CareerId,
        DefaultRancherModule.CareerId,
        DefaultFisherModule.CareerId
    };

    private static readonly Dictionary<string, IGrownChildCareerModule> ById = new(StringComparer.OrdinalIgnoreCase)
    {
        [DefaultFarmerModule.CareerId] = DefaultFarmerModule,
        [DefaultRancherModule.CareerId] = DefaultRancherModule,
        [DefaultFisherModule.CareerId] = DefaultFisherModule
    };

    public static IReadOnlyList<IGrownChildCareerModule> GetAll() => Modules;

    public static IReadOnlyList<string> GetRegisteredCareerIds() => RegisteredCareerIds;

    public static bool IsValidCareerId(string? careerId)
    {
        return !string.IsNullOrWhiteSpace(careerId) && ById.ContainsKey(careerId.Trim());
    }

    public static string NormalizeCareerId(string? careerId)
    {
        if (!string.IsNullOrWhiteSpace(careerId) && ById.TryGetValue(careerId.Trim(), out var module))
            return module.CareerId;
        return DefaultFarmerModule.CareerId;
    }

    public static string GetNextCareerId(string? currentCareerId)
    {
        if (Modules.Count == 0)
            return DefaultFarmerModule.CareerId;

        string normalized = NormalizeCareerId(currentCareerId);
        int idx = -1;
        for (int i = 0; i < Modules.Count; i++)
        {
            if (string.Equals(Modules[i].CareerId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        int nextIdx = idx >= 0 ? (idx + 1) % Modules.Count : 0;
        return Modules[nextIdx].CareerId;
    }

    public static IGrownChildCareerModule ResolveById(string? careerId)
    {
        return Resolve(careerId);
    }

    public static IGrownChildCareerModule Resolve(string? careerPath)
    {
        if (!string.IsNullOrWhiteSpace(careerPath) && ById.TryGetValue(careerPath.Trim(), out var module))
            return module;
        return DefaultFarmerModule;
    }

    public static IGrownChildCareerModule Resolve(GrownChildProfile? profile)
    {
        return Resolve(profile?.CareerPath);
    }

    public static bool TryGet(string? careerPath, out IGrownChildCareerModule? module)
    {
        if (string.IsNullOrWhiteSpace(careerPath))
        {
            module = null;
            return false;
        }
        return ById.TryGetValue(careerPath.Trim(), out module);
    }

    public static void RegisterModule(IGrownChildCareerModule module)
    {
        if (module == null || string.IsNullOrWhiteSpace(module.CareerId))
            return;

        string key = module.CareerId.Trim();
        if (ById.TryGetValue(key, out var existing))
        {
            int idx = Modules.IndexOf(existing);
            if (idx >= 0)
            {
                Modules[idx] = module;
                if (idx < RegisteredCareerIds.Count)
                    RegisteredCareerIds[idx] = module.CareerId;
            }
            else
            {
                Modules.Add(module);
                RegisteredCareerIds.Add(module.CareerId);
            }
        }
        else
        {
            Modules.Add(module);
            RegisteredCareerIds.Add(module.CareerId);
        }

        ById[key] = module;
    }

    /// <summary>
    /// Zero-allocation check used by <see cref="GrownChildControlArbiter"/> to detect whether any registered
    /// career module currently holds an active physical work order for <paramref name="childNpcId"/>.
    /// </summary>
    public static bool HasAnyActivePhysicalWork(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;

        for (int i = 0; i < Modules.Count; i++)
        {
            if (Modules[i].HasActivePhysicalWork(childNpcId))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Clears any active physical work order for <paramref name="childNpcId"/> across all registered career modules.
    /// </summary>
    public static void ClearAllActiveWorkForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;

        for (int i = 0; i < Modules.Count; i++)
        {
            Modules[i].ClearActiveWorkForChild(childNpcId);
        }
    }

    /// <summary>
    /// v9.1.1 (Q08) Host-only side effects of a mid-game career change (Hub on Host, or Farmhand request applied by
    /// the Host): drops the territory work order, refreshes the branch signboard icon immediately and refunds unused
    /// seeds to savings (with a ledger line) when the new career can no longer farm, so no gold stays trapped.
    /// </summary>
    public static void ApplyHostPostCareerChangeEffects(GrownChildProfile? profile)
    {
        if (profile == null || !StardewModdingAPI.Context.IsWorldReady || !StardewModdingAPI.Context.IsMainPlayer
            || string.IsNullOrWhiteSpace(profile.ChildNpcId))
        {
            return;
        }

        GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);

        if (!GrownChildTerritoryHelper.CanPerformFarming(profile) && profile.SeedInventory != null && profile.SeedInventory.Count > 0)
        {
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            int refundedGold = 0;
            int refundedCount = 0;
            foreach (var kv in profile.SeedInventory)
            {
                if (kv.Value <= 0)
                    continue;
                string clean = GrownChildMiniFarmService.UnqualifySeedId(kv.Key);
                refundedGold += GrownChildEconomyService.GetRealSeedUnitPrice(clean, isJojaMart: false, owner) * kv.Value;
                refundedCount += kv.Value;
            }
            profile.SeedInventory.Clear();
            if (refundedGold > 0)
            {
                profile.SavingsGold += refundedGold;
                GrownChildEconomyService.Instance.RecordLedgerTransaction(
                    profile,
                    refundedGold,
                    "unused_seeds_refund",
                    I18n.Get("grown_child.ledger.kind.unused_seeds_refund"),
                    notifyParentIfSale: false);
            }
            StardewModdingAPI.LogLevel lvl = StardewModdingAPI.LogLevel.Info;
            ModEntry.ModMonitor?.Log($"[GrownChildren] Career change: refunded {refundedCount} unused seed(s) for '{profile.DisplayName}' (+{refundedGold}g).", lvl);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        bool hasSign = !string.IsNullOrWhiteSpace(profile.BranchSignLocationName);
        if (hasSign || GrownChildBranchSignService.ShouldAutoMaintainSign(profile))
            GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile, forceReplaceIfRemovedByPlayer: false);
    }

    private sealed class FarmerCareerModuleAdapter : IGrownChildCareerModule
    {
        public string CareerId => "Farmer";
        public string CareerI18nSlug => "farmer";
        public string DisplayNameI18nKey => "grown_child.career.farmer";
        public string DescriptionI18nKey => "grown_child.career.farmer.desc";
        public Color CreatorBadgeTint => new(204, 238, 194);
        public string LoanRequestDialogueKey => "grown_child.loan.request_speech_farmer";
        public string? CoreTaskId => "farming";
        public bool IsEnabled => GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableIndependentChildMiniFarm != false;

        public bool HasActivePhysicalWork(string childNpcId)
            => GrownChildMiniFarmService.Instance.HasActivePhysicalOrder(childNpcId);

        public bool HasPendingOutdoorWork(GameLocation? location, GrownChildProfile profile)
            => GrownChildMiniFarmService.HasPendingOutdoorGardenWork(location, profile);

        public Point GetWorkAnchorTile(GameLocation? location, GrownChildProfile profile)
            => GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(location, profile);

        public void ClearActiveWorkForChild(string childNpcId)
            => GrownChildMiniFarmService.Instance.ClearActiveOrderForChild(childNpcId);

        public void FlushPendingSalesBeforeSleep()
            => GrownChildMiniFarmService.Instance.FlushAllPendingBinSalesBeforeSleep();

        public bool CanSwitchAwayFromCareer(GrownChildProfile profile) => true;

        public string ResolvePreferredShopLocationName(Farmer? owner)
            => GrownChildMiniFarmService.ResolveSeedShopLocation(owner);

        public void OnCareerAssigned(GrownChildProfile profile) { }

        public bool NeedsBootstrapForaging(GrownChildProfile profile, GameLocation? territoryLoc)
            => profile != null && profile.IsFarmer && GrownChildBootstrapGoals.GardenNeedsBootstrap(profile, territoryLoc);

        public int GetBootstrapGoalReserveGold(GrownChildProfile profile, GameLocation? territoryLoc)
            => profile != null && profile.IsFarmer ? GrownChildBootstrapGoals.GetGardenGoalReserveGold(profile, territoryLoc) : 0;
    }

    private sealed class RancherCareerModuleAdapter : IGrownChildCareerModule
    {
        public string CareerId => "Rancher";
        public string CareerI18nSlug => "rancher";
        public string DisplayNameI18nKey => "grown_child.career.rancher";
        public string DescriptionI18nKey => "grown_child.career.rancher.desc";
        public Color CreatorBadgeTint => new(246, 224, 184);
        public string LoanRequestDialogueKey => "grown_child.loan.request_speech_rancher";
        public string? CoreTaskId => "ranching";
        public bool IsEnabled => GrownChildRanchService.IsRanchSystemActive();

        public bool HasActivePhysicalWork(string childNpcId)
            => GrownChildRanchService.Instance.HasActivePhysicalOrder(childNpcId);

        // v9.1.1 (Q02): a liquidated Rancher works the orchard, so its pending work / anchor are the garden's.
        public bool HasPendingOutdoorWork(GameLocation? location, GrownChildProfile profile)
            => location != null
               && profile != null
               && profile.IsIndependent
               && profile.IsRancher
               && (profile.IsLiquidatedRancher
                   ? GrownChildMiniFarmService.HasPendingOutdoorGardenWork(location, profile)
                   : GrownChildRanchService.Instance.HasActivePhysicalOrder(profile.ChildNpcId));

        public Point GetWorkAnchorTile(GameLocation? location, GrownChildProfile profile)
            => profile.IsLiquidatedRancher
                ? GrownChildMiniFarmService.GetMiniFarmWalkAnchorTile(location, profile)
                : GrownChildRanchService.GetRanchAnchorTile(profile);

        public void ClearActiveWorkForChild(string childNpcId)
            => GrownChildRanchService.Instance.ClearActiveOrderForChild(childNpcId);

        public void FlushPendingSalesBeforeSleep()
            => GrownChildRanchService.Instance.FlushAllPendingBinSalesBeforeSleep();

        public bool CanSwitchAwayFromCareer(GrownChildProfile profile)
            => GrownChildRanchService.FindOwnedCoop(profile) == null
               && GrownChildRanchService.FindOwnedBarn(profile) == null;

        public string ResolvePreferredShopLocationName(Farmer? owner) => "AnimalShop";

        public void OnCareerAssigned(GrownChildProfile profile)
        {
            if (profile != null)
                profile.RanchDeferredUntilTotalDay = 0;
        }

        public bool NeedsBootstrapForaging(GrownChildProfile profile, GameLocation? territoryLoc)
            => profile != null && profile.IsRancher && GrownChildBootstrapGoals.RancherNeedsBootstrap(profile, territoryLoc);

        public int GetBootstrapGoalReserveGold(GrownChildProfile profile, GameLocation? territoryLoc)
            => profile != null && profile.IsRancher ? GrownChildBootstrapGoals.GetRancherGoalReserveGold(profile, territoryLoc) : 0;
    }

    private sealed class FisherCareerModuleAdapter : IGrownChildCareerModule
    {
        public string CareerId => "Fisher";
        public string CareerI18nSlug => "fisher";
        public string DisplayNameI18nKey => "grown_child.career.fisher";
        public string DescriptionI18nKey => "grown_child.career.fisher.desc";
        public Color CreatorBadgeTint => new(188, 226, 244);
        public string LoanRequestDialogueKey => "grown_child.loan.request_speech_fisher";
        public string? CoreTaskId => "fishing";
        public bool IsEnabled => GrownChildFisherService.IsFisherSystemActive();

        public bool HasActivePhysicalWork(string childNpcId)
            => GrownChildFisherService.Instance.HasActivePhysicalOrder(childNpcId);

        public bool HasPendingOutdoorWork(GameLocation? location, GrownChildProfile profile)
            => profile != null
               && profile.IsIndependent
               && profile.IsFisher
               && (GrownChildFisherService.Instance.HasActivePhysicalOrder(profile.ChildNpcId)
                   || (profile.FishBasketIds != null && profile.FishBasketIds.Count > 0));

        public Point GetWorkAnchorTile(GameLocation? location, GrownChildProfile profile)
            => GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);

        public void ClearActiveWorkForChild(string childNpcId)
            => GrownChildFisherService.Instance.ClearActiveOrderForChild(childNpcId);

        public void FlushPendingSalesBeforeSleep()
            => GrownChildFisherService.Instance.FlushAllPendingBinSalesBeforeSleep();

        public bool CanSwitchAwayFromCareer(GrownChildProfile profile) => true;

        public string ResolvePreferredShopLocationName(Farmer? owner) => "FishShop";

        public void OnCareerAssigned(GrownChildProfile profile)
        {
            if (profile != null)
                profile.FishingRodTier = Math.Max(1, profile.FishingRodTier);
        }

        public bool NeedsBootstrapForaging(GrownChildProfile profile, GameLocation? territoryLoc)
            => profile != null && profile.IsFisher && GrownChildBootstrapGoals.FisherNeedsBootstrap(profile);

        public int GetBootstrapGoalReserveGold(GrownChildProfile profile, GameLocation? territoryLoc)
            => profile != null && profile.IsFisher ? GrownChildBootstrapGoals.GetFisherGoalReserveGold(profile) : 0;
    }
}
