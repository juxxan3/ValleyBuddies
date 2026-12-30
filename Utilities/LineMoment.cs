using System;
using System.Collections.Generic;
using StardewValley;
using StardewValley.Locations;

namespace ValleyBuddies.Utilities;

/// <summary>
/// v13.0.0 Some lines are only true for a while: nobody says that the sun is lovely when it rains, that they have to go home when
/// they are already there, or that it has been a long day at ten in the morning.
/// </summary>
internal static class LineMoment
{
    /// <summary>
    /// When each of these lines can be said. "am" and "pm" are before and after noon, "early" is while there is still time to do
    /// something else today, "late" is when the day is nearly over, "day" is with the sun up, "dusk" is while it gets dark, "dry" is
    /// without rain or snow, "rained" is the day after the rain, "out" is outdoors, "away" is far from the house of whoever speaks, and "nobar" is not in the Saloon.
    /// </summary>
    private static readonly Dictionary<string, string> Lines = new(StringComparer.Ordinal)
    {
        // at home
        ["spouse.home.relax.v1"] = "late",
        ["spouse.voice.home.abigail.v1"] = "early",
        ["spouse.voice.home.alex.v1"] = "pm",
        ["spouse.voice.home.alex.v3"] = "am",
        ["spouse.voice.home.elliott.v1"] = "pm",
        ["spouse.voice.home.elliott.v2"] = "pm day dry",
        ["spouse.voice.home.emily.v2"] = "dry",
        ["spouse.voice.home.emily.v3"] = "day dry",
        ["spouse.voice.home.haley.v3"] = "early dry",
        ["spouse.voice.home.harvey.v2"] = "pm",
        ["spouse.voice.home.harvey.v4"] = "early",
        ["spouse.voice.home.maru.v1"] = "pm",
        ["spouse.voice.home.maru.v2"] = "early dry",
        ["spouse.voice.home.maru.v3"] = "pm early",
        ["spouse.voice.home.penny.v2"] = "pm dry",
        ["spouse.voice.home.sebastian.v1"] = "pm",
        ["spouse.voice.home.sebastian.v2"] = "early dry",
        ["spouse.voice.home.sebastian.v4"] = "early",
        ["spouse.voice.home.krobus.v2"] = "pm",
        ["spouse.voice.home.krobus.v3"] = "day dry",
        ["spouse.voice.home.sophia.v1"] = "pm early",
        ["spouse.voice.home.claire.v2"] = "pm early",
        ["spouse.voice.home.lance.v2"] = "early dry",
        ["spouse.voice.home.olivia.v1"] = "day dry",
        ["spouse.voice.home.olivia.v2"] = "early",
        ["spouse.voice.home.victor.v2"] = "early",
        ["spouse.voice.home.wizard.v1"] = "early",
        ["spouse.voice.season.spring.v1"] = "day dry",
        ["spouse.voice.season.spring.v3"] = "dry",
        ["spouse.voice.season.summer.v1"] = "day dry",
        ["spouse.voice.season.summer.v3"] = "dry",
        ["spouse.voice.season.summer.v4"] = "day dry",
        ["spouse.voice.season.fall.v1"] = "day",
        ["spouse.voice.season.winter.v1"] = "early",
        ["spouse.voice.season.winter.v3"] = "early",
        ["spouse.voice.roommate.home.v2"] = "am",
        ["spouse.voice.roommate.home.v6"] = "pm",
        ["spouse.voice.roommate.home.v7"] = "early",
        ["spouse.voice.roommate.home.v8"] = "late",
        ["spouse.room.elliott.v1"] = "pm",
        ["spouse.room.leah.v2"] = "pm dry",
        ["spouse.room.claire.v2"] = "pm",
        ["spouse.fun.quirk.sebastian"] = "day dry",
        ["spouse.fun.quirk.haley"] = "day dry",
        ["spouse.fun.quirk.harvey"] = "late",
        ["spouse.fun.quirk.arch.poetic"] = "day dry",

        // on a walk
        ["season.spring.cozy.v1"] = "day",
        ["season.summer.adventurous.v1"] = "day",
        ["season.summer.poetic.v1"] = "day",
        ["season.summer.poetic.v2"] = "day",
        ["season.summer.shy.v1"] = "day",
        ["season.summer.shy.v2"] = "day",
        ["season.summer.technical.v1"] = "day",
        ["season.fall.shy.v2"] = "late",
        ["season.winter.poetic.v2"] = "day",
        ["season.tropical.adventurous.v1"] = "day",
        ["season.tropical.poetic.v2"] = "day",
        ["season.tropical.shy.v1"] = "day",
        ["season.tropical.chill.v1"] = "day",
        ["season.desert.poetic.v1"] = "day",
        ["season.desert.cozy.v2"] = "day",
        ["season.desert.shy.v2"] = "day",

        // after a whole day together
        ["hangout.bonding.tier3"] = "late",
        ["bubble.leave_farewell"] = "early",
        ["night.warning.late.v2"] = "out dry",
        ["night.warning.late.v3"] = "out",

        // about the farm, when they come to visit
        ["farm.comment.elliott.v1"] = "day dry",
        ["farm.comment.elliott.v3"] = "day",
        ["farm.comment.female.v3"] = "day dry",
        ["farm.comment.general.v1"] = "day",
        ["farm.comment.general.v4"] = "early dry",
        ["farm.comment.general.v10"] = "early",
        ["farm.comment.haley.v1"] = "day dry",
        ["farm.comment.harvey.v2"] = "day dry",
        ["farm.comment.maru.v1"] = "day",
        ["farm.comment.sebastian.v3"] = "dry",
        ["farm.comment.victor.v3"] = "day",

        // what they do in each season when they are outside
        ["seasonal.spring.action1"] = "dry",
        ["seasonal.spring.action2"] = "dry",
        ["seasonal.spring.action3"] = "day dry",
        ["seasonal.spring.action5"] = "dry",
        ["seasonal.summer.action1"] = "dry",
        ["seasonal.summer.action2"] = "day dry",
        ["seasonal.summer.action3"] = "dry",
        ["seasonal.summer.action4"] = "day dry",
        ["seasonal.summer.action5"] = "night dry",
        ["seasonal.fall.action1"] = "dry",
        ["seasonal.fall.action3"] = "dry",
        ["seasonal.winter.action3"] = "snow"
    };

