using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What a moment of a flight wants to tell to whoever is listening: the sounds, the words and the signs.</summary>
/// <remarks>
/// <c>Crossed</c> is a neighbor who says hello from their plane, <c>Passed</c> another plane that goes by very near, <c>Birds</c> a
/// flock that scatters, <c>Pose</c> the best moment of a stroll for a photo and <c>Home</c> the end of it. From <c>Counts</c> on,
/// they are of a race: the line, each number, the start, the rings, the last part and the end.
/// </remarks>
internal enum Tiding { Lifted, Bumped, Skimmed, Twirled, Gust, Touched, Leaves, Crossed, Passed, Birds, Pose, Home, Counts, Count, Starts, GoodStart, CrossedRing, GoldRing, MissedRing, LastPart, Arrived }

/// <summary>
/// One flight, from the boards of a strip to those of another: the plane, from where it is seen, what floats around it and what
/// there is underneath. It knows nothing about the screen.
/// </summary>
internal sealed class Trip
{
    /// <summary>How long the cloud takes to lift the plane, and how long it takes to put it down.</summary>
    public const float LiftTime = 4.4f, LandTime = 5.6f;

    private const float Parked = Landmarks.Parked;

    /// <summary>From how far, and from how high over a strip, one can ask to land.</summary>
    public const float LandReach = 19f, LandHigh = 24f;

    public readonly Farmer Me;
    public readonly NPC? Mate;
    public readonly Archipelago Sky;
    public readonly Heavens Heavens;
    public readonly Crew Crew;
    public readonly Flyer Plane;
    public readonly Paint Paint;
    public readonly Motes Motes = new();
    public readonly Passersby Folk = new();
    public readonly Action<Tiding> Tell;

    /// <summary>Whoever else is up there: the neighbors, the other players of the farm and the birds of each place.</summary>
    public readonly Neighbors Neighbors;
    public readonly Relay.Friends Friends = new();
    public readonly Flocks Flocks = new();

    public Strip From { get; }

    /// <summary>The strip where they are coming down.</summary>
    public Strip? To { get; private set; }

    public bool IsLanding => To != null;

    /// <summary>Where whoever goes along is taking the plane; nothing when it is the farmer who flies.</summary>
    public Strip? Course { get; set; }

    /// <summary>The stroll that whoever goes along has thought of, while it lasts.</summary>
    public Tour? Tour { get; set; }

    /// <summary>Whoever goes along has the controls.</summary>
    public bool IsDriven => Course != null || Tour != null;

    /// <summary>The place where they want to go, whoever flies.</summary>
    public string? Goal { get; set; }

    /// <summary>Seconds of this flight, and tiles that it has gone.</summary>
    public float Clock { get; private set; }
    public float Flown { get; private set; }

    /// <summary>The place that is underneath, and how long it has been there.</summary>
    public Haven? Under { get; private set; }
    public float UnderFor { get; private set; }

    /// <summary>The view: behind the plane, from farther and higher, or from the seat.</summary>
    public int View { get; set; }

    private Vector3 _eye;
    private float _eyeHeading, _eyePitch, _eyeRoll, _wide = 1f, _away = 12.7f, _above = 3.3f, _shake, _orbit;
    private Vector3 _from;
    private float _fromHeading, _skim, _held, _around;

    /// <summary>From where a plane that goes up or comes down is seen: the side of the strip without trees in front.</summary>
    private (float Angle, float Above) _outlook = (0.3f, 3.4f);

    /// <summary>How whoever goes along flies, whether they are spending the wind and how long ago their last barrel roll was.</summary>
    private readonly Manner _manner;
    private bool _blows;
    private float _rolled = 6f;

    public Trip(Farmer me, NPC? mate, Strip from, Plane plane, Paint paint, Archipelago sky, Action<Tiding> tell)
    {
        (Me, Mate, From, Paint, Sky, Tell) = (me, mate, from, paint, sky, tell);
        Heavens = new Heavens(Atlas.Today(from.Place) ?? me.currentLocation);
        Crew = new Crew(me, mate);
        Plane = new Flyer(plane, plane.Model(paint));
        Neighbors = new Neighbors(this);
        _manner = Manner.Of(mate);
        _left = Berths.In(from, me);
    }

