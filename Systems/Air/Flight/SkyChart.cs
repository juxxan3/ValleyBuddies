using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The chart of the sky: the valley itself, seen from above. One chooses an island and who flies there, and also where Robin has
/// to build a strip. In the air it is the pause of the flight: the camera goes up to the clouds, and then back to the plane.
/// </summary>
internal sealed class SkyChart : SkyRoom
{
    private const int Fly = 1, Let = 2, Build = 3, Planes = 4, Back = 5, Agree = 6, Other = 7, NotNow = 8, Stroll = 9, Races = 10, Race = 11, NextWay = 12, Rivals = 13, Haven0 = 100, Spot0 = 600;

    /// <summary>How long the camera takes to go up from the plane.</summary>
    private const float Rise = 1.5f;

    /// <summary>From where something is seen: the eye, where it looks and how wide.</summary>
    private readonly record struct Sight(Vector3 Eye, float Heading, float Pitch, float Roll, float Zoom);

    /// <summary>The name of an island on the picture, or at its edge when it is out of it. The goal is where it is sliding to.</summary>
    private readonly record struct Tag(int Id, Haven Haven, Vector2 At, Vector2 Goal, float Turn, bool IsOut);

    private readonly Farmer _me;
    private readonly NPC? _mate;
    private readonly Archipelago _sky;
    private readonly Heavens _heavens;
    private readonly Strip? _from;
    private readonly Trip? _trip;
    private readonly List<(int Id, CloudText Words, bool Can)> _buttons = new();
    private readonly List<Tag> _tags = new();
    private readonly Dictionary<int, Rectangle> _boxes = new();

    /// <summary>Where each name of the edge was in the last image, and when: they slide along it, they do not jump.</summary>
    private readonly Dictionary<int, (Vector2 At, float Clock)> _slides = new();

    private Haven _at;
    private Sight _start;
    private Vector3 _look;
    private float _clock, _in, _away, _tilt = 0.96f, _far = 1f;
    private double _refreshed, _chosen;
    private int _seen;
    private string _line = string.Empty;
    private CloudNote? _note;
    private float _panelTop;

    /// <summary>Whether there is something to see near enough for a stroll.</summary>
    private readonly bool _canStroll;

    /// <summary>The room of the large name, and how far the words of the cloud go up not to cover it.</summary>
    private Rectangle _title;
    private float _up, _upTo;

    /// <summary>The spots that the cloud proposes for a strip, while one is being chosen; where none fits, they are for a post.</summary>
    private List<Point>? _spots;
    private int _spot;
    private bool _isPost;

    /// <summary>The ways of the races through the rings that begin here, while one is being chosen, and against whom.</summary>
    private List<RingCourse>? _ways;
    private int _way;

    /// <summary>How fast the neighbors are: it stays as it was chosen the last time.</summary>
    private static int _level;

    /// <summary>Something else than an island is being chosen.</summary>
    private bool IsBusy => _spots != null || _ways != null;

    /// <summary>The strip that would be built in one of those spots.</summary>
    private Strip Idea(int spot) => new(_at.Plot.Name, _spots![spot], IsPost: _isPost);

    /// <summary>The end of the key of a text that is another one when it speaks of a post.</summary>
    private static string Of(bool isPost) => isPost ? "_post" : string.Empty;

    // ------------------------------------------------------------------ opening
    /// <summary>Opens it on the ground, beside the plane; or from the air, without a strip.</summary>
    /// <param name="isClosed">The curtain is already closed.</param>
    internal static void Open(Strip? from, bool isClosed = false)
    {
        if (Game1.activeClickableMenu != null && !isClosed || Game1.eventUp || from == null && FlightHost.Current == null)
            return;
        Archipelago sky = Archipelago.Now;
        Haven? here = from != null ? sky.Of(from.Place) : null;
        if (from != null && here == null)
        {
            Game1.addHUDMessage(new HUDMessage(I18n.Get("air.failed"), HUDMessage.error_type));
            return;
        }
        Game1.activeClickableMenu = new SkyChart(from, here, sky, isClosed);
    }

    private SkyChart(Strip? from, Haven? here, Archipelago sky, bool isClosed)
        : base(from == null ? FlightHost.Window : null, SkyDisc.CloudsOf(SkyDisc.Over(Atlas.Today(from?.Place ?? string.Empty) ?? Game1.currentLocation)), isClosed)
    {
        (_me, _from, _sky) = (Game1.player, from, sky);
        _trip = from == null ? FlightHost.Current : null;
        _mate = _trip != null ? _trip.Mate : FlightHost.MateOf(_me);
        _heavens = _trip?.Heavens ?? new Heavens(Atlas.Today(from!.Place) ?? Game1.currentLocation);
        if (_trip == null)
            _sky.Wake(_me);
        _canStroll = Tour.IsPossible(_sky, (_trip != null ? _sky.Of(_trip.From.Place) : here)!);
        _at = here ?? (_trip?.Goal is { } goal ? _sky.Of(goal) : null) ?? _trip?.Under ?? _sky.Nearest(_trip!.Plane.At.X, _trip.Plane.At.Y, out _)!;
        _look = MiddleOf(_at);
        Arrange();
    }

    private static Vector3 MiddleOf(Haven haven) => new(haven.Plot.Middle, 1f);

    /// <summary>Where the plane is.</summary>
    private Vector3 Here => _trip?.Plane.At ?? Landmarks.SpotOf(_sky, _from!, 1.2f, Berths.In(_from!, _me));

