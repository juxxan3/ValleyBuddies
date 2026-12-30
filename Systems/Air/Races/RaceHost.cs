using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// A race from the first cloud of the curtain to the last one. It is run on a copy of the place: the farmer waits where they were and
/// nothing of the map is touched. Whoever plays alone does not lose the day either: the clock waits with them.
/// </summary>
internal static class RaceHost
{
    /// <remarks>In <see cref="Gather"/> the other players are waited for.</remarks>
    internal enum Stage { Closing, Loading, Choose, Gather, Fly, Count, Run, Over, Shutting }

    private const double ClosingMs = 460, TitleMs = 1500, TitleLeavesMs = 220, OpeningMs = 640, LongestWaitMs = 25000, FlyMs = 1500;

    /// <summary>How long each number of the count lasts: two beats of the song, so the tune comes in when the race starts.</summary>
    internal const double CountMs = RaceTune.TwoBeats;

    /// <summary>How long what has happened is written on the screen.</summary>
    internal const double SaidMs = 2600;

    private const int Rivals = 5;

    /// <summary>The level at which nobody else races: only the clock, and the laps that were driven before.</summary>
    internal const int Solo = -1;

    /// <summary>How fast the neighbors are, for each of the three levels.</summary>
    private static readonly float[] Levels = { 0.84f, 0.92f, 0.99f };

    /// <summary>What the first ones get. Only the first three races of each day have a prize: it is a party, and not a job.</summary>
    private static readonly int[] Prizes = { 500, 250, 100 };
    private const int WithPrize = 3;

    private const string BestKey = "juxxan.valleybuddies/RaceBest/", PrizeKey = "juxxan.valleybuddies/RacePrizes", LapKey = "juxxan.valleybuddies/RaceLap/", CrownKey = "juxxan.valleybuddies/RaceCrown/";

    /// <summary>What one gets, once in each road, for beating the neighbor who has its record; and how many laps are remembered.</summary>
    private const int CrownGold = 1000, CrownFriendship = 30, LapsKept = 16;

    /// <summary>A race on this screen.</summary>
    internal sealed class Seat
    {
        public Farmer Me = null!;
        public NPC? Mate;
        public GameLocation Where = null!;
        public Archipelago Sky = null!;
        public Haven Here = null!;
        public Turf? Turf;
        public Task<List<Course>>? Work;
        public readonly List<Course> Courses = new();
        public int Pick, Level, Gold;
        public Race? Race;
        public Crew Crew = null!;
        public Heavens Heavens = null!;
        public readonly FlightView View = new();
        public Hum Hum = null!;
        public readonly RaceTune Tune = new();
        public Stage Stage;
        public double Since, ReadyAt = -1, Clock;
        public float Closed;
        public string Why = "air.failed";
        public bool Failed, Leaves, IsRecord;
        public int Number = -1;
        public CloudMood Clouds;

        /// <summary>How flat they like to see it, how long they have been pressing the gas before the start, and where the wheel of the mouse was.</summary>
        public float Aim, Held;
        public int? Wheel;

        /// <summary>What has just happened, in words, and since when.</summary>
        public string Said = string.Empty;
        public double SaidAt = double.MinValue;

        /// <summary>The best lap of the farmer in each road.</summary>
        public readonly Dictionary<Course, LapTape> Best = new();

        /// <summary>The other players that race too, and the race to which this one has been called.</summary>
        public Party? Party;
        public Party.Invitation? Call;

        public Course Course => Courses[Pick];

        public void Say(string what) => (Said, SaidAt) = (what, Clock);
    }

    private static readonly PerScreen<Seat?> On = new();
    private static readonly PerScreen<HashSet<string>> Shared = new(() => new HashSet<string>(StringComparer.Ordinal));

    /// <summary>The kart of the farmer is driven by the cloud: only to look at a race, for tests.</summary>
    internal static bool DrivesItself;

    internal static bool IsOn => On.Value != null;

    internal static Seat? Current => On.Value;

    /// <summary>The key that says yes to a race of another player.</summary>
    internal static string JoinKey => KeyLabel.Of(TogetherOptions.Current.KartKey);

    /// <summary>To the race of another player who has just called for one here, if there is any.</summary>
    internal static bool Join() => Party.Open(Game1.currentLocation) != null && Start();

    internal static bool HidesMap => On.Value is { Stage: >= Stage.Loading };

    /// <summary>Whether one could race here: any place under the sky will do.</summary>
    internal static bool CanStart(GameLocation? place) => FlightHost.Enabled && place is { IsOutdoors: true, Map: not null } && !Game1.eventUp && !Game1.isFestival();

