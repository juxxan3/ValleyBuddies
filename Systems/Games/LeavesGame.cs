using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The leaves come down slowly and their shadow tells where. Whoever stands there catches them: the golden ones are worth
/// three, an acorn on the head takes two away. Now and then the wind changes its mind. What each one catches goes to a heap,
/// and the heap is for jumping into.
/// </summary>
internal sealed class LeavesGame : SeasonGame
{
    private const int Acorn = 4;
    private const double DizzyMs = 850;

    private sealed class Leaf
    {
        public int Kind;                                            // the tree it comes from, the golden one, or an acorn
        public Vector2 To;                                          // the place where it lands
        public float Height, Fall, Phase, Turn;
        public double Landed = -1;
    }

    /// <summary>A leaf that has been caught, on its way to the heap.</summary>
    private readonly record struct Flight(int Kind, Vector2 From, bool Mine, double Born);

    /// <summary>A leaf that jumps out of the heap when somebody falls into it.</summary>
    private readonly record struct Loose(int Kind, Vector2 From, Vector2 Pace, float Spin, double Born);

    private readonly List<Leaf> _leaves = new();
    private readonly List<Flight> _flights = new();
    private Rectangle _field;
    private Vector2 _myHeap, _theirHeap, _goal;
    private readonly List<Loose> _loose = new();
    private double _next, _gust = 7200, _gustAge = -1, _myDizzy, _theirDizzy, _look, _over, _dreams;
    private float _wind, _speed = 4.4f, _wit = 0.75f;
    private Leaf? _chosen;
    private bool _jumped, _landed;

