using System;
using StardewValley;
using StardewValley.Locations;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Unified climate and weather helper for Valley Buddies.
/// Guarantees that Ginger Island, Calico Desert, greenhouses, interiors, and custom warm maps
/// never trigger winter/snow/freezing behavior or dialogue.
/// Compatible with Vanilla, SVE, and custom maps.
/// </summary>
public static class LocationClimateHelper
{
    public static bool IsTropicalOrIsland(GameLocation? loc)
    {
        if (loc == null)
            return false;

        if (loc is IslandLocation)
            return true;

        if (string.Equals(loc.GetLocationContextId(), "Island", StringComparison.OrdinalIgnoreCase))
            return true;

        string name = loc.NameOrUniqueName ?? loc.Name ?? string.Empty;
        return name.Contains("Island", StringComparison.OrdinalIgnoreCase)
            || name.Contains("GingerIsland", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Resort", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Lagoon", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDesertOrArid(GameLocation? loc)
    {
        if (loc == null)
            return false;

        if (loc is Desert)
            return true;

        if (string.Equals(loc.GetLocationContextId(), "Desert", StringComparison.OrdinalIgnoreCase))
            return true;

        string name = loc.NameOrUniqueName ?? loc.Name ?? string.Empty;
        return name.Contains("Desert", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Calico", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Oasis", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsWarmClimate(GameLocation? loc)
    {
        return loc != null && (IsTropicalOrIsland(loc) || IsDesertOrArid(loc) || loc.IsGreenhouse);
    }

    public static bool IsColdOrWinterAllowed(GameLocation? loc)
    {
        return loc != null && loc.IsOutdoors && !IsWarmClimate(loc) && loc.GetSeason() == Season.Winter;
    }

    public static bool IsSnowingEffectively(GameLocation? loc)
    {
        return IsColdOrWinterAllowed(loc) && loc!.IsSnowingHere();
    }

    public static bool IsRainingEffectively(GameLocation? loc)
    {
        return loc != null
            && loc.IsOutdoors
            && !IsDesertOrArid(loc)
            && !loc.IsGreenhouse
            && (loc.IsRainingHere()
                || loc.IsLightningHere()
                || (loc.InValleyContext() && Game1.isGreenRain));
    }

    public static bool IsLightningEffectively(GameLocation? loc)
    {
        return loc != null
            && loc.IsOutdoors
            && !IsDesertOrArid(loc)
            && !loc.IsGreenhouse
            && loc.IsLightningHere();
    }

    public static string GetEffectiveSeasonKey(GameLocation? loc)
    {
        if (loc == null)
            return Game1.currentSeason?.ToLowerInvariant() ?? "spring";

        if (IsTropicalOrIsland(loc))
            return "summer";

        if (loc.IsGreenhouse)
            return "spring";

        string seasonKey = loc.GetSeason().ToString().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(seasonKey))
            seasonKey = Game1.currentSeason?.ToLowerInvariant() ?? "spring";

        if (IsDesertOrArid(loc))
            return string.Equals(seasonKey, "winter", StringComparison.OrdinalIgnoreCase) ? "summer" : seasonKey;

        return seasonKey;
    }
}
