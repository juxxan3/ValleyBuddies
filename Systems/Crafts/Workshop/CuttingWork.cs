using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The scissors follow the chalk around the very garment that is being made, and the rest of the cloth falls away.</summary>
internal sealed class CuttingWork : HandWork
{
    private const int Parts = 5;
    private const float Left = 80f, Top = 9f, Speed = 122f, Reach = 34f, FallMs = 1000f;

    private readonly List<Vector2> _path = new();
    private readonly Texture2D _cloth, _outside, _garment;
    private readonly Vector2 _garmentAt;
    private readonly int _wide, _tall;
    private float _done, _wrong, _measured, _byItself, _turn, _snip, _over = -1f;
    private int _part;

    internal CuttingWork(Bench bench) : base(bench)
    {
        (_wide, _tall) = (bench.Wide * bench.Side, bench.Tall * bench.Side);
        var middle = new Vector2(Left + _wide / 2f, Top + _tall / 2f);
        List<Vector2> corners = FlatGarment.Around(bench).Select(corner => corner + middle).ToList();
        for (int i = 0; i < corners.Count; i++)
        {
            Vector2 from = corners[i], to = corners[(i + 1) % corners.Count];
            int steps = Math.Max(1, (int)MathF.Round(Vector2.Distance(from, to)));
            for (int s = 0; s < steps; s++)
                _path.Add(Vector2.Lerp(from, to, s / (float)steps));
        }
        _path.Add(_path[0]);

        _cloth = Bake(bench.Cloth, _wide, _tall);
        var outside = new Color[_wide * _tall];
        for (int y = 0; y < _tall; y++)
        {
            for (int x = 0; x < _wide; x++)
            {
                if (!FlatGarment.Holds(corners, x + 0.5f + Left, y + 0.5f + Top))
                    outside[y * _wide + x] = bench.Cloth[y * _wide + x];
            }
        }
        _outside = Bake(outside, _wide, _tall);
        FlatGarment garment = FlatGarment.Lay(bench, _wide + 8, _tall + 8)!;
        _garment = Bake(garment.Pixels, garment.Wide, garment.Tall);
        _garmentAt = new Vector2(corners.Min(static corner => corner.X), corners.Min(static corner => corner.Y)) - Vector2.One;
        _turn = Toward(0);
    }

    internal override int Steps => Parts;

    internal override bool HidesHand => IsPressing && !ByKeys && _over < 0f;

    private Vector2 Here => _path[Math.Min((int)_done, _path.Count - 1)];

    private float Toward(int from)
    {
        Vector2 way = _path[Math.Min(from + 5, _path.Count - 1)] - _path[Math.Min(from, _path.Count - 2)];
        return MathF.Atan2(way.Y, way.X);
    }

    protected override void Live(float past)
    {
        if (_over >= 0f)
        {
            if (Age - _over > FallMs)
                IsDone = true;
            return;
        }
        float before = _done;
        if (ByKeys && IsPressing && Age > 300f)
            _byItself = Math.Max(_byItself, 6f);
        if (_byItself > 0f)
        {
            // with the keys the scissors know the way, and they are not as fine as a hand
            float step = Math.Min(_byItself, Speed * past / 1000f);
            _byItself -= step;
            Go(step, 4.5f);
        }
        else if (IsPressing && Age > 300f)
        {
            // the scissors go to the point of the chalk nearest to the hand, and wait if it is too far
            int from = (int)_done, best = from;
            float least = float.MaxValue;
            for (int i = from; i < Math.Min(_path.Count, from + (int)Reach); i++)
            {
                float away = Vector2.DistanceSquared(_path[i], Hand);
                if (away < least)
                    (least, best) = (away, i);
            }
            float aside = MathF.Sqrt(least);
            if (best > from && aside < 26f)
                Go(Math.Min(best - _done, Speed * past / 1000f), aside);
        }
        float moved = _done - before;
        _snip += moved;
        if (_snip > 26f)
        {
            _snip -= 26f;
            Say("scissors", null, 0.55f);
        }

        float goal = Toward((int)_done), turn = MathHelper.WrapAngle(goal - _turn);
        _turn += turn * (1f - MathF.Exp(-past * 0.016f));
        if (_done < _path.Count - 1.01f)
            return;
        _over = Age;
        Say("leafrustle");
        Say("dwop", 1300, 0.8f);
    }

    private void Go(float step, float aside)
    {
        _done = Math.Min(_path.Count - 1, _done + step);
        _wrong += aside * step;
        _measured += step;
        while (_part < Parts && _done >= (_part + 1f) / Parts * (_path.Count - 1) - 0.5f)
        {
            float mean = _measured > 0f ? _wrong / _measured : 0f;
            (_wrong, _measured) = (0f, 0f);
            _part++;
            Mark(Math.Max(0.25f, Near(mean, 3f, 13f)), Here);
        }
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        if (_over >= 0f)
        {
            float t = (Age - _over) / FallMs, hop = MathF.Sin(Math.Min(1f, t * 1.7f) * MathF.PI) * 6f;
            // the scraps fall, the garment stays
            b.Draw(_outside, B.Spot(Left, Top + t * t * 90f), null, Color.White * Math.Clamp(1.1f - t * 1.4f, 0f, 1f), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            b.Draw(_garment, B.Spot(_garmentAt.X + 2f, _garmentAt.Y + 3f + hop * 0.6f), null, Color.Black * 0.34f, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            b.Draw(_garment, B.Spot(_garmentAt.X, _garmentAt.Y - hop), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            return;
        }
        float slide = (1f - Gone(0f, 320f)) * 60f;
        b.Draw(_cloth, B.Spot(Left + 2f, Top + 3f + slide), null, Color.Black * 0.34f, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        b.Draw(_cloth, B.Spot(Left, Top + slide), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        if (slide > 1f)
            return;

        int done = (int)_done;
        // what has been cut opens; what is left is chalk
        for (int i = 0; i < _path.Count - 1; i++)
        {
            Vector2 at = _path[i];
            float x = MathF.Round(at.X), y = MathF.Round(at.Y);
            if (i < done)
            {
                Fill(b, x, y, 1f, 1f, new Color(26, 16, 34));
                Fill(b, x + 1f, y + 1f, 1f, 1f, Color.White * 0.3f);
            }
            else if (i % 7 < 4)
            {
                Fill(b, x + 0.5f, y + 1f, 1f, 1f, Color.Black * 0.45f);
                Fill(b, x, y, 1f, 1f, i % 7 == 0 ? Chalk * 0.8f : Chalk);
            }
        }
        if (!IsPressing && _byItself <= 0f)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.006f);
            Ring(b, Here, 8f + beat * 3f, Gold * (0.9f - 0.35f * beat));
        }
        // where the hand is, if the scissors are far behind
        if (IsPressing && !ByKeys && Vector2.Distance(Hand, Here) is > 6f and < 60f)
            Put(b, art, WorkArt.Chalk, Hand.X, Hand.Y - 8f);
        int pose = ((int)(_done / 6f) % 4) switch { 0 => 0, 2 => 2, _ => 1 };
        PutTurned(b, WorkArt.Scissors[pose], Here, new Vector2(27f, 15f), _turn, shadow: 3f);
    }
}
