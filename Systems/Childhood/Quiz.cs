using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.GameData.Crops;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>A question of the homework. All of them are true in the game, so whoever helps learns something useful.</summary>
internal sealed record Quiz(string Question, (string Words, Item? Item)[] Answers, int Right)
{
    // what an animal or a machine gives, by the numbers of the game
    private static readonly (string Key, string Right, string[] Others)[] Facts =
    {
        ("wool", "440", new[] { "174", "184", "430" }), ("truffle", "430", new[] { "440", "184", "442" }), ("cheese", "184", new[] { "174", "440", "304" }), ("mayonnaise", "174", new[] { "184", "440", "262" }),
        ("cloth", "440", new[] { "184", "174", "430" }), ("wine", "398", new[] { "184", "262", "174" }), ("beer", "262", new[] { "304", "398", "184" }), ("honey", "340", new[] { "424", "428", "306" }),
        ("oil", "430", new[] { "440", "184", "174" }), ("juice", "24", new[] { "398", "184", "174" })
    };

    private static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };

    internal static List<Quiz> Some(int many, Random dice)
    {
        var all = new List<Quiz>();
        List<Quiz> crops = Crops(dice), facts = Facts.OrderBy(_ => dice.Next()).Select(fact => Fact(fact, dice)).Where(static quiz => quiz != null).Select(static quiz => quiz!).ToList();
        for (int i = 0; all.Count < many && i < many * 2; i++)
        {
            List<Quiz> from = i % 2 == 0 ? crops : facts;
            if (from.Count == 0)
                continue;
            all.Add(from[0]);
            from.RemoveAt(0);
        }
        return all;
    }

    /// <summary>In which season something grows, or which of these grows now.</summary>
    private static List<Quiz> Crops(Random dice)
    {
        var known = new List<(string Name, CropData Crop)>();
        foreach (var (_, crop) in Game1.cropData)
        {
            // only what everybody knows from the shop: one season, and a name that says what it is
            if (crop.Seasons is { Count: 1 } && crop.HarvestItemId != null && ItemRegistry.GetData("(O)" + crop.HarvestItemId) is { Category: StardewValley.Object.VegetableCategory or StardewValley.Object.FruitsCategory } data && int.TryParse(crop.HarvestItemId, out _) && data.DisplayName is { Length: > 2 } name && name != "Name")
                known.Add((data.DisplayName, crop));
        }
        var made = new List<Quiz>();
        foreach (var (name, crop) in known.DistinctBy(static each => each.Name).OrderBy(_ => dice.Next()).Take(6))
        {
            int right = (int)crop.Seasons[0];
            int[] options = new[] { 0, 1, 2, 3 }.Where(season => season != right).OrderBy(_ => dice.Next()).Take(2).Append(right).OrderBy(static season => season).ToArray();
            made.Add(new Quiz(I18n.Get("child.quiz.season", new { item = name }), options.Select(static season => (I18n.Get("child.quiz." + Seasons[season]), (Item?)null)).ToArray(), Array.IndexOf(options, right)));
        }
        return made;
    }

    private static Quiz? Fact((string Key, string Right, string[] Others) fact, Random dice)
    {
        string[] ids = fact.Others.OrderBy(_ => dice.Next()).Take(2).Append(fact.Right).OrderBy(_ => dice.Next()).ToArray();
        Item[] items = ids.Select(static id => ItemRegistry.Create("(O)" + id)).ToArray();
        return new Quiz(I18n.Get("child.quiz." + fact.Key), items.Select(static item => (item.DisplayName, (Item?)item)).ToArray(), Array.IndexOf(ids, fact.Right));
    }
}
