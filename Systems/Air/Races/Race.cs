using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>A road ready for a race: painted on its copy of the island, and with what one can bump into around it.</summary>
internal sealed class Course
{
    /// <summary>A whole race goes over about this many tiles.</summary>
    private const float Whole = 420f;

    public readonly Track Track;
    public readonly Turf Turf;
    public readonly Island Island;
    public readonly Field Field;
    public readonly int Laps;

    /// <summary>The lap of the neighbor who holds the record of this road.</summary>
    public LapTape? Record;

    private readonly HashSet<int> _cleared;

    public Course(Island from, Turf turf, Track track)
    {
        (Turf, Track) = (turf, track);
        Laps = track.Closed ? Math.Clamp((int)MathF.Round(Whole / track.Length), 2, 5) : 1;
        _cleared = Surveyor.Under(turf, track, 0.5f);
        // a big rock goes away whole or not at all
        var next = new Stack<int>(_cleared);
        while (next.TryPop(out int tile))
        {
            if (turf.Lots[tile] != Lot.Rock)
                continue;
            int x = tile % turf.Cols, y = tile / turf.Cols;
            foreach ((int i, int j) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                if (turf.At(x + i, y + j) == Lot.Rock && _cleared.Add((y + j) * turf.Cols + x + i))
                    next.Push((y + j) * turf.Cols + x + i);
            }
        }
        Field = new Field(turf.Cols, turf.Rows, (x, y) => turf.At(x, y) is var lot && (Turf.IsHard(lot) || lot is Lot.Tree or Lot.Rock && !_cleared.Contains(y * turf.Cols + x)));
        Island = Paver.Lay(from, turf, track, _cleared, track.Closed ? float.MaxValue : Grid + Goal);
    }

    /// <summary>Where the line of departure is: on a road that does not close, there has to be some of it before.</summary>
    public float Grid => Track.Closed ? 0f : 10.5f;

    /// <summary>How far one has to go from the line of departure to arrive.</summary>
    public float Goal => Track.Closed ? Laps * Track.Length : Track.Length - 3f - Grid;

    /// <summary>What holds the wheels: crops, tall grass and weeds that nobody has taken away.</summary>
    public bool IsSoft(Vector2 at)
    {
        int x = (int)MathF.Floor(at.X), y = (int)MathF.Floor(at.Y);
        return Turf.At(x, y) is Lot.Soft or Lot.Litter && !_cleared.Contains(y * Turf.Cols + x);
    }
}

/// <summary>A race while it is run: who takes part, where each one is, and from where it is seen.</summary>
internal sealed class Race
{
    public readonly Course Course;
    public readonly List<Racer> Racers;
    public readonly Racer Me;
    public readonly Motes Motes = new();
    public readonly Gifts Gifts;

    /// <summary>The laps that are raced against, when the farmer races against the clock.</summary>
    public readonly List<LapTape> Ghosts = new();

    /// <summary>How long each lap of the farmer has taken, and how the last one was.</summary>
    public readonly List<float> Laps = new();
    public LapTape? Ended;

    /// <summary>The same racers, from the first to the last.</summary>
    public readonly List<Racer> Order;

    /// <summary>Since the start.</summary>
    public float Time { get; private set; }

    /// <summary>Since the place is seen.</summary>
    public float Clock { get; private set; }

    /// <summary>It is seen as the map of always, or on the way to it: from 0 to 1.</summary>
    public float Flat => _chase.Flat;

    /// <summary>How flat whoever plays wants it.</summary>
    public float Aim
    {
        get => _chase.Aim;
        set => _chase.Aim = value;
    }

    /// <summary>To where one looks.</summary>
    public float Turned => _chase.Turned;

    /// <summary>For how long the farmer has been going the wrong way.</summary>
    public float Wrong { get; private set; }

    private readonly Action<Racer, Mishap> _tell;
    private readonly Action<Racer> _lap;
    private readonly Chase _chase;
    private float _since;
    private LapTape _tape = new();

