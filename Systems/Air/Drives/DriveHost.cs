using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>
/// Driving through the valley in one's own kart: the map unfolds, one goes wherever there is room, and from one place to the next one
/// through a door of clouds. It is not a copy: the farmer is really there, the clock goes on and the neighbors go about their day.
/// </summary>
internal static class DriveHost
{
    /// <summary>What is happening. While it is <see cref="Closing"/> the map can still be seen.</summary>
    internal enum Stage { Closing, Moving, Loading, Drive, Folding, Shutting }

    private const double ClosingMs = 420, CrossingMs = 300, OpeningMs = 620, LeastMs = 260, LongestWaitMs = 25000, LongestMoveMs = 9000, LongestStepMs = 900, HintsMs = 9000;

    /// <summary>At this hour everybody has to be out of the kart: ten minutes later one falls asleep.</summary>
    private const int Late = 2550;

    /// <summary>After how many weeds whoever goes along says something.</summary>
    private const int ManyWeeds = 6;

    /// <summary>How much lower than the road the pace is on grass and between the crops.</summary>
    private const float OnGrass = 0.9f, OnSoft = 0.6f;

    /// <summary>A drive on this screen.</summary>
    internal sealed class Seat
    {
        public Farmer Me = null!;
        public NPC? Mate;
        public Cart Cart;
        public GameLocation Where = null!;
        public Archipelago Sky = null!;
        public Haven Here = null!;
        public Turf? Turf;
        public Task<Field>? Work;
        public Field? Field;
        public Racer? Kart;
        public Chase? Chase;
        public Crew Crew = null!;
        public Heavens Heavens = null!;
        public readonly Passersby Passersby = new();
        public readonly Walkers Walkers = new();
        public readonly FlightView View = new();
        public Motes Motes = new();
        public Hum Hum = null!;
        public readonly RaceTune Tune = new();
        public Stage Stage;
        public double Since, Clock, NamedAt = double.MinValue, Looked, ThereAt = -1, Told;
        public float Closed;
        public bool Failed, Began, HasCrossed;
        public CloudMood Clouds;
        public int? Wheel;

        /// <summary>Where the kart begins in this place, and to where it looks.</summary>
        public Vector2 At;
        public float Heading;

        /// <summary>The ways out of this place, the one that is being taken, and whether one has already gone away from the last one.</summary>
        public List<Gate> Gates = new();
        public Gate? Goal;
        public bool IsArmed;

        /// <summary>The gates of the fences: a kart goes over them.</summary>
        public HashSet<Point> Fences = new();

        /// <summary>The weeds that are still standing: it goes through them. And how many it has cut since the farmer got in.</summary>
        public HashSet<Point> Weeds = new();
        public int Mown;

        /// <summary>For how long somebody has been in the way, for how long that does not matter, and who has been greeted.</summary>
        public float Blocked, Pardon, Quiet;
        public readonly Dictionary<Character, double> Greeted = new();
        public CloudNote? Note;
        public NPC? Speaker;

        public double SaidAt = double.MinValue;
        public string Said = string.Empty;
    }

    private static readonly PerScreen<Seat?> On = new();

    /// <summary>How flat this player likes to see it: it is kept from one place to the next one, and from one drive to another.</summary>
    private static readonly PerScreen<float> Liked = new();
    private static readonly PerScreen<int> Drives = new();
    private static readonly PerScreen<HashSet<string>> Shared = new(static () => new HashSet<string>(StringComparer.Ordinal));

    internal static bool IsOn => On.Value != null;

    internal static bool HidesMap => On.Value is { Stage: >= Stage.Moving } or { Kart: not null };

    /// <summary>Whether one could drive here: any place under the sky that is on the map of the sky.</summary>
    internal static bool CanStart(GameLocation? place) => FlightHost.Enabled && place is { IsOutdoors: true, Map: not null } && !Game1.eventUp && !Game1.isFestival() && Game1.timeOfDay < Late && Archipelago.Now.Of(place.NameOrUniqueName) != null;

