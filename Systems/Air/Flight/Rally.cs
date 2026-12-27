using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>Somebody who takes part in a race in the air.</summary>
internal sealed class Pilot
{
    public string Name = string.Empty;

    /// <summary>The neighbor who flies it, or the player of another computer; neither of them for the farmer of this one.</summary>
    public NPC? Who;
    public long Friend;

    /// <summary>The plane, when it is this computer that flies it, and how it is seen by the others.</summary>
    public Flyer? Flyer;
    public Wing? Wing;

    /// <summary>How fast they are against the plane of the farmer, and by which part of the rings they like to go.</summary>
    public float Pace = 1f;
    public Vector2 Taste;

    /// <summary>The ring that they have to cross now, how far they have gone and when they arrived.</summary>
    public int Next;
    public float Gone;
    public float? Done;

    /// <summary>Where they were when they were called, and where they wait for the start.</summary>
    public Vector3 From, Spot;
    public float FromHeading, FromSpeed;

    /// <summary>They were already up there, on their own.</summary>
    public bool WasUp;

    public Vector3 At => Flyer?.At ?? Wing?.Pose.At ?? Spot;
}

/// <summary>A race as somebody flew it, to be raced against: where the plane was each half a second, counted from the first ring.</summary>
internal sealed class SkyTape
{
    private const float Every = 0.5f, Fine = 4f, Reach = 512f;
    private const int Longest = 560;

    private readonly List<Vector3> _spots = new();

    public string Plane = string.Empty;
    public Paint Paint;
    public float Time;

    public void Note(float time, Vector3 off)
    {
        while (_spots.Count < Longest && time >= _spots.Count * Every)
            _spots.Add(off);
    }

    /// <summary>Where it was at that moment; nothing when it had already arrived.</summary>
    public Vector3? At(float time)
    {
        float at = time / Every;
        int k = (int)at;
        if (at < 0f || k + 1 >= _spots.Count)
            return null;
        return Vector3.CatmullRom(_spots[Math.Max(0, k - 1)], _spots[k], _spots[k + 1], _spots[Math.Min(_spots.Count - 1, k + 2)], at - k);
    }

    public string Code
    {
        get
        {
            StringBuilder text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"{Time:0.00}|{Plane}:{Paint.Main},{Paint.Trim},{Paint.Extra}|"));
            foreach (Vector3 spot in _spots)
            {
                foreach (float part in new[] { spot.X, spot.Y, spot.Z })
                {
                    int all = Math.Clamp((int)MathF.Round((part + Reach) * Fine), 0, 4095);
                    text.Append(Track.Letters[all >> 6]).Append(Track.Letters[all & 63]);
                }
            }
            return text.ToString();
        }
    }

    public static SkyTape? Read(string? text)
    {
        string[] part = (text ?? string.Empty).Split('|');
        if (part.Length != 3 || !float.TryParse(part[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float time) || time <= 0f)
            return null;
        string[] look = part[1].Split(':', ',');
        var tape = new SkyTape { Time = time, Plane = look[0] };
        if (look.Length >= 3 && int.TryParse(look[1], out int main) && int.TryParse(look[2], out int trim) && main >= 0 && main < Dyes.Count && trim >= 0 && trim < Dyes.Count)
            tape.Paint = new Paint(main, trim, Paint.Clean(Fleet.Number(look, 3)));
        else
            tape.Paint = Fleet.Of(look[0]).Fresh;
        int at = 0;
        float Next()
        {
            int all = Math.Max(0, Track.Letters.IndexOf(part[2][at])) << 6 | Math.Max(0, Track.Letters.IndexOf(part[2][at + 1]));
            at += 2;
            return all / Fine - Reach;
        }
        while (at + 6 <= part[2].Length && tape._spots.Count < Longest)
            tape._spots.Add(new Vector3(Next(), Next(), Next()));
        return tape;
    }
}

