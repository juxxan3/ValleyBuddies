using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// Two kites over the valley, and nobody against anybody: the wind brings hearts, seeds and stars, and the two of them catch
/// what they can. When the kites cross in the air they greet each other, and a cloud with a bad temper tangles the string.
/// It is played on the hill of the stars, so everything here is counted from the corner of the screen, in pixels of the world.
/// </summary>
internal sealed class KitesGame : SeasonGame
{
    private const int Knots = 9;
    private const float Apart = 88f, Together = 60f;
    private const double TangledMs = 1250, GreetEvery = 2600, HopMs = 340, CloserMs = 1100;

    private enum Gift { Heart, Seed, Star, Storm }

    private sealed class Thing
    {
        public Gift Kind;
        public Vector2 At, Pace;
        public float Phase, Wave;
    }

    private sealed class Kite
    {
        public KiteInk.Kite Look;
        public Vector2 At, Pace, Target;
        public readonly Vector2[] Tail = new Vector2[Knots];
        public double Tangled = -9999, Spun = -9999, Hopped = -9999;
        public float Turn;

        public bool IsTangled(double now) => now - Tangled < TangledMs;
    }

    private readonly record struct Pop(Vector2 At, int Worth, double Born, Color Tone);

    private readonly Kite _mine = new(), _theirs = new();
    private readonly List<Thing> _things = new();
    private readonly List<Pop> _pops = new();
    private readonly List<TemporaryAnimatedSprite> _bits = new();
    private KiteSky _scene = null!;
    private Pet? _pet;
    private Rectangle _sky;                                        // the piece of the screen where the kites fly
    private float _side;                                            // -1 when the farmer is at the left
    private Vector2 _mySpot, _theirSpot;
    private double _next = 900, _greeted = -9999, _whim, _whimMs = 1500, _over;
    private int _wave;
    private float _loop;
    private Vector2 _mouse = new(float.NaN, 0f);

