using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewModdingAPI;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>The days of the real calendar that she never lets go by.</summary>
internal enum Feast
{
    None,

    // these have a party of their own
    Birthday, NewYear, Christmas, Valentine, Flowers,

    // and on these she only does something small
    Halloween, Candle, Easter, Valley, Friends, Animals, Fools, Mother, Father
}

/// <summary>Something that the player has written on her calendar.</summary>
public sealed class MarkedDay
{
    public int Month { get; set; }
    public int Day { get; set; }

    /// <summary>A heart, a star or a candle.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

/// <summary>What she has been told about whoever plays here, on all the farms of this computer. It never leaves it.</summary>
public sealed class DatesBook
{
    public int BirthMonth { get; set; }
    public int BirthDay { get; set; }

    /// <summary>She asks only once.</summary>
    public bool WasAsked { get; set; }
    public List<MarkedDay> Marks { get; set; } = new();

    /// <summary>The days that somebody would rather not hear about.</summary>
    public List<string> Hidden { get; set; } = new();

    /// <summary>One wish for each year.</summary>
    public Dictionary<int, string> Wishes { get; set; } = new();
}

/// <summary>What day it is on the other side of the screen, and what there is to celebrate. All of it comes from the clock of the computer.</summary>
internal static class RealDays
{
    private const string Key = "cloud-dates";
    private static readonly DateTime ValleyBorn = new(2016, 2, 26);

    private static IModHelper? _helper;
    private static DatesBook? _book;

    /// <summary>For the tests: how far the clock is from the real one.</summary>
    private static TimeSpan _ahead;

    internal static DateTime Now => DateTime.Now + _ahead;

    internal static void Initialize(IModHelper helper) => _helper = helper;

    /// <summary>Whether somebody has moved the clock with an order, only to see what happens.</summary>
    internal static bool IsMoved { get; private set; }

    /// <summary>Another date to try things with, or nothing to go back to the real one.</summary>
    internal static void SetClock(DateTime? when) => (_ahead, IsMoved) = (when is { } at ? at - DateTime.Now : TimeSpan.Zero, when != null);

    internal static DatesBook Book
    {
        get
        {
            if (_book != null)
                return _book;
            try
            {
                _book = _helper?.Data.ReadGlobalData<DatesBook>(Key);
            }
            catch (Exception ex)
            {
                Quiet.Note(ex);
            }
            _book ??= new DatesBook();
            _book.Marks ??= new();
            _book.Hidden ??= new();
            _book.Wishes ??= new();
            _book.Marks.RemoveAll(static mark => mark == null || mark.Month is < 1 or > 12 || mark.Day is < 1 or > 31);
            return _book;
        }
    }

    internal static void Save() => _helper?.Data.WriteGlobalData(Key, Book);

    internal static void Forget() => _book = null;

    // ------------------------------------------------------------------ when each thing is
    /// <summary>The last minutes of the year and the first ones: nobody asks anything then.</summary>
    internal static bool IsMidnightNear => Now is { Month: 12, Day: 31, Hour: 23, Minute: >= 40 } or { Month: 1, Day: 1, Hour: 0, Minute: < 10 };

    internal static bool HasBirthday => Book.BirthMonth is >= 1 and <= 12 && Book.BirthDay >= 1;