/// <summary>
/// A race in the air, in the same sky in which one flies: everybody comes to the start, a cloud holds them while somebody counts to
/// three, and then through the rings. Each ring gives a push and some wind; whoever misses one gets the wind in the face.
/// </summary>
internal sealed class Rally
{
    internal enum Stage { Line, Count, Run, Over }

    /// <summary>Against the clock and against how one flew the best time; the other levels are the ones of the karts.</summary>
    public const int Solo = RaceHost.Solo;

    /// <summary>How fast the neighbors are, for each of the three levels, against the pace of the plane of the farmer.</summary>
    private static readonly float[] Levels = { 1.02f, 1.14f, 1.27f };

    /// <summary>How long the board with who has arrived is seen, and how long one waits for another player who does not come to the line, in seconds.</summary>
    public const float BoardTime = 11f, LongestWait = 12f;

    /// <summary>How far aside of a ring one still goes by it: from farther it is only somebody who has got lost.</summary>
    private const float Aside = 46f;

    private const string TapeKey = "juxxan.valleybuddies/SkyRace/", DuelKey = "juxxan.valleybuddies/Duels/";
    private const int TapesKept = 8;

    /// <summary>The plane of the farmer is flown by the cloud: only to look at a race, for tests.</summary>
    internal static bool DrivesItself;

    private readonly Trip _trip;
    private readonly SkyTape _tape = new();
    private readonly float _comes;
    private float _held, _settled, _swing;
    private int _number = -1;
    private bool _isTouched, _isLast;

    public readonly RingCourse Course;
    public readonly int Level;
    public readonly Pilot Me;
    public readonly List<Pilot> All;

    /// <summary>The same pilots, from the first to the last.</summary>
    public readonly List<Pilot> Order;

    /// <summary>The place to which a challenge goes.</summary>
    public readonly string? To;

    /// <summary>The player of another computer against whom one races; whether they are already on the line, and whether they have gone away.</summary>
    public readonly long Friend;
    public bool FriendIsReady, FriendHasLeft;

    /// <summary>How one flew the best time on this way.</summary>
    public readonly SkyTape? Best;

    public Stage Now { get; private set; }

    /// <summary>Seconds since this moment of the race began, and seconds of the race.</summary>
    public float Since { get; private set; }
    public float Time { get; private set; }

    /// <summary>What has just happened to the farmer: crossed or missed, and how long ago.</summary>
    public bool Missed { get; private set; }
    public float Told { get; private set; } = 99f;

    /// <summary>How many rings have been crossed one after the other, and how many in all.</summary>
    public int Row { get; private set; }
    public int Crossed { get; private set; }

    public bool IsRecord { get; private set; }
    public int Gold { get; set; }

    public bool IsOver => Now == Stage.Over && Since > BoardTime;

    /// <summary>Everybody has to be still: nobody flies yet.</summary>
    public bool Holds => Now is Stage.Line or Stage.Count;

    public bool IsInPlace => Now > Stage.Line || Since >= _comes;

    public bool IsLastPart => Me.Next >= Course.Total - Math.Max(2, Course.Rings.Count / 4);

    public Rally(Trip trip, RingCourse course, int level, List<Pilot> others, string? to = null, long friend = 0, bool isRight = false)
    {
        (_trip, Course, Level, To, Friend) = (trip, course, level, to, friend);
        Flyer mine = trip.Plane;
        Me = new Pilot { Name = trip.Me.displayName, Flyer = mine };
        All = new List<Pilot>(others);
        All.Insert(friend != 0 ? isRight ? 1 : 0 : others.Count / 2, Me);
        Order = new List<Pilot>(All);
        (_tape.Plane, _tape.Paint) = (mine.Plane.Id, trip.Paint);
        if (course.IsLoop)
            Best = ReadBest(trip.Me, course);
        var ahead = new Vector2(MathF.Sin(course.Heading), -MathF.Cos(course.Heading));
        var side = new Vector3(-ahead.Y, ahead.X, 0f);
        for (int k = 0; k < All.Count; k++)
        {
            Pilot pilot = All[k];
            float lane = k - (All.Count - 1) / 2f;
            pilot.Spot = course.Start + side * (lane * 7.5f) - new Vector3(ahead, 0f) * (MathF.Abs(lane) * 1.6f);
            if (pilot.Flyer is not { } flyer)
                continue;
            if (pilot.Who != null && !pilot.WasUp)
            {
                // the ones who come only for this come from behind the clouds, each one by their side
                flyer.Settle(pilot.Spot + side * (MathF.Sign(lane) * (46f + 12f * MathF.Abs(lane))) - new Vector3(ahead, 0f) * 60f + new Vector3(0f, 0f, 10f), course.Heading, 0f, 0f, 1f, 0f);
                flyer.Speed = flyer.Plane.Pace;
            }
            (pilot.From, pilot.FromHeading, pilot.FromSpeed) = (flyer.At, flyer.Heading, flyer.Speed);
        }
        _comes = Math.Clamp(Vector3.Distance(Me.From, Me.Spot) / 20f, 3.4f, 7f);
        (trip.Course, trip.Tour, trip.Goal) = (null, null, null);
    }

