using System;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>What somebody would put together in a chest. The order is also the one they have inside, from the first slot.</summary>
internal enum TidyKind
{
    Tools, Weapons, Clothes,
    Seeds, Vegetables, Fruit, Flowers, Forage,
    Animal, Artisan, Food,
    Fish, Tackle,
    Metals, Gems, Loot,
    Materials, Machines,
    Furniture, Books, Rest
}

/// <summary>How well two groups get along, for when there are more groups than chests.</summary>
internal static class TidyKinds
{
    internal const int Count = (int)TidyKind.Rest + 1;

    private enum Family { Gear, Garden, Larder, Water, Mine, Workshop, House, Rest }

    private static readonly float[,] Apart = Measure();

    private static Family FamilyOf(TidyKind kind) => kind switch
    {
        TidyKind.Tools or TidyKind.Weapons or TidyKind.Clothes => Family.Gear,
        TidyKind.Seeds or TidyKind.Vegetables or TidyKind.Fruit or TidyKind.Flowers or TidyKind.Forage => Family.Garden,
        TidyKind.Animal or TidyKind.Artisan or TidyKind.Food => Family.Larder,
        TidyKind.Fish or TidyKind.Tackle => Family.Water,
        TidyKind.Metals or TidyKind.Gems or TidyKind.Loot => Family.Mine,
        TidyKind.Materials or TidyKind.Machines => Family.Workshop,
        TidyKind.Furniture or TidyKind.Books => Family.House,
        _ => Family.Rest
    };

    /// <summary>From 0 (the same) to 1 (nothing to do with each other).</summary>
    internal static float Distance(TidyKind a, TidyKind b) => Apart[(int)a, (int)b];

    private static float[,] Measure()
    {
        var apart = new float[Count, Count];
        for (int a = 0; a < Count; a++)
        {
            for (int b = 0; b < Count; b++)
                apart[a, b] = a == b ? 0f : Between((TidyKind)Math.Min(a, b), (TidyKind)Math.Max(a, b));
        }
        return apart;
    }

    private static float Between(TidyKind a, TidyKind b)
    {
        // seeds are for sowing and the harvest is for selling: a farmer wants them apart sooner than two harvests
        if (a == TidyKind.Seeds && FamilyOf(b) == Family.Garden)
            return 0.5f;
        if (FamilyOf(a) == FamilyOf(b))
            return 0.25f;
        return (FamilyOf(a), FamilyOf(b)) switch
        {
            (Family.Garden, Family.Larder) => 0.6f,
            (Family.Larder, Family.Water) => 0.7f,
            (Family.Mine, Family.Workshop) => 0.6f,
            (Family.Gear, Family.Mine) => 0.8f,
            (Family.Gear, Family.Water) => 0.8f,
            (Family.Workshop, Family.House) => 0.7f,
            (Family.House, Family.Rest) => 0.5f,
            (_, Family.Rest) => 0.75f,
            _ => 1f
        };
    }
}
