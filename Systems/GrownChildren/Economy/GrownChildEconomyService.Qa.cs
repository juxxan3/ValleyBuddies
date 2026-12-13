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
    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
        string? childArg = sub == "addgold"
            ? (args.Length > 2 ? args[2] : null)
            : (args.Length > 1 ? args[1] : null);

        var profile = GrownChildIndependenceService.ResolveTargetProfile(childArg);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first with vb_gc_promote_test or vb_gc_open_creator.";
            return false;
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out var spouseNpc);

        switch (sub)
        {
            case "status":
                int maxTiles = GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(profile);
                string seedInvStr = (profile.SeedInventory != null && profile.SeedInventory.Count > 0)
                    ? string.Join(", ", profile.SeedInventory.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}x{kv.Value}"))
                    : "empty";
                report =
                    $"{profile.DisplayName} ({profile.ChildNpcId}) | Stage={profile.GrowthStage}/4 ({maxTiles} tiles) | " +
                    $"Savings={profile.SavingsGold}g (TotalEarned={profile.TotalGoldEarned}g, Spent={profile.TotalGoldSpent}g, LoanOwed={profile.LoanOwedToParentGold}g, Goal={GetConfiguredBigCottageGoal()}g) | " +
                    $"Seeds=[{seedInvStr}] | Crops={profile.TotalCropsHarvested} | Purchased={CountActiveCatalogPurchases(profile)}/{GetCatalogForProfile(profile).Length} | " +
                    $"BigCottage={(profile.BigCottageUpgraded ? "UPGRADED" : (profile.BigCottageUpgradeRequested ? "IN_PROGRESS" : "No"))} | " +
                    $"Titles: Parent='{parentTitle}', Spouse='{(spouseNpc != null ? $"{spouseTitle} ({spouseNpc.displayName})" : "none")}'";
                return true;

            case "addgold":
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                int amount = (args.Length > 1 && int.TryParse(args[1], out int parsed)) ? parsed : 5000;
                profile.SavingsGold = Math.Max(0, profile.SavingsGold + amount);
                if (amount > 0) profile.TotalGoldEarned += amount;
                EvaluateGrowthStageProgression(profile, announce: true);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                report = $"Added {amount}g to '{profile.DisplayName}'. Savings={profile.SavingsGold}g, TotalEarned={profile.TotalGoldEarned}g, Stage={profile.GrowthStage}.";
                return true;

            case "sell":
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                var npcSell = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                int earned = RecordHarvestSale(GrownChildTerritoryHelper.ResolveTerritoryLocation(profile), npcSell, profile, owner, "(O)254", ModEntry.CurrentTick, forceBubble: true);
                report = $"Simulated harvest sale for '{profile.DisplayName}': +{earned}g -> Savings={profile.SavingsGold}g, TotalEarned={profile.TotalGoldEarned}g, Stage={profile.GrowthStage}.";
                return true;

            case "buy":
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                return TryPerformAutonomousPurchase(profile, bypassCooldown: true, out report);

            case "stage3":
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                profile.GrowthStage = Math.Max(3, profile.GrowthStage);
                profile.TotalGoldEarned = Math.Max(2500, profile.TotalGoldEarned);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                GrownChildRegistryService.Instance.InvalidateAssetsForProfile(profile);
                report = $"Promoted '{profile.DisplayName}' to Growth Stage {profile.GrowthStage} (12-tile mini-farm + high-value crops unlocked).";
                return true;

            case "ask_upgrade":
                if (!profile.IsIndependent)
                {
                    report = $"'{profile.DisplayName}' must live in a Child Cottage first (run vb_gc_build_cottage).";
                    return false;
                }
                if (Context.IsMainPlayer)
                {
                    profile.SavingsGold = Math.Max(profile.SavingsGold, GetConfiguredBigCottageGoal());
                    profile.BigCottageUpgraded = false;
                    profile.BigCottageUpgradeRequested = false;
                    profile.BigCottageDeferredUntilTotalDay = 0;
                    if (string.Equals(profile.PendingRobinErrandKind, "BigCottage", StringComparison.OrdinalIgnoreCase))
                    {
                        profile.PendingRobinErrandKind = string.Empty;
                        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                    }
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                ShowBigCottageUpgradeRequestDialogue(profile, owner ?? Game1.player);
                report = $"Triggered Big Child Cottage upgrade request for '{profile.DisplayName}' (Savings={profile.SavingsGold}g).";
                return true;

            case "upgrade_now":
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
                if (cottage == null)
                {
                    report = $"No assigned Child Cottage found for '{profile.DisplayName}'. Run vb_gc_build_cottage first.";
                    return false;
                }
                cottage.upgradeName.Value = GrownChildBuildingCatalogService.BigChildCottageBuildingId;
                cottage.daysUntilUpgrade.Value = 1;
                cottage.FinishConstruction();
                OnBigCottageUpgradeCompleted(profile, cottage);
                PlayBigCottageCelebrationScene(profile, Game1.player);
                _pendingBigCottageCelebration.Remove(profile.ChildNpcId);
                report = $"Completed instant upgrade to BigChildCottage (FarmHouse1 + Real Kitchen) + Stage 4 (18 tiles) for '{profile.DisplayName}' preserving all player items!";
                return true;

            case "ask_loan":
                if (!profile.IsIndependent)
                {
                    report = $"'{profile.DisplayName}' must live in a Child Cottage first.";
                    return false;
                }
                if (Context.IsMainPlayer)
                {
                    profile.SavingsGold = 0;
                    profile.SeedInventory?.Clear();
                    profile.LoanOwedToParentGold = 0;
                    profile.LoanDeferredUntilTotalDay = 0;
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                var loanFarmer = owner ?? Game1.player;
                GrownChildApproachService.Instance.RequestApproachAndSpeak(
                    profile,
                    loanFarmer,
                    onArrived: () =>
                    {
                        if (Context.IsWorldReady)
                            ShowParentLoanRequestDialogue(profile, loanFarmer);
                    });
                report = $"Set '{profile.DisplayName}' to 0g / 0 seeds and dispatched physical walk-over to request a {ParentLoanAmountGold}g parent loan!";
                return true;

            case "repay_loan":
                if (!profile.IsIndependent)
                {
                    report = $"'{profile.DisplayName}' must live in a Child Cottage first.";
                    return false;
                }
                if (Context.IsMainPlayer)
                {
                    if (profile.LoanOwedToParentGold <= 0)
                        profile.LoanOwedToParentGold = ParentLoanAmountGold;
                    if (profile.SavingsGold < profile.LoanOwedToParentGold + 1500)
                        profile.SavingsGold = profile.LoanOwedToParentGold + 1500;
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                var repayFarmer = owner ?? Game1.player;
                GrownChildApproachService.Instance.RequestApproachAndSpeak(
                    profile,
                    repayFarmer,
                    onArrived: () =>
                    {
                        if (Context.IsWorldReady)
                            ExecuteLoanRepaymentWithDialogue(profile, repayFarmer);
                    });
                report = $"Dispatched '{profile.DisplayName}' to proudly walk over and repay their {profile.LoanOwedToParentGold}g loan!";
                return true;

            case "banter":
                return AmbientTownBanterService.Instance.TryTriggerChildSpouseFamilyBanterForQa(profile, out report);

            default:
                report = "Usage: vb_gc_economy <status|addgold <amount>|sell|buy|stage3|ask_upgrade|upgrade_now|ask_loan|repay_loan|banter> [childNpcId]";
                return false;
        }
    }
}