    protected override bool Prepare()
    {
        if (_trip != null)
        {
            Lens now = _trip.Look(View);
            _start = new Sight(new Vector3(now.X, now.Y, now.High), now.Heading, now.Pitch, now.Roll, now.Focal / View.Look(Vector3.Zero, 0f, 0f, 0f, 1f).Focal);
            _look = new Vector3(_trip.Plane.At.X, _trip.Plane.At.Y, 1f);
            Suggest();
            return true;
        }
        _sky.Tick(_at.Plot.Middle, 12);
        if (!_at.Failed && !_sky.IsFresh(_at) || !_heavens.Ready)
            return false;
        // from beside the plane, and up
        Vector3 plane = Here;
        (float turn, float above) = Landmarks.Outlook(_sky, plane, 13f);
        _start = new Sight(plane + new Vector3(-MathF.Sin(turn) * 13f, MathF.Cos(turn) * 13f, above + 1.2f), turn, MathF.Atan2(above, 13f), 0f, 1f);
        _look = plane;
        Suggest();
        return true;
    }

    /// <summary>What is chosen when it opens: wherever one would most likely want to go.</summary>
    private void Suggest()
    {
        if (_trip == null)
        {
            Haven? other = null;
            float least = float.MaxValue;
            foreach (Haven haven in _sky.All)
            {
                float away = haven.Plot.Away(_look.X, _look.Y);
                if (haven != _at && haven.Known && Strips.At(haven.Plot.Name) is { IsReady: true } && away < least)
                    (other, least) = (haven, away);
            }
            if (other == null)
            {
                // the first strip: from farther away, to have where to choose, and looking at where everybody lives
                Tell("first");
                _far = 2.1f;
                other = _sky.Of("Town") is { Known: true, Failed: false } town ? town : null;
            }
            else if (FlightHost.FlightsOf(_me) is > 0 and < 3)
            {
                Tell(Game1.options.gamepadControls ? "triggers" : "wheel");
            }
            _at = other ?? _at;
        }
        _away = 24f;
        _chosen = Age;
        Refresh();
    }

    // ------------------------------------------------------------------ what can be done
    private static bool IsClosed(Haven haven) => Strips.WhyClosed(haven.Plot.Name) != null;

    private bool IsHere(Haven haven) => _from != null && string.Equals(haven.Plot.Name, _from.Place, StringComparison.OrdinalIgnoreCase);

    private static string Coins(int price) => Utility.getNumberWithCommas(price);

    /// <summary>What a flight to an island takes, in minutes of the clock of the game.</summary>
    private int MinutesTo(Haven haven)
    {
        Vector3 from = Here;
        Plane plane = _trip?.Plane.Plane ?? Fleet.Current(_me)?.Plane ?? Fleet.All[0];
        float seconds = Vector2.Distance(new Vector2(from.X, from.Y), haven.Plot.Middle) / plane.Pace + (_trip == null ? 9f : 5f);
        return Math.Max(10, (int)MathF.Round(seconds / 7f) * 10);
    }

    private void Refresh()
    {
        _refreshed = Age;
        _buttons.Clear();
        Strip? strip = Strips.At(_at.Plot.Name);
        bool lands = _at.Known && strip is { IsReady: true } && !IsClosed(_at);
        // nobody takes off from a strip that is closed: too late, or in the middle of a festival
        string? shut = _from != null ? Strips.WhyClosed(_from.Place) : null;
        int widest = Math.Max(200, width / 2 - 60);
        void Add(int id, string key, bool can = true, object? with = null) => _buttons.Add((id, Fit(I18n.Get("air.chart." + key, with), widest), can));

        if (_spots != null)
        {
            Add(Agree, "put", _me.Money >= Strips.Price, new { price = Coins(Strips.Price) });
            if (_spots.Count > 1)
                Add(Other, "other");
            Add(NotNow, "not_now");
            _line = I18n.Get("air.chart.spot" + Of(_isPost), new { number = _spot + 1, all = _spots.Count });
        }
        else if (_ways != null)
        {
            RingCourse way = _ways[_way];
            Add(Race, "race_go", shut == null);
            if (_ways.Count > 1)
                Add(NextWay, "race_other");
            _buttons.Add((Rivals, Fit(I18n.Get(_level == Rally.Solo ? "air.race.level.solo" : "air.race.level." + _level), widest), true));
            Add(NotNow, "not_now");
            _line = I18n.Get(way.Laps > 1 ? "air.rally.line_laps" : "air.rally.line", new { rings = way.Rings.Count, laps = way.Laps });
            if (Rally.ReadBest(_me, way) is { } best)
                _line += "  " + I18n.Get("air.race.best", new { time = RaceBoard.TimeOf(best.Time) });
        }
        else
        {
            string mate = _mate?.displayName ?? string.Empty;
            if (_trip != null)
            {
                bool isGoal = string.Equals(_trip.Course?.Place, _at.Plot.Name, StringComparison.OrdinalIgnoreCase), theirs = _trip.IsDriven;
                if (theirs)
                    Add(Fly, "helm");
                else if (_at.Known && !string.Equals(_trip.Goal, _at.Plot.Name, StringComparison.OrdinalIgnoreCase) && _trip.Under != _at)
                    Add(Fly, "mark");
                if (lands && !isGoal)
                    Add(Let, _mate != null ? "mate" : "cloud", with: new { npcName = mate });
                if (!theirs && _canStroll)
                    Add(Stroll, _mate != null ? "stroll" : "stroll_cloud", with: new { npcName = mate });
                Add(Races, "race");
                Add(Back, "go_on");
            }
            else if (_at.Known)
            {
                Add(Fly, IsHere(_at) ? "around" : "fly", shut == null);
                if (lands && !IsHere(_at))
                    Add(Let, _mate != null ? "mate" : "cloud", shut == null, new { npcName = mate });
                if (_canStroll)
                    Add(Stroll, _mate != null ? "stroll" : "stroll_cloud", shut == null, new { npcName = mate });
                Add(Races, "race", shut == null);
                if (strip == null && _at.Shown != null && _at.Plot.Name != "Farm")
                    Add(Build, "build", with: new { price = Coins(Strips.Price) });
            }
            string? why = Strips.WhyClosed(_at.Plot.Name);
            _line = shut != null && _at.Known ? I18n.Get("air.closed." + shut, new { place = Cockpit.NameOf(_from!.Place) })
                : !_at.Known ? I18n.Get("air.chart.veiled")
                : _at.Failed ? I18n.Get("air.chart.failed")
                : IsHere(_at) ? I18n.Get("air.chart.here")
                : strip == null ? I18n.Get(_at.Plot.Name == "Farm" ? "air.chart.nohangar" : "air.chart.none")
                : !strip.IsReady ? I18n.Get("air.chart.building" + Of(strip.IsPost))
                : why != null ? I18n.Get("air.closed." + why, new { place = Cockpit.NameOf(_at.Plot.Name) })
                : I18n.Get("air.chart.strip" + Of(strip.IsPost), new { minutes = MinutesTo(_at) });
        }
        LayOut();
        if (IsOpen)
            Connect();
    }

