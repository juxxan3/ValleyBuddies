using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The toy is only a skin at first; with every handful of wool it gets fatter, and in the end it is closed with a heart.</summary>
internal sealed class StuffingWork : HandWork
{
    private const int Handfuls = 5;
    private const float ToyX = 169f, Ground = 134f, EndMs = 1050f, FlyMs = 260f;

    private static readonly Vector2 Basket = new(71f, 101f);
    private static readonly Vector2[] InBasket = { new(13f, 2f), new(26f, -1f), new(38f, 3f), new(19f, 8f), new(33f, 9f) };

    private readonly Rectangle _toy;
    private readonly int _size;
    private readonly Vector2[] _spots = new Vector2[Handfuls];   // in cells of the toy
    private readonly bool[] _isFull = new bool[Handfuls];
    private readonly Texture2D _patchShade;
    private int _filled, _going = -1;
    private float _puffed, _wobbleAt = -9999f, _goingAt, _over = -1f, _pickedAt;
    private bool _isHeld;
    private Vector2 _wool, _goingFrom, _pickedFrom;

    internal StuffingWork(Bench bench) : base(bench)
    {
        _toy = bench.Content();
        _size = Math.Max(2, Math.Min(90 / _toy.Width, 104 / _toy.Height));
        Spread(bench);
        _wool = Basket + new Vector2(26f, 6f);
        _patchShade = Bake(new[] { Color.White }, 1, 1);
    }

    /// <summary>Five places inside the toy, as far from each other as they can be.</summary>
    private void Spread(Bench bench)
    {
        var inside = new List<Vector2>();
        for (int y = _toy.Y; y < _toy.Bottom; y++)
        {
            for (int x = _toy.X; x < _toy.Right; x++)
            {
                if (bench.IsCloth(x, y) && bench.IsCloth(x - 1, y) && bench.IsCloth(x + 1, y) && bench.IsCloth(x, y - 1) && bench.IsCloth(x, y + 1))
                    inside.Add(new Vector2(x - _toy.X + 0.5f, y - _toy.Y + 0.5f));
            }
        }
        if (inside.Count == 0)
            inside.Add(new Vector2(_toy.Width / 2f, _toy.Height / 2f));
        var middle = new Vector2(_toy.Width / 2f, _toy.Height * 0.62f);
        for (int i = 0; i < Handfuls; i++)
        {
            float best = float.MinValue;
            foreach (Vector2 cell in inside)
            {
                float worth = i == 0 ? -Vector2.Distance(cell, middle) : float.MaxValue;
                for (int j = 0; j < i; j++)
                    worth = Math.Min(worth, Vector2.Distance(cell, _spots[j]));
                if (worth > best)
                    (best, _spots[i]) = (worth, cell);
            }
        }
    }

    internal override int Steps => Handfuls;

    internal override bool HidesHand => _isHeld && !ByKeys;

    internal override bool CanGrab => _over < 0f && OverBasket;

    private bool OverBasket => new Rectangle((int)Basket.X - 4, (int)Basket.Y - 14, 66, 54).Contains(Hand);

    /// <summary>How fat it is now, across and up.</summary>
    private Vector2 Fat
    {
        get
        {
            float since = Age - _wobbleAt, wobble = since < 900f ? MathF.Sin(since * 0.022f) * MathF.Exp(-since * 0.0055f) * 0.13f : 0f;
            return new Vector2(0.90f + 0.10f * _puffed + wobble, 0.56f + 0.44f * _puffed - wobble);
        }
    }

    private Vector2 At(Vector2 cell)
    {
        Vector2 fat = Fat;
        return new Vector2(ToyX + (cell.X - _toy.Width / 2f) * _size * fat.X, Ground - (_toy.Height - cell.Y) * _size * fat.Y);
    }

