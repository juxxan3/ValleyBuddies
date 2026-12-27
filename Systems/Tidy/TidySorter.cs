using System;
using System.Collections.Generic;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.Objects;
using StardewValley.Objects.Trinkets;
using StardewValley.Tools;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>What each thing is for whoever has to put it away, and which one goes first inside a chest.</summary>
internal static class TidySorter
{
    private const int Books = -102, SkillBooks = -103;

    // ------------------------------------------------------------------ what it is
    internal static TidyKind KindOf(Item thing)
    {
        switch (thing)
        {
            case MeleeWeapon weapon:
                return weapon.isScythe() ? TidyKind.Tools : TidyKind.Weapons;
            case Slingshot:
                return TidyKind.Weapons;
            case Tool:
                return TidyKind.Tools;
            case Hat or Boots or Ring or Clothing or Trinket:
                return TidyKind.Clothes;
            case Furniture or Wallpaper or Mannequin:
                return TidyKind.Furniture;
        }
        if (thing is not StardewValley.Object what)
            return TidyKind.Rest;
        if (what.bigCraftable.Value)
            return IsOrnament(what) ? TidyKind.Furniture : TidyKind.Machines;
        if (OneByOne(what.QualifiedItemId) is { } known)
            return known;
        if (what.Type == "Arch")
            return TidyKind.Books;

        switch (what.Category)
        {
            case StardewValley.Object.SeedsCategory or StardewValley.Object.fertilizerCategory:
                return TidyKind.Seeds;
            case StardewValley.Object.VegetableCategory:
                return TidyKind.Vegetables;
            case StardewValley.Object.FruitsCategory:
                return TidyKind.Fruit;
            case StardewValley.Object.flowersCategory:
                return TidyKind.Flowers;
            case StardewValley.Object.GreensCategory:
                return TidyKind.Forage;
            case StardewValley.Object.EggCategory or StardewValley.Object.MilkCategory or StardewValley.Object.meatCategory
                or StardewValley.Object.sellAtPierres or StardewValley.Object.sellAtPierresAndMarnies:
                return TidyKind.Animal;
            case StardewValley.Object.artisanGoodsCategory or StardewValley.Object.syrupCategory:
                return TidyKind.Artisan;
            case StardewValley.Object.CookingCategory or StardewValley.Object.ingredientsCategory:
                return TidyKind.Food;
            case StardewValley.Object.FishCategory or StardewValley.Object.sellAtFishShopCategory:
                return TidyKind.Fish;
            case StardewValley.Object.baitCategory or StardewValley.Object.tackleCategory or StardewValley.Object.junkCategory:
                return TidyKind.Tackle;
            case StardewValley.Object.metalResources:
                return TidyKind.Metals;
            case StardewValley.Object.GemCategory or StardewValley.Object.mineralsCategory:
                return TidyKind.Gems;
            case StardewValley.Object.monsterLootCategory:
                return TidyKind.Loot;
            case StardewValley.Object.buildingResources:
                return TidyKind.Materials;
            case StardewValley.Object.CraftingCategory or StardewValley.Object.BigCraftableCategory:
                return TidyKind.Machines;
            case StardewValley.Object.furnitureCategory:
                // paths and floors are for building, like the fences
                return StardewValley.TerrainFeatures.Flooring.GetFloorPathItemLookup().ContainsKey(what.ItemId) ? TidyKind.Materials : TidyKind.Furniture;
            case Books or SkillBooks:
                return TidyKind.Books;
        }
        if (Utility.IsGeode(what))
            return TidyKind.Metals;
        return what.Edibility > 0 ? TidyKind.Food : TidyKind.Rest;
    }

