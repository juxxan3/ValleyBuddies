using System;
using System.Collections.Generic;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>What two people can do at home after dinner.</summary>
internal enum EveningPlan { None, Film, Fruit, Dance }

/// <summary>What everybody feels like doing after dinner, and the picture they think of.</summary>
internal static class EveningPlans
{
    /// <summary>Everybody likes one thing more than the others; the rest come round now and then.</summary>
    private static readonly Dictionary<string, EveningPlan[]> Likes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Abigail"] = new[] { EveningPlan.Fruit, EveningPlan.Film, EveningPlan.Fruit }, ["Alex"] = new[] { EveningPlan.Fruit, EveningPlan.Dance, EveningPlan.Film },
        ["Elliott"] = new[] { EveningPlan.Dance, EveningPlan.Film, EveningPlan.Dance }, ["Emily"] = new[] { EveningPlan.Dance, EveningPlan.Fruit, EveningPlan.Dance },
        ["Haley"] = new[] { EveningPlan.Film, EveningPlan.Dance, EveningPlan.Film }, ["Harvey"] = new[] { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Dance },
        ["Leah"] = new[] { EveningPlan.Dance, EveningPlan.Fruit, EveningPlan.Film }, ["Maru"] = new[] { EveningPlan.Fruit, EveningPlan.Film, EveningPlan.Fruit },
        ["Penny"] = new[] { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Dance }, ["Sam"] = new[] { EveningPlan.Dance, EveningPlan.Fruit, EveningPlan.Film },
        ["Sebastian"] = new[] { EveningPlan.Fruit, EveningPlan.Film, EveningPlan.Film }, ["Shane"] = new[] { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Film },
        ["Krobus"] = new[] { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Film },
    };

    private static readonly EveningPlan[] Anybody = { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Dance };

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
        _ => ("cursors:516,1916,7,10", CloudMood.Music)
    };
}
