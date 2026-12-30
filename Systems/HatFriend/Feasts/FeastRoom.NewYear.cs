using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>The last night of the year: the lights, the clock, twelve grapes and the sky.</summary>
internal sealed partial class FeastRoom
{
    private const int Midnight = 24 * 3600, Strokes = 12;
    private const float ClockX = 292f, ClockFoot = 137f, GrapesX = 234f, GrapesFoot = 164f;

    /// <summary>What the clock of the yard says, in seconds of the day, and how it gets there.</summary>
    private double _clockFrom, _clockTo, _clockAt = -1, _clockFor = 1;
    private int _stroke = -1, _eaten;
    private double _strokeAt;
    private readonly List<(double At, Vector2 From)> _bites = new();

    private double ClockNow => _clockAt < 0 ? RealDays.Now.TimeOfDay.TotalSeconds : MathHelper.Lerp((float)_clockFrom, (float)_clockTo, Ease((float)Math.Clamp((Age - _clockAt) / _clockFor, 0, 1)));

    private static double ToMidnight => Midnight - RealDays.Now.TimeOfDay.TotalSeconds;

    /// <summary>Where each guest stands; the player and the partner always in the middle.</summary>
    /// <param name="hasCake">Whether there will be a cake at the right: nobody stands behind it.</param>
    private void PutEverybody(float youX = 165f, bool hasCake = false)
    {
        _you = Put(_me, youX, 2, 153f);
        // the little ones in front, and whoever is tall behind them
        var front = new Queue<(float X, float Foot)>(new[] { (youX - 33f, 159f), (youX - 56f, 162f), (youX + 20f, 163f) });
        var back = new Queue<(float X, float Foot)>(new[] { (youX - 17f, 133f), (youX + 16f, 132f), hasCake ? (290f, 150f) : (youX + 48f, 134f), (youX - 49f, 134f), hasCake ? (307f, 142f) : (youX + 78f, 133f), (youX - 33f, 157f) });
        foreach (Guest guest in _guests)
        {
            (float x, float foot) = guest.Tie == Tie.Partner ? (youX + 32f, 151f) : guest.Tie == Tie.Child ? front.Dequeue() : back.Dequeue();
            PutGuest(guest, x, 2, foot);
        }
        if (_pet?.Sprite?.Texture is { IsDisposed: false })
            Things.Add(new Thing { Paint = PaintPet, X = 34f, Foot = 167f, Wide = 32f, Tall = 32f });
    }

    /// <summary>Cats and dogs sit down. A turtle would hide in its shell, so it stays on its feet, like any other animal.</summary>
    private int PetStays => _pet?.petType.Value is "Cat" or "Dog" ? 18 : 0;

