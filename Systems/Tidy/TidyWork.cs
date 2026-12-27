using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// Somebody putting the chests of a place in order with their own two hands: what they are carrying, where it is best to go
/// next, and each thing that they take or leave. It does not walk or talk, it only knows what to do in front of a chest. Not
/// a single thing may be lost: whatever is taken is in a chest again, whatever happens.
/// </summary>
internal sealed class TidyWork
{
    private const float Reach = 5f;                                 // tiles that weigh as much as a thing to be moved
    private const int Patience = 6;                                 // stops for each chest, before calling it a day
    private const float ArmsLength = 2.3f;                          // tiles to what is on the ground

    internal enum Did { Nothing, Took, Left, Swapped }

    /// <summary>The next place to stand: a chest, or what is on the ground around a tile.</summary>
    internal readonly record struct Stop(int Spot, Vector2 Tile, bool IsLast)
    {
        internal bool IsGround => Spot < 0;
    }

    /// <summary>What is being carried, and the chest it came out of; -1 for what was on the ground.</summary>
    private readonly List<(Item Thing, int From)> _hands = new();
    private readonly HashSet<int> _full = new(), _arranged = new();
    private readonly HashSet<Vector2> _missed = new();
    private int _stops;

    internal TidyPlan Plan { get; }
    internal GameLocation Place => Plan.Place;

    /// <summary>Where the things that somebody has dropped are: the same place, or one without chests.</summary>
    internal GameLocation Ground { get; }

    /// <summary>They only bring what was lying in another place: the rest of what is in the chests is not touched.</summary>
    internal bool IsOnlyBringing => !ReferenceEquals(Ground, Place);

    /// <summary>How many things fit in the hands at once.</summary>
    internal int Most { get; }

    /// <summary>The chests that nobody can get to.</summary>
    internal HashSet<int> OutOfReach { get; } = new();

    // what has been done so far
    internal int Moved { get; private set; }
    internal int Joined { get; private set; }
    internal int PickedUp { get; private set; }
    internal int Arranged => _arranged.Count;

    internal IReadOnlyList<(Item Thing, int From)> Hands => _hands;

    /// <summary>What has just gone from one side to the other, for whoever shows it.</summary>
    internal Item? Last { get; private set; }

    internal TidyWork(TidyPlan plan, int most, GameLocation ground)
    {
        Plan = plan;
        Most = Math.Max(1, most);
        Ground = ground;
    }

    // ------------------------------------------------------------------ where to go
    private bool HasHadEnough => _stops > (Plan.Spots.Count + 4) * Patience + 60;

    /// <summary>
    /// The best place to go from here: where the most can be left and taken with the fewest steps. When everything is in its
    /// chest, the ones that are still in a mess inside. Null when there is nothing left to do, or nothing that can be done
    /// yet because a farmer has the chest open.
    /// </summary>
    internal Stop? Next(Vector2 from, out bool isWaiting)
    {
        isWaiting = false;
        if (HasHadEnough)
            return null;
        Stop? best = null;
        float most = 0f;
        for (int i = 0; i < Plan.Spots.Count; i++)
        {
            if (!Plan.Spots[i].IsThere(Place))
                OutOfReach.Add(i);
            if (OutOfReach.Contains(i))
                continue;
            int puts = CanLeave(i), takes = CanTake(i, puts);
            if (puts + takes == 0)
                continue;
            if (Plan.Spots[i].IsBusy)
            {
                isWaiting = true;
                continue;
            }
            float worth = (puts * 1.3f + takes) / (Vector2.Distance(from, Plan.Spots[i].Tile) + Reach);
            if (worth > most)
                (best, most) = (new Stop(i, Plan.Spots[i].Tile, false), worth);
        }
        if (!IsOnlyBringing && Lying(from) is { } lying && 1.6f / (Vector2.Distance(from, lying) + Reach) > most)
            best = new Stop(-1, lying, false);
        if (best != null)
        {
            _stops++;
            return best;
        }
        if (isWaiting)
            return null;

        // what is in the hands has nowhere to go: another chest is found for it
        var closed = new HashSet<int>(_full);
        closed.UnionWith(OutOfReach);
        for (int i = _hands.Count - 1; i >= 0; i--)
        {
            if (!Plan.FindAnother(_hands[i].Thing, closed))
                continue;
            int other = Plan.HomeOf(_hands[i].Thing);
            _stops++;
            return new Stop(other, Plan.Spots[other].Tile, false);
        }
        LetGo();
        if (IsOnlyBringing)
            return null;

        float nearest = float.MaxValue;
        for (int i = 0; i < Plan.Spots.Count; i++)
        {
            float far = Vector2.Distance(from, Plan.Spots[i].Tile);
            if (OutOfReach.Contains(i) || _arranged.Contains(i) || far >= nearest || !NeedsHands(i))
                continue;
            if (Plan.Spots[i].IsBusy)
            {
                isWaiting = true;
                continue;
            }
            (best, nearest) = (new Stop(i, Plan.Spots[i].Tile, true), far);
        }
        if (best != null)
            _stops++;
        return best;
    }

