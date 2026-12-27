using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The workshop of the vehicles. On one side is the plane or the kart, that turns with the two of them inside; on the other one, what
/// can be done to it: a drawing for its body, an ornament and a trail that the trades teach, and pieces that make it better. A piece is
/// carried to its place by hand and nailed there: a ring closes around each nail, and one has to hit when it is as small as the nail.
/// </summary>
internal sealed class Workbench : SkyRoom
{
    private const int Get = 1, Back = 2, Next = 4, Tab0 = 10, Carry = 20, Hammer = 21, Pattern0 = 100, Main0 = 200, Trim0 = 300, Second0 = 400, Charm0 = 500, Trail0 = 600, Part0 = 700;
    private const int BoardWide = 116, BoardTall = 134, Drawing = 0, Extras = 1, Pieces = 2;
    private const int SwatchSide = 14, CharmSide = 28, PieceSide = 34, Nails = 3;

    private static readonly string[] Tabs = { "drawing", "extras", "pieces" };

    /// <summary>How long the ring takes to close, in seconds; how large it begins, how large the nail is, and how far from it a blow is perfect or good, in dots.</summary>
    private const float RingLasts = 1.25f, RingFrom = 22f, RingNail = 5f, Perfect = 1.8f, Good = 4.8f;

    private enum Job { None, Carry, Fly, Nail, Done }

    private readonly Farmer _me;
    private readonly Crew _crew;
    private readonly Heavens _heavens;
    private readonly Action? _then;
    private readonly Motes _motes = new();
    private readonly Dictionary<(string Kind, int Id, int Dye), Texture2D> _icons = new();
    private readonly Dictionary<string, Item> _items = new();

    /// <summary>The planes that somebody has, and at the end the kart, that has no name.</summary>
    private readonly List<string?> _all = new();
    private int _at, _tab, _part;
    private Paint _paint;
    private int _tune;

    private float _clock, _turn = 2.3f, _push, _party = -1f, _dip = 1f, _open, _come, _leanOf;
    private Vector3 _where;
    private bool _isTurning;
    private int _grip;
    private Point _corner;
    private double _sureUntil, _told;

    // the piece that is being put in its place
    private Job _job;
    private Tuning.Recipe? _recipe;
    private int _jobPart, _nail;
    private bool _isHeld;
    private Vector2 _piece, _from, _pressed;
    private float _jobTime, _blow = 1f;
    private readonly float[] _hits = new float[Nails];
    private string _result = string.Empty;

    /// <summary>Whether somebody has something to bring here.</summary>
    internal static bool HasWork(Farmer who) => Fleet.OwnedBy(who).Count > 0 || OwnKart.Of(who) != null;

    /// <param name="plane">The plane that waits on the bench; the kart, if it is nothing and <paramref name="isKart"/>; or the one that is used.</param>
    /// <param name="then">Where one goes back to, when one came from another book.</param>
    internal static bool Open(string? plane = null, bool isKart = false, bool isClosed = false, Action? then = null)
    {
        Farmer me = Game1.player;
        if (Game1.activeClickableMenu != null && !isClosed || Game1.eventUp || !HasWork(me))
            return false;
        Game1.activeClickableMenu = new Workbench(plane, isKart, isClosed, then);
        return true;
    }

    private Workbench(string? plane, bool isKart, bool isClosed, Action? then) : base(null, CloudMood.Sunny, isClosed)
    {
        (_me, _then) = (Game1.player, then);
        _crew = new Crew(_me, FlightHost.MateOf(_me));
        _heavens = new Heavens(SkyMood.Gold, (int)Game1.season);
        _all.AddRange(Fleet.OwnedBy(_me).Select(static each => each.Plane.Id));
        if (OwnKart.Of(_me) != null)
            _all.Add(null);
        _at = isKart ? _all.Count - 1 : Math.Max(0, _all.IndexOf(plane ?? Fleet.Current(_me)?.Plane.Id));
        Take();
        Arrange();
    }

    private bool IsKart => _all[_at] == null;

    /// <summary>What there is on the bench now, as it was kept the last time.</summary>
    private void Take()
    {
        if (IsKart)
        {
            Cart cart = OwnKart.Of(_me)!.Value;
            (_paint, _tune) = (cart.Paint, cart.Tune);
        }
        else
        {
            _paint = Fleet.OwnedBy(_me).First(each => each.Plane.Id == _all[_at]).Paint;
            _tune = Fleet.TuneOf(_me, _all[_at]!);
        }
    }

    /// <summary>Whatever is done is kept at once.</summary>
    private void Keep()
    {
        if (!IsKart)
            Fleet.Keep(_me, Fleet.Of(_all[_at]!), _paint, _tune);
        else if (OwnKart.Of(_me) is { } cart)
            OwnKart.Keep(_me, cart with { Paint = _paint, Tune = _tune });
    }

    // ------------------------------------------------------------------ where everything is
    protected override void Arrange()
    {
        base.Arrange();
        _corner = new Point(width - (BoardWide + 9) * Unit, Math.Max(17 * Unit, (height - (BoardTall + 14) * Unit) / 2 + 5 * Unit));
        Connect();
    }

    private int Room => _corner.X - 4 * Unit;

    /// <summary>Where the vehicle is seen.</summary>
    private Vector2 Heart => new(Room / 2f, height * 0.46f);

    private CloudText BackText => Fit(I18n.Get("air.book.back"), 60 * Unit);

    private CloudText NextText => Fit(I18n.Get("air.shop.next"), 70 * Unit);

