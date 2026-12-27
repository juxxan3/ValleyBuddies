using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>A ring of cloud that has to be crossed.</summary>
internal sealed class Ring
{
    public Vector3 At;

    /// <summary>How high it was thought of: it goes up when there turns out to be a hill or a roof in it.</summary>
    public float Wish;

    public float Heading, Radius;

    /// <summary>A golden one fills all the wind, and it is a little smaller.</summary>
    public bool IsGold;

    /// <summary>The way through it.</summary>
    public Vector2 Way => new(MathF.Sin(Heading), -MathF.Cos(Heading));
}

/// <summary>
/// The way of a race in the air: rings of cloud over the islands that the farmer already knows, and the clouds between them. It is
/// always the same one from the same place, so there is a time to beat.
/// </summary>
internal sealed class RingCourse
{
    /// <summary>The way around the nearest places, the one around some more, the low one over the roofs, and the one to the next island.</summary>
    public const string Short = "short", Grand = "grand", Low = "low", Dare = "dare";

    /// <summary>How far, at most, the places of a race are, and how long its way can be.</summary>
    private const float Reach = 430f, Longest = 2100f;

    /// <summary>How much a ring can be over the one before it, for each tile between them: any plane can climb that.</summary>
    private const float Climb = 0.27f, Highest = 50f;

    /// <summary>Half of how wide a way there and back is: with less, no plane could take its bends.</summary>
    private const float Slim = 42f;

    /// <summary>How long a challenge is, at least.</summary>
    private const float LeastDare = 330f;

    public readonly string Kind;
    public readonly List<Ring> Rings;
    public readonly int Laps;

    /// <summary>Where everybody waits for the start, and to where they look.</summary>
    public Vector3 Start;
    public readonly float Heading;

    /// <summary>How far each ring is from the start, along the way, for a whole race.</summary>
    private readonly float[] _along;

    public RingCourse(string kind, List<Ring> rings, int laps, Vector3 start, float heading)
    {
        (Kind, Rings, Laps, Start, Heading) = (kind, rings, laps, start, heading);
        _along = new float[Total];
        for (int k = 0; k < Total; k++)
            _along[k] = (k == 0 ? 0f : _along[k - 1]) + Vector2.Distance(Flat(k == 0 ? start : At(k - 1).At), Flat(At(k).At));
    }

    /// <summary>One that ends where it began has to go through its first ring once more.</summary>
    public bool IsLoop => Kind != Dare;

    /// <summary>How many rings there are to cross in all.</summary>
    public int Total => Rings.Count * Laps + (IsLoop ? 1 : 0);

    public float Length => _along[^1];

    public Ring At(int k) => Rings[k % Rings.Count];

    /// <summary>How far somebody has gone who still has to cross that ring.</summary>
    public float GoneAt(int next, Vector3 at) => next >= Total ? Length : _along[next] - Vector2.Distance(Flat(at), Flat(At(next).At));

    private static Vector2 Flat(Vector3 at) => new(at.X, at.Y);

    /// <summary>A name for its record: the same way has the same one, today and tomorrow.</summary>
    public string Code
    {
        get
        {
            uint dice = 2166136261;
            foreach (Ring ring in Rings)
            {
                foreach (int part in new[] { (int)MathF.Round(ring.At.X), (int)MathF.Round(ring.At.Y) })
                    dice = unchecked((dice ^ (uint)part) * 16777619);
            }
            return Kind + Laps + "." + dice.ToString("x8");
        }
    }

