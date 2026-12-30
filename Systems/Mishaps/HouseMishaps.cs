using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>
/// A little animal loose in the house. It goes from tile to tile, always to the one it likes best, so it never has to look for
/// a way: running from somebody is only liking the tiles that are far from them.
/// </summary>
internal sealed class Critter
{
    internal readonly Thing Body;
    private readonly HashSet<Point> _floor;
    private readonly Random _dice;
    private static readonly Point[] Ways = { new(0, 1), new(-1, 0), new(1, 0), new(0, -1) };

    /// <summary>How much it likes a tile.</summary>
    internal Func<Point, float> Likes = static _ => 0f;
    internal float Speed = 3f, Leap;
    internal double StillUntil;
    internal Point At { get; private set; }
    private Point _to, _before;

    internal bool IsMoving => _to != At;

    internal Critter(Thing body, Point at, HashSet<Point> floor, Random dice)
    {
        (Body, At, _to, _before, _floor, _dice) = (body, at, at, at, floor, dice);
        body.At = Middle(at);
        body.HasShadow = true;
    }

    internal static Vector2 Middle(Point tile) => new(tile.X * 64f + 32f, tile.Y * 64f + 44f);

    internal void Tick(double ms, double clock)
    {
        if (_to == At)
        {
            Body.Height = 0f;
            if (clock < StillUntil)
                return;
            Point best = At;
            float most = float.MinValue;
            foreach (Point way in Ways)
            {
                Point tile = At + way;
                if (!_floor.Contains(tile))
                    continue;
                float much = Likes(tile) + (float)_dice.NextDouble() * 1.5f - (tile == _before ? 1.3f : 0f);
                if (much > most)
                    (best, most) = (tile, much);
            }
            if (best == At)
                return;
            _to = best;
        }
        Vector2 to = Middle(_to), way_ = to - Body.At;
        float step = Speed * (float)(ms / 16.7), left = way_.Length();
        if (MathF.Abs(way_.X) > 3f)
            Body.IsTurned = way_.X < 0f;
        if (Leap > 0f)
            Body.Height = MathF.Sin(Math.Clamp(left / 64f, 0f, 1f) * MathF.PI) * Leap;
        if (left <= step)
        {
            Body.At = to;
            (_before, At) = (At, _to);
            return;
        }
        Body.At += way_ / left * step;
    }
}

/// <summary>Something runs across the floor. Whoever is not afraid has to catch it.</summary>
internal sealed class BugHunt : Mishap
{
    private const float Arm = 235f;
    private Critter? _bug;
    private bool _isLoose, _isGuest;
    private double _hidAt, _saidAt, _squeaked;
    private string _kind = "beetle";

    protected override object Words => new
    {
        playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(Who, Me),
        npcName = Who.displayName,
        bugName = I18n.Get("mishap.bug.name." + _kind)
    };

    internal override void Tick(double ms)
    {
        if (_bug is not { } bug)
            return;
        bug.Tick(ms, Clock);
        Thing body = bug.Body;
        if (_kind == "frog")
            body.Frame = body.Height > 14f ? 2 : bug.IsMoving ? 1 : 0;
        else
            body.Frame = bug.IsMoving ? (int)(Clock / 70) % 4 : 0;
        if (!_isLoose)
            return;

        // when nobody is near it stops to look around, and after a while it gets tired
        if (!bug.IsMoving && Clock > bug.StillUntil && Vector2.Distance(body.At, MyFeet) > 260f && Dice.Next(100) < 24)
            bug.StillUntil = Clock + 500 + Dice.Next(900);
        if (bug.IsMoving && Clock - _squeaked > 1500)
        {
            _squeaked = Clock;
            Sound(_kind switch { "frog" => "croak", "mouse" => "shadowpeep", _ => "leafrustle" }, _kind == "mouse" ? 2100 : 1400, 0.35f);
        }

        // they hide behind the farmer
        if (Clock - _hidAt < 650)
            return;
        _hidAt = Clock;
        Vector2 away = MyFeet - body.At;
        Vector2 behind = MyFeet + (away.LengthSquared() > 1f ? Vector2.Normalize(away) : new Vector2(0f, -1f)) * 74f;
        Point tile = Near(TileOf(behind), 2.2f).Where(each => each != Me.TilePoint).FirstOrDefault(Who.TilePoint);
        if (Vector2.Distance(WhoFeet, Feet(tile)) > 40f)
            Puppet.Walk(Who, Feet(tile), 3.6f);
        else
            FaceTo(body.At);
        if (Vector2.Distance(body.At, WhoFeet) < 120f && Clock - _saidAt > 6500)
        {
            _saidAt = Clock;
            Hop(Who, 6f);
            Say("bug.near");
        }
    }

