using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.2.0 Autonomous Economy, Personal Savings, 6 Progressive Purchases, Growth Stages (1..4),
/// and Child-Funded Big Cottage Upgrade (`Juxxan.ValleyBuddies_BigChildCottage`) for Grown Children.
/// Host-authoritative, unified ModEntry.CurrentTick clock (0 Game1.ticks), 0 Harmony patches,
/// 100% vanilla Furniture/Objects/Mail/Building upgrades for complete save-safety and uninstall safety.
/// </summary>
public sealed partial class GrownChildEconomyService
{
    public static GrownChildEconomyService Instance { get; } = new();

    public sealed record AutonomousPurchaseItem(string Id, int CostGold, string LabelI18nKey);

    // v8.9.2 Decoupled Single Source of Truth:
    // GrownChildHomeDecorService exclusively owns ALL indoor cottage furniture, TVs, wallpaper, and flooring.
    // GrownChildEconomyService exclusively owns outdoor/productive equipment & the heartfelt parent gift milestone.
    public static readonly AutonomousPurchaseItem[] PurchaseCatalog =
    {
        new("garden_scarecrow", 2500, "grown_child.economy.item.garden_scarecrow"),
        new("garden_sprinkler", 3500, "grown_child.economy.item.garden_sprinkler"),
        new("parent_gift_milestone", 4500, "grown_child.economy.item.parent_gift_milestone")
    };

    public static readonly AutonomousPurchaseItem[] RancherPurchaseCatalog =
    {
        new("rancher_mayo_machine", 2500, "grown_child.economy.item.rancher_mayo_machine"),
        new("rancher_cheese_press", 3500, "grown_child.economy.item.rancher_cheese_press"),
        new("parent_gift_milestone", 4500, "grown_child.economy.item.parent_gift_milestone")
    };

    public static readonly AutonomousPurchaseItem[] FisherPurchaseCatalog =
    {
        new("fisher_worm_bin", 2500, "grown_child.economy.item.fisher_worm_bin"),
        new("fisher_fish_smoker", 3500, "grown_child.economy.item.fisher_fish_smoker"),
        new("parent_gift_milestone", 4500, "grown_child.economy.item.parent_gift_milestone")
    };

    public static AutonomousPurchaseItem[] GetCatalogForProfile(GrownChildProfile? profile)
    {
        // v9.1.1 (Q02): a liquidated Rancher has no Coop/Barn for presses; it buys orchard equipment instead
        if (profile?.IsLiquidatedRancher == true)
            return PurchaseCatalog;
        if (profile?.IsRancher == true)
            return RancherPurchaseCatalog;
        if (profile?.IsFisher == true)
            return FisherPurchaseCatalog;
        return PurchaseCatalog;
    }

    public static int CountActiveCatalogPurchases(GrownChildProfile? profile)
    {
        if (profile?.PurchasedItemIds == null || profile.PurchasedItemIds.Count == 0)
            return 0;

        var catalog = GetCatalogForProfile(profile);
        int count = 0;
        foreach (var item in catalog)
        {
            if (profile.PurchasedItemIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
                count++;
        }
        return count;
    }

    private const ulong UpgradePromptDelayTicks = 150UL;
    public const int ParentLoanAmountGold = 1000;

    private static readonly Dictionary<string, int> FallbackSeedPrices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["472"] = 20,  // Parsnip
        ["477"] = 70,  // Kale
        ["474"] = 80,  // Cauliflower
        ["745"] = 100, // Strawberry
        ["478"] = 100, // Rhubarb
        ["483"] = 10,  // Wheat (Summer/Fall)
        ["484"] = 40,  // Radish
        ["481"] = 80,  // Blueberry
        ["479"] = 80,  // Melon
        ["486"] = 400, // Starfruit
        ["491"] = 50,  // Bok Choy
        ["489"] = 30,  // Artichoke
        ["490"] = 100, // Pumpkin
        ["493"] = 240  // Cranberries
    };

