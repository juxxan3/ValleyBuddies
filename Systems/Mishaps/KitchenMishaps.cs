using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>Breakfast catches fire. The farmer puts out the flames, takes care of the hand, and the two decide what to eat.</summary>
internal sealed class BurnedPan : Mishap
{
    private static readonly Vector2[] Around = { new(0f, -6f), new(-46f, 2f), new(44f, -2f), new(-18f, 12f), new(26f, 14f) };
    private readonly List<Thing> _flames = new();
    private Thing? _pan, _ouch;
    private double _smoked;

    private void Light(Vector2 top)
    {
        Vector2 at = top + Around.FirstOrDefault(spot => _flames.All(flame => Vector2.Distance(flame.At, top + spot) > 6f), new Vector2(Dice.Next(-50, 50), 6f));
        Thing flame = Put("flame", at, front: 90f, canTouch: true);
        flame.Number = Dice.Next(1000);
        flame.Paint = static (b, thing, floor, layer, clock) =>
        {
            float size = 2.4f + 2.2f * (float)Math.Min(1.0, (clock - thing.Born) / 1400.0);
            b.Draw(Game1.mouseCursors, floor, new Rectangle(276 + (int)((clock + thing.Number) / 95 % 4) * 12, 1985, 12, 11), Color.White, 0f, new Vector2(6f, 11f), size, SpriteEffects.None, layer);
        };
        _flames.Add(flame);
        Sound("fireball", 1500, 0.6f);
    }

    private void PutOut(Thing flame)
    {
        _flames.Remove(flame);
        Things.Remove(flame);
        Smoke(flame.At - new Vector2(0f, 22f), 2);
        Sound("steam", 1300, 0.6f);
    }

    internal override void Tick(double ms)
    {
        if (_ouch != null)
            (_ouch.At, _ouch.Height) = (WhoFeet + new Vector2(-20f, 18f), 14f);
        if (_pan is not { Picture: "pan_burnt" } || (_smoked += ms) < 620)
            return;
        _smoked = 0;
        Smoke(_pan.At - new Vector2(4f, 44f), 1, _flames.Count > 0 ? 0.9f : 0.5f);
    }

    internal override IEnumerator Tale()
    {
        (Point stand, Vector2 top) = Kitchen();
        yield return Go(stand, 2.6f, 0);
        _pan = Put("pan", top, front: 70f);
        Sound("furnace");
        for (int i = 0; i < 3; i++)
        {
            Steam(top - new Vector2(4f, 40f), 1);
            yield return 420.0;
        }

        _pan.Picture = "pan_burnt";
        LittleThings.Embers(Place, top - new Vector2(0f, 30f), 6);
        for (int i = 0; i < 3; i++)
            Light(top);
        Hop(Who, 6f);
        Crowd(16);
        double ouch = Say("living.burned_breakfast.ouch");
        Point back = Near(new Point(stand.X + (Me.TilePoint.X > stand.X ? -1 : 1), stand.Y + 1), 3f).FirstOrDefault(stand);
        yield return Go(back, 3.6f);
        FaceTo(top);
        yield return Math.Max(200.0, ouch - 900);
        Say("pan.help");
        Hint("pan.hint");

        // the flames
        double began = Clock, next = Clock + 3400;
        bool isWet = false;
        while (_flames.Count > 0 && Clock - began < 17000)
        {
            if (Taken() is { } flame && _flames.Contains(flame))
            {
                next = Clock + 2600;
                if (HasWateringCan)
                {
                    isWet = true;
                    Sound("wateringCan");
                    LittleThings.Splash(Place, top + new Vector2(0f, 10f), 5f);
                    foreach (Thing each in _flames.ToList())
                        PutOut(each);
                }
                else
                    PutOut(flame);
            }
            else if (Clock > next && _flames.Count < Around.Length)
            {
                next = Clock + 2600;
                Light(top);
                Hop(Who, 4f);
            }
            yield return null;
        }

        bool isAlone = _flames.Count > 0;
        if (isAlone)
        {
            yield return Go(stand, 3.4f, 0);
            foreach (Thing each in _flames.ToList())
                PutOut(each);
        }
        if (isWet)
        {
            LittleThings.Splash(Place, WhoFeet, 4f);
            yield return Say("pan.wet");
        }
        else
        {
            Thing lid = Put("lid", top, 120f, 72f);
            for (double since = Clock; Clock - since < 260;)
            {
                lid.Height = 120f - 112f * Since(since, 260);
                yield return null;
            }
            Sound("clank");
            _pan.Picture = "pan";
            _pan.Alpha = 0f;
            yield return Say(isAlone ? "pan.alone" : "pan.out");
        }

        // the hand
        _ouch = Put("ouch", WhoFeet, 14f, 30f);
        _ouch.Pace = 240;
        FaceTo();
        yield return Say("living.burned_breakfast.cry");
        yield return Ask("living.burned_breakfast.prompt", ("heal", "living.burned_breakfast.opt_yes"), ("later", "living.burned_breakfast.opt_no"));
        if (Answer != "heal")
        {
            Outcome = "refused";
            Say("living.burned_breakfast.refused");
            yield return Go(stand, 2.4f, 0);
            Things.Remove(_ouch);
            _ouch = null;
            Sound("waterSlosh");
            LittleThings.Splash(Place, top + new Vector2(0f, 14f), 3f);
            MishapModule.Wear(Who, "on_big");
            yield return 1200.0;
            yield break;
        }
        yield return Cure();
        yield return Breakfast(stand, top);
    }