    /// <summary>The buttons in one row at the bottom, or in two when they do not fit.</summary>
    private void LayOut()
    {
        _boxes.Clear();
        int gap = 3 * Unit, all = -gap, tall = 0;
        foreach (var (_, words, _) in _buttons)
        {
            Point size = ButtonSize(words);
            all += size.X + gap;
            tall = Math.Max(tall, size.Y);
        }
        // the plane that waits in the corner has its own place: no button goes under it
        bool hasPlane = _from != null && !IsBusy;
        int free = hasPlane ? width - 60 * Unit : width - 6 * Unit;
        int rows = all > free - 6 * Unit && _buttons.Count > 1 ? 2 : 1, each = (_buttons.Count + rows - 1) / rows;
        for (int row = 0; row < rows; row++)
        {
            int from = row * each, to = Math.Min(_buttons.Count, from + each), wide = -gap;
            for (int k = from; k < to; k++)
                wide += ButtonSize(_buttons[k].Words).X + gap;
            int x = Math.Max(4 * Unit, Math.Min((width - wide) / 2, free - wide)), y = height - 7 * Unit - (rows - row) * (tall + 2 * Unit);
            for (int k = from; k < to; k++)
            {
                int w = ButtonSize(_buttons[k].Words).X;
                _boxes[_buttons[k].Id] = new Rectangle(x, y, w, tall);
                x += w + gap;
            }
        }
        _panelTop = height - 7 * Unit - rows * (tall + 2 * Unit);
        if (hasPlane)
            _boxes[Planes] = new Rectangle(width - 58 * Unit, height - 52 * Unit, 52 * Unit, 46 * Unit);
    }

    protected override void Arrange()
    {
        base.Arrange();
        if (_me != null)
            Refresh();
    }

    protected override void Tell(List<int> things)
    {
        if (!IsOpen)
            return;
        foreach (var (id, _, _) in _buttons)
            things.Add(id);
        if (_boxes.ContainsKey(Planes))
            things.Add(Planes);
        foreach (Tag tag in _tags)
            things.Add(tag.Id);
    }

    protected override Rectangle BoxOf(int id)
    {
        if (_boxes.TryGetValue(id, out Rectangle box))
            return box;
        foreach (Tag tag in _tags)
        {
            if (tag.Id != id)
                continue;
            Vector2 half = id >= Spot0 ? new Vector2(9f, 11f) * Unit : new Vector2(NameText(tag.Haven).Width / 2f + 4f * Unit, 9f * Unit);
            return new Rectangle((int)(tag.At.X - half.X), (int)(tag.At.Y - half.Y - (id >= Spot0 ? 7f * Unit : 3f * Unit)), (int)(half.X * 2f), (int)(half.Y * 2f));
        }
        return Rectangle.Empty;
    }

    protected override int Natural
    {
        get
        {
            foreach (var (id, _, can) in _buttons)
            {
                if (can)
                    return id;
            }
            return Nothing;
        }
    }

    protected override void Do(int id)
    {
        if (!IsOpen)
            return;
        if (id >= Spot0)
        {
            _spot = id - Spot0;
            Game1.playSound("smallSelect");
            Refresh();
            Jump(Agree);
            return;
        }
        if (id >= Haven0)
        {
            Choose(_sky.All[id - Haven0]);
            return;
        }
        switch (id)
        {
            case Back:
                GoBack();
                break;
            case Fly when _trip != null:
                Game1.playSound("bigSelect");
                FlightHost.Command(null, _trip.Tour != null ? null : _trip.Course != null ? _trip.Goal : _at.Plot.Name);
                Leave();
                break;
            case Stroll when _trip != null:
                Game1.playSound("bigSelect");
                FlightHost.Command(null, null, strolls: true);
                Leave();
                break;
            case Let when _trip != null:
                Game1.playSound("bigSelect");
                FlightHost.Command(Strips.At(_at.Plot.Name), _at.Plot.Name);
                Leave();
                break;
            case Fly:
                Depart(null);
                break;
            case Let:
                Depart(Strips.At(_at.Plot.Name));
                break;
            case Stroll:
                Depart(null, strolls: true);
                break;
            case Planes:
                Game1.playSound("bigSelect");
                StaysClosed = true;
                Leave(() => PlaneBook.Open(_from, isClosed: true));
                break;
            case Build:
                Look();
                break;
            case Other:
                _spot = (_spot + 1) % _spots!.Count;
                Game1.playSound("smallSelect");
                Tell(_isPost ? "post" : "spot");
                Refresh();
                break;
            case NotNow:
                GoBack();
                break;
            case Agree:
                Order();
                break;
            case Races:
                ShowWays();
                break;
            case NextWay:
                _way = (_way + 1) % _ways!.Count;
                _chosen = Age;
                Game1.playSound("smallSelect");
                Refresh();
                break;
            case Rivals:
                _level = _level >= 2 ? Rally.Solo : _level + 1;
                Game1.playSound("smallSelect");
                Refresh();
                break;
            case Race when _trip != null:
                Game1.playSound("bigSelect");
                RingCourse way = _ways![_way];
                FlightHost.Command(null, null);
                Leave(() =>
                {
                    exitThisMenuNoSound();
                    FlightHost.Race(way, _level);
                });
                break;
            case Race:
                Depart(null, rings: _ways![_way]);
                break;
        }
    }

