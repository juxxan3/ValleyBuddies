using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>First the oven, that has to be watched; then the sugar of every color, that uncovers what was drawn.</summary>
internal sealed class BakingWork : HandWork
{
    private const float Golden = 0.68f, OutMs = 460f, EndMs = 520f, OvenX = 69f, OvenY = 3f, FloorY = 114f, TableX = 80f, TableY = 8f;

    private static readonly (float At, Color Tone)[] Tones =
    {
        (0f, new Color(255, 242, 214)), (0.40f, new Color(250, 218, 156)), (0.62f, new Color(240, 180, 92)), (0.74f, new Color(226, 152, 66)),
        (0.88f, new Color(160, 92, 46)), (1f, new Color(92, 52, 38)), (1.15f, new Color(44, 32, 34)),
    };

    private struct Grain
    {
        internal Vector2 At;
        internal float Fall, Age;
        internal Color Tint;
    }

    private readonly Texture2D _small, _large, _iced;
    private readonly List<Color> _dyes;
    private readonly List<Grain> _grains = new();
    private readonly float[] _iceAt;
    private readonly int _cells;
    private readonly float _bakeMs;
    private float _bake, _outAt = -1f, _thirdSince, _spill, _again, _smoke, _over = -1f;
    private LiveSound? _fire;
    private Vector2 _lastHand;
    private int _covered, _third;

    internal BakingWork(Bench bench) : base(bench)
    {
        _small = Dough(4);
        _large = Dough(8);
        _iced = Bake(bench.Cloth, bench.Wide * bench.Side, bench.Tall * bench.Side);
        _dyes = bench.Dyes();
        _iceAt = new float[bench.Wide * bench.Tall];
        Array.Fill(_iceAt, -1f);
        foreach (Color cell in bench.Mold)
            _cells += cell.A != 0 ? 1 : 0;
        // never the same oven twice: it has to be looked at, not counted
        _bakeMs = 4300f + Dice.Next(1300);
    }

