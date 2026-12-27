using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>What somebody does with a kart.</summary>
/// <param name="Gas">From -1, to brake and go back, to 1.</param>
/// <param name="Turn">From -1, to the left, to 1.</param>
internal readonly record struct Rein(float Gas, float Turn, bool Slides);

/// <summary>What happens to a kart that somebody should hear or see. From <see cref="Gift"/> on, it has to do with the clouds of the road.</summary>
internal enum Mishap { Bump, Hop, Boost, BigBoost, Rescue, Gift, Spin, Bubble, Popped, Taxi, Slime, Hen, Rain }

/// <summary>Somebody in a kart. Everybody has the same kart and the same ground under it, the farmer and the neighbors.</summary>
internal sealed class Racer
{
    /// <summary>Tiles in each second, on a good road.</summary>
    public const float Top = 9.6f;

    /// <summary>How much room a kart takes up.</summary>
    public const float Radius = 0.5f;

    /// <summary>How long one has to slide for each of the two pushes, in seconds.</summary>
    public const float Small = 0.65f, Big = 1.5f;

    /// <summary>How long somebody turns around when they slip, and for how long nothing else happens to them.</summary>
    private const float DizzyTime = 0.95f, CalmTime = 2.6f;

    /// <summary>How long a hop lasts and how high it is.</summary>
    private const float HopTime = 0.24f, HopHigh = 0.34f;

    public readonly string Name;
    public readonly NPC? Who;
    public readonly Crew Crew;
    public readonly int Coat;

    /// <summary>How fast they are, against the kart of the farmer; and how much they like to risk, from 0 to 1.</summary>
    public readonly float Pace, Bold;

    /// <summary>Where it is, in the tiles of the place, and how it moves.</summary>
    public Vector2 At, Move;
    public float Heading;

    /// <summary>Where it is on the road, and how far it has gone from the line of departure.</summary>
    public float Along, Aside, Gone;

    /// <summary>To which side it slides; how much it has got from it, and how much of the push is left.</summary>
    public float Slide, Charge, Push;

    /// <summary>When it arrived.</summary>
    public float? Done;

    public int Lap = 1;

    /// <summary>What it got from a cloud of the road and, when it is a neighbor, how long they think about it.</summary>
    public Gift Gift;
    public float Waits;

    /// <summary>For how long it still turns around, is rained on, is inside a bubble and is carried by a cloud.</summary>
    public float Dizzy, Wet, Shield, Ride;

    /// <summary>It is driven on the computer of another player: here it is only seen.</summary>
    public bool IsFar;

    /// <summary>How far it still is from where the other computer has said, and how much it has to turn.</summary>
    private Vector2 _off;
    private float _turn;

    private readonly float _phase;
    private float _yaw, _hop, _hopFor = HopTime, _hopHigh = HopHigh, _still, _lost, _calm, _lift;
    private bool _held;

    public Racer(string name, NPC? who, Crew crew, int coat, float pace, float bold)
    {
        (Name, Who, Crew, Coat, Pace, Bold) = (name, who, crew, coat, pace, bold);
        int dice = 7;
        foreach (char letter in name)
            dice = (dice * 37 + letter) & 0xffff;
        _phase = dice % 628 / 100f;
    }

    public float Speed => Move.Length();

    public Vector2 Ahead => Way(Heading);

    /// <summary>The colors of a kart that somebody has bought and painted; nothing for one of the races.</summary>
    public Paint? Paint { get; init; }

    /// <summary>How good its pieces are: the motor, the wheels, the frame and the shell. The karts of the races are all the same.</summary>
    public int Tune { get; init; }

    private int Piece(int part) => Tuning.LevelOf(Tune, part);

    public VoxelModel Kart => Paint is { } paint ? Karts.Of(paint) : Karts.Of(Coat);

    /// <summary>How high it is because it has hopped, or because a cloud carries it, in tiles.</summary>
    public float High => _lift + (_hop <= 0f ? 0f : MathF.Sin(_hop / _hopFor * MathF.PI) * _hopHigh);

