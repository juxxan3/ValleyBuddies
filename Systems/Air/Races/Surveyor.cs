using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// The hat cloud flies over a place and draws roads for a race: loops that go through where one can walk, wide enough for two karts
/// and without cutting themselves. It tries many and keeps the best ones. With the same ground it always draws the same roads.
/// </summary>
internal static class Surveyor
{
    private const int Tries = 1400;

    /// <summary>A slow computer has enough with the ones that it has drawn in this long, in milliseconds.</summary>
    private const long Patience = 3500;

    /// <summary>The least room that the middle of a road needs, and how near two stretches of it can be.</summary>
    private const float Tight = 0.95f, Beside = 3.2f;

    /// <param name="Score">The higher, the better.</param>
    private sealed record Draft(Track Track, float Score);

    /// <summary>Up to that many roads, from the shortest to the longest; none if the place has no room for them.</summary>
    public static List<Track> Find(Turf turf, int most = 3)
    {
        var map = new Map(turf);
        if (map.Open.Count < 60)
            return new List<Track>();
        int seed = 17;
        foreach (char letter in turf.Name)
            seed = unchecked(seed * 31 + letter);
        var drafts = new Draft?[Tries];
        var clock = Stopwatch.StartNew();
        Parallel.For(0, Tries, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, k =>
        {
            if (clock.ElapsedMilliseconds < Patience)
                drafts[k] = Loop(map, new Random(unchecked(seed + k * 7919)));
        });
        var good = drafts.Where(static each => each != null).Select(static each => each!).OrderByDescending(static each => each.Score).ToList();

        // the best one, and then others that are of another length
        var chosen = new List<Draft>();
        foreach (Draft each in good)
        {
            if (chosen.Count == most)
                break;
            if (chosen.TrueForAll(other => MathF.Max(each.Track.Length, other.Track.Length) / MathF.Min(each.Track.Length, other.Track.Length) > 1.35f))
                chosen.Add(each);
        }
        if (chosen.Count == 0 && Dash(map) is { } dash)
            chosen.Add(dash);
        return chosen.OrderBy(static each => each.Track.Length).Select(static each => each.Track).ToList();
    }

    /// <summary>What a road needs to know of a place.</summary>
    private sealed class Map
    {
        public readonly Turf Turf;
        public readonly int Cols, Rows;
        public readonly Field Field;

        /// <summary>How much it costs to go by each corner of the tiles; less than zero where one cannot.</summary>
        public readonly float[] Cost;

        /// <summary>The corners with a lot of room, to go looking for them.</summary>
        public readonly List<int> Open = new();

        public Map(Turf turf)
        {
            (Turf, Cols, Rows) = (turf, turf.Cols + 1, turf.Rows + 1);
            Field = new Field(turf.Cols, turf.Rows, (x, y) => Turf.IsHard(turf.At(x, y)) || !turf.Reached[y * turf.Cols + x]);
            Cost = new float[Cols * Rows];
            for (int y = 0; y < Rows; y++)
            {
                for (int x = 0; x < Cols; x++)
                {
                    float room = Field.At(x, y);
                    if (room < Tight)
                    {
                        Cost[y * Cols + x] = -1f;
                        continue;
                    }
                    float cost = 1f + MathF.Max(0f, 2.6f - room) * 1.7f;
                    for (int k = 0; k < 16; k++)
                    {
                        Lot lot = turf.At(x + k % 4 - 2, y + k / 4 - 2);
                        cost += lot switch { Lot.Rock => 0.9f, Lot.Tree => 0.7f, Lot.Soft => 0.12f, _ => 0f };
                    }
                    for (int k = 0; k < 4 && turf.Inside(x + k % 2 - 1, y + k / 2 - 1); k++)
                        cost += turf.Floors[(y + k / 2 - 1) * turf.Cols + x + k % 2 - 1] == Floor.Grass ? 0.18f : 0f;
                    Cost[y * Cols + x] = cost;
                    if (room >= 1.4f)
                        Open.Add(y * Cols + x);
                }
            }
        }
    }

