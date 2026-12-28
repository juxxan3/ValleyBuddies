using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The shirt runs under the needle of the old machine: its pins have to come out just before they get there.</summary>
internal sealed class SewingWork : HandWork
{
    private const int Pins = 5, AreaLeft = 72, AreaRight = 216, ClothTall = 82;
    private const float NeedleX = 144f, Seam = 80f, ClothTop = 56f, Perfect = 2.8f, Far = 10f, FlyMs = 430f;

    private static readonly Vector2 CushionAt = new(77f, 24f);
    private static readonly Vector2[] Slots = { new(86f, 35f), new(101f, 34f), new(93f, 32f), new(82f, 39f), new(106f, 39f) };

    private readonly float[] _pins = new float[Pins];
    private readonly bool[] _isOut = new bool[Pins];
    private readonly List<(float Since, Vector2 From, int Look, int Slot)> _pulled = new();
    private readonly Texture2D _cloth;
    private readonly Color _thread;
    private readonly int _wide, _from;
    private float _at = -18f, _speed, _stuck, _needle, _wheel, _over = -1f;
    private LiveSound? _motor;

    internal SewingWork(Bench bench) : base(bench)
    {
        _wide = bench.Wide * bench.Side;
        // the seam runs along the second row that is seen: with a deep neck, one further down, where there is cloth to sew
        int most = 0;
        for (int skip = 0; skip < 3; skip++)
        {
            int cells = 0;
            for (int x = 0; x < bench.Wide; x++)
                cells += bench.IsCloth(x, skip + 1) ? 1 : 0;
            if (cells > most)
                (most, _from) = (cells, skip * bench.Side);
        }
        _cloth = Bake(bench.Cloth, _wide, bench.Tall * bench.Side);
        _thread = bench.Thread();
        for (int i = 0; i < Pins; i++)
            _pins[i] = 20f + 22f * i + Dice.Next(-4, 5);
    }

    internal override int Steps => Pins;

    protected override void Live(float past)
    {
        float wanted = 0f;
        if (_over >= 0f)
        {
            Hush(ref _motor);
            if (Age - _over > 520f)
                IsDone = true;
        }
        else if (_stuck > 0f)
        {
            _stuck -= past;
            Hush(ref _motor);
        }
        else if (Age > 480f)
        {
            wanted = 27f + 13f * Math.Clamp(_at / _wide, 0f, 1f);
            _motor ??= Hum("sewing_loop");
        }
        _speed += (wanted - _speed) * (1f - MathF.Exp(-past * (wanted == 0f ? 0.03f : 0.006f)));
        _at += _speed * past / 1000f;
        _needle += _speed * past * 0.0011f;
        _wheel += _speed * past * 0.00042f;

        for (int i = 0; i < Pins; i++)
        {
            if (_isOut[i] || _at - _pins[i] < Far)
                continue;
            // the needle has met the pin
            _isOut[i] = true;
            (_stuck, _speed) = (340f, 0f);
            Say("clank");
            B.Burst(new Vector2(NeedleX, Seam), CloudBit.Dot, 6, 12f, new Color(255, 200, 120), 420);
            Mark(0f, new Vector2(NeedleX, Seam));
            _pulled.Add((Age, new Vector2(NeedleX - Far, Seam), i % 3, _pulled.Count));
        }
        if (_over < 0f && _at > _wide + 6f)
        {
            _over = Age;
            Say("scissors");
        }
    }

