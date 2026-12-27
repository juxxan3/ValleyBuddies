using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// What somebody says about your chests. Everything is true: the chests are called by their color or by where they are, and
/// the comments are about what is really inside.
/// </summary>
internal static class TidyWords
{
    private const int Lots = 500, SpreadOver = 3, TrashPile = 5;

    // ------------------------------------------------------------------ the groups
    /// <summary>The picture that stands for a group.</summary>
    internal static string PictureOf(TidyKind kind) => kind switch
    {
        TidyKind.Tools => "(T)Pickaxe",
        TidyKind.Weapons => "(W)3",
        TidyKind.Clothes => "(B)504",
        TidyKind.Seeds => "(O)472",
        TidyKind.Vegetables => "(O)24",
        TidyKind.Fruit => "(O)400",
        TidyKind.Flowers => "(O)591",
        TidyKind.Forage => "(O)16",
        TidyKind.Animal => "(O)176",
        TidyKind.Artisan => "(O)424",
        TidyKind.Food => "(O)194",
        TidyKind.Fish => "(O)145",
        TidyKind.Tackle => "(O)687",
        TidyKind.Metals => "(O)334",
        TidyKind.Gems => "(O)72",
        TidyKind.Loot => "(O)766",
        TidyKind.Materials => "(O)388",
        TidyKind.Machines => "(BC)12",
        TidyKind.Furniture => "(F)0",
        TidyKind.Books => "(O)102",
        _ => "(O)103"
    };

    internal static string Name(TidyKind kind) => I18n.Get("tidy.kind." + kind.ToString().ToLowerInvariant());

    /// <summary>"the tools, the weapons and the clothes".</summary>
    internal static string List(IReadOnlyList<TidyKind> kinds)
    {
        string all = string.Empty;
        for (int i = 0; i < kinds.Count; i++)
            all += (i == 0 ? string.Empty : i == kinds.Count - 1 ? I18n.Get("tidy.and") : ", ") + Name(kinds[i]);
        return all;
    }

    // ------------------------------------------------------------------ the chests
    /// <summary>
    /// What a chest is called when it is talked about: by its color, and by where it is if there are more of that color. Null
    /// when there is no short way to tell it from the others.
    /// </summary>
    internal static string? ChestName(TidyPlan plan, int spot)
    {
        TidyPlan.Spot it = plan.Spots[spot];
        if (it.IsFridge)
            return I18n.Get(ReferenceEquals(plan.Place.GetFridge(), it.Chest) ? "tidy.chest.fridge" : "tidy.chest.small");
        string color = ColorOf(it.Chest.playerChoiceColor.Value);
        var alike = new List<Vector2>();
        bool hasOthers = false;
        foreach (TidyPlan.Spot other in plan.Spots)
        {
            if (other.IsFridge)
                continue;
            if (ColorOf(other.Chest.playerChoiceColor.Value) == color)
                alike.Add(other.Tile);
            else
                hasOthers = true;
        }
        string name = I18n.Get("tidy.chest." + (color.Length > 0 ? color : hasOthers ? "plain" : "any"));
        if (alike.Count == 1)
            return name;
        return SideOf(it.Tile, alike) is { } side ? I18n.Get("tidy.chest.side", new { chest = name, side = I18n.Get("tidy.side." + side) }) : null;
    }

    /// <summary>Where a chest is among the ones that look like it, if it is the only one there.</summary>
    private static string? SideOf(Vector2 at, List<Vector2> alike)
    {
        int left = 0, right = 0, back = 0, front = 0;               // how many are as far as this one, or further
        foreach (Vector2 other in alike)
        {
            left += other.X <= at.X ? 1 : 0;
            right += other.X >= at.X ? 1 : 0;
            back += other.Y <= at.Y ? 1 : 0;
            front += other.Y >= at.Y ? 1 : 0;
        }
        if (left == 1)
            return "left";
        if (right == 1)
            return "right";
        if (back == 1)
            return "back";
        if (front == 1)
            return "front";
        return alike.Count == 3 && (left == 2 && right == 2 || back == 2 && front == 2) ? "middle" : null;
    }

    private static string ColorOf(Color color)
    {
        if (color == Color.Black || color.A == 0)
            return string.Empty;
        int most = Math.Max(color.R, Math.Max(color.G, color.B)), least = Math.Min(color.R, Math.Min(color.G, color.B));
        if (most - least < 34)
            return most > 200 ? "white" : "gray";
        float hue = most == color.R ? (color.G - color.B) / (float)(most - least) : most == color.G ? 2f + (color.B - color.R) / (float)(most - least) : 4f + (color.R - color.G) / (float)(most - least);
        hue = (hue * 60f + 360f) % 360f;
        return hue switch
        {
            < 14f or >= 346f => least > 90 ? "pink" : "red",
            < 42f => most < 190 ? "brown" : "orange",
            < 68f => "yellow",
            < 165f => "green",
            < 255f => "blue",
            < 300f => "purple",
            _ => "pink"
        };
    }