    /// <summary>The few things that the game keeps in a group where nobody would look for them.</summary>
    private static TidyKind? OneByOne(string id) => id switch
    {
        "(O)92" or "(O)771" or "(O)330" or "(O)Moss" => TidyKind.Materials,                                 // sap, fiber, clay and moss
        "(O)322" or "(O)323" or "(O)324" or "(O)298" or "(O)325" or "(O)93" or "(O)94" => TidyKind.Materials, // fences, gates and torches
        "(O)178" => TidyKind.Animal,                                                                        // hay
        "(O)433" or "(O)770" or "(O)MixedFlowerSeeds" or "(O)297" or "(O)BlueGrassStarter" => TidyKind.Seeds, // coffee beans, mixed seeds and grass
        "(O)417" => TidyKind.Fruit,                                                                         // sweet gem berry
        "(O)917" => TidyKind.Food,                                                                          // seasoning
        "(O)812" or "(O)447" => TidyKind.Artisan,                                                           // roe and aged roe
        "(O)152" or "(O)153" or "(O)157" or "(O)SeaJelly" or "(O)CaveJelly" or "(O)RiverJelly" => TidyKind.Fish, // seaweed and jellies
        "(O)710" => TidyKind.Tackle,                                                                        // crab pot
        "(O)797" => TidyKind.Gems,                                                                          // pearl
        "(O)286" or "(O)287" or "(O)288" or "(O)441" => TidyKind.Weapons,                                   // bombs
        "(O)413" or "(O)437" or "(O)439" or "(O)680" or "(O)857" or "(O)852" or "(O)896" => TidyKind.Loot,  // slime eggs, dragon teeth and souls
        "(O)913" or "(O)915" => TidyKind.Machines,                                                          // what is put on a sprinkler
        "(O)746" or "(O)893" or "(O)894" or "(O)895" or "(O)929" or "(O)461" or "(O)463" or "(O)464" => TidyKind.Furniture, // lanterns, fireworks, hedges and blocks
        "(O)79" or "(O)842" or "(O)102" or "(O)326" or "(O)166" => TidyKind.Books,                          // notes, lost books and the treasure chest
        "(O)820" or "(O)821" or "(O)822" or "(O)823" or "(O)824" or "(O)825" or "(O)826" or "(O)827" or "(O)828" => TidyKind.Books, // the fossils of the island
        _ => null
    };

    /// <summary>Among the large things that a farmer makes, the ones that are only there to be looked at.</summary>
    private static bool IsOrnament(StardewValley.Object what)
    {
        if (!int.TryParse(what.ItemId, out int id))
            return what.ItemId == "TextSign" || what.ItemId.Contains('_') && what.GetMachineData() == null && !what.IsScarecrow();
        return id is (>= 0 and <= 7) or 22 or 23 or (>= 26 and <= 55) or (>= 64 and <= 70) or (>= 72 and <= 89) or (>= 94 and <= 98) or (>= 106 and <= 108)
            or 111 or 112 or 116 or (>= 118 and <= 125) or 141 or (>= 143 and <= 153) or 155 or 159 or 161 or 162 or 164 or 174 or 175 or (>= 184 and <= 207)
            or 219 or 221 or 262 or 263;
    }

    /// <summary>What can wait in the fridge because somebody may cook with it.</summary>
    internal static bool IsForTheKitchen(TidyKind kind) => kind is TidyKind.Food or TidyKind.Vegetables or TidyKind.Fruit or TidyKind.Forage or TidyKind.Animal or TidyKind.Artisan or TidyKind.Fish;

    /// <summary>The same thing, whatever its quality: all of it goes together.</summary>
    internal static string UnitOf(Item thing)
    {
        string? flavor = (thing as StardewValley.Object)?.preservedParentSheetIndex.Value;
        return string.IsNullOrEmpty(flavor) ? thing.QualifiedItemId : thing.QualifiedItemId + "|" + flavor;
    }

    // ------------------------------------------------------------------ which goes first
    /// <summary>What decides the place of a thing inside a chest, so it is only looked up once.</summary>
    private readonly record struct Place(int Kind, int Shelf, string Name, string Unit, int Quality, int Many);

    private static Place PlaceOf(Item thing)
    {
        TidyKind kind = KindOf(thing);
        return new Place((int)kind, ShelfOf(kind, thing), thing.DisplayName ?? thing.Name, UnitOf(thing), thing.Quality, thing.Stack);
    }

    /// <summary>The small groups inside a group: the seeds of each season, the ores before the bars.</summary>
    private static int ShelfOf(TidyKind kind, Item thing)
    {
        switch (kind)
        {
            case TidyKind.Tools:
                return thing switch { Hoe => 0, WateringCan => 1, Pickaxe => 2, Axe => 3, MeleeWeapon => 4, FishingRod => 5, _ => 6 };
            case TidyKind.Clothes:
                return thing switch { Hat => 0, Clothing => 1, Boots => 2, Ring => 3, _ => 4 };
            case TidyKind.Seeds:
                if (thing.Category == StardewValley.Object.fertilizerCategory)
                    return 9;
                return Crop.TryGetData(thing.ItemId, out CropData crop) && crop.Seasons is { Count: > 0 } seasons ? (seasons.Count > 2 ? 4 : (int)seasons[0]) : 5;
            case TidyKind.Metals:
                if (Utility.IsGeode(thing))
                    return 4;
                return thing.HasContextTag("ore_item") ? 0 : thing.Name.EndsWith("Bar", StringComparison.Ordinal) ? 1 : 2;
            case TidyKind.Gems:
                return thing.Category == StardewValley.Object.GemCategory ? 0 : 1;
            case TidyKind.Food:
                return thing.Category == StardewValley.Object.CookingCategory ? 0 : 1;
            case TidyKind.Tackle:
                return thing.Category switch { StardewValley.Object.baitCategory => 0, StardewValley.Object.tackleCategory => 1, _ => 2 };
            default:
                return 0;
        }
    }

