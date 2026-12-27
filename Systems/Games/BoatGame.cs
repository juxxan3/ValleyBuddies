using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// A boat for two on the water of the map. Seven flowers of light float somewhere: each one that is touched opens, sings its
/// note and follows the boat, and when all of them are there they sing the whole song. On the way there is always somebody
/// who lives in the water. Nobody can lose: the flowers that are not found come by themselves.
/// </summary>
internal sealed partial class BoatGame : SeasonGame
{
    internal const string RowingCue = "juxxan.valleybuddies_boat", SongCue = "juxxan.valleybuddies_boat_song", OarCue = "juxxan.valleybuddies_oar";

    private const int Flowers = 7;
    private const string LampId = "juxxan.valleybuddies_BoatLamp", MoonId = "juxxan.valleybuddies_BoatMoon", FlowerId = "juxxan.valleybuddies_BoatFlower";

    /// <summary>One stroke of the oars, how much of it is pulling, how hard, and how soon the water stops the boat.</summary>
    private const double StrokeMs = 880;
    private const float PullPart = 0.44f, Pull = 500f, Drag = 0.92f;

    /// <summary>After this long the flowers that are left come to the boat.</summary>
    private const double PatienceMs = 135000;

    private enum Mood { Rowing, Calling, Singing }

    private sealed class Flower
    {
        public Vector2 At, Home;
        public int Order = -1;
        public double LitAt = -1, FlareAt = -99999, EchoAt = -99999;
        public float Lift;
        public bool HasDrifted;
    }

    private readonly Vector2 _shoreMine, _shoreTheirs;
    private readonly int _shoreFacing, _theirShoreFacing;
    private readonly List<Flower> _flowers = new();
    private readonly List<Vector2> _path = new();
    private readonly float _lift;
    private readonly bool _isClose;

    private BoatWater.Chart _chart = null!;
    private Point _start;
    private Mood _mood = Mood.Rowing;
    private Vector2 _at, _speed, _way;
    private int _side = 1, _flat = 1, _lit, _pool;
    private double _life, _turnedAt = -9999, _stroke = -1, _calledAt, _overAt, _bellAt = -99999, _bumpAt = -99999;
    private bool _isAboard, _isOver, _isDark, _isLate;

