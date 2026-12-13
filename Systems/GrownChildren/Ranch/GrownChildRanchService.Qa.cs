using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildRanchService
{
    public bool TryStartRanchUpgradeForQa(GrownChildProfile profile, bool isBarn, bool instantComplete, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return false;
        }

        var b = isBarn ? FindOwnedBarn(profile) : FindOwnedCoop(profile);
        if (b == null)
        {
            report = $"'{profile.DisplayName}' does not own a {(isBarn ? "Barn" : "Coop")} yet.";
            return false;
        }
        if (b.daysOfConstructionLeft.Value > 0)
            b.daysOfConstructionLeft.Value = 0;

        int tier = GetBuildingTier(b, isBarn);
        if (tier >= 3)
        {
            report = $"'{profile.DisplayName}' already has max-tier {(isBarn ? "Deluxe Barn" : "Deluxe Coop")}.";
            return false;
        }

        string upgKind = isBarn
            ? (tier == 1 ? "BigBarn" : "DeluxeBarn")
            : (tier == 1 ? "BigCoop" : "DeluxeCoop");
        if (!TryGetUpgradeSpec(upgKind, out _, out string targetType, out int costGold, out _, out _, out _))
        {
            report = $"Invalid upgrade kind '{upgKind}'.";
            return false;
        }

        if (instantComplete)
        {
            try
            {
                b.upgradeName.Value = targetType;
                b.daysUntilUpgrade.Value = 1;
                b.FinishConstruction();
                if (!string.Equals(b.buildingType.Value, targetType, StringComparison.OrdinalIgnoreCase))
                {
                    b.buildingType.Value = targetType;
                    b.upgradeName.Value = null;
                    b.daysUntilUpgrade.Value = 0;
                    b.load();
                }
                if (b.GetIndoors() is AnimalHouse upgAh)
                {
                    int minCap = targetType.StartsWith("Deluxe", StringComparison.OrdinalIgnoreCase) ? 12 : 8;
                    if (upgAh.animalLimit.Value < minCap)
                        upgAh.animalLimit.Value = minCap;
                }
                ReconcileRanchBuildingsOnFarm();
                EnsureStarterAnimalsAndGrowth(profile, allowSpawnInitialStarters: true);
                report = $"Instantly upgraded '{profile.DisplayName}' {(isBarn ? "Barn" : "Coop")} to {b.buildingType.Value} (CoopTier={profile.CoopTier}, BarnTier={profile.BarnTier}, Animals={GetOwnedAnimals(profile).Count}).";
                return true;
            }
            catch (Exception ex)
            {
                report = $"Upgrade failed: {ex.Message}";
                return false;
            }
        }

        if (profile.SavingsGold < costGold)
            profile.SavingsGold = costGold;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        if (owner != null)
        {
            ShowRanchUpgradeRequestDialogue(profile, owner, upgKind);
            report = $"Opened upgrade permission dialogue for '{profile.DisplayName}' ({targetType}, {costGold}g).";
            return true;
        }

        report = "Owner farmer not available.";
        return false;
    }

    public bool StartPhysicalRanchRoutineForQa(GrownChildProfile profile, bool includeCollect, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return false;
        }

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (farm == null || npc == null)
        {
            report = "Territory location or child NPC not found.";
            return false;
        }

        if (npc.currentLocation != farm)
        {
            Point start = GetRanchAnchorTile(profile);
            if (start == Point.Zero)
                start = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
            if (start == Point.Zero)
                start = new Point(64, 16);
            npc.controller = null;
            npc.temporaryController = null;
            npc.Halt();
            Game1.warpCharacter(npc, farm.NameOrUniqueName, start.ToVector2());
        }

        int queued = EnqueueMorningRanchRoutine(farm, npc, profile, ModEntry.CurrentTick, forceCollect: includeCollect);
        report = $"Queued {queued} physical ranch step(s) for '{profile.DisplayName}' (Coop={(FindOwnedCoop(profile) != null ? "yes" : "no")}, Barn={(FindOwnedBarn(profile) != null ? "yes" : "no")}, Animals={GetOwnedAnimals(profile).Count}).";
        return true;
    }

    public (int Count, int Gold) CollectAndSellNowForQa(GrownChildProfile profile, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return (0, 0);
        }

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (farm == null)
        {
            report = "Territory location not found.";
            return (0, 0);
        }

        var (count, gold, sampleQid) = HarvestOwnRanchProduce(farm, profile, grantImmediatelyIfFar: true, out _, out _);
        if (count == 0)
        {
            // QA convenience: if no matured eggs/milk were sitting on the floor today, simulate 1 fresh carton from own animals if owned
            var ownedAnimals = GetOwnedAnimals(profile);
            if (ownedAnimals.Count > 0)
            {
                bool hasCowOrGoat = ownedAnimals.Any(x => x.Animal.type.Value.Contains("Cow", StringComparison.OrdinalIgnoreCase)
                    || x.Animal.type.Value.Contains("Goat", StringComparison.OrdinalIgnoreCase));
                sampleQid = hasCowOrGoat ? "(O)184" : "(O)176";
                count = Math.Min(3, ownedAnimals.Count);
                gold = ComputeProductGold(profile, sampleQid) * count;
            }
        }

        if (count > 0)
        {
            CreditRanchSale(farm, npc, profile, count, gold, ModEntry.CurrentTick, forceBubble: true);
            TryShareFreshRanchGiftWithParent(profile, sampleQid);
            report = $"Collected & sold {count} own animal product(s) for '{profile.DisplayName}' (+{gold}g -> Savings={profile.SavingsGold}g, TotalSold={profile.TotalAnimalProductsSold}).";
        }
        else
        {
            report = $"'{profile.DisplayName}' has no own Coop/Barn animals yet. Build a Coop first with vb_gc_ranch build_coop.";
        }

        return (count, gold);
    }
}
