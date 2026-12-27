using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// A lap as somebody drove it: where the kart was each tenth of a second. It is kept in a few letters, and it is raced against as if
/// whoever drove it were there.
/// </summary>
internal sealed class LapTape
{
    private const float Every = 0.1f;
    private const int Longest = 1500;

    /// <summary>How much of the road fits in a letter, from the least to the most, and how far from its middle one can be.</summary>
    private const float Least = -0.4f, Reach = 2f, Side = 4f;

    /// <summary>Along the lap, from its beginning, and aside.</summary>
    private readonly List<Vector2> _spots = new();

    public string Who = string.Empty;
    public int Coat;

    /// <summary>How long it took, in seconds.</summary>
    public float Time;

    public void Note(float time, float along, float aside)
    {
        while (_spots.Count < Longest && time >= _spots.Count * Every)
            _spots.Add(new Vector2(along, aside));
    }

    /// <summary>Where it was at that moment of the lap; nothing when it had already ended.</summary>
    public Vector2? At(float time)
    {
        float at = time / Every;
        int k = (int)at;
        return at < 0f || k + 1 >= _spots.Count ? null : Vector2.Lerp(_spots[k], _spots[k + 1], at - k);
    }

    public string Code
    {
        get
        {
            StringBuilder text = new StringBuilder(Time.ToString("0.00", CultureInfo.InvariantCulture)).Append('|');
            if (_spots.Count == 0)
                return text.ToString();
            int first = Math.Clamp((int)((_spots[0].X + 32f) * 64f), 0, 4095);
            text.Append(Track.Letters[first >> 6]).Append(Track.Letters[first & 63]);
            float along = first / 64f - 32f;
            foreach (Vector2 spot in _spots)
            {
                // each step starts where the letters say, and not where the kart was, so what is lost in one is won in the next
                int step = Math.Clamp((int)MathF.Round((spot.X - along - Least) / Reach * 63f), 0, 63), side = Math.Clamp((int)MathF.Round((spot.Y / Side + 1f) * 31.5f), 0, 63);
                along += step / 63f * Reach + Least;
                text.Append(Track.Letters[step]).Append(Track.Letters[side]);
            }
            return text.ToString();
        }
    }

    public static LapTape? Read(string? text)
    {
        int bar = text?.IndexOf('|') ?? -1;
        if (bar < 1 || !float.TryParse(text.AsSpan(0, bar), NumberStyles.Float, CultureInfo.InvariantCulture, out float time) || time <= 0f)
            return null;
        var tape = new LapTape { Time = time };
        int at = bar + 1;
        if (text!.Length < at + 6)
            return tape;
        int Next() => Math.Max(0, Track.Letters.IndexOf(text[at++]));
        float along = (Next() << 6 | Next()) / 64f - 32f;
        while (at + 1 < text.Length && tape._spots.Count < Longest)
        {
            along += Next() / 63f * Reach + Least;
            tape._spots.Add(new Vector2(along, (Next() / 31.5f - 1f) * Side));
        }
        return tape;
    }

    /// <summary>
    /// The lap of whoever holds the record of a road. It is not made up: that neighbor drives alone, with the same kart as everybody,
    /// while the curtain is closed.
    /// </summary>
    public static LapTape Drive(Course course, string who, int coat)
    {
        // not as fast as the kart lets: whoever knows how to slide can beat it
        const float dt = 1f / 60f, pace = 0.97f;
        bool closed = course.Track.Closed;
        var racer = new Racer(who, null, null!, coat, 1f, 0.9f);
        var alone = new[] { racer };
        racer.Place(course, course.Grid - 1.4f, 0f);
        racer.Gone = -1.4f;
        LapTape tape = new() { Who = who, Coat = coat }, best = tape;
        float time = 0f, since = 0f, from = 0f;
        for (int k = 0, laps = closed ? 3 : 1; k < 60 * 300 && laps > 0; k++)
        {
            racer.Step(dt, racer.Think(course, alone, time), course, pace, static (_, _) => { });
            time += dt;
            tape.Note(time - since, racer.Gone - from, racer.Aside);
            if (racer.Gone < from + (closed ? course.Track.Length : course.Goal))
                continue;
            tape.Time = time - since;
            if (best.Time <= 0f || tape.Time < best.Time)
                best = tape;
            (since, from, laps) = (time, from + course.Track.Length, laps - 1);
            tape = new LapTape { Who = who, Coat = coat };
        }
        return best;
    }
}
