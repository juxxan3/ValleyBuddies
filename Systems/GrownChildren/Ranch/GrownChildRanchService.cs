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

/// <summary>
/// v8.3.1 Save-Safe Rancher Career Service for Grown Children:
/// - Step 1: Child asks permission to build their own 100% vanilla "Coop" tagged with modData, funded from SavingsGold.
/// - Step 2: Once Coop is running, child asks permission to build their own 100% vanilla "Barn" tagged with modData.
/// - Physical step-by-step walking routine (open animal doors, refill own troughs, walk to & pet own FarmAnimals,
///   collect produce STRICTLY from own tagged buildings/animals, walk to Shipping Bin to sell, share fresh gifts with parent).
/// - 100% uninstall-safe: buildings ("Coop"/"Barn") and FarmAnimals are native vanilla entities; removing Valley Buddies leaves zero errors.
/// - 0 Harmony patches, 0 Game1.ticks (unified ModEntry.CurrentTick), 0 Pathfinding.cs edits.
/// </summary>
public sealed partial class GrownChildRanchService
{
    public static GrownChildRanchService Instance { get; } = new();

    public const string RanchOwnerModDataKey = "Juxxan.ValleyBuddies/ChildRanchOwner";
    public const string RanchKindModDataKey = "Juxxan.ValleyBuddies/ChildRanchKind";
    public const string AnimalOwnerModDataKey = "Juxxan.ValleyBuddies/ChildAnimalOwner";

    public const int CoopCostGold = 1500;
    public const int CoopCostWood = 150;
    public const int CoopCostStone = 50;
    public const int BarnCostGold = 3500;
    public const int BarnCostWood = 250;
    public const int BarnCostStone = 100;
    public const int BigCoopCostGold = 4000;
    public const int BigBarnCostGold = 6000;
    public const int DeluxeCoopCostGold = 10000;
    public const int DeluxeBarnCostGold = 12000;

    // Authentic vanilla Marnie animal purchase prices (0 free animals in normal gameplay)
    public const int ChickenCostGold = 800;
    public const int DuckCostGold = 1200;
    public const int CowCostGold = 1500;
    public const int GoatCostGold = 4000;
    public const int RabbitCostGold = 8000;
    public const int SheepCostGold = 8000;
    public const int PigCostGold = 16000;

    public static void GetRanchBuildCostsAndShortfall(
        GrownChildProfile? profile,
        string kind,
        out int reqGold,
        out int reqWood,
        out int reqStone,
        out int missingGold,
        out int missingWood,
        out int missingStone)
    {
        bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
        reqGold = isBarn ? BarnCostGold : CoopCostGold;
        reqWood = isBarn ? BarnCostWood : CoopCostWood;
        reqStone = isBarn ? BarnCostStone : CoopCostStone;

        int childGold = Math.Max(0, profile?.SavingsGold ?? 0);
        int childWood = Math.Max(0, profile?.Territory?.WoodCount ?? 0);
        int childStone = Math.Max(0, profile?.Territory?.StoneCount ?? 0);

        missingGold = Math.Max(0, reqGold - childGold);
        missingWood = Math.Max(0, reqWood - childWood);
        missingStone = Math.Max(0, reqStone - childStone);
    }

    public static string FormatResourceList(int gold, int wood, int stone)
    {
        var parts = new List<string>(3);
        if (gold > 0)
            parts.Add($"{gold:N0}g");
        if (wood > 0)
            parts.Add($"{wood:N0} {I18n.Get("grown_child.qol.material.wood")}");
        if (stone > 0)
            parts.Add($"{stone:N0} {I18n.Get("grown_child.qol.material.stone")}");
        return string.Join(", ", parts);
    }

    private const ulong RequestDelayTicks = 175UL;
    private const ulong RoutineTickInterval = 10UL;
    private const ulong RoutinePhaseOffset = 4UL;

    private enum RanchOrderKind
    {
        OpenDoor,
        PetOutdoorAnimal,
        SellAtBin
    }

    private sealed class RanchWorkOrder
    {
        public RanchOrderKind Kind;
        public Point TargetTile;
        public Building? TargetBuilding;
        public long TargetAnimalId;
        public int PendingGold;
        public int PendingCount;
        public bool PathStarted;
        public Vector2 LastTile;
        public int StuckTicks;
        public ulong PauseUntilTick;
    }

