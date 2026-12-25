using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What is fried is tossed three times: at the right moment, so that it goes high and turns over, and then the pan has to be
/// under it when it comes down. It always ends in the pan, even if it has to climb back by itself.
/// </summary>
internal sealed class PanWork : KitchenWork
{
    private const int Tosses = 3;
    private const float PlateY = 77f, HomeX = 720f, AirMs = 1050f, EndMs = 480f, HopMs = 380f;

    private struct Drop
    {
        internal Vector2 At, Way;
        internal float Age;
    }

    private readonly List<Bit> _pieces = new();
    private readonly List<Drop> _fat = new();
    private float _panX = HomeX, _from = HomeX, _to = HomeX, _sizzleAt, _readyAt, _tossAt = -1f, _timing, _caught = -1f, _high = 60f, _landAt = -9999f, _hopFrom, _over = -1f, _dip;
    private int _toss, _turns = 1, _side;
    private bool _usesKeys;

    internal PanWork(Bench bench, Recipe recipe) : base(bench, recipe)
    {
        _sizzleAt = 700f;
        _readyAt = _sizzleAt + 1200f;
    }

    internal override int Stop => Hearth;

    internal override Vector2? Mouth => new Vector2(HomeX, PlateY);

    internal override int Steps => Tosses;

    internal override string Words => _tossAt >= 0f ? _usesKeys ? "kitchen.do.catch.key" : "kitchen.do.catch" : "kitchen.do.pan";

    internal override bool HidesHand => !_usesKeys && _over < 0f && _tossAt >= 0f;

    private bool IsInAir => _tossAt >= 0f;

    internal override void Take(Bit bit)
    {
        _pieces.Add(bit);
        Say("dwop", 900 + _pieces.Count * 70, 0.6f);
        Spit(new Vector2(HomeX + Dice.Next(-20, 21), PlateY), 2, 18f);
    }

    /// <summary>Little drops of fat that jump.</summary>
    private void Spit(Vector2 at, int count, float strength)
    {
        for (int i = 0; i < count; i++)
            _fat.Add(new Drop { At = at + new Vector2(Dice.Next(-26, 27), 0f), Way = new Vector2(Dice.Next(-12, 13), -strength * (0.8f + Dice.Next(10) / 8f)) });
    }

    protected override void Live(float past)
    {
        for (int i = _fat.Count - 1; i >= 0; i--)
        {
            Drop drop = _fat[i];
            drop.Age += past;
            drop.At += drop.Way * (past / 1000f);
            drop.Way.Y += past * 0.12f;
            _fat[i] = drop;
            if (drop.Age > 520f)
                _fat.RemoveAt(i);
        }
        _dip *= MathF.Exp(-past * 0.011f);
        bool isLoose = IsInAir && !_usesKeys && _over < 0f;
        float goal = isLoose ? Math.Clamp(Hand.X, 652f, 788f) : IsInAir && _usesKeys ? _to : HomeX;
        _panX += (goal - _panX) * (1f - MathF.Exp(-past * (isLoose ? 0.022f : 0.007f)));
        if (_over >= 0f)
        {
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }

        if (!IsInAir)
        {
            if (Age - _landAt > HopMs && Dice.Next(9) == 0)
                Spit(new Vector2(_panX, PlateY - 2f), 1, 16f);
            if (Dice.Next(26) == 0)
                Breathe(new Vector2(_panX + Dice.Next(-34, 35), PlateY - 8f), new Vector2(Dice.Next(-5, 6), -22f), 1000f, 0.9f, Color.White * 0.55f);
            // it does not wait for ever: at worst it jumps on its own
            if (Age > _readyAt + 1000f)
                Throw(0.1f);
            return;
        }

        float t = (Age - _tossAt) / AirMs;
        if (t < 1f)
            return;
        float away = Math.Abs(_panX - _to), how = _usesKeys ? Math.Max(0.3f, _caught) : Near(away, 9f, 46f);
        Vector2 at = new(_to, PlateY);
        (_landAt, _hopFrom, _tossAt, _dip) = (Age, _to, -1f, 5f);
        _side = (_side + _turns) & 1;
        if (away > 50f && !_usesKeys)
        {
            Say("fishSlap", 900);
            Spit(at, 4, 26f);
        }
        else
        {
            Say("dwop", 700);
            Say("steam", 1500, 0.35f);
            Spit(at, 7, 34f);
            for (int i = 0; i < 3; i++)
                Breathe(at + new Vector2(-24f + 24f * i, -6f), new Vector2((i - 1) * 14f, -26f), 900f, 1f, Color.White * 0.7f);
        }
        Mark(0.35f * _timing + 0.65f * how, at - new Vector2(0f, 8f));
        _toss++;
        if (_toss >= Tosses)
        {
            _over = Age;
            return;
        }
        _sizzleAt = Age;
        // never the same wait twice: it has to be listened to, not counted
        _readyAt = Age + 950f + Dice.Next(650);
    }