    // ------------------------------------------------------------------ a loop
    private static Draft? Loop(Map map, Random dice)
    {
        // a few points around a middle, some near and some far
        int heart = map.Open[dice.Next(map.Open.Count)], stops = dice.Next(3, 7);
        var middle = new Vector2(heart % map.Cols, heart / map.Cols);
        float size = MathHelper.Lerp(9f, MathF.Max(map.Cols, map.Rows) * 0.42f, dice.NextSingle()), turn = dice.NextSingle() * MathF.Tau;
        var goals = new List<int>();
        for (int k = 0; k < stops; k++)
        {
            float angle = turn + (k + dice.NextSingle() * 0.5f) * MathF.Tau / stops, far = size * (0.55f + dice.NextSingle() * 0.75f);
            var want = middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * far;
            int best = -1;
            float least = 12f * 12f;
            foreach (int at in map.Open)
            {
                float off = Vector2.DistanceSquared(new Vector2(at % map.Cols, at / map.Cols), want);
                if (off < least)
                    (best, least) = (at, off);
            }
            if (best >= 0 && !goals.Contains(best))
                goals.Add(best);
        }
        if (goals.Count < 3)
            return null;

        var used = new float[map.Cost.Length];
        var line = new List<Vector2>();
        for (int k = 0; k < goals.Count; k++)
        {
            if (Go(map, goals[k], goals[(k + 1) % goals.Count], used) is not { Count: > 1 } leg)
                return null;
            int from = line.Count;
            for (int i = 0; i + 1 < leg.Count; i++)
                line.Add(new Vector2(leg[i] % map.Cols, leg[i] / map.Cols));
            // nobody goes back by where they came, unless there is no other way
            for (int i = Math.Max(0, from - 5); i < line.Count - 5; i++)
                Mark(map, used, line[i]);
        }
        Cut(line);
        if (line.Count < 36)
            return null;
        return Finish(map, line, closed: true);
    }

    /// <summary>The best way between two corners, going around what is already road.</summary>
    private static List<int>? Go(Map map, int from, int to, float[] used)
    {
        int cols = map.Cols;
        var cost = new float[map.Cost.Length];
        Array.Fill(cost, float.MaxValue);
        var came = new int[map.Cost.Length];
        var next = new PriorityQueue<int, float>();
        int tx = to % cols, ty = to / cols;
        cost[from] = 0f;
        came[from] = -1;
        next.Enqueue(from, 0f);
        while (next.TryDequeue(out int at, out _))
        {
            if (at == to)
                break;
            int x = at % cols, y = at / cols;
            for (int k = 0; k < 9; k++)
            {
                int i = k % 3 - 1, j = k / 3 - 1, nx = x + i, ny = y + j;
                if (k == 4 || nx < 0 || ny < 0 || nx >= cols || ny >= map.Rows)
                    continue;
                int there = ny * cols + nx;
                if (map.Cost[there] < 0f)
                    continue;
                float much = cost[at] + (i != 0 && j != 0 ? 1.414f : 1f) * (map.Cost[there] + used[there]);
                if (much >= cost[there])
                    continue;
                cost[there] = much;
                came[there] = at;
                next.Enqueue(there, much + MathF.Sqrt((nx - tx) * (nx - tx) + (ny - ty) * (ny - ty)));
            }
        }
        if (cost[to] == float.MaxValue)
            return null;
        var way = new List<int>();
        for (int at = to; at >= 0; at = came[at])
            way.Add(at);
        way.Reverse();
        return way;
    }

    private static void Mark(Map map, float[] used, Vector2 at)
    {
        const int reach = 4;
        for (int j = -reach; j <= reach; j++)
        {
            for (int i = -reach; i <= reach; i++)
            {
                int x = (int)at.X + i, y = (int)at.Y + j;
                float far = MathF.Sqrt(i * i + j * j);
                if (far <= reach && x >= 0 && y >= 0 && x < map.Cols && y < map.Rows)
                    used[y * map.Cols + x] = MathF.Max(used[y * map.Cols + x], far < 2.5f ? 40f : 7f);
            }
        }
    }

    /// <summary>Where the line goes into a dead end and comes back, it does not go in.</summary>
    private static void Cut(List<Vector2> line)
    {
        const int longest = 40;
        for (int k = 0; k < line.Count; k++)
        {
            for (int far = Math.Min(longest, line.Count / 3); far > 4; far--)
            {
                int other = (k + far) % line.Count;
                if (Vector2.DistanceSquared(line[k], line[other]) > 2.6f * 2.6f || far < 9 && Vector2.DistanceSquared(line[k], line[other]) > far * far * 0.12f)
                    continue;
                if (other > k)
                {
                    line.RemoveRange(k + 1, other - k - 1);
                }
                else
                {
                    line.RemoveRange(k + 1, line.Count - k - 1);
                    line.RemoveRange(0, other);
                    return;
                }
                break;
            }
        }
    }