    /// <summary>The planes of the neighbors who take part in it.</summary>
    public IEnumerable<Wing> Wings => All.Where(static each => each.Wing != null).Select(static each => each.Wing!);

    /// <summary>Where somebody is now: 1 is the first.</summary>
    public int PlaceOf(Pilot pilot) => Order.IndexOf(pilot) + 1;

    /// <summary>Whether a neighbor takes part in it, so they are nowhere else.</summary>
    public bool IsUp(NPC who) => All.Exists(each => ReferenceEquals(each.Who, who) || ReferenceEquals(each.Wing?.Crew.Mate, who));

    // ------------------------------------------------------------------ before the start
    /// <summary>The way to the line, and the count: the clouds hold the planes.</summary>
    public void Hold(float dt)
    {
        Since += dt;
        Settle(dt);
        float t = Now == Stage.Line ? Math.Clamp(Since / _comes, 0f, 1f) : 1f;
        foreach (Pilot pilot in All)
        {
            if (pilot.Flyer != null)
                Come(pilot, t, dt);
        }
        if (Now == Stage.Line)
        {
            if (Since < _comes || Friend != 0 && !FriendIsReady && !FriendHasLeft && Since < _comes + LongestWait)
                return;
            Go(Stage.Count);
            _trip.Tell(Tiding.Counts);
        }
        int number = 3 - (int)(Since * 1000 / RaceTune.TwoBeats);
        if (number != _number)
        {
            _number = number;
            _trip.Tell(number > 0 ? Tiding.Count : Tiding.Starts);
        }
        if (number > 0)
            return;
        // whoever asks for the wind at the right moment, and not since long ago, starts with a push
        Me.Flyer!.Speed = Me.Flyer.Plane.Pace * 0.55f;
        if (_held is > 0.03f and < 0.55f)
        {
            Me.Flyer.Push = 1.4f;
            _trip.Tell(Tiding.GoodStart);
        }
        foreach (Pilot pilot in All)
        {
            if (pilot.Who != null && pilot.Flyer != null)
                pilot.Flyer.Speed = pilot.Flyer.Plane.Pace * 0.55f;
        }
        Go(Stage.Run);
    }

    /// <summary>What the farmer asks for while a cloud holds the plane.</summary>
    public void Listen(in Stick stick, float dt) => _held = stick.Blow && Now == Stage.Count ? _held + dt : 0f;

