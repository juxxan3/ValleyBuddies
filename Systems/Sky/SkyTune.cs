using System;
using System.IO;
using Microsoft.Xna.Framework.Audio;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// Every star is a note. The twelve of a constellation are the little song of that person: each star sounds with its own
/// note when it is born, and once the figure is complete the sky can play the whole song.
/// </summary>
internal static class SkyTune
{
    private const string StarCue = "juxxan.valleybuddies_star", SkyCue = "juxxan.valleybuddies_sky";

    /// <summary>How long each of the twelve notes lasts, in steps of <see cref="StepMs"/>.</summary>
    private static readonly int[] Lengths = { 1, 1, 1, 2, 1, 1, 1, 2, 1, 1, 2, 3 };

    internal const double StepMs = 270;

    // three phrases of four notes, in semitones from a low A: one that rises, one that answers, one that comes home
    private static readonly int[][] Rises = { new[] { 7, 12, 15, 14 }, new[] { 12, 14, 15, 19 }, new[] { 19, 17, 15, 12 }, new[] { 15, 14, 12, 7 }, new[] { 12, 15, 19, 17 }, new[] { 7, 10, 12, 15 }, new[] { 15, 17, 19, 15 }, new[] { 12, 19, 17, 15 } };
    private static readonly int[][] Answers = { new[] { 17, 15, 14, 10 }, new[] { 8, 12, 15, 14 }, new[] { 17, 20, 19, 17 }, new[] { 10, 14, 17, 15 }, new[] { 15, 12, 8, 10 }, new[] { 17, 19, 20, 19 }, new[] { 14, 15, 17, 14 } };
    private static readonly int[][] Homes = { new[] { 15, 14, 11, 12 }, new[] { 17, 15, 14, 12 }, new[] { 7, 10, 14, 12 }, new[] { 19, 15, 14, 12 }, new[] { 8, 7, 10, 12 }, new[] { 15, 17, 14, 15 } };

    private static bool _music;

    /// <summary>Hands the recordings of the mod to the game, once, when it has started.</summary>
    internal static void Register(IModHelper helper, IMonitor monitor)
    {
        Add(helper, monitor, StarCue, "star", "Sound");
        Add(helper, monitor, Games.DanceGame.ClapCue, "clap", "Sound");
        Add(helper, monitor, Games.DanceGame.ApplauseCue, "applause", "Sound");
        Add(helper, monitor, Games.BoatGame.OarCue, "oar", "Sound");
        Add(helper, monitor, Games.GameKeepsakes.MusicBoxCue, "music_box", "Sound");
        // the songs are read little by little while they sound, like the music of the game
        Add(helper, monitor, SkyCue, "sky", "Music", isSong: true);
        Add(helper, monitor, Games.DanceGame.FoxtrotCue, "foxtrot", "Music", isSong: true);
        Add(helper, monitor, Games.DanceGame.WaltzCue, "waltz", "Music", isSong: true);
        Add(helper, monitor, Games.BoatGame.RowingCue, "boat", "Music", isSong: true, loops: true);
        Add(helper, monitor, Games.BoatGame.SongCue, "boat_song", "Music", isSong: true);
        Add(helper, monitor, Crafts.Workshop.TradesBook.PageCue, "page", "Sound");
        Add(helper, monitor, Crafts.Workshop.OrderBoard.PinCue, "pin", "Sound");
        Add(helper, monitor, Crafts.Workshop.OrderBoard.CrayonCue, "crayon", "Sound");
        Add(helper, monitor, Crafts.Workshop.PriceCounter.TillCue, "till", "Sound");
        Add(helper, monitor, Crafts.Workshop.PriceCounter.DingCue, "ding", "Sound");
        Add(helper, monitor, Crafts.Workshop.PriceCounter.ClinkCue, "clink", "Sound");
        Add(helper, monitor, Crafts.Workshop.PriceCounter.DoorCue, "door", "Sound");
        foreach (string voice in Air.Flight.Hum.Loops)
            Add(helper, monitor, Air.Flight.Hum.CueOf(voice), "air_" + voice, "Sound", loops: true);
        foreach (string once in Air.Flight.Hum.Onces)
            Add(helper, monitor, Air.Flight.Hum.CueOf(once), "air_" + once, "Sound");
        Add(helper, monitor, Air.Flight.Hum.SongCue, "air_song", "Music", isSong: true, loops: true);
        Add(helper, monitor, Air.Flight.Hum.HomeCue, "air_home", "Music");
        Add(helper, monitor, Air.Races.RaceTune.WaitCue, "race_wait", "Music", isSong: true, loops: true);
        Add(helper, monitor, Air.Races.RaceTune.SongCue, "race_song", "Music", isSong: true, loops: true);
        Add(helper, monitor, Air.Races.RaceTune.LastCue, "race_last", "Music", isSong: true, loops: true);
        Add(helper, monitor, Air.Races.RaceTune.HomeCue, "race_home", "Music");
        Add(helper, monitor, Air.Races.RaceTune.RoadCue, "road_song", "Music", isSong: true, loops: true);
        Add(helper, monitor, Air.Races.RaceTune.RoadHomeCue, "road_home", "Music");
    }