    internal KitesGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Kites, who, me, camera)
    {
    }

    internal override double Length => 50000;

    internal override bool IsTogether => true;

    internal override bool IsOver => Age >= Length;

    internal override double Finale => 3400;

    internal override double PhotoMs => 2500;

    internal override bool HasScene => true;

    internal override int Medal => Mine >= 74 ? 3 : Mine >= 44 ? 2 : Mine >= 18 ? 1 : 0;

    private static double Now => Game1.currentGameTime.TotalGameTime.TotalMilliseconds;

    /// <summary>On the hill there is always room; here they only look up.</summary>
    internal override bool FindRoom()
    {
        _side = Me.getStandingPosition().X <= Who.getStandingPosition().X ? -1f : 1f;
        return true;
    }

    internal override void Prepare()
    {
        _scene = KiteSky.Of(Game1.viewport.Width, Game1.viewport.Height, SkyDisc.Over(Place));
        _pet = Me.getPet();
    }

    internal override void Set()
    {
        Me.faceDirection(0);
        Puppet.Stay(Who, 0);
        Frame();
        _mine.Look = KiteInk.Of(Me);
        _theirs.Look = KiteInk.Of(Who);
        Launch(_mine, _mySpot + new Vector2(_side * 40f, -150f), new Vector2(_sky.Center.X + _side * 190f, _sky.Center.Y));
        Launch(_theirs, _theirSpot + new Vector2(-_side * 40f, -150f), new Vector2(_sky.Center.X - _side * 190f, _sky.Center.Y - 20f));
        Say("wind", 1300, 0.7f);
    }

    /// <summary>Everything in its place for the size of the screen, that can change in the middle of a game.</summary>
    private void Frame()
    {
        _scene = KiteSky.Of(Game1.viewport.Width, Game1.viewport.Height, SkyDisc.Over(Place));
        _mySpot = _scene.Spot(_side * Apart);
        _theirSpot = _scene.Spot(-_side * Apart);
        _sky = new Rectangle(60, 132, Game1.viewport.Width - 120, Math.Max(200, (int)_mySpot.Y - 132 - 176));
    }

    private static void Launch(Kite kite, Vector2 from, Vector2 to)
    {
        kite.At = from;
        kite.Target = to;
        kite.Pace = Vector2.Zero;
        for (int i = 0; i < Knots; i++)
            kite.Tail[i] = from + new Vector2(0f, i * 13f);
    }

    // ------------------------------------------------------------------ playing
    internal override void Rest(double ms, bool over)
    {
        if (!_scene.Suits(Game1.viewport.Width, Game1.viewport.Height))
            Frame();
        if (over)
        {
            // they come closer, and the kites come down with them, side by side
            _over += ms;
            Vector2 middle = (_mySpot + TheirPlace) / 2f - new Vector2(0f, 190f);
            float way = (float)_over * 0.0023f;
            _mine.Target = middle + new Vector2(_side * 88f + MathF.Cos(way) * 20f, MathF.Sin(way) * 11f);
            _theirs.Target = middle + new Vector2(-_side * 88f - MathF.Cos(way) * 20f, MathF.Sin(way) * 11f);
            if (_over >= CloserMs && _over - ms < CloserMs && !Who.IsEmoting)
                Who.doEmote(CloudWheel.IsRomantic(Who) ? 20 : 32);
        }
        Fly(_mine, ms);
        Fly(_theirs, ms);
        foreach (Thing thing in _things)
            thing.At += thing.Pace * (float)ms;
        Float();
    }

    /// <summary>Where the companion is: beside you once the game is over.</summary>
    private Vector2 TheirPlace
    {
        get
        {
            float t = (float)Math.Clamp(_over / CloserMs, 0, 1);
            return Vector2.Lerp(_theirSpot, _scene.Spot(_side * (Apart - Together)), t);
        }
    }

    private bool IsWalking => _over > 0 && _over < CloserMs;

    internal override void Play(double ms)
    {
        if (!_scene.Suits(Game1.viewport.Width, Game1.viewport.Height))
            Frame();
        Steer(ms);
        Think(ms);
        Fly(_mine, ms);
        Fly(_theirs, ms);
        _next -= ms;
        if (_next <= 0 && Age < Length - 2500)
        {
            Bring();
            _next = Any(1500f, 2250f) - Age / Length * 420;
        }
        double now = Now;
        for (int i = _things.Count - 1; i >= 0; i--)
        {
            Thing thing = _things[i];
            thing.At += thing.Pace * (float)ms;
            thing.Phase += (float)ms * 0.0028f;
            if (thing.At.X < _sky.Left - 130f || thing.At.X > _sky.Right + 460f)
            {
                _things.RemoveAt(i);
                continue;
            }
            Vector2 at = Seen(thing);
            float reach = thing.Kind == Gift.Storm ? 46f : 50f;
            Kite? who = !_mine.IsTangled(now) && Vector2.Distance(_mine.At, at) < reach ? _mine : !_theirs.IsTangled(now) && Vector2.Distance(_theirs.At, at) < reach ? _theirs : null;
            if (who == null)
                continue;
            if (thing.Kind == Gift.Storm)
                Tangle(who, at);
            else
                Take(thing, at, who);
            if (thing.Kind != Gift.Storm)
                _things.RemoveAt(i);
        }
        Greet(now);
        Float();
    }

    private static Vector2 Seen(Thing thing) => thing.At + new Vector2(0f, MathF.Sin(thing.Phase) * thing.Wave);

    /// <summary>The kite of the farmer goes after the pointer; without a mouse, the keys or the stick push it.</summary>
    private void Steer(double ms)
    {
        var mouse = new Vector2(Game1.getMouseX(ui_scale: false), Game1.getMouseY(ui_scale: false));
        bool moved = !float.IsNaN(_mouse.X) && mouse != _mouse;
        _mouse = mouse;
        var push = Vector2.Zero;
        KeyboardState keys = Game1.input.GetKeyboardState();
        GamePadState pad = Game1.input.GetGamePadState();
        if (Game1.isOneOfTheseKeysDown(keys, Game1.options.moveLeftButton) || pad.IsButtonDown(Buttons.DPadLeft))
            push.X -= 1f;
        if (Game1.isOneOfTheseKeysDown(keys, Game1.options.moveRightButton) || pad.IsButtonDown(Buttons.DPadRight))
            push.X += 1f;
        if (Game1.isOneOfTheseKeysDown(keys, Game1.options.moveUpButton) || pad.IsButtonDown(Buttons.DPadUp))
            push.Y -= 1f;
        if (Game1.isOneOfTheseKeysDown(keys, Game1.options.moveDownButton) || pad.IsButtonDown(Buttons.DPadDown))
            push.Y += 1f;
        push += new Vector2(pad.ThumbSticks.Left.X, -pad.ThumbSticks.Left.Y);
        if (push.LengthSquared() > 0.03f)
            _mine.Target += push * 0.62f * (float)ms;
        else if (moved)
            _mine.Target = mouse;
        _mine.Target = Inside(_mine.Target);
    }

    private Vector2 Inside(Vector2 at) => new(Math.Clamp(at.X, _sky.Left, _sky.Right), Math.Clamp(at.Y, _sky.Top, _sky.Bottom));

    private void Fly(Kite kite, double ms)
    {
        double now = Now;
        float ticks = (float)ms / 16.67f;
        if (kite.IsTangled(now))
        {
            // it falls turning on itself until the string is free
            kite.Turn += 0.24f * ticks;
            kite.Pace = Vector2.Lerp(kite.Pace, new Vector2(MathF.Sin((float)now * 0.01f) * 1.6f, 1.5f), 0.1f * ticks);
        }
        else
        {
            float breeze = MathF.Sin((float)now * 0.0011f + (ReferenceEquals(kite, _mine) ? 0f : 2f));
            Vector2 way = kite.Target + new Vector2(breeze * 9f, MathF.Cos((float)now * 0.0016f) * 8f) - kite.At;
            kite.Pace += (way * 0.0125f - kite.Pace * 0.155f) * ticks;
            float turn = Math.Clamp(kite.Pace.X * 0.07f, -0.95f, 0.95f) + breeze * 0.05f;
            if (now - kite.Spun < 520)
                turn += (float)((now - kite.Spun) / 520) * MathF.Tau;
            while (kite.Turn - turn > MathF.PI)
                kite.Turn -= MathF.Tau;
            kite.Turn = now - kite.Spun < 520 ? turn : kite.Turn + (turn - kite.Turn) * Math.Min(1f, 0.2f * ticks);
        }
        kite.At += kite.Pace * ticks;
        kite.At = new Vector2(Math.Clamp(kite.At.X, _sky.Left - 20f, _sky.Right + 20f), Math.Clamp(kite.At.Y, _sky.Top - 20f, _sky.Bottom + 90f));

        // each knot of the tail follows the one before
        Vector2 from = kite.At + Vector2.Transform(new Vector2(0f, 40f), Matrix.CreateRotationZ(kite.Turn));
        for (int i = 0; i < Knots; i++)
        {
            Vector2 wish = kite.Tail[i] + new Vector2(-1.1f - MathF.Sin((float)now * 0.006f + i * 0.8f) * 0.9f, 0.9f) * ticks, off = wish - from;
            float far = off.Length();
            kite.Tail[i] = far > 14f ? from + off / far * 14f : wish;
            from = kite.Tail[i];
        }
    }

    // ------------------------------------------------------------------ what the wind brings
    private void Bring()
    {
        float x = _sky.Right + 100f, y = Any(_sky.Top + 50f, _sky.Bottom - 50f), pace = -Any(0.105f, 0.15f);
        _wave++;
        if (_wave % 5 == 0)
        {
            _things.Add(new Thing { Kind = Gift.Star, At = new Vector2(x, y), Pace = new Vector2(pace * 1.35f, 0f), Phase = Any(0f, 6f), Wave = 46f });
            return;
        }
        if (_wave % 4 == 3)
        {
            _things.Add(new Thing { Kind = Gift.Storm, At = new Vector2(x + 60f, y), Pace = new Vector2(pace * 0.8f, 0f), Phase = Any(0f, 6f), Wave = 16f });
            y = y < _sky.Center.Y ? Any(_sky.Center.Y + 30f, _sky.Bottom - 40f) : Any(_sky.Top + 40f, _sky.Center.Y - 30f);
        }
        Gift kind = Chance(0.55f) ? Gift.Heart : Gift.Seed;
        int many = Dice.Next(4, 7), shape = Dice.Next(4);
        for (int i = 0; i < many; i++)
        {
            float t = i / (many - 1f) - 0.5f;
            Vector2 off = shape switch
            {
                0 => new Vector2(i * 54f, -70f * MathF.Cos(t * MathF.PI)),
                1 => new Vector2(i * 50f, t * 130f),
                2 => new Vector2(i * 52f, 34f * (i % 2 == 0 ? 1f : -1f)),
                _ => new Vector2(MathF.Cos(i * MathF.Tau / many) * 62f + 60f, MathF.Sin(i * MathF.Tau / many) * 56f)
            };
            _things.Add(new Thing { Kind = kind, At = new Vector2(x + off.X, Math.Clamp(y + off.Y, _sky.Top + 18f, _sky.Bottom - 14f)), Pace = new Vector2(pace, 0f), Phase = i * 0.5f, Wave = kind == Gift.Seed ? 11f : 5f });
        }
    }

    private static readonly int[] Scale = { -5, -3, 0, 2, 4, 7, 9, 12 };
    private int _run;
    private double _ranAt = -9999;

    /// <summary>Whoever catches it, it belongs to both.</summary>
    private void Take(Thing thing, Vector2 at, Kite kite)
    {
        double now = Now;
        int worth = thing.Kind == Gift.Star ? 5 : 1;
        // one after another they make a tune
        _run = now - _ranAt < 900 ? Math.Min(_run + 1, Scale.Length - 1) : 0;
        _ranAt = now;
        SkyTune.Sing(thing.Kind == Gift.Star ? 12 : Scale[_run], ReferenceEquals(kite, _mine) ? 0.8f : 0.5f);
        Mine += worth;
        _pops.Add(new Pop(at, worth, now, thing.Kind == Gift.Star ? new Color(255, 224, 110) : Color.White));
        if (thing.Kind == Gift.Star)
        {
            kite.Spun = kite.Hopped = now;
            Show(() => LittleThings.Sparkles(Place, at, 7, new Color(255, 236, 150), 44f));
            Say("yoba", 1500, 0.5f);
        }
    }

    private void Tangle(Kite kite, Vector2 at)
    {
        kite.Tangled = Now;
        Mine = Math.Max(0, Mine - 2);
        Say("thunder_small", 1300, 0.8f);
        Show(() => LittleThings.Puffs(Place, at, new Color(150, 156, 190), 3, 4f, 0.5f, 0.6f));
        if (ReferenceEquals(kite, _mine))
            Rumble.rumbleAndFade(0.6f, 260f);
        else if (Chance(0.7f))
            Line("kites.storm", 2);
    }

    /// <summary>The two kites touch in the air: both turn, and it is worth three.</summary>
    private void Greet(double now)
    {
        if (now - _greeted < GreetEvery || _mine.IsTangled(now) || _theirs.IsTangled(now) || Vector2.Distance(_mine.At, _theirs.At) > 62f)
            return;
        _greeted = _mine.Spun = _theirs.Spun = _mine.Hopped = _theirs.Hopped = now;
        Mine += 3;
        Vector2 at = (_mine.At + _theirs.At) / 2f;
        _pops.Add(new Pop(at, 3, now, new Color(255, 170, 196)));
        Show(() =>
        {
            LittleThings.Hearts(Place, at, 3);
            LittleThings.Sparkles(Place, at, 5, new Color(255, 190, 220), 40f);
        });
        SkyTune.Sing(4, 0.8f);
        SkyTune.Sing(9, 0.8f);
        if (!Who.IsEmoting && Chance(0.5f))
            Who.doEmote(CloudWheel.IsRomantic(Who) ? 20 : 32);
    }

    // ------------------------------------------------------------------ the small things that float here and not on the map
    private void Show(Action small)
    {
        LittleThings.Stage = _bits;
        try
        {
            small();
        }
        finally
        {
            LittleThings.Stage = null;
        }
    }

    private void Float()
    {
        for (int i = _bits.Count - 1; i >= 0; i--)
        {
            if (_bits[i].update(Game1.currentGameTime))
                _bits.RemoveAt(i);
        }
    }

    // ------------------------------------------------------------------ the kite of the companion
    private void Think(double ms)
    {
        _whim += ms;
        double now = Now;
        Thing? best = null;
        float least = float.MaxValue;
        foreach (Thing thing in _things)
        {
            Vector2 at = Seen(thing);
            if (thing.Kind == Gift.Storm || at.X < _sky.Left + 30f || at.X > _sky.Right + 40f)
                continue;
            float far = Vector2.Distance(at, _theirs.At), yours = Vector2.Distance(at, _mine.At);
            float cost = far * (thing.Kind == Gift.Star ? 0.45f : 1f) + (yours < far * 0.8f ? 240f : 0f);
            if (cost < least)
                (best, least) = (thing, cost);
        }
        Vector2 goal;
        if (_whim > _whimMs && now - _greeted > 6500)
        {
            // they come to greet you
            goal = _mine.At;
            if (_whim > _whimMs + 2600)
            {
                _whim = 0;
                _whimMs = Any(3500f, 7000f);
            }
        }
        else if (best != null && least < 620f)
        {
            goal = Seen(best) + best.Pace * 130f;
        }
        else
        {
            _loop += (float)ms * 0.0026f;
            goal = new Vector2(_sky.Center.X + MathF.Cos(_loop) * _sky.Width * 0.2f, _sky.Center.Y + MathF.Sin(_loop * 2f) * _sky.Height * 0.24f);
        }
        foreach (Thing thing in _things)
        {
            if (thing.Kind != Gift.Storm)
                continue;
            Vector2 away = _theirs.At - Seen(thing);
            float far = Math.Max(1f, away.Length());
            if (far < 150f)
                goal += away / far * (170f - far) * 1.5f;
        }
        _theirs.Target = Inside(Vector2.Lerp(_theirs.Target, goal, Math.Min(1f, 0.055f * (float)ms / 16.67f)));
    }

    internal override void End() => _things.RemoveAll(static thing => thing.Kind == Gift.Storm);

    internal override void Clear()
    {
        _things.Clear();
        _pops.Clear();
        _bits.Clear();
    }

    // ------------------------------------------------------------------ how it is seen
    internal override void DrawAbove(SpriteBatch b, double now)
    {
        _scene.DrawBack(b, now);
        _scene.DrawWind(b, now);
        foreach (Thing thing in _things)
            DrawThing(b, thing, now);
        // the farmer holds it up with both arms; the neighbors have theirs at their sides
        DrawKite(b, _theirs, TheirPlace + new Vector2(-_side * 23f, -42f - Hop(_theirs, now)), now);
        DrawKite(b, _mine, _mySpot + new Vector2(_side * 21f, -97f - Hop(_mine, now)), now);
        DrawPet(b, now);
        DrawPeople(b, now);
        _scene.DrawFront(b, now);
        foreach (TemporaryAnimatedSprite bit in _bits)
            bit.draw(b, localPosition: true);
        for (int i = _pops.Count - 1; i >= 0; i--)
        {
            Pop pop = _pops[i];
            float t = (float)((now - pop.Born) / 760);
            if (t >= 1f)
            {
                _pops.RemoveAt(i);
                continue;
            }
            GameBoard.Number(b, pop.Worth, pop.At - new Vector2(0f, 34f + 40f * MathF.Sqrt(t)), pop.Worth > 1 ? 4f : 3f, pop.Tone * Math.Min(1f, (1f - t) * 3f));
        }
    }

    // ------------------------------------------------------------------ the two of them, from behind
    /// <summary>How high somebody is in a small jump of joy.</summary>
    private static float Hop(Kite kite, double now)
    {
        double t = (now - kite.Hopped) / HopMs;
        return t is >= 0 and < 1 ? MathF.Round(MathF.Sin((float)t * MathF.PI) * 5f) * KiteSky.Px : 0f;
    }

    internal override Vector2? HeadInScene => TheirPlace + new Vector2(0f, 14f - Who.Sprite.SpriteHeight * 4f - Hop(_theirs, Now));

    internal override Vector2 PhotoAt => (_mySpot + TheirPlace) / 2f - new Vector2(0f, 120f) + new Vector2(Game1.viewport.X, Game1.viewport.Y);

    private static void Shade(SpriteBatch b, Vector2 feet, float scale = 4f)
    {
        Texture2D shadow = Game1.shadowTexture;
        b.Draw(shadow, feet, shadow.Bounds, Color.White * 0.85f, 0f, new Vector2(shadow.Width / 2f, shadow.Height / 2f), scale, SpriteEffects.None, 1f);
    }

    /// <summary>The hour paints whoever is on the hill too: their picture times a color, the only way for somebody dressed in many pieces.</summary>
    private void Light(SpriteBatch b, bool on)
    {
        if (_scene.People is not { } light)
            return;
        b.End();
        b.Begin(SpriteSortMode.Deferred, on ? light : BlendState.AlphaBlend, SamplerState.PointClamp);
    }

    /// <summary>The pet of the farmer came with them, and prefers a nap on the grass.</summary>
    private void DrawPet(SpriteBatch b, double now)
    {
        // every pet of the game sleeps in the same two pictures of its sheet
        const int nap = 28;
        if (_pet?.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        int wide = _pet.Sprite.SpriteWidth, tall = _pet.Sprite.SpriteHeight;
        if (((nap + 1) / (sheet.Width / wide) + 1) * tall > sheet.Height)
            return;
        Vector2 at = _scene.Spot(_side * (Apart + 122f)) + new Vector2(0f, 14f);
        Shade(b, at + new Vector2(0f, -4f), 5f);
        Light(b, on: true);
        b.Draw(sheet, at, Game1.getSourceRectForStandardTileSheet(sheet, nap + (int)(now / 1000) % 2, wide, tall), Color.White, 0f, new Vector2(wide / 2f, tall), 4f, _side < 0f ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 1f);
        Light(b, on: false);
        for (int i = 0; i < 2; i++)
        {
            float t = (float)((now / 2600 + i * 0.5) % 1);
            CloudBits.Draw(b, i == 0 ? CloudBit.Z : CloudBit.ZSmall, at + new Vector2(_side * (18f + MathF.Sin(t * 7f) * 6f), -58f - t * 46f), Color.White * Math.Min(1f, (1f - t) * 2.4f), 3f);
        }
    }

    private void DrawPeople(SpriteBatch b, double now)
    {
        Vector2 theirs = TheirPlace;
        Shade(b, _mySpot);
        Shade(b, theirs);
        Light(b, on: true);
        int wide = Who.Sprite.SpriteWidth, tall = Who.Sprite.SpriteHeight, step = (int)(now / 130) % 4;
        int frame = IsWalking ? (_side < 0f ? 12 : 4) + step : 8;
        Texture2D sheet = Who.Sprite.Texture;
        b.Draw(sheet, theirs + new Vector2(0f, 4f - Hop(_theirs, now)), Game1.getSourceRectForStandardTileSheet(sheet, frame, wide, tall), Color.White, 0f, new Vector2(wide / 2f, tall), 4f, SpriteEffects.None, 1f);

        bool before = FarmerRenderer.isDrawingForUI;
        FarmerRenderer.isDrawingForUI = true;
        Me.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(12, 0, secondaryArm: true, flip: false), 12, new Rectangle(0, 64, 16, 32), _mySpot + new Vector2(-32f, -124f - Hop(_mine, now)), Vector2.Zero, 0.8f, 0, Color.White, 0f, 1f, Me);
        FarmerRenderer.isDrawingForUI = before;
        Light(b, on: false);

        if (!Who.IsEmoting)
            return;
        Texture2D emotes = Game1.emoteSpriteSheet;
        b.Draw(emotes, theirs + new Vector2(-32f, 4f - tall * 4f - 72f), new Rectangle(Who.CurrentEmoteIndex * 16 % emotes.Width, Who.CurrentEmoteIndex * 16 / emotes.Width * 16, 16, 16), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
    }

    private static void DrawThing(SpriteBatch b, Thing thing, double now)
    {
        Vector2 at = Seen(thing);
        float nod = MathF.Sin(thing.Phase * 1.3f) * 0.22f;
        switch (thing.Kind)
        {
            case Gift.Heart:
                CloudBits.Draw(b, CloudBit.Heart, at, Color.White, 4f + 0.4f * MathF.Sin(thing.Phase * 2.2f), nod);
                break;
            case Gift.Seed:
                Texture2D little = Game1.content.Load<Texture2D>(LittleThings.TextureName);
                b.Draw(little, at, new Rectangle((int)(now / 210 + thing.Phase) % 4 * 16, 112, 16, 16), Color.White, nod, new Vector2(8f), 4f, SpriteEffects.None, 1f);
                break;
            case Gift.Star:
                SkyInk.Shine(b, at, SkyInk.Large, false, 0.5f, 5f);
                SkyInk.Star(b, at, SkyInk.Large, false, 1f, 5f, now, 3, (float)now * 0.002f);
                break;
            default:
                CloudSheet sheet = CloudSpeech.SheetFor(new Point(20, 11), CloudMood.Storm, 1);
                Rectangle source = sheet.Breath((int)(now / 150));
                b.Draw(sheet.Texture, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
                Temper(b, at, now + thing.Phase * 900f);
                if ((int)(now / 90 + thing.Phase * 3f) % 9 < 2)
                    CloudBits.Draw(b, CloudBit.Bolt, at + new Vector2(MathF.Sin((float)now) * 14f, 46f), Color.White, 4f);
                break;
        }
    }

    private static readonly string[] TemperRows =
    {
        "oo.......oo",
        ".ooo...ooo.",
        ".wwo...oww.",
        ".wko...okw.",
        "...........",
        "....ooo....",
        "...o...o..."
    };

    /// <summary>The face of a cloud that got up on the wrong side of the sky. It looks where the kites come from, and blinks.</summary>
    private static void Temper(SpriteBatch b, Vector2 at, double now)
    {
        bool blinks = now % 2300 < 130;
        int left = (int)MathF.Round(at.X) - 26, top = (int)MathF.Round(at.Y) - 10;
        for (int y = 0; y < TemperRows.Length; y++)
        {
            for (int x = 0; x < TemperRows[y].Length; x++)
            {
                char dot = TemperRows[y][x];
                if (dot == '.' || blinks && dot is 'w' or 'k' && y == 2)
                    continue;
                Color tone = dot == 'o' || dot == 'k' || blinks ? new Color(38, 34, 58) : new Color(255, 236, 150);
                b.Draw(Game1.staminaRect, new Rectangle(left + x * 4, top + y * 4, 4, 4), tone);
            }
        }
    }

    private static void DrawKite(SpriteBatch b, Kite kite, Vector2 hand, double now)
    {
        // the string hangs a little, more when the kite is near
        float far = Vector2.Distance(hand, kite.At), sag = Math.Clamp(150f - far * 0.16f, 26f, 120f) * Math.Min(1f, far / 220f);
        int steps = Math.Clamp((int)(far / 26f), 8, 40);
        Vector2 knee = (hand + kite.At) / 2f + new Vector2(0f, sag), last = hand;
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps;
            Vector2 at = Vector2.Lerp(Vector2.Lerp(hand, knee, t), Vector2.Lerp(knee, kite.At, t), t);
            Thread(b, last + new Vector2(0f, 2f), at + new Vector2(0f, 2f), new Color(46, 48, 96) * 0.4f);
            Thread(b, last, at, Color.White * 0.96f);
            last = at;
        }

        last = kite.At + Vector2.Transform(new Vector2(0f, 40f), Matrix.CreateRotationZ(kite.Turn));
        for (int i = 0; i < Knots; i++)
        {
            Thread(b, last, kite.Tail[i], new Color(255, 250, 240) * 0.95f);
            last = kite.Tail[i];
        }
        Texture2D bow = KiteInk.Bow;
        for (int i = 1; i < Knots; i += 2)
        {
            // a bow every two knots, across the tail
            Vector2 way = kite.Tail[i] - kite.Tail[i - 1];
            float turn = MathF.Atan2(way.Y, way.X) - MathHelper.PiOver2 + MathF.Sin((float)now * 0.009f + i) * 0.16f;
            b.Draw(bow, kite.Tail[i], null, i % 4 == 1 ? kite.Look.Light : kite.Look.Deep, turn, new Vector2(4.5f, 2.5f), 4f - i * 0.12f, SpriteEffects.None, 1f);
        }

        Texture2D cloth = kite.Look.Texture;
        b.Draw(cloth, kite.At, null, Color.White, kite.Turn, new Vector2(cloth.Width / 2f, cloth.Height / 2f), 4f, SpriteEffects.None, 1f);
    }

    private static void Thread(SpriteBatch b, Vector2 from, Vector2 to, Color tone)
    {
        Vector2 way = to - from;
        b.Draw(Game1.staminaRect, from, null, tone, MathF.Atan2(way.Y, way.X), new Vector2(0f, 0.5f), new Vector2(way.Length() + 0.5f, 2f), SpriteEffects.None, 1f);
    }

    /// <summary>Where the pointer asks the kite to go.</summary>
    internal override void DrawSigns(SpriteBatch b, double now)
    {
        if (IsOver || !DevicePieces.WasMouseVisible)
            return;
        var at = new Vector2(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        float beat = 0.7f + 0.3f * MathF.Sin((float)now * 0.007f);
        CloudBits.Draw(b, CloudBit.Sparkle, at, Color.White * beat, 4f);
    }
}