    /// <summary>Whoever has crossed their way last and has said hello, how long ago, in seconds, and whether it was the first time ever.</summary>
    public string? Met { get; private set; }
    public float MetFor { get; private set; }
    public bool IsFirstMet { get; private set; }

    /// <summary>Somebody else, in their own plane, says hello.</summary>
    public void Meet(string name, bool isFirst)
    {
        (Met, MetFor, IsFirstMet) = (name, 0f, isFirst);
        Tell(Tiding.Crossed);
    }

    /// <summary>What they have to say about it has been said.</summary>
    public void Forgets() => Met = null;

    /// <summary>Whether somebody is not down there, although the game thinks so: whoever flies, in this plane or in another one.</summary>
    public bool IsUp(Character who) => ReferenceEquals(who, Mate) || who is NPC neighbor && (Neighbors.IsUp(neighbor) || Rally?.IsUp(neighbor) == true || Relay.IsAway(neighbor));

    // ------------------------------------------------------------------ a race
    /// <summary>The race in which they take part, while there is one.</summary>
    public Rally? Rally { get; private set; }

    public void Race(Rally rally) => Rally = rally;

    /// <summary>The race is over: the neighbors who came to it go on with their own flight.</summary>
    public void EndRace()
    {
        if (Rally is not { } rally)
            return;
        Rally = null;
        foreach (Pilot pilot in rally.All)
        {
            if (pilot is { Who: { } who, Flyer: { } flyer, Wing: { } wing })
                Neighbors.Welcome(who, flyer, wing);
        }
    }

    // ------------------------------------------------------------------ where things are
    /// <summary>Where the plane was waiting, and where it is going to wait: on the boards, or on one of the clouds that are tied there.</summary>
    private readonly Berth _left;
    public Berth Berth { get; private set; }

    /// <summary>Where the middle of the plane would be if it stood on a strip.</summary>
    public Vector3 SpotOf(Strip strip) => Landmarks.SpotOf(Sky, strip, Plane.Legs, ReferenceEquals(strip, To) ? Berth : Berths.Free(strip, Me));

    /// <summary>The highest thing that there is around a point.</summary>
    private float Around(float x, float y, float reach) => Landmarks.Around(Sky, x, y, reach);

    /// <summary>The strip on which they could land right now.</summary>
    public Strip? Within()
    {
        Strip? best = null;
        float least = LandReach;
        foreach (Haven haven in Sky.All)
        {
            if (!haven.Known || haven.Shown == null || haven.Plot.Away(Plane.At.X, Plane.At.Y) > least || Strips.At(haven.Plot.Name) is not { IsReady: true } strip)
                continue;
            Vector3 spot = SpotOf(strip);
            float away = Vector2.Distance(new Vector2(spot.X, spot.Y), new Vector2(Plane.At.X, Plane.At.Y));
            if (away < least && Plane.At.Z - spot.Z < LandHigh)
                (best, least) = (strip, away);
        }
        return best;
    }

    // ------------------------------------------------------------------ going up
    /// <summary>Everything in its place, before the curtain opens.</summary>
    public void Stand()
    {
        _from = Landmarks.SpotOf(Sky, From, Plane.Legs, _left);
        // it leaves towards where there is more sky, or towards where it has to go
        Haven here = Sky.Of(From.Place)!;
        Vector2 way = Goal != null && Sky.Of(Goal) is { } there && there != here ? there.Plot.Middle - new Vector2(_from.X, _from.Y) : new Vector2(_from.X, _from.Y) - here.Plot.Middle;
        _fromHeading = way.LengthSquared() < 9f ? 0f : MathF.Atan2(way.X, -way.Y);
        _outlook = Landmarks.Outlook(Sky, _from, 11.5f);
        Plane.Settle(_from, Parked, 0f, 0f, 1f, 0f);
        Lift(0f, 0f);
    }

