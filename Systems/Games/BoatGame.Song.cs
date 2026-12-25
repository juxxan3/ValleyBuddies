using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.GameData;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The end of the ride: the seven flowers make a ring around the boat and sing the song whose notes they were. While it
/// sounds, the constellation of the companion is drawn on the water around the two of them, and with the last bars the
/// flowers leave the water and go up to the sky.
/// </summary>
internal sealed partial class BoatGame
{
    /// <summary>When each flower sings its note, in milliseconds of the song.</summary>
    private static readonly double[] Notes = { 120, 920, 1320, 2520, 3320, 3720, 4920 };

    private const double ListenMs = 2700, StarsFrom = 5300, StarEvery = 730, LinesFrom = 13900, LinesFor = 3200, LiftFrom = 16900, LiftEvery = 560, LastChord = 21720, SongMs = 27400;

    /// <summary>What is heard now left the computer a moment ago.</summary>
    private const double LagMs = 38;

    private readonly Stopwatch _watch = new();
    private readonly double[] _bornAt = new double[SkyFigure.Full];

    private ICue? _sound;
    private bool _byEar, _isHeld, _rowsAgain;
    private double _time, _ahead;
    private int _note, _stars;
    private SkyFigure? _figure;
    private float _unit = 20f;

    /// <summary>Where the song is. It does not wait for the game, so the clock of the machine counts; without a sound, the one of the game.</summary>
    private double SongTime => _mood != Mood.Singing ? -1000 : (_byEar ? _watch.Elapsed.TotalMilliseconds - LagMs : _time) + _ahead;

    private static void Music(string cue)
    {
        bool knew = Game1.player.songsHeard.Contains(cue);
        Game1.changeMusicTrack(cue != "none" && Game1.soundBank?.Exists(cue) != true ? "none" : cue, track_interruptable: false, MusicContext.MiniGame);
        if (!knew)
            Game1.player.songsHeard.Remove(cue);
    }

    /// <summary>The seventh flower is lit: the oars rest, and it is quiet for a moment.</summary>
    private void Call()
    {
        _mood = Mood.Calling;
        _calledAt = _life;
        _goal = null;
        _stroke = -1;
        Music("none");
        _toSay.Clear();
        _quietUntil = Math.Min(_quietUntil, _life + 250);
        Speak("song", 3, 2300);

        _figure = SkyFigure.Of(Who.Name);
        // as large as the screen lets it be, and all of it on the water if there is water enough
        float most = Math.Clamp(MathF.Min(Game1.viewport.Width / 44f, Game1.viewport.Height / 31f), 14f, 32f);
        for (_unit = MathF.Floor(most / 4f) * 4f; _unit > 12f; _unit -= 4f)
        {
            int wet = 0;
            foreach (Vector2 star in _figure.Stars)
                wet += _chart.IsSea(StarAt(star)) ? 1 : 0;
            if (wet >= _figure.Stars.Length - 2)
                break;
        }
    }

    /// <summary>A point of the paper of the constellations, on the water around the boat.</summary>
    private Vector2 StarAt(Vector2 star) => _at + (star - new Vector2(SkyFigure.Wide, SkyFigure.Tall) / 2f) * _unit;

    private void Begin()
    {
        _mood = Mood.Singing;
        if (Game1.soundBank?.Exists(SongCue) == true)
        {
            _sound = Game1.soundBank.GetCue(SongCue);
            _sound.Play();
            _byEar = _sound.IsPlaying;
        }
        _watch.Restart();
    }

