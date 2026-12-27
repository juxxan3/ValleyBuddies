using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>What can come out of a cloud of the road.</summary>
internal enum Gift : byte { None, Gust, Rain, Slime, Hen, Bubble, Taxi }

/// <summary>
/// The clouds that wait on the road, what comes out of them and what it does. Nobody is hurt: at worst they get wet, or dizzy. The
/// farther behind somebody is, the better is what they find.
/// </summary>
internal sealed class Gifts
{
    private sealed class Box
    {
        public Vector2 At;
        public float Away, Age, Phase;
    }

    /// <summary>Something that somebody has let go.</summary>
    private sealed class Loose
    {
        public Gift Kind;
        public Racer From = null!;
        public Racer? To;
        public Vector2 At;
        public float Along, Aside, Heading, Age, Span, Rained;
    }

    private const float BackAfter = 4.5f, RainHigh = 2.3f, RainTime = 3.2f;

    private static readonly (Gift Gift, float Part)[] Ahead = { (Gift.Slime, 0.44f), (Gift.Bubble, 0.36f), (Gift.Hen, 0.2f) };
    private static readonly (Gift Gift, float Part)[] Among = { (Gift.Gust, 0.3f), (Gift.Hen, 0.24f), (Gift.Rain, 0.18f), (Gift.Bubble, 0.16f), (Gift.Slime, 0.12f) };
    private static readonly (Gift Gift, float Part)[] Behind = { (Gift.Gust, 0.36f), (Gift.Taxi, 0.3f), (Gift.Rain, 0.22f), (Gift.Hen, 0.12f) };

    private static readonly float[] One = { 0f }, Two = { -0.46f, 0.46f }, Three = { -0.62f, 0f, 0.62f };

    private readonly Race _race;
    private readonly List<Box> _boxes = new();
    private readonly List<Loose> _loose = new();
    private readonly Random _dice = new();
    private float _drop;

    public Gifts(Race race)
    {
        _race = race;
        if (race.Racers.Count < 2)
            return;                         // whoever races against the clock wants a clean road
        Track track = race.Course.Track;
        float from = track.Closed ? 0f : race.Course.Grid, run = track.Closed ? track.Length : race.Course.Goal;
        int rows = Math.Clamp((int)MathF.Round(run / 24f), 2, 4);
        for (int k = 0; k < rows; k++)
        {
            // a row in the straightest place that there is nearby
            float middle = from + run * (k + 0.55f) / rows, best = middle, least = float.MaxValue;
            for (float off = -5f; off <= 5f; off += 0.5f)
            {
                float bent = MathF.Abs(track.BendAt(middle + off)) + MathF.Abs(off) * 0.004f;
                if (bent < least)
                    (least, best) = (bent, middle + off);
            }
            float half = track.HalfAt(best);
            foreach (float side in half > 1.7f ? Three : half > 1.1f ? Two : One)
                _boxes.Add(new Box { At = track.At(best, side * half), Phase = _dice.NextSingle() * MathF.Tau });
        }
    }

    // ------------------------------------------------------------------ what happens
    public void Step(float dt)
    {
        foreach (Box box in _boxes)
        {
            box.Age += dt;
            if (box.Away > 0f)
            {
                box.Away -= dt;
                box.Age = 0f;
                continue;
            }
            foreach (Racer racer in _race.Racers)
            {
                if (racer.Done != null || Vector2.DistanceSquared(racer.At, box.At) > 0.72f)
                    continue;
                box.Away = BackAfter;
                _race.Motes.Puff(_race.SpotOf(box.At, 0.6f), 9, 2f, 0.4f);
                if (racer.Gift == Gift.None && racer.Ride <= 0f && !racer.IsFar)
                {
                    racer.Gift = Pick(racer);
                    racer.Waits = 0.8f + _dice.NextSingle() * 2.8f;
                    _race.Tell(racer, Mishap.Gift);
                }
                break;
            }
        }
        foreach (Racer racer in _race.Racers)
        {
            if (racer.Gift != Gift.None && !racer.IsFar && !ReferenceEquals(racer, _race.Me) && (racer.Waits -= dt) <= 0f)
                Use(racer);
        }
        _drop += dt;
        bool drops = _drop > 0.03f;
        if (drops)
            _drop = 0f;
        for (int k = _loose.Count - 1; k >= 0; k--)
        {
            if (!Goes(_loose[k], dt, drops))
                _loose.RemoveAt(k);
        }
    }