    /// <summary>The cloud lifts the plane while it turns to where it is going, and then it goes. The camera goes around it.</summary>
    /// <param name="since">Seconds since it began.</param>
    /// <returns>Whether it is over.</returns>
    public bool Lift(float since, float dt)
    {
        Advance(dt);
        float up = Grain.Smooth(1f, 3.3f, since), go = MathF.Max(0f, since - 3f), over = MathF.Max(6.5f, Around(_from.X, _from.Y, 5f) + 3.5f - _from.Z);
        float heading = _fromHeading + MathHelper.WrapAngle(Parked - _fromHeading) * (1f - Grain.Smooth(1.2f, 3.1f, since));
        // from still to its usual pace, without a jerk
        float speed = Plane.Plane.Pace * 0.8f * Grain.Smooth(0f, 1.4f, go), dash = 0f;
        if (go > 0f)
            dash = Plane.Plane.Pace * 0.8f * (go < 1.4f ? go * go * go / (1.4f * 1.4f) * (1f - go / 2.8f) : 0.7f + go - 1.4f);
        var ahead = new Vector3(MathF.Sin(_fromHeading), -MathF.Cos(_fromHeading), 0f);
        Vector3 at = _from + ahead * dash + new Vector3(0f, 0f, up * over + MathF.Sin(Clock * 2.6f) * 0.08f * (1f - up));
        Plane.Settle(at, heading, go > 0f ? 0.12f : 0.05f * MathF.Sin(Clock * 3f) * up, MathF.Sin(Clock * 2.1f) * 0.05f * up, dt, 6f + 30f * Grain.Smooth(0.1f, 1.6f, since));
        Plane.Speed = speed;
        if (since > 0.9f && since < 3f && dt > 0f)
            Plane.Wind = 1f;
        if (since is > 0.95f and < 2.9f && Motes.Any < dt * 30f)
            Motes.Puff(at - new Vector3(0f, 0f, Plane.Legs + 0.4f), 3, 3.2f, 0.36f);

        float turn = Grain.Smooth(0.4f, 4.2f, since), angle = _fromHeading + MathHelper.WrapAngle(_outlook.Angle - _fromHeading) * (1f - turn);
        // it starts from the south, where everything looks best, and ends behind the plane
        LookFrom(angle, MathHelper.Lerp(11.5f, 12.7f, turn), MathHelper.Lerp(_outlook.Above, 3.3f, turn), MathHelper.Lerp(0.2f, 0.92f, turn), dt, since <= 0f);
        return since >= LiftTime;
    }

    // ------------------------------------------------------------------ in the air
    /// <summary>A step of the flight.</summary>
    /// <param name="stick">What the farmer asks for.</param>
    /// <param name="looks">Where whoever only looks turns their head, from -1 to 1.</param>
    public void Fly(float dt, Stick stick, float looks)
    {
        Advance(dt);
        if (Rally is { Holds: true } line)
        {
            line.Listen(stick, dt);
            line.Hold(dt);
            Weather(dt);
            Chase(dt, looks);
            return;
        }
        Vector3 before = Plane.At, ahead = Plane.Pose.Axes.Ahead;
        float reach = MathF.Max(3f, Plane.Speed * 0.35f);
        if (IsDriven)
            stick = Drive(dt);
        else if (Rally != null)
            stick = Rally.Mine(stick);
        // the ground under it, and a little of the one that comes
        float floor = Sky.TopAt(before.X, before.Y);
        for (int side = -1; side <= 1; side++)
            floor = MathF.Max(floor, Sky.TopAt(before.X + ahead.X * reach * 0.5f - ahead.Y * side * 1.6f, before.Y + ahead.Y * reach * 0.5f + ahead.X * side * 1.6f));
        bool spun = Plane.Spin > 0f, blew = Plane.Blowing;
        float held = Plane.Step(dt, stick, floor, Clock);
        Vector3 at = Plane.At;
        Flown += Vector2.Distance(new Vector2(before.X, before.Y), new Vector2(at.X, at.Y));

        float top = Sky.TopAt(at.X, at.Y);
        if (at.Z < top - 0.2f)
        {
            Plane.Bounce(top + 1.5f);
            _shake = 0.5f;
            Motes.Puff(at, 14, 6f, 0.4f);
            Tell(Tiding.Bumped);
        }
        if (Plane.Spin > 0f && !spun)
        {
            Neighbors.Twirled();
            Tell(Tiding.Twirled);
        }
        if (Plane.Blowing && !blew)
            Tell(Tiding.Gust);
        Brush(dt, held, top);

        Haven? under = Sky.Nearest(at.X, at.Y, out float away);
        if (away > 6f)
            under = null;
        UnderFor = ReferenceEquals(under, Under) ? UnderFor + dt : 0f;
        Under = under;
        // where there is nowhere to land, being there is all there was to do
        if (Tour == null && Goal != null && under != null && UnderFor > 2f && string.Equals(under.Plot.Name, Goal, StringComparison.OrdinalIgnoreCase) && Strips.At(Goal) is not { IsReady: true })
            Goal = null;
        Rally?.Step(dt, before);
        Weather(dt);
        Chase(dt, looks);
    }

