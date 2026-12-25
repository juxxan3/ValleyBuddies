using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>What kind of sky a cloud comes from.</summary>
internal enum CloudMood
{
    Day, Sunny, Love, Sad, Rain, Storm, Night, Snow, Sleepy, Music, Yummy, Shiny, Breeze
}

/// <summary>
/// Chooses the sky of a cloud. It never reads the words, so it works the same in every language: it asks for the key the line
/// was written under, for the face the speaker is making, and at last for the weather and the hour of the place.
/// </summary>
internal static class CloudMoods
{
    private const int Remembered = 96;

    private static readonly string[] HeardTexts = new string[Remembered];
    private static readonly string[] HeardKeys = new string[Remembered];
    private static int _heardAt;

    private static readonly CloudInk[] Inks =
    {
        /* Day    */ new(new(92, 98, 146), new(255, 255, 255), new(253, 252, 247), new(217, 228, 246), new(188, 205, 236), new(58, 46, 74)),
        /* Sunny  */ new(new(182, 118, 52), new(255, 255, 255), new(255, 252, 234), new(255, 234, 178), new(250, 211, 134), new(104, 60, 26)),
        /* Love   */ new(new(178, 80, 122), new(255, 255, 255), new(255, 240, 246), new(255, 206, 225), new(246, 176, 206), new(118, 38, 72)),
        /* Sad    */ new(new(74, 88, 128), new(246, 249, 255), new(226, 233, 245), new(190, 203, 226), new(158, 176, 208), new(44, 54, 88)),
        /* Rain   */ new(new(70, 88, 124), new(240, 246, 252), new(220, 230, 241), new(182, 199, 221), new(148, 170, 200), new(38, 54, 86)),
        /* Storm  */ new(new(42, 38, 64), new(164, 162, 194), new(116, 114, 146), new(90, 88, 118), new(68, 66, 96), new(255, 248, 228)),
        /* Night  */ new(new(28, 32, 76), new(112, 126, 196), new(62, 72, 136), new(48, 55, 112), new(37, 42, 92), new(255, 246, 214)),
        /* Snow   */ new(new(84, 124, 172), new(255, 255, 255), new(244, 251, 255), new(207, 232, 248), new(172, 211, 239), new(40, 70, 112)),
        /* Sleepy */ new(new(100, 84, 148), new(252, 250, 255), new(239, 233, 252), new(213, 203, 241), new(188, 176, 227), new(66, 50, 104)),
        /* Music  */ new(new(56, 112, 128), new(255, 255, 255), new(240, 252, 250), new(200, 237, 233), new(164, 217, 214), new(24, 74, 88)),
        /* Yummy  */ new(new(172, 98, 58), new(255, 255, 255), new(255, 247, 236), new(255, 222, 188), new(247, 196, 152), new(98, 50, 26)),
        /* Shiny  */ new(new(150, 118, 48), new(255, 255, 255), new(255, 254, 242), new(251, 238, 190), new(239, 217, 146), new(84, 60, 22)),
        /* Breeze */ new(new(98, 118, 92), new(255, 255, 255), new(249, 252, 243), new(220, 234, 208), new(192, 214, 180), new(48, 66, 44))
    };

    internal static CloudInk Ink(CloudMood mood) => Inks[(int)mood];

