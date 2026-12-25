using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// Skipping stones. The strength of the arm is chosen by holding the button, and each time the stone touches the water one
/// more press, in its moment, makes it jump again: every jump is a note, higher than the last one. Three stones each.
/// </summary>
internal sealed class StonesGame : SeasonGame
{
    private enum Step { Wait, Ready, Charge, Swing, Fly, Sink, Show }

    private const int Turns = 6;
    private const double SwingMs = 200, SinkMs = 420, ShowMs = 900, Perfect = 62, Good = 135;
    private const float SweetFrom = 0.8f, SweetTo = 0.95f, HandHeight = 52f;

    /// <summary>The notes of the jumps, in semitones: a scale in which nothing sounds wrong, and then around its top.</summary>
    private static readonly int[] Notes = { -12, -10, -8, -5, -3, 0, 2, 4, 7, 9, 12, 9, 12, 7, 9, 12, 7, 12, 9, 12 };

    /// <summary>Those who have spent their life by the water, and those who have never thrown one.</summary>
    private static readonly Dictionary<string, int> Skill = new(StringComparer.Ordinal)
    {
        ["Linus"] = 10, ["Willy"] = 10, ["Leah"] = 9, ["Leo"] = 9, ["Sam"] = 8, ["Alex"] = 8, ["Abigail"] = 8, ["Marlon"] = 8, ["Elliott"] = 7, ["Robin"] = 7, ["Sebastian"] = 7, ["Kent"] = 7, ["Demetrius"] = 6, ["Shane"] = 6,
        ["Maru"] = 7, ["Emily"] = 6, ["Penny"] = 5, ["Harvey"] = 4, ["Haley"] = 3, ["Pierre"] = 4, ["George"] = 5, ["Lewis"] = 5, ["Jas"] = 3, ["Vincent"] = 4, ["Wizard"] = 6, ["Krobus"] = 4, ["Sandy"] = 4
    };

    /// <summary>The number that floats where the stone has touched the water.</summary>
    private readonly record struct Figure(Vector2 At, int Number, double Born, bool Fine);

    private GameRoom.Shore _shore;
    private Vector2 _way, _mySpot, _theirSpot;
    private int _facing, _turn, _hops, _best, _theirAim;
    private Step _step;
    private double _since, _charge;
    private float _power;
    private bool _sweet;

    // the stone: where it is along its way, the last place it touched and the next one, and how high it goes between them
    private float _from, _to, _peak, _firstHeight, _reach, _force;
    private double _jumpMs, _jumpAge, _pressed = -9999;
    private bool _waits, _asked, _failed;
    private readonly List<Figure> _marks = new();
    private readonly List<(Vector2 At, double Born)> _fish = new();