    // ------------------------------------------------------------------ the plan
    /// <summary>What they are going to do, in two sentences: the two chests that change the most, and the trips it takes.</summary>
    /// <param name="lying">How many things are on the ground, that go into the chests as well.</param>
    internal static string Plan(TidyPlan plan, int hands, int lying)
    {
        var coming = new Dictionary<int, int[]>();
        int moves = 0;
        for (int i = 0; i < plan.Spots.Count; i++)
        {
            foreach (Item thing in plan.OutOfPlace(i))
            {
                int home = plan.HomeOf(thing);
                if (home < 0)
                    continue;
                if (!coming.TryGetValue(home, out int[]? kinds))
                    coming[home] = kinds = new int[TidyKinds.Count];
                kinds[(int)TidySorter.KindOf(thing)]++;
                moves++;
            }
        }
        if (moves == 0)
            return I18n.Get(lying > 0 ? "tidy.plan.ground" : "tidy.plan.inside");
        moves += lying;

        var order = new List<int>(coming.Keys);
        order.Sort((a, b) => Sum(coming[b]) != Sum(coming[a]) ? Sum(coming[b]).CompareTo(Sum(coming[a])) : a.CompareTo(b));
        string? first = ChestName(plan, order[0]), second = order.Count == 1 ? null : ChestName(plan, order[1]) ?? I18n.Get(first == null ? "tidy.chest.other" : "tidy.chest.one");
        first ??= I18n.Get("tidy.chest.one");
        string words = second == null
            ? I18n.Get("tidy.plan.one", new { things = Most(coming[order[0]]), chest = first })
            : I18n.Get("tidy.plan.two", new { things = Most(coming[order[0]]), chest = first, others = Most(coming[order[1]]), second });
        int trips = Math.Max(1, (moves + hands - 1) / hands);
        return words + " " + (trips == 1 ? I18n.Get("tidy.plan.trip") : I18n.Get("tidy.plan.trips", new { moves, trips }));
    }

    private static int Sum(int[] kinds)
    {
        int sum = 0;
        foreach (int many in kinds)
            sum += many;
        return sum;
    }

    /// <summary>The two groups there is the most of.</summary>
    private static string Most(int[] kinds)
    {
        var all = new List<TidyKind>();
        for (int kind = 0; kind < kinds.Length; kind++)
        {
            if (kinds[kind] > 0)
                all.Add((TidyKind)kind);
        }
        all.Sort((a, b) => kinds[(int)b] != kinds[(int)a] ? kinds[(int)b].CompareTo(kinds[(int)a]) : a.CompareTo(b));
        if (all.Count > 2)
            all.RemoveRange(2, all.Count - 2);
        return List(all);
    }

    // ------------------------------------------------------------------ what they notice
    /// <summary>What somebody will not be able to keep to themselves, the most striking things first.</summary>
    internal static List<string> Remarks(TidyPlan plan, NPC who)
    {
        var where = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var many = new Dictionary<string, (Item Thing, int Many)>(StringComparer.Ordinal);
        Item? loved = null, donation = null, best = null;
        bool hasShorts = false;
        int trash = 0;
        for (int i = 0; i < plan.Spots.Count; i++)
        {
            foreach (Item thing in plan.Spots[i].Things)
            {
                string unit = TidySorter.UnitOf(thing);
                if (!where.TryGetValue(unit, out HashSet<int>? chests))
                    where[unit] = chests = new HashSet<int>();
                chests.Add(i);
                many[unit] = (thing, (many.TryGetValue(unit, out var before) ? before.Many : 0) + thing.Stack);
                hasShorts |= thing.QualifiedItemId == "(O)789";
                trash += thing.Category == StardewValley.Object.junkCategory ? thing.Stack : 0;
                if (thing is StardewValley.Object { bigCraftable.Value: false } what)
                {
                    if (loved == null && what.canBeGivenAsGift() && who.getGiftTasteForThisItem(what) == NPC.gift_taste_love)
                        loved = what;
                    if (donation == null && LibraryMuseum.IsItemSuitableForDonation(what.QualifiedItemId))
                        donation = what;
                    if (what.Quality == StardewValley.Object.bestQuality && best == null)
                        best = what;
                }
            }
        }

        var remarks = new List<string>();
        if (hasShorts)
            remarks.Add(I18n.Get("tidy.note.shorts"));
        string? spread = null, pile = null;
        foreach (var (unit, chests) in where)
        {
            if (chests.Count >= SpreadOver && (spread == null || chests.Count > where[spread].Count))
                spread = unit;
            if (many[unit].Many >= Lots && (pile == null || many[unit].Many > many[pile].Many))
                pile = unit;
        }
        if (spread != null)
            remarks.Add(I18n.Get("tidy.note.spread", new { item = many[spread].Thing.DisplayName, count = where[spread].Count }));
        if (loved != null)
            remarks.Add(I18n.Get("tidy.note.love", new { item = loved.DisplayName }));
        if (pile != null)
            remarks.Add(I18n.Get("tidy.note.many", new { item = many[pile].Thing.DisplayName, count = many[pile].Many }));
        if (donation != null)
            remarks.Add(I18n.Get("tidy.note.museum", new { item = donation.DisplayName }));
        if (trash >= TrashPile)
            remarks.Add(I18n.Get("tidy.note.trash"));
        if (best != null)
            remarks.Add(I18n.Get("tidy.note.quality", new { item = best.DisplayName }));
        return remarks;
    }

    // ------------------------------------------------------------------ to whom
    internal static string NameFor(NPC who, Farmer farmer) => GrownChildRegistryService.ResolveFarmerAddressName(who, farmer);

    /// <summary>One of several ways to say the same.</summary>
    internal static string Any(string stem, int many, object? tokens = null) => I18n.Get(stem + ".v" + Game1.random.Next(1, many + 1), tokens);
}