    private static readonly string[] SpringCatalogStage2 = { "745", "474", "477", "472" };
    private static readonly string[] SpringCatalogStage3 = { "745", "474", "477", "472" };
    private static readonly string[] SummerCatalogStage2 = { "479", "481", "484", "483" };
    private static readonly string[] SummerCatalogStage3 = { "486", "479", "481", "484", "483" };
    private static readonly string[] FallCatalogStage2   = { "493", "490", "491", "489" };
    private static readonly string[] FallCatalogStage3   = { "493", "490", "491", "489" };
    private static readonly string[] WinterIndoorCatalog = { "745", "490", "479", "472" };

    private readonly HashSet<string> _didSeedSpendToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didCantAffordBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pendingBigCottageCelebration = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _lastSaleToastTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pendingNewsItemsByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _sharedNewsToday = new(StringComparer.OrdinalIgnoreCase);
    private ulong _nextNewsShareCheckTick;

    private bool _pendingUpgradePromptArmed;
    private ulong _upgradePromptEarliestTick;
    private string? _pendingUpgradeChildId;
    private bool _upgradePromptShownToday;
    private ulong _nextCelebrationCheckTick;

    private bool _pendingLoanPromptArmed;
    private ulong _loanPromptEarliestTick;
    private string? _pendingLoanChildId;
    private bool _loanPromptShownToday;

    private bool _pendingLoanRepayArmed;
    private ulong _loanRepayEarliestTick;
    private string? _pendingLoanRepayChildId;
    private bool _loanRepayDoneToday;

    private GrownChildEconomyService() { }

    public static int GetConfiguredBigCottageGoal()
    {
        return Math.Clamp(ModEntry.Config?.ChildBigCottageSavingsGoal ?? 10000, 2000, 25000);
    }