    // ------------------------------------------------------------------ a race
    /// <summary>The ways through the rings that begin where the plane is.</summary>
    private void ShowWays()
    {
        Haven? home = _from != null ? _sky.Of(_from.Place) : FlightHost.HomeOf(_trip!);
        List<RingCourse> ways = home != null ? RingCourse.Plan(_sky, home) : new List<RingCourse>();
        if (ways.Count == 0)
        {
            No(Races);
            Tell("no_race");
            return;
        }
        Game1.playSound("bigSelect");
        (_ways, _way, _chosen) = (ways, Math.Min(1, ways.Count - 1), Age);
        Tell("race");
        Refresh();
        Jump(Natural);
    }

    protected override void GoBack()
    {
        if (!IsBusy)
        {
            base.GoBack();
            return;
        }
        Game1.playSound("bigDeSelect");
        (_spots, _ways) = (null, null);
        _chosen = Age;
        Refresh();
        Jump(Natural);
    }

    private void Choose(Haven haven)
    {
        if (_at != haven)
        {
            _at = haven;
            _chosen = Age;
            if (!haven.Known)
                Tell("veiled");
        }
        Game1.playSound("bigSelect");
        Refresh();
        Jump(Natural);
    }

    /// <summary>To the plane, with the curtain closed.</summary>
    /// <param name="strolls">Whoever goes along chooses where, and they come back.</param>
    /// <param name="rings">They go up for a race.</param>
    private void Depart(Strip? course, bool strolls = false, RingCourse? rings = null)
    {
        if (_from == null || Fleet.Current(_me) is not { } own)
            return;
        if (Strips.WhyClosed(_from.Place) != null)
        {
            No(rings != null ? Race : strolls ? Stroll : course == null ? Fly : Let);
            Refresh();
            return;
        }
        Game1.playSound("bigSelect");
        StaysClosed = true;
        string? goal = IsHere(_at) || strolls || rings != null ? null : _at.Plot.Name;
        Leave(() =>
        {
            exitThisMenuNoSound();
            if (!FlightHost.Start(_from, own.Plane, own.Paint, course, goal, isClosed: true, strolls, rings != null ? (rings, _level) : null))
                FlightHost.Unveil(Clouds);
        });
    }

    // ------------------------------------------------------------------ a new strip
    private void Look()
    {
        GameLocation? place = Atlas.Today(_at.Plot.Name);
        List<Point> spots = place != null ? Scout.Look(place, _at.Shown) : new List<Point>();
        _isPost = spots.Count == 0;
        if (_isPost && place != null)
            spots = Scout.Look(place, _at.Shown, isPost: true);         // a strip does not fit everywhere, but a cloud does
        if (spots.Count == 0)
        {
            Tell("no_spot");
            No(Build);
            return;
        }
        Game1.playSound("bigSelect");
        (_spots, _spot, _chosen) = (spots, 0, Age);
        Tell(_isPost ? "post" : "spot");
        Refresh();
        Jump(Natural);
    }

    private void Order()
    {
        if (_me.Money < Strips.Price)
        {
            Tell("money");
            No(Agree);
            return;
        }
        _me.Money -= Strips.Price;
        Strips.Order(_at.Plot.Name, _spots![_spot], isPost: _isPost);
        Game1.playSound("purchaseClick");
        DelayedAction.playSoundAfterDelay("axchop", 260);
        DelayedAction.playSoundAfterDelay("axchop", 560);
        Burst(new Vector2(width / 2f, height * 0.42f), CloudBit.Heart, 10, 34f);
        _spots = null;
        _chosen = Age;
        Tell("ordered" + Of(_isPost));
        Refresh();
        Jump(Natural);
    }

    /// <summary>The cloud with the hat says something about it.</summary>
    private void Tell(string what)
    {
        string key = "air.chart.say." + what;
        if (what is "spot" or "post")
            key += "." + (_spot % 3 + 1);
        string words = I18n.Get(key, new { playerName = _me.Name, place = Cockpit.NameOf(_at.Plot.Name) });
        _note = new CloudNote(null, words, CloudMood.Sunny, Math.Clamp(width / 3, 220, 95 * Unit), CloudNote.TimeFor(words) + 1500, Unit) { Voice = Chatter.CloudsVoice };
    }