    // ------------------------------------------------------------------ a line that nobody can call a road yet
    /// <summary>Softens the line, gives it as much width as there is and says how good it is; null when it is not good at all.</summary>
    private static Draft? Finish(Map map, List<Vector2> rough, bool closed)
    {
        Vector2[] line = Even(rough, closed);
        for (int round = 0; round < 70; round++)
        {
            int n = line.Length;
            var next = (Vector2[])line.Clone();
            for (int k = closed ? 0 : 1; k < (closed ? n : n - 1); k++)
            {
                Vector2 At(int i) => line[closed ? (i % n + n) % n : Math.Clamp(i, 0, n - 1)];
                Vector2 near = (At(k - 1) + At(k + 1)) / 2f, farther = (At(k - 3) + At(k + 3)) / 2f;
                next[k] = line[k] + (near - line[k]) * 0.4f + (farther - line[k]) * 0.16f;
            }
            if (closed)
                Swell(line, next);
            for (int k = closed ? 0 : 1; k < (closed ? n : n - 1); k++)
            {
                float room = map.Field.At(next[k]), want = 2.3f;
                if (room < want)
                    next[k] += map.Field.Out(next[k]) * MathF.Min(0.4f, (want - room) * (room < 1.2f ? 0.5f : 0.16f));
            }
            line = next;
            if (round % 14 == 13)
                line = Even(line, closed);
        }

        int count = line.Length;
        if (count < 32)
            return null;                                    // it went around nothing, and has closed on itself
        var half = new float[count];
        for (int k = 0; k < count; k++)
            half[k] = MathF.Min(Track.Most, map.Field.At(line[k]) - 0.12f);
        // two stretches of road that go side by side leave some grass between them
        for (int k = 0; k < count; k++)
        {
            for (int i = k + 9; i < count; i++)
            {
                if (closed && count - (i - k) < 9)
                    continue;
                float far = Vector2.Distance(line[k], line[i]);
                if (far >= Track.Most * 2f + 0.8f)
                    continue;
                if (far < Beside - 0.4f)
                    return null;
                float each = (far - 0.8f) / 2f;
                (half[k], half[i]) = (MathF.Min(half[k], each), MathF.Min(half[i], each));
            }
        }
        for (int round = 0; round < 3; round++)
        {
            float[] was = (float[])half.Clone();
            for (int k = 0; k < count; k++)
            {
                float a = was[closed ? (k + count - 1) % count : Math.Max(0, k - 1)], b = was[closed ? (k + 1) % count : Math.Min(count - 1, k + 1)];
                half[k] = MathF.Min(was[k], (a + b) / 2f + 0.12f);
            }
        }
        if (half.Min() < 0.8f)
            return null;                                    // a bridge of two tiles is enough; a path of one is not

        // it starts in the longest straight, not far from its beginning
        int start = 0;
        float straight = 0f;
        if (closed)
        {
            for (int k = 0; k < count; k++)
            {
                float score = 0f, bends = 0f;
                for (int i = 0; i < 15; i++)
                {
                    int at = (k + i - 9 + count) % count;
                    bends += MathF.Abs(TurnAt(line, at, closed));
                    if (bends > 0.35f)
                        break;
                    score += 0.6f + half[at] * 0.4f;
                }
                if (score > straight)
                    (start, straight) = (k, score);
            }
            line = line.Skip(start).Concat(line.Take(start)).ToArray();
            half = half.Skip(start).Concat(half.Take(start)).ToArray();
        }
        if (Track.Along(map.Turf.Name, Way.Road, closed, line, half) is not { } track)
            return null;

        // it is looked at as it will be: with its knots, and not as it was thought
        float turns = 0f, sharp = 0f, wide = 0f, less = 0f;
        for (int k = 0; k < track.Count; k++)
        {
            float bend = MathF.Abs(track.Bend[k]);
            if (map.Field.At(track.Line[k]) < 0.66f)
                return null;
            turns += bend * Track.Step;
            sharp += MathF.Max(0f, bend - 0.42f) * Track.Step;
            wide += track.Half[k];
        }
        if (sharp > 2.4f)
            return null;
        foreach (int tile in Under(map.Turf, track, 0.2f))
            less += map.Turf.Lots[tile] switch { Lot.Rock => 1f, Lot.Tree => 0.8f, Lot.Soft => 0.08f, _ => 0f };
        float length = track.Length, long_ = closed ? length < 60f ? (length - 60f) * 0.09f : MathF.Min(length, 260f) / 75f : length / 60f;
        float fine = long_ + MathF.Min(3.2f, turns / MathF.Tau) * 1.3f + wide / track.Count * 1.7f + MathF.Min(1f, straight / 14f) * 1.2f - sharp * 0.9f - MathF.Min(4f, less * 0.07f);
        return new Draft(track, fine);
    }