    public Race(Course course, List<Racer> racers, Racer me, Action<Racer, Mishap> tell, Action<Racer> lap)
    {
        (Course, Racers, Me, _tell, _lap) = (course, racers, me, tell, lap);
        Order = new List<Racer>(racers);
        for (int k = 0; k < racers.Count; k++)
        {
            float back = 1.4f + k * 1.35f, along = course.Grid - back, half = course.Track.HalfAt(along);
            racers[k].Place(course, along, (k % 2 == 0 ? 1f : -1f) * MathF.Min(half * 0.5f, 0.95f));
            racers[k].Gone = -back;
        }
        _chase = new Chase(course.Island, me.At, me.Heading);
        Gifts = new Gifts(this);
    }

    /// <summary>Where the farmer is now: 1 is the first.</summary>
    public int PlaceOf(Racer racer) => Order.IndexOf(racer) + 1;

    internal void Tell(Racer racer, Mishap what) => _tell(racer, what);

    /// <summary>Somebody goes home before the end, in a small cloud.</summary>
    internal void Lose(Racer racer)
    {
        Motes.Puff(SpotOf(racer.At, 0.6f), 16, 2.4f, 0.5f);
        Racers.Remove(racer);
        Order.Remove(racer);
    }

    /// <summary>How long the farmer has been in this lap.</summary>
    public float LapTime => Time - _since;

    /// <summary>A lap of the farmer is over, and it is kept as it was driven.</summary>
    private void EndLap()
    {
        _tape.Time = LapTime;
        Laps.Add(LapTime);
        (Ended, _tape, _since) = (_tape, new LapTape(), Time);
    }

    public void Step(float dt, in Rein mine, bool runs)
    {
        Clock += dt;
        if (runs)
            Time += dt;
        foreach (Racer racer in Racers)
        {
            if (racer.IsFar)
            {
                racer.Follow(dt, Course);
                continue;
            }
            bool isMine =ReferenceEquals(racer, Me) && racer.Done == null;
            Rein rein = !runs ? default : isMine ? mine : racer.Think(Course, Racers, Clock);
            // whoever is far ahead waits a little, and whoever is far behind hurries
            float pace = ReferenceEquals(racer, Me) ? 1f : racer.Pace * (1f + Math.Clamp((Me.Gone - racer.Gone) / 30f, -1f, 1f) * 0.07f);
            racer.Step(dt, rein, Course, pace, _tell);
            if (racer.Done != null)
                continue;
            if (isMine && runs)
                _tape.Note(LapTime, racer.Gone - (racer.Lap - 1) * Course.Track.Length, racer.Aside);
            if (racer.Gone >= Course.Goal)
            {
                racer.Done = Time;
                if (isMine)
                    EndLap();
                _lap(racer);
            }
            else if (Course.Track.Closed && racer.Gone >= racer.Lap * Course.Track.Length)
            {
                racer.Lap++;
                if (isMine)
                    EndLap();
                _lap(racer);
            }
        }
        if (runs)
            Gifts.Step(dt);
        for (int i = 0; i < Racers.Count; i++)
        {
            for (int j = i + 1; j < Racers.Count; j++)
                Meet(Racers[i], Racers[j]);
        }
        Order.Sort(static (a, b) => a.Done is { } x ? b.Done is { } y ? x.CompareTo(y) : -1 : b.Done != null ? 1 : b.Gone.CompareTo(a.Gone));
        float off = MathF.Abs(MathHelper.WrapAngle(Me.Heading - Course.Track.HeadingAt(Me.Along)));
        Wrong = runs && Me.Done == null && off > 2.1f && Me.Speed > 1.5f ? Wrong + dt : 0f;
        Smoke(dt);
        Motes.Step(dt);

        // whoever is on the edge of the ring when it passes gives a hop
        (float low, float top) = _chase.Step(dt, Me.At, Me.Heading, Motes);
        foreach (Racer racer in Racers)
        {
            float far = Vector2.Distance(racer.At, Me.At);
            if (far >= low && far < top)
                racer.Jump();
        }
    }