    /// <summary>The bare dough in grays, for the oven to give it its tone.</summary>
    private Texture2D Dough(int side)
    {
        int wide = B.Wide * side, tall = B.Tall * side;
        var pixels = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                if (!In(x, y))
                    continue;
                float light = 0.86f + 0.14f * Bench.LightOf(B.Mold[y / side * B.Wide + x / side]);
                if (!In(x, y - 1))
                    light += 0.10f;
                if (!In(x, y + 1) || !In(x + 1, y))
                    light -= 0.24f;
                else if (!In(x, y + 2) || !In(x + 2, y))
                    light -= 0.12f;
                int dice = (x * 73 ^ y * 151 ^ x * y * 7) & 31;
                light += dice < 2 ? -0.14f : dice > 29 ? 0.08f : 0f;
                int gray = (int)(Math.Clamp(light, 0f, 1f) * 255f);
                pixels[y * wide + x] = new Color(gray, gray, gray);
            }
        }
        return Bake(pixels, wide, tall);

        bool In(int x, int y) => x >= 0 && y >= 0 && B.IsCloth(x / side, y / side);
    }

    internal override int Steps => 4;

    internal override string Words => _outAt < 0f ? base.Words : base.Words + ".2";

    internal override bool HidesHand => !ByKeys && Age > 400f && _over < 0f;

    private static Color ToneOf(float bake)
    {
        for (int i = 1; i < Tones.Length; i++)
        {
            if (bake <= Tones[i].At)
                return Color.Lerp(Tones[i - 1].Tone, Tones[i].Tone, (bake - Tones[i - 1].At) / (Tones[i].At - Tones[i - 1].At));
        }
        return Tones[^1].Tone;
    }

    protected override void Live(float past)
    {
        if (_outAt < 0f)
        {
            _fire ??= Hum("cracklingFire", 0.4f);
            if (Age > 450f)
                _bake += past / _bakeMs;
            _smoke -= past;
            if (_bake > 0.84f && _smoke < 0f)
            {
                _smoke = 90f;
                Breathe(new Vector2(143f + Dice.Next(-26, 27), 78f), new Vector2(Dice.Next(-8, 9), -26f), 1100f, 1f, new Color(96, 84, 92) * Math.Clamp((_bake - 0.8f) * 5f, 0f, 1f));
            }
            if (_bake >= 1.12f)
                TakeOut();
            return;
        }
        if (_over >= 0f)
        {
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }
        if (Age - _outAt < OutMs)
        {
            (_thirdSince, _lastHand) = (Age, Hand);
            return;
        }

        // the sugar falls while the shaker moves
        float moved = Vector2.Distance(Hand, _lastHand);
        _lastHand = Hand;
        if (IsPressing && ByKeys)
        {
            _again -= past;
            if (_again < 0f)
                Shake();
        }
        else if (IsPressing)
        {
            _spill += moved * 0.62f + past * 0.012f;
            while (_spill > 1f)
            {
                _spill -= 1f;
                if (_grains.Count < 80)
                    _grains.Add(new Grain { At = Hand + new Vector2(Dice.Next(-7, 8), 8f + Dice.Next(-3, 4)), Fall = 90f + Dice.Next(110), Tint = _dyes[Dice.Next(_dyes.Count)] });
            }
            if (moved > 5f && Dice.Next(5) == 0)
                Say("sandyStep", 1500 + Dice.Next(500), 0.45f);
        }
        for (int i = _grains.Count - 1; i >= 0; i--)
        {
            Grain grain = _grains[i];
            grain.Age += past;
            grain.At.Y += past * 0.075f;
            _grains[i] = grain;
            if (grain.Age < grain.Fall)
                continue;
            _grains.RemoveAt(i);
            Ice(grain.At, 1.75f);
        }
    }

    /// <summary>The sugar that lands uncovers the cells around it.</summary>
    private void Ice(Vector2 at, float reach)
    {
        float cx = (at.X - TableX) / 8f - 0.5f, cy = (at.Y - TableY) / 8f - 0.5f;
        for (int y = (int)(cy - reach); y <= cy + reach + 1f; y++)
        {
            for (int x = (int)(cx - reach); x <= cx + reach + 1f; x++)
            {
                if (B.IsCloth(x, y) && _iceAt[y * B.Wide + x] < 0f && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= reach * reach)
                    Cover(y * B.Wide + x, Dice.Next(60));
            }
        }
        while (_third < 3 && _covered >= _cells * (_third == 2 ? 0.93f : (_third + 1) / 3f))
        {
            _third++;
            Mark(Math.Max(0.3f, Near(Age - _thirdSince, 1500f, 4600f)), at);
            _thirdSince = Age;
        }
        if (_third < 3 || _over >= 0f)
            return;
        // the last corners fill by themselves
        for (int i = 0; i < _iceAt.Length; i++)
        {
            if (B.Mold[i].A != 0 && _iceAt[i] < 0f)
                Cover(i, Dice.Next(220));
        }
        _over = Age;
        Say("dwop", 1300);
        for (int i = 0; i < 5; i++)
            B.Burst(new Vector2(TableX + 20f + 22f * i, 40f + Dice.Next(60)), CloudBit.Sparkle, 4, 14f, null, 700);
    }

    private void Cover(int cell, float later)
    {
        _iceAt[cell] = Age + later;
        _covered++;
    }

    protected override void Pressed()
    {
        if (_outAt < 0f)
        {
            if (Age > 700f)
                TakeOut();
        }
        else if (ByKeys)
        {
            Shake();
        }
    }

    /// <summary>With the keys there is no hand to shake: a good pinch falls somewhere bare, again and again while the key is held.</summary>
    private void Shake()
    {
        if (_over >= 0f || Age - _outAt < OutMs)
            return;
        _again = 260f;
        int start = Dice.Next(_iceAt.Length), wanted = 5;
        for (int i = 0; i < _iceAt.Length && wanted > 0; i++)
        {
            int cell = (start + i * 7) % _iceAt.Length;
            if (B.Mold[cell].A == 0 || _iceAt[cell] >= 0f)
                continue;
            wanted--;
            Ice(new Vector2(TableX + (cell % B.Wide + 0.5f) * 8f, TableY + (cell / B.Wide + 0.5f) * 8f), 2.6f);
        }
        Say("sandyStep", 1700, 0.6f);
    }

    private void TakeOut()
    {
        _outAt = Age;
        Hush(ref _fire);
        Say("furnace", 1200, 0.5f);
        Say("openBox");
        Mark(Near(_bake - Golden, 0.055f, 0.36f), new Vector2(143f, 84f));
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float gone = _outAt < 0f ? 0f : Gone(_outAt, OutMs);
        if (gone < 1f)
            DrawOven(b, art, gone);
        if (_outAt >= 0f)
            DrawTable(b, art, gone);
        DrawPuffs(b, art);
        if (!HidesHand)
            return;
        if (_outAt < 0f)
            Put(b, art, WorkArt.Mitt, Hand.X - 12f, Hand.Y - 8f);
        else if (gone >= 1f)
            PutTurned(b, WorkArt.Shaker, Hand, new Vector2(10f, 20f), IsPressing ? MathF.Sin(Age * 0.045f) * 0.34f : 0.5f, shadow: 5f);
    }

    private void DrawOven(SpriteBatch b, Texture2D art, float gone)
    {
        float lift = -150f * gone - (1f - Gone(0f, 400f)) * 150f, x = OvenX, y = OvenY + lift, beat = 0.5f + 0.5f * MathF.Sin(Age * 0.011f) * MathF.Sin(Age * 0.0047f);
        Fill(b, x + 3f, y + 4f, 150f, 138f, Color.Black * 0.3f);
        Put(b, art, WorkArt.Oven, x, y);
        // the fire at the back
        for (int i = 0; i < 6; i++)
        {
            Rectangle flame = WorkArt.Flames[((int)(Age / 95f) + i * 3) & 3];
            Put(b, art, flame, x + 38f + i * 15f, y + 112f, Color.White * 0.92f, 0f, new Vector2(8f, 20f), (i & 1) == 0 ? 1.5f : 1.9f);
        }
        Fill(b, x + 29f, y + 62f, 92f, 54f, new Color(255, 120, 40, 0) * (0.10f + 0.08f * beat));
        Put(b, art, WorkArt.Plate, x + 30f, y + 109f);
        if (gone <= 0f)
        {
            float rise = 0.72f + 0.28f * Ease(_bake / 0.6f), breath = MathF.Sin(Age * 0.006f) * 0.012f;
            b.Draw(_small, B.Spot(143f, FloorY + lift - 2f), null, ToneOf(_bake), 0f, new Vector2(_small.Width / 2f, LowestRow() * 4f), new Vector2(1f - breath, rise + breath) * B.Px, SpriteEffects.None, 1f);
        }
        Fill(b, x + 29f, y + 80f, 92f, 36f, new Color(255, 130, 50, 0) * (0.05f + 0.05f * beat));

        // how it is going: pale, golden, burnt
        float barX = 98f, barY = 129f + lift;
        Fill(b, barX - 2f, barY - 2f, 92f, 10f, Night);
        Fill(b, barX - 1f, barY - 1f, 90f, 8f, new Color(206, 150, 84));
        for (int i = 0; i < 22; i++)
            Fill(b, barX + i * 4f, barY, 4f, 6f, ToneOf(i / 21f * 1.12f));
        float from = barX + (Golden - 0.06f) / 1.12f * 88f, to = barX + (Golden + 0.06f) / 1.12f * 88f, shine = 0.7f + 0.3f * MathF.Sin(Age * 0.009f);
        Fill(b, from - 1f, barY - 2f, to - from + 2f, 1f, Gold * shine);
        Fill(b, from - 1f, barY + 7f, to - from + 2f, 1f, Gold * shine);
        Fill(b, from - 1f, barY - 2f, 1f, 10f, Gold * shine);
        Fill(b, to, barY - 2f, 1f, 10f, Gold * shine);
        float now = barX + Math.Clamp(_bake / 1.12f, 0f, 1f) * 88f;
        Fill(b, now - 2f, barY - 6f, 5f, 5f, Night);
        Fill(b, now - 1f, barY - 5f, 3f, 3f, Chalk);
        Fill(b, now, barY - 3f, 1f, 9f, Night);
    }

    private int LowestRow() => B.Content().Bottom;

    private void DrawTable(SpriteBatch b, Texture2D art, float gone)
    {
        float size = 0.5f + 0.5f * gone, hop = MathF.Sin(gone * MathF.PI) * 16f, end = _over >= 0f ? MathF.Sin(Math.Min(1f, (Age - _over) / 420f) * MathF.PI) * 5f : 0f;
        Vector2 middle = Vector2.Lerp(new Vector2(143f, 84f), new Vector2(TableX + 64f, TableY + 64f), gone) - new Vector2(0f, hop + end);
        var half = new Vector2(_large.Width / 2f, _large.Height / 2f);
        b.Draw(_large, B.Spot(middle.X + 2f, middle.Y + 3f + hop + end), null, Color.Black * 0.3f, 0f, half, size * B.Px, SpriteEffects.None, 1f);
        b.Draw(_large, B.Spot(middle.X, middle.Y), null, ToneOf(_bake), 0f, half, size * B.Px, SpriteEffects.None, 1f);
        if (gone < 1f)
            return;
        for (int i = 0; i < _iceAt.Length; i++)
        {
            if (_iceAt[i] < 0f || Age < _iceAt[i])
                continue;
            float t = Math.Min(1f, (Age - _iceAt[i]) / 150f), swell = 1f + 0.5f * MathF.Sin(t * MathF.PI) * (1f - t);
            int x = i % B.Wide, y = i / B.Wide;
            b.Draw(_iced, B.Spot(TableX + x * 8f + 4f, TableY + y * 8f + 4f - end), new Rectangle(x * 8, y * 8, 8, 8), Color.White, 0f, new Vector2(4f, 4f), swell * B.Px, SpriteEffects.None, 1f);
        }
        foreach (Grain grain in _grains)
        {
            Fill(b, grain.At.X, grain.At.Y, 2f, 2f, Night * 0.5f);
            Fill(b, grain.At.X, grain.At.Y - 1f, 1f, 2f, grain.Tint);
            Fill(b, grain.At.X + 1f, grain.At.Y - 1f, 1f, 1f, Color.White * 0.8f);
        }
        if (_over >= 0f || IsPressing || _covered > 0)
            return;
        float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.006f);
        Ring(b, new Vector2(TableX + 64f, TableY + 70f), 24f + 4f * beat, Gold * (0.8f - 0.4f * beat));
    }

    public override void Dispose()
    {
        Hush(ref _fire);
        base.Dispose();
    }
}