    internal StonesGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Stones, who, me, camera)
    {
    }

    internal override bool IsOver => _turn >= Turns;

    /// <summary>The best stone of the farmer, and not the sum of the three.</summary>
    internal override int Mark => _best;

    internal override double Finale => 700;

    private bool IsMine => _turn % 2 == 0;

    private Vector2 Thrower => IsMine ? _mySpot : _theirSpot;

    /// <summary>A point of the water, this far from whoever throws.</summary>
    private Vector2 Along(float far) => Thrower + _way * far;

    internal override bool FindRoom()
    {
        if (GameRoom.FindShore(Place, Who, Me.getStandingPosition()) is not { } shore)
            return false;
        _shore = shore;
        _way = new Vector2(shore.Way.X, shore.Way.Y);
        _facing = shore.Way.X > 0 ? 1 : shore.Way.X < 0 ? 3 : shore.Way.Y > 0 ? 2 : 0;
        return true;
    }

    internal override Rectangle Floor => Rectangle.Union(new Rectangle(_shore.Stand.X, _shore.Stand.Y, 1, 1), new Rectangle(_shore.Mate.X, _shore.Mate.Y, 1, 1));

    internal override void Set()
    {
        _mySpot = Middle(_shore.Stand);
        _theirSpot = Middle(_shore.Mate);
        PutMe(_mySpot, _facing);
        Puppet.Put(Who, _theirSpot, _facing);
        Camera.Look((_mySpot + _theirSpot) / 2f + _way * 150f - new Vector2(0f, 20f), atOnce: true);
        int own = 0;
        foreach (char letter in Who.Name)
            own = (own * 31 + letter) & 0xFFF;
        _theirAim = Skill.TryGetValue(Who.Name, out int skill) ? skill : 5 + own % 4;
        Go(Step.Wait);
    }

    private static Vector2 Middle(Point tile) => new(tile.X * 64 + 32, tile.Y * 64 + 32);

    private void Go(Step step)
    {
        _step = step;
        _since = 0;
    }

    // ------------------------------------------------------------------ playing
    internal override void Press(Vector2 world, bool pointing)
    {
        if (!IsMine)
            return;
        if (_step == Step.Ready)
        {
            _charge = 0;
            Go(Step.Charge);
            return;
        }
        if (_step == Step.Fly && !_asked)
        {
            _asked = true;
            _pressed = _waits ? _jumpMs + _jumpAge : _jumpAge;      // while the jump is not decided yet the clock is the one of the last touch
        }
    }

    private static bool IsHeld
    {
        get
        {
            foreach (InputButton one in Game1.options.useToolButton)
            {
                if (Down(one))
                    return true;
            }
            foreach (InputButton one in Game1.options.actionButton)
            {
                if (Down(one))
                    return true;
            }
            var pad = Game1.input.GetGamePadState();
            return pad.IsButtonDown(Microsoft.Xna.Framework.Input.Buttons.X) || pad.IsButtonDown(Microsoft.Xna.Framework.Input.Buttons.A) || Game1.input.GetKeyboardState().IsKeyDown(Microsoft.Xna.Framework.Input.Keys.Space);
        }
    }

    private static bool Down(InputButton one)
    {
        var mouse = Game1.input.GetMouseState();
        return one.mouseLeft ? mouse.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed
            : one.mouseRight ? mouse.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed
            : Game1.input.GetKeyboardState().IsKeyDown(one.key);
    }

    /// <summary>The needle goes up and comes down, a little faster each time.</summary>
    private static float Needle(double charge)
    {
        double lap = 980 - Math.Min(260, charge * 0.06), t = charge % (lap * 2) / lap;
        float up = (float)(t < 1 ? t : 2 - t);
        return up * up * (3f - 2f * up);
    }

    internal override void Play(double ms)
    {
        _since += ms;
        switch (_step)
        {
            case Step.Wait when _since > 380:
                Go(Step.Ready);
                break;
            case Step.Ready:
                if (!IsMine && _since > 520)
                {
                    _power = Any(0.72f, 1f);
                    _sweet = _power > 0.86f;
                    Go(Step.Swing);
                    Say("throw", 1100);
                }
                break;
            case Step.Charge:
                _charge += ms;
                Arm(Me, _facing, 0);
                if (IsHeld && _charge < 9000)
                    break;
                _power = Math.Max(0.14f, Needle(_charge));
                _sweet = _power is >= SweetFrom and <= SweetTo;
                if (_sweet)
                    Say("crit", 1500, 0.7f);
                Go(Step.Swing);
                Say("throw");
                break;
            case Step.Swing:
                if (IsMine)
                    Arm(Me, _facing, 1 + (int)(_since / SwingMs * 4.9));
                if (_since >= SwingMs * 0.62 && _since - ms < SwingMs * 0.62)
                    LetGo();
                if (_since >= SwingMs)
                    Go(Step.Fly);
                break;
            case Step.Fly:
                Fly(ms);
                break;
            case Step.Sink when _since > SinkMs:
                Go(Step.Show);
                Tell();
                break;
            case Step.Show when _since > ShowMs:
                _turn++;
                if (!IsOver)
                    Go(Step.Wait);
                break;
        }
        if (_step is Step.Swing)
            _jumpAge += _since >= SwingMs * 0.62 ? ms : 0;
        Watch();
    }

    /// <summary>The camera goes with the stone, but never so far that whoever has thrown it is lost.</summary>
    private void Watch()
    {
        bool away = _step is Step.Fly or Step.Sink || _step == Step.Show && _since < ShowMs * 0.55;
        float far = away ? Far * (_way.X != 0f ? 0.6f : 0.55f) : 150f;
        Camera.Look((_mySpot + _theirSpot) / 2f + _way * Math.Max(150f, far) - new Vector2(0f, 20f), atOnce: false, away ? 0.0065f : 0.0045f);
    }

    /// <summary>Where the stone is now, along its way, and how high over the water.</summary>
    private float Far
    {
        get
        {
            float t = (float)Math.Clamp(_jumpAge / Math.Max(1, _jumpMs), 0, 1);
            return _from + (_to - _from) * t;
        }
    }

    private float Height
    {
        get
        {
            float t = (float)Math.Clamp(_jumpAge / Math.Max(1, _jumpMs), 0, 1);
            return _firstHeight * (1f - t) + _peak * 4f * t * (1f - t);
        }
    }

    private void LetGo()
    {
        float shore = ((IsMine ? _shore.Gap : _shore.MateGap) - 0.5f) * 64f;
        _hops = 0;
        _failed = _waits = _asked = false;
        _pressed = -9999;
        _reach = shore + (IsMine ? _shore.Run : _shore.MateRun) * 64f - 46f;     // the last place where there is water
        _force = 0.62f + 0.38f * _power + (_sweet ? 0.12f : 0f);
        _from = 20f;
        _to = Math.Min(_reach * 0.5f, shore + 34f + 120f * _power);
        _firstHeight = HandHeight;
        _peak = 10f;
        _jumpMs = 470;
        _jumpAge = 0;
        if (!IsMine)
            _theirAim = Math.Max(1, _theirAim);
        _aim = Math.Clamp((int)MathF.Round(_theirAim + Any(-2.4f, 2.4f) + (_sweet ? 1f : 0f)), 1, Notes.Length);
    }

    private int _aim;

    /// <summary>
    /// The stone goes from one touch to the next. A press counts for the nearest touch: a little before it, or a little after,
    /// while the stone is already going up again; without it that jump is the last one.
    /// </summary>
    private void Fly(double ms)
    {
        _jumpAge += ms;
        if (_waits)
        {
            // it has touched the water and nobody has pressed yet
            if (_asked)
            {
                _waits = false;
                Bounce(_pressed - _jumpMs);
                return;
            }
            if (_jumpAge > Good)
            {
                _waits = false;
                Fail();
            }
            return;
        }
        if (_jumpAge < _jumpMs)
            return;

        Vector2 at = Along(_to);
        if (_failed || _force <= 0f)
        {
            Drown(at);
            return;
        }
        double late = _jumpAge - _jumpMs;
        _from = _to;
        if (!IsMine)
        {
            Touch(at);
            NextJump(late);
            if (_hops >= _aim)
            {
                Fail();
                return;
            }
            Count(at, Chance(0.5f));
            return;
        }

        Touch(at);
        double before = _asked ? _jumpMs - _pressed : -1;
        NextJump(late);
        if (_asked)
        {
            Bounce(before);
            return;
        }
        _waits = true;
        _pressed = -9999;
    }

    /// <summary>The next touch, nearer than the one before.</summary>
    private void NextJump(double late)
    {
        _firstHeight = 0f;
        _to = Math.Max(_from, Math.Min(_reach, _from + Math.Max(16f, (_reach - _from) * 0.18f)));
        _peak = Math.Max(13f, 62f * MathF.Pow(0.88f, _hops));
        _jumpMs = Math.Max(285, 640 * Math.Pow(0.93, _hops));
        _jumpAge = late;
    }

    /// <summary>From where it is, with the little strength it has left, it falls into the water.</summary>
    private void Fail()
    {
        float at = Far, height = Height;
        _failed = true;
        _from = at;
        _to = Math.Max(at, Math.Min(_reach, at + 22f));
        _firstHeight = height;
        _peak = Math.Max(4f, 12f - height * 0.3f);
        _jumpMs = 210;
        _jumpAge = 0;
    }

    /// <summary>The press is judged: how many milliseconds before the touch it came, or after it when it is negative.</summary>
    private void Bounce(double before)
    {
        double miss = Math.Abs(before);
        _asked = false;
        _pressed = -9999;
        if (miss > Good)
        {
            Fail();
            return;
        }
        bool fine = miss <= Perfect;
        _force -= fine ? 0.052f : 0.105f;
        Count(Along(_from), fine);
    }

    private void Count(Vector2 at, bool fine)
    {
        SkyTune.Sing(Notes[Math.Min(_hops, Notes.Length - 1)], fine ? 1f : 0.7f);
        _hops++;
        if (IsMine)
        {
            Mine++;
            _best = Math.Max(_best, _hops);
        }
        else
        {
            Theirs++;
        }
        _marks.Add(new Figure(at, _hops, Now, fine));
        if (fine)
            LittleThings.Sparkles(Place, at - new Vector2(0f, 14f), 3, new Color(255, 236, 160), 22f);
        if (_hops is 8 or 12 or 16)
            Leap(at);
    }

    /// <summary>A fish wants to see who is counting so high.</summary>
    private void Leap(Vector2 at)
    {
        var data = ItemRegistry.GetDataOrErrorItem(_hops == 8 ? "(O)145" : _hops == 12 ? "(O)138" : "(O)128");
        Vector2 side = _way.X != 0f ? new Vector2(0f, 60f) : new Vector2(84f, 0f), from = at + side * 0.7f, to = at + side * 0.7f + _way * 118f;
        LittleThings.Splash(Place, from, 3f);
        LittleThings.Toss(Place, data.GetTextureName(), data.GetSourceRect(), from, to, 42, 96f, 3f, new Color(170, 220, 255));
        _fish.Add((to, Now + 42 * 16.7));
        Say("fishSlap", 1500, 0.6f);
    }

    private void Touch(Vector2 at)
    {
        LittleThings.Splash(Place, at, 3f);
        Say("dropItemInWater", Math.Min(2300, 1300 + _hops * 60), 0.5f);
    }

    private void Drown(Vector2 at)
    {
        LittleThings.Splash(Place, at, 4f);
        LittleThings.Bubbles(Place, at, 4);
        Say("dropItemInWater", 700, 0.9f);
        Go(Step.Sink);
        if (IsMine)
            Stand(Me, _facing);
    }

    /// <summary>What they say of a throw, theirs or yours. Not of every one.</summary>
    private void Tell()
    {
        if (IsMine && _hops >= 9)
            Line("stones.wow", 3);
        else if (IsMine && _hops <= 1)
            Line("stones.plop", 2);
        else if (!IsMine && (_hops >= 8 || _hops <= 2))
            Line(_hops >= 8 ? "stones.proud" : "stones.ouch", 2);
        if (!Who.IsEmoting && (_hops >= 9 || _hops <= 1))
            Who.doEmote(_hops >= 9 ? 32 : IsMine ? 20 : 28);
    }

    // ------------------------------------------------------------------ before and after
    internal override void Rest(double ms, bool over)
    {
        if (!over)
            return;
        Camera.Look((_mySpot + _theirSpot) / 2f - new Vector2(0f, 20f), atOnce: false);
    }

    internal override void End()
    {
        Puppet.Stay(Who, 2);
        if (Mine >= Theirs)
            Cheer(Me);
        else
            Stand(Me, 2);
        if (Theirs >= Mine)
            Who.jumpWithoutSound(6f);
    }

    private static double Now => Game1.currentGameTime.TotalGameTime.TotalMilliseconds;

    // ------------------------------------------------------------------ how it is seen
    private static readonly Rectangle StoneAt = new(0, 80, 16, 16);

    internal override void DrawWorld(SpriteBatch b, double now)
    {
        Texture2D little = Game1.content.Load<Texture2D>(LittleThings.TextureName);
        // whoever throws leans back, and then forward
        float back = _way.X != 0f ? -_way.X : 0.6f;
        if (!IsMine && !IsOver)
            Lean(_step == Step.Ready ? back * 0.2f * (float)Math.Clamp((_since - 140) / 240, 0, 1) : _step == Step.Swing ? back * (0.2f - 0.42f * (float)Math.Clamp(_since / SwingMs, 0, 1)) : _step == Step.Fly && _since < 200 ? back * -0.22f * (1f - (float)_since / 200f) : 0f);
        else
            Lean(0f);

        bool flies = _step == Step.Fly || _step == Step.Swing && _since >= SwingMs * 0.62;
        if (!flies && !IsOver && _step is Step.Ready or Step.Charge or Step.Swing)
        {
            // the stone in the hand
            Vector2 side = _way.X != 0f ? new Vector2(_way.X * (_step == Step.Swing ? 22f : -18f), 0f) : new Vector2(18f, 0f);
            Vector2 hand = Thrower + side - new Vector2(0f, HandHeight + (_step == Step.Charge ? 10f : 0f));
            b.Draw(little, Local(hand), StoneAt, Color.White, 0f, new Vector2(8f), 2.4f, SpriteEffects.None, DepthOf(Thrower.Y, 34f));
        }
        if (!flies)
            return;

        Vector2 ground = Along(Far);
        float height = Height;
        int frame = (int)(now / 55) % 4;
        var source = new Rectangle(StoneAt.X + frame * 16, StoneAt.Y, 16, 16);
        Shadow(b, ground, 1.6f, 0.55f);
        // its reflection, under the water
        b.Draw(little, Local(ground + new Vector2(0f, height * 0.6f + 8f)), source, new Color(140, 180, 230) * 0.32f, 0f, new Vector2(8f), 3f, SpriteEffects.FlipVertically, 0.000005f);
        b.Draw(little, Local(ground - new Vector2(0f, height + 6f)), source, Color.White, 0f, new Vector2(8f), 3f, SpriteEffects.None, DepthOf(ground.Y, 10f));
    }

    internal override void DrawAbove(SpriteBatch b, double now)
    {
        if (_step == Step.Fly && IsMine && !_failed)
            Rhythm(b);
        for (int i = _marks.Count - 1; i >= 0; i--)
        {
            Figure mark = _marks[i];
            float t = (float)((now - mark.Born) / 900);
            if (t >= 1f)
            {
                _marks.RemoveAt(i);
                continue;
            }
            float open = Math.Min(1f, t * 7f), scale = (mark.Fine ? 3.5f : 3f) * (1f + 0.5f * (1f - open));
            GameBoard.Number(b, mark.Number, Local(mark.At) - new Vector2(0f, 40f + 46f * MathF.Sqrt(t)), scale, (mark.Fine ? new Color(255, 232, 130) : Color.White) * Math.Min(1f, (1f - t) * 3f));
        }
        for (int i = _fish.Count - 1; i >= 0; i--)
        {
            if (now < _fish[i].Born)
                continue;
            LittleThings.Splash(Place, _fish[i].At, 3f);
            _fish.RemoveAt(i);
        }
        if (IsMine && _step is Step.Ready or Step.Charge && !IsOver)
            Strength(b, now);
    }

    /// <summary>The ring that closes over the place where the stone is going to touch: that is the moment.</summary>
    private void Rhythm(SpriteBatch b)
    {
        // just after the touch it is still time for the last one
        double left = _waits ? -_jumpAge : _jumpMs - _jumpAge;
        Vector2 at = _waits ? Along(_from) : Along(_to);
        bool now = Math.Abs(left) <= Good, best = Math.Abs(left) <= Perfect;
        float open = (float)Math.Clamp(left / 520, 0, 1);
        Color tone = _asked ? new Color(150, 160, 190) : best ? new Color(255, 214, 84) : now ? new Color(255, 244, 190) : Color.White;
        Ring(b, at, 17f, new Color(30, 44, 92) * 0.55f, 6, 1f, 20);
        Ring(b, at, 17f, tone, 4, 1f, 20);
        if (left > 0)
            Ring(b, at, 17f + 74f * open, tone * (1f - open * 0.55f), 4, 1f, 30);
        else if (now)
            Ring(b, at, 17f + (float)-left * 0.16f, tone, 4, 1f, 26);
    }

    /// <summary>The strength of the arm: a bow of dots beside the head, with the best part in gold.</summary>
    private void Strength(SpriteBatch b, double now)
    {
        Vector2 middle = Local(new Vector2(Me.Position.X + 32f, Me.Position.Y - 8f));
        float side = _way.X > 0f ? -1f : 1f, needle = _step == Step.Charge ? Needle(_charge) : 0f;
        const int dots = 21;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < dots; i++)
            {
                float t = i / (dots - 1f), way = (0.42f - t * 0.92f) * MathF.PI * 0.62f;
                var at = new Vector2(middle.X + side * MathF.Cos(way) * 62f, middle.Y + MathF.Sin(way) * 70f);
                bool sweet = t is >= SweetFrom and <= SweetTo, lit = t <= needle && _step == Step.Charge;
                int size = sweet ? 8 : 6, rim = pass == 0 ? 3 : 0;
                Color tone = pass == 0 ? new Color(34, 26, 54) : sweet ? lit ? new Color(255, 246, 176) : new Color(246, 180, 50) : lit ? new Color(120, 226, 255) : new Color(108, 112, 150);
                b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(at.X) - size / 2 - rim, (int)MathF.Round(at.Y) - size / 2 - rim, size + rim * 2, size + rim * 2), tone);
            }
        }
        if (_step == Step.Ready)
        {
            float beat = 0.6f + 0.4f * MathF.Sin((float)now * 0.008f);
            CloudBits.Draw(b, CloudBit.Star, middle + new Vector2(side * 62f, -58f), Color.White * beat, 4f);
        }
    }

    internal override void Clear() => _marks.Clear();
}
