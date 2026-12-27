using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// A stroll that whoever goes along has thought of: some places that they would like to see from above, each one with a slow turn
/// around it, and then back home. The farmer only has to look.
/// </summary>
internal sealed class Tour
{
    /// <summary>How many places, how far they can be, and how long the turn around each of them lasts, in seconds.</summary>
    private const int Most = 4;
    private const float Reach = 430f, Turn = 11.5f;

    private readonly List<Haven> _stops;
    private readonly Haven _dearest;
    private int _at;
    private float _turned, _way = 1f;

    private Tour(List<Haven> stops, Haven dearest) => (_stops, _dearest) = (stops, dearest);

    public bool IsOver => _at >= _stops.Count;

    /// <summary>Where they are going now.</summary>
    public Haven? Next => IsOver ? null : _stops[_at];

    /// <summary>They are where they like most, and it would be a good moment for a photo.</summary>
    public bool IsPhotoTime { get; private set; }

    /// <summary>How far they still have to go; nothing while they turn around a place.</summary>
    public float Away { get; private set; }

    /// <summary>Whether there is something to see from a strip.</summary>
    public static bool IsPossible(Archipelago sky, Haven from) => sky.All.Any(each => IsWorthIt(each, from));

    private static bool IsWorthIt(Haven each, Haven from) => each.Known && !each.Failed && each != from && each.Plot.Away(from.Plot.Middle.X, from.Plot.Middle.Y) < Reach;

    /// <summary>A round trip by what they like most of what the farmer already knows; nothing when there is nowhere to go.</summary>
    public static Tour? Plan(Archipelago sky, Haven from, NPC? mate)
    {
        var dice = new Random();
        // what they are fond of, what is large enough to be worth a turn and what is not at the other end of the world
        double Wish(Plot plot) => dice.NextDouble() + (Likes(mate, plot.Name) ? 0.9 : 0.0) + Math.Min(1.0, plot.Cols * plot.Rows / 9000.0) * 0.6 - plot.Away(from.Plot.Middle.X, from.Plot.Middle.Y) / Reach * 0.5;
        List<Haven> all = sky.All.Where(each => IsWorthIt(each, from)).Select(each => (Haven: each, Wish: Wish(each.Plot))).OrderByDescending(static each => each.Wish).Take(Most).Select(static each => each.Haven).ToList();
        if (all.Count == 0)
            return null;
        Haven dearest = all[0];
        // around the strip in one direction, so nobody goes twice over the same place
        return new Tour(all.OrderBy(each => MathF.Atan2(each.Plot.Middle.Y - from.Plot.Middle.Y, each.Plot.Middle.X - from.Plot.Middle.X)).ToList(), dearest);
    }

    /// <summary>Whether somebody has a weakness for a place: the same ones to which they wish to go on foot.</summary>
    private static bool Likes(NPC? who, string place)
    {
        string? wish = place switch
        {
            "Beach" => "beach", "Forest" => "forest", "Mountain" or "Railroad" or "Summit" => "mountain", "Woods" => "woods", "Farm" => "farm",
            _ => place.StartsWith("Island", StringComparison.Ordinal) ? "island" : null
        };
        return who != null && wish != null && SkyKinds.TryGet(wish, out SkyMoment moment) && moment.IsLovedBy(who.Name);
    }

    /// <summary>What whoever drives does now: go to the next place or turn around it.</summary>
    public Stick Steer(Flyer me, float over, float dt)
    {
        Plot plot = _stops[_at].Plot;
        IsPhotoTime = false;
        var at = new Vector2(me.At.X, me.At.Y);
        float reach = Math.Clamp(MathF.Min(plot.Cols, plot.Rows) * 0.36f, 13f, 27f), away = Vector2.Distance(at, plot.Middle);
        Away = 0f;
        if (_turned <= 0f)
        {
            if (away > reach + 14f)
            {
                Away = away;
                return Autopilot.Steer(me, plot.Middle, over, 18f) with { Slow = false };
            }
            // to the side to which it already goes
            Vector2 to = plot.Middle - at;
            _way = MathF.Sin(me.Heading) * to.Y + MathF.Cos(me.Heading) * to.X >= 0f ? 1f : -1f;
        }
        float before = _turned;
        _turned += dt;
        IsPhotoTime = _stops[_at] == _dearest && before < 3.5f && _turned >= 3.5f;
        if (_turned > Turn)
            (_at, _turned) = (_at + 1, 0f);
        float angle = MathF.Atan2(at.Y - plot.Middle.Y, at.X - plot.Middle.X) + _way * 0.8f;
        return Autopilot.Steer(me, plot.Middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * reach, over, 14f) with { Slow = true };
    }
}

/// <summary>How somebody drives when they take the controls: nobody flies like anybody else.</summary>
/// <param name="Cruise">How high they like to go.</param>
/// <param name="Sway">How much they go from side to side, just because.</param>
/// <param name="Hurry">They use the wind as soon as they have it.</param>
/// <param name="Twirls">Seconds between a barrel roll and the next one; zero for whoever would never do such a thing.</param>
internal readonly record struct Manner(float Cruise, float Sway, bool Hurry, float Twirls)
{
    private static readonly Manner Bold = new(17f, 0f, true, 15f), Careful = new(23f, 0f, false, 0f), Dreamy = new(20f, 0.34f, false, 0f), Exact = new(19f, 0f, false, 0f), Cloudy = new(18f, 0.22f, false, 34f);

    public static Manner Of(NPC? who) => who?.Name switch
    {
        null => Cloudy,
        "Abigail" or "Sam" or "Alex" or "Vincent" or "Leo" or "Pam" or "Kent" => Bold,
        "Harvey" or "Penny" or "Evelyn" or "George" or "Jodi" or "Jas" or "Marnie" or "Krobus" => Careful,
        "Emily" or "Leah" or "Elliott" or "Linus" or "Sandy" or "Wizard" or "Caroline" or "Willy" => Dreamy,
        "Maru" or "Demetrius" or "Sebastian" or "Robin" or "Clint" or "Lewis" or "Pierre" => Exact,
        _ => who.Manners == NPC.rude || who.Age == NPC.child ? Bold : who.SocialAnxiety == NPC.shy ? Careful : who.Optimism == NPC.positive ? Dreamy : Exact
    };

    /// <param name="away">How far the end of the way is.</param>
    /// <param name="over">The highest thing that there is ahead.</param>
    /// <param name="blows">Whether they are spending the wind.</param>
    /// <param name="since">How long ago the last barrel roll was.</param>
    public Stick With(Stick stick, Flyer me, float away, float over, float clock, float dt, ref bool blows, ref float since)
    {
        since += dt;
        if (away < 60f)
        {
            blows = false;                                      // near the end everybody behaves
            return stick;
        }
        if (Sway > 0f)
            stick = stick with { Turn = stick.Turn + MathF.Sin(clock * 0.75f) * Sway, Rise = stick.Rise + MathF.Sin(clock * 0.5f) * Sway * 0.5f };
        blows = Hurry && (blows ? me.Wind > 0.12f : me.Wind > 0.92f);
        bool twirls = Twirls > 0f && since > Twirls && me.At.Z > over + 8f && MathF.Abs(me.Roll) < 0.3f;
        if (twirls)
            since = 0f;
        return stick with { Blow = blows, Twirl = twirls };
    }
}