    /// <summary>A curve that begins as the plane was going and ends still, looking at the first ring.</summary>
    private void Come(Pilot pilot, float t, float dt)
    {
        Flyer me = pilot.Flyer!;
        float u = t * t * (3f - 2f * t), pull = MathF.Min(pilot.FromSpeed, 16f) * _comes, clock = _trip.Clock + pilot.Spot.X;
        Vector3 leaves = new Vector3(MathF.Sin(pilot.FromHeading), -MathF.Cos(pilot.FromHeading), 0f) * pull, arrives = new Vector3(MathF.Sin(Course.Heading), -MathF.Cos(Course.Heading), 0f) * 14f;
        Vector3 at = pilot.From * (1f - u) + pilot.Spot * u + leaves * (t * (1f - t) * (1f - t)) + arrives * (t * t * (t - 1f));
        at.Z = MathF.Max(at.Z, _trip.Sky.TopAt(at.X, at.Y) + me.Legs + 1f) + MathF.Sin(clock * 2.4f) * 0.12f * t;
        Vector3 way = at - me.At;
        float heading = t < 0.86f && way.X * way.X + way.Y * way.Y > 0.0009f ? MathF.Atan2(way.X, -way.Y) : Course.Heading, off = MathHelper.WrapAngle(heading - me.Heading);
        float turned = me.Heading + off * Flyer.Ease(dt, 3.6f);
        me.Settle(at, MathHelper.WrapAngle(turned), 0.05f * t, Math.Clamp(off * 0.9f, -0.6f, 0.6f) * (1f - t) + MathF.Sin(clock * 1.9f) * 0.04f * t, dt, 34f - 6f * t);
        me.Speed = 0f;
        if (t > 0.72f && _trip.Motes.Any < dt * 9f)
            _trip.Motes.Puff(at - new Vector3(0f, 0f, me.Legs + 0.5f), 1, 2.2f, 0.34f);
        Show(pilot);
    }

    private static void Show(Pilot pilot)
    {
        if (pilot.Wing != null && pilot.Flyer != null)
            (pilot.Wing.Pose, pilot.Wing.Prop) = (pilot.Flyer.Pose, pilot.Flyer.Prop);
    }

    /// <summary>When the islands on the way are seen better, the rings that are far away find their height.</summary>
    private void Settle(float dt)
    {
        if ((_settled += dt) < 1.2f)
            return;
        _settled = 0f;
        // two that race on two computers have to have the same rings
        if (Friend == 0)
            Course.Settle(_trip.Sky, _trip.Plane.At);
    }

    private void Go(Stage stage) => (Now, Since) = (stage, 0f);

    // ------------------------------------------------------------------ the race
    /// <summary>What the farmer does, or what the cloud would do for them.</summary>
    /// <remarks>While they look at the board of the end the plane flies on its own, until somebody touches the controls.</remarks>
    public Stick Mine(in Stick stick)
    {
        if (Now == Stage.Over && !_isTouched && (MathF.Abs(stick.Turn) > 0.3f || MathF.Abs(stick.Rise) > 0.3f) && Since > 1.2f)
            (_isTouched, Since) = (true, MathF.Max(Since, BoardTime - 3f));
        return DrivesItself || Now == Stage.Over && !_isTouched ? Steer(Me, _trip.Plane, Now == Stage.Run) : stick;
    }

    /// <summary>A step of the race, once the plane of the farmer has made its own.</summary>
    public void Step(float dt, Vector3 before)
    {
        Since += dt;
        Told += dt;
        Time += dt;
        Settle(dt);
        if (Me.Done == null)
        {
            _tape.Note(Time, _trip.Plane.At - Course.Rings[0].At);
            Cross(Me, before, _trip.Plane.At);
        }
        // not everybody can pay for the fastest plane: the wind helps the player who is behind
        if (Friend != 0 && Me.Done == null && All.Exists(each => each.Friend != 0 && each.Gone > Me.Gone + 12f))
            _trip.Plane.Wind = MathF.Min(1f, _trip.Plane.Wind + dt * 0.16f);
        foreach (Pilot pilot in All)
        {
            if (pilot.Who == null || pilot.Flyer is not { } me)
                continue;
            Vector3 from = me.At;
            Stick stick = Steer(pilot, me, false);
            foreach (Pilot other in All)
            {
                // nobody goes through anybody
                Vector3 off = me.At - other.At;
                if (!ReferenceEquals(other, pilot) && off.LengthSquared() < 30f)
                    stick = stick with { Rise = Math.Clamp(stick.Rise + (off.Z >= 0f ? 0.5f : -0.5f), -1f, 1f) };
            }
            me.Step(dt, stick, _trip.Sky.TopAt(me.At.X, me.At.Y), _trip.Clock + pilot.Spot.X);
            // whoever is far ahead looks back now and then, and whoever is far behind hurries
            // the neighbors measure themselves with the plane as it comes from the catalog: what was made in the workshop is an advantage
            float pace = Fleet.Of(_trip.Plane.Plane.Id).Pace * pilot.Pace * (1f + Math.Clamp((Me.Gone - pilot.Gone) / 90f, -1f, 1f) * 0.07f) * MathF.Min(1f, 0.55f + Time * 0.28f);
            if (Me.Done != null && pilot.Done != null)
                pace *= 0.8f;
            me.Speed += (pace - me.Speed) * Flyer.Ease(dt, 2.6f);
            Show(pilot);
            if (pilot.Done == null)
                Cross(pilot, from, me.At);
        }
        Order.Sort(static (a, b) => a.Done is { } x ? b.Done is { } y ? x.CompareTo(y) : -1 : b.Done != null ? 1 : b.Gone.CompareTo(a.Gone));
    }

