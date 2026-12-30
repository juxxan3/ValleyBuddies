using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// What she says. Every group of lines is told whole before any of them comes back, also from one day to the next, and some of
/// them know what time it is on the other side of the screen.
/// </summary>
internal static class HatWords
{
    private static readonly Dictionary<string, int> Counted = new(StringComparer.Ordinal);

    /// <summary>What has already been said since the game was opened, of what is only funny once.</summary>
    private static readonly HashSet<string> Once = new(StringComparer.Ordinal);
    private static readonly TimeSpan Break = TimeSpan.FromMinutes(10);
    private static DateTime _since, _lastSign;
    private static (Point Hand, Vector2 Spot) _was;

    /// <summary>How many mods there are in this game.</summary>
    internal static int Mods { get; set; }

    /// <summary>Notices that whoever plays is there. After ten minutes without moving anything, or with the computer asleep, the count starts again.</summary>
    internal static void Watch(Farmer me)
    {
        (Point Hand, Vector2 Spot) here = (Game1.getMousePosition(false), me.Position);
        if (here == _was)
            return;
        _was = here;
        DateTime now = DateTime.UtcNow;
        if (now < _lastSign || now - _lastSign > Break)
            _since = now;
        _lastSign = now;
    }

    internal static int CountOf(string group)
    {
        if (Counted.TryGetValue(group, out int many))
            return many;
        while (I18n.Has($"hatcloud.{group}.v{many + 1}") || I18n.Has($"hatcloud.{group}.v{many + 1}.1"))
            many++;
        return Counted[group] = many;
    }

    /// <summary>A line of the group that has not been heard for the longest time.</summary>
    internal static string Pick(HatHome home, string group) => $"hatcloud.{group}.v{Pick(home, group, CountOf(group))}";

    internal static int Pick(HatHome home, string group, int many)
    {
        if (many <= 1)
            return 1;
        if (!home.Said.TryGetValue(group, out List<int>? said))
            home.Said[group] = said = new List<int>();
        said.RemoveAll(one => one > many);
        if (said.Count >= many)
            said.RemoveRange(0, many - 1);              // everything has been told: only the last one has to wait
        int left = Game1.random.Next(many - said.Count), which = 0;
        for (int i = 1; i <= many && which == 0; i++)
        {
            if (!said.Contains(i) && left-- == 0)
                which = i;
        }
        said.Add(which);
        return which;
    }

    internal static bool IsNew(string what) => Once.Add(what);

    private static string Clock
    {
        get
        {
            try
            {
                return Feasts.RealDays.Now.ToString("t", CultureInfo.GetCultureInfo(I18n.GetActiveLanguageCode()));
            }
            catch (CultureNotFoundException)
            {
                return Feasts.RealDays.Now.ToString("H:mm", CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>Something about the world of whoever is looking at the screen, when there is something to say about it.</summary>
    internal static string? OfYourWorld(HatHome home)
    {
        DateTime now = Feasts.RealDays.Now;
        string? Say(string key, object? tokens = null) => IsNew("wall." + key + (tokens == null ? now.Date.ToString("d", CultureInfo.InvariantCulture) : string.Empty)) ? I18n.Get("hatcloud.wall." + key, tokens) : null;

        bool isJokeDay = I18n.GetActiveLanguageCode() == "es" ? (now.Month, now.Day) == (12, 28) : (now.Month, now.Day) == (4, 1);
        string? day = isJokeDay ? "joke" : (now.Month, now.Day) switch
        {
            (1, 1) => "newyear",
            (2, 14) => "valentine",
            (10, 31) => "halloween",
            (12, >= 24 and <= 26) => "holidays",
            (12, 31) => "yearend",
            _ => null
        };
        if (day != null && Say(day) is { } party)
            return party;
        int hours = (int)(_lastSign - _since).TotalHours;
        if (hours >= 2 && Once.Add("long" + hours / 2))
            return I18n.Get("hatcloud.wall.long", new { hours });
        if (now.Hour < 5 && Once.Add("late"))
            return I18n.Get("hatcloud.wall.late", new { time = Clock });
        if (now.Hour is 5 or 6 && Once.Add("early"))
            return I18n.Get("hatcloud.wall.early", new { time = Clock });
        if (now.Hour is 13 && Once.Add("lunch"))
            return I18n.Get("hatcloud.wall.lunch", new { time = Clock });
        string? week = now.DayOfWeek switch { DayOfWeek.Monday => "monday", DayOfWeek.Friday => "friday", DayOfWeek.Sunday when now.Hour >= 15 => "sunday", _ => null };
        if (week != null && Game1.random.Next(2) == 0 && Say(week) is { } named)
            return named;
        int mods = Mods, played = (int)(Game1.player.millisecondsPlayed / 3600000);
        return Game1.random.Next(6) switch
        {
            0 when mods >= 15 && Once.Add("mods") => I18n.Get("hatcloud.wall.mods", new { count = mods }),
            1 when played >= 10 && Once.Add("hours") => I18n.Get("hatcloud.wall.hours", new { hours = played }),
            2 when home.Hat.Length == 0 && Once.Add("hat") => I18n.Get("hatcloud.wall.hat"),
            _ => null
        };
    }

    /// <summary>What she says when nobody asks: something silly, something kind, or something about the other side of the screen.</summary>
    internal static string Muse(HatHome home, bool isOutside)
    {
        int roll = Game1.random.Next(100);
        if (roll < 30)
            return I18n.Get(Pick(home, "kind"));
        if (roll < 62)
            return OfYourWorld(home) ?? I18n.Get(Pick(home, "wall"));
        if (isOutside && roll > 92)
        {
            string now = Game1.timeOfDay >= 2000 ? "night" : Game1.season switch { Season.Spring => "spring", Season.Summer => "summer", Season.Fall => "fall", _ => "winter" };
            if (Once.Add("rand." + now + HatHome.Today / 7))
                return I18n.Get("hatcloud.rand." + now);
        }
        return I18n.Get(Pick(home, "rand"));
    }

    /// <summary>How long it takes to read something, without hurry.</summary>
    internal static int TimeFor(string words) => Math.Clamp(1700 + words.Length * 52, 2400, 8200);
}
