using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// First the dough, that is rolled out until it is as thin as it has to be; then the oven, where the fire goes down by itself
/// and has to be kept alive with the bellows, without letting it get out of hand, while the dish turns golden.
/// </summary>
internal sealed class OvenWork : KitchenWork
{
    private const float RollNeeded = 310f, FillMs = 900f, PuffMs = 420f, CarryMs = 900f, BakeMs = 7200f, OutMs = 620f, PumpMs = 170f, Golden = 0.67f, Band = 0.115f;

    private static readonly Vector2 Board = new(440f, 124f), Floor = new(720f, 164f), DialAt = new(720f, 62f), Nozzle = new(772f, 142f);

    private enum Phase { Rolling, Filling, Puffing, Carrying, Baking, Out }

    private readonly List<Bit> _heap;
    private Phase _phase = Phase.Rolling;
    private float _phaseAt, _rolled, _firstAt = -1f, _pinY = 88f, _pinX = Board.X, _passAt = -9999f, _dust, _thud;
    private float _heat = 0.34f, _bake, _sum, _time, _pumpAt = -9999f, _smoke, _scorch;
    private LiveSound? _fire;
    private Vector2 _lastHand;
    private bool _usesKeys;
    private int _half;

    internal OvenWork(Bench bench, Recipe recipe, List<Bit> heap) : base(bench, recipe)
    {
        _heap = heap;
        _lastHand = new Vector2(float.NaN);
    }

    internal override int Stop => _phase < Phase.Carrying ? Marble : Hearth;

    internal override int Steps => 3;

    internal override string Words => _phase switch
    {
        Phase.Rolling => _usesKeys ? "kitchen.do.roll.key" : "kitchen.do.roll",
        Phase.Baking => _heat > Golden + Band ? "kitchen.do.fire.high" : "kitchen.do.fire",
        Phase.Out => "kitchen.do.out",
        _ => "kitchen.do.wait",
    };

    internal override bool HidesHand => _phase == Phase.Rolling && !_usesKeys && Hand is { X: > 330f and < 560f, Y: > 70f and < 172f };

    private float Since => Age - _phaseAt;

    private void Enter(Phase phase) => (_phase, _phaseAt) = (phase, Age);

    protected override void Live(float past)
    {
        switch (_phase)
        {
            case Phase.Rolling:
                Roll(past);
                break;
            case Phase.Filling when Since >= FillMs:
                Enter(Phase.Puffing);
                Say("dustMeep");
                Say("shwip", 700);
                for (int i = 0; i < 16; i++)
                {
                    float way = i * MathF.Tau / 16f;
                    Breathe(Board + new Vector2(MathF.Cos(way) * 26f, MathF.Sin(way) * 12f - 14f), new Vector2(MathF.Cos(way) * 46f, MathF.Sin(way) * 22f - 10f), 760f, 1.7f, new Color(255, 250, 238));
                }
                break;
            case Phase.Puffing when Since >= PuffMs:
                Enter(Phase.Carrying);
                Say("woodyStep", 900);
                break;
            case Phase.Carrying when Since >= CarryMs:
                Enter(Phase.Baking);
                Say("furnace", 1200, 0.5f);
                break;
            case Phase.Baking:
                Heat(past);
                break;
            case Phase.Out when Since >= OutMs:
                IsDone = true;
                break;
        }
    }