    /// <summary>Whoever was born on the last day of a long February has their party on the last day of a short one.</summary>
    internal static DateTime On(int year, int month, int day) => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));

    internal static bool HasParty(Feast feast) => feast is Feast.Birthday or Feast.NewYear or Feast.Christmas or Feast.Valentine or Feast.Flowers;

    /// <summary>The day it is on in a year, or nothing if nobody has said it.</summary>
    internal static DateTime? DateOf(Feast feast, int year) => feast switch
    {
        Feast.Birthday => HasBirthday ? On(year, Book.BirthMonth, Book.BirthDay) : null,
        Feast.NewYear => new DateTime(year, 12, 31),
        Feast.Christmas => new DateTime(year, 12, 25),
        Feast.Valentine => new DateTime(year, 2, 14),
        Feast.Flowers => new DateTime(year, 9, 21),
        Feast.Halloween => new DateTime(year, 10, 31),
        Feast.Candle => new DateTime(year, 11, 2),
        Feast.Easter => Easter(year),
        Feast.Valley => new DateTime(year, ValleyBorn.Month, ValleyBorn.Day),
        Feast.Friends => new DateTime(year, 7, 30),
        Feast.Animals => new DateTime(year, 10, 4),
        Feast.Fools => I18n.GetActiveLanguageCode() == "es" ? new DateTime(year, 12, 28) : new DateTime(year, 4, 1),
        Feast.Mother => MotherIn(year),
        Feast.Father => FatherIn(year),
        _ => null
    };

    internal static int ValleyYears => Now.Year - ValleyBorn.Year;

    private static readonly Feast[] All = Enum.GetValues<Feast>().Where(static feast => feast != Feast.None).ToArray();

    internal static bool IsHidden(Feast feast) => Book.Hidden.Contains(feast.ToString());

    /// <summary>What there is on a day, the most important first.</summary>
    internal static IEnumerable<Feast> OnDay(DateTime day) => All.Where(feast => DateOf(feast, day.Year) == day.Date || feast == Feast.Christmas && (day.Month, day.Day) == (12, 24));

    internal static MarkedDay? MarkOn(DateTime day) => Book.Marks.FirstOrDefault(mark => On(day.Year, mark.Month, mark.Day) == day.Date);

    /// <summary>What she celebrates today. A party waits a few days for whoever could not come.</summary>
    /// <param name="year">The year whose party it is.</param>
    /// <param name="isLate">Whether the day itself has already gone by.</param>
    internal static Feast Today(out int year, out bool isLate)
    {
        DateTime today = Now.Date;
        (year, isLate) = (today.Year, false);
        foreach (Feast feast in OnDay(today))
        {
            if (IsHidden(feast))
                continue;
            if (feast == Feast.NewYear)
                year++;
            return feast;
        }
        isLate = true;
        for (int days = 1; days <= 3; days++)
        {
            DateTime before = today.AddDays(-days);
            foreach (Feast feast in OnDay(before))
            {
                if (IsHidden(feast) || feast is not (Feast.Birthday or Feast.NewYear) && !(feast == Feast.Christmas && days == 1))
                    continue;
                year = feast == Feast.NewYear ? before.Year + 1 : before.Year;
                return feast;
            }
        }
        isLate = false;
        return Feast.None;
    }

    // ------------------------------------------------------------------ the days that move
    /// <summary>The first Sunday after the first full moon of spring, as it has been counted since 1583.</summary>
    internal static DateTime Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451, n = h + l - 7 * m + 114;
        return new DateTime(year, n / 31, n % 31 + 1);
    }

    /// <param name="which">The first, the second... or the last one, if it is zero.</param>
    private static DateTime Sunday(int year, int month, int which)
    {
        if (which == 0)
        {
            var last = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            return last.AddDays(-(int)last.DayOfWeek);
        }
        var first = new DateTime(year, month, 1);
        return first.AddDays((7 - (int)first.DayOfWeek) % 7 + (which - 1) * 7);
    }

    private static DateTime MotherIn(int year)
    {
        switch (Land)
        {
            case "MX" or "GT" or "SV":
                return new DateTime(year, 5, 10);
            case "NI":
                return new DateTime(year, 5, 30);
            case "CR":
                return new DateTime(year, 8, 15);
            case "PA":
                return new DateTime(year, 12, 8);
            case "BO":
                return new DateTime(year, 5, 27);
            case "PY":
                return new DateTime(year, 5, 15);
            case "AR":
                return Sunday(year, 10, 3);
            case "ES" or "PT":
                return Sunday(year, 5, 1);
            case "GB" or "IE":
                return Easter(year).AddDays(-21);
            case "DO":
                return Sunday(year, 5, 0);
            case "FR":
                // it lets the feast of that Sunday go first
                DateTime last = Sunday(year, 5, 0);
                return last == Easter(year).AddDays(49) ? last.AddDays(7) : last;
            default:
                return Sunday(year, 5, 2);
        }
    }

    private static DateTime FatherIn(int year) => Land switch
    {
        "GT" or "SV" => new DateTime(year, 6, 17),
        "NI" => new DateTime(year, 6, 23),
        "ES" or "PT" or "IT" or "BO" or "HN" => new DateTime(year, 3, 19),
        "UY" => Sunday(year, 7, 2),
        "BR" => Sunday(year, 8, 2),
        "DO" => Sunday(year, 7, 0),
        "DE" => Easter(year).AddDays(39),
        _ => Sunday(year, 6, 3)
    };

    /// <summary>
    /// The country that somebody chose when they set up their computer. Many leave the one that it came with, the United States:
    /// where the hour is not one of theirs, the hour is believed.
    /// </summary>
    private static string Land
    {
        get
        {
            string land;
            try
            {
                land = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            }
            catch (ArgumentException)
            {
                land = "US";
            }
            if (land != "US")
                return land;
            return TimeZoneInfo.Local.Id switch
            {
                "Central America Standard Time" or "America/Guatemala" => "GT",
                "America/El_Salvador" => "SV",
                "America/Managua" => "NI",
                "America/Costa_Rica" => "CR",
                "America/Tegucigalpa" => "HN",
                "America/Panama" => "PA",
                "Central Standard Time (Mexico)" or "Mountain Standard Time (Mexico)" or "Pacific Standard Time (Mexico)" or "America/Mexico_City" => "MX",
                "Argentina Standard Time" or "America/Argentina/Buenos_Aires" or "America/Buenos_Aires" => "AR",
                "Montevideo Standard Time" or "America/Montevideo" => "UY",
                "Paraguay Standard Time" or "America/Asuncion" => "PY",
                "E. South America Standard Time" or "America/Sao_Paulo" => "BR",
                "America/La_Paz" => "BO",
                "America/Santo_Domingo" => "DO",
                "GMT Standard Time" or "Europe/London" => "GB",
                "Europe/Dublin" => "IE",
                "Europe/Madrid" => "ES",
                "Europe/Lisbon" => "PT",
                "Europe/Rome" => "IT",
                "Europe/Paris" => "FR",
                "Europe/Berlin" => "DE",
                _ => land
            };
        }
    }

    // ------------------------------------------------------------------ how a day is written
    internal static CultureInfo Culture
    {
        get
        {
            string code = I18n.GetActiveLanguageCode();
            try
            {
                return CultureInfo.GetCultureInfo(code is { Length: > 1 } and not "default" ? code : "en");
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }

    /// <summary>The month and the day, as people say it in the language of the game.</summary>
    internal static string Written(int month, int day) => On(2024, month, day).ToString("M", Culture);

    internal static string Hour(DateTime when) => when.ToString("t", Culture);
}
