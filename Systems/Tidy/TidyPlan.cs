using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// The chests of a place and what should be in each one. It only looks: whoever has to move something asks here where it
/// goes. A chest that the farmer has closed to everybody, one that feeds a machine and the ones that are not for keeping
/// things (presents, shipping bins) are not even looked into.
/// </summary>
internal sealed class TidyPlan
{
    /// <summary>A chest that can be touched.</summary>
    internal sealed class Spot
    {
        internal Chest Chest = null!;
        internal Vector2 Tile;
        internal bool IsFridge;

        internal IList<Item> Slots => Chest.Items;
        internal int Room => Chest.GetActualCapacity();

        internal IEnumerable<Item> Things
        {
            get
            {
                foreach (Item? thing in Chest.Items)
                {
                    if (thing != null)
                        yield return thing;
                }
            }
        }

        internal int Filled
        {
            get
            {
                int filled = 0;
                foreach (Item? thing in Chest.Items)
                {
                    if (thing != null)
                        filled++;
                }
                return filled;
            }
        }

        /// <summary>Whether the farmer has it open right now.</summary>
        internal bool IsBusy => Chest.GetMutex().IsLocked();

        /// <summary>Whether it is still where it was: a farmer may have picked it up, or pushed it somewhere else.</summary>
        internal bool IsThere(GameLocation place) =>
            IsFridge && ReferenceEquals(place.GetFridge(), Chest) || place.objects.TryGetValue(Tile, out StardewValley.Object? thing) && ReferenceEquals(thing, Chest);
    }

    private const int LeastMess = 6;
    private const float MessShare = 0.12f;
    private const float Beside = 4f, Painted = 3f, Never = 1000f, ToTheFridge = 24f;

    private readonly Dictionary<string, int> _home = new(StringComparer.Ordinal);
    private List<int>[] _homes = Array.Empty<List<int>>();

    internal GameLocation Place { get; }
    internal List<Spot> Spots { get; } = new();

    /// <summary>The chests that are left alone: because the farmer said so, or because a machine is fed from them.</summary>
    internal List<(Spot Spot, bool IsKept)> Apart { get; } = new();

    private TidyPlan(GameLocation place) => Place = place;

    // ------------------------------------------------------------------ looking
    /// <summary>Whether there is any chest there to put something in.</summary>
    internal static bool HasChests(GameLocation place) => Look(place).Spots.Count > 0;

    /// <summary>How many chests there are, counting the ones that nobody touches.</summary>
    internal static int AllChests(GameLocation place) => Look(place) is var plan ? plan.Spots.Count + plan.Apart.Count : 0;

    /// <summary>Looks at the chests of a place and decides what goes in each one.</summary>
    /// <param name="more">What is about to arrive: it needs a place too.</param>
    internal static TidyPlan Of(GameLocation place, IEnumerable<Item>? more = null)
    {
        TidyPlan plan = Look(place);
        plan.Decide(more ?? Array.Empty<Item>());
        return plan;
    }

    private static TidyPlan Look(GameLocation place)
    {
        var plan = new TidyPlan(place);
        if (place.GetFridge() is { } fridge && place.GetFridgePosition() is { } kitchen)
            plan.Spots.Add(new Spot { Chest = fridge, Tile = new Vector2(kitchen.X, kitchen.Y), IsFridge = true });
        foreach (var (tile, thing) in place.objects.Pairs)
        {
            if (thing is not Chest chest || chest.GetType() != typeof(Chest) || !chest.playerChest.Value && !chest.fridge.Value || chest.giftbox.Value
                || chest.SpecialChestType is not (Chest.SpecialChestTypes.None or Chest.SpecialChestTypes.BigChest) || !string.IsNullOrEmpty(chest.GlobalInventoryId))
                continue;
            var spot = new Spot { Chest = chest, Tile = tile, IsFridge = chest.fridge.Value };
            bool isKept = TidyMarks.IsKept(chest);
            if (isKept || TidyModule.MachinesUseChests && FeedsMachines(place, tile))
                plan.Apart.Add((spot, isKept));
            else
                plan.Spots.Add(spot);
        }
        // always in the same order, whoever looks
        plan.Spots.Sort(static (a, b) => a.Tile.Y != b.Tile.Y ? a.Tile.Y.CompareTo(b.Tile.Y) : a.Tile.X.CompareTo(b.Tile.X));
        return plan;
    }