    /// <summary>Whether a plane has just gone through its ring, or by it.</summary>
    private void Cross(Pilot pilot, Vector3 a, Vector3 b)
    {
        pilot.Gone = Course.GoneAt(pilot.Next, b);
        if (pilot.Next >= Course.Total)
            return;
        Ring ring = Course.At(pilot.Next);
        Vector2 way = ring.Way;
        float before = Vector2.Dot(new Vector2(a.X - ring.At.X, a.Y - ring.At.Y), way), after = Vector2.Dot(new Vector2(b.X - ring.At.X, b.Y - ring.At.Y), way);
        if (before >= 0f || after < 0f)
            return;
        Vector3 at = Vector3.Lerp(a, b, before / (before - after)) - ring.At;
        float aside = at.Length();
        if (aside > Aside)
            return;
        bool isMe = ReferenceEquals(pilot, Me), isThrough = aside <= ring.Radius + 0.7f;
        pilot.Next++;
        if (isMe)
        {
            bool wasLast = _isLast;
            _isLast = IsLastPart;
            Feel(ring, isThrough);
            if (_isLast && !wasLast && pilot.Next < Course.Total)
                _trip.Tell(Tiding.LastPart);
        }
        if (pilot.Next < Course.Total)
            return;
        pilot.Done = Time;
        pilot.Gone = Course.Length;
        if (isMe)
            Arrive();
    }

    /// <summary>What a ring does to whoever goes through it, and to whoever does not.</summary>
    private void Feel(Ring ring, bool isThrough)
    {
        Flyer me = _trip.Plane;
        (Missed, Told) = (!isThrough, 0f);
        if (!isThrough)
        {
            Row = 0;
            (me.Push, me.Drag) = (0f, 1.3f);
            _trip.Tell(Tiding.MissedRing);
            return;
        }
        Row++;
        Crossed++;
        me.Push = MathF.Max(me.Push, ring.IsGold ? 1.5f : 0.85f);
        me.Wind = MathF.Min(1f, me.Wind + (ring.IsGold ? 1f : 0.17f));
        Span<uint> tones = stackalloc uint[] { Dyes.Of(Dyes.White, 5), ring.IsGold ? Dyes.Of(Dyes.Gold, 5) : Dyes.Of(Dyes.Cloud, 5), Dyes.Of(Dyes.Gold, 4) };
        _trip.Motes.Burst(me.At, ring.IsGold ? 46 : 22, 9f, 0.8f, 0.2f, tones, 2f);
        _trip.Tell(ring.IsGold ? Tiding.GoldRing : Tiding.CrossedRing);
    }

    private void Arrive()
    {
        Go(Stage.Over);
        Order.Sort(static (a, b) => a.Done is { } x ? b.Done is { } y ? x.CompareTo(y) : -1 : b.Done != null ? 1 : b.Gone.CompareTo(a.Gone));
        _tape.Time = Time;
        if (Course.IsLoop && !DrivesItself)
            Keep();
        _trip.Tell(Tiding.Arrived);
    }