    /// <summary>Water, cream and a bandage, in that order.</summary>
    private IEnumerator Cure()
    {
        Vector2 feet = WhoFeet + new Vector2(0f, 14f);
        Thing[] kit = { Put("bowl", feet + new Vector2(-66f, 34f), canTouch: true), Put("cream", feet + new Vector2(0f, 50f), canTouch: true), Put("band_heart", feet + new Vector2(64f, 34f), canTouch: true) };
        kit[0].Pace = 460;
        foreach (Thing thing in kit)
            thing.HasShadow = true;
        Sound("dwop");
        Say("pan.kit");
        Hint("pan.kit.hint");
        int step = 0;
        for (double since = Clock; step < 3 && Clock - since < 32000;)
        {
            if (Taken() is { } thing && Array.IndexOf(kit, thing) is >= 0 and var which)
            {
                if (which != step)
                {
                    thing.ShakesUntil = Clock + 320;
                    Sound("cancel");
                    Say(step == 0 ? "pan.first" : "pan.notyet");
                }
                else
                {
                    since = Clock;
                    thing.CanTouch = false;
                    step++;
                    if (which == 0)
                    {
                        Sound("waterSlosh");
                        LittleThings.Splash(Place, thing.At - new Vector2(0f, 30f), 3f);
                        Steam(thing.At - new Vector2(0f, 40f), 3);
                        if (_ouch != null)
                            Things.Remove(_ouch);
                        _ouch = null;
                        yield return Say("pan.water");
                    }
                    else if (which == 1)
                    {
                        Sound("slimeHit", 1500, 0.5f);
                        Hop(Who, 3f);
                        yield return Say("pan.cream");
                    }
                    Things.Remove(thing);
                }
            }
            yield return null;
        }
        foreach (Thing thing in kit)
            Things.Remove(thing);
        if (_ouch != null)
            Things.Remove(_ouch);
        _ouch = null;
        if (step < 3)
        {
            MishapModule.Wear(Who, "on_big");
            yield return Say("pan.self");
            yield break;
        }
        yield return Ask("pan.which", ("duck", "pan.which.duck"), ("heart", "pan.which.heart"), ("big", "pan.which.big"));
        string choice = Answer is "duck" or "big" ? Answer : "heart";
        MishapModule.Wear(Who, "on_" + choice);
        Sound("give_gift");
        LittleThings.Hearts(Place, Head, 3);
        Friend(30);
        yield return Say("pan." + choice);
    }

