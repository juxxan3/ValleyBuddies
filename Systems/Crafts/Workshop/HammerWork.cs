using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The boot lies upside down on the iron foot, and its sole is nailed to the beat of the hammer.</summary>
internal sealed class HammerWork : HandWork
{
    private const int MostTacks = 6;
    private const float FirstMs = 1150f, SwingMs = 75f, BackMs = 330f, LateMs = 330f, Raised = 0.48f;

    private readonly float[] _times = new float[MostTacks];
    private readonly Vector2[] _spots = new Vector2[MostTacks];
    private readonly int[] _state = new int[MostTacks];    // 0 waiting, 1 in, 2 bent
    private readonly Rectangle _boot;
    private readonly Texture2D _picture;
    private readonly int _size, _tacks;
    private readonly float _ground;
    private int _next, _hit = -1;
    private float _swungAt = -9999f, _shake, _over = -1f;
    private float _hitHow;
    private bool _isLanding;
    private Vector2 _hammer;

    internal HammerWork(Bench bench) : base(bench)
    {
        _boot = bench.Content();
        _size = Math.Clamp(Math.Min(108 / _boot.Width, 60 / _boot.Height), 2, 6);
        _picture = Enlarge(_boot, _size, isUpsideDown: true);
        // a tall boot stands lower, and a narrow sole takes fewer tacks
        _ground = 102f + Math.Max(0, _boot.Height * _size - 54);
        _tacks = Math.Clamp((int)(_boot.Width * _size / 10.5f), 4, MostTacks);
        float at = FirstMs, left = 144f - _boot.Width * _size / 2f;
        for (int i = 0; i < _tacks; i++)
        {
            _times[i] = at;
            at += 700f - 24f * i;
            // the sole is the lowest cell of each column, and the boot is upside down
            int column = _boot.X + Math.Clamp((int)((i + 0.5f) / _tacks * _boot.Width), 0, _boot.Width - 1), row = _boot.Bottom - 1;
            while (row > _boot.Y && !bench.IsCloth(column, row))
                row--;
            _spots[i] = new Vector2(left + (column - _boot.X + 0.5f) * _size, _ground - (row - _boot.Y + 1) * _size);
        }
        _hammer = _spots[0];
    }

    internal override int Steps => _tacks;

    internal override bool HidesHand => !ByKeys && _over < 0f;

    protected override void Live(float past)
    {
        _shake *= MathF.Exp(-past * 0.014f);
        Vector2 goal = _spots[Math.Min(_next, _tacks - 1)];
        if (Age - _swungAt > SwingMs + 70f)
            _hammer += (goal - _hammer) * (1f - MathF.Exp(-past * 0.016f));
        if (_isLanding && Age - _swungAt >= SwingMs)
        {
            _isLanding = false;
            Land();
        }
        if (_next < _tacks && Age > _times[_next] + LateMs)
        {
            // too late: it went in crooked by itself
            _state[_next] = 2;
            Say("clank", 900, 0.6f);
            Mark(0f, _spots[_next]);
            _next++;
        }
        if (_next < _tacks || _isLanding)
            return;
        if (_over < 0f)
            _over = Age;
        else if (Age - _over > 620f)
            IsDone = true;
    }

    protected override void Pressed()
    {
        if (_over >= 0f || _isLanding)
            return;
        (_swungAt, _isLanding, _hit) = (Age, true, -1);
        if (_next >= _tacks || _times[_next] - Age > 400f)
            return;                                        // only air: nobody counts it
        _hit = _next;
        _hitHow = Age < _times[_next] ? Near(_times[_next] - Age, 85f, 400f) : Near(Age - _times[_next], 85f, 420f);
        _next++;
        _hammer = _spots[_hit];
    }

    private void Land()
    {
        if (_hit < 0)
        {
            Say("woodyHit", 700, 0.4f);
            return;
        }
        _state[_hit] = _hitHow < 0.18f ? 2 : 1;
        _shake = 1f;
        Say("hammer", 1000 + Dice.Next(200));
        B.Burst(_spots[_hit] - new Vector2(0f, 2f), CloudBit.Dot, 5, 9f, new Color(255, 206, 120), 320);
        Mark(_hitHow, _spots[_hit] - new Vector2(0f, 6f));
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float slide = (1f - Gone(0f, 380f)) * 70f, dip = _shake * 2f;
        // the foot of the stump stays under the edge of the table
        float top = _ground - 8f + slide;
        var anvil = new Rectangle(WorkArt.Anvil.X, WorkArt.Anvil.Y, WorkArt.Anvil.Width, Math.Clamp((int)(139f - top), 1, WorkArt.Anvil.Height));
        PutDown(b, art, anvil, 106f, top, 3f);

        // the boot, upside down
        float hop = _over >= 0f ? MathF.Sin(Math.Min(1f, (Age - _over) / 460f) * MathF.PI) * 12f : 0f;
        var scale = new Vector2(1f + 0.03f * _shake, 1f - 0.06f * _shake) * B.Px;
        var origin = new Vector2(_picture.Width / 2f, _picture.Height - 1f);
        b.Draw(_picture, B.Spot(146f, _ground + 2f + slide), null, Color.Black * 0.32f, 0f, origin, scale, SpriteEffects.None, 1f);
        b.Draw(_picture, B.Spot(144f, _ground - hop + slide), null, Color.White, 0f, origin, scale, SpriteEffects.None, 1f);

        for (int i = 0; i < _tacks; i++)
        {
            Vector2 at = _spots[i] + new Vector2(0f, slide - hop + (_state[i] == 1 ? dip : 0f));
            if (_state[i] == 0)
                Put(b, art, WorkArt.Tack, at.X - 4.5f, at.Y - 11f);
            else if (_state[i] == 1)
                Put(b, art, WorkArt.TackIn, at.X - 4.5f, at.Y - 3f);
            else
                Put(b, art, WorkArt.TackBent, at.X - 4f, at.Y - 9f);
        }

        // the beat: the ring of the next one, and a pale one for the one after it
        for (int i = Math.Min(_tacks - 1, _next + 1); i >= _next; i--)
        {
            float left = _times[i] - Age;
            if (left < 1000f)
                Closing(b, _spots[i] - new Vector2(0f, 8f), MathF.Max(0f, MathF.Abs(left) - 85f) * 0.026f, 0.01f, i == _next ? 1f : 0.35f);
        }

        if (_over >= 0f && Age - _over > 160f)
            return;
        float swing = Age - _swungAt, turn = swing < SwingMs ? Raised * (1f - Ease(swing / SwingMs)) : swing < SwingMs + 70f ? 0f : Raised * Ease((swing - SwingMs - 70f) / BackMs);
        float reach = _hit >= 0 || _isLanding ? 4f : 0f;
        Vector2 head = _hammer + new Vector2(0f, -13f + (swing < SwingMs + 70f ? reach + 4f : 0f) + slide);
        // the handle stays in the hand and the head goes down
        PutTurned(b, WorkArt.Hammer, head + new Vector2(34f, -14f), new Vector2(42f, 6f), turn, shadow: 4f);
    }
}
