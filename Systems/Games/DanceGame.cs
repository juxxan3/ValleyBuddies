using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// A dance for two, wherever there is a jukebox. The song has its steps written, one letter for each beat, and the couple goes
/// around the floor with them: the farmer answers each beat, and whatever they answer the dance goes on, because the companion
/// pulls. Nobody loses: it can only be danced better or worse.
/// </summary>
internal sealed class DanceGame : SeasonGame
{
    internal const string FoxtrotCue = "juxxan.valleybuddies_foxtrot", WaltzCue = "juxxan.valleybuddies_waltz", ClapCue = "juxxan.valleybuddies_clap", ApplauseCue = "juxxan.valleybuddies_applause";

    /// <summary>
    /// A song and its steps: f goes on and b comes back, u and d go up and down the room, o is a turn under the arm, c a clap,
    /// h the last figure, and a dot is a beat to breathe.
    /// </summary>
    private sealed record Song(string Cue, double First, double Beat, int InBar, string Steps);

    private static readonly Song Foxtrot = new(FoxtrotCue, 300, 60000d / 132, 4,
        ".... .... f.f. uub. b.b. ddo. u.f. bbf. d.b. ffo. f.b. fbfc b.f. bfbc u.d. udoc d.u. duo. f.f. uub. b.b. ddo. f.b. .ch.");

    private static readonly Song Waltz = new(WaltzCue, 300, 60000d / 96, 3,
        "... ... f.. ubb d.. o.. b.. dff u.. o.. fuu b.. fdd o.. bdu f.. bud o.. f.. ubb d.. o.. f.. b.. h..");

    /// <summary>One step of the couple, and the beat it belongs to.</summary>
    private sealed class Step
    {
        public double At, Lasts, Done;
        public DanceMove Move;
        public Point To;
        public bool IsStrong;
        public Grade Grade;
        public Vector2 Seen;
        public bool IsSeen;
    }

    private enum Grade { Waiting, Skipped, Missed, Good, Perfect }

    /// <summary>A shoe print that stays for a moment on the floor.</summary>
    private readonly record struct Print(Vector2 At, bool IsSide, bool IsMine, double Born);

    /// <summary>Somebody who is in the room, and how they were standing.</summary>
    private readonly record struct Guest(NPC Who, Vector2 Offset, float Late);

    /// <summary>How far from the beat a step can be: this near it is perfect, and this far it still counts.</summary>
    private const double PerfectMs = 105, GoodMs = 235;

    /// <summary>What is heard now left the computer a moment ago.</summary>
    private const double LagMs = 38;

    private const int InRow = 8, Lights = 3;
    private const string LightId = "juxxan.valleybuddies_Dance";

    private static readonly Point[] Sizes = { new(7, 4), new(6, 4), new(6, 3), new(5, 3), new(4, 3) };

    /// <summary>The last song of this player, so that the next one is the other.</summary>
    private static readonly PerScreen<(string? Cue, ulong Tick)> Last = new();

    private readonly Song _song;
    private readonly List<Step> _steps = new();
    private readonly List<Print> _prints = new();
    private readonly List<Guest> _guests = new();
    private readonly bool _isClose, _isLight;

    private Rectangle _field;
    private Point _home;
    private bool _breathes, _isSilent, _hasSpoken, _ended;

    internal DanceGame(NPC who, Farmer me, GameCamera camera)
        : base(GameKind.Dance, who, me, camera)
    {
        // whoever is more than a friend begins with the slow one; after a dance comes the other
        (string? cue, ulong tick) = Last.Value;
        bool slow = cue != null && ModEntry.CurrentTick - tick < 2400 ? cue != WaltzCue : CloudWheel.IsRomantic(who);
        _song = slow ? Waltz : Foxtrot;
        _isClose = slow && CloudWheel.IsRomantic(who);
        _isLight = who.Age == NPC.child || (who.Sprite?.SpriteHeight ?? 32) < 32;
    }

    private bool IsSlow => ReferenceEquals(_song, Waltz);

    internal override bool IsTogether => true;

    internal override int Medal => Mine >= 85 ? 3 : Mine >= 60 ? 2 : Mine >= 30 ? 1 : 0;

    internal override bool IsOver => _next >= _steps.Count && SongTime > _steps[^1].At + 420;

    internal override double Finale => 3400;

    internal override double PhotoMs => 700;

    internal override Vector2 PhotoAt => _at - new Vector2(0f, 60f);

    /// <summary>With the keys the pointer would only be in the way: it is there while the mouse moves.</summary>
    internal override bool ShowsPointer => _life - _mouseAt < 2400;

    /// <summary>The signs around the couple; the place over their heads, only when a sign is there or about to be.</summary>
    internal override Rectangle Busy
    {
        get
        {
            if (_ended || _next >= _steps.Count || _steps[_next].At - SongTime > SeenMs)
                return Rectangle.Empty;
            int top = CanTalk() ? -72 : -240;
            return new Rectangle((int)_at.X - 196, (int)_at.Y + top, 392, 136 - top);
        }
    }

    internal override string TogetherKey => "game.dance.title." + Medal;

    internal override string ProudKind => Medal >= 2 ? "dance.proud" : "dance.clumsy";

    // ------------------------------------------------------------------ the floor and the steps
    /// <summary>The Saloon always has music; anywhere else somebody has to have left a jukebox near, or turned the radio on at home.</summary>
    internal static bool HasMusic(GameLocation place, Farmer me)
    {
        if (place.Name == "Saloon" || Evenings.EveningModule.IsRadioOn(place))
            return true;
        const int reach = 12;
        Point at = me.TilePoint;
        for (int y = at.Y - reach; y <= at.Y + reach; y++)
        {
            for (int x = at.X - reach; x <= at.X + reach; x++)
            {
                if (place.objects.TryGetValue(new Vector2(x, y), out StardewValley.Object? thing) && thing.QualifiedItemId == "(BC)209")
                    return true;
            }
        }
        return false;
    }

