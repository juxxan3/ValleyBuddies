using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Land;

/// <summary>
/// Turns a place that has been read into an island. Nobody tells it what each thing is: it works it out from how the map was drawn.
/// It does not touch the game, so it can work while the game goes on.
/// </summary>
internal sealed class Builder
{
    private const int T = Island.T;

    private readonly Survey _from;
    private readonly int _cols, _rows, _wide, _tall;
    private readonly Island _island;
    private readonly Lay[] _lays;

    /// <summary>Which tiles have a thick forest, and which do not have anything at all.</summary>
    private readonly bool[] _canopy, _bare;

    /// <summary>What is left of the map without the empty tiles around it.</summary>
    private Rectangle _body;

    private readonly List<Survey.Spot> _lying = new(), _leaves = new();
    private readonly List<Piece> _pieces = new();
    private readonly Dictionary<(uint[], Rectangle, uint), Picture> _pictures = new();
    private readonly List<(Sprout Sprout, uint[] Art)> _litter = new();
    private int _houses, _loose, _fences;

    /// <summary>The colors of the waves of the game, from the darkest to the lightest.</summary>
    private readonly uint[] _waves = new uint[5];

    private Builder(Survey from)
    {
        _from = from;
        (_cols, _rows) = (from.Cols, from.Rows);
        (_wide, _tall) = (_cols * T, _rows * T);
        _island = new Island(from.Name, _cols, _rows);
        _lays = new Lay[_cols * _rows];
        _canopy = new bool[_cols * _rows];
        _bare = new bool[_cols * _rows];
        Array.Fill(_bare, true);
    }

    /// <summary>How the last island came out, for whoever checks it.</summary>
    public string Report { get; private set; } = "";

    public static Island Build(Survey from) => Build(from, out _);

    public static Island Build(Survey from, out string report)
    {
        var builder = new Builder(from);
        builder.Raise();
        (List<Survey.Spot> standing, List<Survey.Spot> maybe) = builder.Separate();
        builder.Stand(builder.Sort(standing, maybe));
        builder._lying.AddRange(maybe);
        builder.Grow();
        builder.Paint();
        builder.Dress();
        builder.Measure();
        builder.Wrap();
        builder._island.Sort(builder._pieces);
        report = $"houses {builder._houses}, loose {builder._loose}, fences {builder._fences}, lying {builder._lying.Count}, cliffs {builder._lays.Count(static each => each == Lay.Face)}, top {builder._island.High.Max()}, right {builder.Report}, slabs {builder._island.Slabs.Length}, smokes {builder._island.Smokes.Count}, bare {builder._bare.Count(static each => each)}";
        return builder._island;
    }

    private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < _cols && y < _rows;

    private bool IsWet(int x, int y) => Inside(x, y) && _from.Wet[y * _cols + x];

