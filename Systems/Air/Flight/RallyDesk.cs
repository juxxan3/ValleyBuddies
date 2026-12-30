using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// Whoever looks after the races of a flight: who comes to them, the challenges to a plane that is near, of a neighbor or of another
/// player, the music, the prizes and what everybody has to say about it.
/// </summary>
internal sealed class RallyDesk
{
    /// <summary>What two players who race tell each other.</summary>
    public sealed class Call
    {
        /// <summary>One of these: ask, yes, no, ready, step, bye.</summary>
        public string What { get; set; } = string.Empty;
        public List<RingCourse.Mark>? Way { get; set; }
        public int Next { get; set; }
        public float Gone { get; set; }
        public float? Done { get; set; }
    }

    private const string Kind = "AirDare";

    /// <summary>How long somebody has to answer, how often two players tell each other how far they are, and how near another player has to be to challenge them.</summary>
    private const float Patience = 16f, Every = 0.2f, Shout = 90f;

    /// <summary>How many lines a neighbor has for each moment of a challenge.</summary>
    private const int Lines = 3;

    /// <summary>What a ring race gives, against one with karts: a plane is not so cheap.</summary>
    private const int Worth = 2, Fondness = 20;

    /// <summary>How high the note of each ring is, when they are crossed one after the other.</summary>
    private static readonly int[] Notes = { 0, 3, 5, 7, 10, 12, 15, 17, 19, 22, 24 };

    private readonly Trip _trip;
    private readonly Chatter _chatter;
    private readonly Hum _hum;
    private readonly RaceTune _tune = new();
    private readonly Random _dice = new();
    private bool _on, _isReadyTold;
    private float _looked, _told, _shown;

    /// <summary>To whom one could shout a challenge now, and to where it would be.</summary>
    private NPC? _neighbor;
    private long _friend;
    private string _place = string.Empty, _name = string.Empty;

    /// <summary>What has been asked to another player, or what another player asks, and how long it still waits.</summary>
    private (long Who, RingCourse Course, float Left)? _asked, _asks;

    public RallyDesk(Trip trip, Chatter chatter, Hum hum) => (_trip, _chatter, _hum) = (trip, chatter, hum);

    internal static void Initialize() => TogetherPost.On<Call>(Kind, static (from, call) => FlightHost.Desk?.Read(from, call));

    /// <summary>There is a race, from the way to the line until the board of the end.</summary>
    public bool IsOn => _trip.Rally != null;

    public Rally? Rally => _trip.Rally;

    // ------------------------------------------------------------------ beginning
    /// <summary>A race through the rings, with some neighbors or against the clock.</summary>
    public void Start(RingCourse course, int level)
    {
        if (IsOn)
            return;
        List<Pilot> others = level == Rally.Solo ? new List<Pilot>() : Rally.Invite(RaceHost.Neighborhood(_trip.Me, _trip.Mate).Where(who => !_trip.Neighbors.IsUp(who)).Take(4), level);
        Begin(new Rally(_trip, course, others.Count == 0 ? Rally.Solo : level, others));
        _chatter.Say("race", 0, now: true, mood: CloudMood.Sunny);
    }

    private void Begin(Rally rally)
    {
        _trip.Race(rally);
        (_on, _isReadyTold, _asked, _asks, _neighbor, _friend) = (true, false, null, null, null, 0);
        SeasonGame.Say("bigSelect");
    }

    /// <summary>Somebody who flies near is called to a race to the next island.</summary>
    private void Dare()
    {
        if (RingCourse.Ahead(_trip.Sky, _trip.Plane) is not var (course, to))
            return;
        if (_neighbor is { } who)
        {
            // the ones who like the farmer let them win now and then, and the ones who do not, never
            int level = _trip.Me.getFriendshipHeartLevelForNPC(who.Name) switch { < 4 => 2, < 8 => 1, _ => _dice.Next(3) };
            if (_trip.Neighbors.Call(who, level) is not { } pilot)
                return;
            Begin(new Rally(_trip, course, level, new List<Pilot> { pilot }, to.Plot.Name));
            _trip.Neighbors.Shouts(who, "air.dare.yes." + (1 + _dice.Next(Lines)));
            return;
        }
        if (_friend == 0)
            return;
        _asked = (_friend, course, Patience);
        Send(_friend, new Call { What = "ask", Way = course.Told(_trip.Sky) });
        SeasonGame.Say("bigSelect");
    }