    /// <summary>Two karts that touch push each other away, softly.</summary>
    private void Meet(Racer a, Racer b)
    {
        const float two = Racer.Radius * 2f + 0.2f;
        Vector2 off = b.At - a.At;
        float far = off.Length();
        if (far is >= two or < 0.001f)
            return;
        Vector2 way = off / far;
        // the ones that are driven somewhere else are pushed there
        if (!a.IsFar)
            a.At -= way * ((two - far) / 2f);
        if (!b.IsFar)
            b.At += way * ((two - far) / 2f);
        float into = Vector2.Dot(a.Move - b.Move, way);
        if (into <= 0f || a.IsFar && b.IsFar)
            return;
        if (!a.IsFar)
            a.Move -= way * (into * 0.55f);
        if (!b.IsFar)
            b.Move += way * (into * 0.55f);
        if (into > 2.6f)
            _tell(ReferenceEquals(b, Me) ? b : a, Mishap.Bump);
    }

    // ------------------------------------------------------------------ what is seen
    internal Vector3 SpotOf(Vector2 at, float high) => _chase.SpotOf(at, high);

    /// <summary>Dust, sparks and small clouds from the wheels of whoever is near.</summary>
    private void Smoke(float dt)
    {
        if (!_chase.IsDusty(dt))
            return;
        foreach (Racer racer in Racers)
        {
            if (Vector2.DistanceSquared(racer.At, Me.At) <= 40f * 40f)
                _chase.Dust(racer, Motes, Clock);
        }
    }

    public Lens Look(FlightView view) => _chase.Look(view);

    /// <summary>The whole road from above, for whoever is choosing it.</summary>
    /// <param name="closer">On the way to the kart: from 0 to 1.</param>
    public static Lens Overlook(Course course, FlightView view, float clock, Race? race, float closer)
    {
        Vector2 low = new(float.MaxValue), top = new(float.MinValue);
        foreach (Vector2 at in course.Track.Line)
            (low, top) = (Vector2.Min(low, at), Vector2.Max(top, at));
        Vector2 middle = (low + top) / 2f;
        float turn = MathF.Sin(clock * 0.16f) * 0.5f, away = MathF.Max(top.X - low.X, (top.Y - low.Y) * 1.5f) * 0.82f + 11f;
        const float pitch = 0.92f;
        (float sin, float cos) = MathF.SinCos(pitch);
        var eye = new Vector3(course.Island.X + middle.X - MathF.Sin(turn) * cos * away, course.Island.Y + middle.Y + MathF.Cos(turn) * cos * away, course.Island.Lift + sin * away);
        if (race == null || closer <= 0f)
            return view.Look(eye, turn, pitch, 0f, 1f);
        Lens end = race.Look(view);
        float t = closer * closer * (3f - 2f * closer);
        return view.Look(Vector3.Lerp(eye, new Vector3(end.X, end.Y, end.High), t), turn + MathHelper.WrapAngle(race._chase.Eye - turn) * t, MathHelper.Lerp(pitch, Chase.Slope, t), 0f, 1f);
    }

    public void Gather(Scene scene, in Lens lens, Archipelago sky, Heavens heavens)
    {
        Backdrop(scene, lens, Course, sky, heavens, Clock);
        float mine = _chase.Lay(scene, lens);
        foreach (Racer racer in Racers)
        {
            Pose pose = _chase.PoseOf(racer);
            byte around = sky.LampAt(pose.At);
            float near = ReferenceEquals(racer, Me) ? 0f : _chase.NearFor(racer.At, lens, mine), deep = Swarm.Add(racer.Kart, pose, lens, 0f, scene.Dots, near: near, around: around);
            if (near - deep < 1.3f)
            {
                racer.Crew.Sit(racer.Kart, pose, lens, scene.Dots, false, around);
                scene.Shadows.Add((SpotOf(racer.At, 0.02f), 0.95f));
            }
            if (racer.Lift > 0.05f)
                Swarm.Add(Fieldworks.Cushion, pose with { At = SpotOf(racer.At, racer.Lift - 0.42f), Pitch = 0f, Roll = 0f }, lens, 0f, scene.Dots, scale: 0.5f * MathF.Min(1f, racer.Lift * 2f), near: near, around: around);
            if (racer.Shield > 0f && near - deep < 1.3f)
                Soap(racer, lens, scene.Dots);
        }
        foreach (LapTape ghost in Ghosts)
        {
            if (GhostOf(ghost) is not var (at, heading))
                continue;
            Vector3 spot = SpotOf(at, 0f);
            Swarm.Add(Karts.Of(ghost.Coat), new Pose(spot, heading, 0f, 0f), lens, 0f, scene.Dots, ghost: true, near: _chase.NearFor(at, lens, mine), around: sky.LampAt(spot));
        }
        Gifts.Gather(scene, lens, sky, Clock);
        Motes.Draw(lens, scene.Dots);
        if (Flat < 0.1f)
            Breeze.Draw(heavens.Air, lens, Clock, scene.Dots);
    }

