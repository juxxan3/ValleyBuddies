using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The neighbors who fly too: since the farmer does, everybody wants to see their house from above. They go around on their own,
/// say hello with their wings when somebody crosses their way and, sometimes, come along for a while.
/// </summary>
internal sealed class Neighbors
{
    private enum Mode { Roams, Waves, Joins }

    /// <summary>Somebody who is up there.</summary>
    private sealed class Rover
    {
        public NPC Who = null!;
        public Flyer Flyer = null!;
        public Wing Wing = null!;
        public readonly List<Vector2> Way = new();
        public int Next;
        public Mode Mode;
        public bool Greeted, Spoke;

        /// <summary>How long they have been doing it, how high they like to go and, when they are going to imitate a barrel roll, how long is left.</summary>
        public float For, Cruise, Echo;

        /// <summary>The side of the other plane on which they fly, and how long until they can pass very near it again.</summary>
        public float Side = 1f, Near;
    }

    /// <summary>Beyond the first nobody misses them, and between the second and the first they can come and go without being seen.</summary>
    private const float Lost = 360f, Unseen = Wing.Sight + 6f;

    /// <summary>From how near they say hello; and how long they come along, in seconds.</summary>
    private const float Hello = 52f, Company = 14f, LongestCompany = 34f;

    /// <summary>The first time that somebody else is seen in the air is told only once.</summary>
    private const string MetKey = "juxxan.valleybuddies/MetInTheAir";

    private static readonly ValleyAgencyApi Api = new();

    private readonly Trip _trip;
    private readonly List<Rover> _all = new();
    private readonly List<NPC> _today = new();
    private readonly HashSet<NPC> _pictures = new();
    private readonly Random _dice = new();
    private readonly int _most;
    private int _turn;
    private float _muster = 1.5f, _quiet = 7f;

    public Neighbors(Trip trip)
    {
        _trip = trip;
        // the first flight is only for whoever makes it; then one sees another, and in the end nobody wants to stay on the ground
        int flights = FlightHost.FlightsOf(trip.Me);
        _most = flights < 1 ? 0 : flights < 3 ? 1 : flights < 6 ? 2 : 3;
        if (_most == 0)
            return;
        // each day it is the turn of others, and always the same ones on the same day
        _today.AddRange(Pilots(trip.Me, _pictures).OrderBy(static who => new Random(Game1.hash.GetDeterministicHashCode(who.Name) ^ Game1.Date.TotalDays * 7919).NextDouble()).Take(9));
        _turn = _dice.Next(9);
    }

    /// <summary>Everybody whom this farmer knows and would get into a plane.</summary>
    /// <param name="pictures">Whoever does not keep the farm only knows about the neighbors that are near: the others are remembered, as the game does in its list of friends, and are also put here.</param>
    internal static List<NPC> Pilots(Farmer me, HashSet<NPC> pictures)
    {
        var all = new List<NPC>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(NPC who)
        {
            if (seen.Add(who.Name) && Flies(me, who))
                all.Add(who);
        }
        Utility.ForEachVillager(who =>
        {
            Add(who);
            return true;
        });
        if (Context.IsMainPlayer)
            return all;
        foreach (string name in me.friendshipData.Keys)
        {
            if (seen.Contains(name) || Likeness(name) is not { } who)
                continue;
            pictures.Add(who);
            Add(who);
        }
        return all;
    }

