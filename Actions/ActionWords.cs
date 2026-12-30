using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Actions;

/// <summary>
/// v13.0.0 The names that the player reads in a notice. A request speaks with the names that the game uses inside, which are always
/// in English ("Wizard", "SeedShop", "1300"); here they turn into the ones of whoever is playing.
/// </summary>
internal static class ActionWords
{
    internal static string Who(string npcName) => Game1.getCharacterFromName(npcName)?.displayName is { Length: > 0 } shown ? shown : npcName;

    internal static string Where(string place) => PlaceNames.Name(place);

    internal static string When(int time) => Game1.getTimeOfDayString(time);

    /// <summary>What was asked for, as the menu of the work calls it. Null when no menu has it.</summary>
    internal static string? Task(string action) => action switch
    {
        "water_crops" => "water",
        "harvest_crops" => "harvest",
        "clear_debris" => "debris",
        "pet_animals" => "pet",
        "mine_nearby_rock" => "rocks",
        "chop_wood" => "twigs",
        "chop_trees" => "trees",
        "fetch_from_chest" => "fetch_chest",
        "water_pet_bowl" => "bowl",
        _ => null
    } is { } task ? I18n.Get("menu.tasks." + task).TrimEnd('.', ' ') : null;

    /// <summary>A thing by its name, or by what kind of thing it is when nothing is called like that.</summary>
    internal static string What(string? item) =>
        SafeItemResolver.ResolveObjectQualifiedId(item ?? string.Empty) is { Length: > 0 } id && ItemRegistry.GetData(id)?.DisplayName is { Length: > 0 } shown
            ? shown
            : AgencyCore.FarmTaskHelper.GetFetchCategoryDescription(item ?? string.Empty);
}
