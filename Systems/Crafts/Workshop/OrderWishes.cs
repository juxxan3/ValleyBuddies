using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The colors a neighbour can ask for. The last two are not a color: a lot of them, or hardly any.</summary>
internal enum OrderTone { Any, Red, Orange, Yellow, Green, Blue, Purple, Pink, Brown, Black, White, Gray, Many, Few }

/// <summary>What people call each color: the dyes are mixed by hand, so they are never exactly the one of a list.</summary>
internal static class OrderTones
{
    internal const int Count = (int)OrderTone.Few + 1;

    private static readonly Color[] Crayons =
    {
        new(150, 120, 96), new(214, 60, 58), new(236, 130, 52), new(240, 190, 52), new(92, 166, 74), new(66, 116, 196), new(140, 90, 188), new(236, 126, 170),
        new(146, 94, 58), new(48, 44, 62), new(214, 206, 192), new(140, 142, 152), new(236, 130, 52), new(104, 140, 158),
    };

    /// <summary>The crayon that color is drawn with. A lot of colors are one after another.</summary>
    internal static Color Crayon(OrderTone tone, int step = 0)
        => tone == OrderTone.Many ? Crayons[1 + (step % 7 + 7) % 7] : Crayons[(int)tone];

    internal static string NameOf(OrderTone tone) => I18n.Get("order.tone." + tone.ToString().ToLowerInvariant());

    /// <summary>What somebody would answer if they were asked for the color of this.</summary>
    internal static OrderTone Of(Color color)
    {
        int most = Math.Max(color.R, Math.Max(color.G, color.B)), least = Math.Min(color.R, Math.Min(color.G, color.B)), span = most - least;
        float light = most / 255f, full = most == 0 ? 0f : span / (float)most;
        if (light < 0.30f)
            return OrderTone.Black;
        float hue = 0f;
        if (span > 0)
        {
            hue = most == color.R ? (color.G - color.B) / (float)span : most == color.G ? 2f + (color.B - color.R) / (float)span : 4f + (color.R - color.G) / (float)span;
            hue = (hue * 60f + 360f) % 360f;
        }
        // cream is white for anybody who has to wash it
        if (full < 0.16f || light > 0.9f && full < 0.25f && hue is > 25f and < 75f)
            return light > 0.78f ? OrderTone.White : OrderTone.Gray;
        return hue switch
        {
            < 5f or >= 345f => full < 0.45f && light > 0.7f ? OrderTone.Pink : OrderTone.Red,
            < 15f => full < 0.45f && light > 0.8f ? OrderTone.Pink : light < 0.6f && full < 0.7f ? OrderTone.Brown : OrderTone.Red,
            < 39f => light < 0.66f || full < 0.5f && light < 0.9f || full < 0.3f ? OrderTone.Brown : OrderTone.Orange,
            < 68f => light >= 0.5f ? OrderTone.Yellow : hue < 52f ? OrderTone.Brown : OrderTone.Green,
            < 165f => OrderTone.Green,
            < 255f => OrderTone.Blue,
            < 295f => OrderTone.Purple,
            _ => light < 0.6f ? OrderTone.Purple : OrderTone.Pink,
        };
    }
}

/// <summary>Something one neighbour in particular wants made: what for is told in the texts (<c>order.{Key}.ask</c>, <c>.thanks</c> and <c>.later</c>).</summary>
/// <param name="Cuts">The cuts that will do, the one they draw first. Empty when any of them will.</param>
/// <param name="First">The cut they would draw, when any of them will do.</param>
/// <param name="AtHome">Those whose story would not hold if a player had married them.</param>
internal sealed record Wish(string Key, string Who, string Trade, int[] Cuts, int First, OrderTone[] Tones, string[] AtHome, bool OnlyFirstYear);

/// <summary>
/// What the neighbours dream of having made by hand. Each of these is a small story in three moments: they ask for it, they
/// thank you for it and, some days later, they tell you how it went. After those, there are plain orders for everybody.
/// </summary>
internal static class OrderWishes
{
    private static Wish[]? _all;

