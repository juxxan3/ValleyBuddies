using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// Everything is made ready on the board, one ingredient after another: what is solid is cut in four along its chalk lines,
/// what is liquid is poured up to a mark, and eggs are cracked on the rim of the bowl and opened over it.
/// </summary>
internal sealed class ChopWork : KitchenWork
{
    private const float ComeMs = 300f, SweepMs = 460f, SettleMs = 700f, BoardX = 322f, BoardY = 44f, FirstBeatMs = 1150f, NextBeatMs = 950f;
    private const int JugEmpty = 68, JugFull = 17;

    private static readonly Vector2 Middle = new(440f, 100f);

    /// <summary>The red marks of the jug that can be asked for.</summary>
    private static readonly int[] JugMarks = { 44, 35, 26 };

    private enum Phase { Coming, Working, Sweeping }

    private sealed class Cut
    {
        internal float X, At;
        internal Texture2D Face = null!;
    }

    private struct Drop
    {
        internal Vector2 At, Way;
        internal float Age;
    }

    private readonly Morsel[] _food;
    private readonly List<Bit> _heap = new();
    private readonly List<Cut> _cuts = new();
    private readonly List<Drop> _drops = new();
    private readonly bool[] _isMarkDone = new bool[3];
    private Phase _phase = Phase.Coming;
    private int _which;
    private float _phaseAt, _sum, _knifeX = 520f, _downAt = -9999f, _swayAt, _over = -1f;
    private bool _usesKeys;

    // the jug
    private float _level = JugEmpty, _goal, _letGoAt = -1f, _tilt, _splash;

    // the eggs
    private int _beat;
    private float _beatAt, _hitAt = -9999f;

    internal ChopWork(Bench bench, Recipe recipe) : base(bench, recipe)
    {
        _food = recipe.Extra == null ? new[] { recipe.Main } : new[] { recipe.Main, recipe.Extra };
        _phaseAt = 260f;
        SetUp();
    }

    private Morsel Food => _food[Math.Min(_which, _food.Length - 1)];

    /// <summary>What is ready, waiting on a side of the board.</summary>
    internal List<Bit> Heap => _heap;

    /// <summary>The pieces have gone somewhere else.</summary>
    internal bool IsHeapGone;

    internal override int Stop => Marble;

    internal override int Steps => _food.Length;

    internal override string Words => Food.How switch
    {
        Handling.Pour => "kitchen.do.pour",
        Handling.Crack => _beat == 0 ? "kitchen.do.crack" : "kitchen.do.open",
        _ => Food.IsHard ? "kitchen.do.stone" : "kitchen.do.cut",
    };

    internal override bool HidesHand => !ByKeys && _phase == Phase.Working && _over < 0f && Food.How == Handling.Cut && Hand is { X: > 318f and < 600f };

    /// <summary>The corner of the drawing of what is on the board.</summary>
    private Vector2 Corner => Middle - new Vector2(Food.Wide / 2f, Food.Tall / 2f);

    private float MarkAt(int number) => Food.Filled.Left + Food.Filled.Width * (number + 1) / 4f;

    /// <summary>Where a line is seen: the cuts that have been made push it aside.</summary>
    private float SeenAt(int number) => MarkAt(number) + Shift(MarkAt(number));

    private void SetUp()
    {
        _cuts.Clear();
        Array.Clear(_isMarkDone);
        (_sum, _level, _letGoAt, _beat, _tilt) = (0f, JugEmpty, -1f, 0, 0f);
        _goal = JugMarks[Dice.Next(JugMarks.Length)];
    }

