using System;
using System.Collections.Generic;
using System.Text;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Memories;

/// <summary>A scene that belongs to one neighbor: which one, how close they had to be, and the file where it is written.</summary>
internal sealed record SceneOf(string Id, string Asset, string Place, string Who, int Points);

/// <summary>Something that somebody says in a scene, already clean, and how much feeling there is in it.</summary>
internal readonly record struct SceneLine(string Who, string Text, int Feeling, int At);

/// <summary>
/// Whose every scene is. It is read from the scenes themselves, wherever they come from: a neighbor of another mod has theirs
/// without that mod having to do anything. It goes map by map and little by little, so nobody notices.
/// </summary>
internal static class SceneIndex
{
    private static readonly Dictionary<string, SceneOf> ById = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<SceneOf>> ByWho = new(StringComparer.Ordinal);
    private static readonly Queue<string> ToRead = new();
    private static readonly HashSet<string> Looked = new(StringComparer.OrdinalIgnoreCase);
    private static bool _isStarted;

    internal static bool IsReady => _isStarted && ToRead.Count == 0;

    internal static void Forget()
    {
        ById.Clear();
        ByWho.Clear();
        ToRead.Clear();
        Looked.Clear();
        _isStarted = false;
    }

    /// <summary>Reads the scenes of one more map. Most of the time there is nothing left to do.</summary>
    internal static void Step()
    {
        if (!_isStarted)
        {
            _isStarted = true;
            foreach (GameLocation place in Game1.locations)
                ToRead.Enqueue(place.NameOrUniqueName);
        }
        if (ToRead.TryDequeue(out string? name) && Game1.getLocationFromName(name) is { } next && next.TryGetLocationEvents(out string asset, out Dictionary<string, string> scenes))
            Read(asset, next.Name, scenes);
    }

    private static void Read(string asset, string place, Dictionary<string, string> scenes)
    {
        if (!Looked.Add(asset))
            return;
        foreach (string key in scenes.Keys)
        {
            string[] parts = Event.SplitPreconditions(key);
            if (parts.Length < 2 || ById.ContainsKey(parts[0]) || OwnerIn(parts) is not { } owner)
                continue;
            var scene = new SceneOf(parts[0], asset, place, owner.Who, owner.Points);
            ById[scene.Id] = scene;
            if (!ByWho.TryGetValue(scene.Who, out List<SceneOf>? all))
                ByWho[scene.Who] = all = new List<SceneOf>();
            all.Add(scene);
        }
    }

    /// <summary>The only neighbor whose friendship a scene asks for. The ones that ask for several are about all of them, and about nobody.</summary>
    private static (string Who, int Points)? OwnerIn(string[] parts)
    {
        (string Who, int Points)? owner = null;
        for (int i = 1; i < parts.Length; i++)
        {
            string[] words = ArgUtility.SplitBySpaceQuoteAware(parts[i]);
            if (words.Length < 3 || !(words[0] == "f" || words[0].Equals("Friendship", StringComparison.OrdinalIgnoreCase)))
                continue;
            for (int w = 1; w + 1 < words.Length; w += 2)
            {
                if (owner is { } other && other.Who != words[w])
                    return null;
                owner = (words[w], int.TryParse(words[w + 1], out int points) ? points : 0);
            }
        }
        return owner;
    }

    /// <summary>A scene by its number, looking first into the file it is being played from.</summary>
    internal static SceneOf? Find(string id, string? asset = null, string place = "")
    {
        if (asset != null && !ById.ContainsKey(id) && !Looked.Contains(asset) && ScriptsOf(asset) is { } scenes)
            Read(asset, place, scenes);
        return ById.GetValueOrDefault(id);
    }

    /// <summary>The scenes of a neighbor that this farmer has already seen.</summary>
    internal static IEnumerable<SceneOf> SeenWith(Farmer me, string who)
    {
        if (!ByWho.TryGetValue(who, out List<SceneOf>? all))
            yield break;
        foreach (SceneOf scene in all)
        {
            if (me.eventsSeen.Contains(scene.Id))
                yield return scene;
        }
    }