    /// <summary>
    /// v9.3.11 (D5): gold already promised to an approved construction that has not been paid yet
    /// (Big Cottage goal while the Robin errand is pending, approved Coop / Barn errands).
    /// </summary>
    public static int GetCommittedConstructionGold(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent)
            return 0;
        string kind = profile.PendingRobinErrandKind ?? string.Empty;
        if (kind.Equals("BigCottage", StringComparison.OrdinalIgnoreCase))
            return GetConfiguredBigCottageGoal();
        if (kind.Equals("Coop", StringComparison.OrdinalIgnoreCase))
            return GrownChildRanchService.CoopCostGold;
        if (kind.Equals("Barn", StringComparison.OrdinalIgnoreCase))
            return GrownChildRanchService.BarnCostGold;
        return 0;
    }

    /// <summary>
    /// v9.3.11 (D5): the single "free to spend" figure for optional purchases (autonomous catalog, decor):
    /// savings minus the operating reserve (career goals, seeds, loan debt) minus approved-but-unpaid constructions.
    /// Seed purchases pass <paramref name="includeOperatingReserve"/> = false (the reserve exists for them) and only
    /// keep the approved construction money untouched.
    /// </summary>
    public static int GetSpendableGold(GrownChildProfile? profile, bool includeOperatingReserve = true)
    {
        if (profile == null)
            return 0;
        int locked = GetCommittedConstructionGold(profile);
        if (includeOperatingReserve)
            locked += Math.Max(0, GrownChildHomeDecorService.GetOperatingReserveGold(profile));
        return Math.Max(0, profile.SavingsGold - locked);
    }

    /// <summary>v9.4.1 Largest share of the savings a child puts into one work tool (scarecrow, sprinkler, presses, smoker...).</summary>
    public const int WorkToolSavingsPercent = 50;
    /// <summary>v9.4.1 Largest share of the savings a child puts into the big gift for the parent.</summary>
    public const int GiftSavingsPercent = 40;
    /// <summary>
    /// v9.4.1 Largest share of the savings a child puts into one piece of furniture. There are many and cheap, so a higher
    /// share let them drain most of a small purse in one week, before the first harvest.
    /// </summary>
    public const int FurnitureSavingsPercent = 25;

    /// <summary>
    /// v9.4.1 Balance between enjoying the money and growing up: an optional purchase must fit in
    /// <see cref="GetSpendableGold"/> AND be a small part of the savings. Before this rule a child emptied the purse on
    /// every item of the catalog the very day it became affordable and never got near the Big Cottage goal; now the
    /// savings keep climbing between one purchase and the next one.
    /// </summary>
    public static bool CanAffordOptionalPurchase(GrownChildProfile? profile, int costGold, int maxSavingsPercent)
    {
        if (profile == null || costGold <= 0 || GetSpendableGold(profile) < costGold)
            return false;
        return (long)costGold * 100L <= (long)profile.SavingsGold * maxSavingsPercent;
    }

    public static bool IsEconomyEnabled()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableChildAutonomousEconomy != false;
    }

    private void ClearAllRuntimeState(bool includeCelebration, bool haltActiveForagers = false)
    {
        if (haltActiveForagers && _activeForagePicks.Count > 0)
        {
            foreach (string childId in _activeForagePicks.Keys)
            {
                var npc = Game1.getCharacterFromName(childId, mustBeVillager: false);
                if (npc != null)
                {
                    npc.controller = null;
                    npc.Halt();
                }
            }
        }
        _activeForagePicks.Clear();
        _forageBubbleShownByChildMap.Clear();
        _unreachableForageTilesToday.Clear();
        _didSeedSpendToday.Clear();
        _didCantAffordBubbleToday.Clear();
        _lastSavingNextSeasonBubbleDayByChild.Clear();
        if (includeCelebration)
            _pendingBigCottageCelebration.Clear();
        _lastSaleToastTickByChild.Clear();
        _pendingNewsItemsByChild.Clear();
        _sharedNewsToday.Clear();
        _nextNewsShareCheckTick = 0UL;
        _pendingUpgradePromptArmed = false;
        _upgradePromptEarliestTick = 0UL;
        _pendingUpgradeChildId = null;
        _upgradePromptShownToday = false;
        _nextCelebrationCheckTick = 0UL;
        _pendingLoanPromptArmed = false;
        _loanPromptEarliestTick = 0UL;
        _pendingLoanChildId = null;
        _loanPromptShownToday = false;
        _pendingLoanRepayArmed = false;
        _loanRepayEarliestTick = 0UL;
        _pendingLoanRepayChildId = null;
        _loanRepayDoneToday = false;
    }

    public void OnDayStarted()
    {
        ClearAllRuntimeState(includeCelebration: false);

        if (!Context.IsWorldReady || !IsEconomyEnabled())
            return;

        if (Context.IsMainPlayer)
        {
            foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (profile == null || !profile.IsIndependent)
                    continue;

                EvaluateGrowthStageProgression(profile, announce: false);
                UpdateLowFundsTracking(profile, saveIfChanged: true);
                TryCreditOddJobsSubsistence(profile);
                if (!GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                    TryPerformAutonomousPurchase(profile, bypassCooldown: false, out _);
                TrySendEmpireMilestoneLetter(profile);
            }
        }

        ArmBigCottageUpgradePromptIfEligible();
        ArmParentLoanOrRepaymentIfEligible();
    }

    /// <summary>Lifetime earnings that trigger the one-time "Family Empire" milestone letter (v9.0).</summary>
    public const int EmpireMilestoneLetterGold = 50000;
    private const string EmpireMilestoneGiftItemId = "(O)253"; // Triple Shot Espresso
    private const int EmpireMilestoneFriendshipBonus = 150;

    /// <summary>
    /// v9.0 Host-only, once per child (save-safe flag <see cref="GrownChildProfile.SentEmpire50kMilestoneLetter"/>):
    /// when an Act 3 family business has earned 50,000g in total, the child mails their parent a heartfelt letter with a
    /// small symbolic gift. The friendship bonus is applied only when the parent is the host's local player (a farmhand's
    /// friendship data is owned by their own client); the letter itself reaches the parent in Co-op through the mail sync.
    /// </summary>
    private void TrySendEmpireMilestoneLetter(GrownChildProfile profile)
    {
        if (!Context.IsMainPlayer
            || profile == null
            || !profile.IsExpansionActive
            || profile.SentEmpire50kMilestoneLetter
            || profile.TotalGoldEarned < EmpireMilestoneLetterGold)
            return;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false);
        if (owner == null)
            return;

        // Mark first so the letter can never be queued twice even if a later step fails
        profile.SentEmpire50kMilestoneLetter = true;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            earned = profile.TotalGoldEarned.ToString("N0")
        };
        DynamicMailService.Instance?.QueueLetter(
            profile.ChildNpcId,
            I18n.Get("grown_child.empire.milestone50k.title", tokens),
            I18n.Get("grown_child.empire.milestone50k.body", tokens),
            itemQualifiedId: EmpireMilestoneGiftItemId,
            targetPlayerId: owner.UniqueMultiplayerID,
            syncService: ModEntry.MultiplayerSync);

        if (ReferenceEquals(owner, Game1.player))
        {
            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc != null)
            {
                try { owner.changeFriendship(EmpireMilestoneFriendshipBonus, npc); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Empire milestone friendship skipped for '{profile.DisplayName}': {ex.Message}", LogLevel.Trace); }
            }
        }

        ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] '{profile.DisplayName}' reached {profile.TotalGoldEarned:N0}g lifetime earnings: Family Empire milestone letter queued for '{owner.Name}'.", LogLevel.Info);
    }

    public void OnSaveLoaded()
    {
        ClearAllRuntimeState(includeCelebration: true);
    }

    public void OnReturnedToTitle()
    {
        ClearAllRuntimeState(includeCelebration: true);
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableChildAutonomousEconomy)
        {
            // v9.3.11 (point 4): a GMCM toggle only stops live forage walks; once-per-day flags (seed spend, loan
            // repayment, prompts, bubbles) are kept until DayStarted / load / title so re-enabling never repeats them.
            foreach (string childId in _activeForagePicks.Keys)
            {
                var npc = Game1.getCharacterFromName(childId, mustBeVillager: false);
                if (npc != null)
                {
                    npc.controller = null;
                    npc.Halt();
                }
            }
            _activeForagePicks.Clear();
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || Game1.player == null || !IsEconomyEnabled())
            return;

        // 1. Host-side real physical valley foraging on public valley maps (BusStop / Backwoods / Mountain / Forest / Beach / Town)
        if (Context.IsMainPlayer && gameTick % 15 == 0 && !Game1.eventUp && !Game1.paused)
        {
            TickPhysicalValleyForaging(gameTick);
        }

        // 1B. Periodic live check (every 120 ticks) for Big Cottage goal, 1,000g Parent Loan, or proud Loan Repayment!
        // v9.0 Phase offset 40: the 120-tick live checks are staggered (Ranch 0, Economy 40, Independence 80)
        if ((gameTick + 40UL) % 120 == 0)
        {
            if (!_pendingUpgradePromptArmed && !_upgradePromptShownToday)
                ArmBigCottageUpgradePromptIfEligible();
            if ((!_pendingLoanPromptArmed && !_loanPromptShownToday) || (!_pendingLoanRepayArmed && !_loanRepayDoneToday))
                ArmParentLoanOrRepaymentIfEligible();
        }

        // 2. Local UI quiet-moment checks (upgrade request & big cottage celebration with physical approach)
        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
            || Game1.fadeToBlack || Game1.globalFade || Game1.paused || Game1.currentMinigame != null
            || Game1.chatBox?.isActive() == true
            || GrownChildApproachService.Instance.HasActiveApproach)
            return;

        if (_pendingUpgradePromptArmed && !_upgradePromptShownToday && gameTick >= _upgradePromptEarliestTick)
        {
            if (Game1.currentLocation != null && (Game1.currentLocation.IsOutdoors || Game1.currentLocation is FarmHouse or DecoratableLocation) && Game1.currentLocation.afterQuestion == null)
            {
                if (!string.IsNullOrWhiteSpace(_pendingUpgradeChildId)
                    && GrownChildRegistryService.Instance.TryGetProfile(_pendingUpgradeChildId, out var reqProf)
                    && reqProf != null
                    && IsEligibleForBigCottageRequest(reqProf))
                {
                    _pendingUpgradePromptArmed = false;
                    var localFarmer = Game1.player;
                    GrownChildApproachService.Instance.RequestApproachAndSpeak(
                        reqProf,
                        localFarmer,
                        onArrived: () =>
                        {
                            if (!Context.IsWorldReady || _upgradePromptShownToday || !IsEligibleForBigCottageRequest(reqProf))
                                return;
                            _upgradePromptShownToday = true;
                            ShowBigCottageUpgradeRequestDialogue(reqProf, localFarmer);
                        },
                        onCancelled: () =>
                        {
                            if (!_upgradePromptShownToday)
                            {
                                _pendingUpgradePromptArmed = true;
                                _upgradePromptEarliestTick = ModEntry.CurrentTick + 90UL;
                            }
                        });
                    return;
                }
                _pendingUpgradePromptArmed = false;
            }
        }

        if (gameTick % 30 == 0 && gameTick >= _nextCelebrationCheckTick)
        {
            TryPlayPendingBigCottageCelebration(Game1.player);
        }

        // 2B. Proud 1,000g Loan Repayment walk-over
        if (_pendingLoanRepayArmed && !_loanRepayDoneToday && gameTick >= _loanRepayEarliestTick)
        {
            if (Game1.currentLocation != null && (Game1.currentLocation.IsOutdoors || Game1.currentLocation is FarmHouse or DecoratableLocation) && Game1.currentLocation.afterQuestion == null)
            {
                if (!string.IsNullOrWhiteSpace(_pendingLoanRepayChildId)
                    && GrownChildRegistryService.Instance.TryGetProfile(_pendingLoanRepayChildId, out var repayProf)
                    && repayProf != null
                    && IsEligibleForLoanRepayment(repayProf))
                {
                    _pendingLoanRepayArmed = false;
                    var localFarmer = Game1.player;
                    GrownChildApproachService.Instance.RequestApproachAndSpeak(
                        repayProf,
                        localFarmer,
                        onArrived: () =>
                        {
                            if (!Context.IsWorldReady || _loanRepayDoneToday || !IsEligibleForLoanRepayment(repayProf))
                                return;
                            _loanRepayDoneToday = true;
                            ExecuteLoanRepaymentWithDialogue(repayProf, localFarmer);
                        },
                        onCancelled: () =>
                        {
                            if (!_loanRepayDoneToday)
                            {
                                _pendingLoanRepayArmed = true;
                                _loanRepayEarliestTick = ModEntry.CurrentTick + 120UL;
                            }
                        });
                    return;
                }
                _pendingLoanRepayArmed = false;
            }
        }

        // 2C. Heartfelt 1,000g Parent Loan request when child ran out of seed/hay funds
        if (_pendingLoanPromptArmed && !_loanPromptShownToday && gameTick >= _loanPromptEarliestTick)
        {
            if (Game1.currentLocation != null && (Game1.currentLocation.IsOutdoors || Game1.currentLocation is FarmHouse or DecoratableLocation) && Game1.currentLocation.afterQuestion == null)
            {
                if (!string.IsNullOrWhiteSpace(_pendingLoanChildId)
                    && GrownChildRegistryService.Instance.TryGetProfile(_pendingLoanChildId, out var loanProf)
                    && loanProf != null
                    && IsEligibleForParentLoanRequest(loanProf))
                {
                    _pendingLoanPromptArmed = false;
                    var localFarmer = Game1.player;
                    GrownChildApproachService.Instance.RequestApproachAndSpeak(
                        loanProf,
                        localFarmer,
                        onArrived: () =>
                        {
                            if (!Context.IsWorldReady || _loanPromptShownToday || !IsEligibleForParentLoanRequest(loanProf))
                                return;
                            _loanPromptShownToday = true;
                            ShowParentLoanRequestDialogue(loanProf, localFarmer);
                        },
                        onCancelled: () =>
                        {
                            if (!_loanPromptShownToday)
                            {
                                _pendingLoanPromptArmed = true;
                                _loanPromptEarliestTick = ModEntry.CurrentTick + 120UL;
                            }
                        });
                    return;
                }
                _pendingLoanPromptArmed = false;
            }
        }

        // 3. Walk-over purchase/decor news sharing (max 1 warm walk-over per child per day, zero stacked HUD toasts!)
        if (Context.IsMainPlayer && gameTick % 60 == 0 && gameTick >= _nextNewsShareCheckTick
            && !GrownChildApproachService.Instance.HasActiveApproach)
        {
            TryDeliverPendingChildNewsByWalking(Game1.player);
        }
    }

    private static bool IsImmediateSaveLedgerKind(string? kind)
    {
        return string.Equals(kind, "loan_from_parent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "loan_repaid", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "parent_copay", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "parent_loan", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="detailText">What <see cref="LedgerWords"/> writes, or nothing when the kind says it all.</param>
    public void RecordLedgerTransaction(
        GrownChildProfile? profile,
        int deltaGold,
        string kind,
        string detailText,
        bool notifyParentIfSale = false)
    {
        if (!Context.IsMainPlayer || profile == null || deltaGold == 0)
            return;

        detailText = (detailText ?? string.Empty).Trim();
        if (detailText == I18n.Get($"grown_child.ledger.kind.{kind}"))
            detailText = string.Empty;

        if (deltaGold < 0)
            profile.TotalGoldSpent += -deltaGold;

        UpdateLowFundsTracking(profile, saveIfChanged: false);

        profile.RecentLedger ??= new List<ChildLedgerEntry>();
        profile.RecentLedger.Insert(0, new ChildLedgerEntry
        {
            Year = Game1.year,
            Season = Game1.currentSeason ?? "spring",
            Day = Game1.dayOfMonth,
            DeltaGold = deltaGold,
            BalanceAfter = profile.SavingsGold,
            Kind = string.IsNullOrWhiteSpace(kind) ? (deltaGold > 0 ? "sale_crop" : "buy_decor") : kind,
            DetailText = detailText
        });

        while (profile.RecentLedger.Count > 16)
            profile.RecentLedger.RemoveAt(profile.RecentLedger.Count - 1);

        // v9.0 Family money between parent and child (loan, repayment, copay) is persisted + synced immediately;
        // routine ledger lines (sales, seeds, decor, odd jobs...) are coalesced to at most one save per second.
        if (IsImmediateSaveLedgerKind(kind))
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        else
            GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);

        // v13.0.0 The notice names what was sold: without any names it does not make a sentence
        if (notifyParentIfSale
            && deltaGold > 0
            && LedgerWords.NamesThings(detailText)
            && ModEntry.Config?.NotifyParentOnChildSales != false)
        {
            ulong now = ModEntry.CurrentTick;
            if (!_lastSaleToastTickByChild.TryGetValue(profile.ChildNpcId, out ulong lastToast) || now >= lastToast + 90UL)
            {
                _lastSaleToastTickByChild[profile.ChildNpcId] = now;
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                string detail = LedgerWords.Read(detailText, kind);
                string hudText = I18n.Get("grown_child.economy.hud_sale_notice", new
                {
                    childName = profile.DisplayName,
                    detail,
                    gold = deltaGold.ToString(),
                    savings = profile.SavingsGold.ToString()
                });
                NotifyOwner(owner, hudText);
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // A) Harvest Sales, Seed Shopping Expenses & Wild Outing Foraging
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// v8.9.3 Tracks when an independent child first dropped below 1,000g so the 10-day patience rule
    /// applies whenever they already have living seeds growing in their mini-farm/pots.
    /// </summary>
    public static void UpdateLowFundsTracking(GrownChildProfile? profile, bool saveIfChanged)
    {
        if (profile == null || !Context.IsMainPlayer)
            return;

        int prev = profile.LowFundsSinceTotalDay;
        // v9.0 Keep counting while a loan is open: the odd-jobs subsistence net needs it (a second loan stays
        // impossible because IsEligibleForParentLoanRequest already rejects any open debt).
        if (!profile.IsIndependent || profile.SavingsGold >= ParentLoanAmountGold)
        {
            profile.LowFundsSinceTotalDay = 0;
        }
        else if (profile.LowFundsSinceTotalDay <= 0)
        {
            profile.LowFundsSinceTotalDay = Game1.Date.TotalDays;
        }

        if (saveIfChanged && profile.LowFundsSinceTotalDay != prev)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
    }

    /// <summary>v9.0 Days below the operating minimum before the odd-jobs subsistence net kicks in.</summary>
    public const int OddJobsAfterLowFundsDays = 7;
    /// <summary>v9.0 Modest seasonal-work income credited per day while the net is active (child's own money).</summary>
    public const int OddJobsDailyIncomeGold = 120;
    /// <summary>v9.0 Absolute floor of the operating minimum (raised to the cheapest seasonal seed when higher).</summary>
    public const int OddJobsMinimumFloorGold = 150;

    /// <summary>
    /// v9.0 Anti-softlock subsistence net (Host only, owner online or offline): an independent child that has stayed
    /// below 1,000g for 7+ days and is currently below its operating minimum (cheapest seasonal seed or 150g) earns
    /// 120g/day from seasonal odd jobs until it is back above that minimum. It never touches any parent wallet.
    /// </summary>
    private void TryCreditOddJobsSubsistence(GrownChildProfile profile)
    {
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent || profile.LowFundsSinceTotalDay <= 0)
            return;
        if (Game1.Date.TotalDays - profile.LowFundsSinceTotalDay < OddJobsAfterLowFundsDays)
            return;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        int cheapestSeed = GetCheapestSeasonalSeedPrice(Game1.currentSeason, isJojaMart: false, owner);
        int minimum = cheapestSeed > 0 && cheapestSeed < int.MaxValue
            ? Math.Max(OddJobsMinimumFloorGold, cheapestSeed)
            : OddJobsMinimumFloorGold;
        if (profile.SavingsGold >= minimum)
            return;

        profile.SavingsGold += OddJobsDailyIncomeGold;
        // v9.3.11 (N2): subsistence help is not career income (TotalGoldEarned / growth stages ignore it)
        RecordLedgerTransaction(profile, OddJobsDailyIncomeGold, "odd_jobs", I18n.Get("grown_child.ledger.kind.odd_jobs"), notifyParentIfSale: false);
        ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] '{profile.DisplayName}' earned {OddJobsDailyIncomeGold}g from odd jobs (savings {profile.SavingsGold}g, minimum {minimum}g).", LogLevel.Trace);
    }

    public bool EvaluateGrowthStageProgression(GrownChildProfile profile, bool announce)
    {
        if (profile == null || !Context.IsMainPlayer)
            return false;

        bool changed = false;
        bool qualifiesForStage4 = profile.BigCottageUpgraded
            || (profile.Territory?.UsesExistingHouse == true
                && (profile.IsExpansionActive || profile.TotalGoldEarned >= 10000));
        if (qualifiesForStage4 && profile.GrowthStage < 4)
        {
            profile.GrowthStage = 4;
            changed = true;
        }
        else if (profile.IsIndependent && profile.GrowthStage < 2)
        {
            profile.GrowthStage = 2;
            changed = true;
        }

        if (profile.IsIndependent && profile.GrowthStage == 2)
        {
            int daysIndependent = profile.IndependentOnTotalDay > 0
                ? Math.Max(0, Game1.Date.TotalDays - profile.IndependentOnTotalDay)
                : 0;
            if (profile.TotalGoldEarned >= 2500 || daysIndependent >= 28)
            {
                profile.GrowthStage = 3;
                changed = true;

                if (announce)
                {
                    var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                    string msg = I18n.Get("grown_child.economy.stage3_reached", new
                    {
                        parentTitle,
                        childName = profile.DisplayName
                    });
                    NotifyOwner(owner, msg);
                    var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                    if (npc != null)
                    {
                        npc.doEmote(20);
                        ModEntry.ConversationBridge.ShowCompanionBubble(npc, msg, 4800);
                    }
                }
            }
        }

        if (changed && Context.IsMainPlayer)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            GrownChildRegistryService.Instance.InvalidateAssetsForProfile(profile);
        }

        return changed;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // D) Child-Funded Big Cottage Upgrade (`BigChildCottage` / Shed2)
    // ─────────────────────────────────────────────────────────────────────────

    private static void ShowReply(NPC? npc, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (npc != null)
        {
            try
            {
                Game1.DrawDialogue(new Dialogue(npc, null, $"{text}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }
        Game1.addHUDMessage(new HudNotice(text, HUDMessage.newQuest_type));
    }

    private static void NotifyOwner(Farmer? owner, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        if (owner == null || owner.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
        {
            Game1.addHUDMessage(new HudNotice(message, HUDMessage.newQuest_type));
        }
        else
        {
            ModEntry.MultiplayerSync?.SendPrivateNotice(owner.UniqueMultiplayerID, message, isError: false, hudType: HUDMessage.newQuest_type);
        }
    }
}