    internal override IEnumerator Tale()
    {
        MishapBook book = MishapBook.Read(Me);
        string[] kinds = { "beetle", "mouse", "frog" };
        // whoever got a name in this house comes back to visit
        _isGuest = book.Guests.Count > 0 && Dice.Next(100) < 60;
        _kind = _isGuest ? book.Guests[Dice.Next(book.Guests.Count)] : kinds.Where(each => !book.Guests.Contains(each)).DefaultIfEmpty("beetle").OrderBy(_ => Dice.Next()).First();
        Point from = InView().Where(tile => Vector2.Distance(Feet(tile), WhoFeet) > 150f && Vector2.Distance(Feet(tile), MyFeet) > 190f).FirstOrDefault(Me.TilePoint);
        Thing body = Put(_kind, Critter.Middle(from), canTouch: !_isGuest);
        body.HasArrow = false;
        _bug = new Critter(body, from, Floor, Dice)
        {
            Speed = _kind switch { "mouse" => 4.4f, "frog" => 3.6f, _ => 3.7f },
            Leap = _kind == "frog" ? 44f : 0f,
            Likes = Flees,
            StillUntil = Clock + 900
        };
        if (_isGuest)
        {
            yield return Visit(book);
            yield break;
        }

        FaceTo(body.At);
        Hop(Who, 7f);
        Crowd(16);
        Sound("shadowpeep", 1500);
        yield return Say("living.bug_scare.scream") - 500;
        _isLoose = true;
        Say("living.bug_scare.prompt");
        Hint("bug.hint");

        bool isCaught = false;
        double began = Clock;
        while (!isCaught && Clock - began < 42000)
        {
            if (Clock - began > 20000)
                _bug.Speed = 2.3f;
            if (Taken() == body)
            {
                if (Vector2.Distance(MyFeet, body.At) < Arm)
                    isCaught = true;
                else
                {
                    Game1.addHUDMessage(new HUDMessage(Text("closer"), HUDMessage.error_type) { timeLeft = 2200f });
                    Sound("cut", 1800, 0.4f);
                }
            }
            yield return null;
        }
        _isLoose = false;
        body.CanTouch = false;
        if (!isCaught)
        {
            Outcome = "escaped";
            yield return Leave();
            FaceTo();
            yield return Say("bug.left");
            yield break;
        }

        // under a glass, where everybody can look at it
        _bug.StillUntil = double.MaxValue;
        _bug.Likes = static _ => 0f;
        Thing glass = Put("glass", body.At + new Vector2(0f, 6f), 150f, 8f);
        for (double since = Clock; Clock - since < 190;)
        {
            glass.At = body.At + new Vector2(0f, 6f);
            glass.Height = 150f * (1f - Since(since, 190));
            yield return null;
        }
        glass.Height = 0f;
        Sound("clank", 1700, 0.7f);
        LittleThings.Sparkles(Place, body.At - new Vector2(0f, 30f), 5, Color.White);
        yield return Go(Near(TileOf(body.At), 2.4f).Where(tile => tile != TileOf(body.At) && tile != Me.TilePoint).FirstOrDefault(Who.TilePoint), 2.4f);
        FaceTo(body.At);
        yield return Say("bug.caught");
        yield return Ask("bug.ask", ("out", "living.bug_scare.opt_shoo"), ("stay", "bug.opt.stay"));
        Things.Remove(glass);
        Sound("dwop");
        _bug.StillUntil = 0;
        if (Answer == "stay")
        {
            Outcome = "named";
            Friend(25);
            book = MishapBook.Read(Me);
            if (!book.Guests.Contains(_kind))
                book.Guests.Add(_kind);
            book.Write(Me);
            _bug.Speed = 1.8f;
            yield return Say("bug.stay");
            Hop(Who, 3f);
            yield return Say("bug.named");
            yield return Leave();
            yield break;
        }
        Outcome = "out";
        Friend(20);
        yield return Leave();
        FaceTo();
        Hop(Who, 4f);
        yield return Say("living.bug_scare.reply_saved");
    }

    private float Flees(Point tile)
    {
        float far = Vector2.Distance(Critter.Middle(tile), MyFeet) / 64f;
        return far < 5.5f ? far * 1.6f : 0f;
    }

    /// <summary>To the door, and out.</summary>
    private IEnumerator Leave()
    {
        if (_bug is not { } bug)
            yield break;
        Point door = House.getEntryLocation();
        Point last = Near(door, 5f).FirstOrDefault(bug.At);
        if (WayTo(bug.At, last) is { } way)
        {
            var order = new Dictionary<Point, float>();
            for (int i = 0; i < way.Count; i++)
                order[way[i]] = 10f + i * 4f;
            bug.Likes = tile => order.GetValueOrDefault(tile, -50f);
            bug.Speed = 5f;
            bug.StillUntil = 0;
            for (double since = Clock; bug.At != last && Clock - since < 9000;)
                yield return null;
        }
        Sound("doorOpen");
        Things.Remove(bug.Body);
        _bug = null;
        yield return 350.0;
        Sound("doorClose");
    }

    /// <summary>Nobody runs any more: it comes to say hello, and it never comes with its hands empty.</summary>
    private IEnumerator Visit(MishapBook book)
    {
        Critter bug = _bug!;
        bug.StillUntil = double.MaxValue;
        FaceTo(bug.Body.At);
        yield return Say(book.TimesOf(Id) > 3 ? "bug.visit.often" : "bug.visit");
        bug.StillUntil = 0;
        bug.Speed = 2.2f;
        Vector2 here = WhoFeet;
        bug.Likes = tile => -Vector2.Distance(Critter.Middle(tile), here) / 40f;
        for (double since = Clock; Vector2.Distance(bug.Body.At, WhoFeet) > 90f && Clock - since < 9000;)
            yield return null;
        bug.StillUntil = double.MaxValue;
        yield return 500.0;
        FaceTo(bug.Body.At);
        Who.doEmote(20);
        LittleThings.Hearts(Place, bug.Body.At - new Vector2(0f, 40f), 2);
        string gift = _kind switch { "mouse" => "(O)424", "frog" => "(O)86", _ => "(O)770" };
        Thing left = Put(gift, bug.Body.At + new Vector2(MyFeet.X > bug.Body.At.X ? 40f : -40f, 0f), canTouch: true);
        left.Scale = 3f;
        Sound("dwop", 1500);
        yield return Say("bug.visit.gift");
        for (double since = Clock; Taken() != left && Clock - since < 14000;)
            yield return null;
        Things.Remove(left);
        Give(gift, _kind == "beetle" ? 5 : 1);
        Friend(15);
        Outcome = "visit";
        yield return Say("bug.visit.bye");
        yield return Leave();
    }
}

/// <summary>It rains outside, and a little inside. With a pot under each drop, the roof plays a song.</summary>
internal sealed class RoofLeak : Mishap
{
    private const double Fall = 520, Beat = 300;
    private const float Sky = 430f;

