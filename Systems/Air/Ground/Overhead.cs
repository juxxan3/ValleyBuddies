using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>
/// The neighbors who fly are seen from the ground too. On a day without rain some of them go by low over whoever is walking, with
/// their shadow on the grass and their trail behind them, and shout something; others go by high and small, alone or two together, or
/// draw a heart with smoke; and where there is a strip, somebody may land to stretch their legs. Whoever waves at them gets a roll.
/// </summary>
internal static class Overhead
{
    /// <summary>How many in a day at most, how many of them make noise and how many land; how many minutes there are between them, and one chance in how many every ten minutes.</summary>
    private static (int Many, int Loud, int Visits, int Apart, int OneIn) Most => TogetherOptions.Current.SkyTraffic == TogetherOptions.SkyLots ? (6, 3, 2, 60, 3) : (Now.Quiet, 1, 1, 240, 8);

    /// <summary>How fast they go, in pixels of the map, and how far out of the screen they come from.</summary>
    private const float LowPace = 620f, HighPace = 330f, Beyond = 430f;

    /// <summary>Whoever lands: how long it takes to come down and to leave, in seconds, and from how far it comes.</summary>
    private const float Down = 6.5f, Up = 5.5f, Reach = 1900f;

    private const float RollLasts = 1.15f, HeartLasts = 9f;

    /// <summary>How high it goes: over the head of whoever looks, but still inside a small screen.</summary>
    private static float High => Math.Clamp(Game1.viewport.Height * 0.27f, 200f, 440f);

    internal const int PageWide = 192, PageTall = 208;
    private static readonly Point PageMiddle = new(PageWide / 2, PageTall / 2);

    internal enum Kind { Low, High, Heart, Visit }

    private struct Puff
    {
        public Vector2 At, Fly;
        public float Life, Span, Size, Fall, Grow;
        public Color Color;
        public bool Ball;
    }

    /// <summary>Somebody who goes by.</summary>
    private sealed class Pass
    {
        public Kind Kind;
        public NPC Who = null!;
        public string? Second;
        public GameLocation Place = null!;
        public VoxelModel Model = null!;
        public Crew? Crew;
        public Hum? Hum;

        // its picture is painted again and again somewhere else, and the last one is what is seen
        public readonly Miniature Page = new(PageWide, PageTall, PageMiddle);
        public Task? Work;
        public Texture2D? Picture;
        public float Scale = 1f;

        /// <summary>Where its shadow starts, in pixels of the map, where it goes and how far it is by now.</summary>
        public Vector2 From, Way;
        public float Gone;

        public Strip? Strip;
        public float Stays;

        public Vector2 Shade;
        public float Height, Heading, Pitch, Lean;
        public float RollAt = -1f, RollIn = -1f, Clock;
        public bool Spins = true;

        public CloudNote? Note;
        public bool Called, IsPast, IsSeen, WasTalkedOf, WasHailed;
        public float Shown;

        public readonly Puff[] Puffs = new Puff[420];
        public int NextPuff;
        public float Drops;
        public bool HasPuffs;

        public Vector2 At => Shade - new Vector2(0f, Height);
        public float Roll => RollAt < 0f ? 0f : RollAt / RollLasts is var t ? MathF.Tau * t * t * (3f - 2f * t) : 0f;
        public bool IsGrounded => Kind == Kind.Visit && Height < 8f;
    }

    private sealed class Day
    {
        public int Date = -1, Time, Many, Loud, Visits, Last;

        /// <summary>How many there are at most on a day when they only go by now and then: on many days, nobody.</summary>
        public int Quiet;
        public readonly HashSet<string> Hailed = new(StringComparer.Ordinal);
    }

    private static readonly PerScreen<List<Pass>> On = new(static () => new List<Pass>());
    private static readonly PerScreen<Day> Today = new(static () => new Day());
    private static readonly Random Dice = new();

    // ------------------------------------------------------------------ who, and when
    internal static void Tick(uint tick)
    {
        List<Pass> all = On.Value;
        for (int k = all.Count - 1; k >= 0; k--)
            Step(all[k]);
        if (tick % 30 == 0 && all.Count == 0)
            Look();
    }