    /// <summary>How high the cloud that carries it is.</summary>
    public float Lift => _lift;

    /// <summary>How much it leans, to the outside of the curve.</summary>
    public float Lean => Math.Clamp(-_yaw * 0.05f, -0.16f, 0.16f);

    /// <summary>Where its nose points: when it slides it looks more into the curve than where it goes, and when it slips, everywhere.</summary>
    public float Nose
    {
        get
        {
            float part = 1f - Dizzy / DizzyTime;
            return Heading + Slide * 0.3f + (Dizzy > 0f ? part * (2f - part) * MathF.Tau * 2f : 0f);
        }
    }

    public void Place(Course course, float along, float aside)
    {
        At = course.Track.At(along, aside);
        Heading = course.Track.HeadingAt(along);
        Move = Vector2.Zero;
        (Along, Aside) = (course.Track.Wrap(along), aside);
        (Slide, Charge, Push, _yaw, _hop, _still, _lost) = (0f, 0f, 0f, 0f, 0f, 0f, 0f);
        (Dizzy, Ride) = (0f, 0f);
    }

    /// <summary>They have slipped: two turns and on they go. Nobody slips twice in a row.</summary>
    public void Trip(Race race)
    {
        if (_calm > 0f)
            return;
        (Dizzy, _calm, Slide, Charge, Push) = (DizzyTime, CalmTime, 0f, 0f, 0f);
        Move *= 0.35f;
        race.Tell(this, Mishap.Spin);
    }

    /// <summary>The ground has moved under them.</summary>
    public void Jump() => Hop(HopTime, HopHigh);

    /// <summary>A hop, unless it is already in the air.</summary>
    /// <param name="lasts">In seconds.</param>
    /// <param name="high">In tiles.</param>
    public void Hop(float lasts, float high)
    {
        if (_hop <= 0f)
            (_hop, _hopFor, _hopHigh) = (lasts, lasts, high);
    }

    /// <summary>It has no wheel on the ground.</summary>
    public bool IsUp => _hop > 0f;

    /// <summary>The cloud with the hat puts them back in the middle of the road.</summary>
    public void Rescue(Course course)
    {
        Place(course, Along, 0f);
        Jump();
    }

    // ------------------------------------------------------------------ driven by somebody else
    /// <summary>The other computer has told where it is.</summary>
    public void Hear(Party.Mark mark, Race race)
    {
        _off = new Vector2(mark.X, mark.Y) - At;
        _turn = MathHelper.WrapAngle(mark.Heading - Heading);
        // what is too far to be drifted to is jumped to: the cloud has put them back on the road
        if (_off.LengthSquared() > 16f)
        {
            (At, Heading, _off, _turn) = (At + _off, Heading + _turn, Vector2.Zero, 0f);
            Jump();
        }
        if (mark.Dizzy > Dizzy + 0.3f)
            race.Tell(this, Mishap.Spin);
        if (mark.Shield > Shield + 1f)
            race.Tell(this, Mishap.Bubble);
        else if (mark.Shield <= 0f && Shield > 0.4f)
            race.Tell(this, Mishap.Popped);
        if (mark.Ride > Ride + 1f)
            race.Tell(this, Mishap.Taxi);
        (Move, Slide, Gone, Lap, Done) = (new Vector2(mark.Mx, mark.My), mark.Slide, mark.Gone, mark.Lap, mark.Done);
        (Push, Dizzy, Wet, Shield, Ride) = (mark.Push, mark.Dizzy, mark.Wet, mark.Shield, mark.Ride);
    }

    /// <summary>Between two notes it goes on as it went, and little by little to where it has to be.</summary>
    public void Follow(float dt, Course course)
    {
        Tire(dt);
        float part = Flyer.Ease(dt, 9f);
        Vector2 step = _off * part;
        float turn = _turn * part;
        At += Move * dt + step;
        _off -= step;
        Heading += turn;
        _turn -= turn;
        _yaw += ((dt > 0f ? turn / dt : 0f) - _yaw) * Flyer.Ease(dt, 6f);
        (Along, Aside) = course.Track.Where(At, Along);
    }

