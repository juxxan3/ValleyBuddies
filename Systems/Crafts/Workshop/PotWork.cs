using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The pot is stirred following a star that goes round its rim: three laps, each one faster than the last, and the third the
/// other way round. Water turns into soup little by little.
/// </summary>
internal sealed class PotWork : KitchenWork
{
    private const float PotX = 642f, PotY = 4f, RimX = 46f, RimY = 12f, TurnMs = 380f, EndMs = 520f;

    /// <summary>The middle of what is inside.</summary>
    private static readonly Vector2 Middle = new(720f, 31f);

    private static readonly float[] LapMs = { 1750f, 1450f, 1650f };

    private static readonly Color Water = new(196, 224, 232);

    private readonly List<(Bit Bit, float Angle, float Reach, float Since)> _inside = new();
    private float _star = -MathF.PI * 0.5f, _way, _sum, _time, _pauseUntil, _spoon = -MathF.PI * 0.9f, _reach = 0.8f, _swirl, _speed, _cooked, _bubbleAt, _stirAt, _over = -1f;
    private Vector2 _lastHand;
    private bool _isGoing, _usesKeys;
    private int _lap;

    internal PotWork(Bench bench, Recipe recipe) : base(bench, recipe) => _lastHand = new Vector2(float.NaN);

    internal override int Stop => Hearth;

    internal override Vector2? Mouth => Middle;

    internal override int Steps => LapMs.Length;

    internal override string Words => !_isGoing ? "kitchen.do.pot" : _lap >= 2 ? "kitchen.do.pot.back" : "kitchen.do.pot.go";

    internal override bool HidesHand => !_usesKeys && _over < 0f && Hand is { X: > 622f and < 818f, Y: < 96f };

    /// <summary>The way of the star: 1 like a clock, -1 the other way.</summary>
    private float Way => _lap == 2 ? -1f : 1f;

    internal override void Take(Bit bit)
    {
        int number = _inside.Count;
        _inside.Add((bit, number * 2.4f, 0.32f + number % 3 * 0.24f, Age));
        Say("dropItemInWater", 900 + number * 60, 0.45f);
        Vector2 at = InsideAt(number * 2.4f, 0.32f + number % 3 * 0.24f);
        B.Burst(at, CloudBit.Drop, 3, 8f, Shade(Stew, 0.3f), 380);
    }

    /// <summary>The color of what is being cooked, that starts as water.</summary>
    private Color Stew => Color.Lerp(Water, Cook.Tint, 0.12f + 0.88f * Ease(_cooked));

    private static Vector2 InsideAt(float angle, float reach) => Middle + new Vector2(MathF.Cos(angle) * RimX * reach, MathF.Sin(angle) * RimY * reach);

    private static Vector2 RimAt(float angle) => Middle + new Vector2(MathF.Cos(angle) * 54f, MathF.Sin(angle) * 14.5f - 1f);