    protected override void Pressed()
    {
        if (_over >= 0f)
            return;
        if (ByKeys)
            _usesKeys = true;
        else
            _usesKeys = false;
        if (!IsInAir)
        {
            if (Age - _sizzleAt > 260f && Age > 700f)
                Throw(Near(Age - _readyAt, 90f, 620f));
            return;
        }
        if (_usesKeys && _caught < 0f && Age - _tossAt > AirMs * 0.5f)
            _caught = Near(_tossAt + AirMs - Age, 90f, 430f);
    }

    private void Throw(float timing)
    {
        _timing = timing;
        (_tossAt, _caught) = (Age, -1f);
        _from = _panX;
        // now to one side and now to the other, and farther every time
        float reach = 22f + _toss * 9f + Dice.Next(8);
        _to = HomeX + ((_toss & 1) == 0 ? 1f : -1f) * (Dice.Next(5) == 0 ? -reach : reach);
        _high = 34f + 30f * timing;
        _turns = timing >= 0.8f ? 3 : 1;
        _dip = -7f;
        Say("shwip", 900 + (int)(500 * timing));
        if (timing >= 0.95f)
            Say("whistle", 1500, 0.35f);
        Spit(new Vector2(_panX, PlateY - 3f), 4, 26f);
    }

    /// <summary>How well done it is, from 0 to 1.</summary>
    private float Done => Math.Clamp((_toss + (IsInAir || _over >= 0f ? 0f : 0.7f * Math.Clamp((Age - _sizzleAt) / Math.Max(1f, _readyAt - _sizzleAt), 0f, 1f))) / (Tosses - 0.4f), 0f, 1f);

    // ------------------------------------------------------------------ drawing
    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float x = _panX - 62f, y = PlateY - 20f + _dip, lift = IsInAir ? 4f : 0f;
        Fill(b, x + 12f, PlateY + 21f, 104f, 4f, Color.Black * (0.3f - lift * 0.03f));
        Put(b, Bits, KitchenArt.Pan, x, y - lift);
        if (IsInAir)
        {
            // where it is going to fall
            float near = (Age - _tossAt) / AirMs, wide = 14f + 22f * near;
            Fill(b, _to - wide, PlateY - lift + 3f, wide * 2f, 2f, Night * (0.2f + 0.25f * near));
            Fill(b, _to - wide * 0.7f, PlateY - lift + 1f, wide * 1.4f, 6f, Night * (0.12f + 0.15f * near));
        }

        Vector2 at;
        float turn = 0f, grow = 1f;
        if (IsInAir)
        {
            float t = Math.Clamp((Age - _tossAt) / AirMs, 0f, 1f);
            at = new Vector2(MathHelper.Lerp(_from, _to, t), PlateY - lift - 4f * _high * t * (1f - t));
            turn = t * _turns * MathF.PI;
            grow = 1f + 0.16f * MathF.Sin(t * MathF.PI);
        }
        else
        {
            // if it fell outside, it climbs back in one jump
            float back = Math.Clamp((Age - _landAt) / HopMs, 0f, 1f), away = _hopFrom - _panX;
            at = new Vector2(_landAt < 0f ? _panX : _panX + away * (1f - Ease(back)), PlateY + _dip - (_landAt < 0f ? 0f : MathF.Sin(back * MathF.PI) * Math.Min(16f, 3f + Math.Abs(away) * 0.3f)));
        }
        if (!IsServed)
            DrawFood(b, at, turn, grow);
        foreach (Drop drop in _fat)
            Fill(b, drop.At.X, drop.At.Y, 1f, 2f, new Color(255, 226, 130) * Math.Clamp((520f - drop.Age) / 180f, 0f, 1f));
        DrawPuffs(b, art);
        if (_over >= 0f)
            return;