    // which pot sounds at each beat; -1 is a silence
    private static readonly int[] Song =
    {
        0, 1, 2, 3, 2, 1, 2, -1, 0, 1, 2, 3, 2, 0, 0, -1,
        3, 2, 3, 2, 1, 0, 1, -1, 0, 0, 2, 2, 1, 1, 0, -1
    };
    private static readonly int[] Notes = { 0, 400, 700, 1200 };

    private sealed class Leak
    {
        internal Thing Ring = null!;
        internal Thing? Pot;
        internal Thing? Water;
        internal double Next, Shakes;
        internal int Number, Drops;
    }

    private readonly List<Leak> _leaks = new();
    private readonly List<(Thing Drop, Leak Leak)> _falling = new();
    private bool _isSong;

    private void LetFall(Leak leak)
    {
        Thing drop = Put("drop", leak.Ring.At, Sky, 6f);
        drop.Scale = 3.4f;
        _falling.Add((drop, leak));
    }

    internal override void Tick(double ms)
    {
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            (Thing drop, Leak leak) = _falling[i];
            float t = Since(drop.Born, Fall);
            float floor = leak.Pot != null ? 36f : 0f;
            drop.Height = floor + (Sky - floor) * (1f - t * t);
            if (t < 1f)
                continue;
            _falling.RemoveAt(i);
            Things.Remove(drop);
            LittleThings.Let(Place, LittleThings.Make(Little.Splash, leak.Ring.At - new Vector2(0f, floor + 6f), scale: leak.Pot != null ? 2f : 3f, depth: Math.Clamp((leak.Ring.At.Y + 12f) / 10000f, 0.001f, 0.99f)));
            if (leak.Pot is { } pot)
            {
                leak.Shakes = Clock;
                pot.Press = new Vector2(1.06f, 0.94f);
                Sound("miniharp_note", 600 + Notes[leak.Number % Notes.Length], 1f);
                if (_isSong && leak.Drops++ % 2 == 0)
                    LittleThings.Notes(Place, leak.Ring.At - new Vector2(0f, 70f), leak.Number, new Color(120, 190, 255));
            }
            else
            {
                Sound("cavedrip", 1200, 0.8f);
                leak.Drops++;
                if (leak.Water != null)
                    leak.Water.Picture = leak.Drops > 5 ? "puddle3" : leak.Drops > 2 ? "puddle2" : "puddle1";
            }
        }
        foreach (Leak leak in _leaks)
        {
            if (leak.Pot is { } pot)
                pot.Press = Vector2.Lerp(pot.Press, Vector2.One, 0.2f);
            if (_isSong || Clock < leak.Next)
                continue;
            leak.Next = Clock + 1250 + leak.Number * 90;
            LetFall(leak);
        }
    }

    private Leak? Open(int number)
    {
        Point? tile = InView().Cast<Point?>().FirstOrDefault(each => _leaks.All(leak => Vector2.Distance(leak.Ring.At, Feet(each!.Value)) > 140f)
            && Vector2.Distance(Feet(each!.Value), WhoFeet) > 80f && Floor.Contains(each.Value + new Point(0, 1)));
        if (tile == null)
            return null;
        Vector2 at = Feet(tile.Value) + new Vector2(0f, 14f);
        Thing water = Put("puddle1", at + new Vector2(0f, 12f), front: -40f);
        water.Alpha = 0.9f;
        Thing ring = Put(string.Empty, at, canTouch: true);
        ring.Area = new Rectangle((int)at.X - 40, (int)at.Y - 60, 80, 76);
        var leak = new Leak { Ring = ring, Water = water, Number = number, Next = Clock + 250 };
        _leaks.Add(leak);
        return leak;
    }

    private void PlacePot(Leak leak)
    {
        leak.Ring.CanTouch = false;
        if (leak.Water != null)
            Things.Remove(leak.Water);
        leak.Water = null;
        leak.Pot = Put("pot", leak.Ring.At + new Vector2(0f, 10f));
        leak.Pot.Frame = leak.Number;
        leak.Pot.Press = new Vector2(1.2f, 0.8f);
        Sound("trashcanlid", 1300 + leak.Number * 150, 0.5f);
    }

    internal override IEnumerator Tale()
    {
        // the first drop always finds a head
        Puppet.Stay(Who, 2);
        Thing first = Put("drop", WhoFeet, Sky, 30f);
        for (double since = Clock; Clock - since < Fall;)
        {
            float t = Since(since, Fall);
            first.At = WhoFeet;
            first.Height = 100f + (Sky - 100f) * (1f - t * t);
            yield return null;
        }
        Things.Remove(first);
        Sound("cavedrip");
        LittleThings.Let(Place, LittleThings.Make(Little.Splash, Head, scale: 2f, depth: 0.99f));
        Who.shake(200);
        yield return 400.0;
        Who.doEmote(8);
        yield return 1200.0;
        yield return Say("leak.head");
        Hop(Who, 4f);
        Say("leak.help");
        Hint("leak.hint");

        for (int number = 0; number < 4; number++)
        {
            if (Open(number) is not { } leak)
                break;
            if (number == 1)
                Say("leak.another");
            if (number == 3)
                Say("leak.more");
            for (double since = Clock; leak.Pot == null;)
            {
                Thing? hand = Taken();
                if (_leaks.FirstOrDefault(each => each.Pot == null && each.Ring == hand) is { } touched)
                    PlacePot(touched);
                else if (Clock - since > 13000)
                {
                    // nobody comes: they bring it themselves
                    yield return Go(Near(TileOf(leak.Ring.At), 2f).Where(tile => tile != TileOf(leak.Ring.At)).FirstOrDefault(Who.TilePoint), 3.2f);
                    if (leak.Pot == null)
                        PlacePot(leak);
                }
                yield return null;
            }
            yield return 700.0;
        }
        if (_leaks.Count < 2)
        {
            Outcome = "small";
            yield return Say("leak.small");
            yield break;
        }

        yield return 900.0;
        while (_falling.Count > 0)
            yield return null;
        _isSong = true;
        FaceTo();
        Say("leak.song");
        yield return PlaySong(2);
        FaceTo();
        Friend(25);
        Energy(20f);
        yield return Ask("leak.ask", ("fix", "leak.fix"), ("leave", "leak.leave"));
        if (Answer == "fix")
        {
            Outcome = "fixed";
            for (int i = 0; i < 4; i++)
            {
                Sound("hammer", 1200, 0.8f);
                yield return 420.0;
            }
            foreach (Leak leak in _leaks)
                leak.Next = double.MaxValue;
            _isSong = false;
            yield return Say("leak.fixed");
        }
        else
        {
            Outcome = "music";
            Say("leak.stays");
            yield return PlaySong(1);
        }
    }

    /// <summary>Every drop leaves the roof so that it falls just on its beat.</summary>
    private IEnumerator PlaySong(int times)
    {
        double start = Clock + 200;
        int[] turns = { 2, 1, 0, 3 };
        bool isMe = false;
        for (int beat = 0; beat < Song.Length * times; beat++)
        {
            while (Clock < start + beat * Beat)
                yield return null;
            int pot = Song[beat % Song.Length];
            if (pot >= 0 && pot < _leaks.Count)
                LetFall(_leaks[pot]);
            if (beat > 10 && beat % 2 == 0)
            {
                // they cannot stay still, and whoever is next to them cannot either
                Puppet.Stay(Who, turns[beat / 2 % 4]);
                if (beat % 4 == 0)
                    Hop(Who, 3.2f);
                isMe |= Taken() == Body;
                if (isMe && Me.CanMove && !Me.isMoving() && !Me.UsingTool)
                    Me.faceDirection(turns[(beat / 2 + 2) % 4]);
            }
            Body.CanTouch = beat > 10 && !isMe;
            if (beat == 16)
                Crowd();
        }
        Body.CanTouch = false;
        yield return Fall + 400;
    }
}