    internal override bool FindRoom()
    {
        if (GameRoom.Field(Place, Who, MyFeet, Sizes) is not { } field)
            return false;
        _field = field;
        Write();
        return true;
    }

    internal override Rectangle Floor => _field;

    private static Point WayOf(DanceMove move) => move switch { DanceMove.Up => new Point(0, -1), DanceMove.Right => new Point(1, 0), DanceMove.Down => new Point(0, 1), DanceMove.Left => new Point(-1, 0), _ => Point.Zero };

    /// <summary>The steps of the song on this floor. What would go through a wall goes the other way.</summary>
    private void Write()
    {
        _steps.Clear();
        bool mirrored = Chance(0.5f), flipped = Chance(0.5f);
        var floor = new Rectangle(0, 0, _field.Width - 1, _field.Height);
        _home = new Point(floor.Width / 2, floor.Height / 2 - (flipped && floor.Height % 2 == 0 ? 1 : 0));
        Point at = _home;
        string steps = _song.Steps.Replace(" ", string.Empty);
        for (int beat = 0; beat < steps.Length; beat++)
        {
            if (steps[beat] == '.')
                continue;
            DanceMove move = steps[beat] switch
            {
                'f' => mirrored ? DanceMove.Left : DanceMove.Right,
                'b' => mirrored ? DanceMove.Right : DanceMove.Left,
                'u' => flipped ? DanceMove.Down : DanceMove.Up,
                'd' => flipped ? DanceMove.Up : DanceMove.Down,
                'o' => DanceMove.Twirl,
                'c' => DanceMove.Clap,
                _ => DanceMove.Heart
            };
            if (!floor.Contains(at + WayOf(move)))
                move = (DanceMove)(((int)move + 2) % 4);
            at += WayOf(move);
            double when = _song.First + beat * _song.Beat;
            if (_steps.Count > 0)
                _steps[^1].Lasts = when - _steps[^1].At;
            _steps.Add(new Step { At = when, Move = move, To = at, IsStrong = beat % _song.InBar == 0, Lasts = _song.Beat * 3 });
        }
    }

    /// <summary>The middle of the couple when they are in this place of the floor.</summary>
    private Vector2 Spot(Point cell) => new((_field.X + cell.X + 1) * 64f, (_field.Y + cell.Y) * 64f + 32f);

    private Vector2 Middle => new((_field.X + _field.Width / 2f) * 64f, (_field.Y + _field.Height / 2f) * 64f - 44f);

    // ------------------------------------------------------------------ the song
    private readonly Stopwatch _watch = new();
    private ICue? _sound;
    private bool _byEar, _hasBegun, _isHeld;
    private double _time, _heard;

    /// <summary>
    /// Where the song is, in milliseconds. The music does not wait for the game, so the clock that counts is the one of the
    /// machine; without a sound, the time of the game is as good.
    /// </summary>
    private double SongTime => !_hasBegun ? -1000 : _byEar ? _watch.Elapsed.TotalMilliseconds - LagMs : _time;

    private void Begin()
    {
        _hasBegun = true;
        if (Game1.soundBank?.Exists(_song.Cue) == true)
        {
            _sound = Game1.soundBank.GetCue(_song.Cue);
            _sound.Play();
            _byEar = _sound.IsPlaying;
        }
        _watch.Restart();
        Last.Value = (_song.Cue, ModEntry.CurrentTick);
    }

    internal override void Hold(bool waits)
    {
        if (waits == _isHeld)
            return;
        _isHeld = waits;
        if (waits)
        {
            _watch.Stop();
            if (_sound is { IsPlaying: true })
                _sound.Pause();
        }
        else if (_hasBegun)
        {
            _watch.Start();
            if (_sound is { IsPaused: true })
                _sound.Resume();
        }
    }

    /// <summary>The song of the place gives its turn to this one, and takes it back.</summary>
    private void Silence(bool on)
    {
        if (on == _isSilent)
            return;
        _isSilent = on;
        if (!on)
        {
            Game1.stopMusicTrack(MusicContext.MiniGame);
            return;
        }
        bool knew = Game1.player.songsHeard.Contains("none");
        Game1.changeMusicTrack("none", track_interruptable: false, MusicContext.MiniGame);
        if (!knew)
            Game1.player.songsHeard.Remove("none");
    }

    // ------------------------------------------------------------------ its life
    internal override void Set()
    {
        _at = _from = _to = _spot = Spot(_home);
        Camera.Look(Middle, atOnce: true);
        Silence(true);
        Puppet.Put(Who, _at + new Vector2(Arms / 2f, 0f), 3);
        PutMe(_at - new Vector2(Arms / 2f, 0f), 1);
        _breathes = Who.Breather;
        var room = new Rectangle(_field.X * 64 - 700, _field.Y * 64 - 520, _field.Width * 64 + 1400, _field.Height * 64 + 1040);
        foreach (NPC somebody in Place.characters)
        {
            if (!ReferenceEquals(somebody, Who) && somebody.IsVillager && !somebody.IsInvisible && !somebody.isSleeping.Value && !somebody.isMoving() && room.Contains(somebody.StandingPixel))
                _guests.Add(new Guest(somebody, somebody.drawOffset, (float)Dice.NextDouble() * 60f));
        }
        Game1.currentLightSources[LightId] = new LightSource(LightId, 4, _at, 2.4f, new Color(10, 44, 96));
        _held = Keys4();
        Pose();
    }

