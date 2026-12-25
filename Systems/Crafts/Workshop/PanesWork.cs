using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The window is a puzzle of colored glass: each piece to its place, and then the lead closes it all.</summary>
internal sealed class PanesWork : HandWork
{
    private const int Panes = 6;
    private const float Left = 112f, Top = 8f, Catch = 11f, FlyMs = 300f, LeadMs = 900f, EndMs = 1300f;

    private readonly int _wide, _tall;
    private readonly Rectangle[] _boxes = new Rectangle[Panes];
    private readonly Texture2D[] _panes = new Texture2D[Panes];
    private readonly bool[][] _solid = new bool[Panes][];
    private readonly Texture2D _empty, _whole, _lead;
    private readonly Vector2[] _at = new Vector2[Panes];
    private readonly bool[] _isSet = new bool[Panes];
    private readonly float[] _setAt = new float[Panes];
    private readonly int[] _order = new int[Panes];
    private int _held = -1, _going = -1, _count;
    private float _goingAt, _over = -1f;
    private Vector2 _grip, _goingFrom;

    internal PanesWork(Bench bench) : base(bench)
    {
        (_wide, _tall) = (bench.Wide * bench.Side, bench.Tall * bench.Side);
        // six pieces with crooked edges: whatever is nearest to each of six points
        var seeds = new Vector2[Panes];
        for (int i = 0; i < Panes; i++)
            seeds[i] = new Vector2(_wide * (i % 2 == 0 ? 0.27f : 0.73f) + Dice.Next(-5, 6), _tall * ((i / 2 + 0.5f) / 3f) + Dice.Next(-7, 8));
        var owner = new int[_wide * _tall];
        for (int y = 0; y < _tall; y++)
        {
            for (int x = 0; x < _wide; x++)
            {
                int best = 0;
                float least = float.MaxValue;
                for (int i = 0; i < Panes; i++)
                {
                    float dx = x - seeds[i].X, dy = (y - seeds[i].Y) * 0.8f, away = dx * dx + dy * dy;
                    if (away < least)
                        (least, best) = (away, i);
                }
                owner[y * _wide + x] = bench.Cloth[y * _wide + x].A == 0 ? -1 : best;
            }
        }

        int Owner(int x, int y) => x < 0 || y < 0 || x >= _wide || y >= _tall ? -1 : owner[y * _wide + x];
        var empty = new Color[_wide * _tall];
        var lead = new Color[_wide * _tall];
        for (int i = 0; i < Panes; i++)
            _boxes[i] = Rectangle.Empty;
        for (int y = 0; y < _tall; y++)
        {
            for (int x = 0; x < _wide; x++)
            {
                int me = Owner(x, y);
                if (me < 0)
                    continue;
                _boxes[me] = _boxes[me].IsEmpty ? new Rectangle(x, y, 1, 1) : Rectangle.Union(_boxes[me], new Rectangle(x, y, 1, 1));
                bool isBorder = Owner(x + 1, y) != me || Owner(x, y + 1) != me, isInner = Owner(x - 1, y) != me || Owner(x, y - 1) != me;
                if (isBorder)
                    lead[y * _wide + x] = new Color(44, 40, 56);
                else if (isInner)
                    lead[y * _wide + x] = new Color(126, 128, 146);
                empty[y * _wide + x] = isBorder || isInner ? new Color(74, 66, 86) : ((x + y) & 3) == 0 ? new Color(196, 178, 146) : new Color(214, 198, 166);
            }
        }
        _empty = Bake(empty, _wide, _tall);
        _lead = Bake(lead, _wide, _tall);
        _whole = Bake(bench.Cloth, _wide, _tall);
        for (int i = 0; i < Panes; i++)
        {
            Rectangle box = _boxes[i] = _boxes[i].IsEmpty ? new Rectangle(0, 0, 4, 4) : _boxes[i];
            var pixels = new Color[box.Width * box.Height];
            _solid[i] = new bool[pixels.Length];
            for (int y = 0; y < box.Height; y++)
            {
                for (int x = 0; x < box.Width; x++)
                {
                    int u = box.X + x, v = box.Y + y;
                    if (Owner(u, v) != i)
                        continue;
                    _solid[i][y * box.Width + x] = true;
                    Color glass = bench.Cloth[v * _wide + u];
                    if (Owner(u - 1, v) != i || Owner(u, v - 1) != i)
                        glass = Color.Lerp(glass, Color.White, 0.55f);
                    else if (Owner(u + 1, v) != i || Owner(u, v + 1) != i)
                        glass = Color.Lerp(glass, Night, 0.45f);
                    pixels[y * box.Width + x] = glass;
                }
            }
            _panes[i] = Bake(pixels, box.Width, box.Height);
            _order[i] = i;
        }

        // they are scattered on both sides, never beside their own place
        for (int i = Panes - 1; i > 0; i--)
        {
            int j = Dice.Next(i + 1);
            (_order[i], _order[j]) = (_order[j], _order[i]);
        }
        for (int place = 0; place < Panes; place++)
        {
            int pane = _order[place];
            float x = place % 2 == 0 ? 91f : 198f, y = 34f + place / 2 * 39f;
            _at[pane] = new Vector2(x - _boxes[pane].Width / 2f + Dice.Next(-3, 4), y - _boxes[pane].Height / 2f + Dice.Next(-3, 4));
        }
    }

