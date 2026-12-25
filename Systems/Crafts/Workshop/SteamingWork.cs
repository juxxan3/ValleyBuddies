using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The felt takes the shape of the block with the steam of the kettle: not too little, and not too much.</summary>
internal sealed class SteamingWork : HandWork
{
    private const float Half = 0.135f, NeededMs = 3300f, FromDeg = 150f, SweepDeg = 240f, EndMs = 620f;
    private static readonly Vector2 Dial = new(196.5f, 113.5f), Spout = new(120f, 88f), HatAt = new(144f, 100f);

    private readonly Rectangle _hat;
    private readonly float _phase;
    private float _steam, _rate, _form, _pulse, _spell, _spellIn, _puff, _hiss, _whistle, _wobble, _over = -1f;
    private int _quarter;

    internal SteamingWork(Bench bench) : base(bench)
    {
        _hat = bench.Content();
        _phase = (float)Dice.NextDouble() * MathF.Tau;
    }

    internal override int Steps => 4;

    private float Zone => 0.56f + 0.19f * MathF.Sin(Age * 0.00115f + _phase) + 0.07f * MathF.Sin(Age * 0.0029f);

    private bool IsRight => MathF.Abs(_steam - Zone) <= Half;

    protected override void Live(float past)
    {
        bool isOn = _over < 0f && (IsPressing || _pulse > 0f);
        _pulse -= past;
        _rate += ((isOn ? 0.86f : -0.62f) - _rate) * (1f - MathF.Exp(-past * 0.009f));
        _steam = Math.Clamp(_steam + _rate * past / 1000f, 0f, 1f);
        if (_steam <= 0f || _steam >= 1f)
            _rate *= 0.4f;
        _wobble *= MathF.Exp(-past * 0.006f);

        _puff += past * _steam;
        while (_puff > 46f)
        {
            _puff -= 46f;
            Breathe(Spout + new Vector2(Dice.Next(-1, 2), Dice.Next(-1, 2)), new Vector2(16f + Dice.Next(18), -9f - Dice.Next(12)) * (0.6f + _steam), 700f + Dice.Next(500), 0.7f + 0.5f * _steam);
            if (_steam > 0.35f && Dice.Next(3) == 0)
                Breathe(HatAt + new Vector2(Dice.Next(-40, 41), -4f), new Vector2(Dice.Next(-6, 7), -14f - Dice.Next(8)), 900f, 0.8f);
        }
        _hiss -= past;
        if (isOn && _hiss <= 0f)
        {
            _hiss = 820f;
            Say("steam", null, 0.35f + 0.4f * _steam);
        }
        if (_steam > 0.96f && _whistle <= 0f)
        {
            _whistle = 900f;
            Say("whistle", null, 0.35f);
        }
        _whistle -= past;

        if (_over >= 0f)
        {
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }
        if (Age < 420f)
            return;
        _spell += past;
        if (IsRight)
            _spellIn += past;
        _form += past / (IsRight ? NeededMs : NeededMs * 3.4f);
        if (_form < (_quarter + 1) / 4f)
            return;
        float share = _spell <= 0f ? 0f : _spellIn / _spell;
        (_spell, _spellIn, _wobble) = (0f, 0f, 1f);
        _quarter++;
        Say("dustMeep", 1000 + _quarter * 120, 0.6f);
        Mark(Math.Clamp(share * 1.25f - 0.08f, 0f, 1f), HatAt - new Vector2(0f, 34f));
        if (_quarter < 4)
            return;
        _over = Age;
        Say("dwop", 1200);
    }

    protected override void Pressed() => _pulse = 90f;          // the shortest breath

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float slide = (1f - Gone(0f, 380f)) * 70f;

