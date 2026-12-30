using System;
using System.Globalization;
using StardewValley;
using StardewValley.Buffs;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>What they can promise to do for you tomorrow.</summary>
internal enum Promise { None, Water, Animals, Chests, BreakfastMine, BreakfastFish, BreakfastFarm, BreakfastLuck, Together }

/// <summary>
/// What was agreed before going to sleep. It is a small note on the farmer, so it reaches whoever runs the farm by itself, and
/// it is still there if the game is closed before the next day begins.
/// </summary>
internal static class Tomorrow
{
    private const string Key = "juxxan3.ValleyBuddies/tomorrow", SleptKey = "juxxan3.ValleyBuddies/slept", RestedId = "juxxan3.ValleyBuddies_Rested";

    internal static void Agree(Farmer me, NPC who, Promise what) =>
        me.modData[Key] = string.Create(CultureInfo.InvariantCulture, $"{Game1.Date.TotalDays + 1}|{(int)what}|{who.Name}");

    /// <summary>What somebody promised this farmer for today.</summary>
    internal static Promise Of(Farmer farmer, string who)
    {
        if (!farmer.modData.TryGetValue(Key, out string? raw) || raw.Split('|', 3) is not { Length: 3 } parts || parts[2] != who
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day) || day != Game1.Date.TotalDays
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int what))
            return Promise.None;
        return (Promise)what;
    }

    /// <summary>The breakfast that helps with what you are going to do.</summary>
    internal static string? DishFor(Promise what) => what switch
    {
        Promise.BreakfastMine => "(O)243",
        Promise.BreakfastFish => "(O)242",
        Promise.BreakfastFarm => "(O)240",
        Promise.BreakfastLuck => "(O)226",
        _ => null
    };

    /// <summary>Whoever goes to sleep after a good evening wakes up better: a talk gives energy, and something fun gives luck.</summary>
    internal static void SleepWell(Farmer me, bool wasFun = false)
    {
        (bool hasTalked, bool hadFun) = Slept(me, Game1.Date.TotalDays + 1);
        me.modData[SleptKey] = string.Create(CultureInfo.InvariantCulture, $"{Game1.Date.TotalDays + 1}|{(hasTalked || !wasFun ? 1 : 0)}|{(hadFun || wasFun ? 1 : 0)}");
    }

    private static (bool HasTalked, bool HadFun) Slept(Farmer me, int day) =>
        me.modData.TryGetValue(SleptKey, out string? raw) && raw.Split('|') is { Length: 3 } parts && parts[0] == day.ToString(CultureInfo.InvariantCulture) ? (parts[1] == "1", parts[2] == "1") : (false, false);

    internal static void WakeUp(Farmer me)
    {
        (bool hasTalked, bool hadFun) = Slept(me, Game1.Date.TotalDays);
        me.modData.Remove(SleptKey);
        if (!hasTalked && !hadFun || !TogetherOptions.Current.HomeEvenings)
            return;
        var effects = new BuffEffects();
        if (hasTalked)
            effects.MaxStamina.Value = 20f;
        if (hadFun)
            effects.LuckLevel.Value = 1f;
        me.applyBuff(new Buff(id: RestedId, source: "ValleyBuddies", displaySource: I18n.Get("pillow.rested.source"), duration: Buff.ENDLESS, iconTexture: Game1.buffsIcons, iconSheetIndex: hasTalked ? 16 : 4,
            effects: effects, displayName: I18n.Get("pillow.rested.name")));
        if (hasTalked)
            me.Stamina = Math.Min(me.MaxStamina, me.Stamina + 20f);
    }
}