    /// <summary>The next thing to pick up where there are no chests, while there is room in the hands and in the chests.</summary>
    internal Stop? NextOnGround(Vector2 from)
    {
        if (HasHadEnough || Lying(from) is not { } tile)
            return null;
        _stops++;
        return new Stop(-1, tile, false);
    }

    /// <summary>Whether something is lying where there are no chests, and the hands still have room for it.</summary>
    internal bool HasMoreOutside(Vector2 from) => IsOnlyBringing && !HasHadEnough && Lying(from) != null;

    /// <summary>The closest thing on the ground that somebody can take away.</summary>
    private Vector2? Lying(Vector2 from)
    {
        if (_hands.Count >= Most)
            return null;
        Vector2? best = null;
        float least = float.MaxValue;
        foreach (var (what, tile) in TidyGround.In(Ground))
        {
            float far = Vector2.Distance(from, tile);
            if (far >= least || _missed.Contains(tile) || TidyGround.See(what) is not { } thing || !HasRoomFor(thing))
                continue;
            (best, least) = (tile, far);
        }
        return best;
    }

    /// <summary>What is on the ground there cannot be picked up.</summary>
    internal void Miss(Vector2 tile) => _missed.Add(tile);

    /// <summary>Whether a chest is still in a mess inside.</summary>
    private bool NeedsHands(int spot)
    {
        TidyPlan.Spot at = Plan.Spots[spot];
        return TidySorter.Scattered(at.Slots) > 0 || at.Filled > TidySorter.SlotsFor(at.Things);
    }

    /// <summary>Whether it is the moment to put a chest in order inside: it needs it, and nothing else is going to come or go.</summary>
    internal bool ShouldArrange(Stop stop) => !IsOnlyBringing && NeedsHands(stop.Spot) && (stop.IsLast || !WillComeBack(stop.Spot));

    private bool WillComeBack(int spot)
    {
        foreach (var (thing, _) in _hands)
        {
            if (Plan.HomeOf(thing) == spot)
                return true;
        }
        for (int i = 0; i < Plan.Spots.Count; i++)
        {
            if (OutOfReach.Contains(i))
                continue;
            foreach (Item thing in Plan.OutOfPlace(i))
            {
                if (i == spot || Plan.HomeOf(thing) == spot)
                    return true;
            }
        }
        return false;
    }

    /// <summary>How many of the things in the hands can stay in a chest.</summary>
    private int CanLeave(int spot)
    {
        if (_full.Contains(spot))
            return 0;
        int mine = 0;
        foreach (var (thing, _) in _hands)
            mine += Plan.HomeOf(thing) == spot ? 1 : 0;
        return mine;
    }

    private int CanTake(int spot, int puts)
    {
        int free = IsOnlyBringing ? 0 : Most - _hands.Count + puts, takes = 0;
        if (free <= 0)
            return 0;
        foreach (Item thing in Plan.OutOfPlace(spot))
        {
            int home = Plan.HomeOf(thing);
            if (home >= 0 && !OutOfReach.Contains(home) && !_full.Contains(home) && ++takes >= free)
                break;
        }
        return takes;
    }