    /// <summary>Every line of this mod passes here on its way to a mouth. Options and menus are not lines.</summary>
    internal static void Heard(string key, string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 3 || key.StartsWith("config.", StringComparison.Ordinal) || key.StartsWith("hud.", StringComparison.Ordinal)
            || key.StartsWith("menu.", StringComparison.Ordinal) || key.StartsWith("journal.", StringComparison.Ordinal) || key.StartsWith("gmcm.", StringComparison.Ordinal))
            return;
        int at = _heardAt;
        _heardAt = (at + 1) % Remembered;
        HeardTexts[at] = text;
        HeardKeys[at] = key;
    }

    /// <summary>The mood of a line that starts now.</summary>
    internal static CloudMood Read(NPC speaker, string rawText)
    {
        if (!Config.TogetherOptions.Current.CloudSkies)
            return CloudMood.Day;
        if (OfKey(KeyOf(rawText)) is { } written)
            return written;
        if (speaker.IsEmoting && OfEmote(speaker.CurrentEmote) is { } face)
            return face;
        return OfPlace(speaker.currentLocation, rawText);
    }

    private static string? KeyOf(string text)
    {
        for (int i = 0; i < Remembered; i++)
        {
            int at = (_heardAt - 1 - i + Remembered * 2) % Remembered;
            if (HeardTexts[at] is { } heard && heard.Length == text.Length && string.Equals(heard, text, StringComparison.Ordinal))
                return HeardKeys[at];
        }
        return null;
    }

    private static readonly (string Word, CloudMood Mood)[] Words =
    {
        ("sky", CloudMood.Night),
        ("jealousy", CloudMood.Storm), ("jealous", CloudMood.Storm), ("angry", CloudMood.Storm), ("scare", CloudMood.Storm), ("bigfoe", CloudMood.Storm), ("nomoney", CloudMood.Storm),
        ("umbrella", CloudMood.Rain), ("rain", CloudMood.Rain), ("rainy", CloudMood.Rain), ("storm", CloudMood.Rain),
        ("snowball", CloudMood.Snow), ("snow", CloudMood.Snow), ("winter", CloudMood.Snow), ("cold", CloudMood.Snow),
        ("love", CloudMood.Love), ("kiss", CloudMood.Love), ("tender", CloudMood.Love), ("romance", CloudMood.Love), ("hug", CloudMood.Love), ("spouse", CloudMood.Love), ("anniversary", CloudMood.Love), ("date", CloudMood.Love),
        ("music", CloudMood.Music), ("dance", CloudMood.Music), ("hum", CloudMood.Music), ("sing", CloudMood.Music), ("perf", CloudMood.Music), ("song", CloudMood.Music),
        ("sleepover", CloudMood.Sleepy), ("bedtime", CloudMood.Sleepy), ("sleep", CloudMood.Sleepy), ("cozy", CloudMood.Sleepy),
        ("cook", CloudMood.Yummy), ("meal", CloudMood.Yummy), ("snack", CloudMood.Yummy), ("craving", CloudMood.Yummy), ("taste", CloudMood.Yummy), ("breakfast", CloudMood.Yummy), ("lunch", CloudMood.Yummy), ("coffee", CloudMood.Yummy), ("picnic", CloudMood.Yummy), ("drink", CloudMood.Yummy),
        ("shiny", CloudMood.Shiny), ("treasure", CloudMood.Shiny), ("keepsake", CloudMood.Shiny), ("gift", CloudMood.Shiny), ("birthday", CloudMood.Shiny), ("firefly", CloudMood.Shiny), ("stargazing", CloudMood.Shiny), ("stargaze", CloudMood.Shiny), ("photo", CloudMood.Shiny), ("win", CloudMood.Shiny), ("bonus", CloudMood.Shiny), ("milestone", CloudMood.Shiny),
        ("farewell", CloudMood.Sad), ("dismiss", CloudMood.Sad), ("sad", CloudMood.Sad), ("declined", CloudMood.Sad), ("lonely", CloudMood.Sad), ("goodbye", CloudMood.Sad), ("danger", CloudMood.Sad), ("stumble", CloudMood.Sad)
    };

    /// <summary>A key says what a line is about: "bubble.leave_farewell", "living.snowball.win".</summary>
    private static CloudMood? OfKey(string? key)
    {
        if (key == null)
            return null;
        if (key.Contains("no_money", StringComparison.Ordinal))
            return CloudMood.Storm;
        foreach ((string word, CloudMood mood) in Words)
        {
            int at = key.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            while (at >= 0)
            {
                int end = at + word.Length;
                if ((at == 0 || !char.IsLetter(key[at - 1])) && (end == key.Length || !char.IsLetter(key[end])))
                    return mood;
                at = key.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase);
            }
        }
        return null;
    }

    private static CloudMood? OfEmote(int emote) => emote switch
    {
        12 or 36 => CloudMood.Storm,
        20 or 60 => CloudMood.Love,
        24 => CloudMood.Sleepy,
        28 => CloudMood.Sad,
        56 => CloudMood.Music,
        _ => null
    };

    private static CloudMood OfPlace(GameLocation? place, string text)
    {
        if (place == null || !place.IsOutdoors)
            return CloudMood.Day;
        if (LocationClimateHelper.IsRainingEffectively(place))
            return CloudMood.Rain;
        if (LocationClimateHelper.IsSnowingEffectively(place))
            return CloudMood.Snow;
        if (Game1.isDarkOut(place))
            return CloudMood.Night;
        if (place.IsDebrisWeatherHere())
            return CloudMood.Breeze;

        // on a clear day the sun looks over one cloud in three; the length of the line decides, so everybody sees the same
        return Game1.timeOfDay < 1700 && text.Length % 3 == 0 ? CloudMood.Sunny : CloudMood.Day;
    }

    internal static void Forget()
    {
        Array.Clear(HeardTexts, 0, Remembered);
        Array.Clear(HeardKeys, 0, Remembered);
        _heardAt = 0;
    }
}