    private readonly Dictionary<string, Queue<RanchWorkOrder>> _orderQueues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RanchWorkOrder> _activeOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ranMorningRoutineToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _closedDoorsTonight = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didMarnieShopToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _expansionMarnieVisitDoneToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didCollectedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ranGuaranteedCareSweepToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reviewedRanchPlaceThisSession = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<long> _skippedOutdoorAnimalsToday = new();

    private bool _pendingRequestArmed;
    private ulong _requestEarliestTick;
    private string? _pendingRequestChildId;
    private string? _pendingRequestKind; // "Coop" | "Barn" | "BigCoop" | "DeluxeCoop" | "BigBarn" | "DeluxeBarn"
    private bool _requestShownToday;

    private static readonly string[] CoopAnimalNameKeys = { "pip", "sunny", "clucky", "clover", "nibbles", "pebble" };
    private static readonly string[] BarnAnimalNameKeys = { "daisy", "mocha", "bessie", "cloud", "buttercup", "woolley" };

    private GrownChildRanchService() { }

    public static bool IsRanchSystemActive()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableIndependentChildMiniFarm != false;
    }

    public bool HasActivePhysicalOrder(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId)
            && (_activeOrders.ContainsKey(childNpcId)
                || (_orderQueues.TryGetValue(childNpcId, out var q) && q.Count > 0));
    }

    public void ClearActiveOrderForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        if (Context.IsWorldReady && Context.IsMainPlayer
            && GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var prof)
            && prof != null
            && GrownChildTerritoryHelper.ResolveTerritoryLocation(prof) is GameLocation terrLoc)
        {
            FlushPendingBinSaleIfAny(terrLoc, null, prof, ModEntry.CurrentTick);
        }
        _activeOrders.Remove(childNpcId);
        _orderQueues.Remove(childNpcId);
    }

    public static bool IsOwnedRanchBuilding(Building? b, string? childNpcId)
    {
        if (b == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;
        return b.modData != null
            && b.modData.TryGetValue(RanchOwnerModDataKey, out string? ownerId)
            && string.Equals(ownerId, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsOwnedChildAnimal(FarmAnimal? animal, string? childNpcId)
    {
        if (animal == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;
        return animal.modData != null
            && animal.modData.TryGetValue(AnimalOwnerModDataKey, out string? ownerId)
            && string.Equals(ownerId, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    public void OnDayStarted()
    {
        _orderQueues.Clear();
        _activeOrders.Clear();
        _ranMorningRoutineToday.Clear();
        _closedDoorsTonight.Clear();
        _didMarnieShopToday.Clear();
        _expansionMarnieVisitDoneToday.Clear();
        _didCollectedToday.Clear();
        _ranGuaranteedCareSweepToday.Clear();
        _reviewedRanchPlaceThisSession.Clear();
        _skippedOutdoorAnimalsToday.Clear();
        _pendingRequestArmed = false;
        _requestEarliestTick = 0UL;
        _pendingRequestChildId = null;
        _pendingRequestKind = null;
        _requestShownToday = false;
        ClearRancherMachineScanCache(); // QA Fix B (Q19)

        if (!Context.IsWorldReady || !IsRanchSystemActive())
            return;

        if (Context.IsMainPlayer)
        {
            ReconcileRanchBuildingsOnFarm();
            foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                // v9.1.1 (Q10): detect animals sold by the player overnight before planning Marnie visits
                if (profile != null && profile.IsIndependent)
                    ReconcilePlayerSoldAnimals(profile);

                // v9.1.1 (Q09): a placement review whose Coop / Barn was demolished, sold or left outside the current
                // territory can never fire; drop it so it does not linger forever.
                if (profile != null && !string.IsNullOrWhiteSpace(profile.PendingRanchPlacementReviewKind))
                {
                    string reviewKind = string.Equals(profile.PendingRanchPlacementReviewKind, "Barn", StringComparison.OrdinalIgnoreCase) ? "Barn" : "Coop";
                    if (!profile.IsIndependent
                        || !TryResolveOwnedRanchBuilding(profile, reviewKind, out _, out var reviewBldg, currentTerritoryOnly: true)
                        || reviewBldg == null)
                    {
                        ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Dropped stale placement review '{profile.PendingRanchPlacementReviewKind}' for '{profile.DisplayName}': building gone or outside the territory.", LogLevel.Debug);
                        profile.PendingRanchPlacementReviewKind = string.Empty;
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    }
                }

                if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformRanching(profile))
                    continue;

                EnsureStarterAnimalsAndGrowth(profile);
            }
        }

        ArmRanchRequestIfEligible();
    }

    public void OnSaveLoaded()
    {
        _orderQueues.Clear();
        _activeOrders.Clear();
        _ranMorningRoutineToday.Clear();
        _closedDoorsTonight.Clear();
        _didMarnieShopToday.Clear();
        _expansionMarnieVisitDoneToday.Clear();
        _didCollectedToday.Clear();
        _ranGuaranteedCareSweepToday.Clear();
        _reviewedRanchPlaceThisSession.Clear();
        _skippedOutdoorAnimalsToday.Clear();
        _pendingRequestArmed = false;
        _requestEarliestTick = 0UL;
        _pendingRequestChildId = null;
        _pendingRequestKind = null;
        _requestShownToday = false;
        ClearRancherMachineScanCache(); // QA Fix B (Q19)

        if (Context.IsWorldReady && Context.IsMainPlayer && IsRanchSystemActive())
        {
            ReconcileRanchBuildingsOnFarm();
        }
    }

    public void OnReturnedToTitle()
    {
        _orderQueues.Clear();
        _activeOrders.Clear();
        _ranMorningRoutineToday.Clear();
        _closedDoorsTonight.Clear();
        _didMarnieShopToday.Clear();
        _expansionMarnieVisitDoneToday.Clear();
        _didCollectedToday.Clear();
        _ranGuaranteedCareSweepToday.Clear();
        _reviewedRanchPlaceThisSession.Clear();
        _skippedOutdoorAnimalsToday.Clear();
        _pendingRequestArmed = false;
        _requestEarliestTick = 0UL;
        _pendingRequestChildId = null;
        _pendingRequestKind = null;
        _requestShownToday = false;
        ClearRancherMachineScanCache(); // QA Fix B (Q19)
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableIndependentChildMiniFarm)
        {
            if (Context.IsWorldReady && Context.IsMainPlayer)
                FlushAllPendingBinSalesBeforeSleep();
            _orderQueues.Clear();
            _activeOrders.Clear();
            _skippedOutdoorAnimalsToday.Clear();
            _pendingRequestArmed = false;
            _requestEarliestTick = 0UL;
            _pendingRequestChildId = null;
            _pendingRequestKind = null;
        }
    }

    public void OnBuildingListChanged(BuildingListChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || e.Location == null
            || (!e.Location.IsOutdoors && e.Location is not Farm)
            || !e.Location.IsBuildableLocation())
            return;
        if (!IsRanchSystemActive())
            return;

        ReconcileRanchBuildingsOnFarm();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Building Discovery & Move/Demolition Reconciliation
    // ─────────────────────────────────────────────────────────────────────────

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || Game1.player == null || !IsRanchSystemActive())
            return;

        // Periodic re-arm so Coop/Barn/Upgrade requests fire promptly the same day a child finishes Thank-You,
        // crosses the savings threshold mid-day, or receives Host profile sync on a Co-op Farmhand.
        if (gameTick % 120 == 0 && !_pendingRequestArmed && !_requestShownToday)
        {
            ArmRanchRequestIfEligible();
        }

        // 1. Local UI quiet-moment permission prompt (Coop / Barn) with physical approach
        if (_pendingRequestArmed && !_requestShownToday && gameTick >= _requestEarliestTick
            && !Game1.eventUp && !Game1.dialogueUp && Game1.activeClickableMenu == null
            && !Game1.fadeToBlack && !Game1.globalFade && !Game1.paused && Game1.currentMinigame == null
            && Game1.chatBox?.isActive() != true
            && !GrownChildApproachService.Instance.HasActiveApproach)
        {
            if (Game1.currentLocation != null && (Game1.currentLocation.IsOutdoors || Game1.currentLocation is FarmHouse or DecoratableLocation) && Game1.currentLocation.afterQuestion == null)
            {
                if (!string.IsNullOrWhiteSpace(_pendingRequestChildId)
                    && !string.IsNullOrWhiteSpace(_pendingRequestKind)
                    && GrownChildRegistryService.Instance.TryGetProfile(_pendingRequestChildId, out var reqProf)
                    && reqProf != null)
                {
                    string reqKind = _pendingRequestKind;
                    bool isUpgradeReq = TryGetUpgradeSpec(reqKind, out _, out _, out _, out _, out _, out _);
                    bool stillEligible = isUpgradeReq
                        ? (IsEligibleForRanchUpgrade(reqProf, out string curUpg) && string.Equals(curUpg, reqKind, StringComparison.OrdinalIgnoreCase))
                        : (reqKind == "Barn" ? IsEligibleForBarnRequest(reqProf) : IsEligibleForCoopRequest(reqProf));
                    if (stillEligible)
                    {
                        _pendingRequestArmed = false;
                        var localFarmer = Game1.player;
                        GrownChildApproachService.Instance.RequestApproachAndSpeak(
                            reqProf,
                            localFarmer,
                            onArrived: () =>
                            {
                                if (!Context.IsWorldReady || _requestShownToday)
                                    return;
                                bool okNow = isUpgradeReq
                                    ? (IsEligibleForRanchUpgrade(reqProf, out string nowUpg) && string.Equals(nowUpg, reqKind, StringComparison.OrdinalIgnoreCase))
                                    : (reqKind == "Barn" ? IsEligibleForBarnRequest(reqProf) : IsEligibleForCoopRequest(reqProf));
                                if (!okNow) return;
                                _requestShownToday = true;
                                if (isUpgradeReq)
                                    ShowRanchUpgradeRequestDialogue(reqProf, localFarmer, reqKind);
                                else
                                    ShowRanchBuildRequestDialogue(reqProf, localFarmer, reqKind);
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
                }
                _pendingRequestArmed = false;
            }
        }

        // 1B. Friendly post-placement review dialogue once a newly built Coop/Barn is finished:
        // uses the shared modular EstateBuilderService helper so the child walks physically to Mom/Dad first
        // (never firing at 06:00 AM while asleep/invisible indoors) and speaks with portrait before asking to move it.
        if (gameTick % 30 == 0
            && !Game1.eventUp && !Game1.dialogueUp && Game1.activeClickableMenu == null
            && !Game1.fadeToBlack && !Game1.globalFade && !Game1.paused && Game1.currentMinigame == null
            && Game1.chatBox?.isActive() != true
            && !GrownChildApproachService.Instance.HasActiveApproach
            && Game1.currentLocation != null && Game1.currentLocation.IsOutdoors && Game1.currentLocation.afterQuestion == null)
        {
            string curLocName = Game1.currentLocation.NameOrUniqueName ?? string.Empty;
            var localFarmer = Game1.player;
            foreach (var revProf in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (revProf == null || !revProf.IsIndependent || string.IsNullOrWhiteSpace(revProf.PendingRanchPlacementReviewKind))
                    continue;
                string revKey = $"{revProf.ChildNpcId}:{revProf.PendingRanchPlacementReviewKind}";
                if (_reviewedRanchPlaceThisSession.Contains(revKey))
                    continue;
                if (revProf.OwnerFarmerId != localFarmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
                    continue;
                if (!string.Equals(revProf.EffectiveTerritoryLocationName, curLocName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string revKind = revProf.PendingRanchPlacementReviewKind;
                bool isBarnRev = string.Equals(revKind, "Barn", StringComparison.OrdinalIgnoreCase);
                string cleanRevKind = isBarnRev ? "Barn" : "Coop";
                if (!TryResolveOwnedRanchBuilding(revProf, cleanRevKind, out var builtLoc, out var builtBldg, currentTerritoryOnly: true)
                    || builtBldg == null
                    || builtLoc == null
                    || !ReferenceEquals(builtLoc, Game1.currentLocation)
                    || builtBldg.daysOfConstructionLeft.Value > 0)
                    continue;

                if (GrownChildEstateBuilderService.Instance.TryTriggerBuildingPlacementReviewWithApproach(
                        revProf,
                        localFarmer,
                        builtBldg,
                        cleanRevKind,
                        onMarkReviewed: () => ClearRanchPlacementReviewFlag(revProf, cleanRevKind)))
                {
                    return;
                }
            }
        }

        // v9.0 Phase offset: the 10-tick work loops of the child services are staggered so they never all run
        // on the same frame (Routine 0, ResourceGathering 1, MiniFarm 2, Ranch 4, Fisher 6, TerritoryWork 8).
        if (!Context.IsMainPlayer || Game1.eventUp || (gameTick + RoutinePhaseOffset) % RoutineTickInterval != 0)
            return;

        // Detect same-day in-place building moves (Robin / Wizard move modifies tileX/tileY without firing BuildingListChanged).
        // Nested inside the phased 10-tick gate, so it shares the same phase (a plain % 120 would never match).
        if ((gameTick + RoutinePhaseOffset) % 120 == 0)
        {
            bool needsReconcile = false;
            foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (p == null || !p.IsIndependent || !GrownChildTerritoryHelper.CanPerformRanching(p)) continue;
                var c = FindOwnedCoop(p);
                if (c != null && (c.tileX.Value != p.AssignedCoopTileX || c.tileY.Value != p.AssignedCoopTileY))
                {
                    needsReconcile = true;
                    break;
                }
                var b = FindOwnedBarn(p);
                if (b != null && (b.tileX.Value != p.AssignedBarnTileX || b.tileY.Value != p.AssignedBarnTileY))
                {
                    needsReconcile = true;
                    break;
                }
            }
            if (needsReconcile)
                ReconcileRanchBuildingsOnFarm();
        }

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformRanching(profile))
                continue;

            var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (farm == null)
                continue;

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible)
                continue;

            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.RanchWork))
            {
                if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.MiniFarmOrRanchWork))
                    FlushPendingBinSaleIfAny(farm, npc, profile, gameTick);
                _activeOrders.Remove(profile.ChildNpcId);
                _orderQueues.Remove(profile.ChildNpcId);
                continue;
            }

            // Marnie's Ranch visit shopping bubble & small hay expense (skip if dedicated starter-animal purchase is pending!)
            if (npc.currentLocation != null
                && string.Equals(npc.currentLocation.Name, "AnimalShop", StringComparison.OrdinalIgnoreCase))
            {
                FlushPendingBinSaleIfAny(farm, npc, profile, gameTick);
                _activeOrders.Remove(profile.ChildNpcId);
                _orderQueues.Remove(profile.ChildNpcId);
                if (!TryGetPendingMarnieAnimalPurchaseKind(profile, out _))
                    TickMarnieShopBubble(npc, profile, gameTick);
                continue;
            }

            // Coherent background settlement for Marnie starter-animal purchase ONLY on OPEN Marnie days:
            // - Connected valley maps: >= 16:00 if player is not watching the child.
            // - Disconnected modded territories (!CanReachValleyFromLocation): >= 11:00 on an open Marnie day so animals are never blocked forever!
            if (GrownChildHouseholdRoutineService.IsMarnieOpenToday()
                && TryGetPendingMarnieAnimalPurchaseKind(profile, out string lateMarnieKind))
            {
                bool disconnectedTerritory = !GrownChildHouseholdRoutineService.CanReachValleyFromLocation(profile.EffectiveTerritoryLocationName);
                bool canSettleNow = (disconnectedTerritory && Game1.timeOfDay >= 1100)
                    || (!disconnectedTerritory && Game1.timeOfDay >= 1600 && !GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(npc.currentLocation));
                if (canSettleNow)
                    CompleteMarnieStarterAnimalPurchase(profile, lateMarnieKind, null, silentBackground: true, gameTick);
            }

            // Guaranteed daily animal care sweep after the sunny morning petting window (>= 10:30):
            // ensures EVERY owned animal (indoors or outdoors) is petted, fed, and produce collected so hearts never drop!
            if (Game1.timeOfDay >= 1030 && !_ranGuaranteedCareSweepToday.Contains(profile.ChildNpcId))
            {
                _ranGuaranteedCareSweepToday.Add(profile.ChildNpcId);
                EnsureAllOwnedAnimalsCaredForToday(farm, profile, npc, gameTick, collectAndShip: !_didCollectedToday.Contains(profile.ChildNpcId));
            }

            // Close animal doors in evening (>= 17:30) or rain/winter
            bool isRaining = Game1.IsRainingHere(farm);
            bool isWinter = string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);
            if ((Game1.timeOfDay >= 1730 || isRaining || isWinter) && !_closedDoorsTonight.Contains(profile.ChildNpcId))
            {
                CloseOwnAnimalDoors(profile);
                if (Game1.timeOfDay >= 1730)
                    _closedDoorsTonight.Add(profile.ChildNpcId);
            }

            // Rain / Winter indoor ranch care even while child stays inside their cottage (07:30-10:30)
            if ((isRaining || isWinter) && Game1.timeOfDay >= 730 && Game1.timeOfDay < 1030
                && !_ranMorningRoutineToday.Contains(profile.ChildNpcId))
            {
                _ranMorningRoutineToday.Add(profile.ChildNpcId);
                RunIndoorRainOrWinterCare(farm, npc, profile, gameTick);
                continue;
            }

            // Active physical walking work orders in territory location
            if (npc.currentLocation == farm)
            {
                // 60 FPS Dual-Engine Guard: when NO online player is in this territory or home,
                // avoid real-time A* pathing and perform lightweight data-only morning care cleanly.
                if (!GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(profile, farm))
                {
                    FlushPendingBinSaleIfAny(farm, npc, profile, gameTick);
                    _activeOrders.Remove(profile.ChildNpcId);
                    _orderQueues.Remove(profile.ChildNpcId);
                    if (Game1.timeOfDay >= 730 && Game1.timeOfDay < 1030 && !_ranMorningRoutineToday.Contains(profile.ChildNpcId))
                    {
                        _ranMorningRoutineToday.Add(profile.ChildNpcId);
                        RunIndoorRainOrWinterCare(farm, npc, profile, gameTick);
                    }
                    continue;
                }

                if (_activeOrders.ContainsKey(profile.ChildNpcId)
                    || (_orderQueues.TryGetValue(profile.ChildNpcId, out var q) && q.Count > 0))
                {
                    TickPhysicalRanchOrder(farm, npc, profile, gameTick);
                    continue;
                }

                // Trigger morning physical ranch routine between 07:30 and 10:30
                if (Game1.timeOfDay >= 730 && Game1.timeOfDay < 1030 && !_ranMorningRoutineToday.Contains(profile.ChildNpcId))
                {
                    _ranMorningRoutineToday.Add(profile.ChildNpcId);
                    EnqueueMorningRanchRoutine(farm, npc, profile, gameTick, forceCollect: true);
                    continue;
                }

                // Sunny-day outdoor animal petting scan (08:00-10:30) after animals exit through newly opened doors
                if (!isRaining && !isWinter && Game1.timeOfDay >= 800 && Game1.timeOfDay < 1030)
                {
                    var unpetOutdoor = farm.animals.Values
                        .Where(a => IsOwnedChildAnimal(a, profile.ChildNpcId)
                            && !a.wasPet.Value
                            && !_skippedOutdoorAnimalsToday.Contains(a.myID.Value))
                        .ToList();
                    if (unpetOutdoor.Count > 0)
                    {
                        var petQueue = new Queue<RanchWorkOrder>();
                        foreach (var a in unpetOutdoor)
                        {
                            petQueue.Enqueue(new RanchWorkOrder
                            {
                                Kind = RanchOrderKind.PetOutdoorAnimal,
                                TargetAnimalId = a.myID.Value,
                                TargetTile = a.TilePoint
                            });
                        }
                        _orderQueues[profile.ChildNpcId] = petQueue;
                        TickPhysicalRanchOrder(farm, npc, profile, gameTick);
                    }
                }
            }
            else
            {
                FlushPendingBinSaleIfAny(farm, npc, profile, gameTick);
                _activeOrders.Remove(profile.ChildNpcId);
                _orderQueues.Remove(profile.ChildNpcId);
            }
        }
    }

    /// <summary>
    /// Start of the physical / data-only morning ranch routine window (07:30-10:30). Before this time
    /// <see cref="HasPendingMorningRanchWork"/> is already true but nothing will run yet, so other engines must not yield to it.
    /// </summary>
    public const int MorningRanchRoutineStartTime = 730;

    public bool HasPendingMorningRanchWork(GrownChildProfile? profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;
        if (_ranMorningRoutineToday.Contains(profile.ChildNpcId))
            return false;
        return TryResolveOwnedRanchBuilding(profile, "Coop", out _, out _, currentTerritoryOnly: true)
            || TryResolveOwnedRanchBuilding(profile, "Barn", out _, out _, currentTerritoryOnly: true);
    }

    private static void ShowResponse(NPC? npc, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        if (npc != null)
        {
            try
            {
                Game1.DrawDialogue(new Dialogue(npc, null, $"{text}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        Game1.addHUDMessage(new HUDMessage(text, HUDMessage.newQuest_type));
    }
}
