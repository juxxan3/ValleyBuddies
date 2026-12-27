using System;
using System.Collections.Generic;
using System.Linq;
using ValleyBuddies.Systems.Air.Engine;
using Drop = ValleyBuddies.Systems.Air.Engine.Relief.Drop;
using Spot = ValleyBuddies.Systems.Air.Land.Survey.Spot;
using Stamp = ValleyBuddies.Systems.Air.Land.Survey.Stamp;

namespace ValleyBuddies.Systems.Air.Land;

/// <summary>
/// Finds out which tiles of a map are the same thing: a house, a tree, a bench. Nobody wrote it down anywhere, but it can be worked
/// out from the sheets they come from, from their colors and from how they touch each other.
/// </summary>
internal sealed class Sorter
{
    /// <summary>Tiles that go together.</summary>
    internal sealed class Group
    {
        public readonly List<Spot> Spots = new();
        public int X0 = int.MaxValue, X1 = -1, Y0 = int.MaxValue, Foot;

        /// <summary>It has tiles where nobody can walk, and tiles that people pass behind.</summary>
        public bool Base, Front;

        private int _leaves;

        /// <summary>The group that took its tiles, if any did.</summary>
        internal Group? Into;

        public int Wide => X1 - X0 + 1;
        public int Tall => Foot - Y0;
        public bool Leafy => _leaves * 2 > Spots.Count;

        public Group()
        {
        }

        public Group(IEnumerable<Spot> spots)
        {
            foreach (Spot spot in spots)
                Take(spot);
        }

        public void Take(in Spot spot)
        {
            Spots.Add(spot);
            Base |= spot.Layer == 1;
            Front |= spot.Layer >= 2;
            _leaves += spot.Stamp.Leafy ? 1 : 0;
            X0 = Math.Min(X0, spot.X);
            X1 = Math.Max(X1, spot.X);
            Y0 = Math.Min(Y0, spot.Y);
            Foot = Math.Max(Foot, spot.Y + 1);
        }

        internal void Take(Group other)
        {
            foreach (Spot spot in other.Spots)
                Take(spot);
            other.Spots.Clear();
            other.Into = this;
        }

        internal Group Now()
        {
            Group now = this;
            while (now.Into != null)
                now = now.Into;
            return now;
        }
    }

    /// <summary>How two groups touch each other: along how many tiles, and how much their colors have in common where they do.</summary>
    private readonly record struct Contact(int Count, float Kin);

    /// <summary>From here on, two tiles were painted with the same colors.</summary>
    private const float Alike = 0.45f;

    private readonly List<Spot> _spots;
    private readonly int _cols, _rows;

    /// <summary>The tiles of each place of the map, and the group of each tile.</summary>
    private readonly List<int>?[] _cells;
    private readonly Group[] _of;
    private readonly Dictionary<(Stamp, Stamp), float> _kin = new();

    private Sorter(List<Spot> spots, int cols, int rows)
    {
        (_spots, _cols, _rows) = (spots, cols, rows);
        _cells = new List<int>?[cols * rows];
        _of = new Group[spots.Count];
        for (int k = 0; k < spots.Count; k++)
            (_cells[spots[k].Y * cols + spots[k].X] ??= new List<int>(2)).Add(k);
    }

    /// <param name="maybe">Tiles that look like ground but may be a piece of a wall. The ones that are leave the list.</param>
    /// <param name="ground">Which groups are part of the ground, so nobody else takes them.</param>
    public static List<Group> Of(List<Spot> spots, List<Spot> maybe, int cols, int rows, Predicate<Group> ground)
    {
        var sorter = new Sorter(spots, cols, rows);
        List<Group> groups = sorter.ByDrawing();
        sorter.ByColor();
        sorter.ByTouch();
        if (maybe.Count > 0)
            sorter.ByHole(groups, maybe);
        sorter.ByRest(groups, ground);
        groups.RemoveAll(static each => each.Spots.Count == 0);
        return groups;
    }

    private List<int>? At(int x, int y) => x >= 0 && y >= 0 && x < _cols && y < _rows ? _cells[y * _cols + x] : null;

    private float Kin(Stamp a, Stamp b)
    {
        if (!_kin.TryGetValue((a, b), out float kin))
            _kin[(a, b)] = kin = a.Kin(b);
        return kin;
    }

    /// <summary>Makes one group out of two, unless it would be too big to be a single thing.</summary>
    private static void Join(Group first, Group second)
    {
        Group a = first.Now(), b = second.Now();
        if (a == b || a.Leafy || b.Leafy)
            return;
        if (Math.Max(a.X1, b.X1) - Math.Min(a.X0, b.X0) > 24 || Math.Max(a.Foot, b.Foot) - Math.Min(a.Y0, b.Y0) > 18)
            return;
        if (a.Spots.Count >= b.Spots.Count)
            a.Take(b);
        else
            b.Take(a);
    }

