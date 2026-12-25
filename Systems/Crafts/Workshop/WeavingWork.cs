using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The shuttle goes from side to side of the loom, and the rug grows under it, row by row, as it was drawn.</summary>
internal sealed class WeavingWork : HandWork
{
    private const int Passes = 8;
    private const float Left = 72f, Top = 24f, Wide = 144f, Tall = 96f, Inner = 80f, Outer = 208f, BeatMs = 260f, RestMs = 1100f;

    private readonly Texture2D _rug;
    private readonly Color[] _thread = new Color[Passes];
    private readonly int _rowTall;
    private int _pass, _way = 1;
    private float _x = Inner, _speed = 200f, _waiting = -1f, _sent = -9999f, _beat = -9999f, _over = -1f;
    private float _early = -1f;

    internal WeavingWork(Bench bench) : base(bench)
    {
        _rug = Bake(bench.Cloth, bench.Wide * bench.Side, bench.Tall * bench.Side);
        _rowTall = (int)Tall / Passes;
        Color[] cells = bench.Cells();
        for (int pass = 0; pass < Passes; pass++)
        {
            // the thread of a pass is the color seen the most in its rows
            int from = bench.Tall - (pass + 1) * bench.Tall / Passes, best = 0;
            _thread[pass] = Color.White;
            var seen = new System.Collections.Generic.Dictionary<Color, int>();
            for (int y = from; y < from + bench.Tall / Passes; y++)
            {
                for (int x = 0; x < bench.Wide; x++)
                {
                    Color cell = cells[y * bench.Wide + x];
                    if (cell.A == 0)
                        continue;
                    int count = seen[cell] = seen.TryGetValue(cell, out int known) ? known + 1 : 1;
                    if (count > best)
                        (best, _thread[pass]) = (count, cell);
                }
            }
        }
    }

    internal override int Steps => Passes - 1;

    private float RowY(int pass) => Top + Tall - (pass + 1) * _rowTall;

    private float Away => _way > 0 ? Outer - _x : _x - Inner;

    protected override void Live(float past)
    {
        if (_over >= 0f)
        {
            if (Age - _over > 700f)
                IsDone = true;
            return;
        }
        if (Age < 520f)
            return;
        if (_waiting >= 0f)
        {
            // it rests at the edge until somebody sends it back
            if (Age - _waiting > RestMs)
                Send(0f);
            return;
        }
        _x += _way * _speed * past / 1000f;
        if (Away > 0f)
            return;
        _x = _way > 0 ? Outer : Inner;
        _beat = Age;
        Say("woodyStep", 900 + 60 * _pass);
        if (_pass == Passes - 1)
        {
            _over = Age;
            return;
        }
        if (_early >= 0f)
            Send(_early);
        else
            _waiting = Age;
    }

    protected override void Pressed()
    {
        if (_over >= 0f || Age < 520f)
            return;
        if (_waiting >= 0f)
            Send(Math.Max(0.3f, Near(Age - _waiting, 95f, 520f)));
        else if (_early < 0f && _pass < Passes - 1 && Away / _speed < 0.3f)
            _early = Math.Max(0.3f, Near(Away / _speed * 1000f, 95f, 420f));       // the hand was there already
    }

    private void Send(float how)
    {
        Mark(how, new Vector2(_x, RowY(_pass) + _rowTall / 2f));
        Say("shwip", 1000 + 80 * _pass, 0.7f);
        _pass++;
        _way = -_way;
        (_waiting, _early, _sent) = (-1f, -1f, Age);
        _speed = 205f + 11f * _pass;
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        int woven = _over >= 0f ? Passes : _pass, side = (int)Tall;
        // the rows that are done, and as much of this one as the shuttle has crossed
        if (woven > 0)
        {
            var done = new Rectangle(0, side - woven * _rowTall, (int)Wide, woven * _rowTall);
            Fill(b, Left + 2f, Top + done.Y + 2f, Wide, done.Height, Color.Black * 0.3f);
            b.Draw(_rug, B.Spot(Left, Top + done.Y), done, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        }
        float y = RowY(Math.Min(_pass, Passes - 1));
        if (_over < 0f && Age > 420f)
        {
            int crossed = Math.Clamp((int)(_way > 0 ? _x - Left : Left + Wide - _x), 0, (int)Wide);
            var part = new Rectangle(_way > 0 ? 0 : (int)Wide - crossed, (int)(y - Top), crossed, _rowTall);
            if (crossed > 0)
                b.Draw(_rug, B.Spot(Left + part.X, y), part, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            // the front of the cloth
            Fill(b, Left, y - 1f, Wide, 1f, new Color(255, 246, 220) * 0.35f);
        }

        // the reed comes down and presses the row
        float beat = (Age - _beat) / BeatMs, near = beat is >= 0f and < 1f ? MathF.Sin(beat * MathF.PI) : 0f;
        float line = _over >= 0f ? RowY(Passes - 1) : _pass > 0 && Age - _beat < BeatMs ? RowY(Math.Max(0, _pass - (_waiting >= 0f ? 0 : 1))) : y;
        float reed = Math.Max(4f, line - 38f + near * 22f) - (1f - Gone(0f, 380f)) * 40f;
        PutDown(b, art, WorkArt.Beater, 69f, reed, 3f);

        if (_over >= 0f)
        {
            // it is cut from the loom
            float t = (Age - _over) / 700f;
            Fill(b, Left, Top - 2f + t * 0f, Wide * Math.Min(1f, t * 2f), 1f, Gold);
            return;
        }

        // the two hands of the loom: the one it goes to shines
        float middle = y + _rowTall / 2f;
        bool isReady = _pass < Passes - 1;
        if (isReady && Age > 520f)
        {
            float away = _waiting >= 0f ? 0f : Away * 0.2f;
            Closing(b, new Vector2(_way > 0 ? Outer : Inner, middle), away, _waiting >= 0f || Away / _speed < 0.095f ? 99f : 0f);
        }

        // the thread and the shuttle
        float start = _way > 0 ? Left : Left + Wide, tilt = MathF.Sin((Age - _sent) * 0.02f) * 0.6f;
        Hang(b, new Vector2(start, y + _rowTall - 2f), new Vector2(_x, middle), 1.5f, _thread[Math.Min(_pass, Passes - 1)]);
        float strength = Gone(200f, 300f);
        Put(b, art, WorkArt.Shuttle, _x - 19f, middle - 4f + tilt, Color.Black * (0.32f * strength));
        Put(b, art, WorkArt.ShuttleThread, _x - 20f, middle - 6.5f + tilt, _thread[Math.Min(_pass, Passes - 1)] * strength);
        Put(b, art, WorkArt.Shuttle, _x - 20f, middle - 6.5f + tilt, Color.White * strength);
    }
}