    private void Meet(long who, RingCourse course, bool isRight)
    {
        var other = new Pilot { Name = Game1.GetPlayer(who)?.displayName ?? string.Empty, Friend = who };
        Vector3 end = course.Rings[^1].At;
        Begin(new Rally(_trip, course, 1, new List<Pilot> { other }, _trip.Sky.Nearest(end.X, end.Y, out _)?.Plot.Name, who, isRight));
    }

    /// <summary>The same once more, with the same ones: around the rings, or to another island.</summary>
    private void Again()
    {
        Rally old = Rally!;
        if (old.Friend != 0)
        {
            long friend = old.Friend;
            End();
            _friend = friend;
            Dare();
            return;
        }
        List<Pilot> others = old.All.Where(static each => each.Who != null).ToList();
        foreach (Pilot pilot in others)
            (pilot.Next, pilot.Gone, pilot.Done, pilot.WasUp) = (0, 0f, null, true);
        RingCourse course = old.Course;
        string? to = null;
        if (!course.IsLoop)
        {
            if (RingCourse.Ahead(_trip.Sky, _trip.Plane) is not var (next, place))
            {
                End();
                return;
            }
            (course, to) = (next, place.Plot.Name);
        }
        Begin(new Rally(_trip, course, old.Level, others, to));
    }

    // ------------------------------------------------------------------ time
    /// <param name="flies">The plane is in the air, and nobody is in a hurry to come down.</param>
    /// <param name="level">How much of the music is heard.</param>
    public void Step(float dt, bool flies, float level)
    {
        _tune.Step(dt, level);
        if (_on && !IsOn)
            Quiet();                    // it has been cut from somewhere else: they land, or it is very late
        if (Rally is { } rally)
        {
            if (rally.Friend != 0)
                Tell(rally, dt);
            if (rally.IsOver)
                End();
            _shown = 0f;
            return;
        }
        if (_asked is var (asked, course, left))
            _asked = left > dt ? (asked, course, left - dt) : null;
        if (_asks is var (asks, way, wait))
            _asks = wait > dt && flies ? (asks, way, wait - dt) : null;
        if ((_looked -= dt) <= 0f)
        {
            _looked = 0.4f;
            Look(flies);
        }
        bool isAny = _asks != null || _neighbor != null || _friend != 0;
        _shown = Math.Clamp(_shown + (isAny ? dt : -dt) * 4f, 0f, 1f);
    }

    /// <summary>Who is near, and whether there is somewhere to go.</summary>
    private void Look(bool flies)
    {
        (_neighbor, _friend) = (null, 0);
        if (!flies || _trip.IsDriven)
            return;
        (long Id, string Name)? friend = _trip.Friends.Near(_trip.Plane.At, Shout);
        NPC? neighbor = friend == null ? _trip.Neighbors.Near() : null;
        if (friend == null && neighbor == null || RingCourse.Ahead(_trip.Sky, _trip.Plane) is not var (_, to))
            return;
        (_neighbor, _friend) = (neighbor, friend?.Id ?? 0);
        (_place, _name) = (Cockpit.NameOf(to.Plot.Name), friend?.Name ?? neighbor!.displayName ?? neighbor.Name);
    }

    /// <summary>What the other player has to know: that this plane is on the line, and then how far it is.</summary>
    private void Tell(Rally rally, float dt)
    {
        if (!_isReadyTold && rally.IsInPlace)
        {
            _isReadyTold = true;
            Send(rally.Friend, new Call { What = "ready" });
        }
        if (rally.Now < Rally.Stage.Run || (_told -= dt) > 0f)
            return;
        _told = Every;
        Send(rally.Friend, new Call { What = "step", Next = rally.Me.Next, Gone = rally.Me.Gone, Done = rally.Me.Done });
    }