    private static Day Now
    {
        get
        {
            Day day = Today.Value;
            if (day.Date == Game1.Date.TotalDays)
                return day;
            (day.Date, day.Time, day.Many, day.Loud, day.Visits, day.Last) = (Game1.Date.TotalDays, Game1.timeOfDay, 0, 0, 0, 0);
            day.Quiet = Dice.Next(5) switch { < 2 => 0, < 4 => 1, _ => 2 };
            day.Hailed.Clear();
            return day;
        }
    }

    /// <summary>Every ten minutes somebody may have had the idea.</summary>
    private static void Look()
    {
        Day day = Now;
        if (day.Time == Game1.timeOfDay)
            return;
        day.Time = Game1.timeOfDay;
        int minutes = Utility.ConvertTimeToMinutes(day.Time);
        (int many, _, _, int apart, int oneIn) = Most;
        if (day.Many >= many || minutes - day.Last < apart && day.Last > 0 || day.Time < 800 || Dice.Next(oneIn) != 0 || !Come())
            return;
        (day.Many, day.Last) = (day.Many + 1, minutes);
    }

    /// <summary>Whether what flies would be seen from here.</summary>
    private static bool IsClear(GameLocation? place) =>
        FlightHost.Enabled && TogetherOptions.Current.SkyTraffic != TogetherOptions.SkyOff && !FlightHost.IsOn && !GameHost.IsOn && !Game1.eventUp && place is { IsOutdoors: true } && !place.IsRainingHere() && !place.IsLightningHere() && !place.IsGreenRainingHere() && !Game1.isStartingToGetDarkOut(place);

    /// <summary>Where somebody could land here, if there is room.</summary>
    private static Strip? Free(GameLocation place) =>
        AirPort.Here(place) is { IsReady: true, IsPost: false } strip && !Strips.IsAside && Berths.At(strip.Place).Count == 0 ? strip : null;

