using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// Snowballs in winter and water balloons in summer. Each one behind a wall that breaks piece by piece: the balls fly in a bow,
/// so they can be thrown over it, and a shadow tells where they are going to fall. The first with five on them loses, and they
/// end up as a snowman, or soaked and with a fish on the head.
/// </summary>
internal sealed class DuelGame : SeasonGame
{
    private enum Mood { Hide, Peek, Lean, Throw, Back, Dodge }

    private const int Lives = 5, BlockDeep = 52, BlockHalf = 44;
    private const double CoolMs = 430, PlantMs = 170, SafeMs = 720;
    private const float Reach = 780f, HandHeight = 58f;

    private sealed class Ball
    {
        public Vector2 From, To;
        public double Age, Ms;
        public float Peak, First;
        public bool Mine, Over;
        public Color Tone;
        public Vector2 Last;

        public float T => (float)Math.Clamp(Age / Ms, 0, 1);
        public Vector2 Ground => Vector2.Lerp(From, To, T);
        public float Height => First * (1f - T) + Peak * 4f * T * (1f - T);
    }

    /// <summary>A piece of a wall: it loses its shape with the first, the third and the fifth hit.</summary>
    private sealed class Block
    {
        public Vector2 At;                                          // the middle of the ground it covers
        public bool Mine;
        public int Hits;
        public double Shaken = -9999;

        public int State => Hits >= 5 ? 3 : Hits >= 3 ? 2 : Hits >= 1 ? 1 : 0;
        public float Height => State switch { 0 => 58f, 1 => 46f, 2 => 28f, _ => 9f };
    }

    private readonly record struct Splat(Vector2 At, double Born, float Scale, bool Flip);

    private static readonly Color[] Party = { new(255, 92, 120), new(255, 198, 62), new(92, 176, 255), new(118, 218, 110), new(255, 142, 72), new(196, 128, 255) };

    private readonly List<Ball> _balls = new();
    private readonly List<Block> _blocks = new();
    private readonly List<Splat> _splats = new();
    private readonly List<Splat> _bursts = new();

    private Rectangle _field;                                       // in pixels of the world
    private float _side;                                            // 1 when the farmer is at the left
    private Vector2 _myHome, _theirHome;
    private double _cool, _plant, _mySafe = -9999, _theirSafe = -9999, _age;
    private int _throwFacing;

    // the companion
    private Mood _mood;
    private double _moodAge, _moodMs, _think;
    private Vector2 _goal, _aim, _myPace, _myLast;
    private float _aimBad = 62f, _speed = 4.2f, _patience = 1f, _peekSide = 1f;

    internal DuelGame(GameKind kind, NPC who, Farmer me, GameCamera camera)
        : base(kind, who, me, camera)
    {
    }

    private bool IsWater => Kind == GameKind.Water;

    internal override double Length => 90000;

    internal override bool IsFree => true;

    /// <summary>On a phone, a finger on this side of the field walks, and on the other side it throws.</summary>
    internal override bool WalksTo(Vector2 world) => (world.X - _field.Center.X) * _side < -30f;

    internal override bool IsOver => Mine >= Lives || Theirs >= Lives || Age >= Length;

    /// <summary>Of the duels only the victories are remembered.</summary>
    internal override int Mark => Mine > Theirs ? 1 : 0;

    internal override double Finale => 2300;

    internal override bool HasPointer => true;

    internal override bool FindRoom()
    {
        if (GameRoom.Field(Place, Who, Me.getStandingPosition(), new Point(13, 5), new Point(12, 5), new Point(11, 5), new Point(12, 4), new Point(10, 4)) is not { } room)
            return false;
        _field = new Rectangle(room.X * 64, room.Y * 64, room.Width * 64, room.Height * 64);
        return true;
    }

    internal override Rectangle Floor => new(_field.X / 64, _field.Y / 64, _field.Width / 64, _field.Height / 64);

