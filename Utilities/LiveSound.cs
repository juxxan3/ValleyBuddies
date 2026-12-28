using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>
/// A sound with a volume and a pitch of its own, that can change while it is heard. In the computer every sound of the game has
/// both. The game of the phone left them out, and there a sound always plays as loud as it was recorded; so there the recording
/// behind the sound is played from here, under the volume that the player has chosen in the options of the game.
/// </summary>
internal sealed class LiveSound
{
    /// <summary>The pitch of a sound as it was recorded, in the numbers of the game: from 0 to 2400, an octave each way.</summary>
    private const int AsRecorded = 1200;

    /// <summary>How near the thing that sounds is, in the numbers of the game: from 0 to 100, right beside you.</summary>
    private const int Near = 100;

    /// <summary>Whether the sounds of this game have a volume and a pitch.</summary>
    private static bool _hasKnobs = typeof(ICue).GetProperty(nameof(ICue.Volume)) != null;

    private readonly ICue? _cue;
    private readonly Recording? _recording;
    private SoundEffectInstance? _own;

    private LiveSound(ICue cue) => _cue = cue;

    private LiveSound(Recording recording, SoundEffectInstance own) => (_recording, _own) = (recording, own);

    // ------------------------------------------------------------------ playing
    /// <summary>A sound that is heard once; false if this game does not have it. Never one that goes on by itself: nobody would stop it.</summary>
    /// <param name="volume">Nothing, to leave it as the game wants; the same for the other two.</param>
    /// <param name="pitch">In the numbers of the game. Some of its sounds do not listen to it.</param>
    /// <param name="tone">From -1 to 1, an octave each way. All of them listen to this one.</param>
    internal static bool Once(string cue, float? volume = null, int? pitch = null, float? tone = null)
    {
        if (Game1.soundBank?.Exists(cue) != true)
            return false;
        bool isAsRecorded = volume is null or >= 0.98f && pitch is null or AsRecorded && tone is null or 0f;
        if (!_hasKnobs && !isAsRecorded && Recording.Of(cue)?.PlayOnce(volume, pitch, tone) == true)
            return true;
        bool isHeard = pitch is { } number ? Game1.playSound(cue, number, out ICue sound) : Game1.playSound(cue, out sound);
        if (!isHeard || !_hasKnobs)
            return true;
        if (tone is { } high)
            sound.Pitch = high;
        if (volume is { } loud)
            sound.Volume = loud;
        return true;
    }

    /// <summary>A sound that goes on until it is told to stop; nothing if this game does not have it.</summary>
    internal static LiveSound? Start(string cue, float volume = 1f)
    {
        if (Game1.soundBank?.Exists(cue) != true)
            return null;
        if (!_hasKnobs && Recording.Of(cue) is { } recording && recording.Open() is { } own)
        {
            var ours = new LiveSound(recording, own) { Volume = volume, Pitch = 0f };
            ours.Turn(static (sound, _) => sound.Play(), 0f);
            return ours;
        }
        var theirs = new LiveSound(Game1.soundBank.GetCue(cue)) { Volume = volume };
        theirs.Tell("Pitch", AsRecorded);
        theirs.Tell("Volume", Near);
        theirs._cue!.Play();
        theirs.Volume = volume; // it starts as loud as it was recorded, whatever it was told before
        return theirs;
    }

    /// <summary>Some sounds of the game ask how near the thing that sounds is, and stay silent until somebody tells them.</summary>
    private void Tell(string what, int number)
    {
        try
        {
            _cue!.SetVariable(what, number);
        }
        catch (Exception ex)
        {
            Complain(ex);
        }
    }

    /// <summary>How loud it is, from 0 to 1.</summary>
    internal float Volume
    {
        set
        {
            if (_recording != null)
                Turn(Knobs.Volume, _recording.LevelOf(value));
            else if (_hasKnobs)
                _cue!.Volume = value;
        }
    }

    /// <summary>How high it is, from -1 to 1.</summary>
    internal float Pitch
    {
        set
        {
            if (_recording != null)
                Turn(Knobs.Pitch, _recording.ToneOf(value));
            else if (_hasKnobs)
                _cue!.Pitch = value;
        }
    }

    internal bool IsStopped => _cue?.IsStopped ?? (_own == null || Piece.Of(_own, "State") is SoundState.Stopped);

    internal void Stop()
    {
        _cue?.Stop(AudioStopOptions.Immediate);
        SoundEffectInstance? own = _own;
        _own = null;
        if (own == null)
            return;
        try
        {
            own.Stop();
            own.Dispose();
        }
        catch (Exception ex)
        {
            Complain(ex);
        }
    }