    internal override int Steps => Panes;

    private Vector2 Home(int pane) => new(Left + _boxes[pane].X, Top + _boxes[pane].Y);

    protected override void Live(float past)
    {
        if (_over >= 0f)
        {
            float t = (Age - _over) / LeadMs;
            if (t < 1f && Dice.Next(3) == 0)
                B.Burst(new Vector2(Left + Dice.Next(_wide), Top + t * _tall), CloudBit.Dot, 2, 8f, new Color(255, 214, 120), 340);
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }
        if (_going >= 0)
        {
            float t = (Age - _goingAt) / FlyMs;
            _at[_going] = Vector2.Lerp(_goingFrom, Home(_going), Ease(t)) - new Vector2(0f, MathF.Sin(Math.Min(1f, t) * MathF.PI) * 9f);
            if (t < 1f)
                return;
            int pane = _going;
            _going = -1;
            Set(pane, 0.7f);
            return;
        }
        if (_held >= 0)
            _at[_held] = Hand - _grip;
    }

    protected override void Pressed()
    {
        if (_over >= 0f || _going >= 0 || _held >= 0 || Age < 350f)
            return;
        if (ByKeys)
        {
            foreach (int pane in _order)
            {
                if (_isSet[pane])
                    continue;
                (_going, _goingAt, _goingFrom) = (pane, Age, _at[pane]);
                Say("dwop", 1000, 0.6f);
                return;
            }
            return;
        }
        int place = PaneAt(Hand);
        if (place < 0)
            return;
        int taken = _order[place];
        for (int j = place; j < Panes - 1; j++)
            _order[j] = _order[j + 1];
        _order[Panes - 1] = taken;
        (_held, _grip) = (taken, Hand - _at[taken]);
        Say("clank", 1700, 0.35f);
    }

    /// <summary>The loose piece under a point, as its place in the pile: the last one that was moved is on top.</summary>
    private int PaneAt(Vector2 hand)
    {
        for (int i = Panes - 1; i >= 0; i--)
        {
            int pane = _order[i], x = (int)(hand.X - _at[pane].X), y = (int)(hand.Y - _at[pane].Y);
            Rectangle box = _boxes[pane];
            if (_isSet[pane] || x < -2 || y < -2 || x > box.Width + 1 || y > box.Height + 1)
                continue;
            if (_solid[pane][Math.Clamp(y, 0, box.Height - 1) * box.Width + Math.Clamp(x, 0, box.Width - 1)])
                return i;
        }
        return -1;
    }

    internal override bool CanGrab => _over < 0f && (_held >= 0 || PaneAt(Hand) >= 0);