    internal override void Set()
    {
        _side = Me.getStandingPosition().X <= _field.Center.X ? 1f : -1f;
        float middle = _field.Center.Y + 6f, edge = _field.Width / 2f;
        _myHome = new Vector2(_field.Center.X - _side * (edge - 62f), middle);
        _theirHome = new Vector2(_field.Center.X + _side * (edge - 62f), middle);
        _blocks.Clear();
        foreach (bool mine in new[] { true, false })
        {
            float x = (mine ? _myHome.X : _theirHome.X) + (mine ? _side : -_side) * 104f;
            _blocks.Add(new Block { At = new Vector2(x, middle - BlockDeep / 2f), Mine = mine });
            _blocks.Add(new Block { At = new Vector2(x, middle + BlockDeep / 2f), Mine = mine });
        }
        PutMe(_myHome, _side > 0f ? 1 : 3);
        Puppet.Put(Who, _theirHome, _side > 0f ? 3 : 1);
        Camera.Look(new Vector2(_field.Center.X, _field.Center.Y - 34f), atOnce: true);
        _myLast = _myHome;

        // the young and the cheerful are better at this than the shy and the old
        bool child = Who.Age == NPC.child, teen = Who.Age == NPC.teen;
        _aimBad = (child ? 78f : teen ? 48f : 60f) + (Who.SocialAnxiety == NPC.shy ? 10f : 0f);
        _speed = (teen ? 4.9f : child ? 4.4f : 4.1f) + (Who.Optimism == NPC.positive ? 0.3f : 0f);
        _patience = Who.Manners == NPC.rude ? 0.78f : Who.SocialAnxiety == NPC.shy ? 1.25f : 1f;
        if (Who.Name is "George" or "Evelyn")
            _speed = 3f;
        Hide(700);
    }

    // ------------------------------------------------------------------ the farmer
    /// <summary>Where the farmer is pointing: the pointer, or the companion when there is none.</summary>
    private Vector2 Target
    {
        get
        {
            Vector2 from = MyFeet, to = DevicePieces.WasMouseVisible ? new Vector2(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y) : TheirFeet + new Vector2(_side * 58f, 0f);
            Vector2 way = to - from;
            return way.Length() > Reach ? from + way / way.Length() * Reach : to;
        }
    }

    internal override void Press(Vector2 world, bool pointing)
    {
        if (_cool > 0 || IsOver || Now < _mySafe - SafeMs + 260 || PhoneScreen.IsPhone && WalksTo(world))
            return;
        Vector2 to = Target, way = to - MyFeet;
        _cool = CoolMs;
        _plant = PlantMs;
        _throwFacing = Math.Abs(way.X) > Math.Abs(way.Y) * 0.8f ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0;
        Launch(MyFeet, to, mine: true);
    }

    private void Launch(Vector2 from, Vector2 to, bool mine)
    {
        float far = Math.Max(60f, Vector2.Distance(from, to));
        _balls.Add(new Ball
        {
            From = from,
            To = to,
            Last = from,
            Ms = 190 + far / (mine ? 0.86f : 0.74f),
            First = HandHeight,
            Peak = 26f + far * 0.12f,
            Mine = mine,
            Tone = IsWater ? Party[Dice.Next(Party.Length)] : Color.White
        });
        Say("throw", 1000 + Dice.Next(400), 0.8f);
    }

    /// <summary>Their half of the field and the walls are not for the farmer to walk on.</summary>
    private void HoldMe()
    {
        Vector2 feet = MyFeet, to = feet;
        float line = _field.Center.X - _side * 40f, back = _field.Center.X - _side * (_field.Width / 2f - 16f);
        to.X = Math.Clamp(to.X, Math.Min(line, back), Math.Max(line, back));
        to.Y = Math.Clamp(to.Y, _field.Top + 14f, _field.Bottom - 10f);
        foreach (Block block in _blocks)
        {
            if (!block.Mine || block.State == 3)
                continue;
            float dx = to.X - block.At.X, dy = to.Y - block.At.Y, wide = BlockHalf + 22f, tall = BlockDeep / 2f + 12f;
            if (Math.Abs(dx) >= wide || Math.Abs(dy) >= tall)
                continue;
            if (wide - Math.Abs(dx) < tall - Math.Abs(dy) + 6f)
                to.X = block.At.X + (dx < 0f ? -wide : wide);
            else
                to.Y = block.At.Y + (dy < 0f ? -tall : tall);
        }
        if (to != feet)
            Me.Position += to - feet;
    }

    // ------------------------------------------------------------------ playing
    private static double Now => Game1.currentGameTime.TotalGameTime.TotalMilliseconds;

