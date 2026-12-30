using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>How far the dinner of tonight has come.</summary>
internal enum SupperStage
{
    None, Cooking,

    /// <summary>On its way from the stove to the table, in the hands of whoever cooked it.</summary>
    Carried,
    Served, Eating,

    /// <summary>Nobody came: the plate waits under its cover, with a note.</summary>
    Kept,
    Eaten,

    /// <summary>Nobody came either, but whoever cooked did not want to go to bed alone, and fell asleep at the table.</summary>
    Waited
}

/// <summary>
/// The dinner of tonight as every player sees it. It travels with whoever cooked it, so it is the same on every computer,
/// and it is taken away before the day is saved.
/// </summary>
/// <param name="Table">The corner of the table, in tiles.</param>
/// <param name="Yours">How far to the side of the middle of the table the plate of the farmer is, in pixels.</param>
/// <param name="Theirs">The same for the plate of whoever cooked.</param>
/// <param name="For">The farmer it was cooked for.</param>
/// <param name="Wish">What whoever cooked would like to do after dinner.</param>
internal sealed record Supper(SupperStage Stage, string Dish, Vector2 Table, int Yours, int Theirs, long For, bool AreTheirsEaten, EveningPlan Wish)
{
    internal const string Key = "juxxan3.ValleyBuddies/supper";

    private static readonly Dictionary<string, (string Raw, Supper? What)> Known = new();

    /// <summary>The plate of the farmer is under its cover.</summary>
    internal bool IsCovered => Stage is SupperStage.Kept or SupperStage.Waited;

    internal static Supper? Of(NPC who)
    {
        if (!who.modData.TryGetValue(Key, out string? raw) || string.IsNullOrEmpty(raw))
            return null;
        if (Known.TryGetValue(who.Name, out var known) && known.Raw == raw)
            return known.What;
        Supper? what = Read(raw);
        Known[who.Name] = (raw, what);
        return what;
    }

    /// <summary>Only whoever runs the farm sets the table.</summary>
    internal static void Put(NPC who, Supper? what)
    {
        if (what == null || what.Stage == SupperStage.None)
            who.modData.Remove(Key);
        else
            who.modData[Key] = what.Write();
    }

    internal static void Forget() => Known.Clear();

    private string Write() => string.Create(CultureInfo.InvariantCulture, $"{(int)Stage}|{Dish}|{Table.X}|{Table.Y}|{Yours}|{Theirs}|{For}|{(AreTheirsEaten ? 1 : 0)}|{(int)Wish}");

    private static Supper? Read(string raw)
    {
        string[] parts = raw.Split('|');
        CultureInfo plain = CultureInfo.InvariantCulture;
        if (parts.Length < 9 || !int.TryParse(parts[0], NumberStyles.Integer, plain, out int stage) || !float.TryParse(parts[2], NumberStyles.Float, plain, out float x)
            || !float.TryParse(parts[3], NumberStyles.Float, plain, out float y) || !int.TryParse(parts[4], NumberStyles.Integer, plain, out int yours)
            || !int.TryParse(parts[5], NumberStyles.Integer, plain, out int theirs) || !long.TryParse(parts[6], NumberStyles.Integer, plain, out long farmer)
            || !int.TryParse(parts[8], NumberStyles.Integer, plain, out int wish))
            return null;
        return new Supper((SupperStage)stage, parts[1], new Vector2(x, y), yours, theirs, farmer, parts[7] == "1", (EveningPlan)wish);
    }
}

/// <summary>What everybody cooks, and what is made with what was picked today.</summary>
internal static class SupperDishes
{
    private static readonly Dictionary<string, int[]> Own = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Abigail"] = new[] { 236, 206, 226, 241 }, ["Alex"] = new[] { 212, 201, 241 }, ["Elliott"] = new[] { 732, 218, 730, 202 }, ["Emily"] = new[] { 230, 200, 196, 606 },
        ["Haley"] = new[] { 224, 196, 229, 610 }, ["Harvey"] = new[] { 199, 198, 219, 200 }, ["Leah"] = new[] { 196, 244, 200, 606 }, ["Maru"] = new[] { 197, 215, 207, 727 },
        ["Penny"] = new[] { 244, 218, 224, 199 }, ["Sam"] = new[] { 206, 215, 213, 241 }, ["Sebastian"] = new[] { 227, 236, 228, 205 }, ["Shane"] = new[] { 215, 206, 727 },
        ["Krobus"] = new[] { 203, 227, 729 },
    };

    private static readonly int[] Anybody = { 200, 199, 224, 207, 198, 210, 206, 196 };

    /// <summary>What a crop is good for in the kitchen.</summary>
    private static readonly Dictionary<string, int> With = new()
    {
        ["24"] = 199, ["190"] = 197, ["192"] = 210, ["256"] = 224, ["270"] = 229, ["272"] = 231, ["276"] = 236, ["280"] = 208, ["260"] = 215, ["264"] = 609, ["266"] = 230,
        ["274"] = 605, ["188"] = 207, ["300"] = 212, ["252"] = 222, ["258"] = 234, ["282"] = 238, ["278"] = 606, ["400"] = 610, ["248"] = 729,
    };

    /// <param name="picked">The ids of what whoever cooks picked today on the farm.</param>
    /// <returns>The dish, and what it was made with when it was picked today.</returns>
    internal static (string Dish, string? Crop) Choose(NPC cook, IReadOnlyCollection<string> picked)
    {
        int day = Game1.Date.TotalDays;
        // not every day: whoever has a field of one thing would eat the same for weeks
        if (picked.Count > 0 && day % 2 == 0)
        {
            foreach (string crop in picked)
            {
                if (With.TryGetValue(crop, out int made))
                    return ("(O)" + made.ToString(CultureInfo.InvariantCulture), "(O)" + crop);
            }
        }
        int[] dishes = Own.GetValueOrDefault(cook.Name) ?? Anybody;
        return ("(O)" + dishes[(day + cook.Name.Length) % dishes.Length].ToString(CultureInfo.InvariantCulture), null);
    }
}
