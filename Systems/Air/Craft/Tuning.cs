using System;
using System.Collections.Generic;
using StardewValley;

namespace ValleyBuddies.Systems.Air.Craft;

/// <summary>
/// The pieces that can be changed in the workshop. A vehicle has four, each of them can be made better three times, and for each
/// one there is a trade that knows how. How good they are is a number with two bits for each piece.
/// </summary>
internal static class Tuning
{
    public const int Count = 4, Best = 3;

    public const int Motor = 0, Wheels = 1, Frame = 2, Shell = 3;

    private const int Farming = Farmer.farmingSkill, Fishing = Farmer.fishingSkill, Foraging = Farmer.foragingSkill, Mining = Farmer.miningSkill, Combat = Farmer.combatSkill;

    /// <param name="Item">Its qualified name.</param>
    internal readonly record struct Need(string Item, int Many);

    /// <summary>What it takes to make a piece one step better.</summary>
    internal sealed record Recipe(int Skill, int Level, int Gold, Need[] Needs);

    private static readonly int[] Levels = { 4, 7, 10 }, ForPlane = { 50_000, 150_000, 400_000 }, ForKart = { 15_000, 50_000, 120_000 };

    private static Need[] Of(params (string Id, int Many)[] all) => Array.ConvertAll(all, static each => new Need("(O)" + each.Id, each.Many));

    private static readonly Need[][] Metal = { Of(("335", 20)), Of(("336", 20), ("787", 2)), Of(("337", 20), ("787", 5)) };
    private static readonly Need[][] Cloth = { Of(("428", 5)), Of(("428", 12)), Of(("428", 25)) };
    private static readonly Need[][] Slime = { Of(("766", 100)), Of(("766", 250)), Of(("766", 500)) };
    private static readonly Need[][] Wood = { Of(("709", 30)), Of(("709", 60)), Of(("709", 120)) };
    private static readonly Need[][] Sea = { Of(("393", 10)), Of(("393", 10), ("392", 3)), Of(("394", 3), ("797", 1)) };

    /// <summary>The name of a piece, for the texts and for its drawing: a kart has no wings, and a plane does not care much for its wheels.</summary>
    public static string NameOf(int part, bool isKart) => part switch { Motor => "motor", Wheels => isKart ? "wheels" : "wings", Frame => "frame", _ => "shell" };

    /// <param name="level">The one that it will have: from 1 to 3.</param>
    public static Recipe For(int part, int level, bool isKart)
    {
        int step = Math.Clamp(level, 1, Best) - 1;
        (int skill, Need[][] needs) = part switch { Motor => (Mining, Metal), Wheels => isKart ? (Combat, Slime) : (Farming, Cloth), Frame => (Foraging, Wood), _ => (Fishing, Sea) };
        return new Recipe(skill, Levels[step], (isKart ? ForKart : ForPlane)[step], needs[step]);
    }

    public static int LevelOf(int tune, int part) => tune >> part * 2 & 3;

    public static int With(int tune, int part, int level) => tune & ~(3 << part * 2) | level << part * 2;

    public static int Clean(int tune) => tune is >= 0 and < 256 ? tune : 0;

    /// <summary>A plane as it flies with its new pieces.</summary>
    public static Plane On(Plane plane, int tune) => tune == 0 ? plane : plane with
    {
        Pace = plane.Pace * (1f + 0.04f * LevelOf(tune, Motor)), Turn = plane.Turn * (1f + 0.06f * LevelOf(tune, Wheels)),
        Lift = plane.Lift * (1f + 0.07f * LevelOf(tune, Frame)), Breath = plane.Breath * (1f + 0.14f * LevelOf(tune, Shell))
    };

    // ------------------------------------------------------------------ what somebody knows and has
    /// <summary>The level of a trade, without what a meal lends.</summary>
    public static int SkillOf(Farmer who, int skill) => who.GetUnmodifiedSkillLevel(skill);

    public static bool Knows(Farmer who, Charms.Wish wish)
    {
        if (wish.Skill == Charms.Anyone)
            return true;
        if (wish.Skill != Charms.Master)
            return SkillOf(who, wish.Skill) >= wish.Level;
        for (int k = 0; k < 5; k++)
        {
            if (SkillOf(who, k) >= wish.Level)
                return true;
        }
        return false;
    }

    public static bool Has(Farmer who, Recipe recipe)
    {
        foreach (Need need in recipe.Needs)
        {
            if (who.Items.CountId(need.Item) < need.Many)
                return false;
        }
        return true;
    }

    public static bool CanMake(Farmer who, Recipe recipe) => SkillOf(who, recipe.Skill) >= recipe.Level && who.Money >= recipe.Gold && Has(who, recipe);

    public static void Pay(Farmer who, Recipe recipe)
    {
        who.Money -= recipe.Gold;
        foreach (Need need in recipe.Needs)
            who.Items.ReduceId(need.Item, need.Many);
    }

    /// <summary>A third of the first thing is left when all the blows were good. What does not fit in the backpack falls beside them.</summary>
    public static Need Spare(Farmer who, Recipe recipe)
    {
        Need left = recipe.Needs[0] with { Many = Math.Max(1, recipe.Needs[0].Many / 3) };
        Item item = ItemRegistry.Create(left.Item, left.Many);
        if (who.addItemToInventory(item) is { } rest)
            Game1.createItemDebris(rest, who.getStandingPosition(), 2, who.currentLocation);
        return left;
    }
}
