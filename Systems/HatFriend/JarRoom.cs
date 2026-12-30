using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// On the roof, with the jar of good days between the two: every day something good can be written on a paper, and whoever has a
/// gray day opens the jar and reads one.
/// </summary>
internal sealed class JarRoom : PaintedRoom
{
    private const int Keep = 1, Read = 2, Shut = 3, Page = 5, FirstCard = 10;
    private const float Floor = 145f, CloudX = 96f, JarX = 190f, JarTop = Floor - 79f;
    private const double FlyMs = 760, OpenMs = 340;
    private const int Colors = 6, MostSeen = 36;
    private static readonly Color Ink = new(84, 52, 52), Soft = new(142, 104, 92);
    private static readonly Color[] Papers = { new(255, 240, 190), new(255, 216, 222), new(212, 236, 252), new(218, 244, 210), new(236, 222, 252), new(255, 230, 202) };

    private enum Beat { Rests, Picks, Drops, Takes, Reads }

    private readonly HatHome _home;
    private readonly HatLook _look = new();
    private readonly Texture2D _painting, _bits;
    private readonly List<GoodDay> _cards = new();
    private readonly List<GoodDay> _read = new();
    private readonly Queue<(string Words, CloudMood Mood, string Eyes, string Mouth)> _talk = new();
    private readonly NPC? _voice;
    private readonly bool _isForComfort;
    private Beat _beat = Beat.Rests;
    private double _since;
    private CloudNote? _note;
    private GoodDay? _paper;
    private Vector2 _from;
    private Action? _next;

    internal JarRoom(HatHome home, bool isReading, NPC? voice = null)
    {
        (_home, _voice, _isForComfort) = (home, voice, isReading);
        _painting = WardrobeModule.Art("assets/clouds/jar_room.png");
        _bits = WardrobeModule.Art("assets/clouds/jar_bits.png");
        _look.HasBoots = false;
        _look.Hat = home.Hat.Length > 0 ? home.Hat : HatArt.Straw;
        Arrange();
        Game1.playSound("shwip");
        if (isReading && home.Jar.Count > 0)
            Then(Take);
        else if (home.Jar.Count == 0)
        {
            Say("jar.first", "happy", "smile");
            Say("jar.second", "open", "smile");
            Then(Offer);
        }
        else
        {
            Say(IsKeptToday ? "jar.today" : "jar.pick", "open", "smile");
        }
    }

    private bool IsKeptToday => _home.Jar.Count > 0 && _home.Jar[^1].Date == HatHome.Today;

    private static string T(string key, object? tokens = null) => I18n.Get("hatcloud." + key, tokens);

    // ------------------------------------------------------------------ what she says
    private void Say(string key, string eyes, string mouth, CloudMood mood = CloudMood.Sunny) => _talk.Enqueue((T(key), mood, eyes, mouth));

    private void SayOne(string group, string eyes, string mouth) => _talk.Enqueue((I18n.Get(HatWords.Pick(_home, group)), CloudMood.Sunny, eyes, mouth));

    /// <summary>What happens when she has nothing more to say.</summary>
    private void Then(Action next) => _next = next;

    private void GoTo(Beat beat)
    {
        (_beat, _since) = (beat, Age);
        Connect();
    }

    private double Past => Age - _since;

