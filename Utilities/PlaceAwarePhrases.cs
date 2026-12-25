using System;
using System.Linq;
using StardewValley;
using StardewValley.Locations;

namespace ValleyBuddies.Utilities;

/// <summary>
/// What a companion says over a coffee, a photo, a picnic, the view or a tent, said for the place they are standing in:
/// the farm lines stay on the farm; the sea, the woods, the mountain and the town have their own.
/// </summary>
internal static class PlaceAwarePhrases
{
    /// <summary>Whether this is the farmer's own land: the farm, the house, the greenhouse, the cave and every farm building.</summary>
    internal static bool IsOnFarm(GameLocation? loc)
    {
        return loc == null
            || loc is Farm or FarmHouse or FarmCave or Cellar
            || loc.IsGreenhouse
            || loc.GetParentLocation() is Farm;
    }

    /// <summary>The words " on the farm" for the journal, only when they are true.</summary>
    internal static string OnTheFarm(GameLocation? loc)
    {
        return IsOnFarm(loc) ? " on the farm" : string.Empty;
    }

    internal static string Say(string activity, GameLocation? loc, string farmKey, object? tokens = null)
    {
        return I18n.Get(IsOnFarm(loc) ? farmKey : $"bubble.away.{activity}.{PlaceOf(loc!.NameOrUniqueName ?? string.Empty)}", tokens);
    }

    /// <summary>One of the numbered lines "prefix1", "prefix2"...; away from home, those about the farm give way to the place's own.</summary>
    internal static string SayOneOf(string activity, GameLocation? loc, string prefix, int count, params int[] aboutTheFarm)
    {
        int number = Game1.random.Next(1, count + 1);
        return aboutTheFarm.Contains(number) ? Say(activity, loc, prefix + number) : I18n.Get(prefix + number);
    }

    /// <summary>Maps added by other mods are told apart by the plain words in their names.</summary>
    private static string PlaceOf(string name)
    {
        bool Has(string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);

        if (Has("Beach") || name is "IslandSouth" or "IslandSouthEast" or "IslandWest" or "FishShop")
            return "beach";
        if (Has("Forest") || Has("Woods"))
            return "forest";
        if (Has("Mountain") || Has("Highland") || name is "Railroad" or "Summit")
            return "mountain";
        return name is "Town" ? "town" : "other";
    }
}