        if (!IsInAir && Age > 700f && Age - _sizzleAt > 200f)
            Closing(b, new Vector2(_panX, PlateY - 4f), Math.Max(0f, Math.Abs(_readyAt - Age) - 60f) / 32f, 1.2f, Math.Clamp((Age - _sizzleAt - 200f) / 200f, 0f, 1f));
        else if (IsInAir && _usesKeys)
            Closing(b, new Vector2(_to, PlateY - 2f), Math.Max(0f, _tossAt + AirMs - Age - 60f) / 30f, 1.2f);
        else if (IsInAir)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.016f), top = PlateY - 30f + 3f * beat;
            bool isUnder = Math.Abs(_panX - _to) <= 9f;
            for (int i = 0; i < 6; i++)
                Fill(b, _to - 5f + i, top + i, 11f - i * 2f, 1f, i == 0 ? Night : isUnder ? Gold : Chalk);
        }
    }

    /// <summary>What is being fried: it is seen thinner as it turns, and its other side comes up.</summary>
    private void DrawFood(SpriteBatch b, Vector2 at, float turn, float grow)
    {
        float flat = MathF.Cos(turn), done = Done;
        if (Math.Abs(flat) < 0.16f)
            flat = flat < 0f ? -0.16f : 0.16f;
        float tall = Math.Abs(flat) * grow, brown = Math.Clamp(done * 1.25f + (_side == 1 ^ flat < 0f ? 0.12f : 0f), 0f, 1f);
        switch (Cook.Kind)
        {
            case 3:
                Sheet(KitchenArt.Stick, Color.White, 1f, new Vector2(52f, 2.5f), Math.Max(0.6f, tall));
                for (int i = 0; i < 5; i++)
                {
                    Bit bit = _pieces.Count == 0 ? new Bit(Cook.FoodOf(i), i, Vector2.Zero) : _pieces[i % _pieces.Count];
                    float x = (i - 2) * 16f * (flat < 0f ? -1f : 1f) * grow;
                    Vector2 middle = new(Morsel.ChunkSide / 2f, Morsel.ChunkSide / 2f);
                    b.Draw(Cook.FoodOf(i).Pieces, B.Spot(at.X + x, at.Y - 2f), Morsel.Piece(bit.Which), Color.Lerp(Color.White, new Color(214, 150, 96), brown * 0.75f), 0f, middle, new Vector2(grow * 0.92f, tall * 0.92f) * B.Px, SpriteEffects.None, 1f);
                }
                return;
            case 9:
                Sheet(KitchenArt.PattyRaw, Cook.Tint, 1f, new Vector2(23f, 11f), tall);
                Sheet(KitchenArt.PattyDone, Color.Lerp(Cook.Tint, new Color(150, 84, 54), 0.45f), brown, new Vector2(23f, 11f), tall);
                return;
            default:
                Sheet(KitchenArt.CakeRaw, Color.White, 1f, new Vector2(46f, 13f), tall);
                Sheet(KitchenArt.CakeDone, Color.White, brown, new Vector2(46f, 13f), tall);
                for (int i = 0; i < 5 && flat > 0f; i++)
                {
                    Morsel food = Cook.FoodOf(i);
                    var middle = new Vector2(Morsel.ChunkSide / 2f);
                    float x = (i - 2) * 13f, y = ((i * 3) % 5 - 2) * 2.2f;
                    b.Draw(food.Pieces, B.Spot(at.X + x * grow, at.Y - 1f + y * tall), Morsel.Piece(i), Color.White, 0f, middle, new Vector2(0.5f * grow, 0.42f * tall) * B.Px, SpriteEffects.None, 1f);
                }
                return;
        }

        void Sheet(Rectangle piece, Color tint, float strength, Vector2 origin, float height)
        {
            if (strength > 0.01f)
                b.Draw(Bits, B.Spot(at.X, at.Y), piece, tint * strength, 0f, origin, new Vector2(grow, height) * B.Px, SpriteEffects.None, 1f);
        }
    }
}