    // ------------------------------------------------------------------ the camera
    protected override void Step(float dt)
    {
        _clock += dt;
        _up += (_upTo - _up) * Flyer.Ease(dt, 7f);
        if (_trip == null)
            _sky.Tick(new Vector2(_look.X, _look.Y), IsOpen ? 3.5 : 0);
        _in = Math.Clamp(_in + (IsLeaving && !HasCurtain ? -dt * 1000f / (float)GlideMs : dt / Rise), 0f, 1f);
        if (Age - _refreshed > 700 && !IsLeaving)
            Refresh();

        // it goes to what is chosen, and rises on the way when that is far
        Vector3 goal;
        float away, tilt;
        if (_spots != null)
        {
            Vector2 middle = Idea(_spot).Middle;
            float x = _at.Plot.X + middle.X, y = _at.Plot.Y + middle.Y;
            (goal, away, tilt) = (new Vector3(x, y + 1.6f, _at.Shown?.HighAt(x, y) ?? 0f), 30f, _isPost ? 0.6f : 0.74f);
        }
        else if (_ways != null)
        {
            // the whole way, however long it is
            Vector2 low = new(float.MaxValue), top = new(float.MinValue);
            foreach (Ring ring in _ways[_way].Rings)
                (low, top) = (Vector2.Min(low, new Vector2(ring.At.X, ring.At.Y)), Vector2.Max(top, new Vector2(ring.At.X, ring.At.Y)));
            float size = MathF.Max((top.X - low.X) * 0.9f, (top.Y - low.Y) * 1.45f);
            (goal, away, tilt) = (new Vector3((low + top) / 2f, 6f) + new Vector3(0f, size * 0.1f, 0f), Math.Clamp(size + 24f, 70f, 620f) * MathF.Min(_far, 1.6f), 0.8f);
        }
        else
        {
            goal = MiddleOf(_at) + new Vector3(0f, _at.Plot.Rows * 0.06f + 4f, 0f);
            (away, tilt) = (Math.Clamp(MathF.Max(_at.Plot.Cols * 0.95f, _at.Plot.Rows * 1.3f), 64f, 210f) * _far, 0.96f);
        }
        if (IsLeaving)
            return;
        float left = Vector2.Distance(new Vector2(goal.X, goal.Y), new Vector2(_look.X, _look.Y)), pull = Flyer.Ease(dt, 3.1f);
        _look += (goal - _look) * pull;
        _away += (away + MathF.Min(left * 0.55f, 260f) - _away) * Flyer.Ease(dt, 2.7f);
        _tilt += (tilt - _tilt) * pull;
    }

    /// <summary>From the plane to the clouds, and back.</summary>
    private Sight Camera
    {
        get
        {
            float turn = MathF.Sin(_clock * 0.23f) * (_spots != null ? 0.16f : 0.06f), t = _in * _in * _in * (_in * (_in * 6f - 15f) + 10f);
            (float s, float c) = MathF.SinCos(turn);
            (float sp, float cp) = MathF.SinCos(_tilt);
            var high = new Sight(_look + new Vector3(-s * cp * _away, c * cp * _away, sp * _away), turn, _tilt, 0f, 1f);
            if (t >= 1f)
                return high;
            return new Sight(Vector3.Lerp(_start.Eye, high.Eye, t), _start.Heading + MathHelper.WrapAngle(high.Heading - _start.Heading) * t, MathHelper.Lerp(_start.Pitch, high.Pitch, t), _start.Roll * (1f - t), MathHelper.Lerp(_start.Zoom, high.Zoom, t));
        }
    }

    protected override void Film(Scene scene)
    {
        Sight sight = Camera;
        scene.Lens = View.Look(sight.Eye, sight.Heading, sight.Pitch, sight.Roll, sight.Zoom);
        scene.Clock = (_trip?.Clock ?? 0f) + _clock;
        scene.Air = MathHelper.Lerp(1f, 0.16f, _in);
        _heavens.Put(scene);
        _sky.Gather(scene);
        Landmarks.Gather(scene, _sky, scene.Clock);
        if (_spots != null && _at.Shown != null)
            Landmarks.Place(scene, _sky, _at, Idea(_spot), Atlas.Today(_at.Plot.Name) is { } place ? (int)place.GetSeason() : 1, scene.Clock);
        _ways?[_way].Gather(scene);
        if (_trip == null)
            return;
        _trip.GatherOthers(scene);
        Swarm.Add(_trip.Plane.Model, _trip.Plane.Pose, scene.Lens, scene.Clock * 30f, scene.Dots, far: 400f);
        _trip.Crew.Sit(_trip.Plane.Model, _trip.Plane.Pose, scene.Lens, scene.Dots, false);
    }

    // ------------------------------------------------------------------ the signs
    private CloudText NameText(Haven haven) => Fit(haven.Known ? Cockpit.NameOf(haven.Plot.Name) : "?", 90 * Unit);

    /// <summary>The names that are in sight, and the strips that are not.</summary>
    private void FindTags()
    {
        _tags.Clear();
        if (_spots != null)
        {
            for (int k = 0; k < _spots.Count; k++)
            {
                Vector2 middle = Idea(k).Middle;
                float x = _at.Plot.X + middle.X, y = _at.Plot.Y + middle.Y;
                if (k != _spot && View.ToScreen(new Vector3(x, y, (_at.Shown?.HighAt(x, y) ?? 0f) + 0.5f)) is { } spot && spot.X > 0f && spot.X < width && spot.Y > 0f && spot.Y < _panelTop - 26f * Unit)
                    _tags.Add(new Tag(Spot0 + k, _at, new Vector2(spot.X, spot.Y), new Vector2(spot.X, spot.Y), 0f, false));
            }
            return;
        }
        if (_ways != null)
            return;
        float low = _panelTop - 44f * Unit;
        // first what is in the picture, each name on its own island
        for (int k = 0; k < _sky.All.Count; k++)
        {
            Haven haven = _sky.All[k];
            if (InSight(haven, low) is { } at && Free(haven, at, low) is { } spot)
                _tags.Add(new Tag(Haven0 + k, haven, spot, spot, 0f, false));
        }
        // then the strips that are out of it, and the nearest places that one knows, so there is always somewhere to go
        int away = 0;
        for (int k = 0; k < _sky.All.Count; k++)
        {
            Haven haven = _sky.All[k];
            if (haven != _at && haven.Known && Strips.At(haven.Plot.Name) is { IsReady: true } && InSight(haven, low) == null && AtEdge(k, low))
                away++;
        }
        for (; away < 6; away++)
        {
            int next = -1;
            float least = 420f;
            for (int k = 0; k < _sky.All.Count; k++)
            {
                Haven haven = _sky.All[k];
                if (haven == _at || !haven.Known || haven.Failed || haven.Plot.Away(_look.X, _look.Y) is var far && far >= least || IsTagged(Haven0 + k) || InSight(haven, low) != null)
                    continue;
                (next, least) = (k, far);
            }
            if (next < 0 || !AtEdge(next, low))
                break;
        }
    }