    private IEnumerator Breakfast(Point stand, Vector2 top)
    {
        yield return Ask("pan.ask", ("eat", "pan.eat"), ("again", "pan.again"), ("fruit", "pan.fruit"));
        Outcome = Answer is "eat" or "again" or "fruit" ? Answer : "cured";
        switch (Answer)
        {
            case "eat":
                Me.Halt();
                Me.faceDirection(2);
                for (int i = 0; i < 3; i++)
                {
                    Sound(i == 0 ? "stoneCrack" : "eat");
                    Smoke(MyFeet - new Vector2(0f, 90f), 1, 0.5f);
                    yield return 620.0;
                }
                Me.doEmote(28);
                Energy(10f);
                yield return 900.0;
                Hop(Who, 4f);
                Who.doEmote(32);
                Friend(20);
                yield return Say("pan.eat.done");
                break;
            case "again":
                Things.Clear();
                yield return Go(stand, 2.6f, 0);
                _pan = Put("pan", top, front: 70f);
                Sound("furnace");
                for (int i = 0; i < 5; i++)
                {
                    Steam(top - new Vector2(4f, 40f), 1);
                    yield return 560.0;
                }
                FaceTo();
                Give(Dice.Next(3) switch { 0 => "(O)194", 1 => "(O)195", _ => "(O)211" });
                Friend(15);
                yield return Say("pan.again.done");
                break;
            case "fruit":
                Give(Dice.Next(4) switch { 0 => "(O)613", 1 => "(O)635", 2 => "(O)636", _ => "(O)634" });
                Friend(10);
                yield return Say("pan.fruit.done");
                break;
        }
        yield return 500.0;
    }
}

/// <summary>They want to know how the food tastes. Sometimes it is perfect, and sometimes somebody has to say it.</summary>
internal sealed class SoupTaste : Mishap
{
    private Thing? _soup;
    private double _steamed;

    internal override void Tick(double ms)
    {
        if (_soup == null || (_steamed += ms) < 900)
            return;
        _steamed = 0;
        Steam(_soup.At - new Vector2(0f, 60f), 1);
    }

    internal override IEnumerator Tale()
    {
        // 0 perfect, 1 without salt, 2 with too much, 3 hot
        int taste = Dice.Next(100) switch { < 34 => 0, < 60 => 1, < 82 => 2, _ => 3 };
        (Point stand, Vector2 top) = Kitchen();
        yield return Go(stand, 2.6f, 0);
        _soup = Put("soup", top, front: 70f, canTouch: true);
        FaceTo();
        Say("living.taste_test.intro");
        Hint("soup.hint");
        bool isTasted = false;
        for (double since = Clock; !isTasted && Clock - since < 26000;)
        {
            if (Taken() == _soup)
            {
                if (Vector2.Distance(MyFeet, _soup.At) < 340f)
                    isTasted = true;
                else
                    Game1.addHUDMessage(new HUDMessage(Text("closer"), HUDMessage.error_type) { timeLeft = 2500f });
            }
            yield return null;
        }
        _soup.CanTouch = false;
        if (!isTasted)
        {
            FaceTo(top);
            Sound("gulp");
            Outcome = "alone";
            yield return 700.0;
            yield return Say("soup.alone");
            yield break;
        }

        Sound("gulp");
        yield return 500.0;
        Me.doEmote(taste switch { 0 => 32, 1 => 8, 2 => 28, _ => 16 });
        if (taste == 3)
        {
            for (int i = 0; i < 3; i++)
                LittleThings.Embers(Place, MyFeet - new Vector2(0f, 84f), 3);
            Sound("fireball", 1700, 0.5f);
        }
        Game1.addHUDMessage(new HUDMessage(Text("soup.taste." + taste), HUDMessage.newQuest_type) { timeLeft = 6000f });
        yield return 1500.0;
        yield return Ask("soup.ask", ("0", "living.taste_test.opt_delicious"), ("1", "living.taste_test.opt_salt"), ("2", "soup.opt.salty"), ("3", "soup.opt.hot"));
        if (Answer == taste.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            Outcome = taste == 0 ? "good" : "fixed";
            if (taste != 0)
            {
                FaceTo(top);
                Sound(taste == 1 ? "seeds" : "waterSlosh");
                yield return 700.0;
                FaceTo();
            }
            Energy(30f);
            Friend(25);
            yield return Say(taste switch { 0 => "living.taste_test.reply_delicious", 1 => "living.taste_test.reply_salt", 2 => "soup.salty.done", _ => "soup.hot.done" });
        }
        else if (Answer == "0")
        {
            // a kind lie does not last long
            Outcome = "lie";
            FaceTo(top);
            Sound("gulp");
            yield return 900.0;
            Hop(Who, 5f);
            FaceTo();
            Friend(20);
            yield return Say("soup.lie." + taste);
            yield return Say("soup.lie.end");
        }
        else
        {
            Outcome = "wrong";
            FaceTo(top);
            Sound("gulp");
            yield return 900.0;
            FaceTo();
            Friend(8);
            yield return Say(taste == 0 ? "soup.wrong" : "soup.none");
        }
    }
}

