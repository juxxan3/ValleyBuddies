using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Manages Year-1 -> Independent Cottage transition (v8.1.0 Fase 2):
/// - Natural Year-1 (112 days default) emotional cottage request with 3 choices (accept / defer season / stay home).
/// - Automatic linking when Robin finishes Juxxan.ValleyBuddies_ChildCottage, starter furniture, move-in, and Heartfelt Thank-You scene (+250 friendship).
/// - Dynamic tracking if the player moves or demolishes the cottage on Farm.
/// - Unified ModEntry.CurrentTick clock (0 Game1.ticks), Host-authoritative with Co-op sync.
/// </summary>
public sealed class GrownChildIndependenceService
{
    public static GrownChildIndependenceService Instance { get; } = new();

    private const ulong MorningRequestDelayTicks = 120UL; // ~2 seconds after day start
    private const ulong ThankYouCheckIntervalTicks = 30UL;

    private bool _pendingRequestArmed;
    private ulong _requestEarliestTick;
    private string? _pendingRequestChildId;
    private bool _requestShownToday;
    private ulong _nextThankYouCheckTick;
    private ulong _nextFarmZonePromptCheckTick;
    private readonly HashSet<string> _farmZonePromptedThisSession = new(StringComparer.OrdinalIgnoreCase);

    private GrownChildIndependenceService() { }

    public void OnDayStarted()
    {
        _pendingRequestArmed = false;
        _requestEarliestTick = 0UL;
        _pendingRequestChildId = null;
        _requestShownToday = false;
        _nextThankYouCheckTick = 0UL;
        _nextFarmZonePromptCheckTick = 0UL;
        _farmZonePromptedThisSession.Clear();

        if (!Context.IsWorldReady || Game1.player == null)
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return;

        if (Context.IsMainPlayer)
        {
            ReconcileCottagesOnFarm();
            RetryPendingCottageRelocations();
            BringShops();
            GrownChildYard.Morning();
        }

        ArmNaturalIndependenceRequestIfEligible();
    }

    public void OnSaveLoaded()
    {
        _pendingRequestArmed = false;
        _requestEarliestTick = 0UL;
        _pendingRequestChildId = null;
        _requestShownToday = false;
        _nextThankYouCheckTick = 0UL;
        _nextFarmZonePromptCheckTick = 0UL;
        _farmZonePromptedThisSession.Clear();

        if (Context.IsWorldReady && Context.IsMainPlayer && GrownChildRegistryService.Instance.IsSystemActive)
        {
            ReconcileCottagesOnFarm();
        }
    }