    /// <summary>What does not last for ever: the hop, the push, the rain, the bubble.</summary>
    private void Tire(float dt)
    {
        _hop = MathF.Max(0f, _hop - dt);
        _calm = MathF.Max(0f, _calm - dt);
        Push = MathF.Max(0f, Push - dt);
        Dizzy = MathF.Max(0f, Dizzy - dt);
        Wet = MathF.Max(0f, Wet - dt);
        Shield = MathF.Max(0f, Shield - dt);
        Ride = MathF.Max(0f, Ride - dt);
        _lift += ((Ride > 0f ? 0.85f : 0f) - _lift) * Flyer.Ease(dt, 7f);
        if (_lift < 0.01f)
            _lift = 0f;
    }

    // ------------------------------------------------------------------ driven here
    public void Step(float dt, in Rein wish, Course course, float pace, Action<Racer, Mishap> tell)
    {
        // a cloud knows the way, and whoever turns around cannot do much
        Track track = course.Track;
        Rein rein = Ride > 0f ? Think(course, Array.Empty<Racer>(), 0f) with { Gas = 1f } : Dizzy > 0f ? default : wish;
        bool isOff = MathF.Abs(Aside) > track.HalfAt(Along) + 0.25f;
        Roll(dt, rein, course.Field, pace, isOff ? course.IsSoft(At) ? 0.56f : 0.72f : 1f, tell);

        (float along, float aside) = track.Where(At, Along);
        Gone += track.Gap(Along, along);
        (Along, Aside) = (along, aside);
        _still = rein.Gas > 0f && Speed < 0.9f ? _still + dt : 0f;
        _lost = MathF.Abs(aside) > track.HalfAt(along) + 5f ? _lost + dt : 0f;
        if (_still > 1.6f || _lost > 1.1f)
        {
            Rescue(course);
            tell(this, Mishap.Rescue);
        }
    }

