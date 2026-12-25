using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.4.1 Some houses that already stand on a farm map come without any bed, and a child who moved in used to spend every
/// night on its feet. The child now brings its own bed: only when the house has none, never in the home of a farmer,
/// and placed with the same rules as the rest of its furniture (free paths, nothing of the player
/// touched). It is marked as the child's own decor, so it leaves or changes together with it.
/// </summary>
public sealed partial class GrownChildHomeDecorService
{
    /// <summary>The child's own single bed becomes a double one (or the other way round); without room for it the old one stays.</summary>
    private static void SwapBroughtBed(GameLocation homeLoc, GrownChildProfile profile, GrownChildDecorTheme palette, string bedQid, BedFurniture oldBed)
    {
        if (GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(homeLoc))
            return;
        homeLoc.furniture.Remove(oldBed);
        if (TryBringBedToExistingHouse(homeLoc, profile, palette, bedQid))
            RescuePlayerItemsFromFurniture(oldBed, profile.ChildNpcId);
        else
            homeLoc.furniture.Add(oldBed);
    }

    private static bool TryBringBedToExistingHouse(GameLocation homeLoc, GrownChildProfile profile, GrownChildDecorTheme palette, string bedQid)
    {
        if (homeLoc is FarmHouse)
            return false;

        var blueprint = GrownChildInteriorGeometryScanner.Scan(homeLoc, profile.ChildNpcId);
        if (!blueprint.IsValid || blueprint.ReachableFloor.Count < 8)
            return false;

        var ctx = new VignetteSessionContext(
            HomeLoc: homeLoc,
            Profile: profile,
            Theme: palette,
            Career: GrownChildDecorThemes.GetCareerSignature(profile),
            Blueprint: blueprint,
            IsExistingHouse: true,
            IsBigLayout: true,
            LiveWalkableFloor: BuildLiveWalkableFloor(homeLoc, blueprint),
            Plan: ResolveLayoutPlan(profile),
            LayoutSeed: ComputeLayoutSeed(profile),
            JitterActive: false);

        // A bedroom first; a house without one gets the bed in the best corner of the whole floor
        var bedroom = new VignettePieceSpec(bedQid, VignetteAnchorKind.CornerOrSideFloor, InteriorRoomRole.Bedroom);
        var anywhere = bedroom with { TargetRole = InteriorRoomRole.LivingRoom };
        if (!TryPlaceInCornerOrSide(ctx, bedQid, bedroom, out var tile) && !TryPlaceInCornerOrSide(ctx, bedQid, anywhere, out tile))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Decor] No free corner for the bed of '{profile.DisplayName}' in '{homeLoc.NameOrUniqueName}'.", LogLevel.Trace);
            return false;
        }
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Decor] '{profile.DisplayName}' brought a bed to '{homeLoc.NameOrUniqueName}' @ ({(int)tile.X},{(int)tile.Y}).",
            LogLevel.Trace);
        return true;
    }
}