    private void Roll(float past)
    {
        if (!float.IsNaN(_lastHand.X) && Vector2.DistanceSquared(_lastHand, Hand) > 6f)
            _usesKeys = false;
        Vector2 moved = float.IsNaN(_lastHand.X) ? Vector2.Zero : Hand - _lastHand;
        _lastHand = Hand;
        float before = _pinY;
        if (_usesKeys)
        {
            // one pass there and back for each press
            float t = Math.Clamp((Age - _passAt) / 300f, 0f, 1f);
            _pinY = Board.Y - 6f - 22f * MathF.Sin(t * MathF.Tau);
            _pinX += (Board.X - _pinX) * (1f - MathF.Exp(-past * 0.01f));
            if (t < 1f)
                Flatten(past * 0.24f);
        }
        else
        {
            _pinY = Math.Clamp(Hand.Y, 88f, 150f);
            _pinX += (Board.X + Math.Clamp((Hand.X - Board.X) * 0.35f, -26f, 26f) - _pinX) * (1f - MathF.Exp(-past * 0.03f));
            if (IsPressing && Hand is { X: > 318f and < 562f, Y: > 78f and < 172f })
                Flatten(Math.Min(26f, Math.Abs(moved.Y) + 0.35f * Math.Abs(moved.X)));
        }
        _thud += Math.Abs(_pinY - before) * (IsPressing || _usesKeys ? 1f : 0f);
        if (_thud > 34f)
        {
            _thud = 0f;
            Say("thudStep", 1300 + (int)(_rolled * 1.6f), 0.4f);
        }
        if (_rolled < RollNeeded)
            return;
        Mark(Math.Max(0.35f, Near(Age - _firstAt, 2600f, 7200f)), Board - new Vector2(0f, 14f));
        B.Burst(Board, CloudBit.Sparkle, 8, 32f, null, 620);
        Enter(Phase.Filling);
    }

    private void Flatten(float amount)
    {
        if (amount <= 0.01f)
            return;
        if (_firstAt < 0f)
            _firstAt = Age;
        _rolled += amount;
        _dust += amount;
        if (_dust < 15f)
            return;
        _dust = 0f;
        float side = Dice.Next(2) == 0 ? -1f : 1f;
        Breathe(new Vector2(_pinX + side * (30f + Dice.Next(34)), _pinY + 6f), new Vector2(side * 14f, -9f), 620f, 0.9f, new Color(255, 250, 238) * 0.85f);
    }

    /// <summary>The fire: it goes down on its own, the faster the higher it is.</summary>
    private void Heat(float past)
    {
        _heat = Math.Max(0.06f, _heat - past * 0.00013f * (0.75f + _heat));
        _fire ??= Hum("cracklingFire", 0.2f);
        if (_fire != null)
            _fire.Volume = 0.2f + 0.35f * Math.Min(1f, _heat);
        if (Since < 500f)
            return;
        bool isTooMuch = _heat > 0.94f;
        _scorch = Math.Clamp(_scorch + past * (isTooMuch ? 0.00034f : -0.00004f), 0f, 0.5f);
        _smoke -= past;
        if (_smoke < 0f)
        {
            _smoke = isTooMuch ? 110f : 480f;
            Breathe(new Vector2(Floor.X + Dice.Next(-26, 27), 112f), new Vector2(Dice.Next(-8, 9), -26f), 1100f, isTooMuch ? 1.3f : 0.9f, isTooMuch ? new Color(92, 80, 92) * 0.8f : new Color(255, 240, 214) * 0.5f);
        }
        _bake += past / BakeMs;
        _sum += Near(_heat - Golden, Band, 0.42f) * past;
        _time += past;
        if (_bake < (_half + 1) * 0.5f)
            return;
        Mark(_sum / Math.Max(1f, _time) * 1.06f, Floor - new Vector2(0f, 30f));
        (_sum, _time) = (0f, 0f);
        if (++_half < 2)
            return;
        Enter(Phase.Out);
        Hush(ref _fire);
        Say("openBox");
        Say("shwip", 1200);
        for (int i = 0; i < 5; i++)
            Breathe(Floor + new Vector2(-24f + i * 12f, -38f), new Vector2((i - 2) * 6f, -30f), 1100f, 1.2f, Color.White * 0.7f);
    }