    private void Sing(double ms)
    {
        if (_mood == Mood.Calling)
        {
            if (_life - _calledAt > ListenMs)
                Begin();
            return;
        }
        if (_mood != Mood.Singing)
            return;
        _time += ms;
        double now = SongTime;
        while (_note < Notes.Length && now >= Notes[_note])
            Flare(_note++);
        while (_figure != null && _stars < _figure.Stars.Length && now >= StarsFrom + _stars * StarEvery)
        {
            _bornAt[_stars] = _life;
            Vector2 at = StarAt(_figure.Stars[_stars++]);
            if (_chart.IsSea(at))
                LittleThings.Let(Place, LittleThings.Make(Little.Ring, at, Color.Lerp(_figure.Glow, Color.White, 0.5f) * 0.9f, 0.9f, depth: 0.0001f));
        }
        foreach (Flower flower in _flowers)
        {
            double up = now - LiftFrom - flower.Order * LiftEvery;
            if (up <= 0)
                continue;
            if (flower.Lift <= 0f)
                LittleThings.Let(Place, LittleThings.Make(Little.Ring, flower.At + new Vector2(0f, 8f), Color.White, 1.1f, depth: 0.0001f));
            // slowly at first, as whatever leaves the water does
            flower.Lift += (float)(ms * Math.Min(0.062, 0.012 + up * 0.000014));
        }
        if (!_isOver && now >= LastChord)
        {
            _isOver = true;
            _overAt = _life;
            foreach (Flower flower in _flowers)
                flower.FlareAt = _life;
        }
        if (!_rowsAgain && now > SongMs && _isOver)
        {
            // it is over, but they are still on the water
            _rowsAgain = true;
            Music(RowingCue);
        }
    }

    private void Flare(int order)
    {
        foreach (Flower flower in _flowers)
        {
            if (flower.Order != order)
                continue;
            flower.FlareAt = _life;
            LittleThings.Let(Place, LittleThings.Make(Little.Ring, flower.At + new Vector2(0f, 8f), Color.Lerp(BoatInk.Tones[order], Color.White, 0.4f), 1.3f, depth: 0.0001f));
            LittleThings.Notes(Place, flower.At - new Vector2(0f, 60f), order, BoatInk.Tones[order]);
        }
    }

    /// <summary>To the last chord at once, with everything as it would be then.</summary>
    private void Hurry()
    {
        if (_mood == Mood.Calling)
            _mood = Mood.Singing;
        _sound?.Stop(AudioStopOptions.AsAuthored);
        _sound = null;
        _byEar = false;
        _time = LastChord;
        _ahead = 0;
        _note = Notes.Length;
        while (_figure != null && _stars < _figure.Stars.Length)
            _bornAt[_stars++] = _life;
        foreach (Flower flower in _flowers)
            flower.Lift = Math.Max(flower.Lift, 40f + (Flowers - flower.Order) * 16f);
        for (int i = 0; i < 3; i++)
            SkyTune.Sing(i == 0 ? 0 : i == 1 ? 5 : 9, 0.6f);
    }

    internal override void Hold(bool waits)
    {
        if (waits == _isHeld)
            return;
        _isHeld = waits;
        if (_mood != Mood.Singing)
            return;
        if (waits)
        {
            _watch.Stop();
            if (_sound is { IsPlaying: true })
                _sound.Pause();
        }
        else
        {
            _watch.Start();
            if (_sound is { IsPaused: true })
                _sound.Resume();
        }
    }

    /// <summary>The place has its own music again.</summary>
    private void Quiet()
    {
        _sound?.Stop(AudioStopOptions.Immediate);
        _sound = null;
        _watch.Reset();
        if (_isAboard)
            Game1.stopMusicTrack(MusicContext.MiniGame);
    }

    // ------------------------------------------------------------------ the constellation on the water
    private float LineOf(int line)
    {
        if (_figure == null)
            return 0f;
        double each = LinesFor / _figure.Lines.Length;
        return (float)Math.Clamp((SongTime - LinesFrom - line * each) / each, 0, 1);
    }