    internal override void Play(double ms)
    {
        _age += ms;
        HoldMe();
        Vector2 feet = MyFeet;
        _myPace += ((feet - _myLast) / (float)Math.Max(1, ms) - _myPace) * 0.2f;
        _myLast = feet;
        _cool = Math.Max(0, _cool - ms);
        if (_plant > 0)
        {
            // for an instant the feet are on the ground and the whole body is in the arm
            _plant -= ms;
            if (_plant > 0)
            {
                Me.freezePause = 60;
                Me.forceTimePass = true;
                Arm(Me, _throwFacing, 1 + (int)((1 - _plant / PlantMs) * 4.9));
            }
            else
            {
                Stand(Me, _throwFacing);
                Me.freezePause = 1;
                Me.forceTimePass = false;
            }
        }
        Think(ms);
        FlyAll(ms);
    }

    private void FlyAll(double ms)
    {
        for (int i = _balls.Count - 1; i >= 0; i--)
        {
            Ball ball = _balls[i];
            ball.Age += ms;
            Vector2 at = ball.Ground;
            float height = ball.Height;
            if (Stops(ball, at, height))
                ball.Over = true;
            else if (ball.T >= 1f)
                Land(ball, at);
            ball.Last = at;
            if (ball.Over)
                _balls.RemoveAt(i);
        }
    }

    private bool Stops(Ball ball, Vector2 at, float height)
    {
        foreach (Block block in _blocks)
        {
            if (block.Mine == ball.Mine || height > block.Height + 8f || Math.Abs(at.Y - block.At.Y) > BlockDeep / 2f + 5f)
                continue;
            float before = ball.Last.X - block.At.X, now = at.X - block.At.X;
            if (Math.Abs(now) > BlockHalf && Math.Sign(before) == Math.Sign(now))
                continue;
            int was = block.State;
            block.Hits++;
            block.Shaken = Now;
            Splash(new Vector2(block.At.X - (ball.Mine ? _side : -_side) * 30f, at.Y), height, 0.8f);
            if (block.State != was)
            {
                Say(IsWater ? "leafrustle" : "stoneCrack", IsWater ? 900 : 1500, 0.9f);
                Crumble(block);
            }
            return true;
        }

        bool mine = ball.Mine;
        Vector2 body = mine ? TheirFeet : MyFeet;
        double safe = mine ? _theirSafe : _mySafe;
        if (height > 106f || ball.T < 0.2f || Math.Abs(at.X - body.X) > 32f || Math.Abs(at.Y - body.Y) > 27f || Now < safe)
            return false;
        Splash(at, Math.Max(24f, height), 1f);
        if (mine)
            HitThem();
        else
            HitMe();
        return true;
    }

    private void Land(Ball ball, Vector2 at)
    {
        ball.Over = true;
        Splash(at, 0f, 0.7f);
        Say(IsWater ? "dropItemInWater" : "snowyStep", 1200, 0.6f);
    }

    /// <summary>Snow or water everywhere, and a mark that stays on the ground.</summary>
    private void Splash(Vector2 at, float height, float volume)
    {
        if (IsWater)
        {
            _bursts.Add(new Splat(at - new Vector2(0f, height), Now, 1f, Dice.Next(2) == 0));
            Say("slosh", 1100 + Dice.Next(400), volume * 0.7f);
        }
        else
        {
            LittleThings.SnowBurst(Place, at - new Vector2(0f, height));
            if (volume > 0.75f)
                Say("thudStep", 1500, volume * 0.8f);
        }
        if (_splats.Count >= 26)
            _splats.RemoveAt(0);
        _splats.Add(new Splat(at + new Vector2(0f, 4f), Now, Any(0.55f, 1f), Dice.Next(2) == 0));
    }

    private void Crumble(Block block)
    {
        Color tone = IsWater ? new Color(240, 200, 110) : new Color(236, 244, 255);
        LittleThings.Puffs(Place, block.At - new Vector2(0f, 26f), tone, 4, 4f, 0.7f, 0.7f);
    }

    private void HitThem()
    {
        Mine++;
        _theirSafe = Now + SafeMs;
        Say(IsWater ? "waterSlosh" : "clubhit", 1500, 0.8f);
        SkyTune.Sing(Mine * 2 - 3, 0.8f);
        Who.jumpWithoutSound(5f);
        if (!Who.IsEmoting)
            Who.doEmote(Mine >= 4 ? 28 : Chance(0.5f) ? 16 : 12);
        if (Mine < Lives && Chance(0.55f))
            Line("ouch", 4);
        Hide(500 + Dice.Next(500));
    }