    internal override void Rest(double ms, bool over)
    {
        _life += ms;
        if (over)
        {
            _time += ms;
            if (_sound is not { IsPlaying: true, IsStopped: false } && _life - _endedAt > 4200)
                Silence(false);                             // the song is over, and the place can sing again
        }
        Shine(ms, over ? 0.62f : 1f);
        Pose();
    }

    internal override void Play(double ms)
    {
        _life += ms;
        if (!_hasBegun)
            Begin();
        _time += ms;
        double now = SongTime;
        if (now - _heard > 420)
            Skip(now);                                      // the window was away and the song was not
        _heard = now;
        Listen();
        while (_next < _steps.Count && now > _steps[_next].At + GoodMs)
            Take(_steps[_next], Grade.Missed);
        Talk(now);
        Shine(ms, 1f);
        Pose();
        Camera.Look(Vector2.Lerp(Middle, _at - new Vector2(0f, 60f), 0.42f), atOnce: false, 0.0024f);
    }

    /// <summary>What nobody could have danced is not held against anybody.</summary>
    private void Skip(double now)
    {
        while (_next < _steps.Count && _steps[_next].At < now - 60)
        {
            _steps[_next].Grade = Grade.Skipped;
            _to = _from = Spot(_steps[_next++].To);
        }
        Count();
    }

    internal override void End()
    {
        _ended = true;
        _endedAt = _life;
        Last.Value = (_song.Cue, ModEntry.CurrentTick);
        Say(ApplauseCue, 1200, _guests.Count > 0 ? 0.9f : 0.35f);
        if (Medal >= 2)
            LittleThings.Confetti(Place, _at - new Vector2(0f, 96f), 26);
        if (_isClose)
            LittleThings.Hearts(Place, _at - new Vector2(0f, 104f), 7);
        else
            LittleThings.Sparkles(Place, _at - new Vector2(0f, 70f), 9, new Color(255, 232, 150), 74f);
        foreach (Guest guest in _guests)
            LittleThings.Notes(Place, guest.Who.getStandingPosition() - new Vector2(0f, 118f), guest.Who.Name.Length, DanceInk.ToneOf((DanceMove)(guest.Who.Name.Length % 4)));
    }

    internal override void Clear()
    {
        if (_sound != null)
        {
            _sound.Stop(AudioStopOptions.Immediate);
            _sound = null;
        }
        _watch.Reset();
        Silence(false);
        Game1.currentLightSources.Remove(LightId);
        foreach (Guest guest in _guests)
            guest.Who.drawOffset = guest.Offset;
        _guests.Clear();
        if (Context.IsMainPlayer)
            Who.Breather = _breathes;
        Who.drawOffset = Vector2.Zero;
        Who.rotation = 0f;
    }

    // ------------------------------------------------------------------ the answers
    private int _next, _row, _held, _bestRow;
    private double _score, _ouchAt = -99999;

    /// <summary>Which of the four sides are pressed now, on the keys or on the stick.</summary>
    private static int Keys4()
    {
        KeyboardState keys = Game1.input.GetKeyboardState();
        GamePadState pad = Game1.input.GetGamePadState();
        Vector2 stick = pad.ThumbSticks.Left;
        bool flat = MathF.Abs(stick.X) > MathF.Abs(stick.Y);
        bool Down(InputButton[] ones, Keys arrow, Buttons cross) => Game1.isOneOfTheseKeysDown(keys, ones) || keys.IsKeyDown(arrow) || pad.IsButtonDown(cross);
        return (Down(Game1.options.moveUpButton, Keys.Up, Buttons.DPadUp) || !flat && stick.Y > 0.5f ? 1 : 0)
            | (Down(Game1.options.moveRightButton, Keys.Right, Buttons.DPadRight) || flat && stick.X > 0.5f ? 2 : 0)
            | (Down(Game1.options.moveDownButton, Keys.Down, Buttons.DPadDown) || !flat && stick.Y < -0.5f ? 4 : 0)
            | (Down(Game1.options.moveLeftButton, Keys.Left, Buttons.DPadLeft) || flat && stick.X < -0.5f ? 8 : 0);
    }

    private Point _mouse;
    private double _mouseAt = -99999;

    private void Listen()
    {
        Point mouse = Game1.getMousePosition(ui_scale: false);
        if (mouse != _mouse)
        {
            if (_mouse != Point.Zero)
                _mouseAt = _life;
            _mouse = mouse;
        }
        int keys = Keys4(), pressed = keys & ~_held;
        _held = keys;
        for (int side = 0; side < 4; side++)
        {
            if ((pressed >> side & 1) != 0)
                Answer((DanceMove)side);
        }
    }

    internal override void Press(Vector2 world, bool pointing)
    {
        MouseState mouse = Game1.input.GetMouseState();
        if (!pointing || mouse.LeftButton != ButtonState.Pressed && mouse.RightButton != ButtonState.Pressed)
        {
            Answer(null);
            return;
        }
        // with the mouse: the sign that is waiting, or the side of the couple where the pointer is
        if (_next < _steps.Count && _steps[_next] is { IsSeen: true } step && Vector2.Distance(world, _at + step.Seen) < 74f)
        {
            Answer(step.Move <= DanceMove.Left ? step.Move : null);
            return;
        }
        Vector2 way = world - (_at - new Vector2(0f, 48f));
        if (MathF.Abs(way.X) < 58f && MathF.Abs(way.Y) < 76f)
            Answer(null);
        else
            Answer(MathF.Abs(way.X) > MathF.Abs(way.Y) ? way.X > 0f ? DanceMove.Right : DanceMove.Left : way.Y > 0f ? DanceMove.Down : DanceMove.Up);
    }