    protected override void Live(float past)
    {
        for (int i = _drops.Count - 1; i >= 0; i--)
        {
            Drop drop = _drops[i];
            drop.Age += past;
            drop.At += drop.Way * (past / 1000f);
            drop.Way.Y += past * 0.32f;
            _drops[i] = drop;
            if (drop.Age > 620f)
                _drops.RemoveAt(i);
        }
        if (_over >= 0f)
        {
            if (Age - _over > 260f)
                IsDone = true;
            return;
        }
        switch (_phase)
        {
            case Phase.Coming when Age - _phaseAt >= ComeMs:
                Say(Food.IsHard ? "hammer" : Food.How == Handling.Pour ? "clank" : "woodyStep", 1100, Food.IsHard ? 0.5f : 0.9f);
                if (!Food.IsHard && Food.How == Handling.Cut)
                    Breathe(Middle + new Vector2(0f, Food.Tall / 2f - 6f), new Vector2(0f, -8f), 500f, 0.8f, new Color(250, 240, 214) * 0.6f);
                (_phase, _phaseAt) = (Phase.Working, Age);
                (_swayAt, _beatAt) = (Age, Age + FirstBeatMs);
                break;
            case Phase.Working when Food.How == Handling.Pour:
                Pour(past);
                break;
            case Phase.Working when Food.How == Handling.Crack:
                if (Age > _beatAt + 520f)
                    Hit(0.15f);
                break;
            case Phase.Working:
                float goal = _usesKeys ? KeyKnife() : Hand.X;
                _knifeX += (goal - _knifeX) * (1f - MathF.Exp(-past * 0.045f));
                if (_isMarkDone.All(static isDone => isDone) && Age - _cuts[^1].At > 330f)
                    Finish(_sum / 3f);
                break;
            case Phase.Sweeping when Age - _phaseAt >= SweepMs:
                if (++_which >= _food.Length)
                {
                    _over = Age;
                    return;
                }
                SetUp();
                (_phase, _phaseAt) = (Phase.Coming, Age);
                break;
        }
    }

    /// <summary>With the keys the knife sways over the line that comes next, and it is a matter of the right moment.</summary>
    private float KeyKnife()
    {
        int next = Array.IndexOf(_isMarkDone, false);
        return Corner.X + SeenAt(Math.Max(0, next)) + (next < 0 ? 0f : 12f * MathF.Sin((Age - _swayAt) * 0.0042f + MathF.PI / 2f));
    }

    protected override void Pressed()
    {
        if (_phase != Phase.Working || _over >= 0f)
            return;
        switch (Food.How)
        {
            case Handling.Pour:
                _letGoAt = -1f;
                return;
            case Handling.Crack:
                if (Age > _beatAt - 420f)
                    Hit(Near(Age - _beatAt, 80f, 420f));
                return;
        }
        if (ByKeys && !_usesKeys)
        {
            // first it is only taken in the hand
            (_usesKeys, _swayAt) = (true, Age);
            Say("shwip");
            return;
        }
        _usesKeys = ByKeys;
        if (!ByKeys)
            _knifeX = Hand.X;
        Slice(_knifeX - Corner.X);
    }

    /// <summary>The line that is closest to the knife, of those that are still to be cut.</summary>
    /// <param name="x">Where the knife is seen, from the corner of the drawing.</param>
    private int NextTo(float x)
    {
        int next = -1;
        for (int i = 0; i < 3; i++)
        {
            if (!_isMarkDone[i] && (next < 0 || Math.Abs(SeenAt(i) - x) < Math.Abs(SeenAt(next) - x)))
                next = i;
        }
        return next;
    }

    private void Slice(float x)
    {
        _downAt = Age;
        int next = NextTo(x);
        Rectangle filled = Food.Filled;
        float gaps = 2f + 1.7f * _cuts.Count;
        if (next < 0 || x < filled.Left - gaps || x > filled.Right + gaps)
        {
            Say("woodyStep", 1500, 0.6f);
            return;
        }
        float off = x - SeenAt(next), how = Near(Math.Abs(off), 1.7f, 9f);
        _isMarkDone[next] = true;
        _sum += how;

        // a cut never lands on another one, and it always leaves something on both sides
        float at = Math.Clamp(MathF.Round(MarkAt(next) + off), filled.Left + 3f, filled.Right - 3f);
        foreach (Cut other in _cuts)
        {
            if (Math.Abs(other.X - at) < 3f)
                at = other.X + (at < other.X ? -3f : 3f);
        }
        at = Math.Clamp(at, filled.Left + 1f, filled.Right - 1f);
        _cuts.Add(new Cut { X = at, At = Age, Face = Face((int)at) });
        _cuts.Sort(static (a, b) => a.X.CompareTo(b.X));

        Vector2 spot = Corner + new Vector2(x, filled.Center.Y);
        if (Food.IsHard)
        {
            Say("clank", 1300 + Dice.Next(300), 0.8f);
            B.Burst(spot, CloudBit.Sparkle, 6, 16f, new Color(255, 226, 150), 420);
        }
        else
        {
            Say("woodyHit", 1500 + _cuts.Count * 150, 0.75f);
            Say("cut", 1200, 0.4f);
            Splash(spot, 5, 26f);
        }
        if (how >= 0.95f)
            B.Burst(spot - new Vector2(0f, filled.Height / 2f + 5f), CloudBit.Star, 1, 1f, null, 520);
    }