    /// <summary>What somebody does with the controls to go through the rings.</summary>
    private Stick Steer(Pilot pilot, Flyer me, bool hurries)
    {
        Ring ring = Course.At(Math.Min(pilot.Next, Course.Total - 1));
        if (pilot.Done != null && Course.IsLoop)
            ring = Course.At(pilot.Next + (int)((Time - pilot.Done.Value) / 3.2f));
        var side = new Vector3(-ring.Way.Y, ring.Way.X, 0f);
        Vector3 goal = ring.At + (side * pilot.Taste.X + Vector3.UnitZ * pilot.Taste.Y) * (ring.Radius * 0.55f);
        float away = Vector2.Distance(new Vector2(goal.X, goal.Y), new Vector2(me.At.X, me.At.Y));
        // near a ring they already look at the next one
        if (pilot.Next + 1 < Course.Total && away < 13f)
        {
            Vector3 then = Course.At(pilot.Next + 1).At;
            goal += Vector3.Normalize(then - goal) * (13f - away) * 0.9f;
        }
        else if (pilot.Done != null && !Course.IsLoop)
        {
            // it is over: a wide turn around the last ring
            _swing += 0.004f;
            goal = ring.At + new Vector3(MathF.Cos(_swing + pilot.Spot.X) * 26f, MathF.Sin(_swing + pilot.Spot.X) * 26f, 6f);
        }
        float dx = goal.X - me.At.X, dy = goal.Y - me.At.Y, off = MathHelper.WrapAngle(MathF.Atan2(dx, -dy) - me.Heading);
        float climb = MathF.Atan2(goal.Z - me.At.Z, MathF.Max(5f, MathF.Sqrt(dx * dx + dy * dy)));
        (float s, float c) = MathF.SinCos(me.Heading);
        float over = 0f;
        for (int k = 0; k < 3; k++)
            over = MathF.Max(over, _trip.Sky.TopAt(me.At.X + s * k * 6f, me.At.Y - c * k * 6f));
        float rise = me.At.Z < over + 2.4f ? 0.8f : Math.Clamp(climb * 2.3f, -0.9f, 1f);
        return new Stick(Math.Clamp(off * 2.4f, -1f, 1f), rise, hurries && me.Wind > 0.35f && MathF.Abs(off) < 0.3f);
    }

    // ------------------------------------------------------------------ what is kept
    private static string NumberOf(RingCourse course) => TapeKey + course.Code;

    /// <summary>The best flight of a farmer on a way. It is written with the day before it.</summary>
    public static SkyTape? ReadBest(Farmer me, RingCourse course)
    {
        string kept = me.modData.GetValueOrDefault(NumberOf(course), string.Empty);
        return SkyTape.Read(kept[(kept.IndexOf('#') + 1)..]);
    }

    private void Keep()
    {
        IsRecord = Best == null || Time < Best.Time;
        if (!IsRecord)
            return;
        Farmer me = _trip.Me;
        static int DayOf(string text) => int.TryParse(text.AsSpan(0, Math.Max(0, text.IndexOf('#'))), out int day) ? day : 0;
        string mine = NumberOf(Course);
        List<string> kept = me.modData.Keys.Where(each => each.StartsWith(TapeKey, StringComparison.Ordinal) && each != mine).OrderBy(each => DayOf(me.modData[each])).ToList();
        for (int k = 0; k <= kept.Count - TapesKept; k++)
            me.modData.Remove(kept[k]);
        me.modData[mine] = string.Create(CultureInfo.InvariantCulture, $"{Game1.Date.TotalDays}#{_tape.Code}");
    }

    /// <summary>How many challenges the farmer has won and lost against a neighbor.</summary>
    public static (int Won, int Lost) DuelsWith(Farmer me, string name)
    {
        string[] part = me.modData.GetValueOrDefault(DuelKey + name, string.Empty).Split(':');
        return part.Length == 3 && int.TryParse(part[0], out int won) && int.TryParse(part[1], out int lost) ? (won, lost) : (0, 0);
    }