    /// <summary>Whether something from outside fits in some chest.</summary>
    private bool HasRoomFor(Item thing)
    {
        int waiting = _hands.Count;
        bool isFood = TidySorter.IsForTheKitchen(TidySorter.KindOf(thing));
        foreach (TidyPlan.Spot spot in Plan.Spots)
        {
            if (spot.IsFridge && !isFood)
                continue;
            waiting -= Math.Max(0, spot.Room - spot.Filled);
            if (waiting < 0)
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ in front of a chest
    /// <summary>One movement of the hands: something is left, something is taken, or one goes for the other when it is full.</summary>
    internal Did Move(int spot)
    {
        TidyPlan.Spot at = Plan.Spots[spot];
        at.Chest.clearNulls();
        for (int i = 0; i < _hands.Count; i++)
        {
            Item mine = _hands[i].Thing;
            if (Plan.HomeOf(mine) != spot)
                continue;
            if (Join(at, mine))
            {
                _hands.RemoveAt(i);
                Joined++;
                return Done(mine, Did.Left);
            }
            if (at.Filled < at.Room)
            {
                _hands.RemoveAt(i);
                at.Slots.Add(mine);
                return Done(mine, Did.Left);
            }
            if (!IsOnlyBringing)
            {
                foreach (Item other in Plan.OutOfPlace(spot))
                {
                    int home = Plan.HomeOf(other);
                    if (home < 0 || OutOfReach.Contains(home))
                        continue;
                    at.Slots.Remove(other);
                    at.Slots.Add(mine);
                    _hands[i] = (other, spot);
                    return Done(mine, Did.Swapped);
                }
            }
            _full.Add(spot);
            break;
        }
        if (_hands.Count >= Most || IsOnlyBringing)
            return Did.Nothing;

        // what goes with something that is already in the hands comes first, and then whatever has the nearest chest
        Item? best = null;
        float least = float.MaxValue;
        foreach (Item thing in Plan.OutOfPlace(spot))
        {
            int home = Plan.HomeOf(thing);
            if (home < 0 || OutOfReach.Contains(home) || _full.Contains(home))
                continue;
            float far = Vector2.Distance(at.Tile, Plan.Spots[home].Tile);
            foreach (var (other, _) in _hands)
            {
                if (Plan.HomeOf(other) == home)
                {
                    far -= 1000f;
                    break;
                }
            }
            if (far < least)
                (best, least) = (thing, far);
        }
        if (best == null)
            return Did.Nothing;
        at.Slots.Remove(best);
        _full.Remove(spot);
        _hands.Add((best, spot));
        return Done(best, Did.Took);
    }

    private Did Done(Item thing, Did what)
    {
        Last = thing;
        if (what != Did.Took)
            Moved++;
        return what;
    }

    /// <summary>Puts something with its own. True when all of it has fit there.</summary>
    private static bool Join(TidyPlan.Spot at, Item thing)
    {
        foreach (Item other in at.Things)
        {
            if (other.Stack >= other.maximumStackSize() || !other.canStackWith(thing))
                continue;
            int left = other.addToStack(thing);
            if (left <= 0)
                return true;
            thing.Stack = left;
        }
        return false;
    }

    /// <summary>The last thing before closing a chest: what is the same is joined, and everything goes in order.</summary>
    internal void Arrange(int spot)
    {
        Joined += TidySorter.Arrange(Plan.Spots[spot].Slots);
        _arranged.Add(spot);
    }

    /// <summary>Picks up one of the things that are on the ground around a tile.</summary>
    internal bool PickUp(Vector2 tile)
    {
        if (_hands.Count >= Most)
            return false;
        foreach (var (what, where) in TidyGround.In(Ground))
        {
            if (Vector2.Distance(where, tile) > ArmsLength || TidyGround.See(what) is not { } seen || !HasRoomFor(seen) || TidyGround.Take(Ground, what) is not { } thing)
                continue;
            _hands.Add((thing, -1));
            PickedUp++;
            Done(thing, Did.Took);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ whatever happens
    /// <summary>
    /// Everything in the hands goes back into a chest right now: its own, the one it came out of, or any with room. If there
    /// is none in the whole farm, the mayor keeps it in his box of lost things.
    /// </summary>
    internal void LetGo()
    {
        if (_hands.Count == 0)
            return;
        var all = new List<(Item Thing, int From)>(_hands);
        _hands.Clear();
        foreach (var (thing, from) in all)
            PutAway(thing, from);
    }

    private void PutAway(Item thing, int from)
    {
        int home = Plan.HomeOf(thing);
        if (home >= 0 && Fits(Plan.Spots[home], thing) || from >= 0 && Fits(Plan.Spots[from], thing))
            return;
        foreach (TidyPlan.Spot spot in Plan.Spots)
        {
            if (Fits(spot, thing))
                return;
        }
        foreach (GameLocation place in TidyPlaces.Of(Game1.MasterPlayer))
        {
            if (ReferenceEquals(place, Place) || !TidyPlan.HasChests(place))
                continue;
            foreach (TidyPlan.Spot spot in TidyPlan.Of(place).Spots)
            {
                if (!spot.IsFridge && Fits(spot, thing, place))
                    return;
            }
        }
        Game1.player.team.returnedDonations.Add(thing);
        Game1.player.team.newLostAndFoundItems.Value = true;
    }

    private bool Fits(TidyPlan.Spot at, Item thing) => Fits(at, thing, Place);

    /// <summary>Puts all of a thing in a chest, if it is still there and nobody has it open.</summary>
    private static bool Fits(TidyPlan.Spot at, Item thing, GameLocation place)
    {
        if (at.IsBusy || !at.IsThere(place))
            return false;
        at.Chest.clearNulls();
        if (Join(at, thing))
            return true;
        if (at.Filled >= at.Room)
            return false;
        at.Slots.Add(thing);
        return true;
    }
}