    /// <summary>What the stars are made of: at night, light; by day, what the season leaves on the water.</summary>
    private void DrawStarOnWater(SpriteBatch b, int star, float depth, bool above)
    {
        if (_figure == null || star >= _stars)
            return;
        float grown = GameBoard.Spring((float)(_life - _bornAt[star]) / 420f), beat = 0.86f + 0.14f * MathF.Sin((float)_life * 0.003f + star * 1.7f), chord = Chord;
        Vector2 world = StarAt(_figure.Stars[star]) + new Vector2(MathF.Sin((float)_life * 0.0011f + star) * 3f, MathF.Cos((float)_life * 0.0013f + star * 2f) * 2f), at = Local(world);
        Color glow = _figure.Glow;
        if (above)
        {
            // over the dark of the night, but never over the two of them
            if (!IsOnBoat(world))
                BoatInk.Halo(b, at, 86f * grown, 62f * grown, glow, (_isDark ? 0.5f : 0.2f) * beat + 0.4f * chord);
            return;
        }
        BoatInk.Light(b, at, 104f * grown, 70f * grown, glow, (_isDark ? 0.75f : 0.45f) * beat + 0.3f * chord, depth);
        // nothing floats on a pier or on the shore: there it is a star also by day
        if (_isDark || !_chart.IsSea(world))
        {
            (Texture2D sheet, Rectangle source) = SkyInk.Piece(SkyInk.SizeOf(star), cold: false, (float)_life, star);
            b.Draw(sheet, at, source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 3f * grown, SpriteEffects.None, depth + 0.0000002f);
            return;
        }
        float turn = MathF.Sin((float)_life * 0.0009f + star * 2.1f) * 0.18f;
        switch (Place.GetSeason())
        {
            case Season.Fall:
                b.Draw(Game1.mouseCursors, at, new Rectangle(352, 1216, 16, 16), Color.Lerp(Color.White, glow, 0.25f), turn, new Vector2(8f), 4f * grown, SpriteEffects.None, depth + 0.0000002f);
                break;
            case Season.Winter:
                CloudBits.Draw(b, CloudBit.Flake, at, Color.Lerp(Color.White, glow, 0.2f), 5f * grown, turn, depth + 0.0000002f);
                break;
            default:
                BoatInk.Piece(b, BoatInk.IconOpen, at, Color.Lerp(glow, Color.White, 0.45f), 4f * grown, 0f, depth + 0.0000002f);
                break;
        }
    }

    private void DrawLinesOnWater(SpriteBatch b, float depth)
    {
        if (_figure == null || SongTime < LinesFrom)
            return;
        Color tone = Color.Lerp(_figure.Glow, Color.White, 0.4f);
        float strength = (_isDark ? 0.6f : 0.9f) + 0.3f * Chord;
        for (int i = 0; i < _figure.Lines.Length; i++)
        {
            float shown = LineOf(i);
            if (shown <= 0f)
                break;
            Vector2 from = StarAt(_figure.Stars[_figure.Lines[i].From]), to = StarAt(_figure.Stars[_figure.Lines[i].To]);
            int dots = Math.Max(2, (int)(Vector2.Distance(from, to) / 13f));
            for (int k = 2; k < dots - 1 && k <= dots * shown; k++)
            {
                Vector2 at = Vector2.Lerp(from, to, k / (float)dots);
                at.Y += MathF.Sin((float)_life * 0.0024f + at.X * 0.03f) * 3f;
                Vector2 local = Local(at);
                b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(local.X / 2f) * 2 - 2, (int)MathF.Round(local.Y / 2f) * 2 - 2, 8, 4), null, tone * (strength * (0.75f + 0.25f * MathF.Sin((float)_life * 0.005f + k))), 0f, Vector2.Zero, SpriteEffects.None, depth);
            }
        }
    }

    /// <summary>With the last chord everything shines a little more, and then less and less.</summary>
    private float Chord => _isOver ? MathF.Exp(-(float)(_life - _overAt) / 2600f) : 0f;

    private bool IsOnBoat(Vector2 world)
    {
        Vector2 off = world - _at;
        return _side is 1 or 3 ? off.X is > -170f and < 176f && off.Y is > -140f and < 48f : off.X is > -92f and < 92f && off.Y is > -196f and < 124f;
    }
}