/// <summary>Somebody has lost their keys. Under the furniture there is everything else.</summary>
internal sealed class LostKeys : Mishap
{
    internal static List<Rectangle> Places(FarmHouse house)
    {
        var places = new List<Rectangle>();
        foreach (Furniture thing in house.furniture)
        {
            if (thing.furniture_type.Value is not (2 or 3 or 4 or 5 or 8 or 9 or 10 or 11 or 15) || thing.isPassable() || thing.sourceRect.Height < 16)
                continue;
            Rectangle box = thing.GetBoundingBox();
            if (Childhood.KidPuppet.IsFree(house, new Point(box.Center.X / 64, box.Bottom / 64)) || Childhood.KidPuppet.IsFree(house, new Point(box.Left / 64 - 1, box.Bottom / 64 - 1))
                || Childhood.KidPuppet.IsFree(house, new Point(box.Right / 64, box.Bottom / 64 - 1)))
                places.Add(new Rectangle(box.X, box.Bottom - Math.Max(box.Height, 90), box.Width, Math.Max(box.Height, 90)));
        }
        return places;
    }

    internal override IEnumerator Tale()
    {
        List<Rectangle> all = Places(House).OrderBy(place => Vector2.Distance(place.Center.ToVector2(), MyFeet)).Take(6).ToList();
        if (all.Count < 2)
            yield break;
        yield return Go(Near(Me.TilePoint, 3f).Where(tile => tile != Me.TilePoint).FirstOrDefault(Who.TilePoint), 2.8f);
        FaceTo();
        Say("keys.start");
        Hint("keys.hint");
        var spots = new List<Thing>();
        foreach (Rectangle place in all)
        {
            Thing spot = Put(string.Empty, new Vector2(place.Center.X, place.Bottom), canTouch: true);
            spot.Area = place;
            spots.Add(spot);
        }
        // in half of the houses they are not under anything
        bool isPocket = Dice.Next(2) == 0;
        int turns = 0, right = isPocket ? 99 : 1 + Dice.Next(Math.Min(4, all.Count - 1));
        var funny = new Queue<string>(new[] { "sock", "cookie", "dust", "coins" }.OrderBy(_ => Dice.Next()));
        double wanders = Clock + 2500;
        for (double since = Clock; Clock - since < 40000;)
        {
            if (Taken() is { } spot && spots.Contains(spot))
            {
                if (Vector2.Distance(MyFeet, spot.At) > 270f)
                {
                    Game1.addHUDMessage(new HUDMessage(Text("closer"), HUDMessage.error_type) { timeLeft = 2200f });
                    yield return null;
                    continue;
                }
                since = Clock;
                spot.CanTouch = false;
                spots.Remove(spot);
                Sound("woodyStep");
                yield return 260.0;
                string what = turns++ == right ? "keys" : funny.Count > 0 ? funny.Dequeue() : "dust";
                Thing found = Put(what, new Vector2(spot.At.X, spot.At.Y + 30f), front: 20f);
                found.HasShadow = true;
                if (what == "dust")
                    found.Pace = 420;
                for (double up = Clock; Clock - up < 300;)
                {
                    found.Height = MathF.Sin(Since(up, 300) * MathF.PI) * 46f;
                    yield return null;
                }
                found.Height = 0f;
                Sound(what == "keys" ? "coin" : "dwop");
                FaceTo(found.At);
                if (what == "keys")
                {
                    Outcome = "found";
                    LittleThings.Sparkles(Place, found.At - new Vector2(0f, 24f), 6, new Color(255, 226, 140));
                    Friend(25);
                    Crowd();
                    yield return Say("keys.found");
                    yield break;
                }
                if (what == "coins")
                {
                    Me.Money += 50;
                    Sound("purchaseClick");
                }
                yield return Say("keys." + what);
                Things.Remove(found);
                if (isPocket && turns >= 3 || funny.Count == 0 && turns > 4 || spots.Count == 0)
                    break;
            }
            // they look too, with more will than luck
            if (Clock > wanders)
            {
                wanders = Clock + 4200;
                Point to = Near(Vector2.Distance(WhoFeet, MyFeet) > 330f ? Me.TilePoint : Who.TilePoint, 4f).Where(tile => tile != Me.TilePoint).OrderBy(_ => Dice.Next()).FirstOrDefault(Who.TilePoint);
                yield return Go(to, 2.4f);
                Puppet.Stay(Who, Dice.Next(4));
            }
            yield return null;
        }
        // in the pocket
        Outcome = "pocket";
        foreach (Thing spot in spots)
            spot.CanTouch = false;
        FaceTo();
        yield return Say("keys.wait");
        Thing keys = Put("keys", WhoFeet, 30f, 30f);
        Sound("coin");
        Who.doEmote(16);
        yield return 1100.0;
        keys.Alpha = 0f;
        Friend(20);
        Hop(Me, 3f);
        yield return Say("keys.pocket");
    }
}

