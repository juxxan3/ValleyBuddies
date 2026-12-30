using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// v13.4.0 One tower of pancakes for the two of them. A small cloud carries each pancake from one side to the other, and it falls when
/// it is touched. The tower stands while the weight over each pancake stays on it, as a real one does. Whoever makes it fall loses.
/// </summary>
internal sealed class PancakeGame : TableGame
{
    private const int LetGo = 100;
    private const string Sheet = "assets/evening/pancakes.png", Record = "juxxan3.ValleyBuddies/pancakes.tallest";
    private const float Center = 158f, Plate = 149f, Half = 21f, PlateHalf = 30f, Hang = 50f, Far = 46f;
    private const double FallMs = 330, CrashMs = 1300;

    /// <summary>With a tower like this one, there are pancakes left for tomorrow.</summary>
    private const int Feast = 12;

    private static readonly Rectangle Honey = new(48, 0, 46, 16), Butter = new(48, 18, 14, 9), Dish = new(0, 44, 74, 14), Carrier = new(0, 60, 44, 26), Startled = new(46, 60, 44, 26);

    /// <summary>How steady the hand of each one is.</summary>
    private static readonly Dictionary<string, float> Hands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Harvey"] = 0.92f, ["Maru"] = 0.90f, ["Robin"] = 0.88f, ["Leah"] = 0.86f, ["Emily"] = 0.84f, ["Penny"] = 0.76f, ["Elliott"] = 0.72f, ["Haley"] = 0.66f, ["Sebastian"] = 0.66f,
        ["Alex"] = 0.56f, ["Abigail"] = 0.54f, ["Krobus"] = 0.50f, ["Shane"] = 0.44f, ["Sam"] = 0.38f
    };

    private sealed class Cake
    {
        public float X, Y, Turn, PushX, PushY, Spin;
        public int By, Look;
        public bool IsPerfect;
        public double LandedAt = -9999;
    }

    private readonly List<Cake> _tower = new(), _flying = new();
    private readonly int[] _points = new int[2];
    private readonly float _hand;
    private Cake? _falling;
    private double _dropAt, _crashAt = -1, _last;
    private float _phase, _before, _thick = 6f, _shake;
    private float? _aim;
    private int _loser, _tallest, _most;
    private bool _hasPlate;

    internal PancakeGame(NPC who) : base(who, "pancakes")
    {
        _hand = Hands.GetValueOrDefault(who.Name, 0.64f);
        if (Me.modData.TryGetValue(Record, out string? kept))
            _ = int.TryParse(kept, NumberStyles.Integer, CultureInfo.InvariantCulture, out _tallest);
        Begin(first: true);
    }

    protected override string TokenOf(int who) => who == You ? "(O)211" : "(O)340";

    protected override int Score(int who) => _points[who];

    protected override void Deal()
    {
        _tower.Clear();
        _flying.Clear();
        (_points[You], _points[They], _falling, _aim, _crashAt, _most) = (0, 0, null, null, -1, 0);
    }

    protected override void Offer(List<int> things)
    {
        if (_falling == null && _crashAt < 0)
            things.Add(LetGo);
    }

    protected override Rectangle PieceBox(int id) => Box(82, 22, 154, 140);

    protected override void Touch(int id) => Drop();

    // ------------------------------------------------------------------ the pancake that swings
    private float Swing => MathF.Sin(_phase) * Far;

    /// <summary>How far to one side a pancake holds what it has on top: the honey helps.</summary>
    private float Holds(int which) => _tower[which].IsPerfect ? Half * 1.25f : Half;

    private float TopY => Plate - _tower.Count * _thick;

    private void Drop()
    {
        if (_falling != null || _crashAt >= 0)
            return;
        _falling = new Cake { X = Swing, Y = Hang, By = Turn, Look = Dice.Next(3) };
        (_dropAt, _aim) = (Age, null);
        Wait();
        Game1.playSound("shwip");
        Connect();
    }

    protected override void PlayTheirs()
    {
        // where the tower suffers the least, and then the hand shakes a little
        float top = _tower.Count > 0 ? _tower[^1].X : 0f, best = top, least = float.MaxValue;
        for (float x = top - 12f; x <= top + 12f; x += 1.5f)
        {
            float cost = Danger(x) + MathF.Abs(x - top) * 0.018f;
            if (cost < least)
                (least, best) = (cost, x);
        }
        float shake = 5f + (1f - _hand) * 10f + _tower.Count * 0.4f;
        _aim = Math.Clamp(best + (float)(Dice.NextDouble() + Dice.NextDouble() + Dice.NextDouble() - 1.5) * shake, -Far * 0.96f, Far * 0.96f);
    }

    protected override void Step()
    {
        float ms = (float)Math.Clamp(Age - _last, 0, 50);
        _last = Age;
        if (_falling == null)
            _phase += ms / Math.Max(1650f, 2900f - _tower.Count * 70f) * MathF.Tau;
        float now = Swing;
        if (Turn == They && _aim is { } aim && Winner < 0 && (_before - aim) * (now - aim) <= 0f)
            Drop();
        _before = now;
        _shake *= MathF.Exp(-ms * 0.0022f);
        // the higher it is, the flatter the pancakes at the bottom
        _thick += (Math.Min(6f, 72f / Math.Max(1, _tower.Count)) - _thick) * Math.Min(1f, ms * 0.008f);
        foreach (Cake cake in _flying)
        {
            float s = ms / 1000f;
            cake.X += cake.PushX * s;
            cake.Y += cake.PushY * s;
            cake.PushY += 340f * s;
            cake.Turn += cake.Spin * s;
        }
        if (_falling is { } falling && Age - _dropAt >= FallMs)
            Land(falling);
        if (_crashAt < 0 || Winner >= 0 || Age - _crashAt < CrashMs)
            return;
        EndGame(1 - _loser);
        if (_most < Feast || _hasPlate)
            return;
        // once each night
        _hasPlate = true;
        ToTheBag(ItemRegistry.Create("(O)211", 2));
    }

    // ------------------------------------------------------------------ the tower
    /// <summary>How near it is to falling with one more pancake there. With one or more, it falls.</summary>
    private float Danger(float? next = null)
    {
        float sum = next ?? 0f, worst = 0f;
        int over = next != null ? 1 : 0;
        for (int i = _tower.Count - 1; i >= 0; i--)
        {
            if (over > 0)
                worst = Math.Max(worst, MathF.Abs(sum / over - _tower[i].X) / Holds(i));
            (sum, over) = (sum + _tower[i].X, over + 1);
        }
        return over > 0 ? Math.Max(worst, MathF.Abs(sum / over) / PlateHalf) : 0f;
    }

    /// <summary>The lowest pancake that does not hold what it has on top, and to which side it all goes; nothing if it stands.</summary>
    private (int From, float Side)? Breaks()
    {
        (int, float)? found = null;
        float sum = 0f;
        for (int i = _tower.Count - 1; i >= 0; i--)
        {
            int over = _tower.Count - 1 - i;
            if (over > 0 && MathF.Abs(sum / over - _tower[i].X) > Holds(i))
                found = (i + 1, MathF.Sign(sum / over - _tower[i].X));
            sum += _tower[i].X;
        }
        return _tower.Count > 0 && MathF.Abs(sum / _tower.Count) > PlateHalf ? (0, MathF.Sign(sum)) : found;
    }

    private void Land(Cake cake)
    {
        _falling = null;
        float under = _tower.Count > 0 ? _tower[^1].X : 0f, off = cake.X - under;
        if (MathF.Abs(off) > (_tower.Count > 0 ? Holds(_tower.Count - 1) : PlateHalf) * 0.98f)
        {
            // it has only touched the edge: that pancake goes to the floor, and the game is over too
            cake.Y = TopY;
            _tower.Add(cake);
            Topple(_tower.Count - 1, MathF.Sign(off), cake.By);
            return;
        }
        (cake.LandedAt, cake.IsPerfect) = (Age, _tower.Count > 0 && MathF.Abs(off) < 2.8f);
        if (cake.IsPerfect)
            cake.X = under;
        _tower.Add(cake);
        _most = Math.Max(_most, _tower.Count);
        _shake = Math.Max(_shake, MathF.Abs(off) / Half);
        if (Breaks() is var (from, side))
        {
            Topple(from, side, cake.By);
            return;
        }
        _points[cake.By] += 1;
        Game1.playSound(cake.IsPerfect ? "coin" : "woodyStep");
        if (cake.IsPerfect)
            Burst(Spot(Center + cake.X, TopY), CloudBit.Star, 6, 20f);
        if (_tower.Count > _tallest)
        {
            _tallest = _tower.Count;
            Me.modData[Record] = _tallest.ToString(CultureInfo.InvariantCulture);
        }
        if (Danger() > 0.7f)
            Remark("lean", CloudIcons.Special);
        else
            Remark(cake.By == You ? "yours" : "mine", CloudIcons.Happy);
        Pass();
    }

    private void Topple(int from, float side, int by)
    {
        for (int i = from; i < _tower.Count; i++)
        {
            Cake cake = _tower[i];
            cake.Y = Plate - i * _thick;
            cake.PushX = side * (24f + (i - from) * 7f + (float)Dice.NextDouble() * 14f);
            cake.PushY = -(12f + (float)Dice.NextDouble() * 46f);
            cake.Spin = side * (1.2f + (float)Dice.NextDouble() * 3f);
            _flying.Add(cake);
        }
        _tower.RemoveRange(from, _tower.Count - from);
        (_crashAt, _loser, _shake) = (Age, by, 1f);
        Wait();
        Game1.playSound("dwop");
        Game1.playSound("slosh");
        Burst(Spot(Center, TopY), CloudBit.Puff, 7, 26f);
        Speak(by == You ? "crash" : "ouch", CloudIcons.Special, CloudMood.Shiny);
        Connect();
    }

    // ------------------------------------------------------------------ how it is seen
    private void Lay(SpriteBatch b, Rectangle piece, float x, float y, float wide = 1f, float tall = 1f, float turn = 0f) =>
        b.Draw(WardrobeModule.Art(Sheet), Whole(Spot(x, y)), piece, Color.White, turn, new Vector2(piece.Width / 2f, 5f), new Vector2(Px * wide, Px * tall), SpriteEffects.None, 1f);

    private void DrawCake(SpriteBatch b, Cake cake, float x, float y, float wide = 1f, float tall = 1f)
    {
        Lay(b, new Rectangle(0, cake.Look * 14, 46, 13), x, y, wide, tall, cake.Turn);
        if (cake.IsPerfect)
            Lay(b, Honey, x, y, wide, tall, cake.Turn);
    }

    protected override void DrawGame(SpriteBatch b)
    {
        Fill(b, Center - 34f, Plate + 11f, 68f, 3f, Color.Black * 0.25f);
        Lay(b, Dish, Center, Plate + 4f);
        float danger = Danger(), sway = MathF.Sin((float)Age * 0.0042f) * danger * danger * 3f + MathF.Sin((float)Age * 0.021f) * _shake * 1.6f;
        for (int i = 0; i < _tower.Count; i++)
        {
            Cake cake = _tower[i];
            float squash = MathF.Sin(Math.Clamp((float)(Age - cake.LandedAt) / 260f, 0f, 1f) * MathF.PI);
            DrawCake(b, cake, Center + cake.X + sway * i / Math.Max(1f, _tower.Count - 1), Plate - i * _thick, 1f + squash * 0.10f, 1f - squash * 0.22f);
        }
        if (_tower.Count > 0)
            Lay(b, Butter, Center + _tower[^1].X + sway, TopY + _thick - 1f);
        foreach (Cake cake in _flying)
            DrawCake(b, cake, Center + cake.X, cake.Y);
        DrawCarrier(b);
        DrawCaption(b, Winner >= 0 && _hasPlate && _most >= Feast ? I18n.Get("pancakes.plate") : I18n.Get("pancakes.tall", new { count = _tower.Count, best = _tallest }));
    }

    /// <summary>The cloud brings the next one, and looks at it when it falls.</summary>
    private void DrawCarrier(SpriteBatch b)
    {
        if (Winner >= 0)
            return;
        float x = Center + Swing, y = Hang - 26f + MathF.Sin((float)Age * 0.005f) * 1.5f;
        if (_falling is { } cake)
        {
            float t = Math.Clamp((float)((Age - _dropAt) / FallMs), 0f, 1f);
            DrawCake(b, cake, Center + cake.X, MathHelper.Lerp(Hang, TopY, t * t));
        }
        else if (_crashAt < 0)
        {
            Fill(b, x - 13f, TopY + _thick - 2f, 26f, 1.5f, Color.Black * 0.28f);
            for (int side = -1; side < 2; side += 2)
                Fill(b, x + side * 11f, y + 14f, 1f, Hang - y - 12f, new Color(236, 242, 255) * 0.9f);
            Lay(b, new Rectangle(0, 0, 46, 13), x, Hang);
        }
        Lay(b, _falling != null || _crashAt >= 0 ? Startled : Carrier, x, y - 4f);
    }
}
