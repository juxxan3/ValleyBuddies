namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

/// <summary>
/// Spontaneous Love &amp; Close-Friendship Letters (v6.6.0).
/// Host-authoritative: periodically schedules warm localized letters with a small thematic gift
/// from spouses, roommates, or close friends (7+ hearts, non-children) via DynamicMailService.
/// </summary>
public sealed class SpontaneousLetterService
{
    public static SpontaneousLetterService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.SpontaneousLetters";
    private const int MinDaysBetweenLetters = 10;
    private const int FirstLetterMinTotalDays = 14;
    private const double DailyTriggerChance = 0.35;

    private static readonly string[] SafeThematicGifts =
    {
        "(O)395", // Coffee
        "(O)223", // Cookie
        "(O)614", // Green Tea
        "(O)402", // Sweet Pea
        "(O)80",  // Quartz
        "(O)421"  // Sunflower
    };

    private sealed class SpontaneousLetterSaveData
    {
        public Dictionary<long, int> LastLetterTotalDayByFarmer { get; set; } = new();
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private SpontaneousLetterSaveData _saveData = new();

    private SpontaneousLetterService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        _saveData = new SpontaneousLetterSaveData();
        if (_helper == null || !Context.IsMainPlayer) return;

        try
        {
            var loaded = _helper.Data.ReadSaveData<SpontaneousLetterSaveData>(SaveDataKey);
            if (loaded?.LastLetterTotalDayByFarmer != null)
            {
                _saveData = loaded;
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpontaneousLetters] Failed to load save data: {ex.Message}", LogLevel.Trace);
        }
    }

    public void ResetAll()
    {
        _saveData = new SpontaneousLetterSaveData();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        // Purely morning-scheduled via DynamicMailService; no active runtime ticks to cancel.
        _ = cfg;
    }

    public void OnDayStarted()
    {
        if (!Context.IsMainPlayer) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableSpontaneousLetters == false) return;
        if (Utility.isFestivalDay() || Game1.weddingToday) return;
        if (DynamicMailService.Instance == null) return;