    /// <summary>Where the middle of an island is on the screen, when its name fits there.</summary>
    private Vector2? InSight(Haven haven, float low)
    {
        float half = NameText(haven).Width / 2f + 5f * Unit;
        return View.ToScreen(new Vector3(haven.Plot.Middle, 7f)) is { } at && at.X > half && at.X < width - half && at.Y > 12f * Unit && at.Y < low ? new Vector2(at.X, at.Y) : null;
    }

    private bool IsTagged(int id)
    {
        foreach (Tag tag in _tags)
        {
            if (tag.Id == id)
                return true;
        }
        return false;
    }

    /// <summary>A place that is out of the picture waits at its edge, on the side where it is: never in the middle, where it would seem the name of another island.</summary>
    /// <returns>Whether there was room for it.</returns>
    private bool AtEdge(int k, float low)
    {
        Haven haven = _sky.All[k];
        float half = NameText(haven).Width / 2f + 5f * Unit, side = MathF.Max(half + 5f * Unit, 27f * Unit), top = 32f * Unit;
        float across = width - side * 2f, down = low - top, all = down * 2f + across;
        if (across <= 0f || down <= 0f)
            return false;
        Vector2 way = haven.Plot.Middle - new Vector2(_look.X, _look.Y);
        way = way.LengthSquared() > 0.01f ? Vector2.Normalize(way) : new Vector2(0f, -1f);
        // the edge is a line that goes up by the left, along the top and down by the right: what is to the south waits at one of its two feet
        float reach = MathF.Min(across / 2f / MathF.Max(0.001f, MathF.Abs(way.X)), down / 2f / MathF.Max(0.001f, MathF.Abs(way.Y)));
        float x = across / 2f + way.X * reach, y = down / 2f + way.Y * reach;
        float on = way.Y > 0f && y > down - 1f ? (way.X < 0f ? 0f : all) : x < 1f ? down - y : x > across - 1f ? down + across + y : down + x;
        for (int n = 0; n < 40; n++)
        {
            // when somebody is already there, a little more along the edge, to one side and to the other
            float s = on + (n % 2 == 0 ? 1f : -1f) * ((n + 1) / 2) * 5f * Unit;
            if (s < 0f || s > all)
                continue;
            Vector2 spot = s < down ? new Vector2(side, low - s) : s > down + across ? new Vector2(width - side, top + s - down - across) : new Vector2(side + s - down, top);
            if (!IsFree(haven, spot, true))
                continue;
            int id = Haven0 + k;
            Vector2 at = _slides.TryGetValue(id, out var last) && _clock - last.Clock < 0.2f ? Vector2.Lerp(last.At, spot, Flyer.Ease(_clock - last.Clock, 9f)) : spot;
            _slides[id] = (at, _clock);
            _tags.Add(new Tag(id, haven, at, spot, MathF.Atan2(way.Y, way.X), true));
            return true;
        }
        return false;
    }

    /// <summary>An island is chosen by touching any part of it, and not only its name.</summary>
    protected override int Behind(int x, int y)
    {
        if (!IsOpen || IsBusy || y > _panelTop || View.ToGround(new Vector2(x, y), 1f) is not { } at || _sky.Nearest(at.X, at.Y, out float away) is not { } haven || away > 0f || haven == _at)
            return Nothing;
        for (int k = 0; k < _sky.All.Count; k++)
        {
            if (_sky.All[k] == haven)
                return Haven0 + k;
        }
        return Nothing;
    }

    /// <summary>How much room a name needs over it: more when it has a flag or a heart, and more with its cloud around.</summary>
    private static float RoomOf(Haven haven, bool isOut) => (haven.Known && (haven.Plot.Name == "Farm" || Strips.At(haven.Plot.Name) is { IsReady: true }) ? 22f : 15f) + (isOut ? 5f : 0f);

    /// <summary>Whether a name would not touch any of the ones that are already there.</summary>
    private bool IsFree(Haven haven, Vector2 at, bool isOut)
    {
        float half = NameText(haven).Width / 2f;
        foreach (Tag other in _tags)
        {
            float room = (at.Y >= other.Goal.Y ? RoomOf(haven, isOut) : RoomOf(other.Haven, other.IsOut)) * Unit, wide = (isOut || other.IsOut ? 15f : 10f) * Unit;
            if (MathF.Abs(other.Goal.Y - at.Y) < room && MathF.Abs(other.Goal.X - at.X) < half + NameText(other.Haven).Width / 2f + wide)
                return false;
        }
        return true;
    }

    /// <summary>A name does not go over another one: it moves a little up or down on its island, and when there is no room it waits until one looks nearer.</summary>
    private Vector2? Free(Haven haven, Vector2 at, float low)
    {
        for (int k = 0; k < 15; k++)
        {
            var spot = new Vector2(at.X, at.Y + (k % 2 == 0 ? 1f : -1f) * ((k + 1) / 2) * 4f * Unit);
            if (spot.Y >= 12f * Unit && spot.Y <= low && IsFree(haven, spot, false))
                return spot;
        }
        return haven == _at ? at : null;
    }