    /// <summary>What is seen inside of it where it was cut.</summary>
    private Texture2D Face(int x)
    {
        const int wide = 3;
        var pixels = new Color[wide * Food.Tall];
        for (int y = 0; y < Food.Tall; y++)
        {
            if (!Food.Has(x, y) && !Food.Has(x - 1, y))
                continue;
            bool isEdge = !Food.Has(x, y - 1) && !Food.Has(x - 1, y - 1) || !Food.Has(x, y + 1) && !Food.Has(x - 1, y + 1);
            for (int i = 0; i < wide; i++)
                pixels[y * wide + i] = isEdge ? Shade(Food.Tint, -0.55f) : i == wide - 1 ? Shade(Food.Tint, -0.35f) : Shade(Food.Tint, Food.IsHard ? 0.6f : (y * 5 + i * 3) % 7 == 0 ? 0.22f : 0.46f);
        }
        return Bake(pixels, wide, Food.Tall);
    }

    private void Splash(Vector2 at, int count, float strength)
    {
        for (int i = 0; i < count; i++)
            _drops.Add(new Drop { At = at + new Vector2(Dice.Next(-3, 4), Dice.Next(-14, 15)), Way = new Vector2(Dice.Next(-10, 11) / 10f * strength, -strength * (0.6f + Dice.Next(10) / 10f)) });
    }

    private void Pour(float past)
    {
        bool isPouring = IsPressing && _level > JugFull - 3;
        _tilt += ((isPouring ? 1f : 0f) - _tilt) * (1f - MathF.Exp(-past * 0.014f));
        if (isPouring && _tilt > 0.72f)
        {
            float before = _level;
            _level -= past * 0.0172f;
            _splash -= past;
            if (_splash < 0f)
            {
                _splash = 210f;
                Say("glug", (int)(700 + (JugEmpty - _level) * 14), 0.6f);
            }
            if (MathF.Floor(before / 9f) != MathF.Floor(_level / 9f))
                Splash(new Vector2(Middle.X + 4f, 76f + _level), 2, 14f);
        }
        if (IsPressing && _level > JugFull - 3)
        {
            _letGoAt = -1f;
            return;
        }
        if (_letGoAt < 0f)
            _letGoAt = Age;
        if (_level > JugEmpty - 3 || Age - _letGoAt < SettleMs)
            return;
        Finish(_level <= JugFull - 2 ? 0.1f : Near(_level - _goal, 1.5f, 12f));
    }

    private void Hit(float how)
    {
        _sum += how;
        _hitAt = Age;
        _beat++;
        _beatAt = Age + NextBeatMs;
        if (_beat == 1)
        {
            Say("clam_tone", 1500, 0.5f);
            Say("stoneCrack", 1700, 0.55f);
            B.Burst(Middle + new Vector2(56f, 2f), CloudBit.Dot, 4, 9f, new Color(255, 250, 236), 420);
            return;
        }
        Say("dropItemInWater", 1400, 0.6f);
        Splash(Middle + new Vector2(0f, 2f), 4, 22f);
        Finish(_sum / 2f);
    }

    /// <summary>This one is ready: it goes to a side of the board, in pieces.</summary>
    private void Finish(float how)
    {
        Mark(how, Food.How == Handling.Cut ? Middle : Middle + new Vector2(0f, -16f));
        (_phase, _phaseAt) = (Phase.Sweeping, Age);
        Say("shwip", 1300, 0.7f);
        Vector2 heap = new(528f, _which == 0 ? 80f : 126f);
        ReadOnlySpan<int> places = stackalloc int[] { -11, 5, 10, 6, -1, -7, 2, 10, -6, -2 };
        for (int i = 0; i < Morsel.Chunks; i++)
            _heap.Add(new Bit(Food, i, heap + new Vector2(places[i * 2], places[i * 2 + 1])));
    }

    // ------------------------------------------------------------------ drawing
    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float down = (1f - Gone(0f, 320f)) * 140f + Sunk;
        Fill(b, BoardX + 6f, BoardY + 10f + down, KitchenArt.Slab.Width - 6f, KitchenArt.Slab.Height - 4f, Color.Black * 0.22f);
        Put(b, Bits, KitchenArt.Slab, BoardX, BoardY + down);