    private Gift Pick(Racer racer)
    {
        float place = (_race.PlaceOf(racer) - 1f) / MathF.Max(1f, _race.Racers.Count - 1f), roll = _dice.NextSingle();
        foreach ((Gift gift, float part) in place < 0.2f ? Ahead : place < 0.7f ? Among : Behind)
        {
            if (roll < part)
                return gift;
            roll -= part;
        }
        return Gift.Gust;
    }

    /// <summary>The one right ahead of them; for whoever goes first, the one who follows.</summary>
    private Racer? NextTo(Racer racer)
    {
        int place = _race.PlaceOf(racer);
        Racer? next = place > 1 ? _race.Order[place - 2] : _race.Order.Count > 1 ? _race.Order[1] : null;
        return next?.Done == null ? next : null;
    }

    public void Use(Racer racer)
    {
        if (racer.Gift is not (var gift and not Gift.None) || racer.Dizzy > 0f || racer.Done != null)
            return;
        racer.Gift = Gift.None;
        Racer? to = gift is Gift.Hen or Gift.Rain ? NextTo(racer) : null;
        Used?.Invoke(racer, gift, to);
        Let(racer, gift, to);
    }

    /// <summary>Whoever has to know what somebody has let go, and to whom: the other players of the race.</summary>
    public Action<Racer, Gift, Racer?>? Used { get; set; }

    /// <summary>It comes out of the cloud, here or on the computer of somebody else.</summary>
    /// <param name="to">After whom it goes.</param>
    public void Let(Racer racer, Gift gift, Racer? to)
    {
        Vector2 ahead = racer.Ahead;
        switch (gift)
        {
            case Gift.Gust:
                racer.Push = 1.3f;
                _race.Tell(racer, Mishap.BigBoost);
                break;
            case Gift.Bubble:
                racer.Shield = 9f;
                _race.Tell(racer, Mishap.Bubble);
                break;
            case Gift.Taxi:
                racer.Ride = 3.6f;
                _race.Tell(racer, Mishap.Taxi);
                break;
            case Gift.Slime:
                _loose.Add(new Loose { Kind = gift, From = racer, At = racer.At - ahead * 1.3f, Heading = racer.Heading, Span = 28f });
                _race.Tell(racer, Mishap.Slime);
                break;
            case Gift.Hen:
                _loose.Add(new Loose { Kind = gift, From = racer, To = to, At = racer.At + ahead, Along = racer.Along + 1f, Aside = racer.Aside, Heading = racer.Heading, Span = 8f });
                _race.Tell(racer, Mishap.Hen);
                break;
            case Gift.Rain when to is { } next:
                _loose.Add(new Loose { Kind = gift, From = racer, To = next, At = racer.At, Span = 12f });
                _race.Tell(racer, Mishap.Rain);
                break;
        }
    }

    /// <summary>A step of something loose. False when it is over.</summary>
    private bool Goes(Loose thing, float dt, bool drops)
    {
        thing.Age += dt;
        if (thing.Age > thing.Span)
            return false;
        Track track = _race.Course.Track;
        if (thing.Kind == Gift.Slime)
            return !Trips(thing, 0.95f, 0.8f);
        if (thing.Kind == Gift.Hen)
        {
            thing.Aside += thing.To is { } prey && track.Gap(thing.Along, prey.Along) is > 0f and < 9f ? Math.Clamp(prey.Aside - thing.Aside, -2.6f * dt, 2.6f * dt) : -thing.Aside * MathF.Min(1f, dt);
            thing.Along += 15.5f * dt;
            if (!track.Closed && thing.Along > track.Length - 1f)
                return false;
            Vector2 to = track.At(thing.Along, thing.Aside), way = to - thing.At;
            if (way.LengthSquared() > 0.0001f)
                thing.Heading = MathF.Atan2(way.X, -way.Y);
            thing.At = to;
            if (!Trips(thing, 0.9f, 0.9f))
                return true;
            _race.Motes.Burst(_race.SpotOf(thing.At, 0.6f), 12, 2.4f, 0.8f, 0.13f, new[] { Dyes.Of(Dyes.White, 5), Dyes.Of(Dyes.Cream, 5) }, fall: 1.6f);
            return false;
        }

        // the cloud goes where somebody is and stays over them
        if (thing.To is not { Done: null } wet)
            return false;
        Vector2 off = wet.At - thing.At;
        float far = off.Length();
        if (thing.Rained <= 0f && far > 0.7f)
        {
            thing.At += off / far * MathF.Min(far, 20f * dt);
            return true;
        }
        if (wet.Shield > 0f)
        {
            Pop(wet);
            return false;
        }
        thing.At = wet.At;
        thing.Rained += dt;
        if (!wet.IsFar)
            wet.Wet = 0.2f;
        if (drops)
        {
            Vector3 low = _race.SpotOf(wet.At, RainHigh - 0.3f);
            for (int k = 0; k < 3; k++)
                _race.Motes.Add(low + new Vector3(_race.Motes.Both * 0.7f, _race.Motes.Both * 0.4f, 0f), new Vector3(0f, 0f, -7f), 0.28f, 0.08f, Dyes.Of(Dyes.Blue, 5));
        }
        return thing.Rained < RainTime;
    }