/// <summary>The television only works if somebody holds the antenna. In a very precise place.</summary>
internal sealed class Antenna : Mishap
{
    internal static TV? SetIn(FarmHouse house) => house.furniture.OfType<TV>().FirstOrDefault(static set => set.heldObject.Value == null && set.getScreenPosition() != Vector2.Zero);

    private TV? _set;
    private Thing? _rods;
    private float _signal;
    private bool _isOn;
    private int _heat = -1;

    internal override void Tick(double ms)
    {
        if (_rods != null)
            (_rods.At, _rods.Height, _rods.Front) = (MyFeet, (Me.isMoving() && Me.FarmerSprite.currentAnimationIndex % 2 == 1 ? 98f : 102f) - Me.yJumpOffset, 40f);
    }

    internal override void Draw(SpriteBatch b)
    {
        if (_set == null || !_isOn)
            return;
        float size = _set.getScreenSizeModifier(), layer = (_set.boundingBox.Value.Bottom - 1) / 10000f + 2E-05f;
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, _set.getScreenPosition());
        // the cook of the television, when there is a picture
        b.Draw(Game1.mouseCursors, at, new Rectangle(602 + (int)(Clock / 400) % 2 * 42, 361, 42, 28), Color.White, 0f, Vector2.Zero, size, SpriteEffects.None, layer);
        float snow = Math.Clamp(1f - _signal, 0f, 1f);
        if (snow <= 0.02f)
            return;
        // the snow of an old television, that moves slowly so that it is never a flash
        int roll = (int)(Clock / 380);
        const int cell = 3;
        for (int y = 0; y < 28; y += cell)
        {
            for (int x = 0; x < 42; x += cell)
            {
                int dot = (x * 73 + y * 151 + roll * 37) * 2654435 >> 9 & 255;
                int grey = 70 + dot / 3;
                b.Draw(Game1.staminaRect, new Rectangle((int)(at.X + x * size), (int)(at.Y + y * size), (int)(Math.Min(cell, 42 - x) * size), (int)(Math.Min(cell, 28 - y) * size)), null,
                    new Color(grey, grey, grey + 12) * (0.25f + 0.75f * snow), 0f, Vector2.Zero, SpriteEffects.None, layer + 1E-06f);
            }
        }
    }

    internal override IEnumerator Tale()
    {
        _set = SetIn(House);
        if (_set == null)
            yield break;
        Vector2 screen = _set.GetBoundingBox().Center.ToVector2();
        Point seat = Near(new Point(_set.GetBoundingBox().Center.X / 64, _set.GetBoundingBox().Bottom / 64 + 1), 3f).FirstOrDefault(Who.TilePoint);
        yield return Go(seat, 2.8f, 0);
        _isOn = true;
        Sound("ticket_machine_whir", 1700, 0.3f);
        yield return 700.0;
        FaceTo();
        yield return Say("tv.start");
        yield return Ask("tv.ask", ("yes", "tv.yes"), ("no", "tv.no"));
        if (Answer != "yes")
        {
            Outcome = "refused";
            yield return Say("tv.alone");
            yield break;
        }
        _rods = Put("antenna", MyFeet);
        Sound("pickUpItem");
        FaceTo(screen);
        Hint("tv.hint");
        // the only good place of the whole house, from where the television can still be seen
        Point good = Floor.Where(tile => Vector2.Distance(Feet(tile), screen) is > 190f and < 440f && Vector2.Distance(tile.ToVector2(), Me.TilePoint.ToVector2()) > 2.8f && Vector2.Distance(Feet(tile), WhoFeet) > 120f
                && WayTo(Me.TilePoint, tile) != null).OrderBy(_ => Dice.Next()).FirstOrDefault(Floor.OrderByDescending(tile => Vector2.Distance(Feet(tile), MyFeet)).First());
        double held = 0, said = Clock + 1600, lost = 0;
        bool wasGood = false;
        for (double since = Clock, before = Clock; held < 7000 && Clock - since < 70000; before = Clock)
        {
            yield return null;
            double ms = Clock - before;
            float far = Vector2.Distance(MyFeet, Feet(good)) / 64f;
            float now = far < 0.75f ? 1f : Math.Clamp(1f - far / 6f, 0f, 0.8f);
            _signal += Math.Clamp(now - _signal, -0.04f, 0.04f);
            if (far < 0.75f)
            {
                held += ms;
                lost = 0;
                if (!wasGood)
                {
                    wasGood = true;
                    Sound("crystal", 1500);
                    Hop(Who, 4f);
                    Say(held < 100 ? "tv.there" : "tv.again");
                    said = Clock + 5000;
                }
                continue;
            }
            if (wasGood && (lost += ms) > 260)
            {
                wasGood = false;
                Say("tv.back");
                said = Clock + 5000;
            }
            if (Clock < said)
                continue;
            int heat = far > 4.6f ? 0 : far > 2.2f ? 1 : 2;
            if (heat == _heat && Clock < said + 4500)
                continue;
            (_heat, said) = (heat, Clock + 3000);
            Say(heat switch { 0 => "tv.cold", 1 => "tv.warm", _ => "tv.hot" });
        }
        Things.Remove(_rods);
        _rods = null;
        FaceTo();
        Outcome = held >= 7000 ? "watched" : "gaveup";
        if (held >= 7000)
        {
            Crowd();
            Give("(O)223");
            Friend(25);
            yield return Say("tv.end");
        }
        else
            yield return Say("tv.gaveup");
        _isOn = false;
        Sound("dwop");
    }
}

