using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// A child keeps the front of their buildings clean. The weeds, twigs and small stones just outside each door go away, and so do the few that
/// close the way from there to the main house and to the road. Trees, crops, paths and everything a player placed stay where they are.
/// The map is read once every morning and once when a building goes up or moves, on the host only.
/// </summary>
internal static class GrownChildYard
{
    private const int FrontRows = 2;

    /// <summary>Whether a building belongs to a child: their home, their shop, or anything that was built for their work.</summary>
    internal static bool IsOf(Building house, GrownChildProfile child) =>
        GrownChildEstateBuilderService.IsOwnedEstateBuilding(house, child.ChildNpcId)
        || GrownChildRanchService.IsOwnedRanchBuilding(house, child.ChildNpcId)
        || !string.IsNullOrWhiteSpace(child.AssignedCottageIndoorsName) && string.Equals(house.GetIndoorsName(), child.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase);

    internal static void Morning()
    {
        foreach (GrownChildProfile child in GrownChildRegistryService.Instance.GetAllProfiles().ToArray())
            Tidy(child);
    }

    internal static void Tidy(GrownChildProfile? child)
    {
        if (!Context.IsMainPlayer || child is not { IsIndependent: true } || ModEntry.Config?.AllowGrownChildClearBlockingDebris == false)
            return;
        foreach (GameLocation place in Game1.locations)
        {
            if (place.map?.Layers is not { Count: > 0 })
                continue;
            List<Building> own = place.buildings.Where(house => house != null && IsOf(house, child)).ToList();
            if (own.Count > 0)
                Tidy(child, place, own);
        }
    }

    private static void Tidy(GrownChildProfile child, GameLocation place, List<Building> own)
    {
        var doors = new List<Point>();
        var tiles = new HashSet<Vector2>();
        foreach (Building house in own)
        {
            int left = house.tileX.Value, front = house.tileY.Value + house.tilesHigh.Value;
            for (int y = front; y < front + FrontRows; y++)
            {
                for (int x = left - 1; x <= left + house.tilesWide.Value; x++)
                    tiles.Add(new Vector2(x, y));
            }
            if (house.humanDoor.Value.X >= 0)
                doors.Add(new Point(left + house.humanDoor.Value.X, house.tileY.Value + house.humanDoor.Value.Y + 1));
            if (house.animalDoor.Value.X >= 0)
                doors.Add(new Point(left + house.animalDoor.Value.X, house.tileY.Value + house.animalDoor.Value.Y + 1));
        }
        // the road to the town as well: that is how their customers come
        if (place.warps.FirstOrDefault(static way => way?.TargetName == "BusStop") is { } road)
            doors.Add(new Point(road.X, road.Y));
        tiles.UnionWith(new GrownChildSitePlanner(place, child, ignoreCharactersAndAnimals: true).WeedsOnTheWayTo(doors));

        int wood = 0, stone = 0, fiber = 0;
        foreach (Vector2 tile in tiles)
        {
            if (!place.objects.TryGetValue(tile, out var thing) || !GrownChildMiniFarmService.IsClearableNaturalFarmDebris(place, tile, thing, out bool isTwig, out bool isStone))
                continue;
            place.objects.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(place, tile.ToPoint());
            if (isTwig)
                wood++;
            else if (isStone)
                stone++;
            else
                fiber++;
        }
        if (wood + stone + fiber == 0)
            return;
        if (wood > 0)
            child.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood);
        if (stone > 0)
            child.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone);
        if (fiber > 0)
            child.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiber);
        GrownChildTerritoryHelper.InvalidateReachabilityCache(place.NameOrUniqueName);
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(child, refreshAssetsAndNpc: false);
        ModEntry.ModMonitor?.Log($"[GrownChildren][Yard] {child.DisplayName} cleared {fiber} weeds, {wood} twigs and {stone} stones around their doors in {place.NameOrUniqueName}.", LogLevel.Trace);
    }
}