/// <summary>Something for a hungry afternoon: a kettle that has to whistle, or cookies that have to be taken out in time.</summary>
internal sealed class SnackTime : Mishap
{
    internal override IEnumerator Tale()
    {
        (Point stand, Vector2 top) = Kitchen();
        FaceTo();
        yield return Say("living.home_snack.intro");
        yield return Ask("living.home_snack.prompt", ("tea", "living.home_snack.opt_tea"), ("cookies", "living.home_snack.opt_cookies"));
        if (Answer is not ("tea" or "cookies"))
        {
            Outcome = "none";
            yield break;
        }
        yield return Go(stand, 3f, 0);
        if (Answer == "tea")
            yield return Tea(top);
        else
            yield return Cookies(top);
    }

    private IEnumerator Tea(Vector2 top)
    {
        Thing kettle = Put("kettle", top, front: 70f, canTouch: true);
        Sound("furnace");
        Say("snack.tea.wait");
        Hint("snack.tea.hint");
        double boils = Clock + 5200 + Dice.Next(3200), puffed = 0, whistled = 0;
        while (true)
        {
            bool isReady = Clock >= boils;
            if (Clock - puffed > (isReady ? 260 : 1100))
            {
                puffed = Clock;
                LittleThings.Puffs(Place, kettle.At + new Vector2(34f, -52f), Color.White * 0.9f, 1, isReady ? 4f : 2f, isReady ? 1.6f : 0.6f, 0.4f);
            }
            if (isReady && Clock - whistled > 1500)
            {
                whistled = Clock;
                Sound("whistle", 1700, 0.45f);
            }
            if (isReady)
                kettle.Turn = MathF.Sin((float)Clock / 34f) * 0.05f;
            if (Taken() == kettle)
            {
                if (isReady)
                    break;
                Sound("cancel");
                Say("snack.tea.early");
            }
            if (Clock > boils + 9000)
                break;
            yield return null;
        }
        bool isLate = Clock > boils + 9000;
        kettle.CanTouch = false;
        kettle.Turn = 0f;
        Sound("glug");
        FaceTo();
        yield return 500.0;
        Outcome = isLate ? "late" : "tea";
        Give("(O)614");
        Friend(isLate ? 12 : 20);
        yield return Say(isLate ? "snack.tea.late" : "living.home_snack.reply_tea");
    }

    private IEnumerator Cookies(Vector2 top)
    {
        Thing tray = Put("tray", top, front: 70f, canTouch: true);
        Sound("openBox");
        Say("snack.cookies.wait");
        Hint("snack.cookies.hint");
        double began = Clock, golden = 4800 + Dice.Next(2600), puffed = 0;
        while (true)
        {
            double cooked = Clock - began;
            int before = tray.Frame;
            tray.Frame = cooked < golden ? 0 : cooked < golden + 3400 ? 1 : cooked < golden + 6600 ? 2 : 3;
            if (tray.Frame == 1 && before == 0)
                LittleThings.Sparkles(Place, tray.At - new Vector2(0f, 26f), 4, new Color(255, 226, 140));
            if (Clock - puffed > 700)
            {
                puffed = Clock;
                if (tray.Frame < 2)
                    Steam(tray.At - new Vector2(0f, 40f), 1);
                else
                    Smoke(tray.At - new Vector2(0f, 40f), tray.Frame - 1, 0.6f);
            }
            if (Taken() == tray || cooked > golden + 9500)
                break;
            yield return null;
        }
        tray.CanTouch = false;
        Sound("pickUpItem");
        FaceTo();
        yield return 400.0;
        Outcome = tray.Frame switch { 0 => "raw", 1 => "golden", 2 => "dark", _ => "burnt" };
        switch (tray.Frame)
        {
            case 1:
                Give("(O)223", 3);
                break;
            case 3:
                Give("(O)390");
                break;
            default:
                Give("(O)223", tray.Frame == 2 ? 2 : 1);
                break;
        }
        Friend(tray.Frame == 1 ? 25 : 18);
        Crowd(tray.Frame == 3 ? 8 : 32);
        yield return Say(tray.Frame switch { 0 => "snack.raw", 1 => "living.home_snack.reply_cookies", 2 => "snack.dark", _ => "snack.burnt" });
    }
}

