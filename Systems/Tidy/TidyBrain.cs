using System;
using System.Collections.Generic;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// Decides which chest each group of things belongs in. It thinks like somebody who has to carry everything by hand: what is
/// already in its place stays there, what goes together ends up together, and a chest is never filled up to the lid. It only
/// knows numbers, so it can be tried without the game.
/// </summary>
internal static class TidyBrain
{
    // what each thing costs, in stacks carried from one chest to another
    private const float Mix = 14f, Open = 3f, Over = 90f, Tight = 1f, Habit = 9f, HabitEach = 0.5f, Strange = 2f;
    private const int Rounds = 400, Pieces = 24;

    /// <summary>A chest, as it is seen from outside.</summary>
    internal sealed class Box
    {
        /// <summary>How many slots it has.</summary>
        internal int Room = 36;
        /// <summary>How many slots each group takes in it now.</summary>
        internal readonly int[] Has = new int[TidyKinds.Count];
        /// <summary>The groups that the farmer wants in it. They are not discussed.</summary>
        internal readonly bool[] Said = new bool[TidyKinds.Count];
        /// <summary>The groups that it was given another day.</summary>
        internal readonly bool[] Used = new bool[TidyKinds.Count];
        /// <summary>How much something around it calls for a group: less than zero, it is a good place; more, it is a bad one.</summary>
        internal readonly float[] Lean = new float[TidyKinds.Count];

        internal bool IsEmpty => Array.TrueForAll(Has, static slots => slots == 0);
        internal bool HasHabits => Array.IndexOf(Used, true) >= 0 || Array.IndexOf(Said, true) >= 0;
    }

    /// <summary>A group, or a piece of it when it does not fit in one chest.</summary>
    private sealed class Part
    {
        internal int Kind, Slots, At = -1;
        internal bool IsFixed;

        internal Part Copy() => (Part)MemberwiseClone();
    }

    /// <summary>
    /// The chests of every group, by their number: usually one, more when there is too much of something, and none for the
    /// groups there is nothing of.
    /// </summary>
    /// <param name="need">How many slots each group will take once its stacks are joined.</param>
    internal static List<int>[] Assign(IReadOnlyList<Box> boxes, int[] need)
    {
        var homes = new List<int>[TidyKinds.Count];
        for (int kind = 0; kind < homes.Length; kind++)
            homes[kind] = new List<int>();
        List<Part> parts = boxes.Count == 0 ? new() : Split(boxes, need);
        if (parts.Count == 0)
            return homes;

        var used = new bool[TidyKinds.Count];
        foreach (Box box in boxes)
        {
            for (int kind = 0; kind < used.Length; kind++)
                used[kind] |= box.Used[kind];
        }

        List<Part>? best = null;
        float least = float.MaxValue;
        for (int way = 0; way < 3; way++)
        {
            List<Part> idea = parts.ConvertAll(static part => part.Copy());
            Begin(boxes, idea, used, way);
            Improve(boxes, idea, used);
            // what is left over from a full chest looks for another one on its own
            for (int piece = 0; piece < Pieces && Cut(boxes, idea); piece++)
                Improve(boxes, idea, used);
            float cost = Total(boxes, idea, used);
            if (cost < least - 0.001f)
                (best, least) = (idea, cost);
        }
        foreach (Part part in best!)
        {
            if (!homes[part.Kind].Contains(part.At))
                homes[part.Kind].Add(part.At);
        }
        foreach (List<int> home in homes)
            home.Sort();
        return homes;
    }

    /// <summary>What does not fit in the largest chest, with some air, goes in several. What the farmer decided is already in its place.</summary>
    private static List<Part> Split(IReadOnlyList<Box> boxes, int[] need)
    {
        int most = 1;
        foreach (Box box in boxes)
            most = Math.Max(most, box.Room - Spare(box));
        var parts = new List<Part>();
        var load = new int[boxes.Count];
        for (int kind = 0; kind < need.Length; kind++)
        {
            int left = need[kind];
            for (int box = 0; box < boxes.Count && left > 0; box++)
            {
                int slots = Math.Min(left, boxes[box].Room - load[box]);
                if (!boxes[box].Said[kind] || slots <= 0)
                    continue;
                parts.Add(new Part { Kind = kind, Slots = slots, At = box, IsFixed = true });
                load[box] += slots;
                left -= slots;
            }
            for (; left > 0; left -= most)
                parts.Add(new Part { Kind = kind, Slots = Math.Min(left, most) });
        }
        return parts;
    }

    /// <summary>The slots that are better left empty, so the next harvest has somewhere to go.</summary>
    private static int Spare(Box box) => Math.Min(4, box.Room / 9);

    /// <summary>If a chest has more than what fits, a piece of the largest group in it becomes one more thing to place.</summary>
    private static bool Cut(IReadOnlyList<Box> boxes, List<Part> parts)
    {
        for (int box = 0; box < boxes.Count; box++)
        {
            int load = 0;
            Part? largest = null;
            foreach (Part part in parts)
            {
                if (part.At != box)
                    continue;
                load += part.Slots;
                if (!part.IsFixed && part.Slots > 1 && (largest == null || part.Slots > largest.Slots))
                    largest = part;
            }
            int over = load - boxes[box].Room;
            if (over <= 0 || largest == null)
                continue;
            int piece = Math.Min(over, largest.Slots - 1);
            largest.Slots -= piece;
            parts.Add(new Part { Kind = largest.Kind, Slots = piece, At = box });
            return true;
        }
        return false;
    }