    // ------------------------------------------------------------------ thinking of one
    /// <summary>The races that there can be from a place, from the shortest to the longest.</summary>
    public static List<RingCourse> Plan(Archipelago sky, Haven from)
    {
        var all = new List<RingCourse>();
        if (!from.Known || from.Failed)
            return all;
        Vector2 home = from.Plot.Middle;
        List<Haven> near = sky.All.Where(each => each != from && each.Known && !each.Failed && each.Plot.Away(home.X, home.Y) < Reach).OrderBy(each => Vector2.DistanceSquared(each.Plot.Middle, home)).ToList();
        foreach ((string kind, int many) in new[] { (Short, 2), (Grand, 6) })
        {
            if (near.Count < (kind == Short ? 1 : 3))
                continue;
            List<Vector2> stops = near.Take(many).Select(static each => each.Plot.Middle).Append(home).ToList();
            var middle = new Vector2(stops.Average(static each => each.X), stops.Average(static each => each.Y));
            stops = stops.OrderBy(each => MathF.Atan2(each.Y - middle.Y, each.X - middle.X)).ToList();
            // the places that are in a row would make a way with two bends that nobody can take: there and back, each time by its own side
            (Vector2 a, Vector2 b) = stops.SelectMany(one => stops.Select(other => (one, other))).MaxBy(static pair => Vector2.DistanceSquared(pair.one, pair.other));
            Vector2 way = Vector2.Normalize(b - a), side = new(-way.Y, way.X);
            if (stops.Max(each => Vector2.Dot(each - a, side)) - stops.Min(each => Vector2.Dot(each - a, side)) < Slim * 2f)
                stops = new List<Vector2> { a + side * Slim, (a + b) / 2f + side * Slim, b + side * Slim, b - side * Slim, (a + b) / 2f - side * Slim, a - side * Slim };
            int first = Enumerable.Range(0, stops.Count).MinBy(k => Vector2.DistanceSquared(stops[k], home));
            stops = stops.Skip(first).Concat(stops.Take(first)).ToList();
            if (Lay(kind, stops, 54f, 9f) is { } course && course.Length <= Longest)
                all.Add(course);
        }
        // around the place itself, over its roofs
        float wide = Math.Clamp(from.Plot.Cols * 0.36f, 30f, 62f), tall = Math.Clamp(from.Plot.Rows * 0.36f, 30f, 62f);
        var around = new List<Vector2>();
        for (int k = 0; k < 8; k++)
            around.Add(home + new Vector2(MathF.Cos(k * MathF.Tau / 8f) * wide, MathF.Sin(k * MathF.Tau / 8f) * tall));
        if (Lay(Low, around, 36f, 3.5f) is { } low)
            all.Insert(0, low);
        foreach (RingCourse course in all)
            course.Settle(sky, null);
        return all;
    }

    /// <summary>Rings along a soft line that goes by some points and comes back to the first one.</summary>
    /// <param name="step">How far a ring is from the next one.</param>
    /// <param name="aside">How far they can be from the line.</param>
    private static RingCourse? Lay(string kind, List<Vector2> stops, float step, float aside)
    {
        var line = new List<Vector2>();
        for (int k = 0; k < stops.Count; k++)
        {
            Vector2 a = stops[(k + stops.Count - 1) % stops.Count], b = stops[k], c = stops[(k + 1) % stops.Count], d = stops[(k + 2) % stops.Count];
            for (int n = 0; n < 40; n++)
                line.Add(Vector2.CatmullRom(a, b, c, d, n / 40f));
        }
        var along = new float[line.Count + 1];
        for (int k = 0; k < line.Count; k++)
            along[k + 1] = along[k] + Vector2.Distance(line[k], line[(k + 1) % line.Count]);
        float length = along[^1];
        if (length < 120f)
            return null;
        (Vector2 At, Vector2 Way) On(float s)
        {
            s = (s % length + length) % length;
            int k = Array.BinarySearch(along, s);
            k = Math.Clamp(k < 0 ? ~k - 1 : k, 0, line.Count - 1);
            Vector2 from = line[k], to = line[(k + 1) % line.Count];
            return (Vector2.Lerp(from, to, (s - along[k]) / MathF.Max(0.001f, along[k + 1] - along[k])), Vector2.Normalize(to - from));
        }
        int many = Math.Max(5, (int)MathF.Round(length / step)), laps = length < 860f ? length < 330f ? 3 : 2 : 1, seed = (int)MathF.Round(stops[0].X * 3f + stops[0].Y * 7f) + stops.Count * 101;
        var rings = new List<Ring>();
        for (int k = 0; k < many; k++)
        {
            (Vector2 at, Vector2 way) = On(12f + (k + 0.5f) * length / many);
            // from side to side, and up and down
            float side = (Grain.Dice(seed + k, 17) * 2f - 1f) * aside, high = kind == Low ? 3f + Grain.Dice(seed + k, 41) * 5f : 4f + Grain.Dice(seed + k, 41) * 15f;
            Vector2 spot = k == 0 ? at : at + new Vector2(-way.Y, way.X) * side;
            rings.Add(new Ring { At = new Vector3(spot, high), Wish = high, Radius = 5f });
        }
        Dress(rings, isLoop: true);
        Vector2 back = rings[0].Way * 36f;
        return new RingCourse(kind, rings, laps, rings[0].At - new Vector3(back, 0f), rings[0].Heading);
    }

