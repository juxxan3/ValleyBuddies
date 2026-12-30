using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;
using StardewValley.TokenizableStrings;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>
/// What a grown child has to sell. What they have really put aside for the shop always goes first; these lists say what else somebody
/// with their work can have in this season, for the scenes that need more things than there are.
/// </summary>
internal static class Goods
{
    /// <summary>What each kind of animal gives.</summary>
    private static readonly (string Kind, string[] Gives)[] Animals =
    {
        ("White Chicken", new[] { "176", "174" }), ("Chicken", new[] { "180", "182" }), ("Duck", new[] { "442", "444" }), ("Rabbit", new[] { "440", "446" }),
        ("Cow", new[] { "184", "186" }), ("Goat", new[] { "436", "438" }), ("Sheep", new[] { "440" }), ("Pig", new[] { "430" })
    };

    /// <summary>What can be made at home with some of those things.</summary>
    private static readonly (string[] From, string[] Made)[] Kitchen =
    {
        (new[] { "176", "174", "180", "182" }, new[] { "306", "194", "195", "211", "223" }), (new[] { "442" }, new[] { "307" }),
        (new[] { "184", "186" }, new[] { "424", "232", "233" }), (new[] { "436", "438" }, new[] { "426" }), (new[] { "440" }, new[] { "428" }), (new[] { "430" }, new[] { "432" })
    };

    /// <summary>Whoever has no animals yet sells what they help to make at the ranch of Marnie.</summary>
    private static readonly string[] FromMarnie = { "176", "184", "174", "186", "306", "424", "194", "195" };

    /// <summary>What grows by the roads, to fill the boards while there are few animals.</summary>
    private static readonly Dictionary<Season, string[]> Wild = new()
    {
        [Season.Spring] = new[] { "18", "20", "22", "16" },
        [Season.Summer] = new[] { "396", "398", "402" },
        [Season.Fall] = new[] { "404", "406", "408", "410" },
        [Season.Winter] = new[] { "414", "416", "412", "418" }
    };
    private static readonly Dictionary<Season, string[]> Farm = new()
    {
        [Season.Spring] = new[] { "24", "190", "192", "188", "400", "591", "248", "250", "340", "344" },
        [Season.Summer] = new[] { "254", "258", "260", "270", "256", "376", "264", "421", "344", "303" },
        [Season.Fall] = new[] { "276", "282", "272", "278", "300", "280", "595", "398", "284", "344" },
        [Season.Winter] = new[] { "414", "416", "412", "418", "340", "344", "342", "395", "216", "281" }
    };
    private static readonly Dictionary<Season, string[]> Sea = new()
    {
        [Season.Spring] = new[] { "145", "137", "131", "147", "142", "372", "718", "447", "812", "152" },
        [Season.Summer] = new[] { "150", "130", "146", "138", "155", "720", "372", "718", "128", "812" },
        [Season.Fall] = new[] { "139", "154", "129", "136", "148", "701", "719", "718", "447", "812" },
        [Season.Winter] = new[] { "151", "705", "707", "141", "146", "154", "723", "718", "447", "812" }
    };

    /// <summary>What the sea leaves on the beach all the year round.</summary>
    private static readonly string[] Shells = { "372", "718", "719", "723", "393", "392" };

    /// <summary>The same ones the whole day: first what there is in the shop.</summary>
    internal static List<Item> Of(GrownChildProfile child, int many)
    {
        List<Item> goods = Storefront.ShopStore.All(child).GroupBy(static each => each.Item.ItemId).Select(static group => group.First().Item.getOne()).Take(many).ToList();
        HashSet<string> had = goods.Select(static each => each.ItemId).ToHashSet(StringComparer.Ordinal);
        goods.AddRange(Usual(child, many).Where(id => !had.Contains(id)).Take(many - goods.Count).Select(static id => ItemRegistry.Create("(O)" + id)).ToList());
        return goods;
    }

    /// <summary>What can be picked up on the way to the shop.</summary>
    internal static List<string> FromTheRoad(GrownChildProfile child)
    {
        Random dice = Utility.CreateDaySaveRandom(child.SlotIndex * 31 + 5, 59);
        return (child.IsFisher ? Shells : Wild[Game1.season]).Where(static id => ItemRegistry.Exists("(O)" + id)).OrderBy(_ => dice.Next()).ToList();
    }

    internal static List<string> Usual(GrownChildProfile child, int many)
    {
        Random dice = Utility.CreateDaySaveRandom(child.SlotIndex * 31 + 7, 53);
        IEnumerable<string> ids = child.IsFisher ? Sea[Game1.season] : child.IsRancher ? OfTheirAnimals(child) : Farm[Game1.season];
        List<string> some = ids.Where(static id => ItemRegistry.Exists("(O)" + id)).OrderBy(_ => dice.Next()).Take(many).ToList();
        if (child.IsRancher && some.Count < many)
            some.AddRange(Wild[Game1.season].Where(static id => ItemRegistry.Exists("(O)" + id)).OrderBy(_ => dice.Next()).Take(many - some.Count));
        return some;
    }

    private static List<string> OfTheirAnimals(GrownChildProfile child)
    {
        var ids = new List<string>();
        foreach ((FarmAnimal animal, _) in GrownChildRanchService.GetOwnedAnimals(child))
        {
            string kind = animal.type.Value ?? string.Empty;
            foreach ((string name, string[] gives) in Animals)
            {
                if (!kind.Contains(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                ids.AddRange(gives);
                break;
            }
        }
        if (ids.Count == 0)
            ids.AddRange(FromMarnie);
        ids.AddRange(Kitchen.Where(each => each.From.Any(ids.Contains)).SelectMany(static each => each.Made).ToArray());
        return ids.Distinct().ToList();
    }

    /// <summary>The first thing they make with the name of the player on the label.</summary>
    internal static Item Named(GrownChildProfile child, Farmer me)
    {
        string kind = child.IsFisher ? "fisher" : child.IsRancher ? "rancher" : "farmer";
        Item thing = ItemRegistry.Create(kind switch { "fisher" => "(O)812", "rancher" => "(O)424", _ => "(O)344" }, 5, 4);
        // it is written again every time that somebody reads it, so each player sees it in their own language
        string name = me.Name.Replace('[', ' ').Replace(']', ' ').Trim();
        if (thing is StardewValley.Object made)
            made.displayNameFormat = $"[LocalizedText {Crafts.CraftCooking.StringsName.Replace('/', '\\')}:Label_{kind} [EscapedText {name}]]";
        return thing;
    }
}