    // ------------------------------------------------------------------ the shape of the ground
    private void Raise()
    {
        var drops = new Relief.Drop[_cols * _rows];
        var floor = new bool[_cols * _rows];
        foreach (Survey.Spot spot in _from.Ground)
        {
            int at = spot.Y * _cols + spot.X;
            floor[at] = true;
            Mark(at, spot);
        }
        foreach (Survey.Spot spot in _from.Above)
        {
            int at = spot.Y * _cols + spot.X;
            Mark(at, spot);
            if (spot.Stamp.Lay == Lay.Edge)
                drops[at] |= spot.Stamp.Open;
        }
        var relief = new Relief(_cols, _rows, _lays, drops, _from.Wet, floor);
        if (relief.Right >= 0.8f)
        {
            _island.High = relief.High;
            _island.Climb = relief.Climb;
        }
        else
        {
            _island.High = new sbyte[_cols * _rows];
            _island.Climb = new sbyte[_cols * _rows];
        }
        Report = relief.Right.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void Mark(int at, in Survey.Spot spot)
    {
        Lay lay = spot.Stamp.Lay;
        if (lay == Lay.Canopy)
            _canopy[at] = true;
        else if (lay is Lay.Face or Lay.Falls || lay == Lay.Stair && _lays[at] is not (Lay.Face or Lay.Falls) || lay == Lay.Edge && _lays[at] == Lay.None)
            _lays[at] = lay;
    }

    // ------------------------------------------------------------------ what lies and what stands
    /// <summary>Takes away what belongs to the ground: rock, steps, edges, thick forests and, unless it turns out to be a piece of a wall, anything that is also used as a floor.</summary>
    private (List<Survey.Spot> Standing, List<Survey.Spot> Maybe) Separate()
    {
        List<Survey.Spot> standing = new(_from.Above.Count), maybe = new();
        foreach (Survey.Spot spot in _from.Above)
        {
            if (spot.Stamp.Lay == Lay.Canopy)
                _leaves.Add(spot);
            else if (spot.Stamp.Lay != Lay.None || spot.Stamp.Faint)
                _lying.Add(spot);
            else
                (spot.Stamp.Floor && spot.Stamp.Full ? maybe : standing).Add(spot);
        }
        return (standing, maybe);
    }

    private List<Sorter.Group> Sort(List<Survey.Spot> spots, List<Survey.Spot>? maybe = null) => Sorter.Of(spots, maybe ?? new List<Survey.Spot>(), _cols, _rows, IsShore);

    /// <summary>Whether something that is only on the ground touches the water: a bank, a pier.</summary>
    private bool IsShore(Sorter.Group group) => !group.Front && group.Spots.Exists(each => IsWet(each.X, each.Y) || IsWet(each.X, each.Y + 1) || IsWet(each.X - 1, each.Y) || IsWet(each.X + 1, each.Y) || IsWet(each.X, each.Y - 1));

    /// <summary>Decides how each group stands.</summary>
    private void Stand(List<Sorter.Group> groups)
    {
        // a tree cut in half by the edge of the map is better gone, with whatever is left of its trunk
        var gone = new HashSet<(int, int)>();
        foreach (Sorter.Group group in groups)
        {
            if (Cut(group))
                gone.UnionWith(group.Spots.Select(static each => ((int)each.X, (int)each.Y)));
        }
        bool Trunk(Sorter.Group group) => gone.Count > 0 && group.Wide <= 3 && group.Tall <= 3 && group.Spots.Exists(each => gone.Contains((each.X, each.Y)) || gone.Contains((each.X, each.Y - 1)));

        foreach (Sorter.Group group in groups)
        {
            if (Cut(group) || Trunk(group))
            {
                // the map as always still has it
                (uint[] art, int left, _, int wide, int tall) = Draw(group.Spots, group.Foot);
                AddLoose(art, left, wide, tall, group.Foot, Only.Map);
                continue;
            }
            if (group.Spots.TrueForAll(static each => each.Stamp.Faint) || IsShore(group))
                _lying.AddRange(group.Spots);
            else if (!StandHouse(group) && !StandRows(group))
                StandLoose(group);
        }
    }

    /// <summary>A drawing of some tiles, that ends at that row.</summary>
    private (uint[] Art, int X0, int Y0, int Wide, int Tall) Draw(IEnumerable<Survey.Spot> spots, int foot)
    {
        List<Survey.Spot> all = spots.OrderBy(static each => each.Order).ToList();
        int x0 = all.Min(static each => each.X), y0 = all.Min(static each => each.Y), wide = all.Max(static each => each.X) - x0 + 1, tall = foot - y0;
        var art = new uint[wide * T * tall * T];
        foreach (Survey.Spot spot in all)
            Stick(art, wide * T, spot.Stamp.Dots, (spot.X - x0) * T, (spot.Y - y0) * T);
        return (art, x0, y0, wide, tall);
    }

    /// <summary>A house has a wall that goes all the way to the ground. What there is in front of it stands on its own.</summary>
    private bool StandHouse(Sorter.Group group)
    {
        if (!group.Base || group.Leafy || group.Wide < 3 || group.Tall < 4 || group.Tall > 22)
            return false;

        if (IsBasin(group))
        {
            _lying.AddRange(group.Spots);
            return true;
        }

        // the leaves of the trees that are behind it, when they were drawn together
        int first = group.Y0;
        while (group.Foot - first > 5 && group.Spots.Where(each => each.Y == first).All(static each => each.Stamp.Leafy))
            first++;
        if (first > group.Y0 + 1)
        {
            _lying.AddRange(group.Spots.Where(each => each.Y < first));
            group = new Sorter.Group(group.Spots.Where(each => each.Y >= first));
        }

        // the low things that are at its sides, like a fence, are not the house, no matter how long they are
        List<Survey.Spot> house = group.Spots.ToList(), apart = new();
        var heights = new int[group.Wide];
        var tops = new int[group.Wide];
        foreach (IGrouping<short, Survey.Spot> column in house.GroupBy(static each => each.X))
        {
            // its longest stretch without holes
            HashSet<int> rows = column.Select(static each => (int)each.Y).ToHashSet(), solid = column.Where(static each => each.Stamp.Solid).Select(static each => (int)each.Y).ToHashSet();
            (int up, int low) = (0, -1);
            for (int end = group.Foot - 1, y = end; y >= group.Y0 - 1; y--)
            {
                if (rows.Contains(y))
                    continue;
                if (end - y > low + 1 - up)
                    (up, low) = (y + 1, end);
                end = y - 1;
            }
            bool thin = solid.Count(each => each >= up && each <= low) * 2 < low + 1 - up;
            (heights[column.Key - group.X0], tops[column.Key - group.X0]) = (thin || group.Foot - low > group.Tall * 0.45f ? 0 : low + 1 - up, up);
        }
        int left = 0, right = heights.Length - 1, most = heights.Max();
        if (most < 3)
            return false;
        while (left < right && heights[left] < most * 0.5f)
            left++;
        while (right > left && heights[right] < most * 0.5f)
            right--;
        if (right - left < 2)
            return false;
        int roof = tops[left..(right + 1)].Where((_, k) => heights[left + k] > 0).Min();
        Leave(each => each.X < group.X0 + left || each.X > group.X0 + right || each.Y < roof || each.Y < tops[each.X - group.X0]);

        // nor what is in front of it
        (uint[] art, int x0, int y0, int wide, int tall) = Draw(house, house.Max(static each => each.Y) + 1);
        int foot = tall;
        bool IsWall() => Filled(art, wide * T, foot * T - 9, foot * T - 1) >= 0.55f && Filled(art, wide * T, (int)(foot * T * 0.62f), foot * T - 3) >= (wide == 3 ? 0.93f : 0.8f);
        while (foot > 3 && !IsWall())
            foot--;
        if (foot < 4 || foot < tall * 0.6f)
            return false;
        int line = y0 + foot;
        Leave(each => each.Y >= line);
        List<Survey.Spot> walls = house.Where(static each => each.Layer == 1).ToList();
        if (walls.Select(static each => each.X).Distinct().Count() < wide * 0.6f)
            return false;
        (art, x0, _, wide, tall) = Draw(house, line);
        // a tall fence or a fountain also reach the ground everywhere, but they are low or full of holes
        float body = MiddleOf(RiseOf(art, wide * T, tall * T));
        if (body < 4.5f && LiesDown(art, wide * T, tall * T, (int)((tall - body) * T)))
        {
            _lying.AddRange(house);
            if (apart.Count > 0)
                Stand(Sort(apart));
            return true;
        }
        if (body < 3.2f || body < 4.5f && Filled(art, wide * T, (int)((tall - body) * T), tall * T) < (body >= 3.8f ? 0.78f : 0.88f))
            return false;
        PutHouse(art, wide * T, tall * T, x0, line, Math.Clamp(Math.Min(line - walls.Min(static each => each.Y), tall * 0.5f), 2f, 7f));
        if (apart.Count > 0)
            Stand(Sort(apart));
        return true;

        void Leave(Predicate<Survey.Spot> goes)
        {
            apart.AddRange(house.Where(each => goes(each)));
            house.RemoveAll(goes);
        }
    }

    /// <summary>Whether it is a fountain: round below and with water in its middle, which nobody would see from the front.</summary>
    private bool IsBasin(Sorter.Group group)
    {
        if (group.Wide is < 5 or > 9 || group.Tall > 9)
            return false;
        (uint[] art, _, _, int wide, int tall) = Draw(group.Spots, group.Foot);
        int w = wide * T, h = tall * T, blue = 0, all = 0, corners = 0;
        const int corner = 6;
        for (int y = h - corner; y < h; y++)
        {
            for (int x = 0; x < corner; x++)
                corners += (art[y * w + x] >> 24 >= 128 ? 1 : 0) + (art[y * w + w - 1 - x] >> 24 >= 128 ? 1 : 0);
        }
        if (corners * 5 > corner * corner * 2 * 2)
            return false;
        for (int y = h / 4; y < h * 3 / 4; y++)
        {
            for (int x = w / 4; x < w * 3 / 4; x++, all++)
            {
                uint c = art[y * w + x];
                blue += c >> 24 >= 128 && (int)(c >> 16 & 255) > (int)(c & 255) + 40 ? 1 : 0;
            }
        }
        // and the same on both sides, which a blue truck with its boxes is not
        int odd = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w / 2; x++)
                odd += art[y * w + x] >> 24 >= 128 != art[y * w + w - 1 - x] >> 24 >= 128 ? 1 : 0;
        }
        return blue * 20 > all * 9 && odd * 100 < w * h * 6;
    }

    /// <summary>Whether something low was drawn as seen from above: a frame with nothing inside, like a flower bed.</summary>
    private static bool LiesDown(uint[] art, int w, int h, int top)
    {
        float Part(int x0, int y0, int x1, int y1)
        {
            int count = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                    count += art[y * w + x] >> 24 >= 128 ? 1 : 0;
            }
            return count / (float)Math.Max(1, (x1 - x0) * (y1 - y0));
        }
        int tall = h - top;
        if (w < 3 * T || tall < 2 * T)
            return false;
        bool isFrame = Part(w / 4, top + tall / 3, w * 3 / 4, h - tall / 3) < 0.35f && Part(w / 4, h - 8, w * 3 / 4, h) > 0.8f && Part(w / 4, top + 2, w * 3 / 4, top + 9) > 0.7f;
        return isFrame;
    }

    /// <summary>
    /// Something that takes several rows of ground without filling them, like the fence of a garden, stands row by row: each stretch,
    /// with whatever it has right above.
    /// </summary>
    private bool StandRows(Sorter.Group group)
    {
        List<Survey.Spot> ground = group.Spots.Where(static each => each.Layer == 1).ToList();
        if (ground.Count == 0)
            return false;
        int top = ground.Min(static each => each.Y), deep = ground.Max(static each => each.Y) + 1 - top;
        var cells = ground.Select(static each => ((int)each.X, (int)each.Y)).ToHashSet();
        bool narrow = group.Wide <= 2 && deep >= 3, open = deep >= 3 && cells.Count < group.Wide * deep * 0.6f;
        if (group.Leafy || !narrow && !open)
            return false;
        var left = group.Spots.ToHashSet();
        // what goes from north to south is seen from the side as the rest of the fence is from the front
        var columns = new List<(uint[] Art, int X, int Wide, int Tall, int Y)>();
        var turns = new List<(int X, int Y)>();
        Picture? front = null;
        int longest = 2;
        foreach (IGrouping<int, (int X, int Y)> row in cells.GroupBy(static each => each.Item2))
        {
            int[] line = row.Select(static each => each.X).OrderBy(static each => each).ToArray();
            for (int k = 0; k < line.Length; k++)
            {
                int x0 = line[k];
                while (k + 1 < line.Length && line[k + 1] == line[k] + 1)
                    k++;
                int x1 = line[k], y = row.Key;
                bool Mine(Survey.Spot each) => each.X >= x0 && each.X <= x1 && (each.Y == y || each.Y == y - 1 && !cells.Contains((each.X, each.Y)));
                List<Survey.Spot> mine = group.Spots.Where(Mine).ToList();
                left.ExceptWith(mine);
                (uint[] art, int from, _, int wide, int tall) = Draw(mine, y + 1);
                if (wide == 1 && (cells.Contains((x0, y - 1)) || cells.Contains((x0, y + 1))))
                {
                    columns.Add((art, from, wide, tall, y));
                    continue;
                }
                _fences++;
                if (wide < 3)
                {
                    AddLoose(art, from, wide, tall, y + 1, isFence: true);
                    continue;
                }
                Picture? seen = PutFence(art, wide * T, tall * T, from, y + 1);
                if (seen != null && wide > longest)
                    (front, longest) = (seen, wide);
                foreach (int x in new[] { x0, x1 })
                {
                    if (cells.Contains((x, y - 1)))
                        turns.Add((x, y));
                }
            }
        }
        StandColumns(columns, turns, front);
        // what hangs over it, like a roof on its posts
        if (left.Count > 0)
            StandLoose(new Sorter.Group(left));
        return true;
    }

    /// <summary>The first and the last column with something drawn, and the first and the last row, all between two columns.</summary>
    private static (int Left, int Right, int Top, int Low) SpanOf(uint[] art, int w, int h, int from, int to)
    {
        (int left, int right, int top, int low) = (to, from, h, 0);
        for (int y = 0; y < h; y++)
        {
            for (int x = from; x < to; x++)
            {
                if (art[y * w + x] >> 24 >= 128)
                    (left, right, top, low) = (Math.Min(left, x), Math.Max(right, x + 1), Math.Min(top, y), Math.Max(low, y + 1));
            }
        }
        return (left, right, top, low);
    }

    /// <summary>Whether something is mostly the color of leaves or of flowers, and not of wood or stone.</summary>
    private static bool IsLeafy(Picture picture) => LeavesOf(picture, 30) > 0.4f;

    /// <summary>How much of a drawing has the color of leaves or of flowers, from 0 to 1.</summary>
    /// <param name="pink">How pink a flower has to be. The petals of the trees in bloom are almost white.</param>
    private static float LeavesOf(Picture picture, int pink)
    {
        int all = 0, leaves = 0;
        foreach (uint c in picture.Art[2])
        {
            if (c >> 24 < 128)
                continue;
            int r = (int)(c & 255), g = (int)(c >> 8 & 255), b = (int)(c >> 16 & 255);
            all++;
            leaves += g > r + 8 && g > b || r > g + pink && b > g + pink * 2 / 3 ? 1 : 0;
        }
        return all == 0 ? 0f : leaves / (float)all;
    }

    /// <summary>
    /// Whether something looks the same from every side, so it can turn to face whoever looks: a pot, a lamp, a tree. What is wide stays
    /// as it is on the map. If it turned too, the fence that one leaves at one's side would end up in the middle of the way.
    /// </summary>
    private static bool Turns(uint[] art, int w, int h, float leaves)
    {
        if (w <= 42)
            return true;
        if (w > 6.6f * T || h < 6)
            return false;
        (int left, int right, _, _) = SpanOf(Crop(art, w, 0, h - 6, w, 6), w, 6, 0, w);
        float foot = (right - left) / (float)w, full = art.Count(static c => c >> 24 >= 128) / (float)art.Length;
        // a row of trunks is low for how wide it is, and a string of lights is almost empty: a tree is neither
        if (leaves > 0.3f && full > 0.28f && h >= w * (w > 50 ? 0.6f : 0.45f) && (h <= 5 * T || foot < 0.7f))
            return true;
        // a palm, a stump or a sign stands on one foot, more or less in the middle
        return foot < 0.55f && Math.Abs(left + right - w) < w * 0.4f && full > 0.1f && h >= w * 0.5f;
    }

    /// <summary>Whether something is almost black. It is the nothing that surrounds some maps, which has no reason to stand up.</summary>
    private static bool IsVoid(Picture picture)
    {
        long light = 0, all = 0;
        foreach (uint c in picture.Art[2])
        {
            if (c >> 24 < 128)
                continue;
            light += (c & 255) + (c >> 8 & 255) + (c >> 16 & 255);
            all++;
        }
        return light < all * 40;
    }

    /// <summary>
    /// Something loose has its feet where they are drawn, not where its tile ends. It turns around its own middle, unless it is wide or it
    /// is a piece of a fence.
    /// </summary>
    private void AddLoose(uint[] art, int x0, int wide, int tall, int foot, Only only = Only.Both, bool isFence = false)
    {
        (int left, int right, int top, int low) = SpanOf(art, wide * T, tall * T, 0, wide * T);
        if (right <= left || low <= top)
            return;
        int w = right - left;
        uint[] drawn = Crop(art, wide * T, left, 0, w, low);
        float at = x0 + left / (float)T, feet = foot - (tall * T - low) / (float)T;
        var picture = new Picture(drawn, w, low);
        if (w > 2 * T && IsVoid(picture))
        {
            if (only == Only.World)
                return;
            only = Only.Map;
        }
        float leaves = LeavesOf(picture, 12);
        if (isFence && w > T || !Turns(drawn, w, low, leaves))
            AddFlat(drawn, w, low, at, feet, only);
        else
            Add(new Piece { Art = picture, Only = only, Sway = low - top >= 2 * T && leaves > 0.4f, X = at + w / 2f / T, Foot = feet, Half = w / 2f / T, High = low / (float)T });
    }

    /// <summary>
    /// Something flat that always faces south. If it is long it goes in stretches: each one has its own middle, so the part that is still
    /// ahead does not disappear when the middle of the whole is left behind.
    /// </summary>
    private void AddFlat(uint[] art, int w, int h, float x0, float foot, Only only = Only.Both)
    {
        const int stretch = 3 * T;
        for (int from = 0; from < w;)
        {
            int wide = w - from < stretch * 3 / 2 ? w - from : stretch;
            (int left, int right, _, _) = SpanOf(art, w, h, from, from + wide);
            if (right > left)
                Add(new Piece { Art = new Picture(Crop(art, w, left, 0, right - left, h), right - left, h), Shape = Shape.Fence, Only = only, X = x0 + (left + right) / 2f / T, Foot = foot, Half = (right - left) / 2f / T, High = h / (float)T });
            from += wide;
        }
    }

    /// <summary>
    /// A fence that goes from west to east. The posts at its ends sometimes reach lower than the rest: those are its sides, that come
    /// towards whoever looks at the map.
    /// </summary>
    /// <returns>How a tile of it is seen from the front.</returns>
    private Picture? PutFence(uint[] art, int w, int h, float x0, float foot)
    {
        int n = w / T;
        var spans = new (int Left, int Right, int Top, int Low)[n];
        for (int k = 0; k < n; k++)
            spans[k] = SpanOf(art, w, h, k * T, (k + 1) * T);
        (int Left, int Right, int Top, int Low)[] drawn = spans.Where(static each => each.Low > 0).ToArray();
        if (drawn.Length == 0)
            return null;
        int line = drawn.Select(static each => each.Low).OrderBy(static each => each).ElementAt(drawn.Length / 2), top = drawn.Select(static each => each.Top).OrderBy(static each => each).ElementAt(drawn.Length / 2);
        if (line - top < 4)
            return null;
        float behind = foot - (h - line) / (float)T;
        AddFlat(Crop(art, w, 0, 0, w, line), w, line, x0, behind);
        int middle = Array.FindIndex(spans, n / 2, each => each.Low > 0 && Math.Abs(each.Low - line) < 5);
        uint[] tile = Crop(art, w, Math.Max(0, middle < 0 ? n / 2 : middle) * T, top, T, line - top);
        for (int k = 0; k < n; k++)
        {
            int more = spans[k].Low - line;
            if (more < 6)
                continue;
            (int left, int right, _, _) = SpanOf(Crop(art, w, k * T, line, T, more), T, more, 0, T);
            if (right <= left)
                continue;
            int wide = right - left;
            var side = new uint[more * (line - top)];
            for (int y = 0; y < line - top; y++)
            {
                for (int x = 0; x < more; x++)
                    side[y * more + x] = tile[y * T + x % T];
            }
            Add(new Piece { Art = new Picture(Crop(art, w, k * T + left, line, wide, more), wide, more), Roof = new Picture(side, more, line - top), Shape = Shape.Side, X = x0 + k + (left + right) / 2f / T, Foot = behind + more / (float)T, Half = wide / 2f / T, High = more / (float)T, Deep = more / (float)T });
        }
        return new Picture(tile, T, line - top);
    }

    /// <summary>The parts of a fence that go from north to south.</summary>
    /// <param name="turns">Where they arrive at another part that goes from west to east.</param>
    /// <param name="front">How it is seen from the front, if any part of it is.</param>
    private void StandColumns(List<(uint[] Art, int X, int Wide, int Tall, int Y)> columns, List<(int X, int Y)> turns, Picture? front)
    {
        // a row of loose posts has air between them; a fence is drawn from its first dot to the last one
        var whole = new HashSet<(int, int)>();
        foreach ((uint[] art, int x, int wide, int tall, int y) in columns)
        {
            int rows = 0;
            for (int j = (tall - 1) * T; j < tall * T; j++)
                rows += SpanOf(Crop(art, wide * T, 0, j, wide * T, 1), wide * T, 1, 0, wide * T).Low;
            if (rows >= T - 2)
                whole.Add((x, y));
        }
        foreach ((uint[] art, int x, int wide, int tall, int y) in columns)
        {
            _fences++;
            (int left, int right, int top, int low) = SpanOf(art, wide * T, tall * T, 0, wide * T);
            if (right <= left)
                continue;
            float at = x + (left + right) / 2f / T;
            bool joined = whole.Contains((x, y)) && (whole.Contains((x, y - 1)) || whole.Contains((x, y + 1)) || turns.Contains((x, y + 1)));
            Picture? side = !joined ? null : front ?? (right - left > 9 ? new Picture(Crop(art, wide * T, 0, top, wide * T, low - top), wide * T, low - top) : null);
            if (side == null)
            {
                AddLoose(art, x, wide, tall, y + 1);
                if (joined)
                    Add(new Piece { Art = RailOf(art, wide * T, left, right, top, low), Roof = RailOf(art, wide * T, left, right, top, low), Shape = Shape.Side, Only = Only.World, X = at, Foot = y + 1f, Half = 0.1f, High = (low - top) / (float)T, Deep = 1f });
                continue;
            }
            int w = right - left;
            Add(new Piece { Art = new Picture(Crop(art, wide * T, left, 0, w, tall * T), w, tall * T), Roof = side, Shape = Shape.Side, X = at, Foot = y + 1f, Half = w / 2f / T, High = tall, Deep = 1f });
            if (turns.Contains((x, y + 1)))
                Add(new Piece { Art = side, Roof = side, Shape = Shape.Side, Only = Only.World, X = at, Foot = y + 2f, Half = 0.1f, High = side.Tall[0] / (float)T, Deep = 1f });
        }
    }

    /// <summary>Two rails with the color of the posts that they join.</summary>
    private static Picture RailOf(uint[] art, int w, int left, int right, int top, int low)
    {
        int h = Math.Clamp(low - top, 8, 2 * T);
        var rail = new uint[T * h];
        uint wood = art[(top + low) / 2 * w + (left + right) / 2];
        wood = wood >> 24 >= 128 ? wood | Ink.Solid : Ink.Of(140, 92, 56);
        foreach (int from in new[] { h * 3 / 10, h * 6 / 10 })
        {
            for (int j = 0; j < 4; j++)
            {
                for (int x = 0; x < T; x++)
                    rail[(from + j) * T + x] = Ink.Shade(wood, j == 0 ? 256 : j == 3 ? 130 : 220) | Ink.Solid;
            }
        }
        return new Picture(rail, T, h);
    }

    private void StandLoose(Sorter.Group group)
    {
        int w = group.Wide, h = group.Tall;
        // a full tile of grass on its own is the edge of a hill
        bool turf = w == 1 && h == 1 && group.Spots.Exists(static each => each.Stamp.Dots.Count(static c => c >> 24 >= 128) >= 250 && IsLeafy(new Picture(each.Stamp.Dots, T, T)));
        if (turf || !group.Front && (h > 2 || w > 6) || !group.Base && h == 1 || h > 16)
        {
            _lying.AddRange(group.Spots);
            return;
        }

        // the tops of a row of trees, in pieces, so each one faces whoever looks
        int part = !group.Base && w > 6 && h > 2 ? 4 : w, feet = group.Spots.Where(each => each.Layer == 1 && each.Y >= group.Foot - 1).Select(static each => each.X).Distinct().Count();
        for (int x0 = group.X0; x0 <= group.X1; x0 += part)
        {
            List<Survey.Spot> mine = part == w ? group.Spots : group.Spots.Where(each => each.X >= x0 && each.X < x0 + part).ToList();
            if (mine.Count == 0)
                continue;
            int foot = part == w ? group.Foot : mine.Max(static each => each.Y) + 1;
            (uint[] art, int left, _, int wide, int tall) = Draw(mine, foot);
            bool fence = wide >= 3 && feet >= wide - 1 && !group.Leafy && (tall <= 3 || MiddleOf(RiseOf(art, wide * T, tall * T)) <= 3.2f);
            _fences += fence ? 1 : 0;
            _loose += fence ? 0 : 1;
            if (fence)
                PutFence(art, wide * T, tall * T, left, foot);
            else
                AddLoose(art, left, wide, tall, foot);
        }
    }

    /// <summary>Whether the edge of the map cuts a tree.</summary>
    private bool Cut(Sorter.Group group)
    {
        // of some, only the trunk is left
        if (group.Y0 == 0 && group.Base && !group.Leafy && group.Tall <= 4 && group.Wide <= 4 && group.Spots.Count(static each => each.Y == 0 && each.Stamp.Goes(Relief.Drop.North)) * 3 >= group.Wide)
            return true;
        if (!group.Leafy || group.Tall < 2)
            return false;
        int north = group.Y0 > 0 ? 0 : group.Spots.Count(static each => each.Y == 0 && each.Stamp.Goes(Relief.Drop.North));
        int west = group.X0 > 0 ? 0 : group.Spots.Count(static each => each.X == 0 && each.Stamp.Goes(Relief.Drop.West));
        int east = group.X1 < _cols - 1 ? 0 : group.Spots.Count(each => each.X == _cols - 1 && each.Stamp.Goes(Relief.Drop.East));
        return north * 3 >= group.Wide || west >= 2 || east >= 2;
    }

    private void Add(Piece piece)
    {
        piece.Hill = _island.HighAt(Math.Clamp(piece.X, 0.01f, _cols - 0.01f), Math.Clamp(piece.Foot - 0.3f, 0.01f, _rows - 0.01f));
        piece.Base += piece.Hill;
        _pieces.Add(piece);
    }

    // ------------------------------------------------------------------ houses
    /// <summary>Puts a house. If there are parts of its roof at different heights, each one is a house of its own.</summary>
    /// <param name="x0">Its left side and, below, the line of its front wall and how deep it is, in tiles.</param>
    private void PutHouse(uint[] art, int w, int h, float x0, float line, float deep)
    {
        float[] rise = RiseOf(art, w, h);
        int step = StepOf(rise) * T;
        if (step > 0)
        {
            PutHouse(Crop(art, w, 0, 0, step, h), step, h, x0, line, deep);
            PutHouse(Crop(art, w, step, 0, w - step, h), w - step, h, x0 + step / T, line, deep);
            return;
        }
        float roof = MiddleOf(rise);
        int above = h - (int)MathF.Round(roof * T);
        bool flat = IsFlat(rise, roof);
        uint[] body = flat && above > 0 ? Crop(art, w, 0, above, w, h - above) : art;
        int tall = body.Length / w;
        if (tall < T)
            return;
        var piece = new Piece { Art = new Picture(body, w, tall), Shape = Shape.House, X = x0 + w / 32f, Foot = line, Half = w / 32f, High = tall / 16f, Deep = deep, Eave = EaveOf(body, w, tall) };
        if (!flat)
        {
            piece.Outline = OutlineOf(art, w, h);
            piece.Roof = TilesOf(art, w, h, piece.Outline);
        }
        piece.Body = BodyOf(body, w, tall, piece.Eave, piece.Outline);
        Picture Flank(bool isEast)
        {
            float side = piece.Outline is not { } edge ? MathF.Min(piece.Eave, piece.High - 0.5f) : isEast ? Array.FindLast(edge, static each => each >= 0.5f) : Array.Find(edge, static each => each >= 0.5f);
            return FlankOf(body, w, tall, Math.Clamp((int)MathF.Round(side * T), 8, tall), Math.Max(T, (int)MathF.Round(deep * T)), isEast);
        }
        (piece.West, piece.East) = (Flank(false), Flank(true));
        _houses++;
        Add(piece);
        if (piece.Outline is { } outline)
            _ = Fire(art, w, h, outline, x0, line, deep, piece.Base, 8) || Fire(art, w, h, outline, x0, line, deep, piece.Base, 6);
        if (!flat || above < 4)
            return;

        // a chimney, a weather vane: they stand on the top of the roof
        bool Drawn(int x)
        {
            for (int y = 0; x < w && y < above; y++)
            {
                if (art[y * w + x] >> 24 >= 128)
                    return true;
            }
            return false;
        }
        for (int x = 0; x < w; x++)
        {
            int from = x;
            while (Drawn(x))
                x++;
            int wide = x - from, touch = 0;
            for (int k = from; k < x; k++)
                touch += art[(above - 1) * w + k] >> 24 >= 128 ? 1 : 0;
            // the flowers that grow behind the house were drawn over its roof, but they do not grow out of it
            bool rests = touch * 2 >= wide;
            // out of something thick and full comes smoke; a weather vane is neither
            if (rests && wide is >= 7 and <= 26 && above >= 7 && Filled(Crop(art, w, from, 0, wide, above), wide, 0, above) > 0.72f)
            {
                var top = new Vector3(x0 + (from + x) / 32f, line - deep / 2f, piece.Base + MathF.Max(piece.Eave + 0.3f, piece.High - deep / 2f) + above / 16f);
                _island.Smokes.Add((top, top));
            }
            // the last tiles of a roof that is not straight are not a chimney: only its drawing has them
            if (x - from >= 3)
                Add(new Piece { Only = x - from > 34 || above < 7 || !rests ? Only.Map : Only.Both, Art = new Picture(Crop(art, w, from, 0, x - from, above), x - from, above), X = x0 + (from + x) / 32f, Foot = line - deep / 2f, Half = (x - from) / 32f, High = above / 16f, Base = MathF.Max(piece.Eave + 0.3f, piece.High - deep / 2f) - 0.1f });
        }
    }

    /// <summary>The smoke of the chimney that sticks out of a roof that is not straight: something as thick as a chimney, full and with a level top.</summary>
    private bool Fire(uint[] art, int w, int h, float[] outline, float x0, float line, float deep, float ground, int least)
    {
        bool found = false;
        int[] tops = new int[w];
        for (int x = 0; x < w; x++)
        {
            while (tops[x] < h && art[tops[x] * w + x] >> 24 < 128)
                tops[x]++;
        }
        for (int x = 0, from = 0; x <= w && !found; x++)
        {
            int k = Math.Min(x / 8, outline.Length - 1);
            if (x < w && h - MathHelper.Lerp(outline[k], outline[Math.Min(k + 1, outline.Length - 1)], x % 8 / 8f) * T - tops[x] >= least)
                continue;
            int wide = x - from;
            if (wide is >= 7 and <= 26)
            {
                int top = tops[from..x].Min(), level = tops[from..x].Count(each => each <= top + 4);
                if (level * 3 >= wide * 2 && Filled(Crop(art, w, from, top, wide, least), wide, 0, least) > 0.75f && !IsLeafy(new Picture(Crop(art, w, from, top, wide, least), wide, least)))
                {
                    float middle = (from + x) / 2f / T, high = ground + (h - top) / (float)T;
                    _island.Smokes.Add((new Vector3(x0 + middle, line - 0.1f, high), new Vector3(x0 + w / (float)T - middle, line - deep + 0.1f, high)));
                    found = true;
                }
            }
            from = x + 1;
        }
        return found;
    }

    /// <summary>
    /// The drawing of a house, closed: what is missing at its sides goes on as the rest of the wall or of the roof, and what is empty
    /// under it, like a porch, is in the shade. With air there, one would see the sky through the house.
    /// </summary>
    private static Picture BodyOf(uint[] art, int w, int h, float eave, float[]? outline)
    {
        const int most = 21;
        int wall = h - (int)(eave * T);
        var tops = new int[w];
        for (int x = 0; x < w; x++)
        {
            int k = Math.Min(x / 8, (outline?.Length ?? 1) - 1), top = 0;
            if (outline != null)
            {
                float rise = MathHelper.Lerp(outline[k], outline[Math.Min(k + 1, outline.Length - 1)], x % 8 / 8f);
                tops[x] = rise < 0.5f ? h : Math.Max(0, h - (int)(rise * T));
                continue;
            }
            while (top < h && art[top * w + x] >> 24 < 128)
                top++;
            // a wing that is much lower keeps its own height
            tops[x] = top <= most || top >= wall ? 0 : top;
        }
        // a house whose drawing ends a little before its line goes on until the ground
        const int step = 18;
        var lows = new int[w];
        for (int x = 0; x < w; x++)
        {
            int low = h;
            while (low > 0 && art[(low - 1) * w + x] >> 24 < 128)
                low--;
            lows[x] = h - low <= step ? low : h;
        }
        var body = (uint[])art.Clone();
        for (int y = 0; y < h; y++)
        {
            int first = 0, last = w - 1;
            while (first < w && art[y * w + first] >> 24 < 128)
                first++;
            while (last >= 0 && art[y * w + last] >> 24 < 128)
                last--;
            int near = first;
            for (int x = 0; x < w; x++)
            {
                int at = y * w + x;
                if (art[at] >> 24 >= 128)
                {
                    near = x;
                    continue;
                }
                if (y < tops[x])
                    continue;
                if (y > 0 && (first >= w || y >= lows[x]))
                {
                    // the same rows again, a little darker, as the stone that a house stands on
                    // (a row in which nothing is drawn, higher up, only goes on as the one over it)
                    bool isUnder = lows[x] < h && y >= lows[x];
                    int up = isUnder && lows[x] > 8 ? lows[x] - 2 - (y - lows[x]) % 6 : y - 1;
                    uint c = body[up * w + x];
                    body[at] = isUnder ? Ink.Shade(c, 214) : c;
                }
                else if (first >= w)
                {
                    continue;
                }
                else if (x < first || x > last)
                {
                    // the wall goes on as it was, seen in a mirror, without its dark edge
                    int from = x < first ? Math.Min(last, first + 2 + (first - x) % 12) : Math.Max(first, last - 2 - (x - last) % 12);
                    uint c = art[y * w + from];
                    body[at] = c >> 24 >= 128 ? c : art[y * w + (x < first ? first : last)];
                }
                else
                {
                    uint c = art[y * w + near];
                    body[at] = y < wall ? c : Ink.Shade(c, 104) | Ink.Solid;
                }
            }
        }
        return new Picture(body, w, h);
    }

    /// <summary>
    /// The wall of one side, that nobody drew: the stretch of the front one nearest to that corner in which nothing is missing and
    /// nothing is cut in half. When there is none, its plainest part, again and again.
    /// </summary>
    /// <param name="tall">What the wall measures, from the ground up and from front to back.</param>
    private static Picture FlankOf(uint[] art, int w, int h, int tall, int wide, bool isEast)
    {
        const int other = 84, foot = 22, ledge = 4, post = 3;
        int top = h - tall, span = Math.Min(w, Math.Max(wide, w * 2 / 5)), first = isEast ? w - span : 0, last = first + span;
        // how much of each column is something that is not usual there, like a window; how much is missing, and how much reaches the ground, like a door
        float[] odd = new float[w], empty = new float[w], low = new float[w];
        var usual = new uint[tall];
        var isOdd = new bool[tall * w];
        int[][] tones = { new int[w], new int[w], new int[w] };
        for (int y = 0; y < tall; y++)
        {
            int count = 0, row = (top + y) * w;
            for (int x = first; x < last; x++)
            {
                uint c = art[row + x];
                if (c >> 24 < 128)
                    continue;
                for (int k = 0; k < 3; k++)
                    tones[k][count] = (int)(c >> k * 8 & 255);
                count++;
            }
            for (int k = 0; k < 3; k++)
            {
                Array.Sort(tones[k], 0, count);
                usual[y] |= count > 0 ? (uint)tones[k][count / 2] << k * 8 : y > 0 ? usual[y - 1] & 255u << k * 8 : 80u << k * 8;
            }
            for (int x = 0; x < w; x++)
            {
                uint c = art[row + x], u = usual[y];
                bool isHole = c >> 24 < 128;
                if (!isHole && Math.Abs((int)(c & 255) - (int)(u & 255)) + Math.Abs((int)(c >> 8 & 255) - (int)(u >> 8 & 255)) + Math.Abs((int)(c >> 16 & 255) - (int)(u >> 16 & 255)) <= other)
                    continue;
                isOdd[y * w + x] = true;
                odd[x] += 1f / tall;
                empty[x] += isHole ? 1f / tall : 0f;
                low[x] += y >= tall - foot && y < tall - ledge ? 1f / (foot - ledge) : 0f;
            }
        }
        float calm = odd[first..last].OrderBy(static each => each).ElementAt(span / 4);
        float Cut(int from) => Enumerable.Range(from, post).Average(x => MathF.Max(0f, odd[x] - calm));

        int best = -1, near = wide / 3;
        float least = float.MaxValue;
        // (two houses that share a roof have walls of their own: only when there is nothing whole next to the corner it looks further)
        for (int away = 0; away + wide <= w && (away <= near || best < 0); away++)
        {
            int from = isEast ? w - wide - away : away, to = from + wide;
            float cost = 0.8f * away / w + (from > 0 ? Cut(from) : 0f) + (to < w ? Cut(to - post) : 0f), gone = 0f;
            for (int x = from; x < to; x++)
            {
                // (a column in which nothing is as usual belongs to the house next door)
                gone += empty[x] / wide;
                cost += (empty[x] * 6f + (low[x] > 0.6f ? 3f : 0f) + (odd[x] > 0.8f ? 2f : 0f)) / wide;
            }
            if (gone < 0.1f && cost < least)
                (best, least) = (from, cost);
        }
        int part = Math.Min(T, w), plain = 0;
        for (int from = 0; best < 0 && from + part <= w; from++)
        {
            float cost = 0f;
            for (int x = from; x < from + part; x++)
                cost += odd[x] + empty[x] * 3f;
            if (from == 0 || cost < least)
                (plain, least) = (from, cost);
        }

        // from the west, the end of the stretch comes to the front corner: if it is the house next door, better in a mirror
        bool isTurned = !isEast && best >= 0 && Enumerable.Range(best, wide).Count(x => odd[x] > 0.8f) * 6 > wide;
        var flank = new uint[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                int turn = x % (part * 2), from = best < 0 ? plain + (turn < part ? turn : part * 2 - 1 - turn) : isTurned ? best + wide - 1 - x : best + x, edge = Math.Min(x, wide - 1 - x);
                // what is missing takes the same bricks from a little further
                for (int step = part; art[(top + y) * w + from] >> 24 < 128 && step < w; step += part)
                    from = from + step < w && !isOdd[y * w + from + step] ? from + step : from >= step && !isOdd[y * w + from - step] ? from - step : from;
                uint c = art[(top + y) * w + from];
                c = c >> 24 >= 128 ? c : usual[y] | Ink.Solid;
                flank[y * wide + x] = edge < 2 ? Ink.Shade(c, edge == 0 ? 150 : 200) | Ink.Solid : c;
            }
        }
        return new Picture(flank, wide, tall);
    }

    private static uint[] Crop(uint[] art, int w, int x, int y, int wide, int tall)
    {
        var part = new uint[wide * tall];
        for (int j = 0; j < tall; j++)
            Array.Copy(art, (y + j) * w + x, part, j * wide, wide);
        return part;
    }

    /// <summary>How high the drawing gets in each tile, counting only from where half of it is drawn.</summary>
    private static float[] RiseOf(uint[] art, int w, int h)
    {
        var rise = new float[(w + T - 1) / T];
        for (int k = 0; k < rise.Length; k++)
        {
            int wide = Math.Min(T, w - k * T);
            for (int y = 0; y < h && rise[k] == 0f; y++)
            {
                int count = 0;
                for (int x = 0; x < wide; x++)
                    count += art[y * w + k * T + x] >> 24 >= 128 ? 1 : 0;
                if (count * 2 >= wide)
                    rise[k] = (h - y) / (float)T;
            }
        }
        return rise;
    }

    private static float MiddleOf(ReadOnlySpan<float> rise)
    {
        float[] all = rise.ToArray();
        Array.Sort(all);
        return all[all.Length / 2];
    }

    private static bool IsFlat(ReadOnlySpan<float> rise, float middle)
    {
        int count = 0;
        foreach (float each in rise)
            count += MathF.Abs(each - middle) <= 0.7f ? 1 : 0;
        return count >= rise.Length * 0.6f;
    }

    /// <summary>The tile where a flat roof ends and another one, higher or lower, begins. Zero when there is only one roof.</summary>
    private static int StepOf(float[] rise)
    {
        static float Mess(ReadOnlySpan<float> part, float middle)
        {
            float sum = 0f;
            foreach (float each in part)
                sum += MathF.Abs(each - middle);
            return sum;
        }

        float least = Mess(rise, MiddleOf(rise)) * 0.5f;
        int best = 0;
        for (int k = 3; k <= rise.Length - 3; k++)
        {
            ReadOnlySpan<float> west = rise.AsSpan(0, k), east = rise.AsSpan(k);
            float a = MiddleOf(west), b = MiddleOf(east), mess = Mess(west, a) + Mess(east, b);
            if (mess < least && MathF.Abs(a - b) >= 1.5f && IsFlat(west, a) && IsFlat(east, b))
                (least, best) = (mess, k);
        }
        return best;
    }

    /// <summary>How much of those rows is drawn, from 0 to 1: a tree steps with its trunk; a house, with its whole wall.</summary>
    private static float Filled(uint[] art, int w, int from, int to)
    {
        from = Math.Max(0, from);
        int count = 0;
        for (int k = from * w; k < to * w; k++)
            count += art[k] >> 24 >= 128 ? 1 : 0;
        return count / (float)Math.Max(1, (to - from) * w);
    }

    /// <summary>
    /// How high the house gets every eight dots, for the roofs that end in a point towards the south. A pole that leans on it has air
    /// under it, and a chimney is thin: neither of them is the roof, that goes on straight behind.
    /// </summary>
    private static float[] OutlineOf(uint[] art, int w, int h)
    {
        int n = w / 8;
        var line = new float[n + 1];
        for (int k = 0; k <= n; k++)
        {
            int x = Math.Clamp(k * 8, 1, w - 2), top = h, best = 0;
            for (int y = 0, from = -1, end = 0; y <= h; y++)
            {
                bool drawn = y < h && (art[y * w + x - 1] >> 24 >= 128 || art[y * w + x] >> 24 >= 128);
                if (drawn)
                    (from, end) = (from < 0 ? y : from, y + 1);
                if (from < 0 || y < h && y + 1 - end < 3)
                    continue;
                if (end - from > best)
                    (best, top) = (end - from, from);
                from = -1;
            }
            line[k] = (h - top) / (float)T;
        }

        // something thin that starts all of a sudden is not the roof: the roof goes on straight under it
        const int reach = 2, widest = 5;
        const float steep = 1.1f, least = 1.5f, under = 1.5f / T, sudden = 1.4f;
        bool Skip(int i, int j)
        {
            if (line[i] < least || line[j] < least)
                return false;
            float On(int k) => MathHelper.Lerp(line[i], line[j], (k - i) / (float)(j - i));
            for (int k = i + 1; k < j; k++)
            {
                if (line[k] < On(k) + 0.5f)
                    return false;
            }
            for (int k = i + 1; k < j; k++)
                line[k] = On(k);
            return true;
        }
        for (int i = 0; i < n; i++)
        {
            for (int j = line[i + 1] - line[i] > sudden ? Math.Min(n, i + widest) : 0; j > i + 1; j--)
            {
                if (Skip(i, j))
                    break;
            }
        }
        for (int j = n; j > 0; j--)
        {
            for (int i = line[j - 1] - line[j] > sudden ? Math.Max(0, j - widest) : j; i < j - 1; i++)
            {
                if (Skip(i, j))
                    break;
            }
        }

        // what is left at the sides of the house, and what sticks out of a roof more than it could go up by itself
        float Around(float[] from, int k, Func<float, float, float> pick) => Enumerable.Range(k - reach, reach * 2 + 1).Select(each => from[Math.Clamp(each, 0, n)]).Aggregate(pick);
        float[] thin = Enumerable.Range(0, n + 1).Select(k => Around(line, k, MathF.Min)).ToArray(), roof = Enumerable.Range(0, n + 1).Select(k => Around(thin, k, MathF.Max)).ToArray();
        for (int k = 0; k <= n; k++)
            roof[k] = line[k] < least ? 0f : line[k] - roof[k] > 1.3f ? MathF.Max(roof[k], least) : line[k];
        for (int k = 1; k <= n; k++)
            roof[k] = roof[k - 1] > 0f ? MathF.Min(roof[k], roof[k - 1] + steep) : roof[k];
        for (int k = n - 1; k >= 0; k--)
            roof[k] = roof[k + 1] > 0f ? MathF.Min(roof[k], roof[k + 1] + steep) : roof[k];

        // a little lower than its front, so there are no cracks between them
        return Array.ConvertAll(roof, static each => MathF.Max(0f, each - under));
    }

    /// <summary>The band of roof that goes along its edge, straightened, so it can be repeated until the back of the house.</summary>
    private static Picture TilesOf(uint[] art, int w, int h, float[] outline)
    {
        const int from = 3, over = 7;
        var tops = new int[w];
        for (int x = 0; x < w; x++)
        {
            int k = Math.Min(x / 8, outline.Length - 1), top = Math.Max(0, h - (int)(MathHelper.Lerp(outline[k], outline[Math.Min(k + 1, outline.Length - 1)], x % 8 / 8f) * T));
            // where a chimney hides it, there is nothing to see
            tops[x] = top >= over && art[(top - over) * w + x] >> 24 >= 128 ? -1 : top;
        }
        var band = new uint[w * T];
        for (int column = 0; column < w; column++)
        {
            int x = column, top = tops[x];
            for (int far = 1; top < 0 && far < w; far++)
            {
                foreach (int near in new[] { column + far, column - far })
                {
                    if (top < 0 && near >= 0 && near < w && tops[near] >= 0)
                        (x, top) = (near, tops[near]);
                }
            }
            top = Math.Max(0, top);
            while (top < h && art[top * w + x] >> 24 < 128)
                top++;
            for (int y = 0; y < T; y++)
            {
                // eight rows down and the same eight up, so there is no seam
                int row = top + from + (y < T / 2 ? y : T - 1 - y);
                uint c = row < h ? art[row * w + x] : 0u;
                band[y * w + column] = c >> 24 >= 128 ? c | Ink.Solid : column > 0 ? band[y * w + column - 1] : Ink.Of(90, 70, 60);
            }
        }
        return new Picture(band, w, T);
    }

    /// <summary>How high the wall ends and the roof begins: the row where the drawing changes the most, among the ones that make sense.</summary>
    private static float EaveOf(uint[] art, int w, int h)
    {
        int from = Math.Max(1, (int)(h * 0.38f)), to = (int)(h * 0.72f), row = (int)(h * 0.55f);
        long best = -1;
        for (int y = from; y < to; y++)
        {
            long sum = 0;
            for (int x = w / 8; x < w * 7 / 8; x++)
            {
                uint p = art[(y - 1) * w + x], q = art[y * w + x];
                if (p >> 24 < 128 || q >> 24 < 128)
                    continue;
                sum += Math.Abs((int)(p & 255) - (int)(q & 255)) + Math.Abs((int)(p >> 8 & 255) - (int)(q >> 8 & 255)) + Math.Abs((int)(p >> 16 & 255) - (int)(q >> 16 & 255));
            }
            if (sum > best)
                (best, row) = (sum, y);
        }
        return (h - row) / (float)T;
    }

    // ------------------------------------------------------------------ what is not in the map
    private void Grow()
    {
        foreach (Sprout sprout in _from.Sprouts)
        {
            float w = sprout.From.Width / (float)T, h = sprout.From.Height / (float)T;
            if (sprout.Flat)
            {
                _litter.Add((sprout, Dots.Cut(sprout.Sheet, sprout.From, sprout.Dye)));
                continue;
            }
            if (sprout.Rails is { } rails)
            {
                StandRails(sprout, rails);
                continue;
            }
            Picture picture = PictureOf(sprout, sprout.From);
            Add(new Piece { Art = picture, Sway = h >= 2f && IsLeafy(picture), X = sprout.Corner.X + w / 2f, Foot = sprout.Corner.Y + h, Half = w / 2f, High = h, Flip = sprout.Flip });
        }
        foreach (House house in _from.Houses)
        {
            if (house.IsCarved)
                continue;
            var art = new uint[house.Wide * house.Tall];
            foreach ((Dots.Sheet sheet, Rectangle from, Point at, uint dye) in house.Layers)
            {
                uint[] layer = Dots.Cut(sheet, from, dye);
                for (int y = Math.Max(0, -at.Y); y < Math.Min(from.Height, house.Tall - at.Y); y++)
                {
                    for (int x = Math.Max(0, -at.X); x < Math.Min(from.Width, house.Wide - at.X); x++)
                    {
                        int to = (y + at.Y) * house.Wide + x + at.X;
                        art[to] = Ink.Over(layer[y * from.Width + x], art[to]);
                    }
                }
            }
            float h = house.Tall / (float)T;
            if (h <= house.Deep + 0.6f)
            {
                // a pond, a pen: it stays on the ground
                _litter.Add((new Sprout(default, new Rectangle(0, 0, house.Wide, house.Tall), new Vector2(house.X, house.Foot - h), 0f, Flat: true), art));
                continue;
            }
            PutHouse(art, house.Wide, house.Tall, house.X, house.Foot, house.Deep);
        }
    }

    /// <summary>A part of the sheet of something, which is cut only once.</summary>
    private Picture PictureOf(Sprout sprout, Rectangle from)
    {
        var key = (sprout.Sheet.Art, from, sprout.Dye);
        if (!_pictures.TryGetValue(key, out Picture? picture))
            _pictures[key] = picture = new Picture(Dots.Cut(sprout.Sheet, from, sprout.Dye), from.Width, from.Height);
        return picture;
    }

    /// <summary>A piece of the fence that somebody put. Its rails stay where they are in the game; only its post looks the same from every side.</summary>
    private void StandRails(Sprout sprout, Rails rails)
    {
        float w = sprout.From.Width / (float)T, h = sprout.From.Height / (float)T, x = sprout.Corner.X + w / 2f, foot = sprout.Corner.Y + h;
        Add(new Piece { Art = PictureOf(sprout, sprout.From), Shape = Shape.Fence, Only = rails.Across ? Only.Both : Only.Map, X = x, Foot = foot, Half = w / 2f, High = h });
        Add(new Piece { Art = PictureOf(sprout, rails.Post), Only = Only.World, X = x, Foot = foot, Half = rails.Post.Width / 2f / T, High = rails.Post.Height / (float)T });
        // from the side, a fence is what the rest of it is from the front: half of the tile goes to each neighbor
        int half = rails.Seen.Width / 2;
        for (int k = 0; k < 2; k++)
        {
            if (!(k == 0 ? rails.South : rails.North))
                continue;
            Picture side = PictureOf(sprout, new Rectangle(rails.Seen.X + k * half, rails.Seen.Y, half, rails.Seen.Height));
            Add(new Piece { Art = side, Roof = side, Shape = Shape.Side, Only = Only.World, X = x, Foot = foot - k * 0.5f, Half = 0.1f, High = rails.Seen.Height / (float)T, Deep = 0.5f });
        }
    }

    // ------------------------------------------------------------------ the ground
    private static void Stick(uint[] sheet, int wide, uint[] tile, int px, int py)
    {
        for (int j = 0; j < T; j++)
        {
            int to = (py + j) * wide + px;
            for (int i = 0; i < T; i++)
                sheet[to + i] = Ink.Over(tile[j * T + i], sheet[to + i]);
        }
    }

    private void Paint()
    {
        var sheet = new uint[_wide * _tall];
        uint[] waves = _from.Waves.OrderBy(static each => (each & 255) + (each >> 8 & 255) + (each >> 16 & 255)).ToArray();
        for (int k = 0; k < _waves.Length && waves.Length > 0; k++)
            _waves[k] = waves[(int)(waves.Length * (k * 0.24f + 0.02f))];
        List<Survey.Spot>[] rows = ByRow(_from.Ground);
        Parallel.For(0, _rows, y =>
        {
            foreach (Survey.Spot spot in rows[y])
                Stick(sheet, _wide, spot.Stamp.Dots, spot.X * T, y * T);
            for (int x = 0; x < _cols; x++)
            {
                if (_from.Wet[y * _cols + x])
                    Flood(sheet, x, y);
            }
        });
        Fill(sheet);
        List<Survey.Spot>[] lying = ByRow(_lying);
        Parallel.For(0, _rows, y =>
        {
            foreach (Survey.Spot spot in lying[y])
                Stick(sheet, _wide, spot.Stamp.Dots, spot.X * T, y * T);
        });
        foreach ((Sprout sprout, uint[] art) in _litter)
        {
            int left = (int)MathF.Round(sprout.Corner.X * T), top = (int)MathF.Round(sprout.Corner.Y * T), w = sprout.From.Width;
            for (int j = Math.Max(0, -top); j < Math.Min(sprout.From.Height, _tall - top); j++)
            {
                for (int i = Math.Max(0, -left); i < Math.Min(w, _wide - left); i++)
                {
                    int at = (top + j) * _wide + left + i;
                    sheet[at] = Ink.Over(art[j * w + (sprout.Flip ? w - 1 - i : i)], sheet[at]);
                }
            }
        }
        Shadows(sheet);
        for (int k = 0; k < sheet.Length; k++)
        {
            uint a = sheet[k] >> 24;
            if (a < 128)
                sheet[k] = Island.Nothing << 24;
            else if (a is not (Island.Water or Picture.Glow))
                sheet[k] |= Ink.Solid;
        }
        _island.Ground = new uint[Island.Levels][];
        _island.Ground[0] = sheet;
        _island.Shrink();
    }

    private List<Survey.Spot>[] ByRow(List<Survey.Spot> spots)
    {
        var rows = new List<Survey.Spot>[_rows];
        for (int y = 0; y < _rows; y++)
            rows[y] = new List<Survey.Spot>();
        foreach (Survey.Spot spot in spots.OrderBy(static each => each.Order))
            rows[spot.Y].Add(spot);
        return rows;
    }

    /// <summary>The water of the game: its waves, dyed, on top of the bottom.</summary>
    private void Flood(uint[] sheet, int x, int y)
    {
        Color tide = _from.Tide;
        float left = 1f - tide.A / 255f;
        for (int j = 0; j < T; j++)
        {
            for (int i = 0; i < T; i++)
            {
                uint wave = _waves[CloudStuff.Ripples[(y * T + j & 255) * 256 + (x * T + i & 255)]];
                int at = (y * T + j) * _wide + x * T + i;
                uint c = sheet[at];
                uint r = (uint)Math.Min(255f, (c & 255) * left + (wave & 255) * tide.R / 255f);
                uint g = (uint)Math.Min(255f, (c >> 8 & 255) * left + (wave >> 8 & 255) * tide.G / 255f);
                uint b = (uint)Math.Min(255f, (c >> 16 & 255) * left + (wave >> 16 & 255) * tide.B / 255f);
                sheet[at] = Island.Water << 24 | b << 16 | g << 8 | r;
            }
        }
    }

    /// <summary>Under the houses there is sometimes nothing drawn: it is filled with the closest ground.</summary>
    private void Fill(uint[] sheet)
    {
        bool Empty(int x, int y) => sheet[(y * T + 8) * _wide + x * T + 8] >> 24 <= 100;
        var standing = new bool[_cols * _rows];
        foreach (Piece piece in _pieces)
        {
            for (int y = Math.Max(0, (int)(piece.Foot - MathF.Max(1f, piece.Deep))); y < Math.Min(_rows, piece.Foot); y++)
            {
                for (int x = Math.Max(0, (int)(piece.X - piece.Half)); x < Math.Min(_cols, piece.X + piece.Half); x++)
                    standing[y * _cols + x] = true;
            }
        }
        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                if (!standing[y * _cols + x] || !Empty(x, y))
                    continue;
                for (int r = 1; r < 14; r++)
                {
                    (int X, int Y) near = new[] { (x - r, y), (x + r, y), (x, y + r), (x, y - r) }.FirstOrDefault(each => Inside(each.Item1, each.Item2) && !IsWet(each.Item1, each.Item2) && !standing[each.Item2 * _cols + each.Item1] && !Empty(each.Item1, each.Item2), (-1, -1));
                    if (near.X < 0)
                        continue;
                    for (int j = 0; j < T; j++)
                        Array.Copy(sheet, (near.Y * T + j) * _wide + near.X * T, sheet, (y * T + j) * _wide + x * T, T);
                    break;
                }
            }
        }
    }

    /// <summary>What stands leaves a shadow on the ground, and so do the cliffs.</summary>
    private void Shadows(uint[] sheet)
    {
        void Dim(int x, int y, int k)
        {
            if (x < 0 || y < 0 || x >= _wide || y >= _tall)
                return;
            int at = y * _wide + x;
            sheet[at] = sheet[at] & Ink.Solid | Ink.Shade(sheet[at], k) & 0xffffff;
        }

        foreach (Piece piece in _pieces)
        {
            if (piece.Shape == Shape.House)
            {
                // the sun is up and to the left: the shadow comes out through the right
                int right = (int)((piece.X + piece.Half) * T), foot = (int)(piece.Foot * T), deep = (int)(piece.Deep * T), reach = (int)(MathF.Min(piece.Eave, 3f) * 7f);
                for (int i = 0; i < reach; i++)
                {
                    for (int y = foot - deep + i / 2; y < foot + i / 3; y++)
                        Dim(right + i, y, 188);
                }
                for (int x = right - (int)(piece.Half * 2f * T); x < right; x++)
                {
                    for (int j = 0; j < 4; j++)
                        Dim(x, foot + j, 176 + j * 18);
                }
            }
            else if (piece.Shape is Shape.Fence or Shape.Side)
            {
                // of a fence, only a thin line along its foot
                int foot = (int)(piece.Foot * T);
                for (int x = (int)((piece.X - piece.Half) * T); x < (piece.X + piece.Half) * T && piece.Shape == Shape.Fence && piece.High >= 0.6f; x++)
                {
                    for (int j = 0; j < 3; j++)
                        Dim(x, foot + j, 196 + j * 16);
                }
            }
            else if (piece.High >= 1.9f && piece.Half <= 3.2f && piece.Only != Only.Map)
            {
                float rx = MathF.Min(piece.Half * 0.86f, 1.5f) * T, ry = rx * 0.52f, cx = piece.X * T + 1f, cy = piece.Foot * T - 5f;
                for (int y = (int)(cy - ry); y <= cy + ry; y++)
                {
                    for (int x = (int)(cx - rx); x <= cx + rx; x++)
                    {
                        float u = (x + 0.5f - cx) / rx, v = (y + 0.5f - cy) / ry;
                        if (u * u + v * v < 1f)
                            Dim(x, y, 194);
                    }
                }
            }
        }
        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                int at = y * _cols + x, here = _island.High[at] + _island.Climb[at];
                if (y > 0 && (_island.High[at - _cols] > here || _island.Climb[at] == 0 && _island.Climb[at - _cols] != 0 && _island.High[at - _cols] >= here))
                {
                    for (int j = 0; j < 9; j++)
                    {
                        for (int i = 0; i < T; i++)
                            Dim(x * T + i, y * T + j, 184 + j * 8);
                    }
                }
                if (x > 0 && _island.High[at - 1] > _island.High[at] && _island.Climb[at] == 0)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        for (int j = 0; j < T; j++)
                            Dim(x * T + i, y * T + j, 180 + i * 7);
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ the shape of the island
    /// <summary>In which parts of each tile there is something: not every map fills its rectangle, and the island ends where its drawing does.</summary>
    private bool[] Trace()
    {
        const int parts = Terrain.Parts, side = T / parts;
        int wide = _cols * parts, tall = _rows * parts;
        uint[] sheet = _island.Ground[0];
        var solid = new bool[wide * tall];
        Parallel.For(0, tall, j =>
        {
            for (int i = 0; i < wide; i++)
            {
                int count = _canopy[j / parts * _cols + i / parts] ? side * side : 0;
                for (int k = 0; k < side * side && count * 2 < side * side; k++)
                    count += sheet[(j * side + k / side) * _wide + i * side + k % side] >> 24 != Island.Nothing ? 1 : 0;
                solid[j * wide + i] = count * 2 >= side * side;
            }
        });
        if (!Array.TrueForAll(solid, static each => each))
        {
            // without crumbs, nor holes of a single dot
            var before = (bool[])solid.Clone();
            bool Has(int i, int j) => i >= 0 && j >= 0 && i < wide && j < tall && before[j * wide + i];
            for (int j = 0; j < tall; j++)
            {
                for (int i = 0; i < wide; i++)
                {
                    int around = (Has(i - 1, j) ? 1 : 0) + (Has(i + 1, j) ? 1 : 0) + (Has(i, j - 1) ? 1 : 0) + (Has(i, j + 1) ? 1 : 0);
                    solid[j * wide + i] = before[j * wide + i] ? around > 1 : around > 2;
                }
            }
            Prune(solid, wide, tall);
        }
        for (int k = 0; k < solid.Length; k++)
        {
            if (solid[k])
                _bare[k / wide / parts * _cols + k % wide / parts] = false;
        }
        (int x0, int y0, int x1, int y1) = (_cols, _rows, 0, 0);
        for (int k = 0; k < _bare.Length; k++)
        {
            if (_bare[k])
                (_island.High[k], _island.Climb[k]) = (0, 0);
            else
                (x0, y0, x1, y1) = (Math.Min(x0, k % _cols), Math.Min(y0, k / _cols), Math.Max(x1, k % _cols + 1), Math.Max(y1, k / _cols + 1));
        }
        _body = x1 > x0 ? new Rectangle(x0, y0, x1 - x0, y1 - y0) : new Rectangle(0, 0, _cols, _rows);
        return solid;
    }

    /// <summary>A block of thick forest that was left alone, with nothing around, is not worth an island of its own.</summary>
    private void Prune(bool[] solid, int wide, int tall)
    {
        const int parts = Terrain.Parts;
        int Tile(int at) => at / wide / parts * _cols + at % wide / parts;
        var owner = new int[solid.Length];
        var regions = new List<(int Size, int Leafy)>();
        var open = new Stack<int>();
        for (int start = 0; start < solid.Length; start++)
        {
            if (!solid[start] || owner[start] != 0)
                continue;
            int size = 0, leafy = 0, mark = regions.Count + 1;
            void Go(int at)
            {
                if (!solid[at] || owner[at] != 0)
                    return;
                owner[at] = mark;
                open.Push(at);
            }
            Go(start);
            while (open.TryPop(out int at))
            {
                size++;
                leafy += _canopy[Tile(at)] ? 1 : 0;
                int i = at % wide;
                if (i > 0)
                    Go(at - 1);
                if (i < wide - 1)
                    Go(at + 1);
                if (at >= wide)
                    Go(at - wide);
                if (at < wide * (tall - 1))
                    Go(at + wide);
            }
            regions.Add((size, leafy));
        }
        if (regions.Count < 2)
            return;
        int most = regions.Max(static each => each.Size);
        for (int k = 0; k < solid.Length; k++)
        {
            if (owner[k] == 0 || regions[owner[k] - 1] is var (size, leafy) && (size * 25 >= most || leafy * 2 < size))
                continue;
            solid[k] = false;
            _canopy[Tile(k)] = false;
        }
    }

    // ------------------------------------------------------------------ rock, forests and lamps
    private void Dress()
    {
        (uint[] top, uint[] low) = CliffOf();
        _island.Rock = RockOf(top, low);
        List<Slab> slabs = Terrain.Of(_island, Trace(), _bare, _from.Wet, FringeOf(low));
        if (_leaves.Count > 0)
        {
            var sheet = new uint[_wide * _tall];
            foreach (Survey.Spot spot in _leaves.OrderBy(static each => each.Order))
                Stick(sheet, _wide, spot.Stamp.Dots, spot.X * T, spot.Y * T);
            Terrain.Raise(_island, _canopy, new Picture(sheet, _wide, _tall), LeavesOf(), 3f, slabs);
        }
        _island.Slabs = slabs.ToArray();

        if (_from.Lamps.Count == 0)
            return;
        int wide = _cols * 4, tall = _rows * 4;
        var lamps = _island.Lamps = new byte[wide * tall];
        foreach (Vector3 lamp in _from.Lamps)
        {
            for (int y = Math.Max(0, (int)((lamp.Y - lamp.Z) * 4f)); y < Math.Min(tall, (lamp.Y + lamp.Z) * 4f); y++)
            {
                for (int x = Math.Max(0, (int)((lamp.X - lamp.Z) * 4f)); x < Math.Min(wide, (lamp.X + lamp.Z) * 4f); x++)
                {
                    float dx = (x + 0.5f) / 4f - lamp.X, dy = (y + 0.5f) / 4f - lamp.Y, left = 1f - MathF.Sqrt(dx * dx + dy * dy) / lamp.Z;
                    if (left > 0f)
                        lamps[y * wide + x] = (byte)Math.Min(255, lamps[y * wide + x] + (int)(left * (2f - left) * 230f));
                }
            }
        }
        foreach (Piece piece in _pieces)
            piece.Lamp = _island.LampAt(Math.Clamp(piece.X, 0f, _cols - 0.1f), Math.Clamp(piece.Foot, 0f, _rows - 0.1f));
    }

    /// <summary>How high whoever flies has to be over each tile: the hills, the thick forests and the houses.</summary>
    private void Measure()
    {
        float[] tops = _island.Tops = new float[_cols * _rows];
        for (int k = 0; k < tops.Length; k++)
            tops[k] = _bare[k] ? Island.Bottomless : _island.High[k] + _island.Climb[k] + (_canopy[k] ? 3f : 0f);
        foreach (Piece piece in _pieces)
        {
            if (piece.Shape != Shape.House)
                continue;
            float top = piece.Base + (piece.Outline != null ? piece.High : MathF.Max(MathF.Min(piece.Eave, piece.High - 0.5f) + 0.3f, piece.High - piece.Deep * 0.5f));
            int x1 = Math.Min(_cols - 1, (int)MathF.Ceiling(piece.X + piece.Half) - 1), y1 = Math.Min(_rows - 1, (int)MathF.Ceiling(piece.Foot) - 1);
            for (int y = Math.Max(0, (int)MathF.Floor(piece.Foot - piece.Deep)); y <= y1; y++)
            {
                for (int x = Math.Max(0, (int)MathF.Floor(piece.X - piece.Half)); x <= x1; x++)
                    tops[y * _cols + x] = MathF.Max(tops[y * _cols + x], top);
            }
        }
        foreach (House house in _from.Houses)
        {
            if (!house.IsCarved)
                continue;
            for (int y = Math.Max(0, (int)house.Foot - house.Deep); y < Math.Min(_rows, (int)house.Foot); y++)
            {
                for (int x = Math.Max(0, (int)house.X); x < Math.Min(_cols, (int)house.X + house.Wide / T); x++)
                    tops[y * _cols + x] = MathF.Max(tops[y * _cols + x], _island.High[y * _cols + x] + house.Tall / (float)T);
            }
        }
    }

    /// <summary>Fat clouds all around, that come out of the sea and hug the rock.</summary>
    private void Wrap()
    {
        Picture[] puffs = CloudStuff.Puffs;
        int cols = _body.Width, rows = _body.Height, around = 2 * (cols + rows), seed = _cols * 31 + _rows * 17;
        for (float at = 0f; at < around;)
        {
            float dice = Grain.Dice(seed, (int)at), other = Grain.Dice((int)at, seed + 7), off = 0.6f + other * 3.4f, half = 3.4f + dice * 4.6f;
            (float x, float y) = at < cols ? (at, rows + off) : at < cols + rows ? (cols + off, rows - (at - cols)) : at < 2 * cols + rows ? (cols - (at - cols - rows), -off) : (-off, at - 2 * cols - rows);
            Picture art = puffs[(int)(Grain.Dice(seed + 3, (int)at) * puffs.Length) % puffs.Length];
            _pieces.Add(new Piece { Art = art, X = _body.X + x, Foot = _body.Y + y, Base = -4.4f + other * 0.9f, Half = half, High = half * 2f * art.Tall[0] / art.Wide[0], Shape = Shape.Cloud, Flip = dice > 0.5f });
            at += half * (0.9f + other * 0.8f);
        }
    }

    /// <summary>A piece of the cliffs of this very map, three tiles wide: its top row and the two below. If it has none, the ones of the season.</summary>
    private (uint[] Top, uint[] Low) CliffOf()
    {
        var faces = new Survey.Stamp?[_cols * _rows];
        foreach (Survey.Spot spot in _from.Above.Concat(_from.Ground))
        {
            if (spot.Stamp is { Lay: Lay.Face, Full: true })
                faces[spot.Y * _cols + spot.X] = spot.Stamp;
        }
        var top = new uint[48 * T];
        var low = new uint[48 * T * 2];
        for (int y = 1; y + 2 < _rows; y++)
        {
            for (int x = 0; x + 2 < _cols; x++)
            {
                bool good = true;
                for (int k = 0; k < 3 && good; k++)
                    good = faces[(y - 1) * _cols + x + k] == null && faces[y * _cols + x + k] != null && faces[(y + 1) * _cols + x + k] != null && faces[(y + 2) * _cols + x + k] != null;
                if (!good)
                    continue;
                for (int k = 0; k < 3; k++)
                {
                    Stick(top, 48, faces[y * _cols + x + k]!.Dots, k * T, 0);
                    Stick(low, 48, faces[(y + 1) * _cols + x + k]!.Dots, k * T, 0);
                    Stick(low, 48, faces[(y + 2) * _cols + x + k]!.Dots, k * T, T);
                }
                return (top, low);
            }
        }
        if (_from.Rock.Length >= 48 * 48)
        {
            Array.Copy(_from.Rock, 0, top, 0, top.Length);
            Array.Copy(_from.Rock, top.Length, low, 0, low.Length);
        }
        return (top, low);
    }

    /// <summary>The top row and, under it, the other two again and again.</summary>
    private static Picture RockOf(uint[] top, uint[] low)
    {
        const int rows = 9;
        var art = new uint[48 * T * rows];
        top.CopyTo(art, 0);
        for (int k = 0; k < (rows - 1) / 2; k++)
            low.CopyTo(art, 48 * T * (1 + k * 2));
        for (int k = 0; k < art.Length; k++)
            art[k] |= Ink.Solid;
        return new Picture(art, 48, T * rows);
    }

    /// <summary>The rock where an island touches the clouds: less and less of it.</summary>
    private static Picture FringeOf(uint[] low)
    {
        var art = new uint[low.Length];
        int tall = low.Length / 48;
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < 48; x++)
            {
                float edge = tall * (0.34f + Grain.Cloud(x, 0f, 6f, 5, 8) * 0.5f);
                if (y < edge)
                    art[y * 48 + x] = Ink.Mix(low[y * 48 + x] | Ink.Solid, Ink.Of(236, 243, 251), (int)(y / edge * 150f));
            }
        }
        return new Picture(art, 48, tall);
    }

    /// <summary>The leaves of its thick forests: the tile that they use the most, four times.</summary>
    private Picture LeavesOf()
    {
        uint[] best = _leaves.Where(static each => each.Stamp.Full).GroupBy(static each => each.Stamp).OrderByDescending(static each => each.Count()).FirstOrDefault()?.Key.Dots ?? _leaves[0].Stamp.Dots;
        var art = new uint[32 * 32];
        for (int k = 0; k < 4; k++)
            Stick(art, 32, best, k % 2 * T, k / 2 * T);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                // little heaps of leaves, lit from above
                float heap = Grain.Cloud(x, y, 4f, 9, 8);
                art[y * 32 + x] = Ink.Shade(art[y * 32 + x] | Ink.Solid, 190 + (int)(heap * 120f));
            }
        }
        return new Picture(art, 32, 32);
    }
}