    /// <summary>A side, or the button for everything that is not a step.</summary>
    private void Answer(DanceMove? move)
    {
        if (!_hasBegun || _next >= _steps.Count)
            return;
        Step step = _steps[_next];
        double off = SongTime - step.At;
        if (off < -GoodMs)
            return;                                         // too soon to be for this one: it does not count
        bool right = move == null ? step.Move > DanceMove.Left : step.Move == move;
        Take(step, !right ? Grade.Missed : Math.Abs(off) <= PerfectMs ? Grade.Perfect : Grade.Good);
    }

    private void Count()
    {
        int asked = 0;
        foreach (Step step in _steps)
        {
            if (step.Grade != Grade.Skipped)
                asked++;
        }
        Mine = asked == 0 ? 0 : (int)Math.Round(_score * 100 / asked);
    }

    /// <summary>A step is danced, well or badly: the couple goes there all the same.</summary>
    private void Take(Step step, Grade mark)
    {
        step.Grade = mark;
        step.Done = _life;
        _next++;
        bool well = mark >= Grade.Good;
        Go(step, well);
        Vector2 sign = _from + step.Seen;
        if (!well)
        {
            _row = 0;
            Say("dwop", 700, 0.55f);
            Who.shakeTimer = 180;
            if (_life - _ouchAt > 9000 && CanTalk())
            {
                _ouchAt = _life;
                Line("dance.ouch", 4, 1300);
            }
            return;
        }

        _score += mark == Grade.Perfect ? 1 : 0.66;
        Count();
        _row++;
        _bestRow = Math.Max(_bestRow, _row);
        if (step.Move == DanceMove.Clap)
            Say(ClapCue, 1200, 0.9f);
        else
            Say(Shoes(step.To), step.Move == DanceMove.Twirl ? 1500 : 1200, 0.8f);
        if (step.Move == DanceMove.Twirl)
            Say("shwip", 1250, 0.45f);
        if (mark == Grade.Perfect)
            LittleThings.Sparkles(Place, sign, 3, DanceInk.ToneOf(step.Move), 30f);
        if (_row % InRow == 0)
            Applaud();
    }

    /// <summary>A whole row of bulbs is lit: the room claps, and there is more light.</summary>
    private void Applaud()
    {
        _rowAt = _life;
        int light = Math.Min(Lights, _row / InRow);
        Say(ApplauseCue, 1100 + light * 60, _guests.Count > 0 ? 0.5f : 0.22f);
        if (light >= 2)
            LittleThings.Confetti(Place, _at - new Vector2(0f, 120f), 10 + light * 4);
        for (int i = 0; i < 2 + light; i++)
            LittleThings.Notes(Place, _at + new Vector2(Any(-150f, 150f), Any(-150f, -80f)), i, DanceInk.ToneOf((DanceMove)(i % 4)));
        foreach (Guest guest in _guests)
        {
            if (Chance(0.7f))
                LittleThings.Notes(Place, guest.Who.getStandingPosition() - new Vector2(0f, 118f), guest.Who.Name.Length, new Color(255, 226, 140));
        }
        if (CanTalk())
            Line("dance.wow", 5, 1500);
    }

    /// <summary>What the shoes sound like on this floor.</summary>
    private string Shoes(Point cell)
    {
        string? floor = Place.doesTileHaveProperty(_field.X + cell.X, _field.Y + cell.Y, "Type", "Back");
        return floor switch { "Wood" => "woodyStep", "Grass" => "grassyStep", "Dirt" => "sandyStep", "Stone" => "stoneStep", _ => Place.IsOutdoors ? "sandyStep" : "woodyStep" };
    }

    // ------------------------------------------------------------------ what the companion says
    /// <summary>A cloud over the heads would hide the signs that are going to be there.</summary>
    private bool CanTalk()
    {
        for (int i = _next; i < _steps.Count && _steps[i].At < SongTime + 1900; i++)
        {
            if (_steps[i].Move is DanceMove.Up or > DanceMove.Left)
                return false;
        }
        return true;
    }

    private void Talk(double now)
    {
        if (!_hasSpoken && now > 260)
        {
            _hasSpoken = true;
            string own = "game.dance.say." + Who.Name;
            if (I18n.Has(own))
                GameHost.Speak(Who, I18n.Get(own, new { playerName = Me.Name, npcName = Who.displayName ?? Who.Name }), 3000);
            else
                Line("dance.start", 3, 3000);
        }
        // the first steps are near, and their signs need the place
        if (_next == 0 && _steps[0].At - now is < 620 and > 580)
            Who.clearTextAboveHead();
    }

    // ------------------------------------------------------------------ the couple
    private Vector2 _at, _from, _to, _spot;
    private double _life, _goneAt = -99999, _goMs = 1, _endedAt, _rowAt = -99999;
    private DanceMove _figure = DanceMove.Right;
    private bool _isWell = true, _turns, _odd;

    /// <summary>At which side of the companion the farmer is.</summary>
    private int _side = -1;
    private int _frame = -1;
    private float _dim, _shine;