    internal LeavesGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Leaves, who, me, camera)
    {
    }

    internal override double Length => 45000;

    internal override bool IsFree => true;

    internal override bool CanWalk => _myDizzy <= 0;

    internal override bool IsOver => Age >= Length;

    internal override double Finale => 3000;

    private static double Now => Game1.currentGameTime.TotalGameTime.TotalMilliseconds;

    internal override bool FindRoom()
    {
        if (GameRoom.Field(Place, Who, Me.getStandingPosition(), new Point(12, 7), new Point(11, 6), new Point(10, 6), new Point(10, 5), new Point(8, 5)) is not { } room)
            return false;
        _field = new Rectangle(room.X * 64, room.Y * 64, room.Width * 64, room.Height * 64);
        return true;
    }

    internal override Rectangle Floor => new(_field.X / 64, _field.Y / 64, _field.Width / 64, _field.Height / 64);

    internal override void Set()
    {
        float side = Me.getStandingPosition().X <= _field.Center.X ? 1f : -1f, middle = _field.Center.Y;
        PutMe(new Vector2(_field.Center.X - side * 128f, middle), 2);
        Puppet.Put(Who, new Vector2(_field.Center.X + side * 128f, middle), 2);
        _myHeap = new Vector2(_field.Center.X - side * (_field.Width / 2f - 58f), _field.Bottom - 18f);
        _theirHeap = new Vector2(_field.Center.X + side * (_field.Width / 2f - 58f), _field.Bottom - 18f);
        Camera.Look(new Vector2(_field.Center.X, _field.Center.Y - 56f), atOnce: true);
        bool child = Who.Age == NPC.child, teen = Who.Age == NPC.teen;
        _speed = (teen ? 4.6f : child ? 4.4f : 4f) + (Who.Optimism == NPC.positive ? 0.25f : 0f);
        if (Who.Name is "George" or "Evelyn")
            _speed = 3f;
        _wit = child ? 0.62f : 0.72f;
        _next = 0;
    }

    // ------------------------------------------------------------------ playing
    internal override void Play(double ms)
    {
        _next -= ms;
        if (_next <= 0 && Age < Length - 2300)
        {
            Drop();
            _next = MathHelper.Lerp(640f, 330f, (float)(Age / Length)) * Any(0.75f, 1.25f);
        }
        Blow(ms);
        FallAll(ms);
        if (_myDizzy > 0)
        {
            _myDizzy -= ms;
            Me.freezePause = 60;
            Me.forceTimePass = true;
            if (_myDizzy <= 0)
            {
                Me.freezePause = 1;
                Me.forceTimePass = false;
            }
        }
        HoldMe();
        Think(ms);
    }

    private void Drop()
    {
        float dice = (float)Dice.NextDouble();
        int kind = dice < 0.1f ? GameInk.GoldenLeaf : dice < 0.24f && Age > 5000 ? Acorn : Dice.Next(GameInk.GoldenLeaf);
        _leaves.Add(new Leaf
        {
            Kind = kind,
            To = new Vector2(Any(_field.Left + 40f, _field.Right - 40f), Any(_field.Top + 44f, _field.Bottom - 40f)),
            Height = kind == Acorn ? 640f : 560f,
            Fall = kind == Acorn ? 0.52f : kind == GameInk.GoldenLeaf ? 0.215f : Any(0.15f, 0.19f),
            Phase = Any(0f, 6.28f),
            Turn = Any(0.004f, 0.007f)
        });
    }

    /// <summary>A gust takes everything that is in the air to one side.</summary>
    private void Blow(double ms)
    {
        if (_gustAge >= 0)
        {
            _gustAge += ms;
            float t = (float)(_gustAge / 1300);
            if (t >= 1f)
            {
                _gustAge = -1;
                _gust = Any(7500f, 11500f);
                return;
            }
            float push = _wind * MathF.Sin(t * MathF.PI) * (float)ms;
            foreach (Leaf leaf in _leaves)
            {
                if (leaf.Landed < 0 && leaf.Kind != Acorn)
                    leaf.To.X = Math.Clamp(leaf.To.X + push, _field.Left + 20f, _field.Right - 20f);
            }
            return;
        }
        _gust -= ms;
        if (_gust > 0)
            return;
        _gustAge = 0;
        _wind = Any(0.15f, 0.24f) * (Chance(0.5f) ? 1f : -1f);
        Say("wind", 1200, 0.9f);
        Say("leafrustle", 900);
    }

    private void FallAll(double ms)
    {
        Vector2 me = MyFeet, them = TheirFeet;
        for (int i = _leaves.Count - 1; i >= 0; i--)
        {
            Leaf leaf = _leaves[i];
            if (leaf.Landed >= 0)
            {
                if (Now - leaf.Landed > 2600)
                    _leaves.RemoveAt(i);
                continue;
            }
            leaf.Height -= leaf.Fall * (float)ms;
            if (leaf.Height < (leaf.Kind == Acorn ? 78f : 92f))
            {
                float mine = Far(leaf.To, me), theirs = Far(leaf.To, them), near = leaf.Kind == Acorn ? 34f : 52f;
                if (Math.Min(mine, theirs) < near)
                {
                    Catch(leaf, mine <= theirs);
                    _leaves.RemoveAt(i);
                    continue;
                }
            }
            if (leaf.Height > 0f)
                continue;
            leaf.Height = 0f;
            leaf.Landed = Now;
            if (leaf.Kind == Acorn)
                Say("woodyStep", 1500, 0.4f);
        }
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            if (Now - _flights[i].Born > 460)
                _flights.RemoveAt(i);
        }
    }

    private static float Far(Vector2 a, Vector2 b) => new Vector2(a.X - b.X, (a.Y - b.Y) * 1.25f).Length();

    private void Catch(Leaf leaf, bool mine)
    {
        Vector2 at = leaf.To - new Vector2(0f, Math.Max(30f, leaf.Height));
        if (leaf.Kind == Acorn)
        {
            if (mine)
            {
                Mine = Math.Max(0, Mine - 2);
                _myDizzy = DizzyMs;
                Rumble.rumbleAndFade(0.6f, 240f);
            }
            else
            {
                Theirs = Math.Max(0, Theirs - 2);
                _theirDizzy = DizzyMs;
                Puppet.Stay(Who, 2);
                if (!Who.IsEmoting)
                    Who.doEmote(28);
                if (Chance(0.6f))
                    Line("leaves.acorn", 3);
            }
            Say("clubhit", 1700, 0.8f);
            return;
        }
        bool gold = leaf.Kind == GameInk.GoldenLeaf;
        int worth = gold ? 3 : 1;
        if (mine)
            Mine += worth;
        else
            Theirs += worth;
        _flights.Add(new Flight(leaf.Kind, at, mine, Now));
        if (!mine)
            _dreams = Any(120f, 420f) + (Theirs > Mine + 4 ? 260f : 0f);    // they look at it for a moment, longer when they are winning
        if (mine)
            SkyTune.Sing(gold ? 12 : Scale[Mine % Scale.Length], gold ? 1f : 0.55f);
        else
            Say("leafrustle", 1500, 0.35f);
        if (gold)
        {
            LittleThings.Sparkles(Place, at, 5, new Color(255, 230, 140), 30f);
            if (!mine && !Who.IsEmoting)
                Who.doEmote(32);
        }
    }

    private static readonly int[] Scale = { -5, -3, 0, 2, 4, 7, 4, 2 };

    /// <summary>The leaves only fall in the field, so there is nothing to look for outside of it.</summary>
    private void HoldMe()
    {
        Vector2 feet = MyFeet;
        var to = new Vector2(Math.Clamp(feet.X, _field.Left + 6f, _field.Right - 6f), Math.Clamp(feet.Y, _field.Top + 14f, _field.Bottom - 6f));
        if (to != feet)
            Me.Position += to - feet;
    }

    // ------------------------------------------------------------------ the companion
    private void Think(double ms)
    {
        if (_theirDizzy > 0)
        {
            _theirDizzy -= ms;
            return;
        }
        if (_dreams > 0)
        {
            _dreams -= ms;
            Puppet.Stay(Who, 2);
            return;
        }
        _look -= ms;
        Vector2 feet = TheirFeet;
        if (_look <= 0 || _chosen is { Landed: >= 0 } || _chosen != null && !_leaves.Contains(_chosen))
        {
            _look = Any(240f, 420f);
            _chosen = Choose(feet);
        }
        if (_chosen != null)
            _goal = _chosen.To;

        // an acorn over the head: out of there, when they see it
        foreach (Leaf leaf in _leaves)
        {
            if (leaf.Kind != Acorn || leaf.Landed >= 0 || leaf.Height > 330f || Far(leaf.To, feet) > 62f || leaf.Phase > 6.28f * _wit)
                continue;
            Vector2 away = feet - leaf.To;
            _goal = feet + (away.LengthSquared() < 4f ? new Vector2(1f, 0f) : Vector2.Normalize(away)) * 80f;
            break;
        }
        _goal = new Vector2(Math.Clamp(_goal.X, _field.Left + 20f, _field.Right - 20f), Math.Clamp(_goal.Y, _field.Top + 20f, _field.Bottom - 14f));
        // whoever is behind runs a little more, and whoever is ahead does not need to
        Puppet.Walk(Who, _goal, _speed * (1f - Math.Clamp(Theirs - Mine, -8, 8) * 0.022f));
    }

    /// <summary>The leaf that is worth more and can still be reached; not always the best one, for they are not a machine.</summary>
    private Leaf? Choose(Vector2 feet)
    {
        Leaf? best = null;
        float most = 0f, me = _speed * 0.06f;
        foreach (Leaf leaf in _leaves)
        {
            if (leaf.Kind == Acorn || leaf.Landed >= 0)
                continue;
            float far = Far(leaf.To, feet), arrives = far / me, falls = (leaf.Height - 70f) / leaf.Fall;
            if (arrives > falls + 160f)
                continue;
            float worth = (leaf.Kind == GameInk.GoldenLeaf ? 3f : 1f) / (0.5f + far / 160f + falls / 2600f) * Any(_wit, 1.15f);
            if (Far(leaf.To, MyFeet) < far * 0.6f)
                worth *= 0.55f;                                     // that one is already yours
            if (worth > most)
                (best, most) = (leaf, worth);
        }
        return best;
    }

    // ------------------------------------------------------------------ the jump into the heap
    internal override void End()
    {
        _over = 0;
        _myDizzy = _theirDizzy = _dreams = 0;
        foreach (Leaf leaf in _leaves)
        {
            if (leaf.Landed < 0)
                leaf.Landed = Now;
        }
        Stand(Me, 2);
        Puppet.Stay(Who, 2);
        Say("leafrustle", 1000);
    }

    private Vector2 Heart => new(_field.Center.X, _field.Center.Y + 26f);

    internal override void Rest(double ms, bool over)
    {
        if (!over)
            return;
        double before = _over;
        _over += ms;
        bool At(double when) => before < when && _over >= when;
        Vector2 middle = Heart;
        float side = _myHeap.X < _theirHeap.X ? -1f : 1f;
        if (_over < 760)
        {
            // both to the sides of the great heap
            Vector2 mine = middle + new Vector2(side * Beside, -4f), now = MyFeet;
            Me.Position += (mine - now) * (1f - MathF.Exp(-0.009f * (float)ms));
            Me.faceDirection(side < 0f ? 1 : 3);
            Puppet.Walk(Who, middle + new Vector2(-side * Beside, -4f), 7f, side < 0f ? 3 : 1);
        }
        if (At(780))
        {
            _jumped = true;
            Say("dwop", 1500);
            Me.jumpWithoutSound(9f);
            Who.jumpWithoutSound(9f);
        }
        if (_jumped && !_landed)
        {
            float t = (float)Math.Clamp((_over - 780) / 520, 0, 1);
            var at = new Vector2(MathHelper.Lerp(Beside, Inside, t), MathHelper.Lerp(-4f, -Deep, t));
            Me.Position += middle + new Vector2(side * at.X, at.Y) - MyFeet;
            Puppet.Put(Who, middle + new Vector2(-side * at.X, at.Y), side < 0f ? 3 : 1);
        }
        if (!At(1310))
            return;
        _landed = true;
        Scatter(middle - new Vector2(0f, 76f), 40);
        Say("leafrustle", 700);
        Say("grassyStep", 900);
        Cheer(Me);
        Puppet.Put(Who, middle + new Vector2(-side * Inside, -Deep), 2);
        if (!Who.IsEmoting)
            Who.doEmote(32);
    }

    /// <summary>From where they jump, and where they end: in the middle of the heap, with only the head and the arms out of it.</summary>
    private const float Beside = 156f, Inside = 38f, Deep = 84f;

    private void Scatter(Vector2 at, int many)
    {
        for (int i = 0; i < many; i++)
            _loose.Add(new Loose(Chance(0.12f) ? GameInk.GoldenLeaf : Dice.Next(GameInk.GoldenLeaf), at + new Vector2(Any(-90f, 90f), Any(-14f, 14f)), new Vector2(Any(-0.24f, 0.24f), Any(-0.62f, -0.24f)), Any(-0.01f, 0.01f), Now));
    }

    internal override void Clear()
    {
        if (_landed)
            LittleThings.LeafBurst(Place, Heart - new Vector2(0f, 30f), 14);
        _leaves.Clear();
        _flights.Clear();
        _loose.Clear();
    }

    // ------------------------------------------------------------------ how it is seen
    private static int SizeOf(int points) => Math.Clamp(points / 5, 0, 5);

    internal override void DrawWorld(SpriteBatch b, double now)
    {
        float slant = _gustAge >= 0 ? _wind * 2.2f * MathF.Sin((float)(_gustAge / 1300) * MathF.PI) : 0f;
        foreach (Leaf leaf in _leaves)
        {
            float height = leaf.Height, near = 1f - Math.Clamp(height / 560f, 0f, 1f), sway = MathF.Sin((float)now * 0.0021f + leaf.Phase) * 30f * Math.Clamp(height / 190f, 0f, 1f);
            float gone = leaf.Landed >= 0 ? (float)Math.Clamp((now - leaf.Landed - 1600) / 1000, 0, 1) : 0f;
            Vector2 ground = leaf.To + new Vector2(sway, 0f);
            if (leaf.Kind == Acorn)
            {
                // a shadow that grows fast: better not to be there
                Shadow(b, leaf.To, 1.4f + 2f * near, (0.45f + 0.5f * near) * (1f - gone));
                if (leaf.Landed < 0)
                    Ring(b, leaf.To, 36f - 12f * near, new Color(255, 84, 70) * (0.25f + 0.6f * near), 4, 0.000005f, 16);
                GameInk.Draw(b, GameInk.Toy.Acorn, 0, Local(leaf.To - new Vector2(0f, height + 10f)), Color.White * (1f - gone), 3f, leaf.Landed >= 0 ? leaf.Phase : (float)now * 0.012f, DepthOf(leaf.To.Y, height > 90f ? 90f : 6f));
                continue;
            }
            bool gold = leaf.Kind == GameInk.GoldenLeaf;
            if (leaf.Landed < 0)
            {
                Shadow(b, leaf.To, 1.6f + 1.8f * near, 0.3f + 0.55f * near);
                if (gold)
                    Ring(b, leaf.To, 30f + 5f * MathF.Sin((float)now * 0.008f), new Color(255, 214, 84) * (0.35f + 0.5f * near), 4, 0.000005f, 16);
            }
            int turn = leaf.Landed >= 0 ? 0 : (int)(now * leaf.Turn + leaf.Phase) % GameInk.LeafTurns;
            float tilt = leaf.Landed >= 0 ? leaf.Phase : MathF.Sin((float)now * 0.0021f + leaf.Phase + 1.2f) * 0.5f + slant;
            GameInk.Draw(b, GameInk.Toy.Leaf, turn, Local(ground - new Vector2(0f, height + (leaf.Landed >= 0 ? 0f : 12f))), Color.White * (1f - gone), gold ? 4f : 3f, tilt, leaf.Landed >= 0 ? 0.000009f : DepthOf(leaf.To.Y, height > 70f ? 110f : 20f), leaf.Kind);
        }

        if (_over <= 0 || !IsOver)
        {
            Heap(b, _myHeap, Mine, now);
            Heap(b, _theirHeap, Theirs, now);
            return;
        }
        // the two heaps become one
        float together = (float)Math.Clamp(_over / 620, 0, 1), ease = together * together * (3f - 2f * together);
        if (together < 1f)
        {
            for (int i = 0; i < 22; i++)
            {
                bool mine = i % 2 == 0;
                float t = Math.Clamp(together * 1.5f - i / 22f * 0.5f, 0f, 1f);
                Vector2 at = Vector2.Lerp(mine ? _myHeap : _theirHeap, Heart, t) - new Vector2(0f, 20f + 150f * 4f * t * (1f - t) * (0.5f + i % 5 * 0.14f));
                GameInk.Draw(b, GameInk.Toy.Leaf, (int)(now * 0.012 + i) % 4, Local(at), Color.White, 3f, (float)now * 0.006f + i, 0.95f, i % 3);
            }
        }
        if (ease <= 0.3f)
            return;
        // it sinks and comes back when they fall into it
        float fall = _landed ? (float)(_over - 1310) : 9999f, squash = fall < 420f ? 1f - 0.16f * MathF.Sin(fall / 420f * MathF.PI) : 1f;
        Rectangle source = GameInk.Source(GameInk.Toy.Heap, Math.Min(5, (int)(ease * 5.9f)));
        Vector2 foot = Local(Heart + new Vector2(0f, 22f));
        Shadow(b, Heart + new Vector2(0f, 18f), 11f, 0.35f);
        b.Draw(GameInk.Of(GameInk.Toy.Heap), new Vector2(MathF.Round(foot.X), MathF.Round(foot.Y)), source, Color.White, 0f, new Vector2(source.Width / 2f, GameInk.HeapFoot), new Vector2(GameInk.HeapScale * (2f - squash), GameInk.HeapScale * squash), SpriteEffects.None, DepthOf(Heart.Y, 26f));
    }

    private void Heap(SpriteBatch b, Vector2 at, int points, double now)
    {
        if (points <= 0)
            return;
        double last = -9999;
        foreach (Flight flight in _flights)
        {
            if (Vector2.DistanceSquared(flight.Mine ? _myHeap : _theirHeap, at) < 1f)
                last = Math.Max(last, flight.Born);
        }
        float hop = now - last is > 380 and < 460 ? 4f : 0f;
        Shadow(b, at + new Vector2(0f, 2f), 4f + SizeOf(points) * 1.3f, 0.35f);
        float below = (GameInk.Source(GameInk.Toy.Heap).Height - GameInk.HeapFoot) * GameInk.HeapScale;
        GameInk.Stand(b, GameInk.Toy.Heap, SizeOf(points), Local(at + new Vector2(0f, 6f + below - hop)), Color.White, GameInk.HeapScale, DepthOf(at.Y, 4f));
    }

    internal override void DrawAbove(SpriteBatch b, double now)
    {
        foreach (Flight flight in _flights)
        {
            float t = (float)Math.Clamp((now - flight.Born) / 460, 0, 1);
            Vector2 at = Vector2.Lerp(flight.From, (flight.Mine ? _myHeap : _theirHeap) - new Vector2(0f, 24f), t) - new Vector2(0f, 90f * 4f * t * (1f - t));
            GameInk.Draw(b, GameInk.Toy.Leaf, (int)(now * 0.014) % 4, Local(at), Color.White, 3f, t * 5f, 1f, flight.Kind);
        }
        for (int i = _loose.Count - 1; i >= 0; i--)
        {
            Loose leaf = _loose[i];
            float age = (float)(now - leaf.Born);
            if (age > 2100f)
            {
                _loose.RemoveAt(i);
                continue;
            }
            // up at once, and then down as leaves do, from side to side
            float slow = 420f * (1f - MathF.Exp(-age / 420f));
            Vector2 at = leaf.From + leaf.Pace * slow * 1.5f + new Vector2(MathF.Sin(age * 0.004f + i) * Math.Min(26f, age * 0.03f), age * age * 0.00006f);
            GameInk.Draw(b, GameInk.Toy.Leaf, (int)(age * 0.008f + i) % GameInk.LeafTurns, Local(at), Color.White * Math.Min(1f, (2100f - age) / 500f), 3f, leaf.Spin * age, 1f, leaf.Kind);
        }
        if (_gustAge >= 0)
            Wind(b);
        if (_myDizzy > 0)
            Dizzy(b, MyHead, now);
        if (_theirDizzy > 0)
            Dizzy(b, TheirHead, now);
    }

    /// <summary>The wind itself: long strokes that curl at the end.</summary>
    private void Wind(SpriteBatch b)
    {
        float t = (float)(_gustAge / 1300), strength = MathF.Sin(t * MathF.PI) * 0.75f, way = Math.Sign(_wind);
        for (int i = 0; i < 7; i++)
        {
            float lag = i * 0.07f, along = Math.Clamp((t - lag) * 1.5f, 0f, 1.2f);
            float y = _field.Top - 90f + i * (_field.Height + 90f) / 7f, start = way > 0f ? _field.Left - 180f : _field.Right + 180f;
            for (int k = 0; k < 30; k++)
            {
                float back = along - k * 0.011f;
                if (back is <= 0f or > 1.1f)
                    continue;
                var at = Local(new Vector2(start + way * back * (_field.Width + 420f), y + MathF.Sin(back * 7f + i) * 16f));
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X / 4 * 4, (int)at.Y / 4 * 4, 8, 4), Color.White * (strength * (1f - k / 30f)));
            }
        }
    }

    private static void Dizzy(SpriteBatch b, Vector2 head, double now)
    {
        Vector2 at = Local(head) - new Vector2(0f, 14f);
        for (int i = 0; i < 4; i++)
        {
            float way = (float)now * 0.009f + i * MathF.Tau / 4f;
            CloudBits.Draw(b, i % 2 == 0 ? CloudBit.Star : CloudBit.Sparkle, at + new Vector2(MathF.Cos(way) * 34f, MathF.Sin(way) * 11f), Color.White, 3f);
        }
    }
}