    private void HitMe()
    {
        Theirs++;
        _mySafe = Now + SafeMs;
        Say(IsWater ? "waterSlosh" : "clubhit", 1100, 0.9f);
        Rumble.rumbleAndFade(0.7f, 260f);
        if (Me.yJumpOffset == 0)
            Me.jumpWithoutSound(4f);
        _plant = Math.Max(_plant, 1);
        if (!Who.IsEmoting)
            Who.doEmote(32);
        if (Theirs < Lives && Chance(0.6f))
            Line("hit", 4);
    }

    // ------------------------------------------------------------------ the companion
    private void Hide(double ms)
    {
        _mood = Mood.Hide;
        _moodAge = 0;
        _moodMs = ms * _patience;
        _goal = new Vector2(_theirHome.X + Any(-10f, 10f), Shelter + Any(-10f, 10f));
        Lean(0f);
    }

    /// <summary>The height at which there is still something to hide behind.</summary>
    private float Shelter
    {
        get
        {
            Block? best = null;
            bool all = true;
            foreach (Block block in _blocks)
            {
                if (block.Mine)
                    continue;
                if (block.State == 3)
                    all = false;
                else if (best == null || block.Hits < best.Hits)
                    best = block;
            }
            return all || best == null ? _theirHome.Y : best.At.Y;
        }
    }

    private void Next(Mood mood, double ms)
    {
        _mood = mood;
        _moodAge = 0;
        _moodMs = ms;
    }

    private void Think(double ms)
    {
        _moodAge += ms;
        _think -= ms;
        Vector2 feet = TheirFeet;
        int facing = _side > 0f ? 3 : 1;
        bool open = Math.Abs(feet.Y - Shelter) > 40f || !HasShelter;

        // something is coming down on them
        if (_mood is not (Mood.Dodge or Mood.Throw) && _think <= 0)
        {
            foreach (Ball ball in _balls)
            {
                double left = ball.Ms - ball.Age;
                if (!ball.Mine || left is < 160 or > 620 || Vector2.Distance(ball.To, feet) > 74f && !(open && Math.Abs(ball.To.Y - feet.Y) < 34f && (ball.To.X - feet.X) * _side > -40f))
                    continue;
                _think = 520;
                if (!Chance(0.5f))
                    break;
                float up = ball.To.Y > feet.Y ? -1f : 1f, y = Math.Clamp(feet.Y + up * 84f, _field.Top + 16f, _field.Bottom - 12f);
                if (Math.Abs(y - feet.Y) < 40f)
                    y = Math.Clamp(feet.Y - up * 84f, _field.Top + 16f, _field.Bottom - 12f);
                _goal = new Vector2(feet.X, y);
                Lean(0f);
                Next(Mood.Dodge, 430);
                break;
            }
        }

        switch (_mood)
        {
            case Mood.Hide:
                Puppet.Walk(Who, _goal, _speed, facing);
                if (_moodAge < _moodMs)
                    break;
                // out by one side or the other of the wall
                _peekSide = Chance(0.62f) ? -_peekSide : _peekSide;
                float y = HasShelter ? _theirHome.Y + _peekSide * Any(86f, 118f) : _theirHome.Y + Any(-120f, 120f);
                _goal = new Vector2(_theirHome.X + _side * -Any(0f, 26f), Math.Clamp(y, _field.Top + 16f, _field.Bottom - 12f));
                Next(Mood.Peek, 1500);
                break;
            case Mood.Peek:
                Puppet.Walk(Who, _goal, _speed, facing);
                if (Vector2.Distance(feet, _goal) > 9f && _moodAge < _moodMs)
                    break;
                Next(Mood.Lean, Any(430f, 640f) * _patience);
                break;
            case Mood.Lean:
                Puppet.Stay(Who, facing);
                Lean(_side * 0.24f * (float)Math.Min(1, _moodAge / 260));
                if (_moodAge < _moodMs)
                    break;
                Aim();
                Launch(feet, _aim, mine: false);
                Next(Mood.Throw, 260);
                break;
            case Mood.Throw:
                Puppet.Stay(Who, facing);
                Lean(-_side * 0.26f * (1f - (float)Math.Clamp((_moodAge - 80) / 180, 0, 1)));
                if (_moodAge < _moodMs)
                    break;
                Lean(0f);
                if (Chance(0.32f))
                    Next(Mood.Lean, Any(260f, 420f) * _patience);           // another one, quickly
                else
                    Hide(Any(420f, 1250f) * (HasShelter ? 1f : 0.45f));
                break;
            default:
                Puppet.Walk(Who, _goal, _speed * 1.35f, facing);
                if (_moodAge >= _moodMs)
                    Next(Mood.Lean, Any(240f, 460f) * _patience);
                break;
        }
    }