    /// <summary>A step on any ground, with a road or without it.</summary>
    /// <param name="hold">How much of its pace the ground leaves to it; 1 is a good road.</param>
    public void Roll(float dt, in Rein rein, Field field, float pace, float hold, Action<Racer, Mishap> tell)
    {
        Vector2 ahead = Way(Heading);
        float run = Vector2.Dot(Move, ahead), speed = MathF.Abs(run);
        Tire(dt);

        // first one hops, and whoever is turning when they come down slides
        if (rein.Slides && !_held && speed > 3.5f)
        {
            Jump();
            tell(this, Mishap.Hop);
        }
        _held = rein.Slides;
        if (Slide == 0f && rein.Slides && _hop <= 0f && speed > 4f && MathF.Abs(rein.Turn) > 0.2f)
            Slide = MathF.Sign(rein.Turn);
        if (Slide != 0f)
        {
            Charge += dt * (rein.Turn * Slide > 0.2f ? 1.15f : 0.8f) * (1f + 0.1f * Piece(Tuning.Frame));
            if (!rein.Slides || speed < 3f)
            {
                if (speed >= 3f && Charge >= Small)
                {
                    Push = (Charge >= Big ? 1.15f : 0.6f) * (1f + 0.15f * Piece(Tuning.Shell));
                    tell(this, Charge >= Big ? Mishap.BigBoost : Mishap.Boost);
                }
                (Slide, Charge) = (0f, 0f);
            }
        }

        float turn = Slide != 0f ? Slide * 1.8f + rein.Turn * 1.15f : rein.Turn * (2.7f - 0.55f * Math.Clamp(speed / Top, 0f, 1f));
        _yaw += (turn * Math.Clamp(run / 2.6f, -1f, 1f) - _yaw) * Flyer.Ease(dt, 11f);
        Heading += _yaw * dt;

        ahead = Way(Heading);
        var side = new Vector2(-ahead.Y, ahead.X);
        run = Vector2.Dot(Move, ahead);
        float skid = Vector2.Dot(Move, side);
        // good wheels do not mind the grass
        hold = 1f - (1f - hold) * (1f - 0.25f * Piece(Tuning.Wheels));
        float top = Top * pace * (1f + 0.02f * Piece(Tuning.Motor)) * (Ride > 0f ? 1.5f : Push > 0f ? 1.36f : hold) * (Wet > 0f ? 0.72f : 1f), want = rein.Gas > 0f ? top * rein.Gas : rein.Gas < 0f ? -2.6f : 0f;
        float rate = rein.Gas < 0f && run > 0f ? 2.4f : Push > 0f || Ride > 0f ? 5f : run > top ? 2.4f : rein.Gas > 0f ? 1.35f : 0.8f;
        run += (want - run) * Flyer.Ease(dt, rate);
        // what is lost by going sideways pushes ahead, so to slide does not brake
        float kept = MathF.Exp(-dt * (Slide != 0f ? 3.2f : 10f));
        run += MathF.Abs(skid) * (1f - kept) * (Slide != 0f ? 0.85f : 0.35f) * MathF.Sign(run);
        Move = ahead * run + side * (skid * kept);
        At += Move * dt;

        // nobody goes through a wall: they slide along it
        float room = field.At(At) - Radius;
        if (room < 0f)
        {
            Vector2 way = field.Out(At);
            At -= way * room;
            float into = -Vector2.Dot(Move, way);
            if (into > 0f)
            {
                Move = (Move + way * (into * 1.2f)) * (1f - MathF.Min(0.35f, into * 0.03f));
                if (into > 3.4f)
                    tell(this, Mishap.Bump);
            }
        }
    }

    /// <summary>What a neighbor does: they look at the road some tiles ahead, choose a side of it and brake before the curves that are too sharp.</summary>
    public Rein Think(Course course, IReadOnlyList<Racer> all, float clock)
    {
        Track track = course.Track;
        float speed = Speed, look = 1.9f + speed * 0.32f, half = track.HalfAt(Along + look);
        float lane = MathF.Sin(clock * (0.25f + Bold * 0.2f) + _phase) * 0.45f + Math.Clamp(track.BendAt(Along + look + 1.5f) * 2.4f, -0.6f, 0.6f);
        foreach (Racer other in all)
        {
            if (ReferenceEquals(other, this))
                continue;
            float gap = track.Gap(Along, other.Along);
            if (gap is > 0.2f and < 3.4f && MathF.Abs(other.Aside - Aside) < 1.2f && other.Speed < speed + 0.6f)
                lane += Aside >= other.Aside ? 0.75f : -0.75f;
        }
        Vector2 to = track.At(Along + look, Math.Clamp(lane, -0.85f, 0.85f) * MathF.Max(0.1f, half - 0.55f)) - At;
        float off = MathHelper.WrapAngle(MathF.Atan2(to.X, -to.Y) - Heading), sharp = 0.01f;
        for (float far = 0.5f; far < 5.5f; far += 0.5f)
            sharp = MathF.Max(sharp, MathF.Abs(track.BendAt(Along + far)));

        // a good curve is worth a push when one comes out of it
        if (MathF.Abs(track.BendAt(Along)) > 0.15f)
            Charge += 0.012f * (0.4f + Bold);
        else if (Charge > Small && sharp < 0.12f)
            (Push, Charge) = (0.55f, 0f);
        float safe = (2.05f + Bold * 0.3f) / sharp;
        return new Rein(speed > safe + 1.4f ? -0.4f : speed > safe ? 0f : 1f, Math.Clamp(off * 2.8f, -1f, 1f), false);
    }

    private static Vector2 Way(float heading) => new(MathF.Sin(heading), -MathF.Cos(heading));
}
