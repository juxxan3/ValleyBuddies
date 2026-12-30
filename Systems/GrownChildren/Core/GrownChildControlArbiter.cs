using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren.Storefront;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Strict movement and interaction ownership hierarchy for grown child NPCs (higher value = higher priority).
/// Single source of truth shared by all Systems/GrownChildren services (0 Harmony, 0 allocations).
/// </summary>
public enum ChildControlOwner
{
    None = 0,
    CompanionOrJob = 100,        // NpcActionExecutor.IsManagedCompanion || HasActiveJob
    ApproachMilestone = 90,      // GrownChildApproachService.IsChildApproaching
    ParentHelpReaction = 80,     // GrownChildParentHelpReactionService.IsChildReactingToParentHelp
    FamilyPortrait = 75,         // v9.5.0 GrownChildFamilyPortraitService.IsNpcInPortrait (season's end family photo)
    SiblingPlay = 70,            // GrownChildSiblingService.IsNpcInActiveSiblingPlay
    FamilyBondWalk = 65,         // GrownChildFamilyBondService.IsNpcInActiveBondWalk
    WantsToTalk = 62,            // v13.0.0 FamilyLife.IsWaiting (they have something to tell and the farmer has come near)
    ValleyForagePick = 60,       // GrownChildEconomyService.IsActivelyPickingValleyForage
    DoorTransition = 55,         // GrownChildHouseholdRoutineService.HasPendingDoorTransition (single-door leg)
    MultiMapJourney = 50,        // GrownChildHouseholdRoutineService.HasActiveMultiMapJourney
    ShopCounter = 45,            // v13.0.0 ShopHouse.IsDue (it is time to be behind the counter of their own shop)
    MiniFarmOrRanchWork = 40,    // GrownChildMiniFarmService / GrownChildRanchService / Fisher / TerritoryWork active order
    HouseholdRoutine = 20        // Rutina general / paseo interior
}

/// <summary>
/// Distinct level-40 physical work engines for mutual exclusion on the same child NPC.
/// </summary>
public enum ChildWorkEngineKind
{
    MiniFarmWork = 1,
    RanchWork = 2,
    FisherWork = 3,
    TerritoryWork = 4,
    ResourceGathering = 5
}

/// <summary>
/// Single O(1), zero-allocation arbiter that resolves which subsystem currently owns a grown child NPC's
/// physical movement or social focus, preventing tug-of-war across routine, mini-farm, ranch, forage,
/// family bond, sibling play, parent-help reactions, and marriage services.
/// </summary>
public static class GrownChildControlArbiter
{
    /// <summary>
    /// Evaluates in strict priority order which subsystem currently controls <paramref name="childNpcId"/>.
    /// Returns <see cref="ChildControlOwner.None"/> if free.
    /// </summary>
    public static ChildControlOwner GetActiveOwner(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return ChildControlOwner.None;

        var exec = NpcActionExecutor.Instance;
        if (exec.IsManagedCompanion(childNpcId) || exec.HasActiveJob(childNpcId))
            return ChildControlOwner.CompanionOrJob;

        if (GrownChildApproachService.Instance.IsChildApproaching(childNpcId))
            return ChildControlOwner.ApproachMilestone;

        if (GrownChildParentHelpReactionService.Instance.IsChildReactingToParentHelp(childNpcId))
            return ChildControlOwner.ParentHelpReaction;

        if (GrownChildFamilyPortraitService.Instance.IsNpcInPortrait(childNpcId))
            return ChildControlOwner.FamilyPortrait;

        if (GrownChildSiblingService.Instance.IsNpcInActiveSiblingPlay(childNpcId))
            return ChildControlOwner.SiblingPlay;

        if (GrownChildFamilyBondService.Instance.IsNpcInActiveBondWalk(childNpcId))
            return ChildControlOwner.FamilyBondWalk;

        if (Stage.FamilyLife.IsWaiting(childNpcId))
            return ChildControlOwner.WantsToTalk;

        if (GrownChildEconomyService.Instance.IsActivelyPickingValleyForage(childNpcId))
            return ChildControlOwner.ValleyForagePick;

        var routine = GrownChildHouseholdRoutineService.Instance;
        if (routine.HasPendingSingleDoorTransition(childNpcId))
            return ChildControlOwner.DoorTransition;

        if (routine.HasActiveMultiMapJourney(childNpcId))
            return ChildControlOwner.MultiMapJourney;

        if (ShopHouse.IsDue(childNpcId))
            return ChildControlOwner.ShopCounter;

        if (GrownChildCareerRegistry.HasAnyActivePhysicalWork(childNpcId)
            || GrownChildTerritoryWorkDirector.Instance.HasActivePhysicalWork(childNpcId)
            || GrownChildResourceGatheringService.Instance.HasActivePhysicalOrder(childNpcId))
            return ChildControlOwner.MiniFarmOrRanchWork;

        return ChildControlOwner.None;
    }

