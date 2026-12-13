using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Pluggable vocation contract for independent grown children (e.g., Farmer, Rancher, and future careers in v8.2+).
/// Decouples movement arbitration, work-anchor lookup, and end-of-day sales flushes from concrete career services.
/// </summary>
public interface IGrownChildCareerModule
{
    string CareerId { get; }
    string CareerI18nSlug { get; }
    string DisplayNameI18nKey { get; }
    string DescriptionI18nKey { get; }
    Color CreatorBadgeTint { get; }
    string LoanRequestDialogueKey { get; }
    /// <summary>Act 3 territory task id that keeps this career productive (e.g. "farming"); null when none applies.</summary>
    string? CoreTaskId { get; }
    bool IsEnabled { get; }
    bool HasActivePhysicalWork(string childNpcId);
    bool HasPendingOutdoorWork(GameLocation? location, GrownChildProfile profile);
    Point GetWorkAnchorTile(GameLocation? location, GrownChildProfile profile);
    void ClearActiveWorkForChild(string childNpcId);
    void FlushPendingSalesBeforeSleep();
    bool CanSwitchAwayFromCareer(GrownChildProfile profile);
    string ResolvePreferredShopLocationName(Farmer? owner);
    void OnCareerAssigned(GrownChildProfile profile);

    /// <summary>
    /// v9.0.0 Bootstrap Foraging: true while the newly independent child still cannot afford this career's FIRST
    /// goal (e.g. Fiberglass Rod, seeds to fill the garden, first Coop) and should forage the valley to earn it.
    /// Default (future careers): no bootstrap phase.
    /// </summary>
    bool NeedsBootstrapForaging(GrownChildProfile profile, GameLocation? territoryLoc) => false;

    /// <summary>
    /// v9.0.0 Gold the child must protect (decor / optional purchases) to complete this career's first goal;
    /// 0 once that goal is met. Default (future careers): 0.
    /// </summary>
    int GetBootstrapGoalReserveGold(GrownChildProfile profile, GameLocation? territoryLoc) => 0;
}