    /// <summary>Key, trade, cuts, colors and what it depends on. A star among the cuts is any of them; the one before it is the one they draw.</summary>
    private static readonly string[] Table =
    {
        "abigail.mine|boots|*|purple|Abigail", "abigail.spirits|hat|13|purple,black", "alex.ball|shirt|*|blue", "alex.mom|treat|0|pink",
        "caroline.tea|glass|*|green", "caroline.walk|pants|7,2|blue", "clint.ring|ring|2*|blue|Emily", "clint.sparks|boots|3*|brown,black",
        "demetrius.wind|kite|2*|orange", "demetrius.lab|rug|*|red,orange", "dwarf.sun|hat|*|yellow", "dwarf.sweet|treat|*|many",
        "elliott.reading|shirt|*|red", "elliott.cabin|glass|*|blue|Elliott", "emily.parrot|shirt|*|many", "emily.stone|ring|3*|green",
        "evelyn.garden|hat|4*|pink,white", "evelyn.oven|treat|2*|any", "george.wheels|rug|*|few", "george.lamp|hat|8,12|brown,black", "george.ring|ring|6*|pink",
        "gus.chef|hat|11|white", "gus.friday|glass|5*|orange", "haley.photo|pants|7,2,3,4|yellow", "haley.farm|boots|1*|pink|Haley",
        "harvey.plane|kite|1*|red", "harvey.needle|toy|0,10|white,brown", "jas.tea|toy|1,11|pink", "jas.sky|kite|4*|purple",
        "jodi.self|pants|2,7,3,4|blue,purple", "jodi.cake|treat|0|blue", "kent.bed|toy|3,13|brown", "kent.dawn|glass|*|green",
        "krobus.night|hat|2*|black", "krobus.friend|toy|9*|purple", "leah.cabin|rug|*|green,brown|Leah", "leah.show|shirt|*|green",
        "leo.family|kite|3*|green", "leo.night|toy|4*|yellow", "lewis.secret|pants|1,9,11,10|purple", "lewis.ring|ring|2*|red",
        "linus.winter|boots|2*|brown", "linus.stars|rug|*|blue", "marnie.meeting|pants|7,2,3,4|red", "marnie.mud|boots|1*|green",
        "maru.night|shirt|*|blue", "maru.robot|toy|11*|gray", "pam.bus|hat|8*|blue", "pam.penny|treat|4*|pink|Penny",
        "penny.class|toy|8|brown,white", "penny.skirt|pants|3,4,14|orange", "pierre.shop|shirt|*|green", "pierre.secret|treat|3*|any",
        "robin.thumb|boots|3*|orange", "robin.basement|glass|3*|purple|Sebastian", "sam.concert|shirt|*|yellow", "sam.board|boots|0|blue|Sam",
        "sandy.sand|rug|*|orange", "sandy.shade|hat|3*|pink", "sebastian.black|shirt|*|black", "sebastian.frog|toy|5|green",
        "shane.jas|toy|4*|yellow|Shane", "shane.cap|hat|7*|blue|Shane", "vincent.bug|toy|5,9|green", "vincent.flag|kite|7*|red|year1", "vincent.candy|treat|*|many",
        "willy.boots|boots|1|yellow", "willy.window|glass|*|blue", "wizard.tower|rug|*|purple", "wizard.tribute|treat|4*|green",
    };

    internal static IReadOnlyList<Wish> All => _all ??= Array.ConvertAll(Table, Read);

    private static Wish Read(string line)
    {
        string[] parts = line.Split('|');
        string who = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(parts[0][..parts[0].IndexOf('.')]);
        bool isAny = parts[2].EndsWith('*');
        int[] cuts = Array.ConvertAll(parts[2].TrimEnd('*').Split(',', StringSplitOptions.RemoveEmptyEntries), static cut => int.Parse(cut, CultureInfo.InvariantCulture));
        string[] on = parts.Length > 4 ? parts[4].Split(',') : Array.Empty<string>();
        return new Wish(parts[0], who, parts[1], isAny ? Array.Empty<int>() : cuts, cuts.Length > 0 ? cuts[0] : -1, TonesOf(parts[3]), Array.FindAll(on, static who => who != "year1"), Array.IndexOf(on, "year1") >= 0);
    }