    /// <summary>With Automate, a chest is part of a machine as soon as they touch, also through other chests.</summary>
    private static bool FeedsMachines(GameLocation place, Vector2 from)
    {
        var seen = new HashSet<Vector2> { from };
        var next = new Queue<Vector2>();
        next.Enqueue(from);
        while (next.Count > 0)
        {
            Vector2 at = next.Dequeue();
            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    var tile = new Vector2(at.X + x, at.Y + y);
                    if (!seen.Add(tile) || !place.objects.TryGetValue(tile, out StardewValley.Object? thing))
                        continue;
                    if (thing is Chest { playerChest.Value: true })
                        next.Enqueue(tile);
                    else if (thing is CrabPot || thing.bigCraftable.Value && (thing.GetMachineData() != null || thing.QualifiedItemId is "(BC)165" or "(BC)275" or "(BC)238"))
                        return true;
                }
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ deciding
    private void Decide(IEnumerable<Item> more)
    {
        var loose = new List<Item>[TidyKinds.Count];
        for (int kind = 0; kind < loose.Length; kind++)
            loose[kind] = new List<Item>();
        var boxes = new List<TidyBrain.Box>();
        foreach (Spot spot in Spots)
        {
            var box = new TidyBrain.Box { Room = spot.Room };
            foreach (Item thing in spot.Things)
            {
                TidyKind kind = TidySorter.KindOf(thing);
                if (spot.IsFridge && TidySorter.IsForTheKitchen(kind))
                {
                    box.Room--;                     // it stays where it is cooked with
                    continue;
                }
                box.Has[(int)kind]++;
                loose[(int)kind].Add(thing);
            }
            box.Room = Math.Max(1, box.Room);
            LookAround(spot, box.Lean);
            foreach (TidyKind kind in TidyMarks.UsedFor(spot.Chest))
                box.Used[(int)kind] = true;
            foreach (TidyKind kind in TidyMarks.SaidFor(spot.Chest))
                box.Said[(int)kind] = true;
            boxes.Add(box);
        }
        foreach (Item thing in more)
            loose[(int)TidySorter.KindOf(thing)].Add(thing);

        var need = new int[TidyKinds.Count];
        for (int kind = 0; kind < need.Length; kind++)
            need[kind] = loose[kind].Count == 0 ? 0 : TidySorter.SlotsFor(loose[kind]);
        _homes = TidyBrain.Assign(boxes, need);
        ShareOut(boxes, need, loose);
    }

    /// <summary>When a group has several chests, each thing gets one of them, so all of the same is together.</summary>
    private void ShareOut(List<TidyBrain.Box> boxes, int[] need, List<Item>[] loose)
    {
        var free = new int[boxes.Count];
        for (int i = 0; i < free.Length; i++)
            free[i] = boxes[i].Room;
        for (int kind = 0; kind < _homes.Length; kind++)
        {
            if (_homes[kind].Count == 1)
                free[_homes[kind][0]] -= need[kind];
        }
        for (int kind = 0; kind < _homes.Length; kind++)
        {
            if (_homes[kind].Count == 0)
                continue;
            if (_homes[kind].Count == 1)
            {
                foreach (Item thing in loose[kind])
                    _home[TidySorter.UnitOf(thing)] = _homes[kind][0];
                continue;
            }
            var units = new Dictionary<string, List<Item>>(StringComparer.Ordinal);
            foreach (Item thing in loose[kind])
            {
                string unit = TidySorter.UnitOf(thing);
                if (!units.TryGetValue(unit, out List<Item>? same))
                    units[unit] = same = new List<Item>();
                same.Add(thing);
            }
            // first the ones that need more room, each where most of it already is
            var order = new List<(string Unit, List<Item> Things, int Slots)>();
            foreach (var (unit, things) in units)
                order.Add((unit, things, TidySorter.SlotsFor(things)));
            order.Sort(static (a, b) => a.Slots != b.Slots ? b.Slots.CompareTo(a.Slots) : string.CompareOrdinal(a.Unit, b.Unit));
            foreach (var (unit, things, slots) in order)
            {
                int best = _homes[kind][0], most = int.MinValue;
                foreach (int home in _homes[kind])
                {
                    int here = 0;
                    foreach (Item thing in things)
                        here += Spots[home].Slots.Contains(thing) ? 1 : 0;
                    int worth = (free[home] >= slots ? 10000 : 0) + here * 100 + Math.Min(99, free[home]);
                    if (worth > most)
                        (best, most) = (home, worth);
                }
                _home[unit] = best;
                free[best] -= slots;
            }
        }
    }

    // ------------------------------------------------------------------ what is around a chest
    private void LookAround(Spot spot, float[] lean)
    {
        if (spot.IsFridge)
        {
            for (int kind = 0; kind < lean.Length; kind++)
                lean[kind] = kind == (int)TidyKind.Food ? -ToTheFridge : Never;
            return;
        }
        for (int x = -2; x <= 2; x++)
        {
            for (int y = -2; y <= 2; y++)
            {
                var tile = new Vector2(spot.Tile.X + x, spot.Tile.Y + y);
                if (Place.objects.TryGetValue(tile, out StardewValley.Object? thing) && WorksWith(thing) is { } kind)
                    lean[(int)kind] = -Beside;
                else if (Place.terrainFeatures.TryGetValue(tile, out TerrainFeature? ground) && ground is HoeDirt)
                    lean[(int)TidyKind.Seeds] = -Beside;
            }
        }
        if (Place is Farm farm)
        {
            foreach (Building building in farm.buildings)
            {
                var around = new Rectangle(building.tileX.Value - 3, building.tileY.Value - 3, building.tilesWide.Value + 6, building.tilesHigh.Value + 6);
                if (!around.Contains((int)spot.Tile.X, (int)spot.Tile.Y))
                    continue;
                if (building is FishPond)
                    lean[(int)TidyKind.Fish] = -Beside;
                else if (building.GetIndoors() is AnimalHouse)
                    lean[(int)TidyKind.Animal] = -Beside;
                else if (building.GetIndoors() is FarmHouse)
                    lean[(int)TidyKind.Tools] = -Beside;
            }
        }
        else if (Place is FarmHouse house)
        {
            Point entry = house.getEntryLocation();
            if (Vector2.Distance(spot.Tile, new Vector2(entry.X, entry.Y)) < 6f)
                lean[(int)TidyKind.Tools] = -Beside;
            if (house.GetFridgePosition() is { } kitchen && Vector2.Distance(spot.Tile, new Vector2(kitchen.X, kitchen.Y)) < 6f)
                lean[(int)TidyKind.Food] = -Beside;
        }
        foreach (TidyKind kind in PaintedFor(spot.Chest.playerChoiceColor.Value))
            lean[(int)kind] -= Painted;
    }

    /// <summary>What somebody working there would like to have at hand.</summary>
    private static TidyKind? WorksWith(StardewValley.Object thing) => thing.QualifiedItemId switch
    {
        "(BC)13" or "(BC)HeavyFurnace" or "(BC)182" => TidyKind.Metals,                                     // furnaces, geode crusher
        "(BC)21" => TidyKind.Gems,                                                                          // crystalarium
        "(BC)12" or "(BC)15" or "(BC)163" or "(BC)16" or "(BC)24" or "(BC)17" or "(BC)19" => TidyKind.Artisan, // keg, jar, cask, cheese, mayonnaise, loom, oil
        "(BC)25" => TidyKind.Seeds,                                                                         // seed maker
        "(BC)20" or "(BC)BaitMaker" => TidyKind.Tackle,                                                     // recycling machine, bait maker
        "(BC)FishSmoker" => TidyKind.Fish,
        "(BC)208" or "(BC)114" => TidyKind.Materials,                                                       // workbench, charcoal kiln
        _ => null
    };

    /// <summary>What most people would keep in a chest of a color.</summary>
    private static IEnumerable<TidyKind> PaintedFor(Color color)
    {
        if (color == Color.Black || color.A == 0)
            yield break;
        int most = Math.Max(color.R, Math.Max(color.G, color.B)), least = Math.Min(color.R, Math.Min(color.G, color.B));
        if (most - least < 34)
        {
            yield return TidyKind.Metals;
            yield break;
        }
        float hue = most == color.R ? (color.G - color.B) / (float)(most - least) : most == color.G ? 2f + (color.B - color.R) / (float)(most - least) : 4f + (color.R - color.G) / (float)(most - least);
        hue = (hue * 60f + 360f) % 360f;
        switch (hue)
        {
            case < 15f or >= 345f:
                yield return TidyKind.Weapons;
                yield return TidyKind.Loot;
                break;
            case < 42f:
                yield return TidyKind.Materials;
                yield return TidyKind.Machines;
                break;
            case < 68f:
                yield return TidyKind.Artisan;
                yield return TidyKind.Animal;
                break;
            case < 165f:
                yield return TidyKind.Seeds;
                yield return TidyKind.Vegetables;
                break;
            case < 255f:
                yield return TidyKind.Fish;
                yield return TidyKind.Tackle;
                break;
            default:
                yield return TidyKind.Gems;
                yield return TidyKind.Flowers;
                break;
        }
    }

    // ------------------------------------------------------------------ asking
    /// <summary>The groups that belong in a chest, in the order they have inside.</summary>
    internal List<TidyKind> KindsOf(int spot)
    {
        var kinds = new List<TidyKind>();
        for (int kind = 0; kind < _homes.Length; kind++)
        {
            if (_homes[kind].Contains(spot))
                kinds.Add((TidyKind)kind);
        }
        return kinds;
    }

    /// <summary>The chest where a thing goes, or -1 when there is none.</summary>
    internal int HomeOf(Item thing)
    {
        if (_home.TryGetValue(TidySorter.UnitOf(thing), out int home))
            return home;
        // something that was not there before: with its own, or wherever it gets along best
        TidyKind kind = TidySorter.KindOf(thing);
        home = _homes[(int)kind].Count > 0 ? _homes[(int)kind][0] : Closest(kind, null);
        if (home >= 0)
            _home[TidySorter.UnitOf(thing)] = home;
        return home;
    }

    /// <summary>There was no room for it, or no way to get there: another chest is found for it.</summary>
    internal bool FindAnother(Item thing, HashSet<int> but)
    {
        int home = Closest(TidySorter.KindOf(thing), but);
        if (home < 0)
            return false;
        _home[TidySorter.UnitOf(thing)] = home;
        return true;
    }

    private int Closest(TidyKind kind, HashSet<int>? but)
    {
        int best = -1;
        float least = float.MaxValue;
        for (int i = 0; i < Spots.Count; i++)
        {
            Spot spot = Spots[i];
            if (but?.Contains(i) == true || spot.Filled >= spot.Room || spot.IsFridge && !TidySorter.IsForTheKitchen(kind))
                continue;
            float far = 1f;
            foreach (TidyKind other in KindsOf(i))
                far = Math.Min(far, TidyKinds.Distance(kind, other));
            far += spot.Filled / (float)spot.Room * 0.1f;
            if (far < least)
                (best, least) = (i, far);
        }
        return best;
    }

    internal bool IsInPlace(Item thing, int spot) => Spots[spot].IsFridge && TidySorter.IsForTheKitchen(TidySorter.KindOf(thing)) || HomeOf(thing) == spot;

    /// <summary>What there is in a chest that belongs in another one.</summary>
    internal List<Item> OutOfPlace(int spot)
    {
        var out_ = new List<Item>();
        foreach (Item thing in Spots[spot].Things)
        {
            if (!IsInPlace(thing, spot))
                out_.Add(thing);
        }
        return out_;
    }

    // ------------------------------------------------------------------ how bad it is
    /// <summary>What would have to be done: how many stacks are in the wrong chest, how many could be one, and how many are away from their own inside.</summary>
    internal (int Moves, int Joins, int Scattered, int Stacks) Mess()
    {
        int moves = 0, scattered = 0, stacks = 0;
        var all = new List<Item>();
        int kitchen = 0, kitchenNeeds = 0;
        for (int i = 0; i < Spots.Count; i++)
        {
            Spot spot = Spots[i];
            var own = new List<Item>();
            foreach (Item thing in spot.Things)
            {
                stacks++;
                if (spot.IsFridge && TidySorter.IsForTheKitchen(TidySorter.KindOf(thing)))
                    own.Add(thing);
                else
                {
                    all.Add(thing);
                    moves += HomeOf(thing) == i ? 0 : 1;
                }
            }
            kitchen += own.Count;
            kitchenNeeds += TidySorter.SlotsFor(own);
            scattered += TidySorter.Scattered(spot.Slots);
        }
        return (moves, all.Count - TidySorter.SlotsFor(all) + kitchen - kitchenNeeds, scattered, stacks);
    }

    /// <summary>Whether it is worth getting up for.</summary>
    /// <param name="patience">With more than one, only a real mess counts.</param>
    internal bool IsMessy(float patience = 1f)
    {
        var (moves, joins, scattered, stacks) = Mess();
        return moves + joins + scattered >= Math.Max(LeastMess * patience, stacks * MessShare * patience);
    }

    /// <summary>Writes on each chest what it is for, so the next time everything goes to the same place.</summary>
    internal void Remember()
    {
        for (int i = 0; i < Spots.Count; i++)
            TidyMarks.SetUsed(Spots[i].Chest, KindsOf(i));
    }
}
