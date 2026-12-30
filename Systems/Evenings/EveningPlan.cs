using System;
using System.Collections.Generic;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>What two people can do at home after dinner.</summary>
internal enum EveningPlan { None, Film, Fruit, Dance, Pairs, Nests, Fences, Pancakes, Glasses }

/// <summary>What everybody feels like doing after dinner, and the picture they think of.</summary>
internal static class EveningPlans
{
    /// <summary>Everybody likes one thing more than the others; the rest come round now and then.</summary>
    private static readonly Dictionary<string, EveningPlan[]> Likes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Abigail"] = new[] { EveningPlan.Fruit, EveningPlan.Pancakes, EveningPlan.Nests, EveningPlan.Film, EveningPlan.Fences, EveningPlan.Nests },
        ["Alex"] = new[] { EveningPlan.Nests, EveningPlan.Pancakes, EveningPlan.Dance, EveningPlan.Fruit, EveningPlan.Film, EveningPlan.Pairs },
        ["Elliott"] = new[] { EveningPlan.Dance, EveningPlan.Glasses, EveningPlan.Pairs, EveningPlan.Film, EveningPlan.Dance, EveningPlan.Fences },
        ["Emily"] = new[] { EveningPlan.Dance, EveningPlan.Glasses, EveningPlan.Nests, EveningPlan.Fruit, EveningPlan.Pairs, EveningPlan.Dance },
        ["Haley"] = new[] { EveningPlan.Film, EveningPlan.Glasses, EveningPlan.Pairs, EveningPlan.Dance, EveningPlan.Nests, EveningPlan.Film },
        ["Harvey"] = new[] { EveningPlan.Pairs, EveningPlan.Pancakes, EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Fences, EveningPlan.Dance },
        ["Leah"] = new[] { EveningPlan.Dance, EveningPlan.Pancakes, EveningPlan.Fences, EveningPlan.Fruit, EveningPlan.Film, EveningPlan.Pairs },
        ["Maru"] = new[] { EveningPlan.Fruit, EveningPlan.Glasses, EveningPlan.Pairs, EveningPlan.Fences, EveningPlan.Film, EveningPlan.Fruit },
        ["Penny"] = new[] { EveningPlan.Pairs, EveningPlan.Pancakes, EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Fences, EveningPlan.Dance },
        ["Sam"] = new[] { EveningPlan.Nests, EveningPlan.Glasses, EveningPlan.Dance, EveningPlan.Fruit, EveningPlan.Film, EveningPlan.Nests },
        ["Sebastian"] = new[] { EveningPlan.Fruit, EveningPlan.Glasses, EveningPlan.Fences, EveningPlan.Film, EveningPlan.Pairs, EveningPlan.Film },
        ["Shane"] = new[] { EveningPlan.Film, EveningPlan.Pancakes, EveningPlan.Nests, EveningPlan.Fruit, EveningPlan.Fences, EveningPlan.Film },
        ["Krobus"] = new[] { EveningPlan.Film, EveningPlan.Glasses, EveningPlan.Pairs, EveningPlan.Fruit, EveningPlan.Nests, EveningPlan.Film },
    };

    private static readonly EveningPlan[] Anybody = { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Dance, EveningPlan.Pairs, EveningPlan.Nests, EveningPlan.Fences, EveningPlan.Pancakes, EveningPlan.Glasses };

    internal static EveningPlan WishOf(NPC who)
    {
        EveningPlan[] likes = Likes.GetValueOrDefault(who.Name) ?? Anybody;
        EveningPlan wish = likes[Game1.Date.TotalDays % likes.Length];
        return wish == EveningPlan.Dance && !TogetherOptions.Current.SeasonGames ? EveningPlan.Film : wish;
    }

    /// <summary>What is seen in the cloud over their head.</summary>
    internal static (string Picture, CloudMood Mood) ThoughtOf(EveningPlan plan) => plan switch
    {
        EveningPlan.Film => ("(F)1466", CloudMood.Night),
        EveningPlan.Fruit => ("(O)613", CloudMood.Sunny),
        EveningPlan.Pairs => ("(O)421", CloudMood.Shiny),
        EveningPlan.Nests => ("(O)176", CloudMood.Sunny),
        EveningPlan.Fences => ("(O)322", CloudMood.Sunny),
        EveningPlan.Pancakes => ("(O)211", CloudMood.Sunny),
        EveningPlan.Glasses => ("(O)464", CloudMood.Music),
        _ => ("cursors:516,1916,7,10", CloudMood.Music)
    };
}