    /// <summary>To where each ring looks, and which ones are golden.</summary>
    private static void Dress(List<Ring> rings, bool isLoop)
    {
        for (int k = 0; k < rings.Count; k++)
        {
            Vector3 before = rings[isLoop ? (k + rings.Count - 1) % rings.Count : Math.Max(0, k - 1)].At, after = rings[isLoop ? (k + 1) % rings.Count : Math.Min(rings.Count - 1, k + 1)].At, way = after - before;
            rings[k].Heading = MathF.Atan2(way.X, -way.Y);
            if (k % 4 == 3 && k < rings.Count - 1)
                (rings[k].IsGold, rings[k].Radius) = (true, 4f);
        }
    }

    /// <summary>The way to the next island that there is more or less ahead; nothing when there is none that is worth it.</summary>
    public static (RingCourse Course, Haven To)? Ahead(Archipelago sky, Flyer me)
    {
        Haven? best = null;
        float least = float.MaxValue;
        var from = new Vector2(me.At.X, me.At.Y);
        foreach (Haven each in sky.All)
        {
            float away = Vector2.Distance(each.Plot.Middle, from);
            if (!each.Known || each.Failed || away is < 130f or > 640f || each.Plot.Away(from.X, from.Y) < 45f)
                continue;
            Vector2 to = each.Plot.Middle - from;
            // what is too near is over before it begins
            float cost = (away < 260f ? 900f - away : away) * (1f + MathF.Abs(MathHelper.WrapAngle(MathF.Atan2(to.X, -to.Y) - me.Heading)) * 0.7f);
            if (cost < least)
                (best, least) = (each, cost);
        }
        if (best == null)
            return null;
        Vector2 way = Vector2.Normalize(best.Plot.Middle - from), side = new(-way.Y, way.X), start = from + new Vector2(MathF.Sin(me.Heading), -MathF.Cos(me.Heading)) * 16f + way * 16f;
        Vector2 end = best.Plot.Middle;

        // to a near island they go around, by the side to which they already look
        float bend = 0f, turned = MathHelper.WrapAngle(me.Heading - MathF.Atan2(way.X, -way.Y)) >= 0f ? 1f : -1f;
        Vector2 On(float t) => Vector2.Lerp(start, end, t) + side * (MathF.Sin(t * MathF.PI) * bend);
        float Run()
        {
            float run = 0f;
            for (int k = 0; k < 24; k++)
                run += Vector2.Distance(On(k / 24f), On((k + 1) / 24f));
            return run;
        }
        while (Run() < LeastDare && MathF.Abs(bend) < 170f)
            bend += turned * 8f;
        int many = Math.Clamp((int)MathF.Round(Run() / 52f), 3, 9);
        Vector2 first = Vector2.Normalize(On(0.08f) - start);
        var rings = new List<Ring>();
        for (int k = 1; k <= many; k++)
        {
            bool isLast = k == many;
            float high = isLast ? 9f : 5f + Grain.Dice(k * 31 + (int)start.X, 5) * 12f;
            Vector2 at = On(k / (float)many) + (isLast || k == 1 ? Vector2.Zero : side * ((Grain.Dice((int)start.Y, k * 13) * 2f - 1f) * 10f));
            rings.Add(new Ring { At = new Vector3(at, high), Wish = high, Radius = isLast ? 7f : 5f });
        }
        Dress(rings, isLoop: false);
        rings[^1].IsGold = true;
        var course = new RingCourse(Dare, rings, 1, new Vector3(start, Math.Clamp(me.At.Z, 9f, 30f)), MathF.Atan2(first.X, -first.Y));
        course.Settle(sky, null);
        return (course, best);
    }