    private bool HasShelter
    {
        get
        {
            foreach (Block block in _blocks)
            {
                if (!block.Mine && block.State < 3)
                    return true;
            }
            return false;
        }
    }

    /// <summary>They throw where the farmer is going to be, more or less; and over the wall when the farmer is behind it.</summary>
    private void Aim()
    {
        Vector2 feet = MyFeet;
        double fly = 190 + Vector2.Distance(TheirFeet, feet) / 0.74f;
        Vector2 ahead = feet + _myPace * (float)fly * Any(0.45f, 0.95f);
        // a match that is being lost makes the hand better, and one that is won, worse
        float bad = _aimBad * (1f + 0.16f * (Theirs - Mine));
        _aim = ahead + new Vector2(Any(-bad, bad), Any(-bad, bad) * 0.62f);
        foreach (Block block in _blocks)
        {
            if (block.Mine && block.State < 2 && Math.Abs(ahead.Y - block.At.Y) < BlockDeep / 2f + 8f && (block.At.X - ahead.X) * _side is > 0f and < 190f)
                _aim.X = ahead.X - _side * Any(24f, 92f);
        }
        _aim.X = Math.Clamp(_aim.X, _field.Left - 60f, _field.Right + 60f);
        _aim.Y = Math.Clamp(_aim.Y, _field.Top - 10f, _field.Bottom + 20f);
    }

    // ------------------------------------------------------------------ before and after
    internal override void Rest(double ms, bool over)
    {
        _age += ms;
        if (!over)
            return;
        FlyAll(0);
        for (int i = _balls.Count - 1; i >= 0; i--)
        {
            // whatever is still in the air falls, and hurts nobody
            _balls[i].Age += ms;
            if (_balls[i].T >= 1f)
            {
                Splash(_balls[i].To, 0f, 0.4f);
                _balls.RemoveAt(i);
            }
        }
        _rest += ms;
        if (_rest - ms < 620 && _rest >= 620)
        {
            if (Theirs >= Mine)
                Who.jumpWithoutSound(7f);
            if (Mine >= Theirs && Me.yJumpOffset == 0)
                Me.jump(6f);
        }
    }

    private double _rest;

    internal override void End()
    {
        _mySafe = _theirSafe = double.MaxValue;
        _plant = 0;
        Lean(0f);
        Puppet.Stay(Who, 2);
        if (Mine >= Theirs)
            Cheer(Me);
        else
            Stand(Me, 2);
        Say(IsWater ? "waterSlosh" : "snowyStep", 900);
        Vector2 loser = Mine > Theirs ? TheirFeet : MyFeet;
        if (Mine == Theirs)
            return;
        if (IsWater)
        {
            _bursts.Add(new Splat(loser - new Vector2(0f, 60f), Now, 1.3f, false));
            LittleThings.Bubbles(Place, loser - new Vector2(0f, 40f), 5);
        }
        else
        {
            LittleThings.SnowBurst(Place, loser - new Vector2(0f, 44f));
            LittleThings.Puffs(Place, loser - new Vector2(0f, 30f), Color.White, 5, 4f, 0.8f, 0.9f);
        }
    }

    internal override void Clear()
    {
        foreach (Block block in _blocks)
            Crumble(block);
        _blocks.Clear();
        _balls.Clear();
        _splats.Clear();
        _bursts.Clear();
    }

    // ------------------------------------------------------------------ how it is seen
    private static readonly Rectangle SnowballAt = new(0, 64, 16, 16);