/// <summary>A bag of flour, a sneeze, and somebody who is white from the hair to the shoes.</summary>
internal sealed class FlourCloud : Mishap
{
    private const int Shakes = 6;
    private Texture2D? _copy;
    private Rectangle _source;
    private Texture2D? _from;
    private float _flour;

    internal override IEnumerator Tale()
    {
        (Point stand, Vector2 top) = Kitchen();
        yield return Go(stand, 2.6f, 0);
        Thing bag = Put("flour", top, front: 70f);
        yield return Say("flour.start");
        for (int i = 0; i < 3; i++)
        {
            bag.ShakesUntil = Clock + 260;
            Sound("sandyStep");
            yield return 420.0;
        }
        Puppet.Stay(Who, 2);
        Say("flour.sneeze");
        yield return 900.0;

        Sound("explosion", 1700, 0.35f);
        Sound("dirtyHit");
        Hop(Who, 6f);
        LittleThings.Puffs(Place, WhoFeet - new Vector2(0f, 50f), Color.White, 9, 5f, 0.5f, 1.4f);
        _flour = 1f;
        bag.Turn = 1.2f;
        Crowd(16);
        yield return 1500.0;
        Who.doEmote(40);
        yield return 1300.0;
        yield return Say("flour.surprise");
        Hint("flour.hint");
        Body.CanTouch = true;

        int left = Shakes;
        bool hasFought = false;
        for (double since = Clock; left > 0 && Clock - since < 24000;)
        {
            if (Taken() == Body && Vector2.Distance(MyFeet, WhoFeet) < 240f)
            {
                left--;
                since = Clock;
                _flour = left / (float)Shakes;
                Sound("dustMeep", 1200 + (Shakes - left) * 90, 0.4f);
                Who.shake(220);
                LittleThings.Puffs(Place, WhoFeet - new Vector2(0f, 60f), Color.White * 0.95f, 3, 4f, 0.5f, 1f);
                if (left == Shakes / 2 && !hasFought)
                {
                    // now it is their turn
                    hasFought = true;
                    FaceTo();
                    yield return Say("flour.throw");
                    for (int i = 0; i < 3; i++)
                    {
                        LittleThings.Throw(Place, Little.Snowball, WhoFeet - new Vector2(0f, 60f), MyFeet - new Vector2(0f, 50f), 24, 70f, 2.5f);
                        yield return 400.0;
                        Sound("dirtyHit", 1500, 0.6f);
                        LittleThings.Puffs(Place, MyFeet - new Vector2(0f, 60f), Color.White, 4, 4f, 0.4f, 1.1f);
                        if (i == 1)
                            Me.doEmote(16);
                    }
                    since = Clock;
                }
            }
            yield return null;
        }
        Outcome = left == 0 ? "clean" : "white";
        Body.CanTouch = false;
        FaceTo();
        Friend(left == 0 ? 30 : 10);
        if (left > 0)
        {
            yield return Say("flour.white");
            yield break;
        }
        yield return Say("flour.clean");
        yield return Go(stand, 2.6f, 0);
        Things.Remove(bag);
        Thing cake = Put("(O)221", top, front: 70f);
        cake.Scale = 0f;
        Sound("yoba");
        for (double since = Clock; Clock - since < 420;)
        {
            cake.Scale = 4f * Since(since, 420);
            yield return null;
        }
        LittleThings.Sparkles(Place, top - new Vector2(0f, 30f), 5, Color.White);
        yield return 600.0;
        FaceTo();
        Give("(O)221");
        Things.Remove(cake);
        yield return Say("flour.cake");
    }

    internal override void End()
    {
        _copy?.Dispose();
        _copy = null;
    }

