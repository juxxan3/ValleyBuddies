using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>The birthday of whoever is on the other side of the screen: everybody waits in the dark, and there is a cake.</summary>
internal sealed partial class FeastRoom
{
    private const int Candles = 7;
    private const float CakeX = 236f, CakeFoot = 165f;

    /// <summary>When each candle went out, or nothing while it burns.</summary>
    private readonly double[] _outAt = new double[Candles];
    private double _blownAt = -10000;
    private double _photoAt = -1;

    private IEnumerable<Beat> Birthday()
    {
        AtTheYard();
        _hasHats = true;
        Air = new Color(4, 6, 30) * 0.66f;
        if (_home.Hat.Length == 0)
            _look.Hat = "party";
        PutHer(HostX, HostFoot, "big", "flat", "cover");
        PutEverybody(hasCake: true);
        // they are looking at the place where the door is
        foreach (Body body in _places.Values)
            body.Facing = 3;
        float middle = _you.X;
        _you.X = -24f;
        Array.Fill(_outAt, -1);
        Thing table = PutBit(Table, CakeX, CakeFoot, isHidden: true), cake = PutBit(Cake, CakeX, CakeFoot - 30f, isHidden: true);
        (table.Depth, cake.Depth) = (CakeFoot, CakeFoot + 0.1f);
        var fire = new Thing { Paint = PaintCandles, X = CakeX, Foot = CakeFoot - 30f, Depth = CakeFoot + 0.2f, Wide = 72f, Tall = 60f, IsHidden = true };
        Things.Add(fire);

        yield return Text("birthday.page");
        Walk(_you, 24f, 17);
        yield return Arrive();
        yield return Say(_you, "birthday.you", CloudMood.Night);
        yield return Hers("birthday.shh", "tight", "flat", "cover", CloudMood.Night, hops: false);
        yield return Wait(600);
        LightUp();
        StartSong(Song);
        Air = Color.Transparent;
        Cheer();
        Throw(HostX, 92f, 60);
        Throw(236f, 92f, 60);
        _you.HopAt = Age;
        yield return Hers("birthday.surprise", "happy", "laugh", "raised", CloudMood.Shiny);
        Hush();
        Walk(_you, middle, 14);
        yield return Arrive();
        foreach (Body body in People)
            body.Facing = 2;
        yield return Hers(_isLate ? "birthday.late" : "birthday.real", "happy", "smile");

        // the cake
        Show(table, "dwoop");
        yield return Wait(260);
        Show(cake, "dwop");
        yield return Wait(320);
        Show(fire, "fireball");
        yield return Hers("birthday.cake", "wink", "laugh");
        foreach (Tie tie in new[] { Tie.Partner, Tie.Child, Tie.Grown, Tie.Friend })
        {
            if (The(tie) is { } guest && (tie != Tie.Friend || The(Tie.Partner) == null))
                yield return SaysGuest(guest, "birthday");
        }
        yield return Hers(_guests.Count > 0 ? "birthday.sing" : "birthday.sing.alone", "happy", "laugh");
        Hush();
        StartSong(SongCue + "birthday");
        (_sungAt, _lives) = (Age, Sway);
        yield return Wait(1111);
        // four lines of six beats each: she sings the first and the last one, and the others are for whoever came
        Body[] singers = _guests.Select(guest => _places[guest]).Append(_her).ToArray();
        for (int line = 1; line <= 4; line++)
        {
            Body singer = line is 1 or 4 ? _her : singers[(line - 2) % singers.Length];
            _isSheTalking = ReferenceEquals(singer, _her);
            Say(singer, "birthday.song." + line, CloudMood.Shiny, hops: false);
            for (int half = 0; half < 2; half++)
            {
                foreach (Body body in People)
                    Burst(Spot(body.X + 9f, body.Mouth.Y - 34f), (line + half) % 2 == 0 ? CloudBit.NoteBright : CloudBit.NotePairBright, 2, 17f, Tones[(People.IndexOf(body) + line + half) % Tones.Length], 1900);
                yield return Wait(3 * SungBeat);
            }
        }
        Hush();
        _lives = null;
        Cheer();
        Throw(120f, 96f);
        Throw(262f, 96f);
        yield return Wait(900);

        // a wish, and three breaths
        yield return Hers("birthday.blow", "big", "smile");
        for (int breath = 0; breath < 3; breath++)
        {
            yield return Touch(fire);
            Hush();
            Blow(breath == 2 ? Candles : (breath + 1) * 3);
            yield return Wait(900);
        }
        // one of them does not give up
        yield return Wait(500);
        _outAt[3] = -1;
        LiveSound.Once("fireball", 0.5f, 1700);
        yield return Hers("birthday.again", "sly", "side", null);
        yield return Touch(fire);
        Hush();
        Blow(Candles);
        yield return Wait(700);
        Cheer();
        Throw(CakeX, 108f, 60);
        yield return Wait(900);

        yield return Hers("birthday.glad", "half", "smile", "chest", CloudMood.Love);
        Hearts(_you, 10);
        yield return Wait(700);

        // everybody together
        foreach (Body body in People)
            body.Facing = 2;
        yield return Hers(_guests.Count > 0 ? "birthday.photo" : "birthday.photo.alone", "happy", "laugh", "raised");
        Hush();
        yield return Wait(700);
        _photoAt = Age;
        LiveSound.Once("cameraNoise", 0.8f);
        _extras = DrawPhoto;
        yield return Wait(2600);
        yield return Hers("birthday.keep", "happy", "laugh", "raised", hops: false);
        Hush();
        _extras = null;

        // and something in the sky
        LookUp();
        Fire(500, 186f, 38f, FireShow.Kind.Ball, 1, 28f);
        Fire(1100, 280f, 34f, FireShow.Kind.Ball, 4, 28f);
        Fire(1800, SkyX, 28f, FireShow.Kind.Willow, 1, 32f);
        yield return Wait(3400);
        bool isNamed = FireWord(300, _me.Name, 36f);
        if (!isNamed)
            FireHeart(300, SkyX, 36f, 3.4f);
        yield return Wait(2600);
        yield return Hers(isNamed ? "sky.name" : "sky.heart", "happy", "laugh", "raised", CloudMood.Shiny);
        FireHeart(0, SkyX, 38f, 3.4f);
        yield return Hers("birthday.end", "happy", "smile", null, CloudMood.Love);
        yield return Wait(1400);
    }