    internal BoatGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Boat, who, me, camera)
    {
        _shoreMine = MyFeet;
        _shoreTheirs = TheirFeet;
        _shoreFacing = me.FacingDirection;
        _theirShoreFacing = who.FacingDirection;
        _isClose = CloudWheel.IsRomantic(who);
        // whoever is short stands on the bench, or only the wood would be seen
        _lift = (who.Sprite?.SpriteHeight ?? 32) < 32 ? 16f : who.Age == NPC.child ? 14f : 0f;
    }

    /// <summary>Whether there is a water near where a boat can go somewhere. Nobody rows under the rain.</summary>
    internal static bool HasWater(GameLocation place, Farmer me) =>
        place.IsOutdoors && !place.IsRainingHere() && !place.IsLightningHere() && BoatWater.Near(place, me.TilePoint) != null;

    // ------------------------------------------------------------------ the rules
    internal override bool IsTogether => true;

    internal override bool HasCount => false;

    internal override bool NeedsCurtain => true;

    internal override bool IsOver => _isOver;

    internal override double Finale => 4700;

    internal override double PhotoMs => 760;

    internal override Vector2 PhotoAt => _at - new Vector2(0f, 74f);

    internal override int Medal => _drifted > 3 ? 0 : _drifted > 0 ? 1 : _found >= Math.Min(3, _wonders.Count) ? 3 : 2;

    internal override string TogetherKey => "game.boat.title." + Medal;

    internal override string ProudKind => "boat.proud";

    /// <summary>No cloud hides the one who rows, nor whoever has sat on the bow.</summary>
    internal override Rectangle Busy
    {
        get
        {
            if (!_isAboard)
                return Rectangle.Empty;
            (Vector2 mine, _, Vector2 theirs, _) = BoatInk.Seats(_side);
            float left = Math.Min(mine.X, theirs.X) - 36f, right = Math.Max(mine.X, theirs.X) + 36f, top = Math.Min(mine.Y, theirs.Y) - 108f, bottom = Math.Max(mine.Y, theirs.Y) + 24f;
            if (_side is 0 or 2)
                (left, right, bottom) = (left - 20f, right + 20f, bottom + 30f);
            else if (_hasGuest)
                (left, right) = (Math.Min(left, BoatInk.Bow(_side).X - 40f), Math.Max(right, BoatInk.Bow(_side).X + 40f));
            return new Rectangle((int)(_at.X + left), (int)(_at.Y + top), (int)(right - left), (int)(bottom - top));
        }
    }

    /// <summary>With the keys the pointer would only be in the way: it is there while the mouse moves.</summary>
    internal override bool ShowsPointer => _mood == Mood.Rowing && _life - _mouseAt < 2400;

    /// <summary>In the middle of the song Esc does not throw it away: it only goes to its last note.</summary>
    internal override bool Skips()
    {
        if (_mood == Mood.Rowing || _isOver)
            return false;
        Hurry();
        return true;
    }

    // ------------------------------------------------------------------ its life
    internal override bool FindRoom()
    {
        if (BoatWater.Near(Place, Me.TilePoint) is not { } start)
            return false;
        _chart = BoatWater.Of(Place);
        _start = start;
        _pool = _chart.PoolAt(start.X, start.Y);
        return true;
    }

    internal override void Set()
    {
        _isDark = Game1.isDarkOut(Place) || Game1.isStartingToGetDarkOut(Place);
        _at = BoatWater.Middle(_start);
        // the bow looks to where there is more water
        int[] far = _chart.Far(_start);
        int balance = 0;
        foreach (Point there in _chart.Between(far, 1, 26))
            balance += Math.Sign(there.X - _start.X);
        _side = _flat = balance >= 0 ? 1 : 3;
        _path.Add(_at);
        Scatter(far);
        Music(RowingCue);
        _isAboard = true;
        Puppet.Put(Who, SeatOf(), BoatInk.Seats(_side).TheirFacing);
        Sit();
        Camera.Look(View, atOnce: true);
        Shine();
        BoatShare.Tell(this, ends: false);
    }

    /// <summary>What the camera looks at: a little ahead of the bow.</summary>
    private Vector2 View => _mood == Mood.Rowing ? _at + _speed * 0.42f - new Vector2(0f, 34f) : _at - new Vector2(0f, 30f);

    internal override void Rest(double ms, bool over)
    {
        _life += ms;
        if (over)
            Sing(ms);
        Go(ms);
        if (over)
            Camera.Look(View, atOnce: false, 0.003f);
    }

    internal override void Play(double ms)
    {
        _life += ms;
        if (Age - ms <= 0)
            Speak("start", 3, 3000);
        Point mouse = Game1.getMousePosition(ui_scale: false);
        if (mouse != _mouse)
        {
            if (_mouse != Point.Zero)
                _mouseAt = _life;
            _mouse = mouse;
        }
        if (_mood == Mood.Rowing)
            Row(ms);
        else
            Sing(ms);
        Go(ms);
        Talk();
        Camera.Look(View, atOnce: false, 0.0034f);
    }

    /// <summary>What goes on by itself: the water, whoever lives in it, and the two of them on their seats.</summary>
    private void Go(double ms)
    {
        Coast(ms);
        Float(ms);
        Live(ms);
        Sit();
        Shine();
        BoatShare.Tell(this, ends: false);
    }

    internal override void End()
    {
        LittleThings.Sparkles(Place, _at - new Vector2(0f, 90f), 12, new Color(255, 236, 170), 150f);
        if (_isClose)
            LittleThings.Hearts(Place, _at - new Vector2(0f, 130f), 8);
        foreach (Wonder wonder in _wonders)
            Cheer(wonder);
    }

    internal override void Clear()
    {
        Quiet();
        Game1.currentLightSources.Remove(LampId);
        Game1.currentLightSources.Remove(MoonId);
        for (int i = 0; i < Flowers; i++)
            Game1.currentLightSources.Remove(FlowerId + i);
        ForgetMirrors();
        if (!_isAboard)
            return;
        // the ground again, just where they were
        _isAboard = false;
        BoatShare.Tell(this, ends: true);
        Who.drawOffset = Vector2.Zero;
        if (!ReferenceEquals(Me.currentLocation, Place))
            return;
        PutMe(_shoreMine, _shoreFacing);
        if (ReferenceEquals(Who.currentLocation, Place))
            Puppet.Put(Who, _shoreTheirs, _theirShoreFacing);
    }

    // ------------------------------------------------------------------ where the flowers are
    /// <summary>
    /// Each flower at a good distance of the one before and away from all of them, so that looking for them is a ride. In a
    /// small water they come nearer to each other.
    /// </summary>
    private void Scatter(int[] fromStart)
    {
        int size = _chart.SizeAt(_start.X, _start.Y), step = Math.Clamp((int)MathF.Sqrt(size) / 2, 5, 12);
        Point last = _start;
        var places = new List<Point> { _start };
        for (int i = 0; i < Flowers; i++)
        {
            int[] far = i == 0 ? fromStart : _chart.Far(last);
            Point? found = null;
            for (float apart = step * 0.8f; found == null && apart > 0.5f; apart *= 0.72f)
            {
                List<Point> all = _chart.Between(far, (int)(apart * 1.1f) + 1, step + 4);
                for (int tries = 0; tries < 60 && all.Count > 0 && found == null; tries++)
                {
                    Point one = all[Dice.Next(all.Count)];
                    if (_chart.At(fromStart, one) <= 46 && IsApart(one, places, apart))
                        found = one;
                }
            }
            Point spot = found ?? last;
            places.Add(spot);
            Vector2 home = BoatWater.Middle(spot) + new Vector2(Any(-14f, 14f), Any(-12f, 8f));
            _flowers.Add(new Flower { Home = home, At = home });
            last = spot;
        }
        Invite(fromStart, places);
    }

    private static bool IsApart(Point one, List<Point> others, float least)
    {
        foreach (Point other in others)
        {
            float x = one.X - other.X, y = one.Y - other.Y;
            if (x * x + y * y < least * least)
                return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ rowing
    private Vector2? _goal;
    private int[]? _toGoal;
    private Point _goalTile = new(-1, -1), _mouse;
    private double _mouseAt = -99999, _stuckMs;
    private bool _isPointing;

    /// <summary>Where the keys, the stick or the mouse want to go; nothing, when nobody asks for anything.</summary>
    private Vector2 Wanted()
    {
        KeyboardState keys = Game1.input.GetKeyboardState();
        GamePadState pad = Game1.input.GetGamePadState();
        bool Down(InputButton[] ones, Keys arrow, Buttons cross) => Game1.isOneOfTheseKeysDown(keys, ones) || keys.IsKeyDown(arrow) || pad.IsButtonDown(cross);
        Vector2 way = pad.ThumbSticks.Left * new Vector2(1f, -1f);
        if (way.Length() < 0.28f)
            way = Vector2.Zero;
        way.X += (Down(Game1.options.moveRightButton, Keys.Right, Buttons.DPadRight) ? 1f : 0f) - (Down(Game1.options.moveLeftButton, Keys.Left, Buttons.DPadLeft) ? 1f : 0f);
        way.Y += (Down(Game1.options.moveDownButton, Keys.Down, Buttons.DPadDown) ? 1f : 0f) - (Down(Game1.options.moveUpButton, Keys.Up, Buttons.DPadUp) ? 1f : 0f);
        if (way.LengthSquared() > 0.01f)
        {
            _goal = null;
            _isPointing = false;
            return Vector2.Normalize(way);
        }

        if (_isPointing)
        {
            if (Game1.input.GetMouseState().LeftButton == ButtonState.Pressed)
                Aim(new Vector2(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y));
            else
                _isPointing = false;
        }
        if (_goal is not { } goal)
            return Vector2.Zero;
        float left = Vector2.Distance(goal, _at);
        // the boat does not stop at once, so it stops pulling a little before
        if (left < 36f || left < _speed.Length() * 0.8f || _stuckMs > 900)
        {
            if (!_isPointing)
                _goal = null;
            return Vector2.Zero;
        }
        Point here = BoatWater.TileOf(_at);
        Vector2 to = _toGoal != null && _chart.At(_toGoal, here) > 3 ? BoatWater.Middle(_chart.Ahead(_toGoal, here, 4)) - _at : goal - _at;
        return to.LengthSquared() < 1f ? Vector2.Zero : Vector2.Normalize(to);
    }

    /// <summary>The boat will go there around whatever is in between; to the nearest water, if there is none.</summary>
    private void Aim(Vector2 world)
    {
        Point tile = _chart.Nearest(world, _pool);
        _goal = BoatWater.TileOf(world) == tile ? world : BoatWater.Middle(tile);
        if (tile == _goalTile && _toGoal != null)
            return;
        _goalTile = tile;
        _toGoal = _chart.Far(tile);
        _stuckMs = 0;
    }

    internal override void Press(SButton button, Vector2 world, bool pointing)
    {
        if (_mood != Mood.Rowing)
            return;
        if (button != SButton.MouseLeft || !pointing)
        {
            Ring();
            return;
        }
        _mouseAt = _life;
        _isPointing = true;
        Aim(world);
        if (_chart.IsSea(world))
            LittleThings.Let(Place, LittleThings.Make(Little.Ring, world, Color.White * 0.8f, 0.8f, depth: 0.0001f));
    }

    private void Row(double ms)
    {
        float s = (float)ms / 1000f;
        // nobody rows with both hands up
        Vector2 way = _life < _holdsUntil ? Vector2.Zero : Wanted();
        bool rows = way != Vector2.Zero;
        if (rows)
            _way = _stroke < 0 || Vector2.Dot(way, _way) < 0.3f ? way : Vector2.Normalize(_way * 0.86f + way * 0.14f);
        if (_stroke < 0 && rows)
            _stroke = 0;
        if (_stroke >= 0)
        {
            double before = _stroke;
            _stroke += ms / StrokeMs;
            if (before < 0.05 && _stroke >= 0.05)
                Dip();
            if (_stroke < PullPart && rows)
                _speed += _way * (Pull * s);
            if (_stroke >= 1)
                _stroke = rows ? 0 : -1;
        }
        Turn(rows);

        if (Age > PatienceMs)
            _isLate = true;
        if (_lit >= Flowers && _life - _lastLitAt > 1500)
            Call();
    }

    /// <summary>The blades go into the water: it sounds, and two rings stay there.</summary>
    private void Dip()
    {
        Say(OarCue, 1200 + Dice.Next(-140, 141), 0.5f);
        (Vector2 near, Vector2 far) = BoatInk.Blades(_side, 1);
        LittleThings.Let(Place, LittleThings.Make(Little.Ring, _at + near, Color.White * 0.75f, 0.7f, depth: 0.0001f), LittleThings.Make(Little.Ring, _at + far, Color.White * 0.55f, 0.6f, depth: 0.0001f));
    }

    /// <summary>The boat goes on by itself until the water stops it. Along a shore it slides.</summary>
    private void Coast(double ms)
    {
        float s = (float)ms / 1000f;
        _speed *= MathF.Exp(-(_mood == Mood.Rowing ? Drag : 2.4f) * s);
        if (_speed.LengthSquared() < 9f)
            _speed = Vector2.Zero;
        Vector2 step = _speed * s, before = _at;
        Slide(new Vector2(step.X, 0f), new Vector2(0f, 1f), ref _speed.X);
        Slide(new Vector2(0f, step.Y), new Vector2(1f, 0f), ref _speed.Y);
        _stuckMs = _goal != null && Vector2.Distance(before, _at) < 0.03f * (float)ms ? _stuckMs + ms : 0;
        if (Vector2.DistanceSquared(_path[^1], _at) >= 64f)
        {
            _path.Add(_at);
            if (_path.Count > 260)
                _path.RemoveRange(0, 60);
        }
        if (_side is 0 or 2 && !_chart.FitsTall(_at))
            Look(_flat);
        Foam(ms);
    }

    private void Slide(Vector2 step, Vector2 aside, ref float speed)
    {
        if (step == Vector2.Zero || !_isAboard)
            return;
        if (_chart.Fits(_at + step))
        {
            _at += step;
            return;
        }
        // a corner of the shore is not a wall: there may be water a little to one side
        Vector2 ahead = Vector2.Normalize(step) * 14f;
        for (float off = 6f; off <= 44f; off += 6f)
        {
            for (int hand = -1; hand <= 1; hand += 2)
            {
                if (!_chart.Fits(_at + ahead + aside * (off * hand)) || !_chart.Fits(_at + aside * (hand * 2.6f)))
                    continue;
                _at += aside * (hand * Math.Min(2.6f, MathF.Abs(step.X + step.Y)));
                return;
            }
        }
        if (MathF.Abs(speed) > 120f && _life - _bumpAt > 700)
        {
            _bumpAt = _life;
            Say("woodyStep", 700, 0.6f);
            LittleThings.Let(Place, LittleThings.Make(Little.Ring, _at + Vector2.Normalize(step) * 110f, Color.White * 0.8f, depth: 0.0001f, scale: 1f));
        }
        speed = -speed * 0.12f;
    }

    /// <summary>The bow follows the oars. From one side to the other it goes through the front, if there is room.</summary>
    private void Turn(bool rows)
    {
        if (_life - _turnedAt < 170 || !rows && _speed.Length() < 40f)
            return;
        Vector2 way = rows ? _way : Vector2.Normalize(_speed);
        int want = MathF.Abs(way.X) > 0.4f ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0;
        if (want is 0 or 2 && !_chart.FitsTall(_at))
            want = _flat;
        if (want == _side)
            return;
        if (want is 1 or 3 && _side is 1 or 3 && _chart.FitsTall(_at))
            want = way.Y < -0.1f ? 0 : 2;
        Look(want);
    }

    private void Look(int side)
    {
        if (side == _side)
            return;
        _side = side;
        if (side is 1 or 3)
            _flat = side;
        _turnedAt = _life;
        Say("slosh", 1500, 0.22f);
    }

    // ------------------------------------------------------------------ the two of them
    private int _shown = -1;
    private double _shownAt;

    private float Bob => MathF.Round(MathF.Sin((float)_life * 0.0021f) * 3f);

    private Vector2 SeatOf() => _at + BoatInk.Seats(_side).Theirs + new Vector2(0f, Bob);

    /// <summary>The picture of the oars: five pulling and three coming back. At rest they are as the last one leaves them.</summary>
    private int Oars => _mood != Mood.Rowing || _stroke < 0 ? 7 : _stroke < PullPart ? Math.Min(4, (int)(_stroke / PullPart * 5)) : 5 + Math.Min(2, (int)((_stroke - PullPart) / (1 - PullPart) * 3));

    /// <summary>Everybody in their place, with the picture of the farmer that goes with the oars.</summary>
    private void Sit()
    {
        if (!_isAboard)
            return;
        (Vector2 mine, int facing, _, int theirFacing) = BoatInk.Seats(_side);
        Me.Position += _at + mine + new Vector2(0f, Bob) - MyFeet;
        Puppet.Walk(Who, BoatWater.Middle(_start), 0f, theirFacing);
        Vector2 off = SeatOf() - TheirFeet;
        if (Context.IsMainPlayer)
        {
            Who.Position += off;
            off = Vector2.Zero;
        }
        Who.drawOffset = off - new Vector2(0f, _lift);

        // both arms up: for the last chord, and for what has come out of the water
        bool cheers = _isOver && _life - _overAt > 260 || _life < _holdsUntil;
        bool pulls = _mood == Mood.Rowing && _stroke >= 0;
        int picture = cheers ? 57 : facing switch
        {
            2 => !pulls ? 26 : Oars switch { 0 or 1 or 7 => 54, 2 or 3 => 27, _ => 26 },
            0 => !pulls ? 12 : Oars switch { 0 or 1 or 7 => 62, 2 or 3 => 36, _ => 76 },
            _ => !pulls ? 35 : Oars switch { 0 or 1 or 7 => 58, 2 or 3 or 6 => 35, _ => 52 }
        };
        if (cheers)
            facing = 2;
        int all = picture * 10 + facing;
        if (all == _shown && _life - _shownAt < 400 && Me.FarmerSprite.PauseForSingleAnimation)
            return;
        _shown = all;
        _shownAt = _life;
        Show(Me, facing, picture, bothArms: false, flip: facing == 3);
    }

    private (int Side, int Oars, bool IsLit) Shape => (_side, Oars, _isDark || _mood != Mood.Rowing);

    /// <summary>What the computers of the others need to draw it.</summary>
    internal BoatShare.Note ForTheOthers(bool ends) => new()
    {
        Who = Who.Name,
        Side = _side,
        Lit = _lit,
        Lift = _lift,
        Rows = _mood == Mood.Rowing && _stroke >= 0,
        Sings = _mood != Mood.Rowing,
        Shines = Shape.IsLit,
        Ends = ends
    };

    // ------------------------------------------------------------------ the bell of the bow
    /// <summary>The bell sounds, and whoever hears it answers: first the ones that are near.</summary>
    private void Ring()
    {
        if (_life - _bellAt < 650)
            return;
        _bellAt = _life;
        Say(Crafts.Workshop.PriceCounter.DingCue, 900, 0.75f);
        foreach (Flower flower in _flowers)
        {
            if (flower.Order < 0)
                flower.EchoAt = _life + 260 + Vector2.Distance(flower.At, _at) * 0.9;
        }
        foreach (Wonder wonder in _wonders)
        {
            if (wonder.IsHere && Vector2.Distance(wonder.At, _at) < 700f)
                Cheer(wonder);
        }
    }

    // ------------------------------------------------------------------ the flowers
    private double _lastLitAt = -99999;
    private int _drifted;

    /// <summary>The point of the wake this far behind the boat; none, if the boat does not come from so far.</summary>
    private Vector2? Behind(float far)
    {
        Vector2 from = _at;
        for (int i = _path.Count - 1; i >= 0; i--)
        {
            float step = Vector2.Distance(from, _path[i]);
            if (step >= far && step > 0.01f)
                return Vector2.Lerp(from, _path[i], far / step);
            far -= step;
            from = _path[i];
        }
        return null;
    }

    /// <summary>The place of each flower behind the boat, one at each side of the wake, like a garland.</summary>
    private Vector2? Follow(int order)
    {
        float far = 172f + order * 74f;
        if (Behind(far) is not { } spot || Behind(far + 30f) is not { } before)
            return null;
        Vector2 way = spot - before;
        if (way.LengthSquared() < 1f)
            return spot;
        Vector2 aside = Vector2.Normalize(new Vector2(-way.Y, way.X)) * (order % 2 == 0 ? 24f : -24f);
        return _chart.IsSea(spot + aside) ? spot + aside : spot;
    }

    /// <summary>In the last song they are a ring around the boat that turns very slowly.</summary>
    private Vector2 RingSpot(float share, float wide, float tall)
    {
        float turn = share * MathF.Tau + (float)(_life - _calledAt) * 0.00016f;
        var way = new Vector2(MathF.Cos(turn) * wide, MathF.Sin(turn) * tall + 14f);
        for (float t = 1f; t > 0.6f; t -= 0.1f)
        {
            if (_chart.IsSea(_at + way * t))
                return _at + way * t;
        }
        return _at + way * 0.6f;
    }

    private void Float(double ms)
    {
        float s = (float)ms / 1000f;
        foreach (Flower flower in _flowers)
        {
            if (flower.Order < 0)
            {
                Vector2 to = _at - flower.At;
                if (_isLate && to.Length() > 1f)
                {
                    // it has waited long enough: now it is the flower that looks for the boat
                    flower.At += Vector2.Normalize(to) * Math.Min(to.Length(), 150f * s);
                    flower.HasDrifted = true;
                }
                else
                {
                    flower.At = flower.Home + new Vector2(MathF.Sin((float)_life * 0.0007f + flower.Home.Y) * 9f, MathF.Cos((float)_life * 0.0009f + flower.Home.X) * 6f);
                }
                if (_mood == Mood.Rowing && Age > 0 && Touches(flower.At))
                    Light(flower);
                continue;
            }

            Vector2? goal = _mood == Mood.Rowing ? Follow(flower.Order) : RingSpot((float)flower.Order / Flowers, 236f, 142f);
            if (goal is { } there && _life - flower.LitAt > 700)
                flower.At += (there - flower.At) * (1f - MathF.Exp(-s * (_mood == Mood.Rowing ? 2.6f : 1.7f)));
        }
    }

    private bool Touches(Vector2 there)
    {
        bool flat = _side is 1 or 3;
        Vector2 off = there - _at + (flat ? Vector2.Zero : new Vector2(0f, 10f));
        float wide = flat ? 186f : 112f, tall = flat ? 92f : 158f;
        return off.X * off.X / (wide * wide) + off.Y * off.Y / (tall * tall) < 1f;
    }

    private void Light(Flower flower)
    {
        flower.Order = _lit++;
        flower.LitAt = _lastLitAt = flower.FlareAt = _life;
        if (flower.HasDrifted)
            _drifted++;
        Count();
        Color tone = BoatInk.Tones[flower.Order];
        SkyTune.Sing(GameKeepsakes.BoatNotes[flower.Order], 0.95f);
        Say("waterSlosh", 1500, 0.3f);
        LittleThings.Sparkles(Place, flower.At - new Vector2(0f, 26f), 7, tone, 46f);
        LittleThings.Let(Place, LittleThings.Make(Little.Ring, flower.At + new Vector2(0f, 8f), Color.Lerp(tone, Color.White, 0.5f), 1.5f, depth: 0.0001f));
        if (_lit == 4)
            Personal();
        else if (_lit is 1 or 2 or 6)
            Speak("light", 3, 2300);
    }

    private void Count() => Mine = (int)Math.Round((_lit - _drifted) * 10 + _drifted * 5 + (_wonders.Count == 0 ? 0 : _found * 30f / _wonders.Count));

    // ------------------------------------------------------------------ what the companion says
    private readonly Queue<(string Words, int Ms, double Until)> _toSay = new();
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private double _quietUntil;

    /// <summary>One of the lines of this kind, when they have finished the one before. The same one is not said twice.</summary>
    private void Speak(string kind, int many, int ms, double patience = 5000)
    {
        int first = Dice.Next(many);
        for (int i = 0; i < many; i++)
        {
            string key = $"game.boat.{kind}.{(first + i) % many + 1}";
            if (!_said.Add(key))
                continue;
            Ask(key, ms, patience);
            return;
        }
    }

    private void Ask(string key, int ms, double patience)
    {
        string words = I18n.Get(key, new { playerName = Me.Name, npcName = Who.displayName ?? Who.Name });
        _toSay.Enqueue((words, Math.Max(ms, 1300 + words.Length * 44), _life + patience));
    }

    /// <summary>In the middle of the ride everybody has something of their own to tell.</summary>
    private void Personal()
    {
        string own = "game.boat.say." + Who.Name;
        if (I18n.Has(own))
            Ask(own, 4200, 14000);
        else
            Speak("light", 3, 2300);
    }

    private void Talk()
    {
        if (_life < _quietUntil)
            return;
        while (_toSay.TryDequeue(out var next))
        {
            if (_life > next.Until)
                continue;
            GameHost.Speak(Who, next.Words, next.Ms);
            _quietUntil = _life + next.Ms + 350;
            return;
        }
    }
}
