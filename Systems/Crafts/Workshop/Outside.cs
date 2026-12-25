using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What is on the other side of the windows of the painted rooms: the valley as it is at this very hour, with its weather and
/// its season. From a place without windows of its own, what is seen is the farm.
/// </summary>
/// <param name="Sky">Which of the five painted skies: dawn, day, sunset, night or gray.</param>
/// <param name="Night">How dark it is, from 0 to 1.</param>
internal readonly record struct Outside(int Sky, int Season, float Night, bool IsRaining, bool IsSnowing, bool IsStormy)
{
    internal static Outside Look()
    {
        GameLocation here = Game1.currentLocation, place = here.IsOutdoors ? here : here.InIslandContext() ? Game1.getLocationFromName("IslandSouth") ?? here : Game1.getFarm();
        SkyKind kind = SkyDisc.Over(place);
        bool isStormy = kind == SkyKind.Storm, isRaining = isStormy || kind == SkyKind.Rain, isSnowing = !isRaining && LocationClimateHelper.IsSnowingEffectively(place);
        bool isDark = Game1.isDarkOut(place), isDusk = !isDark && Game1.isStartingToGetDarkOut(place);
        float night = isDark ? 1f : isDusk ? 0.5f : isRaining ? 0.24f : isSnowing ? 0.1f : Game1.timeOfDay < 730 ? 0.12f : 0f;
        int sky = isRaining || isSnowing ? 4 : isDark ? 3 : isDusk ? 2 : Game1.timeOfDay < 730 ? 0 : 1;
        return new Outside(sky, (int)place.GetSeason(), night, isRaining, isSnowing, isStormy);
    }
}