    private int LevelOf(int part) => Tuning.LevelOf(_tune, part);

    private Tuning.Recipe? Wanted => LevelOf(_part) is var level && level < Tuning.Best ? Tuning.For(_part, level + 1, IsKart) : null;

    private CloudText GetText => Fit(Wanted is not { } recipe ? I18n.Get("air.shop.best")
        : I18n.Get(Age < _sureUntil ? "air.book.sure" : "air.shop.make", new { price = Utility.getNumberWithCommas(recipe.Gold) }), (BoardWide - 24) * Unit);

    protected override void Tell(List<int> things)
    {
        if (!IsOpen)
            return;
        if (_job != Job.None)
        {
            if (_job is Job.Carry or Job.Nail)
                things.Add(_job == Job.Carry ? Carry : Hammer);
            return;
        }
        things.Add(Back);
        if (_all.Count > 1)
            things.Add(Next);
        for (int k = 0; k < Tabs.Length; k++)
            things.Add(Tab0 + k);
        switch (_tab)
        {
            case Drawing:
                for (int k = 0; k < Livery.Count; k++)
                    things.Add(Pattern0 + k);
                for (int k = 0; k < Fleet.Colors.Length; k++)
                {
                    things.Add(Main0 + k);
                    things.Add(Trim0 + k);
                    things.Add(Second0 + k);
                }
                break;
            case Extras:
                for (int k = 0; k < Charms.Count; k++)
                    things.Add(Charm0 + k);
                for (int k = 0; k < Charms.Trails; k++)
                    things.Add(Trail0 + k);
                break;
            default:
                things.Add(Get);
                for (int k = 0; k < Tuning.Count; k++)
                    things.Add(Part0 + k);
                break;
        }
    }

    private Rectangle Inside(float x, float y, float w, float h) => new((int)(_corner.X + x * Unit), (int)(_corner.Y + y * Unit), (int)(w * Unit), (int)(h * Unit));

    protected override Rectangle BoxOf(int id)
    {
        switch (id)
        {
            case Get:
                Point size = ButtonSize(GetText);
                return new Rectangle(_corner.X + BoardWide * Unit / 2 - size.X / 2, _corner.Y + (BoardTall - 9) * Unit, size.X, size.Y);
            case Back:
                Point back = ButtonSize(BackText);
                return new Rectangle(6 * Unit, height - back.Y - 4 * Unit, back.X, back.Y);
            case Next:
                Point next = ButtonSize(NextText);
                return new Rectangle(8 * Unit + ButtonSize(BackText).X, height - next.Y - 4 * Unit, next.X, next.Y);
            case Carry:
                return new Rectangle((int)_piece.X - 17 * Unit, (int)_piece.Y - 17 * Unit, 34 * Unit, 34 * Unit);
            case Hammer:
                return new Rectangle(0, 0, width, height);
            case >= Tab0 and < Carry:
                return Inside(2f + (id - Tab0) * 37.5f, 13f, 37f, 13f);
            case >= Pattern0 and < Main0:
                (int row, int col) = Math.DivRem(id - Pattern0, 6);
                return Inside(4f + col * 18f + row * 9f, 29f + row * 18f, 18f, 18f);
            case >= Charm0 and < Trail0:
                (int line, int one) = Math.DivRem(id - Charm0, 5);
                return Inside((line == 2 ? 25.4f : 4f) + one * 21.6f, 28f + line * 19f, 21.6f, 19f);
            case >= Trail0 and < Part0:
                return Inside(4f + (id - Trail0) * 12f, 100f, 12f, 12f);
            case >= Part0:
                return Inside(3f, 29f + (id - Part0) * 15.5f, BoardWide - 6f, 15.5f);
            default:
                int shelf = id >= Second0 ? 2 : id >= Trim0 ? 1 : 0, k = id - Main0 - shelf * 100;
                float step = (BoardWide - 12f) / Fleet.Colors.Length;
                return Inside(6f + k * step, 82f + shelf * 17f, step, 8f);
        }
    }

    protected override int Natural => Tab0 + _tab;

    protected override bool IsUp(int id) => id switch
    {
        >= Tab0 and < Carry => id == Tab0 + _tab,
        >= Pattern0 and < Main0 => id == Pattern0 + _paint.Pattern,
        >= Main0 and < Trim0 => Fleet.Colors[id - Main0] == _paint.Main,
        >= Trim0 and < Second0 => Fleet.Colors[id - Trim0] == _paint.Trim,
        >= Second0 and < Charm0 => Fleet.Colors[id - Second0] == _paint.Second,
        >= Charm0 and < Trail0 => id == Charm0 + _paint.Charm,
        >= Trail0 and < Part0 => id == Trail0 + _paint.Trail,
        >= Part0 => id == Part0 + _part,
        _ => false
    };

