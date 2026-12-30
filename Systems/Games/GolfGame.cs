using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// v13.4.0 Three holes of golf through the real place where the two of them are: the walls, the fences and the trees send the ball back,
/// the paths are fast, the sand is slow and the water keeps it for a stroke. One pulls back from the ball and lets go. Nothing of the map
/// changes, and nothing of this is saved but the points.
/// </summary>
internal sealed class GolfGame : SeasonGame
{
    private enum Step { Show, Walk, Aim, Swing, Roll, Rest }

    private const string Sheet = "assets/games/golf.png";
    private const int Holes = 3, You = 0, They = 1, Extra = 3;
    private const double ShowMs = 2500, SwingMs = 210, HitMs = 95, ScoreMs = 1500, PauseMs = 420, ThinkMs = 900;
    private const float LeastPull = 14f, Shout = 30f;

    private static readonly Rectangle Hollow = new(0, 32, 11, 6), BallBox = new(16, 32, 6, 6);

    private static readonly Dictionary<string, int> Skill = new(StringComparer.Ordinal)
    {
        ["Lewis"] = 9, ["Maru"] = 9, ["Alex"] = 8, ["Shane"] = 7, ["Robin"] = 7, ["Leah"] = 7, ["Demetrius"] = 8, ["Gus"] = 6, ["Haley"] = 6, ["Harvey"] = 6,
        ["Emily"] = 5, ["Penny"] = 5, ["Elliott"] = 5, ["Sam"] = 6, ["Sebastian"] = 5, ["Abigail"] = 6, ["Clint"] = 4, ["Jas"] = 3, ["Vincent"] = 3, ["Leo"] = 4
    };

    private readonly List<GolfHole> _holes = new();
    private readonly GolfBall[] _balls = new GolfBall[2];
    private readonly Vector2[] _before = new Vector2[2];
    private readonly int[] _strokes = new int[2], _heard = new int[2];
    private readonly bool[] _done = new bool[2];
    private readonly Queue<Vector2> _walk = new();
    private readonly HashSet<string> _hurt = new(StringComparer.Ordinal);
    private GolfLinks _links = null!;
    private int _hole, _turn, _gained;
    private Step _step;
    private double _since, _swing = SwingMs, _charge, _pause;
    private float _power, _pace;
    private Vector2 _way = new(1f, 0f), _scoreAt;
    private Vector2? _grab, _sent;
    private bool _charges, _isPlanned;
    private Vector2? _aside;
    private double _looked, _leavesUntil;