        float swept = _phase == Phase.Sweeping ? Math.Min(1f, (Age - _phaseAt) / SweepMs) : 1f;
        if (!IsHeapGone)
        {
            int fresh = _phase == Phase.Sweeping ? Morsel.Chunks : 0;
            for (int i = 0; i < _heap.Count; i++)
            {
                Bit bit = _heap[i];
                float t = i < _heap.Count - fresh ? 1f : Ease(swept * 1.35f - (i - _heap.Count + fresh) * 0.07f);
                Vector2 from = Middle + new Vector2((bit.Which - 2) * 12f, 0f), at = Vector2.Lerp(from, bit.At, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 26f);
                if (t > 0f)
                    Chunk(b, bit.Food, bit.Which, at + new Vector2(0f, down), i + (int)(t * 4f), 1f, 1f, 1.5f + 5f * MathF.Sin(t * MathF.PI));
            }
        }
        if (_over < 0f && down < 1f)
        {
            switch (Food.How)
            {
                case Handling.Pour:
                    DrawJug(b);
                    break;
                case Handling.Crack:
                    DrawEggs(b);
                    break;
                default:
                    DrawFood(b);
                    break;
            }
        }
        foreach (Drop drop in _drops)
            Fill(b, drop.At.X, drop.At.Y, 2f, 2f, Shade(Food.Tint, 0.12f) * Math.Clamp((620f - drop.Age) / 200f, 0f, 1f));
        DrawPuffs(b, art);
        if (_over < 0f && Food.How == Handling.Cut && _phase == Phase.Working)
            DrawKnife(b);
    }

    private void DrawFood(SpriteBatch b)
    {
        if (_phase == Phase.Sweeping)
            return;
        float t = _phase == Phase.Coming ? Math.Clamp((Age - _phaseAt) / ComeMs, 0f, 1f) : 1f, high = (1f - t * t) * 120f;
        if (t <= 0f)
            return;
        Vector2 corner = Corner;
        Rectangle filled = Food.Filled;
        int count = _cuts.Count;
        for (int i = 0; i <= count; i++)
        {
            int from = i == 0 ? 0 : (int)_cuts[i - 1].X, to = i == count ? Food.Wide : (int)_cuts[i].X;
            float apart = 0f;
            // every cut opens a gap, and the slices make room for one another
            for (int c = 0; c < count; c++)
                apart += (c < i ? 1.7f : -1.7f) * Gone(_cuts[c].At, 130f);
            float x = corner.X + from + MathF.Round(apart), y = corner.Y - high;
            var part = new Rectangle(from, 0, to - from, Food.Tall);
            if (part.Width <= 0)
                continue;
            Put(b, Food.Texture, part, x + 2f + high * 0.3f, corner.Y + 3f, Color.Black * (0.3f * (1f - high / 200f)));
            Put(b, Food.Texture, part, x, y);
            if (i < count)
                Put(b, _cuts[i].Face, new Rectangle(0, 0, 3, Food.Tall), x + part.Width - 1f, y);
        }
        if (_phase != Phase.Working)
            return;

        // the chalk lines where it has to be cut
        float knife = (_usesKeys || HidesHand ? _knifeX : -999f) - corner.X, beat = 0.5f + 0.5f * MathF.Sin(Age * 0.008f);
        int nearest = NextTo(knife);
        for (int i = 0; i < 3; i++)
        {
            if (_isMarkDone[i])
                continue;
            float x = corner.X + MathF.Round(SeenAt(i));
            bool isOn = i == nearest && Math.Abs(SeenAt(i) - knife) <= 1.7f;
            Color color = isOn ? Gold : Chalk * (i == nearest ? 0.75f + 0.25f * beat : 0.6f);
            for (float y = corner.Y + filled.Top - 7f; y < corner.Y + filled.Bottom + 6f; y += 5f)
            {
                Fill(b, x, y + 1f, 1f, 3f, Night * 0.45f);
                Fill(b, x, y, 1f, 3f, color);
            }
            // a little arrow over each of them
            float top = corner.Y + filled.Top - 13f - (i == nearest ? 1.5f * beat : 0f);
            Fill(b, x - 2f, top, 5f, 1f, color);
            Fill(b, x - 1f, top + 1f, 3f, 1f, color);
            Fill(b, x, top + 2f, 1f, 1f, color);
        }
    }

    /// <summary>How much a point has moved because of the gaps.</summary>
    private float Shift(float x)
    {
        float apart = 0f;
        foreach (Cut cut in _cuts)
            apart += (cut.X < x ? 1.7f : -1.7f) * Gone(cut.At, 130f);
        return apart;
    }

    private void DrawKnife(SpriteBatch b)
    {
        if (!_usesKeys && !HidesHand)
            return;
        float press = 1f - Math.Clamp((Age - _downAt) / 190f, 0f, 1f), high = 6f - 6f * MathF.Sin(press * MathF.PI * 0.5f), x = _knifeX - 6f, y = 58f + 9f * press + Math.Clamp((Hand.Y - 100f) * (_usesKeys ? 0f : 0.12f), -7f, 7f);
        Rectangle knife = KitchenArt.Knife;
        Put(b, Bits, knife, x + 2f + high * 0.8f, y + 1f + high, Color.Black * 0.28f);
        Put(b, Bits, knife, x, y);
        // the light that runs along the edge
        float glint = (Age * 0.05f) % 160f;
        if (glint < 62f)
            Fill(b, x + 7f, y + 6f + glint, 1f, 5f, Color.White * 0.8f);
    }

    private void DrawJug(SpriteBatch b)
    {
        float t = _phase == Phase.Coming ? Math.Clamp((Age - _phaseAt) / ComeMs, 0f, 1f) : 1f, high = (1f - t * t) * 130f, leave = _phase == Phase.Sweeping ? Ease((Age - _phaseAt) / SweepMs) : 0f;
        if (t <= 0f || leave >= 1f)
            return;
        float x = Middle.X - 31f, y = 78f - high - leave * 150f;
        Put(b, Bits, KitchenArt.JugBack, x + 3f, 81f, Color.Black * (0.26f * (1f - high / 160f) * (1f - leave)));
        Put(b, Bits, KitchenArt.JugBack, x, y);
        if (_level < JugEmpty - 0.5f)
        {
            float wave = IsPressing ? MathF.Sin(Age * 0.03f) * 0.8f : MathF.Sin(Age * 0.006f) * 0.3f, top = _level + wave;
            Fill(b, x + 8f, y + top, 38f, JugEmpty + 1f - top, Food.Tint);
            Fill(b, x + 8f, y + top, 38f, 2f, Shade(Food.Tint, 0.45f));
            Fill(b, x + 8f, y + top + 2f, 3f, JugEmpty - 1f - top, Shade(Food.Tint, 0.2f));
            Fill(b, x + 41f, y + top + 2f, 5f, JugEmpty - 1f - top, Shade(Food.Tint, -0.18f));
        }
        Put(b, Bits, KitchenArt.JugFront, x, y);

        // up to here
        float beat = 0.5f + 0.5f * MathF.Sin(Age * 0.008f), goal = y + _goal;
        bool isOn = Math.Abs(_level - _goal) <= 1.5f;
        Fill(b, x + 7f, goal, 40f, 1f, (isOn ? Gold : Color.Lerp(Gold, Chalk, 0.4f)) * (0.6f + 0.4f * beat));
        for (int i = 0; i < 5; i++)
            Fill(b, x - 9f + i - beat * 2f, goal - 4f + i, 1f, 9f - i * 2f, i == 0 ? Night : Gold);

        // the bottle leans over the jug, and what is in it falls
        if (_phase != Phase.Working)
            return;
        Vector2 stand = new(Middle.X + 56f, 92f), over = new(Middle.X + 31f, 52f), at = Vector2.Lerp(stand, over, Ease(_tilt));
        float turn = -1.86f * Ease(_tilt);
        (float sin, float cos) = MathF.SinCos(turn);
        float neck = Food.Tall / 2f - Food.Filled.Top;
        Vector2 mouth = at + new Vector2(neck * sin, -neck * cos);
        if (IsPressing && _tilt > 0.72f && _level > JugFull - 3)
        {
            float bottom = y + _level;
            Fill(b, mouth.X - 1f, mouth.Y, 4f, bottom - mouth.Y, Shade(Food.Tint, -0.1f));
            Fill(b, mouth.X, mouth.Y, 2f, bottom - mouth.Y, Shade(Food.Tint, 0.3f));
            for (float s = (Age * 0.09f) % 11f; s < bottom - mouth.Y; s += 11f)
                Fill(b, mouth.X, mouth.Y + s, 1f, 4f, Color.White * 0.7f);
            Fill(b, mouth.X - 5f, bottom - 1f, 12f, 2f, Shade(Food.Tint, 0.55f));
        }
        Texture2D bottle = Food.Turned(turn);
        float half = bottle.Width / 2f, off = 3f + 3f * _tilt;
        b.Draw(bottle, B.Spot(at.X - half + off * 0.7f, at.Y - half + off), null, Color.Black * 0.28f, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
        b.Draw(bottle, B.Spot(at.X - half, at.Y - half), null, Color.White, 0f, Vector2.Zero, B.Px, SpriteEffects.None, 1f);
    }

    private void DrawEggs(SpriteBatch b)
    {
        float t = _phase == Phase.Coming ? Math.Clamp((Age - _phaseAt) / ComeMs, 0f, 1f) : 1f, leave = _phase == Phase.Sweeping ? Ease((Age - _phaseAt) / SweepMs) : 0f;
        if (t <= 0f || leave >= 1f)
            return;
        float x = Middle.X - 74f, y = 86f + leave * 110f, high = (1f - t * t) * 130f;
        Put(b, Bits, KitchenArt.BowlBack, x + 4f, y + 5f, Color.Black * 0.26f);
        Put(b, Bits, KitchenArt.BowlBack, x, y);
        if (_beat >= 2)
        {
            // it falls and stays at the bottom
            float fall = Math.Clamp((Age - _hitAt) / 260f, 0f, 1f);
            Chunk(b, Food, 0, new Vector2(Middle.X, 58f + (46f + leave * 110f) * fall * fall), 0, 1.3f);
        }
        Put(b, Bits, KitchenArt.BowlFront, x, y);

        // first against the rim, then over the bowl
        Vector2 rest = new(Middle.X + 66f, 48f), rim = new(Middle.X + 66f, 74f), over = new(Middle.X, 48f);
        float since = Age - _hitAt, before = _beatAt - Age;
        Vector2 at;
        float open = 0f;
        if (_beat == 0)
            at = Vector2.Lerp(rest, rim, before < 150f ? Ease(1f - Math.Max(0f, before) / 150f) : 0f);
        else if (_beat == 1)
            at = since < 110f ? Vector2.Lerp(rim, rest, Ease(since / 110f)) : Vector2.Lerp(rest, over, Ease((since - 110f) / 380f));
        else
            (at, open) = (over - new Vector2(0f, leave * 90f), Ease(since / 180f));
        at.Y -= high;
        Rectangle filled = Food.Filled;
        int half = filled.Center.X;
        Vector2 corner = at - new Vector2(filled.Center.X, filled.Center.Y);
        Put(b, Food.Texture, new Rectangle(0, 0, half, Food.Tall), corner.X - open * 17f, corner.Y - open * 4f, Color.White * (1f - leave));
        Put(b, Food.Texture, new Rectangle(half, 0, Food.Wide - half, Food.Tall), corner.X + half + open * 17f, corner.Y - open * 4f, Color.White * (1f - leave));
        if (_beat is 1 or 2)
        {
            // the crack, from side to side
            for (int i = 0; i < filled.Height; i += 4)
            {
                float zig = (i / 4 & 1) == 0 ? 0f : 3f;
                if (open <= 0f)
                    Fill(b, at.X - 2f + zig, at.Y - filled.Height / 2f + i, 2f, 4f, Night * 0.8f);
                else
                {
                    Fill(b, at.X - open * 17f - 2f - zig, at.Y - open * 4f - filled.Height / 2f + i, 2f + zig, 4f, Color.White * (1f - leave));
                    Fill(b, at.X + open * 17f - zig, at.Y - open * 4f - filled.Height / 2f + i, 2f + zig, 4f, Color.White * (1f - leave));
                }
            }
        }
        if (_phase == Phase.Working && _beat < 2 && before < 700f && since > 420f)
            Closing(b, _beat == 0 ? new Vector2(Middle.X + 62f, 98f) : over, Math.Max(0f, Math.Abs(before) - 40f) / 26f, 1.5f);
    }
}