    /// <summary>A soap bubble around a kart: its edge has all the colors, they turn, and it trembles when it is about to go.</summary>
    private void Soap(Racer racer, in Lens lens, List<Dot> dots)
    {
        const int many = 66;
        float size = (1.12f + (racer.Shield < 1.5f ? MathF.Sin(Clock * 18f) * 0.09f : MathF.Sin(Clock * 4f) * 0.03f)) * MathF.Min(1f, racer.Shield * 5f);
        Vector3 middle = SpotOf(racer.At, racer.High + 0.62f), side = new(lens.SideX, lens.SideY, 0f), up = new Vector3(lens.AheadX * lens.SinPitch, lens.AheadY * lens.SinPitch, lens.CosPitch) / lens.Stretch;
        for (int k = 0; k < many; k++)
        {
            float part = k / (float)many, turn = part * MathF.Tau;
            (float sin, float cos) = MathF.SinCos(turn);
            uint tone = Ink.Of(200 + (int)(55f * MathF.Sin(turn * 2f + Clock * 2f)), 214 + (int)(40f * MathF.Sin(turn * 2f + 2.1f + Clock * 2f)), 236 + (int)(19f * MathF.Sin(turn * 3f + Clock)));
            Motes.Speck(lens, middle + (side * cos + up * sin) * size, 0.075f, tone, dots, lit: 255);
            // the light of the sky on it
            if (part is > 0.3f and < 0.42f or > 0.86f and < 0.89f)
                Motes.Speck(lens, middle + (side * cos + up * sin) * (size * 0.78f), 0.09f, 0xffffffffu, dots, lit: 255);
        }
    }

    /// <summary>A little over the kart of the farmer, for the arrow that says which one it is.</summary>
    public Vector3 Head => SpotOf(Me.At, 1.9f);

    /// <summary>Where the kart of a lap that is raced against is now, and where it looks; nothing when it has already arrived.</summary>
    public (Vector2 At, float Heading)? GhostOf(LapTape ghost)
    {
        if (Me.Done != null || ghost.At(LapTime) is not { } now)
            return null;
        Track track = Course.Track;
        Vector2 at = track.At(Course.Grid + now.X, now.Y);
        if (ghost.At(LapTime + 0.12f) is { } next && track.At(Course.Grid + next.X, next.Y) - at is var way && way.LengthSquared() > 0.01f)
            return (at, MathF.Atan2(way.X, -way.Y));
        return (at, track.HeadingAt(Course.Grid + now.X));
    }

    /// <summary>The valley around, with the copy that has the road in the place of the island.</summary>
    public static void Backdrop(Scene scene, in Lens lens, Course course, Archipelago sky, Heavens heavens, float clock)
    {
        scene.Lens = lens;
        scene.Clock = clock;
        scene.Air = 1f;
        (scene.Fold, scene.Level, scene.Follow, scene.Swell) = (0f, 0f, null, default);
        heavens.Put(scene);
        sky.Gather(scene);
        int here = scene.Islands.FindIndex(each => each.X == course.Island.X && each.Y == course.Island.Y);
        if (here >= 0)
            scene.Islands[here] = course.Island;
        else
            scene.Islands.Add(course.Island);
    }
}