    // ------------------------------------------------------------------ starting
    internal static bool Start()
    {
        Farmer me = Game1.player;
        if (FlightHost.IsOn || !CanStart(me.currentLocation) || GameHost.IsPlaying || DuoModule.IsBusy || PhotoStudio.Busy || Game1.CurrentEvent != null || Game1.activeClickableMenu != null || Game1.locationRequest != null || Game1.newDay)
            return false;
        if (me.isRidingHorse() || me.IsSitting() || me.UsingTool || me.isEating || me.swimming.Value || me.health <= 0)
            return false;
        NPC? mate = FlightHost.MateOf(me);
        var seat = new Seat { Me = me, Mate = mate, Where = me.currentLocation, Hum = new Hum("kart"), Clouds = SkyDisc.CloudsOf(SkyDisc.Over(me.currentLocation)), Call = Party.Open(me.currentLocation) };
        On.Value = seat;
        if (seat.Call is { } call)
            seat.Party = Party.Join(seat, call);
        Party.Close();
        me.Halt();
        if (mate != null)
        {
            Puppet.Stay(mate, mate.FacingDirection);
            mate.clearTextAboveHead();
            CloudThought.Let(mate.Name);
        }
        FlightHost.HideHud();
        SeasonGame.Say("breathin", 1400, 0.8f);
        return true;
    }

    /// <summary>The curtain is closed: the place is looked at behind it.</summary>
    private static void Set(Seat seat)
    {
        seat.Sky = Archipelago.Now;
        seat.Sky.Wake(seat.Me);
        if (seat.Sky.Of(seat.Where.NameOrUniqueName) is not { } here || Turf.Of(seat.Where) is not { } turf)
        {
            (seat.Failed, seat.Why) = (true, "air.race.none");
            return;
        }
        (seat.Here, seat.Turf) = (here, turf);
        seat.Crew = new Crew(seat.Me, seat.Mate);
        seat.Heavens = new Heavens(seat.Where);
        seat.Me.modData[FlightHost.AwayKey] = seat.Where.NameOrUniqueName;
        Go(seat, Stage.Loading);
        SkyTune.Sing(0);
    }

    private static void Load(Seat seat)
    {
        seat.Closed = 1f;
        seat.Sky.Tick(seat.Here.Plot.Middle, 10);
        if (seat.Here.Failed || seat.Since > LongestWaitMs)
        {
            seat.Failed = true;
            return;
        }
        if (!seat.Turf!.Done && !seat.Turf.Work(6))
            return;
        if (seat.Work == null)
        {
            if (!seat.Sky.IsFresh(seat.Here))
                return;
            Island from = seat.Here.Shown!;
            Turf turf = seat.Turf;
            List<string> champions = Champions(seat);
            // whoever has been called does not choose: the road is the one of the other player
            Track? given = seat.Call is { } call ? Track.Read(seat.Where.NameOrUniqueName, call.Road) : null;
            seat.Work = Task.Run(() => (given != null ? new List<Track> { given } : Surveyor.Find(turf)).ConvertAll(track =>
            {
                var course = new Course(from, turf, track);
                string code = track.Code, who = champions.MinBy(name => DiceOf(name + code))!;
                course.Record = LapTape.Drive(course, who, 1 + DiceOf(who) % (Karts.Count - 1));
                return course;
            }));
        }
        if (!seat.Work.IsCompleted)
            return;
        if (seat.Work.IsFaulted)
        {
            ModEntry.ModMonitor?.Log($"[Air] No road could be drawn in {seat.Where.NameOrUniqueName}: {seat.Work.Exception?.InnerException}", LogLevel.Warn);
            seat.Failed = true;
            return;
        }
        if (seat.Courses.Count == 0)
        {
            seat.Courses.AddRange(seat.Work.Result);
            if (seat.Courses.Count == 0)
            {
                (seat.Failed, seat.Why) = (true, "air.race.none");
                return;
            }
            seat.Pick = seat.Courses.Count / 2;
            foreach (Course course in seat.Courses)
            {
                // it was written with the day before it
                string kept = seat.Me.modData.GetValueOrDefault(LapKey + NumberOf(seat, course), string.Empty);
                if (LapTape.Read(kept[(kept.IndexOf(':') + 1)..]) is { } mine)
                    seat.Best[course] = mine;
            }
        }
        if (seat.ReadyAt < 0)
        {
            if (seat.Since < TitleMs || !seat.Crew.Ready || !seat.Heavens.Ready)
                return;
            seat.ReadyAt = seat.Since;
            Gather(seat, seat.View.Begin()!);
            seat.View.PaintNow();
        }
        if (seat.Since - seat.ReadyAt < TitleLeavesMs)
            return;
        Go(seat, seat.Party != null ? Stage.Gather : Stage.Choose);
        seat.Party?.Arrive();
        SeasonGame.Say("breathout", 1400, 0.8f);
        seat.Tune.Play(RaceTune.WaitCue);
    }

    /// <summary>A number out of a text: always the same one, and from any thread.</summary>
    private static int DiceOf(string text)
    {
        uint dice = 2166136261;
        foreach (char letter in text)
            dice = unchecked((dice ^ letter) * 16777619);
        return (int)(dice % 1_000_003);
    }