    /// <summary>To soften a loop makes it smaller, until it closes on itself: it is blown up again to the size that it had.</summary>
    private static void Swell(Vector2[] was, Vector2[] now)
    {
        int n = now.Length;
        float lost = 0f, around = 0f;
        for (int k = 0; k < n; k++)
        {
            Vector2 a = was[k], b = was[(k + 1) % n], c = now[k], d = now[(k + 1) % n];
            lost += (a.X * b.Y - a.Y * b.X - c.X * d.Y + c.Y * d.X) / 2f;
            around += Vector2.Distance(c, d);
        }
        if (around < 1f)
            return;
        float by = Math.Clamp(lost / around, -0.5f, 0.5f);
        var old = (Vector2[])now.Clone();
        for (int k = 0; k < n; k++)
        {
            Vector2 way = old[(k + 1) % n] - old[(k + n - 1) % n];
            float far = way.Length();
            if (far > 0.001f)
                now[k] += new Vector2(way.Y, -way.X) / far * by;
        }
    }

    private static float TurnAt(Vector2[] line, int k, bool closed)
    {
        int n = line.Length;
        Vector2 At(int i) => line[closed ? (i % n + n) % n : Math.Clamp(i, 0, n - 1)];
        Vector2 a = At(k) - At(k - 1), b = At(k + 1) - At(k);
        return MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b));
    }

    /// <summary>The same line with a point in every tile.</summary>
    private static Vector2[] Even(IReadOnlyList<Vector2> line, bool closed)
    {
        int n = line.Count, last = closed ? n : n - 1;
        float length = 0f;
        for (int k = 0; k < last; k++)
            length += Vector2.Distance(line[k], line[(k + 1) % n]);
        int many = Math.Max(8, (int)MathF.Round(length));
        float step = length / many, gone = 0f;
        var even = new List<Vector2> { line[0] };
        for (int k = 0; k < last && even.Count < many; k++)
        {
            Vector2 from = line[k], to = line[(k + 1) % n];
            float far = Vector2.Distance(from, to);
            while (even.Count < many && gone + far >= step * even.Count - 0.0001f)
                even.Add(Vector2.Lerp(from, to, far < 0.0001f ? 0f : Math.Clamp((step * even.Count - gone) / far, 0f, 1f)));
            gone += far;
        }
        if (!closed)
            even.Add(line[n - 1]);
        return even.ToArray();
    }

    /// <summary>The tiles that a road covers.</summary>
    /// <param name="more">How much farther than its edge.</param>
    public static HashSet<int> Under(Turf turf, Track track, float more)
    {
        var tiles = new HashSet<int>();
        for (int k = 0; k < track.Count; k++)
        {
            Vector2 at = track.Line[k];
            float reach = track.Half[k] + more;
            for (int y = (int)MathF.Floor(at.Y - reach); y <= (int)MathF.Floor(at.Y + reach); y++)
            {
                for (int x = (int)MathF.Floor(at.X - reach); x <= (int)MathF.Floor(at.X + reach); x++)
                {
                    float dx = MathF.Max(0f, MathF.Max(x - at.X, at.X - x - 1f)), dy = MathF.Max(0f, MathF.Max(y - at.Y, at.Y - y - 1f));
                    if (dx * dx + dy * dy < reach * reach && turf.Inside(x, y))
                        tiles.Add(y * turf.Cols + x);
                }
            }
        }
        return tiles;
    }

    // ------------------------------------------------------------------ from one end to the other
    /// <summary>Where there is no loop, the race goes only once from one end of the place to the other.</summary>
    private static Draft? Dash(Map map)
    {
        var free = new float[map.Cost.Length];
        var wide = new HashSet<int>(map.Open);
        int Farthest(int from)
        {
            var seen = new bool[map.Cost.Length];
            var next = new Queue<int>();
            seen[from] = true;
            next.Enqueue(from);
            int last = from;
            while (next.TryDequeue(out int at))
            {
                last = wide.Contains(at) ? at : last;
                foreach (int by in new[] { -1, 1, -map.Cols, map.Cols })
                {
                    int there = at + by;
                    if (there < 0 || there >= seen.Length || seen[there] || map.Cost[there] < 0f || Math.Abs(there % map.Cols - at % map.Cols) > 1)
                        continue;
                    seen[there] = true;
                    next.Enqueue(there);
                }
            }
            return last;
        }
        Draft? best = null;
        foreach (int from in new[] { map.Open[0], map.Open[map.Open.Count / 2], map.Open[^1] })
        {
            int a = Farthest(from), b = Farthest(a);
            if (Go(map, a, b, free) is { Count: > 34 } way && Finish(map, way.Select(at => new Vector2(at % map.Cols, at / map.Cols)).ToList(), closed: false) is { } draft && (best == null || draft.Track.Length > best.Track.Length))
                best = draft;
        }
        return best;
    }
}