    /// <summary>The sky is the one of the nearest place.</summary>
    private void Weather(float dt)
    {
        if (Sky.Nearest(Plane.At.X, Plane.At.Y, out _) is { } near && Atlas.Today(near.Plot.Name) is { } place)
            Heavens.Step(place, dt);
    }

    /// <summary>What whoever goes along does with the controls, to go somewhere or only for a stroll.</summary>
    private Stick Drive(float dt)
    {
        Vector3 at = Plane.At, ahead = Plane.Pose.Axes.Ahead;
        float over = 0f, away;
        for (int k = 1; k <= 5; k++)
            over = MathF.Max(over, Around(at.X + ahead.X * k * 6f, at.Y + ahead.Y * k * 6f, 2f));
        Stick stick;
        if (Tour is { IsOver: false } tour)
        {
            stick = tour.Steer(Plane, over, dt);
            away = tour.Away;
            if (tour.IsPhotoTime)
                Tell(Tiding.Pose);
            if (tour.IsOver)
            {
                (Tour, Course) = (null, From);
                Tell(Tiding.Home);
            }
            Goal = Tour?.Next?.Plot.Name ?? From.Place;
        }
        else
        {
            (Tour, Course) = (null, Course ?? From);
            Vector3 spot = SpotOf(Course);
            var goal = new Vector2(spot.X, spot.Y);
            away = Vector2.Distance(goal, new Vector2(at.X, at.Y));
            stick = Autopilot.Steer(Plane, goal, over, _manner.Cruise);
        }
        return _manner.With(stick, Plane, away, over, Clock, dt, ref _blows, ref _rolled);
    }

    /// <summary>What it raises when it goes very low: leaves of the trees, or the foam of the sea of clouds.</summary>
    private void Brush(float dt, float held, float top)
    {
        Vector3 at = Plane.At;
        bool isSea = top <= Archipelago.SeaLevel + 0.01f;
        _held = held > 0.05f ? _held + dt : 0f;
        if (isSea && at.Z < Archipelago.SeaLevel + Plane.Legs + 2.6f)
        {
            if (Motes.Any < dt * 40f)
            {
                Vector3 back = Plane.Pose.On(new Vector3(Motes.Both * 26f, -Plane.Model.Legs, -20f));
                Motes.Puff(back with { Z = Archipelago.SeaLevel + 0.4f }, 2, 2.4f, 0.34f);
            }
            if (_skim <= 0f)
                Tell(Tiding.Skimmed);
            _skim = 3f;
        }
        else if (!isSea && held > 0.05f && top > 1.5f && Motes.Any < dt * 26f)
        {
            ReadOnlySpan<uint> leaves = Heavens.Air switch
            {
                AirKind.Leaves => stackalloc uint[] { Dyes.Of(Dyes.Orange, 3), Dyes.Of(Dyes.Red, 3), Dyes.Of(Dyes.Gold, 3) },
                AirKind.Flakes or AirKind.Snow => stackalloc uint[] { Dyes.Of(Dyes.White, 5), Dyes.Of(Dyes.White, 4), Dyes.Of(Dyes.Cloud, 4) },
                _ => stackalloc uint[] { Dyes.Of(Dyes.Leaf, 3), Dyes.Of(Dyes.Leaf, 4), Dyes.Of(Dyes.Green, 3) }
            };
            Motes.Burst(Plane.Pose.On(new Vector3(Motes.Both * 30f, -Plane.Model.Legs * 0.8f, -6f)), 5, 3f, 1.1f, 0.14f, leaves, 3f);
            if (_held < dt * 1.5f)
                Tell(Tiding.Leaves);
        }
        _skim = MathF.Max(0f, _skim - dt);
    }