    private static void Add(IModHelper helper, IMonitor monitor, string cue, string file, string category, bool isSong = false, bool loops = false)
    {
        try
        {
            string path = Path.Combine(helper.DirectoryPath, "assets", "sounds", file + ".ogg");
            if (!File.Exists(path) || Game1.soundBank is null || Game1.audioEngine is null)
                return;
            SoundEffect sound = isSong ? Song(path, monitor) : Whole(path);
            Game1.soundBank.AddCue(new CueDefinition(cue, sound, Game1.audioEngine.GetCategoryIndex(category), loop: loops));
        }
        catch (Exception ex)
        {
            monitor.Log($"[Sky] '{file}' will be silent, because it could not be loaded ({ex.Message}).", LogLevel.Trace);
        }
    }

    private static SoundEffect Whole(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return SoundEffect.FromStream(stream, vorbis: true);
    }

    /// <summary>A song that is read from the disk while it sounds; whole, where the game cannot do that.</summary>
    private static SoundEffect Song(string path, IMonitor monitor)
    {
        try
        {
            return Streamed(path);
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMethodException or IOException)
        {
            monitor.Log($"[Sky] '{Path.GetFileName(path)}' is loaded whole: {ex.Message}", LogLevel.Trace);
            return Whole(path);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static SoundEffect Streamed(string path) => new OggStreamSoundEffect(path);

    /// <summary>The note of a star of this figure, in semitones from the recording.</summary>
    internal static int NoteOf(SkyFigure figure, int star)
    {
        int dice = 7;
        foreach (char letter in figure.Key)
            dice = unchecked(dice * 37 + letter);
        dice &= int.MaxValue;
        int[] phrase = star < 4 ? Rises[dice % Rises.Length] : star < 8 ? Answers[dice / 8 % Answers.Length] : Homes[dice / 56 % Homes.Length];
        return phrase[Math.Clamp(star, 0, SkyFigure.Full - 1) % 4] - 12;
    }

    /// <summary>When each note of the song starts, in milliseconds.</summary>
    internal static double StartOf(int star)
    {
        double at = 0;
        for (int i = 0; i < star; i++)
            at += Lengths[i] * StepMs;
        return at;
    }

    internal static void Play(SkyFigure figure, int star, float volume = 1f) => Sing(NoteOf(figure, star), volume);

    /// <summary>The bell of a star, so many semitones above or below its recording: an octave each way.</summary>
    internal static void Sing(int semitones, float volume = 1f)
    {
        if (Game1.soundBank == null)
            return;
        semitones = Math.Clamp(semitones, -12, 12);
        if (Game1.soundBank.Exists(StarCue) && Game1.playSound(StarCue, out ICue note))
        {
            note.Pitch = semitones / 12f;
            note.Volume = volume;
        }
        else if (Game1.playSound("toyPiano", Math.Clamp(1200 + semitones * 100, 0, 2400), out ICue piano))
        {
            piano.Volume = volume * 0.6f;
        }
    }

    // ------------------------------------------------------------------ the music of the sky
    internal static void StartMusic()
    {
        if (_music || Game1.soundBank?.Exists(SkyCue) != true)
            return;
        _music = true;
        Game1.changeMusicTrack(SkyCue, track_interruptable: false, MusicContext.MiniGame);
        Game1.player.songsHeard.Remove(SkyCue);         // it belongs to this sky, not to the jukebox
    }

    internal static void StopMusic()
    {
        if (!_music)
            return;
        _music = false;
        Game1.stopMusicTrack(MusicContext.MiniGame);
    }
}