    /// <summary>Somebody of those who are at home goes by. Returns whether there was somebody.</summary>
    /// <param name="name">Who it has to be; anybody if there is no name.</param>
    /// <param name="kind">How: low, high, heart, pair or visit; nothing to leave it to the day.</param>
    internal static bool Come(string? name = null, string? kind = null)
    {
        Farmer me = Game1.player;
        if (On.Value.Count > 0 || !ValleyBuddies.Utilities.Moment.IsFree || !IsClear(me.currentLocation))
            return false;
        var pictures = new HashSet<NPC>();
        List<NPC> pilots = Neighbors.Pilots(me, pictures), home = pilots.Where(who => Neighbors.IsFree(who, pictures.Contains(who))).ToList();
        List<NPC> free = name == null ? home : pilots.Where(who => string.Equals(who.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (free.Count == 0)
            return false;
        Day day = Now;
        Strip? strip = Free(me.currentLocation);
        kind ??= day.Loud >= Most.Loud ? Dice.Next(3) == 0 ? "heart" : "high"
            : strip != null && day.Visits < Most.Visits && Dice.Next(5) < 2 ? "visit"
            : Dice.Next(20) switch { < 9 => "low", < 13 => "pair", < 16 => "heart", _ => "high" };
        NPC who = free[Dice.Next(free.Count)];
        switch (kind)
        {
            case "visit":
                if (strip == null)
                    return false;
                day.Loud++;
                day.Visits++;
                Visit(me, who, strip);
                break;
            case "high":
            case "heart":
                Cross(me, who, kind == "heart" ? Kind.Heart : Kind.High, null);
                break;
            default:
                day.Loud++;
                Pass first = Cross(me, who, Kind.Low, null);
                if (kind == "pair" && home.Where(each => each.Name != first.Second && !ReferenceEquals(each, who)).ToList() is { Count: > 0 } others)
                    Cross(me, others[Dice.Next(others.Count)], Kind.Low, first);
                break;
        }
        return true;
    }

    private static Pass Make(Farmer me, NPC who, Kind kind, bool isAlone)
    {
        bool isLarge = kind is Kind.Low or Kind.Visit;
        NPC? second = !isAlone && isLarge && Owners.SecondOf(who) is { } other && !ReferenceEquals(other.currentLocation, me.currentLocation) ? other : null;
        (Plane plane, Paint paint) = Owners.Of(who);
        // up there everybody leaves something behind, so they are seen
        if (paint.Trail == 0)
            paint = paint.WithTrail(2);
        var pass = new Pass { Kind = kind, Who = who, Second = second?.Name, Place = me.currentLocation, Model = plane.Model(paint), Crew = isLarge ? new Crew(who, second) : null, Hum = new Hum(plane.Voice), Scale = isLarge ? 1f : 0.5f };
        On.Value.Add(pass);
        return pass;
    }

    /// <summary>Somebody who only goes by.</summary>
    /// <param name="first">The one that it goes with, to one side and a little behind.</param>
    private static Pass Cross(Farmer me, NPC who, Kind kind, Pass? first)
    {
        Pass pass = Make(me, who, kind, first != null);
        if (first != null)
        {
            (pass.Way, pass.From) = (first.Way, first.From - first.Way * 300f + new Vector2(0f, 190f));
            pass.Called = true;                                 // only the first one shouts
            pass.RollIn = 0.62f;
            first.RollIn = 0.62f;
            Place(pass);
            return pass;
        }
        bool isEast = Dice.Next(2) == 0;
        float slope = (float)Dice.NextDouble() * (kind == Kind.Low ? 0.3f : 0.8f) - (kind == Kind.Low ? 0.15f : 0.4f), side = Game1.viewport.Width / 2f + Beyond;
        pass.Way = Vector2.Normalize(new Vector2(isEast ? 1f : -1f, slope));
        pass.From = me.getStandingPosition() + new Vector2(0f, kind == Kind.Low ? Dice.Next(-90, 60) : Dice.Next(-60, 40)) - pass.Way * side;
        if (kind == Kind.Heart)
            pass.From = me.getStandingPosition() + new Vector2(isEast ? 90f : -90f, High * 0.9f - 110f);
        if (kind == Kind.Low && Dice.Next(5) < 2)
            pass.RollIn = 0.6f;
        Place(pass);
        return pass;
    }

    /// <summary>Somebody who lands here for a moment.</summary>
    private static void Visit(Farmer me, NPC who, Strip strip)
    {
        Pass pass = Make(me, who, Kind.Visit, false);
        (pass.Strip, pass.Stays) = (strip, 16f + (float)Dice.NextDouble() * 8f);
        Place(pass);
    }

    // ------------------------------------------------------------------ how they fly
    private static float HeadingOf(Vector2 way) => MathF.Atan2(way.X, -way.Y);

    /// <summary>A heart that is drawn from its lower end, up by its right side and down by the other one.</summary>
    private static Vector2 HeartAt(float t)
    {
        float a = MathF.PI - t * MathF.Tau, s = MathF.Sin(a);
        return new Vector2(16f * s * s * s, -(13f * MathF.Cos(a) - 5f * MathF.Cos(2f * a) - 2f * MathF.Cos(3f * a) - MathF.Cos(4f * a))) * 17f;
    }

    /// <summary>Where it is at this moment of its way.</summary>
    private static void Place(Pass pass)
    {
        switch (pass.Kind)
        {
            case Kind.Low:
                pass.Shade = pass.From + pass.Way * pass.Gone;
                pass.Height = High + MathF.Sin(pass.Clock * 2.1f) * 12f;
                (pass.Heading, pass.Pitch) = (HeadingOf(pass.Way), 0.06f);
                break;
            case Kind.High:
                pass.Shade = pass.From + pass.Way * pass.Gone;
                pass.Height = High * 0.6f;
                (pass.Heading, pass.Pitch) = (HeadingOf(pass.Way), 0f);
                break;
            case Kind.Heart:
            {
                // it comes straight to the lower end, draws it and leaves as straight as it came
                float side = Game1.viewport.Height / 2f + Beyond, come = side / HighPace, t = pass.Clock - come;
                Vector2 tip = HeartAt(0f), last = pass.Shade;
                pass.Shade = pass.From + (t < 0f ? tip + new Vector2(0f, -t * HighPace) : t < HeartLasts ? HeartAt(t / HeartLasts) : tip + new Vector2(0f, (t - HeartLasts) * HighPace));
                pass.Height = High * 0.9f;
                pass.IsPast |= t > HeartLasts + come;
                // all of it goes away at the same time, a while after it is finished
                pass.Drops = t is > 0f and < HeartLasts ? HeartLasts - t + 4.5f : 0f;
                if ((pass.Shade - last).LengthSquared() > 0.01f && pass.Clock > 0f)
                {
                    float goal = HeadingOf(pass.Shade - last), off = MathHelper.WrapAngle(goal - pass.Heading);
                    pass.Lean += (Math.Clamp(off * 6f, -0.7f, 0.7f) - pass.Lean) * 0.12f;
                    pass.Heading = goal;
                }
                break;
            }
            default:
                PlaceVisit(pass);
                break;
        }
    }

    private static void PlaceVisit(Pass pass)
    {
        Strip strip = pass.Strip!;
        var way = new Vector2(MathF.Sin(Landmarks.Parked), -MathF.Cos(Landmarks.Parked));
        Vector2 stand = strip.Stand * 64f - new Vector2(0f, strip.Rise * 64f);
        float t = pass.Clock, legs = pass.Model.Legs * 4f, away;
        if (t < Down)
        {
            // it comes fast and stops little by little; it is over the ground until just before the end
            float left = 1f - t / Down;
            away = -Reach * left * left * (0.45f + 0.55f * left);
            pass.Height = legs + 620f * MathF.Pow(Math.Max(0f, left - 0.14f) / 0.86f, 1.3f);
            pass.Pitch = pass.Height > legs + 1f ? 0.03f + 0.10f * (1f - left) : 0f;
        }
        else if (t < Down + pass.Stays)
        {
            (away, pass.Height, pass.Pitch) = (0f, legs, 0f);
        }
        else
        {
            float past = MathF.Min(1f, (t - Down - pass.Stays) / Up);
            away = Reach * past * past * (0.45f + 0.55f * past);
            pass.Height = legs + 620f * MathF.Pow(Math.Max(0f, past - 0.22f) / 0.78f, 1.5f);
            pass.Pitch = past > 0.2f ? 0.16f : 0f;
            pass.IsPast |= past >= 1f;
        }
        pass.Shade = stand + way * away;
        pass.Heading = Landmarks.Parked;
        pass.Spins = t < Down + 0.8f || t > Down + pass.Stays - 1.6f;
    }

    private static void Step(Pass pass)
    {
        if (!ReferenceEquals(pass.Place, Game1.currentLocation) || !IsClear(pass.Place) || pass.Work is { IsFaulted: true })
        {
            if (pass.Work is { IsFaulted: true } fault)
                ModEntry.ModMonitor?.Log($"[Air] {pass.Who.Name} does not go by: {fault.Exception?.GetBaseException()}", LogLevel.Trace);
            End(pass);
            return;
        }
        float dt = (float)Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalSeconds, 0.0, 0.05);
        Paint(pass);
        if (pass.Picture == null)
            return;                                             // the first one is not ready yet
        if (Game1.paused || Game1.activeClickableMenu != null && !Context.IsMultiplayer)
        {
            pass.Hum?.Step(dt, 1f, 0f, 0f);
            return;
        }
        pass.Clock += dt;
        pass.Gone += (pass.Kind == Kind.Low ? LowPace : HighPace) * dt;
        Place(pass);
        float half = Game1.viewport.Width / 2f, past = (pass.Shade.X - Game1.viewport.X - half) * (pass.Way.X < 0f ? -1f : 1f), reach = half + Beyond;
        Blow(pass, dt);
        Tumble(pass, dt, past, half);
        switch (pass.Kind)
        {
            case Kind.Low:
                // its voice is higher while it comes than when it goes away
                pass.Hum?.Step(dt, 1.12f - 0.26f * Math.Clamp(past / 700f * 0.5f + 0.5f, 0f, 1f), 0f, Math.Clamp(1f - MathF.Abs(past) / reach, 0f, 1f) * 0.85f);
                pass.IsPast |= past > reach + 60f;
                if (!pass.Called && past > -half * 0.5f)
                    Say(pass, Shout(pass.Who, pass.Place));
                Gossip(pass);
                break;
            case Kind.Visit:
            {
                float near = Math.Clamp(1.15f - Vector2.Distance(pass.Shade, Game1.player.getStandingPosition()) / 1300f, 0f, 1f);
                pass.Hum?.Step(dt, pass.Clock < Down ? 0.95f : 1.15f, 0f, pass.Spins ? near * 0.8f : 0f);
                if (!pass.Called && pass.Clock > Down + 0.9f && pass.Spins == false && near > 0.7f)
                    Say(pass, "air.over.visit." + (1 + Dice.Next(4)));
                // somebody needs the strip more
                if (pass.Clock > Down && pass.Clock < Down + pass.Stays - 1.7f && pass.Strip is { Hangar: null } strip && Berths.At(strip.Place).Count > 0)
                    pass.Stays = pass.Clock - Down + 1.7f;
                break;
            }
            default:
                pass.Hum?.Step(dt, 1f, 0f, pass.IsPast ? 0f : 0.12f);
                pass.IsPast |= pass.Kind == Kind.High && past > reach;
                break;
        }
        if (!pass.IsPast || pass.HasPuffs || pass.Note != null && pass.Shown > 0f)
            return;
        // once there is silence again, whoever comes along may say something about it
        if (pass.Note != null && Dice.Next(2) == 0 && !Game1.dialogueUp && FlightHost.MateOf(Game1.player) is { } mate && !CloudSpeech.IsTalking(mate))
            mate.showTextAboveHead(I18n.Get("air.over.mate." + (1 + Dice.Next(4)), new { npcName = pass.Who.displayName }), duration: 3200);
        End(pass);
    }

    /// <summary>Its rolls, and how it says hello with its wings for as long as it shouts.</summary>
    private static void Tumble(Pass pass, float dt, float past, float half)
    {
        if (pass.RollIn >= 0f && past > half * (pass.RollIn - 0.5f))
            (pass.RollIn, pass.RollAt) = (-1f, 0f);
        if (pass.RollAt >= 0f && (pass.RollAt += dt) >= RollLasts)
            pass.RollAt = -1f;
        if (pass.Kind == Kind.Heart)
            return;
        float goal = pass.Note is { IsLeaving: false } && !pass.IsGrounded && pass.Kind == Kind.Low ? MathF.Sin(pass.Clock * 7f) * 0.36f : 0f;
        pass.Lean += (goal - pass.Lean) * MathF.Min(1f, dt * 9f);
    }

    private static void Say(Pass pass, string key)
    {
        pass.Called = true;
        string words = I18n.Get(key, new { playerName = Game1.player.Name });
        pass.Note = new CloudNote(pass.Who, words, CloudMood.Breeze, Math.Clamp(Game1.uiViewport.Width / 4, 220, 380), CloudNote.TimeFor(words));
    }

    /// <summary>What is shouted from up there goes with how each one is; and over the farm, sometimes, it is about the farm.</summary>
    private static string Shout(NPC who, GameLocation place)
    {
        int hearts = Game1.player.getFriendshipHeartLevelForNPC(who.Name);
        string way = who.Manners == NPC.rude && hearts < 4 ? "rude" : who.SocialAnxiety == NPC.shy && hearts < 8 ? "shy" : place is Farm && Dice.Next(2) == 0 ? "farm" : "loud";
        return $"air.over.{way}.{1 + Dice.Next(way == "loud" ? 9 : 3)}";
    }

    /// <summary>Whoever is on the street when the shadow goes by looks up, and one of them says something.</summary>
    private static void Gossip(Pass pass)
    {
        if (pass.WasTalkedOf || !pass.Called)
            return;
        foreach (NPC who in pass.Place.characters)
        {
            if (!who.IsVillager || who.IsInvisible || who.isSleeping.Value || Vector2.Distance(who.getStandingPosition(), pass.Shade) > 200f || !Utility.isOnScreen(who.Position, 0) || CloudSpeech.IsTalking(who))
                continue;
            pass.WasTalkedOf = true;
            if (Dice.Next(5) < 3 && !TalkAmount.IsSilent)
                who.showTextAboveHead(I18n.Get("air.over.ground." + (1 + Dice.Next(6)), new { npcName = pass.Who.displayName }), duration: 3000);
            return;
        }
    }

    // ------------------------------------------------------------------ whoever waves at them
    /// <summary>Somebody on the ground touches a plane that goes by: it answers with a roll. Returns whether there was one there.</summary>
    /// <param name="at">In pixels of the map.</param>
    internal static bool Hail(Vector2 at)
    {
        foreach (Pass pass in On.Value)
        {
            if (pass.Picture == null || pass.IsPast || Vector2.Distance(pass.At, at) > (pass.Scale >= 1f ? 150f : 90f))
                continue;
            Farmer me = Game1.player;
            if (!pass.IsGrounded && pass.RollAt < 0f)
                (pass.RollAt, pass.RollIn) = (0f, -1f);
            Day day = Now;
            if (pass.WasHailed)
                return true;
            pass.WasHailed = true;
            if (day.Hailed.Add(pass.Who.Name) && me.friendshipData.ContainsKey(pass.Who.Name) && Game1.getCharacterFromName(pass.Who.Name) is { } real)
                me.changeFriendship(10, real);
            for (int k = 0; k < 9; k++)
                pass.Place.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(211, 428, 7, 6), 1400f + k * 90f, 1, 1, pass.At + new Vector2(Dice.Next(-120, 90), Dice.Next(-60, 40)), false, false, 1f, 0.012f, Color.White, 4f, 0f, 0f, 0f) { motion = new Vector2((float)Dice.NextDouble() - 0.5f, -1.1f - (float)Dice.NextDouble()), delayBeforeAnimationStart = k * 60 });
            me.performPlayerEmote("happy");
            Game1.playSound("whistle");
            if (pass.Kind != Kind.Heart)
                Say(pass, "air.over.back." + (1 + Dice.Next(3)));
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ its trail
    private static void Blow(Pass pass, float dt)
    {
        pass.HasPuffs = false;
        foreach (ref Puff puff in pass.Puffs.AsSpan())
        {
            if (puff.Life <= 0f)
                continue;
            puff.Life -= dt;
            puff.Fly.Y += puff.Fall * 64f * dt;
            puff.Fly *= 1f - dt * 1.4f;
            puff.At += puff.Fly * dt;
            pass.HasPuffs = true;
        }
        int trail = pass.Model.Trail;
        if (trail == 0 || pass.IsPast || pass.Kind == Kind.Visit && (pass.IsGrounded || pass.Height < pass.Model.Legs * 4f + 30f))
            return;
        Wake.Kind kind = Wake.KindOf(trail);
        bool draws = pass.Kind == Kind.Heart && pass.Drops > 0f;
        // what draws a heart is thick smoke, whatever that plane usually leaves behind
        if (draws)
            kind = new Wake.Kind(0f, 0.3f, 0.36f, false);
        float span = draws ? pass.Drops : pass.Kind == Kind.Heart ? 0.9f : 1.6f;
        for (float left = dt * (pass.Kind == Kind.Heart ? 26f : 52f); left > Dice.NextSingle(); left -= 1f)
        {
            Vector2 from = pass.At;
            // the one that draws has to have a fine pencil
            if (pass.Kind != Kind.Heart && pass.Model.Tips.Length > 0)
            {
                (Vector3 side, Vector3 up, Vector3 ahead) = new Pose(Vector3.Zero, pass.Heading, pass.Pitch, pass.Lean + pass.Roll).Axes;
                Vector3 tip = pass.Model.Tips[Dice.Next(2) == 0 ? 0 : pass.Model.Tips.Length - 1], out_ = side * tip.X + up * tip.Y + ahead * tip.Z;
                from += new Vector2(out_.X, out_.Y - out_.Z) * (4f * pass.Scale);
            }
            var tone = new Color { PackedValue = draws ? Dyes.Of(Dice.Next(3) == 0 ? Dyes.Red : Dyes.Pink, 4) | 0xff000000u : kind.Ball ? 0xffffffffu : Wake.ToneOf(trail, pass.Model.Smoke, pass.Clock, Dice.NextSingle()) | 0xff000000u };
            pass.Puffs[pass.NextPuff] = new Puff
            {
                At = from, Fly = new Vector2(Dice.NextSingle() - 0.5f, Dice.NextSingle() - 0.5f) * (pass.Kind == Kind.Heart ? 5f : 34f), Life = span, Span = span * (0.99f + 0.01f * Dice.NextSingle()),
                Size = kind.Size * 64f * (pass.Scale < 1f ? 0.75f : 1f) * (0.8f + 0.5f * Dice.NextSingle()), Fall = kind.Fall * 0.6f, Grow = kind.Grow, Color = tone, Ball = draws || kind.Ball || kind.Grow > 1f
            };
            pass.NextPuff = (pass.NextPuff + 1) % pass.Puffs.Length;
        }
    }

    private static void DrawPuffs(SpriteBatch b, Pass pass)
    {
        if (!pass.HasPuffs)
            return;
        foreach (ref readonly Puff puff in pass.Puffs.AsSpan())
        {
            if (puff.Life <= 0f)
                continue;
            float age = 1f - puff.Life / puff.Span, strength = (puff.Span > 3f ? MathF.Min(1f, puff.Life / 2.2f) : MathF.Min(1f, puff.Life / puff.Span * 2.2f)) * 0.9f;
            int size = Math.Max(1, (int)MathF.Round(puff.Size * (1f + puff.Grow * age) / 4f)) * 4;
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, Whole(puff.At));
            Color tone = puff.Color * strength;
            int x = (int)at.X - size / 8 * 4, y = (int)at.Y - size / 8 * 4;
            if (!puff.Ball || size < 12)
            {
                b.Draw(Game1.staminaRect, new Rectangle(x, y, size, size), tone);
                continue;
            }
            // a square without its corners is round enough
            b.Draw(Game1.staminaRect, new Rectangle(x + 4, y, size - 8, 4), tone);
            b.Draw(Game1.staminaRect, new Rectangle(x, y + 4, size, size - 8), tone);
            b.Draw(Game1.staminaRect, new Rectangle(x + 4, y + size - 4, size - 8, 4), tone);
        }
    }