    // ------------------------------------------------------------------ coming down
    /// <summary>Somebody has asked to land there.</summary>
    public void Approach(Strip strip)
    {
        (Berth, To) = (Berths.Free(strip, Me), strip);
        (Course, Tour) = (null, null);
        EndRace();
        _comes = 0f;
        _from = Plane.At;
        _fromHeading = Plane.Heading;
        _around = Plane.Speed;
        _outlook = Landmarks.Outlook(Sky, SpotOf(strip), 12.8f);
    }

    /// <summary>It goes over the strip in a curve, the cloud waits for it there, and they come down together.</summary>
    public bool Land(float since, float dt)
    {
        Advance(dt);
        const float glide = 3.1f;
        Vector3 spot = SpotOf(To!), over = spot + new Vector3(0f, 0f, MathF.Max(5.5f, Around(spot.X, spot.Y, 4f) + 2.5f - spot.Z)), before = Plane.At;
        Vector3 leaves = new Vector3(MathF.Sin(_fromHeading), -MathF.Cos(_fromHeading), 0f) * MathF.Min(_around, 16f), arrives = new Vector3(0f, 2.5f, -1f);
        if (since < glide)
        {
            // a curve that starts as the plane was going and ends almost still
            float t = since / glide, u = t * t * (3f - 2f * t), h0 = 1f - u, a = t * (1f - t) * (1f - t) * glide, b = t * t * (t - 1f) * glide;
            Vector3 at = _from * h0 + over * u + leaves * a + arrives * b;
            Vector3 way = at - before;
            float heading = way.X * way.X + way.Y * way.Y > 0.0004f && t < 0.9f ? MathF.Atan2(way.X, -way.Y) : Parked, off = MathHelper.WrapAngle(heading - Plane.Heading);
            float turned = Plane.Heading + off * Flyer.Ease(dt, MathHelper.Lerp(3f, 2f, t));
            Plane.Settle(at, MathHelper.WrapAngle(turned), 0.1f + t * 0.12f, Math.Clamp(off * 0.8f, -0.55f, 0.55f) * (1f - t), dt, 30f - t * 14f);
        }
        else
        {
            float t = Math.Clamp((since - glide) / 1.9f, 0f, 1f), down = t * t * (3f - 2f * t);
            Vector3 at = Vector3.Lerp(over, spot, down) + new Vector3(0f, 0f, MathF.Sin(Clock * 2.6f) * 0.08f * (1f - down));
            Plane.Settle(at, MathHelper.WrapAngle(Plane.Heading + MathHelper.WrapAngle(Parked - Plane.Heading) * Flyer.Ease(dt, 3.4f)), 0.04f * (1f - t), MathF.Sin(Clock * 2f) * 0.05f * (1f - t), dt, 16f * (1f - down) + 1f);
            if (t < 0.96f && Motes.Any < dt * 34f)
                Motes.Puff(at - new Vector3(0f, 0f, Plane.Legs + 0.4f), 3, 3f, 0.36f);
            if (t >= 1f && since - dt < glide + 1.9f)
            {
                _shake = 0.22f;
                Motes.Puff(spot - new Vector3(0f, 0f, Plane.Legs), 26, 7f, 0.42f);
                Tell(Tiding.Touched);
            }
        }

        // whoever films it is already down there, where no tree is in the way, and follows it with the eyes
        float k = Grain.Smooth(0f, 2.4f, since);
        Vector3 tower = spot + new Vector3(-MathF.Sin(_outlook.Angle) * 12.8f, MathF.Cos(_outlook.Angle) * 12.8f, _outlook.Above);
        Vector3 eye = Vector3.Lerp(_eye, tower, dt <= 0f ? 0f : 1f - MathF.Pow(1f - k, dt * 14f)), to = Plane.At - eye;
        float far = MathF.Sqrt(to.X * to.X + to.Y * to.Y), rate = Flyer.Ease(dt, 4f + k * 6f);
        _eye = eye;
        _eyeHeading += MathHelper.WrapAngle(MathF.Atan2(to.X, -to.Y) - _eyeHeading) * rate;
        _eyePitch += (MathF.Atan2(-to.Z - 0.4f, far) - _eyePitch) * rate;
        _eyeRoll += (0f - _eyeRoll) * Flyer.Ease(dt, 3f);
        _wide += (1f - _wide) * Flyer.Ease(dt, 3f);
        return since >= LandTime;
    }