/// <summary>One of the hens of the farm has come to visit. The door is on the other side of the room.</summary>
internal sealed class HenInside : Mishap
{
    internal static FarmAnimal? Pick()
    {
        List<FarmAnimal> hens = Game1.getFarm().getAllFarmAnimals().Where(static each => each.type.Value.Contains("Chicken", StringComparison.Ordinal) && !each.isBaby()).ToList();
        return hens.Count == 0 ? null : hens[Game1.Date.TotalDays % hens.Count];
    }

    private Critter? _hen;
    private Texture2D? _feathers;
    private string _name = string.Empty;
    private double _clucked;
    private Dictionary<Point, int> _toDoor = new();
    private bool _isLoose;

    protected override object Words => new
    {
        playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(Who, Me),
        npcName = Who.displayName,
        animalName = _name
    };

    private string Named(string key) => _name.Length > 0 ? key : key + ".plain";

    internal override void Tick(double ms)
    {
        if (_hen is not { } hen)
            return;
        hen.Tick(ms, Clock);
        if (Clock - _clucked > (_isLoose && hen.IsMoving ? 1700 : 4200))
        {
            _clucked = Clock;
            Sound("cluck", 1200, 0.6f);
        }
        if (!_isLoose)
            return;
        bool isScared = Vector2.Distance(hen.Body.At, MyFeet) < 250f || Vector2.Distance(hen.Body.At, WhoFeet) < 120f;
        hen.Speed = isScared ? 4.6f : 1.5f;
        if (!isScared && !hen.IsMoving && Clock > hen.StillUntil && Dice.Next(100) < 30)
            hen.StillUntil = Clock + 700 + Dice.Next(1200);
        if (isScared && hen.IsMoving && Dice.Next(1000) < ms * 0.9)
        {
            // feathers
            TemporaryAnimatedSprite feather = LittleThings.Sway(LittleThings.Make(Little.Petal, hen.Body.At - new Vector2(0f, 40f), Color.White, scale: 2f, motion: new Vector2(0f, 0.4f), fade: 0.012f), 14f, 1300f);
            LittleThings.Let(Place, feather);
        }
    }

    private void Paint(SpriteBatch b, Thing thing, Vector2 floor, float layer, double clock)
    {
        if (_feathers == null)
            return;
        int frame = _hen?.IsMoving == true ? (int)(clock / 90) % 4 : 0;
        bool isAside = _hen?.IsMoving == true || thing.IsTurned;
        var source = new Rectangle((isAside ? 4 + frame : frame) % 4 * 16, isAside ? 16 : 0, 16, 16);
        b.Draw(_feathers, floor - new Vector2(0f, thing.Height), source, Color.White, 0f, new Vector2(8f, 16f), 4f, thing.IsTurned ? SpriteEffects.FlipHorizontally : SpriteEffects.None, layer);
    }

    internal override IEnumerator Tale()
    {
        FarmAnimal? real = Pick();
        _name = real?.displayName ?? string.Empty;
        try
        {
            string? name = real?.Sprite?.textureName.Value;
            if (string.IsNullOrEmpty(name) || name.Contains("Baby", StringComparison.Ordinal))
                name = real?.GetAnimalData()?.Texture;
            _feathers = Game1.content.Load<Texture2D>(string.IsNullOrEmpty(name) ? "Animals\\White Chicken" : name);
        }
        catch (Microsoft.Xna.Framework.Content.ContentLoadException ex)
        {
            Quiet.Note(ex);
            _feathers = Game1.content.Load<Texture2D>("Animals\\White Chicken");
        }
        Point door = House.getEntryLocation();
        Point last = Near(door, 5f).FirstOrDefault(Me.TilePoint);
        Measure(last);
        List<Point> far = Floor.Where(tile => _toDoor.GetValueOrDefault(tile) >= 7 && Vector2.Distance(Feet(tile), WhoFeet) > 130f).ToList();
        List<Point> seen = InView().Where(far.Contains).ToList();
        Point from = (seen.Count > 0 ? seen : far.Count > 0 ? far : Floor.ToList()).OrderBy(_ => Dice.Next()).First();
        Thing body = Put("hen", Critter.Middle(from));
        body.Paint = Paint;
        _hen = new Critter(body, from, Floor, Dice) { StillUntil = Clock + 2600, Likes = Runs };
        Sound("cluck");
        yield return 500.0;
        FaceTo(body.At);
        Hop(Who, 5f);
        Crowd(16);
        yield return Say(Named("hen.start"));
        _isLoose = true;
        Say("hen.help");
        Hint("hen.hint");

        double began = Clock, said = Clock + 7000;
        while (_hen.At != last && Clock - began < 60000)
        {
            // they close the way on the other side
            if (Clock > said)
            {
                said = Clock + 8000;
                int left = _toDoor.GetValueOrDefault(_hen.At, 20);
                Say(left < 5 ? "hen.near" : left > 12 ? "hen.wrong" : "hen.good");
                Point guard = Near(_hen.At, 6f).Where(tile => _toDoor.GetValueOrDefault(tile) > left + 2).OrderBy(_ => Dice.Next()).FirstOrDefault(Who.TilePoint);
                Puppet.Walk(Who, Feet(guard), 2.6f);
            }
            yield return null;
        }
        bool isOut = _hen.At == last;
        _isLoose = false;
        if (!isOut)
        {
            // she is tired of the game before they are
            _hen.Likes = tile => -_toDoor.GetValueOrDefault(tile, 99) * 4f;
            _hen.Speed = 3.4f;
            for (double since = Clock; _hen.At != last && Clock - since < 9000;)
                yield return null;
        }
        Vector2 egg = _hen.Body.At + new Vector2(0f, -60f);
        Sound("doorOpen");
        Things.Remove(_hen.Body);
        _hen = null;
        yield return 350.0;
        Sound("doorClose");
        Outcome = isOut ? "out" : "tired";
        Friend(isOut ? 25 : 10);
        yield return Say(isOut ? Named("hen.bye") : "hen.tired");

        Point nest = Near(TileOf(egg), 4f).Where(tile => tile != last).FirstOrDefault(last);
        Thing left_ = Put("(O)176", Critter.Middle(nest), canTouch: true);
        left_.Scale = 3f;
        left_.HasShadow = true;
        Sound("dwop");
        FaceTo(left_.At);
        yield return Say("hen.egg");
        for (double since = Clock; Taken() != left_ && Clock - since < 15000;)
            yield return null;
        Things.Remove(left_);
        Give("(O)176");
        Sound("pickUpItem");
        yield return 300.0;
    }