    // ------------------------------------------------------------------ touching
    protected override void Do(int id)
    {
        if (!IsOpen)
            return;
        switch (id)
        {
            case Back:
                GoBack();
                break;
            case Next:
                Turn(1);
                break;
            case Get:
                Make();
                break;
            case Carry:
                Throw();
                break;
            case Hammer:
                Strike();
                break;
            case >= Tab0 and < Carry:
                if (_tab == id - Tab0)
                    break;
                _tab = id - Tab0;
                (_told, _sureUntil) = (Age, 0);
                Hum.Once(Crafts.Workshop.TradesBook.PageCue, 0.8f, 1200, "shwip");
                Connect();
                break;
            case >= Pattern0 and < Main0:
                Paint drawn = _paint.WithPattern(id - Pattern0);
                // a drawing with the color of what is under it would not be seen
                Wear(drawn.Pattern > 0 && drawn.Second == drawn.Main ? drawn.WithSecond(drawn.Trim != drawn.Main ? drawn.Trim : drawn.Main == Dyes.White ? Dyes.Red : Dyes.White) : drawn, "slimeHit");
                break;
            case >= Main0 and < Trim0:
                Wear(_paint with { Main = Fleet.Colors[id - Main0] }, "slimeHit");
                break;
            case >= Trim0 and < Second0:
                Wear(_paint with { Trim = Fleet.Colors[id - Trim0] }, "slimeHit");
                break;
            case >= Second0 and < Charm0:
                Wear(_paint.WithSecond(Fleet.Colors[id - Second0]), "slimeHit");
                break;
            case >= Charm0 and < Trail0:
                if (Tuning.Knows(_me, Charms.All[id - Charm0]))
                    Wear(_paint.WithCharm(id - Charm0), "woodyStep");
                else
                    No(id);
                break;
            case >= Trail0 and < Part0:
                if (Tuning.Knows(_me, Charms.Wakes[id - Trail0]))
                    Wear(_paint.WithTrail(id - Trail0), "wand");
                else
                    No(id);
                break;
            case >= Part0:
                if (_part == id - Part0)
                    break;
                (_part, _told, _sureUntil) = (id - Part0, Age, 0);
                Game1.playSound("smallSelect");
                Connect();
                break;
        }
    }

    private void Wear(Paint paint, string sound)
    {
        if (paint == _paint)
            return;
        bool isNew = paint.Charm != _paint.Charm && paint.Charm > 0;
        _paint = paint;
        Keep();
        Game1.playSound(sound);
        _dip = 0f;
        if (isNew)
            Burst(Heart, CloudBit.Sparkle, 8, 34f, lasts: 700);
    }

    /// <summary>The next thing that waits for its turn on the bench.</summary>
    private void Turn(int by)
    {
        if (_all.Count < 2)
            return;
        _at = (_at + by + _all.Count) % _all.Count;
        Take();
        (_come, _told, _sureUntil) = (0f, Age, 0);
        Hum.Once(Hum.GustCue, 0.6f, 1300, "wand");
        Connect();
    }

    protected override void GoBack()
    {
        // a piece that is already paid is in its place, even when nobody has nailed it
        if (_then == null)
        {
            base.GoBack();
            return;
        }
        Game1.playSound("bigDeSelect");
        StaysClosed = true;
        Leave(_then);
    }

    protected override void Finish()
    {
        base.Finish();
        foreach (Texture2D each in _icons.Values)
            each.Dispose();
        _icons.Clear();
    }

    // ------------------------------------------------------------------ a piece
    private void Make()
    {
        if (Wanted is not { } recipe || !Tuning.CanMake(_me, recipe))
        {
            No(Get);
            return;
        }
        if (Age >= _sureUntil)
        {
            _sureUntil = Age + 5000;
            Game1.playSound("smallSelect");
            Connect();
            return;
        }
        _sureUntil = 0;
        Rectangle row = BoxOf(Part0 + _part);
        // it is paid and kept before anything is played: whoever closes the window loses nothing
        Tuning.Pay(_me, recipe);
        (_recipe, _jobPart) = (recipe, _part);
        _tune = Tuning.With(_tune, _part, LevelOf(_part) + 1);
        Keep();
        Game1.playSound("purchaseClick");
        _from = _piece = new Vector2(row.X + 9 * Unit, row.Center.Y);
        (_nail, _isHeld, _result) = (0, false, string.Empty);
        Array.Clear(_hits);
        Begin(Job.Carry);
        if (Game1.options.gamepadControls)
            Jump(Carry);
    }

    private void Begin(Job job)
    {
        (_job, _jobTime) = (job, 0f);
        Connect();
        if (job == Job.Nail)
            Over = Hammer;
    }

    /// <summary>It goes to its place by itself.</summary>
    private void Throw()
    {
        if (_job != Job.Carry)
            return;
        (_isHeld, _from) = (false, _piece);
        Hum.Once(Hum.GustCue, 0.7f, 1500, "wand");
        Begin(Job.Fly);
    }

    /// <summary>Where each nail goes, around the middle of the vehicle.</summary>
    private Vector2 NailAt(int k) => Heart + new Vector2((k - 1) * 26f, k == 1 ? -13f : 7f) * Unit;

    private float Ring => MathF.Max(0f, RingFrom * (1f - _jobTime / RingLasts));

    private void Strike()
    {
        if (_job != Job.Nail || _jobTime < 0.12f)
            return;
        float off = MathF.Abs(Ring - RingNail), how = off <= Perfect ? 1f : off <= Good ? 0.6f : 0.2f;
        Vector2 at = NailAt(_nail);
        _hits[_nail] = how;
        _blow = 0f;
        Hum.Once(how >= 1f ? "clank" : "hammer", 0.9f, how >= 1f ? 1500 + _nail * 200 : 1000, "axchop");
        Burst(at, how >= 1f ? CloudBit.Star : how > 0.5f ? CloudBit.Sparkle : CloudBit.Puff, how >= 1f ? 9 : 5, how >= 1f ? 26f : 16f, lasts: 600);
        _dip = 0f;
        _jobTime = 0f;
        if (++_nail < Nails)
            return;
        int perfect = _hits.Count(static each => each >= 1f), good = _hits.Count(static each => each > 0.5f);
        if (perfect == Nails)
        {
            Tuning.Need spare = Tuning.Spare(_me, _recipe!);
            _result = I18n.Get("air.shop.done.best", new { number = spare.Many, thing = Thing(spare.Item).DisplayName });
        }
        else
        {
            _result = I18n.Get(good == Nails ? "air.shop.done.good" : "air.shop.done.fair");
        }
        _party = 0f;
        DelayedAction.playSoundAfterDelay("reward", 200);
        Burst(Heart, CloudBit.Heart, 8 + perfect * 4, 34f, lasts: 1200);
        Burst(Heart, CloudBit.Sparkle, 8 + perfect * 4, 46f, lasts: 1000);
        Begin(Job.Done);
    }