    // ------------------------------------------------------------------ getting in
    /// <summary>The farmer gets into their kart, that is waiting beside them.</summary>
    internal static bool Start()
    {
        Farmer me = Game1.player;
        if (FlightHost.IsOn || OwnKart.Of(me) is not { } cart || OwnKart.Where(me) is not { } stall || GameHost.IsPlaying || DuoModule.IsBusy || PhotoStudio.Busy || Game1.CurrentEvent != null || Game1.activeClickableMenu != null || Game1.locationRequest != null || Game1.newDay)
            return false;
        if (me.isRidingHorse() || me.IsSitting() || me.UsingTool || me.isEating || me.swimming.Value || me.health <= 0)
            return false;
        if (stall.Place != me.currentLocation.NameOrUniqueName || !CanStart(me.currentLocation))
        {
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HUDMessage(I18n.Get(Game1.timeOfDay >= Late ? "air.drive.late" : "air.drive.nowhere"), HUDMessage.error_type));
            return true;
        }
        NPC? mate = FlightHost.MateOf(me);
        On.Value = new Seat { Me = me, Mate = mate, Cart = cart, Where = me.currentLocation, At = stall.At, Heading = stall.Heading, Hum = new Hum("kart"), Clouds = SkyDisc.CloudsOf(SkyDisc.Over(me.currentLocation)) };
        me.Halt();
        if (mate != null)
        {
            Puppet.Stay(mate, mate.FacingDirection);
            mate.clearTextAboveHead();
            CloudThought.Let(mate.Name);
        }
        Honk(cart);
        SeasonGame.Say("breathin", 1400, 0.8f);
        return true;
    }

    internal static void Honk(Cart cart, float volume = 0.8f)
    {
        (_, string cue, int pitch) = OwnKart.Horns[cart.Horn];
        Hum.Once(cue, volume, pitch, "dwop");
    }

    /// <summary>The curtain is closed: the place is looked at behind it.</summary>
    private static void Set(Seat seat)
    {
        seat.Sky = Archipelago.Now;
        seat.Sky.Wake(seat.Me);
        if (seat.Sky.Of(seat.Where.NameOrUniqueName) is not { } here || Turf.Of(seat.Where) is not { } turf)
        {
            seat.Failed = true;
            return;
        }
        (seat.Here, seat.Turf, seat.Work, seat.Field, seat.Kart, seat.Chase, seat.Goal) = (here, turf, null, null, null, null, null);
        if (!seat.Began)
        {
            seat.Began = true;
            seat.Crew = new Crew(seat.Me, seat.Mate);
        }
        seat.Heavens = new Heavens(seat.Where);
        seat.Gates = Gate.Of(seat.Where, seat.Sky);
        seat.Fences = Gate.Fences(seat.Where);
        seat.Weeds = Mower.Of(seat.Where);
        seat.Me.modData[FlightHost.AwayKey] = seat.Where.NameOrUniqueName;
        Go(seat, Stage.Loading);
    }

    private static void Load(Seat seat)
    {
        seat.Closed = 1f;
        Hide(seat);
        // nobody sees anything now, so the game can wait a little more than on the road
        seat.Sky.Tick(seat.Here.Plot.Middle, 12);
        if (seat.Here.Failed || seat.Since > LongestWaitMs)
        {
            seat.Failed = true;
            return;
        }
        if (!seat.Turf!.Done && !seat.Turf.Work(9))
            return;
        if (seat.Work == null)
        {
            Turf turf = seat.Turf;
            HashSet<Point> fences = seat.Fences, weeds = seat.Weeds;
            seat.Work = Task.Run(() => new Field(turf.Cols, turf.Rows, (x, y) => (Turf.IsHard(turf.At(x, y)) || Turf.IsStanding(turf.At(x, y)) && !weeds.Contains(new Point(x, y))) && !fences.Contains(new Point(x, y))));
        }
        if (!seat.Work.IsCompleted || !seat.Sky.IsFresh(seat.Here) || !seat.Crew.Ready || !seat.Heavens.Ready || seat.Since < LeastMs)
            return;
        seat.Field = seat.Work.Result;
        foreach (Gate gate in seat.Gates)
            gate.Settle(seat.Turf);
        // the first time the world unfolds before one's eyes; in the next place it is already standing
        bool isFirst = seat.NamedAt == double.MinValue;
        Vector2 at = Settle(seat.Field, seat.At);
        if (isFirst && OwnKart.HomeOf(seat.Me) is { } home && home.Place == seat.Where.NameOrUniqueName && Vector2.Distance(home.At, at) < 1f)
            at = RollOut(seat.Field, at, seat.Heading);
        seat.Kart = new Racer(seat.Me.displayName, null, seat.Crew, 0, 1f, 0.8f) { Paint = seat.Cart.Paint, Tune = seat.Cart.Tune, At = at, Heading = seat.Heading };
        seat.Chase = new Chase(seat.Here.Shown!, seat.Kart.At, seat.Kart.Heading, isFirst ? 1f : Liked.Value) { Aim = Liked.Value };
        (seat.IsArmed, seat.NamedAt, seat.ThereAt) = (false, seat.Clock, -1);
        seat.Motes = new Motes();
        seat.Heavens.Step(seat.Where, 0f);
        Gather(seat, seat.View.Begin()!);
        seat.View.PaintNow();
        Go(seat, Stage.Drive);
        SeasonGame.Say("breathout", 1400, 0.8f);
        if (isFirst)
            Drives.Value++;
    }

    /// <summary>The nearest point where the kart does not touch anything.</summary>
    private static Vector2 Settle(Field field, Vector2 at)
    {
        for (int k = 0; k < 30 && field.At(at) < Racer.Radius; k++)
            at += field.Out(at) * MathF.Max(0.06f, Racer.Radius - field.At(at));
        return at;
    }

    /// <summary>Out of the garage, as far as there is room: whoever looks from behind would be inside it.</summary>
    private static Vector2 RollOut(Field field, Vector2 at, float heading)
    {
        (float sin, float cos) = MathF.SinCos(heading);
        Vector2 step = new Vector2(sin, -cos) * 0.25f;
        for (int k = 0; k < 20 && field.At(at + step) >= Racer.Radius; k++)
            at += step;
        return at;
    }

    // ------------------------------------------------------------------ time
    internal static void NewDay()
    {
        OwnKart.TakeHome(Game1.player);
        Shared.Value.Clear();
    }

    internal static void Tick()
    {
        if (On.Value is not { } seat)
            return;
        double ms = Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds, 0, 50);
        if (seat.Failed || IsBroken(seat))
        {
            bool isFault = seat.Failed;
            Stop(seat, Game1.newDay ? null : StallOf(seat));
            if (isFault)
            {
                FlightHost.Unveil(seat.Clouds);
                Game1.addHUDMessage(new HUDMessage(I18n.Get("air.drive.failed"), HUDMessage.error_type));
            }
            return;
        }
        if (seat.Mate != null && seat.Stage != Stage.Moving)
        {
            Puppet.Keep(seat.Mate);
            Relay.Take(seat.Mate, ref seat.Told);
        }
        if (seat.Stage != Stage.Moving)
            FlightHost.Freeze(seat.Me);
        // a menu waits for nobody, so the drive waits for it; and nobody drives in a window that is behind another one
        bool away = !Context.IsMultiplayer && DevicePieces.IsAway, waits = Game1.paused || Game1.activeClickableMenu != null || away;
        float dt = (float)(ms / 1000);
        Racer? kart = !waits && seat.Stage is Stage.Drive or Stage.Folding ? seat.Kart : null;
        seat.Hum.Step(dt, kart == null ? 0f : 0.55f + kart.Speed / Racer.Top * 0.55f, 0f, kart == null ? 0f : 0.55f);
        seat.Hum.Slide(dt, kart is { Slide: not 0f } ? 1f : 0f, kart == null ? 0f : Math.Clamp(kart.Charge / Racer.Big, 0f, 1f));
        bool isDriving = !waits && seat.Stage == Stage.Drive;
        // it begins with the first road and goes on through the doors, from one place to the next
        if (isDriving)
            seat.Tune.Play(RaceTune.RoadCue);
        seat.Tune.Step(dt, waits ? 0.35f : 1f);
        float aim = RaceHost.Unfold(ref seat.Wheel, Liked.Value, isDriving);
        if (isDriving)
            Liked.Value = seat.Chase!.Aim = aim;
        if (waits)
            return;
        seat.Since += ms;
        seat.Clock += ms;
        switch (seat.Stage)
        {
            case Stage.Closing:
                double lasts = seat.Goal == null ? ClosingMs : CrossingMs;
                seat.Closed = (float)(seat.Since / lasts);
                if (seat.Since >= lasts)
                {
                    if (seat.Goal is { } goal)
                    {
                        Cross(seat, goal);
                        return;
                    }
                    Set(seat);
                    return;
                }
                if (seat.Goal == null)
                    return;
                // on the way through the door the kart goes on by itself
                Roll(seat, dt, new Rein(0.8f, 0f, false), isFree: false);
                break;
            case Stage.Moving:
                Move(seat);
                return;
            case Stage.Loading:
                Load(seat);
                return;
            case Stage.Drive:
                seat.Closed = MathF.Max(0f, seat.Closed - (float)(ms / OpeningMs));
                Drive(seat, dt);
                break;
            case Stage.Folding:
                seat.Closed = 0f;
                Roll(seat, dt, default, isFree: true);
                if (seat.Chase!.Flat >= 1f && seat.Kart!.Speed < 0.6f || seat.Since > 2600)
                    Go(seat, Stage.Shutting);
                break;
            case Stage.Shutting:
                seat.Closed = (float)(seat.Since / CrossingMs);
                if (seat.Since >= CrossingMs)
                {
                    Leave(seat);
                    return;
                }
                break;
        }
        Hide(seat);
        var eye = new Vector2(seat.Here.Plot.X + seat.Kart!.At.X, seat.Here.Plot.Y + seat.Kart.At.Y);
        seat.Sky.Tick(eye, 2.0);
        if (seat.Clock - seat.Looked > 2400)
        {
            seat.Looked = seat.Clock;
            seat.Sky.Look(eye);
        }
        if (seat.Here.Shown is { Least: 0 } island)
            seat.Chase!.Island = island;                // it has got dark, or somebody has cut a tree
        seat.Heavens.Step(seat.Where, dt);
        if (seat.View.Begin() is not { } scene)
            return;
        Gather(seat, scene);
        seat.View.Paint();
    }

    /// <summary>On the map there is nobody: whoever drives is drawn with the kart.</summary>
    private static void Hide(Seat seat)
    {
        Game1.displayFarmer = false;
        if (seat.Kart != null)
            OwnKart.Drive(seat.Me, seat.Kart.Heading);
    }

    // ------------------------------------------------------------------ on the road
    private static void Drive(Seat seat, float dt)
    {
        if (Game1.timeOfDay >= Late)
        {
            Say(seat, I18n.Get("air.drive.late"));
            Fold(seat);
            return;
        }
        Chase chase = seat.Chase!;
        Racer kart = seat.Kart!;
        Rein rein = seat.Closed > 0.6f ? default : RaceHost.Read(chase.Flat, chase.Turned, kart.Heading);
        Roll(seat, dt, rein, isFree: true);

        // the door of the place from which one comes does not count until one has gone away from it
        Gate? near = null;
        float least = float.MaxValue;
        foreach (Gate gate in seat.Gates)
        {
            float far = gate.Away(kart.At);
            if (far < least)
                (near, least) = (gate, far);
        }
        if (near == null)
            return;
        // some exits are barely as wide as the kart: the wind of the door helps it in
        if (rein.Gas > 0f)
            kart.Move += near.Lead(kart.At, kart.Ahead) * MathF.Min(1f, dt * 9f);
        seat.IsArmed |= least > 2f;
        bool goes = Vector2.Dot(kart.Move, near.Middle - kart.At) > 0f || Vector2.Dot(kart.Ahead, near.Out) > 0.5f && kart.Speed > 0.3f;
        if (least > 1.05f || !goes || !seat.IsArmed && !(Vector2.Dot(kart.Ahead, near.Out) > 0.5f && seat.Since > 900))
            return;
        if (near.WhyClosed() is { } why)
        {
            // one can only go in on foot, and the kart does not insist
            kart.Move -= near.Out * MathF.Max(0f, Vector2.Dot(kart.Move, near.Out)) * 1.5f;
            if (seat.Clock - seat.SaidAt > 4000)
            {
                Say(seat, I18n.Get("air.drive.closed." + why));
                Honk(seat.Cart, 0.5f);
            }
            return;
        }
        seat.Goal = near;
        Go(seat, Stage.Closing);
        SeasonGame.Say("breathin", 1500, 0.8f);
        Hum.Once(Hum.GustCue, 0.8f, 1250, "breathout");
    }

    /// <summary>A step of the kart, and of the farmer with it.</summary>
    /// <param name="isFree">It is the farmer who drives, and not the wind of a door.</param>
    private static void Roll(Seat seat, float dt, Rein rein, bool isFree)
    {
        Racer kart = seat.Kart!;
        Turf turf = seat.Turf!;
        int x = (int)MathF.Floor(kart.At.X), y = (int)MathF.Floor(kart.At.Y);
        float hold = turf.At(x, y) == Lot.Soft ? OnSoft : turf.Inside(x, y) && turf.Floors[y * turf.Cols + x] == Floor.Grass ? OnGrass : 1f;
        kart.Roll(dt, rein, seat.Field!, 1f, hold, (racer, what) => Hear(seat, racer, what));
        int cut = Mower.Cut(seat.Where, seat.Weeds, seat.Me, kart, seat.Chase!, seat.Motes);
        if (cut > 0)
            Laugh(seat, cut);
        if (isFree)
        {
            Mind(seat, dt);
            Vault(seat);
        }
        seat.Me.Position = kart.At * 64f - OwnKart.Seat;
        (float low, float top) = seat.Chase!.Step(dt, kart.At, kart.Heading, seat.Motes);
        if (low <= 0f && top > 0f && top < 8f)
            kart.Jump();
        if (seat.Chase.IsDusty(dt))
            seat.Chase.Dust(kart, seat.Motes, (float)(seat.Clock / 1000));
        seat.Motes.Step(dt);
    }

    /// <summary>After some weeds, whoever goes along has something to say about it, once a day.</summary>
    private static void Laugh(Seat seat, int cut)
    {
        seat.Mown += cut;
        if (seat.Mown < ManyWeeds || seat.Mate is not { } mate || seat.Note != null || !Shared.Value.Add("mow:" + mate.Name))
            return;
        string words = I18n.Get("air.drive.mow." + (1 + Game1.random.Next(3)), new { playerName = seat.Me.Name });
        (seat.Speaker, seat.Note, seat.Quiet) = (mate, new CloudNote(mate, words, CloudMood.Breeze, Math.Clamp(Game1.uiViewport.Width / 4, 220, 380), CloudNote.TimeFor(words)), 5f);
    }

    /// <summary>Over the gate of a fence one jumps: nobody has to open it, and no animal gets out.</summary>
    private static void Vault(Seat seat)
    {
        Racer kart = seat.Kart!;
        if (kart.IsUp || seat.Fences.Count == 0)
            return;
        Vector2 way = kart.Speed > 0.4f ? Vector2.Normalize(kart.Move) : kart.Ahead;
        for (float far = 0.2f; far <= 1.5f; far += 0.3f)
        {
            Vector2 at = kart.At + way * far;
            if (!seat.Fences.Contains(new Point((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y))) || Vector2.Dot(kart.Move, way) < 0.4f)
                continue;
            kart.Hop(0.62f, 1.25f);
            kart.Move = way * MathF.Max(kart.Speed, 5.2f);
            Hum.Once(Hum.LiftCue, 0.6f, 1400, "dwop");
            return;
        }
    }

    /// <summary>
    /// Whoever is in the way is not run over: the kart brakes, honks and waits. When they do not move at all, it jumps over them.
    /// </summary>
    private static void Mind(Seat seat, float dt)
    {
        Racer kart = seat.Kart!;
        seat.Pardon = MathF.Max(0f, seat.Pardon - dt);
        seat.Quiet = MathF.Max(0f, seat.Quiet - dt);
        if (seat.Pardon > 0f)
            return;
        Vector2 ahead = kart.Ahead * (Vector2.Dot(kart.Move, kart.Ahead) < 0f ? -1f : 1f), side = new(-ahead.Y, ahead.X);
        Character? near = null;
        float least = 3.6f;
        void Look(Character who)
        {
            Vector2 off = who.getStandingPosition() / 64f - kart.At;
            float far = Vector2.Dot(off, ahead);
            if (far > 0f && far < least && MathF.Abs(Vector2.Dot(off, side)) < 0.95f)
                (near, least) = (who, far);
        }
        foreach (NPC who in seat.Where.characters)
        {
            if (!who.IsInvisible && !ReferenceEquals(who, seat.Mate) && !Relay.IsAway(who))
                Look(who);
        }
        foreach (FarmAnimal animal in seat.Where.animals.Values)
            Look(animal);
        foreach (Farmer who in seat.Where.farmers)
        {
            if (!ReferenceEquals(who, seat.Me) && !FlightHost.IsFlying(who))
                Look(who);
        }
        if (near == null)
        {
            seat.Blocked = 0f;
            return;
        }
        float run = Vector2.Dot(kart.Move, ahead), most = MathF.Max(0f, least - 1.25f) * 3.4f;
        if (run > most)
            kart.Move -= ahead * (run - most);
        seat.Blocked = least < 1.7f ? seat.Blocked + dt : 0f;
        if (least < 2.9f)
            Greet(seat, near);
        if (seat.Blocked < 1.6f)
            return;
        (seat.Blocked, seat.Pardon) = (0f, 1.1f);
        kart.Hop(0.7f, 1.7f);
        kart.Move = ahead * 5.4f;
        Hum.Once(Hum.LiftCue, 0.7f, 1300, "dwop");
    }

    /// <summary>The horn, and whoever hears it says hello: each one once in a while.</summary>
    private static void Greet(Seat seat, Character who)
    {
        if (seat.Greeted.TryGetValue(who, out double last) && seat.Clock - last < 25000)
            return;
        seat.Greeted[who] = seat.Clock;
        Honk(seat.Cart);
        if (who is not NPC { IsVillager: true } friend || seat.Quiet > 0f || friend.isSleeping.Value)
            return;
        bool isShy = friend.SocialAnxiety == NPC.shy, isRude = friend.Manners == NPC.rude && seat.Me.getFriendshipHeartLevelForNPC(friend.Name) < 4;
        string words = I18n.Get($"air.drive.hello.{(isRude ? "rude" : isShy ? "shy" : "loud")}.{1 + Game1.random.Next(isRude || isShy ? 3 : 6)}", new { playerName = seat.Me.Name });
        (seat.Speaker, seat.Note, seat.Quiet) = (friend, new CloudNote(friend, words, CloudMood.Breeze, Math.Clamp(Game1.uiViewport.Width / 4, 220, 380), CloudNote.TimeFor(words)), 5f);
    }

    private static void Hear(Seat seat, Racer kart, Mishap what)
    {
        switch (what)
        {
            case Mishap.Bump:
                Hum.Once("woodyHit", 0.6f, 1000);
                seat.Motes.Burst(seat.Chase!.SpotOf(kart.At, 0.5f), 7, 3.4f, 0.4f, 0.12f, new[] { Dyes.Of(Dyes.Blond, 4), Dyes.Of(Dyes.Wood, 4) });
                break;
            case Mishap.Hop:
                Hum.Once("dwop", 0.45f, 1500);
                break;
            case Mishap.Boost or Mishap.BigBoost:
                Hum.Once(Hum.GustCue, what == Mishap.BigBoost ? 1f : 0.75f, what == Mishap.BigBoost ? 1400 : 1150, "breathout");
                break;
        }
    }

    private static void Say(Seat seat, string what) => (seat.Said, seat.SaidAt) = (what, seat.Clock);

    // ------------------------------------------------------------------ from one place to the next one
    /// <summary>Behind the closed curtain the farmer goes to the other side of the door, as whoever walks through it.</summary>
    private static void Cross(Seat seat, Gate goal)
    {
        seat.Closed = 1f;
        if (Atlas.Today(goal.Place) is not { } place)
        {
            seat.Failed = true;
            return;
        }
        Go(seat, Stage.Moving);
        (seat.Where, seat.ThereAt, seat.Note, seat.Speaker, seat.HasCrossed) = (place, -1, null, null, true);
        if (seat.Mate != null)
            Puppet.Let(seat.Mate);
        FlightHost.Release(seat.Me);
        seat.Me.modData.Remove(FlightHost.AwayKey);
        Game1.warpFarmer(goal.Place, goal.Target.X, goal.Target.Y, false);
        Game1.fadeToBlackAlpha = 1.1f;                  // the curtain is already closed: nobody has to wait for the night of the game
    }

    private static void Move(Seat seat)
    {
        seat.Closed = 1f;
        bool isThere = Game1.locationRequest == null && ReferenceEquals(Game1.currentLocation, seat.Where);
        if (Game1.eventUp)
        {
            // a scene was waiting there: it is told, and the kart waits outside
            Stop(seat, new Stall(seat.Where.NameOrUniqueName, Parking.NearTo(seat.Where, seat.Me.getStandingPosition() / 64f), 0f));
            FlightHost.Unveil(seat.Clouds);
            return;
        }
        if (!isThere)
        {
            if (seat.Since > LongestMoveMs)
                seat.Failed = true;
            return;
        }
        if (Game1.fadeToBlack && Game1.fadeToBlackAlpha > 0f)
            Game1.fadeToBlackAlpha = -0.2f;
        FlightHost.Freeze(seat.Me);
        Game1.displayFarmer = false;
        if (seat.ThereAt < 0)
            seat.ThereAt = seat.Since;
        if (seat.Mate is { } mate && !ReferenceEquals(mate.currentLocation, seat.Where) && seat.Since - seat.ThereAt < LongestStepMs)
            return;
        if (seat.Mate != null && ReferenceEquals(seat.Mate.currentLocation, seat.Where))
            Puppet.Stay(seat.Mate, 2);
        seat.At = seat.Me.getStandingPosition() / 64f;
        // one arrives looking away from the door through which one has come
        Gate? back = Gate.Of(seat.Where, Archipelago.Now).OrderBy(each => each.Away(seat.At)).FirstOrDefault();
        if (back != null && back.Away(seat.At) < 6f)
        {
            seat.Heading = MathF.Atan2(-back.Out.X, back.Out.Y);
            seat.At -= back.Out * 0.6f;
        }
        Set(seat);
    }

    // ------------------------------------------------------------------ what is seen
    private static void Gather(Seat seat, Scene scene)
    {
        Chase chase = seat.Chase!;
        Racer kart = seat.Kart!;
        float clock = (float)(seat.Clock / 1000);
        Lens lens = chase.Look(seat.View);
        (scene.Lens, scene.Clock) = (lens, clock);
        seat.Heavens.Put(scene);
        seat.Sky.Gather(scene);
        float mine = chase.Lay(scene, lens);
        seat.Passersby.Gather(seat.Sky, scene, who => ReferenceEquals(who, seat.Mate) || who is NPC neighbor && Relay.IsAway(neighbor));
        seat.Walkers.Gather(seat.Where, seat.Me, chase, scene);
        if (chase.Flat < 0.1f)
        {
            // the door through which one has just come does not stand between the kart and whoever looks
            foreach (Gate gate in seat.Gates)
            {
                if (!IsBehind(gate, kart))
                    gate.Gather(chase, scene.Clouds, clock);
            }
        }

        Pose pose = chase.PoseOf(kart);
        Put(kart.Kart, seat.Crew, pose, 0f);
        scene.Shadows.Add((chase.SpotOf(kart.At, 0.02f), 0.95f));
        foreach (Farmer who in Game1.getOnlineFarmers())
        {
            if (ReferenceEquals(who, seat.Me) || OwnKart.Of(who) is not { } cart)
                continue;
            if (OwnKart.Driving(who) is { } side)
            {
                if (ReferenceEquals(who.currentLocation, seat.Where) && seat.Walkers.CrewOf(who) is { } crew)
                    Rest(cart, OwnKart.SpotOf(who), OwnKart.HeadingOf(side), crew);
            }
            else if (OwnKart.Where(who) is { } stall && stall.Place == seat.Where.NameOrUniqueName)
            {
                Rest(cart, stall.At, stall.Heading, null);
            }
        }
        seat.Motes.Draw(lens, scene.Dots);
        if (chase.Flat < 0.1f)
            Breeze.Draw(seat.Heavens.Air, lens, clock, scene.Dots);

        void Rest(Cart cart, Vector2 at, float heading, Crew? crew)
        {
            Put(Karts.Of(cart.Paint), crew, new Pose(chase.SpotOf(at, 0f), heading, chase.ClimbAt(at, heading), 0f), chase.NearFor(at, lens, mine));
            scene.Shadows.Add((chase.SpotOf(at, 0.02f), 0.95f));
        }
        void Put(VoxelModel model, Crew? crew, in Pose at, float near)
        {
            byte around = seat.Sky.LampAt(at.At);
            float deep = Swarm.Add(model, at, lens, 0f, scene.Dots, near: near, around: around);
            if (near - deep < 1.3f)
                crew?.Sit(model, at, lens, scene.Dots, false, around);
        }
    }

    /// <summary>Whether a door is at the back of the kart, where only the one who looks would run into it.</summary>
    private static bool IsBehind(Gate gate, Racer kart) => Vector2.Dot(gate.Middle - kart.At, kart.Ahead) < 0.4f && gate.Away(kart.At) < 14f;

    // ------------------------------------------------------------------ getting out
    private static void Go(Seat seat, Stage stage)
    {
        seat.Stage = stage;
        seat.Since = 0;
    }

    /// <summary>The valley lies down again, and with it the drive is over.</summary>
    private static void Fold(Seat seat)
    {
        seat.Chase!.Aim = 1f;
        Go(seat, Stage.Folding);
        seat.Tune.Goodbye(RaceTune.RoadHomeCue);
        Hum.Once(Hum.GustCue, 0.6f, 1000, "breathout");
    }

    private static bool IsBroken(Seat seat) => Game1.newDay || !FlightHost.Enabled || seat.Me.health <= 0
        || seat.Stage != Stage.Moving && (Game1.eventUp || Game1.locationRequest != null || !ReferenceEquals(Game1.currentLocation, seat.Where));

    /// <summary>Where the kart stays if the drive ends now.</summary>
    private static Stall? StallOf(Seat seat) => seat.Kart is { } kart ? new Stall(seat.Where.NameOrUniqueName, kart.At, kart.Heading) : null;

    private static void Leave(Seat seat)
    {
        Racer kart = seat.Kart!;
        Vector2 feet = Parking.NearTo(seat.Where, kart.At, kart.Heading);
        Stop(seat, StallOf(seat));
        seat.Me.Position = feet * 64f - OwnKart.Seat;
        seat.Me.faceDirection(2);
        if (seat.Mate is { } mate && ReferenceEquals(mate.currentLocation, seat.Where))
        {
            Puppet.Put(mate, Parking.NearTo(seat.Where, kart.At, kart.Heading + MathHelper.Pi) * 64f, 2);
            Puppet.Let(mate);
            if (Shared.Value.Add(mate.Name))
            {
                if (seat.Me.friendshipData.ContainsKey(mate.Name))
                    seat.Me.changeFriendship(15, mate);
                ModEntry.ConversationBridge?.ShowCompanionBubble(mate, I18n.Get("air.drive.mate." + (1 + Game1.random.Next(4)), new { playerName = seat.Me.Name }), 4200);
            }
        }
        FlightHost.Unveil(seat.Clouds);
        if (seat.Said.Length > 0 && Game1.timeOfDay >= Late)
            Game1.addHUDMessage(new HUDMessage(seat.Said, HUDMessage.newQuest_type));
    }

    /// <summary>Everything goes back to how it was, and the kart stays there.</summary>
    private static void Stop(Seat seat, Stall? stall)
    {
        On.Value = null;
        seat.Hum.Stop();
        seat.Tune.Stop();
        seat.View.Dispose();
        seat.Me.modData.Remove(FlightHost.AwayKey);
        OwnKart.Stop(seat.Me);
        if (stall is { } there)
            OwnKart.Leave(seat.Me, there);
        FlightHost.Release(seat.Me);
        Game1.displayFarmer = true;
        if (seat.Mate != null)
        {
            Puppet.Let(seat.Mate);
            Relay.Goodbye();
        }
    }

    internal static void Forget()
    {
        if (On.Value is { } seat)
            Stop(seat, null);
        On.ResetAllScreens();
        Liked.ResetAllScreens();
        Drives.ResetAllScreens();
        Shared.ResetAllScreens();
    }

    // ------------------------------------------------------------------ the buttons
    /// <summary>A button while somebody drives. True when nobody else has to hear it; the ones with which one drives are not touched.</summary>
    internal static bool Press(SButton button)
    {
        if (On.Value is not { } seat || Game1.activeClickableMenu != null)
            return false;
        // on a phone, one finger drives and three buttons do what the keys do
        if (PhoneScreen.IsTap(button) && seat.Stage == Stage.Drive && (button = TouchReins.Driving()) == SButton.None)
            return false;
        bool isMenu = FlightHost.Is(button, Game1.options.menuButton) || button is SButton.Escape or SButton.ControllerB or SButton.ControllerStart or SButton.ControllerBack;
        if (seat.Stage == Stage.Drive)
        {
            Chase chase = seat.Chase!;
            if (isMenu || button.IsActionButton() || button is SButton.ControllerA)
            {
                if (seat.Closed < 0.3f)
                    Fold(seat);
                return true;
            }
            if (button is SButton.V or SButton.ControllerY)
            {
                Liked.Value = chase.Aim = chase.Aim > 0.5f ? 0f : 1f;
                Hum.Once(TradesBook.PageCue, 0.8f, chase.Aim > 0.5f ? 1000 : 1300, "shwip");
                Hum.Once(Hum.GustCue, 0.6f, chase.Aim > 0.5f ? 1000 : 1350, "breathout");
                return true;
            }
            if (button.IsUseToolButton() || button is SButton.ControllerX or SButton.LeftStick)
            {
                Honk(seat.Cart);
                return true;
            }
        }
        return isMenu || button.IsActionButton() || button.IsUseToolButton() || FlightHost.Is(button, Game1.options.journalButton) || FlightHost.Is(button, Game1.options.mapButton) || FlightHost.Is(button, Game1.options.emoteButton)
            || FlightHost.Is(button, Game1.options.toolbarSwap) || button is SButton.ControllerA or SButton.ControllerY or SButton.RightStick;
    }

    // ------------------------------------------------------------------ drawing
    internal static void DrawAbove(SpriteBatch b)
    {
        if (On.Value is not { Failed: false } seat || Game1.game1.takingMapScreenshot)
            return;
        if (seat.Stage >= Stage.Loading && seat.Began)
        {
            // the pictures of whoever drives and of whoever goes on foot are taken here, before the valley covers the map
            if (!seat.Crew.Ready)
                seat.Crew.Sketch(b);
            else
                seat.Walkers.Sketch(b, seat.Where, seat.Me);
        }
        if (seat.Stage < Stage.Drive && seat.Goal == null || seat.Stage is Stage.Moving or Stage.Loading)
            return;
        try
        {
            seat.View.Draw(b);
        }
        catch (Exception ex)
        {
            seat.Failed = true;
            ModEntry.ModMonitor?.Log($"[Air] The valley could not be drawn, so the drive ends here: {ex}", LogLevel.Warn);
        }
    }

    internal static void DrawSigns(SpriteBatch b)
    {
        if (On.Value is not { } seat || Game1.game1.takingMapScreenshot)
            return;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (seat.Stage is Stage.Drive or Stage.Folding)
            DrawRoad(b, seat, now);
        GameBoard.Curtain(b, seat.Clouds, seat.Stage is Stage.Moving or Stage.Loading ? 1f : Math.Clamp(seat.Closed, 0f, 1f), now);
        if (seat.Stage == Stage.Loading && seat.Since > 350)
            RaceBoard.Say(b, Cockpit.NameOf(seat.Where.NameOrUniqueName), Game1.uiViewport.Width / 2f, Game1.uiViewport.Height * 0.45f, 1.7f, RaceBoard.Gold);
    }

    private static void DrawRoad(SpriteBatch b, Seat seat, double now)
    {
        Chase chase = seat.Chase!;
        Racer kart = seat.Kart!;
        float seen = 1f - Math.Clamp(seat.Closed * 1.6f, 0f, 1f), wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
        if (chase.Flat > 0.5f && seat.View.ToScreen(chase.SpotOf(kart.At, 1.9f)) is { } head)
            RaceBoard.Arrow(b, head.X, head.Y + MathF.Sin((float)now * 0.008f) * 5f, seen * Math.Clamp(chase.Flat * 4f - 2f, 0f, 1f));

        // where each door goes, for whoever is near it
        foreach (Gate gate in seat.Gates)
        {
            if (chase.Flat < 0.5f && IsBehind(gate, kart))
                continue;
            float away = gate.Away(kart.At), clear = seen * Math.Clamp((17f - away) / 4f, 0f, 1f);
            if (clear > 0.03f && seat.View.ToScreen(chase.SpotOf(gate.Middle, chase.Flat > 0.5f ? 0.6f : 3.1f)) is { } at && at.X > 60f && at.X < wide - 60f && at.Y > 20f && at.Y < tall - 60f)
                RaceBoard.Say(b, gate.Name, at.X, MathF.Max(at.Y - 20f, 190f), 1f, gate.WhyClosed() == null ? RaceBoard.Milk : RaceBoard.Alarm, clear);
        }

        if (seat.Note is { } note)
        {
            if (note.IsGone(now) || seat.Speaker is not { } speaker)
                (seat.Note, seat.Speaker) = (null, null);
            else if (seat.View.ToScreen(chase.SpotOf(ReferenceEquals(speaker, seat.Mate) ? kart.At : speaker.getStandingPosition() / 64f, 2f)) is { } mouth)
            {
                float half = note.Width / 2f + 24f, x = Math.Clamp(mouth.X, half, MathF.Max(half, wide - half)), y = Math.Clamp(mouth.Y - 40f - note.Height / 2f, note.Height / 2f + 20f, tall - 200f);
                note.Draw(b, new Vector2(x, y), new Vector2(mouth.X, mouth.Y), now);
            }
        }

        float named = (float)(seat.Clock - seat.NamedAt), open = GameBoard.Ease(Math.Clamp((named - 250f) / 420f, 0f, 1f)) * Math.Clamp((3600f - named) / 500f, 0f, 1f);
        if (seat.Stage == Stage.Drive)
            RaceBoard.Say(b, Cockpit.NameOf(seat.Where.NameOrUniqueName), wide / 2f, 122f - (1f - open) * 30f, 1.7f, RaceBoard.Gold, open * seen);
        float said = (float)(seat.Clock - seat.SaidAt);
        if (said < 3600f)
            RaceBoard.Say(b, seat.Said, wide / 2f, tall * 0.24f, 1f, RaceBoard.Milk, seen * Math.Clamp((3600f - said) / 400f, 0f, 1f));
        if (seat.Stage == Stage.Drive)
            TouchReins.Draw(b, seen, I18n.Get("touch.horn"), I18n.Get("touch.off"), isRace: false);
        // the first times somebody says which key does what
        if (Drives.Value <= 2 && !seat.HasCrossed && named < HintsMs && seat.Stage == Stage.Drive)
        {
            float hint = seen * Math.Clamp((float)(HintsMs - named) / 600f, 0f, 1f) * Math.Clamp((named - 900f) / 500f, 0f, 1f);
            RaceBoard.Say(b, I18n.Get(PhoneScreen.IsPhone ? "touch.hint" : "air.drive.keys"), wide / 2f, PhoneScreen.IsPhone ? 262f : tall - 258f, PhoneScreen.IsPhone ? 0.75f : 0.9f, RaceBoard.Milk, hint);
            RaceBoard.Say(b, PhoneScreen.IsPhone ? I18n.Get("touch.brake") : I18n.Get("air.drive.out", new { button = Cockpit.ButtonOf(Game1.options.actionButton) }), wide / 2f, PhoneScreen.IsPhone ? 312f : tall - 206f, PhoneScreen.IsPhone ? 0.75f : 0.9f, RaceBoard.Milk, hint);
        }
    }

    /// <summary>The curtain goes over the night with which the game goes from one place to another.</summary>
    internal static bool DrawOverFade(SpriteBatch b)
    {
        if (On.Value is not { Stage: Stage.Moving or Stage.Loading } seat)
            return false;
        GameBoard.Curtain(b, seat.Clouds, 1f, Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0);
        return true;
    }
}
