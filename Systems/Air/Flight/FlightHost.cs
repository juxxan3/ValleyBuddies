using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// A flight from the first cloud of the curtain to the boards of another strip. While it lasts the farmer waits where they were,
/// the clock goes on as if they were walking, and nothing of the map can touch them.
/// </summary>
internal static class FlightHost
{
    private enum Stage { Closing, Loading, Lift, Air, Land, Shutting, Moving }

    private const double ClosingMs = 460, TitleMs = 1700, TitleLeavesMs = 220, OpeningMs = 640, LongestWaitMs = 25000, LongestMoveMs = 9000, LongestStepMs = 600;

    /// <summary>When the song starts to close while a plane lands: its last chord falls just as the wheels touch the ground.</summary>
    private const double GoodbyeMs = 2380;

    /// <summary>From this hour whoever goes along takes the plane down, and at this other one the cloud does it at once.</summary>
    private const int Late = 2530, TooLate = 2550;

    /// <summary>From how far the name of another plane is read: the one of a neighbor, and the one of somebody who plays on this farm.</summary>
    private const float NameOfNeighbor = 58f, NameOfFriend = 160f;

    private const string CountKey = "juxxan.valleybuddies/Flights";

    /// <summary>How many times a farmer has flown with each neighbor: a name and a number, and then the next one.</summary>
    private const string TogetherKey = "juxxan.valleybuddies/FlownWith";

    /// <summary>The mark of whoever is in the air: with it, the computers of the other players know it too.</summary>
    internal const string AwayKey = "juxxan.valleybuddies/Flying";

    /// <summary>A flight on this screen.</summary>
    private sealed class Seat
    {
        public Farmer Me = null!;
        public NPC? Mate;
        public Strip From = null!;
        public Strip? Course;
        public string? Goal;
        public Plane Plane = null!;
        public Paint Paint;
        public GameLocation Where = null!;
        public Trip? Trip;
        public readonly FlightView View = new();
        public readonly Helm Helm = new();
        public readonly Cockpit Cockpit = new();
        public readonly Shutter Shutter = new();
        public Chatter Chatter = null!;
        public Hum Hum = null!;
        public Stage Stage;
        public double Since, ReadyAt = -1, ThereAt = -1, Told, Relayed;
        public float Closed, Signs, Looks, Hints, Frame;
        public bool Failed, IsLate, Strolls, IsHidden, IsPortrayed;
        public Strip? Near;
        public Haven? Under;
        public CloudMood Clouds;

        /// <summary>Whoever looks after the races, and the one that was chosen before taking off.</summary>
        public RallyDesk? Desk;
        public (RingCourse Course, int Level)? Rings;
    }

    /// <summary>The curtain that opens over the map when the flight is over.</summary>
    private sealed class Veil
    {
        public CloudMood Clouds;
        public float From = 1f;
        public double Since;
    }

    private static readonly PerScreen<Seat?> On = new();
    private static readonly PerScreen<Veil?> Parting = new();
    private static readonly PerScreen<bool> HudHidden = new();
    private static readonly PerScreen<List<HUDMessage>> Waiting = new(() => new List<HUDMessage>());
    private static readonly PerScreen<HashSet<string>> Shared = new(() => new HashSet<string>(StringComparer.Ordinal));

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool Enabled => TogetherOptions.Current.Flights;

    /// <summary>Whether somebody flies, races or drives on this screen.</summary>
    internal static bool IsOn => On.Value != null || RaceHost.IsOn || DriveHost.IsOn;

    /// <summary>Whether what is seen is the sky or a race, and nothing that lives on the map has to be drawn over it.</summary>
    internal static bool HidesMap => On.Value is { Stage: >= Stage.Loading and not Stage.Moving } || RaceHost.HidesMap || DriveHost.HidesMap;

    /// <summary>The flight of this screen, once it is in the air.</summary>
    internal static Trip? Current => On.Value is { Stage: Stage.Air } seat ? seat.Trip : null;

    /// <summary>The window through which it is seen: the chart borrows it.</summary>
    internal static FlightView? Window => On.Value?.View;

    /// <summary>Whether a farmer, of this computer or of another, is in the air: their plane is not waiting anywhere.</summary>
    internal static bool IsFlying(Farmer who) => who.modData.ContainsKey(AwayKey);

    // ------------------------------------------------------------------ starting
    /// <summary>Whoever would go along: the nearest of the companions that are with the farmer.</summary>
    internal static NPC? MateOf(Farmer me)
    {
        NPC? best = null;
        float least = float.MaxValue;
        foreach (NPC who in KeepsakesModule.MyCompanionsHere(me, 24f))
        {
            float away = Vector2.Distance(who.Tile, me.Tile);
            if (away < least)
                (best, least) = (who, away);
        }
        return best;
    }