    /// <summary>The same picture of them, with flour all over it. It is only made again when they change to another picture.</summary>
    internal override void Draw(SpriteBatch b)
    {
        if (_flour <= 0f || Who.IsInvisible || Who.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        Rectangle source = Who.Sprite.SourceRect;
        if (source.Width <= 0 || source.Height <= 0 || !sheet.Bounds.Contains(source))
            return;
        if (_copy == null || _copy.Width != source.Width || _copy.Height != source.Height)
        {
            _copy?.Dispose();
            _copy = new Texture2D(Game1.graphics.GraphicsDevice, source.Width, source.Height);
            _from = null;
        }
        if (!ReferenceEquals(_from, sheet) || _source != source)
        {
            var dots = new Color[source.Width * source.Height];
            sheet.GetData(0, source, dots, 0, dots.Length);
            for (int i = 0; i < dots.Length; i++)
            {
                Color dot = dots[i];
                int x = i % source.Width, y = i / source.Width;
                float much = 0.80f + 0.14f * MathF.Sin(x * 2.3f + y * 1.7f);
                var flour = new Color(dot.A, dot.A, (byte)(dot.A * 0.985f), dot.A);
                dots[i] = Color.Lerp(dot, flour, Math.Clamp(much, 0f, 0.92f));
            }
            _copy.SetData(dots);
            (_from, _source) = (sheet, source);
        }
        Vector2 at = Who.getLocalPosition(Game1.viewport) + new Vector2(32f, Who.GetBoundingBox().Height / 2f);
        SpriteEffects side = Who.flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        b.Draw(_copy, at, null, Color.White * (0.15f + 0.85f * _flour), Who.rotation, new Vector2(source.Width / 2f, source.Height * 3f / 4f), Math.Max(0.2f, Who.Scale) * 4f, side, Who.StandingPixel.Y / 10000f + 1E-05f);
    }
}

/// <summary>A whole bottle of soap in the sink. Bubbles for everybody.</summary>
internal sealed class TooMuchSoap : Mishap
{
    private const int Many = 14;
    private readonly List<Thing> _bubbles = new();
    private Thing? _beard, _hat;
    private int _mine, _theirs;

    internal override void Tick(double ms)
    {
        foreach (Thing bubble in _bubbles)
        {
            float phase = bubble.Number * 1.7f;
            bubble.At += new Vector2(MathF.Sin((float)Clock / 900f + phase) * 0.5f, MathF.Cos((float)Clock / 1300f + phase) * 0.3f) * (float)(ms / 16.7);
            bubble.Height = 60f + 26f * MathF.Sin((float)Clock / 700f + phase);
        }
        if (_beard != null)
            Dress(_beard, 58f);
        if (_hat != null)
            Dress(_hat, 6f);
    }

    /// <summary>Foam on their face, seen from the front.</summary>
    private void Dress(Thing foam, float below)
    {
        Vector2 feet = WhoFeet;
        foam.At = feet;
        foam.Front = 30f;
        foam.Height = feet.Y - (Head.Y + below + 12f);
    }

    private void Pop(Thing bubble)
    {
        _bubbles.Remove(bubble);
        bubble.CanTouch = false;
        (bubble.Picture, bubble.Born, bubble.Pace, bubble.Frame) = ("pop", Clock, 90, 0);
        bubble.Tag = "gone";
        Sound("miniharp_note", 1200 + new[] { 0, 200, 400, 700, 900 }[(_mine + _theirs) % 5] + (_mine + _theirs) / 5 % 2 * 1200, 0.8f);
    }