    /// <summary>Whether somebody has run into it. Whoever hops at the right moment goes over it.</summary>
    private bool Trips(Loose thing, float reach, float grace)
    {
        foreach (Racer racer in _race.Racers)
        {
            if (racer.Done != null || racer.High > 0.2f || ReferenceEquals(racer, thing.From) && thing.Age < grace || Vector2.DistanceSquared(racer.At, thing.At) > reach * reach)
                continue;
            if (racer.Shield > 0f)
                Pop(racer);
            else if (racer.Ride <= 0f && !racer.IsFar)
                racer.Trip(_race);
            return true;
        }
        return false;
    }

    /// <summary>A bubble goes. The one of whoever is driven somewhere else goes there.</summary>
    private void Pop(Racer racer)
    {
        if (racer.IsFar)
            return;
        racer.Shield = 0f;
        _race.Motes.Burst(_race.SpotOf(racer.At, 0.7f), 16, 3f, 0.5f, 0.12f, new[] { Dyes.Of(Dyes.Cloud, 5), Dyes.Of(Dyes.Blue, 5) });
        _race.Tell(racer, Mishap.Popped);
    }

    // ------------------------------------------------------------------ what is seen
    public void Gather(Scene scene, in Lens lens, Archipelago sky, float clock)
    {
        foreach (Box box in _boxes)
        {
            if (box.Away > 0f)
                continue;
            // from above it looks at whoever plays; from behind it turns, as if it were for sale
            float swing = MathF.Sin(clock * 2f + box.Phase), turn = _race.Flat > 0.5f ? swing * 0.35f : clock * 1.3f + box.Phase;
            Vector3 at = _race.SpotOf(box.At, 0.24f + swing * 0.07f);
            Swarm.Add(Toys.Box, new Pose(at, turn, 0f, swing * 0.06f), lens, 0f, scene.Dots, scale: Math.Clamp(box.Age * 4f, 0.2f, 1f), around: sky.LampAt(at));
            scene.Shadows.Add((_race.SpotOf(box.At, 0.02f), 0.5f));
        }
        foreach (Loose thing in _loose)
        {
            Vector3 at = _race.SpotOf(thing.At, thing.Kind switch { Gift.Rain => RainHigh + MathF.Sin(clock * 3f) * 0.06f, Gift.Hen => MathF.Abs(MathF.Sin(thing.Age * 15f)) * 0.16f, _ => 0.02f });
            byte around = sky.LampAt(at);
            if (thing.Kind == Gift.Rain)
                Swarm.Add(Toys.Rain, new Pose(at, lens.Heading, 0f, 0f), lens, 0f, scene.Dots, around: around);
            else if (thing.Kind == Gift.Hen)
                Swarm.Add(Toys.Hen((int)(thing.Age * 12f)), new Pose(at, thing.Heading, 0f, 0f), lens, 0f, scene.Dots, scale: 1.15f, around: around);
            else
                Swarm.Add(Toys.Puddle, new Pose(at, lens.Heading, 0f, 0f), lens, 0f, scene.Dots, scale: MathF.Min(1f, 0.3f + thing.Age * 3f) * (1f + MathF.Sin(clock * 4f) * 0.03f), around: around);
            if (thing.Kind != Gift.Slime)
                scene.Shadows.Add((_race.SpotOf(thing.At, 0.02f), thing.Kind == Gift.Rain ? 0.9f : 0.45f));
        }
    }
}