    internal override void DrawWorld(SpriteBatch b, double now)
    {
        foreach (Splat splat in _splats)
            DrawSplat(b, splat, now);
        foreach (Block block in _blocks)
        {
            float shake = now - block.Shaken < 200 ? MathF.Sin((float)(now - block.Shaken) * 0.09f) * 4f * (1f - (float)(now - block.Shaken) / 200f) : 0f;
            GameInk.Toy toy = IsWater ? GameInk.Toy.StrawWall : GameInk.Toy.SnowWall;
            Vector2 foot = new(block.At.X + shake, block.At.Y + BlockDeep / 2f + 4f);
            Shadow(b, foot - new Vector2(0f, 20f), 7f, 0.25f);
            GameInk.Stand(b, toy, block.State, Local(foot), Color.White, 4f, DepthOf(block.At.Y, BlockDeep / 2f - 8f), flip: !block.Mine);
        }

        Texture2D little = Game1.content.Load<Texture2D>(LittleThings.TextureName);
        foreach (Ball ball in _balls)
        {
            Vector2 ground = ball.Ground;
            float height = ball.Height, near = ball.T;
            Shadow(b, ground, 2.2f, 0.7f);
            // where it is going to fall: out of there
            if (!ball.Mine)
            {
                Ring(b, ball.To, 38f - 18f * near, new Color(70, 14, 34) * (0.45f + 0.35f * near), 8, 0.0000065f, 18);
                Ring(b, ball.To, 38f - 18f * near, new Color(255, 82, 70) * (0.7f + 0.3f * near), 6, 0.000007f, 18);
            }
            Vector2 at = Local(ground - new Vector2(0f, height));
            float depth = DepthOf(ground.Y, 14f);
            if (IsWater)
                GameInk.Draw(b, GameInk.Toy.Balloon, (int)(now / 60) % 4, at, ball.Tone, 3f, MathF.Atan2(ball.To.Y - ball.From.Y, ball.To.X - ball.From.X) + (float)ball.Age * 0.006f, depth);
            else
                b.Draw(little, at, new Rectangle(SnowballAt.X + (int)(now / 70) % 4 * 16, SnowballAt.Y, 16, 16), Color.White, 0f, new Vector2(8f), 3f, SpriteEffects.None, depth);
        }
        Dress(b, now, mine: true);
        Dress(b, now, mine: false);
    }

    private void DrawSplat(SpriteBatch b, Splat splat, double now)
    {
        float age = (float)(now - splat.Born), open = Math.Min(1f, age / 260f), gone = (float)Math.Clamp((age - 14000) / 2500, 0, 1);
        if (gone >= 1f)
            return;
        if (IsWater)
            GameInk.Draw(b, GameInk.Toy.Puddle, (int)(open * 3.9f), Local(splat.At), Color.White * (1f - gone), splat.Scale > 0.8f ? 4f : 3f, 0f, 0.000003f, flip: splat.Flip);
        else
            LittleSnow(b, splat, open, 1f - gone);
    }

    /// <summary>A few flakes lie on the ground where a ball broke.</summary>
    private static void LittleSnow(SpriteBatch b, Splat splat, float open, float strength)
    {
        Vector2 at = Local(splat.At);
        for (int i = 0; i < 9; i++)
        {
            float way = i * 2.4f + splat.Scale * 5f, far = (7f + i * 3.4f) * open * splat.Scale;
            int side = i % 3 == 0 ? 8 : 4;
            var spot = new Rectangle((int)MathF.Round((at.X + MathF.Cos(way) * far) / 4f) * 4, (int)MathF.Round((at.Y + MathF.Sin(way) * far * 0.55f) / 4f) * 4, side, side);
            b.Draw(Game1.staminaRect, new Rectangle(spot.X, spot.Y + 4, spot.Width, spot.Height), null, new Color(150, 172, 220) * strength, 0f, Vector2.Zero, SpriteEffects.None, 0.0000028f);
            b.Draw(Game1.staminaRect, spot, null, new Color(250, 252, 255) * strength, 0f, Vector2.Zero, SpriteEffects.None, 0.000003f);
        }
    }

