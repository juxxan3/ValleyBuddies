namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// Allows villagers at 4+ hearts to spot the farmer passing by, call out "Wait!",
/// walk over physically, and gift a genuine un-donated Museum artifact/mineral they found,
/// while honoring a real multi-day save-persisted cooldown (default 4 days).
/// Host-authoritative and Co-op safe.
/// </summary>
public sealed class MissingMuseumGiftService
{
    public static MissingMuseumGiftService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.MissingMuseumGifts";
    private const float ScanMinTiles = 2.3f;
    private const float ScanMaxTiles = 9.5f;
    private const ulong RetryMissCooldownTicks = 1800UL; // ~30s real time (~3 in-game minutes)
    private const ulong WalkWatchdogTicks = 360UL;       // 6s watchdog

    public sealed class MissingMuseumGiftSaveState
    {
        public Dictionary<long, int> LastGiftTotalDaysByFarmer { get; set; } = new();
    }

    private sealed class ActiveMuseumGiftWalk
    {
        public string NpcName { get; set; } = string.Empty;
        public long FarmerId { get; set; }
        public string LocationName { get; set; } = string.Empty;
        public string QualifiedItemId { get; set; } = string.Empty;
        public ulong TimeoutTick { get; set; }
        public NpcJob ScratchJob { get; set; } = new();
    }

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private MissingMuseumGiftSaveState _saveState = new();