    private static float Turned(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    protected override void Live(float past)
    {
        _bubbleAt -= past;
        if (_bubbleAt < 0f)
        {
            _bubbleAt = 420f + Dice.Next(500);
            Breathe(Middle + new Vector2(Dice.Next(-34, 35), -4f), new Vector2(Dice.Next(-6, 7), -20f - Dice.Next(10)), 1300f, 1.1f, Color.Lerp(Color.White, Stew, 0.25f) * 0.7f);
            if (Dice.Next(3) == 0)
                Say("bubbles", 1000 + Dice.Next(400), 0.3f);
        }
        _swirl += past * _speed * 0.011f;
        _speed *= MathF.Exp(-past * 0.0016f);
        if (_over >= 0f)
        {
            _spoon += past * 0.002f * Way;
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }

        // the hand, or the keys that push the spoon
        if (!float.IsNaN(_lastHand.X) && Vector2.DistanceSquared(_lastHand, Hand) > 6f)
            _usesKeys = false;
        _lastHand = Hand;
        float lap = LapMs[Math.Min(_lap, LapMs.Length - 1)], step = MathF.Tau / lap * past * Way, before = _spoon;
        bool isPaused = Age < _pauseUntil;
        if (_usesKeys)
        {
            if (!isPaused)
                _spoon += step * (IsPressing ? 1.55f : 0.42f);
            _reach += (0.86f - _reach) * (1f - MathF.Exp(-past * 0.01f));
        }
        else
        {
            var toHand = new Vector2((Hand.X - Middle.X) / RimX, (Hand.Y - Middle.Y) / RimY);
            float far = toHand.Length();
            _reach = Math.Clamp(far, 0.12f, 0.92f);
            if (far > 0.22f)
                _spoon = MathF.Atan2(toHand.Y, toHand.X);
        }
        float moved = Turned(_spoon - before);
        _speed = Math.Clamp(_speed + moved * 0.18f, -1.6f, 1.6f);
        _stirAt += Math.Abs(moved);
        if (_stirAt > MathF.PI)
        {
            _stirAt -= MathF.PI;
            Say("waterSlosh", 1150 + Dice.Next(250), 0.35f);
        }

        float away = Math.Abs(Turned(_spoon - _star));
        if (!_isGoing)
        {
            // it does not start until the spoon is with it, but it does not wait for ever either
            if (Age > 500f && (away < 0.6f || Age > 3200f))
                Start();
            return;
        }
        if (isPaused)
            return;
        _star += step;
        _way += Math.Abs(step);
        _sum += (_reach < 0.2f ? 0.1f : Near(away, 0.46f, 1.35f)) * past;
        _time += past;
        _cooked = Math.Min(1f, (_lap + _way / MathF.Tau) / LapMs.Length);
        if (_way < MathF.Tau)
            return;

        Mark(Math.Min(1f, _sum / Math.Max(1f, _time) * 1.12f), RimAt(_star));
        (_way, _sum, _time) = (0f, 0f, 0f);
        _lap++;
        if (_lap >= LapMs.Length)
        {
            _over = Age;
            Say("dwop", 1250);
            B.Burst(Middle, CloudBit.Sparkle, 10, 34f, null, 760);
            return;
        }
        // before going back, it stops to think
        _pauseUntil = _lap == 2 ? Age + TurnMs : Age;
        if (_lap == 2)
            Say("dwop", 900);
    }

    private void Start()
    {
        _isGoing = true;
        Say("shwip", 1300, 0.8f);
    }

    protected override void Pressed()
    {
        if (!ByKeys)
            return;
        if (!_usesKeys)
            _spoon = _star - 0.45f * Way;
        _usesKeys = true;
        if (!_isGoing && Age > 500f)
            Start();
    }

    // ------------------------------------------------------------------ drawing
    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float x = PotX, y = PotY, shake = MathF.Abs(_speed) > 0.7f ? MathF.Sin(Age * 0.05f) * 0.5f : 0f;
        Put(b, Bits, KitchenArt.PotBack, x + shake, y);

        // what is inside, turning
        Rectangle swirl = KitchenArt.Swirl[(int)MathF.Floor(_swirl) & 7];
        Color stew = Stew;
        Put(b, Bits, swirl, Middle.X + shake, Middle.Y, stew, 0f, new Vector2(56f, 14f));
        for (int i = 0; i < _inside.Count; i++)
        {
            (Bit bit, float angle, float reach, float since) = _inside[i];
            float now = angle + _swirl * 0.42f, bob = MathF.Sin(Age * 0.005f + i * 1.7f) * 0.8f, left = 1f - 0.3f * _cooked, sink = Gone(since, 240f);
            Vector2 at = InsideAt(now, reach * (0.85f + 0.15f * MathF.Sin(i * 2.1f)));
            Chunk(b, bit.Food, bit.Which, at + new Vector2(0f, bob - 1f), (int)MathF.Floor(now / (MathF.PI / 2f)), (0.62f + 0.38f * (1f - sink)) * left, 0.94f);
            // a little of the soup in front of it
            Fill(b, at.X - 5f * left, at.Y + 2.5f + bob, 10f * left, 2f, stew * 0.82f);
        }
        for (int i = 0; i < 5; i++)
        {
            // bubbles that come up and burst
            float t = (Age / (820f + i * 90f) + i * 0.37f) % 1f;
            int round = (int)(Age / (820f + i * 90f) + i * 0.37f);
            Rectangle bubble = KitchenArt.Bubbles[t < 0.35f ? 0 : t < 0.7f ? 1 : 2];
            Vector2 at = InsideAt(round * 2.7f + i * 1.3f, 0.3f + (round * 7 + i * 3) % 6 * 0.1f);
            if (t < 0.92f)
                Put(b, Bits, bubble, at.X, at.Y - 1f, Shade(stew, 0.38f) * 0.95f, 0f, new Vector2(bubble.Width / 2f, bubble.Height / 2f));
        }

        // the spoon, leaning towards where it is
        Vector2 end = InsideAt(_spoon, _over >= 0f ? 0.8f : _reach);
        float lean = (end.X - Middle.X) / RimX * 0.42f + 0.12f;
        Tool(b, KitchenArt.Spoon, end + new Vector2(0f, 6f), new Vector2(8f, 84f), lean);
        Fill(b, end.X - 7f, end.Y + 3f, 14f, 2f, Shade(stew, 0.25f));
        Put(b, Bits, KitchenArt.PotFront, x + shake, y);
        DrawPuffs(b, art);
        if (_over >= 0f)
            return;

        // the star that goes round
        bool isWith = Math.Abs(Turned(_spoon - _star)) < 0.46f && _reach >= 0.2f;
        float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.012f);
        if (_isGoing)
        {
            for (int i = 1; i <= 6; i++)
            {
                Vector2 dot = RimAt(_star + i * 0.26f * Way);
                Fill(b, dot.X - 1f, dot.Y - 1f, 2f, 2f, Night * (0.5f * (1f - i / 7f)));
                Fill(b, dot.X - 1f, dot.Y - 2f, 2f, 2f, (isWith ? Gold : Chalk) * (0.95f * (1f - i / 7f)));
            }
        }
        Vector2 star = RimAt(_star);
        Rectangle look = WorkArt.Stars[isWith ? 3 : 2];
        float size = 1f + (isWith ? 0.12f * beat : 0f) + (_isGoing ? 0f : 0.2f * beat);
        Put(b, art, look, star.X + 1f, star.Y + 1f, Color.Black * 0.35f, 0f, new Vector2(look.Width / 2f, look.Height / 2f), size);
        Put(b, art, look, star.X, star.Y, null, 0f, new Vector2(look.Width / 2f, look.Height / 2f), size);
        if (!_isGoing)
            Ring(b, star, 10f + 2f * beat, Gold * (0.9f - 0.4f * beat));
    }
}
