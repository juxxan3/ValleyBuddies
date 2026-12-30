using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Bridge;

/// <summary>
/// From ten at night the game puts the partner to bed, already asleep, as soon as a farmer opens the door of the house. The nights
/// when they are waiting at the table with the dinner, it does not.
/// </summary>
internal static class BedtimePatches
{
    internal static void Apply(Harmony harmony, IMonitor? monitor)
    {
        var put = new GamePatch(harmony, typeof(BedtimePatches), monitor);
        put.On("FarmerTeam.OnRequestSpouseSleepEvent", static () => AccessTools.Method(typeof(FarmerTeam), "OnRequestSpouseSleepEvent"), prefix: nameof(BeforeSleep));
        put.Tell();
    }

    private static bool BeforeSleep(long __0)
    {
        try
        {
            return !Context.IsMainPlayer || Game1.GetPlayer(__0)?.spouse is not { Length: > 0 } name || !NpcActionExecutor.Instance.IsUpTonight(name);
        }
        catch (System.Exception ex)
        {
            Quiet.Note(ex);
            return true;
        }
    }
}