    /// <summary>The snow or the water that each one already carries.</summary>
    private void Dress(SpriteBatch b, double now, bool mine)
    {
        int hits = mine ? Theirs : Mine;
        if (hits <= 0)
            return;
        Vector2 head = mine ? MyHead : TheirHead, feet = mine ? MyFeet : TheirFeet;
        float depth = DepthOf(feet.Y, 16f);
        bool beaten = IsOver && hits > (mine ? Mine : Theirs);
        if (!IsWater)
        {
            if (beaten)
                GameInk.Stand(b, GameInk.Toy.SnowBody, 0, Local(feet + new Vector2(0f, 16f + (mine ? Me.yJumpOffset : Who.yJumpOffset))), Color.White, 4f, depth - 0.0001f);
            // the hair begins at this row of the picture, and the snow sinks a little into it
            float hair = head.Y + (mine ? -18f : -2f) + 6f;
            GameInk.Stand(b, GameInk.Toy.SnowCap, Math.Min(3, hits - 1), Local(new Vector2(head.X, hair + (GameInk.Source(GameInk.Toy.SnowCap).Height - GameInk.HairRow) * 4f)), Color.White, 4f, depth);
            return;
        }
        // drops run down from whoever is wet, more with each balloon
        for (int i = 0; i < hits * 3; i++)
        {
            float lap = (float)((now * 0.0011 + i * 0.37) % 1);
            var at = new Vector2(feet.X - 26f + i * 31 % 53, head.Y + 14f + lap * (feet.Y - head.Y - 8f));
            b.Draw(Game1.staminaRect, new Rectangle((int)Local(at).X / 2 * 2, (int)Local(at).Y / 2 * 2, 4, lap > 0.5f ? 8 : 6), null, new Color(150, 214, 255) * (0.9f - lap * 0.5f), 0f, Vector2.Zero, SpriteEffects.None, depth);
        }
        if (!beaten)
            return;
        GameInk.Draw(b, GameInk.Toy.Puddle, 3, Local(feet + new Vector2(0f, 8f)), Color.White, 4f, 0f, 0.0000035f);
        float flap = MathF.Sin((float)now * 0.02f) * 0.12f;
        GameInk.Draw(b, GameInk.Toy.Fish, 0, Local(head + new Vector2(0f, mine ? -4f : 0f)), Color.White, 4f, flap, depth + 0.0001f);
    }

    internal override void DrawAbove(SpriteBatch b, double now)
    {
        for (int i = _bursts.Count - 1; i >= 0; i--)
        {
            float t = (float)((now - _bursts[i].Born) / 420);
            if (t >= 1f)
                _bursts.RemoveAt(i);
            else
                GameInk.Draw(b, GameInk.Toy.Burst, (int)(t * 6f), Local(_bursts[i].At), Color.White, _bursts[i].Scale > 1.1f ? 5f : 4f, flip: _bursts[i].Flip);
        }
        if (IsOver || Age <= 0)
            return;

        // the bow the next ball will make: it says whether it goes over the wall
        Vector2 from = MyFeet, to = Target;
        float far = Vector2.Distance(from, to), peak = 26f + far * 0.12f;
        bool stopped = false;
        for (int i = 2; i <= 15; i++)
        {
            float t = i / 16f, height = HandHeight * (1f - t) + peak * 4f * t * (1f - t);
            Vector2 at = Vector2.Lerp(from, to, t);
            foreach (Block block in _blocks)
                stopped |= !block.Mine && height <= block.Height + 8f && Math.Abs(at.Y - block.At.Y) <= BlockDeep / 2f + 5f && Math.Abs(at.X - block.At.X) <= BlockHalf + 6f;
            Vector2 dot = Local(at - new Vector2(0f, height));
            b.Draw(Game1.staminaRect, new Rectangle((int)dot.X / 2 * 2 - 3, (int)dot.Y / 2 * 2 - 3, 6, 6), new Color(30, 34, 74) * 0.45f);
            b.Draw(Game1.staminaRect, new Rectangle((int)dot.X / 2 * 2 - 2, (int)dot.Y / 2 * 2 - 2, 4, 4), (stopped ? new Color(255, 120, 104) : Color.White) * 0.85f);
        }
        float ready = 1f - (float)(_cool / CoolMs);
        Ring(b, to, 24f, new Color(30, 34, 74) * 0.5f, 6, 1f, 20);
        Ring(b, to, 24f, (stopped ? new Color(255, 120, 104) : ready >= 1f ? new Color(255, 226, 120) : new Color(190, 196, 220)) * (0.5f + 0.5f * ready), 4, 1f, 20);
        CloudBits.Draw(b, CloudBit.Star, Local(to), Color.White * (0.4f + 0.6f * ready), 3f);
    }
}
