using System.Globalization;
using StardewValley;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// What somebody really did today, so that what they tell you at night is true. It is written by whoever runs the farm and
/// read on every computer; it never gets into the save.
/// </summary>
/// <param name="Gathered">Eggs, milk, wool.</param>
/// <param name="Crop">The id of something that they picked.</param>
/// <param name="Kept">What they had promised last night, and did.</param>
internal sealed record DayFacts(int Watered, int Petted, int Gathered, int Harvested, bool WentToTown, string Crop, Promise Kept)
{
    internal const string Key = "juxxan3.ValleyBuddies/day";

    internal static readonly DayFacts Nothing = new(0, 0, 0, 0, false, string.Empty, Promise.None);

    internal void Write(NPC who) =>
        who.modData[Key] = string.Create(CultureInfo.InvariantCulture, $"{Watered}|{Petted}|{Gathered}|{Harvested}|{(WentToTown ? 1 : 0)}|{Crop}|{(int)Kept}");

    internal static DayFacts Of(NPC who)
    {
        if (!who.modData.TryGetValue(Key, out string? raw) || raw.Split('|') is not { Length: >= 7 } parts)
            return Nothing;
        int Number(int at) => int.TryParse(parts[at], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
        return new DayFacts(Number(0), Number(1), Number(2), Number(3), parts[4] == "1", parts[5], (Promise)Number(6));
    }
}