    /// <summary>From one to the other: as near as the song and the two of them want.</summary>
    private float Arms => _isClose ? 42f : 50f;

    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private void Go(Step step, bool well)
    {
        _from = _at;
        _to = Spot(step.To);
        _goneAt = _life;
        _figure = step.Move;
        _isWell = well;
        _odd = !_odd;
        // in three four they turn around each other with the first beat of every bar
        _turns = IsSlow && well && step.IsStrong && step.Move <= DanceMove.Left;
        _goMs = step.Move == DanceMove.Twirl ? Math.Min(step.Lasts * 0.82, 1250) : Math.Clamp(step.Lasts * 0.6, 210, _turns ? 760 : 430);
        if (_turns)
            _side = -_side;
        if (step.Move <= DanceMove.Left)
        {
            bool isSide = step.Move is DanceMove.Left or DanceMove.Right;
            _prints.Add(new Print(_to + new Vector2(Arms / 2f * _side - 6f, _odd ? -6f : 8f), isSide, true, _life));
            _prints.Add(new Print(_to + new Vector2(-Arms / 2f * _side + 6f, _odd ? 8f : -6f), isSide, false, _life));
        }
    }

    /// <summary>Where somebody has to look, from this side of the couple, to see the other.</summary>
    private static int Facing(float angle)
    {
        float x = -MathF.Cos(angle), y = -MathF.Sin(angle);
        return MathF.Abs(x) > 0.62f ? x > 0f ? 1 : 3 : y > 0f ? 2 : 0;
    }

    /// <summary>Puts each one in their place, with the picture that belongs to this moment.</summary>
    private void Pose()
    {
        float p = (float)Math.Clamp((_life - _goneAt) / _goMs, 0, 1), e = Ease(p), arms = Arms;
        bool going = p < 1f;
        _at = Vector2.Lerp(_from, _to, e);
        double beat = _hasBegun ? (SongTime - _song.First) / _song.Beat : _life / 620;
        float sway = MathF.Abs(MathF.Sin((float)beat * MathF.PI)) * 2f, hop = going && _figure <= DanceMove.Left ? MathF.Sin(p * MathF.PI) * (IsSlow ? 4f : 7f) : 0f;

        float mine = _side < 0 ? MathF.PI : 0f;
        if (_turns && going)
            mine = mine - MathF.PI + MathF.PI * e;
        int myFacing = Facing(mine), theirFacing = Facing(mine + MathF.PI);
        bool flip = myFacing == 3;
        int myFrame = myFacing switch
        {
            0 => going ? _odd ? 13 : 14 : 12,
            2 => going ? _odd ? 1 : 2 : 0,
            _ => _isClose ? going ? 52 : 101 : going ? _odd ? 34 : 52 : 35
        };
        int theirStep = going ? _odd ? 1 : 3 : 0;
        float lean = 0f, theirRise = hop, myRise = hop;
        var theirOff = Vector2.Zero;

        if (_ended || _figure == DanceMove.Heart)
        {
            // the last figure, and it is held
            double held = _life - _goneAt;
            float open = Ease((float)(held / 260));
            if (IsSlow && !_isLight && _isWell)
            {
                myFrame = 58;
                lean = 0.78f * open * -_side;
                theirOff = new Vector2(6f * -_side, 6f) * open;
                arms = MathHelper.Lerp(arms, 46f, open);
            }
            else
            {
                float jump = MathF.Abs(MathF.Sin((float)held * 0.0068f)) * 13f;
                arms = MathHelper.Lerp(arms, 62f, open);
                (myFacing, flip, myFrame) = (2, false, _isWell ? 57 : 94);
                theirFacing = 2;
                theirStep = (int)(held / 230) % 2 == 0 ? 1 : 3;
                myRise = jump * open;
                theirRise = (13f - jump) * open;
            }
        }
        else if (!_isWell && _life - _goneAt < 330)
        {
            (myFacing, flip, myFrame) = (2, false, 94);     // on their foot
            myRise = MathF.Sin(Math.Min(1f, (float)(_life - _goneAt) / 330f) * MathF.PI) * 12f;
        }
        else if (going && _figure == DanceMove.Twirl)
        {
            // the farmer lifts the arm and the companion goes around under it
            int quarter = (int)(p * (IsSlow ? 8f : 4f)), from = theirFacing;
            theirFacing = Turn(from, quarter, _side);
            theirStep = quarter % 2 == 0 ? 1 : 3;
            theirRise = MathF.Sin(p * MathF.PI) * 5f;
            theirOff = new Vector2(MathF.Sin(p * MathF.Tau) * 7f, -MathF.Sin(p * MathF.PI) * 4f);
            myFrame = 61;
        }
        else if (going && _figure == DanceMove.Clap)
        {
            arms += MathF.Sin(p * MathF.PI) * 16f;
            (myFacing, flip, myFrame) = (2, false, 57);
            theirFacing = 2;
            theirStep = 0;
            theirRise = myRise = MathF.Sin(p * MathF.PI) * 11f;
        }
        else if (!going)
        {
            myRise = theirRise = sway;
        }

        var way = new Vector2(MathF.Cos(mine) * arms / 2f, MathF.Sin(mine) * arms * 0.24f);
        Mine2(_at + way - new Vector2(0f, MathF.Round(myRise)), myFacing, myFrame, flip);
        Theirs2(_at - way + theirOff, theirFacing, theirStep, MathF.Round(theirRise), lean);
    }

    private static int Turn(int facing, int quarters, int side)
    {
        // 0 up, 1 right, 2 down, 3 left: the numbers of the game already go around
        return ((facing + (side < 0 ? quarters : -quarters)) % 4 + 4) % 4;
    }