    /// <summary>Over a hill, a roof or a tree the rings go up. The ones that are near somebody do not move any more.</summary>
    public void Settle(Archipelago sky, Vector3? near)
    {
        bool IsFixed(Ring ring) => near is { } at && Vector2.DistanceSquared(Flat(ring.At), Flat(at)) < 105f * 105f;
        int many = Rings.Count;
        Span<float> high = stackalloc float[many];
        for (int k = 0; k < many; k++)
        {
            Ring ring = Rings[k];
            high[k] = IsFixed(ring) ? ring.At.Z : MathF.Max(MathF.Max(ring.Wish, Archipelago.SeaLevel + 8f), Landmarks.Around(sky, ring.At.X, ring.At.Y, ring.Radius) + ring.Radius + 1.6f);
        }
        // nobody has to climb like a lift: the ones around a high ring go up with it
        for (int turn = 0; turn < 2; turn++)
        {
            for (int n = 0; n < many * 2; n++)
            {
                int k = turn == 0 ? n % many : many - 1 - n % many, other = turn == 0 ? k + 1 : k - 1;
                if (IsLoop)
                    other = (other + many) % many;
                if (other < 0 || other >= many)
                    continue;
                float room = Vector2.Distance(Flat(Rings[k].At), Flat(Rings[other].At)) * Climb;
                if (!IsFixed(Rings[other]))
                    high[other] = MathF.Max(high[other], high[k] - room);
            }
        }
        for (int k = 0; k < many; k++)
            Rings[k].At.Z = MathF.Min(high[k], Highest);
        if (near == null)
            Start.Z = Math.Clamp(MathF.Max(IsLoop ? Rings[0].At.Z : Start.Z, Landmarks.Around(sky, Start.X, Start.Y, 13f) + 3.5f), 4f, Highest);
    }

    // ------------------------------------------------------------------ told to somebody else
    /// <summary>A ring as it is told to another computer: from the nearest place, that may be in another spot of the sky there.</summary>
    public sealed class Mark
    {
        public string Near { get; set; } = string.Empty;
        public float X { get; set; }
        public float Y { get; set; }
        public float High { get; set; }
        public float Radius { get; set; }
        public bool Gold { get; set; }
    }

    /// <summary>The start first, and then each ring.</summary>
    public List<Mark> Told(Archipelago sky)
    {
        Mark Of(Vector3 at, float radius, bool isGold)
        {
            Haven near = sky.Nearest(at.X, at.Y, out _)!;
            return new Mark { Near = near.Plot.Name, X = at.X - near.Plot.X, Y = at.Y - near.Plot.Y, High = at.Z, Radius = radius, Gold = isGold };
        }
        return Rings.Select(static each => (each.At, each.Radius, each.IsGold)).Prepend((Start, 0f, false)).Select(each => Of(each.Item1, each.Item2, each.Item3)).ToList();
    }