    /// <summary>A first idea, from three points of view: the largest groups first, the ones that are most at home first, or everything where most of it is.</summary>
    private static void Begin(IReadOnlyList<Box> boxes, List<Part> parts, bool[] used, int way)
    {
        var order = new List<Part>();
        foreach (Part part in parts)
        {
            if (!part.IsFixed)
                order.Add(part);
        }
        var weight = new Dictionary<Part, int>();
        foreach (Part part in order)
        {
            int most = 0;
            foreach (Box box in boxes)
                most = Math.Max(most, Math.Min(box.Has[part.Kind], part.Slots));
            weight[part] = way == 0 ? part.Slots : most;
        }
        var place = new Dictionary<Part, int>();
        for (int i = 0; i < parts.Count; i++)
            place[parts[i]] = i;
        order.Sort((a, b) => weight[a] != weight[b] ? weight[b].CompareTo(weight[a]) : place[a].CompareTo(place[b]));

        foreach (Part part in order)
        {
            float least = float.MaxValue;
            int to = 0;
            for (int box = 0; box < boxes.Count; box++)
            {
                float cost = way == 2 ? -boxes[box].Has[part.Kind] + (Shares(parts, part, box) ? 40f : 0f) : CostOf(boxes, parts, used, part, box);
                if (cost < least - 0.001f)
                    (least, to) = (cost, box);
            }
            part.At = to;
        }
    }

    /// <summary>Whether another piece of the same group is already in that chest.</summary>
    private static bool Shares(List<Part> parts, Part part, int box) => parts.Exists(other => !ReferenceEquals(other, part) && other.At == box && other.Kind == part.Kind);

    /// <summary>Changes one group of chest, or two for each other, while it gets better.</summary>
    private static void Improve(IReadOnlyList<Box> boxes, List<Part> parts, bool[] used)
    {
        for (int round = 0; round < Rounds; round++)
        {
            float gain = -0.01f;
            Part? first = null, second = null;
            int to = -1;
            for (int i = 0; i < parts.Count; i++)
            {
                Part a = parts[i];
                if (a.IsFixed)
                    continue;
                int was = a.At;
                float before = CostOf(boxes, parts, used, a, was);
                for (int box = 0; box < boxes.Count; box++)
                {
                    if (box == was)
                        continue;
                    float change = CostOf(boxes, parts, used, a, box) - before;
                    if (change < gain)
                        (gain, first, second, to) = (change, a, null, box);
                }
                for (int j = i + 1; j < parts.Count; j++)
                {
                    Part b = parts[j];
                    int other = b.At;
                    if (b.IsFixed || other == was || a.Kind == b.Kind)
                        continue;
                    a.At = -1;
                    float now = before + CostOf(boxes, parts, used, b, other);
                    b.At = -1;
                    float then = CostOf(boxes, parts, used, a, other);
                    a.At = other;
                    then += CostOf(boxes, parts, used, b, was);
                    (a.At, b.At) = (was, other);
                    if (then - now < gain)
                        (gain, first, second, to) = (then - now, a, b, other);
                }
            }
            if (first == null)
                return;
            if (second != null)
                second.At = first.At;
            first.At = to;
        }
    }

    private static float Total(IReadOnlyList<Box> boxes, List<Part> parts, bool[] used)
    {
        // one after the other, each with those that are already there: every pair is counted once
        float cost = 0f;
        var so = new List<Part>(parts.Count);
        foreach (Part part in parts)
        {
            cost += CostOf(boxes, so, used, part, part.At);
            so.Add(part);
        }
        return cost;
    }

    /// <summary>What it costs to have a group in a chest, with the others where they are now.</summary>
    private static float CostOf(IReadOnlyList<Box> boxes, List<Part> parts, bool[] used, Part what, int where)
    {
        Box box = boxes[where];
        int load = 0, kin = 0;
        float cost = 0f;
        foreach (Part other in parts)
        {
            if (other.At != where || ReferenceEquals(other, what))
                continue;
            load += other.Slots;
            if (other.Kind == what.Kind)
                kin += other.Slots;
            else
                cost += Mix * TidyKinds.Distance((TidyKind)what.Kind, (TidyKind)other.Kind) * Math.Min(1f, 0.35f + 0.13f * Math.Min(what.Slots, other.Slots));
        }

        // what has to be carried here
        cost += what.Slots - Math.Clamp(box.Has[what.Kind] - kin, 0, what.Slots);

        // the room there is
        cost += Fullness(box, load + what.Slots) - Fullness(box, load);
        if (load == 0 && box.IsEmpty)
            cost += Open;

        // where it was given a place another day, and what is around
        if (box.Used[what.Kind])
            cost -= Habit + HabitEach * what.Slots;
        else if (used[what.Kind])
            cost += Habit;
        else if (box.HasHabits)
            cost += Strange;
        return cost + box.Lean[what.Kind];
    }

    private static float Fullness(Box box, int load) => Math.Max(0, load - box.Room) * Over + Math.Max(0, load - box.Room + Spare(box)) * Tight;
}