    internal static OrderTone[] TonesOf(string text)
    {
        var tones = new List<OrderTone>();
        foreach (string word in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Enum.TryParse(word, ignoreCase: true, out OrderTone tone) && tone != OrderTone.Any)
                tones.Add(tone);
        }
        return tones.ToArray();
    }

    /// <summary>What a neighbour gives of their own when they have been made something: it is what they have, or what they do.</summary>
    internal static readonly Dictionary<string, (string Id, int Count)> Gifts = new(StringComparer.Ordinal)
    {
        ["Abigail"] = ("(O)66", 2), ["Alex"] = ("(O)201", 1), ["Caroline"] = ("(O)614", 2), ["Clint"] = ("(O)335", 5), ["Demetrius"] = ("(O)207", 1), ["Dwarf"] = ("(O)287", 5),
        ["Elliott"] = ("(O)732", 1), ["Emily"] = ("(O)428", 2), ["Evelyn"] = ("(O)223", 3), ["George"] = ("(O)20", 3), ["Gus"] = ("(O)729", 1), ["Haley"] = ("(O)421", 3),
        ["Harvey"] = ("(O)395", 5), ["Jas"] = ("(O)604", 1), ["Jodi"] = ("(O)211", 1), ["Kent"] = ("(O)607", 1), ["Krobus"] = ("(O)308", 2), ["Leah"] = ("(O)426", 1),
        ["Leo"] = ("(O)834", 1), ["Lewis"] = ("(O)235", 1), ["Linus"] = ("(O)234", 1), ["Marnie"] = ("(O)186", 2), ["Maru"] = ("(O)338", 5), ["Pam"] = ("(O)346", 2),
        ["Penny"] = ("(O)376", 1), ["Pierre"] = ("(O)202", 1), ["Robin"] = ("(O)709", 20), ["Sam"] = ("(O)206", 2), ["Sandy"] = ("(O)90", 1), ["Sebastian"] = ("(O)84", 2),
        ["Shane"] = ("(O)215", 2), ["Vincent"] = ("(O)612", 1), ["Willy"] = ("(O)774", 20), ["Wizard"] = ("(O)769", 5),
    };

    /// <summary>What anybody can order, and what children and the people of the underground can.</summary>
    internal static readonly string[]
        Everything = { "shirt", "pants", "hat", "boots", "rug", "ring", "treat", "toy", "kite", "glass" },
        ForChildren = { "toy", "kite", "treat" },
        ForTheDeep = { "hat", "treat", "toy" };

    /// <summary>The colors each thing is ordered in when nobody has a reason of their own.</summary>
    internal static OrderTone[] ColorsFor(string trade) => trade switch
    {
        "treat" => new[] { OrderTone.Pink, OrderTone.Red, OrderTone.Green, OrderTone.Yellow, OrderTone.Blue, OrderTone.Purple, OrderTone.Orange, OrderTone.White },
        "glass" => new[] { OrderTone.Red, OrderTone.Orange, OrderTone.Yellow, OrderTone.Green, OrderTone.Blue, OrderTone.Purple, OrderTone.Pink },
        "kite" => new[] { OrderTone.Red, OrderTone.Orange, OrderTone.Yellow, OrderTone.Green, OrderTone.Blue, OrderTone.Purple, OrderTone.Pink, OrderTone.White },
        _ => new[] { OrderTone.Red, OrderTone.Orange, OrderTone.Yellow, OrderTone.Green, OrderTone.Blue, OrderTone.Purple, OrderTone.Pink, OrderTone.Brown, OrderTone.Black, OrderTone.White, OrderTone.Gray },
    };
}
