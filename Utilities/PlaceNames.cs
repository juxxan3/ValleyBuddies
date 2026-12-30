using System;
using StardewValley;
using StardewValley.Locations;

namespace ValleyBuddies.Utilities;

/// <summary>
/// A place, said the way each sentence needs it: its name ("The beach"), the way there ("to the beach") or being there
/// ("at the beach"). Every language writes the three forms in full, because the article, the preposition and the ending of the
/// name change together in many of them.
/// </summary>
/// <remarks>A place is given by its map ("ArchaeologyHouse") or by its scene ("museum", "night_stars").</remarks>
internal static class PlaceNames
{
    /// <summary>The name alone, for a list or a title.</summary>
    internal static string Name(string place)
    {
        place = OnTheMap(place);
        string key = "outing.loc." + SceneOf(place);
        return I18n.Has(key) ? I18n.Get(key) : NameOfMap(place) ?? NameBeyondDoor(place) ?? place;
    }

    /// <summary>An inner room has no name to show: it takes the one of the place that its door leads to.</summary>
    private static string? NameBeyondDoor(string place)
    {
        if (Game1.getLocationFromName(place.Trim()) is not { } room)
            return null;
        foreach (Warp door in room.warps)
        {
            if (door.TargetName == room.Name)
                continue;
            string key = "outing.loc." + SceneOf(door.TargetName);
            if ((I18n.Has(key) ? I18n.Get(key) : NameOfMap(door.TargetName)) is { } name)
                return name;
        }
        return null;
    }

    /// <summary>"to the beach".</summary>
    internal static string GoingTo(string place)
    {
        return Say("outing.to.", place);
    }

    /// <summary>"at the beach", or a moment: "under the stars".</summary>
    internal static string BeingAt(string place)
    {
        return Say("outing.at.", place);
    }

    /// <summary>
    /// The game builds a floor of the mine or of the volcano when it is asked for it, even if nobody is there.
    /// So those floors take the name of the place they belong to.
    /// </summary>
    internal static string OnTheMap(string place)
    {
        const string floors = "UndergroundMine";
        place = place.Trim();
        if (place.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase))
            return "IslandNorth";
        if (!place.StartsWith(floors, StringComparison.OrdinalIgnoreCase))
            return place;
        return int.TryParse(place[floors.Length..], out int floor) && floor > 120 && floor != StardewValley.Locations.MineShaft.quarryMineShaft ? "SkullCave" : "Mine";
    }

    private static string Say(string family, string place)
    {
        place = OnTheMap(place);
        string key = family + SceneOf(place);
        if (I18n.Has(key))
            return I18n.Get(key);

        // a map added by another mod: its own name, or "this lovely spot" when it only has an internal one
        string? name = NameOfMap(place);
        return name == null ? I18n.Get(family + "scenic") : I18n.Get(family + "other", new { place = name });
    }

    /// <summary>The name the game shows for a map, or null when it only has an internal one.</summary>
    private static string? NameOfMap(string place)
    {
        GameLocation? loc = Game1.getLocationFromName(place.Trim());
        string? name = loc?.DisplayName;
        return string.IsNullOrWhiteSpace(name) || name == loc!.Name ? null : name;
    }

    private static string SceneOf(string place)
    {
        bool Has(string word) => place.Contains(word, StringComparison.OrdinalIgnoreCase);

        if (Has("Island") || Has("Resort"))
            return "island";

        switch (Game1.getLocationFromName(place.Trim()))
        {
            case Woods: return "secret_woods";
            case Beach: return "beach";
            case LibraryMuseum: return "museum";
            case Mountain: return "mountain";
            case Forest: return "forest";
            case Desert: return "desert";
            case Sewer: return "sewer";
            case Town: return "town";
            case FarmHouse: return "home";
        }

        if (Has("Railroad"))
            return "railroad";
        if (Has("BathHouse"))
            return "spa";

        string name = place.Trim().ToLowerInvariant();
        return name switch
        {
            "archaeologyhouse" => "museum",
            "woods" => "secret_woods",
            "mine" => "mines",
            _ => name
        };
    }
}