    /// <summary>Two tiles next to each other on the map that are also so in their sheet came from the same drawing.</summary>
    private List<Group> ByDrawing()
    {
        var parent = new int[_spots.Count];
        for (int k = 0; k < parent.Length; k++)
            parent[k] = k;

        int Root(int k)
        {
            while (parent[k] != k)
                k = parent[k] = parent[parent[k]];
            return k;
        }

        for (int k = 0; k < parent.Length; k++)
        {
            Spot spot = _spots[k];
            Stamp a = spot.Stamp;
            foreach (int n in At(spot.X + 1, spot.Y) ?? Enumerable.Empty<int>())
            {
                Stamp b = _spots[n].Stamp;
                // (a tree that was painted next to a house and that somebody planted right there is still a tree)
                bool isOther = a.Leafy != b.Leafy && !(a.Goes(Drop.East) && b.Goes(Drop.West));
                if (b.Sheet == a.Sheet && b.Row == a.Row && !isOther && (b.Col == a.Col + 1 || b.Col == a.Col && _spots[n].Order == spot.Order))
                    parent[Root(n)] = Root(k);
            }
            foreach (int n in At(spot.X, spot.Y + 1) ?? Enumerable.Empty<int>())
            {
                Stamp b = _spots[n].Stamp;
                if (b.Sheet == a.Sheet && b.Col == a.Col && b.Row == a.Row + 1)
                    parent[Root(n)] = Root(k);
            }
        }
        var by = new Dictionary<int, Group>();
        for (int k = 0; k < parent.Length; k++)
        {
            int root = Root(k);
            if (!by.TryGetValue(root, out Group? group))
                by[root] = group = new Group();
            group.Take(_spots[k]);
            _of[k] = group;
        }
        return by.Values.ToList();
    }

    /// <summary>Two tiles that touch each other and were painted with the same colors are the same wall, or the same roof.</summary>
    private void ByColor()
    {
        void Look(int k, List<int>? there, Drop side, Drop back)
        {
            Stamp a = _spots[k].Stamp;
            if (there == null || a.Leafy || !a.Solid)
                return;
            foreach (int n in there)
            {
                Stamp b = _spots[n].Stamp;
                if (b.Leafy || !b.Solid || !a.Goes(side) && !b.Goes(back) || _of[k].Now() == _of[n].Now())
                    continue;
                if (Kin(a, b) >= Alike && !IsBehind(_of[k].Now(), _of[n].Now()) && !IsBehind(_of[n].Now(), _of[k].Now()))
                    Join(_of[k], _of[n]);
            }
        }

        for (int k = 0; k < _spots.Count; k++)
        {
            Look(k, At(_spots[k].X + 1, _spots[k].Y), Drop.East, Drop.West);
            Look(k, At(_spots[k].X, _spots[k].Y + 1), Drop.South, Drop.North);
        }
    }

