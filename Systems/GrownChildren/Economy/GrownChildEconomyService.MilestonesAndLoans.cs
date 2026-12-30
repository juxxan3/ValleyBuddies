using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildEconomyService
{
    /// <summary>
    /// v8.6.0 Replaces stacked HUD toasts: queues a child's new purchase/decor item so the child
    /// physically walks over to Mom/Dad on Farm or in their cottage to share the happy news in 1 warm bubble!
    /// </summary>
    public void QueueChildNewsToShare(GrownChildProfile? profile, string itemLabel)
    {
        if (!Context.IsMainPlayer || profile == null || string.IsNullOrWhiteSpace(itemLabel))
            return;

        if (!_pendingNewsItemsByChild.TryGetValue(profile.ChildNpcId, out var items))
        {
            items = new List<string>(4);
            _pendingNewsItemsByChild[profile.ChildNpcId] = items;
        }

        string trimmed = itemLabel.Trim();
        if (!items.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            items.Add(trimmed);
    }

    private void TryDeliverPendingChildNewsByWalking(Farmer localPlayer)
    {
        if (localPlayer == null || Game1.currentLocation == null || _pendingNewsItemsByChild.Count == 0)
            return;

        string locName = Game1.currentLocation.NameOrUniqueName ?? string.Empty;
        foreach (var kv in _pendingNewsItemsByChild.ToList())
        {
            string childId = kv.Key;
            var items = kv.Value;
            if (items == null || items.Count == 0 || _sharedNewsToday.Contains(childId))
                continue;

            if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var profile) || profile == null || !profile.IsIndependent)
                continue;
            if (!profile.ThankYouScenePlayed || GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;
            if (profile.OwnerFarmerId != localPlayer.UniqueMultiplayerID && Game1.IsMultiplayer)
                continue;

            bool inRelevantLoc = string.Equals(Game1.currentLocation.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(locName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));
            if (!inRelevantLoc)
                continue;

            var childNpc = Game1.getCharacterFromName(childId, mustBeVillager: false);
            if (childNpc == null || childNpc.IsInvisible || childNpc.currentLocation != Game1.currentLocation)
                continue;

            _nextNewsShareCheckTick = ModEntry.CurrentTick + 120UL;
            var snapshot = items.ToList();
            GrownChildApproachService.Instance.RequestApproachAndSpeak(
                profile,
                localPlayer,
                onArrived: () =>
                {
                    if (!Context.IsWorldReady || _sharedNewsToday.Contains(childId))
                        return;

                    _sharedNewsToday.Add(childId);
                    _pendingNewsItemsByChild.Remove(childId);

                    var npc = Game1.getCharacterFromName(childId, mustBeVillager: false);
                    if (npc == null || npc.IsInvisible)
                        return;

                    string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, localPlayer);
                    string line;
                    if (snapshot.Count == 1)
                    {
                        line = I18n.Get("grown_child.economy.walk_news_single", new
                        {
                            parentTitle,
                            childName = profile.DisplayName,
                            itemName = snapshot[0]
                        });
                    }
                    else
                    {
                        string joined = string.Join(", ", snapshot.Take(3));
                        line = I18n.Get("grown_child.economy.walk_news_multi", new
                        {
                            parentTitle,
                            childName = profile.DisplayName,
                            items = joined
                        });
                    }

                    npc.faceGeneralDirection(localPlayer.Position);
                    npc.doEmote(20);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 5200);
                    if (npc.currentLocation != null)
                        BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, ModEntry.CurrentTick, 5200, isPrioritySpeech: true);
                },
                onCancelled: () =>
                {
                    _nextNewsShareCheckTick = ModEntry.CurrentTick + 120UL;
                });
            return;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Central Financial Ledger Recorder & Discreet Parent Sale Toasts (v8.5.1)
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsEligibleForBigCottageRequest(GrownChildProfile? profile)
    {
        if (profile == null || !IsEconomyEnabled())
            return false;
        if (!profile.IsIndependent || profile.BigCottageUpgraded || profile.BigCottageUpgradeRequested)
            return false;
        if (profile.Territory?.UsesExistingHouse == true)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (Game1.Date.TotalDays < profile.BigCottageDeferredUntilTotalDay)
            return false;
        return profile.SavingsGold >= GetConfiguredBigCottageGoal();
    }

    public static bool CanOfferBigCottageInHub(GrownChildProfile? profile, Farmer? farmer)
    {
        if (profile == null || farmer == null || !IsEconomyEnabled())
            return false;
        if (!profile.IsIndependent || profile.BigCottageUpgraded || profile.BigCottageUpgradeRequested)
            return false;
        if (profile.Territory?.UsesExistingHouse == true)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (profile.OwnerFarmerId != farmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;
        return profile.SavingsGold >= GetConfiguredBigCottageGoal();
    }

    private void ArmBigCottageUpgradePromptIfEligible()
    {
        var localFarmer = Game1.player;
        if (localFarmer == null)
            return;

        var candidate = GrownChildRegistryService.Instance.GetAllProfiles()
            .FirstOrDefault(p =>
                p != null
                && (p.OwnerFarmerId == localFarmer.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer))
                && IsEligibleForBigCottageRequest(p));

        if (candidate != null)
        {
            _pendingUpgradeChildId = candidate.ChildNpcId;
            _upgradePromptEarliestTick = ModEntry.CurrentTick + UpgradePromptDelayTicks;
            _pendingUpgradePromptArmed = true;
        }
    }

    public void ShowBigCottageUpgradeRequestDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        int goal = GetConfiguredBigCottageGoal();
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            savings = profile.SavingsGold.ToString(),
            goal = goal.ToString()
        };

        string speech = I18n.Get("grown_child.big_cottage.request_speech", tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.big_cottage.request_question", tokens);
            var responses = new[]
            {
                new Response("approve_big_cottage", I18n.Get("grown_child.big_cottage.opt_approve", tokens)),
                new Response("defer_big_cottage", I18n.Get("grown_child.big_cottage.opt_defer", tokens)),
                new Response("keep_small_cottage", I18n.Get("grown_child.big_cottage.opt_keep_small", tokens))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;

                ApplyBigCottageDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{speech}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    public void ApplyBigCottageDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        int goal = GetConfiguredBigCottageGoal();
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        bool appliedOnHost = !Context.IsMainPlayer;
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
        }
        else
        {
            switch (decision)
            {
                case "approve_big_cottage":
                    var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
                    if (cottage != null
                        && !profile.BigCottageUpgraded
                        && !profile.BigCottageUpgradeRequested
                        && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
                        && cottage.daysUntilUpgrade.Value <= 0
                        && string.IsNullOrWhiteSpace(cottage.upgradeName.Value))
                    {
                        // v8.9.2 Physical Robin Errand: do NOT deduct gold or start construction on the spot!
                        // Mark PendingRobinErrandKind="BigCottage" so the child walks map-by-map to ScienceHouse (8,20) to pay Robin!
                        profile.BigCottageUpgradeRequested = true;
                        profile.BigCottageDeferredUntilTotalDay = 0;
                        profile.PendingRobinErrandKind = "BigCottage";
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        appliedOnHost = true;

                        if (GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow())
                        {
                            if (npc != null && !npc.IsInvisible)
                            {
                                GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                                    npc, profile, "ScienceHouse", new Point(8, 20), targetFacing: 0, blockKey: 910);
                            }
                        }
                        else if (!GrownChildHouseholdRoutineService.IsRobinOpenToday()
                            || Game1.timeOfDay >= GrownChildHouseholdRoutineService.GetRobinClosingTimeToday())
                        {
                            GrownChildHouseholdRoutineService.Instance.MarkRobinErrandDeferredToNextOpenDay(profile.ChildNpcId);
                        }
                    }
                    break;

                case "defer_big_cottage":
                    profile.BigCottageDeferredUntilTotalDay = Game1.Date.TotalDays + 14;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    appliedOnHost = true;
                    break;

                case "keep_small_cottage":
                    profile.BigCottageDeferredUntilTotalDay = Game1.Date.TotalDays + 28;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    appliedOnHost = true;
                    break;
            }
        }

        if (!showFeedbackToLocalPlayer)
            return;

        var tokens = new { parentTitle, childName = profile.DisplayName, goal = goal.ToString() };
        switch (decision)
        {
            case "approve_big_cottage":
                if (!appliedOnHost)
                    break;
                Game1.playSound("dwop");
                npc?.doEmote(20);
                string bigCottageMsg = GrownChildHouseholdRoutineService.IsRobinStillOpenLaterToday()
                    ? I18n.Get("grown_child.robin.heading_big_cottage", tokens)
                    : I18n.Get("grown_child.hub.guide.robin_closed_wait", tokens);
                ShowReply(npc, bigCottageMsg);
                break;

            case "defer_big_cottage":
                npc?.doEmote(32);
                ShowReply(npc, I18n.Get("grown_child.big_cottage.reply_defer", tokens));
                break;

            case "keep_small_cottage":
                npc?.doEmote(20);
                ShowReply(npc, I18n.Get("grown_child.big_cottage.reply_keep_small", tokens));
                break;
        }
    }

    /// <summary>
    /// v8.9.2 Executed when the child physically arrives at Robin's counter in ScienceHouse (8,20)
    /// — or silently by ProcessPendingRobinErrandsBeforeSleep() if the player sleeps before arrival.
    /// Deducts the real gold, logs RecentLedger, starts Robin's 2-day Big Cottage upgrade, and announces!
    /// </summary>
    public bool ExecuteRobinBigCottagePaymentAndStart(
        GrownChildProfile profile,
        NPC? npc,
        bool silentBeforeSleep,
        ulong gameTick)
    {
        if (!Context.IsMainPlayer || profile == null)
            return false;

        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottage == null
            || profile.BigCottageUpgraded
            || cottage.daysUntilUpgrade.Value > 0
            || !string.IsNullOrWhiteSpace(cottage.upgradeName.Value))
        {
            profile.PendingRobinErrandKind = string.Empty;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return false;
        }

        int goal = GetConfiguredBigCottageGoal();
        // v9.3.10 (B2a): the upgrade is only ever started fully paid. If the savings dropped below the goal between the
        // approval and the visit to Robin, nothing is charged nor started: the request is released and re-arms by itself
        // once the child's savings reach the goal again (the request speech already states the saved amount).
        if (profile.SavingsGold < goal)
        {
            profile.BigCottageUpgradeRequested = false;
            profile.PendingRobinErrandKind = string.Empty;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][RobinErrand] '{profile.DisplayName}' reached Robin with {profile.SavingsGold}g < {goal}g: Big Cottage upgrade not started, nothing charged (request re-arms when savings reach the goal).",
                LogLevel.Info);
            return false;
        }
        int paid = goal;
        profile.SavingsGold = Math.Max(0, profile.SavingsGold - paid);
        profile.BigCottageUpgradeRequested = true;
        profile.BigCottageDeferredUntilTotalDay = 0;
        profile.PendingRobinErrandKind = string.Empty;

        cottage.upgradeName.Value = GrownChildBuildingCatalogService.BigChildCottageBuildingId;
        cottage.daysUntilUpgrade.Value = 2;
        RobinWork.Send(cottage);
        if (paid > 0)
            RecordLedgerTransaction(profile, -paid, "buy_upgrade", LedgerWords.Of("grown_child.big_cottage.name"), notifyParentIfSale: false);
        else
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName, goal = paid.ToString("N0") };

        if (!silentBeforeSleep && npc != null && npc.currentLocation != null)
        {
            npc.faceDirection(0); // Face Robin behind counter
            npc.doEmote(20);
            if (Game1.currentLocation == npc.currentLocation)
            {
                try
                {
                    npc.currentLocation.playSound("coin");
                    npc.currentLocation.playSound("dwop");
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
            }
            string robinLine = I18n.Get("grown_child.robin.pay_big_cottage", tokens);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, robinLine, 4600);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4600, isPrioritySpeech: true);
        }

        NotifyOwner(owner, I18n.Get("grown_child.big_cottage.hud_started", tokens));
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][RobinErrand] '{profile.DisplayName}' paid {paid}g at Robin's ScienceHouse to start BigChildCottage upgrade (2 days, silentSleep={silentBeforeSleep}).",
            LogLevel.Info);
        return true;
    }

    public void OnBigCottageUpgradeCompleted(GrownChildProfile profile, Building bigCottage)
    {
        if (!Context.IsMainPlayer || profile == null || bigCottage == null)
            return;

        bool wasNew = !profile.BigCottageUpgraded;
        profile.BigCottageUpgraded = true;
        profile.BigCottageUpgradeRequested = false;
        if (string.Equals(profile.PendingRobinErrandKind, "BigCottage", StringComparison.OrdinalIgnoreCase))
        {
            profile.PendingRobinErrandKind = string.Empty;
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        }
        profile.GrowthStage = 4;
        if (wasNew)
            profile.BigCottageCelebrationPlayed = false;

        GrownChildBuildingCatalogService.EnsureBigCottageExtraDecor(bigCottage);
        GrownChildHomeDecorService.Instance.MigrateCottageInteriorToFarmHouse1(profile, bigCottage);
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true, warpToHome: false);
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

        if (wasNew)
        {
            _pendingBigCottageCelebration.Add(profile.ChildNpcId);
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren] Completed Big Child Cottage upgrade (FarmHouse1 with real Kitchen) for '{profile.DisplayName}' ({profile.ChildNpcId}) -> Stage 4 (18-tile mini-farm unlocked).",
            LogLevel.Info);
    }

    private void TryPlayPendingBigCottageCelebration(Farmer localPlayer)
    {
        if (localPlayer == null || Game1.currentLocation == null)
            return;

        string locName = Game1.currentLocation.NameOrUniqueName ?? string.Empty;
        GrownChildProfile? targetProfile = null;

        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (p == null || !p.BigCottageUpgraded || p.BigCottageCelebrationPlayed)
                continue;

            bool isOwner = p.OwnerFarmerId == localPlayer.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer);
            bool inRelevantLoc = string.Equals(Game1.currentLocation.NameOrUniqueName, p.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(p.AssignedCottageIndoorsName)
                    && string.Equals(locName, p.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));

            if (isOwner && inRelevantLoc)
            {
                targetProfile = p;
                break;
            }
        }

        if (targetProfile == null)
            return;

        _pendingBigCottageCelebration.Remove(targetProfile.ChildNpcId);
        _nextCelebrationCheckTick = ModEntry.CurrentTick + 120UL;
        GrownChildApproachService.Instance.RequestApproachAndSpeak(
            targetProfile,
            localPlayer,
            onArrived: () =>
            {
                if (!Context.IsWorldReady || targetProfile.BigCottageCelebrationPlayed)
                    return;
                PlayBigCottageCelebrationScene(targetProfile, localPlayer);
            },
            onCancelled: () =>
            {
                _nextCelebrationCheckTick = ModEntry.CurrentTick + 90UL;
            });
    }

    public void PlayBigCottageCelebrationScene(GrownChildProfile profile, Farmer owner)
    {
        // Persist BigCottageCelebrationPlayed safely across Host and Co-op Farmhands
        if (Context.IsMainPlayer)
        {
            profile.BigCottageCelebrationPlayed = true;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
        else
        {
            profile.BigCottageCelebrationPlayed = true;
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(profile.ChildNpcId, "mark_big_cottage_celebration_played");
        }

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName = profile.DisplayName
        };

        string key = hasSpouse ? "grown_child.big_cottage.celebration_spouse" : "grown_child.big_cottage.celebration_solo";
        string msg = I18n.Get(key, tokens);

        Game1.playSound("getNewSpecialItem");
        if (npc != null)
        {
            npc.faceGeneralDirection(owner.Position);
            npc.doEmote(20);
            try { owner.changeFriendship(250, npc); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
            ShowReply(npc, msg);
        }
        else
        {
            Game1.addHUDMessage(new HudNotice(msg, HUDMessage.newQuest_type));
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.9.0 Heartfelt 1,000g Parent Loan Request & Proud Repayment
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsEligibleForParentLoanRequest(GrownChildProfile? profile)
    {
        if (profile == null || !IsEconomyEnabled() || !profile.IsIndependent)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (profile.LoanOwedToParentGold > 0)
            return false;
        if (Game1.Date.TotalDays < profile.LoanDeferredUntilTotalDay)
            return false;
        // v9.0.0 Bootstrap Foraging (all careers): a freshly independent child never asks for a loan during its first
        // 10 days - it forages the valley and earns its first goal first.
        if (profile.IndependentOnTotalDay > 0 && Game1.Date.TotalDays - profile.IndependentOnTotalDay < LoanGraceDaysAfterIndependence)
            return false;
        // v9.0 Anti-softlock: never lend money to a child that has no productive task left to earn it back
        if (!CanPerformAnyCore(profile))
            return false;

        if (profile.IsRancher)
        {
            // Never nag for a loan while a Robin construction errand is pending, a Coop/Barn is still under construction,
            // or before the child's first Coop is built and operational.
            if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) || profile.PendingRanchTileX >= 0)
                return false;

            var ownedCoop = GrownChildRanchService.FindOwnedCoop(profile);
            var ownedBarn = GrownChildRanchService.FindOwnedBarn(profile);
            if ((ownedCoop != null && ownedCoop.daysOfConstructionLeft.Value > 0)
                || (ownedBarn != null && ownedBarn.daysOfConstructionLeft.Value > 0))
            {
                return false;
            }

            bool hasProducingRanch = !string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName)
                && GrownChildRanchService.CountOwnedAnimals(profile) > 0;
            if (hasProducingRanch)
            {
                return profile.SavingsGold < ParentLoanAmountGold
                    && profile.LowFundsSinceTotalDay > 0
                    && (Game1.Date.TotalDays - profile.LowFundsSinceTotalDay) >= 10;
            }
            return profile.SavingsGold < ParentLoanAmountGold
                && profile.LowFundsSinceTotalDay > 0
                && (Game1.Date.TotalDays - profile.LowFundsSinceTotalDay) >= 10;
        }

        if (profile.IsFisher)
        {
            if (profile.TotalFishCaught > 0)
            {
                return profile.SavingsGold < ParentLoanAmountGold
                    && profile.LowFundsSinceTotalDay > 0
                    && (Game1.Date.TotalDays - profile.LowFundsSinceTotalDay) >= 10;
            }
            return profile.SavingsGold < ParentLoanAmountGold;
        }

        string curSeason = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        bool allSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(farm);
        bool isIndoorMode = !allSeason && (curSeason == "winter" || GrownChildMiniFarmService.ShouldUseIndoorPots(farm, profile));
        int seasonalSeeds = GetMaturableSeasonalSeedsCount(profile, curSeason, Game1.dayOfMonth, isIndoorMode, farm);
        if (seasonalSeeds > 0)
            return false;

        int growingPlots = 0;
        if (isIndoorMode && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
            growingPlots = GrownChildMiniFarmService.GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId)
                .Count(p => p.Pot.hoeDirt.Value?.crop != null && !p.Pot.hoeDirt.Value.crop.dead.Value);
        }
        else if (farm != null)
        {
            growingPlots = GrownChildMiniFarmService.GetOwnedMiniFarmPlots(farm, profile.ChildNpcId)
                .Count(p => p.Dirt.crop != null && !p.Dirt.crop.dead.Value);
        }

        // v8.9.3 10-Day Patience Rule:
        // If the child already has living crops planted in their mini-farm/pots, they MUST wait at least
        // 10 full days below 1,000g before asking Mom/Dad for a 1,000g loan!
        if (growingPlots > 0)
        {
            return profile.SavingsGold < ParentLoanAmountGold
                && profile.LowFundsSinceTotalDay > 0
                && (Game1.Date.TotalDays - profile.LowFundsSinceTotalDay) >= 10;
        }

        // v8.3.0 / v8.4.0 End-of-season saving protection (Days 25-28; skipped on all-season territories like IslandWest):
        // When no outdoor seed can mature before season end, the child is intentionally saving gold for the next season —
        // NEVER trigger a false loan unless SavingsGold is genuinely below the cheapest seed of the upcoming season!
        if (!allSeason)
        {
            bool anyMaturableToday = HasAnyMaturableSeedInCatalog(curSeason, profile.GrowthStage, Game1.dayOfMonth, isIndoorMode, territoryLoc: farm);
            if (!anyMaturableToday)
            {
                string nextSeason = GetNextSeasonName(curSeason);
                int nextCheapest = GetCheapestSeasonalSeedPrice(nextSeason);
                return profile.SavingsGold < nextCheapest;
            }
        }

        int cheapest = GetCheapestMaturableSeasonalSeedPrice(curSeason, profile.GrowthStage, Game1.dayOfMonth, isIndoorMode, territoryLoc: farm);
        if (cheapest == int.MaxValue)
            cheapest = GetCheapestSeasonalSeedPrice(allSeason && curSeason == "winter" ? "summer" : curSeason);

        // 0 planted crops AND 0 maturable seeds in bag AND cannot afford even 1 maturable seed -> allow loan so they never soft-lock!
        if (profile.SavingsGold < cheapest)
            return true;

        return false;
    }

    public static bool IsEligibleForLoanRepayment(GrownChildProfile? profile)
    {
        if (profile == null || !IsEconomyEnabled() || !profile.IsIndependent)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        return GetLoanRepaymentInstallmentGold(profile) > 0;
    }

    /// <summary>v9.0 Staggered repayment installment (250g, or the remainder when smaller).</summary>
    public const int LoanRepaymentInstallmentGold = 250;

    /// <summary>
    /// v9.0 Gold the child can repay right now without breaking its career operating reserve:
    /// the whole debt when savings already cover it on top of the reserve, otherwise one 250g installment
    /// (or the smaller remainder), otherwise 0.
    /// </summary>
    public static int GetLoanRepaymentInstallmentGold(GrownChildProfile? profile)
    {
        if (profile == null || profile.LoanOwedToParentGold <= 0)
            return 0;
        // v9.0.0 Hotfix: a loan is never paid back on the same in-game day it was granted
        if (WasParentLoanGrantedToday(profile))
            return 0;

        int owed = profile.LoanOwedToParentGold;
        int reserve = Math.Max(0, GrownChildHomeDecorService.GetOperatingReserveGold(profile, includeLoanDebt: false));
        // v9.0.0 Hotfix: at least 1,000g of working capital must remain AFTER the payment, so repaying can never leave
        // the child broke (and instantly eligible for the same loan again). A child with 50g + 1,000g = 1,050g < 1,250g.
        int minFloor = Math.Max(ParentLoanAmountGold, reserve);
        if (profile.SavingsGold >= minFloor + owed)
            return owed;

        int installment = Math.Min(LoanRepaymentInstallmentGold, owed);
        return profile.SavingsGold >= minFloor + installment ? installment : 0;
    }

    /// <summary>v9.0.0 Bootstrap Foraging: no parent loan request during the first days of independence.</summary>
    public const int LoanGraceDaysAfterIndependence = 10;

    /// <summary>Days a child waits after any loan repayment (partial or full) before it may ask for another loan.</summary>
    public const int LoanRequestCooldownAfterRepayDays = 14;

    /// <summary>v9.0.0 Hotfix: true when the ledger holds a "loan_from_parent" entry dated today (no new save fields).</summary>
    private static bool WasParentLoanGrantedToday(GrownChildProfile profile)
    {
        var ledger = profile.RecentLedger;
        if (ledger == null)
            return false;
        string season = Game1.currentSeason ?? "spring";
        for (int i = 0; i < ledger.Count; i++)
        {
            var e = ledger[i];
            if (e == null || !string.Equals(e.Kind, "loan_from_parent", StringComparison.Ordinal))
                continue;
            if (e.Year == Game1.year && e.Day == Game1.dayOfMonth && string.Equals(e.Season, season, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>v9.0.0 Hotfix: real cooldown after any repayment so the child cannot re-borrow right away.</summary>
    private static void ApplyLoanRepaymentCooldown(GrownChildProfile profile)
    {
        profile.LoanDeferredUntilTotalDay = Math.Max(profile.LoanDeferredUntilTotalDay, Game1.Date.TotalDays + LoanRequestCooldownAfterRepayDays);
    }

    /// <summary>
    /// v9.0 Productive-task guard: true when the child can still earn through at least one core activity
    /// (farming, ranching or fishing in its territory). A loan is pointless while every productive task is disabled.
    /// </summary>
    public static bool CanPerformAnyCore(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        return GrownChildTerritoryHelper.CanPerformFarming(profile)
            || GrownChildTerritoryHelper.CanPerformRanching(profile)
            || GrownChildTerritoryHelper.CanPerformFishing(profile);
    }

    public void ArmParentLoanOrRepaymentIfEligible()
    {
        var localFarmer = Game1.player;
        if (localFarmer == null || !IsEconomyEnabled())
            return;

        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (p == null || !p.IsIndependent)
                continue;
            if (p.OwnerFarmerId != localFarmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
                continue;

            if (!_loanRepayDoneToday && !_pendingLoanRepayArmed && IsEligibleForLoanRepayment(p))
            {
                _pendingLoanRepayChildId = p.ChildNpcId;
                _loanRepayEarliestTick = ModEntry.CurrentTick + 120UL;
                _pendingLoanRepayArmed = true;
                return;
            }

            if (!_loanPromptShownToday && !_pendingLoanPromptArmed && IsEligibleForParentLoanRequest(p))
            {
                _pendingLoanChildId = p.ChildNpcId;
                _loanPromptEarliestTick = ModEntry.CurrentTick + 150UL;
                _pendingLoanPromptArmed = true;
                return;
            }
        }
    }

    public void ShowParentLoanRequestDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            savings = profile.SavingsGold.ToString("N0"),
            amount = ParentLoanAmountGold.ToString("N0")
        };

        string speechKey = GrownChildCareerRegistry.Resolve(profile).LoanRequestDialogueKey;
        string speech = I18n.Get(speechKey, tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.loan.request_question", tokens);
            var responses = new[]
            {
                new Response("approve_parent_loan_1000", I18n.Get("grown_child.loan.opt_approve", tokens)),
                new Response("defer_parent_loan", I18n.Get("grown_child.loan.opt_defer", tokens))
            };
            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;
                ApplyParentLoanDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(28);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{speech}$s"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    public bool ApplyParentLoanDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return false;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile == null)
            return false;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player;
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            amount = ParentLoanAmountGold.ToString("N0")
        };

        if (decision == "approve_parent_loan_1000")
        {
            if (profile.LoanOwedToParentGold > 0)
                return false;
            if (profile.OwnerFarmerId != fromFarmerId && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
                return false;

            if (showFeedbackToLocalPlayer && Game1.player != null && Game1.player.Money < ParentLoanAmountGold)
            {
                if (Context.IsMainPlayer)
                {
                    profile.LoanDeferredUntilTotalDay = Game1.Date.TotalDays + 3;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                else
                {
                    ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, "defer_parent_loan");
                }
                npc?.doEmote(28);
                ShowReply(npc, I18n.Get("grown_child.loan.parent_low_funds", tokens));
                return false;
            }

            if (Game1.IsMultiplayer && !Context.IsMainPlayer)
            {
                if (Game1.player == null || Game1.player.Money < ParentLoanAmountGold)
                    return false;
                // GC-01: no se muta el perfil local; el host lo confirma y lo sincroniza (o devuelve el oro si rechaza).
                Game1.player.Money -= ParentLoanAmountGold;
                ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
                Game1.playSound("coin");
                if (npc != null)
                {
                    try { Game1.player.changeFriendship(100, npc); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
                }
                if (showFeedbackToLocalPlayer)
                {
                    npc?.doEmote(20);
                    ShowReply(npc, I18n.Get("grown_child.loan.reply_approved", tokens));
                    Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.loan.hud_lent", tokens), HUDMessage.newQuest_type));
                }
                return true;
            }

            // Host-authoritative credit (deduct from local Host whenever Host is the lender, regardless of UI feedback flag)
            bool hostIsLender = Game1.player != null && fromFarmerId == Game1.player.UniqueMultiplayerID;
            if (hostIsLender)
            {
                if (Game1.player!.Money < ParentLoanAmountGold)
                {
                    profile.LoanDeferredUntilTotalDay = Game1.Date.TotalDays + 3;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    if (showFeedbackToLocalPlayer)
                        ShowReply(npc, I18n.Get("grown_child.loan.parent_low_funds", tokens));
                    return false;
                }
                Game1.player.Money -= ParentLoanAmountGold;
            }

            profile.SavingsGold += ParentLoanAmountGold;
            profile.LoanOwedToParentGold = ParentLoanAmountGold;
            profile.LoanDeferredUntilTotalDay = 0;
            RecordLedgerTransaction(profile, ParentLoanAmountGold, "loan_from_parent", I18n.Get("grown_child.ledger.kind.loan_from_parent"), notifyParentIfSale: false);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

            if (showFeedbackToLocalPlayer)
            {
                try
                {
                    Game1.playSound("coin");
                    Game1.playSound("dwop");
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
            }

            if (npc != null && owner != null)
            {
                if (npc.currentLocation != null && ReferenceEquals(npc.currentLocation, owner.currentLocation))
                    npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                if (hostIsLender)
                {
                    try { owner.changeFriendship(100, npc); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Non-critical feedback step skipped: {vbEx.Message}", LogLevel.Trace); }
                }
            }

            if (showFeedbackToLocalPlayer)
            {
                ShowReply(npc, I18n.Get("grown_child.loan.reply_approved", tokens));
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.loan.hud_lent", tokens), HUDMessage.newQuest_type));
            }
            return true;
        }

        if (decision == "defer_parent_loan")
        {
            if (Game1.IsMultiplayer && !Context.IsMainPlayer)
            {
                ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
            }
            else
            {
                profile.LoanDeferredUntilTotalDay = Game1.Date.TotalDays + 7;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }
            if (showFeedbackToLocalPlayer)
            {
                npc?.doEmote(32);
                ShowReply(npc, I18n.Get("grown_child.loan.reply_deferred", tokens));
            }
            return true;
        }

        if (decision == "repay_parent_loan")
        {
            if (!Context.IsMainPlayer)
                return false;
            if (profile.LoanOwedToParentGold <= 0)
                return false;
            if (profile.OwnerFarmerId != fromFarmerId)
                return false;

            // v9.0 Staggered repayment: full debt or one 250g installment, always keeping the operating reserve
            int repayAmount = GetLoanRepaymentInstallmentGold(profile);
            if (repayAmount <= 0 || profile.SavingsGold < repayAmount)
                return false;

            profile.SavingsGold = Math.Max(0, profile.SavingsGold - repayAmount);
            profile.LoanOwedToParentGold = Math.Max(0, profile.LoanOwedToParentGold - repayAmount);
            ApplyLoanRepaymentCooldown(profile);
            RecordLedgerTransaction(profile, -repayAmount, "loan_repaid", I18n.Get("grown_child.ledger.kind.loan_repaid"), notifyParentIfSale: false);
            var repayTokens = BuildLoanRepaymentTokens(profile, parentTitle, repayAmount);

            // Deliver confirmed repayment atomically from Host to remote Farmhand via money letter (zero optimistic duplication!)
            bool isHostOwner = Game1.player != null && fromFarmerId == Game1.player.UniqueMultiplayerID;
            if (isHostOwner)
            {
                Game1.player!.Money += repayAmount;
            }
            else
            {
                string title = I18n.Get("grown_child.ledger.kind.loan_repaid");
                string body = $"{I18n.Get(repayTokens.SpeechKey, repayTokens.Tokens)}^%item money {repayAmount} %%";
                DynamicMailService.Instance?.QueueLetter(
                    profile.ChildNpcId,
                    title,
                    body,
                    itemQualifiedId: null,
                    targetPlayerId: fromFarmerId,
                    syncService: ModEntry.MultiplayerSync);
                NotifyOwner(owner, I18n.Get(repayTokens.HudKey, repayTokens.Tokens));
            }
            return true;
        }

        return false;
    }

    /// <summary>v9.0 Speech / HUD keys and tokens for a full or partial (installment) loan repayment.</summary>
    private static (string SpeechKey, string HudKey, object Tokens) BuildLoanRepaymentTokens(GrownChildProfile profile, string parentTitle, int repayAmount)
    {
        int remaining = Math.Max(0, profile.LoanOwedToParentGold);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            amount = repayAmount.ToString("N0"),
            remaining = remaining.ToString("N0")
        };
        return remaining > 0
            ? ("grown_child.loan.repay_speech_partial", "grown_child.loan.hud_repaid_partial", tokens)
            : ("grown_child.loan.repay_speech", "grown_child.loan.hud_repaid", tokens);
    }

    public void ExecuteLoanRepaymentWithDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || profile.LoanOwedToParentGold <= 0)
            return;

        // v9.0 Staggered repayment: full debt or one 250g installment, always keeping the operating reserve
        int repayAmount = GetLoanRepaymentInstallmentGold(profile);
        if (repayAmount <= 0 || profile.SavingsGold < repayAmount)
            return;

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);

        bool isLocalOwner = Game1.player != null && owner.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID;
        (string SpeechKey, string HudKey, object Tokens) repayTokens;

        if (Context.IsMainPlayer)
        {
            profile.SavingsGold = Math.Max(0, profile.SavingsGold - repayAmount);
            profile.LoanOwedToParentGold = Math.Max(0, profile.LoanOwedToParentGold - repayAmount);
            ApplyLoanRepaymentCooldown(profile);
            RecordLedgerTransaction(profile, -repayAmount, "loan_repaid", I18n.Get("grown_child.ledger.kind.loan_repaid"), notifyParentIfSale: false);
            repayTokens = BuildLoanRepaymentTokens(profile, parentTitle, repayAmount);

            if (isLocalOwner)
            {
                Game1.player!.Money += repayAmount;
            }
            else
            {
                string title = I18n.Get("grown_child.ledger.kind.loan_repaid");
                string body = $"{I18n.Get(repayTokens.SpeechKey, repayTokens.Tokens)}^%item money {repayAmount} %%";
                DynamicMailService.Instance?.QueueLetter(
                    profile.ChildNpcId,
                    title,
                    body,
                    itemQualifiedId: null,
                    targetPlayerId: owner.UniqueMultiplayerID,
                    syncService: ModEntry.MultiplayerSync);
            }
        }
        else
        {
            // Co-op Farmhand: do NOT optimistically add Money before Host confirms & deducts SavingsGold;
            // Host's "repay_parent_loan" handler validates SavingsGold and delivers the confirmed gold letter!
            profile.LoanOwedToParentGold = Math.Max(0, profile.LoanOwedToParentGold - repayAmount);
            repayTokens = BuildLoanRepaymentTokens(profile, parentTitle, repayAmount);
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(profile.ChildNpcId, "repay_parent_loan");
        }

        if (isLocalOwner)
        {
            try { Game1.playSound("reward"); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Loan] reward sound failed: {ex.Message}", LogLevel.Trace); }
        }

        if (npc != null)
        {
            if (npc.currentLocation != null && ReferenceEquals(npc.currentLocation, owner.currentLocation))
                npc.faceGeneralDirection(owner.Position);
            npc.doEmote(20);
            // The proud friendship bonus is granted once, when the last installment settles the debt
            if (isLocalOwner && profile.LoanOwedToParentGold <= 0)
            {
                try { owner.changeFriendship(150, npc); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Loan] repay friendship failed: {ex.Message}", LogLevel.Trace); }
            }
        }

        if (isLocalOwner)
            ShowReply(npc, I18n.Get(repayTokens.SpeechKey, repayTokens.Tokens));
        if (Context.IsMainPlayer)
            NotifyOwner(owner, I18n.Get(repayTokens.HudKey, repayTokens.Tokens));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QA Command Helpers (`vb_gc_economy`)
    // ─────────────────────────────────────────────────────────────────────────
}