    /// <summary>Sitting, or from behind while everybody looks at the sky.</summary>
    private void PaintPet(SpriteBatch b, Vector2 foot, float size)
    {
        if (_pet?.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        int wide = _pet.Sprite.SpriteWidth, tall = _pet.Sprite.SpriteHeight;
        Rectangle piece = Game1.getSourceRectForStandardTileSheet(sheet, Lift > 6f ? 8 : PetStays, wide, tall);
        if (!sheet.Bounds.Contains(piece))
            return;
        DrawShade(b, foot);
        b.Draw(sheet, Whole(foot), piece, Color.White, 0f, new Vector2(wide / 2f, tall), 2f * Px, SpriteEffects.None, 1f);
    }

    private IEnumerable<Beat> NewYear()
    {
        AtTheYard();
        _hasHats = true;
        Air = new Color(8, 10, 40) * 0.38f;
        if (_home.Hat.Length == 0)
            _look.Hat = "party";
        PutHer(HostX, HostFoot, "happy", "smile");
        PutEverybody();
        PutBit(Clock, ClockX, ClockFoot);
        Things.Add(new Thing { Paint = PaintHands, X = ClockX, Foot = ClockFoot + 0.1f });
        PutBit(Table, GrapesX + 22f, GrapesFoot - 6f);
        var grapes = new Thing { Paint = PaintGrapes, X = GrapesX + 22f, Foot = GrapesFoot, Depth = GrapesFoot, Wide = 40f, Tall = 46f };
        Things.Add(grapes);
        float middle = _you.X;
        _you.X = 17f;

        yield return Text(Game1.timeOfDay >= 1900 ? "newyear.page.night" : "newyear.page");
        yield return Hers("newyear.wait", "serious", "flat", "chest");
        Walk(_you, middle, 15);
        yield return Arrive();
        _you.Facing = 2;
        LightUp();
        StartSong(Song);
        yield return Wait(1500);
        Air = Color.Transparent;
        Cheer();
        Throw(120f, 96f);
        Throw(262f, 96f);
        yield return Hers("surprise", "happy", "laugh", "raised", CloudMood.Shiny);
        yield return Hers(_isLate ? "newyear.late" : "newyear.why", "happy", "laugh");

        // what she had been wanting to say
        yield return Hers("newyear.ask", "big", "o", hops: false);
        yield return Wait(500);
        yield return Hers("newyear.dont", "open", "smile");
        foreach (Guest guest in _guests)
        {
            if (_places[guest] is var body)
                body.Facing = body.X < _you.X ? 1 : 3;
        }
        Cheer(isLoud: false);
        yield return Hers(HasFamily ? "newyear.family" : _guests.Count > 0 ? "newyear.friends" : "newyear.me", "happy", "laugh", null, CloudMood.Love);
        Hearts(_you);
        foreach (Tie tie in new[] { Tie.Partner, Tie.Child, Tie.Grown, Tie.Friend })
        {
            if (The(tie) is { } guest && (tie != Tie.Friend || The(Tie.Partner) == null))
                yield return SaysGuest(guest, "newyear");
        }
        foreach (Body body in _places.Values)
            body.Facing = 2;
        yield return Hers("newyear.far", "half", "smile", null, CloudMood.Love);

        foreach (Beat beat in Remember())
            yield return beat;

        // the clock
        yield return Hers("newyear.clock", "right", "smile", "wave0");
        Tokens["time"] = RealDays.Hour(RealDays.Now);
        yield return Hers("newyear.time", "right", "smile");
        bool isReal = false;
        if (!_isLate && ToMidnight is > 20 and < 780)
        {
            _isSheTalking = true;
            _look.Wear("big", "ah", "raised");
            Say(_her, "newyear.soon", CloudMood.Shiny);
            yield return Ask(new Card(T("newyear.soon.yes")), new Card(T("newyear.soon.no")));
            isReal = Answer == 0;
        }
        if (isReal)
        {
            // together until the real one, with a word now and then. Nobody has to press anything
            for (int i = 0; ToMidnight is > Strokes + 34 and < 3600; i = i % 6 + 1)
            {
                double next = Math.Max(Strokes + 26, ToMidnight - 38);
                Hers(i == 0 ? "newyear.stay" : "newyear.waiting.v" + i, i % 2 == 0 ? "happy" : "half", "smile");
                yield return Until(() => ToMidnight <= next || ToMidnight > 3600);
            }
            Hers("newyear.grapes", "big", "smile");
            yield return Until(static () => ToMidnight <= Strokes + 0.4 || ToMidnight > 3600);
        }
        else
        {
            yield return Hers(_isLate ? "newyear.back" : "newyear.push", "sly", "side", "wave1");
            (_clockFrom, _clockTo, _clockAt, _clockFor) = (_isLate ? RealDays.Now.TimeOfDay.TotalSeconds + Midnight : RealDays.Now.TimeOfDay.TotalSeconds, Midnight - Strokes, Age, 2600);
            Fly(262f, 141f, 800);
            _ticks = true;
            yield return Wait(2700);
            _ticks = false;
            Fly(HostX, HostFoot, 900);
            yield return Lands();
            yield return Hers("newyear.pushed", "wink", "laugh");
            yield return Hers("newyear.grapes", "big", "smile");
        }

        // twelve strokes, and a grape with each of them
        Silence();
        Hush();
        _look.Wear("big", "smile", "carry");
        _extras = DrawStrokes;
        (_clockFrom, _clockTo, _clockAt, _clockFor) = (Midnight - Strokes, Midnight, Age, Strokes * 1000);
        for (_stroke = 0; _stroke < Strokes; _stroke++)
        {
            _strokeAt = Age;
            LiveSound.Once(ChimeCue, 0.8f);
            _bites.Add((Age, new Vector2(_her.X - GrapesX, 0f)));
            _cheeks = Math.Min(0.26f, _cheeks + 0.022f);
            _look.Mouth = _stroke % 2 == 0 ? "ah" : "tight";
            yield return Meanwhile(1000, _ => Eat(), grapes);
        }

        // and it is another year
        StartSong(SongCue + "newyear");
        _extras = null;
        (_clockFrom, _clockTo, _clockAt, _clockFor) = (Midnight, Midnight, Age, 1);
        foreach (Body body in People)
            body.IsCarrying = body.Me != null;
        Cheer();
        Throw(96f, 100f, 60);
        Throw(236f, 100f, 60);
        Bell();
        (string banner, double since) = (T("newyear.banner", new { year = _year }), Age);
        _extras = b => DrawBanner(b, banner, since);
        LookUp();
        Fire(300, 186f, 40f, FireShow.Kind.Ball, 0, 27f);
        Fire(900, 262f, 34f, FireShow.Kind.Ball, 3, 30f);
        yield return Hers("newyear.full", "tight", "wavy", null, CloudMood.Shiny);
        _extras = null;
        _cheeks = 0f;
        foreach (Body body in People)
            body.IsCarrying = false;
        yield return Hers("newyear.happy", "happy", "laugh", "raised", CloudMood.Shiny);
        Hush();

        Fire(0, SkyX, 28f, FireShow.Kind.Willow, 1, 34f);
        Fire(700, 184f, 42f, FireShow.Kind.Ring, 2, 26f);
        Fire(1300, 284f, 40f, FireShow.Kind.Ring, 4, 26f);
        FireWord(2100, _year.ToString(System.Globalization.CultureInfo.InvariantCulture), 36f, 6f);
        yield return Wait(8200);
        Fire(0, 190f, 36f, FireShow.Kind.Ball, 5, 26f);
        Fire(500, 278f, 34f, FireShow.Kind.Ball, 2, 26f);
        bool isNamed = FireWord(1200, _me.Name, 36f);
        if (!isNamed)
            FireHeart(1200, SkyX, 36f, 3.4f);
        yield return Wait(3200);
        yield return Hers(isNamed ? "sky.name" : "sky.heart", "happy", "laugh", "raised", CloudMood.Shiny);
        yield return Hers("newyear.never", "half", "smile", null, CloudMood.Love);
        FireHeart(0, 194f, 38f, 2.75f);
        FireCloud(700, 272f, 36f, 3f);
        yield return Wait(3000);
        yield return Hers("newyear.thanks", "happy", "smile", "chest", CloudMood.Love);
        Hearts(_her, 10);
        yield return Wait(1500);
    }

    /// <summary>What there is in the jar, and the wish that she has been keeping since last year.</summary>
    private IEnumerable<Beat> Remember()
    {
        List<GoodDay> papers = _home.Jar.Where(static day => day.Kind is not (GoodDays.Cloud or GoodDays.Here)).ToList();
        if (papers.Count > 0)
        {
            yield return Hers("jar.bring", "happy", "smile", "carry");
            Random dice = Utility.CreateDaySaveRandom(_year, 77);
            foreach (GoodDay day in papers.OrderBy(_ => dice.Next()).Take(2).OrderBy(static day => day.Date))
            {
                (Tokens["date"], Tokens["fact"]) = (GoodDays.DateOf(day), GoodDays.Tell(day, _home));
                yield return Text("jar.paper");
            }
            Tokens["count"] = _home.Jar.Count;
            yield return Hers(_home.Jar.Count > 2 ? "jar.more" : "jar.one", "happy", "laugh", null, CloudMood.Love);
        }
        else if (_home is { Lives: true, Since: >= 0 } && HatHome.Today - _home.Since is var days and > 2)
        {
            Tokens["days"] = days;
            yield return Hers("newyear.days", "half", "smile", null, CloudMood.Love);
        }

        if (!RealDays.Book.Wishes.TryGetValue(_year - 1, out string? wish) || string.IsNullOrWhiteSpace(wish))
            yield break;
        (Tokens["wish"], Tokens["before"]) = (wish, _year - 1);
        Thing letter = PutBit(Letter, _her.X + 34f, 118f, isHidden: true);
        letter.Depth = 170f;
        yield return Hers("wish.found", "big", "o", "raised");
        Show(letter, "dwoop");
        yield return Text("wish.read");
        _look.Wear("open", "smile");
        Say(_her, "wish.ask", CloudMood.Shiny);
        yield return Ask(new Card(T("wish.yes")), new Card(T("wish.some")), new Card(T("wish.no")));
        letter.IsHidden = true;
        yield return Answer switch { 0 => Hers("wish.yes.1", "happy", "laugh", "raised"), 1 => Hers("wish.some.1", "happy", "smile"), _ => Hers("wish.no.1", "half", "smile", "chest", CloudMood.Love) };
    }

    // ------------------------------------------------------------------ the clock
    private bool _ticks;
    private double _tickAt;

    private void PaintHands(SpriteBatch b, Vector2 foot, float size)
    {
        double now = ClockNow;
        Vector2 middle = new(ClockX, ClockFoot - 118f + 30f);
        void Hand(double turns, float far, float wide, Color tone)
        {
            float way = (float)(turns * Math.Tau) - MathF.PI / 2f;
            for (float i = -2f; i <= far; i += 0.5f)
                Fill(b, MathF.Round(middle.X + MathF.Cos(way) * i - wide / 2f), MathF.Round(middle.Y + MathF.Sin(way) * i - wide / 2f), wide, wide, tone);
        }
        Hand(now / 43200d % 1, 11f, 2f, new Color(70, 34, 40));
        Hand(now / 3600d % 1, 17f, 2f, new Color(70, 34, 40));
        Hand(Math.Floor(now) / 60d % 1, 18f, 1f, new Color(206, 52, 62));
        Fill(b, middle.X - 1f, middle.Y - 1f, 2f, 2f, new Color(255, 214, 110));
        if (_ticks && Age - _tickAt > 90)
        {
            _tickAt = Age;
            LiveSound.Once("crystal", 0.25f, 1500);
        }
    }

    // ------------------------------------------------------------------ the grapes
    private static readonly Color[] Grape = { new(66, 30, 92), new(122, 64, 156), new(176, 116, 208), new(236, 206, 250) };

    /// <summary>A dish on the table with the grapes that are left, and those that are on their way to somebody.</summary>
    private void PaintGrapes(SpriteBatch b, Vector2 foot, float size)
    {
        float x = GrapesX + 22f, y = GrapesFoot - 46f;
        void One(float gx, float gy)
        {
            Fill(b, gx - 2f, gy - 3f, 5f, 6f, Grape[0]);
            Fill(b, gx - 3f, gy - 2f, 7f, 4f, Grape[0]);
            Fill(b, gx - 2f, gy - 2f, 5f, 4f, Grape[1]);
            Fill(b, gx - 1f, gy - 2f, 3f, 2f, Grape[2]);
            Fill(b, gx - 1f, gy - 2f, 1f, 1f, Grape[3]);
        }
        // a dish
        Fill(b, x - 21f, y + 6f, 42f, 3f, new Color(108, 118, 150));
        Fill(b, x - 23f, y + 4f, 46f, 3f, new Color(236, 242, 250));
        Fill(b, x - 17f, y + 9f, 34f, 1f, new Color(78, 84, 116));
        int left = _stroke < 0 ? Strokes : Math.Max(0, Strokes - _stroke - 1);
        for (int i = 0; i < left; i++)
        {
            int row = i < 6 ? 0 : i < 10 ? 1 : 2, at = i < 6 ? i : i < 10 ? i - 6 : i - 10, many = row switch { 0 => 6, 1 => 4, _ => 2 };
            One(x + (at - (many - 1) / 2f) * 6f, y + 2f - row * 5f);
        }
        for (int i = _bites.Count - 1; i >= 0; i--)
        {
            float t = (float)(Age - _bites[i].At) / 460f;
            if (t >= 1f)
            {
                _bites.RemoveAt(i);
                continue;
            }
            Vector2 to = _bites[i].From.X < 0f ? new Vector2(_her.X, _her.Foot - 26f) : new Vector2(_you.X, _you.Foot - 44f), at = Vector2.Lerp(new Vector2(x, y), to, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 26f);
            One(MathF.Round(at.X), MathF.Round(at.Y));
        }
    }

    private void Eat()
    {
        if (_eaten > _stroke)
            return;
        _eaten = _stroke + 1;
        _bites.Add((Age, Vector2.One));
        LiveSound.Once("eat", 0.4f, 1300);
        _you.HopAt = Age;
    }

    private void DrawStrokes(SpriteBatch b)
    {
        float t = (float)(Age - _strokeAt) / 1000f, up = Pop(t * 4.2f);
        if (up > 0f && t < 0.94f)
            DrawLarge(b, (Strokes - _stroke).ToString(System.Globalization.CultureInfo.InvariantCulture), Spot(190f, 34f + (1f - up) * 10f), 3.4f, 90, 40, new Color(255, 232, 150), new Color(110, 48, 32));
    }

    private void DrawBanner(SpriteBatch b, string words, double since)
    {
        float up = Pop((Age - since) / 420);
        if (up > 0f)
            DrawLarge(b, words, Spot(160f, 22f - Lift - (1f - up) * 20f), 2.6f, 290, 34, new Color(255, 232, 150), new Color(150, 44, 66));
    }
}