    private void Turn(Action<SoundEffectInstance, float>? knob, float value)
    {
        if (_own == null || knob == null)
            return;
        try
        {
            knob(_own, value);
        }
        catch (Exception ex)
        {
            // the game let go of the recording, or no more sounds fit: from here on it is only silence
            Complain(ex);
            Stop();
        }
    }

    private static void Complain(Exception ex) => ModEntry.ModMonitor?.LogOnce($"[Sound] A sound could not be played: {ex.GetBaseException().Message}", LogLevel.Trace);

    // ------------------------------------------------------------------ what is behind a sound
    /// <summary>One of the recordings of a sound, and how loud and how high the game plays it.</summary>
    private sealed class Recording
    {
        private static readonly Random Dice = new();

        private readonly SoundEffect _effect;
        private float _volume, _pitch;
        private int _category;
        private bool _loops;

        /// <summary>What the game adds by chance to each one that is heard, so that two of them are never alike.</summary>
        private float _loud = 1f, _high;

        /// <summary>Whether it listens to the pitch that the game asks for.</summary>
        private bool _listens;

        private Recording(SoundEffect effect) => _effect = effect;

        /// <summary>Nothing when the sound is made of several recordings at once: those are left to the game.</summary>
        internal static Recording? Of(string cue)
        {
            try
            {
                object? bank = Piece.Of(Game1.soundBank, "soundBank");
                if (Piece.Of(Piece.Ask(bank, "GetCueDefinition", cue), "sounds") is not IList { Count: > 0 } sounds || sounds[Dice.Next(sounds.Count)] is not { } sound)
                    return null;
                Recording? found = Piece.Of(sound, "soundClips") is IEnumerable clips ? FromClips(clips) : Simple(bank, sound);
                if (found == null)
                    return null;
                found._volume = Number(Piece.Of(sound, "volume"), 1f);
                found._pitch = Number(Piece.Of(sound, "pitch"), 0f);
                found._category = (int)Number(Piece.Of(sound, "categoryID"), -1f);
                found.Listen(Piece.Of(sound, "rpcCurves") as int[]);
                return found;
            }
            catch (Exception ex)
            {
                Complain(ex);
                return null;
            }
        }

        private static Recording? Simple(object? bank, object sound)
        {
            if (Piece.Of(sound, "waveBankIndex") is not int wave || Piece.Of(sound, "trackIndex") is not int track)
                return null;
            object? effect = Piece.Ask(bank, "GetSoundEffect", wave, track) ?? (Piece.Of(bank, "_waveBanks") is Array waves ? Piece.Ask(waves.GetValue(wave), "GetSoundEffect", track) : null);
            return effect is SoundEffect simple ? new Recording(simple) { _listens = true } : null;
        }

        private static Recording? FromClips(IEnumerable clips)
        {
            Recording? found = null;
            foreach (object? clip in clips)
            {
                if (Piece.Of(clip, "clipEvents") is not IEnumerable moments)
                    continue;
                foreach (object? moment in moments)
                {
                    if (Piece.Ask(moment, "GetVariants") is not IList { Count: > 0 } variants)
                        continue;
                    if (found != null || Piece.Ask(variants[Dice.Next(variants.Count)], "GetSoundEffect") is not SoundEffect effect)
                        return null;
                    found = new Recording(effect)
                    {
                        _loops = Piece.Of(moment, "_loopCount") is uint and >= 255,
                        _loud = Piece.Of(moment, "randomVolumeRange") is Vector2 loud ? By(loud) : Number(Piece.Of(clip, "DefaultVolume"), 1f),
                        _high = Piece.Of(moment, "randomPitchRange") is Vector2 high ? By(high) : 0f,
                    };
                }
            }
            return found;
        }

        /// <summary>The numbers of the game that change a sound: the pitch that is asked for, and how near the thing that sounds is.</summary>
        private void Listen(int[]? curves)
        {
            if (curves == null || Piece.Of(Engine, "RpcCurves") is not Array all)
                return;
            foreach (int one in curves)
            {
                object? curve = all.GetValue(one);
                string? what = Piece.Of(curve, "Parameter")?.ToString();
                if (what == "Pitch")
                    _listens = true;
                else if (what == "Volume")
                    _volume *= MathF.Pow(10f, Number(Piece.Ask(curve, "Evaluate", (float)Near), 0f) / 2000f);
            }
        }

        private static object? Engine => Piece.Of(Game1.audioEngine, "Engine") ?? Piece.Of(Game1.audioEngine, "audioEngine");