    internal override IEnumerator Tale()
    {
        (Point stand, Vector2 top) = Sink();
        yield return Go(stand, 2.6f, 0);
        Sound("waterSlosh");
        Thing foam = Put("foam1", top + new Vector2(0f, 14f), front: 66f);
        LittleThings.Bubbles(Place, top - new Vector2(0f, 20f), 4);
        yield return Say("soap.start");
        FaceTo();
        yield return Say("soap.bottle");
        foam.CanTouch = true;
        Hint("soap.hint");

        // it grows until somebody turns off the water
        List<Point> floor = Near(stand, 4.5f).Where(tile => tile != Who.TilePoint).Take(16).ToList();
        double began = Clock, next = Clock + 900;
        while (Clock - began < 15000)
        {
            Thing? hand = Taken();
            if (hand != null && (hand == foam || hand.Tag == "foam"))
                break;
            if (Clock > next && Things.Count < 13)
            {
                next = Clock + 900;
                int size = Things.Count;
                foam.Picture = size > 6 ? "foam3" : size > 2 ? "foam2" : "foam1";
                if (floor.Count > 0)
                {
                    Point tile = floor[0];
                    floor.RemoveAt(0);
                    Thing more = Put(Dice.Next(3) == 0 ? "foam1" : "foam2", Feet(tile) + new Vector2(Dice.Next(-14, 15), 18f + Dice.Next(-6, 8)), canTouch: true);
                    (more.Tag, more.HasArrow, more.IsTurned) = ("foam", false, Dice.Next(2) == 0);
                }
                Sound("bubbles", 1200 + Dice.Next(5) * 120, 0.5f);
                LittleThings.Bubbles(Place, top - new Vector2(0f, 20f), 2);
            }
            foreach (Thing each in Things)
            {
                if (each.Picture.StartsWith("foam", StringComparison.Ordinal))
                    each.Press = Vector2.One * (0.25f + 0.75f * Since(each.Born, 700)) + new Vector2(1f, -1f) * (MathF.Sin((float)Clock / 260f + each.At.X) * 0.03f);
            }
            yield return null;
        }
        foam.CanTouch = false;
        foreach (Thing each in Things)
            each.CanTouch = false;
        Sound("axchop", 1900, 0.3f);
        Hop(Who, 4f);

        // who pops the most
        foreach (Point tile in InView().Take(Many))
        {
            Thing bubble = Put("bubble", Feet(tile), 60f, 40f, canTouch: true);
            (bubble.Pace, bubble.Number, bubble.HasArrow, bubble.HasShadow) = (260, _bubbles.Count, false, true);
            bubble.Scale = 2.6f + Dice.Next(3) * 0.6f;
            _bubbles.Add(bubble);
        }
        Crowd();
        Say("soap.contest");
        double theirs = Clock + 1500;
        for (double since = Clock; _bubbles.Count > 0 && Clock - since < 26000;)
        {
            // with a click, or by walking into them
            Thing? mine = Taken();
            if (mine == null || !_bubbles.Contains(mine))
                mine = _bubbles.FirstOrDefault(each => Vector2.Distance(each.At, MyFeet) < 40f);
            if (mine != null)
            {
                _mine++;
                Pop(mine);
            }
            if (Clock > theirs && _bubbles.Count > 0)
            {
                Thing near = _bubbles.OrderBy(each => Vector2.Distance(each.At, WhoFeet)).First();
                if (Vector2.Distance(near.At, WhoFeet) < 100f)
                {
                    theirs = Clock + 1050;
                    _theirs++;
                    Hop(Who, 4f);
                    Pop(near);
                }
                else
                    Puppet.Walk(Who, Feet(Near(TileOf(near.At), 3f).FirstOrDefault(Who.TilePoint)), 3.2f);
            }
            Things.RemoveAll(each => each.Tag == "gone" && Clock - each.Born > 260);
            yield return null;
        }
        foreach (Thing rest in _bubbles.ToList())
            Pop(rest);
        yield return 300.0;
        Things.RemoveAll(static each => each.Tag == "gone");
        FaceTo();
        Friend(20);
        Outcome = _mine > _theirs ? "won" : _mine == _theirs ? "tie" : "lost";
        yield return Say("soap." + Outcome, new { count = _mine, other = _theirs });

        // and foam on the chin
        Puppet.Stay(Who, 2);
        _beard = Put("beard", WhoFeet);
        Sound("dwop");
        yield return 500.0;
        yield return Ask("soap.beard", ("beard", "soap.beard.yes"), ("hat", "soap.beard.hat"));
        Puppet.Stay(Who, 2);
        if (Answer == "hat")
        {
            _hat = Put("foam_hat", WhoFeet);
            Sound("dwop", 1500);
            yield return 300.0;
        }
        Crowd();
        Friend(10);
        yield return Say(Answer == "hat" ? "soap.lewis" : "soap.old");
        foreach (Thing each in Things)
            each.Tag = "foam";
        for (double since = Clock; Clock - since < 900;)
        {
            foreach (Thing each in Things)
                each.Alpha = 1f - Since(since, 900);
            yield return null;
        }
    }
}

/// <summary>A jar of pickles against two people.</summary>
internal sealed class StuckJar : Mishap
{
    private Thing? _jar, _lid;
    private bool _isMine;