    public override void update(GameTime time)
    {
        base.update(time);
        if (_note == null || _note.IsGone(Now))
        {
            _note = null;
            if (Age > 260 && _talk.TryDequeue(out var line))
            {
                _note = new CloudNote(_voice, line.Words, line.Mood, 150 * Px, CloudNote.TimeFor(line.Words) + 700, Px);
                _look.Wear(line.Eyes, line.Mouth);
            }
            else if (Age > 260 && _next is { } next)
            {
                _next = null;
                next();
            }
        }
        switch (_beat)
        {
            case Beat.Drops when Past > FlyMs && _paper != null:
                _home.Jar.Add(_paper);
                _paper = null;
                Game1.playSound("dwop");
                Burst(Spot(JarX, JarTop + 18f), CloudBit.Sparkle, 8, 14f, new Color(255, 240, 180));
                _look.Wear("happy", "laugh", "raised");
                SayOne("jar.kept", "happy", "laugh");
                GoTo(Beat.Rests);
                break;
            case Beat.Takes when Past > FlyMs:
                Game1.playSound(TradesBook.PageCue);
                GoTo(Beat.Reads);
                break;
        }
    }

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        switch (_beat)
        {
            case Beat.Picks:
                for (int i = 0; i < _cards.Count; i++)
                    things.Add(FirstCard + i);
                break;
            case Beat.Reads:
                things.Add(Page);
                break;
            case Beat.Rests:
                if (!IsKeptToday)
                    things.Add(Keep);
                if (_home.Jar.Count > 0)
                    things.Add(Read);
                things.Add(Shut);
                break;
        }
    }

    protected override Rectangle BoxOf(int id)
    {
        if (id >= FirstCard)
            return Box(18 + (id - FirstCard) % 2 * 146, _cards.Count > 2 ? 42 + (id - FirstCard) / 2 * 40 : 58, 138, 34);
        if (id == Page)
            return Box(62, 14, 196, 104);
        int all = 1 + (IsKeptToday ? 0 : 1) + (_home.Jar.Count > 0 ? 1 : 0), at = id switch { Keep => 0, Read => IsKeptToday ? 0 : 1, _ => all - 1 };
        return Box(160 - all * 51 + at * 102 + 2, 156, 98, 18);
    }

    protected override int Natural => _beat switch { Beat.Picks => FirstCard, Beat.Reads => Page, _ => IsKeptToday ? _home.Jar.Count > 0 ? Read : Shut : Keep };

    protected override void Do(int id)
    {
        _note?.Leave(Now);
        switch (id)
        {
            case Keep:
                Game1.playSound("smallSelect");
                Offer();
                break;
            case Read:
                Game1.playSound("smallSelect");
                Take();
                break;
            case Shut:
                GoBack();
                break;
            case Page:
                _paper = null;
                Game1.playSound("shwip");
                SayOne("jar.after", "happy", "laugh");
                GoTo(Beat.Rests);
                break;
            default:
                Rectangle box = BoxOf(id);
                _from = new Vector2(box.Center.X, box.Center.Y);
                _paper = _cards[id - FirstCard];
                Game1.playSound(TradesBook.PageCue);
                _look.Wear("right", "o");
                GoTo(Beat.Drops);
                break;
        }
    }

    protected override void GoBack()
    {
        if (_beat is Beat.Drops or Beat.Takes)
            return;
        if (_beat != Beat.Rests)
        {
            _paper = null;
            GoTo(Beat.Rests);
            return;
        }
        Game1.playSound("bigDeSelect");
        Leave();
    }

    private void Offer()
    {
        if (IsKeptToday)
            return;
        if (_cards.Count == 0)
            _cards.AddRange(GoodDays.ForToday());
        if (_home.Jar.Count > 0 || _talk.Count == 0)
            _look.Wear("up", "smile");
        GoTo(Beat.Picks);
    }

    /// <summary>One that has not been read just now; for somebody who is sad, something that they did or somebody they saw.</summary>
    private void Take()
    {
        if (_home.Jar.Count == 0)
            return;
        List<GoodDay> left = _home.Jar.Where(day => !_read.Contains(day)).ToList();
        if (left.Count == 0)
        {
            _read.Clear();
            left = _home.Jar.ToList();
        }
        if (_isForComfort && left.Where(static day => day.Kind is not (GoodDays.Here or GoodDays.Rain or GoodDays.Snow)).ToList() is { Count: > 0 } best)
            left = best;
        _paper = left[Game1.random.Next(left.Count)];
        _read.Add(_paper);
        _look.Wear("right", "o");
        Game1.playSound("dwoop");
        GoTo(Beat.Takes);
    }

    // ------------------------------------------------------------------ the sky
    private static (Color Top, Color Low, Color Light, float Night) Sky
    {
        get
        {
            int now = Game1.timeOfDay;
            (Color, Color, Color, float) morning = (new(122, 186, 232), new(232, 236, 226), new(255, 250, 238), 0f), noon = (new(98, 172, 236), new(196, 230, 248), Color.White, 0f),
                dusk = (new(104, 104, 184), new(255, 178, 132), new(255, 214, 196), 0.25f), night = (new(22, 26, 70), new(66, 76, 136), new(132, 142, 204), 1f);
            if (Game1.isRaining)
                return now >= 1900 ? (new(26, 32, 62), new(62, 74, 108), new(126, 136, 180), 0f) : (new(104, 122, 150), new(166, 182, 200), new(206, 214, 230), 0f);
            float minutes = now / 100 * 60 + now % 100;
            return minutes < 600 ? Mix(morning, noon, (minutes - 420) / 180f) : minutes < 1020 ? noon : minutes < 1110 ? Mix(noon, dusk, (minutes - 1020) / 90f) : Mix(dusk, night, (minutes - 1110) / 90f);

            static (Color, Color, Color, float) Mix((Color A, Color B, Color C, float D) from, (Color A, Color B, Color C, float D) to, float t)
            {
                t = Math.Clamp(t, 0f, 1f);
                return (Color.Lerp(from.A, to.A, t), Color.Lerp(from.B, to.B, t), Color.Lerp(from.C, to.C, t), MathHelper.Lerp(from.D, to.D, t));
            }
        }
    }

    private void DrawSky(SpriteBatch b, Color top, Color low, float night)
    {
        const int bands = 24;
        int foot = (int)Spot(0f, Floor).Y;
        for (int i = 0; i < bands; i++)
        {
            int from = foot * i / bands, to = foot * (i + 1) / bands;
            b.Draw(Game1.staminaRect, new Rectangle(0, from, width, to - from), Color.Lerp(top, low, MathF.Pow(i / (float)(bands - 1), 1.25f)));
        }
        b.Draw(Game1.staminaRect, new Rectangle(0, foot, width, height - foot), low);
        if (night > 0.1f)
        {
            for (int i = 0; i < 70; i++)
            {
                float shine = 0.55f + 0.45f * MathF.Sin((float)Age / (900f + Hash(i, 3) % 900) + i);
                var at = new Vector2(Hash(i, 1) % width, Hash(i, 2) % Math.Max(1, foot * 3 / 4));
                int side = Hash(i, 4) % 9 == 0 ? 2 * Px : Px;
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X / Px * Px, (int)at.Y / Px * Px, side, side), new Color(255, 250, 220) * (night * shine * 0.85f));
            }
            CloudBits.Draw(b, CloudBit.Moon, Spot(268f, 26f), Color.White * night, 2f * Px);
        }
        else if (!Game1.isRaining)
        {
            CloudBits.Draw(b, (int)(Age / 700) % 2 == 0 ? CloudBit.SunA : CloudBit.SunB, Spot(272f, 24f), Color.White, 2f * Px);
        }

        // cousins of hers that go by far away
        for (int i = 0; i < 4; i++)
        {
            float x = (float)((i * 131 + Age * (0.0032 + i * 0.0011)) % (Wide + 120)) - 60f, y = 20f + i * 23 % 62;
            b.Draw(HatArt.Sheet, Whole(Spot(x, y)), HatArt.Piece("body" + i), Color.Lerp(low, Color.White, 0.45f - night * 0.3f) * 0.5f, 0f, new Vector2(24f, 30f), Px * (i % 2 == 0 ? 1f : 0.75f), i % 2 == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 1f);
        }
    }

    private void DrawWeather(SpriteBatch b)
    {
        if (!Game1.isRaining && !Game1.isSnowing)
            return;
        for (int i = 0; i < 64; i++)
        {
            double pace = Game1.isRaining ? 640 + Hash(i, 7) % 260 : 5200 + Hash(i, 7) % 3600;
            float t = (float)((Age / pace + Hash(i, 8) / 65535f) % 1), x = Hash(i, 9) % width + (Game1.isRaining ? -t * 40f * Px : MathF.Sin(t * 9f + i) * 9f * Px);
            if (Game1.isRaining)
                b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)(t * height), Math.Max(1, Px / 2), 5 * Px), new Color(200, 222, 250) * 0.5f);
            else
                b.Draw(Game1.staminaRect, new Rectangle((int)x, (int)(t * height), Px * (1 + i % 2), Px * (1 + i % 2)), Color.White * 0.85f);
        }
    }

    // ------------------------------------------------------------------ drawing
    public override void draw(SpriteBatch b)
    {
        (Color top, Color low, Color light, float night) = Sky;
        DrawSky(b, top, low, night);
        b.Draw(_painting, new Vector2(Left - 80 * Px, Top - 40 * Px), null, light, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        Color near = Color.Lerp(light, Color.White, 0.6f);
        DrawJar(b, near);
        DrawCloud(b);
        DrawWeather(b);
        if (_beat == Beat.Rests && !IsLeaving)
        {
            DrawPlank(b, Keep, T("jar.keep"));
            DrawPlank(b, Read, T("jar.read"));
            DrawPlank(b, Shut, T("jar.close"));
        }
        if (_beat == Beat.Picks)
            DrawCards(b);
        if (_beat is Beat.Drops or Beat.Takes && _paper != null)
            DrawFlying(b);
        if (_beat == Beat.Reads && _paper != null)
            DrawPage(b, _paper);
        if (_beat != Beat.Reads && _beat != Beat.Picks)
            _note?.Draw(b, Spot(CloudX + 34f, 38f), Spot(CloudX, Floor - 44f), Now);
        else
            _note?.Draw(b, Spot(160f, 20f), null, Now);
        DrawSparks(b);
        DrawDark(b);
        if (!IsLeaving)
            drawMouse(b, false, Over == Nothing ? -1 : DevicePieces.GrabCursor);
    }

    private void DrawCloud(SpriteBatch b)
    {
        string mouth = _look.Mouth;
        if (_note is { IsBeingSaid: true })
            _look.Mouth = (int)(Age / 110) % 2 == 0 ? "a" : mouth;
        Vector2 feet = Spot(CloudX, Floor + 2f);
        b.Draw(Game1.shadowTexture, feet, null, Color.White * 0.7f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), Px * 2.4f, SpriteEffects.None, 1f);
        float breath = MathF.Sin((float)Age / 520f) * 0.018f;
        HatArt.Draw(b, _look, feet + new Vector2(0f, 5f * Px), Px * 1.35f, Age, 1f, press: new Vector2(1f - breath, 1f + breath));
        _look.Mouth = mouth;
    }

    /// <summary>Where each of the papers has fallen.</summary>
    private Vector2 PlaceOf(int i) => Spot(JarX - 15f + i % 4 * 10f + (i / 4 % 2 == 0 ? 0f : 2f) + Hash(i, 5) % 3 - 1f, Floor - 9f - i / 4 * 5.6f - Hash(i, 6) % 2);

    private void DrawPaper(SpriteBatch b, int color, Vector2 middle, float turn, float size = 1f) =>
        b.Draw(_bits, middle, new Rectangle(color % Colors * 16, 82, 16, 14), Color.White, turn, new Vector2(8f, 7f), Px * size, SpriteEffects.None, 1f);

    private void DrawJar(SpriteBatch b, Color light)
    {
        Vector2 corner = Spot(JarX - 32f, JarTop);
        b.Draw(Game1.shadowTexture, Spot(JarX, Floor + 1f), null, Color.White * 0.7f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), new Vector2(Px * 4.6f, Px * 1.6f), SpriteEffects.None, 1f);
        b.Draw(_bits, corner, new Rectangle(0, 0, 64, 80), light, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        int seen = Math.Min(MostSeen, _home.Jar.Count - (_beat is Beat.Takes or Beat.Reads ? 1 : 0));
        for (int i = 0; i < seen; i++)
            DrawPaper(b, Hash(i, 11), PlaceOf(i), (Hash(i, 12) % 100 / 100f - 0.5f) * 0.9f);
        b.Draw(_bits, corner, new Rectangle(64, 0, 64, 80), light, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);

        // the lid is taken off while something comes or goes
        float open = _beat is Beat.Rests ? 1f - Ease((float)Math.Clamp(Past / 300, 0, 1)) : Ease((float)Math.Clamp(Past / 220, 0, 1));
        if (_beat == Beat.Rests && Past > 100000 || Age < 400 && _beat == Beat.Rests)
            open = 0f;
        Vector2 lid = Vector2.Lerp(Spot(JarX, JarTop + 7f), Spot(JarX + 48f, Floor - 5f), open) - new Vector2(0f, MathF.Sin(open * MathF.PI) * 26f * Px);
        b.Draw(_bits, lid, new Rectangle(128, 0, 48, 20), light, open * 0.35f, new Vector2(24f, 10f), Px, SpriteEffects.None, 1f);
        if (_beat == Beat.Rests && _home.Jar.Count > 0)
            Words(T("jar.many", new { count = _home.Jar.Count }), 110).Draw(b, Spot(JarX + 2f, JarTop - 12f), Color.Lerp(Ink, Color.White, Game1.timeOfDay >= 1830 ? 0.92f : 0f));
    }

    private static Color ColorOf(GoodDay day) => Papers[(day.Kind.Length * 5 + day.Date + (day.What.Length > 0 ? day.What[^1] : 0)) % Colors];

    private void DrawCards(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), new Color(30, 22, 60) * (0.32f * Math.Min(1f, (float)Past / 200f)));
        if (_note == null)
        {
            float shown = Math.Min(1f, (float)Past / 260f);
            Words(T("jar.pick"), 260).Draw(b, Spot(160f, 24f) + new Vector2(0f, Px / 2f), Color.Black * (0.45f * shown));
            Words(T("jar.pick"), 260).Draw(b, Spot(160f, 24f), Color.White * shown);
        }
        for (int i = 0; i < _cards.Count; i++)
        {
            float t = Ease((float)Math.Clamp((Past - i * 70) / OpenMs, 0, 1));
            if (t <= 0f)
                continue;
            Rectangle box = BoxOf(FirstCard + i);
            var middle = new Vector2(box.Center.X, box.Center.Y + (1f - t) * 60f * Px);
            float turn = ((i % 2 == 0 ? -1f : 1f) * 0.018f) * (1f - SwellOf(FirstCard + i));
            Bend(b, middle, turn, 1f + SwellOf(FirstCard + i) * 0.04f, middle);
            var paper = new Rectangle((int)middle.X - box.Width / 2, (int)middle.Y - box.Height / 2, box.Width, box.Height);
            Sheet(b, paper, ColorOf(_cards[i]), t);
            DrawPicture(b, _cards[i], new Vector2(paper.X + 18 * Px, paper.Center.Y), 1f, t);
            Words(GoodDays.Tell(_cards[i], _home), 96).Draw(b, new Vector2(paper.X + 84 * Px, paper.Center.Y), Ink * t);
            Unbend(b);
        }
    }

    /// <summary>A piece of paper with its fold and its shadow.</summary>
    private void Sheet(SpriteBatch b, Rectangle paper, Color color, float strength)
    {
        b.Draw(Game1.staminaRect, new Rectangle(paper.X + Px, paper.Y + 2 * Px, paper.Width, paper.Height), Color.Black * (0.25f * strength));
        b.Draw(Game1.staminaRect, paper, Color.Lerp(color, new Color(96, 60, 72), 0.55f) * strength);
        b.Draw(Game1.staminaRect, new Rectangle(paper.X + Px, paper.Y + Px, paper.Width - 2 * Px, paper.Height - 2 * Px), color * strength);
        b.Draw(Game1.staminaRect, new Rectangle(paper.X + Px, paper.Y + Px, paper.Width - 2 * Px, Px), Color.White * (0.6f * strength));
        b.Draw(Game1.staminaRect, new Rectangle(paper.X + Px, paper.Center.Y, paper.Width - 2 * Px, Px), Color.Lerp(color, new Color(96, 60, 72), 0.12f) * strength);
    }

    /// <summary>The thing itself, the face of whoever was there, or a drawing.</summary>
    private void DrawPicture(SpriteBatch b, GoodDay day, Vector2 middle, float size, float strength)
    {
        switch (day.Kind)
        {
            case GoodDays.Fish or GoodDays.Crop or GoodDays.Find:
                var data = ItemRegistry.GetDataOrErrorItem(day.What);
                Rectangle source = data.GetSourceRect();
                b.Draw(data.GetTexture(), middle, source, Color.White * strength, 0f, new Vector2(source.Width / 2f, source.Height / 2f), Px * size * 1.4f, SpriteEffects.None, 1f);
                return;
            case GoodDays.Gift or GoodDays.Talk or GoodDays.Love when Game1.getCharacterFromName(day.What) is { Portrait: { IsDisposed: false } face }:
                b.Draw(face, middle, new Rectangle(day.Kind == GoodDays.Love ? 0 : 64, 0, 64, 64), Color.White * strength, 0f, new Vector2(32f, 32f), Px * size * 0.42f, SpriteEffects.None, 1f);
                return;
            case GoodDays.Cloud:
                HatArt.Draw(b, new HatLook { Eyes = "happy", Mouth = "laugh", Hat = _look.Hat }, middle + new Vector2(0f, 14f * Px * size), Px * size * 0.8f, Age, 1f, strength);
                return;
        }
        string picture = day.Kind switch { GoodDays.Mine => "(T)SteelPickaxe", GoodDays.Money => "(BC)130", GoodDays.Animals => "(O)176", GoodDays.Level => "(O)434", GoodDays.Party => "(O)373", GoodDays.Gift or GoodDays.Talk or GoodDays.Love => "(O)458", _ => string.Empty };
        if (picture.Length > 0)
        {
            var data = ItemRegistry.GetDataOrErrorItem(picture);
            Rectangle source = data.GetSourceRect();
            b.Draw(data.GetTexture(), middle, source, Color.White * strength, 0f, new Vector2(source.Width / 2f, source.Height / 2f), Px * size * (source.Height > 16 ? 0.8f : 1.4f), SpriteEffects.None, 1f);
            return;
        }
        CloudBits.Draw(b, day.Kind switch { GoodDays.Rain => CloudBit.Drop, GoodDays.Snow => CloudBit.Flake, _ => CloudBit.SunA }, middle, Color.White * strength, Px * size * 1.8f);
    }

    /// <summary>A folded paper that goes into the jar, or comes out of it.</summary>
    private void DrawFlying(SpriteBatch b)
    {
        float t = (float)Math.Clamp(Past / FlyMs, 0, 1);
        bool isIn = _beat == Beat.Drops;
        Vector2 mouth = Spot(JarX, JarTop + 6f), far = isIn ? _from : Spot(160f, 66f), rest = isIn ? PlaceOf(Math.Min(MostSeen - 1, _home.Jar.Count)) : PlaceOf(Math.Min(MostSeen, _home.Jar.Count) - 1), at;
        float along = isIn ? t : 1f - t;
        if (along < 0.72f)
        {
            float k = Ease(along / 0.72f);
            at = Vector2.Lerp(far, mouth, k) - new Vector2(0f, MathF.Sin(k * MathF.PI) * 34f * Px);
        }
        else
        {
            at = Vector2.Lerp(mouth, rest, (along - 0.72f) / 0.28f);
        }
        int color = Array.IndexOf(Papers, ColorOf(_paper!));
        DrawPaper(b, color, at, along * 7f, 1f + 0.7f * (1f - along));
    }

    private void DrawPage(SpriteBatch b, GoodDay day)
    {
        float t = Ease((float)Math.Clamp(Past / OpenMs, 0, 1));
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), new Color(30, 22, 60) * (0.34f * t));
        Rectangle box = BoxOf(Page);
        var middle = new Vector2(box.Center.X, box.Center.Y);
        Bend(b, middle, (1f - t) * -0.3f - 0.012f, new Vector2(0.2f + 0.8f * t, 0.12f + 0.88f * t), middle);
        Sheet(b, box, ColorOf(day), 1f);
        for (int i = 1; i < 6; i++)
            b.Draw(Game1.staminaRect, new Rectangle(box.X + 10 * Px, box.Y + (18 + i * 14) * Px, box.Width - 20 * Px, Math.Max(1, Px / 3)), new Color(140, 110, 130) * 0.25f);
        b.Draw(Game1.staminaRect, new Rectangle(box.Center.X - 15 * Px, box.Y - 4 * Px, 30 * Px, 9 * Px), new Color(120, 186, 220) * 0.75f);
        Words(GoodDays.DateOf(day), 170).Draw(b, new Vector2(box.Center.X, box.Y + 16 * Px), Soft);
        DrawPicture(b, day, new Vector2(box.X + 36 * Px, box.Y + 60 * Px), 1.9f, 1f);
        DrawLargeWords(b, GoodDays.Tell(day, _home), new Vector2(box.X + 128 * Px, box.Y + 60 * Px));
        Unbend(b);
    }

    private void DrawLargeWords(SpriteBatch b, string text, Vector2 middle) => Words(text, 118).Draw(b, middle, Ink);
}