    private static readonly HashSet<string> Said = new(StringComparer.Ordinal);
    private static int _day = -1;

    /// <summary>Whether a line of the i18n folder can be said now, here and by this person.</summary>
    internal static bool Fits(string key, NPC? who = null, GameLocation? place = null) =>
        !Lines.TryGetValue(key, out string? when) || IsNow(when, who, place);

    /// <summary>True the first time that somebody asks for the same thing on a day.</summary>
    internal static bool IsNewToday(string who, string what)
    {
        TurnPage();
        return Said.Add(who + "|" + what);
    }

    internal static bool WasSaidToday(string who, string what)
    {
        TurnPage();
        return Said.Contains(who + "|" + what);
    }

    private static void TurnPage()
    {
        if (_day == Game1.Date.TotalDays)
            return;
        _day = Game1.Date.TotalDays;
        Said.Clear();
    }

    internal static bool IsNow(string when, NPC? who = null, GameLocation? place = null)
    {
        place ??= who?.currentLocation ?? Game1.currentLocation;
        if (when.Length == 0 || place == null)
            return true;
        int time = Game1.timeOfDay;
        foreach (string word in when.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            bool isTrue = word switch
            {
                "am" => time < 1200,
                "pm" => time >= 1200,
                "early" => time < 1800,
                "late" => time >= 1700,
                "day" => time < Game1.getStartingToGetDarkTime(place),
                "dusk" => time <= 2000,
                "night" => Game1.isDarkOut(place),
                "dry" => !IsWet(place),
                "wet" => IsWet(place),
                "snow" => place.IsSnowingHere(),
                "rained" => DevicePieces.RainedYesterday,
                "out" => place.IsOutdoors,
                "home" => who != null && IsAtHome(who, place),
                "away" => who == null || !IsAtHome(who, place),
                "nobar" => place.Name != "Saloon",
                "town" => place.Name == "Town",
                _ => true
            };
            if (!isTrue)
                return false;
        }
        return true;
    }

    private static bool IsWet(GameLocation place) => place.IsRainingHere() || place.IsSnowingHere();

    /// <summary>In the house where they live, in the one that their room opens to, or on the farm when they are part of it.</summary>
    internal static bool IsAtHome(NPC who, GameLocation place)
    {
        string home = who.DefaultMap ?? string.Empty;
        if (place is FarmHouse || place is Farm && who.getSpouse() != null)
            return true;
        if (home.Length == 0 || place.IsOutdoors)
            return false;
        if (place.NameOrUniqueName == home || place.Name.StartsWith(home, StringComparison.Ordinal))
            return true;
        foreach (Warp door in place.warps)
        {
            if (door.TargetName == home)
                return true;
        }
        return false;
    }
}