    // ------------------------------------------------------------------ its picture
    /// <summary>What was being painted goes to the screen, and the next one begins.</summary>
    private static void Paint(Pass pass)
    {
        if (pass.Work is { IsCompleted: false })
            return;
        if (pass.Work != null)
        {
            pass.Picture ??= new Texture2D(Game1.graphics.GraphicsDevice, PageWide, PageTall);
            pass.Picture.SetData(pass.Page.Page);
            pass.Work = null;
        }
        // one that waits with everything still does not have to be painted again
        if (pass.IsPast || pass.Picture != null && !pass.Spins && pass.IsSeen)
            return;
        pass.IsSeen = !pass.Spins;
        (Miniature page, VoxelModel model, Crew? crew, float heading, float pitch, float roll, float spin, float scale) = (pass.Page, pass.Model, pass.Crew, pass.Heading, pass.Pitch, pass.Lean + pass.Roll, pass.Spins ? pass.Clock * 21f : 0.5f, pass.Scale);
        pass.Work = Task.Run(() => Fill(page, model, crew, heading, pitch, roll, spin, scale));
    }

    /// <summary>A picture of a plane as it is seen from the ground, that is also from above.</summary>
    internal static void Fill(Miniature page, VoxelModel model, Crew? crew, float heading, float pitch, float roll, float spin, float scale)
    {
        page.Clear();
        page.Add(model, heading, spin: spin, scale: scale, pitch: pitch, roll: roll);
        // nobody is seen while everything is upside down
        if (crew != null && scale >= 1f && MathF.Cos(roll) > 0.5f)
            crew.Sit(page, model, new Pose(Vector3.Zero, heading, pitch, roll));
        page.Outline();
    }

