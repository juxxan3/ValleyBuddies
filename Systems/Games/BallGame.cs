using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// v13.4.0 A beach ball between the two of them, and it must not touch the sand. Each touch is a note of a song: the longer they keep the
/// ball in the air, the more of it is heard. They play on the same side.
/// </summary>
internal sealed class BallGame : SeasonGame
{
    private enum Step { Serve, Fly, Fall }

    private const string Sheet = "assets/games/beach_ball.png";
    private const int Throws = 3, Frames = 8;
    private const float Reach = 92f, Hand = 78f, Pace = 5.4f;
    private const double ServeMs = 1250, FallMs = 1300, EarlyMs = 200, LateMs = 100;

    private static readonly int[] Tune = { 0, 4, 7, 4, 5, 9, 7, 4, 2, 5, 9, 5, 7, 11, 7, 2, 0, 4, 7, 12, 11, 9, 7, 5, 4, 7, 5, 2, 4, 2, 0, 0 };

    private Rectangle _field;
    private Vector2 _from, _to, _gust;
    private Step _step;
    private double _since, _flight, _pressed = -9999;
    private float _peak, _first, _spin;
    private int _streak, _best, _lost, _golden;
    private bool _toMe, _misses, _hasGust, _isSent;

    internal BallGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Ball, who, me, camera)
    {
    }

    internal override bool IsTogether => true;

    internal override bool IsFree => true;

    internal override bool IsOver => _lost >= Throws && _step == Step.Fall && _since >= FallMs;

    internal override int Mark => _best;

    internal override int Medal => _best >= 30 ? 3 : _best >= 18 ? 2 : _best >= 8 ? 1 : 0;

    internal override string TogetherKey => "game.ball.done";

    internal override string ProudKind => "ball.proud";

    internal override Rectangle Floor => new(_field.X / 64, _field.Y / 64, _field.Width / 64, _field.Height / 64);

    internal override bool FindRoom()
    {
        if (GameRoom.Field(Place, Who, Me.getStandingPosition(), new Point(13, 8), new Point(12, 7), new Point(11, 6), new Point(10, 6), new Point(9, 5), new Point(8, 5)) is not { } room)
            return false;
        _field = new Rectangle(room.X * 64, room.Y * 64, room.Width * 64, room.Height * 64);
        return true;
    }

    private Vector2 MyHome => new(_field.Center.X - _side * _field.Width * 0.24f, _field.Center.Y + 10f);

    private Vector2 TheirHome => new(_field.Center.X + _side * _field.Width * 0.24f, _field.Center.Y + 10f);

    private float _side = 1f;

    internal override void Set()
    {
        _side = Me.getStandingPosition().X <= _field.Center.X ? 1f : -1f;
        PutMe(MyHome, _side > 0f ? 1 : 3);
        Puppet.Put(Who, TheirHome, _side > 0f ? 3 : 1);
        Camera.Look(new Vector2(_field.Center.X, _field.Center.Y - 50f), atOnce: true);
        Go(Step.Serve);
    }

    private void Go(Step step) => (_step, _since) = (step, 0);

    // ------------------------------------------------------------------ playing
    internal override void Press(Vector2 world, bool pointing)
    {
        _pressed = Age;
        if (_step == Step.Fly && _toMe && _flight - _since is > -LateMs and < EarlyMs + 90 && Me.yJumpOffset == 0)
            Me.jump(4f);
    }

    internal override void Play(double ms)
    {
        _since += ms;
        _spin += (float)ms * (_step == Step.Serve ? 0f : 0.011f);
        Vector2 feet = MyFeet, inside = new(Math.Clamp(feet.X, _field.Left + 6f, _field.Right - 6f), Math.Clamp(feet.Y, _field.Top + 14f, _field.Bottom - 6f));
        if (inside != feet)
            Me.Position += inside - feet;
        switch (_step)
        {
            case Step.Serve:
                if (!_isSent)
                    Puppet.Walk(Who, TheirHome, Pace, _side > 0f ? 3 : 1);
                _isSent = true;
                if (_since < ServeMs)
                    break;
                _streak = 0;
                Say("throw", 1100);
                Send(TheirFeet, toMe: true, Hand + 30f);
                break;
            case Step.Fly:
                Blow();
                if (_since >= _flight)
                    Meet();
                break;
            case Step.Fall when _since >= FallMs && _lost < Throws:
                _isSent = false;
                Go(Step.Serve);
                break;
        }
    }

    /// <summary>Off it goes, farther and faster the longer they have been at it. There is always time to get there.</summary>
    private void Send(Vector2 from, bool toMe, float first)
    {
        float hard = Math.Min(1f, _streak / 34f);
        _toMe = toMe;
        _from = from;
        _first = first;
        _flight = MathHelper.Lerp(1560f, 1040f, hard) + Any(-60f, 60f);
        _peak = 120f + (float)_flight * 0.075f;
        Vector2 feet = toMe ? MyFeet : TheirFeet, home = toMe ? MyHome : TheirHome;
        float most = Math.Min(MathHelper.Lerp(96f, 330f, hard), Pace * 60f * ((float)_flight - 260f) / 1000f + Reach * 0.4f), way = Any(0f, MathF.Tau);
        _to = Inside(Vector2.Lerp(feet, home, 0.35f) + new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f) * most * Any(0.55f, 1f));
        _hasGust = _streak >= 10 && Chance(0.24f);
        _gust = new Vector2(Chance(0.5f) ? 1f : -1f, Any(-0.4f, 0.4f)) * Any(70f, 120f);
        _misses = !toMe && Chance(_streak < 12 ? 0.012f : _streak < 26 ? 0.05f : 0.1f);
        Go(Step.Fly);
        if (!toMe)
            Puppet.Walk(Who, _to + (_misses ? Vector2.Normalize(TheirFeet - _to + new Vector2(0.1f, 0f)) * 120f : new Vector2(0f, 10f)), Pace);
    }

    private Vector2 Inside(Vector2 at) => new(Math.Clamp(at.X, _field.Left + 40f, _field.Right - 40f), Math.Clamp(at.Y, _field.Top + 40f, _field.Bottom - 30f));

    /// <summary>Halfway, the wind from the sea may take it somewhere else.</summary>
    private void Blow()
    {
        if (!_hasGust || _since < _flight * 0.4)
            return;
        _hasGust = false;
        Vector2 at = Ground;
        _to = Inside(_to + _gust);
        // from where it is now, so that it does not jump
        float left = (float)(1 - _since / _flight);
        _from = (at - _to * (1f - left)) / left;
        Say("breathout", 1500, 0.8f);
        for (int i = 0; i < 3; i++)
            LittleThings.Puffs(Place, at - new Vector2(_gust.X * (0.5f + i * 0.4f), Height + i * 16f - 16f), Color.White, 1, 2.4f, 0.1f, MathF.Sign(_gust.X) * 1.6f);
        if (!_toMe)
            Puppet.Walk(Who, _to + new Vector2(0f, 10f), Pace * 1.25f);
    }

    private void Meet()
    {
        bool isThere = _toMe ? new Vector2(MyFeet.X - _to.X, (MyFeet.Y - _to.Y) * 1.2f).Length() < Reach : !_misses;
        double contact = Age - (_since - _flight);
        bool isPerfect = _toMe && isThere && _pressed > contact - EarlyMs;
        if (isThere && _toMe && !isPerfect && _since < _flight + LateMs)
            return;                                 // the hand may still come
        if (!isThere)
        {
            _lost++;
            Say("dwop", 800);
            if (_streak >= 3)
                Line(_toMe ? "ball.miss" : "ball.sorry", 3);
            Go(Step.Fall);
            return;
        }
        _streak++;
        _best = Math.Max(_best, _streak);
        Mine += isPerfect ? 2 : 1;
        _golden = isPerfect ? _golden + 1 : 0;
        if (!_toMe)
            Who.jump(4f);
        else if (Me.yJumpOffset == 0)
            Me.jump(3.4f);
        SkyTune.Sing(Tune[(_streak - 1) % Tune.Length], 0.8f);
        Say("woodyStep", 1900, 0.8f);
        if (isPerfect)
            LittleThings.Sparkles(Place, _to - new Vector2(0f, Hand), 6, new Color(255, 226, 120));
        if (_streak % 10 == 0)
        {
            LittleThings.Confetti(Place, _to - new Vector2(0f, Hand), 18);
            Line("ball.wow", 3);
        }
        _pressed = -9999;
        Send(_to, !_toMe, Hand);
    }

    private float Part => (float)Math.Clamp(_since / _flight, 0, 1);

    private Vector2 Ground => _step switch
    {
        Step.Serve => TheirFeet + new Vector2(0f, 4f),
        Step.Fly => Vector2.Lerp(_from, _to, Part),
        _ => _to + Vector2.Normalize(_to - _from + new Vector2(0.1f, 0f)) * 70f * MathF.Min(1f, (float)_since / 900f)
    };

    private float Height
    {
        get
        {
            if (_step == Step.Serve)
                return 118f + 5f * MathF.Sin((float)_since * 0.006f);
            if (_step == Step.Fly)
                return MathHelper.Lerp(_first, Hand, Part) + _peak * 4f * Part * (1f - Part);
            float t = (float)_since / 1000f;
            if (t < 0.24f)
                return Hand * (1f - t * t / 0.0576f);
            (float from, float lasts, float high) = t < 0.66f ? (0.24f, 0.42f, 46f) : (0.66f, 0.28f, 18f);
            float u = Math.Clamp((t - from) / lasts, 0f, 1f);
            return high * 4f * u * (1f - u);
        }
    }

    internal override void End()
    {
        LittleThings.Confetti(Place, (MyFeet + TheirFeet) / 2f - new Vector2(0f, 90f), 14 + Medal * 12);
        if (Medal > 0)
            Cheer(Me);
        else
            Stand(Me, 2);
    }

    // ------------------------------------------------------------------ how it is seen
    internal override void DrawWorld(SpriteBatch b, double now)
    {
        Vector2 ground = Ground;
        float high = Height;
        Shadow(b, ground + new Vector2(0f, 6f), Math.Max(1.6f, 4.2f - high / 90f), 0.5f);
        if (_step == Step.Fly)
        {
            // where it is going to come down: the ring closes on it
            Color tone = _toMe ? new Color(232, 74, 92) : new Color(64, 150, 226), dark = new Color(58, 30, 66);
            float closing = MathHelper.Lerp(132f, 40f, Part), clear = _toMe ? 1f : 0.55f;
            Ring(b, _to, 40f, dark * clear, 12, 0.000004f, 16);
            Ring(b, _to, 40f, Color.White * clear, 8, 0.000005f, 16);
            Ring(b, _to, closing, dark * (clear * 0.8f), 12, 0.0000055f, 24);
            Ring(b, _to, closing, tone * clear, 8, 0.000006f, 24);
        }
        b.Draw(WardrobeModule.Art(Sheet), Local(ground) - new Vector2(0f, high), new Rectangle((int)_spin % Frames * 16, 0, 16, 16), Color.White, 0f, new Vector2(8f, 14f), 4f, SpriteEffects.None,
            DepthOf(ground.Y + (_step == Step.Serve ? 6f : 30f)));
    }

    internal override void DrawAbove(SpriteBatch b, double now)
    {
        if (_step == Step.Fly && _streak >= 2)
            GameBoard.Number(b, _streak, Local(new Vector2(_field.Center.X, _field.Top + 26f)), 5f + 1.4f * Math.Max(0f, 1f - (float)_since / 260f), _golden > 2 ? new Color(255, 226, 120) : Color.White);
        // the balls that are left
        for (int i = 0; i < Throws; i++)
        {
            b.Draw(WardrobeModule.Art(Sheet), Local(new Vector2(_field.Center.X + (i - 1) * 40f - 16f, _field.Top + 62f)), new Rectangle(0, 0, 16, 16), i < Throws - _lost ? Color.White : new Color(40, 40, 70) * 0.45f, 0f,
                Vector2.Zero, 2f, SpriteEffects.None, 1f);
        }
    }
}