    private static void Send(long to, Call call) => TogetherPost.Send(Kind, call, to);

    private void Read(long from, Call call)
    {
        Rally? rally = Rally is { } now && now.Friend == from ? now : null;
        switch (call.What)
        {
            case "ask":
                if (Rally is { Now: Rally.Stage.Over })
                    End();                  // whoever wants another one does not have to wait until the board goes
                if (IsOn || !FlightHost.IsFree || RingCourse.Heard(_trip.Sky, call.Way) is not { } course)
                {
                    Send(from, new Call { What = "no" });
                    break;
                }
                _asks = (from, course, Patience - 2f);
                Vector3 end = course.Rings[^1].At;
                (_name, _place) = (Game1.GetPlayer(from)?.displayName ?? string.Empty, _trip.Sky.Nearest(end.X, end.Y, out _) is { } to ? Cockpit.NameOf(to.Plot.Name) : string.Empty);
                SeasonGame.Say("jingleBell", 1500, 0.7f);
                break;
            case "yes" when _asked is var (asked, way, _) && asked == from && !IsOn && FlightHost.IsFree:
                Meet(from, way, isRight: false);
                break;
            case "yes":
                Send(from, new Call { What = "bye" });          // it came too late
                break;
            case "no" when _asked?.Who == from:
                _asked = null;
                SeasonGame.Say("cancel");
                break;
            case "ready" when rally != null:
                rally.FriendIsReady = true;
                break;
            case "step" when rally?.All.Find(each => each.Friend == from) is { } pilot:
                (pilot.Next, pilot.Gone, pilot.Done) = (call.Next, call.Gone, call.Done);
                break;
            case "bye" when rally != null:
                rally.FriendHasLeft = true;
                break;
        }
    }

    // ------------------------------------------------------------------ what happens
    public void Hear(Tiding tiding)
    {
        if (Rally is not { } rally)
            return;
        switch (tiding)
        {
            case Tiding.Counts:
                _hum.Hush();
                _tune.Play(RaceTune.SongCue);
                break;
            case Tiding.Count:
                SkyTune.Sing(0);
                break;
            case Tiding.Starts:
                SkyTune.Sing(5);
                break;
            case Tiding.GoodStart:
                Hum.Once(Hum.GustCue, 1f, 1400, "breathout");
                break;
            case Tiding.CrossedRing or Tiding.GoldRing:
                SkyTune.Sing(Notes[Math.Min(rally.Row - 1, Notes.Length - 1)], 0.8f);
                Hum.Once(Hum.GustCue, 0.6f, tiding == Tiding.GoldRing ? 1500 : 1300, "breathout");
                if (tiding == Tiding.GoldRing)
                    SeasonGame.Say("yoba", 1500, 0.35f);
                if (rally.Row == 6)
                    _chatter.Say("rings", 26000, mood: CloudMood.Shiny);
                break;
            case Tiding.MissedRing:
                Hum.Once("dwop", 0.8f, 700);
                _chatter.Say("ring_miss", 16000, face: CloudIcons.Sad);
                break;
            case Tiding.LastPart:
                _tune.Play(RaceTune.LastCue, 3f);
                break;
            case Tiding.Arrived:
                Arrive(rally);
                break;
        }
    }

