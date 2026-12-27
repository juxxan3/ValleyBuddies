using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>The places of a farmer where there may be chests, what they are called, and the way to them.</summary>
internal static class TidyPlaces
{
    /// <summary>The home of the farmer, its cellar, the farm and everything that is built on it.</summary>
    internal static List<GameLocation> Of(Farmer farmer)
    {
        var places = new List<GameLocation>();
        Farm farm = Game1.getFarm();
        FarmHouse? home = NpcActionExecutor.GetOwnerHouse(farmer);
        Add(home);
        if (home is { upgradeLevel: >= 3 })
            Add(Game1.getLocationFromName(home.GetCellarName()));
        Add(farm);
        foreach (Building building in farm.buildings)
        {
            // the cabins and the houses of the grown children are the home of somebody else
            if (building.daysOfConstructionLeft.Value <= 0 && building.GetIndoors() is { } room and not FarmHouse && !GrownChildRegistryService.Instance.IsChildCottageLocation(room))
                Add(room);
        }
        Add(Game1.getLocationFromName("Greenhouse"));
        Add(Game1.getLocationFromName("FarmCave"));
        return places;

        void Add(GameLocation? place)
        {
            if (place != null && !places.Contains(place))
                places.Add(place);
        }
    }

    internal static bool IsTheirs(GameLocation place, Farmer farmer) => Of(farmer).Contains(place);

    /// <summary>Where the chests are, as it is said in the middle of a sentence: "the chests {{where}}".</summary>
    internal static string Where(GameLocation place) => I18n.Get("tidy.where." + place switch
    {
        FarmHouse => "home",
        Cellar => "cellar",
        Farm => "farm",
        FarmCave => "cave",
        AnimalHouse => IsCoop(place) ? "coop" : "barn",
        _ when place.IsGreenhouse => "greenhouse",
        _ when place.ParentBuilding?.buildingType.Value.Contains("Shed", StringComparison.OrdinalIgnoreCase) == true => "shed",
        _ => "other"
    });

    private static bool IsCoop(GameLocation place) =>
        place.Name.StartsWith("Coop", StringComparison.OrdinalIgnoreCase) || place.ParentBuilding?.buildingType.Value.Contains("Coop", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The thing that stands for a place: a bed for the house, a cask for the cellar, an egg for the coop.</summary>
    internal static string PictureOf(GameLocation place) => place switch
    {
        FarmHouse => "(F)2048",
        Cellar => "(BC)163",
        Farm => "(BC)8",
        FarmCave => "(O)420",
        AnimalHouse => IsCoop(place) ? "(O)176" : "(O)184",
        _ when place.IsGreenhouse => "(BC)62",
        _ => "(BC)130"
    };

    // ------------------------------------------------------------------ the way there
    /// <summary>
    /// The door that somebody has to take to get closer to another place, on the map where they are, and where they appear
    /// on the other side. Everything here is on the farm, so it takes two doors at most.
    /// </summary>
    internal static (Point Door, GameLocation Next, Point Inside)? Way(NPC who, GameLocation from, GameLocation to, Farmer farmer)
    {
        if (ReferenceEquals(from, to))
            return null;
        Farm farm = Game1.getFarm();
        if (from is Cellar && NpcActionExecutor.GetOwnerHouse(farmer) is { } above)
            return (ExitOf(from, above), above, Free(above, above.getEntryLocation(), who));
        if (to is Cellar && NpcActionExecutor.GetOwnerHouse(farmer) is { } house && (ReferenceEquals(from, house) || from is Farm))
        {
            if (ReferenceEquals(from, house))
                return (StairsOf(house), to, Free(to, EntryOf(to), who));
            return (DoorOf(farm, house, farmer), house, Free(house, house.getEntryLocation(), who));
        }
        if (from is Farm)
            return (DoorOf(farm, to, farmer), to, Free(to, EntryOf(to), who));
        Point door = DoorOf(farm, from, farmer);
        return (ExitOf(from, farm), farm, Free(farm, new Point(door.X, door.Y + 1), who));
    }

    /// <summary>The tile of the farm in front of which one goes into a place.</summary>
    private static Point DoorOf(Farm farm, GameLocation place, Farmer farmer)
    {
        if (place is FarmHouse)
            return NpcActionExecutor.GetOwnerHomeExteriorDoorTile(farm, farmer);
        if (place.ParentBuilding is { } building)
            return building.getPointForHumanDoor();
        foreach (Warp warp in farm.warps)
        {
            if (warp.TargetName == place.NameOrUniqueName)
                return new Point(warp.X, Math.Max(0, warp.Y));
        }
        foreach (Building other in farm.buildings)
        {
            if (place.IsGreenhouse && other is GreenhouseBuilding)
                return other.getPointForHumanDoor();
        }
        return NpcActionExecutor.GetOwnerHomeExteriorDoorTile(farm, farmer);
    }

    private static Point ExitOf(GameLocation place, GameLocation to)
    {
        Warp? any = null;
        foreach (Warp warp in place.warps)
        {
            any ??= warp;
            if (warp.TargetName == to.NameOrUniqueName || warp.TargetName == to.Name)
                return new Point(warp.X, warp.Y - 1);
        }
        return any == null ? EntryOf(place) : new Point(any.X, any.Y - 1);
    }

    private static Point StairsOf(FarmHouse house)
    {
        if (house.cellarWarps is { Count: > 0 } stairs)
            return new Point(stairs[0].X, stairs[0].Y);
        return house.getEntryLocation();
    }

    private static Point EntryOf(GameLocation place)
    {
        if (place is FarmHouse house)
            return house.getEntryLocation();
        return place.warps.Count > 0 ? new Point(place.warps[0].X, place.warps[0].Y - 1) : new Point(place.Map.Layers[0].LayerWidth / 2, place.Map.Layers[0].LayerHeight / 2);
    }

    private static Point Free(GameLocation place, Point near, NPC who) =>
        NpcActionExecutor.IsTileWalkable(place, near, who) ? near : NpcActionExecutor.GetAdjacentWalkableTile(place, near, near, who);
}