    /// <summary>Whoever can hold the record of a road: somebody the farmer knows, or the cloud with the hat when they know nobody yet.</summary>
    private static List<string> Champions(Seat seat)
    {
        List<string> names = Neighbors.Pilots(seat.Me, new HashSet<NPC>()).Select(static who => who.displayName).Distinct().ToList();
        if (names.Count == 0)
            names.Add(I18n.Get("air.race.cloud"));
        return names;
    }

    /// <summary>The road is chosen: whoever is going to race comes to the line.</summary>
    internal static void Begin(Seat seat)
    {
        var racers = new List<Racer>();
        bool isGuest = seat.Party is { IsCaptain: false };
        List<NPC> neighbors = seat.Level == Solo || isGuest ? new List<NPC>() : Neighborhood(seat.Me, seat.Mate).Take(Math.Max(1, Rivals - (seat.Party?.Ready ?? 0))).ToList();
        for (int k = 0; k < neighbors.Count; k++)
        {
            NPC who = neighbors[k];
            var dice = new Random(Game1.hash.GetDeterministicHashCode(who.Name));
            racers.Add(new Racer(who.displayName, who, new Crew(who, null), 1 + (dice.Next(100) + k) % (Karts.Count - 1), Levels[seat.Level] * (0.97f + dice.NextSingle() * 0.05f) - k * 0.008f, dice.NextSingle()));
        }
        var me = new Racer(seat.Me.displayName, null, seat.Crew, 0, 1f, 0.8f) { Paint = OwnKart.Of(seat.Me)?.Paint, Tune = OwnKart.Of(seat.Me)?.Tune ?? 0 };
        if (seat.Party is { } party && (isGuest || party.Begin(racers)))
            racers = party.Muster(racers, me);
        else
        {
            racers.Add(me);                 // the farmer starts from the last row, so there is somebody to overtake
            seat.Party = null;
        }
        (seat.Gold, seat.IsRecord) = (0, false);
        seat.Race = new Race(seat.Course, racers, me, (racer, what) => Hear(seat, racer, what), racer => Pass(seat, racer));
        if (seat.Party is { } others)
            seat.Race.Gifts.Used = others.Tell;
        if (racers.Count == 1)
        {
            if (seat.Course.Record is { Time: > 0f } record)
                seat.Race.Ghosts.Add(record);
            if (seat.Best.GetValueOrDefault(seat.Course) is { } mine)
                seat.Race.Ghosts.Add(mine);
        }
        (seat.Said, seat.Held) = (string.Empty, 0f);
        Go(seat, Stage.Fly);
        SeasonGame.Say("bigSelect");
    }

    /// <summary>Whoever the farmer knows, is awake and is not walking with anybody. Each day others come.</summary>
    internal static List<NPC> Neighborhood(Farmer me, NPC? mate)
    {
        var pictures = new HashSet<NPC>();
        List<string> taken = KeepsakesModule.MyCompanionsHere(me, 9999f).Select(static each => each.Name).ToList();
        if (Game1.timeOfDay >= 2400)
            return new List<NPC>();
        return Neighbors.Pilots(me, pictures)
            .Where(who => !string.Equals(who.Name, mate?.Name, StringComparison.Ordinal) && !taken.Contains(who.Name) && !Relay.IsAway(who) && !who.isSleeping.Value && !who.IsInvisible)
            .OrderBy(static who => new Random(Game1.hash.GetDeterministicHashCode(who.Name) ^ Game1.Date.TotalDays * 6151).NextDouble()).ToList();
    }

    /// <summary>The prize for a place, if there are any left today.</summary>
    /// <param name="worth">How many times the one of a race with karts.</param>
    internal static int Award(Farmer me, int place, int worth = 1)
    {
        int many = Prized(me);
        if (place > Prizes.Length || many >= WithPrize)
            return 0;
        int gold = Prizes[place - 1] * worth;
        me.Money += gold;
        me.modData[PrizeKey] = string.Create(CultureInfo.InvariantCulture, $"{Game1.Date.TotalDays}:{many + 1}");
        return gold;
    }

    // ------------------------------------------------------------------ time
    internal static void NewDay() => Shared.Value.Clear();

