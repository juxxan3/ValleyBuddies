using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The gold is poured into the clay in three goes, each one up to its mark, and then the water gives it its colors.</summary>
internal sealed class CastingWork : HandWork
{
    private const float MiddleX = 136f, Ground = 129f, Mouth = 27f, Flow = 0.27f, Full = 1.12f, FallMs = 190f, CoolMs = 1250f, EndMs = 420f;

    private static readonly float[] Lines = { 0.40f, 0.74f, 1f };
    private static readonly Color[] Fire = { new(176, 40, 22), new(228, 84, 28), new(250, 140, 42), new(255, 196, 76), new(255, 234, 146), new(255, 252, 222) };

    private readonly Rectangle _part;
    private readonly int _size, _wide, _tall;
    private readonly Texture2D _hole, _shape, _halo;
    private readonly Texture2D[] _molten = new Texture2D[3];
    private readonly float[][] _ways;                      // how the gold goes down each side, row by row
    private float _tilt, _fill, _goalFill, _ember, _hiss, _coolingAt = -1f, _openAt = -9999f, _shutAt = -9999f, _lockedAt;
    private int _goal;
    private bool _hasPoured, _isLocked;

    internal CastingWork(Bench bench) : base(bench)
    {
        _part = bench.Content();
        _size = Math.Max(2, Math.Min(96 / _part.Width, 78 / _part.Height));
        (_wide, _tall) = (_part.Width * _size, _part.Height * _size);
        var hole = new Color[_wide * _tall];
        var shape = new Color[_wide * _tall];
        for (int y = 0; y < _tall; y++)
        {
            for (int x = 0; x < _wide; x++)
            {
                if (!In(x, y))
                    continue;
                shape[y * _wide + x] = Color.White;
                hole[y * _wide + x] = !In(x - 2, y - 2) ? new Color(36, 18, 22) : !In(x - 4, y - 4) ? new Color(58, 32, 32) : !In(x + 1, y + 1) ? new Color(120, 82, 66) : new Color(78, 46, 42);
            }
        }
        _hole = Bake(hole, _wide, _tall);
        _shape = Bake(shape, _wide, _tall);
        _ways = new[] { WayDown(In, true), WayDown(In, false) };
        for (int k = 0; k < _molten.Length; k++)
        {
            var molten = new Color[_wide * _tall];
            for (int y = 0; y < _tall; y++)
            {
                for (int x = 0; x < _wide; x++)
                {
                    if (!In(x, y))
                        continue;
                    float heat = 0.62f + 0.34f * MathF.Sin(x * 0.17f + k * 2.1f + 2.2f * MathF.Sin(y * 0.11f + k)) * MathF.Cos(y * 0.21f - k * 1.3f) + (((x + y) & 1) == 0 ? 0.05f : -0.05f);
                    if (!In(x - 2, y) || !In(x + 2, y) || !In(x, y + 2))
                        heat -= 0.3f;
                    molten[y * _wide + x] = Fire[Math.Clamp((int)(heat * 5.4f), 0, Fire.Length - 1)];
                }
            }
            _molten[k] = Bake(molten, _wide, _tall);
        }
        // the light of the gold on the clay
        const int glow = 7;
        int wide = _wide + glow * 2, tall = _tall + glow * 2;
        var halo = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                int near = glow + 1;
                for (int v = -glow; v <= glow; v++)
                {
                    for (int u = -glow; u <= glow; u++)
                    {
                        if (In(x - glow + u, y - glow + v))
                            near = Math.Min(near, (int)MathF.Round(MathF.Sqrt(u * u + v * v)));
                    }
                }
                if (near <= glow && (near < 3 || ((x + y) & 1) == 0))
                    halo[y * wide + x] = Color.White * (0.62f * (1f - near / (glow + 1f)));
            }
        }
        _halo = Bake(halo, wide, tall);

        bool In(int x, int y) => x >= 0 && y >= 0 && x < _wide && y < _tall && bench.IsCloth(_part.X + x / _size, _part.Y + y / _size);
    }

    /// <summary>The gold cannot cross the clay in the middle of the ring: it opens to both sides and meets again at the bottom.</summary>
    private float[] WayDown(Func<int, int, bool> isIn, bool toTheLeft)
    {
        var from = new float[_tall];
        var to = new float[_tall];
        var goal = new float[_tall];
        for (int y = 0; y < _tall; y++)
        {
            // the piece of the row on this side, and whether there is another one on the other
            int start = -1, end = -1, pieces = 0;
            for (int i = 0; i < _wide; i++)
            {
                int x = toTheLeft ? i : _wide - 1 - i, before = toTheLeft ? x - 1 : x + 1;
                if (!isIn(x, y))
                    continue;
                if (!isIn(before, y))
                    pieces++;
                if (pieces > 1)
                    break;
                start = start < 0 ? x : start;
                end = x;
            }
            (from[y], to[y]) = start < 0 ? (_wide / 2f, _wide / 2f) : (Math.Min(start, end) + 2f, Math.Max(start, end) - 1f);
            goal[y] = pieces > 1 ? (from[y] + to[y]) / 2f : float.NaN;
        }

        int first = Array.FindIndex(goal, static at => !float.IsNaN(at));
        var way = new float[_tall];
        float now = _wide / 2f;
        for (int y = 0; y < _tall; y++)
        {
            float wanted = first < 0 ? _wide / 2f : y < first ? MathHelper.Lerp(_wide / 2f, goal[first], MathF.Pow((y + 1f) / (first + 1f), 1.6f)) : float.IsNaN(goal[y]) ? now : goal[y];
            now += Math.Clamp(wanted - now, -2.4f, 2.4f);
            now = way[y] = to[y] < from[y] ? now : Math.Clamp(now, from[y], to[y]);
        }
        return way;
    }

    internal override int Steps => Lines.Length;

    private float RingTop => Ground - _tall;

    private float LevelY => Ground - Math.Clamp(_fill, 0f, 1f) * _tall;

    protected override void Live(float past)
    {
        if (_coolingAt >= 0f)
        {
            Cool(past);
            return;
        }
        _isLocked &= Age - _lockedAt < 800f;
        bool wants = Age > 480f && !_isLocked && IsPressing;
        _tilt += ((wants ? 1f : 0f) - _tilt) * (1f - MathF.Exp(-past * 0.013f));
        bool isFlowing = _tilt > 0.55f;
        if (isFlowing)
        {
            if (_openAt <= _shutAt)
            {
                _openAt = Age;
                Say("fireball", 600, 0.5f);
            }
            _hasPoured = true;
            // it takes a moment to get to the bottom
            if (Age - _openAt > FallMs)
                _fill = Math.Min(Full, _fill + past / 1000f * Flow * Math.Clamp((_tilt - 0.45f) / 0.35f, 0.3f, 1f));
            _goalFill = _fill;
            _ember -= past;
            if (_ember < 0f && Age - _openAt > FallMs)
            {
                _ember = 130f;
                B.Burst(new Vector2(MiddleX - _wide / 2f + _ways[Dice.Next(2)][Math.Clamp((int)(LevelY - RingTop), 0, _tall - 1)], LevelY), CloudBit.Dot, 3, 9f, Fire[3 + Dice.Next(3)], 420);
                Say("bubbles", 1100, 0.18f);
            }
            if (_fill > Math.Min(Lines[_goal] + 0.16f, Full - 0.01f))
            {
                // much too much: it runs over, and the hand lets go for a moment
                (_isLocked, _lockedAt) = (true, Age);
                Say("slosh", 500, 0.8f);
            }
        }
        else if (_hasPoured && !wants)
        {
            Judge();
        }
        if (!isFlowing && _openAt > _shutAt)
            _shutAt = Age;
        _fill += (_goalFill - _fill) * (1f - MathF.Exp(-past * 0.01f));
    }

    private void Judge()
    {
        _hasPoured = false;
        float over = _fill - Lines[_goal];
        if (over < -0.05f)
            return;                                        // still short of the mark: a little more
        _goalFill = Lines[_goal];
        Mark(Near(over, 0.024f, 0.17f), new Vector2(MiddleX + _wide / 2f + 8f, Ground - Lines[_goal] * _tall));
        _goal++;
        if (_goal < Lines.Length)
            return;
        _goal = Lines.Length - 1;
        _coolingAt = Age + 380f;
    }

    private void Cool(float past)
    {
        _tilt *= MathF.Exp(-past * 0.013f);
        _fill += (_goalFill - _fill) * (1f - MathF.Exp(-past * 0.01f));
        float t = (Age - _coolingAt) / CoolMs;
        if (t < 0f)
            return;
        if (t < 1f)
        {
            _hiss -= past;
            if (_hiss < 0f)
            {
                _hiss = 34f;
                float y = RingTop + t * _tall;
                Breathe(new Vector2(MiddleX + Dice.Next(-_wide / 2, _wide / 2 + 1), y), new Vector2(Dice.Next(-10, 11), -26f - Dice.Next(18)), 700f + Dice.Next(500), 0.9f);
                if (Dice.Next(9) == 0)
                    Say("steam", null, 0.5f);
            }
        }
        if (Age - _coolingAt > CoolMs + EndMs)
            IsDone = true;
    }

    protected override void Released() => _isLocked = false;

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float slide = (1f - Gone(0f, 380f)) * 60f, left = MiddleX - _wide / 2f, top = RingTop + slide;
        PutDown(b, art, WorkArt.Slab, 74f, 5f + slide, 4f);
        float cooled = _coolingAt < 0f ? 0f : Math.Clamp((Age - _coolingAt) / CoolMs, 0f, 1f), heat = 1f - cooled;

        // the way down for the gold
        for (int i = 0; i < 8; i++)
            Fill(b, MiddleX - 11f + i, Mouth + slide + i, 22f - 2f * i, 1f, i == 0 ? new Color(108, 72, 60) : new Color(54, 30, 30));
        Fill(b, MiddleX - 4f, Mouth + 8f + slide, 8f, Math.Max(0f, RingTop - Mouth - 7f), new Color(64, 36, 34));
        Fill(b, MiddleX - 4f, Mouth + 8f + slide, 1f, Math.Max(0f, RingTop - Mouth - 7f), new Color(36, 18, 22));

        if (_fill > 0.01f)
        {
            float beat = 0.72f + 0.16f * MathF.Sin(Age * 0.006f);
            int first = Math.Clamp((int)(LevelY - RingTop), 0, _tall);
            var lit = new Rectangle(0, first, _halo.Width, _halo.Height - first);
            b.Draw(_halo, B.Spot(left - 7f, top - 7f + first), lit, new Color(255, 146, 48, 90) * (beat * heat), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        }
        b.Draw(_hole, B.Spot(left, top), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);

        int level = Math.Clamp((int)MathF.Round(LevelY - RingTop), 0, _tall);
        if (level < _tall)
        {
            var full = new Rectangle(0, level, _wide, _tall - level);
            b.Draw(_molten[(int)(Age / 170f) % 3], B.Spot(left, top + level), full, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            if (_coolingAt < 0f)
                b.Draw(_shape, B.Spot(left, top + level), new Rectangle(0, level, _wide, Math.Min(2, _tall - level)), Fire[5], 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        }

        // the water passes, and there it is with its own colors
        if (cooled > 0f)
        {
            int cells = (int)MathF.Ceiling(cooled * _part.Height);
            var source = new Rectangle(B.View.X + _part.X, B.View.Y + _part.Y, _part.Width, cells);
            b.Draw(B.Piece, B.Spot(left, top), source, Color.White, 0f, Vector2.Zero, _size * B.Px, SpriteEffects.None, 1f);
            if (cooled < 1f)
                b.Draw(_shape, B.Spot(left, top + cells * _size - 2f), new Rectangle(0, Math.Max(0, Math.Min(_tall - 3, cells * _size - 2)), _wide, 3), new Color(214, 244, 255), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            else
                Glint(b, art, left, top);
        }

        DrawStream(b);

        // how far: a mark of chalk for each go
        if (_coolingAt < 0f)
        {
            for (int i = 0; i < Lines.Length; i++)
            {
                float y = Ground - Lines[i] * _tall + slide;
                bool isHere = i == _goal, isDone = i < _goal;
                float nod = isHere ? MathF.Sin(Age * 0.008f) * 1.4f : 0f;
                Fill(b, left - 3f, y, _wide + 8f, 1f, (isHere ? Gold : Chalk) * (isHere ? 0.75f : 0.22f));
                Put(b, art, WorkArt.Arrow, left + _wide + 5f + nod, y - 5.5f, isHere ? Gold : Color.White * (isDone ? 0.4f : 0.7f));
            }
        }

        DrawPuffs(b, art);
        float away = (1f - Gone(120f, 420f)) * 40f + (_coolingAt >= 0f ? Gone(_coolingAt - 200f, 400f) * 60f : 0f);
        Vector2 spout = Vector2.Lerp(new Vector2(152f, 17f), new Vector2(MiddleX + 1f, 19f), Ease(_tilt)) + new Vector2(away, -away * 0.6f);
        PutTurned(b, WorkArt.Crucible, spout, new Vector2(4f, 11f), -0.62f * Ease(_tilt), shadow: 5f);
    }

    /// <summary>The gold on its way: straight to the ring, and then down both sides of it.</summary>
    private void DrawStream(SpriteBatch b)
    {
        const float mouth = 21f;
        int level = Math.Clamp((int)(LevelY - RingTop), 0, _tall);
        float all = RingTop - mouth + level, first = _shutAt >= _openAt ? (Age - _shutAt) / FallMs * all : 0f, last = Math.Min(1f, (Age - _openAt) / FallMs) * all;
        if (_coolingAt >= 0f || last <= first || _openAt < 0f)
            return;
        float from = mouth + first, to = Math.Min(mouth + last, RingTop + 1f), sway = MathF.Sin(Age * 0.03f) * 0.5f;
        if (to > from)
        {
            Fill(b, MiddleX - 2f + sway, from, 4f, to - from, Fire[2]);
            Fill(b, MiddleX - 1f + sway, from, 2f, to - from, Fire[4]);
            for (float y = from + Age * 0.13f % 17f; y < to - 5f; y += 17f)
                Fill(b, MiddleX - 1f + sway, y, 2f, 5f, Fire[5]);
        }
        int begin = Math.Max(0, (int)(first - (RingTop - mouth))), end = Math.Min(level, (int)(last - (RingTop - mouth)));
        for (int side = 0; side < 2; side++)
        {
            float before = begin > 0 ? _ways[side][begin - 1] : _wide / 2f;
            for (int y = begin; y < end; y++)
            {
                // as wide as what it moves aside, so it never breaks
                float x = _ways[side][y], left = MiddleX - _wide / 2f + Math.Min(x, before) - 1.5f, wide = MathF.Abs(x - before) + 3f;
                Fill(b, left, RingTop + y, wide, 1f, Fire[3]);
                Fill(b, left + 1f, RingTop + y, wide - 2f, 1f, ((int)(y - Age * 0.13f) & 15) < 5 ? Fire[5] : Fire[4]);
                before = x;
            }
        }
    }

    /// <summary>A light that slides over it when it is ready.</summary>
    private void Glint(SpriteBatch b, Texture2D art, float left, float top)
    {
        float t = (Age - _coolingAt - CoolMs) / EndMs;
        if (t is < 0f or > 1f)
            return;
        Put(b, art, WorkArt.Glints[Math.Min(3, (int)(t * 4f))], left + _wide * (0.15f + 0.7f * t) - 7f, top + _tall * (0.75f - 0.6f * t) - 7f);
    }
}
