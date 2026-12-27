using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>What a race runs on.</summary>
internal enum Way : byte { Road, Water }

/// <summary>
/// The line that a race follows, in the tiles of its place. It is born from a few knots, always the same way, so a short code is
/// enough to have the same track again in another farm.
/// </summary>
internal sealed class Track
{
    /// <summary>How far apart the points of the line are, in tiles.</summary>
    public const float Step = 0.5f;

    /// <summary>The narrowest and the widest that it can be, from its middle to its edge.</summary>
    public const float Least = 1f, Most = 2.5f;

    /// <summary>What the knots are rounded to, and how far apart they are when somebody else makes the line.</summary>
    private const float Grid = 0.125f, Apart = 2.6f;

    /// <summary>A knot: where it is and how wide the track is there, from its middle to its edge.</summary>
    internal readonly record struct Knot(Vector2 At, float Half);

    public readonly string Place;
    public readonly Way Way;

    /// <summary>Whether it ends where it begins; if not, it is run only once, from one end to the other.</summary>
    public readonly bool Closed;

    public readonly Knot[] Knots;

    /// <summary>The middle of the road, and half its width, every <see cref="Step"/>.</summary>
    public readonly Vector2[] Line;
    public readonly float[] Half;

    /// <summary>Where each point looks, and how much it turns there, in radians for each tile: to the right it is positive.</summary>
    public readonly float[] Heading, Bend;

    /// <summary>In tiles.</summary>
    public readonly float Length;

    private readonly float _apart;

    private Track(string place, Way way, bool closed, Knot[] knots)
    {
        (Place, Way, Closed, Knots) = (place, way, closed, knots);
        (Line, Half, _apart) = Spread(knots, closed);
        int n = Line.Length;
        Length = _apart * (closed ? n : n - 1);
        Heading = new float[n];
        Bend = new float[n];
        for (int k = 0; k < n; k++)
        {
            Vector2 way_ = Point(k + 1) - Point(k - 1);
            Heading[k] = MathF.Atan2(way_.X, -way_.Y);
        }
        for (int k = 0; k < n; k++)
        {
            int a = Index(k - 2), b = Index(k + 2);
            Bend[k] = MathHelper.WrapAngle(Heading[b] - Heading[a]) / (_apart * 4f);
        }
    }

    /// <summary>The track that goes through some knots; null when there are too few of them.</summary>
    public static Track? Of(string place, Way way, bool closed, IReadOnlyList<Knot> knots)
    {
        if (knots.Count < 4)
            return null;
        var round = new Knot[knots.Count];
        for (int k = 0; k < round.Length; k++)
        {
            Knot each = knots[k];
            round[k] = new Knot(new Vector2(MathF.Round(each.At.X / Grid) * Grid, MathF.Round(each.At.Y / Grid) * Grid), Math.Clamp(MathF.Round(each.Half / Grid) * Grid, Least, Most));
        }
        var track = new Track(place, way, closed, round);
        return track.Line.Length < 24 ? null : track;
    }

    /// <summary>The same with a knot only every few tiles, for a line that has many points.</summary>
    public static Track? Along(string place, Way way, bool closed, Vector2[] line, float[] half)
    {
        float length = 0f;
        int n = line.Length;
        for (int k = 0; k + 1 < n || closed && k < n; k++)
            length += Vector2.Distance(line[k], line[(k + 1) % n]);
        int many = Math.Max(6, (int)MathF.Round(length / Apart));
        float step = length / (closed ? many : many - 1), gone = 0f;
        var knots = new List<Knot> { new(line[0], half[0]) };
        for (int k = 0; knots.Count < many && (k + 1 < n || closed && k < n); k++)
        {
            int next = (k + 1) % n;
            float far = Vector2.Distance(line[k], line[next]);
            while (knots.Count < many && gone + far >= step * knots.Count - 0.001f)
            {
                float t = far < 0.0001f ? 0f : Math.Clamp((step * knots.Count - gone) / far, 0f, 1f);
                knots.Add(new Knot(Vector2.Lerp(line[k], line[next], t), MathHelper.Lerp(half[k], half[next], t)));
            }
            gone += far;
        }
        return Of(place, way, closed, knots);
    }