        private static float By(Vector2 range) => range.X + (float)Dice.NextDouble() * range.Y;

        private static float Number(object? found, float otherwise) => found switch { float one => one, uint one => one, int one => one, _ => otherwise };

        /// <summary>How loud it has to play now, after the volume that the player has chosen for the music or for the sounds.</summary>
        internal float LevelOf(float volume)
        {
            object? chosen = Piece.Of(Engine, "_categories") is Array groups && _category >= 0 && _category < groups.Length ? Piece.Of(groups.GetValue(_category), "_volume") : null;
            float level = chosen switch { float one => one, float[] { Length: > 0 } some => some[0], _ => 1f };
            return Math.Clamp(volume * _volume * level, 0f, 1f);
        }

        internal float ToneOf(float pitch) => Math.Clamp(pitch + _pitch, -1f, 1f);

        internal bool PlayOnce(float? volume, int? pitch, float? tone)
        {
            float asked = _listens && pitch is { } number ? (number - AsRecorded) / (float)AsRecorded : 0f;
            float level = LevelOf(volume ?? _loud);
            try
            {
                return level <= 0f || Piece.Ask(_effect, "Play", level, ToneOf(tone ?? asked + _high), 0f) != null;
            }
            catch (Exception ex)
            {
                Complain(ex);
                return false;
            }
        }

        /// <summary>One that belongs to us until it is stopped; nothing if its volume cannot be changed either.</summary>
        internal SoundEffectInstance? Open()
        {
            if (Knobs.Volume == null)
                return null;
            try
            {
                // a song that is read while it sounds makes a new one each time; of the others, the game would give one that is borrowed
                bool isRead = _effect.GetType().GetMethod("GetPooledInstance", Piece.Any) is { } maker && maker.DeclaringType != typeof(SoundEffect);
                var own = (isRead ? Piece.Ask(_effect, "GetPooledInstance", false) : Piece.Ask(_effect, "CreateInstance")) as SoundEffectInstance;
                if (own != null && _loops)
                    Knobs.Loop(own);
                return own;
            }
            catch (Exception ex)
            {
                Complain(ex);
                return null;
            }
        }
    }

    /// <summary>What can be changed in a recording that is playing. SMAPI does not load a mod that names a piece that is missing, so they are looked for.</summary>
    private static class Knobs
    {
        internal static readonly Action<SoundEffectInstance, float>? Volume = Of("Volume"), Pitch = Of("Pitch");

        private static readonly PropertyInfo? Laps = typeof(SoundEffectInstance).GetProperty("LoopCount", Piece.Any), Loops = typeof(SoundEffectInstance).GetProperty("IsLooped", Piece.Any);

        private static Action<SoundEffectInstance, float>? Of(string name) =>
            typeof(SoundEffectInstance).GetProperty(name)?.GetSetMethod() is { } set ? Delegate.CreateDelegate(typeof(Action<SoundEffectInstance, float>), set, throwOnBindFailure: false) as Action<SoundEffectInstance, float> : null;

        internal static void Loop(SoundEffectInstance own)
        {
            if (Laps?.PropertyType == typeof(uint) && Laps.CanWrite)
                Laps.SetValue(own, 255u);
            else
                Loops?.SetValue(own, true);
        }
    }

    /// <summary>Reads by its name something that the game keeps inside.</summary>
    private static class Piece
    {
        internal const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Dictionary<(Type, string), MemberInfo?> Known = new();

        internal static object? Of(object? whose, string name)
        {
            if (whose == null)
                return null;
            (Type, string) key = (whose.GetType(), name);
            if (!Known.TryGetValue(key, out MemberInfo? found))
            {
                for (Type? at = key.Item1; at != null && found == null; at = at.BaseType)
                    found = (MemberInfo?)at.GetField(name, Any | BindingFlags.DeclaredOnly) ?? at.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                Known[key] = found;
            }
            return found switch { FieldInfo field => field.GetValue(whose), PropertyInfo property => property.GetValue(whose), _ => null };
        }

        internal static object? Ask(object? whose, string name, params object[] with)
        {
            if (whose == null)
                return null;
            (Type, string) key = (whose.GetType(), $"{name}({with.Length})");
            if (!Known.TryGetValue(key, out MemberInfo? found))
            {
                for (Type? at = key.Item1; at != null && found == null; at = at.BaseType)
                    found = Array.Find(at.GetMethods(Any | BindingFlags.DeclaredOnly), method => method.Name == name && method.GetParameters().Length == with.Length);
                Known[key] = found;
            }
            return (found as MethodInfo)?.Invoke(whose, with);
        }
    }
}