    /// <summary>How long they have been coming down.</summary>
    private float _comes;

    /// <summary>The cloud that was brought for this plane: it stays a moment when they leave, and it is already growing when they arrive.</summary>
    private void Moor(Scene scene)
    {
        if (To != null && Berth != To.First)
            Landmarks.Cushion(scene, Sky, To, Berth, Grain.Smooth(0.2f, 1.8f, _comes));
        else if (To == null && _left != From.First)
            Landmarks.Cushion(scene, Sky, From, _left, 1f - Grain.Smooth(2.6f, 4.2f, Clock));
    }

    private void Advance(float dt)
    {
        Clock += dt;
        _comes += dt;
        MetFor += dt;
        _shake = MathF.Max(0f, _shake - dt);
        Motes.Step(dt);
        Neighbors.Step(dt);
        Friends.Step(this, dt);
        Flocks.Step(this, dt);
        // one's own trail is gone before it reaches whoever looks from behind
        if (Plane.Speed > 5f && !IsLanding)
            Wake.Leave(Motes, Plane.Model, Plane.Pose, dt, 0.7f, Clock);
        Trail(Neighbors.Wings, dt);
        Trail(Friends.Wings, dt);
        if (Rally != null)
            Trail(Rally.Wings, dt);
        if (Flocks.Scattered)
            Tell(Tiding.Birds);
    }

    // ------------------------------------------------------------------ from where it is seen
    /// <summary>From somewhere around the plane, looking at it.</summary>
    /// <param name="aim">How much over the plane it looks.</param>
    private void LookFrom(float angle, float away, float above, float aim, float dt, bool now)
    {
        (_eyeHeading, _away, _above, _orbit) = (angle, away, above, 0f);
        Vector3 to = Plane.At + new Vector3(-MathF.Sin(angle) * away, MathF.Cos(angle) * away, above);
        to.Z = MathF.Max(to.Z, Sky.TopAt(to.X, to.Y) + 0.8f);
        float ease = now ? 1f : Flyer.Ease(dt, 9f);
        _eye = new Vector3(to.X, to.Y, _eye.Z + (to.Z - _eye.Z) * ease);
        float pitch = MathF.Atan2(_eye.Z - Plane.At.Z - aim, away);
        _eyePitch += (pitch - _eyePitch) * ease;
        _eyeRoll *= 1f - ease;
        _wide += (1f - _wide) * ease;
    }

    private void Chase(float dt, float looks)
    {
        bool blow = Plane.Blowing;
        _wide += ((blow ? 0.86f : 1f) - _wide) * Flyer.Ease(dt, blow ? 4f : 2f);
        _orbit += (looks - _orbit) * Flyer.Ease(dt, 3f);
        (float away, float above, float tilt) = View switch { 1 => (19f, 8.6f, 0.36f), 2 => (0f, 0.9f, 0.1f), _ => (12.7f, 3.3f, 0.185f) };
        _away += (away - _away) * Flyer.Ease(dt, 3f);
        _above += (above - _above) * Flyer.Ease(dt, 3f);
        _eyeHeading += MathHelper.WrapAngle(Plane.Heading - _eyeHeading) * Flyer.Ease(dt, View == 2 ? 9f : 4.2f);
        _eyePitch += (tilt - Plane.Pitch * (View == 2 ? 0.9f : 0.34f) - _eyePitch) * Flyer.Ease(dt, 4f);
        _eyeRoll += (-Plane.Roll * (View == 2 ? 0.7f : 0.24f) - _eyeRoll) * Flyer.Ease(dt, 5f);
        float angle = _eyeHeading + _orbit * 2.4f, high = Plane.At.Z + _above - MathF.Sin(Plane.Pitch) * 2.6f * MathF.Min(1f, _away / 12f);
        Vector3 to = Plane.At + new Vector3(-MathF.Sin(angle) * _away, MathF.Cos(angle) * _away, 0f);
        high = MathF.Max(high, Sky.TopAt(to.X, to.Y) + 0.9f);
        _eye = new Vector3(to.X, to.Y, _eye.Z + (high - _eye.Z) * Flyer.Ease(dt, 7f));
    }