    private void Mine2(Vector2 feet, int facing, int frame, bool flip)
    {
        Me.Position += feet - MyFeet;
        int now = frame * 8 + facing * 2 + (flip ? 1 : 0);
        if (now == _frame)
            return;
        _frame = now;
        Show(Me, facing, frame, flip: flip);
    }

    private void Theirs2(Vector2 feet, int facing, int step, float rise, float lean)
    {
        if (Context.IsMainPlayer)
        {
            // only the host moves a neighbor, and here nobody has to be waited for
            Puppet.Walk(Who, _to, 0f);
            Who.Position += feet - TheirFeet;
            Who.drawOffset = new Vector2(0f, -rise);
            Who.Breather = _breathes && lean == 0f;
        }
        else
        {
            Puppet.Walk(Who, feet, 4.6f, facing);
            Who.drawOffset = feet - TheirFeet - new Vector2(0f, rise);
        }
        if (Who.FacingDirection != facing)
            Who.faceDirection(facing);
        Who.rotation = lean;
        if (Who.Sprite is not { } sprite)
            return;
        bool flips = facing == 3 && sprite.textureUsesFlippedRightForLeft;
        sprite.CurrentFrame = (facing switch { 0 => 8, 1 => 4, 2 => 0, _ => flips ? 4 : 12 }) + step;
        Who.flip = flips;
    }

    // ------------------------------------------------------------------ the lights
    private void Shine(double ms, float dark)
    {
        float follow = 1f - MathF.Exp(-(float)ms * 0.005f), slow = 1f - MathF.Exp(-(float)ms * 0.0026f);
        _spot += (_at - _spot) * follow;
        _dim += (dark - _dim) * slow;
        _shine += (Math.Min(Lights, _row / InRow) / (float)Lights - _shine) * slow;
        if (Game1.currentLightSources.TryGetValue(LightId, out LightSource? light))
            light.position.Value = _spot - new Vector2(0f, 40f);
        for (int i = _prints.Count - 1; i >= 0; i--)
        {
            if (_life - _prints[i].Born > 1700)
                _prints.RemoveAt(i);
        }

        // the signs slide to their place around the couple
        int above = 0, below = 0, left = 0, right = 0;
        for (int i = _next; i < _steps.Count && _steps[i].At - SongTime < SeenMs; i++)
        {
            Step step = _steps[i];
            Vector2 goal = step.Move switch
            {
                DanceMove.Right => new Vector2(132f + right++ * 92f, -26f),
                DanceMove.Left => new Vector2(-132f - left++ * 92f, -26f),
                DanceMove.Down => new Vector2(0f, 84f + below++ * 76f),
                _ => new Vector2(0f, -184f - above++ * 82f)
            };
            step.Seen = step.IsSeen ? step.Seen + (goal - step.Seen) * (1f - MathF.Exp(-(float)ms * 0.016f)) : goal;
            step.IsSeen = true;
        }

        // the room moves its feet
        if (!_hasBegun)
            return;
        double beat = (SongTime - _song.First) / _song.Beat;
        foreach (Guest guest in _guests)
        {
            float bob = _ended ? 0f : MathF.Abs(MathF.Sin((float)(beat - guest.Late / _song.Beat) * MathF.PI)) * (IsSlow ? 2f : 4f);
            guest.Who.drawOffset = guest.Offset - new Vector2(0f, MathF.Round(bob));
        }
    }

    private double SeenMs => IsSlow ? 1900 : 1650;

    private Color Lamp(double now)
    {
        // the light changes its color with every four bars
        Color[] tones = IsSlow
            ? new[] { new Color(150, 170, 255), new Color(255, 190, 214), new Color(255, 222, 150) }
            : new[] { new Color(255, 206, 120), new Color(255, 150, 170), new Color(150, 214, 255), new Color(190, 240, 140) };
        double at = Math.Max(0, (_hasBegun ? SongTime : 0) / (_song.Beat * _song.InBar * 4));
        int i = (int)at;
        float mix = Ease((float)((at - i - 0.86) / 0.14));
        _ = now;
        return Color.Lerp(tones[i % tones.Length], tones[(i + 1) % tones.Length], mix);
    }

    internal override void DrawWorld(SpriteBatch b, double now)
    {
        double beat = _hasBegun ? (SongTime - _song.First) / _song.Beat : 0;
        float pulse = 1f - 0.16f * MathF.Abs(MathF.Sin((float)beat * MathF.PI)), light = _dim * (0.3f + 0.16f * _shine) * pulse;
        Color lamp = Lamp(now);
        DanceInk.Draw(b, DanceInk.Floor, Local(_spot + new Vector2(0f, 14f)), Duo.DuoInk.Glow(lamp, light), 3f + _shine * 0.6f, 0f, 0.0000021f);

        // where the next steps go
        int far = 0;
        for (int i = _next; i < _steps.Count && far < 3 && _steps[i].At - SongTime < SeenMs; i++)
        {
            Step step = _steps[i];
            if (step.Move > DanceMove.Left)
                continue;
            float near = 1f - (float)Math.Clamp((step.At - SongTime) / SeenMs, 0, 1);
            DanceInk.Light(b, Local(Spot(step.To) + new Vector2(0f, 10f)), 172f, 74f, DanceInk.ToneOf(step.Move), (0.16f + 0.3f * near) / (1f + far * 0.7f), 0.0000026f);
            far++;
        }
        foreach (Print print in _prints)
        {
            float age = (float)(_life - print.Born) / 1700f;
            DanceInk.Draw(b, print.IsSide ? DanceInk.PrintSide : DanceInk.PrintUp, Local(print.At + new Vector2(0f, 12f)), Duo.DuoInk.Glow(print.IsMine ? GameBoard.MyTone : GameBoard.TheirTone(Who), 0.62f * (1f - age)), 3f, 0f, 0.0000031f);
        }

        // with two rows of bulbs somebody turns on the mirror ball
        float ball = Ease((_shine - 0.45f) / 0.4f);
        if (ball <= 0f)
            return;
        Vector2 middle = Local(new Vector2(Middle.X, Middle.Y + 44f));
        float turn = (float)_life * 0.00042f;
        for (int i = 0; i < 26; i++)
        {
            float way = i * 2.39996f + turn * (i % 2 == 0 ? 1f : 0.72f), reach = 90f + i * 19f;
            var at = middle + new Vector2(MathF.Cos(way) * reach, MathF.Sin(way) * reach * 0.52f);
            DanceInk.Light(b, at, 46f, 26f, DanceInk.ToneOf((DanceMove)(i % 4)), 0.34f * ball * (0.7f + 0.3f * MathF.Sin((float)_life * 0.004f + i)), 0.0000036f);
        }
    }