    public void OnReturnedToTitle()
    {
        _pendingRequestArmed = false;
        _requestEarliestTick = 0UL;
        _pendingRequestChildId = null;
        _requestShownToday = false;
        _nextThankYouCheckTick = 0UL;
        _nextFarmZonePromptCheckTick = 0UL;
        _farmZonePromptedThisSession.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            _pendingRequestArmed = false;
            _requestEarliestTick = 0UL;
            _pendingRequestChildId = null;
        }
    }

    public void OnBuildingListChanged(BuildingListChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || e.Location == null || (!e.Location.IsOutdoors && e.Location is not Farm) || !e.Location.IsBuildableLocation())
            return;

        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;

        // Co-op demolition safety: even if a Farmhand demolished a Child Cottage via Robin/Wizard remotely,
        // rescue any live villager/partner NPC still inside the removed interior BEFORE GC drops it!
        if (e.Removed != null)
        {
            foreach (var removedB in e.Removed)
            {
                if (removedB == null || !GrownChildBuildingCatalogService.IsChildCottage(removedB))
                    continue;
                // v8.4.0 Cross-map home relocation re-adds the same Building elsewhere: not a demolition
                if (IsBuildingStillPlaced(removedB))
                    continue;
                var indoors = removedB.GetIndoors();
                if (indoors?.characters == null || indoors.characters.Count == 0)
                    continue;
                foreach (var resident in indoors.characters.ToList())
                {
                    if (resident == null)
                        continue;
                    if (!GrownChildRegistryService.Instance.IsPlayerChildNpc(resident))
                    {
                        GrownChildMarriageService.ReleasePartnerBackToValleySchedule(resident);
                    }
                }
            }
        }

        ReconcileCottagesOnFarm();
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || Game1.player == null)
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
        {
            _pendingRequestArmed = false;
            return;
        }

        // Detect same-day in-place cottage moves (Robin/Wizard move updates tileX/tileY without firing BuildingListChanged)
        // v9.0 Phase offset 80: the 120-tick live checks are staggered (Ranch 0, Economy 40, Independence 80)
        if (Context.IsMainPlayer && (gameTick + 80UL) % 120 == 0)
        {
            bool moved = false;
            foreach (var p in reg.GetAllProfiles())
            {
                if (p == null || !p.IsIndependent || string.IsNullOrWhiteSpace(p.AssignedCottageIndoorsName))
                    continue;
                var b = FindAssignedCottageBuilding(p);
                if (b != null && (b.tileX.Value != p.AssignedCottageTileX || b.tileY.Value != p.AssignedCottageTileY))
                {
                    moved = true;
                    break;
                }
            }
            if (moved)
                ReconcileCottagesOnFarm();
        }

        // Periodic re-arm so Co-op Farmhands who receive Host morning profile sync after OnDayStarted still get their prompt
        if ((gameTick + 80UL) % 120 == 0 && !_pendingRequestArmed && !_requestShownToday)
        {
            ArmNaturalIndependenceRequestIfEligible();
        }

        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
            || Game1.fadeToBlack || Game1.globalFade || Game1.paused || Game1.currentMinigame != null
            || Game1.chatBox?.isActive() == true
            || Game1.player.isEating || Game1.player.itemToEat != null
            || Game1.player.UsingTool || !Game1.player.CanMove)
            return;

        // 1. Natural Year-1 independence request in a quiet moment at FarmHouse/Cabin or Farm
        if (_pendingRequestArmed && !_requestShownToday && gameTick >= _requestEarliestTick)
        {
            if (Game1.currentLocation is FarmHouse or Farm && Game1.currentLocation.afterQuestion == null
                && !GrownChildApproachService.Instance.HasActiveApproach)
            {
                if (!string.IsNullOrWhiteSpace(_pendingRequestChildId)
                    && reg.TryGetProfile(_pendingRequestChildId, out var reqProfile)
                    && reqProfile != null
                    && IsEligibleForNaturalIndependenceRequest(reqProfile))
                {
                    _pendingRequestArmed = false;
                    var localFarmer = Game1.player;
                    GrownChildApproachService.Instance.RequestApproachAndSpeak(
                        reqProfile,
                        localFarmer,
                        onArrived: () =>
                        {
                            if (!Context.IsWorldReady || _requestShownToday || !IsEligibleForNaturalIndependenceRequest(reqProfile))
                                return;
                            _requestShownToday = true;
                            ShowIndependenceRequestDialogue(reqProfile, localFarmer);
                        },
                        onCancelled: () =>
                        {
                            if (!_requestShownToday)
                            {
                                _pendingRequestArmed = true;
                                _requestEarliestTick = ModEntry.CurrentTick + 90UL;
                            }
                        });
                    return;
                }
                _pendingRequestArmed = false;
            }
        }

        // 2. Heartfelt Thank-You Scene when owner first visits Farm or the newly built cottage
        if (gameTick % ThankYouCheckIntervalTicks == 0 && gameTick >= _nextThankYouCheckTick
            && !GrownChildApproachService.Instance.HasActiveApproach)
        {
            TryTriggerPendingThankYouScene(Game1.player);
        }

        // 3. v8.9.5 Natural Farm-Zone Question for newly independent Farmer children after Thank-You scene
        if (gameTick % ThankYouCheckIntervalTicks == 0 && gameTick >= _nextFarmZonePromptCheckTick
            && !GrownChildApproachService.Instance.HasActiveApproach)
        {
            TryTriggerPendingFarmZonePrompt(Game1.player);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Eligibility & Natural Request
    // ─────────────────────────────────────────────────────────────────────────

    public static int GetConfiguredDaysBeforeIndependence()
    {
        return Math.Clamp(ModEntry.Config?.DaysBeforeIndependenceRequest ?? 56, 7, 224);
    }

    public static bool IsEligibleForNaturalIndependenceRequest(GrownChildProfile? profile)
    {
        if (profile == null) return false;
        if (profile.IsIndependent || profile.IndependenceApproved || profile.IndependenceDeclinedStayHome)
            return false;
        if (Game1.Date.TotalDays < profile.IndependenceDeferredUntilTotalDay)
            return false;

        int daysGrown = Math.Max(0, Game1.Date.TotalDays - profile.GrownOnTotalDay);
        return daysGrown >= GetConfiguredDaysBeforeIndependence();
    }

    public static bool CanOfferCottageTalkInHub(GrownChildProfile? profile, Farmer? interactingFarmer)
    {
        if (profile == null || interactingFarmer == null)
            return false;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return false;
        if (profile.IsIndependent || profile.IndependenceApproved)
            return false;
        if (profile.OwnerFarmerId != interactingFarmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;

        if (profile.IndependenceDeclinedStayHome)
            return true;

        int daysGrown = Math.Max(0, Game1.Date.TotalDays - profile.GrownOnTotalDay);
        return daysGrown >= GetConfiguredDaysBeforeIndependence();
    }

    private void ArmNaturalIndependenceRequestIfEligible()
    {
        var localFarmer = Game1.player;
        if (localFarmer == null) return;

        var candidate = GrownChildRegistryService.Instance.GetAllProfiles()
            .FirstOrDefault(p =>
                p != null
                && (p.OwnerFarmerId == localFarmer.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer))
                && IsEligibleForNaturalIndependenceRequest(p));

        if (candidate != null)
        {
            _pendingRequestChildId = candidate.ChildNpcId;
            _requestEarliestTick = ModEntry.CurrentTick + MorningRequestDelayTicks;
            _pendingRequestArmed = true;
        }
    }

    public void ShowIndependenceRequestDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string career = I18n.Get(GrownChildCareerRegistry.Resolve(profile).DisplayNameI18nKey);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string speech = I18n.Get("grown_child.independence.request_speech", new
        {
            parentTitle,
            childName = profile.DisplayName,
            career
        });

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.independence.request_question", new
            {
                parentTitle,
                childName = profile.DisplayName
            });

            var responses = new[]
            {
                new Response("accept_cottage", I18n.Get("grown_child.independence.opt_accept", new { childName = profile.DisplayName })),
                new Response("defer_season", I18n.Get("grown_child.independence.opt_defer")),
                new Response("stay_home", I18n.Get("grown_child.independence.opt_stay_home"))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;

                if (string.Equals(answer, "accept_cottage", StringComparison.OrdinalIgnoreCase))
                {
                    var candidates = GrownChildTerritoryHelper.GetAvailableTerritoryLocations(profile.ChildNpcId);
                    if (candidates.Count > 1)
                    {
                        GrownChildMenuLauncher.Enqueue(
                            tag: $"IndependenceTerritoryPicker:{profile.ChildNpcId}",
                            owner: owner,
                            openAction: () =>
                            {
                                if (Game1.currentLocation == null)
                                    return;
                                ShowTerritoryDestinationChoices(profile, owner, candidates);
                            },
                            fromQuestionDialogue: true);
                        return;
                    }
                }

                ApplyIndependenceDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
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
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Independence] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    private void ShowTerritoryDestinationChoices(GrownChildProfile profile, Farmer owner, List<TerritoryLocationCandidate> candidates)
    {
        if (!Context.IsWorldReady || Game1.currentLocation == null || profile == null || owner == null || candidates == null || candidates.Count == 0)
            return;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName };
        string question = I18n.Get("grown_child.territory.choose_question", tokens);

        var responseList = new List<Response>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            var cand = candidates[i];
            string label = cand.IsMainFarm
                ? I18n.Get("grown_child.territory.opt_main_farm")
                : (cand.IsGingerIsland
                    ? I18n.Get("grown_child.territory.opt_ginger_island")
                    : cand.DisplayLabel);
            responseList.Add(new Response($"accept_cottage_loc:{cand.LocationName}", label));
        }

        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, responseList.ToArray(), (_, answer) =>
        {
            if (string.IsNullOrWhiteSpace(answer))
                return;
            ApplyIndependenceDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
        });
    }

    public void ApplyIndependenceDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;

        if (decision is "approve_big_cottage" or "defer_big_cottage" or "keep_small_cottage")
        {
            GrownChildEconomyService.Instance.ApplyBigCottageDecision(childNpcId, decision, fromFarmerId, showFeedbackToLocalPlayer);
            return;
        }
        if (decision is "approve_parent_loan_1000" or "defer_parent_loan" or "repay_parent_loan")
        {
            GrownChildEconomyService.Instance.ApplyParentLoanDecision(childNpcId, decision, fromFarmerId, showFeedbackToLocalPlayer);
            return;
        }
        if (decision is "approve_coop" or "approve_barn" or "defer_ranch" or "not_now_ranch" or GrownChildRanchService.HelpLaterDecision or "clear_ranch_place_review"
            or "approve_big_coop" or "approve_deluxe_coop" or "approve_big_barn" or "approve_deluxe_barn")
        {
            GrownChildRanchService.Instance.ApplyRanchDecision(childNpcId, decision, fromFarmerId, showFeedbackToLocalPlayer);
            return;
        }
        if (decision is "approve_marriage" or "defer_marriage" or "decline_marriage" or "complete_wedding")
        {
            GrownChildMarriageService.Instance.ApplyMarriageDecision(childNpcId, decision, fromFarmerId, showFeedbackToLocalPlayer);
            return;
        }

        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        const string locPrefix = "accept_cottage_loc:";
        bool isTerritoryChoice = decision.StartsWith(locPrefix, StringComparison.OrdinalIgnoreCase);
        string chosenLocName = isTerritoryChoice ? decision.Substring(locPrefix.Length).Trim() : "Farm";
        TerritoryLocationCandidate? chosenCandidate = null;
        if (isTerritoryChoice)
        {
            var candidates = GrownChildTerritoryHelper.GetAvailableTerritoryLocations(profile.ChildNpcId);
            chosenCandidate = candidates.FirstOrDefault(c => string.Equals(c.LocationName, chosenLocName, StringComparison.OrdinalIgnoreCase))
                ?? candidates.FirstOrDefault();
            if (chosenCandidate != null)
                chosenLocName = chosenCandidate.LocationName;
        }
        bool isExistingHouseMove = chosenCandidate != null
            && chosenCandidate.UsesExistingHouse
            && string.Equals(chosenLocName, "IslandWest", StringComparison.OrdinalIgnoreCase);

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
        }
        else if (isTerritoryChoice)
        {
            profile.IndependenceRequested = true;
            profile.IndependenceApproved = true;
            profile.IndependenceDeclinedStayHome = false;
            profile.IndependenceDeferredUntilTotalDay = 0;
            profile.Territory ??= new ChildTerritoryData();

            // v9.3.10 (A3f): the island house is never shared by two siblings
            if (isExistingHouseMove
                && Game1.getLocationFromName("IslandFarmHouse") != null
                && Game1.MasterPlayer?.hasOrWillReceiveMail("Island_UpgradeHouse") == true
                && !GrownChildTerritoryHelper.IsHomeOfAnotherChild("IslandFarmHouse", profile.ChildNpcId))
            {
                profile.IsIndependent = true;
                if (profile.IndependentOnTotalDay <= 0)
                    profile.IndependentOnTotalDay = Game1.Date.TotalDays;
                if (profile.GrowthStage < 2)
                    profile.GrowthStage = 2;
                profile.AssignedCottageIndoorsName = "IslandFarmHouse";
                profile.AssignedCottageTileX = -1;
                profile.AssignedCottageTileY = -1;
                profile.HomeLocationName = "IslandFarmHouse";
                profile.Territory.LocationName = "IslandWest";
                profile.Territory.UsesExistingHouse = true;
                profile.Territory.NormalizeAndSanitize();
                profile.ThankYouScenePlayed = true;
                if (profile.IsRancher)
                    profile.FarmZonePrompted = true;

                if (profile.SavingsGold < 160)
                {
                    int starterGrant = 200 - Math.Max(0, profile.SavingsGold);
                    profile.SavingsGold += starterGrant;
                    // v9.3.11 (N2): a starter grant is not career income
                    GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile,
                        starterGrant,
                        "starter_savings",
                        I18n.Get("grown_child.ledger.kind.starter_savings"),
                        notifyParentIfSale: false);
                }

                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true, warpToHome: false);
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren] Established '{profile.DisplayName}' ({profile.ChildNpcId}) on IslandWest using existing IslandFarmHouse.",
                    LogLevel.Info);
            }
            else
            {
                profile.Territory.LocationName = string.IsNullOrWhiteSpace(chosenLocName) ? "Farm" : chosenLocName;
                profile.Territory.UsesExistingHouse = false;
                profile.Territory.NormalizeAndSanitize();
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
                ReconcileCottagesOnFarm();
            }
        }
        else
        {
            switch (decision)
            {
                case "accept_cottage":
                    profile.IndependenceRequested = true;
                    profile.IndependenceApproved = true;
                    profile.IndependenceDeclinedStayHome = false;
                    profile.IndependenceDeferredUntilTotalDay = 0;
                    profile.Territory ??= new ChildTerritoryData();
                    profile.Territory.LocationName = "Farm";
                    profile.Territory.UsesExistingHouse = false;
                    profile.Territory.NormalizeAndSanitize();
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
                    ReconcileCottagesOnFarm();
                    break;

                case "defer_season":
                    profile.IndependenceRequested = true;
                    profile.IndependenceApproved = false;
                    profile.IndependenceDeclinedStayHome = false;
                    profile.IndependenceDeferredUntilTotalDay = Game1.Date.TotalDays + 28;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    break;

                case "stay_home":
                    profile.IndependenceRequested = true;
                    profile.IndependenceApproved = false;
                    profile.IndependenceDeclinedStayHome = true;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    break;
            }
        }

        if (!showFeedbackToLocalPlayer)
            return;

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            location = chosenCandidate?.DisplayLabel ?? chosenLocName
        };
        if (isTerritoryChoice)
        {
            Game1.playSound("dwop");
            npc?.doEmote(20);
            if (isExistingHouseMove)
            {
                ShowNpcOrHudResponse(npc, I18n.Get("grown_child.territory.reply_island_move", tokens), "$h");
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.hud_island_moved", tokens), HUDMessage.newQuest_type));
            }
            else
            {
                ShowNpcOrHudResponse(npc, I18n.Get("grown_child.independence.reply_accept", tokens), "$h");
                string hudKey = chosenCandidate != null && !chosenCandidate.IsMainFarm
                    ? "grown_child.territory.hud_build_at_location"
                    : "grown_child.independence.hud_robin_unlocked";
                Game1.addHUDMessage(new HudNotice(I18n.Get(hudKey, tokens), HUDMessage.newQuest_type));
            }
            return;
        }
        switch (decision)
        {
            case "accept_cottage":
                Game1.playSound("dwop");
                npc?.doEmote(20);
                ShowNpcOrHudResponse(npc, I18n.Get("grown_child.independence.reply_accept", tokens), "$h");
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.independence.hud_robin_unlocked", tokens), HUDMessage.newQuest_type));
                break;

            case "defer_season":
                npc?.doEmote(32);
                ShowNpcOrHudResponse(npc, I18n.Get("grown_child.independence.reply_defer", tokens), "$h");
                break;

            case "stay_home":
                npc?.doEmote(20);
                ShowNpcOrHudResponse(npc, I18n.Get("grown_child.independence.reply_stay_home", tokens), "$h");
                break;
        }
    }

    private static void ShowNpcOrHudResponse(NPC? npc, string text, string portraitTag)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        if (npc != null)
        {
            try
            {
                Game1.DrawDialogue(new Dialogue(npc, null, $"{text}{portraitTag}"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Independence] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        Game1.addHUDMessage(new HudNotice(text, HUDMessage.newQuest_type));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Cottage Discovery, Move Tracking, Demolition Recovery & Linking
    // ─────────────────────────────────────────────────────────────────────────

    public static List<GameLocation> GetAllBuildableOutdoorLocations()
    {
        var result = new List<GameLocation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var farm = Game1.getFarm();
        if (farm != null && !string.IsNullOrWhiteSpace(farm.NameOrUniqueName) && seen.Add(farm.NameOrUniqueName))
        {
            result.Add(farm);
        }

        if (Game1.locations != null)
        {
            for (int i = 0; i < Game1.locations.Count; i++)
            {
                var loc = Game1.locations[i];
                if (loc == null || !loc.IsOutdoors || !loc.IsBuildableLocation())
                    continue;
                string name = loc.NameOrUniqueName;
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                    continue;
                result.Add(loc);
            }
        }

        return result;
    }

    public static Building? FindAssignedCottageBuilding(GrownChildProfile? profile)
    {
        return FindAssignedCottageBuildingWithLocation(profile, out _);
    }

    public static Building? FindAssignedCottageBuildingWithLocation(GrownChildProfile? profile, out GameLocation? foundLocation)
    {
        foundLocation = null;
        if (profile == null
            || string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            || profile.Territory?.UsesExistingHouse == true)
        {
            return null;
        }

        // 1. Check the child's resolved territory location first
        var preferredLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (preferredLoc?.buildings != null)
        {
            foreach (var b in preferredLoc.buildings)
            {
                if (b == null || !GrownChildBuildingCatalogService.IsChildCottage(b))
                    continue;

                string? indoorsName = b.GetIndoorsName();
                if (!string.IsNullOrWhiteSpace(indoorsName)
                    && string.Equals(indoorsName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                {
                    foundLocation = preferredLoc;
                    return b;
                }
            }
        }

        // 2. Fallback scan across all buildable outdoor locations (modded farms, Frontier, Grampleton Fields, etc.)
        var buildableLocs = GetAllBuildableOutdoorLocations();
        for (int i = 0; i < buildableLocs.Count; i++)
        {
            var loc = buildableLocs[i];
            if (loc == null || ReferenceEquals(loc, preferredLoc) || loc.buildings == null)
                continue;

            foreach (var b in loc.buildings)
            {
                if (b == null || !GrownChildBuildingCatalogService.IsChildCottage(b))
                    continue;

                string? indoorsName = b.GetIndoorsName();
                if (!string.IsNullOrWhiteSpace(indoorsName)
                    && string.Equals(indoorsName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                {
                    foundLocation = loc;
                    return b;
                }
            }
        }

        return null;
    }

    public void ReconcileCottagesOnFarm()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        var buildableLocs = GetAllBuildableOutdoorLocations();
        if (buildableLocs.Count == 0)
            return;

        var reg = GrownChildRegistryService.Instance;
        var profiles = reg.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        // v9.3.10 (A3a): index cottages on EVERY loaded map that holds buildings, not only maps that currently report
        // IsBuildableLocation(). A modded map whose buildable flag changes must never make a standing cottage look
        // demolished (which revoked independence and wiped decor / upgrade / partner state).
        var scanLocs = new List<GameLocation>(buildableLocs);
        if (Game1.locations != null)
        {
            for (int i = 0; i < Game1.locations.Count; i++)
            {
                var extra = Game1.locations[i];
                if (extra?.buildings == null || extra.buildings.Count == 0 || scanLocs.Contains(extra))
                    continue;
                scanLocs.Add(extra);
            }
        }

        var cottagesByIndoors = new Dictionary<string, (Building Cottage, GameLocation HostLoc)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < scanLocs.Count; i++)
        {
            var loc = scanLocs[i];
            if (loc?.buildings == null)
                continue;

            foreach (var b in loc.buildings)
            {
                if (!GrownChildBuildingCatalogService.IsChildCottage(b))
                    continue;

                string? indoorsName = b.GetIndoorsName();
                if (!string.IsNullOrWhiteSpace(indoorsName))
                {
                    cottagesByIndoors[indoorsName] = (b, loc);
                }
            }
        }

        bool anyChanged = false;
        var claimedIndoors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pass 1: Verify existing independent children (respecting IslandFarmHouse / UsesExistingHouse + multi-farm cottages)
        foreach (var profile in profiles)
        {
            if (!profile.IsIndependent)
                continue;

            // v8.4.0 A territory the player deliberately moved to another unlocked map is decoupled from the home:
            // never pull it back to the home's map (the child commutes / lives in a home elsewhere).
            bool territoryDecoupled = profile.Territory != null
                && profile.Territory.HasBounds
                && GrownChildTerritoryHelper.IsUnlockedExpansionLocation(profile.Territory.LocationName);

            // CRITICAL: Preserve existing-house residency (IslandFarmHouse or a generic existing home) — never revoke independence!
            if (profile.Territory?.UsesExistingHouse == true)
            {
                // A cottage parked while living in an existing house stays claimed (furniture / beds preserved)
                if (!string.IsNullOrWhiteSpace(profile.Territory.ParkedCottageIndoorsName)
                    && cottagesByIndoors.ContainsKey(profile.Territory.ParkedCottageIndoorsName))
                    claimedIndoors.Add(profile.Territory.ParkedCottageIndoorsName);

                string homeName = profile.AssignedCottageIndoorsName ?? string.Empty;
                bool isIslandHome = string.IsNullOrWhiteSpace(homeName)
                    || string.Equals(homeName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase);
                if (!isIslandHome && Game1.getLocationFromName(homeName) != null)
                {
                    // Generic existing home still loaded: only keep HomeLocationName in sync
                    if (!string.Equals(profile.HomeLocationName, homeName, StringComparison.OrdinalIgnoreCase))
                    {
                        profile.HomeLocationName = homeName;
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                        anyChanged = true;
                    }
                    continue;
                }

                if (!isIslandHome)
                {
                    // The generic home is gone (map removed): fall back to the parked cottage when it still stands
                    string parked = profile.Territory.ParkedCottageIndoorsName;
                    if (!string.IsNullOrWhiteSpace(parked) && cottagesByIndoors.TryGetValue(parked, out var parkedFound))
                    {
                        LinkHomeToCottage(profile, parkedFound.Cottage, parked, parkedFound.HostLoc);
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true, warpToHome: true);
                        anyChanged = true;
                        ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Existing home '{homeName}' of '{profile.DisplayName}' is no longer loaded: moved back into parked cottage '{parked}'.", LogLevel.Warn);
                        continue;
                    }
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Existing home '{homeName}' of '{profile.DisplayName}' is no longer loaded; trying the island house fallback.", LogLevel.Warn);
                }

                // v9.3.10 (A3f): never move a second sibling into an island house another child already lives in
                bool islandHouseReady = Game1.getLocationFromName("IslandFarmHouse") != null
                    && Game1.MasterPlayer?.hasOrWillReceiveMail("Island_UpgradeHouse") == true
                    && !GrownChildTerritoryHelper.IsHomeOfAnotherChild("IslandFarmHouse", profile.ChildNpcId);
                if (islandHouseReady)
                {
                    bool keepTerritory = territoryDecoupled;
                    bool needsSync = !string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(profile.HomeLocationName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(profile.Territory.HomeExteriorLocationName, "IslandWest", StringComparison.OrdinalIgnoreCase)
                        || (!keepTerritory && !string.Equals(profile.Territory.LocationName, "IslandWest", StringComparison.OrdinalIgnoreCase));
                    if (needsSync)
                    {
                        profile.AssignedCottageIndoorsName = "IslandFarmHouse";
                        profile.HomeLocationName = "IslandFarmHouse";
                        profile.Territory.HomeExteriorLocationName = "IslandWest";
                        if (!keepTerritory)
                            profile.Territory.LocationName = "IslandWest";
                        profile.Territory.UsesExistingHouse = true;
                        profile.Territory.NormalizeAndSanitize();
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                        anyChanged = true;
                    }
                }
                continue;
            }

            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && cottagesByIndoors.TryGetValue(profile.AssignedCottageIndoorsName, out var found))
            {
                Building existingCottage = found.Cottage;
                GameLocation foundLoc = found.HostLoc;
                claimedIndoors.Add(profile.AssignedCottageIndoorsName);
                NormalizeCottageDoorAndWarps(existingCottage, foundLoc);

                if (existingCottage.daysOfConstructionLeft.Value <= 0)
                {
                    GrownChildBuildingCatalogService.EnsureCottageStarterFurniture(existingCottage);

                    if (GrownChildBuildingCatalogService.IsBigChildCottage(existingCottage)
                        && existingCottage.daysUntilUpgrade.Value <= 0
                        && !profile.BigCottageUpgraded)
                    {
                        GrownChildEconomyService.Instance.OnBigCottageUpgradeCompleted(profile, existingCottage);
                        anyChanged = true;
                    }
                }

                string foundLocName = string.IsNullOrWhiteSpace(foundLoc.NameOrUniqueName) ? "Farm" : foundLoc.NameOrUniqueName;
                bool territoryChanged = profile.Territory == null
                    || (!territoryDecoupled && !string.Equals(profile.Territory.LocationName, foundLocName, StringComparison.OrdinalIgnoreCase))
                    || profile.Territory.UsesExistingHouse;

                if (profile.AssignedCottageTileX != existingCottage.tileX.Value
                    || profile.AssignedCottageTileY != existingCottage.tileY.Value
                    || !string.Equals(profile.HomeLocationName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase)
                    || territoryChanged)
                {
                    profile.AssignedCottageTileX = existingCottage.tileX.Value;
                    profile.AssignedCottageTileY = existingCottage.tileY.Value;
                    profile.HomeLocationName = profile.AssignedCottageIndoorsName;
                    profile.Territory ??= new ChildTerritoryData();
                    if (!territoryDecoupled)
                        profile.Territory.LocationName = foundLocName;
                    profile.Territory.UsesExistingHouse = false;
                    profile.Territory.NormalizeAndSanitize();
                    anyChanged = true;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren] Updated cottage coordinates for '{profile.DisplayName}' -> {foundLocName}({profile.AssignedCottageTileX},{profile.AssignedCottageTileY}) [{profile.AssignedCottageIndoorsName}].",
                        LogLevel.Info);
                }
            }
            else
            {
                // v9.3.10 (A3a): only a REAL demolition revokes independence. When the cottage interior still resolves, or
                // the map that hosts the child's home / territory is not loaded right now (modded map missing or renamed),
                // the cottage may simply be unreachable: keep every piece of state and retry on the next reconcile.
                if (IsCottageStateUnresolvedRatherThanDemolished(profile))
                {
                    if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                        claimedIndoors.Add(profile.AssignedCottageIndoorsName);
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren] Cottage '{profile.AssignedCottageIndoorsName}' of '{profile.DisplayName}' not found on any loaded map, but its home map is unavailable or its interior still exists: independence kept (no demolition assumed).",
                        LogLevel.Warn);
                    continue;
                }

                // Cottage was demolished — gracefully move child back to FarmHouse / Cabin AND safely release/rescue any partner NPC!
                if (!string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                {
                    var pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                    if (pNpc == null)
                    {
                        try { Game1.AddCharacterIfNecessary(profile.PartnerNpcId); }
                        catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren] Could not restore partner '{profile.PartnerNpcId}' before cottage-removal release: {ex.Message}", LogLevel.Trace); }
                        pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                    }
                    if (pNpc != null)
                    {
                        GrownChildMarriageService.ReleasePartnerBackToValleySchedule(pNpc);
                    }
                }

                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                var ownerHome = owner != null ? Utility.getHomeOfFarmer(owner) : null;
                string fallbackHome = ownerHome?.NameOrUniqueName ?? "FarmHouse";

                profile.IsIndependent = false;
                profile.IndependentOnTotalDay = 0;
                profile.BigCottageUpgraded = false;
                profile.BigCottageUpgradeRequested = false;
                profile.PendingRobinErrandKind = string.Empty;
                profile.GrowthStage = 1;
                profile.AssignedCottageIndoorsName = string.Empty;
                profile.AssignedCottageTileX = -1;
                profile.AssignedCottageTileY = -1;
                profile.HomeLocationName = fallbackHome;
                profile.InstalledDecorStepIds?.Clear();
                profile.AppliedWallpaperAndFloor = false;
                profile.Territory ??= new ChildTerritoryData();
                // v9.1.1 (Q10): never project the previous map's bounds / custom garden zone onto the Farm
                bool wasOnOtherMap = !string.Equals(profile.Territory.LocationName ?? "Farm", "Farm", StringComparison.OrdinalIgnoreCase);
                if (wasOnOtherMap)
                {
                    profile.Territory.SetBoundsRect(Rectangle.Empty);
                    profile.Territory.ColoredZones?.Clear();
                    profile.HasCustomMiniFarmZone = false;
                }
                profile.Territory.LocationName = "Farm";
                profile.Territory.UsesExistingHouse = false;
                profile.Territory.NormalizeAndSanitize();
                GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                anyChanged = true;

                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true, warpToHome: true);
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren] Cottage removed for '{profile.DisplayName}' — safely returned home to '{fallbackHome}' and released partner (previousMapBoundsCleared={wasOnOtherMap}).",
                    LogLevel.Info);

                // v9.1.1 (Q10): visible notice to the owner (host HUD or private Co-op notice)
                string demolishedText = I18n.Get("grown_child.independence.cottage_demolished_notice", new { childName = profile.DisplayName });
                if (owner == null || owner.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
                    Game1.addHUDMessage(new HudNotice(demolishedText, HUDMessage.newQuest_type));
                else
                    ModEntry.MultiplayerSync?.SendPrivateNotice(owner.UniqueMultiplayerID, demolishedText, isError: false, hudType: HUDMessage.newQuest_type);
            }
        }

        // Pass 2: Link any newly completed unassigned ChildCottage on any buildable location to an approved child
        foreach (var kv in cottagesByIndoors)
        {
            string indoorsName = kv.Key;
            Building cottage = kv.Value.Cottage;
            GameLocation hostLoc = kv.Value.HostLoc;
            if (claimedIndoors.Contains(indoorsName))
                continue;
            if (cottage.daysOfConstructionLeft.Value > 0)
                continue;

            string hostLocName = string.IsNullOrWhiteSpace(hostLoc.NameOrUniqueName) ? "Farm" : hostLoc.NameOrUniqueName;
            // v9.3.10 (A3f): a cottage owned by a farmer goes to a waiting child of THAT farmer first (Co-op safety). It is
            // linked to another farmer's child only when that is the single child waiting in the whole save (unambiguous,
            // e.g. the host built it for a farmhand's child); an unowned legacy cottage (owner 0) may go to any child.
            long cottageOwnerId = cottage.owner.Value;
            bool IsOwnerCompatible(GrownChildProfile p) => cottageOwnerId == 0 || p.OwnerFarmerId == cottageOwnerId;
            var allWaiting = profiles.Where(p => p != null && p.IndependenceApproved && !p.IsIndependent).ToList();
            var waitingChild = allWaiting.FirstOrDefault(p =>
                    IsOwnerCompatible(p)
                    && string.Equals(p.EffectiveTerritoryLocationName, hostLocName, StringComparison.OrdinalIgnoreCase))
                ?? allWaiting.FirstOrDefault(IsOwnerCompatible)
                ?? (allWaiting.Count == 1 ? allWaiting[0] : null);
            if (waitingChild == null)
                continue;

            LinkCottageToProfile(waitingChild, cottage, indoorsName, hostLoc);
            claimedIndoors.Add(indoorsName);
            anyChanged = true;
        }

        if (anyChanged)
        {
            GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
            GrownChildTerritoryHelper.InvalidateReachabilityCache();
        }
    }

    /// <summary>
    /// v9.3.10 (A3a): true when a missing cottage cannot be told apart from an unloaded map: the map that hosts the
    /// child's home or territory is not loaded at all (modded map removed / renamed / not yet registered). Interior
    /// lookups are intentionally NOT used (the vanilla location lookup cache may still hold a demolished interior).
    /// </summary>
    private static bool IsCottageStateUnresolvedRatherThanDemolished(GrownChildProfile profile)
    {
        if (profile?.Territory == null)
            return false;

        static bool IsNamedMapMissing(string? locName)
        {
            if (string.IsNullOrWhiteSpace(locName)
                || string.Equals(locName, "Farm", StringComparison.OrdinalIgnoreCase))
                return false;
            return Game1.getLocationFromName(locName.Trim()) == null;
        }

        // The cottage is built on the child's territory map (HomeExteriorLocationName is only used by existing houses)
        return IsNamedMapMissing(profile.EffectiveTerritoryLocationName);
    }

    private static void NormalizeCottageDoorAndWarps(Building? cottage, GameLocation? hostLoc)
    {
        if (cottage == null)
            return;

        try
        {
            if (hostLoc != null && !string.IsNullOrWhiteSpace(hostLoc.NameOrUniqueName)
                && !string.Equals(cottage.parentLocationName.Value, hostLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            {
                cottage.parentLocationName.Value = hostLoc.NameOrUniqueName;
            }
            // v8.4.0 Cross-map relocation: the interior must also know its new parent map (exit warps / GetParentLocation)
            var indoors = cottage.GetIndoors();
            if (indoors != null && hostLoc != null && !string.IsNullOrWhiteSpace(hostLoc.NameOrUniqueName)
                && !string.Equals(indoors.parentLocationName.Value, hostLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            {
                indoors.parentLocationName.Value = hostLoc.NameOrUniqueName;
            }

            int expectedDoorY = Math.Max(0, cottage.tilesHigh.Value - 1);
            if (cottage.humanDoor.Value.X < 0)
                cottage.humanDoor.X = 2;
            if (cottage.humanDoor.Value.Y < expectedDoorY)
                cottage.humanDoor.Y = expectedDoorY;

            cottage.updateInteriorWarps();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren] Could not normalize cottage door/warps for '{cottage.GetIndoorsName()}' on '{hostLoc?.NameOrUniqueName ?? "?"}': {ex.Message}", LogLevel.Warn);
        }
    }

    private void LinkCottageToProfile(GrownChildProfile profile, Building cottage, string indoorsName, GameLocation? hostLoc = null)
    {
        NormalizeCottageDoorAndWarps(cottage, hostLoc ?? Game1.getFarm());
        GrownChildBuildingCatalogService.EnsureCottageStarterFurniture(cottage);

        profile.IsIndependent = true;
        if (profile.IndependentOnTotalDay <= 0)
            profile.IndependentOnTotalDay = Game1.Date.TotalDays;
        if (GrownChildBuildingCatalogService.IsBigChildCottage(cottage))
        {
            profile.BigCottageUpgraded = true;
            profile.BigCottageUpgradeRequested = false;
            profile.GrowthStage = 4;
        }
        else if (profile.GrowthStage < 2)
        {
            profile.GrowthStage = 2;
        }
        profile.IndependenceApproved = true;
        profile.IndependenceRequested = true;
        profile.IndependenceDeclinedStayHome = false;
        profile.AssignedCottageIndoorsName = indoorsName;
        profile.AssignedCottageTileX = cottage.tileX.Value;
        profile.AssignedCottageTileY = cottage.tileY.Value;
        profile.HomeLocationName = indoorsName;
        profile.Territory ??= new ChildTerritoryData();
        string oldTerrLocName = profile.EffectiveTerritoryLocationName;
        string newTerrLocName = !string.IsNullOrWhiteSpace(hostLoc?.NameOrUniqueName)
            ? hostLoc.NameOrUniqueName
            : oldTerrLocName;
        if (!string.Equals(oldTerrLocName, newTerrLocName, StringComparison.OrdinalIgnoreCase))
        {
            profile.Territory.SetBoundsRect(Rectangle.Empty);
            profile.Territory.ColoredZones?.Clear();
            LogClearModeResetIfActive(profile, newTerrLocName, "cottage moved to another map");
            profile.Territory.ClearEntireReachableMap = false;
            profile.HasCustomMiniFarmZone = false;
        }
        profile.Territory.LocationName = newTerrLocName;
        profile.Territory.UsesExistingHouse = false;
        profile.Territory.NormalizeAndSanitize();

        if (profile.IsMarried)
        {
            GrownChildMarriageService.EnsureDoubleBedInCottage(profile);
        }

        // v8.9.0 Realistic Year-1 starter savings (200g) upon moving into their first cottage so they can buy real seeds!
        if (profile.SavingsGold < 160)
        {
            int starterGrant = 200 - Math.Max(0, profile.SavingsGold);
            profile.SavingsGold += starterGrant;
            // v9.3.11 (N2): a starter grant is not career income
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                starterGrant,
                "starter_savings",
                I18n.Get("grown_child.ledger.kind.starter_savings"),
                notifyParentIfSale: false);
        }

        var existingNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        bool playerWatchingChild = existingNpc?.currentLocation != null && Game1.player?.currentLocation == existingNpc.currentLocation;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true, warpToHome: !playerWatchingChild);
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren] Linked completed Child Cottage '{indoorsName}' at ({profile.AssignedCottageTileX},{profile.AssignedCottageTileY}) to '{profile.DisplayName}' ({profile.ChildNpcId}).",
            LogLevel.Info);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Heartfelt Thank-You Scene (+250 friendship)
    // ─────────────────────────────────────────────────────────────────────────

    private void TryTriggerPendingThankYouScene(Farmer localPlayer)
    {
        if (localPlayer == null || Game1.currentLocation == null)
            return;

        string locName = Game1.currentLocation.NameOrUniqueName ?? string.Empty;

        // Iterate all eligible profiles instead of sticking to index 0 so a busy/recruited sibling never starves another!
        var candidates = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < candidates.Count; i++)
        {
            var pending = candidates[i];
            if (pending == null
                || !pending.IsIndependent
                || pending.ThankYouScenePlayed)
            {
                continue;
            }
            if (pending.OwnerFarmerId != localPlayer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
                continue;

            bool inRelevantLoc = string.Equals(locName, pending.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(pending.AssignedCottageIndoorsName)
                    && string.Equals(locName, pending.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));
            if (!inRelevantLoc)
                continue;

            if (GrownChildControlArbiter.GetActiveOwner(pending.ChildNpcId) == ChildControlOwner.CompanionOrJob)
                continue;

            _nextThankYouCheckTick = ModEntry.CurrentTick + 120UL;
            var targetProfile = pending;
            bool started = GrownChildApproachService.Instance.RequestApproachAndSpeak(
                targetProfile,
                localPlayer,
                onArrived: () =>
                {
                    if (!Context.IsWorldReady || targetProfile.ThankYouScenePlayed)
                        return;
                    PlayThankYouScene(targetProfile, localPlayer);
                },
                onCancelled: () =>
                {
                    _nextThankYouCheckTick = ModEntry.CurrentTick + 90UL;
                },
                preferCottageDoor: true);
            if (started)
                return;
        }
    }

    /// <summary>
    /// Interactive fallback: if the owner talks directly to an independent grown child whose Thank-You Scene
    /// has not played yet, launch the Thank-You Cutscene immediately instead of a generic greeting.
    /// </summary>
    public bool TryTriggerThankYouFromDirectTalk(NPC? speaker, Farmer? localPlayer)
    {
        if (!Context.IsWorldReady || speaker == null || localPlayer == null)
            return false;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return false;
        if (!GrownChildRegistryService.Instance.TryGetProfile(speaker.Name, out var profile) || profile == null)
            return false;
        if (!profile.IsIndependent || profile.ThankYouScenePlayed)
            return false;
        if (profile.OwnerFarmerId != localPlayer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;

        return PlayThankYouScene(profile, localPlayer);
    }

    public bool PlayThankYouScene(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return false;

        _nextThankYouCheckTick = ModEntry.CurrentTick + 150UL;

        // Open via GrownChildMenuLauncher and mark ThankYouScenePlayed = true ONLY once the cutscene menu
        // is successfully created and assigned to Game1.activeClickableMenu (never prematurely before launch!).
        GrownChildMenuLauncher.Enqueue(
            tag: $"ThankYouScene:{profile.ChildNpcId}",
            owner: owner,
            openAction: () =>
            {
                if (!Context.IsWorldReady || profile.ThankYouScenePlayed || Game1.currentLocation == null)
                    return;

                // whoever gets the key has to be there; if not, another moment will do
                if (Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false) is not { } npc)
                    return;
                var menu = new KeyRoom(
                    owner,
                    profile,
                    npc,
                    after: () =>
                    {
                        GrownChildRegistryService.Instance.RecordThankYouSceneClosed(profile.ChildNpcId);
                        if (!Context.IsWorldReady)
                            return;

                        if (profile.IsFarmer && !profile.FarmZonePrompted && ModEntry.Config?.EnableIndependentChildMiniFarm != false)
                        {
                            _nextFarmZonePromptCheckTick = ModEntry.CurrentTick + 180UL;
                            GrownChildMenuLauncher.Enqueue(
                                tag: $"PostThankYouFarmZone:{profile.ChildNpcId}",
                                owner: owner,
                                openAction: () =>
                                {
                                    if (profile.FarmZonePrompted)
                                        return;
                                    ShowFarmZonePromptDialogue(profile, owner);
                                },
                                fromQuestionDialogue: false,
                                minDelayTicks: 3UL,
                                maxWaitTicks: 150UL);
                            return;
                        }

                        if (profile.IsRancher && string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName)
                            && !profile.CoopRequested && GrownChildRanchService.FindOwnedCoop(profile) == null
                            && ModEntry.Config?.EnableIndependentChildMiniFarm != false)
                        {
                            GrownChildMenuLauncher.Enqueue(
                                tag: $"PostThankYouCoop:{profile.ChildNpcId}",
                                owner: owner,
                                openAction: () =>
                                {
                                    if (profile.CoopRequested)
                                        return;
                                    GrownChildRanchService.Instance.ShowRanchBuildRequestDialogue(profile, owner, "Coop");
                                },
                                fromQuestionDialogue: false,
                                minDelayTicks: 3UL,
                                maxWaitTicks: 150UL);
                            return;
                        }

                        if (!Context.IsMainPlayer || npc == null || npc.IsInvisible)
                            return;

                        npc.doEmote(20);
                        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                        if (profile.IsFarmer && ModEntry.Config?.EnableIndependentChildMiniFarm != false)
                        {
                            GrownChildMiniFarmService.Instance.KickstartImmediateGardenRoutine(profile);
                        }
                        else if (npc.currentLocation != null
                            && string.Equals(npc.currentLocation.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                        {
                            Point porch = GetCottageDoorExteriorTile(profile);
                            if (porch != Point.Zero && Vector2.Distance(npc.Tile, porch.ToVector2()) > 2.2f)
                            {
                                NpcActionExecutor.TryStartPathTo(npc, npc.currentLocation, porch, allowWarpExit: false);
                            }
                        }
                    });

                Game1.activeClickableMenu = menu;

                // Mark played & persist ONLY after the menu is live on screen!
                if (Context.IsMainPlayer)
                {
                    profile.ThankYouScenePlayed = true;
                    GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                else
                {
                    profile.ThankYouScenePlayed = true;
                    ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(profile.ChildNpcId, "mark_thank_you_played");
                }

                if (npc != null)
                {
                    npc.faceGeneralDirection(owner.Position);
                    npc.doEmote(20);
                    try { owner.changeFriendship(250, npc); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Independence] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                }
            },
            fromQuestionDialogue: false,
            minDelayTicks: 1UL,
            maxWaitTicks: 120UL);
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Natural Farm-Zone Selection Question (v8.9.5)
    // ─────────────────────────────────────────────────────────────────────────

    private void TryTriggerPendingFarmZonePrompt(Farmer localPlayer)
    {
        if (localPlayer == null || Game1.currentLocation == null || !Game1.currentLocation.IsOutdoors || Game1.currentLocation.afterQuestion != null)
            return;
        if (ModEntry.Config?.EnableIndependentChildMiniFarm == false)
            return;

        string currentLocName = Game1.currentLocation.NameOrUniqueName ?? string.Empty;
        var pending = GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault(p =>
            p != null
            && p.IsIndependent
            && p.IsFarmer
            && p.ThankYouScenePlayed
            && !p.FarmZonePrompted
            && !_farmZonePromptedThisSession.Contains(p.ChildNpcId)
            && string.Equals(p.EffectiveTerritoryLocationName, currentLocName, StringComparison.OrdinalIgnoreCase)
            && (p.OwnerFarmerId == localPlayer.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)));

        if (pending == null)
            return;

        _nextFarmZonePromptCheckTick = ModEntry.CurrentTick + 180UL;
        GrownChildApproachService.Instance.RequestApproachAndSpeak(
            pending,
            localPlayer,
            onArrived: () =>
            {
                if (!Context.IsWorldReady || pending.FarmZonePrompted || _farmZonePromptedThisSession.Contains(pending.ChildNpcId))
                    return;
                ShowFarmZonePromptDialogue(pending, localPlayer);
            },
            onCancelled: () =>
            {
                _nextFarmZonePromptCheckTick = ModEntry.CurrentTick + 120UL;
            },
            preferCottageDoor: true);
    }

    public void ShowFarmZonePromptDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null || !profile.IsFarmer)
            return;

        _farmZonePromptedThisSession.Add(profile.ChildNpcId);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var tokens = new { parentTitle, childName = profile.DisplayName };
        string speech = I18n.Get("grown_child.farm_zone.ask_speech", tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.farm_zone.ask_question", tokens);
            var responses = new[]
            {
                new Response("pick_farm_zone", I18n.Get("grown_child.farm_zone.opt_pick", tokens)),
                new Response("auto_farm_zone", I18n.Get("grown_child.farm_zone.opt_auto", tokens))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (Farmer who, string answer) =>
            {
                Farmer activeFarmer = who ?? owner ?? Game1.player;
                if (string.Equals(answer, "pick_farm_zone", StringComparison.OrdinalIgnoreCase))
                {
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"FarmZonePicker:{profile.ChildNpcId}",
                        owner: activeFarmer,
                        openAction: () =>
                        {
                            Game1.activeClickableMenu = new GrownChildFarmZoneMenu(activeFarmer, profile);
                        },
                        fromQuestionDialogue: true);
                }
                else if (string.Equals(answer, "auto_farm_zone", StringComparison.OrdinalIgnoreCase))
                {
                    GrownChildMiniFarmService.Instance.ApplyMiniFarmZoneAssignment(
                        profile,
                        Rectangle.Empty,
                        clear: true,
                        markPrompted: true,
                        actingFarmer: activeFarmer,
                        showLocalFeedback: true);
                    DelayedAction.functionAfterDelay(() => NpcActionExecutor.EnsurePlayerControlReleased(activeFarmer, Game1.currentLocation), 220);
                }
                else
                {
                    DelayedAction.functionAfterDelay(() => NpcActionExecutor.EnsurePlayerControlReleased(activeFarmer, Game1.currentLocation), 220);
                }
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
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Independence] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    /// <summary>
    /// v9.2.1 Returns the fixed architectural exterior door tile of the child's house/cottage WITHOUT shifting
    /// when temporary debris (stones/twigs) sits on the doorstep. Used for the entrance safety margin so debris
    /// can never displace the protected 3x3 zone.
    /// </summary>
    public static Point GetFixedCottageDoorExteriorTile(GrownChildProfile? profile)
    {
        if (profile == null)
            return Point.Zero;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);

        if (profile.Territory?.UsesExistingHouse == true && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            string homeExteriorName = GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile);
            var homeExterior = Game1.getLocationFromName(homeExteriorName) ?? terrLoc;
            bool isIslandHouse = string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase);
            Point storedDoor = profile.Territory.HomeDoorX >= 0 && profile.Territory.HomeDoorY >= 0
                ? new Point(profile.Territory.HomeDoorX, profile.Territory.HomeDoorY)
                : Point.Zero;
            if (storedDoor != Point.Zero && !isIslandHouse)
                return storedDoor;

            Point resolvedDoor = storedDoor != Point.Zero
                ? storedDoor
                : (isIslandHouse ? new Point(77, 41) : Point.Zero);

            bool foundWarpOrDoor = false;
            if (homeExterior?.warps != null)
            {
                for (int i = 0; i < homeExterior.warps.Count; i++)
                {
                    var w = homeExterior.warps[i];
                    if (w != null && string.Equals(w.TargetName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedDoor = new Point(w.X, w.Y + 1);
                        foundWarpOrDoor = true;
                        break;
                    }
                }
            }
            if (!foundWarpOrDoor && homeExterior?.doors != null)
            {
                foreach (var kv in homeExterior.doors.Pairs)
                {
                    if (string.Equals(kv.Value, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedDoor = new Point(kv.Key.X, kv.Key.Y + 1);
                        break;
                    }
                }
            }

            return resolvedDoor;
        }

        var b = FindAssignedCottageBuildingWithLocation(profile, out var buildingLoc);
        var targetLoc = buildingLoc ?? terrLoc;
        if (b != null)
        {
            int doorRelX = b.humanDoor.Value.X >= 0 ? b.humanDoor.Value.X : 2;
            int doorRelY = Math.Max(b.humanDoor.Value.Y, Math.Max(0, b.tilesHigh.Value - 1));
            int minExteriorY = b.tileY.Value + Math.Max(1, b.tilesHigh.Value);
            int dx = b.tileX.Value + doorRelX;
            int dy = Math.Max(b.tileY.Value + doorRelY + 1, minExteriorY);

            var indoors = b.GetIndoors();
            if (indoors?.warps != null && targetLoc != null)
            {
                for (int i = 0; i < indoors.warps.Count; i++)
                {
                    var w = indoors.warps[i];
                    if (w == null)
                        continue;
                    bool matchesTarget = string.Equals(w.TargetName, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(w.TargetName, targetLoc.Name, StringComparison.OrdinalIgnoreCase);
                    if (matchesTarget && w.TargetX == dx && w.TargetY >= minExteriorY)
                    {
                        dy = w.TargetY;
                        break;
                    }
                }
            }

            return new Point(dx, dy);
        }

        if (profile.AssignedCottageTileX >= 0 && profile.AssignedCottageTileY >= 0)
            return new Point(profile.AssignedCottageTileX + 2, profile.AssignedCottageTileY + 3);

        return Point.Zero;
    }

    public static Point GetCottageDoorExteriorTile(GrownChildProfile profile)
    {
        if (profile == null)
            return Point.Zero;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);

        // v8.4.0 Existing house residency (IslandFarmHouse or any generic existing home): the door lives on the HOME's
        // exterior map, which may differ from the territory. Stored door first, then the map's warp/door into the home.
        if (profile.Territory?.UsesExistingHouse == true && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            string homeExteriorName = GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile);
            var homeExterior = Game1.getLocationFromName(homeExteriorName) ?? terrLoc;
            bool isIslandHouse = string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase);
            Point storedDoor = profile.Territory.HomeDoorX >= 0 && profile.Territory.HomeDoorY >= 0
                ? new Point(profile.Territory.HomeDoorX, profile.Territory.HomeDoorY)
                : Point.Zero;
            if (storedDoor != Point.Zero && !isIslandHouse)
                return storedDoor;

            Point resolvedDoor = storedDoor != Point.Zero
                ? storedDoor
                : (isIslandHouse ? new Point(77, 41) : Point.Zero); // Vanilla IslandWest fallback strictly for IslandFarmHouse

            bool foundWarpOrDoor = false;
            if (homeExterior?.warps != null)
            {
                for (int i = 0; i < homeExterior.warps.Count; i++)
                {
                    var w = homeExterior.warps[i];
                    if (w != null && string.Equals(w.TargetName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedDoor = new Point(w.X, w.Y + 1);
                        foundWarpOrDoor = true;
                        break;
                    }
                }
            }
            if (!foundWarpOrDoor && homeExterior?.doors != null)
            {
                foreach (var kv in homeExterior.doors.Pairs)
                {
                    if (string.Equals(kv.Value, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedDoor = new Point(kv.Key.X, kv.Key.Y + 1);
                        break;
                    }
                }
            }

            if (resolvedDoor == Point.Zero)
                return Point.Zero;

            terrLoc = homeExterior;
            if (terrLoc == null)
                return resolvedDoor;

            Point[] islandCandidates =
            {
                resolvedDoor,
                new Point(resolvedDoor.X, resolvedDoor.Y + 1),
                new Point(resolvedDoor.X, resolvedDoor.Y + 2),
                new Point(resolvedDoor.X + 1, resolvedDoor.Y + 1),
                new Point(resolvedDoor.X - 1, resolvedDoor.Y + 1),
                new Point(resolvedDoor.X + 1, resolvedDoor.Y),
                new Point(resolvedDoor.X - 1, resolvedDoor.Y)
            };
            foreach (var cand in islandCandidates)
            {
                if (GrownChildMiniFarmService.IsLocationTileStaticPassable(terrLoc, cand.X, cand.Y, null, allowFarmGrassAndFlatDirt: true))
                    return cand;
            }
            return resolvedDoor;
        }

        var b = FindAssignedCottageBuildingWithLocation(profile, out var buildingLoc);
        var targetLoc = buildingLoc ?? terrLoc;
        int dx;
        int dy;
        int minExteriorY;
        if (b != null)
        {
            // Always return the exact passable tile 1 tile south of humanDoor.Value, strictly outside the building
            // footprint (tileY .. tileY + tilesHigh - 1) and synchronized with the cottage's real interior exit warp.
            int doorRelX = b.humanDoor.Value.X >= 0 ? b.humanDoor.Value.X : 2;
            int doorRelY = Math.Max(b.humanDoor.Value.Y, Math.Max(0, b.tilesHigh.Value - 1));
            minExteriorY = b.tileY.Value + Math.Max(1, b.tilesHigh.Value);
            dx = b.tileX.Value + doorRelX;
            dy = Math.Max(b.tileY.Value + doorRelY + 1, minExteriorY);

            // Cross-check the interior exit warp when present and strictly outside the building footprint
            var indoors = b.GetIndoors();
            if (indoors?.warps != null && targetLoc != null)
            {
                for (int i = 0; i < indoors.warps.Count; i++)
                {
                    var w = indoors.warps[i];
                    if (w == null)
                        continue;
                    bool matchesTarget = string.Equals(w.TargetName, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(w.TargetName, targetLoc.Name, StringComparison.OrdinalIgnoreCase);
                    if (matchesTarget && w.TargetX == dx && w.TargetY >= minExteriorY)
                    {
                        dy = w.TargetY;
                        break;
                    }
                }
            }
        }
        else if (profile.AssignedCottageTileX >= 0 && profile.AssignedCottageTileY >= 0)
        {
            dx = profile.AssignedCottageTileX + 2;
            minExteriorY = profile.AssignedCottageTileY + 3;
            dy = minExteriorY;
        }
        else
        {
            return Point.Zero;
        }

        Point primary = new(dx, dy);
        if (targetLoc == null)
            return primary;

        // v9.4.0 Prioritize frontal stair exit lane (dx, dy+1..2) and south diagonals before porch sides;
        // NEVER fall back onto the left flowerpot/railing corner (dx - 1, dy) while any frontal lane is passable!
        Point[] candidates =
        {
            primary,
            new Point(dx, dy + 1),
            new Point(dx, dy + 2),
            new Point(dx + 1, dy + 1),
            new Point(dx - 1, dy + 1),
            new Point(dx + 1, dy),
            new Point(dx - 1, dy)
        };
        foreach (var cand in candidates)
        {
            if (cand.Y < minExteriorY)
                continue;
            if (targetLoc.getBuildingAt(cand.ToVector2()) != null)
                continue;
            if (GrownChildMiniFarmService.IsLocationTileStaticPassable(targetLoc, cand.X, cand.Y, null, allowFarmGrassAndFlatDirt: true))
                return cand;
        }

        return primary;
    }

    /// <summary>
    /// v9.3.9 Makes the automatic reset of the per-child "Clear: Whole map" mode visible in the SMAPI log
    /// (English console text, 0 i18n keys); silent when the mode was already "Zones only".
    /// </summary>
    private static void LogClearModeResetIfActive(GrownChildProfile profile, string? newLocationName, string reason)
    {
        if (profile.Territory?.ClearEntireReachableMap != true)
            return;
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Territory] '{profile.DisplayName}': clearing mode reset from 'Whole map' to 'Zones only' ({reason}; new map '{newLocationName ?? "?"}'). Re-enable it in the Family Hub if wanted.",
            LogLevel.Info);
    }

    /// <summary>
    /// v8.4.0 Work anchor ON THE TERRITORY MAP: the home porch when the home door is on the territory, otherwise the
    /// TerritoryBounds center (the child commutes from a home on another map). Point.Zero lets callers apply their own
    /// fallback. Use <see cref="GetCottageDoorExteriorTile"/> only when the real home door is needed (routing).
    /// </summary>
    public static Point GetTerritoryWorkAnchorTile(GrownChildProfile? profile)
    {
        if (profile == null)
            return Point.Zero;
        if (GrownChildTerritoryHelper.IsHomeExteriorOnTerritory(profile))
        {
            Point porch = GetCottageDoorExteriorTile(profile);
            if (porch != Point.Zero)
                return porch;
        }
        if (profile.Territory != null && profile.Territory.HasBounds)
        {
            Rectangle tb = profile.Territory.GetBoundsRect();
            return new Point(tb.X + tb.Width / 2, tb.Y + tb.Height / 2);
        }
        return Point.Zero;
    }

    /// <summary>Result of a v8.4.0 home relocation triggered by a territory map change.</summary>
    public enum HomeRelocationKind
    {
        None = 0,
        MovedIntoExistingHome,   // Case A
        ReturnedToOwnCottage,    // Case B (cottage already on the destination map)
        CottageRelocated,        // Case B (building physically moved)
        CottageNoSpace,          // Case B (kept on the old map, no clear spot yet)
        Commute,                 // Case C (keeps current home, travels to work)
        CottageBusy              // v9.1.1 (Q09) Case B postponed: the cottage is being built / upgraded (retried at day start)
    }

    /// <summary>
    /// v8.4.0 Host-only real home relocation after the territory moved to <paramref name="destLoc"/>:
    /// A) existing habitable home on the destination -> move in (old cottage parked intact, furniture untouched);
    /// B) buildable destination -> re-link a cottage already there, or physically move the child's cottage building
    ///    (interior, furniture and beds preserved; interior exit warps re-pointed to the destination);
    /// C) otherwise keep the current home and commute. The married partner follows automatically because the
    ///    partner's daily life always resolves <c>AssignedCottageIndoorsName</c>.
    /// </summary>
    private HomeRelocationKind ResolveHomeRelocationForTerritoryMove(GrownChildProfile profile, GameLocation destLoc)
    {
        if (!Context.IsMainPlayer || profile == null || destLoc == null || !profile.IsIndependent)
            return HomeRelocationKind.None;

        profile.Territory ??= new ChildTerritoryData();
        string destName = destLoc.NameOrUniqueName ?? "Farm";
        bool livesInExistingHouse = profile.Territory.UsesExistingHouse;
        string ownCottageName = livesInExistingHouse ? profile.Territory.ParkedCottageIndoorsName : profile.AssignedCottageIndoorsName;
        Building? ownCottage = FindCottageByIndoorsName(ownCottageName, out GameLocation? cottageLoc);

        // B0: the child's own cottage already stands on the destination -> simply live there again
        if (ownCottage != null && cottageLoc != null
            && string.Equals(cottageLoc.NameOrUniqueName, destName, StringComparison.OrdinalIgnoreCase))
        {
            LinkHomeToCottage(profile, ownCottage, ownCottageName!, cottageLoc);
            return HomeRelocationKind.ReturnedToOwnCottage;
        }

        // A: existing habitable home on the destination map
        Point prefer = profile.Territory.HasBounds
            ? profile.Territory.GetBoundsRect().Center
            : new Point(destLoc.map?.Layers?.Count > 0 ? destLoc.map.Layers[0].LayerWidth / 2 : 40, destLoc.map?.Layers?.Count > 0 ? destLoc.map.Layers[0].LayerHeight / 2 : 32);
        if (GrownChildTerritoryHelper.TryFindExistingHomeInterior(destLoc, profile.ChildNpcId, prefer, out string interior, out Point door)
            && IsGenuineHouseDoor(destLoc, interior, door))
        {
            if (!livesInExistingHouse && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                profile.Territory.ParkedCottageIndoorsName = profile.AssignedCottageIndoorsName; // keep it intact for a later return
            profile.AssignedCottageIndoorsName = interior;
            profile.HomeLocationName = interior;
            profile.AssignedCottageTileX = -1;
            profile.AssignedCottageTileY = -1;
            profile.Territory.UsesExistingHouse = true;
            profile.Territory.HomeExteriorLocationName = destName;
            profile.Territory.HomeDoorX = door.X;
            profile.Territory.HomeDoorY = door.Y;
            return HomeRelocationKind.MovedIntoExistingHome;
        }

        // B: buildable destination -> physically move the child's own cottage building there
        if (destLoc.IsBuildableLocation() && ownCottage != null && cottageLoc != null)
        {
            // v9.1.1 (Q09): a cottage under construction / upgrade cannot move yet; this is not a lack of space
            if (ownCottage.daysOfConstructionLeft.Value > 0 || ownCottage.daysUntilUpgrade.Value > 0)
                return HomeRelocationKind.CottageBusy;
            if (TryRelocateCottageBuilding(profile, ownCottage, cottageLoc, destLoc))
            {
                LinkHomeToCottage(profile, ownCottage, ownCottageName!, destLoc);
                return HomeRelocationKind.CottageRelocated;
            }
            return HomeRelocationKind.CottageNoSpace;
        }

        // C: keep the current home and travel to work every morning
        return HomeRelocationKind.Commute;
    }

    /// <summary>
    /// v9.0.0 Hotfix (Case A): <paramref name="door"/> must be the stand tile of a real house entrance on
    /// <paramref name="destLoc"/> - a warp / door that leads into <paramref name="interior"/>, is NOT on the map border
    /// (an exit warp out of the map) and has a walkable, non-warp stand tile next to it. Otherwise Case A is skipped
    /// so the child never spawns or commutes through an edge warp (e.g. blocked stairs leaving the map).
    /// </summary>
    private static bool IsGenuineHouseDoor(GameLocation destLoc, string interior, Point door)
    {
        if (destLoc?.map?.Layers == null || destLoc.map.Layers.Count == 0 || string.IsNullOrWhiteSpace(interior) || door == Point.Zero)
            return false;
        int w = destLoc.map.Layers[0].LayerWidth;
        int h = destLoc.map.Layers[0].LayerHeight;

        bool IsInteriorTrigger(string? target, int tx, int ty)
        {
            if (!string.Equals(target, interior, StringComparison.OrdinalIgnoreCase))
                return false;
            bool onEdge = tx <= 1 || ty <= 1 || tx >= w - 2 || ty >= h - 2;
            return !onEdge && Math.Abs(tx - door.X) <= 2 && Math.Abs(ty - door.Y) <= 3;
        }

        bool found = false;
        if (destLoc.warps != null)
        {
            for (int i = 0; i < destLoc.warps.Count && !found; i++)
            {
                var wp = destLoc.warps[i];
                found = wp != null && IsInteriorTrigger(wp.TargetName, wp.X, wp.Y);
            }
        }
        if (!found && destLoc.doors != null)
        {
            foreach (var kv in destLoc.doors.Pairs)
            {
                if (IsInteriorTrigger(kv.Value, kv.Key.X, kv.Key.Y))
                {
                    found = true;
                    break;
                }
            }
        }

        // v9.4.1 Doors that the map only declares as an "Action: Warp x y Interior" tile. The restored island farmhouse is one:
        // the game pastes it over the map without listing it among the doors, so a grown child could never move in.
        for (int tx = door.X - 2; tx <= door.X + 2 && !found; tx++)
        {
            for (int ty = door.Y - 3; ty <= door.Y + 1 && !found; ty++)
            {
                string[] action = ArgUtility.SplitBySpace(destLoc.doesTileHaveProperty(tx, ty, "Action", "Buildings") ?? string.Empty);
                found = action.Length >= 4
                    && action[0].Contains("Warp", StringComparison.OrdinalIgnoreCase)
                    && IsInteriorTrigger(action[3], tx, ty);
            }
        }

        bool standOk = !GrownChildTerritoryHelper.IsWarpOrDoorTile(destLoc, door.X, door.Y)
            && GrownChildMiniFarmService.IsLocationTileStaticPassable(destLoc, door.X, door.Y, null, allowFarmGrassAndFlatDirt: true);
        if (!found || !standOk)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Case A skipped on '{destLoc.NameOrUniqueName}': '{interior}' door ({door.X},{door.Y}) is not a genuine house entrance (trigger={found}, standable={standOk}).", LogLevel.Debug);
            return false;
        }
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.0.0 Hotfix: Old cottage decision after a Case A move (keep / sell), Host-only & save-safe
    // ─────────────────────────────────────────────────────────────────────────

    public const int OldCottageRefundGold = 500;
    public const int OldBigCottageRefundGold = 5000;

    /// <summary>
    /// v9.1.1 (Q04) Keep / sell question for the child's parked (old) cottage. Raised after a Case A move and, any time
    /// later, from the Hub "Old cottage" button. Host sells directly; a Co-op Farmhand owner asks the Host.
    /// </summary>
    public void OfferOldCottageDecision(string childNpcId, Farmer owner)
    {
        GrownChildMenuLauncher.Enqueue(
            tag: $"OldCottageDecision:{childNpcId}",
            owner: owner,
            openAction: () =>
            {
                if (!Context.IsWorldReady || Game1.currentLocation == null)
                    return;
                if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var prof) || prof?.Territory == null)
                    return;
                string parked = prof.Territory.ParkedCottageIndoorsName ?? string.Empty;
                Building? cottage = FindCottageByIndoorsName(parked, out GameLocation? cottageLoc);
                if (cottage == null || cottageLoc == null)
                    return;

                int refund = GrownChildBuildingCatalogService.IsBigChildCottage(cottage) ? OldBigCottageRefundGold : OldCottageRefundGold;
                var tokens = new
                {
                    childName = prof.DisplayName,
                    location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(cottageLoc, cottageLoc.NameOrUniqueName),
                    refund = refund.ToString("N0")
                };
                var responses = new[]
                {
                    new Response("keep_old_cottage", I18n.Get("grown_child.territory.old_cottage.opt_keep", tokens)),
                    new Response("sell_old_cottage", I18n.Get("grown_child.territory.old_cottage.opt_sell", tokens))
                };
                NpcActionExecutor.MarkVbDialogueOpened();
                Game1.currentLocation.createQuestionDialogue(
                    I18n.Get("grown_child.territory.old_cottage.question", tokens),
                    responses,
                    (_, answer) =>
                    {
                        if (answer != "sell_old_cottage")
                            return;
                        if (Context.IsMainPlayer)
                            TrySellParkedOldCottage(childNpcId, showLocalFeedback: true);
                        else
                            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, "sell_old_cottage");
                    });
            });
    }

    /// <summary>
    /// Sells the child's parked (old) cottage: credits a fair refund to SavingsGold ("sell_old_cottage" ledger line),
    /// removes the Building from its map and clears <c>ParkedCottageIndoorsName</c>. Refuses (cottage kept intact) when
    /// the interior still holds any player item: chests with items, machines / objects without the child's mod tags,
    /// anything with contents, or furniture that the mod did not place. Host-only.
    /// </summary>
    public bool TrySellParkedOldCottage(string childNpcId, bool showLocalFeedback, long notifyFarmhandId = 0L)
    {
        // v9.1.1 (Q04): a Co-op Farmhand owner receives the same result privately
        void Feedback(string text, bool isError, int hudType)
        {
            if (showLocalFeedback)
            {
                Game1.playSound(isError ? "cancel" : "coin");
                Game1.addHUDMessage(new HudNotice(text, hudType));
            }
            else if (notifyFarmhandId != 0L)
            {
                ModEntry.MultiplayerSync?.SendPrivateNotice(notifyFarmhandId, text, isError, hudType);
            }
        }

        if (!Context.IsMainPlayer || string.IsNullOrWhiteSpace(childNpcId))
            return false;
        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile?.Territory == null || !profile.Territory.UsesExistingHouse)
            return false;

        string parked = profile.Territory.ParkedCottageIndoorsName ?? string.Empty;
        Building? cottage = FindCottageByIndoorsName(parked, out GameLocation? cottageLoc);
        if (cottage == null || cottageLoc == null)
            return false;

        // Never sell a cottage that is somebody's current home (another child or this one)
        foreach (var other in reg.GetAllProfiles())
        {
            if (other != null && string.Equals(other.AssignedCottageIndoorsName, parked, StringComparison.OrdinalIgnoreCase))
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Old cottage '{parked}' kept: it is the current home of '{other.DisplayName}'.", LogLevel.Debug);
                return false;
            }
        }

        var indoors = cottage.GetIndoors();

        // v9.0.1 Same rule as vanilla demolition: never delete an interior while any farmer (host or Co-op farmhand)
        // stands inside it, or that player is left in an orphaned location that no longer exists on any map.
        if (indoors != null && indoors.farmers.Any())
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Old cottage '{parked}' kept for '{profile.DisplayName}': a farmer is inside.", LogLevel.Info);
            Feedback(I18n.Get("grown_child.territory.old_cottage.blocked_occupied"), isError: true, HUDMessage.error_type);
            return false;
        }

        if (indoors != null && HasPlayerItemsInside(indoors, profile.ChildNpcId, out string blocker))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Old cottage '{parked}' kept for '{profile.DisplayName}': player item inside ({blocker}).", LogLevel.Info);
            Feedback(I18n.Get("grown_child.territory.old_cottage.blocked_items"), isError: true, HUDMessage.error_type);
            return false;
        }

        // Any resident still standing inside is moved to the child's new home first (never deleted with the interior)
        if (indoors?.characters != null && indoors.characters.Count > 0)
        {
            var newHome = Game1.getLocationFromName(profile.HomeLocationName);
            if (newHome == null)
                return false;
            for (int i = indoors.characters.Count - 1; i >= 0; i--)
            {
                var ch = indoors.characters[i];
                if (ch == null)
                    continue;
                Point spawn = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(newHome, profile.SlotIndex);
                Game1.warpCharacter(ch, newHome.NameOrUniqueName, new Vector2(spawn.X, spawn.Y));
            }
        }

        // v9.3.10 (A3d): an item the player left on one of the child's tables (or inside the child's storage furniture)
        // goes to the shared Lost and Found instead of vanishing with the interior
        if (indoors?.furniture != null)
        {
            var childFurniture = indoors.furniture.Where(f => f != null).ToList();
            for (int i = 0; i < childFurniture.Count; i++)
                GrownChildHomeDecorService.RescuePlayerItemsFromFurniture(childFurniture[i], profile.ChildNpcId);
        }

        int refund = GrownChildBuildingCatalogService.IsBigChildCottage(cottage) ? OldBigCottageRefundGold : OldCottageRefundGold;
        int oldX = cottage.tileX.Value;
        int oldY = cottage.tileY.Value;
        int footW = Math.Max(1, cottage.tilesWide.Value);
        int footH = Math.Max(1, cottage.tilesHigh.Value);

        cottageLoc.buildings.Remove(cottage);
        for (int x = oldX; x < oldX + footW; x++)
            for (int y = oldY; y < oldY + footH; y++)
                NpcActionExecutor.InvalidateWalkabilityTile(cottageLoc, new Point(x, y));
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

        profile.Territory.ParkedCottageIndoorsName = string.Empty;
        profile.SavingsGold += refund;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(profile, refund, "sell_old_cottage", I18n.Get("grown_child.ledger.kind.sell_old_cottage"), notifyParentIfSale: false);
        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Sold '{profile.DisplayName}''s old cottage '{parked}' on '{cottageLoc.NameOrUniqueName}' ({oldX},{oldY}) for {refund}g.", LogLevel.Info);
        Feedback(
            I18n.Get("grown_child.territory.old_cottage.sold_hud", new { childName = profile.DisplayName, refund = refund.ToString("N0") }),
            isError: false, HUDMessage.achievement_type);
        return true;
    }

    private static readonly string[] ChildOwnedObjectModDataKeys =
    {
        GrownChildHomeDecorService.AutoDecorModDataKey,
        GrownChildBuildingCatalogService.StarterDecorModDataKey,
        GrownChildMiniFarmService.MiniFarmOwnerModDataKey,
        GrownChildRanchService.RanchOwnerModDataKey
    };

    private static bool IsChildModTagged(Item? item, string childNpcId)
    {
        if (item?.modData == null)
            return false;
        for (int i = 0; i < ChildOwnedObjectModDataKeys.Length; i++)
        {
            string key = ChildOwnedObjectModDataKeys[i];
            if (!item.modData.TryGetValue(key, out string? val))
                continue;
            // Starter decor uses "true"; ownership tags must name this child
            if (key == GrownChildBuildingCatalogService.StarterDecorModDataKey
                || string.IsNullOrWhiteSpace(val)
                || string.Equals(val, childNpcId, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>True when the interior holds anything the player owns (conservative: any doubt keeps the cottage).</summary>
    private static bool HasPlayerItemsInside(GameLocation indoors, string childNpcId, out string blocker)
    {
        blocker = string.Empty;
        foreach (var obj in indoors.objects.Values)
        {
            if (obj == null)
                continue;
            if (obj is StardewValley.Objects.Chest chest)
            {
                if (chest.Items.Any(it => it != null))
                {
                    blocker = $"chest with items at {obj.TileLocation}";
                    return true;
                }
                if (!IsChildModTagged(chest, childNpcId))
                {
                    blocker = $"player chest at {obj.TileLocation}";
                    return true;
                }
                continue;
            }
            if (!IsChildModTagged(obj, childNpcId))
            {
                blocker = $"untagged object '{obj.QualifiedItemId}' at {obj.TileLocation}";
                return true;
            }
            if (obj.heldObject.Value != null)
            {
                blocker = $"object with contents '{obj.QualifiedItemId}' at {obj.TileLocation}";
                return true;
            }
        }

        foreach (var f in indoors.furniture)
        {
            if (f == null)
                continue;
            // Mod decor may hold its own decorative item; anything the mod did not place belongs to the player
            if (!IsChildModTagged(f, childNpcId))
            {
                blocker = $"player furniture '{f.QualifiedItemId}' at {f.TileLocation}";
                return true;
            }
            if (f.heldObject.Value is StardewValley.Objects.Chest heldChest && heldChest.Items.Any(it => it != null))
            {
                blocker = $"storage furniture with items '{f.QualifiedItemId}'";
                return true;
            }
            // v9.3.10 (A3d): anything else on / in the child's furniture is returned to the Lost and Found before the sale
            // (see RescuePlayerItemsFromFurniture), so it never blocks nor vanishes.
        }
        return false;
    }

    private static void LinkHomeToCottage(GrownChildProfile profile, Building cottage, string indoorsName, GameLocation hostLoc)
    {
        NormalizeCottageDoorAndWarps(cottage, hostLoc);
        profile.AssignedCottageIndoorsName = indoorsName;
        profile.HomeLocationName = indoorsName;
        profile.AssignedCottageTileX = cottage.tileX.Value;
        profile.AssignedCottageTileY = cottage.tileY.Value;
        profile.Territory ??= new ChildTerritoryData();
        profile.Territory.UsesExistingHouse = false;
        profile.Territory.HomeExteriorLocationName = string.Empty;
        profile.Territory.HomeDoorX = -1;
        profile.Territory.HomeDoorY = -1;
        if (string.Equals(profile.Territory.ParkedCottageIndoorsName, indoorsName, StringComparison.OrdinalIgnoreCase))
            profile.Territory.ParkedCottageIndoorsName = string.Empty;
        if (profile.IsMarried)
            GrownChildMarriageService.EnsureDoubleBedInCottage(profile);
    }

    private static void ShowHomeRelocationFeedback(GrownChildProfile profile, HomeRelocationKind kind, GameLocation? destLoc)
    {
        Game1.addHUDMessage(new HudNotice(BuildHomeRelocationFeedback(profile, kind, destLoc), HUDMessage.newQuest_type));
    }

    /// <summary>v9.1.1 (Q09) Honest home-move text: busy / no-space cottages are no longer reported as a commute.</summary>
    private static string BuildHomeRelocationFeedback(GrownChildProfile profile, HomeRelocationKind kind, GameLocation? destLoc)
    {
        string location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(destLoc, profile.EffectiveTerritoryLocationName);
        string key = kind switch
        {
            HomeRelocationKind.MovedIntoExistingHome => "grown_child.territory.home_moved_existing",
            HomeRelocationKind.ReturnedToOwnCottage or HomeRelocationKind.CottageRelocated => "grown_child.territory.home_cottage_moved",
            HomeRelocationKind.CottageBusy => "grown_child.territory.home_cottage_busy",
            HomeRelocationKind.CottageNoSpace => "grown_child.territory.home_cottage_no_space",
            _ => "grown_child.territory.home_commute"
        };
        return I18n.Get(key, new { childName = profile.DisplayName, location });
    }

    /// <summary>
    /// v9.1.1 (Q09) Host, day start: a cottage left behind because it was under construction / upgrade (or had no free
    /// spot) is moved to the child's buildable territory as soon as it can. Children living in an existing house keep it.
    /// </summary>
    private void RetryPendingCottageRelocations()
    {
        if (!Context.IsMainPlayer)
            return;
        var reg = GrownChildRegistryService.Instance;
        foreach (var profile in reg.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || profile.Territory == null || profile.Territory.UsesExistingHouse)
                continue;
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc == null || !terrLoc.IsBuildableLocation())
                continue;
            Building? cottage = FindCottageByIndoorsName(profile.AssignedCottageIndoorsName, out GameLocation? cottageLoc);
            if (cottage == null || cottageLoc == null
                || string.Equals(cottageLoc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (cottage.daysOfConstructionLeft.Value > 0 || cottage.daysUntilUpgrade.Value > 0)
                continue;

            // Case B only (never re-runs Case A: the player chose this cottage as the child's home)
            if (!TryRelocateCottageBuilding(profile, cottage, cottageLoc, terrLoc))
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Pending cottage move for '{profile.DisplayName}' to '{terrLoc.NameOrUniqueName}' still postponed (no clear spot).", LogLevel.Trace);
                continue;
            }
            LinkHomeToCottage(profile, cottage, profile.AssignedCottageIndoorsName, terrLoc);
            const HomeRelocationKind kind = HomeRelocationKind.CottageRelocated;

            profile.Territory.LastRelocationTotalDay = Game1.Date.TotalDays;
            reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true, warpToHome: true);
            GrownChildMarriageService.Instance.RelocatePartnerToChildHome(profile);
            GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Postponed cottage move done for '{profile.DisplayName}': now on '{terrLoc.NameOrUniqueName}'.", LogLevel.Info);
            NotifyOwner(profile, BuildHomeRelocationFeedback(profile, kind, terrLoc), HUDMessage.newQuest_type);
        }
    }

    /// <summary>Every morning: a shop that is still on the map where the child used to live goes after them as soon as it can.</summary>
    private static void BringShops()
    {
        foreach (GrownChildProfile child in GrownChildRegistryService.Instance.GetAllProfiles().ToArray())
        {
            if (GrownChildEstateBuilderService.BringShop(child, out GameLocation? home) == GrownChildEstateBuilderService.ShopMove.Moved)
                NotifyOwner(child, ShopFeedback(child, GrownChildEstateBuilderService.ShopMove.Moved, home), HUDMessage.newQuest_type);
        }
    }

    private static string ShopFeedback(GrownChildProfile child, GrownChildEstateBuilderService.ShopMove what, GameLocation? home) => what switch
    {
        GrownChildEstateBuilderService.ShopMove.Moved => I18n.Get("shop.child.hud.moved", ShopTokens(child, home)),
        GrownChildEstateBuilderService.ShopMove.NoPlace => I18n.Get("shop.child.hud.stays", ShopTokens(child, home)),
        GrownChildEstateBuilderService.ShopMove.SomebodyInside => I18n.Get("shop.child.hud.tomorrow", ShopTokens(child, home)),
        _ => string.Empty
    };

    private static object ShopTokens(GrownChildProfile child, GameLocation? home) => new
    {
        childName = child.DisplayName,
        location = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(home, home?.NameOrUniqueName ?? "Farm")
    };

    /// <summary>
    /// v9.1.1 (Q05) Host-only, after the territory moved off <paramref name="oldLoc"/>: mature crops of the child's old
    /// plot are harvested and sold for the child, the ownership tag is removed from every old plot (the tilled soil and
    /// any young crop stay as a gift for the family) and the garden equipment is moved or returned.
    /// Returns the number of young crops left behind.
    /// </summary>
    private static int HandleOldGardenAfterTerritoryMove(GrownChildProfile profile, GameLocation oldLoc, GameLocation newLoc,
        out int harvested, out int movedEquipment, out int returnedEquipment)
    {
        harvested = 0;
        int youngLeft = 0;
        var plots = GrownChildMiniFarmService.GetOwnedMiniFarmPlots(oldLoc, profile.ChildNpcId);
        var ripe = new List<string>(Math.Min(16, plots.Count));
        for (int i = 0; i < plots.Count; i++)
        {
            var hd = plots[i].Dirt;
            if (hd.crop != null && !hd.crop.dead.Value)
            {
                // v9.3.11: only the child's own ripe crops, vanilla quality / stack; with the economy off they stay for the family (D4)
                if (GrownChildMiniFarmService.IsChildHarvestableCrop(hd, profile.ChildNpcId))
                {
                    // Same rule as the offscreen harvest: regrowing plants stay (for the family), others are cleared
                    ripe.AddRange(GrownChildMiniFarmService.HarvestChildCropVanilla(hd, plots[i].Tile, profile, forceRemove: false, showAnimation: false));
                }
                else
                {
                    youngLeft++;
                }
            }
            // The plants left behind become the family's: drop the child's crop marker too
            hd.crop?.modData.Remove(GrownChildHarvestMath.ChildCropOwnerModDataKey);
            hd.modData.Remove(GrownChildMiniFarmService.MiniFarmOwnerModDataKey);
        }

        if (ripe.Count > 0)
        {
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer;
            GrownChildEconomyService.Instance.RecordBatchHarvestSale(oldLoc, null, profile, owner, ripe, ModEntry.CurrentTick, forceBubble: false);
            harvested = ripe.Count;
        }

        GrownChildEconomyService.RelocateOrReturnGardenEquipment(profile, oldLoc, newLoc, out movedEquipment, out returnedEquipment, out _);
        if (plots.Count > 0 || movedEquipment > 0 || returnedEquipment > 0)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] '{profile.DisplayName}' left '{oldLoc.NameOrUniqueName}': plots untagged={plots.Count}, ripe sold={harvested}, young left={youngLeft}, equipment moved={movedEquipment}, returned={returnedEquipment}.", LogLevel.Info);
        }
        return youngLeft;
    }

    /// <summary>v9.1.1 HUD for the local owner, private notice for a Co-op Farmhand owner (Host-only sender).</summary>
    private static void NotifyOwner(GrownChildProfile profile, string text, int hudType)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        if (Game1.player != null && (profile.OwnerFarmerId == Game1.player.UniqueMultiplayerID || !Game1.IsMultiplayer))
            Game1.addHUDMessage(new HudNotice(text, hudType));
        else if (Context.IsMainPlayer)
            ModEntry.MultiplayerSync?.SendPrivateNotice(profile.OwnerFarmerId, text, isError: false, hudType: hudType);
    }

    /// <summary>Finds a Child Cottage building by its interior name on any buildable outdoor map.</summary>
    public static Building? FindCottageByIndoorsName(string? indoorsName, out GameLocation? hostLoc)
    {
        hostLoc = null;
        if (string.IsNullOrWhiteSpace(indoorsName))
            return null;
        var locs = GetAllBuildableOutdoorLocations();
        for (int i = 0; i < locs.Count; i++)
        {
            var loc = locs[i];
            if (loc?.buildings == null)
                continue;
            foreach (var b in loc.buildings)
            {
                if (b != null && GrownChildBuildingCatalogService.IsChildCottage(b)
                    && string.Equals(b.GetIndoorsName(), indoorsName, StringComparison.OrdinalIgnoreCase))
                {
                    hostLoc = loc;
                    return b;
                }
            }
        }
        return null;
    }

    /// <summary>True while <paramref name="building"/> stands in some buildable map (a cross-map move, not a demolition).</summary>
    private static bool IsBuildingStillPlaced(Building building)
    {
        var locs = GetAllBuildableOutdoorLocations();
        for (int i = 0; i < locs.Count; i++)
        {
            if (locs[i]?.buildings != null && locs[i].buildings.Contains(building))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Moves the whole cottage <see cref="Building"/> (same instance: interior, furniture, beds and residents intact)
    /// from <paramref name="originLoc"/> to a clear spot inside the child's TerritoryBounds on <paramref name="destLoc"/>,
    /// using the strict estate footprint validator (no water, warps, buildings or player objects). Host-only.
    /// </summary>
    private bool TryRelocateCottageBuilding(GrownChildProfile profile, Building cottage, GameLocation originLoc, GameLocation destLoc)
    {
        if (!Context.IsMainPlayer || cottage.daysOfConstructionLeft.Value > 0 || cottage.daysUntilUpgrade.Value > 0)
            return false;

        int footW = Math.Max(1, cottage.tilesWide.Value);
        int footH = Math.Max(1, cottage.tilesHigh.Value);
        if (!GrownChildEstateBuilderService.TryFindClearEstateSpot(
            destLoc, profile, footW, footH, out Point spot, ignoreBuilding: cottage,
            preferredZoneKind: TerritoryColoredZone.KindBuildings))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] No clear {footW}x{footH + 1} spot for '{profile.DisplayName}''s cottage on '{destLoc.NameOrUniqueName}': kept on '{originLoc.NameOrUniqueName}'.", LogLevel.Info);
            return false;
        }

        int oldX = cottage.tileX.Value;
        int oldY = cottage.tileY.Value;
        originLoc.buildings.Remove(cottage);
        GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(destLoc, spot.X, spot.Y, footW, footH, creditBackpackProfile: profile);
        cottage.tileX.Value = spot.X;
        cottage.tileY.Value = spot.Y;
        destLoc.buildings.Add(cottage);
        NormalizeCottageDoorAndWarps(cottage, destLoc);
        GrownChildRanchService.EvacuateEntitiesFromRanchFootprint(destLoc, spot.X, spot.Y, footW, footH);
        for (int x = oldX; x < oldX + footW; x++)
            for (int y = oldY; y < oldY + footH; y++)
                NpcActionExecutor.InvalidateWalkabilityTile(originLoc, new Point(x, y));
        for (int x = spot.X; x < spot.X + footW; x++)
            for (int y = spot.Y; y < spot.Y + footH; y++)
                NpcActionExecutor.InvalidateWalkabilityTile(destLoc, new Point(x, y));
        GrownChildTerritoryHelper.InvalidateReachabilityCache(originLoc.NameOrUniqueName);
        GrownChildTerritoryHelper.InvalidateReachabilityCache(destLoc.NameOrUniqueName);
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

        ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Moved '{profile.DisplayName}''s cottage '{cottage.GetIndoorsName()}' {originLoc.NameOrUniqueName}({oldX},{oldY}) -> {destLoc.NameOrUniqueName}({spot.X},{spot.Y}); interior, furniture and beds preserved.", LogLevel.Info);
        return true;
    }

    /// <summary>
    /// Applies (or clears) a child's assigned territory bounds on their current territory location, or (v8.4.0)
    /// moves the territory to <paramref name="targetLocationName"/> when it is an unlocked expansion map
    /// (<see cref="GrownChildTerritoryHelper.GetUnlockedExpansionLocations"/>).
    /// Rejects rectangles that overlap a sibling's territory on the same map.
    /// Host-authoritative with Co-op Farmhand forwarding.
    /// </summary>
    public bool ApplyTerritoryBoundsAssignment(
        GrownChildProfile? profile,
        Rectangle rect,
        bool clear,
        Farmer? actingFarmer,
        bool showLocalFeedback,
        string? targetLocationName = null,
        List<TerritoryColoredZone>? coloredZones = null)
    {
        if (!Context.IsWorldReady || profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;

        string currentLocName = profile.EffectiveTerritoryLocationName;
        string targetLocName = string.IsNullOrWhiteSpace(targetLocationName) ? currentLocName : targetLocationName.Trim();
        bool changesMap = !string.Equals(targetLocName, currentLocName, StringComparison.OrdinalIgnoreCase);
        var resolvedTargetLoc = Game1.getLocationFromName(targetLocName);
        if (!clear && resolvedTargetLoc == null)
            return false;

        bool targetIsBuildable = resolvedTargetLoc != null && resolvedTargetLoc.IsBuildableLocation();

        // v9.2.1 Sanitize colored zones (if supplied), reject when all supplied zones are filtered out,
        // and ALWAYS recompute the authoritative bounding rect from sanitizedColoredZones.
        List<TerritoryColoredZone>? sanitizedColoredZones = null;
        bool hasCropsColoredZone = false;
        if (!clear && coloredZones != null)
        {
            bool hadInputZones = coloredZones.Count > 0;
            sanitizedColoredZones = new List<TerritoryColoredZone>(Math.Min(coloredZones.Count, ChildTerritoryData.MaxColoredZones));
            for (int i = 0; i < coloredZones.Count && sanitizedColoredZones.Count < ChildTerritoryData.MaxColoredZones; i++)
            {
                var z = coloredZones[i];
                if (z == null || z.Width <= 0 || z.Height <= 0)
                    continue;
                string normKind = TerritoryColoredZone.NormalizeKind(z.Kind);
                if (!targetIsBuildable && (normKind == TerritoryColoredZone.KindRanch || normKind == TerritoryColoredZone.KindBuildings))
                    continue;
                if (string.Equals(normKind, TerritoryColoredZone.KindCrops, StringComparison.OrdinalIgnoreCase))
                    hasCropsColoredZone = true;
                sanitizedColoredZones.Add(new TerritoryColoredZone
                {
                    Kind = normKind,
                    X = z.X,
                    Y = z.Y,
                    Width = z.Width,
                    Height = z.Height
                });
            }

            if (hadInputZones && sanitizedColoredZones.Count == 0)
            {
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.zones.non_buildable_tip"), HUDMessage.error_type));
                }
                return false;
            }

            if (sanitizedColoredZones.Count > 0)
                rect = GrownChildTerritoryHelper.ComputeBoundingRect(sanitizedColoredZones);
        }

        bool isClearing = clear || rect == Rectangle.Empty || rect.Width <= 0 || rect.Height <= 0;

        // v9.2.1 Mirror Host validation: verify every zone/rect has >= 4 assignable tiles and never covers warps/doors
        if (!isClearing && resolvedTargetLoc != null)
        {
            const int minValidZoneTiles = 4;
            bool ValidateRectOnTarget(Rectangle checkRect, out string errKey)
            {
                errKey = string.Empty;
                int assignable = 0;
                for (int ty = checkRect.Top; ty < checkRect.Bottom; ty++)
                {
                    for (int tx = checkRect.Left; tx < checkRect.Right; tx++)
                    {
                        if (GrownChildTerritoryHelper.IsWarpOrDoorTile(resolvedTargetLoc, tx, ty))
                        {
                            errKey = "grown_child.territory.warp_blocked";
                            return false;
                        }
                        if (!GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(resolvedTargetLoc, profile, tx, ty)
                            && GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(resolvedTargetLoc, tx, ty))
                            assignable++;
                    }
                }
                if (assignable < minValidZoneTiles)
                {
                    errKey = "grown_child.farm_zone.need_min_tiles";
                    return false;
                }
                return true;
            }

            if (sanitizedColoredZones != null && sanitizedColoredZones.Count > 0)
            {
                for (int i = 0; i < sanitizedColoredZones.Count; i++)
                {
                    if (!ValidateRectOnTarget(sanitizedColoredZones[i].ToRectangle(), out string errKey))
                    {
                        if (showLocalFeedback)
                        {
                            Game1.playSound("cancel");
                            Game1.addHUDMessage(new HudNotice(I18n.Get(errKey), HUDMessage.error_type));
                        }
                        return false;
                    }
                }
            }
            else if (!ValidateRectOnTarget(rect, out string errKey))
            {
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(I18n.Get(errKey), HUDMessage.error_type));
                }
                return false;
            }
        }

        // A map change needs a real zone and an unlocked expansion map. Children living in an existing house can move
        // too: the host resolves their new home (existing house / moved cottage / commute) after the change.
        if (changesMap
            && (isClearing
                || !GrownChildTerritoryHelper.IsUnlockedExpansionLocation(targetLocName, actingFarmer)))
        {
            if (showLocalFeedback)
            {
                Game1.playSound("cancel");
                Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.map_unavailable"), HUDMessage.error_type));
            }
            ModEntry.ModMonitor?.Log($"[GrownChildren][Territory] Rejected territory move for '{profile.DisplayName}' from '{currentLocName}' to '{targetLocName}' (clearing={isClearing}, unlocked={GrownChildTerritoryHelper.IsUnlockedExpansionLocation(targetLocName, actingFarmer)}).", LogLevel.Debug);
            return false;
        }

        // v9.2.1 Zone-by-zone anti-overlap check (allows siblings to share free gaps between non-touching colored zones)
        if (!isClearing)
        {
            string? conflictSibling = null;
            bool overlapsSibling = false;
            if (sanitizedColoredZones != null && sanitizedColoredZones.Count > 0)
            {
                for (int i = 0; i < sanitizedColoredZones.Count; i++)
                {
                    if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                        targetLocName, sanitizedColoredZones[i].ToRectangle(), profile.ChildNpcId, out conflictSibling))
                    {
                        overlapsSibling = true;
                        break;
                    }
                }
            }
            else
            {
                overlapsSibling = GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
                    targetLocName, rect, profile.ChildNpcId, out conflictSibling);
            }

            if (overlapsSibling)
            {
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    string msg = I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = conflictSibling ?? string.Empty });
                    Game1.addHUDMessage(new HudNotice(msg, HUDMessage.error_type));
                }
                return false;
            }
        }

        // v9.3.1 (P2-12): Snapshot previous ranch/buildings zones BEFORE overwriting so we only offer
        // building relocation when ranch/buildings zones were actually added or changed.
        string prevBuildingZonesSig = BuildBuildingZonesSignature(profile.Territory?.ColoredZones);
        string nextBuildingZonesSig = !isClearing && sanitizedColoredZones != null
            ? BuildBuildingZonesSignature(sanitizedColoredZones)
            : string.Empty;
        bool buildingZonesChanged = !changesMap
            && !isClearing
            && nextBuildingZonesSig.Length > 0
            && !string.Equals(prevBuildingZonesSig, nextBuildingZonesSig, StringComparison.Ordinal);

        return CommitTerritoryBoundsAssignment(profile, rect, actingFarmer, showLocalFeedback, targetLocationName, coloredZones,
            currentLocName, targetLocName, changesMap, sanitizedColoredZones, hasCropsColoredZone, isClearing, buildingZonesChanged);
    }

    /// <summary>Second half of <see cref="ApplyTerritoryBoundsAssignment"/>: send it to the host or write it, then tell everyone.</summary>
    private bool CommitTerritoryBoundsAssignment(
        GrownChildProfile profile, Rectangle rect, Farmer? actingFarmer, bool showLocalFeedback, string? targetLocationName,
        List<TerritoryColoredZone>? coloredZones, string currentLocName, string targetLocName, bool changesMap,
        List<TerritoryColoredZone>? sanitizedColoredZones, bool hasCropsColoredZone, bool isClearing, bool buildingZonesChanged)
    {
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            if (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                return false;

            profile.Territory ??= new ChildTerritoryData();
            if (changesMap)
            {
                profile.Territory.LocationName = targetLocName;
                LogClearModeResetIfActive(profile, targetLocName, "territory zones painted on another map");
                profile.Territory.ClearEntireReachableMap = false;
                profile.HasCustomMiniFarmZone = false;
            }
            if (hasCropsColoredZone)
                profile.HasCustomMiniFarmZone = false;
            profile.Territory.SetBoundsRect(isClearing ? Rectangle.Empty : rect);
            if (isClearing)
                profile.Territory.ColoredZones?.Clear();
            else if (sanitizedColoredZones != null)
                profile.Territory.ColoredZones = sanitizedColoredZones;
            else if (changesMap)
                profile.Territory.ColoredZones?.Clear();
            profile.Territory.NormalizeAndSanitize();

            ModEntry.MultiplayerSync?.SendChildMiniFarmZoneRequest(
                profile.ChildNpcId,
                isClearing ? 0 : rect.X,
                isClearing ? 0 : rect.Y,
                isClearing ? 0 : rect.Width,
                isClearing ? 0 : rect.Height,
                isClearing,
                markPrompted: true,
                isTerritoryBounds: true,
                targetLocationName: changesMap ? targetLocName : null,
                coloredZones: isClearing ? null : sanitizedColoredZones);
        }
        else if (Context.IsMainPlayer)
        {
            profile.Territory ??= new ChildTerritoryData();
            if (changesMap)
            {
                profile.Territory.LocationName = targetLocName;
                LogClearModeResetIfActive(profile, targetLocName, "territory zones painted on another map");
                profile.Territory.ClearEntireReachableMap = false;
                // The custom MiniFarm rectangle belongs to the previous map: fall back to the auto zone
                // (inside the new bounds) instead of farming foreign coordinates on the new map.
                profile.HasCustomMiniFarmZone = false;
            }
            if (hasCropsColoredZone)
                profile.HasCustomMiniFarmZone = false;
            profile.Territory.SetBoundsRect(isClearing ? Rectangle.Empty : rect);
            if (isClearing)
                profile.Territory.ColoredZones?.Clear();
            else if (sanitizedColoredZones != null)
                profile.Territory.ColoredZones = sanitizedColoredZones;
            else if (changesMap)
                profile.Territory.ColoredZones?.Clear();
            profile.Territory.NormalizeAndSanitize();
            GrownChildTerritoryHelper.InvalidateReachabilityCache(currentLocName);
            if (changesMap)
                GrownChildTerritoryHelper.InvalidateReachabilityCache(targetLocName);

            // v8.4.0 Real home relocation (Case A existing house / Case B cottage / Case C commute)
            HomeRelocationKind relocation = HomeRelocationKind.None;
            int movedRanchBuildings = 0;
            int movedEstateBuildings = 0;
            int keptEstateBuildings = 0;
            var shopMove = GrownChildEstateBuilderService.ShopMove.None;
            GameLocation? shopHome = null;
            var destLoc = changesMap ? Game1.getLocationFromName(targetLocName) : null;
            if (destLoc != null)
            {
                relocation = ResolveHomeRelocationForTerritoryMove(profile, destLoc);
                // Relocate owned Coop / Barn along with the child when moving to a buildable map (all live animals preserved safely).
                if (destLoc.IsBuildableLocation())
                {
                    profile.NonBuildableRanchStrategy = string.Empty;
                    GrownChildRanchService.Instance.TryRelocateOwnedRanchBuildingsToTerritory(profile, destLoc, out movedRanchBuildings);
                    // v9.1.1 (Q03) Shed / Big Shed, Fish Pond and Shipping Bin follow too (strict footprint validator)
                    movedEstateBuildings = GrownChildEstateBuilderService.RelocateOwnedEstateBuildingsToTerritory(profile, destLoc, out keptEstateBuildings);
                }
                // v13.0.0 the shop stands where the child lives
                shopMove = GrownChildEstateBuilderService.BringShop(profile, out shopHome);

                // v9.1.1 (Q05) Old garden: sell ripe crops, untag old plots, move / return the garden equipment
                var oldTerrLoc = Game1.getLocationFromName(currentLocName);
                if (oldTerrLoc != null && !ReferenceEquals(oldTerrLoc, destLoc))
                {
                    int youngLeft = HandleOldGardenAfterTerritoryMove(profile, oldTerrLoc, destLoc,
                        out int ripeSold, out int eqMoved, out int eqReturned);
                    string oldLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(oldTerrLoc, currentLocName);
                    if (youngLeft > 0)
                    {
                        string youngMsg = I18n.Get("grown_child.territory.old_crops_left", new
                        {
                            childName = profile.DisplayName,
                            count = youngLeft.ToString(),
                            oldLocation = oldLabel
                        });
                        if (showLocalFeedback)
                            Game1.addHUDMessage(new HudNotice(youngMsg, HUDMessage.newQuest_type));
                        else if (actingFarmer != null && Game1.player != null && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                            ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, youngMsg, isError: false, hudType: HUDMessage.newQuest_type);
                    }
                    if (eqReturned > 0)
                    {
                        string eqMsg = I18n.Get("grown_child.territory.equipment_returned", new
                        {
                            childName = profile.DisplayName,
                            count = eqReturned.ToString()
                        });
                        if (showLocalFeedback)
                            Game1.addHUDMessage(new HudNotice(eqMsg, HUDMessage.newQuest_type));
                        else if (actingFarmer != null && Game1.player != null && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                            ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, eqMsg, isError: false, hudType: HUDMessage.newQuest_type);
                    }
                }
            }
            profile.Territory.NormalizeAndSanitize();
            if (changesMap)
                GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
            bool homeChanged = relocation is HomeRelocationKind.MovedIntoExistingHome
                or HomeRelocationKind.ReturnedToOwnCottage
                or HomeRelocationKind.CottageRelocated;
            // v9.0 "New home" warm welcome line: remember the day of a real move (Case A / Case B) to another map
            if (homeChanged && changesMap)
                profile.Territory.LastRelocationTotalDay = Game1.Date.TotalDays;

            // A map move refreshes the NPC so the routine / commute re-resolves the new territory immediately;
            // a new home also warps the child there when no player is watching them.
            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            bool watched = childNpc?.currentLocation != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(childNpc.currentLocation);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: changesMap, warpToHome: homeChanged && !watched);
            GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
            GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            if (homeChanged)
            {
                GrownChildMarriageService.Instance.RelocatePartnerToChildHome(profile);
                GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
            }
            if (changesMap || !isClearing)
            {
                GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile);
            }
            if (changesMap)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Territory] '{profile.DisplayName}' expansion territory moved '{currentLocName}' -> '{targetLocName}' ({rect.Width}x{rect.Height} at {rect.X},{rect.Y}) by '{actingFarmer?.Name ?? "host"}'. Home: {relocation} -> '{profile.HomeLocationName}' (door map '{GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile)}').", LogLevel.Info);
                if (showLocalFeedback && relocation != HomeRelocationKind.None)
                    ShowHomeRelocationFeedback(profile, relocation, destLoc);
                if (showLocalFeedback && movedRanchBuildings > 0 && destLoc != null)
                {
                    string movedLocLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(destLoc, targetLocName);
                    Game1.addHUDMessage(new HudNotice(
                        I18n.Get("grown_child.territory.ranch_buildings_moved", new { childName = profile.DisplayName, location = movedLocLabel }),
                        HUDMessage.achievement_type));
                }
                if (shopMove != GrownChildEstateBuilderService.ShopMove.None)
                {
                    string shopMsg = ShopFeedback(profile, shopMove, shopHome);
                    if (showLocalFeedback)
                        Game1.addHUDMessage(new HudNotice(shopMsg, HUDMessage.newQuest_type));
                    else if (actingFarmer != null && Game1.player != null && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                        ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, shopMsg, isError: false, hudType: HUDMessage.newQuest_type);
                }
                if (movedEstateBuildings > 0 || keptEstateBuildings > 0)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] '{profile.DisplayName}' estate buildings on territory move: moved={movedEstateBuildings}, kept={keptEstateBuildings}.", LogLevel.Info);
                    string estLoc = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(destLoc, targetLocName);
                    string estMsg = keptEstateBuildings > 0
                        ? I18n.Get("grown_child.territory.estate_buildings_kept", new
                        {
                            childName = profile.DisplayName,
                            count = keptEstateBuildings.ToString(),
                            location = estLoc
                        })
                        : I18n.Get("grown_child.territory.estate_buildings_moved", new
                        {
                            childName = profile.DisplayName,
                            count = movedEstateBuildings.ToString(),
                            location = estLoc
                        });
                    if (showLocalFeedback)
                        Game1.addHUDMessage(new HudNotice(estMsg, HUDMessage.newQuest_type));
                    else if (actingFarmer != null && Game1.player != null && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                        ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, estMsg, isError: false, hudType: HUDMessage.newQuest_type);
                }

                // v9.0.0 Hotfix: Case A left the child's own cottage parked on another map -> let the local Host owner
                // decide its fate (keep / sell). Remote Farmhand requests never open a dialogue on the Host.
                bool isLocalOwner = showLocalFeedback
                    && actingFarmer != null && Game1.player != null
                    && actingFarmer.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID;
                if (isLocalOwner
                    && relocation == HomeRelocationKind.MovedIntoExistingHome
                    && !string.IsNullOrWhiteSpace(profile.Territory.ParkedCottageIndoorsName))
                {
                    OfferOldCottageDecision(profile.ChildNpcId, actingFarmer!);
                }

                // v9.1.0 Dual Strategy prompt when moving a Rancher to a non-buildable territory with remote Coop/Barn.
                // v9.1.1 (Q04): no longer skipped after the old-cottage question; the FIFO launcher shows both in order.
                if (isLocalOwner
                    && destLoc != null && !destLoc.IsBuildableLocation()
                    && GrownChildRanchService.CanManageNonBuildableRanch(profile, out _, out _, out _))
                {
                    string cid = profile.ChildNpcId;
                    var ownerRef = actingFarmer!;
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"NonBuildableRanchChoice:{cid}",
                        owner: ownerRef,
                        openAction: () =>
                        {
                            if (GrownChildRegistryService.Instance.TryGetProfile(cid, out var liveProf) && liveProf != null)
                                GrownChildRanchService.Instance.TryPromptNonBuildableRanchStrategy(liveProf, ownerRef);
                        },
                        fromQuestionDialogue: false);
                }

                // v9.1.1 (Q01 Co-op): a Farmhand request gets no local HUD on the Host; send the same honest feedback
                // privately (home result + "this map does not allow buildings" warning for the child's career).
                bool isRemoteFarmhand = !showLocalFeedback
                    && actingFarmer != null && Game1.player != null
                    && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID;
                if (isRemoteFarmhand)
                {
                    long fhId = actingFarmer!.UniqueMultiplayerID;
                    if (relocation != HomeRelocationKind.None)
                    {
                        ModEntry.MultiplayerSync?.SendPrivateNotice(fhId, BuildHomeRelocationFeedback(profile, relocation, destLoc),
                            isError: false, hudType: HUDMessage.newQuest_type);
                    }
                    if (destLoc != null && !destLoc.IsBuildableLocation())
                    {
                        string slug = GrownChildCareerRegistry.Resolve(profile).CareerI18nSlug;
                        string warnKey = $"grown_child.territory.no_buildings_warn.{slug}";
                        if (!I18n.Has(warnKey))
                            warnKey = "grown_child.territory.no_buildings_warn.farmer";
                        ModEntry.MultiplayerSync?.SendPrivateNotice(fhId, I18n.Get(warnKey, new { childName = profile.DisplayName }),
                            isError: false, hudType: HUDMessage.newQuest_type);
                    }
                }
            }
        }

        // v9.2.2 + v9.3.1 (P2-12 & P2-14): Only offer building relocation when ranch/buildings zones actually
        // changed AND at least one candidate building can fit. On Co-op Farmhands, wait for Host confirmation
        // (via MsgPrivateNotice + FollowUpOfferZoneBuildingRelocation) instead of showing optimistic HUD/dialogue.
        var feedbackTerrLoc = Game1.getLocationFromName(targetLocName) ?? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string feedbackLocLabel = !string.IsNullOrWhiteSpace(feedbackTerrLoc?.DisplayName) ? feedbackTerrLoc.DisplayName : targetLocName;
        string feedbackHudText = isClearing
            ? I18n.Get("grown_child.territory.cleared_hud", new { childName = profile.DisplayName })
            : I18n.Get("grown_child.territory.confirmed_hud", new
            {
                childName = profile.DisplayName,
                w = rect.Width.ToString(),
                h = rect.Height.ToString(),
                location = feedbackLocLabel
            });
        int feedbackHudType = isClearing ? HUDMessage.newQuest_type : HUDMessage.achievement_type;

        if (Context.IsMainPlayer)
        {
            bool shouldOfferRelocation = buildingZonesChanged
                && GrownChildEstateBuilderService.HasAnyCandidateBuildingToRelocateWithFit(profile);

            if (showLocalFeedback)
            {
                if (shouldOfferRelocation
                    && actingFarmer != null && Game1.player != null
                    && actingFarmer.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID
                    && profile.OwnerFarmerId == Game1.player.UniqueMultiplayerID)
                {
                    GrownChildEstateBuilderService.OfferZoneBuildingRelocation(profile.ChildNpcId, actingFarmer);
                }

                Game1.addHUDMessage(new HudNotice(feedbackHudText, feedbackHudType));
            }
            else if (actingFarmer != null
                && Game1.player != null
                && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID
                && profile.OwnerFarmerId == actingFarmer.UniqueMultiplayerID)
            {
                ModEntry.MultiplayerSync?.SendPrivateNotice(
                    actingFarmer.UniqueMultiplayerID,
                    feedbackHudText,
                    isError: false,
                    hudType: feedbackHudType,
                    followUpAction: shouldOfferRelocation ? GrownChildEstateBuilderService.FollowUpOfferZoneBuildingRelocation : string.Empty,
                    followUpChildNpcId: shouldOfferRelocation ? profile.ChildNpcId : string.Empty);
            }
        }

        return true;
    }

    private static string BuildBuildingZonesSignature(IReadOnlyList<TerritoryColoredZone>? zones)
    {
        if (zones == null || zones.Count == 0)
            return string.Empty;

        var parts = new List<string>(zones.Count);
        for (int i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            if (z == null || z.Width <= 0 || z.Height <= 0)
                continue;
            string zk = TerritoryColoredZone.NormalizeKind(z.Kind);
            if (!string.Equals(zk, TerritoryColoredZone.KindRanch, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(zk, TerritoryColoredZone.KindBuildings, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            parts.Add($"{zk}:{z.X},{z.Y},{z.Width},{z.Height}");
        }
        if (parts.Count == 0)
            return string.Empty;
        parts.Sort(StringComparer.Ordinal);
        return string.Join("|", parts);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QA Command Helpers (vb_gc_ask_independence, vb_gc_unlock_robin, vb_gc_build_cottage)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TriggerIndependencePromptForQa(string? childNpcId, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        var profile = ResolveTargetProfile(childNpcId);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first with vb_gc_promote_test or vb_gc_open_creator.";
            return false;
        }

        if (Context.IsMainPlayer)
        {
            int reqDays = GetConfiguredDaysBeforeIndependence();
            profile.GrownOnTotalDay = Math.Min(profile.GrownOnTotalDay, Game1.Date.TotalDays - reqDays);
            profile.IndependenceDeclinedStayHome = false;
            profile.IndependenceDeferredUntilTotalDay = 0;
            if (!profile.IsIndependent)
                profile.IndependenceApproved = false;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        ShowIndependenceRequestDialogue(profile, Game1.player);
        report = $"Triggered Year-1 cottage independence request for '{profile.DisplayName}' ({profile.ChildNpcId}).";
        return true;
    }

    public bool UnlockRobinForQa(string? childNpcId, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            report = "Host-only command; load a save first.";
            return false;
        }

        var profile = ResolveTargetProfile(childNpcId);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first with vb_gc_promote_test.";
            return false;
        }

        profile.IndependenceRequested = true;
        profile.IndependenceApproved = true;
        profile.IndependenceDeclinedStayHome = false;
        profile.IndependenceDeferredUntilTotalDay = 0;

        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

        report = $"Unlocked '{GrownChildBuildingCatalogService.ChildCottageBuildingId}' at Robin's Carpenter Shop for '{profile.DisplayName}' ({profile.ChildNpcId}). Visit Robin to build and choose among {GrownChildBuildingCatalogService.VerifiedCottageSkins.Length} skins!";
        return true;
    }

    public bool BuildAndLinkCottageForQa(int skinIndex, string? childNpcId, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player == null)
        {
            report = "Host-only command; load a save first.";
            return false;
        }

        var farm = Game1.getFarm();
        if (farm == null)
        {
            report = "Farm location not available.";
            return false;
        }

        var profile = ResolveTargetProfile(childNpcId);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first with vb_gc_promote_test.";
            return false;
        }

        if (profile.IsIndependent && FindAssignedCottageBuilding(profile) is Building existingB)
        {
            report = $"'{profile.DisplayName}' already has a cottage at ({existingB.tileX.Value},{existingB.tileY.Value}) [{existingB.GetIndoorsName()}]. Use vb_gc_warp cottage to visit it.";
            return false;
        }

        // Ensure blueprint is unlocked and loaded
        profile.IndependenceRequested = true;
        profile.IndependenceApproved = true;
        profile.IndependenceDeclinedStayHome = false;
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

        // Find a clear 5x5 patch on Farm near player (or near FarmHouse)
        Point anchor = Game1.currentLocation is Farm
            ? Game1.player.TilePoint
            : GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(farm, Game1.player, null);

        if (!TryFindClearCottageSpot(farm, anchor, out Point buildTile))
        {
            report = "Could not find a clear 5x5 buildable patch on Farm. Clear a small open area and retry.";
            return false;
        }

        Building? cottage = Building.CreateInstanceFromId(
            GrownChildBuildingCatalogService.ChildCottageBuildingId,
            new Vector2(buildTile.X, buildTile.Y));

        if (cottage == null)
        {
            report = $"Failed to instantiate '{GrownChildBuildingCatalogService.ChildCottageBuildingId}' from Data/Buildings.";
            return false;
        }

        // Apply chosen skin (0 = Log default, 1..5 = Plank/Stone/Rustic/Neighbor/Beach)
        int clampedSkin = Math.Clamp(skinIndex, 0, GrownChildBuildingCatalogService.VerifiedCottageSkins.Length - 1);
        string skinId = GrownChildBuildingCatalogService.VerifiedCottageSkins[clampedSkin].SkinId;
        if (!string.IsNullOrEmpty(skinId))
        {
            cottage.skinId.Value = skinId;
        }

        GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(farm, buildTile.X, buildTile.Y, 5, 3);
        cottage.parentLocationName.Value = farm.NameOrUniqueName;
        cottage.daysOfConstructionLeft.Value = 0;
        cottage.modData[GrownChildLiveQaService.QaTempBuildingModDataKey] = "true";
        farm.buildings.Add(cottage);
        cottage.load();
        NormalizeCottageDoorAndWarps(cottage, farm);

        string indoorsName = cottage.GetIndoorsName() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(indoorsName))
        {
            report = "Cottage built, but GetIndoorsName() returned empty.";
            return false;
        }

        profile.ThankYouScenePlayed = false;
        LinkCottageToProfile(profile, cottage, indoorsName);

        // Place child on porch ONLY if not already visible on Farm with the player (no sudden mid-Farm teleport!)
        Point porch = GetCottageDoorExteriorTile(profile);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc != null && porch != Point.Zero && npc.currentLocation != farm)
        {
            Game1.warpCharacter(npc, "Farm", new Vector2(porch.X, porch.Y));
        }

        if (Game1.currentLocation is Farm)
        {
            PlayThankYouScene(profile, Game1.player);
        }

        string skinLabel = string.IsNullOrEmpty(skinId) ? "Default (Log Cabin)" : skinId;
        report = $"Built & linked Child Cottage for '{profile.DisplayName}' at ({buildTile.X},{buildTile.Y}) [skin={skinLabel}, indoors={indoorsName}]. Porch=({porch.X},{porch.Y}).";
        return true;
    }

    private static bool TryFindClearCottageSpot(Farm farm, Point anchor, out Point found)
    {
        found = Point.Zero;
        if (farm?.map?.Layers == null || farm.map.Layers.Count == 0)
            return false;

        // Pass 1 (Priority): Require at least 6 clear Diggable front-garden tiles so mini-farm crops always thrive!
        // Pass 2 (Fallback): Standard clear 5x5 patch (e.g. Beach / Forest farm -> child uses indoor Garden Pots).
        // v9.4.1 The site planner picks the spot (never across a route, a door or the family's crops).
        var planner = new GrownChildSitePlanner(farm, profile: null);
        Rectangle search = new(anchor.X - 35, anchor.Y - 35, 71, 71);
        return planner.TryPick(search, 5, 3, anchor, at => IsPatchClearForCottage(farm, at.X, at.Y) && CountClearDiggableFrontTiles(farm, at.X, at.Y) >= 6, out found)
            || planner.TryPick(search, 5, 3, anchor, at => IsPatchClearForCottage(farm, at.X, at.Y), out found);
    }

    private static int CountClearDiggableFrontTiles(Farm farm, int originX, int originY)
    {
        // Porch exterior tile for 5x3 Child Cottage is (originX + 2, originY + 3)
        int porchX = originX + 2;
        int porchY = originY + 3;
        int[] dxs = { -2, -1, 1, 2 };
        int[] dys = { 1, 2 };
        int count = 0;

        foreach (int dy in dys)
        {
            foreach (int dx in dxs)
            {
                int x = porchX + dx;
                int y = porchY + dy;
                Vector2 tile = new(x, y);
                if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y))
                    continue;
                if (farm.doesTileHaveProperty(x, y, "Diggable", "Back") == null)
                    continue;
                if (farm.objects.ContainsKey(tile) || farm.terrainFeatures.ContainsKey(tile) || farm.getBuildingAt(tile) != null)
                    continue;
                if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(farm, x, y))
                    continue;
                count++;
            }
        }

        return count;
    }

    /// <summary>The house and one row in front of it. Grass, weeds, twigs and small stones are cleared before building.</summary>
    private static bool IsPatchClearForCottage(Farm farm, int originX, int originY) =>
        GrownChildRanchService.IsPatchClearForRanchBuilding(farm, originX, originY, 5, 3, allowClearableNaturalDebris: true);

    public static GrownChildProfile? ResolveTargetProfile(string? childNpcId)
    {
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(childNpcId))
        {
            var exact = profiles.FirstOrDefault(p =>
                string.Equals(p.ChildNpcId, childNpcId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.DisplayName, childNpcId, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
                return exact;
        }

        return profiles.FirstOrDefault(p => p.OwnerFarmerId == (Game1.player?.UniqueMultiplayerID ?? 0L))
            ?? profiles[0];
    }
}
