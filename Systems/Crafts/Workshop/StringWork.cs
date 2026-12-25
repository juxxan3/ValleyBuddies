using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The string goes around the points of the kite, tight as a drum, and ends in a bow.</summary>
internal sealed class StringWork : HandWork
{
    private const int MostPegs = 6;
    private const float Left = 80f, Top = 8f, Catch = 9f, PullMs = 420f, EndMs = 1000f;

    private readonly Texture2D _kite;
    private readonly List<Vector2> _pegs;
    private readonly float[] _tied;
    private readonly Color _string;
    private int _done;                                     // how many stretches are tight
    private float _aside, _pull = -9999f, _over = -1f, _tremble;
    private Vector2 _end, _pullFrom;
    private bool _isLoose = true;

    internal StringWork(Bench bench) : base(bench)
    {
        _kite = Bake(bench.Cloth, bench.Wide * bench.Side, bench.Tall * bench.Side);
        _pegs = Points(bench);
        _tied = new float[_pegs.Count + 1];
        Array.Fill(_tied, -1f);
        _tied[0] = 0f;
        _end = _pegs[0] + new Vector2(8f, 6f);
        _string = new Color(255, 240, 204);
    }

    /// <summary>The points of its outline: the corners that stand out the most.</summary>
    private static List<Vector2> Points(Bench bench)
    {
        var all = new List<Vector2>();
        for (int y = 0; y < bench.Tall; y++)
        {
            for (int x = 0; x < bench.Wide; x++)
            {
                if (!bench.IsCloth(x, y))
                    continue;
                all.Add(new Vector2(x, y));
                all.Add(new Vector2(x + 1, y));
                all.Add(new Vector2(x, y + 1));
                all.Add(new Vector2(x + 1, y + 1));
            }
        }
        if (all.Count == 0)
            all.AddRange(new[] { new Vector2(8, 1), new Vector2(15, 8), new Vector2(8, 15), new Vector2(1, 8) });
        all.Sort(static (a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var hull = new List<Vector2>();
        for (int turn = 0; turn < 2; turn++)
        {
            int start = hull.Count;
            foreach (Vector2 point in all)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], point) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(point);
            }
            hull.RemoveAt(hull.Count - 1);
            all.Reverse();
        }
        // two corners that almost touch are only one point of the kite
        for (int i = 0; i < hull.Count && hull.Count > 3; i++)
        {
            int next = (i + 1) % hull.Count;
            if (Vector2.Distance(hull[i], hull[next]) > 3.3f)
                continue;
            hull[i] = (hull[i] + hull[next]) / 2f;
            hull.RemoveAt(next);
            i = -1;
        }
        // the corners that change the shape the least are left out
        while (hull.Count > 4)
        {
            int least = 0;
            float small = float.MaxValue;
            for (int i = 0; i < hull.Count; i++)
            {
                float area = MathF.Abs(Cross(hull[(i + hull.Count - 1) % hull.Count], hull[i], hull[(i + 1) % hull.Count]));
                if (area < small)
                    (small, least) = (area, i);
            }
            if (hull.Count <= MostPegs && small > 9f)
                break;
            hull.RemoveAt(least);
        }
        int first = 0;
        for (int i = 1; i < hull.Count; i++)
        {
            if (hull[i].Y > hull[first].Y)
                first = i;
        }
        var pegs = new List<Vector2>();
        for (int i = 0; i < hull.Count; i++)
        {
            Vector2 corner = hull[(first + i) % hull.Count];
            pegs.Add(new Vector2(Math.Clamp(Left + corner.X * bench.Side, 78f, 210f), Math.Clamp(Top + corner.Y * bench.Side, 18f, 132f)));
        }
        return pegs;