    protected override void Released()
    {
        if (_held < 0)
            return;
        int pane = _held;
        _held = -1;
        float away = Vector2.Distance(_at[pane], Home(pane));
        if (away <= Catch)
        {
            Set(pane, Math.Max(0.5f, Near(away, 4f, 13f)));
            return;
        }
        // it stays where it was left, inside the table
        _at[pane] = new Vector2(Math.Clamp(_at[pane].X, 72f, 216f - _boxes[pane].Width), Math.Clamp(_at[pane].Y, 14f, 138f - _boxes[pane].Height));
        Say("clank", 1300, 0.3f);
    }

    private void Set(int pane, float how)
    {
        (_isSet[pane], _setAt[pane], _at[pane]) = (true, Age, Home(pane));
        _count++;
        Say("crystal", 700 + 150 * _count, 0.8f);
        Mark(how, Home(pane) + new Vector2(_boxes[pane].Width / 2f, _boxes[pane].Height / 2f));
        if (_count < Panes)
            return;
        _over = Age + 120f;
        Say("fireball", 1700, 0.4f);
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float slide = (1f - Gone(0f, 340f)) * 60f, end = _over < 0f ? 0f : Math.Clamp((Age - _over) / LeadMs, 0f, 1f);
        Fill(b, Left + 2f, Top + 3f + slide, _wide, _tall, Color.Black * 0.26f);
        b.Draw(_empty, B.Spot(Left, Top + slide), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        for (int i = 0; i < Panes; i++)
        {
            if (!_isSet[i])
                continue;
            Vector2 home = Home(i);
            b.Draw(_panes[i], B.Spot(home.X, home.Y), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            float shine = 1f - (Age - _setAt[i]) / 420f;
            if (shine > 0f)
                b.Draw(_panes[i], B.Spot(home.X, home.Y), null, new Color(255, 255, 255, 0) * (shine * 0.8f), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        }

        if (_over >= 0f && Age >= _over)
        {
            // the lead runs down between the panes
            int down = (int)(end * _tall);
            if (down > 0)
            {
                var part = new Rectangle(0, 0, _wide, down);
                b.Draw(_whole, B.Spot(Left, Top), part, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
                b.Draw(_lead, B.Spot(Left, Top), part, Color.White * (1f - Gone(_over + LeadMs, EndMs - LeadMs)), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            }
            if (end < 1f)
            {
                var tip = new Vector2(Left + _wide * (0.5f + 0.46f * MathF.Sin(end * MathF.PI * 7f)), Top + down);
                Fill(b, Left, Top + down - 1f, _wide, 2f, new Color(255, 236, 170) * 0.8f);
                PutTurned(b, WorkArt.Iron, tip, new Vector2(3f, 27f), 0f, shadow: 3f);
            }
            else
            {
                // and the light goes through it
                float light = (Age - _over - LeadMs) / (EndMs - LeadMs);
                Fill(b, Left, Top, _wide, _tall, new Color(255, 244, 200, 0) * (0.5f * MathF.Sin(Math.Clamp(light, 0f, 1f) * MathF.PI)));
            }
            return;
        }

        if (slide > 1f)
            return;
        foreach (int pane in _order)
        {
            if (_isSet[pane])
                continue;
            bool isHeld = pane == _held || pane == _going;
            Vector2 at = _at[pane], home = Home(pane);
            if (isHeld && Vector2.Distance(at, home) < 24f)
            {
                // its place, that calls it
                float beat = 0.35f + 0.25f * MathF.Sin(Age * 0.012f);
                b.Draw(_panes[pane], B.Spot(home.X, home.Y), null, new Color(255, 226, 130, 0) * (Vector2.Distance(at, home) <= Catch ? 0.8f : beat), 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            }
            float height = isHeld ? 5f : 2f;
            b.Draw(_panes[pane], B.Spot(at.X + height * 0.6f, at.Y + height), null, Color.Black * 0.32f, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
            b.Draw(_panes[pane], B.Spot(at.X, at.Y - (isHeld ? 1.5f : 0f)), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        }
    }
}
