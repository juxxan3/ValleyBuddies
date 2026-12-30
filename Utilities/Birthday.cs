using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Whose birthday it is today, among the people of the valley. The game asks everybody who walks around with a name,
/// so with some mods the answer was the raccoon of the forest, and the neighbors said they had tasted its cake.
/// </summary>
internal static class Birthday
{
    internal static NPC? Today()
    {
        NPC? found = null;
        Utility.ForEachVillager(who =>
        {
            if (who.Name is not ("Raccoon" or "MrsRaccoon") && who.CanSocialize && who.isBirthday())
                found = who;
            return found == null;
        });
        return found;
    }
}