    private const double SungBeat = 60000d / 108d;
    private double _sungAt;

    /// <summary>Everybody moves with the song, and she conducts it.</summary>
    private void Sway()
    {
        int beat = (int)((Age - _sungAt) / SungBeat);
        _look.Arms = beat % 3 == 0 ? "raised" : beat % 3 == 1 ? "wave0" : "wave1";
        for (int i = 0; i < People.Count; i++)
        {
            if ((beat + i) % 3 == 0 && Age - People[i].HopAt > 900)
                People[i].HopAt = Age;
        }
    }

    private void Blow(int upTo)
    {
        _blownAt = Age;
        LiveSound.Once("wind", 0.6f, 1700);
        for (int i = 0; i < upTo && i < Candles; i++)
        {
            if (_outAt[i] < 0)
                _outAt[i] = Age + 120 + i % 3 * 90;
        }
        Vector2 from = Spot(CakeX, CakeFoot - 66f);
        Burst(from, CloudBit.Puff, 6, 20f, null, 700);
    }

    private void PaintCandles(SpriteBatch b, Vector2 foot, float size)
    {
        float wind = Math.Clamp(1f - (float)(Age - _blownAt) / 700f, 0f, 1f);
        for (int i = 0; i < Candles; i++)
        {
            // around the cake, the ones at the sides a little lower
            float t = i / (Candles - 1f) * 2f - 1f, x = MathF.Round(CakeX + t * 15f), y = MathF.Round(CakeFoot - 30f - 45f + t * t * 3f + (i % 2 == 0 ? 0f : 2f));
            Color wax = Tones[i % Tones.Length];
            Fill(b, x - 1f, y, 3f, 10f, new Color(70, 34, 52));
            Fill(b, x, y, 2f, 9f, wax);
            Fill(b, x, y + 2f, 2f, 1f, Color.White);
            Fill(b, x, y + 6f, 2f, 1f, Color.White);
            Fill(b, x, y - 2f, 1f, 2f, new Color(60, 40, 44));
            bool isOut = _outAt[i] >= 0 && Age >= _outAt[i];
            if (!isOut)
            {
                float lick = MathF.Sin((float)Age * 0.012f + i * 1.7f), lean = wind * 5f + lick * 0.6f;
                DuoInk.Soft(b, Spot(x + 0.5f, y - 5f), 26f * Px, 28f * Px, new Color(255, 190, 90), 0.5f);
                Fill(b, x - 1f + lean * 0.3f, y - 5f, 3f, 3f, new Color(255, 156, 60));
                Fill(b, x + lean * 0.5f, y - 7f - (lick > 0f ? 1f : 0f), 1f, 3f + (lick > 0f ? 1f : 0f), new Color(255, 206, 96));
                Fill(b, x + lean * 0.3f, y - 5f, 1f, 2f, new Color(255, 250, 214));
            }
            else if (Age - _outAt[i] is var smoke and < 1500)
            {
                for (int k = 0; k < 4; k++)
                {
                    float s = (float)smoke / 1500f + k * 0.12f;
                    if (s < 1f)
                        Fill(b, x + MathF.Round(MathF.Sin(s * 8f + i) * 2f), y - 4f - s * 20f, 1f, 1f, new Color(220, 220, 236) * (0.8f * (1f - s)));
                }
            }
        }
    }

    /// <summary>The picture: a soft light that goes away, a white frame and the real date.</summary>
    private void DrawPhoto(SpriteBatch b)
    {
        float t = (float)(Age - _photoAt), light = Math.Clamp(1f - t / 700f, 0f, 1f), open = Ease(Math.Clamp((t - 180f) / 420f, 0f, 1f));
        var paper = new Color(250, 246, 236);
        // the frame comes in from the edges of the window
        float side = 20f * open, low = 30f * open;
        Fill(b, -80f, -40f, 480f, 40f + side * 0.8f, paper * open);
        Fill(b, -80f, 180f - low, 480f, 60f, paper * open);
        Fill(b, -80f, -40f, 80f + side, 260f, paper * open);
        Fill(b, 320f - side, -40f, 120f, 260f, paper * open);
        if (open >= 1f)
        {
            Vector2 under = Spot(160f, 180f - low / 2f - Lift);
            Bend(b, under, 0f, 2f, under);
            Words(RealDays.Now.ToString("D", RealDays.Culture), 140).Draw(b, under, new Color(96, 70, 92));
            Unbend(b);
        }
        if (light > 0f)
            Fill(b, -80f, -40f, 480f, 260f, Color.White * (light * 0.75f));
    }
}