    private void Work(float dt)
    {
        _jobTime += dt;
        switch (_job)
        {
            case Job.Carry when !_isHeld:
                _piece = Vector2.Lerp(_piece, _from + new Vector2(-18f * Unit, 0f), Flyer.Ease(dt, 5f));      // it comes out of the board, to be seen
                break;
            case Job.Fly:
                float t = Math.Clamp(_jobTime / 0.55f, 0f, 1f);
                _piece = Vector2.Lerp(_from, Heart, Ease(t)) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 24f * Unit);
                if (t < 1f)
                    break;
                Hum.Once("clank", 0.8f, 900, "axchop");
                Burst(Heart, CloudBit.Puff, 8, 22f, lasts: 600);
                _dip = 0f;
                Begin(Job.Nail);
                break;
            case Job.Nail when _jobTime >= RingLasts:
                Strike();                                       // the ring has closed: the hammer falls by itself
                break;
            case Job.Done when _jobTime > 3.2f:
                Begin(Job.None);
                _told = Age;
                Jump(Get);
                break;
        }
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (IsOpen && !IsLeaving && _job == Job.Carry)
        {
            if (BoxOf(Carry).Contains(x, y))
                (_isHeld, _pressed) = (true, new Vector2(x, y));
            return;
        }
        if (IsOpen && !IsLeaving && _job == Job.None && At(x, y) == Nothing && x < Room)
            (_isTurning, _grip) = (true, x);
        base.receiveLeftClick(x, y, playSound);
    }

    public override void leftClickHeld(int x, int y)
    {
        if (_isHeld)
        {
            _piece = new Vector2(x, y);
            return;
        }
        if (!_isTurning)
            return;
        _push = Math.Clamp((x - _grip) * 0.011f, -0.6f, 0.6f);
        _turn += _push;
        _grip = x;
    }

    public override void releaseLeftClick(int x, int y)
    {
        _isTurning = false;
        if (!_isHeld)
            return;
        _isHeld = false;
        // one press without moving it is enough, for whoever cannot drag
        if (Vector2.Distance(_pressed, new Vector2(x, y)) < 5f * Unit || Vector2.Distance(Heart, new Vector2(x, y)) < 60f * Unit)
            Throw();
        else
            Game1.playSound("dwop");
    }

    public override void receiveGamePadButton(Buttons button)
    {
        if (button is Buttons.LeftShoulder or Buttons.RightShoulder && IsOpen && !IsLeaving && _job == Job.None)
            Do(Tab0 + (_tab + (button == Buttons.LeftShoulder ? Tabs.Length - 1 : 1)) % Tabs.Length);
        else
            base.receiveGamePadButton(button);
    }

    // ------------------------------------------------------------------ the vehicle
    protected override bool Prepare()
    {
        if (!_crew.Ready || !_heavens.Ready)
            return false;
        _told = Age;
        return true;
    }

    protected override void Step(float dt)
    {
        _clock += dt;
        _open = Math.Clamp((float)(Since - 350) / 420f, 0f, 1f);
        _come = MathF.Min(1f, _come + dt * 1.5f);
        _dip = MathF.Min(1f, _dip + dt * 2.4f);
        _blow = MathF.Min(1f, _blow + dt * 4f);
        _where += new Vector3(0f, -11f, 0f) * dt;
        if (_job is Job.Fly or Job.Nail)
            _turn += (MathHelper.WrapAngle(2.3f - _turn)) * Flyer.Ease(dt, 4f);        // it holds still to be nailed
        else if (!_isTurning)
        {
            _push *= 1f - Flyer.Ease(dt, 2.2f);
            _turn += _push + dt * 0.32f;
        }
        _leanOf += (Math.Clamp(-_push * 5f, -0.5f, 0.5f) - _leanOf) * Flyer.Ease(dt, 5f);
        if (_party >= 0f && (_party += dt / 0.9f) >= 1f)
            _party = -1f;
        if (_job != Job.None)
            Work(dt);
        _motes.Step(dt);
    }

    protected override void Film(Scene scene)
    {
        float come = 1f - MathF.Pow(1f - _come, 3f), aside = (width / 2f - Room / 2f) / (height / 400f) / 407f, bump = MathF.Sin(_dip * MathF.PI);
        float dt = (float)Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalSeconds, 0.0, 0.05);
        (float s, float c) = MathF.SinCos(_turn);
        scene.Clock = _clock;
        scene.Air = 1f;
        if (IsKart)
        {
            VoxelModel kart = Karts.Of(_paint);
            float hop = (_party < 0f ? 0f : MathF.Sin(_party * MathF.PI) * 0.55f) + bump * 0.14f, lean = MathF.Sin(_clock * 1.1f) * 0.025f;
            var cloud = new Vector3(0f, 0f, 12f + MathF.Sin(_clock * 1.5f) * 0.08f - (1f - come) * 5f);
            scene.Lens = View.Look(cloud with { Z = 12f } + new Vector3(-s * 5.1f, c * 5.1f, 1.75f), _turn + aside, 0.26f, 0f, 1f);
            _heavens.Put(scene);
            Loose.Gather(scene, _clock);
            Swarm.Add(Fieldworks.Cushion, new Pose(cloud, 0f, 0f, lean), scene.Lens, 0f, scene.Dots, scale: 0.92f);
            var seat = new Pose(cloud + new Vector3(0f, 0f, hop), 0f, 0f, lean);
            Swarm.Add(kart, seat, scene.Lens, 0f, scene.Dots);
            _crew.Sit(kart, seat, scene.Lens, scene.Dots, false);
            // the kart stands still, so it is its trail that goes away
            if (_motes.Any < dt * 24f)
                Wake.One(_motes, kart, seat.On(new Vector3(_motes.Both * 6f, -4f, -17f)), new Vector3(0f, 3.4f, 0.5f), 0.8f, _clock);
        }
        else
        {
            VoxelModel plane = Fleet.Of(_all[_at]!).Model(_paint);
            float roll = _party < 0f ? 0f : MathF.Tau * _party * _party * (3f - 2f * _party);
            Vector3 at = _where + new Vector3(0f, 0f, 12f + MathF.Sin(_clock * 1.7f) * 0.14f - (1f - come) * 6f + bump * 0.18f);
            float away = PlaneBook.AwayOf(_all[_at]!);
            scene.Lens = View.Look(at + new Vector3(-s * away, c * away, 2.1f + (1f - come) * 5f), _turn + aside, 0.27f, 0f, 1f);
            _heavens.Put(scene);
            Loose.Gather(scene, _clock);
            var pose = new Pose(at, 0f, MathF.Sin(_clock * 1.1f) * 0.04f, MathF.Sin(_clock * 0.8f) * 0.07f + _leanOf + roll);
            Swarm.Add(plane, pose, scene.Lens, _clock * 34f, scene.Dots);
            _crew.Sit(plane, pose, scene.Lens, scene.Dots, false);
            Wake.Leave(_motes, plane, pose, dt, 0.9f, _clock);
        }
        _motes.Draw(scene.Lens, scene.Dots);
    }

    // ------------------------------------------------------------------ little pictures
    private Texture2D Icon(string kind, int id, int dye, Func<uint[]> art, int side)
    {
        if (_icons.TryGetValue((kind, id, dye), out Texture2D? known))
            return known;
        if (_icons.Count > 160)
        {
            foreach (Texture2D each in _icons.Values)
                each.Dispose();
            _icons.Clear();
        }
        var picture = new Texture2D(Game1.graphics.GraphicsDevice, side, side);
        picture.SetData(art());
        return _icons[(kind, id, dye)] = picture;
    }

    private Texture2D Swatch(int pattern) =>
        Icon("swatch", pattern, _paint.Main | _paint.Trim << 6 | _paint.Second << 12, () => Livery.Swatch(pattern, _paint, SwatchSide), SwatchSide);

    private Texture2D Charm(int charm) => Icon("charm", charm, _paint.Trim, () =>
    {
        var page = new Miniature(CharmSide, CharmSide, new Point(CharmSide / 2, CharmSide - 7));
        page.Clear();
        page.Add(Charms.Alone(charm, _paint.Trim), 0.35f);
        page.Outline();
        return page.Page;
    }, CharmSide);

    private Texture2D Piece(int part) => Icon("piece", part, IsKart ? 1 : 0, () =>
    {
        var page = new Miniature(PieceSide, PieceSide, new Point(PieceSide / 2, PieceSide / 2));
        page.Clear();
        page.Add(Charms.Piece(Tuning.NameOf(part, IsKart)), 0.4f, scale: 0.85f);
        page.Outline();
        return page.Page;
    }, PieceSide);

    private Item Thing(string id) => _items.TryGetValue(id, out Item? known) ? known : _items[id] = ItemRegistry.Create(id);

    // ------------------------------------------------------------------ the signs
    public override void draw(SpriteBatch b)
    {
        if (!_crew.Ready && Age > ShutMs)
            _crew.Sketch(b);                                // behind the curtain
        base.draw(b);
    }

    protected override void DrawSigns(SpriteBatch b)
    {
        float ease = GameBoard.Ease(_open), come = Math.Clamp((float)(Since - 820) / 260f, 0f, 1f);
        Board(b, ease);
        if (_job == Job.None)
        {
            if (_tab == Pieces && ease >= 1f)
                Button(b, Get, GetText, come, Wanted is { } recipe && Tuning.CanMake(_me, recipe), CloudMood.Shiny);
            Button(b, Back, BackText, come, usual: CloudMood.Day);
            if (_all.Count > 1)
                Button(b, Next, NextText, come, usual: CloudMood.Breeze);
        }
        else
        {
            DrawJob(b);
        }
        DevicePieces.DrawMoney(b, 16, 16);
    }

    private void Board(SpriteBatch b, float ease)
    {
        float slide = (1f - ease) * (BoardWide + 30) * Unit;
        Vector2 corner = new(_corner.X + slide, _corner.Y);
        Body(b, corner + new Vector2(BoardWide, BoardTall) * (Unit / 2f), BoardWide * Unit, BoardTall * Unit, CloudMood.Day);
        CloudInk ink = CloudMoods.Ink(CloudMood.Day);
        Large(b, I18n.Get(IsKart ? "air.kart.title" : "air.plane." + _all[_at]), corner + new Vector2(BoardWide / 2f, 4f) * Unit, 1.25f, (BoardWide - 6) * Unit, 18 * Unit, Gold, 1f, (int)(Since / 26) + 1);
        for (int k = 0; k < Tabs.Length; k++)
        {
            Rectangle box = BoxOf(Tab0 + k);
            box.X += (int)slide;
            bool isIt = k == _tab;
            CloudText name = Fit(I18n.Get("air.shop." + Tabs[k]), 32 * Unit);
            CloudMood mood = isIt ? CloudMood.Sunny : Over == Tab0 + k ? CloudMood.Shiny : CloudMood.Breeze;
            var at = new Vector2(box.Center.X, box.Center.Y - SwellOf(Tab0 + k) * Unit);
            Body(b, at, 28 * Unit, 8 * Unit, mood, variant: k);
            name.Draw(b, Whole(at), CloudMoods.Ink(mood).Text);
        }
        switch (_tab)
        {
            case Drawing:
                DrawDrawing(b, ink, slide);
                break;
            case Extras:
                DrawExtras(b, ink, slide);
                break;
            default:
                DrawPieces(b, ink, slide);
                break;
        }
    }

    private Vector2 Mid(int id, float slide)
    {
        Rectangle box = BoxOf(id);
        return Whole(new Vector2(box.Center.X + slide + ShakeOf(id), box.Center.Y - SwellOf(id) * Unit));
    }

    /// <summary>A line of the board, by its middle and in dots of it.</summary>
    private void Say(SpriteBatch b, string text, float y, Color tone, float slide, int widest = BoardWide - 10) =>
        Fit(text, widest * Unit).Draw(b, Whole(new Vector2(_corner.X + slide + BoardWide / 2f * Unit, _corner.Y + y * Unit)), tone);

    /// <summary>What is chosen has light behind it.</summary>
    private void Halo(SpriteBatch b, Vector2 at, float wide, float tall, float strength)
    {
        if (strength <= 0.01f)
            return;
        void Bar(float w, float h) => b.Draw(Game1.staminaRect, new Rectangle((int)(at.X - w * Unit / 2f), (int)(at.Y - h * Unit / 2f), (int)(w * Unit), (int)(h * Unit)), Gold * (0.75f * strength));
        Bar(wide, tall - 2f);
        Bar(wide - 2f, tall);
    }

    private void DrawDrawing(SpriteBatch b, CloudInk ink, float slide)
    {
        for (int k = 0; k < Livery.Count; k++)
        {
            Vector2 at = Mid(Pattern0 + k, slide);
            Halo(b, at, 17f, 17f, k == _paint.Pattern ? 1f : Over == Pattern0 + k ? 0.45f : 0f);
            b.Draw(Swatch(k), at, null, Color.White, 0f, new Vector2(SwatchSide / 2f), Unit, SpriteEffects.None, 1f);
        }
        int named = Over is >= Pattern0 and < Main0 ? Over - Pattern0 : _paint.Pattern;
        Say(b, I18n.Get("air.shop.pattern." + Livery.Names[named]), 69f, ink.Text, slide);
        for (int row = 0; row < 3; row++)
        {
            (string key, int picked, int first) = row switch { 0 => ("air.book.main", _paint.Main, Main0), 1 => ("air.book.trim", _paint.Trim, Trim0), _ => ("air.shop.second", _paint.Second, Second0) };
            bool isAsleep = row == 2 && _paint.Pattern == 0;                // without a drawing nobody would see it
            Say(b, I18n.Get(key), 78f + row * 17f, ink.Text * (isAsleep ? 0.55f : 1f), slide);
            for (int k = 0; k < Fleet.Colors.Length; k++)
                PlaneBook.Drop(b, Mid(first + k, slide), Fleet.Colors[k], Fleet.Colors[k] == picked && !isAsleep, SwellOf(first + k), Unit);
        }
    }

    /// <summary>What one has to know for something, in words.</summary>
    private static string Needs(Charms.Wish wish) => wish.Skill == Charms.Master ? I18n.Get("air.shop.needs.master")
        : I18n.Get("air.shop.needs", new { skill = Farmer.getSkillDisplayNameFromIndex(wish.Skill), number = wish.Level });

    private void DrawExtras(SpriteBatch b, CloudInk ink, float slide)
    {
        for (int k = 0; k < Charms.Count; k++)
        {
            Vector2 at = Mid(Charm0 + k, slide);
            bool can = Tuning.Knows(_me, Charms.All[k]);
            Halo(b, at, 20f, 18f, k == _paint.Charm ? 1f : Over == Charm0 + k ? 0.45f : 0f);
            if (k == 0)
                Nothing_(b, at);
            else
                b.Draw(Charm(k), at, null, can ? Color.White : new Color(38, 40, 74) * 0.55f, 0f, new Vector2(CharmSide / 2f), MathF.Max(2f, MathF.Round(Unit * 0.7f)), SpriteEffects.None, 1f);
        }
        Say(b, I18n.Get("air.shop.trail"), 95f, ink.Text, slide);
        for (int k = 0; k < Charms.Trails; k++)
        {
            Vector2 at = Mid(Trail0 + k, slide);
            bool can = Tuning.Knows(_me, Charms.Wakes[k]);
            Halo(b, at, 12f, 12f, k == _paint.Trail ? 1f : Over == Trail0 + k ? 0.45f : 0f);
            if (k == 0)
            {
                Nothing_(b, at);
                continue;
            }
            for (int j = 3; j >= 0; j--)
            {
                var tone = new Color { PackedValue = Wake.ToneOf(k, _paint.Trim, j * 0.65f + _clock, (j * 0.37f + 0.1f) % 1f) | 0xff000000u };
                int side = (int)MathF.Round((4.4f - j * 0.8f) * Unit);
                var spot = at + new Vector2((j - 1.4f) * 2.3f, MathF.Sin(_clock * 3f - j * 1.1f) * 1.2f) * Unit;
                if (can)                                        // the white ones have to be seen on a white cloud
                    b.Draw(Game1.staminaRect, new Rectangle((int)spot.X - side / 2 - Unit / 2, (int)spot.Y - side / 2 - Unit / 2, side + Unit / 2 * 2, side + Unit / 2 * 2), new Color(96, 104, 160));
                b.Draw(Game1.staminaRect, new Rectangle((int)spot.X - side / 2, (int)spot.Y - side / 2, side, side), can ? tone : new Color(38, 40, 74) * 0.35f);
            }
        }
        // what it is or, when nobody knows how to make it yet, who teaches it
        (string kind, Charms.Wish wish) = Over is >= Charm0 and < Trail0 ? ("charm", Charms.All[Over - Charm0]) : Over is >= Trail0 and < Part0 ? ("trail", Charms.Wakes[Over - Trail0])
            : ("charm", Charms.All[_paint.Charm]);
        Say(b, I18n.Get($"air.shop.{kind}.{wish.Name}"), 118f, ink.Text, slide);
        if (!Tuning.Knows(_me, wish))
            Say(b, Needs(wish), 127f, new Color(196, 62, 70), slide);
    }

    /// <summary>A small cross with soft corners: none of them.</summary>
    private void Nothing_(SpriteBatch b, Vector2 at)
    {
        foreach (float turn in new[] { MathHelper.PiOver4, -MathHelper.PiOver4 })
            b.Draw(Game1.staminaRect, at, null, new Color(150, 160, 196), turn, new Vector2(0.5f), new Vector2(8f, 2f) * Unit, SpriteEffects.None, 1f);
    }

    private void DrawPieces(SpriteBatch b, CloudInk ink, float slide)
    {
        for (int k = 0; k < Tuning.Count; k++)
        {
            Rectangle box = BoxOf(Part0 + k);
            var middle = new Vector2(box.Center.X + slide, box.Center.Y);
            Halo(b, middle, BoardWide - 6f, 14.5f, k == _part ? 0.6f : Over == Part0 + k ? 0.3f : 0f);
            string name = Tuning.NameOf(k, IsKart);
            b.Draw(Piece(k), Whole(new Vector2(box.X + slide + 9 * Unit, middle.Y - SwellOf(Part0 + k) * Unit)), null, Color.White, 0f, new Vector2(PieceSide / 2f), Unit * 0.48f, SpriteEffects.None, 1f);
            CloudText label = Fit(I18n.Get("air.shop.part." + name), 58 * Unit);
            label.Draw(b, Whole(new Vector2(box.X + slide + 19 * Unit + label.Width / 2f, middle.Y)), ink.Text);
            for (int puff = 0; puff < Tuning.Best; puff++)
            {
                bool isFull = puff < LevelOf(k);
                Vector2 at = Whole(new Vector2(box.Right + slide - (27f - puff * 10f) * Unit, middle.Y));
                if (!isFull)
                {
                    CloudBits.Draw(b, CloudBit.PuffHollow, at, Color.White, Unit * 0.8f);
                    continue;
                }
                Circle(b, at, 4f, 99f, Edge);
                Circle(b, at, 3f, 99f, new Color(255, 178, 48));
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 2 * Unit, (int)at.Y - 2 * Unit, Unit, Unit), new Color(255, 236, 170));
            }
        }
        string piece = Tuning.NameOf(_part, IsKart);
        Say(b, I18n.Get($"air.shop.fx.{(IsKart ? "kart" : "plane")}.{piece}"), 98f, ink.Text, slide);
        if (Wanted is not { } recipe)
            return;
        bool knows = Tuning.SkillOf(_me, recipe.Skill) >= recipe.Level;
        var red = new Color(196, 62, 70);
        if (!knows)
        {
            Say(b, Needs(new Charms.Wish(piece, recipe.Skill, recipe.Level)), 114f, red, slide);
            return;
        }
        float step = 46f, first = BoardWide / 2f - (recipe.Needs.Length - 1) * step / 2f;
        for (int k = 0; k < recipe.Needs.Length; k++)
        {
            Tuning.Need need = recipe.Needs[k];
            int has = _me.Items.CountId(need.Item);
            var at = new Vector2(_corner.X + slide + (first + k * step - 10f) * Unit, _corner.Y + 113f * Unit);
            DrawItem(b, Thing(need.Item), at, Unit * 0.85f);
            CloudText count = Fit($"{Math.Min(has, 999)}/{need.Many}", 40 * Unit);
            count.Draw(b, Whole(at + new Vector2(9 * Unit + count.Width / 2f, 0f)), has >= need.Many ? ink.Text : red);
        }
    }

    // ------------------------------------------------------------------ the piece that goes to its place
    private void DrawJob(SpriteBatch b)
    {
        if (_job is Job.Carry or Job.Fly)
        {
            float swing = _isHeld ? 0.12f : MathF.Sin(_clock * 3f) * 0.08f, size = Unit * (1.05f + (_isHeld ? 0.15f : 0f));
            if (_job == Job.Carry)
            {
                // where it goes, with a line of dots that walk there
                for (int k = 0; k < 9; k++)
                {
                    float t = (k + _clock * 1.6f % 1f) / 9f;
                    CloudBits.Draw(b, CloudBit.Dot, Whole(Vector2.Lerp(_piece, Heart, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 16f * Unit)), Color.White * (0.9f * MathF.Sin(t * MathF.PI)), Unit);
                }
                Tip(b, "air.shop.tip.carry");
            }
            b.Draw(Piece(_jobPart), Whole(_piece + new Vector2(Unit, 3f * Unit)), null, Color.Black * 0.25f, swing, new Vector2(PieceSide / 2f), size, SpriteEffects.None, 1f);
            b.Draw(Piece(_jobPart), Whole(_piece), null, Color.White, swing, new Vector2(PieceSide / 2f), size, SpriteEffects.None, 1f);
            return;
        }
        for (int k = 0; k < Nails; k++)
        {
            if (_job == Job.Done && _jobTime > 0.5f)
                break;                                          // its party is seen without anything over it
            Vector2 at = NailAt(k);
            bool isIn = k < _nail || _job == Job.Done;
            float r = isIn ? 2.6f : 4f;
            Circle(b, at + new Vector2(0f, Unit), r + 1.4f, 99f, Edge * 0.55f);
            Circle(b, at, r + 1f, 99f, Edge);
            Circle(b, at, r, 99f, isIn ? (_hits[k] >= 1f ? Gold : new Color(196, 204, 226)) : new Color(236, 240, 252));
        }
        if (_job == Job.Nail)
        {
            Vector2 at = NailAt(_nail);
            float off = MathF.Abs(Ring - RingNail);
            Color tone = off <= Perfect ? Gold : off <= Good ? new Color(150, 232, 150) : Color.White;
            Circle(b, at, Ring + 1.6f, 3.2f, Edge * 0.7f);
            Circle(b, at, Ring + 0.8f, 1.6f, tone);
            DrawHammer(b, at);
            Tip(b, "air.shop.tip.nail");
        }
        else if (_result.Length > 0)
        {
            Tell(b, _result, CloudMood.Sunny, GameBoard.Spring(Math.Clamp(_jobTime * 3f, 0f, 1f)));
        }
    }

    private void Tip(SpriteBatch b, string key) => Tell(b, I18n.Get(key), CloudMood.Day, 1f);

    /// <summary>A few words in a cloud of their own, under the vehicle.</summary>
    private void Tell(SpriteBatch b, string text, CloudMood mood, float size)
    {
        CloudText words = Fit(text, Math.Min(Room - 30 * Unit, 150 * Unit));
        var at = new Vector2(Room / 2f, height - 16 * Unit - words.Height / 2f);
        Body(b, at, words.Width + 10 * Unit, words.Height + 5 * Unit, mood, size);
        if (size > 0.7f)
            words.Draw(b, Whole(at), CloudMoods.Ink(mood).Text);
    }

    /// <summary>A circle made of the dots of the signs.</summary>
    /// <param name="thick">How thick its line is; all of it, if it is more than the circle.</param>
    private void Circle(SpriteBatch b, Vector2 at, float r, float thick, Color tone)
    {
        int most = (int)MathF.Ceiling(r);
        float inner = MathF.Max(0f, r - thick);
        for (int y = -most; y <= most; y++)
        {
            float outer = r * r - y * y;
            if (outer <= 0f)
                continue;
            int half = (int)MathF.Round(MathF.Sqrt(outer)), hole = inner * inner - y * y is var left and > 0f ? (int)MathF.Round(MathF.Sqrt(left)) : 0, top = (int)at.Y + y * Unit - Unit / 2, x = (int)at.X;
            if (hole == 0)
            {
                b.Draw(Game1.staminaRect, new Rectangle(x - half * Unit, top, half * 2 * Unit, Unit), tone);
                continue;
            }
            b.Draw(Game1.staminaRect, new Rectangle(x - half * Unit, top, (half - hole) * Unit, Unit), tone);
            b.Draw(Game1.staminaRect, new Rectangle(x + hole * Unit, top, (half - hole) * Unit, Unit), tone);
        }
    }

    /// <summary>The hammer waits up to the right of the nail, and falls on it.</summary>
    private void DrawHammer(SpriteBatch b, Vector2 nail)
    {
        // the blow that has just been given belongs to the nail before
        bool isFalling = _blow < 1f && _nail > 0;
        Vector2 at = isFalling ? NailAt(_nail - 1) : nail;
        float down = isFalling ? MathF.Sin(MathF.Min(1f, _blow * 1.4f) * MathF.PI) : 0f, turn = 0.75f - down * 0.95f;
        Vector2 grip = at + new Vector2(20f, -6f + down * 5f) * Unit;
        void Part(float x, float y, float w, float h, Color tone) =>
            b.Draw(Game1.staminaRect, grip + Vector2.Transform(new Vector2(x, y) * Unit, Matrix.CreateRotationZ(turn)), null, tone, turn, new Vector2(0.5f), new Vector2(w, h) * Unit, SpriteEffects.None, 1f);
        Part(-7f, 0f, 22f, 4.6f, Edge);
        Part(-7f, 0f, 20f, 2.8f, new Color(190, 128, 72));
        Part(-7f, -0.7f, 20f, 1f, new Color(226, 170, 104));
        Part(-17f, 1f, 7.6f, 14.6f, Edge);
        Part(-17f, 1f, 5.8f, 12.8f, new Color(142, 152, 184));
        Part(-18.6f, 1f, 1.6f, 12.8f, new Color(212, 220, 240));
    }
}