    public Lens Look(FlightView view)
    {
        float wobble = _shake * 0.05f;
        var eye = new Vector3(_eye.X + MathF.Sin(Clock * 71f) * wobble * 6f, _eye.Y, _eye.Z + MathF.Cos(Clock * 57f) * wobble * 6f);
        return view.Look(eye, _eyeHeading + _orbit * 2.4f, _eyePitch, _eyeRoll + MathF.Sin(Clock * 43f) * wobble, _wide);
    }

    // ------------------------------------------------------------------ to the image
    /// <summary>Puts in an image everything that there is around.</summary>
    /// <param name="chats">Whoever goes along is talking.</param>
    public void Gather(Scene scene, FlightView view, bool chats) => Gather(scene, Look(view), chats);

    /// <summary>The same from anywhere else.</summary>
    /// <param name="isPhoto">Somebody holds a camera in front of the plane: they see it from outside, whatever the view is.</param>
    public void Gather(Scene scene, in Lens lens, bool chats, bool isPhoto = false)
    {
        scene.Lens = lens;
        scene.Clock = Clock;
        scene.Air = 1f;
        Heavens.Put(scene);
        Sky.Gather(scene);
        Folk.Gather(Sky, scene, IsUp);
        Loose.Gather(scene, Clock);
        Landmarks.Gather(scene, Sky, Clock);
        Moor(scene);
        Flocks.Gather(this, scene);
        GatherOthers(scene);
        Pose pose = Plane.Pose;
        if (_away > 5f || isPhoto)
        {
            byte around = Sky.LampAt(pose.At);
            Swarm.Add(Plane.Model, pose, scene.Lens, Plane.Prop, scene.Dots, around: around);
            Crew.Sit(Plane.Model, pose, scene.Lens, scene.Dots, chats, around);
            float x = pose.At.X + pose.At.Z * 0.1f, y = pose.At.Y + pose.At.Z * 0.04f, ground = Sky.TopAt(x, y);
            if (ground > Archipelago.SeaLevel + 0.1f && pose.At.Z - ground < 26f)
                scene.Shadows.Add((new Vector3(x, y, ground + 0.02f), 2.1f));
        }
        Motes.Draw(scene.Lens, scene.Dots);
        Breeze.Draw(Heavens.Air, scene.Lens, Clock, scene.Dots);
    }

    /// <summary>What the planes that are near leave behind them.</summary>
    private void Trail(IEnumerable<Wing> wings, float dt)
    {
        foreach (Wing wing in wings)
        {
            if (wing.Deep is > 0f and < 70f)
                Wake.Leave(Motes, wing.Model, wing.Pose, dt, 1.5f, Clock);
        }
    }

    /// <summary>The planes of the neighbors and those of the other players.</summary>
    public void GatherOthers(Scene scene)
    {
        foreach (Wing wing in Neighbors.Wings)
            wing.Gather(scene, Sky);
        foreach (Wing wing in Friends.Wings)
            wing.Gather(scene, Sky);
        Rally?.Gather(scene);
    }

    // ------------------------------------------------------------------ a photo
    private static readonly Painter Camera = new();
    private static readonly Scene Film = new();

    /// <summary>How high over the seats the faces are, in cubes, and how far the camera is, in tiles.</summary>
    private const float Face = 13f, Arm = 9.4f;

