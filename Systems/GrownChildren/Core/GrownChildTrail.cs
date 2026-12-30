using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// A child who walks across the farm opens their own way. The weed, twig or small stone on the next steps of the route is cleared
/// before it stops the walk, so a farm full of weeds never keeps the child standing in the middle of it.
/// Trees, crops, paths and everything a player placed are never touched.
/// </summary>
internal static class GrownChildTrail
{
    private const ulong EveryTicks = 6UL;
    private const int StepsAhead = 2;

    internal static bool CanClear(GameLocation? place, Vector2 tile)
        => place is Farm && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false
            && place.objects.TryGetValue(tile, out var thing) && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(place, tile, thing, out _, out _);

    internal static void Tick(ulong tick)
    {
        if (tick % EveryTicks != 0UL || !Context.IsMainPlayer || Game1.eventUp || ModEntry.Config?.AllowGrownChildClearBlockingDebris == false)
            return;
        var registry = GrownChildRegistryService.Instance;
        if (!registry.IsSystemActive)
            return;

        foreach (var child in registry.GetAllProfiles())
        {
            if (child?.IsIndependent != true || registry.GetChildNpcCached(child.ChildNpcId) is not { currentLocation: Farm farm } npc
                || npc.controller?.pathToEndPoint is not { Count: > 0 } way)
                continue;

            int seen = 0;
            foreach (Point step in way)
            {
                Vector2 tile = step.ToVector2();
                if (++seen > StepsAhead || Vector2.DistanceSquared(npc.Tile, tile) > 5.1f)
                    break;
                if (farm.objects.TryGetValue(tile, out var thing) && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(farm, tile, thing, out bool twig, out bool stone))
                {
                    GrownChildMiniFarmService.ClearDebrisTileForChild(farm, npc, child, tile, twig, stone);
                    break;
                }
            }
        }
    }
}