    /// <summary>How many steps there are from each tile to the door.</summary>
    private void Measure(Point door)
    {
        _toDoor = new Dictionary<Point, int> { [door] = 0 };
        var next = new Queue<Point>();
        next.Enqueue(door);
        while (next.Count > 0)
        {
            Point at = next.Dequeue();
            foreach (Point way in new[] { new Point(0, 1), new Point(-1, 0), new Point(1, 0), new Point(0, -1) })
            {
                Point to = at + way;
                if (Floor.Contains(to) && _toDoor.TryAdd(to, _toDoor[at] + 1))
                    next.Enqueue(to);
            }
        }
    }

    /// <summary>Away from the farmer, and when she is chased she remembers a little where the door is.</summary>
    private float Runs(Point tile)
    {
        float far = Vector2.Distance(Critter.Middle(tile), MyFeet) / 64f;
        return far < 4.5f ? far * 1.8f - _toDoor.GetValueOrDefault(tile, 30) * 0.55f : 0f;
    }
}

/// <summary>Hiccups. Everybody knows a cure, and only one works.</summary>
internal sealed class Hiccups : Mishap
{
    private bool _has = true;
    private double _next;
    private CloudNote? _mine;
    private double _mineAt;

    private void Hic()
    {
        Hop(Who, 5f);
        Sound("dwop", 1500 + Dice.Next(400));
    }

    internal override void Tick(double ms)
    {
        if (!_has || Clock < _next)
            return;
        _next = Clock + 2300 + Dice.Next(1500);
        Hic();
    }

    internal override void DrawAbove(SpriteBatch b)
    {
        if (_mine == null)
            return;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (_mine.IsGone(now) || Clock - _mineAt > 1500)
        {
            _mine = null;
            return;
        }
        Vector2 head = Game1.GlobalToLocal(Game1.viewport, MyFeet - new Vector2(0f, 150f - Me.yJumpOffset));
        _mine.Draw(b, head, head + new Vector2(0f, 34f), now);
    }

    internal override IEnumerator Tale()
    {
        yield return Go(Near(Me.TilePoint, 3f).Where(tile => tile != Me.TilePoint).FirstOrDefault(Who.TilePoint), 2.6f);
        FaceTo();
        Hic();
        Say("hic.hic");
        yield return 1500.0;
        Hic();
        yield return Say("hic.start");
        Hint("hic.hint");
        Body.CanTouch = true;
        string cure = new[] { "boo", "water", "air" }[Dice.Next(3)];
        var tried = new HashSet<string>();
        for (double since = Clock; _has && Clock - since < 30000;)
        {
            if (Taken() != Body)
            {
                yield return null;
                continue;
            }
            var left = new[] { "boo", "water", "air" }.Where(each => !tried.Contains(each)).Select(static each => (each, "hic.opt." + each)).ToArray();
            if (left.Length == 1)
                Answer = left[0].each;
            else
                yield return Ask("hic.ask", left);
            if (Answer is not ("boo" or "water" or "air"))
                continue;
            string choice = Answer;
            tried.Add(choice);
            bool works = choice == cure || tried.Count == 3;
            _next = Clock + 99999;
            switch (choice)
            {
                case "boo":
                    Hop(Me, 7f);
                    Sound("batScreech", 1500, 0.6f);
                    yield return 220.0;
                    Hop(Who, 9f);
                    Who.doEmote(16);
                    Crowd(16);
                    yield return 1500.0;
                    break;
                case "water":
                    FaceTo();
                    for (int i = 0; i < 4; i++)
                    {
                        Sound("gulp", 1100 + i * 120);
                        yield return 420.0;
                    }
                    break;
                default:
                    for (int count = 1; count <= 7; count++)
                    {
                        Who.shake(120);
                        Sound("smallSelect", 1000 + count * 90, 0.6f);
                        HatFriend.HatBody.Whisper(Who, count + "...", 640);
                        yield return 700.0;
                    }
                    Sound("breathout");
                    LittleThings.Puffs(Place, Head + new Vector2(0f, 40f), Color.White * 0.9f, 3, 4f, 0.3f, 0.8f);
                    yield return 500.0;
                    break;
            }
            if (works)
            {
                _has = false;
                Outcome = choice;
                yield return Say($"hic.{choice}.yes");
                break;
            }
            Hic();
            yield return Say($"hic.{choice}.no");
            _next = Clock + 1500;
            since = Clock;
        }
        Body.CanTouch = false;
        if (_has)
        {
            _has = false;
            Outcome = "alone";
            yield return Say("hic.alone");
            yield break;
        }
        Friend(25);
        yield return 900.0;

        // it had to go somewhere
        for (int i = 0; i < 2; i++)
        {
            _mine = new CloudNote(null, Text("hic.hic"), CloudMood.Sunny, 400, 1100);
            _mineAt = Clock;
            Hop(Me, 5f);
            Sound("dwop", 1100);
            yield return 1500.0;
        }
        Hop(Who, 4f);
        Who.doEmote(32);
        yield return Say("hic.yours");
    }
}