    internal GolfGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Golf, who, me, camera)
    {
    }

    /// <summary>Whether a place is large enough to look for three flags in it.</summary>
    internal static bool HasGround(GameLocation place) => place.map is { } map && map.Layers[0].LayerWidth >= 24 && map.Layers[0].LayerHeight >= 20;

    internal override bool IsOver => _hole >= Holes;

    internal override bool HasCount => false;

    internal override double Finale => 1900;

    internal override Rectangle Floor => new(Me.TilePoint.X - 1, Me.TilePoint.Y - 1, 3, 3);

    internal override Rectangle Busy => IsOver ? Rectangle.Empty : new Rectangle((int)_balls[_turn].At.X - 90, (int)_balls[_turn].At.Y - 110, 180, 180);

    private GolfHole Hole => _holes[Math.Min(_hole, Holes - 1)];

    internal override bool FindRoom()
    {
        _links = new GolfLinks(Place, Me.TilePoint, 36);
        return _links.Plan(new Vector2(Me.TilePoint.X * 64 + 32, Me.TilePoint.Y * 64 + 32), Holes, Dice, _holes);
    }

    internal override void Set()
    {
        Begin(0);
        PutMe(Hole.Tee + new Vector2(-44f, -20f), 2);
        Puppet.Put(Who, Hole.Tee + new Vector2(44f, -22f), 2);
        Camera.Look(Hole.Cup, atOnce: true);
    }

    private void Go(Step step) => (_step, _since) = (step, 0);

    private void Begin(int hole)
    {
        _hole = hole;
        if (IsOver)
            return;
        _links.Cup = Hole.Cup;
        for (int i = 0; i < 2; i++)
        {
            Vector2 beside = Hole.Tee + new Vector2(i == You ? -26f : 26f, 0f);
            _balls[i] = new GolfBall { At = _links.IsOpen(beside) ? beside : Hole.Tee };
            (_strokes[i], _done[i]) = (0, false);
        }
        _turn = hole % 2;
        Go(Step.Show);
    }

    // ------------------------------------------------------------------ playing
    internal override void Play(double ms)
    {
        _since += ms;
        _swing += ms;
        Wait(ms);
        switch (_step)
        {
            case Step.Show:
                // first the flag, and then the whole way back to the ball
                Camera.Look(Vector2.Lerp(Hole.Cup, Between(_balls[_turn].At), GameBoard.Ease((float)Math.Clamp((_since - 900) / 1250, 0, 1))), atOnce: true);
                if (_since >= ShowMs)
                    SetOff();
                break;
            case Step.Walk:
                Camera.Look(Between(_balls[_turn].At), atOnce: false);
                if (HasArrived(ms))
                    Go(Step.Aim);
                break;
            case Step.Aim:
                Camera.Look(Between(_balls[_turn].At), atOnce: false);
                if (_turn == You)
                    Aim(ms);
                else
                    Think();
                break;
            case Step.Swing when _since >= HitMs:
                Hit();
                break;
            case Step.Roll:
                Roll(ms);
                break;
            case Step.Rest when _since >= _pause:
                Next();
                break;
        }
    }

    /// <summary>The ball, but looking a little to where the flag is.</summary>
    private Vector2 Between(Vector2 ball)
    {
        Vector2 way = Hole.Cup - ball;
        // never so far that the board above or the words below cover whoever is playing
        float wide = Game1.viewport.Width * 0.2f, up = Game1.viewport.Height * 0.2f, down = Game1.viewport.Height * 0.12f;
        return ball + new Vector2(Math.Clamp(way.X * 0.5f, -wide, wide), Math.Clamp(way.Y * 0.5f, -up, down) - 20f);
    }

    private void Next()
    {
        if (_done[You] && _done[They])
        {
            Begin(_hole + 1);
            return;
        }
        if (!_done[1 - _turn])
            _turn = 1 - _turn;
        SetOff();
    }

    /// <summary>Whoever is not playing makes room, and follows the ball with their eyes.</summary>
    private void Wait(double ms)
    {
        if (_aside is { } spot && _turn == They)
        {
            if (Stroll.Step(Me, spot, 3.6f, ms, isSolid: false))
                _aside = null;
            return;
        }
        if (_step is not (Step.Roll or Step.Aim or Step.Swing) || (_looked += ms) < 260)
            return;
        _looked = 0;
        Vector2 feet = _turn == You ? TheirFeet : MyFeet, way = _balls[_turn].At - feet;
        int facing = Math.Abs(way.X) >= Math.Abs(way.Y) ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0;
        if (_turn == They)
            Stand(Me, facing);
        else if (Who.FacingDirection != facing && Age > _leavesUntil)
            Puppet.Put(Who, feet, facing);
    }

    /// <summary>A place behind whoever plays, out of the way of the club and of the ball.</summary>
    private void MakeRoom(Vector2 ball, Vector2 stance)
    {
        Vector2 feet = _turn == You ? TheirFeet : MyFeet;
        _aside = null;
        if (Vector2.Distance(feet, stance) > 96f && Vector2.Distance(feet, ball) > 70f)
            return;
        foreach (float turn in new[] { 2.4f, -2.4f, MathF.PI, 1.7f, -1.7f })
        {
            Vector2 spot = ball + Vector2.Transform(_way, Matrix.CreateRotationZ(turn)) * 136f;
            if (Vector2.Distance(spot, stance) < 90f || !_links.IsOpen(spot) || !_links.IsClear(feet, spot))
                continue;
            if (_turn == They)
            {
                _aside = spot;
                return;
            }
            _leavesUntil = Age + 1500;
            Puppet.Walk(Who, spot, 3.6f);
            return;
        }
    }

    /// <summary>Whoever plays now walks to their ball, or runs if it is far away.</summary>
    private void SetOff()
    {
        Vector2 ball = _balls[_turn].At, feet = _turn == You ? MyFeet : TheirFeet, ahead = _links.Ahead(ball, Hole.ToCup) - ball;
        _way = ahead.LengthSquared() > 1f ? Vector2.Normalize(ahead) : new Vector2(1f, 0f);
        (_power, _isPlanned, _sent) = (0f, false, null);
        _walk.Clear();
        (Vector2 stance, _) = Stance(ball, _way);
        float far = Vector2.Distance(feet, stance);
        if (far > 120f)
        {
            List<Vector2> path = _links.Path(feet, ball);
            far = path.Count * 70f;
            for (int i = 0; i < path.Count - 1; i++)
                _walk.Enqueue(path[i]);
        }
        _walk.Enqueue(stance);
        MakeRoom(ball, stance);
        _pace = Math.Max(5f, far / 105f);
        Go(Step.Walk);
    }

    private bool HasArrived(double ms)
    {
        (Vector2 stance, int facing) = Stance(_balls[_turn].At, _way);
        if (_since > 5000)
            _walk.Clear();                      // something is in the way: nobody waits any longer
        if (_walk.Count == 0)
        {
            Stand(stance, facing);
            return true;
        }
        Vector2 goal = _walk.Peek();
        if (_turn == You)
        {
            if (Stroll.Step(Me, goal, _pace, ms, isSolid: false))
                _walk.Dequeue();
        }
        else
        {
            if (_sent != goal)
                Puppet.Walk(Who, goal, _pace, _walk.Count == 1 ? facing : -1);
            _sent = goal;
            if (Vector2.Distance(TheirFeet, goal) < Math.Max(8f, _pace * 1.2f))
                _walk.Dequeue();
        }
        return false;
    }

    /// <summary>Beside the ball, on the side from which one can hit it that way.</summary>
    private (Vector2 Feet, int Facing) Stance(Vector2 ball, Vector2 way)
    {
        bool isAside = MathF.Abs(way.X) >= MathF.Abs(way.Y) * 0.9f;
        Vector2 above = ball + new Vector2(way.X > 0f ? -10f : 10f, -26f), left = ball + new Vector2(-40f, 6f), right = ball + new Vector2(40f, 6f);
        if (isAside && _links.IsOpen(above))
            return (above, 2);
        if (_links.IsOpen(left))
            return (left, 1);
        return _links.IsOpen(right) ? (right, 3) : (above, 2);
    }

    private void Stand(Vector2 feet, int facing)
    {
        if (_turn == They)
        {
            Puppet.Put(Who, feet, facing);
            return;
        }
        PutMe(feet, facing);
        Show(Me, facing, facing == 2 ? 0 : 6, flip: facing == 3);
    }

    // ------------------------------------------------------------------ the stroke of the player
    private static Vector2 Finger => new(Game1.getMouseX(ui_scale: false), Game1.getMouseY(ui_scale: false));

    private static float LongestPull => Math.Min(210f, Game1.viewport.Height * 0.34f);

    internal override void Press(SButton button, Vector2 world, bool pointing)
    {
        if (_step != Step.Aim || _turn != You || _grab != null || _charges)
            return;
        if (button is SButton.MouseLeft or SButton.MouseRight)
            _grab = Finger;
        else
            (_charges, _charge) = (true, 0);
    }

    private void Aim(double ms)
    {
        if (_grab is { } grab)
        {
            Vector2 pull = grab - Finger;
            float far = pull.Length();
            _power = Math.Clamp((far - LeastPull) / (LongestPull - LeastPull), 0f, 1f);
            if (far > LeastPull)
                Turn(pull / far);
            if (IsHeld)
                return;
            _grab = null;
            if (_power > 0.015f)
                Swing();
            return;
        }
        // without a pointer: the stick or the keys turn, and the button gathers strength while it is held
        Vector2 stick = Game1.input.GetGamePadState().ThumbSticks.Left;
        if (stick.LengthSquared() > 0.2f)
            Turn(Vector2.Normalize(new Vector2(stick.X, -stick.Y)));
        KeyboardState keys = Game1.input.GetKeyboardState();
        float side = (Game1.isOneOfTheseKeysDown(keys, Game1.options.moveRightButton) ? 1f : 0f) - (Game1.isOneOfTheseKeysDown(keys, Game1.options.moveLeftButton) ? 1f : 0f);
        if (side != 0f)
            Turn(Vector2.Transform(_way, Matrix.CreateRotationZ(side * (float)ms * 0.0016f)));
        if (!_charges)
            return;
        _charge += ms;
        double lap = _charge / 1250 % 2;
        _power = (float)(lap < 1 ? lap : 2 - lap);
        if (IsHeld)
            return;
        _charges = false;
        Swing();
    }

    private void Turn(Vector2 way)
    {
        _way = way;
        (Vector2 feet, int facing) = Stance(_balls[You].At, way);
        if (feet != MyFeet || Me.FacingDirection != facing)
            Stand(feet, facing);
    }

    // ------------------------------------------------------------------ the stroke of the companion
    private void Think()
    {
        if (_isPlanned)
        {
            if (_since >= ThinkMs + 520)
                Swing();
            return;
        }
        if (_since < ThinkMs)
            return;
        int own = 0;
        foreach (char letter in Who.Name)
            own = (own * 31 + letter) & 0xFFF;
        int skill = Skill.TryGetValue(Who.Name, out int known) ? known : Who.Age == NPC.child ? 3 : 4 + own % 4;
        (Vector2 way, float power) = _links.Think(_balls[They], Hole.ToCup, 6 + skill * 4, Dice);
        // the hand is never as good as the head
        float shake = 0.15f - skill * 0.0125f;
        _way = Vector2.Transform(way, Matrix.CreateRotationZ((Any(-1f, 1f) + Any(-1f, 1f)) * 0.5f * shake * 2f));
        _power = Math.Clamp(power * (1f + Any(-shake, shake) * 1.5f), 0.02f, 1f);
        _isPlanned = true;
        (Vector2 feet, int facing) = Stance(_balls[They].At, _way);
        Stand(feet, facing);
    }

    // ------------------------------------------------------------------ the ball
    private void Swing()
    {
        _swing = 0;
        Go(Step.Swing);
        Say("clubswipe", 1500, 0.6f);
    }

    private void Hit()
    {
        for (int i = 0; i < 2; i++)
            (_before[i], _heard[i]) = (_balls[i].At, 0);
        _hurt.Clear();
        _strokes[_turn]++;
        GolfLinks.Strike(ref _balls[_turn], _way, _power);
        Say("woodyHit", 1700 + (int)(_power * 500f), 0.6f + _power * 0.4f);
        if (_power >= GolfLinks.FlyFrom)
            LittleThings.Puffs(Place, _balls[_turn].At, new Color(214, 196, 150), 3);
        Go(Step.Roll);
    }

    private void Roll(double ms)
    {
        for (int i = 0; i < 2; i++)
        {
            if (!_balls[i].IsMoving)
                continue;
            _links.Move(ref _balls[i], (float)ms / 1000f);
            int hits = _balls[i].Knocks + _balls[i].Thuds;
            if (hits != _heard[i])
                Say("thudStep", 1300 + Dice.Next(500), Math.Clamp(_balls[i].Speed.Length() / 500f, 0.25f, 0.9f));
            _heard[i] = hits;
            Meet(ref _balls[i]);
        }
        Knock(ref _balls[_turn], ref _balls[1 - _turn], _done[1 - _turn]);
        Camera.Look(_balls[_turn].At, atOnce: false, 0.012f);
        if (_since > 14000)
            _balls[You].IsMoving = _balls[They].IsMoving = false;
        if (!_balls[You].IsMoving && !_balls[They].IsMoving)
            Settle();
    }

    /// <summary>One ball sends the other away, as they do.</summary>
    private static void Knock(ref GolfBall one, ref GolfBall other, bool isOut)
    {
        if (isOut || !one.IsMoving || one.High > 14f || other.High > 14f)
            return;
        Vector2 way = other.At - one.At;
        float far = way.Length();
        if (far is < 0.5f or > GolfLinks.Radius * 2f)
            return;
        way /= far;
        float force = Vector2.Dot(one.Speed - other.Speed, way);
        if (force <= 0f)
            return;
        one.Speed -= way * force * 0.94f;
        other.Speed += way * force * 0.94f;
        other.IsMoving = true;
        Say("woodyHit", 2200, 0.7f);
    }

    /// <summary>A neighbor in the way sends it back, and says so.</summary>
    private void Meet(ref GolfBall ball)
    {
        if (!ball.IsMoving || ball.High > 50f)
            return;
        foreach (NPC who in Place.characters)
        {
            if (!who.IsVillager || who.IsInvisible || ReferenceEquals(who, Who) || _hurt.Contains(who.Name))
                continue;
            Vector2 way = ball.At - Trail.FeetOf(who);
            if (way.Length() > Shout)
                continue;
            _hurt.Add(who.Name);
            way = way.LengthSquared() < 0.1f ? new Vector2(0f, 1f) : Vector2.Normalize(way);
            ball.Speed = way * Math.Max(90f, ball.Speed.Length() * 0.45f);
            Say("dwop", 900, 0.9f);
            if (!who.IsEmoting)
                who.doEmote(16);
            GameHost.Line(who, Me, "golf.ouch", 4, 2600);
            return;
        }
    }

    private void Settle()
    {
        _pause = PauseMs;
        for (int i = 0; i < 2; i++)
        {
            if (_done[i])
                continue;
            if (_balls[i].IsWet)
            {
                LittleThings.Splash(Place, _balls[i].At, 3f);
                Say("dropItemInWater", 1200);
                _balls[i] = new GolfBall { At = _before[i] };
                _pause = 1100;
                if (i != _turn)
                    continue;
                _strokes[i]++;
                Line("golf.wet", 2);
            }
            else if (_balls[i].IsIn)
            {
                Score(i);
            }
            if (!_done[i] && _strokes[i] >= Hole.Par + Extra)
            {
                _done[i] = true;
                _pause = 1300;
                Line("golf.leave", 1);
            }
        }
        Go(Step.Rest);
    }

    private void Score(int who)
    {
        int points = Math.Max(1, Hole.Par + 2 - _strokes[who]) + (_strokes[who] == 1 ? 1 : 0);
        (_done[who], _gained, _scoreAt, _pause) = (true, points, Hole.Cup, ScoreMs);
        if (who == You)
            Mine += points;
        else
            Theirs += points;
        Say("coin", 1100);
        LittleThings.Sparkles(Place, Hole.Cup - new Vector2(0f, 20f), _strokes[who] == 1 ? 14 : 7, new Color(255, 232, 140));
        if (_strokes[who] == 1)
        {
            LittleThings.Confetti(Place, Hole.Cup - new Vector2(0f, 40f), 26);
            Say("reward");
        }
        Line(who == They ? "golf.mine" : _strokes[who] == 1 ? "golf.ace" : "golf.in", who == You && _strokes[who] == 1 ? 2 : 3);
        if (who == You)
            Cheer(Me);
    }

    internal override void End()
    {
        LittleThings.Confetti(Place, (MyFeet + TheirFeet) / 2f - new Vector2(0f, 90f), 30);
        Camera.Look((MyFeet + TheirFeet) / 2f - new Vector2(0f, 40f), atOnce: false);
        if (Mine >= Theirs)
            Cheer(Me);
        else
            Stand(Me, 2);
    }

    /// <summary>A ball may fly into a place with a fence all around. When it is over, nobody stays in there.</summary>
    internal override void Clear()
    {
        if (_holes.Count == 0)
            return;
        Vector2 beside = Hole.Cup + new Vector2(0f, 56f);
        if (!_links.IsReached(MyFeet, Hole.ToCup))
            PutMe(beside + new Vector2(-34f, 0f), 2);
        if (!_links.IsReached(TheirFeet, Hole.ToCup))
            Puppet.Put(Who, beside + new Vector2(34f, 0f), 2);
    }

    internal override Vector2 PhotoAt => Hole.Cup - new Vector2(0f, 50f);

    // ------------------------------------------------------------------ how it is seen
    internal override void DrawWorld(SpriteBatch b, double now)
    {
        if (_holes.Count == 0)
            return;
        Texture2D art = WardrobeModule.Art(Sheet);
        b.Draw(art, Local(Hole.Cup), Hollow, Color.White, 0f, new Vector2(5.5f, 3f), 4f, SpriteEffects.None, 0.000005f);
        b.Draw(art, Local(Hole.Cup), new Rectangle((int)(now / 160) % 4 * 16, 0, 16, 29), Color.White, 0f, new Vector2(3f, 28f), 4f, SpriteEffects.None, DepthOf(Hole.Cup.Y));
        for (int i = 0; i < 2 && !IsOver; i++)
        {
            if (_done[i])
                continue;
            Vector2 at = _balls[i].At;
            Shadow(b, at + new Vector2(0f, 7f), 2.1f - Math.Min(1f, _balls[i].High / 160f), 0.5f);
            b.Draw(art, Local(at) - new Vector2(0f, _balls[i].High), BallBox, Color.Lerp(Color.White, i == You ? GameBoard.MyTone : GameBoard.TheirTone(Who), 0.42f), 0f, new Vector2(3f, 3f), 4f,
                SpriteEffects.None, DepthOf(at.Y + 4f));
        }
        if (_step is Step.Aim or Step.Swing || _swing < SwingMs + 260 && _step != Step.Show)
            Club(b);
    }

    /// <summary>The club goes back as far as the pull, and comes down when it is let go.</summary>
    private void Club(SpriteBatch b)
    {
        Vector2 feet = _turn == You ? MyFeet : TheirFeet, ball = _step == Step.Roll ? _before[_turn] : _balls[_turn].At, hands = feet - new Vector2(0f, 38f), arm = ball - hands;
        bool isAside = MathF.Abs(_way.X) >= MathF.Abs(_way.Y) * 0.9f;
        float side = (isAside ? _way.X > 0f : _way.Y < 0f == feet.X < ball.X) ? 1f : -1f, back = 0.25f + 1.05f * _power;
        float raise = _step == Step.Aim ? _turn == You ? _power > 0f ? back : 0f : _isPlanned ? back * GameBoard.Ease((float)Math.Clamp((_since - ThinkMs) / 400, 0, 1)) : 0f
            : MathHelper.Lerp(back, -1.15f, GameBoard.Ease((float)Math.Clamp(_swing / (HitMs * 1.6), 0, 1)));
        float angle = MathF.Atan2(arm.Y, arm.X) + raise * side, reach = Math.Clamp(arm.Length(), 36f, 56f), depth = DepthOf(Math.Max(feet.Y, ball.Y) + 6f);
        var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        Vector2 from = Local(hands);
        for (float d = 4f; d <= reach; d += 4f)
            Dot(b, from + way * d, d < 16f ? new Color(92, 46, 40) : d < reach - 4f ? new Color(178, 120, 66) : new Color(206, 212, 226), depth);
        Vector2 head = from + way * reach, foot = new Vector2(-way.Y, way.X) * -side;
        for (int i = 0; i < 3; i++)
            Dot(b, head + foot * i * 4f, i == 2 ? new Color(120, 128, 152) : new Color(186, 194, 214), depth);
    }

    private static void Dot(SpriteBatch b, Vector2 at, Color tone, float depth) =>
        b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(at.X / 4f) * 4 - 2, (int)MathF.Round(at.Y / 4f) * 4 - 2, 4, 4), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);

    internal override void DrawAbove(SpriteBatch b, double now)
    {
        if (IsOver)
            return;
        if (_step == Step.Rest && _pause == ScoreMs)
        {
            float t = (float)Math.Clamp(_since / 500, 0, 1);
            GameBoard.Number(b, _gained, Local(_scoreAt) - new Vector2(0f, 130f + 34f * GameBoard.Ease(t)), 4.5f + 2f * GameBoard.Spring(t), new Color(255, 226, 120));
        }
        if (_step != Step.Aim || _turn != You)
            return;
        GolfBall ball = _balls[You];
        if (_grab == null && !_charges)
        {
            float beat = 0.5f + 0.5f * MathF.Sin((float)now * 0.006f);
            Ring(b, ball.At, 26f + beat * 8f, Color.White * (0.85f - beat * 0.35f), depth: 0.9f, many: 14);
            Vector2 top = Local(ball.At) - new Vector2(0f, 40f + beat * 10f);
            for (int row = 0; row < 4; row++)
                b.Draw(Game1.staminaRect, new Rectangle((int)top.X - 14 + row * 4, (int)top.Y + row * 4, 28 - row * 8, 4), GameBoard.MyTone);
        }
        if (_power <= 0.015f)
            return;
        // where it would go, but only the beginning
        Color tone = _power >= GolfLinks.FlyFrom ? new Color(255, 116, 96) : Color.Lerp(new Color(156, 238, 130), new Color(255, 214, 96), _power);
        GolfLinks.Strike(ref ball, _way, _power);
        for (int i = 0; i < 11 && ball.IsMoving; i++)
        {
            _links.Move(ref ball, 0.055f);
            int size = i % 2 == 0 ? 12 : 8;
            Vector2 at = Local(ball.At) - new Vector2(0f, ball.High);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - size / 2 - 4, (int)at.Y - size / 2 - 4, size + 8, size + 8), new Color(58, 30, 66) * (0.8f - i * 0.045f));
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - size / 2, (int)at.Y - size / 2, size, size), tone * (1f - i * 0.05f));
        }
    }

    internal override void DrawSigns(SpriteBatch b, double now)
    {
        if (IsOver)
            return;
        // the corner itself stays free: there are mods that keep a sign of their own there
        RaceBoard.Say(b, I18n.Get("game.golf.sign", new { n = _hole + 1, all = Holes, par = Hole.Par }), 30f, 74f, 0.78f, RaceBoard.Gold, side: 0f);
        RaceBoard.Say(b, I18n.Get("game.golf.strokes", new { mine = _strokes[You], theirs = _strokes[They], name = Who.displayName }), 30f, 114f, 0.66f, RaceBoard.Milk, side: 0f);
        if (_step is Step.Show)
            return;
        // the flag waves from the edge while it is outside of the screen
        Vector2 flag = Local(Hole.Cup - new Vector2(-14f, 78f)) * (Game1.options.zoomLevel / Game1.options.uiScale), middle = new(Game1.uiViewport.Width / 2f, Game1.uiViewport.Height / 2f), way = flag - middle;
        float wide = middle.X - 56f, tall = middle.Y - 64f;
        if (Math.Abs(way.X) < wide + 40f && Math.Abs(way.Y) < tall + 50f)
            return;
        Vector2 at = middle + way * Math.Min(wide / Math.Max(1f, Math.Abs(way.X)), tall / Math.Max(1f, Math.Abs(way.Y)));
        b.Draw(WardrobeModule.Art(Sheet), GameBoard.Snap(at), new Rectangle((int)(now / 160) % 4 * 16, 0, 16, 29), Color.White, 0f, new Vector2(8f, 14f), 3f, SpriteEffects.None, 1f);
    }
}