    internal override void DrawAbove(SpriteBatch b, double now)
    {
        DanceInk.DrawDark(b, Local(_spot - new Vector2(0f, 58f)), _dim * 0.58f);
        if (_ended)
            return;

        // a sign that has been answered leaves with a jump, or falls
        for (int i = Math.Max(0, _next - 4); i < _next; i++)
        {
            Step step = _steps[i];
            float gone = (float)(_life - step.Done) / 300f;
            if (!step.IsSeen || gone >= 1f || step.Grade < Grade.Missed)
                continue;
            bool well = step.Grade >= Grade.Good;
            Vector2 at = Local(_at + step.Seen + new Vector2(0f, well ? -26f * Ease(gone) : 34f * gone * gone));
            Color tone = well ? DanceInk.ToneOf(step.Move) : new Color(150, 140, 168);
            if (step.Grade == Grade.Perfect)
                Duo.DuoInk.Soft(b, at, 190f * (0.6f + gone), 150f * (0.6f + gone), tone, 0.8f * (1f - gone));
            Tile(b, step.Move, at, tone, 1f - gone);
            if (well)
                Corners(b, step.Move, at, 6f + 46f * Ease(gone), Color.Lerp(Color.White, tone, gone) * (1f - gone));
        }

        int order = 0;
        for (int i = _next; i < _steps.Count && _steps[i].At - SongTime < SeenMs; i++, order++)
        {
            Step step = _steps[i];
            if (!step.IsSeen)
                continue;
            double left = step.At - SongTime;
            float born = (float)Math.Clamp((SeenMs - left) / 220, 0, 1), strength = born * (order == 0 ? 1f : order == 1 ? 0.62f : 0.36f);
            Vector2 at = Local(_at + step.Seen);
            Color tone = DanceInk.ToneOf(step.Move);
            bool now2 = Math.Abs(left) <= PerfectMs;
            if (order == 0)
                Duo.DuoInk.Soft(b, at, 190f, 150f, tone, now2 ? 0.55f : 0.24f);
            Tile(b, step.Move, at, now2 ? Color.Lerp(tone, Color.White, 0.6f) : tone, strength);
            if (left < 900)
                Corners(b, step.Move, at, (float)Math.Max(0, left) * 0.075f, (now2 ? Color.White : tone) * strength);
        }
    }

    /// <summary>A tile of light with what has to be done on it.</summary>
    private static void Tile(SpriteBatch b, DanceMove move, Vector2 at, Color tone, float strength)
    {
        DanceInk.Draw(b, DanceInk.TileOf(move), at + new Vector2(0f, 6f), new Color(34, 18, 52) * (0.42f * strength));
        DanceInk.Draw(b, DanceInk.TileOf(move), at, tone * strength);
        var off = move switch { DanceMove.Right => new Vector2(-6f, 0f), DanceMove.Left => new Vector2(6f, 0f), DanceMove.Up => new Vector2(0f, 4f), DanceMove.Down => new Vector2(0f, -4f), _ => Vector2.Zero };
        DanceInk.Draw(b, DanceInk.IconOf(move), at + off, Color.Lerp(Color.White, tone, 0.22f) * strength);
    }

    /// <summary>Four corners that close around the tile, and touch it with the beat.</summary>
    private static void Corners(SpriteBatch b, DanceMove move, Vector2 at, float apart, Color tone)
    {
        Rectangle tile = DanceInk.TileOf(move);
        int wide = tile.Width * 2 + 8 + (int)(apart / 4f) * 4, tall = tile.Height * 2 + 8 + (int)(apart / 4f) * 4;
        for (int i = 0; i < 4; i++)
        {
            int x = (int)MathF.Round(at.X) + (i % 2 == 0 ? -wide : wide - 4), y = (int)MathF.Round(at.Y) + (i < 2 ? -tall : tall - 4);
            b.Draw(Game1.staminaRect, new Rectangle(i % 2 == 0 ? x : x - 20, y, 24, 4), tone);
            b.Draw(Game1.staminaRect, new Rectangle(x, i < 2 ? y : y - 16, 4, 20), tone);
        }
    }

    // ------------------------------------------------------------------ the board is a score
    internal override Point BoardSize => new(352, 168);