/// <summary>Somebody walks around the house in the middle of the night, sound asleep. One must not wake them.</summary>
internal sealed class Sleepwalk : Mishap
{
    private Thing? _hands;
    private double _says, _snores;
    private int _line;
    private bool _isTouched, _isAsleep = true;

    internal override void Tick(double ms)
    {
        if (_hands != null)
            Hold(_hands, Who, 24f);
        if (!_isAsleep)
            return;
        if (Clock > _snores)
        {
            _snores = Clock + 3900;
            if (!Who.IsEmoting)
                Who.doEmote(24);
        }
        if (Clock > _says)
        {
            Say("sleep.talk." + (_line++ % 6 + 1));
            _says = Clock + 7200;
        }
        if (Taken() == Body)
            _isTouched = true;
    }

    internal override IEnumerator Tale()
    {
        Point bed = Who.TilePoint;
        Point edge = Near(bed, 5f).FirstOrDefault(Me.TilePoint);
        _line = Dice.Next(6);
        _says = Clock + 2600;
        _snores = Clock + 800;
        Puppet.Put(Who, Feet(edge), 2);
        _hands = Put("(O)78", WhoFeet);
        _hands.Scale = 2.6f;
        yield return 900.0;
        Body.CanTouch = true;

        // to the kitchen, for something that only makes sense in the dream
        (Point stand, _) = Kitchen();
        List<Point> way = WayTo(edge, stand) ?? new List<Point>();
        double began = Clock;
        bool isTold = false;
        foreach (Point tile in way)
        {
            for (double since = Clock; Vector2.Distance(WhoFeet, Feet(tile)) > 9f && Clock - since < 3200 && !_isTouched;)
            {
                Puppet.Walk(Who, Feet(tile), 0.9f);
                yield return null;
            }
            if (!isTold && Vector2.Distance(WhoFeet, MyFeet) < 700f)
            {
                isTold = true;
                Hint("sleep.hint");
            }
            if (_isTouched)
                break;
        }
        for (double since = Clock; !_isTouched && Clock - since < 16000;)
        {
            Puppet.Stay(Who, 0);
            yield return null;
        }
        if (!_isTouched)
        {
            // they find the way back by themselves
            Outcome = "alone";
            yield return Go(edge, 1.2f);
            yield break;
        }

        Body.CanTouch = false;
        Sound("smallSelect", 900, 0.4f);
        Hint("sleep.slowly");
        double hurry = 0;
        for (double before = Clock, since = Clock; Clock - since < 60000; before = Clock)
        {
            yield return null;
            double ms = Clock - before;
            bool isRunning = Me.isMoving() && Me.running && Vector2.Distance(MyFeet, WhoFeet) < 420f;
            hurry = Math.Max(0, hurry + (isRunning ? ms : -ms * 0.5));
            if (hurry > 1100 || Me.UsingTool)
            {
                yield return Wake();
                yield break;
            }
            if (Vector2.Distance(WhoFeet, Feet(edge)) < 100f && Vector2.Distance(MyFeet, Feet(edge)) < 190f)
                break;
            Vector2 way_ = MyFeet - WhoFeet;
            if (way_.Length() > 88f)
            {
                List<Point>? path = WayTo(Who.TilePoint, Me.TilePoint);
                Puppet.Walk(Who, path is { Count: > 1 } ? Feet(path[0]) : MyFeet - Vector2.Normalize(way_) * 70f, 1.7f);
                // the way is looked for again only when they reach the next tile
                Point to = path is { Count: > 1 } ? path[0] : Me.TilePoint;
                for (double step = Clock; path is { Count: > 1 } && Vector2.Distance(WhoFeet, Feet(to)) > 10f && Clock - step < 900;)
                {
                    yield return null;
                    hurry = Math.Max(0, hurry + (Me.isMoving() && Me.running ? 16.7 : -8.0));
                    if (hurry > 1100)
                        break;
                }
            }
            else
                Puppet.Stay(Who, MathF.Abs(way_.X) > MathF.Abs(way_.Y) ? way_.X > 0f ? 1 : 3 : way_.Y > 0f ? 2 : 0);
        }
        Outcome = "bed";
        yield return Go(edge, 1.2f);
        _isAsleep = false;
        if (_hands != null)
            Things.Remove(_hands);
        _hands = null;
        Friend(35);
        LittleThings.Hearts(Place, Head, 2);
        yield return Say("sleep.thanks");
    }

    private IEnumerator Wake()
    {
        _isAsleep = false;
        Outcome = "woke";
        Hop(Who, 8f);
        Who.doEmote(16);
        Sound("shadowpeep", 1700, 0.5f);
        yield return 900.0;
        FaceTo();
        yield return Say("sleep.awake");
        if (_hands != null)
            Things.Remove(_hands);
        _hands = null;
        Give("(O)78");
        Friend(15);
        yield return Say("sleep.carrot");
    }
}
