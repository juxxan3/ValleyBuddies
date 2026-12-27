using System;
using System.Collections.Generic;
using System.Globalization;
using StardewValley;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// What is written on the chests, on the farmers and on the farm, and is saved with them: what each chest is for, which ones
/// nobody may touch, what the farmer answered to whoever offered to tidy up, and what was left half done.
/// </summary>
internal static class TidyMarks
{
    private const string Prefix = "juxxan.valleybuddies/Tidy";
    private const string UsedKey = Prefix + "Used", SaidKey = Prefix + "Said", KeptKey = Prefix + "Keep";
    private const string AnswerKey = Prefix + "Answer.", GoOnKey = Prefix + "GoOn.", OwedKey = Prefix + "Owed.";

    // ------------------------------------------------------------------ on a chest
    /// <summary>The farmer has said that nobody touches it.</summary>
    internal static bool IsKept(Chest chest) => chest.modData.ContainsKey(KeptKey);

    internal static void SetKept(Chest chest, bool isKept)
    {
        if (isKept)
            chest.modData[KeptKey] = "1";
        else
            chest.modData.Remove(KeptKey);
    }

    /// <summary>The groups that the chest was given the last time somebody tidied up.</summary>
    internal static List<TidyKind> UsedFor(Chest chest) => Read(chest, UsedKey);

    /// <summary>The groups that the farmer wants in it.</summary>
    internal static List<TidyKind> SaidFor(Chest chest) => Read(chest, SaidKey);

    internal static void SetUsed(Chest chest, IEnumerable<TidyKind> kinds) => Write(chest, UsedKey, kinds);

    internal static void SetSaid(Chest chest, IEnumerable<TidyKind> kinds) => Write(chest, SaidKey, kinds);

    private static List<TidyKind> Read(Chest chest, string key)
    {
        var kinds = new List<TidyKind>();
        if (!chest.modData.TryGetValue(key, out string? written) || string.IsNullOrEmpty(written))
            return kinds;
        foreach (string name in written.Split(','))
        {
            if (Enum.TryParse(name, out TidyKind kind) && Enum.IsDefined(kind) && !kinds.Contains(kind))
                kinds.Add(kind);
        }
        return kinds;
    }

    private static void Write(Chest chest, string key, IEnumerable<TidyKind> kinds)
    {
        string text = string.Join(',', kinds);
        if (text.Length == 0)
            chest.modData.Remove(key);
        else if (!chest.modData.TryGetValue(key, out string? before) || before != text)
            chest.modData[key] = text;
    }

    // ------------------------------------------------------------------ on a farmer, who writes it on their own computer
    /// <summary>What the farmer told somebody who offered to tidy up.</summary>
    internal enum Answer { None, Always, Never }

    internal static Answer AnswerTo(Farmer farmer, string who) =>
        farmer.modData.TryGetValue(AnswerKey + who, out string? said) && !IsDay(said, out _) && Enum.TryParse(said, out Answer answer) ? answer : Answer.None;

    /// <summary>The day from which they may ask again.</summary>
    internal static int AskFrom(Farmer farmer, string who) => farmer.modData.TryGetValue(AnswerKey + who, out string? said) && IsDay(said, out int day) ? day : 0;

    private static bool IsDay(string said, out int day) => int.TryParse(said, NumberStyles.Integer, CultureInfo.InvariantCulture, out day);

    internal static void Remember(Farmer farmer, string who, Answer answer)
    {
        if (answer == Answer.None)
            farmer.modData.Remove(AnswerKey + who);
        else
            farmer.modData[AnswerKey + who] = answer.ToString();
    }

    internal static void NotUntil(Farmer farmer, string who, int day) => farmer.modData[AnswerKey + who] = day.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ on the farm, where only the host writes
    /// <summary>Who was tidying up for a farmer last night and could not finish.</summary>
    internal static string? GoOn(Farmer farmer) => Game1.getFarm().modData.TryGetValue(GoOnKey + farmer.UniqueMultiplayerID, out string? who) ? who : null;

    internal static void SetGoOn(Farmer farmer, string? who) => Set(GoOnKey + farmer.UniqueMultiplayerID, who);

    /// <summary>Whether somebody was paid and still has work to do for it.</summary>
    internal static bool IsOwed(Farmer farmer, string who) => Game1.getFarm().modData.ContainsKey(OwedKey + farmer.UniqueMultiplayerID + "." + who);

    internal static void SetOwed(Farmer farmer, string who, bool isOwed) => Set(OwedKey + farmer.UniqueMultiplayerID + "." + who, isOwed ? "1" : null);

    private static void Set(string key, string? text)
    {
        if (text == null)
            Game1.getFarm().modData.Remove(key);
        else
            Game1.getFarm().modData[key] = text;
    }
}