    private int Nearest(Vector2 to, out float away)
    {
        int best = -1;
        away = float.MaxValue;
        for (int i = 0; i < Handfuls; i++)
        {
            float far = _isFull[i] ? float.MaxValue : Vector2.Distance(to, At(_spots[i]));
            if (far < away)
                (away, best) = (far, i);
        }
        return best;
    }

    protected override void Live(float past)
    {
        _puffed += (_filled / (float)Handfuls - _puffed) * (1f - MathF.Exp(-past * 0.012f));
        if (_over >= 0f)
        {
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }
        if (_going >= 0)
        {
            float t = (Age - _goingAt) / FlyMs;
            _wool = Vector2.Lerp(_goingFrom, At(_spots[_going]), Ease(t)) - new Vector2(0f, MathF.Sin(Math.Min(1f, t) * MathF.PI) * 10f);
            if (t >= 1f)
                Stuff(_going, 0.7f);
            return;
        }
        Vector2 goal = _isHeld ? Hand : Basket + new Vector2(26f, 4f);
        _wool += (goal - _wool) * (1f - MathF.Exp(-past * (_isHeld ? 0.035f : 0.014f)));
    }

    protected override void Pressed()
    {
        if (_over >= 0f || _going >= 0 || Age < 350f)
            return;
        if (ByKeys)
        {
            _going = Nearest(_wool, out _);
            (_goingFrom, _goingAt) = (Basket + new Vector2(26f, 4f), Age);
            Say("dwop", 900, 0.7f);
            return;
        }
        if (_isHeld)
            return;                                        // picked with one click, let go with the next
        if (!OverBasket)
        {
            Say("smallSelect", 700, 0.5f);
            return;
        }
        (_isHeld, _pickedAt, _pickedFrom, _wool) = (true, Age, Hand, Hand);
        Say("dwop", 1100, 0.7f);
    }

    protected override void Released()
    {
        if (!_isHeld)
            return;
        int spot = Nearest(Hand, out float away);
        if (spot >= 0 && away <= 14f)
        {
            _isHeld = false;
            Stuff(spot, Math.Max(0.45f, Near(away, 5f, 16f)));
            return;
        }
        // a short click on the basket leaves the wool in the hand
        if (Age - _pickedAt < 260f && Vector2.Distance(Hand, _pickedFrom) < 5f)
            return;
        _isHeld = false;
        Say("throwDownITem", 1200, 0.5f);
    }

    private void Stuff(int spot, float how)
    {
        _isFull[spot] = true;
        _filled++;
        (_going, _wobbleAt) = (-1, Age);
        Vector2 at = At(_spots[spot]);
        Say("dustMeep", 800 + 160 * _filled, 0.8f);
        B.Burst(at, CloudBit.Dot, 7, 13f, new Color(255, 250, 236), 460);
        Mark(how, at);
        _wool = Basket + new Vector2(26f, 6f);
        if (_filled < Handfuls)
            return;
        _over = Age;
        Say("junimoMeep1");
    }

    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float slide = (1f - Gone(0f, 360f)) * 60f, end = _over >= 0f ? (Age - _over) / EndMs : -1f;
        Vector2 fat = Fat;
        var source = new Rectangle(B.View.X + _toy.X, B.View.Y + _toy.Y, _toy.Width, _toy.Height);
        var origin = new Vector2(_toy.Width / 2f, _toy.Height);
        float hop = end >= 0f ? MathF.Abs(MathF.Sin(Math.Min(1f, end * 1.5f) * MathF.PI * 2f)) * 8f : 0f;
        Vector2 scale = fat * (_size * B.Px);
        b.Draw(B.Piece, B.Spot(ToyX + 2f, Ground + 3f + slide), source, Color.Black * 0.3f, 0f, origin, scale, SpriteEffects.None, 1f);
        b.Draw(B.Piece, B.Spot(ToyX, Ground - hop + slide), source, Color.Lerp(new Color(198, 188, 192), Color.White, 0.25f + 0.75f * _puffed), 0f, origin, scale, SpriteEffects.None, 1f);