    protected override void Pressed()
    {
        int best = -1;
        for (int i = 0; i < Pins; i++)
        {
            if (!_isOut[i] && (best < 0 || MathF.Abs(_pins[i] - _at) < MathF.Abs(_pins[best] - _at)))
                best = i;
        }
        if (best < 0 || _over >= 0f || _pins[best] - _at > 15f)
        {
            Say("dwop", 600, 0.5f);
            return;
        }
        _isOut[best] = true;
        var at = new Vector2(NeedleX + _pins[best] - _at, Seam);
        _pulled.Add((Age, at, best % 3, _pulled.Count));
        Say("shwip");
        Mark(Math.Max(0.3f, Near(_pins[best] - _at, Perfect, 16f)), at);
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float shake = _stuck > 0f ? MathF.Sin(Age * 0.09f) * _stuck / 340f : MathF.Sin(_needle * MathF.Tau) * 0.12f * Math.Min(1f, _speed / 20f);
        float slide = (1f - Gone(0f, 420f)) * -70f;
        PutDown(b, art, WorkArt.Cushion, CushionAt.X, CushionAt.Y, 3f);
        foreach ((float since, Vector2 from, int look, int slot) in _pulled)
        {
            if (Age - since < FlyMs)
                continue;
            // stuck in it: the end does not show
            Rectangle pin = WorkArt.LoosePins[look];
            PutTurned(b, new Rectangle(pin.X, pin.Y, pin.Width, 15), Slots[slot], new Vector2(4f, 14f), slot switch { 0 => -0.4f, 1 => 0.35f, 2 => 0f, 3 => -0.8f, _ => 0.75f });
        }

        // the machine, with its wheel and its spool
        Put(b, art, WorkArt.Machine, 104f + shake, 14f + slide);
        Put(b, art, WorkArt.Wheel[(int)(_wheel * 4f) & 3], 190f + shake, 23f + slide);
        Put(b, art, WorkArt.SpoolThread, 167f + shake, 14f + slide, _thread);
        Put(b, art, WorkArt.Spool, 167f + shake, 14f + slide);
        float lever = MathF.Sin(_needle * MathF.Tau) * 3f;
        Line(b, new Vector2(167f, 20f + slide), new Vector2(134f, 31f + lever + slide), _thread);

        DrawCloth(b, slide);
        for (int i = 0; i < Pins; i++)
        {
            float x = NeedleX + _pins[i] - _at;
            if (!_isOut[i] && x > AreaLeft && x < AreaRight - 4f)
                Put(b, art, WorkArt.Pins[i % 3], x - 4f, Seam - 12f);
        }

        // the foot, the needle and the head over them
        float dive = MathF.Cos(_needle * MathF.Tau) * 4f;
        Put(b, art, WorkArt.Foot, NeedleX - 11f + shake, Seam - 13f + slide);
        Put(b, art, WorkArt.Needle, NeedleX - 3f + shake, Seam - 26f + dive + slide);
        Line(b, new Vector2(134f, 31f + lever + slide), new Vector2(NeedleX - 1f, Seam - 22f + slide), _thread * 0.9f);
        var head = new Rectangle(WorkArt.Machine.X + 24, WorkArt.Machine.Y, 32, 47);
        Put(b, art, head, 128f + shake, 14f + slide);

        // which one is next, and how far
        float least = float.MaxValue;
        for (int i = 0; i < Pins; i++)
        {
            if (!_isOut[i])
                least = Math.Min(least, MathF.Abs(_pins[i] - _at));
        }
        if (least < 26f && _over < 0f)
            Closing(b, new Vector2(NeedleX, Seam), least, Perfect);

        foreach ((float since, Vector2 from, int look, int slot) in _pulled)
        {
            float t = (Age - since) / FlyMs;
            if (t >= 1f)
                continue;
            Vector2 at = Vector2.Lerp(from, Slots[slot], t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 26f);
            PutTurned(b, WorkArt.LoosePins[look], at, new Vector2(4f, 11f), -t * MathF.Tau * 1.5f, shadow: 4f);
        }
    }

    /// <summary>The cloth, that waves a little before the needle and lies flat behind it, with its seam.</summary>
    private void DrawCloth(SpriteBatch b, float slide)
    {
        float left = NeedleX - _at;
        int whole = (int)MathF.Floor(left);
        float part = left - whole, lift = slide * -0.4f;
        for (int layer = 0; layer < 2; layer++)
        {
            for (int x = 0; x < _wide; x += 8)
            {
                int from = Math.Max(whole + x, AreaLeft), to = Math.Min(whole + x + 8, AreaRight);
                if (to <= from)
                    continue;
                var source = new Rectangle(from - whole, _from, to - from, Math.Min(ClothTall, _cloth.Height - _from));
                float wave = Wave(x, from);
                if (layer == 0)
                    b.Draw(_cloth, B.Spot(from + part + 1.5f, ClothTop + wave + 3f + lift), source, Color.Black * 0.32f, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
                else
                    b.Draw(_cloth, B.Spot(from + part, ClothTop + wave + lift), source, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            }
        }
        // the seam
        for (float s = 2f; s < Math.Min(_at - 1f, _wide - 4f); s += 5f)
        {
            float x = left + s;
            if (x < AreaLeft)
                continue;
            Fill(b, x + 0.5f, Seam + 1f, 3f, 1f, Color.Black * 0.35f);
            Fill(b, x, Seam, 3f, 1f, _thread);
        }
        // where it comes from and where it goes
        foreach (int edge in new[] { AreaLeft - 2, AreaRight - 2 })
        {
            Fill(b, edge, ClothTop - 3f, 4f, 87f, new Color(70, 42, 24));
            Fill(b, edge + 1f, ClothTop - 3f, 1f, 87f, new Color(236, 190, 104));
            Fill(b, edge + 3f, ClothTop - 3f, 1f, 87f, new Color(120, 78, 34));
        }

        float Wave(int x, int from) => MathF.Sin(x * 0.34f + Age * 0.004f) * (from > NeedleX + 6f ? 0.9f : 0.2f);
    }

    public override void Dispose()
    {
        Hush(ref _motor);
        base.Dispose();
    }
}
