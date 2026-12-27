using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Audio;
using StardewValley;
using StardewValley.GameData;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// The music of the races, one for each moment: whoever chooses a road, the race, whose first six beats are the count, its last lap
/// and the end. None of them is cut: one leaves while the next one comes in.
/// </summary>
internal sealed class RaceTune
{
    private const string Mine = "juxxan.valleybuddies_race_";
    internal const string WaitCue = Mine + "wait", SongCue = Mine + "song", LastCue = Mine + "last", HomeCue = Mine + "home";

    /// <summary>What is whistled while one drives through the valley without any hurry, and how it ends.</summary>
    internal const string RoadCue = "juxxan.valleybuddies_road_song", RoadHomeCue = "juxxan.valleybuddies_road_home";

    /// <summary>How long two beats of the song last, in milliseconds: each number of the count takes that.</summary>
    internal const double TwoBeats = 60000.0 / 132 * 2;

    private sealed class Voice
    {
        public ICue Sound = null!;
        public float Volume = 1f, Aim = 1f, Pace = 4f;
    }

    private readonly List<Voice> _voices = new();
    private string? _now;
    private bool _hushed;

    /// <param name="cue">Nothing, to be silent.</param>
    /// <param name="pace">How fast the one that was heard leaves: how much of its volume in each second.</param>
    public void Play(string? cue, float pace = 6f)
    {
        if (string.Equals(cue, _now, StringComparison.Ordinal))
            return;
        _now = cue;
        foreach (Voice voice in _voices)
            (voice.Aim, voice.Pace) = (0f, pace);
        if (cue == null || !TogetherOptions.Current.FlightMusic || Game1.soundBank?.Exists(cue) != true)
            return;
        if (!_hushed)
        {
            // what was heard in that place waits until the race is over
            _hushed = true;
            Game1.changeMusicTrack("none", track_interruptable: false, MusicContext.MiniGame);
        }
        ICue sound = Game1.soundBank.GetCue(cue);
        sound.Volume = 1f;
        sound.Play();
        _voices.Add(new Voice { Sound = sound });
    }

    /// <param name="level">How much of it is heard: less when a question waits.</param>
    public void Step(float dt, float level)
    {
        for (int k = _voices.Count - 1; k >= 0; k--)
        {
            Voice voice = _voices[k];
            float aim = voice.Aim * level;
            voice.Volume += Math.Clamp(aim - voice.Volume, -voice.Pace * dt, 4f * dt);
            if (voice.Volume <= 0.004f && voice.Aim <= 0f || voice.Sound.IsStopped)
            {
                voice.Sound.Stop(AudioStopOptions.Immediate);
                _voices.RemoveAt(k);
                continue;
            }
            voice.Sound.Volume = MathF.Max(0f, voice.Volume);
        }
    }

    /// <summary>The song leaves, and its last bars go on by themselves even when nobody takes care of this any more.</summary>
    public void Goodbye(string cue)
    {
        bool isHeard = _voices.Count > 0;
        Play(null, 3f);
        if (isHeard && TogetherOptions.Current.FlightMusic && Game1.soundBank?.Exists(cue) == true)
            Game1.playSound(cue);
    }

    public void Stop()
    {
        foreach (Voice voice in _voices)
            voice.Sound.Stop(AudioStopOptions.Immediate);
        _voices.Clear();
        _now = null;
        if (!_hushed)
            return;
        _hushed = false;
        Game1.stopMusicTrack(MusicContext.MiniGame);
    }
}