    /// <summary>The curtain begins to close, if there is nothing in the way.</summary>
    /// <param name="course">Where whoever goes along will take the plane; nothing when it is the farmer who flies.</param>
    /// <param name="goal">Where the farmer wants to go, to have it before all the others in the ribbon.</param>
    /// <param name="isClosed">The curtain is already closed.</param>
    /// <param name="strolls">There is nowhere to go: whoever goes along chooses what to see, and they come back.</param>
    /// <param name="rings">The race that begins as soon as they are up, and how fast the neighbors are in it.</param>
    internal static bool Start(Strip from, Plane plane, Paint paint, Strip? course = null, string? goal = null, bool isClosed = false, bool strolls = false, (RingCourse Course, int Level)? rings = null)
    {
        Farmer me = Game1.player;
        if (IsOn || !Enabled || GameHost.IsPlaying || DuoModule.IsBusy || PhotoStudio.Busy || Game1.eventUp || Game1.CurrentEvent != null || Game1.activeClickableMenu != null || Game1.locationRequest != null || Game1.newDay || me.currentLocation == null)
            return false;
        if (me.isRidingHorse() || me.IsSitting() || me.UsingTool || me.isEating || me.swimming.Value || me.health <= 0)
            return false;
        NPC? mate = MateOf(me);
        var seat = new Seat
        {
            Me = me, Mate = mate, From = from, Course = course, Goal = course?.Place ?? goal, Strolls = strolls, Plane = plane, Paint = paint, Where = me.currentLocation, Chatter = new Chatter(me, mate), Hum = new Hum(plane.Voice),
            Clouds = SkyDisc.CloudsOf(SkyDisc.Over(Atlas.Today(from.Place) ?? me.currentLocation)), Hints = FlightsOf(me) < 3 && course == null && !strolls ? 15f : 0f,
            Since = isClosed ? ClosingMs : 0, Closed = isClosed ? 1f : 0f, Rings = rings
        };
        On.Value = seat;
        Parting.Value = null;
        me.Halt();
        if (mate != null)
        {
            Puppet.Stay(mate, mate.FacingDirection);
            mate.clearTextAboveHead();
            CloudThought.Let(mate.Name);
        }
        HideHud();
        if (!isClosed)
            SeasonGame.Say("breathin", 1400, 0.8f);
        return true;
    }

    /// <summary>The curtain that somebody else has closed opens over the map.</summary>
    internal static void Unveil(CloudMood clouds)
    {
        Parting.Value = new Veil { Clouds = clouds };
        SeasonGame.Say("breathout", 1400, 0.8f);
    }

    /// <summary>How many flights a farmer has made.</summary>
    internal static int FlightsOf(Farmer who) => who.modData.TryGetValue(CountKey, out string? text) && int.TryParse(text, out int many) ? many : 0;