    // ------------------------------------------------------------------ what is said in them
    private static Dictionary<string, string>? ScriptsOf(string asset)
    {
        try
        {
            return Game1.content.DoesAssetExist<Dictionary<string, string>>(asset) ? Game1.content.Load<Dictionary<string, string>>(asset) : null;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.LogOnce($"[Memories] The scenes of {asset} could not be read: {ex.Message}", LogLevel.Trace);
            return null;
        }
    }

    /// <summary>Everything that is said in a scene, in the language of the game.</summary>
    internal static List<SceneLine> LinesOf(SceneOf scene)
    {
        if (ScriptsOf(scene.Asset) is { } scenes)
        {
            foreach (var pair in scenes)
            {
                if (pair.Key.StartsWith(scene.Id, StringComparison.Ordinal) && (pair.Key.Length == scene.Id.Length || pair.Key[scene.Id.Length] == '/'))
                    return LinesIn(Event.ParseCommands(pair.Value, Game1.player));
            }
        }
        return new List<SceneLine>();
    }

    internal static List<SceneLine> LinesIn(string[] commands)
    {
        var lines = new List<SceneLine>();
        for (int i = 3; i < commands.Length; i++)
        {
            if (!commands[i].StartsWith("speak ", StringComparison.OrdinalIgnoreCase))
                continue;
            string[] words = ArgUtility.SplitBySpaceQuoteAware(commands[i]);
            if (words.Length < 3)
                continue;
            string text = words[2];
            if (text.Contains(':') && !text.Contains(' ') && Game1.content.IsValidTranslationKey(text))
                text = Game1.content.LoadString(text);
            Split(words[1].TrimEnd('?'), text, i, lines);
        }
        return lines;
    }