    // ------------------------------------------------------------------ over the map
    private static Texture2D? PictureOf(Pass pass) => pass is { IsPast: false, Picture: { IsDisposed: false } picture } ? picture : null;

    /// <summary>Their shadows, under everybody's feet, and whoever has landed, among the people.</summary>
    internal static void DrawShade(SpriteBatch b)
    {
        foreach (Pass pass in On.Value)
        {
            if (pass.Scale < 1f || PictureOf(pass) is not { } picture)
                continue;
            float legs = pass.Model.Legs * 4f, high = Math.Clamp((pass.Height - legs) / 300f, 0f, 1f);
            b.Draw(picture, Game1.GlobalToLocal(Game1.viewport, Whole(pass.Shade)), null, Color.Black * 0.3f, 0f, PageMiddle.ToVector2(), new Vector2(4f, 4f - 1.8f * MathF.Max(high, 0.6f)), SpriteEffects.None, 0.00003f);
            if (IsLow(pass))
                Draw(b, pass, picture, DepthOf(pass));
        }
    }

    private static bool IsLow(Pass pass) => pass.Kind == Kind.Visit && pass.Height < pass.Model.Legs * 4f + 40f;

    private static float DepthOf(Pass pass) => pass.Strip is { Hangar: null } strip ? (strip.Corner.Y + strip.Size.Y - 1) * 64f / 10000f + 0.0003f : pass.Shade.Y / 10000f;