        // where it is still empty
        int near = _isHeld ? Nearest(Hand, out float away) : -1;
        if (_isHeld)
            Nearest(Hand, out away);
        else
            away = 99f;
        if (_over < 0f && slide < 1f)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.007f);
            for (int i = 0; i < Handfuls; i++)
            {
                if (_isFull[i])
                    continue;
                Vector2 at = At(_spots[i]);
                bool isHere = i == near && away <= 14f;
                Ring(b, at, isHere ? 9f : 5f + 1.6f * beat, (isHere ? Gold : Chalk) * (isHere ? 1f : 0.55f + 0.35f * beat));
                Fill(b, at.X - 1f, at.Y - 1f, 2f, 2f, (isHere ? Gold : Chalk) * 0.9f);
            }
        }

        // the basket, with what is left
        Vector2 basket = Basket + new Vector2(-slide, 0f);
        Fill(b, basket.X + 6f, basket.Y + 32f, 48f, 3f, Color.Black * 0.28f);
        Put(b, art, WorkArt.BasketBack, basket.X, basket.Y);
        int left = Handfuls - _filled - (_isHeld || _going >= 0 ? 1 : 0);
        for (int i = 0; i < left; i++)
            Put(b, art, WorkArt.Wool[i & 1], basket.X + InBasket[i].X - 13f, basket.Y + InBasket[i].Y - 11f + MathF.Sin(Age * 0.003f + i) * 0.5f);
        Put(b, art, WorkArt.BasketFront, basket.X, basket.Y);
        if (!_isHeld && _over < 0f && _going < 0 && slide < 1f)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.006f);
            Ring(b, basket + new Vector2(26f, 2f), 16f + 3f * beat, Gold * (0.85f - 0.4f * beat));
        }

        if (_isHeld || _going >= 0)
        {
            Vector2 drag = _isHeld ? (Hand - _wool) * 0.25f : Vector2.Zero;
            Put(b, art, WorkArt.Wool[_filled & 1], _wool.X - 13f + 2f, _wool.Y - 11f + 5f, Color.Black * 0.3f);
            Put(b, art, WorkArt.Wool[_filled & 1], _wool.X - 13f - drag.X, _wool.Y - 11f - drag.Y);
        }
        if (end >= 0f)
            DrawSeam(b, art, end);
    }

    /// <summary>The needle closes it, and leaves a heart where it began.</summary>
    private void DrawSeam(SpriteBatch b, Texture2D art, float t)
    {
        Vector2 middle = At(_spots[0]);
        Color thread = B.Thread();
        int stitches = (int)(Math.Min(1f, t * 2f) * 5f);
        for (int i = 0; i < stitches; i++)
        {
            Fill(b, middle.X - 9f + i * 4f, middle.Y + (i & 1), 3f, 1f, thread);
            b.Draw(_patchShade, B.Box(middle.X - 9f + i * 4f, middle.Y + 1f + (i & 1), 3f, 1f), Color.Black * 0.3f);
        }
        if (t < 0.5f)
        {
            float along = t * 2f;
            var tip = new Vector2(middle.X - 9f + along * 20f, middle.Y + MathF.Sin(along * MathF.PI * 5f) * 3f);
            Line(b, new Vector2(middle.X - 9f + stitches * 4f, middle.Y), tip + new Vector2(14f, -14f), thread);
            Put(b, art, WorkArt.BigNeedle, tip.X - 2f, tip.Y - 21f);
        }
        else
        {
            float pop = (t - 0.5f) * 2f, size = pop < 0.3f ? pop / 0.3f * 1.3f : 1.3f - 0.3f * Math.Min(1f, (pop - 0.3f) / 0.2f);
            Put(b, art, WorkArt.Patch, middle.X, middle.Y - pop * 6f, Color.White, 0f, new Vector2(8.5f, 8.5f), size);
        }
    }
}