    private void Arrive(Rally rally)
    {
        _tune.Play(RaceTune.HomeCue, 3f);
        int place = rally.PlaceOf(rally.Me);
        bool isWon = place == 1;
        if (!TogetherOptions.Current.FlightMusic)
            SeasonGame.Say(isWon ? "reward" : "yoba", 1200, 0.8f);
        if (rally.All.Count > 1)
            _chatter.Say(isWon ? "race_won" : "race_lost", 0, now: true, mood: CloudMood.Sunny);
        if (Rally.DrivesItself || rally.All.Count < 2)
            return;
        if (rally.Course.IsLoop)
        {
            rally.Gold = RaceHost.Award(_trip.Me, place, Worth);
            return;
        }
        if (rally.All.Find(static each => each.Who != null)?.Who is not { } rival)
            return;
        bool isFirst = Rally.KeepDuel(_trip.Me, rival.Name, isWon);
        if (isFirst && _trip.Me.friendshipData.ContainsKey(rival.Name))
            _trip.Me.changeFriendship(Fondness, rival);
        _trip.Neighbors.Shouts(rival, (isWon ? "air.dare.lost." : "air.dare.won.") + (1 + _dice.Next(Lines)));
        _chatter.Listen(5200);
    }

    // ------------------------------------------------------------------ ending
    /// <summary>The board goes away and the flight goes on.</summary>
    public void End()
    {
        if (Rally is { Friend: not 0 } rally)
            Send(rally.Friend, new Call { What = "bye" });
        _trip.EndRace();
        Quiet();
    }

    private void Quiet()
    {
        _on = false;
        _tune.Stop();
        _hum.Sing();
    }

    /// <summary>The flight is over.</summary>
    public void Stop()
    {
        if (Rally is { Friend: not 0 } rally)
            Send(rally.Friend, new Call { What = "bye" });
        _tune.Stop();
        Rally.DrivesItself = false;
    }

    // ------------------------------------------------------------------ the buttons
    /// <summary>Whether it was for a race.</summary>
    public bool Press(SButton button, bool isMenu)
    {
        bool isDare = button is SButton.R or SButton.LeftStick;
        if (Rally is { } rally)
        {
            if (isMenu)
            {
                if (rally.Now == Rally.Stage.Over)
                    End();
                else
                    Game1.activeClickableMenu = new ConfirmationDialog(I18n.Get("air.race.leave"), _ =>
                    {
                        Game1.exitActiveMenu();
                        if (IsOn)
                            End();
                    });
                return true;
            }
            if (isDare && rally.Now == Rally.Stage.Over && rally.Since > 1f && !rally.FriendHasLeft)
                Again();
            return isDare || button.IsActionButton();
        }
        if (!isDare || isMenu)
            return false;
        if (_asks is var (who, course, _))
        {
            Send(who, new Call { What = "yes" });
            Meet(who, course, isRight: true);
        }
        else if (_asked == null && (_neighbor != null || _friend != 0))
        {
            Dare();
        }
        return true;
    }

    // ------------------------------------------------------------------ drawing
    private Rectangle _words;

    /// <summary>Whether a finger here answers: on the words of a dare, or anywhere once the race is over.</summary>
    public bool IsAnswer(Point finger) => Rally is { } rally
        ? rally.Now == Rally.Stage.Over && rally.Since > 1f && !rally.FriendHasLeft
        : _shown > 0.5f && _asked == null && _words.Contains(finger);

    // on a phone there is no key for it: the words are what is touched
    private static string? KeyOf => PhoneScreen.IsPhone ? null : Game1.options.gamepadControls ? "L3" : "R";

    /// <param name="signs">How much of the signs there is.</param>
    public void Draw(SpriteBatch b, Cockpit cockpit, FlightView view, CloudMood clouds, float signs, double now)
    {
        if (Rally is { } rally)
        {
            RallyBoard.Draw(b, _trip, rally, view, clouds, signs, KeyOf ?? string.Empty, now);
            return;
        }
        if (signs <= 0f)
            return;
        const float high = 0.66f;               // over the words of whoever calls from another plane
        if (_asked is var (asked, _, _))
            cockpit.Ask(b, null, I18n.Get("air.dare.waits", new { name = Game1.GetPlayer(asked)?.displayName ?? string.Empty }), signs, high, now);
        else if (_shown > 0f)
            _words = cockpit.Ask(b, KeyOf, I18n.Get(_asks != null ? "air.dare.asked" : "air.dare.ask", new { name = _name, place = _place }), signs * _shown, high, now);
    }
}