    private static int Compare(Place a, Place b)
    {
        int by = a.Kind.CompareTo(b.Kind);
        if (by == 0)
            by = a.Shelf.CompareTo(b.Shelf);
        if (by == 0)
            by = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        if (by == 0)
            by = string.CompareOrdinal(a.Unit, b.Unit);
        if (by == 0)
            by = b.Quality.CompareTo(a.Quality);        // the best first
        return by != 0 ? by : b.Many.CompareTo(a.Many);
    }

    /// <summary>Puts some things in order: by group, by name, and the same thing from the best quality to the simplest one.</summary>
    internal static List<Item> InOrder(IEnumerable<Item> things)
    {
        var all = new List<(Item Thing, Place Place)>();
        foreach (Item thing in things)
            all.Add((thing, PlaceOf(thing)));
        all.Sort(static (a, b) => Compare(a.Place, b.Place));
        return all.ConvertAll(static one => one.Thing);
    }

    /// <summary>
    /// Joins whatever is the same and puts the rest in order. The things are the same ones, and there are as many as before.
    /// </summary>
    /// <returns>How many slots have been saved.</returns>
    internal static int Arrange(IList<Item> slots)
    {
        var things = new List<Item>();
        int before = 0;
        foreach (Item? thing in slots)
        {
            if (thing == null)
                continue;
            before++;
            int left = thing.Stack;
            for (int i = 0; i < things.Count && left > 0; i++)
            {
                if (things[i].Stack >= things[i].maximumStackSize() || !things[i].canStackWith(thing))
                    continue;
                left = things[i].addToStack(thing);
                if (left > 0)
                    thing.Stack = left;
            }
            if (left > 0)
                things.Add(thing);
        }
        List<Item> sorted = InOrder(things);
        bool isSame = sorted.Count == slots.Count;
        for (int i = 0; isSame && i < sorted.Count; i++)
            isSame = ReferenceEquals(sorted[i], slots[i]);
        if (isSame)
            return 0;
        // like the button of the game: first every slot is let go, and then each thing takes its own
        for (int i = 0; i < slots.Count; i++)
            slots[i] = null!;
        for (int i = 0; i < sorted.Count; i++)
            slots[i] = sorted[i];
        while (slots.Count > sorted.Count)
            slots.RemoveAt(slots.Count - 1);
        return before - sorted.Count;
    }

    // ------------------------------------------------------------------ how it looks now
    /// <summary>
    /// How many times something is away from its own inside a chest. Any order will do as long as the same things are
    /// together, so whoever uses the button of the game has nothing to put right.
    /// </summary>
    internal static int Scattered(IList<Item> slots)
    {
        var kinds = new HashSet<TidyKind>();
        var units = new HashSet<string>(StringComparer.Ordinal);
        TidyKind? kind = null;
        string? unit = null;
        int apart = 0;
        foreach (Item? thing in slots)
        {
            if (thing == null)
                continue;
            TidyKind isKind = KindOf(thing);
            string isUnit = UnitOf(thing);
            if (isUnit != unit && !units.Add(isUnit) || isKind != kind && !kinds.Add(isKind))
                apart++;
            (kind, unit) = (isKind, isUnit);
        }
        return apart;
    }

    /// <summary>How many slots some things need once whatever is the same is together.</summary>
    internal static int SlotsFor(IEnumerable<Item> things)
    {
        int slots = 0;
        foreach (var (_, many, most) in Stacks(things))
            slots += (many + most - 1) / most;
        return slots;
    }

    /// <summary>The different things there are, how many of each, and how many fit in a slot.</summary>
    internal static IEnumerable<(Item Thing, int Many, int Most)> Stacks(IEnumerable<Item> things)
    {
        var like = new Dictionary<(string, int), List<int>>();
        var all = new List<(Item Thing, int Many, int Most)>();
        foreach (Item thing in things)
        {
            int most = Math.Max(1, thing.maximumStackSize());
            var key = (thing.QualifiedItemId, thing.Quality);
            if (!like.TryGetValue(key, out List<int>? same))
                like[key] = same = new List<int>();
            int at = most == 1 ? -1 : same.FindIndex(i => all[i].Thing.canStackWith(thing));
            if (at >= 0)
            {
                at = same[at];
                all[at] = (all[at].Thing, all[at].Many + thing.Stack, most);
                continue;
            }
            same.Add(all.Count);
            all.Add((thing, thing.Stack, most));
        }
        return all;
    }
}