        static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }

    internal override int Steps => _pegs.Count;

    internal override bool HidesHand => !_isLoose && !ByKeys && _over < 0f;

    internal override bool CanGrab => _over < 0f && Vector2.Distance(Hand, _end - new Vector2(-10f, 10f)) < 16f;

    private Vector2 From => _pegs[_done % _pegs.Count];

    private Vector2 To => _pegs[(_done + 1) % _pegs.Count];

    protected override void Live(float past)
    {
        _tremble *= MathF.Exp(-past * 0.006f);
        if (_over >= 0f)
        {
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }
        if (Age - _pull < PullMs)
        {
            // with the keys the string goes by itself
            float t = Ease((Age - _pull) / PullMs);
            _end = Vector2.Lerp(_pullFrom, To, t) + new Vector2(0f, -10f * MathF.Sin(t * MathF.PI));
            return;
        }
        if (_pull > 0f)
        {
            _pull = -9999f;
            Tie(0.7f);
            return;
        }
        if (_isLoose)
        {
            Vector2 rest = From + new Vector2(9f, 7f);
            _end += (rest - _end) * (1f - MathF.Exp(-past * 0.012f));
            return;
        }
        _end += (Hand - _end) * (1f - MathF.Exp(-past * 0.045f));
        // how far from the straight line it wanders
        Vector2 way = To - From;
        float length = way.Length(), along = Vector2.Dot(_end - From, way) / length;
        if (along > 0f && along < length)
            _aside = Math.Max(_aside, MathF.Abs((_end.X - From.X) * way.Y - (_end.Y - From.Y) * way.X) / length);
        if (Vector2.Distance(_end, To) < Catch || Vector2.Distance(Hand, To) < Catch * 0.8f)
            Tie(Math.Max(0.35f, Near(_aside, 7f, 34f)));
    }

    private void Tie(float how)
    {
        _done++;
        _tied[_done] = Age;
        (_aside, _tremble) = (0f, 1f);
        Vector2 at = _pegs[_done % _pegs.Count];
        Say("fishingRodBend", 1300 + 90 * _done, 0.6f);
        Say("dwop", 900 + 100 * _done, 0.7f);
        Mark(how, at);
        if (_done < _pegs.Count)
            return;
        _over = Age;
        Say("wind", null, 0.6f);
        Say("leafrustle");
    }

    protected override void Pressed()
    {
        if (_over >= 0f || Age < 350f || Age - _pull < PullMs)
            return;
        if (ByKeys)
        {
            (_pull, _pullFrom) = (Age, From);
            Say("shwip", 900 + 60 * _done, 0.7f);
            return;
        }
        _isLoose = false;
        Say("dwop", 1200, 0.6f);
    }

    protected override void Released() => _isLoose = true;

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float slide = (1f - Gone(0f, 340f)) * 60f, end = _over >= 0f ? (Age - _over) / EndMs : 0f;
        // the wind tries it at the end
        float turn = end > 0f ? MathF.Sin(end * MathF.PI * 4f) * 0.07f * (1f - end) : 0f, lift = end > 0f ? MathF.Sin(Math.Min(1f, end * 1.2f) * MathF.PI) * 9f : 0f;
        var half = new Vector2(_kite.Width / 2f, _kite.Height / 2f);
        b.Draw(_kite, B.Spot(Left + half.X + 2f, Top + half.Y + 3f + slide + lift * 0.5f), null, Color.Black * 0.32f, turn, half, B.Px, SpriteEffects.None, 1f);
        b.Draw(_kite, B.Spot(Left + half.X, Top + half.Y + slide - lift), null, Color.White, turn, half, B.Px, SpriteEffects.None, 1f);
        if (slide > 1f)
            return;

        // the stretches that are tight, that still sound
        var up = new Vector2(0f, -lift);
        for (int i = 1; i <= _done; i++)
        {
            float since = Age - _tied[i], hum = since < 700f ? MathF.Sin(since * 0.06f) * MathF.Exp(-since * 0.007f) * 3f : 0f;
            Vector2 from = _pegs[i - 1] + up, to = _pegs[i % _pegs.Count] + up;
            Hang(b, from + new Vector2(1f, 2f), to + new Vector2(1f, 2f), hum, Color.Black * 0.3f);
            Hang(b, from, to, hum, _string);
        }
        for (int i = 0; i < _pegs.Count; i++)
        {
            bool isOn = i <= _done;
            Put(b, art, isOn ? WorkArt.PegOn : WorkArt.Peg, _pegs[i].X - 6.5f, _pegs[i].Y - 6.5f - lift);
        }
        if (_over >= 0f)
        {
            float pop = Math.Min(1f, end * 4f);
            Put(b, art, WorkArt.Bow, _pegs[0].X, _pegs[0].Y - lift, Color.White, 0f, new Vector2(10.5f, 7f), pop < 0.7f ? pop / 0.7f * 1.4f : 1.4f - 0.4f * (pop - 0.7f) / 0.3f);
            return;
        }

        float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.007f);
        Ring(b, To, 8f + 3f * beat, Gold * (1f - 0.35f * beat));
        // the way it should go, in chalk
        Vector2 path = To - From;
        int dots = (int)(path.Length() / 6f);
        for (int i = 1; i < dots; i++)
        {
            Vector2 at = From + path * (i / (float)dots);
            Fill(b, at.X, at.Y, 2f, 1f, Chalk * (0.3f + 0.4f * MathF.Max(0f, MathF.Sin(i * 0.8f - Age * 0.008f))));
        }
        Vector2 tip = _end;
        Hang(b, From + new Vector2(1f, 3f), tip + new Vector2(1f, 3f), _isLoose ? 5f : 2f, Color.Black * 0.3f);
        Hang(b, From, tip, _isLoose ? 5f : 2f, _string);
        Put(b, art, WorkArt.Reel, tip.X - 3f + 1.5f, tip.Y - 20f + 3f, Color.Black * 0.3f);
        Put(b, art, WorkArt.Reel, tip.X - 3f, tip.Y - 20f);
    }
}