    protected override void DrawSigns(SpriteBatch b)
    {
        float shown = GameBoard.Ease((_in - 0.55f) / 0.45f);
        FindTags();
        int seen = 0;
        foreach (Tag tag in _tags)
            seen = seen * 31 + tag.Id;
        if (seen != _seen)
        {
            _seen = seen;
            Connect();
        }
        if (shown <= 0f)
            return;
        Route(b, shown);
        foreach (Tag tag in _tags)
            DrawTag(b, tag, shown);
        if (View.ToScreen(Here + new Vector3(0f, 0f, 2f)) is { } me && me.X > 0f && me.X < width && me.Y > 0f && me.Y < height)
            CloudMedallion.DrawSmall(b, _me, SkyDisc.Over(Game1.currentLocation), Clouds, new Vector2(me.X, me.Y - 11f * Unit - MathF.Abs(MathF.Sin(_clock * 3f)) * 2f * Unit), shown, shown, Now, 0f, Unit / 4f);
        Panel(b, shown);
        if (_boxes.ContainsKey(Planes))
            DrawPlane(b, shown);
        Cloud(b, shown);
        if (_spots != null)
            DevicePieces.DrawMoney(b, width - 300, 16);
    }

    /// <summary>A way of little clouds from the plane to what is chosen.</summary>
    private void Route(SpriteBatch b, float shown)
    {
        if (_ways != null)
        {
            Loop(b, _ways[_way], shown);
            return;
        }
        if (_spots != null || IsHere(_at) || _trip?.Under == _at)
            return;
        Vector3 from = Here, to = Strips.At(_at.Plot.Name) is { IsReady: true } strip && _at.Known ? Landmarks.SpotOf(_sky, strip, 0.6f, strip.First) : MiddleOf(_at);
        float far = Vector3.Distance(from, to), since = Math.Clamp((float)(Age - _chosen) / 900f, 0f, 1f);
        int many = Math.Clamp((int)(far / 6f), 5, 46);
        for (int k = 0; k < many; k++)
        {
            float t = (k + _clock * 1.1f % 1f) / many;
            if (t > since || View.ToScreen(Vector3.Lerp(from, to, t) + new Vector3(0f, 0f, 4f * t * (1f - t) * MathF.Min(24f, far * 0.2f))) is not { } at)
                continue;
            float size = MathF.Min(1f, MathF.Min(t, 1f - t) * 12f);
            Vector2 spot = Whole(new Vector2(at.X, at.Y));
            CloudBits.Draw(b, CloudBit.Dot, spot, Edge * (0.55f * shown), Unit * (0.45f + size * 0.75f));
            CloudBits.Draw(b, CloudBit.Dot, spot, Color.White * shown, Unit * (0.2f + size * 0.6f));
        }
    }

    /// <summary>Little clouds that go from ring to ring, and a flag on the first one.</summary>
    private void Loop(SpriteBatch b, RingCourse way, float shown)
    {
        int all = way.Rings.Count;
        float since = Math.Clamp((float)(Age - _chosen) / 1400f, 0f, 1f) * all;
        for (int k = 0; k < all; k++)
        {
            Vector3 from = way.Rings[k].At, to = way.Rings[(k + 1) % all].At;
            for (int n = 0; n < 4; n++)
            {
                float t = (n + _clock * 1.1f % 1f) / 4f;
                if (k + t > since || View.ToScreen(Vector3.Lerp(from, to, t)) is not { } at)
                    continue;
                Vector2 spot = Whole(new Vector2(at.X, at.Y));
                CloudBits.Draw(b, CloudBit.Dot, spot, Edge * (0.5f * shown), Unit * 0.95f);
                CloudBits.Draw(b, CloudBit.Dot, spot, Color.White * shown, Unit * 0.6f);
            }
        }
        if (View.ToScreen(way.Rings[0].At + new Vector3(0f, 0f, way.Rings[0].Radius + 1f)) is { } first)
            Flag(b, new Vector2(first.X, first.Y), Gold, shown, 1f);
    }

    private void DrawTag(SpriteBatch b, Tag tag, float shown)
    {
        float swell = SwellOf(tag.Id);
        if (tag.Id >= Spot0)
        {
            Flag(b, tag.At - new Vector2(0f, swell * 2f * Unit), Gold, shown, 1f + swell * 0.2f);
            return;
        }
        bool isChosen = tag.Haven == _at, isReady = Strips.At(tag.Haven.Plot.Name) is { IsReady: true };
        CloudText name = NameText(tag.Haven);
        float strength = shown * (isChosen || isReady || swell > 0f ? 1f : tag.Haven.Known ? 0.86f : 0.7f);
        Vector2 at = Whole(tag.At - new Vector2(0f, swell * Unit));
        Vector2 sign = at - new Vector2(0f, 9f * Unit);
        if (tag.IsOut)
        {
            // where it is: an arrow of three steps
            var way = new Vector2(MathF.Cos(tag.Turn), MathF.Sin(tag.Turn));
            for (int k = 0; k < 3; k++)
            {
                Vector2 spot = Whole(sign + way * ((k * 4.6f + (isReady || tag.Haven.Plot.Name == "Farm" ? 11f : 6f) + MathF.Sin(_clock * 6f - k) * 1.2f) * Unit));
                CloudBits.Draw(b, CloudBit.Dot, spot, Edge * (strength * (0.8f - k * 0.2f)), Unit * (1.5f - k * 0.25f));
                CloudBits.Draw(b, CloudBit.Dot, spot, Gold * (strength * (1f - k * 0.2f)), Unit * (1f - k * 0.22f));
            }
            // and its name in a cloud, so it is not taken for the one of the island that is under it
            Body(b, at, name.Width + 2f * Unit, name.Height, swell > 0.4f ? CloudMood.Sunny : Clouds, 1f + swell * 0.05f, tag.Id % 3, strength);
        }
        if (tag.Haven.Plot.Name == "Farm" && tag.Haven.Known)
            CloudBits.Draw(b, CloudBit.HeartSmall, sign, Color.White * strength, Unit * 0.9f);
        else if (isReady)
            Flag(b, sign, isChosen ? Gold : new Color(226, 74, 66), strength, 0.8f);
        if (tag.IsOut)
            name.Draw(b, at, CloudMoods.Ink(swell > 0.4f ? CloudMood.Sunny : Clouds).Text * strength);
        else
            Write(b, name, at, isChosen ? Gold : swell > 0.4f ? new Color(255, 240, 190) : Color.White, strength);
    }