    internal static void Tick()
    {
        if (On.Value is not { } seat)
            return;
        double ms = Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds, 0, 50);
        if (seat.Failed || IsBroken(seat))
        {
            bool isFault = seat.Failed;
            Stop(seat);
            if (isFault)
            {
                FlightHost.Unveil(seat.Clouds);
                Game1.addHUDMessage(new HUDMessage(I18n.Get(seat.Why), HUDMessage.error_type));
            }
            return;
        }
        if (seat.Mate != null)
            Puppet.Keep(seat.Mate);
        FlightHost.Freeze(seat.Me);
        seat.Me.forceTimePass = false;
        // a menu waits for nobody, so the race waits for it; and nobody races in a window that is behind another one
        bool away = !Context.IsMultiplayer && DevicePieces.IsAway, waits = (Game1.paused || Game1.activeClickableMenu != null || away) && seat.Party == null;
        float dt = (float)(ms / 1000);
        bool sounds = !waits && seat.Race != null && seat.Stage is Stage.Count or Stage.Run or Stage.Over;
        Racer? kart = sounds ? seat.Race?.Me : null;
        seat.Hum.Step(dt, kart == null ? 0f : 0.55f + kart.Speed / Racer.Top * 0.55f, 0f, kart == null ? 0f : 0.7f);
        seat.Hum.Slide(dt, kart is { Slide: not 0f } ? 1f : kart is { Dizzy: > 0f } ? 0.6f : 0f, kart == null ? 0f : Math.Clamp(kart.Charge / Racer.Big, 0f, 1f));
        seat.Tune.Step(dt, waits ? 0.35f : 1f);
        Turn(seat, waits);
        if (waits)
            return;
        seat.Since += ms;
        seat.Clock += ms;
        if (seat.Leaves && seat.Stage is > Stage.Loading and < Stage.Shutting)
        {
            seat.Tune.Play(null, 2.4f);
            SeasonGame.Say("breathin", 1400, 0.8f);
            Go(seat, Stage.Shutting);
        }
        switch (seat.Stage)
        {
            case Stage.Closing:
                seat.Closed = (float)(seat.Since / ClosingMs);
                if (seat.Since >= ClosingMs)
                    Set(seat);
                return;
            case Stage.Loading:
                Load(seat);
                return;
            case Stage.Choose:
                seat.Closed = MathF.Max(0f, seat.Closed - (float)(ms / OpeningMs));
                break;
            case Stage.Gather:
                seat.Closed = MathF.Max(0f, seat.Closed - (float)(ms / OpeningMs));
                if (seat.Party is not { } party)
                    Go(seat, Stage.Choose);
                else if (party.Many == 0)
                {
                    // nobody has come, or whoever called has gone
                    bool isMine = party.IsCaptain && seat.Call == null;
                    (seat.Party, seat.Call) = (null, null);
                    if (isMine)
                        Begin(seat);
                    else
                        Go(seat, Stage.Choose);
                }
                else if (party.Wait(dt))
                {
                    if (party.IsCaptain)
                        Begin(seat);
                    else
                        seat.Leaves = true;
                }
                break;
            case Stage.Fly:
                seat.Closed = MathF.Max(0f, seat.Closed - (float)(ms / OpeningMs));
                seat.Race!.Step(dt, default, runs: false);
                if (seat.Since >= FlyMs - 450)
                    seat.Tune.Play(null, 2.6f);
                if (seat.Since >= FlyMs)
                {
                    seat.Race.Aim = seat.Aim;
                    seat.Number = -1;
                    seat.Tune.Play(RaceTune.SongCue);
                    Go(seat, Stage.Count);
                }
                break;
            case Stage.Count:
                seat.Race!.Step(dt, default, runs: false);
                seat.Held = !DrivesItself && Read(seat.Race).Gas > 0.5f ? seat.Held + dt : 0f;
                int number = 3 - (int)(seat.Since / CountMs);
                if (number != seat.Number)
                {
                    seat.Number = number;
                    SkyTune.Sing(number > 0 ? 0 : 5);
                }
                if (number <= 0)
                {
                    // whoever presses the gas at the right moment, and not since long ago, starts with a push
                    if (seat.Held is > 0.03f and < 0.55f)
                    {
                        seat.Race.Me.Push = 0.95f;
                        Hear(seat, seat.Race.Me, Mishap.BigBoost);
                    }
                    Go(seat, Stage.Run);
                }
                break;
            case Stage.Run:
                Racer me = seat.Race!.Me;
                if (DrivesItself && me.Gift != Gift.None && (me.Waits -= dt) <= 0f)
                    seat.Race.Gifts.Use(me);
                seat.Race.Step(dt, DrivesItself ? me.Think(seat.Course, seat.Race.Racers, seat.Race.Clock) : Read(seat.Race), runs: true);
                break;
            case Stage.Over:
                seat.Race!.Step(dt, default, runs: true);
                break;
            case Stage.Shutting:
                seat.Closed = (float)(seat.Since / ClosingMs);
                if (seat.Since >= ClosingMs)
                {
                    Leave(seat);
                    return;
                }
                break;
        }
        if (seat.Party is { HasBegun: true } together && seat.Race is { } common)
            together.Step(dt, common);
        seat.Sky.Tick(seat.Here.Plot.Middle, 1.5);
        seat.Heavens.Step(seat.Where, dt);
        if (seat.View.Begin() is not { } scene)
            return;
        Gather(seat, scene);
        seat.View.Paint();
    }

    private static void Gather(Seat seat, Scene scene)
    {
        float clock = (float)(seat.Clock / 1000);
        if (seat.Race is not { } race || seat.Stage is Stage.Loading or Stage.Choose)
        {
            Race.Backdrop(scene, Race.Overlook(seat.Course, seat.View, clock, null, 0f), seat.Course, seat.Sky, seat.Heavens, clock);
            return;
        }
        Lens lens = seat.Stage == Stage.Fly ? Race.Overlook(seat.Course, seat.View, clock, race, (float)(seat.Since / FlyMs)) : race.Look(seat.View);
        race.Gather(scene, lens, seat.Sky, seat.Heavens);
    }

    /// <summary>With the wheel of the mouse, or the right stick, the world is folded and unfolded by hand, and it stays as it is left.</summary>
    private static void Turn(Seat seat, bool waits)
    {
        bool listens = !waits && seat.Race != null && seat.Stage is Stage.Count or Stage.Run or Stage.Over;
        float aim = Unfold(ref seat.Wheel, seat.Race?.Aim ?? 0f, listens);
        if (listens)
            seat.Aim = seat.Race!.Aim = aim;
    }

    /// <summary>How flat somebody wants to see the world now, after what they do with the wheel or the stick.</summary>
    internal static float Unfold(ref int? last, float aim, bool listens)
    {
        int wheel = Game1.input.GetMouseState().ScrollWheelValue, moved = wheel - (last ?? wheel);
        last = wheel;
        if (!listens)
            return aim;
        float tilt = Game1.input.GetGamePadState().ThumbSticks.Right.Y;
        if (MathF.Abs(tilt) > 0.35f)
            aim -= tilt * 0.011f;
        if (moved != 0)
        {
            aim -= Math.Sign(moved) * 0.14f;
            Hum.Once(TradesBook.PageCue, 0.5f, 1300 - (int)(Math.Clamp(aim, 0f, 1f) * 300f), "shwip");
        }
        // close to an end, it is that end
        return aim < 0.08f ? 0f : aim > 0.92f ? 1f : aim;
    }

    /// <summary>
    /// What the farmer does. From behind, up goes ahead and the sides turn; as the map of always, one goes where the key says. The
    /// keys are the ones with which they walk.
    /// </summary>
    private static Rein Read(Race race) => Read(race.Flat, race.Turned, race.Me.Heading);

    /// <param name="flat">How much of the map of always there is in what is seen.</param>
    /// <param name="turned">To where one looks.</param>
    /// <param name="heading">To where the kart looks.</param>
    internal static Rein Read(float flat, float turned, float heading)
    {
        // the others do not wait for whoever has a menu open: the kart goes on by itself until it stops
        if (Game1.activeClickableMenu != null)
            return default;
        KeyboardState keys = Game1.input.GetKeyboardState();
        GamePadState pad = Game1.input.GetGamePadState();
        bool Down(InputButton[] buttons, Keys other, Buttons cross) => Game1.isOneOfTheseKeysDown(keys, buttons) || keys.IsKeyDown(other) || pad.IsButtonDown(cross);
        float x = (Down(Game1.options.moveRightButton, Keys.Right, Buttons.DPadRight) ? 1f : 0f) - (Down(Game1.options.moveLeftButton, Keys.Left, Buttons.DPadLeft) ? 1f : 0f);
        float y = (Down(Game1.options.moveUpButton, Keys.Up, Buttons.DPadUp) ? 1f : 0f) - (Down(Game1.options.moveDownButton, Keys.Down, Buttons.DPadDown) ? 1f : 0f);
        Vector2 stick = TouchReins.Stick(flat) ?? pad.ThumbSticks.Left;
        bool byStick = stick.LengthSquared() > 0.05f;
        if (byStick)
            x = Math.Clamp(stick.X * 1.15f, -1f, 1f);
        bool slides = keys.IsKeyDown(Keys.Space) || keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift) || pad.IsButtonDown(Buttons.RightShoulder) || pad.IsButtonDown(Buttons.LeftShoulder);
        float push = pad.Triggers.Right > 0.2f ? 1f : pad.Triggers.Left > 0.2f ? -1f : 0f;
        if (flat > 0.5f)
        {
            var to = new Vector2(x, byStick ? -stick.Y : -y);
            if (to.LengthSquared() < 0.05f)
                return new Rein(push, 0f, slides);
            float off = MathHelper.WrapAngle(MathF.Atan2(to.X, -to.Y) + turned - heading);
            return new Rein(push < 0f ? -1f : MathF.Abs(off) > 2.2f ? 0.4f : 1f, Math.Clamp(off * 3.2f, -1f, 1f), slides);
        }
        return new Rein(push != 0f ? push : byStick && MathF.Abs(stick.Y) > 0.5f ? MathF.Sign(stick.Y) : y, x, slides);
    }

    // ------------------------------------------------------------------ what happens
    private static void Hear(Seat seat, Racer racer, Mishap what)
    {
        if (seat.Race is not { } race)
            return;
        // what comes out of the clouds is heard when it happens to others too, the less the farther they are
        bool isMe = ReferenceEquals(racer, race.Me);
        float near = isMe ? 1f : what < Mishap.Gift ? 0f : 0.55f - Vector2.Distance(racer.At, race.Me.At) / 40f;
        if (near <= 0.05f)
            return;
        switch (what)
        {
            case Mishap.Bump:
                Hum.Once("woodyHit", 0.7f, 1000);
                race.Motes.Burst(race.SpotOf(racer.At, 0.5f), 7, 3.4f, 0.4f, 0.12f, new[] { Dyes.Of(Dyes.Blond, 4), Dyes.Of(Dyes.Wood, 4) });
                break;
            case Mishap.Gift:
                Hum.Once(Hum.CueOf("pop"), 0.9f * near, 1200, "dwop");
                if (isMe)
                {
                    SkyTune.Sing(5, 0.6f);
                    seat.Say(I18n.Get("air.race.gift." + racer.Gift.ToString().ToLowerInvariant()));
                }
                break;
            case Mishap.Spin:
                Hum.Once(Hum.CueOf("spin"), 0.9f * near, 1200, "clubhit");
                break;
            case Mishap.Bubble:
                Hum.Once("bubbles", 0.8f * near, 1500);
                break;
            case Mishap.Popped:
                Hum.Once(Hum.CueOf("pop"), near, 1500, "dwop");
                break;
            case Mishap.Taxi:
                Hum.Once(Hum.LiftCue, 0.8f * near, 1300, "breathout");
                break;
            case Mishap.Slime:
                Hum.Once("slimeHit", 0.8f * near, 1200);
                break;
            case Mishap.Hen:
                Hum.Once("cluck", near, 1300);
                break;
            case Mishap.Rain:
                Hum.Once("thunder_small", 0.45f * near, 1500);
                break;
            case Mishap.Hop:
                Hum.Once("dwop", 0.45f, 1500);
                break;
            case Mishap.Boost or Mishap.BigBoost:
                Hum.Once(Hum.GustCue, what == Mishap.BigBoost ? 1f : 0.75f, what == Mishap.BigBoost ? 1400 : 1150, "breathout");
                break;
            case Mishap.Rescue:
                Hum.Once("dwop", 0.8f, 900);
                break;
        }
    }

    /// <summary>Somebody has gone over the line.</summary>
    private static void Pass(Seat seat, Racer racer)
    {
        Race race = seat.Race!;
        if (!ReferenceEquals(racer, race.Me))
            return;
        if (race.Racers.Count == 1 && race.Ended is { } lap)
            Keep(seat, race, lap);
        if (racer.Done is not { } time)
        {
            bool isLast = racer.Lap == race.Course.Laps;
            SkyTune.Sing(isLast ? 7 : 5);
            if (isLast)
                seat.Tune.Play(RaceTune.LastCue, 3f);
            return;
        }
        seat.Tune.Play(RaceTune.HomeCue, 3f);
        string key = BestKey + NumberOf(seat, race.Course);
        seat.IsRecord = !(BestOf(seat.Me, key) is { } best && best <= time);
        if (seat.IsRecord && !DrivesItself)
            seat.Me.modData[key] = time.ToString("0.00", CultureInfo.InvariantCulture);
        int place = race.PlaceOf(racer);
        if (race.Racers.Count > 1 && !DrivesItself)
            seat.Gold = Award(seat.Me, place);
        Go(seat, Stage.Over);
        if (!TogetherOptions.Current.FlightMusic)
            SeasonGame.Say(place == 1 ? "reward" : "yoba", 1200, 0.8f);
    }

    /// <summary>
    /// A lap against the clock. The best one is kept, and from then on it is raced against; and whoever is faster than the neighbor
    /// who has the record gets something for it, once.
    /// </summary>
    private static void Keep(Seat seat, Race race, LapTape lap)
    {
        string number = NumberOf(seat, race.Course);
        LapTape? old = seat.Best.GetValueOrDefault(race.Course);
        if (old == null || lap.Time < old.Time)
        {
            seat.Best[race.Course] = lap;
            if (old != null)
                race.Ghosts.Remove(old);
            race.Ghosts.Add(lap);
            seat.Say(I18n.Get("air.race.lap.new", new { time = RaceBoard.TimeOf(lap.Time) }));
            if (!DrivesItself)
                Write(seat.Me, LapKey + number, lap.Code);
        }
        if (DrivesItself || race.Course.Record is not { Time: > 0f } record || lap.Time >= record.Time || seat.Me.modData.ContainsKey(CrownKey + number))
            return;
        seat.Me.modData[CrownKey + number] = record.Who;
        seat.Me.Money += CrownGold;
        seat.Gold += CrownGold;
        if (Neighbors.Pilots(seat.Me, new HashSet<NPC>()).FirstOrDefault(who => string.Equals(who.displayName, record.Who, StringComparison.Ordinal)) is { } champion && seat.Me.friendshipData.ContainsKey(champion.Name))
            seat.Me.changeFriendship(CrownFriendship, champion);
        seat.Say(I18n.Get("air.race.lap.crown", new { name = record.Who }));
        Hum.Once("reward", 0.8f, 1200);
    }

    /// <summary>There is room for so many laps: the oldest ones go away. Each one has the day before it.</summary>
    private static void Write(Farmer me, string key, string code)
    {
        static int DayOf(string text) => int.TryParse(text.AsSpan(0, Math.Max(0, text.IndexOf(':'))), out int day) ? day : 0;
        List<string> kept = me.modData.Keys.Where(each => each.StartsWith(LapKey, StringComparison.Ordinal) && each != key).OrderBy(each => DayOf(me.modData[each])).ToList();
        for (int k = 0; k <= kept.Count - LapsKept; k++)
            me.modData.Remove(kept[k]);
        me.modData[key] = string.Create(CultureInfo.InvariantCulture, $"{Game1.Date.TotalDays}:{code}");
    }

    /// <summary>What a road is called when something of it is kept.</summary>
    private static string NumberOf(Seat seat, Course course) => Game1.hash.GetDeterministicHashCode(seat.Where.NameOrUniqueName + course.Track.Code).ToString(CultureInfo.InvariantCulture);

    /// <summary>How many prizes a farmer has got today.</summary>
    private static int Prized(Farmer me)
    {
        string[] parts = me.modData.GetValueOrDefault(PrizeKey, string.Empty).Split(':');
        return parts.Length == 2 && parts[0] == Game1.Date.TotalDays.ToString(CultureInfo.InvariantCulture) && int.TryParse(parts[1], out int many) ? many : 0;
    }

    private static float? BestOf(Farmer me, string key) => me.modData.TryGetValue(key, out string? text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float time) ? time : null;

    /// <summary>The best time of the farmer on the road that is being looked at.</summary>
    internal static float? BestOf(Seat seat) => BestOf(seat.Me, BestKey + NumberOf(seat, seat.Course));

    // ------------------------------------------------------------------ ending
    private static void Go(Seat seat, Stage stage)
    {
        seat.Stage = stage;
        seat.Since = 0;
    }

    private static bool IsBroken(Seat seat) => Game1.newDay || !FlightHost.Enabled || seat.Me.health <= 0 || Game1.eventUp || Game1.locationRequest != null || !ReferenceEquals(Game1.currentLocation, seat.Where);

    /// <summary>Back on the map, whoever went along has something to say about it.</summary>
    private static void Leave(Seat seat)
    {
        Stop(seat);
        FlightHost.Unveil(seat.Clouds);
        if (seat.Mate is not { } mate || seat.Race is not { Me.Done: not null } race)
            return;
        int place = race.PlaceOf(race.Me);
        ModEntry.ConversationBridge?.ShowCompanionBubble(mate, I18n.Get(place == 1 ? "air.race.mate.won" : place <= 3 ? "air.race.mate.podium" : "air.race.mate.last"), 4200);
        if (Shared.Value.Add(mate.Name) && seat.Me.friendshipData.ContainsKey(mate.Name))
            seat.Me.changeFriendship(20, mate);
    }

    /// <summary>Everything goes back to how it was.</summary>
    private static void Stop(Seat seat)
    {
        On.Value = null;
        seat.Party?.Goodbye();
        DrivesItself = false;
        seat.Hum.Stop();
        seat.Tune.Stop();
        seat.View.Dispose();
        seat.Me.modData.Remove(FlightHost.AwayKey);
        FlightHost.Release(seat.Me);
        if (seat.Mate != null)
            Puppet.Let(seat.Mate);
        FlightHost.ShowHud();
    }

    internal static void Forget()
    {
        if (On.Value is { } seat)
            Stop(seat);
        On.ResetAllScreens();
        Shared.ResetAllScreens();
        Party.Forget();
        Karts.Forget();
        Toys.Forget();
    }

    // ------------------------------------------------------------------ the buttons
    /// <summary>A button while somebody races. True when nobody else has to hear it; the ones with which one drives are not touched.</summary>
    internal static bool Press(SButton button)
    {
        if (On.Value is not { } seat || Game1.activeClickableMenu != null)
            return false;
        if (PhoneScreen.IsTap(button))
        {
            // without a keyboard, a finger does what the keys do; the one that drives is left alone
            button = seat.Stage switch
            {
                Stage.Choose => TouchReins.Picking(),
                Stage.Gather or Stage.Over => TouchReins.Waiting(),
                _ => TouchReins.Driving()
            };
            if (button == SButton.None)
                return false;
        }
        bool isMenu = FlightHost.Is(button, Game1.options.menuButton) || button is SButton.Escape or SButton.ControllerB or SButton.ControllerStart or SButton.ControllerBack;
        bool isYes = button.IsActionButton() || button is SButton.Enter or SButton.Space or SButton.ControllerA;
        if (isMenu)
        {
            if (seat.Stage == Stage.Gather && seat.Party is { IsCaptain: true } called)
            {
                called.Goodbye();
                seat.Party = null;                  // back to the roads
            }
            else if (seat.Stage is Stage.Choose or Stage.Gather or Stage.Over)
                seat.Leaves = true;
            else if (seat.Stage is Stage.Count or Stage.Run)
                Game1.activeClickableMenu = new ConfirmationDialog(I18n.Get("air.race.leave"), _ =>
                {
                    seat.Leaves = true;
                    Game1.exitActiveMenu();
                });
            return true;
        }
        if (seat.Stage == Stage.Choose)
        {
            int way = FlightHost.Is(button, Game1.options.moveRightButton) || button is SButton.Right or SButton.DPadRight or SButton.LeftThumbstickRight ? 1
                : FlightHost.Is(button, Game1.options.moveLeftButton) || button is SButton.Left or SButton.DPadLeft or SButton.LeftThumbstickLeft ? -1 : 0;
            int level = FlightHost.Is(button, Game1.options.moveUpButton) || button is SButton.Up or SButton.DPadUp or SButton.LeftThumbstickUp ? 1
                : FlightHost.Is(button, Game1.options.moveDownButton) || button is SButton.Down or SButton.DPadDown or SButton.LeftThumbstickDown ? -1 : 0;
            if (way != 0 && seat.Courses.Count > 1)
            {
                seat.Pick = (seat.Pick + way + seat.Courses.Count) % seat.Courses.Count;
                SeasonGame.Say("shwip", 1200, 0.7f);
            }
            if (level != 0 && Math.Clamp(seat.Level + level, Solo, Levels.Length - 1) is var next && next != seat.Level)
            {
                seat.Level = next;
                SeasonGame.Say("smallSelect", 1000 + next * 250, 0.8f);
            }
            if (isYes && seat.Closed < 0.5f)
            {
                seat.Party = Party.Call(seat, seat.Course.Track.Code);
                if (seat.Party == null)
                    Begin(seat);
                else
                {
                    Go(seat, Stage.Gather);
                    SeasonGame.Say("bigSelect");
                }
            }
            return true;
        }
        if (seat.Stage == Stage.Gather)
        {
            // whoever has called does not have to wait for everybody
            if (isYes && seat.Party is { IsCaptain: true } && seat.Since > 600)
                Begin(seat);
            return true;
        }
        if (seat.Stage == Stage.Over && isYes && seat.Since > 900)
        {
            if (seat.Call != null)
            {
                seat.Leaves = true;                 // the roads are chosen by whoever called
                return true;
            }
            seat.Party?.Goodbye();
            seat.Party = null;
            seat.Race = null;
            seat.Tune.Play(RaceTune.WaitCue, 1.6f);
            Go(seat, Stage.Choose);
            SeasonGame.Say("bigSelect");
            return true;
        }
        if (seat.Race is { } race && seat.Stage is Stage.Count or Stage.Run or Stage.Over)
        {
            if (button is SButton.V or SButton.ControllerY)
            {
                seat.Aim = race.Aim = race.Aim > 0.5f ? 0f : 1f;
                Hum.Once(TradesBook.PageCue, 0.8f, race.Aim > 0.5f ? 1000 : 1300, "shwip");
                Hum.Once(Hum.GustCue, 0.6f, race.Aim > 0.5f ? 1000 : 1350, "breathout");
                return true;
            }
            if (seat.Stage == Stage.Run && (button.IsUseToolButton() || button.IsActionButton() || button is SButton.ControllerA or SButton.ControllerX))
            {
                race.Gifts.Use(race.Me);
                return true;
            }
            if (button is SButton.R or SButton.RightStick && seat.Stage == Stage.Run)
            {
                race.Me.Rescue(race.Course);
                Hear(seat, race.Me, Mishap.Rescue);
                return true;
            }
        }
        return button.IsActionButton() || button.IsUseToolButton() || FlightHost.Is(button, Game1.options.journalButton) || FlightHost.Is(button, Game1.options.mapButton) || FlightHost.Is(button, Game1.options.emoteButton)
            || FlightHost.Is(button, Game1.options.toolbarSwap) || button is SButton.ControllerA or SButton.ControllerY or SButton.RightStick;
    }

    // ------------------------------------------------------------------ drawing
    internal static void DrawAbove(SpriteBatch b)
    {
        if (On.Value is not { Stage: >= Stage.Choose, Failed: false } seat || Game1.game1.takingMapScreenshot)
            return;
        try
        {
            seat.View.Draw(b);
        }
        catch (Exception ex)
        {
            seat.Failed = true;
            ModEntry.ModMonitor?.Log($"[Air] The race could not be drawn, so it ends here: {ex}", LogLevel.Warn);
        }
    }

    internal static void DrawSigns(SpriteBatch b)
    {
        if (On.Value is not { } seat || Game1.game1.takingMapScreenshot)
            return;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (seat.Stage == Stage.Loading)
        {
            seat.Crew.Sketch(b);
            GameBoard.Curtain(b, seat.Clouds, 1f, now);
            RaceBoard.Title(b, seat, seat.ReadyAt < 0 ? 99999 : TitleLeavesMs - (seat.Since - seat.ReadyAt), now);
            return;
        }
        if (seat.Stage > Stage.Loading)
            RaceBoard.Draw(b, seat, now);
        GameBoard.Curtain(b, seat.Clouds, Math.Clamp(seat.Closed, 0f, 1f), now);
    }
}