        int totalDays = Game1.Date.TotalDays;
        bool dirty = false;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null) continue;

            long fid = farmer.UniqueMultiplayerID;
            bool hasPrevious = _saveData.LastLetterTotalDayByFarmer.TryGetValue(fid, out int lastDay) && lastDay >= 0;

            if (hasPrevious)
            {
                if (totalDays - lastDay < MinDaysBetweenLetters)
                    continue;
            }
            else if (totalDays < FirstLetterMinTotalDays)
            {
                continue;
            }

            if (Game1.random.NextDouble() >= DailyTriggerChance)
                continue;

            NPC? sender = PickLetterSender(farmer);
            if (sender == null) continue;

            if (QueueSpontaneousLetter(farmer, sender, out _))
            {
                _saveData.LastLetterTotalDayByFarmer[fid] = totalDays;
                dirty = true;
            }
        }

        if (dirty)
        {
            Save();
        }
    }

    public bool TryQueueTestLetter(string? npcNameArg, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady)
        {
            report = "Load a save first.";
            return false;
        }

        if (!Context.IsMainPlayer)
        {
            report = "Only the Host can schedule dynamic mail letters.";
            return false;
        }

        if (DynamicMailService.Instance == null)
        {
            report = "DynamicMailService is not initialized.";
            return false;
        }

        Farmer farmer = Game1.player;
        NPC? sender = null;

        if (!string.IsNullOrWhiteSpace(npcNameArg))
        {
            sender = Game1.getCharacterFromName(npcNameArg.Trim());
            if (sender == null)
            {
                report = $"NPC '{npcNameArg}' was not found.";
                return false;
            }
        }
        else
        {
            sender = PickLetterSender(farmer);
            if (sender == null && !string.IsNullOrWhiteSpace(farmer.spouse))
                sender = Game1.getCharacterFromName(farmer.spouse);
            if (sender == null)
            {
                sender = farmer.friendshipData.Keys
                    .Select(k => Game1.getCharacterFromName(k))
                    .FirstOrDefault(n => n != null && !n.IsInvisible && n.Age != NPC.child
                        && !GrownChildren.GrownChildRegistryService.Instance.IsLivingOnPlayerFarm(n)
                        && !GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(n));
            }
        }

        if (sender == null)
        {
            report = "No eligible adult NPC found to send a letter.";
            return false;
        }

        if (!QueueSpontaneousLetter(farmer, sender, out string summary))
        {
            report = $"Failed to schedule letter from {sender.Name}.";
            return false;
        }

        report = summary;
        return true;
    }

    private static NPC? PickLetterSender(Farmer farmer)
    {
        NPC? spouseNpc = null;
        if (farmer.isMarriedOrRoommates() && !string.IsNullOrWhiteSpace(farmer.spouse))
        {
            var candidate = Game1.getCharacterFromName(farmer.spouse);
            if (candidate != null && !candidate.IsInvisible && candidate.Age != NPC.child)
                spouseNpc = candidate;
        }

        // 50% preference for spouse/roommate if married
        if (spouseNpc != null && Game1.random.NextDouble() < 0.50)
        {
            return spouseNpc;
        }

        var closeFriends = new List<NPC>();
        foreach (var kvp in farmer.friendshipData.Pairs)
        {
            if (kvp.Value == null) continue;
            if (kvp.Value.Points / 250 < 7) continue;

            var npc = Game1.getCharacterFromName(kvp.Key);
            if (npc == null || npc.IsInvisible || npc.Age == NPC.child) continue;
            if (GrownChildren.GrownChildRegistryService.Instance.IsLivingOnPlayerFarm(npc)
                || GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(npc)) continue;
            if (spouseNpc != null && string.Equals(npc.Name, spouseNpc.Name, StringComparison.OrdinalIgnoreCase)) continue;

            closeFriends.Add(npc);
        }

        if (closeFriends.Count > 0)
        {
            return closeFriends[Game1.random.Next(closeFriends.Count)];
        }

        return spouseNpc;
    }

    private static bool QueueSpontaneousLetter(Farmer farmer, NPC sender, out string summary)
    {
        summary = string.Empty;
        if (DynamicMailService.Instance == null || farmer == null || sender == null)
            return false;

        bool hasFs = farmer.friendshipData.TryGetValue(sender.Name, out var fs);
        bool isRoommate = hasFs && fs != null && fs.IsRoommate();
        bool isSpouse = string.Equals(farmer.spouse, sender.Name, StringComparison.OrdinalIgnoreCase)
            || (hasFs && fs != null && fs.IsMarried());
        bool isDating = hasFs && fs != null && fs.IsDating();

        string category;
        int variant;
        if (isRoommate)
        {
            category = "roommate";
            variant = Game1.random.Next(1, 3); // 1..2
        }
        else if (isSpouse || isDating)
        {
            category = "romantic";
            variant = Game1.random.Next(1, 5); // 1..4
        }
        else
        {
            category = "friend";
            variant = Game1.random.Next(1, 5); // 1..4
        }

        string playerName = farmer.displayName ?? farmer.Name;
        string npcDisplay = sender.displayName ?? sender.Name;
        string farmName = Game1.MasterPlayer?.farmName?.Value ?? farmer.farmName?.Value ?? "Stardew";

        var tokens = new
        {
            playerName,
            npcName = npcDisplay,
            farmName
        };

        string title = I18n.Get($"letter.spontaneous.{category}.title.v{variant}", tokens);
        string body = I18n.Get($"letter.spontaneous.{category}.body.v{variant}", tokens);
        string giftId = PickThematicGift(sender.Name);

        DynamicMailService.Instance.QueueLetter(
            sender.Name,
            title,
            body,
            giftId,
            farmer.UniqueMultiplayerID,
            ModEntry.MultiplayerSync);

        summary = $"Queued {category} spontaneous letter (v{variant}) from {sender.Name} with gift {giftId} for {playerName}'s mailbox tomorrow.";
        return true;
    }

    private static string PickThematicGift(string npcName)
    {
        if (npcName.Equals("Harvey", StringComparison.OrdinalIgnoreCase) || npcName.Equals("Sebastian", StringComparison.OrdinalIgnoreCase))
            return "(O)395"; // Coffee
        if (npcName.Equals("Caroline", StringComparison.OrdinalIgnoreCase) || npcName.Equals("Lewis", StringComparison.OrdinalIgnoreCase))
            return "(O)614"; // Green Tea
        if (npcName.Equals("Haley", StringComparison.OrdinalIgnoreCase))
            return "(O)421"; // Sunflower
        if (npcName.Equals("Abigail", StringComparison.OrdinalIgnoreCase) || npcName.Equals("Emily", StringComparison.OrdinalIgnoreCase))
            return "(O)80"; // Quartz
        if (npcName.Equals("Evelyn", StringComparison.OrdinalIgnoreCase) || npcName.Equals("Penny", StringComparison.OrdinalIgnoreCase))
            return "(O)223"; // Cookie
        if (npcName.Equals("Sandy", StringComparison.OrdinalIgnoreCase) || npcName.Equals("Leah", StringComparison.OrdinalIgnoreCase))
            return "(O)402"; // Sweet Pea

        return SafeThematicGifts[Game1.random.Next(SafeThematicGifts.Length)];
    }

    private void Save()
    {
        if (_helper == null || !Context.IsMainPlayer) return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _saveData);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpontaneousLetters] Failed to save data: {ex.Message}", LogLevel.Trace);
        }
    }
}