    /// <summary>
    /// The best spot for the camera, seen from the plane: before it, where no wing covers a face and there is valley behind instead
    /// of only sky. It tries some of them and asks from each one how much of the faces can be seen.
    /// </summary>
    private Vector3 Angle()
    {
        VoxelModel model = Plane.Model;
        (Vector3 side, Vector3 up, Vector3 ahead) = Plane.Pose.Axes;
        static int At(float x, float y, float z) => ((int)MathF.Round(y) + 128) * 65536 + ((int)MathF.Round(z) + 128) * 256 + (int)MathF.Round(x) + 128;
        var solid = new HashSet<int>(model.Body.Length);
        foreach (VoxelModel.Cube cube in model.Body)
            solid.Add(At(cube.X, cube.Y, cube.Z));
        Vector3 mine = model.Seat + new Vector3(0f, Face, 0f), theirs = model.Second + new Vector3(0f, Face, 0f);
        int Seen(Vector3 face, Vector3 other, Vector3 to)
        {
            int seen = 0;
            Vector3 across = Vector3.Normalize(Vector3.Cross(to, Vector3.Up));
            for (int k = 0; k < 9; k++)
            {
                Vector3 at = face + across * (k % 3 - 1) * 3.4f + new Vector3(0f, (k / 3 - 1) * 3.2f, 0f);
                bool isFree = true;
                for (float t = 3.5f; t < 76f && isFree; t += 0.9f)
                {
                    Vector3 there = at + to * t;
                    isFree = !solid.Contains(At(there.X, there.Y, there.Z)) && Vector3.DistanceSquared(there, other) > 30f;
                }
                seen += isFree ? 1 : 0;
            }
            return seen;
        }
        Vector3 best = Vector3.UnitZ;
        float most = float.MinValue;
        for (int k = 0; k < 60; k++)
        {
            float yaw = (0.2f + k % 5 * 0.145f) * (k / 5 % 2 == 0 ? 1f : -1f), rise = 0.06f + k / 10 * 0.105f, heading = Plane.Heading + yaw;
            (float s, float c) = MathF.SinCos(heading);
            var flat = new Vector2(s, -c);
            var to = new Vector3(flat * MathF.Cos(rise), MathF.Sin(rise));
            var inside = new Vector3(Vector3.Dot(to, side), Vector3.Dot(to, up), Vector3.Dot(to, ahead));
            int land = 0;
            for (int n = 1; n <= 8; n++)
                land += Sky.TopAt(Plane.At.X - flat.X * n * 8f, Plane.At.Y - flat.Y * n * 8f) > Archipelago.SeaLevel + 0.1f ? 1 : 0;
            float score = Seen(mine, theirs, inside) + Seen(theirs, mine, inside) + land * 0.5f - MathF.Abs(MathF.Abs(yaw) - 0.55f) * 3f - MathF.Abs(rise - 0.27f) * 5f;
            if (score > most)
                (best, most) = (to, score);
        }
        return best;
    }

    /// <summary>A photo of the two of them with the valley behind.</summary>
    /// <remarks>What moves is shared with the image of the flight, so it can only be taken while that one is not being painted.</remarks>
    /// <param name="zoom">How near they are seen.</param>
    /// <param name="middle">Where their faces are in it.</param>
    public Color[] Photograph(int wide, int tall, float zoom, out Point middle)
    {
        Vector3 eye = Plane.At + Angle() * Arm;
        eye.Z = MathF.Max(eye.Z, Sky.TopAt(eye.X, eye.Y) + 1f);
        Vector3 faces = Plane.Pose.On((Plane.Model.Seat + Plane.Model.Second) / 2f + new Vector3(0f, Face, 0f)), to = Vector3.Lerp(Plane.At, faces, 0.6f) - eye;
        var lens = new Lens(eye.X, eye.Y, eye.Z, MathF.Atan2(to.X, -to.Y), MathF.Atan2(-to.Z, MathF.Sqrt(to.X * to.X + to.Y * to.Y)), Plane.Pose.Roll * -0.35f, wide, tall, zoom);
        Film.Clear();
        Gather(Film, lens, false, isPhoto: true);
        Camera.Paint(Film);
        middle = lens.Spot(faces.X, faces.Y, faces.Z) is { } spot ? new Point((int)spot.X, (int)spot.Y) : new Point(wide / 2, tall / 2);
        var photo = new Color[wide * tall];
        for (int k = 0; k < photo.Length; k++)
            photo[k] = new Color(Camera.Sheet[k] | 0xFF000000u);
        return photo;
    }
}