    /// <summary>The words of a dialogue without the marks that the game reads in them: the faces, the pauses, the questions.</summary>
    private static void Split(string who, string raw, int at, List<SceneLine> into)
    {
        foreach (string part in raw.Split('#'))
        {
            string text = part.Trim();
            if (text.Length == 0)
                continue;
            if (text[0] == '$')
            {
                if (text.Length > 1 && text[1] is not ('b' or 'e' or 'k'))
                    return;                 // a question, a condition: what comes after may not have been said
                continue;
            }
            if (text.IndexOf('^') is >= 0 and var other)
                text = Game1.player.IsMale ? text[..other] : text[(other + 1)..];

            int feeling = 0;
            var clean = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '$' && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))
                {
                    feeling = Math.Max(feeling, text[i + 1] switch { 'l' => 4, 'h' or 's' => 3, 'u' => 2, _ => 1 });
                    do
                        i++;
                    while (i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]));
                }
                else if (c == '[')
                {
                    int end = text.IndexOf(']', i);
                    if (end < 0)
                        break;
                    i = end;
                }
                else if (c == '@')
                {
                    clean.Append(Game1.player.displayName);
                }
                else if (c is not ('{' or '}' or '\\'))
                {
                    clean.Append(c);
                }
            }
            text = clean.ToString().Replace("%farm", Game1.player.farmName.Value, StringComparison.Ordinal).Replace('\n', ' ').Trim();
            if (text.Length > 1)
                into.Add(new SceneLine(who, text, feeling, at));
        }
    }

    // ------------------------------------------------------------------ the best of them
    /// <summary>What was said there hurts too much to be repeated between quotes: that day is remembered with other words.</summary>
    private static readonly HashSet<string> Tender = new(StringComparer.Ordinal) { "3910975", "3910674" };

    /// <summary>
    /// One sentence of theirs that is worth saying again: short, whole and with some feeling. None when the scene has nothing
    /// like that, or when somebody else talks in it, because then it may not have been said to the farmer. It is always the
    /// same one, so nobody contradicts themselves.
    /// </summary>
    internal static string? QuoteOf(SceneOf scene)
    {
        if (Tender.Contains(scene.Id))
            return null;
        string mine = Game1.player.displayName;
        bool isShort = LocalizedContentManager.CurrentLanguageCode is LocalizedContentManager.LanguageCode.ja or LocalizedContentManager.LanguageCode.zh or LocalizedContentManager.LanguageCode.ko;
        int least = isShort ? 8 : 22, most = isShort ? 40 : 84, best = isShort ? 20 : 48;
        string? quote = null;
        double highest = 0;
        int said = 0;
        foreach (SceneLine line in LinesOf(scene))
        {
            if (line.Who != scene.Who)
                return null;
            said++;
            foreach (string sentence in SentencesOf(line.Text))
            {
                if (sentence.Length < least || sentence.Length > most || !IsWhole(sentence) || sentence.IndexOfAny(Unwanted) >= 0 || mine.Length > 0 && sentence.Contains(mine, StringComparison.OrdinalIgnoreCase))
                    continue;
                // the first words of a scene are a greeting most of the time
                double worth = 1 + line.Feeling + Math.Min(said, 6) * 0.35 - Math.Abs(sentence.Length - best) * 0.03;
                if (worth > highest)
                    (highest, quote) = (worth, sentence);
            }
        }
        return quote;
    }

    private static readonly char[] Unwanted = { '%', '"', '*', '?', '|', '<', '>', '=', '/', '\u201C', '\u201D', '\u00AB', '\u00BB', '\uFF1F' };

    /// <summary>Whether it begins where a sentence begins, and not after a pause in the middle of one.</summary>
    private static bool IsWhole(string sentence)
    {
        foreach (char c in sentence)
        {
            if (char.IsLetterOrDigit(c))
                return !char.IsLower(c);
            if (c == '.' || c == '\u2026')
                return false;
        }
        return false;
    }

    private static List<string> SentencesOf(string text)
    {
        var sentences = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            bool isEnd = text[i] is '.' or '!' or '?' or '\u2026' or '\u3002' or '\uFF01' or '\uFF1F';
            if (!isEnd || i + 1 < text.Length && text[i + 1] is '.' or '!' or '?' or '\u2026')
                continue;
            if (i + 1 < text.Length && text[i] < 128 && text[i + 1] != ' ')
                continue;                   // a number, or an ending that goes on
            string sentence = text[start..(i + 1)].Trim();
            if (sentence.Length > 0)
                sentences.Add(sentence);
            start = i + 1;
        }
        return sentences;
    }

    /// <summary>The scene told to whoever writes the next line: a few of the things that were said, in order.</summary>
    internal static string DigestOf(SceneOf scene, int mostLines, int mostLetters)
    {
        List<SceneLine> lines = LinesOf(scene);
        if (lines.Count == 0)
            return string.Empty;
        var digest = new StringBuilder();
        double step = Math.Max(1.0, lines.Count / (double)mostLines);
        for (double at = 0; at < lines.Count && digest.Length < mostLetters; at += step)
        {
            SceneLine line = lines[(int)at];
            string text = line.Text.Length > 130 ? line.Text[..130] + "..." : line.Text;
            digest.Append("  - ").Append(line.Who).Append(": ").Append(text).Append('\n');
        }
        return digest.ToString();
    }

    /// <summary>The moment of a scene with the most feeling, as the place of its order; for the photo.</summary>
    internal static int BestMoment(string[] commands, string who)
    {
        int best = -1;
        double highest = 0;
        foreach (SceneLine line in LinesIn(commands))
        {
            if (line.Who != who)
                continue;
            double along = line.At / (double)commands.Length, worth = 1 + line.Feeling + (along is > 0.25 and < 0.95 ? 1.5 : 0) + along;
            if (worth > highest)
                (highest, best) = (worth, line.At);
        }
        return best;
    }
}
