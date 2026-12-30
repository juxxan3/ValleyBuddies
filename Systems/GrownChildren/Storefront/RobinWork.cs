using System;
using System.Linq;
using System.Reflection;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;
using StardewValley.Buildings;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>
/// v13.1.0 What a child orders at Robin's is built by Robin: she is there with her hammer every morning until it is finished, as she is
/// for the player. The two pieces of the game are looked up by their name because not every device has been seen to have them.
/// </summary>
internal static class RobinWork
{
    private const string Robin = "Robin";
    private static readonly MethodInfo? Works = typeof(Game1).GetMethod("IsThereABuildingUnderConstruction", BindingFlags.Public | BindingFlags.Static);

    /// <summary>Whether she already has something to build, for whoever it is.</summary>
    internal static bool IsBusy()
    {
        try
        {
            return Game1.getAllFarmers().Any(DevicePieces.HasHouseWork) || DevicePieces.HasTownWork(Game1.getLocationFromName("Town"))
                || Works?.Invoke(null, Works.GetParameters().Length == 0 ? null : new object[] { Robin }) is true;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Shop] It could not be seen whether Robin is busy: {ex.Message}", LogLevel.Trace);
            return false;
        }
    }

    /// <summary>From tomorrow she works here. If she is busy the works go on without her until she has time.</summary>
    internal static void Send(Building house)
    {
        if (!Context.IsMainPlayer || Game1.netWorldState.Value is not { } world)
            return;
        try
        {
            world.UpdateUnderConstruction();
            if (Math.Max(house.daysOfConstructionLeft.Value, house.daysUntilUpgrade.Value) > 0 && !IsBusy())
                world.GetType().GetMethod("MarkUnderConstruction")?.Invoke(world, new object[] { Robin, house });
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Shop] Robin could not be sent to {house.buildingType.Value}: {ex.Message}", LogLevel.Trace);
        }
    }
}