    internal override void Tick(double ms)
    {
        if (_jar == null)
            return;
        Hold(_jar, _isMine ? Me : Who, 26f);
        if (_lid is { Tag: "" })
            (_lid.At, _lid.Height, _lid.Front) = (_jar.At, _jar.Height + 32f, _jar.Front + 1f);
    }

    internal override IEnumerator Tale()
    {
        Point near = Near(Me.TilePoint, 2.2f).Where(tile => tile != Me.TilePoint).FirstOrDefault(Who.TilePoint);
        _jar = Put("jar", WhoFeet);
        _lid = Put("jar_lid", WhoFeet);
        _jar.Scale = _lid.Scale = 2.5f;
        for (int i = 0; i < 3; i++)
        {
            _jar.ShakesUntil = _lid.ShakesUntil = Clock + 260;
            Sound("clubhit", 1700, 0.3f);
            yield return 520.0;
        }
        yield return Go(near, 2.8f);
        FaceTo();
        yield return Say("jar.ask");
        yield return Ask("jar.question", ("yes", "jar.yes"), ("no", "jar.no"));
        if (Answer != "yes")
        {
            Outcome = "refused";
            yield return Try();
            yield return Say("jar.alone");
            yield break;
        }

        Me.Halt();
        Me.faceDirection(2);
        _isMine = true;
        Sound("pickUpItem");
        Hint("jar.hint");
        const float Need = 13f;
        float done = 0f;
        TakesAnyPress = true;
        Presses();
        for (double since = Clock; done < Need && Clock - since < 7500;)
        {
            int many = Math.Min(2, Presses());
            if (many > 0)
            {
                done += many;
                _jar.ShakesUntil = _lid.ShakesUntil = Clock + 90;
                _lid.Turn = done * 0.02f * (done % 2 < 1 ? 1 : -1);
                Sound("clubhit", 1300 + (int)(done * 60), 0.3f);
            }
            done = Math.Max(0f, done - 0.018f);
            yield return null;
        }
        TakesAnyPress = false;
        if (done >= Need)
        {
            Outcome = "opened";
            yield return Pop(MyFeet);
            Give("(O)342");
            Friend(20);
            yield return Say("jar.open");
        }
        else
        {
            // it always opens for the second person
            Outcome = "loosened";
            Me.doEmote(28);
            yield return 700.0;
            _isMine = false;
            yield return Say("jar.give");
            yield return Try();
            Give("(O)342");
            Friend(20);
            yield return Say("jar.loosened");
        }
        yield return 300.0;
    }

    private IEnumerator Try()
    {
        for (int i = 0; i < 2 && _jar != null && _lid != null; i++)
        {
            _jar.ShakesUntil = _lid.ShakesUntil = Clock + 220;
            Sound("clubhit", 1500, 0.3f);
            yield return 420.0;
        }
        yield return Pop(WhoFeet);
    }

    /// <summary>The lid crosses the room, and it is heard where it falls.</summary>
    private IEnumerator Pop(Vector2 from)
    {
        if (_lid == null)
            yield break;
        Sound("openBox", 1700);
        Sound("dwop");
        _lid.Tag = "flies";
        Vector2 to = Feet(InView().OrderByDescending(tile => Vector2.Distance(Feet(tile), from)).Skip(3).FirstOrDefault(TileOf(from)));
        float far = Math.Min(420f, Vector2.Distance(from, to));
        to = from + (to - from) * (far / Math.Max(1f, Vector2.Distance(from, to)));
        for (double since = Clock; Clock - since < 760;)
        {
            float t = Since(since, 760);
            _lid.At = Vector2.Lerp(from, to, t);
            _lid.Height = 70f * (1f - t) + MathF.Sin(t * MathF.PI) * 190f;
            _lid.Turn = t * 15f;
            yield return null;
        }
        (_lid.Height, _lid.Turn) = (0f, 0f);
        Sound("clank");
        foreach (int hop in new[] { 34, 14 })
        {
            for (double since = Clock; Clock - since < hop * 6;)
            {
                _lid.Height = MathF.Sin(Since(since, hop * 6) * MathF.PI) * hop;
                yield return null;
            }
            Sound("clank", 1700, 0.4f);
        }
    }
}