    /// <summary>
    /// One long cloud with five lines: the steps come along them to the heart that beats at the beginning. Under it hang the
    /// bulbs, one for each step in a row.
    /// </summary>
    internal override bool DrawBoard(SpriteBatch b, SkyKind sky, CloudMood clouds, float open, double sinceMine, double now)
    {
        if (open <= 0f)
            return true;
        var middle = new Vector2(Game1.uiViewport.Width / 2f, 64f - (1f - GameBoard.Spring(open)) * 200f);
        CloudInk ink = CloudMoods.Ink(clouds);
        double beat = _hasBegun ? (SongTime - _song.First) / _song.Beat : 0;

        // the bulbs hang from the cloud, so they go behind it
        int lit = _row % InRow;
        bool party = _life - _rowAt < 900 && _row > 0 || _ended && Medal > 0;
        for (int i = 0; i < InRow; i++)
        {
            float x = middle.X + (i < 4 ? -190f + i * 38f : 76f + (i - 4) * 38f), drop = 52f + MathF.Abs(i - 3.5f) * 3f, swing = MathF.Sin((float)now * 0.0021f + i * 0.9f) * 2f;
            bool on = party ? (int)(now / 110) % 2 == i % 2 : i < lit;
            Color tone = DanceInk.ToneOf((DanceMove)((i + Math.Min(Lights, _row / InRow)) % 4));
            b.Draw(Game1.staminaRect, new Rectangle((int)x - 1, (int)middle.Y + 26, 2, (int)drop - 26), ink.Line);
            var bulb = new Vector2(x + swing, middle.Y + drop + 12f);
            if (on)
                Duo.DuoInk.Soft(b, bulb + new Vector2(0f, 4f), 62f, 62f, tone, 0.55f);
            DanceInk.Draw(b, on ? DanceInk.BulbOn : DanceInk.BulbOff, bulb, on ? Color.Lerp(tone, Color.White, 0.25f) : Color.White, 4f, swing * 0.05f);
        }

        // a small cloud for the points, and in front of it the long one
        GameBoard.Body(b, middle + new Vector2(0f, 74f), new Point(24, 9), clouds, (int)(now / 260));
        GameBoard.Body(b, middle, new Point(146, 18), clouds, (int)(now / 210));

        const int half = 226;
        int left = (int)middle.X - half, line = (int)MathF.Round(middle.Y) - 20;
        for (int i = 0; i < 5; i++)
            b.Draw(Game1.staminaRect, new Rectangle(left, line + i * 10, half * 2, 2), ink.Deep);
        DanceInk.Draw(b, DanceInk.Clef, new Vector2(left + 22, line + 21), ink.Line, 2f);

        const float pace = 0.158f;
        float heart = left + 66f;
        if (_hasBegun)
        {
            // the bars, one after the other
            double bar = _song.Beat * _song.InBar;
            for (double at = _song.First + Math.Ceiling((SongTime - _song.First) / bar) * bar - _song.Beat / 2; ; at += bar)
            {
                float x = heart + (float)(at - SongTime) * pace;
                if (x > left + half * 2 - 4)
                    break;
                if (x > heart + 6f)
                    b.Draw(Game1.staminaRect, new Rectangle((int)x, line, 2, 42), ink.Deep);
            }
        }
        float beats = _hasBegun ? MathF.Pow(1f - (float)(beat - Math.Floor(beat)), 3f) : 0.5f + 0.5f * MathF.Sin((float)now * 0.006f);
        DanceInk.Draw(b, DanceInk.Heart, new Vector2(heart, line + 21), Color.White, 3f + beats);

        for (int i = _steps.Count - 1; i >= 0; i--)
        {
            Step step = _steps[i];
            float x = heart + (float)(step.At - SongTime) * pace, y = line + 21 + step.Move switch { DanceMove.Up => -13f, DanceMove.Right => -5f, DanceMove.Left => 5f, DanceMove.Down => 13f, _ => 0f };
            float far = left + half * 2 - 14f, strength = Math.Clamp((far - x) / 40f, 0f, 1f);
            Color tone = Color.Lerp(DanceInk.ToneOf(step.Move), Color.White, 0.12f);
            if (step.Grade != Grade.Waiting)
            {
                float gone = (float)(_life - step.Done) / 340f;
                if (gone >= 1f || step.Grade == Grade.Skipped)
                    continue;
                bool well = step.Grade >= Grade.Good;
                y += well ? -34f * Ease(gone) : 30f * gone * gone;
                DanceInk.Draw(b, DanceInk.IconOf(step.Move), new Vector2(heart, y), (well ? tone : Color.Gray) * (1f - gone), 2f + (well ? gone : 0f), well ? 0f : gone);
                continue;
            }
            if (strength > 0f && x > heart - 40f)
                DanceInk.Draw(b, DanceInk.IconOf(step.Move), new Vector2(x, y), tone * strength, 2f);
        }

        float HopOf(double since) => since is >= 0 and < 420 ? MathF.Abs(MathF.Sin((float)since * 0.015f)) * 8f * (1f - (float)since / 420f) : 0f;
        CloudMedallion.DrawSmall(b, Me, sky, clouds, middle + new Vector2(-284f, 2f), 1f, 1f, now, HopOf(sinceMine), 1.25f);
        CloudMedallion.DrawSmall(b, Who, _row >= InRow ? CloudIcons.Happy : _row == 0 && _next > 0 && _steps[_next - 1].Grade == Grade.Missed ? CloudIcons.Sad : CloudIcons.Neutral, sky, clouds, middle + new Vector2(284f, 2f), 1f, 1f, now, HopOf(sinceMine), scale: 1.25f);
        float swell = sinceMine is >= 0 and < 200 ? 1f + 0.3f * MathF.Sin((float)sinceMine / 200f * MathF.PI) : 1f;
        GameBoard.Number(b, Mine, middle + new Vector2(0f, 78f), 4f * swell, GameBoard.MyTone);
        return true;
    }
}