    private static void Draw(SpriteBatch b, Pass pass, Texture2D picture, float depth) =>
        b.Draw(picture, Game1.GlobalToLocal(Game1.viewport, Whole(pass.At)), null, Color.White, 0f, PageMiddle.ToVector2(), 4f, SpriteEffects.None, depth);

    /// <summary>The planes, over the roofs and the trees.</summary>
    internal static void DrawAbove(SpriteBatch b)
    {
        List<Pass> all = On.Value;
        foreach (Pass pass in all)
            DrawPuffs(b, pass);
        for (int k = all.Count - 1; k >= 0; k--)
        {
            if (!IsLow(all[k]) && PictureOf(all[k]) is { } picture)
                Draw(b, all[k], picture, 1f);
        }
    }

    private static Vector2 Whole(Vector2 at) => new(MathF.Round(at.X / 4f) * 4f, MathF.Round(at.Y / 4f) * 4f);

    /// <summary>What they shout, beside their face.</summary>
    internal static void DrawSigns(SpriteBatch b)
    {
        if (Game1.activeClickableMenu != null)
            return;
        foreach (Pass pass in On.Value)
        {
            if (pass.Note is not { } note)
                continue;
            double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
            float dt = (float)Math.Clamp(Game1.currentGameTime?.ElapsedGameTime.TotalSeconds ?? 0.0, 0.0, 0.05);
            bool isHeard = !note.IsLeaving;
            pass.Shown = Math.Clamp(pass.Shown + (isHeard ? dt : -dt) * 3.6f, isHeard ? 0.01f : 0f, 1f);
            SkyKind sky = SkyDisc.Over(pass.Place);
            // to one side: over the middle are the clouds of whoever walks along
            var head = new Vector2(MathF.Max(236f, Game1.uiViewport.Width * 0.27f - note.Width / 2f), 104f);
            CloudMedallion.DrawSmall(b, pass.Who, CloudIcons.Happy, sky, SkyDisc.CloudsOf(sky), head, pass.Shown, 1f, now, note.IsBeingSaid ? MathF.Abs(MathF.Sin((float)now * 0.012f)) * 2.4f : 0f, scale: 1.5f);
            note.Draw(b, new Vector2(head.X + 82f + note.Width / 2f, head.Y - 4f), head + new Vector2(48f, 4f), now);
            return;
        }
    }

    private static void End(Pass pass)
    {
        pass.Hum?.Stop();
        pass.Picture?.Dispose();
        pass.Picture = null;
        On.Value.Remove(pass);
    }

    internal static void Forget()
    {
        foreach ((int _, List<Pass> all) in On.GetActiveValues())
        {
            foreach (Pass pass in all)
            {
                pass.Hum?.Stop();
                pass.Picture?.Dispose();
            }
            all.Clear();
        }
        On.ResetAllScreens();
        Today.ResetAllScreens();
    }
}