    /// <summary>A soft curve through all the knots and, on it, points as far apart as each other.</summary>
    private static (Vector2[] Line, float[] Half, float Apart) Spread(Knot[] knots, bool closed)
    {
        const int fine = 12;
        int n = knots.Length, last = closed ? n : n - 1;
        var curve = new List<(Vector2 At, float Half)>(n * fine + 1);
        Knot At(int k) => closed ? knots[(k % n + n) % n] : knots[Math.Clamp(k, 0, n - 1)];
        for (int k = 0; k < last; k++)
        {
            for (int i = 0; i < fine; i++)
            {
                float t = i / (float)fine;
                curve.Add((Vector2.CatmullRom(At(k - 1).At, At(k).At, At(k + 1).At, At(k + 2).At, t), MathHelper.Lerp(At(k).Half, At(k + 1).Half, t * t * (3f - 2f * t))));
            }
        }
        curve.Add(closed ? curve[0] : (knots[n - 1].At, knots[n - 1].Half));
        float length = 0f;
        for (int k = 0; k + 1 < curve.Count; k++)
            length += Vector2.Distance(curve[k].At, curve[k + 1].At);
        int many = Math.Max(4, (int)MathF.Round(length / Step));
        float apart = length / many, gone = 0f;
        int count = closed ? many : many + 1;
        var line = new Vector2[count];
        var half = new float[count];
        (line[0], half[0]) = curve[0];
        int done = 1;
        for (int k = 0; k + 1 < curve.Count && done < count; k++)
        {
            float far = Vector2.Distance(curve[k].At, curve[k + 1].At);
            while (done < count && gone + far >= apart * done - 0.0001f)
            {
                float t = far < 0.0001f ? 0f : Math.Clamp((apart * done - gone) / far, 0f, 1f);
                (line[done], half[done]) = (Vector2.Lerp(curve[k].At, curve[k + 1].At, t), MathHelper.Lerp(curve[k].Half, curve[k + 1].Half, t));
                done++;
            }
            gone += far;
        }
        for (; done < count; done++)
            (line[done], half[done]) = curve[^1];
        return (line, half, apart);
    }

    // ------------------------------------------------------------------ along the line
    public int Count => Line.Length;

    /// <summary>The number of a point, once around if it is closed and without going out if it is not.</summary>
    public int Index(int k) => Closed ? (k % Line.Length + Line.Length) % Line.Length : Math.Clamp(k, 0, Line.Length - 1);

    /// <summary>A point of the line. Before the beginning and after the end of an open one, it goes on straight.</summary>
    public Vector2 Point(int k)
    {
        if (Closed || k >= 0 && k < Line.Length)
            return Line[Index(k)];
        int end = k < 0 ? 0 : Line.Length - 1, next = k < 0 ? 1 : Line.Length - 2, over = k < 0 ? -k : k - end;
        return Line[end] + (Line[end] - Line[next]) * over;
    }

    /// <summary>The same distance, inside the first lap.</summary>
    public float Wrap(float along)
    {
        if (!Closed)
            return Math.Clamp(along, 0f, Length);
        along %= Length;
        return along < 0f ? along + Length : along;
    }

    public Vector2 At(float along)
    {
        float t = along / _apart;
        int k = (int)MathF.Floor(t);
        return Vector2.Lerp(Point(k), Point(k + 1), t - k);
    }

    public float HeadingAt(float along)
    {
        float t = along / _apart;
        int k = (int)MathF.Floor(t);
        float from = Heading[Index(k)];
        return from + MathHelper.WrapAngle(Heading[Index(k + 1)] - from) * (t - k);
    }

    public float HalfAt(float along) => Half[Index((int)MathF.Round(along / _apart))];

    public float BendAt(float along) => Bend[Index((int)MathF.Round(along / _apart))];

    /// <summary>A point of the road: how far along, and how far from its middle, to the right.</summary>
    public Vector2 At(float along, float aside)
    {
        (float s, float c) = MathF.SinCos(HeadingAt(along));
        return At(along) + new Vector2(c, s) * aside;
    }