        // the fire and the kettle on it
        float fire = 0.35f + 0.75f * _steam;
        for (int i = 0; i < 3; i++)
        {
            Rectangle flame = WorkArt.Flames[((int)(Age / 90f) + i * 2) & 3];
            Put(b, art, flame, 85f + i * 11f, 137f + slide, turn: 0f, origin: new Vector2(8f, 20f), size: fire * (i == 1 ? 0.95f : 0.8f));
        }
        PutDown(b, art, WorkArt.Burner, 73f, 122f + slide);
        float boil = _steam > 0.55f ? MathF.Sin(Age * 0.05f) * (_steam - 0.5f) : 0f, jump = _steam > 0.8f ? MathF.Abs(MathF.Sin(Age * 0.021f)) * (_steam - 0.75f) * 22f : 0f;
        PutDown(b, art, WorkArt.Kettle, 72f + boil, 82f + slide);
        Put(b, art, WorkArt.Lid, 84f + boil, 91f - jump + slide);

        // the block and the hat, that rises as it takes its shape
        PutDown(b, art, WorkArt.Block, 114f, 73f + slide, 3f);
        float form = Ease(Math.Clamp(_form, 0f, 1f)), shake = MathF.Sin(Age * 0.022f) * (0.02f + 0.05f * _wobble) * (_over < 0f ? 1f : 0.3f);
        float tall = MathHelper.Lerp(0.40f, 1f, form) + shake, wide = MathHelper.Lerp(1.14f, 1f, form) - shake * 0.6f;
        var source = new Rectangle(B.View.X + _hat.X, B.View.Y + _hat.Y, _hat.Width, _hat.Height);
        float size = Math.Min(5f, 104f / _hat.Width);
        var origin = new Vector2(_hat.Width / 2f, _hat.Height);
        Color felt = Color.Lerp(new Color(206, 192, 196), Color.White, form);
        float hop = _over >= 0f ? MathF.Sin(Math.Min(1f, (Age - _over) / 420f) * MathF.PI) * 9f : 0f;
        var scale = new Vector2(wide, tall) * (size * B.Px);
        b.Draw(B.Piece, B.Spot(HatAt.X + 2f, HatAt.Y + 3f + slide), source, Color.Black * 0.32f, 0f, origin, scale, SpriteEffects.None, 1f);
        b.Draw(B.Piece, B.Spot(HatAt.X, HatAt.Y - hop + slide), source, felt, 0f, origin, scale, SpriteEffects.None, 1f);
        DrawPuffs(b, art);
        DrawDial(b, art, slide);
    }

    private void DrawDial(SpriteBatch b, Texture2D art, float slide)
    {
        var middle = new Vector2(Dial.X, Dial.Y + slide);
        PutDown(b, art, WorkArt.Gauge, middle.X - 20.5f, middle.Y - 20.5f, 3f);
        // the green part, that moves
        for (int i = -7; i <= 7; i++)
        {
            Vector2 way = Way(Zone + Half * i / 7f);
            for (int r = 10; r <= 13; r++)
                Fill(b, MathF.Round(middle.X + way.X * r) - 0.5f, MathF.Round(middle.Y + way.Y * r) - 0.5f, 1.5f, 1.5f, r is 10 or 13 ? new Color(58, 134, 74) : new Color(112, 196, 98));
        }
        Vector2 to = Way(_steam + MathF.Sin(Age * 0.04f) * 0.006f);
        Line(b, middle + new Vector2(0.5f, 1.5f), middle + to * 12f + new Vector2(0.5f, 1.5f), Color.Black * 0.25f, 2);
        Line(b, middle - to * 3f, middle + to * 12f, new Color(190, 40, 44), 2);
        Fill(b, middle.X - 2f, middle.Y - 2f, 4f, 4f, new Color(74, 42, 26));
        Fill(b, middle.X - 1f, middle.Y - 1f, 2f, 2f, Gold);
        if (IsRight && _over < 0f)
            Ring(b, middle, 21f + MathF.Sin(Age * 0.012f), Gold * 0.9f);

        static Vector2 Way(float at)
        {
            (float sin, float cos) = MathF.SinCos(MathHelper.ToRadians(FromDeg + SweepDeg * Math.Clamp(at, 0f, 1f)));
            return new Vector2(cos, sin);
        }
    }
}