    /// <summary>A little flag on its pole.</summary>
    private void Flag(SpriteBatch b, Vector2 foot, Color tone, float strength, float size)
    {
        float dot = Unit * size;
        void Box(float x, float y, float w, float h, Color color) => b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X + x * dot), (int)(foot.Y + y * dot), (int)MathF.Ceiling(w * dot), (int)MathF.Ceiling(h * dot)), color * strength);
        Box(-2.6f, -8.6f, 2.4f, 12.2f, Edge);
        Box(-0.6f, -8.6f, 8f, 6.4f, Edge);
        Box(-2f, -8f, 1.2f, 11f, new Color(222, 180, 120));
        for (int k = 0; k < 4; k++)
        {
            float wave = MathF.Sin(_clock * 6f + k * 1.1f) * 0.5f;
            Box(-0.4f + k * 1.8f, -7.8f + wave, 1.9f, 4.6f - k * 0.5f, k % 2 == 0 ? tone : Color.White);
        }
    }

    /// <summary>The name of what is chosen, what is known of it and what can be done.</summary>
    private void Panel(SpriteBatch b, float shown)
    {
        CloudText line = Fit(_line, Math.Min(width - 40, 210 * Unit));
        float down = (1f - shown) * 40f * Unit, middle = _panelTop - 6f * Unit - line.Height / 2f + down;
        string name = _ways != null ? I18n.Get("air.rally.course." + _ways[_way].Kind) : _spots != null ? I18n.Get("air.chart.where" + Of(_isPost)) : _at.Known ? Cockpit.NameOf(_at.Plot.Name) : "? ? ?";
        _title = Large(b, name, new Vector2(width / 2f, middle - line.Height / 2f - 15f * Unit), 1.5f, Math.Min(width - 60, 230 * Unit), 24 * Unit, Gold, shown, (int)((Age - _chosen) / 24) + 1);
        Body(b, new Vector2(width / 2f, middle), line.Width + 6f * Unit, line.Height, Clouds, 1f, 2, shown);
        line.Draw(b, Whole(new Vector2(width / 2f, middle)), CloudMoods.Ink(Clouds).Text * shown);
        for (int k = 0; k < _buttons.Count; k++)
        {
            var (id, words, can) = _buttons[k];
            Button(b, id, words, Math.Clamp((float)(Since - 700 - k * 80) / 260f, 0f, 1f) * shown, can, Clouds);
        }
    }

    /// <summary>The plane that is going to fly, to change it for another one.</summary>
    private void DrawPlane(SpriteBatch b, float shown)
    {
        if (Fleet.Current(_me) is not { } own)
            return;
        Rectangle box = BoxOf(Planes);
        float swell = SwellOf(Planes), down = (1f - shown) * 60f * Unit;
        var at = new Vector2(box.Center.X, box.Center.Y + down);
        Body(b, at + new Vector2(0f, 7f * Unit), 30f * Unit, 14f * Unit, Over == Planes ? CloudMood.Sunny : Clouds);
        Texture2D plane = AirPort.Resting(own.Plane, own.Paint, (int)Season.Summer);
        b.Draw(plane, Whole(at + new Vector2(0f, MathF.Sin(_clock * 2.4f) * Unit - 3f * Unit - swell * 2f * Unit)), null, Color.White, MathF.Sin(_clock * 1.3f) * 0.04f, AirPort.RestingHeart, Unit * (0.5f + swell * 0.06f), SpriteEffects.None, 1f);
        Write(b, Fit(I18n.Get("air.plane." + own.Plane.Id), 60 * Unit), new Vector2(at.X, at.Y + 17f * Unit), Color.Lerp(Color.White, Gold, swell), shown);
    }

    /// <summary>The cloud with the hat keeps the chart, and has something to say about it.</summary>
    private void Cloud(SpriteBatch b, float shown)
    {
        if (_note?.IsGone(Now) == true)
            _note = null;
        if (_note == null || _in < 0.9f && !IsLeaving)
            return;
        var head = new Vector2(24f * Unit, height - 24f * Unit + (1f - shown) * 50f * Unit);
        CloudMedallion.DrawSmall(b, HatCloud.Portrait, null, CloudIcons.Happy, SkyKind.Day, Clouds, head, shown, shown, Now, _note.IsBeingSaid ? MathF.Abs(MathF.Sin(_clock * 12f)) * 2.4f : 0f, scale: Unit * 0.5f);
        // where a long name comes as far as here, the words go above it
        float x = Math.Max(head.X, _note.Width / 2f + 8f * Unit), low = head.Y - 26f * Unit;
        _upTo = x + _note.Width / 2f + 7f * Unit > _title.Left && low + 3f * Unit > _title.Top ? low + 5f * Unit - _title.Top : 0f;
        _note.Draw(b, new Vector2(x, low - _up - _note.Height / 2f), head - new Vector2(0f, 14f * Unit), Now, shown);
    }

    // ------------------------------------------------------------------ nearer and farther
    public override void receiveScrollWheelAction(int direction) => Near(direction > 0);

    public override void receiveGamePadButton(Buttons button)
    {
        if (button is Buttons.RightTrigger or Buttons.LeftTrigger)
            Near(button == Buttons.RightTrigger);
        else
            base.receiveGamePadButton(button);
    }

    private void Near(bool isNearer)
    {
        if (!IsOpen || IsLeaving || _spots != null)
            return;
        float before = _far;
        _far = Math.Clamp(_far * (isNearer ? 0.8f : 1.25f), 0.42f, 3.4f);
        if (_far != before)
            Game1.playSound("shiny4");
    }
}
