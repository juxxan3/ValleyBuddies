using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>Something that whoever shares the life of the child has found for the shop: what it is, how many, and where.</summary>
internal sealed record Treasure(string Id, int Many, string Where)
{
    internal string Line() => string.Join('*', Id, ShopBook.Number(Many), Where);

    internal static Treasure? Read(string text)
    {
        string[] part = text.Split('*');
        return part.Length == 3 && part[0].Length > 0 ? new Treasure(part[0], ShopBook.Whole(part[1]), part[2]) : null;
    }
}

/// <summary>v13.2.0 Where each one looks for things that can be sold, and what there is in each place in every season.</summary>
internal static class ShopFind
{
    private const string Beach = "beach", Woods = "forest", Hills = "mountain", Mine = "mine";

    private static readonly Dictionary<string, string> Likes = new(StringComparer.Ordinal)
    {
        ["Elliott"] = Beach, ["Haley"] = Beach, ["Alex"] = Beach, ["Leah"] = Woods, ["Penny"] = Woods, ["Shane"] = Woods, ["Harvey"] = Woods, ["Sam"] = Woods,
        ["Sebastian"] = Hills, ["Maru"] = Hills, ["Abigail"] = Mine, ["Emily"] = Mine
    };
    private static readonly string[] Others = { Woods, Beach, Hills };

    private static Item? _shown;
    private static string _shownId = string.Empty;

    /// <summary>The same person always goes to the same kind of place, also the neighbours that other mods bring.</summary>
    private static string PlaceFor(string who) => Likes.TryGetValue(who, out string? where) ? where : Others[who.Sum(static letter => letter) % Others.Length];

    private static string[] ThingsOf(string where) => (where, Game1.season) switch
    {
        (Beach, Season.Summer) => new[] { "372", "718", "719", "723", "393", "397", "394" },
        (Beach, _) => new[] { "372", "718", "719", "723", "393", "392", "397" },
        (Mine, _) => new[] { "80", "86", "66", "68", "62", "84", "82", "78", "420", "422" },
        (Hills, Season.Spring) => new[] { "20", "16", "257", "18" },
        (Hills, Season.Summer) => new[] { "396", "420", "398" },
        (Hills, Season.Fall) => new[] { "406", "408", "422", "281" },
        (Hills, _) => new[] { "414", "416", "412", "418" },
        (_, Season.Spring) => new[] { "16", "18", "20", "22", "257", "399" },
        (_, Season.Summer) => new[] { "259", "402", "398", "396", "420" },
        (_, Season.Fall) => new[] { "404", "408", "410", "281", "406" },
        _ => new[] { "414", "418", "283", "412", "416" }
    };

    internal static Treasure? For(GrownChildProfile child, Random dice)
    {
        string where = PlaceFor(child.PartnerNpcId);
        string[] things = ThingsOf(where);
        string id = things[dice.Next(things.Length)];
        if (ItemRegistry.Create("(O)" + id, 1, 0, allowNull: true) is not StardewValley.Object one || !ShopStore.CanSell(one))
            return null;
        return new Treasure(id, one.Price >= 150 ? 1 + dice.Next(2) : 2 + dice.Next(3), where);
    }

    /// <summary>The map where they can be met while they look for it.</summary>
    internal static string MapOf(string where) => where switch { Beach => "Beach", Woods => "Forest", _ => "Mountain" };

    internal static Point[] SpotsOf(string where) => where switch
    {
        Beach => new[] { new Point(38, 22), new Point(27, 18), new Point(47, 20) },
        Woods => new[] { new Point(70, 50), new Point(62, 44), new Point(76, 40) },
        Mine => new[] { new Point(54, 8), new Point(48, 10), new Point(58, 9) },
        _ => new[] { new Point(48, 28), new Point(40, 22), new Point(56, 24) }
    };

    /// <summary>One of them, to be drawn and named.</summary>
    internal static Item ItemOf(Treasure found)
    {
        if (_shown == null || _shownId != found.Id)
            (_shown, _shownId) = (ItemRegistry.Create("(O)" + found.Id), found.Id);
        return _shown;
    }
}