    private readonly HashSet<long> _giftedFarmerIdsToday = new();
    private readonly Dictionary<long, ulong> _farmerNextScanTick = new();
    private readonly Dictionary<string, ActiveMuseumGiftWalk> _activeWalks = new(StringComparer.OrdinalIgnoreCase);

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void LoadFromSave(IModHelper? helper = null)
    {
        if (helper != null) _helper = helper;
        _saveState = new MissingMuseumGiftSaveState();
        ResetDaily();

        if (!Context.IsMainPlayer || _helper == null) return;
        try
        {
            var loaded = _helper.Data.ReadSaveData<MissingMuseumGiftSaveState>(SaveDataKey);
            if (loaded != null)
            {
                loaded.LastGiftTotalDaysByFarmer ??= new Dictionary<long, int>();
                _saveState = loaded;
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[MissingMuseumGifts] Could not load save data: {ex.Message}", LogLevel.Trace);
        }
    }

    public void SaveToDisk()
    {
        if (!Context.IsMainPlayer || _helper == null) return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _saveState);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[MissingMuseumGifts] Could not write save data: {ex.Message}", LogLevel.Trace);
        }
    }

    public void ResetDaily()
    {
        AbortAllActiveWalksAndResume();
        _giftedFarmerIdsToday.Clear();
        _farmerNextScanTick.Clear();
    }

    public void ResetAll()
    {
        ResetDaily();
        _saveState = new MissingMuseumGiftSaveState();
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableMissingMuseumGifts))
        {
            AbortAllActiveWalksAndResume();
        }
    }

    public bool IsNpcWalkingForMuseumGift(string? npcName)
        => !string.IsNullOrWhiteSpace(npcName) && _activeWalks.ContainsKey(npcName);

    private void AbortAllActiveWalksAndResume()
    {
        foreach (var walk in _activeWalks.Values.ToList())
        {
            var npc = Game1.getCharacterFromName(walk.NpcName);
            if (npc != null)
            {
                npc.controller = null;
                npc.Halt();
                npc.farmerPassesThrough = false;
                NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
            }
        }
        _activeWalks.Clear();
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer) return;

        var cfg = ModEntry.Config;
        if (cfg?.EnableMod == false || cfg?.EnableMissingMuseumGifts == false)
        {
            if (_activeWalks.Count > 0) AbortAllActiveWalksAndResume();
            return;
        }

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
        {
            if (_activeWalks.Count > 0) AbortAllActiveWalksAndResume();
            return;
        }

        AdvanceActiveWalks(gameTick);

        if (gameTick % 60 != 0) return;

        int cooldownDays = Math.Clamp(cfg?.MissingMuseumGiftCooldownDays ?? 4, 1, 14);
        int chancePercent = Math.Clamp(cfg?.MissingMuseumGiftChancePercent ?? 25, 0, 100);
        if (chancePercent <= 0) return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer?.currentLocation == null || Air.Flight.FlightHost.IsFlying(farmer)) continue;
            // v9.5.0 (S-06): Umbra maps stay silent until Eternal Dawn
            if (UmbraPreDawnGate.IsSuppressedLocation(farmer.currentLocation)) continue;
            if (!IsLocationEligible(farmer.currentLocation)) continue;
            if (_giftedFarmerIdsToday.Contains(farmer.UniqueMultiplayerID)) continue;
            if (_activeWalks.Values.Any(w => w.FarmerId == farmer.UniqueMultiplayerID)) continue;

            if (_farmerNextScanTick.TryGetValue(farmer.UniqueMultiplayerID, out ulong nextAllowed) && gameTick < nextAllowed)
                continue;

            if (_saveState.LastGiftTotalDaysByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out int lastTotalDays))
            {
                if (Game1.Date.TotalDays - lastTotalDays < cooldownDays)
                    continue;
            }

            NPC? candidate = FindEligibleVillager(farmer);
            if (candidate == null || UmbraPreDawnGate.IsSuppressedNpc(candidate)) continue;

            if (Game1.random.Next(100) >= chancePercent)
            {
                _farmerNextScanTick[farmer.UniqueMultiplayerID] = gameTick + RetryMissCooldownTicks;
                continue;
            }

            List<string> missingIds = CollectMissingMuseumQualifiedIds(farmer);
            if (missingIds.Count == 0)
            {
                _farmerNextScanTick[farmer.UniqueMultiplayerID] = gameTick + RetryMissCooldownTicks;
                continue;
            }

            string pickedQid = SelectWeightedMuseumItem(missingIds);
            StartMuseumGiftApproach(candidate, farmer, pickedQid, gameTick);
            _farmerNextScanTick[farmer.UniqueMultiplayerID] = gameTick + RetryMissCooldownTicks;
        }
    }

    public bool TryTriggerTestMuseumGift(string? npcName, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in-game to run vb_test_museum_gift.";
            return false;
        }
        if (!Context.IsMainPlayer)
        {
            report = "Only the multiplayer Host can run vb_test_museum_gift.";
            return false;
        }

        Farmer farmer = Game1.player;
        GameLocation loc = farmer.currentLocation;

        List<string> missingIds = CollectMissingMuseumQualifiedIds(farmer);
        if (missingIds.Count == 0)
        {
            report = "Museum has 0 missing donatable items (or every remaining item is already in your inventory).";
            return false;
        }

        NPC? target = !string.IsNullOrWhiteSpace(npcName) ? Game1.getCharacterFromName(npcName) : null;
        if (target == null)
        {
            target = loc.characters
                .Where(c => c != null && c.IsVillager && !c.IsInvisible && !c.isSleeping.Value && !string.IsNullOrWhiteSpace(c.Name))
                .OrderBy(c => Vector2.DistanceSquared(c.Tile, farmer.Tile))
                .FirstOrDefault();
        }
        else if (target.currentLocation != loc)
        {
            report = $"Villager '{target.Name}' is currently in '{target.currentLocation?.NameOrUniqueName ?? "?"}', not '{loc.NameOrUniqueName}'. Move to the same map or omit npcName.";
            return false;
        }

        if (target == null)
        {
            report = $"No eligible villager found near you in '{loc.NameOrUniqueName}'.";
            return false;
        }

        string pickedQid = SelectWeightedMuseumItem(missingIds);
        Item? preview = ItemRegistry.Create(pickedQid, 1, allowNull: true);
        StartMuseumGiftApproach(target, farmer, pickedQid, ModEntry.CurrentTick);

        report = $"Triggered museum gift walk for {target.Name} carrying {preview?.DisplayName ?? pickedQid} ({pickedQid}). Remaining missing museum items not in bag: {missingIds.Count}.";
        return true;
    }

    private static bool IsLocationEligible(GameLocation loc)
    {
        if (loc == null || loc.currentEvent != null) return false;
        if (loc is FarmHouse || loc is MineShaft || loc is VolcanoDungeon) return false;

        string name = loc.NameOrUniqueName;
        if (name.Contains("Cabin", StringComparison.OrdinalIgnoreCase)
            || name.Contains("UndergroundMine", StringComparison.OrdinalIgnoreCase)
            || name.Contains("SkullCave", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Volcano", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (loc.IsOutdoors) return true;

        return name is "Saloon" or "SeedShop" or "CommunityCenter" or "Blacksmith" or "FishShop"
            or "AnimalShop" or "ArchaeologyHouse" or "Hospital" or "HarveyRoom"
            or "Town" or "ScienceHouse" or "WizardHouse";
    }

    private NPC? FindEligibleVillager(Farmer farmer)
    {
        var loc = farmer.currentLocation;
        if (loc?.characters == null || loc.currentEvent != null) return null;

        float minSq = ScanMinTiles * ScanMinTiles;
        float maxSq = ScanMaxTiles * ScanMaxTiles;
        NPC? best = null;
        float bestSq = float.MaxValue;

        foreach (NPC npc in loc.characters)
        {
            if (npc == null || !npc.IsVillager || npc.isSleeping.Value || npc.IsInvisible) continue;
            if (string.IsNullOrWhiteSpace(npc.Name)) continue;
            if (_activeWalks.ContainsKey(npc.Name)) continue;
            if (farmer.getFriendshipHeartLevelForNPC(npc.Name) < 4) continue;
            if (ShopDutyDetector.IsShopkeeperOnDuty(npc, loc)) continue;
            if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)) continue;
            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)) continue;
            if (LivingEventManager.Instance.IsNpcWalkingInApproach(npc.Name)) continue;
            if (LivingTownPerformancesService.Instance.IsNpcPerforming(npc.Name)) continue;
            if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(npc.Name)) continue;
            if (ValleyGossipService.Instance.IsNpcInActiveGossip(npc.Name)) continue;
            if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(npc.Name)) continue;
            if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npc.Name, out bool isManaged) || isManaged) continue;
            if (NpcActionExecutor.Instance.IsSpouseInHomeRoutine(npc.Name)) continue;

            float dSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
            if (dSq >= minSq && dSq <= maxSq && dSq < bestSq)
            {
                bestSq = dSq;
                best = npc;
            }
        }

        return best;
    }

    private static List<string> CollectMissingMuseumQualifiedIds(Farmer farmer)
    {
        var result = new List<string>();
        var museum = Game1.getLocationFromName("ArchaeologyHouse") as LibraryMuseum;
        if (museum == null || Game1.objectData == null)
            return result;

        var playerItemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (farmer.Items != null)
        {
            foreach (var invItem in farmer.Items)
            {
                if (invItem == null) continue;
                if (!string.IsNullOrEmpty(invItem.ItemId)) playerItemIds.Add(invItem.ItemId);
                if (!string.IsNullOrEmpty(invItem.QualifiedItemId)) playerItemIds.Add(invItem.QualifiedItemId);
            }
        }

        foreach (var kv in Game1.objectData)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
            if (kv.Key == "74") continue; // Exclude Prismatic Shard
            if (kv.Value.Type is not ("Arch" or "Minerals")) continue;

            string qid = kv.Key.StartsWith("(O)", StringComparison.OrdinalIgnoreCase) ? kv.Key : "(O)" + kv.Key;
            if (qid.Equals("(O)74", StringComparison.OrdinalIgnoreCase)) continue;

            Item? candidate = null;
            try { candidate = ItemRegistry.Create(qid, 1, allowNull: true); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            if (candidate == null) continue;

            bool suitable = false;
            try { suitable = museum.isItemSuitableForDonation(candidate); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            if (!suitable) continue;

            bool alreadyDonated = false;
            try { alreadyDonated = LibraryMuseum.HasDonatedArtifact(candidate.ItemId); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            if (alreadyDonated) continue;

            if (playerItemIds.Contains(candidate.ItemId) || playerItemIds.Contains(candidate.QualifiedItemId))
                continue;

            result.Add(candidate.QualifiedItemId);
        }

        return result;
    }

    private static string SelectWeightedMuseumItem(List<string> missingQids)
    {
        var arch = new List<string>();
        var minerals = new List<string>();

        foreach (string qid in missingQids)
        {
            string rawId = qid.StartsWith("(O)", StringComparison.OrdinalIgnoreCase) ? qid[3..] : qid;
            if (Game1.objectData.TryGetValue(rawId, out var data) && string.Equals(data?.Type, "Arch", StringComparison.OrdinalIgnoreCase))
                arch.Add(qid);
            else
                minerals.Add(qid);
        }

        if (arch.Count > 0 && minerals.Count > 0)
        {
            var pool = Game1.random.NextDouble() < 0.60 ? arch : minerals;
            return pool[Game1.random.Next(pool.Count)];
        }

        return missingQids[Game1.random.Next(missingQids.Count)];
    }

    private void StartMuseumGiftApproach(NPC npc, Farmer farmer, string qualifiedItemId, ulong gameTick)
    {
        NpcScheduleResumeService.Instance.CancelForNpc(npc.Name);

        npc.controller = null;
        npc.Halt();
        npc.farmerPassesThrough = true;
        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(16); // '!'

        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        int waitVar = Game1.random.Next(1, 4);
        string waitText = I18n.Get($"museum_gift.wait.v{waitVar}", new { playerName = pName, npcName = npc.displayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, waitText, 3000);
        BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 3000, isPrioritySpeech: true);

        _activeWalks[npc.Name] = new ActiveMuseumGiftWalk
        {
            NpcName = npc.Name,
            FarmerId = farmer.UniqueMultiplayerID,
            LocationName = npc.currentLocation.NameOrUniqueName,
            QualifiedItemId = qualifiedItemId,
            TimeoutTick = gameTick + WalkWatchdogTicks,
            ScratchJob = new NpcJob
            {
                NpcName = npc.Name,
                Kind = JobKind.ComeHere,
                FarmerId = farmer.UniqueMultiplayerID,
                FarmerName = farmer.Name ?? "Farmer",
                CreatedTick = unchecked((int)gameTick)
            }
        };
    }

    private void AdvanceActiveWalks(ulong gameTick)
    {
        foreach (var kv in _activeWalks.ToList())
        {
            var walk = kv.Value;
            var npc = Game1.getCharacterFromName(walk.NpcName);
            var farmer = Game1.GetPlayer(walk.FarmerId, onlyOnline: true);

            // whoever has taken off is not there any more, though their place on the map is kept
            if (npc == null || farmer == null || npc.currentLocation == null || farmer.currentLocation == null || Air.Flight.FlightHost.IsFlying(farmer)
                || npc.currentLocation != farmer.currentLocation
                || !string.Equals(npc.currentLocation.NameOrUniqueName, walk.LocationName, StringComparison.OrdinalIgnoreCase))
            {
                if (npc != null)
                {
                    npc.controller = null;
                    npc.Halt();
                    npc.farmerPassesThrough = false;
                    NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
                }
                _activeWalks.Remove(kv.Key);
                continue;
            }

            if (npc.currentLocation.currentEvent != null)
            {
                npc.controller = null;
                npc.Halt();
                npc.farmerPassesThrough = false;
                NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 20UL);
                _activeWalks.Remove(kv.Key);
                continue;
            }

            float dist = Vector2.Distance(npc.Tile, farmer.Tile);
            if (dist <= 2.3f)
            {
                npc.controller = null;
                npc.Halt();
                DeliverMuseumGiftAndDialogue(npc, farmer, walk.QualifiedItemId);
                _activeWalks.Remove(kv.Key);
                continue;
            }

            if (gameTick >= walk.TimeoutTick)
            {
                npc.controller = null;
                npc.Halt();
                if (dist <= 4.5f)
                {
                    DeliverMuseumGiftAndDialogue(npc, farmer, walk.QualifiedItemId);
                }
                else
                {
                    npc.farmerPassesThrough = false;
                    NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
                }
                _activeWalks.Remove(kv.Key);
                continue;
            }

            if (gameTick % 10 == 0)
            {
                Point standTile = NpcActionExecutor.GetAdjacentWalkableTile(npc.currentLocation, farmer.TilePoint, npc.TilePoint, npc);
                NpcActionExecutor.MoveTowardsInternal(walk.ScratchJob, npc, npc.currentLocation, standTile, gameTick);
            }
        }
    }

    private void DeliverMuseumGiftAndDialogue(NPC npc, Farmer farmer, string qualifiedItemId)
    {
        Item? giftItem = SafeItemResolver.TryCreateValidItem(qualifiedItemId);
        if (giftItem == null)
        {
            npc.farmerPassesThrough = false;
            NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
            return;
        }

        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(8); // '?'

        var loc = npc.currentLocation;
        LivingVisualFxService.SpawnPetalShower(loc, (npc.Position + farmer.Position) / 2f, greenLeaves: false);
        if (!LivingVisualFxService.PlaySafeSound(loc, "shiny4"))
            LivingVisualFxService.PlaySafeSound(loc, "getNewSpecialItem");

        if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            NpcActionExecutor.GiveItemToFarmerDirectly(farmer, giftItem);
        else
            ModEntry.MultiplayerSync?.SendSpouseGift(farmer.UniqueMultiplayerID, giftItem.QualifiedItemId, giftItem.Stack, npc.Name);

        try { farmer.changeFriendship(15, npc); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        _giftedFarmerIdsToday.Add(farmer.UniqueMultiplayerID);
        _saveState.LastGiftTotalDaysByFarmer[farmer.UniqueMultiplayerID] = Game1.Date.TotalDays;
        SaveToDisk();

        string lower = npc.Name.ToLowerInvariant();
        string lineKey = lower is "abigail" or "penny" or "maru" or "clint" or "linus" or "willy" or "sebastian" or "haley" or "sophia"
            ? $"museum_gift.dialogue.{lower}"
            : $"museum_gift.dialogue.generic.v{Game1.random.Next(1, 6)}";

        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        string text = I18n.Get(lineKey, new { playerName = pName, npcName = npc.displayName, itemName = giftItem.DisplayName });

        if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
        {
            try
            {
                if (npc.Portrait != null && !Game1.eventUp)
                {
                    string emotionTag = npc.Portrait.Height >= 128 ? "$h" : "$0";
                    LivingEvents.PortraitDialogueHelper.ShowPortraitDialogue(npc, text, emotionTag);
                }
                else
                {
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, 5500);
                }
            }
            catch
            {
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, 5500);
            }
        }
        else
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, 5500);
            ModEntry.MultiplayerSync?.SendPrivateNotice(farmer.UniqueMultiplayerID, $"{npc.displayName}: {text}", isError: false, hudType: HUDMessage.achievement_type);
        }

        // Obligatorio: restaurar la rutina vanilla apenas el jugador cierre el diálogo
        NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc);
    }
}