    /// <summary>Somebody who only has the looks of a neighbor, for when the real one is too far away for this computer to know about them.</summary>
    internal static NPC? Likeness(string name)
    {
        if (!NPC.TryGetData(name, out _))
            return null;
        string art = NPC.getTextureNameForCharacter(name), body = "Characters\\" + art, face = "Portraits\\" + art;
        if (!Game1.content.DoesAssetExist<Texture2D>(body) || !Game1.content.DoesAssetExist<Texture2D>(face))
            return null;
        try
        {
            return new NPC(new AnimatedSprite(body, 0, 16, 32), Vector2.Zero, "Town", 0, name, Game1.content.Load<Texture2D>(face), eventActor: false);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Air] {name} stays on the ground: {ex.Message}", LogLevel.Trace);
            return null;
        }
    }

    /// <summary>Who is up there now.</summary>
    public IEnumerable<Wing> Wings
    {
        get
        {
            foreach (Rover rover in _all)
                yield return rover.Wing;
        }
    }

    /// <summary>Who is talking from plane to plane, and what they say.</summary>
    public NPC? Speaker { get; private set; }
    public CloudNote? Note { get; private set; }

    public bool IsUp(NPC who)
    {
        foreach (Rover rover in _all)
        {
            if (ReferenceEquals(rover.Who, who) || ReferenceEquals(rover.Wing.Crew.Mate, who))
                return true;
        }
        return false;
    }

    /// <summary>Whether this neighbor, whom the farmer knows, would get into a plane.</summary>
    private static bool Flies(Farmer me, NPC who)
    {
        if (!who.IsVillager || !who.CanSocialize || who.Age == NPC.child || who.EventActor || !me.friendshipData.ContainsKey(who.Name) || who.Name is "Krobus" or "Dwarf")
            return false;
        // whoever fears heights has to have gone up with somebody first
        return who.Name != "Harvey" || FlightHost.FlownWith(me, who.Name) >= 3;
    }

    /// <summary>Nobody is in two places: whoever is seen on the street, walks with somebody or already sits in another plane does not fly.</summary>
    private bool IsFree(NPC who) => !string.Equals(who.Name, _trip.Mate?.Name, StringComparison.Ordinal) && IsFree(who, _pictures.Contains(who));

    /// <param name="isPicture">It is only the memory of somebody who is far from here.</param>
    internal static bool IsFree(NPC who, bool isPicture)
    {
        if (Relay.IsAway(who) || Api.GetActiveCompanionNames().Contains(who.Name))
            return false;
        // of whoever is far from here a guest only knows that by night everybody sleeps
        if (isPicture || who.currentLocation is { } place && !place.IsActiveLocation())
            return Game1.timeOfDay is >= 900 and < 2200;
        return !who.IsInvisible && who.currentLocation is { IsOutdoors: false } && !who.isSleeping.Value;
    }

    private bool IsTaken(NPC who) => _all.Exists(rover => string.Equals(rover.Who.Name, who.Name, StringComparison.Ordinal) || string.Equals(rover.Wing.Crew.Mate?.Name, who.Name, StringComparison.Ordinal));

    /// <summary>How many there are at a time: more on a fine afternoon than with rain, and nobody with a storm.</summary>
    private int Many => Math.Min(_most, _trip.Heavens.Mood switch { SkyMood.Storm => 0, SkyMood.Rain or SkyMood.Murk or SkyMood.Night => 1, SkyMood.Snow or SkyMood.Dawn => 2, _ => 3 });

    // ------------------------------------------------------------------ coming and going
    public void Step(float dt)
    {
        _quiet = MathF.Max(0f, _quiet - dt);
        if (Note?.IsGone(Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0) == true)
            (Note, Speaker) = (null, null);
        if ((_muster -= dt) <= 0f)
        {
            _muster = 2.4f;
            Muster();
        }
        for (int k = 0; k < _all.Count; k++)
            Step(_all[k], k, dt);
    }

    private void Muster()
    {
        Vector3 me = _trip.Plane.At;
        for (int k = _all.Count - 1; k >= 0; k--)
        {
            float away = Vector3.Distance(_all[k].Flyer.At, me);
            if (away > Lost || away > Unseen && !IsFree(_all[k].Who))
                _all.RemoveAt(k);
        }
        if (_all.Count >= Many || _trip.IsLanding || _trip.Rally != null)
            return;
        for (int k = 0; k < _today.Count; k++)
        {
            NPC who = _today[_turn++ % _today.Count];
            if (IsTaken(who) || !IsFree(who))
                continue;
            if (Launch(who) is { } rover)
                _all.Add(rover);
            return;
        }
    }

    /// <summary>Somebody comes from behind the clouds towards where the farmer is going to be, and then goes from place to place.</summary>
    private Rover? Launch(NPC who)
    {
        var me = new Vector2(_trip.Plane.At.X, _trip.Plane.At.Y);
        List<Haven> near = _trip.Sky.All.Where(each => each.Known && !each.Failed && each.Plot.Away(me.X, me.Y) < 300f).ToList();
        if (near.Count == 0)
            return null;
        (Plane plane, Paint paint) = Owners.Of(who);
        NPC? second = Owners.SecondOf(who);
        if (second != null && (IsTaken(second) || !IsFree(second)))
            second = null;
        var rover = new Rover { Who = who, Cruise = 15f + _dice.NextSingle() * 11f, Side = _dice.Next(2) == 0 ? -1f : 1f, Flyer = new Flyer(plane, plane.Model(paint)) };
        rover.Wing = new Wing(who.displayName ?? who.Name, rover.Flyer.Model, new Crew(who, second));

        // from the front or from a side: whoever comes from behind is never seen
        float from = _trip.Plane.Heading + (_dice.NextSingle() - 0.5f) * 2.2f;
        Vector2 at = me + new Vector2(MathF.Sin(from), -MathF.Cos(from)) * (Unseen + 6f), ahead = new(MathF.Sin(_trip.Plane.Heading), -MathF.Cos(_trip.Plane.Heading)), meet = me;
        for (int k = 0; k < 4; k++)
            meet = me + ahead * (_trip.Plane.Speed * Vector2.Distance(at, meet) / plane.Pace);
        rover.Way.Add(meet + new Vector2(_dice.NextSingle() - 0.5f, _dice.NextSingle() - 0.5f) * 26f);
        for (int k = 0; k < 4; k++)
        {
            Plot plot = near[_dice.Next(near.Count)].Plot;
            rover.Way.Add(plot.Middle + new Vector2((_dice.NextSingle() - 0.5f) * plot.Cols, (_dice.NextSingle() - 0.5f) * plot.Rows) * 0.6f);
        }
        Vector2 way = rover.Way[0] - at;
        rover.Flyer.Settle(new Vector3(at, MathF.Max(rover.Cruise, _trip.Sky.TopAt(at.X, at.Y) + 6f)), MathF.Atan2(way.X, -way.Y), 0f, 0f, 1f, 0f);
        rover.Flyer.Speed = plane.Pace;
        return rover;
    }

    // ------------------------------------------------------------------ for a race
    /// <summary>From how near one can challenge somebody.</summary>
    private const float Shout = 48f;

    /// <summary>The neighbor to whom one could shout something right now: the nearest one that is seen.</summary>
    public NPC? Near()
    {
        NPC? best = null;
        float least = Shout;
        foreach (Rover rover in _all)
        {
            float away = Vector3.Distance(rover.Flyer.At, _trip.Plane.At);
            if (rover.Wing.Deep > 0f && away < least)
                (best, least) = (rover.Who, away);
        }
        return best;
    }

    /// <summary>A neighbor leaves what they were doing up there to take part in a race, with their plane.</summary>
    public Pilot? Call(NPC who, int level)
    {
        int k = _all.FindIndex(rover => ReferenceEquals(rover.Who, who));
        if (k < 0)
            return null;
        Rover called = _all[k];
        _all.RemoveAt(k);
        return Rally.Enter(called.Who, called.Flyer, called.Wing, level, wasUp: true);
    }

    /// <summary>After a race they fly from place to place, like the others.</summary>
    public void Welcome(NPC who, Flyer flyer, Wing wing)
    {
        if (IsTaken(who))
            return;
        var rover = new Rover { Who = who, Flyer = flyer, Wing = wing, Cruise = 15f + _dice.NextSingle() * 11f, Greeted = true, Side = _dice.Next(2) == 0 ? -1f : 1f };
        List<Haven> near = _trip.Sky.All.Where(each => each.Known && !each.Failed && each.Plot.Away(flyer.At.X, flyer.At.Y) < 400f).ToList();
        for (int k = 0; k < 4; k++)
            rover.Way.Add(near.Count > 0 ? near[_dice.Next(near.Count)].Plot.Middle : new Vector2(flyer.At.X + _dice.Next(-300, 300), flyer.At.Y + _dice.Next(-300, 300)));
        _all.Add(rover);
    }

    /// <summary>Somebody shouts something from their plane, without waiting for anybody.</summary>
    public void Shouts(NPC who, string key)
    {
        string words = I18n.Get(key, new { playerName = _trip.Me.Name, npcName = who.displayName ?? who.Name });
        Note = new CloudNote(who, words, CloudMood.Breeze, Math.Clamp(Game1.uiViewport.Width / 4, 220, 400), CloudNote.TimeFor(words));
        Speaker = who;
        _quiet = 9f;
    }

    // ------------------------------------------------------------------ flying
    /// <summary>The highest thing that there is before a plane.</summary>
    private float Over(Flyer me)
    {
        (float s, float c) = MathF.SinCos(me.Heading);
        float over = 0f;
        for (int k = 0; k < 4; k++)
            over = MathF.Max(over, _trip.Sky.TopAt(me.At.X + s * k * 8f, me.At.Y - c * k * 8f));
        return over;
    }

    private void Step(Rover rover, int which, float dt)
    {
        Flyer me = rover.Flyer, other = _trip.Plane;
        Vector3 off = me.At - other.At;
        float away = off.Length(), over = Over(me), pace = 0f;
        rover.For += dt;
        rover.Near = MathF.Max(0f, rover.Near - dt);
        Stick stick;
        if (rover.Mode == Mode.Joins)
        {
            stick = Beside(rover, other, over, out pace);
            if (!rover.Spoke && away < 24f && Note == null)
            {
                (rover.Spoke, rover.For) = (true, 0f);
                Say(rover, "air.join." + (1 + _dice.Next(3)));
            }
            bool isEnough = rover.For > LongestCompany || rover.Spoke && rover.For > Company;
            if (isEnough || _trip.IsLanding)
            {
                // they leave as they came, with a pirouette
                (rover.Mode, rover.For, rover.Next) = (Mode.Roams, 0f, (rover.Next + 1) % rover.Way.Count);
                stick = stick with { Twirl = me.At.Z > over + 7f };
                if (isEnough && rover.Spoke)
                    Say(rover, "air.part." + (1 + _dice.Next(3)));
            }
        }
        else
        {
            Vector2 goal = rover.Way[rover.Next];
            if (Vector2.Distance(goal, new Vector2(me.At.X, me.At.Y)) < 18f)
                rover.Next = (rover.Next + 1) % rover.Way.Count;
            stick = Autopilot.Steer(me, goal, over, rover.Cruise) with { Slow = false };
            if (rover.Mode == Mode.Waves)
            {
                stick = stick with { Turn = MathF.Sin(rover.For * 8f) };          // to one side, to the other, and again
                if (rover.For > 1.9f)
                    Decide(rover, off, away);
            }
        }
        if (away < 9f && rover.Near <= 0f && rover.Mode != Mode.Joins)
        {
            rover.Near = 8f;
            _trip.Tell(Tiding.Passed);
        }
        // nobody goes through anybody
        if (away < 5.5f)
            stick = stick with { Rise = off.Z >= 0f ? 0.9f : -0.6f };
        if (rover.Echo > 0f && (rover.Echo -= dt) <= 0f && me.At.Z > over + 5f)
            stick = stick with { Twirl = true, Turn = stick.Turn + _dice.Next(2) - 0.5f };
        me.Step(dt, stick, _trip.Sky.TopAt(me.At.X, me.At.Y), _trip.Clock + which * 2.3f);
        if (pace > 0f)
            me.Speed += (pace - me.Speed) * Flyer.Ease(dt, 2.6f);
        (rover.Wing.Pose, rover.Wing.Prop) = (me.Pose, me.Prop);
        if (!rover.Greeted && rover.Mode == Mode.Roams)
            Greet(rover, off, away);
    }

    /// <summary>Wing to wing with the other plane, a little ahead, where whoever drives it can see them.</summary>
    private static Stick Beside(Rover rover, Flyer lead, float over, out float pace)
    {
        Flyer me = rover.Flyer;
        var ahead = new Vector2(MathF.Sin(lead.Heading), -MathF.Cos(lead.Heading));
        var side = new Vector2(-ahead.Y, ahead.X);
        Vector2 off = new Vector2(lead.At.X - me.At.X, lead.At.Y - me.At.Y) + side * (7.5f * rover.Side) + ahead * 5f;
        float along = Vector2.Dot(off, ahead), across = Vector2.Dot(off, side);
        float heading = lead.Heading + Math.Clamp(across * 0.08f, -0.9f, 0.9f), high = MathF.Max(lead.At.Z + 0.7f, over + 2f);
        pace = Math.Clamp(lead.Speed + along * 0.5f, 5f, lead.Speed * 1.5f + 8f);
        return new Stick(Math.Clamp(MathHelper.WrapAngle(heading - me.Heading) * 1.9f, -1f, 1f), Math.Clamp((high - me.At.Z) * 0.16f, -0.6f, 0.85f));
    }

    /// <summary>After saying hello some go on with their day, and others would rather come along.</summary>
    private void Decide(Rover rover, Vector3 off, float away)
    {
        int hearts = _trip.Me.getFriendshipHeartLevelForNPC(rover.Who.Name);
        bool joins = !_trip.IsLanding && away < 80f && !_all.Exists(static each => each.Mode == Mode.Joins) && _dice.NextDouble() < 0.34 + hearts * 0.06;
        (rover.Mode, rover.For, rover.Spoke) = (joins ? Mode.Joins : Mode.Roams, 0f, false);
        // on the side where they already are
        if (joins)
            rover.Side = off.X * MathF.Cos(_trip.Plane.Heading) + off.Y * MathF.Sin(_trip.Plane.Heading) >= 0f ? 1f : -1f;
    }

    /// <summary>The farmer has turned around in the air: whoever saw it does the same.</summary>
    public void Twirled()
    {
        float wait = 0.6f;
        foreach (Rover rover in _all)
        {
            if (rover.Wing.Deep is <= 0f or > 60f || rover.Echo > 0f)
                continue;
            rover.Echo = wait;
            wait += 0.35f;
        }
    }

    // ------------------------------------------------------------------ saying hello
    private void Greet(Rover rover, Vector3 off, float away)
    {
        if (_quiet > 0f || away > Hello || _trip.IsLanding || _trip.Rally != null || rover.Wing.Deep <= 0f || Note != null)
            return;
        var ahead = new Vector2(MathF.Sin(_trip.Plane.Heading), -MathF.Cos(_trip.Plane.Heading));
        if (Vector2.Dot(new Vector2(off.X, off.Y), ahead) < away * 0.6f)
            return;                                         // a hello that nobody sees is wasted
        (rover.Greeted, rover.Mode, rover.For, _quiet) = (true, Mode.Waves, 0f, 12f);
        Say(rover, Hail(rover.Who));
        _trip.Meet(rover.Wing.Name, _trip.Me.modData.TryAdd(MetKey, "1"));
    }

    /// <summary>What each one shouts from their plane: something of their own or, at least, something that goes with how they are.</summary>
    private string Hail(NPC who)
    {
        string own = "air.hail.who." + who.Name;
        if (I18n.Has(own) && _dice.NextDouble() < 0.62)
            return own;
        string way = _trip.Me.getFriendshipHeartLevelForNPC(who.Name) >= 6 ? "friend" : who.Manners == NPC.rude ? "rude" : who.SocialAnxiety == NPC.shy ? "shy" : who.Optimism == NPC.negative ? "calm" : "loud";
        return $"air.hail.{way}.{1 + _dice.Next(3)}";
    }

    private void Say(Rover rover, string key)
    {
        float quiet = _quiet;
        Shouts(rover.Who, key);
        _quiet = quiet;
    }
}
