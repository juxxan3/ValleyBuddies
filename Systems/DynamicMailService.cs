using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Multiplayer;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

public sealed class SavedMailStore
{
    public Dictionary<string, string> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class DynamicMailService
{
    public static DynamicMailService? Instance { get; internal set; }

    private const string SaveDataKey = "ValleyBuddies_DynamicMail";
    private readonly IModHelper _helper;
    private readonly Dictionary<string, string> _mailEntries = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>v13.0.0 Where the words of each letter came from: whoever plays in another language reads it in theirs.</summary>
    private readonly Dictionary<string, LineSeed> _mailLines = new(StringComparer.OrdinalIgnoreCase);
    private bool _loadFailed;

    // Safe disallow-list for LLM/mail attachment items (blocks progression-breaking / quest / exploit items)
    private static readonly HashSet<string> BlockedMailAttachmentIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "(O)73",  // Golden Walnut
        "(O)74",  // Prismatic Shard
        "(O)279", // Magic Rock Candy
        "(O)434", // Stardrop
        "(O)858", // Qi Gem
        "(O)896", // Galaxy Soul
        "(O)910", // Radioactive Ore
        "(O)911", // Horse Flute
        "(O)926", // Cookout Kit
        "(O)StardropTea"
    };

    private static readonly HashSet<string> AllowedMailAttachmentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Basic", "Cooking", "Fish", "Fruits", "Vegetables", "Flower", "Seeds", "Minerals", "Resource", "ArtisanGoods"
    };

    public DynamicMailService(IModHelper helper)
    {
        _helper = helper;
        Instance = this;
        helper.Events.Display.MenuChanged += OnMenuChanged;
    }

    /// <summary>The text of a letter cannot tell how good its gift is, so the name of the letter does.</summary>
    private const string StarMark = "_Star";

    internal static string WithStar(string mailId, int quality) => quality > 0 ? mailId + StarMark + quality.ToString(System.Globalization.CultureInfo.InvariantCulture) : mailId;

    /// <summary>A letter of the mod is opened: its gift gets the star that it had when they picked it.</summary>
    private static void OnMenuChanged(object? sender, MenuChangedEventArgs e)
    {
        if (e.NewMenu is not LetterViewerMenu letter || DevicePieces.NameOf(letter) is not { } name || !name.StartsWith("ValleyBuddies_", StringComparison.Ordinal))
            return;
        int mark = name.LastIndexOf(StarMark, StringComparison.Ordinal);
        if (mark < 0 || !int.TryParse(name.AsSpan(mark + StarMark.Length), out int quality))
            return;
        foreach (ClickableComponent gift in DevicePieces.GiftsOf(letter))
        {
            if (gift.item is StardewValley.Object thing)
                thing.Quality = GrownChildHarvestMath.NormalizeQuality(quality);
        }
    }

    public void ClearState()
    {
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
            return;
        _mailEntries.Clear();
        _mailLines.Clear();
        _loadFailed = false;
        InvalidateLocalizedMailCache();
    }

    public void LoadFromSave()
    {
        if (!Context.IsMainPlayer && Context.IsSplitScreen)
            return;
        _mailEntries.Clear();
        _loadFailed = false;
        if (!Context.IsMainPlayer) return;
        try
        {
            var saved = _helper.Data.ReadSaveData<SavedMailStore>(SaveDataKey);
            if (saved?.Entries != null)
            {
                foreach (var kvp in saved.Entries)
                    _mailEntries[kvp.Key] = kvp.Value;
            }
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            ModEntry.ModMonitor?.Log($"[DynamicMail] Failed to read SaveData (quarantine enabled to prevent overwriting mail store): {ex.Message}", LogLevel.Warn);
            InvalidateLocalizedMailCache();
            return;
        }
        if (PruneDeliveredMailEntries())
        {
            _helper.Data.WriteSaveData(SaveDataKey, new SavedMailStore { Entries = new Dictionary<string, string>(_mailEntries) });
        }
        InvalidateLocalizedMailCache();
    }

    private bool PruneDeliveredMailEntries()
    {
        if (!Context.IsMainPlayer || _mailEntries.Count == 0) return false;

        var pendingTomorrow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var alreadyReceived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var farmer in Game1.getAllFarmers())
        {
            if (farmer?.mailForTomorrow != null)
            {
                foreach (var m in farmer.mailForTomorrow)
                {
                    if (!string.IsNullOrWhiteSpace(m)) pendingTomorrow.Add(m);
                }
            }
            if (farmer?.mailbox != null)
            {
                foreach (var m in farmer.mailbox)
                {
                    if (!string.IsNullOrWhiteSpace(m)) pendingTomorrow.Add(m);
                }
            }
            if (farmer?.mailReceived != null)
            {
                foreach (var m in farmer.mailReceived)
                {
                    if (!string.IsNullOrWhiteSpace(m)) alreadyReceived.Add(m);
                }
            }
        }

        bool changed = false;
        foreach (var key in _mailEntries.Keys.ToList())
        {
            if (key.StartsWith("ValleyBuddies_", StringComparison.OrdinalIgnoreCase)
                && !pendingTomorrow.Contains(key)
                && alreadyReceived.Contains(key))
            {
                _mailEntries.Remove(key);
                changed = true;
            }
        }

        const int maxRetainedEntries = 200;
        if (_mailEntries.Count > maxRetainedEntries)
        {
            foreach (var key in _mailEntries.Keys.ToList())
            {
                if (_mailEntries.Count <= maxRetainedEntries) break;
                if (!pendingTomorrow.Contains(key))
                {
                    _mailEntries.Remove(key);
                    changed = true;
                }
            }
        }

        return changed;
    }

    public Dictionary<string, string> GetAllActiveMailEntries() => new(_mailEntries);

    internal Dictionary<string, LineSeed>? LinesOf(IEnumerable<string> ids)
    {
        var lines = ids.Where(_mailLines.ContainsKey).ToDictionary(static id => id, id => _mailLines[id], StringComparer.OrdinalIgnoreCase);
        return lines.Count > 0 ? lines : null;
    }

    public void MergeSyncedEntriesFromHost(Dictionary<string, string> incoming, Dictionary<string, LineSeed>? lines = null)
    {
        if (incoming == null || incoming.Count == 0) return;
        foreach (var kvp in incoming)
            _mailEntries[kvp.Key] = lines != null && lines.TryGetValue(kvp.Key, out LineSeed? line) ? SpokenLine.InMyWords(line, kvp.Value, orNothing: false) ?? kvp.Value : kvp.Value;
        InvalidateLocalizedMailCache();
    }

    public void RegisterAndScheduleLetter(
        string mailId,
        string mailBodyWithTitle,
        long targetPlayerId,
        MultiplayerSyncService? syncService)
    {
        if (string.IsNullOrWhiteSpace(mailId) || string.IsNullOrWhiteSpace(mailBodyWithTitle))
            return;

        _mailEntries[mailId] = mailBodyWithTitle;
        if (Context.IsMultiplayer)
            _mailLines[mailId] = SpokenLine.SeedOf(mailBodyWithTitle);

        if (Context.IsMainPlayer)
        {
            PruneDeliveredMailEntries();
            if (!_loadFailed)
            {
                try
                {
                    _helper.Data.WriteSaveData(SaveDataKey, new SavedMailStore { Entries = new Dictionary<string, string>(_mailEntries) });
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[DynamicMail] Failed to persist SaveData: {ex.Message}", LogLevel.Warn);
                }
            }
            syncService?.BroadcastMailEntries(new Dictionary<string, string> { [mailId] = mailBodyWithTitle });
        }

        InvalidateLocalizedMailCache();

        if (syncService != null && targetPlayerId != 0)
            syncService.QueueMailForSpecificPlayer(targetPlayerId, mailId);
        else
            Game1.player.mailForTomorrow.Add(mailId);
    }

    public void QueueLetter(string npcName, string title, string message, string? itemQualifiedId = null, long targetPlayerId = 0, MultiplayerSyncService? syncService = null, int itemQuality = 0)
    {
        string safeNpc = SanitizeId(npcName);
        string safeTitle = SanitizeLetterText(title, allowParagraphBreaks: false);
        if (string.IsNullOrWhiteSpace(safeTitle))
            safeTitle = I18n.Get("mail.default_friend_title");
        string safeMessage = SanitizeLetterText(message, allowParagraphBreaks: true);
        if (string.IsNullOrWhiteSpace(safeMessage))
            safeMessage = I18n.Get("mail.default_friend_message");

        string mailId = $"ValleyBuddies_Letter_{safeNpc}_Y{Game1.year}_{Game1.currentSeason}_D{Game1.dayOfMonth}_{Game1.random.Next(1000, 9999)}";
        string body = safeMessage;
        if (TrySanitizeMailAttachmentId(itemQualifiedId, out string safeItemId))
        {
            body += $"%item id {safeItemId} 1 %%";
            mailId = WithStar(mailId, itemQuality);
        }
        body += $"[#]{safeTitle}";
        RegisterAndScheduleLetter(mailId, body, targetPlayerId != 0 ? targetPlayerId : Game1.player.UniqueMultiplayerID, syncService);
    }

    /// <summary>
    /// v9.3.5 Strips Stardew mail command tokens (%item, %action, [#], %%, raw %) and dangerous control/caret
    /// injections from letter titles and bodies (protecting Data/Mail against LLM/untrusted prompt injection).
    /// </summary>
    private static string SanitizeLetterText(string? raw, bool allowParagraphBreaks)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string text = raw;
        // Strip complete %...%% command blocks first so embedded payloads cannot leak into visible body text
        while (true)
        {
            int pct = text.IndexOf('%');
            if (pct < 0)
                break;
            int endBlock = text.IndexOf("%%", pct + 1, StringComparison.Ordinal);
            if (endBlock >= 0)
            {
                text = text.Remove(pct, (endBlock + 2) - pct);
                continue;
            }
            // Strip bare %command tokens (%item, %action, %book, %conversationTopic, etc.) or stray '%'
            int tokEnd = pct + 1;
            while (tokEnd < text.Length && !char.IsWhiteSpace(text[tokEnd]) && text[tokEnd] != '^' && text[tokEnd] != '[')
                tokEnd++;
            text = text.Remove(pct, tokEnd - pct);
        }

        text = text.Replace("[#]", " ", StringComparison.Ordinal)
                   .Replace("%%", string.Empty, StringComparison.Ordinal)
                   .Replace("%", string.Empty, StringComparison.Ordinal);

        if (!allowParagraphBreaks)
        {
            text = text.Replace("\r", " ", StringComparison.Ordinal)
                       .Replace("\n", " ", StringComparison.Ordinal)
                       .Replace("^", " ", StringComparison.Ordinal);
        }
        else
        {
            text = text.Replace("\r\n", "^", StringComparison.Ordinal)
                       .Replace("\r", "^", StringComparison.Ordinal)
                       .Replace("\n", "^", StringComparison.Ordinal);
            while (text.Contains("^^^", StringComparison.Ordinal))
                text = text.Replace("^^^", "^^", StringComparison.Ordinal);
            text = text.Trim('^');
        }

        // Strip non-printable control characters
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (!char.IsControl(c))
                sb.Append(c);
        }

        string cleaned = sb.ToString().Trim();
        if (!allowParagraphBreaks && cleaned.Length > 96)
            cleaned = cleaned.Substring(0, 96).TrimEnd();
        return cleaned;
    }

    private static bool TrySanitizeMailAttachmentId(string? rawItemQualifiedId, out string safeQualifiedId)
    {
        safeQualifiedId = string.Empty;
        if (string.IsNullOrWhiteSpace(rawItemQualifiedId))
            return false;

        string candidate = rawItemQualifiedId.Trim();
        // Reject any whitespace or mail-syntax characters (prevents "%item id (O)395 999 %%" argument injection)
        for (int i = 0; i < candidate.Length; i++)
        {
            char c = candidate[i];
            if (char.IsWhiteSpace(c) || c is '%' or '^' or '[' or ']' or '#' or '$' or '"')
                return false;
        }

        if (!ItemRegistry.IsQualifiedItemId(candidate))
            return false;
        if (!candidate.StartsWith("(O)", StringComparison.Ordinal))
            return false;
        if (BlockedMailAttachmentIds.Contains(candidate))
            return false;
        if (!ItemRegistry.Exists(candidate))
            return false;

        var data = ItemRegistry.GetData(candidate);
        if (data == null || data.IsErrorItem)
            return false;
        if (!string.IsNullOrWhiteSpace(data.ObjectType)
            && !AllowedMailAttachmentTypes.Contains(data.ObjectType))
        {
            return false;
        }

        safeQualifiedId = candidate;
        return true;
    }

    public void ScheduleSingleSleepoverLetter(string npcName, long hostFarmerId, MultiplayerSyncService? syncService)
    {
        if (!Context.IsMainPlayer || ModEntry.Config?.EnableSleepoverCoffeeLetter == false || string.IsNullOrWhiteSpace(npcName))
            return;

        NPC? npc = Game1.getCharacterFromName(npcName);
        string displayName = npc?.displayName ?? npcName;
        string safeNpc = SanitizeId(npcName);
        string mailId = $"ValleyBuddies_Sleepover_{safeNpc}_Y{Game1.year}_{Game1.currentSeason}_D{Game1.dayOfMonth}";

        // Fix repeatability: remove mailId from mailReceived cache so the letter can be sent again each sleepover
        var host = Game1.GetPlayer(hostFarmerId, onlyOnline: false) ?? Game1.player;
        if (host.mailReceived.Contains(mailId))
            host.mailReceived.Remove(mailId);
        // Also clear from mailForTomorrow to avoid duplicate queuing
        host.mailForTomorrow.RemoveWhere(m => m == mailId || m == mailId + "%&NL&%");

        // Invalidate cache so the new letter body is picked up fresh
        _helper.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.IsEquivalentTo("Data/Mail"));

        string body = BuildSleepoverCoffeeLetter(npcName, displayName);
        RegisterAndScheduleLetter(mailId, body, hostFarmerId, syncService);
    }

    public void ScheduleMorningSleepoverLetters(
        IReadOnlyDictionary<string, long> sleepoverGuests,
        MultiplayerSyncService? syncService)
    {
        if (!Context.IsMainPlayer || ModEntry.Config?.EnableSleepoverCoffeeLetter == false || sleepoverGuests == null || sleepoverGuests.Count == 0)
            return;

        foreach (var kvp in sleepoverGuests)
            ScheduleSingleSleepoverLetter(kvp.Key, kvp.Value, syncService);
    }

    public void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (_mailEntries.Count == 0) return;
        if (e.NameWithoutLocale.IsEquivalentTo("Data/Mail"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                foreach (var kvp in _mailEntries)
                    data[kvp.Key] = kvp.Value;
            });
        }
    }

    private void InvalidateLocalizedMailCache()
    {
        _helper.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.IsEquivalentTo("Data/Mail"));
    }

    private static string SanitizeId(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "Friend";
        Span<char> buf = raw.Length <= 256 ? stackalloc char[raw.Length] : new char[raw.Length];
        int len = 0;
        foreach (char c in raw)
            if (char.IsLetterOrDigit(c) || c == '_') buf[len++] = c;
        return len > 0 ? new string(buf[..len]) : "Friend";
    }

    private static string BuildSleepoverCoffeeLetter(string npcName, string displayName)
    {
        string safeKey = SanitizeId(npcName).ToLowerInvariant();
        string key = $"mail.sleepover.{safeKey}";
        string letterTemplate = I18n.Get(key, new { npcName = displayName });
        if (letterTemplate == key)
        {
            letterTemplate = I18n.Get("mail.sleepover.default", new { npcName = displayName });
        }
        string personalized = letterTemplate.Replace("{{npcName}}", displayName);
        string titleTemplate = I18n.Get("mail.sleepover.title", new { npcName = displayName });
        string title = titleTemplate.Replace("{{npcName}}", displayName);

        return $"{personalized}%item id (O)395 1 %%[#]{title}";
    }
}
