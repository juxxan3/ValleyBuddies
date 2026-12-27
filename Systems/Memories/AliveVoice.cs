using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using StardewModdingAPI;
using ValleyBuddies.Bridge;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Memories;

/// <summary>The only thing that is asked of Alive NPCs from here: a line in the voice of somebody.</summary>
public interface IAliveVoiceApi
{
    Task<string?> GenerateOutputAsync(string? templateName, string? systemPrompt, string? userPrompt, string? npcName = null, string? customContext = null);
}

/// <summary>
/// With Alive NPCs, whoever brings up a memory says it in their own words, also the neighbors of other mods. Without it, or
/// when it does not answer in time, the written lines are there.
/// </summary>
internal static class AliveVoice
{
    private const int MostLetters = 200;

    private static readonly Regex Marks = new(@"\$(?:[a-zA-Z]+|\d+)|#|\*[^*]*\*|\s+", RegexOptions.Compiled);

    private static IModHelper? _helper;
    private static IMonitor? _monitor;
    private static IAliveVoiceApi? _api;
    private static bool _isAsked;

    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    internal static bool IsHere => ModEntry.ConversationBridge?.Mode == ConversationBridgeMode.AliveNpcsIntegrated && Api != null;

    private static IAliveVoiceApi? Api
    {
        get
        {
            if (_isAsked || _helper == null)
                return _api;
            _isAsked = true;
            try
            {
                _api = _helper.ModRegistry.GetApi<IAliveVoiceApi>("Lucas.AliveNpcs");
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[Memories] This version of Alive NPCs does not lend its voice, so the written lines are used: {ex.Message}", LogLevel.Trace);
            }
            return _api;
        }
    }

    /// <summary>Asks for the words. They arrive later, or never.</summary>
    internal static Task<string?>? Ask(string who, string context)
    {
        try
        {
            return Api?.GenerateOutputAsync("dialogue_generation", null, null, who, context);
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"[Memories] Alive NPCs could not be asked for a line: {ex.Message}", LogLevel.Trace);
            return null;
        }
    }

    /// <summary>What has arrived, ready for a cloud; null when it is not something to say.</summary>
    internal static string? Read(Task<string?> answer)
    {
        if (answer.IsFaulted)
            _monitor?.LogOnce($"[Memories] Alive NPCs did not find the words: {answer.Exception?.GetBaseException().Message}", LogLevel.Trace);
        if (!answer.IsCompletedSuccessfully || string.IsNullOrWhiteSpace(answer.Result))
            return null;
        string text = answer.Result.Trim();
        if (text[0] is '{' or '[' or '<')
            return null;
        text = FontSafeTextSanitizer.Sanitize(Marks.Replace(text, " ").Trim().Trim('"', '\u201C', '\u201D', '\'').Trim());
        if (text.Length > MostLetters)
        {
            int end = text.LastIndexOfAny(new[] { '.', '!', '?', '\u3002', '\uFF01', '\uFF1F' }, MostLetters);
            if (end < 24)
                return null;
            text = text[..(end + 1)];
        }
        return text.Length < 4 ? null : text;
    }
}