    /// <summary>Then, the ones whose drawings go on from one to the other, like the walls and the roofs of a big house.</summary>
    private void ByTouch()
    {
        // the first one to the left of the second one, or on top of it
        Dictionary<(Group, Group), Contact> beside = new(), stacked = new();
        var seen = new HashSet<(Group, Group)>();

        void Touch(Dictionary<(Group, Group), Contact> touches, List<int> here, List<int>? there, Drop side, Drop back)
        {
            if (there == null)
                return;
            seen.Clear();
            foreach (int k in here)
            {
                foreach (int n in there)
                {
                    Group a = _of[k].Now(), b = _of[n].Now();
                    Stamp p = _spots[k].Stamp, q = _spots[n].Stamp;
                    if (a == b || p.Leafy || q.Leafy || !p.Solid || !q.Solid || !p.Goes(side) || !q.Goes(back) || !seen.Add((a, b)))
                        continue;
                    Contact old = touches.GetValueOrDefault((a, b));
                    touches[(a, b)] = new Contact(old.Count + 1, Math.Max(old.Kin, Kin(p, q)));
                }
            }
        }

        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                if (At(x, y) is not { } here)
                    continue;
                Touch(beside, here, At(x + 1, y), Drop.East, Drop.West);
                Touch(stacked, here, At(x, y + 1), Drop.South, Drop.North);
            }
        }

        // a fence that ends at a house, or that passes behind the tip of its roof, only touches it in one or two tiles
        var pairs = beside.Where(static each => each.Value.Count >= 3 && Math.Min(each.Key.Item1.Tall, each.Key.Item2.Tall) <= each.Value.Count * 2)
            .Concat(stacked.Where(static each => IsOnTop(each.Key.Item1, each.Key.Item2, each.Value)));
        foreach (((Group first, Group second), Contact _) in pairs.OrderByDescending(static each => each.Value.Count).ToList())
        {
            if (!IsBehind(first.Now(), second.Now()) && !IsBehind(second.Now(), first.Now()))
                Join(first, second);
        }
    }

    /// <summary>
    /// Whether the first group stands on its own ground further back than the second one, like the fence of the garden behind a house.
    /// On the map its drawing touches the roof, but it ends before the ground of the house begins: a wall would go on until there.
    /// </summary>
    private bool IsBehind(Group back, Group front)
    {
        if (!back.Base || !front.Base || back.Y0 >= front.Foot)
            return false;
        // the first row of ground that the one in front takes in each column and, before it, the last one of the other
        var first = new Dictionary<int, int>();
        foreach (Spot spot in front.Spots)
        {
            if (spot.Layer == 1 && (!first.TryGetValue(spot.X, out int y) || spot.Y < y))
                first[spot.X] = spot.Y;
        }
        var last = new Dictionary<int, Spot>();
        foreach (Spot spot in back.Spots)
        {
            if (spot.Layer == 1 && first.TryGetValue(spot.X, out int y) && spot.Y < y && (!last.TryGetValue(spot.X, out Spot old) || old.Y < spot.Y))
                last[spot.X] = spot;
        }
        int apart = 0;
        foreach (Spot spot in last.Values)
            apart += spot.Stamp.Ends || IsCovered(spot, front) || first[spot.X] - spot.Y > 1 && !GoesOn(spot, front) ? 1 : 0;
        return apart * 2 > last.Count;
    }

    /// <summary>Whether a group has something drawn over a tile, in its same place, as a roof over what is behind it.</summary>
    private bool IsCovered(in Spot spot, Group by)
    {
        foreach (int n in At(spot.X, spot.Y) ?? Enumerable.Empty<int>())
        {
            if (_spots[n].Layer > 1 && _spots[n].Stamp.Solid && _of[n].Now() == by)
                return true;
        }
        return false;
    }

    /// <summary>Whether a group has, right under a tile, another one with its colors.</summary>
    private bool GoesOn(in Spot spot, Group into)
    {
        foreach (int n in At(spot.X, spot.Y + 1) ?? Enumerable.Empty<int>())
        {
            if (_of[n].Now() == into && Kin(spot.Stamp, _spots[n].Stamp) >= Alike)
                return true;
        }
        return false;
    }

    private static bool IsOnTop(Group a, Group b, Contact touch)
    {
        int narrow = Math.Min(a.Wide, b.Wide);
        return Math.Max(a.Wide, b.Wide) >= 3 && touch.Count >= narrow * (touch.Count >= 2 ? 0.6f : 1f) && (touch.Count >= 3 || touch.Kin >= 0.2f) && !IsBefore(a, b, touch.Count);
    }

    /// <summary>Whether one of them is something low that is in front of the other, like a flower bed in front of its wall.</summary>
    private static bool IsBefore(Group a, Group b, int contact)
    {
        (Group back, Group low) = a.Foot < b.Foot ? (a, b) : (b, a);
        return back.Base && !low.Front && low.Y0 + low.Foot >= back.Foot * 2 - 2 && contact < back.Wide * 0.75f;
    }

    /// <summary>
    /// The plain pieces of a wall are sometimes also used as ground, under the house itself, so nobody knows which ones they are until
    /// here: they are the ones that fill its holes with its own colors.
    /// </summary>
    private void ByHole(List<Group> groups, List<Spot> maybe)
    {
        var loose = new Dictionary<(int, int), List<Spot>>();
        foreach (Spot spot in maybe)
        {
            if (!loose.TryGetValue((spot.X, spot.Y), out List<Spot>? there))
                loose[(spot.X, spot.Y)] = there = new List<Spot>(1);
            there.Add(spot);
        }
        var taken = new HashSet<Spot>();
        foreach (Group group in groups.Where(static each => each.Spots.Count > 0 && each.Base && !each.Leafy && each.Wide >= 3 && each.Tall >= 3))
        {
            var mine = new Dictionary<(int, int), Stamp>();
            int[] tops = Enumerable.Repeat(int.MaxValue, group.Wide).ToArray(), ends = new int[group.Wide], lefts = Enumerable.Repeat(int.MaxValue, group.Tall).ToArray(), rights = new int[group.Tall];
            foreach (Spot spot in group.Spots)
            {
                int i = spot.X - group.X0, j = spot.Y - group.Y0;
                mine[(spot.X, spot.Y)] = spot.Stamp;
                (tops[i], ends[i]) = (Math.Min(tops[i], j), Math.Max(ends[i], j));
                (lefts[j], rights[j]) = (Math.Min(lefts[j], i), Math.Max(rights[j], i));
            }
            (int x0, int y0, int wide, int tall) = (group.X0, group.Y0, group.Wide, group.Tall);
            for (bool more = true; more;)
            {
                more = false;
                for (int j = 0; j < tall; j++)
                {
                    for (int i = 0; i < wide; i++)
                    {
                        (int, int) at = (x0 + i, y0 + j);
                        if (!(j > tops[i] && j < ends[i] || i > lefts[j] && i < rights[j]) || !loose.TryGetValue(at, out List<Spot>? there))
                            continue;
                        foreach (Spot spot in there)
                        {
                            if (taken.Contains(spot) || !Near(spot, mine))
                                continue;
                            taken.Add(spot);
                            group.Take(spot);
                            mine[at] = spot.Stamp;
                            more = true;
                        }
                    }
                }
            }
        }
        if (taken.Count > 0)
            maybe.RemoveAll(taken.Contains);
    }

    /// <summary>Whether any of the four tiles around it has its colors.</summary>
    private bool Near(in Spot spot, Dictionary<(int, int), Stamp> mine)
    {
        for (int k = 0; k < 4; k++)
        {
            if (mine.TryGetValue((spot.X + (k == 0 ? 1 : k == 1 ? -1 : 0), spot.Y + (k == 2 ? 1 : k == 3 ? -1 : 0)), out Stamp? next) && Kin(spot.Stamp, next) >= Alike)
                return true;
        }
        return false;
    }

    /// <summary>At last, whatever is stuck to a house, like a door or a lamp, or rests on it, like a chimney.</summary>
    private void ByRest(List<Group> groups, Predicate<Group> ground)
    {
        // a crown put together with tiles from here and there is still the crown of the tree it touches
        for (int round = 0; round < 3; round++)
        {
            List<Group> trees = groups.Where(static each => each.Spots.Count > 0 && each.Base && each.Front && each.Leafy && each.Wide >= 3 && each.Tall >= 5).ToList();
            foreach (Group piece in groups.Where(static each => each.Spots.Count > 0 && !each.Base && each.Leafy).ToList())
            {
                Group? tree = trees.Find(each => piece.Spots.Count < each.Spots.Count && piece.Spots[0].Stamp.Sheet == each.Spots[0].Stamp.Sheet && piece.X0 >= each.X0 - 1 && piece.X1 <= each.X1 + 1 && piece.Foot < each.Foot && piece.Y0 >= each.Foot - 9 && Meets(piece, each));
                tree?.Take(piece);
            }
        }

        HashSet<Group> floor = groups.Where(each => each.Spots.Count > 0 && ground(each)).ToHashSet();
        for (int round = 0; round < 3; round++)
        {
            List<Group> homes = groups.Where(static each => each.Spots.Count > 0 && each.Base && !each.Leafy && each.Wide >= 3 && each.Tall >= 3).OrderByDescending(static each => each.Spots.Count).ToList();
            foreach (Group small in groups.Where(static each => each.Spots.Count > 0).OrderBy(static each => each.Spots.Count).ToList())
            {
                // nor the last tile of a trunk that the edge of the map cuts
                if (small.Spots.Count == 0 || floor.Contains(small) || small.Y0 == 0 && small.Tall == 1 && !small.Front)
                    continue;
                Group? home = homes.Find(each => each != small && each.Spots.Count > small.Spots.Count && Rests(small, each) && Meets(small, each) && !IsBehind(small, each));
                home?.Take(small);
            }
        }
    }

    private bool Rests(Group small, Group home)
    {
        if (small.X0 < home.X0 || small.X1 > home.X1 || small.Foot > home.Foot || small.Foot < home.Y0)
            return false;
        if (!small.Leafy)
            return small.Y0 >= home.Y0 - 2;
        // the ivy of a house is on it; the top of a tree that is seen over its roof is behind it
        return small.Y0 >= home.Y0 && small.Spots.Count * 4 <= home.Spots.Count && small.Spots.Count(each => At(each.X, each.Y)!.Exists(n => _of[n].Now() == home)) * 2 >= small.Spots.Count;
    }

    /// <summary>Whether two groups have tiles in the same place, or one next to the other.</summary>
    private bool Meets(Group small, Group home)
    {
        foreach (Spot spot in small.Spots)
        {
            for (int k = 0; k < 5; k++)
            {
                foreach (int n in At(spot.X + (k == 1 ? 1 : k == 2 ? -1 : 0), spot.Y + (k == 3 ? 1 : k == 4 ? -1 : 0)) ?? Enumerable.Empty<int>())
                {
                    if (_of[n].Now() == home)
                        return true;
                }
            }
        }
        return false;
    }
}
