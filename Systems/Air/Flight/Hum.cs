using System;
using Microsoft.Xna.Framework.Audio;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Games;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What is heard in the air: the voice of each plane, that rises with its speed, the wind, and the song of the flights.</summary>
internal sealed class Hum
{
    private const string Mine = "juxxan.valleybuddies_air_";
    internal const string SongCue = Mine + "song", HomeCue = Mine + "home", LiftCue = Mine + "lift", TouchCue = Mine + "touch", CrankCue = Mine + "crank", GustCue = Mine + "gust";

    /// <summary>The voices that the planes can have, the wind that all of them share, and a kart with its wheels when they slide.</summary>
    internal static readonly string[] Loops = { "propeller", "buzz", "wind", "whale", "star", "breeze", "kart", "skid" };

    /// <summary>What sounds only once.</summary>
    internal static readonly string[] Onces = { "lift", "touch", "crank", "gust", "pop", "spin" };

    internal static string CueOf(string voice) => Mine + voice;

    /// <summary>A sound that never ends, and how loud and how high it is now.</summary>
    private sealed class Loop
    {
        private readonly string _cue;
        private ICue? _sound;
        private float _volume, _pitch;

        public Loop(string cue) => _cue = cue;

        public void Step(float dt, float volume, float pitch)
        {
            _volume += Math.Clamp(volume - _volume, -dt * 1.6f, dt * 1.1f);
            _pitch += (pitch - _pitch) * Flyer.Ease(dt, 4f);
            if (_volume <= 0.004f)
            {
                Stop();
                return;
            }
            if (_sound == null)
            {
                if (Game1.soundBank?.Exists(_cue) != true)
                    return;
                _sound = Game1.soundBank.GetCue(_cue);
                _sound.Volume = 0f;
                _sound.Play();
            }
            _sound.Volume = _volume;
            _sound.Pitch = Math.Clamp(_pitch, -0.9f, 0.9f);
        }

        public void Stop()
        {
            _sound?.Stop(AudioStopOptions.Immediate);
            _sound = null;
        }
    }

    private readonly Loop _engine, _wind = new(CueOf("breeze")), _skid = new(CueOf("skid"));
    private readonly string _voice;
    private bool _sings, _hasSaidGoodbye;

    public Hum(string voice)
    {
        _voice = voice;
        _engine = new Loop(CueOf(voice));
    }

    /// <summary>Whether it has something to crank up: the ones that are alive or made of cloth only have to be woken.</summary>
    public bool IsCranked => _voice is "propeller" or "buzz";

    /// <param name="pace">How fast it goes; 1 is its usual pace.</param>
    /// <param name="level">How much of it is heard, from 0 to 1.</param>
    public void Step(float dt, float pace, float climb, float level)
    {
        float loud = TogetherOptions.Current.FlightEngineVolume / 100f * level;
        _engine.Step(dt, loud * 0.62f, (pace - 1f) * 0.62f + climb * 0.16f);
        _wind.Step(dt, loud * Math.Clamp((pace - 0.55f) * 0.62f, 0f, 0.7f), (pace - 1f) * 0.45f);
    }

    /// <summary>The wheels of a kart on the ground.</summary>
    /// <param name="much">How much it slides, from 0 to 1.</param>
    /// <param name="ripe">How long it has done so, from 0 to 1: it sounds higher when the push is ready.</param>
    public void Slide(float dt, float much, float ripe) => _skid.Step(dt, TogetherOptions.Current.FlightEngineVolume / 100f * much * 0.5f, ripe * 0.35f - 0.1f);

    /// <summary>The song of the flights, from its beginning.</summary>
    public void Sing()
    {
        if (_sings || !TogetherOptions.Current.FlightMusic || Game1.soundBank?.Exists(SongCue) != true)
            return;
        _sings = true;
        Game1.changeMusicTrack(SongCue, track_interruptable: false, MusicContext.MiniGame);
        Game1.player.songsHeard.Remove(SongCue);        // it belongs to the sky, not to the jukebox
    }

    /// <summary>A race brings its own music: the song waits, and it is sung again from its beginning.</summary>
    public void Hush() => _sings = false;

    /// <summary>The song is not cut when somebody lands: it closes with its last two bars.</summary>
    public void SingGoodbye()
    {
        if (!_sings || _hasSaidGoodbye)
            return;
        _hasSaidGoodbye = true;
        Game1.changeMusicTrack("none", track_interruptable: false, MusicContext.MiniGame);
        if (Game1.soundBank?.Exists(HomeCue) == true)
            Game1.playSound(HomeCue);
    }

    public void Stop()
    {
        _engine.Stop();
        _wind.Stop();
        _skid.Stop();
        if (!_sings)
            return;
        _sings = false;
        Game1.stopMusicTrack(MusicContext.MiniGame);
    }

    /// <summary>A sound that is heard once, as loud as the planes.</summary>
    public static void Once(string cue, float volume = 1f, int pitch = 1200, string? without = null)
    {
        float loud = TogetherOptions.Current.FlightEngineVolume / 100f * volume;
        if (loud <= 0f)
            return;
        if (Game1.soundBank?.Exists(cue) == true)
            SeasonGame.Say(cue, pitch, loud);
        else if (without != null)
            SeasonGame.Say(without, pitch, loud * 0.8f);
    }
}