    /// <returns>Whether it is the first one of the day against that neighbor.</returns>
    public static bool KeepDuel(Farmer me, string name, bool isWon)
    {
        (int won, int lost) = DuelsWith(me, name);
        string today = Game1.Date.TotalDays.ToString(CultureInfo.InvariantCulture);
        bool isFirst = !me.modData.GetValueOrDefault(DuelKey + name, string.Empty).EndsWith(":" + today, StringComparison.Ordinal);
        me.modData[DuelKey + name] = string.Create(CultureInfo.InvariantCulture, $"{won + (isWon ? 1 : 0)}:{lost + (isWon ? 0 : 1)}:{today}");
        return isFirst;
    }

    /// <summary>The neighbors of a race: each one with their plane, and with the pace that goes with the level.</summary>
    public static List<Pilot> Invite(IEnumerable<NPC> who, int level)
    {
        var all = new List<Pilot>();
        foreach (NPC npc in who)
        {
            (Plane plane, Paint paint) = Owners.Of(npc);
            var flyer = new Flyer(plane, plane.Model(paint));
            all.Add(Enter(npc, flyer, new Wing(npc.displayName ?? npc.Name, flyer.Model, new Crew(npc, null)), level, all.Count));
        }
        return all;
    }

    /// <summary>A neighbor who takes part with a plane that is already there.</summary>
    public static Pilot Enter(NPC who, Flyer flyer, Wing wing, int level, int which = 0, bool wasUp = false)
    {
        var dice = new Random(Game1.hash.GetDeterministicHashCode(who.Name));
        return new Pilot
        {
            Name = wing.Name, Who = who, Flyer = flyer, Wing = wing, WasUp = wasUp, Taste = new Vector2(dice.NextSingle() * 2f - 1f, dice.NextSingle() * 2f - 1f),
            Pace = Levels[Math.Clamp(level, 0, Levels.Length - 1)] * (0.98f + dice.NextSingle() * 0.04f) - which * 0.012f
        };
    }

    // ------------------------------------------------------------------ to the image
    public void Gather(Scene scene)
    {
        // the ones that come, from the farthest, and the one that has just been crossed, that comes apart
        for (int n = 4; n >= -1; n--)
        {
            int k = Me.Next + n;
            if (k < 0 || k >= Course.Total || n == -1 && Told > 0.6f)
                continue;
            float open = n == -1 ? 1f + Told / 0.6f : n == 4 ? Math.Clamp(Told * 2f, 0f, 1f) : 1f;
            RingCourse.Draw(scene, Course.At(k), open, n == 0);
        }
        foreach (Pilot pilot in All)
        {
            pilot.Wing?.Gather(scene, _trip.Sky, near: 7.5f);
            if (Holds && pilot.Flyer is { } flyer)
                Swarm.Add(Fieldworks.Cushion, new Pose(flyer.At - new Vector3(0f, 0f, flyer.Legs + 0.55f), Course.Heading, 0f, 0f), scene.Lens, 0f, scene.Dots, scale: Grain.Smooth(0.6f, 1f, Now == Stage.Line ? Since / _comes : 1f - MathF.Max(0f, Since - 1.35f)) * 0.8f, around: _trip.Sky.LampAt(flyer.At));
        }
        if (Level == Solo && Best is { } best && Now is Stage.Run && best.At(Time) is { } off)
        {
            Vector3 at = Course.Rings[0].At + off, way = best.At(Time + 0.15f) is { } next ? next - off : new Vector3(Course.At(0).Way, 0f);
            Swarm.Add(Fleet.Of(best.Plane).Model(best.Paint), new Pose(at, MathF.Atan2(way.X, -way.Y), MathF.Atan2(way.Z, MathF.Max(0.1f, MathF.Sqrt(way.X * way.X + way.Y * way.Y))), 0f), scene.Lens, Time * 40f, scene.Dots, ghost: true, near: 7f, far: Wing.Sight);
        }
    }
}