    /// <summary>
    /// Returns true if the current owner is <see cref="ChildControlOwner.None"/>, equal to
    /// <paramref name="requester"/>, or strictly lower priority than <paramref name="requester"/>.
    /// </summary>
    public static bool CanTakeControl(string? childNpcId, ChildControlOwner requester)
    {
        ChildControlOwner current = GetActiveOwner(childNpcId);
        return current == ChildControlOwner.None || current <= requester;
    }

    /// <summary>
    /// Returns true if a strictly higher-priority subsystem than <paramref name="requester"/> currently owns
    /// <paramref name="childNpcId"/> (exact inverse of <see cref="CanTakeControl"/>).
    /// </summary>
    public static bool IsYieldedToHigherPriority(string? childNpcId, ChildControlOwner requester)
    {
        return !CanTakeControl(childNpcId, requester);
    }

    /// <summary>
    /// Mutual exclusion among the 4 level-40 physical work engines (MiniFarm, Ranch, Fisher, TerritoryWork).
    /// Returns true ONLY if no higher-priority system owns the child AND none of the other 3 work engines
    /// currently holds an active physical order for <paramref name="childNpcId"/>.
    /// </summary>
    public static bool CanTakeWorkControl(string? childNpcId, ChildWorkEngineKind workKind)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;
        if (IsYieldedToHigherPriority(childNpcId, ChildControlOwner.MiniFarmOrRanchWork))
            return false;

        if (workKind != ChildWorkEngineKind.MiniFarmWork
            && GrownChildMiniFarmService.Instance.HasActivePhysicalOrder(childNpcId))
            return false;
        if (workKind != ChildWorkEngineKind.RanchWork
            && GrownChildRanchService.Instance.HasActivePhysicalOrder(childNpcId))
            return false;
        if (workKind != ChildWorkEngineKind.FisherWork
            && GrownChildFisherService.Instance.HasActivePhysicalOrder(childNpcId))
            return false;
        if (workKind != ChildWorkEngineKind.TerritoryWork
            && GrownChildTerritoryWorkDirector.Instance.HasActivePhysicalOrder(childNpcId))
            return false;
        if (workKind != ChildWorkEngineKind.ResourceGathering
            && GrownChildResourceGatheringService.Instance.HasActivePhysicalOrder(childNpcId))
            return false;

        return true;
    }

    /// <summary>
    /// Returns true when the child is not held by Companion/Job, ApproachMilestone, ParentHelpReaction,
    /// SiblingPlay, FamilyBondWalk, ValleyForagePick, DoorTransition, or MultiMapJourney.
    /// </summary>
    public static bool IsFreeForSpontaneousSocial(string? childNpcId)
    {
        return GetActiveOwner(childNpcId) < ChildControlOwner.MultiMapJourney;
    }

    /// <summary>
    /// Returns true if the child is currently in any active state that must not be interrupted by an automatic warp.
    /// </summary>
    public static bool IsBusyForWarpOrRespawn(string? childNpcId)
    {
        return GetActiveOwner(childNpcId) is var owner && owner >= ChildControlOwner.MiniFarmOrRanchWork && owner != ChildControlOwner.ShopCounter;
    }
}