    /// <summary>How many of them were with somebody.</summary>
    internal static int FlownWith(Farmer who, string mate)
    {
        foreach (string one in who.modData.GetValueOrDefault(TogetherKey, string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = one.LastIndexOf(':');
            if (at > 0 && string.Equals(one[..at], mate, StringComparison.Ordinal) && int.TryParse(one[(at + 1)..], out int many))
                return many;
        }
        return 0;
    }

    /// <summary>One flight more, and one more with whoever went along.</summary>
    private static void Count(Farmer me, NPC? mate)
    {
        me.modData[CountKey] = (FlightsOf(me) + 1).ToString(CultureInfo.InvariantCulture);
        if (mate == null)
            return;
        int many = FlownWith(me, mate.Name) + 1;
        IEnumerable<string> others = me.modData.GetValueOrDefault(TogetherKey, string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Where(one => !one.StartsWith(mate.Name + ":", StringComparison.Ordinal));
        me.modData[TogetherKey] = string.Join(",", others.Append(string.Create(CultureInfo.InvariantCulture, $"{mate.Name}:{many}")));
    }

    /// <summary>The curtain is closed: the sky is drawn behind it.</summary>
    private static void Set(Seat seat)
    {
        Archipelago sky = Archipelago.Now;
        sky.Wake(seat.Me);
        if (sky.Of(seat.From.Place) is not { } here)
        {
            seat.Failed = true;
            return;
        }
        seat.Trip = new Trip(seat.Me, seat.Mate, seat.From, seat.Plane, seat.Paint, sky, tiding => Hear(seat, tiding)) { Course = seat.Course, Goal = seat.Goal };
        if (seat.Strolls && Tour.Plan(sky, here, seat.Mate) is { } tour)
            (seat.Trip.Tour, seat.Trip.Goal) = (tour, tour.Next!.Plot.Name);
        seat.Desk = new RallyDesk(seat.Trip, seat.Chatter, seat.Hum);
        seat.Me.modData[AwayKey] = seat.From.Place;
        Go(seat, Stage.Loading);
        SkyTunes(0);
    }

    private static void SkyTunes(int note) => SkyTune.Sing(note);

    // ------------------------------------------------------------------ time
    internal static void NewDay()
    {
        Shared.Value.Clear();
        Game1.player.modData.Remove(AwayKey);           // of a flight that was cut off when a connection failed
    }

    internal static void Tick()
    {
        double ms = Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds, 0, 50);
        if (On.Value is not { } seat)
        {
            if (HudHidden.Value && !RaceHost.IsOn)
                ShowHud();
            if (Parting.Value is { } veil && (veil.Since += ms) >= OpeningMs)
                Parting.Value = null;
            return;
        }
        if (seat.Failed || IsBroken(seat))
        {
            bool isFault = seat.Failed;
            Stop(seat);
            if (isFault)
            {
                Parting.Value = new Veil { Clouds = seat.Clouds, From = Math.Clamp(seat.Closed, 0f, 1f) };
                Game1.addHUDMessage(new HUDMessage(I18n.Get("air.failed"), HUDMessage.error_type));
            }
            return;
        }
        if (seat.Stage != Stage.Moving && seat.Mate != null)
            Puppet.Keep(seat.Mate);
        // a menu waits for nobody, so the flight waits for it; and nobody flies in a window that is behind another one
        bool away = !Context.IsMultiplayer && DevicePieces.IsAway, waits = Game1.paused || Game1.activeClickableMenu != null || away;
        float dt = (float)(ms / 1000);
        Trip? trip = seat.Trip;
        bool isUp = seat.Stage is Stage.Lift or Stage.Air or Stage.Land, sounds = !waits && isUp;
        seat.Hum.Step(dt, trip == null ? 0f : seat.Stage == Stage.Air ? trip.Plane.Speed / seat.Plane.Pace : 0.62f, trip?.Plane.Pitch ?? 0f, !sounds ? 0f : seat.Stage == Stage.Land ? Math.Clamp(1.1f - (float)seat.Since / 5600f, 0.1f, 1f) : 1f);
        if (isUp)
            seat.Desk?.Step(dt, seat is { Stage: Stage.Air, IsLate: false }, waits ? 0.35f : 1f);
        if (seat.Stage != Stage.Moving)
            Freeze(seat.Me);
        if (trip != null && isUp)
        {
            // in the sky of the others there is a plane, and beside the strip there is nobody
            Relay.Tell(trip, waits, ref seat.Relayed);
            Game1.displayFarmer = false;
            seat.IsHidden = true;
        }
        if (waits && !IsWelcomed(seat))
            return;

        seat.Since += ms;
        seat.Chatter.Tick(Now);
        seat.Signs = Math.Clamp(seat.Signs + (seat.Stage == Stage.Air ? dt : -dt) * 2.4f, 0f, 1f);
        seat.Frame = dt;
        switch (seat.Stage)
        {
            case Stage.Closing:
                seat.Closed = (float)(seat.Since / ClosingMs);
                if (seat.Since >= ClosingMs)
                    Set(seat);
                return;
            case Stage.Loading:
                Load(seat, trip!);
                return;
            case Stage.Lift:
                seat.Closed = 1f - (float)(seat.Since / OpeningMs);
                Lift(seat, trip!, dt);
                break;
            case Stage.Air:
                Fly(seat, trip!, dt);
                break;
            case Stage.Land:
                if (seat.Since >= GoodbyeMs)
                    seat.Hum.SingGoodbye();
                if (trip!.Land((float)(seat.Since / 1000), dt))
                {
                    Go(seat, Stage.Shutting);
                    SeasonGame.Say("breathin", 1400, 0.8f);
                }
                break;
            case Stage.Shutting:
                seat.Closed = (float)(seat.Since / ClosingMs);
                if (seat.Since >= ClosingMs)
                {
                    Arrive(seat, trip!);
                    return;
                }
                break;
            case Stage.Moving:
                Move(seat);
                return;
        }
        if (On.Value != seat)
            return;
        var eye = new Vector2(trip!.Plane.At.X, trip.Plane.At.Y);
        trip.Sky.Tick(eye, 2.5);
        if (Now - seat.Told > 2400)
        {
            seat.Told = Now;
            trip.Sky.Look(eye);
        }
        seat.Shutter.Step(ms);
        if (seat.Shutter.IsDeveloped)
            seat.Chatter.Say("photo", 0, now: true, mood: CloudMood.Shiny, face: CloudIcons.Love);
        if (seat.View.Begin() is not { } scene)
            return;
        // now that nobody is painting, whoever wants a photo can take it
        if (seat.Shutter.IsDue && !seat.Shutter.Take(trip))
            seat.Chatter.Say("full", 20000, now: true, face: CloudIcons.Neutral);
        Portray(seat, trip);
        trip.Gather(scene, seat.View, seat.Chatter.IsTalking);
        seat.View.Paint();
    }

    /// <summary>Behind the curtain the place is read little by little, the farmer is portrayed and the sky is painted.</summary>
    private static void Load(Seat seat, Trip trip)
    {
        seat.Closed = 1f;
        Haven here = trip.Sky.Of(seat.From.Place)!;
        trip.Sky.Tick(here.Plot.Middle, 12);
        if (seat.Since is > 130 and < 150 or > 260 and < 280)
            SkyTunes(seat.Since < 200 ? 4 : 7);
        if (seat.ReadyAt < 0)
        {
            if (here.Failed || seat.Since > LongestWaitMs)
            {
                seat.Failed = true;
                return;
            }
            if (seat.Since < TitleMs || !trip.Sky.IsFresh(here) || !trip.Crew.Ready || !trip.Heavens.Ready)
                return;
            seat.ReadyAt = seat.Since;
            trip.Stand();
            trip.Gather(seat.View.Begin()!, seat.View, false);
            seat.View.PaintNow();
        }
        if (seat.Since - seat.ReadyAt < TitleLeavesMs)
            return;
        Go(seat, Stage.Lift);
        SeasonGame.Say("breathout", 1400, 0.8f);
        if (seat.Hum.IsCranked)
            Hum.Once(Hum.CrankCue, 0.9f, without: "crafting");
    }

    private static void Lift(Seat seat, Trip trip, float dt)
    {
        double before = seat.Since - dt * 1000;
        bool At(double moment) => before < moment && seat.Since >= moment;
        if (At(950))
            Hum.Once(Hum.LiftCue, 0.9f, without: "wind");
        if (At(2300))
        {
            // whoever goes up for the first time does not talk about the weather
            bool isFirst = seat.Mate is { } mate && FlownWith(seat.Me, mate.Name) == 0 && seat.Chatter.Say("first", 0, now: true, mood: CloudMood.Shiny, own: "first." + mate.Name);
            if (!isFirst)
                seat.Chatter.Say(trip.Tour != null ? "tour" : "lift", 0, now: true, mood: CloudMood.Sunny);
        }
        if (At(2600))
            seat.Hum.Sing();
        if (!trip.Lift((float)(seat.Since / 1000), dt))
            return;
        Go(seat, Stage.Air);
        if (seat.Rings is var (course, level))
            seat.Desk!.Start(course, level);
        seat.Rings = null;
    }

    private static void Fly(Seat seat, Trip trip, float dt)
    {
        seat.Hints = MathF.Max(0f, seat.Hints - dt);
        Stick stick = seat.Helm.Read(dt, !trip.IsDriven);
        if (trip.IsDriven && seat.Helm.Touched && !seat.IsLate)
        {
            // whoever touches the controls has them
            (trip.Course, trip.Tour, trip.Goal) = (null, null, trip.Tour != null ? null : trip.Goal);
            seat.Chatter.Say("yours", 4000, now: true);
        }
        seat.Looks = !trip.IsDriven || Game1.options.gamepadControls ? Game1.input.GetGamePadState().ThumbSticks.Right.X : Math.Clamp(Game1.getMouseX(ui_scale: true) / (float)Math.Max(1, Game1.uiViewport.Width) * 2f - 1f, -1f, 1f) * 0.8f;
        trip.Fly(dt, stick, seat.Looks);
        bool races = trip.Rally != null;
        seat.Near = races ? null : trip.Within();
        if (trip.Course is { } course && seat.Near is { } near && string.Equals(near.Place, course.Place, StringComparison.OrdinalIgnoreCase) && Strips.WhyClosed(course.Place) is null or "late")
        {
            Vector3 spot = trip.SpotOf(near);
            if (Vector2.Distance(new Vector2(spot.X, spot.Y), new Vector2(trip.Plane.At.X, trip.Plane.At.Y)) < 13f)
            {
                Descend(seat, trip, near);
                return;
            }
        }
        if (Game1.timeOfDay >= Late)
            Hasten(seat, trip);
        if (seat.Stage == Stage.Air && !races)
            Chat(seat, trip);
    }

    private static void Descend(Seat seat, Trip trip, Strip strip)
    {
        trip.Approach(strip);
        Go(seat, Stage.Land);
        Hum.Once(Hum.LiftCue, 0.6f, 1000, "wind");
    }

    /// <summary>It is very late: whoever goes along looks for the nearest strip, and if there is no time left the cloud takes them there.</summary>
    private static void Hasten(Seat seat, Trip trip)
    {
        Strip? nearest = null;
        float least = float.MaxValue;
        foreach (Haven haven in trip.Sky.All)
        {
            if (!haven.Known || haven.Shown == null || Strips.At(haven.Plot.Name) is not { IsReady: true } strip || Strips.WhyClosed(haven.Plot.Name) == "festival")
                continue;
            float away = haven.Plot.Away(trip.Plane.At.X, trip.Plane.At.Y);
            if (away < least)
                (nearest, least) = (strip, away);
        }
        nearest ??= seat.From;
        if (!seat.IsLate)
        {
            seat.IsLate = true;
            if (seat.Desk is { IsOn: true } desk)
                desk.End();
            (trip.Tour, trip.Course, trip.Goal) = (null, nearest, nearest.Place);
            seat.Chatter.Say("late", 0, now: true, mood: CloudMood.Night, face: CloudIcons.Sad);
        }
        if (Game1.timeOfDay < TooLate)
            return;
        trip.Approach(trip.Course ?? nearest);
        Go(seat, Stage.Shutting);
        SeasonGame.Say("breathin", 1400, 0.8f);
    }

    /// <summary>If this flight is going to be a star, its photo is taken where there is something to see, and nobody has to ask for it.</summary>
    private static void Portray(Seat seat, Trip trip)
    {
        if (seat.IsPortrayed || seat.Mate is not { } mate || seat.Stage != Stage.Air || trip.Clock < 11f || trip.Plane.Spin > 0f || trip.UnderFor < 1.2f || trip.Under is not { Known: true })
            return;
        seat.IsPortrayed = true;
        foreach (string kind in new[] { "flight", "fly" })
        {
            if (SkyMoments.Awaits(seat.Me, mate, kind))
                SkyMoments.Bring(mate, kind, trip.Photograph(SkyShot.Wide, SkyShot.Tall, 2.1f, out _));
        }
    }

    // ------------------------------------------------------------------ what they talk about
    private static void Hear(Seat seat, Tiding tiding)
    {
        if (tiding >= Tiding.Counts)
        {
            seat.Desk?.Hear(tiding);
            return;
        }
        bool isDriven = seat.Trip?.IsDriven == true;
        switch (tiding)
        {
            case Tiding.Bumped:
                Hum.Once(Hum.TouchCue, 0.8f, 1700, "dwop");
                seat.Chatter.Say("bump", 9000, now: true, face: CloudIcons.Sad);
                break;
            case Tiding.Twirled:
                Hum.Once(Hum.GustCue, 0.8f, 1500, "swordswipe");
                seat.Chatter.Say(isDriven ? "stunt" : "roll", 24000, mood: CloudMood.Sunny);
                break;
            case Tiding.Gust:
                Hum.Once(Hum.GustCue, 0.7f, 1200, "wind");
                if (!isDriven)
                    seat.Chatter.Say("fast", 30000, mood: CloudMood.Breeze);
                break;
            case Tiding.Skimmed:
                Hum.Once(Hum.GustCue, 0.4f, 900, "wand");
                seat.Chatter.Say("low", 32000);
                break;
            case Tiding.Leaves:
                SeasonGame.Say("leafrustle", 1200, 0.7f);
                seat.Chatter.Say("leaves", 40000);
                break;
            case Tiding.Touched:
                bool floats = seat.Trip?.Berth.Floats == true;
                Hum.Once(Hum.TouchCue, floats ? 0.6f : 1f, floats ? 1900 : 1200, floats ? "leafrustle" : "thudStep");
                seat.Chatter.Say(floats ? "moor" : "touch", 0, now: true, mood: CloudMood.Sunny);
                break;
            case Tiding.Crossed:
                SeasonGame.Say("jingleBell", 1500, 0.5f);
                seat.Chatter.Listen(seat.Trip?.Neighbors.Note != null ? 5200 : 1200);
                break;
            case Tiding.Passed:
                Hum.Once(Hum.GustCue, 0.55f, 1350, "wind");
                break;
            case Tiding.Birds:
                seat.Chatter.Say("birds", 40000, mood: CloudMood.Breeze);
                break;
            case Tiding.Pose when PhotoStudio.HasRoom && seat.Shutter.Ask(counts: true):
                seat.Chatter.Say("pose", 0, now: true, mood: CloudMood.Shiny);
                break;
            case Tiding.Home:
                seat.Chatter.Say("back", 0, now: true);
                break;
        }
    }

    private static void Chat(Seat seat, Trip trip)
    {
        Chatter chatter = seat.Chatter;
        if (!ReferenceEquals(trip.Under, seat.Under) && trip.UnderFor > 0.9f)
        {
            seat.Under = trip.Under;
            if (trip.Under is { } under)
            {
                string place = under.Plot.Name;
                if (trip.Clock > 9f || place != seat.From.Place)
                    chatter.Say(!under.Known ? "veiled" : place == "Farm" ? "home" : "over", 14000, place: Cockpit.NameOf(place), own: under.Known ? "at." + place : null);
            }
            else
            {
                chatter.Say("sea", 60000);
            }
        }
        // whoever has said hello cannot hear them any more
        if (trip.Met is { } friend && trip.MetFor > 2.6f)
        {
            if (trip.MetFor > 13f || chatter.Say(trip.IsFirstMet ? "trend" : "pass", 0, who: friend, mood: CloudMood.Sunny))
                trip.Forgets();
            return;
        }
        if (chatter.Silence < 9000)
            return;
        if (seat.Near != null && !trip.IsDriven && chatter.Say("near", 40000, place: Cockpit.NameOf(seat.Near.Place)))
            return;
        if (trip.Folk.Seen is { } seen && chatter.Say("see", 45000, who: seen.displayName ?? seen.Name))
            return;
        if (trip.Plane.At.Z > 46f && chatter.Say("high", 90000))
            return;
        // with rain or snow nobody talks about the stars, however late it is
        bool spoke = trip.Heavens.Mood switch
        {
            SkyMood.Night => chatter.Say("night", 120000, mood: CloudMood.Night),
            SkyMood.Murk when trip.Heavens.Air == AirKind.Snow => chatter.Say("snow", 120000, mood: CloudMood.Snow),
            SkyMood.Murk => chatter.Say("rain", 120000, mood: CloudMood.Rain),
            SkyMood.Rain or SkyMood.Storm => chatter.Say("rain", 120000, mood: CloudMood.Rain),
            SkyMood.Snow => chatter.Say("snow", 120000, mood: CloudMood.Snow),
            _ => false
        };
        if (!spoke && chatter.Silence > 17000)
            chatter.Say("idle", 20000, own: seat.Mate == null ? null : "idle." + seat.Mate.Name);
    }

    // ------------------------------------------------------------------ what is asked from the chart
    /// <summary>Whoever goes along takes the controls and goes there; with no course, the farmer has them.</summary>
    /// <param name="goal">Where they are going, whoever flies.</param>
    /// <param name="strolls">Whoever goes along chooses what to see.</param>
    internal static void Command(Strip? course, string? goal, bool strolls = false)
    {
        if (On.Value is not { Stage: Stage.Air, Trip: { } trip } seat || seat.IsLate)
            return;
        bool was = trip.IsDriven;
        Tour? tour = strolls && trip.Sky.Of(seat.From.Place) is { } home ? Tour.Plan(trip.Sky, home, trip.Mate) : null;
        (trip.Tour, trip.Course, trip.Goal) = (tour, course, tour?.Next?.Plot.Name ?? goal);
        if (tour != null)
            seat.Chatter.Say("tour", 0, now: true, mood: CloudMood.Sunny);
        else if (course != null)
            seat.Chatter.Say("mine", 0, now: true, place: Cockpit.NameOf(course.Place));
        else if (was)
            seat.Chatter.Say("yours", 0, now: true);
    }

    /// <summary>Whoever looks after the races of this screen, while somebody flies.</summary>
    internal static RallyDesk? Desk => On.Value?.Desk;

    /// <summary>Whether a race could begin now.</summary>
    internal static bool IsFree => On.Value is { Stage: Stage.Air, IsLate: false, Trip.Rally: null };

    /// <summary>A race through the rings, in the middle of a flight.</summary>
    internal static void Race(RingCourse course, int level)
    {
        if (IsFree)
            Desk?.Start(course, level);
    }

    /// <summary>The same by its name, for whoever asks for it with a command.</summary>
    internal static bool Race(string kind, int level)
    {
        if (!IsFree || Current is not { } trip || HomeOf(trip) is not { } home || RingCourse.Plan(trip.Sky, home).Find(each => each.Kind == kind) is not { } course)
            return false;
        Desk?.Start(course, Math.Clamp(level, Rally.Solo, 2));
        return true;
    }

    /// <summary>The place from which the races of whoever is in the air begin: the nearest one that they know.</summary>
    internal static Haven? HomeOf(Trip trip)
    {
        Haven? best = null;
        float least = 420f;
        foreach (Haven each in trip.Sky.All)
        {
            if (each.Known && !each.Failed && each.Plot.Away(trip.Plane.At.X, trip.Plane.At.Y) is var away && away < least)
                (best, least) = (each, away);
        }
        return best;
    }

    // ------------------------------------------------------------------ arriving
    /// <summary>Behind the closed curtain the farmer goes to where the plane is.</summary>
    private static void Arrive(Seat seat, Trip trip)
    {
        seat.Closed = 1f;
        Strip goal = trip.To ?? seat.From;
        Farmer me = seat.Me;
        Berths.Leave(me, goal, trip.To != null ? trip.Berth : Berths.In(goal, me));
        Count(me, seat.Mate);
        Remember(seat, goal);
        seat.View.Dispose();
        seat.Hum.Stop();
        GameLocation? place = Atlas.Today(goal.Place);
        Point steps = StepOf(me, goal, place);
        if (place == null || ReferenceEquals(place, Game1.currentLocation))
        {
            if (place != null)
            {
                me.Position = steps.ToVector2() * 64f;
                me.faceDirection(2);
                if (seat.Mate != null)
                    Puppet.Put(seat.Mate, me.Position + new Vector2(96f, 48f), 2);
            }
            Part(seat);
            return;
        }
        Go(seat, Stage.Moving);
        seat.Where = place;
        if (seat.Mate != null)
            Puppet.Let(seat.Mate);
        Release(me);
        Game1.warpFarmer(place.NameOrUniqueName, steps.X, steps.Y, 2);
        Game1.fadeToBlackAlpha = 1.1f;                  // the curtain is already closed: nobody has to wait for the night of the game
    }

    /// <summary>Where one gets off: before the plane, or beside it if another player is already standing there.</summary>
    private static Point StepOf(Farmer me, Strip goal, GameLocation? place)
    {
        bool IsTaken(Point tile) => Game1.getOnlineFarmers().Any(each => !ReferenceEquals(each, me) && !each.hidden.Value && each.TilePoint == tile
            && each.currentLocation?.NameOrUniqueName == goal.Place);
        Point first = goal.Steps;
        if (place == null || !IsTaken(first))
            return first;
        bool isLeftOpen = true, isRightOpen = true;
        for (int k = 1; k <= 3; k++)
        {
            Point left = first - new Point(k, 0), right = first + new Point(k, 0);
            if ((isLeftOpen &= Scout.CanStand(place, left)) && !IsTaken(left))
                return left;
            if ((isRightOpen &= Scout.CanStand(place, right)) && !IsTaken(right))
                return right;
        }
        return first;
    }

    private static void Move(Seat seat)
    {
        seat.Closed = 1f;
        bool isWelcomed = IsWelcomed(seat), isThere = isWelcomed || Game1.locationRequest == null && ReferenceEquals(Game1.currentLocation, seat.Where);
        if (!isThere && seat.Since < LongestMoveMs)
            return;
        if (Game1.fadeToBlack && Game1.fadeToBlackAlpha > 0f)
            Game1.fadeToBlackAlpha = -0.2f;
        if (isThere && seat.ThereAt < 0)
            seat.ThereAt = seat.Since;
        // whoever went along gets off at the same time, so the curtain waits for them a moment
        if (isThere && !isWelcomed && seat.Mate is { } mate && !ReferenceEquals(mate.currentLocation, seat.Where) && seat.Since - seat.ThereAt < LongestStepMs)
        {
            seat.Me.freezePause = 100;
            return;
        }
        Part(seat);
    }

    /// <summary>Where one arrives a scene may be waiting, as for whoever walks in: then the curtain opens at once, and lets it be told.</summary>
    private static bool IsWelcomed(Seat seat) => seat.Stage == Stage.Moving && Game1.eventUp;

    /// <summary>The curtain opens again, and what is seen is the map.</summary>
    private static void Part(Seat seat)
    {
        Stop(seat);
        Parting.Value = new Veil { Clouds = SkyDisc.CloudsOf(SkyDisc.Over(Game1.currentLocation)) };
        SeasonGame.Say("breathout", 1400, 0.8f);
        if (seat.Mate is { } mate && !Game1.eventUp)
            Alight(seat.Me, mate);
    }

    /// <summary>Whoever went along is on the ground again: what they have lived may be a star, and they have something to say.</summary>
    private static void Alight(Farmer me, NPC mate)
    {
        bool isWish = SkyMoments.Awaits(me, mate, "fly");
        SkyMoments.Tell(me, mate.Name, "flight");
        if (isWish)
            SkyMoments.Tell(me, mate.Name, "fly");          // for this one they give the thanks by themselves
        string line = "air.mate.down." + (1 + Game1.random.Next(Chatter.Downs));
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || !ReferenceEquals(mate.currentLocation, Game1.currentLocation))
                return;
            if (Context.IsMainPlayer)
                mate.jumpWithoutSound(5f);
            mate.doEmote(isWish ? 20 : 32);
            if (!isWish && ValleyBuddies.Utilities.Moment.IsFree && !CloudSpeech.IsTalking(mate))
                ModEntry.ConversationBridge.ShowCompanionBubble(mate, I18n.Get(line, new { playerName = me.Name }), 4600);
        }, 1100);
    }

    private static void Remember(Seat seat, Strip goal)
    {
        if (seat.Mate is not { } mate || !Shared.Value.Add(mate.Name))
            return;
        if (seat.Me.friendshipData.ContainsKey(mate.Name))
            seat.Me.changeFriendship(30, mate);
        NpcActionExecutor.Instance.RecordMemory(mate.Name, $"We flew over the valley together in a plane that looks like a {seat.Plane.Id}, from {seat.From.Place} to {goal.Place}, with a sea of clouds under us.");
    }

    // ------------------------------------------------------------------ leaving
    private static void Go(Seat seat, Stage stage)
    {
        seat.Stage = stage;
        seat.Since = 0;
    }

    /// <summary>The farmer stays, but the world goes on around them, and nothing in it can hurt somebody who is in the clouds.</summary>
    internal static void Freeze(Farmer me)
    {
        me.freezePause = 120;
        me.forceTimePass = true;
        me.temporarilyInvincible = true;
        me.temporaryInvincibilityTimer = 0;
    }

    internal static void Release(Farmer me)
    {
        me.forceTimePass = false;
        if (me.freezePause > 0)
            me.freezePause = 1;
        me.temporarilyInvincible = false;
        me.temporaryInvincibilityTimer = 0;
    }

    /// <summary>What ends a flight before its time: a scene, the night, a faint, another place.</summary>
    private static bool IsBroken(Seat seat) =>
        Game1.newDay || !Enabled || seat.Me.health <= 0
        || seat.Stage != Stage.Moving && (Game1.eventUp || Game1.locationRequest != null || !ReferenceEquals(Game1.currentLocation, seat.Where));

    /// <summary>Everything goes back to how it was.</summary>
    private static void Stop(Seat seat)
    {
        if (ReferenceEquals(On.Value, seat) || On.Value == null)
            On.Value = null;
        seat.Desk?.Stop();
        seat.Hum.Stop();
        seat.View.Dispose();
        seat.Shutter.Dispose();
        seat.Me.modData.Remove(AwayKey);
        Release(seat.Me);
        if (seat.IsHidden)
            Game1.displayFarmer = true;
        if (seat.Trip != null)
            Relay.Goodbye();
        if (seat.Mate != null)
            Puppet.Let(seat.Mate);
        ShowHud();
        // the frames of the photos were waiting for somebody on the ground
        if (seat.Shutter.Album.Count > 0 && Context.IsWorldReady && seat.Me.currentLocation != null)
            PhotoStudio.HandOver(seat.Me, seat.Mate == null ? Array.Empty<NPC>() : new[] { seat.Mate }, seat.Shutter.Album);
    }

    internal static void Forget()
    {
        if (On.Value is { } seat)
            Stop(seat);
        On.ResetAllScreens();
        Parting.ResetAllScreens();
        HudHidden.ResetAllScreens();
        Waiting.ResetAllScreens();
        Shared.ResetAllScreens();
        Heavens.Forget();
    }

    internal static void HideHud()
    {
        if (!Game1.displayHUD)
            return;
        Game1.displayHUD = false;
        HudHidden.Value = true;
        Waiting.Value.AddRange(Game1.hudMessages);
        Game1.hudMessages.Clear();
    }

    internal static void ShowHud()
    {
        if (HudHidden.Value)
            Game1.displayHUD = true;
        HudHidden.Value = false;
        if (Waiting.Value.Count == 0)
            return;
        Game1.hudMessages.InsertRange(0, Waiting.Value);
        Waiting.Value.Clear();
    }

    // ------------------------------------------------------------------ the buttons
    /// <summary>A button while somebody flies. True when nobody else has to hear it; the ones that are held to fly are not touched.</summary>
    internal static bool Press(SButton button)
    {
        if (RaceHost.IsOn)
            return RaceHost.Press(button);
        if (DriveHost.IsOn)
            return DriveHost.Press(button);
        if (On.Value is not { } seat || Game1.activeClickableMenu != null)
            return false;
        // on a phone there are no keys: the finger has touched one of the buttons that are on the screen
        if (PhoneScreen.IsTap(button) && seat is { Stage: Stage.Air, IsLate: false } && (button = SkyReins.Meant(seat.Desk)) == SButton.None)
            return true;
        bool isMenu = Is(button, Game1.options.menuButton) || button is SButton.Escape or SButton.ControllerB or SButton.ControllerStart or SButton.ControllerBack;
        if (seat is { Stage: Stage.Air, IsLate: false, Desk: { } desk } && desk.Press(button, isMenu))
            return true;
        if (isMenu)
        {
            if (seat is { Stage: Stage.Air, IsLate: false })
                SkyChart.Open(null);
            return true;
        }
        if (seat is { Stage: Stage.Air, Trip: { } trip })
        {
            if (button is SButton.V or SButton.ControllerY)
            {
                trip.View = (trip.View + 1) % 3;
                SeasonGame.Say("smallSelect", 1200, 0.7f);
                return true;
            }
            if (button is SButton.P or SButton.RightStick)
            {
                seat.Shutter.Ask(counts: false);
                return true;
            }
            if (!trip.IsDriven && (button.IsActionButton() || PhoneScreen.IsTap(button) && seat.Cockpit.IsOnLanding(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true))))
            {
                if (seat.Near is { } near)
                {
                    if (Strips.WhyClosed(near.Place) == null)
                        Descend(seat, trip, near);
                    else
                        SeasonGame.Say("cancel");
                }
                return true;
            }
        }
        return button.IsActionButton() || Is(button, Game1.options.journalButton) || Is(button, Game1.options.mapButton) || Is(button, Game1.options.emoteButton) || Is(button, Game1.options.toolbarSwap) || button is SButton.ControllerA or SButton.ControllerY or SButton.P or SButton.RightStick;
    }

    internal static bool Is(SButton button, InputButton[] ones)
    {
        foreach (InputButton one in ones)
        {
            if (one.ToSButton() == button)
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ drawing
    /// <summary>The sky, over the map and over its night.</summary>
    internal static void DrawAbove(SpriteBatch b)
    {
        RaceHost.DrawAbove(b);
        DriveHost.DrawAbove(b);
        if (On.Value is not { Stage: >= Stage.Lift and not Stage.Moving, Failed: false } seat || Game1.game1.takingMapScreenshot)
            return;
        try
        {
            seat.Trip?.Friends.Sketch(b);               // whoever flies too is portrayed on the map, before the sky covers it
            seat.View.Draw(b);
        }
        catch (Exception ex)
        {
            // a sky that cannot be painted ends the flight once, and not every frame
            seat.Failed = true;
            ModEntry.ModMonitor?.Log($"[Air] The sky could not be drawn, so the flight ends here: {ex}", LogLevel.Warn);
        }
    }

    internal static void DrawSigns(SpriteBatch b)
    {
        if (Game1.game1.takingMapScreenshot)
            return;
        double now = Now;
        if (On.Value is not { } seat)
        {
            RaceHost.DrawSigns(b);
            DriveHost.DrawSigns(b);
            DrawVeil(b, now);
            return;
        }
        if (seat.Stage == Stage.Loading && seat.Trip is { } next)
        {
            next.Crew.Sketch(b);
            GameBoard.Curtain(b, seat.Clouds, 1f, now);
            seat.Cockpit.Title(b, next, seat.Clouds, seat.Since, seat.ReadyAt < 0 ? 99999 : TitleLeavesMs - (seat.Since - seat.ReadyAt), now);
            return;
        }
        if (seat.Trip is { } trip && seat.Stage is Stage.Lift or Stage.Air or Stage.Land or Stage.Shutting)
        {
            Wing.DrawNames(b, trip.Neighbors.Wings, seat.View, trip.Sky, NameOfNeighbor, seat.Signs, seat.Frame);
            Wing.DrawNames(b, trip.Friends.Wings, seat.View, trip.Sky, NameOfFriend, seat.Signs, seat.Frame);
            if (trip.Rally is { } rally)
                Wing.DrawNames(b, rally.Wings, seat.View, trip.Sky, NameOfFriend, seat.Signs, seat.Frame);
            if (seat.Stage == Stage.Air)
                SkyReins.Draw(b, seat.Signs, trip.Rally != null);
            seat.Cockpit.Draw(b, seat.Trip!, seat.Chatter, seat.Stage == Stage.Air ? seat.Near : null, seat.Signs, trip.Rally != null ? 0f : Math.Clamp(seat.Hints / 1.2f, 0f, 1f), seat.Frame, now);
            seat.Desk?.Draw(b, seat.Cockpit, seat.View, seat.Clouds, seat.Signs, now);
            seat.Shutter.Draw(b, Cockpit.MateAt, now);
            if (seat.Helm.ByMouse && seat.Stage == Stage.Air && !trip.IsDriven)
                CloudBits.Draw(b, CloudBit.Sparkle, new Vector2(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)), Color.White * 0.8f, 3f, (float)now * 0.001f);
        }
        GameBoard.Curtain(b, seat.Clouds, Math.Clamp(seat.Closed, 0f, 1f), now);
    }

    private static void DrawVeil(SpriteBatch b, double now)
    {
        if (Parting.Value is { } veil)
            GameBoard.Curtain(b, veil.Clouds, veil.From * (1f - (float)(veil.Since / OpeningMs)), now);
    }

    /// <summary>When the game goes from one place to another it paints everything black, and that comes after the signs: the curtain goes over it.</summary>
    internal static void DrawOverFade(SpriteBatch b)
    {
        if (DriveHost.DrawOverFade(b))
            return;
        if (On.Value is { Stage: Stage.Moving } seat)
            GameBoard.Curtain(b, seat.Clouds, 1f, Now);
        else if (On.Value == null)
            DrawVeil(b, Now);
    }
}
