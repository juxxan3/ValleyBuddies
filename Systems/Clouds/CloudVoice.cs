using System;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// Every neighbour has a voice: a few soft notes while the first words appear, always the same pitch for the same person,
/// higher for the young ones, and softer the farther away they are.
/// </summary>
internal static class CloudVoice
{
    private const float Reach = 11f;        // tiles
    private const int LettersPerNote = 4;
    private const int MostNotes = 7;

    private static double _lastNote;

    internal static void Speak(NPC speaker, int letter)
    {
        float loud = TogetherOptions.Current.CloudVoiceVolume / 100f;
        if (loud <= 0f || letter % LettersPerNote != 1 || letter / LettersPerNote >= MostNotes || Game1.player == null || Game1.activeClickableMenu != null)
            return;

        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (now - _lastNote < 45)
            return;
        float far = Vector2.Distance(speaker.Tile, Game1.player.Tile);
        if (far > Reach || speaker.currentLocation != Game1.currentLocation)
            return;

        _lastNote = now;
        if (Game1.playSound("dialogueCharacter", Pitch(Voice.Of(speaker), letter), out ICue cue))
            cue.Volume = Math.Clamp(loud * (1f - far / Reach * 0.75f), 0f, 1f);
    }

    /// <summary>What has to be known of somebody to hear them, also where no neighbor has been born yet.</summary>
    internal readonly record struct Voice(string Name, int Age, Gender Gender)
    {
        internal static Voice Of(NPC who) => new(who.Name, who.Age, who.Gender);
    }

    /// <summary>The same voice, close up, for whoever talks inside one of our own menus.</summary>
    internal static void SpeakInMenu(NPC speaker, int letter) => SpeakInMenu(Voice.Of(speaker), letter);

    /// <inheritdoc cref="SpeakInMenu(NPC, int)"/>
    internal static void SpeakInMenu(Voice speaker, int letter)
    {
        float loud = TogetherOptions.Current.CloudVoiceVolume / 100f;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (loud <= 0f || letter % LettersPerNote != 1 || letter / LettersPerNote >= MostNotes || now - _lastNote < 45)
            return;
        _lastNote = now;
        if (Game1.playSound("dialogueCharacter", Pitch(speaker, letter), out ICue cue))
            cue.Volume = Math.Clamp(loud, 0f, 1f);
    }

    /// <summary>The game's pitches go from 0 to 2400, and 1200 is the sound as it was recorded.</summary>
    private static int Pitch(Voice speaker, int letter)
    {
        int tone = 0;
        foreach (char c in speaker.Name)
            tone = tone * 31 + c;
        tone = Math.Abs(tone % 420);

        int voice = speaker.Age == NPC.child ? 1750 : speaker.Gender == Gender.Female ? 1330 : speaker.Gender == Gender.Male ? 760 : 1060;
        if (speaker.Age == NPC.teen)
            voice += 120;
        int song = ((letter * 7 + speaker.Name.Length) % 5 - 2) * 55;
        return Math.Clamp(voice + tone - 210 + song, 200, 2300);
    }
}