    /// <summary>The way to an island that another player has thought of; nothing when here there is no such place.</summary>
    public static RingCourse? Heard(Archipelago sky, IReadOnlyList<Mark>? marks)
    {
        if (marks is not { Count: > 2 and < 40 })
            return null;
        var spots = new List<Vector3>();
        foreach (Mark mark in marks)
        {
            if (sky.Of(mark.Near) is not { } near)
                return null;
            spots.Add(new Vector3(near.Plot.X + mark.X, near.Plot.Y + mark.Y, mark.High));
        }
        var rings = new List<Ring>();
        for (int k = 1; k < spots.Count; k++)
            rings.Add(new Ring { At = spots[k], Wish = spots[k].Z, Radius = Math.Clamp(marks[k].Radius, 3f, 9f) });
        Dress(rings, isLoop: false);
        for (int k = 0; k < rings.Count; k++)
            (rings[k].IsGold, rings[k].Radius) = (marks[k + 1].Gold, Math.Clamp(marks[k + 1].Radius, 3f, 9f));
        Vector3 way = rings[^1].At - spots[0];
        return new RingCourse(Dare, rings, 1, spots[0], MathF.Atan2(way.X, -way.Y));
    }

    // ------------------------------------------------------------------ to the image
    /// <summary>Two points of light that go around each ring, and the puffs of which it is made.</summary>
    private const int Puffs = 30, Sparks = 26;

    /// <summary>The whole way, for whoever looks at it from above.</summary>
    public void Gather(Scene scene)
    {
        for (int k = 0; k < Rings.Count; k++)
            Draw(scene, Rings[k], 1f, k == 0, 1.7f);
    }

    /// <summary>One ring.</summary>
    /// <param name="open">1 when it is whole; less while it comes, and more when it comes apart.</param>
    /// <param name="isNext">It is the one that has to be crossed now.</param>
    /// <param name="stout">How thick it is.</param>
    public static void Draw(Scene scene, Ring ring, float open, bool isNext, float stout = 1f)
    {
        float dx = ring.At.X - scene.Lens.X, dy = ring.At.Y - scene.Lens.Y;
        if (open <= 0.02f || dx * scene.Lens.AheadX + dy * scene.Lens.AheadY < -ring.Radius * 2f)
            return;
        var side = new Vector3(MathF.Cos(ring.Heading), MathF.Sin(ring.Heading), 0f);
        var ahead = new Vector3(MathF.Sin(ring.Heading), -MathF.Cos(ring.Heading), 0f);
        float clock = scene.Clock, gone = MathF.Max(0f, open - 1f), shown = MathF.Min(1f, open) * MathF.Max(0f, 1f - gone), radius = ring.Radius * (0.4f + 0.6f * MathF.Min(1f, open) + gone * 0.7f);
        for (int k = 0; k < Puffs; k++)
        {
            float turn = k * MathF.Tau / Puffs + clock * 0.12f, breath = MathF.Sin(clock * 1.7f + k * 2.1f);
            Vector3 at = ring.At + (side * MathF.Cos(turn) + Vector3.UnitZ * MathF.Sin(turn)) * (radius + 0.55f + breath * 0.12f) + ahead * (breath * 0.2f);
            Motes.Speck(scene.Lens, at, (1.5f + (k * 7 % 5) * 0.12f) * stout * shown, (uint)(255 - k * 5 % 3 * 9), scene.Dots, least: 1.5f, most: 110f, ball: true);
        }
        if (!isNext && !ring.IsGold)
            return;
        // the next one has its lights on: they go around it inside, where they are seen against the sky
        for (int k = 0; k < Sparks; k++)
        {
            float turn = k * MathF.Tau / Sparks - clock * (isNext ? 1.5f : 0.5f), beat = isNext ? 0.75f + 0.25f * MathF.Sin(clock * 5f + k * 0.9f) : 0.6f;
            Vector3 at = ring.At + (side * MathF.Cos(turn) + Vector3.UnitZ * MathF.Sin(turn)) * (radius - 0.45f) - ahead * 0.7f;
            uint tone = ring.IsGold ? Dyes.Of(Dyes.Gold, k % 3 == 0 ? 5 : 4) : k % 2 == 0 ? Dyes.Of(Dyes.Orange, 4) : Dyes.Of(Dyes.Gold, 5);
            Motes.Speck(scene.Lens, at, 0.5f * beat * stout * shown, tone, scene.Dots, least: 1f, most: 40f, lit: 255);
        }
    }
}
