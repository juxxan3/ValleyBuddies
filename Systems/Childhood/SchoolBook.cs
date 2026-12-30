using System;
using System.Globalization;
using System.Linq;
using StardewValley;
using StardewValley.Characters;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>What a child of the player has done at school. It goes in the save with them.</summary>
internal sealed class SchoolBook
{
    private const string Key = "juxxan3.ValleyBuddies/schoolbook";

    /// <summary>How many times they have been in class.</summary>
    internal int Classes { get; set; }

    /// <summary>The last day of class, the last day they told something about it, and the last time something special happened there.</summary>
    internal int Last { get; set; } = -1;
    internal int Told { get; set; } = -1;
    internal int Special { get; set; } = -1;

    /// <summary>What somebody has given them to eat, and which day it was.</summary>
    internal string Lunch { get; private set; } = string.Empty;
    internal int LunchDay { get; private set; } = -1;

    internal static int Today => Game1.Date.TotalDays;

    internal bool HasLunch => LunchDay == Today && Lunch.Length > 0;

    internal void Pack(string item) => (Lunch, LunchDay) = (item.Replace('|', ' ').Replace('=', ' '), Today);

    internal static SchoolBook Of(Character child)
    {
        var book = new SchoolBook();
        if (!child.modData.TryGetValue(Key, out string? text))
            return book;
        foreach (string part in text.Split('|'))
        {
            int cut = part.IndexOf('=');
            if (cut < 1)
                continue;
            string what = part[(cut + 1)..];
            int number = Pupil.Whole(what);
            switch (part[..cut])
            {
                case "classes": book.Classes = number; break;
                case "last": book.Last = number; break;
                case "told": book.Told = number; break;
                case "special": book.Special = number; break;
                case "lunchday": book.LunchDay = number; break;
                case "lunch": book.Lunch = what; break;
            }
        }
        return book;
    }

    internal void Write(Child child) => child.modData[Key] = string.Create(CultureInfo.InvariantCulture, $"classes={Classes}|last={Last}|told={Told}|special={Special}|lunchday={LunchDay}|lunch={Lunch}");
}

/// <summary>What Penny teaches: every day of class has its own subject, and all of it is true in the valley.</summary>
internal static class SchoolLesson
{
    /// <summary>The picture of each subject, in the order of the texts.</summary>
    private static readonly string[] Pictures =
    {
        "(O)421", "(O)186", "(BC)8", "(O)340", "(O)128", "(O)24", "(O)270", "(O)613", "(O)535", "(O)418", "(O)685", "(O)334",
        "(O)709", "(O)424", "(O)221", "(O)393", "(O)430", "(O)395", "(O)770", "(O)190", "(O)681", "(O)16", "(O)96", "(O)347"
    };

    internal static int Many => Pictures.Length;

    /// <summary>The one of a day. The same for everybody; none comes back until all of them have been given.</summary>
    internal static int Of(int day)
    {
        int week = day / 7, which = (day % 7) switch { < 2 => 0, 2 => 1, _ => 2 }, turn = week * 3 + which;
        int round = turn / Many;
        int[] order = Enumerable.Range(0, Many).ToArray();
        var dice = new Random((int)(Game1.uniqueIDForThisGame % 100000) + round * 977);
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = dice.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order[turn % Many];
    }

    internal static string PictureOf(int which) => Pictures[which];

    internal static string Topic(int which) => Utilities.I18n.Get($"child.school.lesson.{which + 1}.topic");

    internal static string Fact(int which) => Utilities.I18n.Get($"child.school.lesson.{which + 1}.fact", new { item = ItemRegistry.GetData(Pictures[which])?.DisplayName ?? string.Empty });
}