    /// <summary>Where on the road a point is: how far along it, and how far from its middle, to the right.</summary>
    /// <param name="hint">Where it was a moment ago: it is looked for near there. Less than zero, everywhere.</param>
    public (float Along, float Aside) Where(Vector2 at, float hint)
    {
        int n = Line.Length, middle = hint < 0f ? 0 : (int)MathF.Round(hint / _apart), reach = hint < 0f ? n : Math.Min(n / 2, 14);
        float least = float.MaxValue, along = 0f, aside = 0f;
        for (int k = middle - reach; k <= middle + reach; k++)
        {
            if (!Closed && (k < 0 || k >= n - 1))
                continue;
            Vector2 from = Line[Index(k)], way = Line[Index(k + 1)] - from, to = at - from;
            float t = Math.Clamp(Vector2.Dot(to, way) / MathF.Max(0.0001f, way.LengthSquared()), 0f, 1f);
            Vector2 off = to - way * t;
            float far = off.LengthSquared();
            if (far >= least)
                continue;
            least = far;
            along = (k + t) * _apart;
            aside = MathF.Sqrt(far) * MathF.Sign(way.X * off.Y - way.Y * off.X);
        }
        return (Closed ? Wrap(along) : along, aside);
    }

    /// <summary>From one point of the road to another by the shortest way: ahead is positive.</summary>
    public float Gap(float from, float to)
    {
        float gap = to - from;
        if (!Closed)
            return gap;
        gap %= Length;
        return gap > Length / 2f ? gap - Length : gap < -Length / 2f ? gap + Length : gap;
    }

    /// <summary>The same road the other way round.</summary>
    public Track Turned()
    {
        var back = (Knot[])Knots.Clone();
        Array.Reverse(back);
        if (Closed)
        {
            // the line of departure stays where it was
            Knot first = back[^1];
            Array.Copy(back, 0, back, 1, back.Length - 1);
            back[0] = first;
        }
        return new Track(Place, Way, Closed, back);
    }

    // ------------------------------------------------------------------ in a few letters
    internal const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    /// <summary>
    /// The track in a few letters, without the name of its place: the first knot and, for each one that follows, how far it is from
    /// the one before. The last two letters tell whether somebody has copied it wrong.
    /// </summary>
    public string Code
    {
        get
        {
            var text = new StringBuilder();
            text.Append(Letters[(Closed ? 1 : 0) | (Way == Way.Water ? 2 : 0)]);
            int x = 0, y = 0;
            foreach (Knot knot in Knots)
            {
                int nx = (int)MathF.Round(knot.At.X / Grid), ny = (int)MathF.Round(knot.At.Y / Grid), half = (int)MathF.Round((knot.Half - Least) / Grid);
                Write(text, nx - x);
                Write(text, ny - y);
                text.Append(Letters[Math.Clamp(half, 0, 63)]);
                (x, y) = (nx, ny);
            }
            int sum = Sum(text);
            return text.Append(Letters[sum & 63]).Append(Letters[sum >> 6 & 63]).ToString();
        }
    }

    // small steps, that are almost all of them, take one letter; the others, three
    private static void Write(StringBuilder text, int value)
    {
        if (value is >= -30 and <= 30)
        {
            text.Append(Letters[value + 30]);
            return;
        }
        int far = Math.Clamp(value + 2048, 0, 4095);
        text.Append(Letters[63]).Append(Letters[far >> 6]).Append(Letters[far & 63]);
    }

    private static int Sum(StringBuilder text)
    {
        int sum = 7;
        for (int k = 0; k < text.Length; k++)
            sum = (sum * 31 + text[k]) & 0xffff;
        return sum;
    }

    /// <summary>The track that some letters say; null when they do not say any.</summary>
    public static Track? Read(string place, string code)
    {
        if (code.Length < 16)
            return null;
        var body = new StringBuilder(code, 0, code.Length - 2, code.Length);
        int sum = Sum(body);
        if (code[^2] != Letters[sum & 63] || code[^1] != Letters[sum >> 6 & 63])
            return null;
        int at = 0, end = code.Length - 2, x = 0, y = 0;
        bool good = true;
        int Next()
        {
            int value = at < end ? Letters.IndexOf(code[at++]) : -1;
            good &= value >= 0;
            return value;
        }
        int Far()
        {
            int value = Next();
            return value < 63 ? value - 30 : (Next() << 6 | Next()) - 2048;
        }
        int kind = Next();
        var knots = new List<Knot>();
        while (good && at < end && knots.Count < 400)
        {
            x += Far();
            y += Far();
            float half = Least + Next() * Grid;
            if (good)
                knots.Add(new Knot(new Vector2(x, y) * Grid, half));
        }
        return good ? Of(place, (kind & 2) != 0 ? Way.Water : Way.Road, (kind & 1) != 0, knots) : null;
    }
}