    protected override void Pressed()
    {
        if (_phase == Phase.Rolling)
        {
            if (!ByKeys)
                return;
            if (_usesKeys && Age - _passAt < 240f)
                return;
            _usesKeys = true;
            _passAt = Age;
            return;
        }
        if (_phase != Phase.Baking || Age - _pumpAt < 90f)
            return;
        _pumpAt = Age;
        _heat = Math.Min(1.12f, _heat + 0.15f);
        Say("breathout", 1300, 0.7f);
        Say("fireball", 1500, 0.22f);
        for (int i = 0; i < 3; i++)
            Breathe(Nozzle + new Vector2(-2f, -2f + i * 2f), new Vector2(-70f - i * 12f, (i - 1) * 8f), 300f, 0.7f, Color.White * 0.8f);
    }

    // ------------------------------------------------------------------ drawing
    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        if (_phase < Phase.Carrying)
            DrawDough(b);
        else
            DrawOven(b, art);
        DrawPuffs(b, art);
    }

    private void DrawDough(SpriteBatch b)
    {
        float come = Gone(0f, 380f), high = (1f - come) * 100f;
        int stage = _phase == Phase.Rolling ? Math.Min(4, (int)(_rolled / RollNeeded * 5f)) : 4;
        // flour all over the marble
        for (int i = 0; i < 26; i++)
        {
            float way = i * 2.4f, far = 20f + i * 37 % 46;
            Fill(b, Board.X + MathF.Cos(way) * far * 1.5f, Board.Y + 4f + MathF.Sin(way) * far * 0.52f, 1f + (i & 1), 1f, new Color(255, 252, 244) * 0.75f);
        }
        if (_phase == Phase.Puffing)
        {
            // where there was dough and pieces there is a dish, still raw
            float pop = Math.Clamp(Since / 260f, 0f, 1f), size = 0.7f + 0.3f * pop + 0.16f * MathF.Sin(pop * MathF.PI);
            Cook.Dish.Draw(b, B.Spot(Board.X, Board.Y + 18f), size * B.Px, Color.White, Cook.Dish.Raw);
            return;
        }
        Rectangle dough = KitchenArt.Dough[stage];
        float squash = _phase == Phase.Rolling && IsPressing ? 0.02f * MathF.Sin(Age * 0.03f) : 0f;
        b.Draw(Bits, B.Spot(Board.X + 2f, Board.Y + 3f), dough, Color.Black * (0.26f * come), 0f, new Vector2(58.5f, 26f), B.Px, SpriteEffects.None, 1f);
        b.Draw(Bits, B.Spot(Board.X, Board.Y - high), dough, Color.White, 0f, new Vector2(58.5f, 26f), new Vector2(1f + squash, 1f - squash) * B.Px, SpriteEffects.None, 1f);
        for (int i = 0; i < _heap.Count; i++)
        {
            Bit bit = _heap[i];
            float t = _phase == Phase.Filling ? Ease((Since - i * 42f) / 400f) : 0f;
            Vector2 to = Board + new Vector2(MathF.Cos(i * 2.4f) * 24f, MathF.Sin(i * 2.4f) * 10f - 3f), at = Vector2.Lerp(bit.At, to, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 34f);
            Chunk(b, bit.Food, bit.Which, at, i + (int)(t * 4f), 1f - 0.25f * t, 1f, 1.5f + 5f * MathF.Sin(t * MathF.PI));
        }
        if (_phase != Phase.Rolling)
            return;
        float lift = IsPressing || _usesKeys && Age - _passAt < 300f ? 0f : 5f;
        Rectangle pin = KitchenArt.RollingPin;
        b.Draw(Bits, B.Spot(_pinX + 2f, _pinY + 4f + lift), pin, Color.Black * 0.28f, 0f, new Vector2(86f, 12f), B.Px, SpriteEffects.None, 1f);
        b.Draw(Bits, B.Spot(_pinX, _pinY - lift), pin, Color.White, 0f, new Vector2(86f, 12f), B.Px, SpriteEffects.None, 1f);
        // the light on it runs up and down: it is turning
        float glint = MathF.Floor((_pinY * 0.7f % 9f + 9f) % 9f);
        Fill(b, _pinX - 56f, _pinY - lift - 6f + glint, 112f, 1f, Color.White * 0.28f);
        if (_firstAt < 0f && Age > 700f)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.006f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 5; i++)
                    Fill(b, Board.X - 4f + i, Board.Y + side * (34f + 3f * beat) + (side < 0 ? 4 - i : i), 9f - i * 2f, 1f, i == 0 ? Night : Gold);
            }
        }
        // how thin it is already
        float full = Math.Clamp(_rolled / RollNeeded, 0f, 1f);
        Fill(b, Board.X - 41f, 164f, 82f, 5f, Night);
        Fill(b, Board.X - 40f, 165f, 80f, 3f, new Color(120, 84, 70));
        Fill(b, Board.X - 40f, 165f, 80f * full, 3f, Gold);
        Fill(b, Board.X - 40f, 165f, 80f * full, 1f, new Color(255, 242, 190));
    }

    private void DrawOven(SpriteBatch b, Texture2D art)
    {
        float carried = _phase == Phase.Carrying ? Math.Clamp(Since / CarryMs, 0f, 1f) : 1f, heat = Math.Clamp(_heat, 0f, 1f), beat = 0.5f + 0.5f * MathF.Sin(Age * 0.011f) * MathF.Sin(Age * 0.0047f);
        float blow = 1f - Math.Clamp((Age - _pumpAt) / 420f, 0f, 1f);
        // the fire at the back of the oven
        for (int i = 0; i < 7; i++)
        {
            Rectangle flame = WorkArt.Flames[((int)(Age / (95f - 30f * heat)) + i * 3) & 3];
            float size = (0.75f + 1.05f * heat + 0.5f * blow) * ((i & 1) == 0 ? 1f : 0.8f) * (1f - 0.09f * Math.Abs(i - 3));
            Put(b, art, flame, Floor.X - 36f + i * 12f, Floor.Y - 4f, Color.White * 0.95f, 0f, new Vector2(8f, 20f), Math.Min(size, 2.1f));
        }
        Fill(b, Floor.X - 44f, Floor.Y - 46f, 88f, 46f, new Color(255, 120, 40, 0) * (0.07f + 0.12f * heat + 0.12f * blow + 0.03f * beat));

        float dark = 1f - _scorch * 0.7f;
        var tint = new Color(dark, dark, dark);
        if (_phase == Phase.Carrying)
        {
            // it goes on the peel, along with whoever is looking
            float t = Ease(carried);
            Vector2 foot = Vector2.Lerp(new Vector2(Board.X, Board.Y + 18f), Floor + new Vector2(0f, 8f * (1f - Ease((carried - 0.8f) / 0.2f))), t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 16f);
            Put(b, Bits, KitchenArt.Peel, foot.X - 49.5f, foot.Y - 12f);
            Cook.Dish.Draw(b, B.Spot(foot.X, foot.Y), B.Px, Color.White, Cook.Dish.Raw);
            return;
        }
        if (_phase == Phase.Baking)
        {
            float leave = Ease(Since / 420f);
            if (leave < 1f)
                Put(b, Bits, KitchenArt.Peel, Floor.X - 49.5f, Floor.Y - 12f + leave * 90f);
            float swell = MathF.Sin(Age * 0.006f) * 0.01f + 0.05f * Ease(_bake);
            Vector2 at = B.Spot(Floor.X, Floor.Y);
            var size = new Vector2(1f - swell * 0.3f, 0.95f + swell) * B.Px;
            b.Draw(Cook.Dish.Raw, at, null, tint, 0f, DishPicture.Foot, size, SpriteEffects.None, 1f);
            b.Draw(Cook.Dish.Texture, at, null, tint * Ease(_bake * 1.1f), 0f, DishPicture.Foot, size, SpriteEffects.None, 1f);
            Fill(b, Floor.X - 44f, Floor.Y - 40f, 88f, 40f, new Color(255, 130, 50, 0) * (0.04f + 0.08f * heat + 0.10f * blow));
        }
        else if (!IsServed)
        {
            float t = Ease(Math.Min(1f, Since / OutMs)), hop = MathF.Sin(t * MathF.PI) * 20f;
            Vector2 foot = Vector2.Lerp(Floor, new Vector2(Floor.X, 158f), t) - new Vector2(0f, hop);
            Cook.Dish.Draw(b, B.Spot(foot.X, foot.Y), (1f + 0.25f * t) * B.Px, tint);
        }
        DrawBellows(b);
        DrawDial(b);
    }

    private void DrawBellows(SpriteBatch b)
    {
        float come = _phase == Phase.Baking ? Gone(_phaseAt, 420f) : 1f - Ease(Since / 300f), push = Age - _pumpAt < PumpMs ? 1f : 0f;
        float x = Nozzle.X + (1f - come) * 110f - push * 2f, y = Nozzle.Y - 24f;
        Rectangle look = KitchenArt.Bellows[push > 0f ? 1 : 0];
        Put(b, Bits, look, x + 2f, y + 3f, Color.Black * (0.3f * come));
        Put(b, Bits, look, x, y);
        if (_phase == Phase.Baking && _heat < Golden - Band && Since > 700f)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.012f);
            Ring(b, new Vector2(x + 46f, y + 24f), 28f + 3f * beat, Gold * (0.95f - 0.45f * beat));
        }
    }

    /// <summary>The needle of the heat, and the golden stretch where it has to stay.</summary>
    private void DrawDial(SpriteBatch b)
    {
        float come = _phase == Phase.Baking ? Gone(_phaseAt, 420f) : 1f - Ease(Since / 300f), lift = (1f - come) * -80f;
        Rectangle dial = KitchenArt.Dial;
        Put(b, Bits, dial, DialAt.X - 19f, DialAt.Y - 17f + lift, Color.Black * 0.3f);
        Put(b, Bits, dial, DialAt.X - 20f, DialAt.Y - 20f + lift);
        bool isOn = Math.Abs(_heat - Golden) <= Band;
        float shine = isOn ? 0.75f + 0.25f * MathF.Sin(Age * 0.015f) : 0.85f;
        for (float v = Golden - Band; v <= Golden + Band; v += 0.018f)
        {
            float way = MathHelper.ToRadians(150f + 240f * v);
            Fill(b, DialAt.X + 0.5f + MathF.Cos(way) * 11.5f - 1f, DialAt.Y + 0.5f + MathF.Sin(way) * 11.5f - 1f + lift, 2f, 2f, (isOn ? Gold : new Color(236, 170, 60)) * shine);
        }
        float shake = _heat > 0.94f ? MathF.Sin(Age * 0.09f) * 0.02f : 0f;
        Tool(b, KitchenArt.DialHand, DialAt + new Vector2(0.5f, 0.5f + lift), new Vector2(2.5f, 14.5f), MathHelper.ToRadians(240f + 240f * Math.Clamp(_heat + shake, 0f, 1.08f)));
        // how much is left
        float full = Math.Clamp(_bake, 0f, 1f);
        Fill(b, DialAt.X - 26f, DialAt.Y + 21f + lift, 53f, 5f, Night);
        Fill(b, DialAt.X - 25f, DialAt.Y + 22f + lift, 51f, 3f, new Color(120, 72, 60));
        Fill(b, DialAt.X - 25f, DialAt.Y + 22f + lift, 51f * full, 3f, Color.Lerp(new Color(255, 236, 190), new Color(232, 148, 60), full));
    }

    public override void Dispose()
    {
        Hush(ref _fire);
        base.Dispose();
    }
}
