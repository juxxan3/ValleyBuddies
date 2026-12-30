namespace ValleyBuddies.Systems.LivingEvents;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

public sealed class WorldReactionsSaveData
{
    public int LastGlobalMilestoneDay { get; set; } = -999;
    public Dictionary<string, int> LastHatCommentDayByKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> LastMilestoneSeasonByKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Living World Reactions (v6.0.0):
/// 5 balanced reactive world systems: notable hats/costumes, post-festival gossip,
/// real valley milestones, Friday Night Saloon buzz, and thunderstorm lightning startles.
/// Host-only authority, unified ModEntry.CurrentTick clock, BubbleBreathingDirector compliant.
/// </summary>
public sealed class ValleyWorldReactionsService
{
    public static ValleyWorldReactionsService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.WorldReactionsHistory";
    private const ulong ProximityScanIntervalTicks = 120UL;   // 2s
    private const ulong SaloonScanIntervalTicks = 5400UL;     // 90s
    private const ulong LightningScanIntervalTicks = 900UL;   // 15s
    private const ulong LightningCooldownTicks = 10800UL;     // 3 min
    private const float PassByRadiusTiles = 4.5f;

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private WorldReactionsSaveData _saveData = new();

    // Daily volatile counters
    private int _hatReactionsToday;
    private int _festivalCommentsToday;
    private int _saloonMomentsToday;
    private readonly HashSet<string> _festivalNpcsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _saloonNpcsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _startledCompanionsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _npcPassCheckCooldownUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<NPC> _reusableNearbyNpcs = new(16);
    private ulong _lastLightningStartleTick;

    // v6.1.0 Sparks of Life daily anti-spam state
    private bool _didBirthdayReminderToday;
    private bool _didShopCommentToday;
    private readonly HashSet<string> _pettedCompanionsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<long> _eatReactedFarmersToday = new();
    private readonly Dictionary<long, (string ShopName, ulong EnterTick)> _shopEntryByFarmer = new();
    private readonly HashSet<long> _shopRolledForCurrentVisit = new();

    private ValleyWorldReactionsService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        ResetDaily();
        if (_helper != null && Context.IsMainPlayer)
        {
            try
            {
                _saveData = _helper.Data.ReadSaveData<WorldReactionsSaveData>(SaveDataKey) ?? new WorldReactionsSaveData();
                _saveData.LastHatCommentDayByKey = new Dictionary<string, int>(
                    _saveData.LastHatCommentDayByKey ?? new Dictionary<string, int>(),
                    StringComparer.OrdinalIgnoreCase);
                _saveData.LastMilestoneSeasonByKey = new Dictionary<string, string>(
                    _saveData.LastMilestoneSeasonByKey ?? new Dictionary<string, string>(),
                    StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                _saveData = new WorldReactionsSaveData();
            }
        }
        else
        {
            _saveData = new WorldReactionsSaveData();
        }
    }

    private void SaveHistory()
    {
        if (_helper != null && Context.IsMainPlayer && Context.IsWorldReady)
        {
            try
            {
                _helper.Data.WriteSaveData(SaveDataKey, _saveData);
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[WorldReactions] Save failed: {ex.Message}", LogLevel.Warn);
            }
        }
    }

    public void ResetDaily()
    {
        _hatReactionsToday = 0;
        _festivalCommentsToday = 0;
        _saloonMomentsToday = 0;
        _festivalNpcsToday.Clear();
        _saloonNpcsToday.Clear();
        _startledCompanionsToday.Clear();
        _npcPassCheckCooldownUntil.Clear();
        _lastLightningStartleTick = 0UL;
        _didBirthdayReminderToday = false;
        _didShopCommentToday = false;
        _pettedCompanionsToday.Clear();
        _eatReactedFarmersToday.Clear();
        _shopEntryByFarmer.Clear();
        _shopRolledForCurrentVisit.Clear();
    }

    public void ResetAll()
    {
        ResetDaily();
        _saveData = new WorldReactionsSaveData();
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableLivingWorldReactions || cfg.QuietPhotoMode))
        {
            _npcPassCheckCooldownUntil.Clear();
            _shopEntryByFarmer.Clear();
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.paused) return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableLivingWorldReactions == false || ModEntry.Config?.QuietPhotoMode == true) return;
        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp) return;
        if (Game1.CurrentEvent != null && !Game1.CurrentEvent.isWedding) return;

        // 0. Eating reaction check (every 15 ticks / 0.25s for snappy response while eating)
        if (gameTick % 15 == 0)
        {
            TryTickEatingReactions(gameTick);
        }

        // 1. Lightning startle check (every 15s)
        if (gameTick % LightningScanIntervalTicks == 0)
        {
            TryTickLightningStartles(gameTick);
        }

        // 2. Friday Night Saloon buzz (every 90s)
        if (gameTick % SaloonScanIntervalTicks == 0)
        {
            TryTickFridaySaloonBuzz(gameTick);
        }

        // 3. Pass-by proximity reactions + Sparks of Life (every 2s)
        if (gameTick % ProximityScanIntervalTicks == 0)
        {
            TryTickSparksOfLife(gameTick);
            TryTickProximityReactions(gameTick);
        }
    }

    // ─────────────────── Idea 1, 2 & 3: Proximity Reactions ───────────────────

    private void TryTickProximityReactions(ulong gameTick)
    {
        int today = Game1.Date?.TotalDays ?? 0;
        string? postFestId = GetPostFestivalKey();
        List<string>? milestones = null;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || loc.currentEvent != null) continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc)) continue;

            string? hatCategory = DetectNotableHatCategory(farmer!);
            bool canHat = hatCategory != null && _hatReactionsToday < 1;
            bool canFest = postFestId != null && _festivalCommentsToday < 2;
            bool canMilestone = (_saveData.LastGlobalMilestoneDay < 0 || (today - _saveData.LastGlobalMilestoneDay) >= 3);

            if (!canHat && !canFest && !canMilestone)
                continue;

            _reusableNearbyNpcs.Clear();
            foreach (var n in loc.characters)
            {
                if (n == null || !n.IsVillager || n.IsInvisible || n.isSleeping.Value) continue;
                if (UmbraPreDawnGate.IsSuppressedNpc(n)) continue;
                if (Vector2.Distance(n.Tile, farmer!.Tile) > PassByRadiusTiles) continue;
                if (_npcPassCheckCooldownUntil.TryGetValue(n.Name, out ulong until) && gameTick < until) continue;
                if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(n.Name)) continue;
                if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(n.Name)) continue;
                if (ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.IsNpcInActiveSaloonChat(n.Name)) continue;
                if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(n.Name, out _)) continue;
                _reusableNearbyNpcs.Add(n);
            }

            if (_reusableNearbyNpcs.Count == 0) continue;

            // Randomize start index without sorting or allocating
            int startIdx = Game1.random.Next(_reusableNearbyNpcs.Count);
            for (int i = 0; i < _reusableNearbyNpcs.Count; i++)
            {
                var npc = _reusableNearbyNpcs[(startIdx + i) % _reusableNearbyNpcs.Count];
                if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
                    continue;

                // Prevent immediate re-rolls against the same NPC while passing by (30s cooldown)
                _npcPassCheckCooldownUntil[npc.Name] = gameTick + 1800UL;

                // Idea 1: Notable Hats (20%, max 1/day globally, 14d per NPC+hat)
                if (canHat && hatCategory != null)
                {
                    string hatKey = $"{npc.Name}|{hatCategory}";
                    bool npcCooling = _saveData.LastHatCommentDayByKey.TryGetValue(hatKey, out int lastHatDay) && (today - lastHatDay) < 14;
                    if (!npcCooling && Game1.random.NextDouble() < 0.20)
                    {
                        EmitHatReaction(npc, farmer!, loc, hatCategory, gameTick, recordHistory: true);
                        return;
                    }
                }

                // Idea 2: Post-Festival Gossip (25%, max 2/day globally)
                if (canFest && postFestId != null && !_festivalNpcsToday.Contains(npc.Name))
                {
                    if (Game1.random.NextDouble() < 0.25)
                    {
                        EmitPostFestivalReaction(npc, farmer!, loc, postFestId, gameTick, recordHistory: true);
                        return;
                    }
                }

                // Idea 3: Real Valley Milestones (15%, max 1 every 3 days globally, 1x per NPC+milestone per season)
                if (canMilestone)
                {
                    milestones ??= DetectCompletedMilestones();
                    if (milestones.Count > 0)
                    {
                        string curSeasonYear = ValleyPacingDirector.GetCurrentSeasonYearKey();
                        var eligible = milestones.Where(m =>
                            !_saveData.LastMilestoneSeasonByKey.TryGetValue($"{npc.Name}|{m}", out string? sy)
                            || !string.Equals(sy, curSeasonYear, StringComparison.OrdinalIgnoreCase)).ToList();

                        if (eligible.Count > 0 && Game1.random.NextDouble() < 0.15)
                        {
                            string pickedMilestone = eligible[Game1.random.Next(eligible.Count)];
                            EmitMilestoneReaction(npc, farmer!, loc, pickedMilestone, gameTick, recordHistory: true);
                            return;
                        }
                    }
                }
            }
        }
    }

    private void EmitHatReaction(NPC npc, Farmer farmer, GameLocation loc, string hatCategory, ulong gameTick, bool recordHistory)
    {
        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        string key = ResolveHatDialogueKey(npc, hatCategory);
        string line = I18n.Get(key, new { playerName = pName, npcName = npc.displayName });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(hatCategory == "trash" && npc.Name.Equals("Haley", StringComparison.OrdinalIgnoreCase) ? 16 : 32);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000);

        if (recordHistory)
        {
            _hatReactionsToday++;
            _saveData.LastHatCommentDayByKey[$"{npc.Name}|{hatCategory}"] = Game1.Date?.TotalDays ?? 0;
            SaveHistory();
        }
    }

    private void EmitPostFestivalReaction(NPC npc, Farmer farmer, GameLocation loc, string festId, ulong gameTick, bool recordHistory)
    {
        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        int variant = Game1.random.Next(1, 3);
        string key = $"world.festival.{festId}.v{variant}";
        string line = I18n.Get(key, new { playerName = pName, npcName = npc.displayName });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(32);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000);

        if (recordHistory)
        {
            _festivalCommentsToday++;
            _festivalNpcsToday.Add(npc.Name);
        }
    }

    private void EmitMilestoneReaction(NPC npc, Farmer farmer, GameLocation loc, string milestoneId, ulong gameTick, bool recordHistory)
    {
        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        int variant = Game1.random.Next(1, 3);
        string key = $"world.milestone.{milestoneId}.v{variant}";
        string line = I18n.Get(key, new { playerName = pName, npcName = npc.displayName });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(20);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4200);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4200);

        if (recordHistory)
        {
            _saveData.LastGlobalMilestoneDay = Game1.Date?.TotalDays ?? 0;
            _saveData.LastMilestoneSeasonByKey[$"{npc.Name}|{milestoneId}"] = ValleyPacingDirector.GetCurrentSeasonYearKey();
            SaveHistory();
        }
    }

    // ─────────────────── Idea 4: Friday Night Saloon Buzz ───────────────────

    private void TryTickFridaySaloonBuzz(ulong gameTick)
    {
        if (Game1.dayOfMonth % 7 != 5) return; // Only Fridays
        if (Game1.timeOfDay < 1800 || Game1.timeOfDay > 2200) return;
        if (_saloonMomentsToday >= 2) return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || !string.Equals(loc.Name, "Saloon", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.ShouldClaimSaloon(loc))
                continue;

            var candidate = loc.characters
                .Where(n => n != null && n.IsVillager && !n.IsInvisible && !n.isSleeping.Value
                    && !UmbraPreDawnGate.IsSuppressedNpc(n)
                    && n.Age != NPC.child
                    && !_saloonNpcsToday.Contains(n.Name)
                    && !ShopDutyDetector.IsShopkeeperOnDuty(n, loc)
                    && !AmbientTownBanterService.Instance.IsNpcInActiveBanter(n.Name)
                    && !LivingTownVignetteService.Instance.IsNpcInActiveVignette(n.Name)
                    && !ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.IsNpcInActiveSaloonChat(n.Name))
                .OrderBy(_ => Game1.random.Next())
                .FirstOrDefault();

            if (candidate == null) continue;
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, candidate, gameTick))
                continue;

            if (Game1.random.NextDouble() < 0.18)
            {
                EmitFridaySaloonBuzz(candidate, farmer!, loc, gameTick, recordHistory: true);
                return;
            }
        }
    }

    private void EmitFridaySaloonBuzz(NPC npc, Farmer farmer, GameLocation loc, ulong gameTick, bool recordHistory)
    {
        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        int variant = Game1.random.Next(1, 5);
        string key = $"world.saloon.friday.v{variant}";
        string line = I18n.Get(key, new { playerName = pName, npcName = npc.displayName });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        try { loc.playSound(Game1.random.NextDouble() < 0.5 ? "gulp" : "dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        npc.doEmote(Game1.random.NextDouble() < 0.5 ? 32 : 20);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3800);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3800);

        if (recordHistory)
        {
            _saloonMomentsToday++;
            _saloonNpcsToday.Add(npc.Name);
        }
    }

    // ─────────────────── Idea 5: Thunderstorm Lightning Startles ───────────────────

    private void TryTickLightningStartles(ulong gameTick)
    {
        if (_lastLightningStartleTick > 0 && gameTick < _lastLightningStartleTick + LightningCooldownTicks)
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || !LocationClimateHelper.IsLightningEffectively(loc))
                continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc))
                continue;

            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer!.UniqueMultiplayerID);
            if (follower == null || follower.currentLocation != loc || follower.isSleeping.Value)
                continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(follower))
                continue;
            if (_startledCompanionsToday.Contains(follower.Name))
                continue;
            if (Vector2.Distance(follower.Tile, farmer.Tile) > 8f)
                continue;
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, follower, gameTick))
                continue;

            if (Game1.random.NextDouble() < 0.18)
            {
                EmitLightningStartle(follower, farmer, loc, gameTick, recordHistory: true);
                return;
            }
        }
    }

    private void EmitLightningStartle(NPC npc, Farmer farmer, GameLocation loc, ulong gameTick, bool recordHistory)
    {
        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        string key = ResolveLightningDialogueKey(npc);
        string line = I18n.Get(key, new { playerName = pName, npcName = npc.displayName });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        npc.jumpWithoutSound(3.0f);
        npc.shake(260);
        npc.doEmote(16);
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3800);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3800);

        if (recordHistory)
        {
            _startledCompanionsToday.Add(npc.Name);
            _lastLightningStartleTick = gameTick;
        }
    }

    // ─────────────────── QA Console Test Trigger ───────────────────

    public bool TryTriggerTestReaction(string? kindArg, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded world to run vb_test_world_reaction.";
            return false;
        }

        string kind = (kindArg ?? string.Empty).Trim().ToLowerInvariant();
        if (kind is not ("hat" or "festival" or "milestone" or "saloon" or "lightning"))
        {
            report = "Usage: vb_test_world_reaction <hat|festival|milestone|saloon|lightning>";
            return false;
        }

        var farmer = Game1.player;
        var loc = farmer.currentLocation;
        NPC? npc = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID)
            ?? loc.characters
                .Where(c => c != null && c.IsVillager && !c.IsInvisible)
                .OrderBy(c => Vector2.DistanceSquared(c.Tile, farmer.Tile))
                .FirstOrDefault();

        if (npc == null)
        {
            report = $"No villager found in '{loc.NameOrUniqueName}'. Walk near an NPC or bring a companion.";
            return false;
        }

        ulong tick = ModEntry.CurrentTick;
        switch (kind)
        {
            case "hat":
                string hatCat = DetectNotableHatCategory(farmer) ?? "trash";
                EmitHatReaction(npc, farmer, loc, hatCat, tick, recordHistory: false);
                report = $"Triggered hat reaction ({hatCat}) for {npc.Name}.";
                return true;

            case "festival":
                string fest = GetPostFestivalKey() ?? "egg";
                EmitPostFestivalReaction(npc, farmer, loc, fest, tick, recordHistory: false);
                report = $"Triggered post-festival reaction ({fest}) for {npc.Name}.";
                return true;

            case "milestone":
                var ms = DetectCompletedMilestones();
                string pickedMs = ms.Count > 0 ? ms[0] : "greenhouse";
                EmitMilestoneReaction(npc, farmer, loc, pickedMs, tick, recordHistory: false);
                report = $"Triggered milestone reaction ({pickedMs}) for {npc.Name}.";
                return true;

            case "saloon":
                EmitFridaySaloonBuzz(npc, farmer, loc, tick, recordHistory: false);
                report = $"Triggered Friday Saloon buzz for {npc.Name}.";
                return true;

            case "lightning":
                EmitLightningStartle(npc, farmer, loc, tick, recordHistory: false);
                report = $"Triggered lightning startle for {npc.Name}.";
                return true;

            default:
                report = "Unknown reaction kind.";
                return false;
        }
    }

    // ─────────────────── v6.1.0 Sparks of Life (Birthday, Pet, Eating, Shop) ───────────────────

    private void TryTickEatingReactions(ulong gameTick)
    {
        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || !farmer.isEating || farmer.currentLocation == null) continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(farmer.currentLocation)) continue;
            if (_eatReactedFarmersToday.Contains(farmer.UniqueMultiplayerID)) continue;

            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID);
            if (follower == null || follower.currentLocation != farmer.currentLocation || follower.isSleeping.Value) continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(follower)) continue;
            if (Vector2.Distance(follower.Tile, farmer.Tile) > 4.5f) continue;
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farmer.currentLocation, follower, gameTick)) continue;

            EmitEatingReaction(follower, farmer, farmer.currentLocation, gameTick, recordHistory: true);
            return;
        }
    }

    private void TryTickSparksOfLife(ulong gameTick)
    {
        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || loc.currentEvent != null) continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc)) continue;

            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer!.UniqueMultiplayerID);

            // 1. Morning Birthday Reminder (06:30–11:30, max 1/day)
            if (!_didBirthdayReminderToday && Game1.timeOfDay >= 630 && Game1.timeOfDay <= 1130)
            {
                var bdayNpc = ValleyBuddies.Utilities.Birthday.Today();
                if (bdayNpc != null)
                {
                    NPC? speaker = follower;
                    if (speaker == null && !string.IsNullOrWhiteSpace(farmer.spouse) && (loc is Farm || loc is FarmHouse))
                    {
                        var sp = Game1.getCharacterFromName(farmer.spouse);
                        if (sp != null && sp.currentLocation == loc && Vector2.Distance(sp.Tile, farmer.Tile) <= 6f)
                            speaker = sp;
                    }

                    if (speaker != null && speaker.currentLocation == loc && !speaker.isSleeping.Value
                        && !UmbraPreDawnGate.IsSuppressedNpc(speaker)
                        && !string.Equals(speaker.Name, bdayNpc.Name, StringComparison.OrdinalIgnoreCase)
                        && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, speaker, gameTick))
                    {
                        EmitBirthdayReminder(speaker, bdayNpc, farmer, loc, gameTick, recordHistory: true);
                        return;
                    }
                }
            }

            if (follower == null || follower.currentLocation != loc || follower.isSleeping.Value)
                continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(follower))
                continue;

            // 2. Farm Pet Affection by real name (<= 3.5 tiles, max 1/day per companion)
            if (!_pettedCompanionsToday.Contains(follower.Name))
            {
                Pet? nearPet = null;
                foreach (var ch in loc.characters)
                {
                    if (ch is Pet pet && Vector2.Distance(follower.Tile, pet.Tile) <= 3.5f)
                    {
                        nearPet = pet;
                        break;
                    }
                }

                if (nearPet != null && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, follower, gameTick))
                {
                    EmitPetAffection(follower, nearPet, farmer, loc, gameTick, recordHistory: true);
                    return;
                }
            }

            // 3. Shop Visit Comment (SeedShop, Blacksmith, AnimalShop after ~3s, 35%, max 1/day)
            string locName = loc.Name ?? string.Empty;
            bool isTargetShop = locName.Equals("SeedShop", StringComparison.OrdinalIgnoreCase)
                || locName.Equals("Blacksmith", StringComparison.OrdinalIgnoreCase)
                || locName.Equals("AnimalShop", StringComparison.OrdinalIgnoreCase);

            if (isTargetShop)
            {
                if (!_shopEntryByFarmer.TryGetValue(farmer.UniqueMultiplayerID, out var entry)
                    || !string.Equals(entry.ShopName, locName, StringComparison.OrdinalIgnoreCase))
                {
                    _shopEntryByFarmer[farmer.UniqueMultiplayerID] = (locName, gameTick);
                    _shopRolledForCurrentVisit.Remove(farmer.UniqueMultiplayerID);
                }
                else if (!_didShopCommentToday
                    && !_shopRolledForCurrentVisit.Contains(farmer.UniqueMultiplayerID)
                    && gameTick >= entry.EnterTick + 180UL)
                {
                    _shopRolledForCurrentVisit.Add(farmer.UniqueMultiplayerID);
                    if (Game1.random.NextDouble() < 0.35
                        && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, follower, gameTick))
                    {
                        EmitShopComment(follower, farmer, loc, locName, gameTick, recordHistory: true);
                        return;
                    }
                }
            }
            else
            {
                _shopEntryByFarmer.Remove(farmer.UniqueMultiplayerID);
                _shopRolledForCurrentVisit.Remove(farmer.UniqueMultiplayerID);
            }
        }
    }

    private void EmitBirthdayReminder(NPC speaker, NPC birthdayNpc, Farmer farmer, GameLocation loc, ulong gameTick, bool recordHistory)
    {
        int v = Game1.random.Next(1, 3);
        string key = $"qol.spark.birthday.v{v}";
        string line = I18n.Get(key, new
        {
            playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(speaker, farmer),
            birthdayNpc = birthdayNpc.displayName ?? birthdayNpc.Name
        });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        speaker.faceGeneralDirection(farmer.Position);
        speaker.doEmote(20);
        ModEntry.ConversationBridge.ShowCompanionBubble(speaker, line, 4200);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, gameTick, 4200);
        if (recordHistory) _didBirthdayReminderToday = true;
    }

    private void EmitPetAffection(NPC follower, Pet pet, Farmer farmer, GameLocation loc, ulong gameTick, bool recordHistory)
    {
        int v = Game1.random.Next(1, 3);
        string key = $"qol.spark.pet.v{v}";
        string line = I18n.Get(key, new
        {
            playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(follower, farmer),
            petName = pet.displayName ?? pet.Name
        });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        follower.Halt();
        follower.faceGeneralDirection(pet.Position);
        follower.doEmote(20);
        pet.doEmote(20);
        ModEntry.ConversationBridge.ShowCompanionBubble(follower, line, 3800);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, follower, gameTick, 3800);
        if (recordHistory) _pettedCompanionsToday.Add(follower.Name);
    }

    private void EmitEatingReaction(NPC follower, Farmer farmer, GameLocation loc, ulong gameTick, bool recordHistory)
    {
        int v = Game1.random.Next(1, 3);
        string key = $"qol.spark.eat.v{v}";
        string line = I18n.Get(key, new { playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(follower, farmer) });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        follower.faceGeneralDirection(farmer.Position);
        follower.doEmote(32);
        ModEntry.ConversationBridge.ShowCompanionBubble(follower, line, 3600);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, follower, gameTick, 3600);
        if (recordHistory) _eatReactedFarmersToday.Add(farmer.UniqueMultiplayerID);
    }

    private void EmitShopComment(NPC follower, Farmer farmer, GameLocation loc, string shopName, ulong gameTick, bool recordHistory)
    {
        string shopKey = shopName.ToLowerInvariant() switch
        {
            "seedshop" => "seedshop",
            "blacksmith" => "blacksmith",
            "animalshop" => "animalshop",
            _ => "seedshop"
        };
        string key = $"qol.spark.shop.{shopKey}";
        string line = I18n.Get(key, new { playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(follower, farmer) });
        if (string.IsNullOrWhiteSpace(line) || line == key) return;

        follower.faceGeneralDirection(farmer.Position);
        follower.doEmote(32);
        ModEntry.ConversationBridge.ShowCompanionBubble(follower, line, 3800);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, follower, gameTick, 3800);
        if (recordHistory) _didShopCommentToday = true;
    }

    public bool TryTriggerTestQoL(string? kindArg, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded world to run vb_test_qol.";
            return false;
        }

        string kind = (kindArg ?? string.Empty).Trim().ToLowerInvariant();
        if (kind is not ("birthday" or "pet" or "eat" or "shop"))
        {
            report = "Usage: vb_test_qol <birthday|pet|eat|shop>";
            return false;
        }

        var farmer = Game1.player;
        var loc = farmer.currentLocation;
        NPC? npc = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID)
            ?? loc.characters
                .Where(c => c != null && c.IsVillager && !c.IsInvisible)
                .OrderBy(c => Vector2.DistanceSquared(c.Tile, farmer.Tile))
                .FirstOrDefault();

        if (npc == null)
        {
            report = $"No villager found in '{loc.NameOrUniqueName}'. Walk near an NPC or recruit a companion.";
            return false;
        }

        ulong tick = ModEntry.CurrentTick;
        switch (kind)
        {
            case "birthday":
                var bday = ValleyBuddies.Utilities.Birthday.Today() ?? Game1.getCharacterFromName("Abigail") ?? npc;
                EmitBirthdayReminder(npc, bday, farmer, loc, tick, recordHistory: false);
                report = $"Triggered birthday reminder ({bday.displayName}) for {npc.Name}.";
                return true;
            case "pet":
                var pet = loc.characters.OfType<Pet>().FirstOrDefault() ?? Game1.getFarm()?.characters.OfType<Pet>().FirstOrDefault();
                if (pet != null)
                {
                    EmitPetAffection(npc, pet, farmer, loc, tick, recordHistory: false);
                    report = $"Triggered pet affection ({pet.displayName}) for {npc.Name}.";
                }
                else
                {
                    string fallbackLine = I18n.Get("qol.spark.pet.v1", new { playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer), petName = "Miso" });
                    npc.doEmote(20);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, fallbackLine, 3800);
                    report = $"Triggered pet affection (sample name 'Miso') for {npc.Name}.";
                }
                return true;
            case "eat":
                EmitEatingReaction(npc, farmer, loc, tick, recordHistory: false);
                report = $"Triggered eating reaction for {npc.Name}.";
                return true;
            case "shop":
                string shop = loc.Name is "SeedShop" or "Blacksmith" or "AnimalShop" ? loc.Name : "SeedShop";
                EmitShopComment(npc, farmer, loc, shop, tick, recordHistory: false);
                report = $"Triggered shop visit comment ({shop}) for {npc.Name}.";
                return true;
            default:
                report = "Unknown QoL kind.";
                return false;
        }
    }

    // ─────────────────── Detection & Key Helpers ───────────────────

    private static string? DetectNotableHatCategory(Farmer farmer)
    {
        var hat = farmer?.hat?.Value;
        if (hat == null) return null;

        string id = hat.ItemId ?? string.Empty;
        string name = hat.Name ?? string.Empty;

        if (id == "66" || name.Contains("Trash", StringComparison.OrdinalIgnoreCase)) return "trash";
        if (id == "62" || name.Contains("Blobfish", StringComparison.OrdinalIgnoreCase)) return "blobfish";
        if (id == "69" || name.Contains("Dinosaur", StringComparison.OrdinalIgnoreCase)) return "dinosaur";
        if (id == "40" || name.Contains("Living", StringComparison.OrdinalIgnoreCase)) return "living";
        if (id is "14" or "63" or "MysteryHat"
            || name.Contains("Tiara", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Crown", StringComparison.OrdinalIgnoreCase)) return "crown";
        if (id == "81" || name.Contains("Bridal", StringComparison.OrdinalIgnoreCase)) return "bridal";

        return null;
    }

    private static string ResolveHatDialogueKey(NPC npc, string hatCategory)
    {
        string n = npc.Name;
        if (hatCategory == "trash")
        {
            if (n.Equals("Linus", StringComparison.OrdinalIgnoreCase)) return "world.hat.trash.linus";
            if (n.Equals("Shane", StringComparison.OrdinalIgnoreCase)) return "world.hat.trash.shane";
            if (n.Equals("Haley", StringComparison.OrdinalIgnoreCase)) return "world.hat.trash.haley";
        }
        else if (hatCategory == "blobfish")
        {
            if (n.Equals("Willy", StringComparison.OrdinalIgnoreCase)) return "world.hat.blobfish.willy";
            if (n.Equals("Haley", StringComparison.OrdinalIgnoreCase)) return "world.hat.blobfish.haley";
        }
        else if (hatCategory == "dinosaur")
        {
            if (n.Equals("Abigail", StringComparison.OrdinalIgnoreCase)) return "world.hat.dinosaur.abigail";
            if (n.Equals("Vincent", StringComparison.OrdinalIgnoreCase)) return "world.hat.dinosaur.vincent";
        }

        string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(npc);
        return $"world.hat.{hatCategory}.{arch}";
    }

    private static string ResolveLightningDialogueKey(NPC npc)
    {
        string n = npc.Name;
        if (n.Equals("Abigail", StringComparison.OrdinalIgnoreCase)) return "world.lightning.abigail";
        if (n.Equals("Sebastian", StringComparison.OrdinalIgnoreCase)) return "world.lightning.sebastian";
        if (n.Equals("Harvey", StringComparison.OrdinalIgnoreCase)) return "world.lightning.harvey";
        if (n.Equals("Penny", StringComparison.OrdinalIgnoreCase)) return "world.lightning.penny";
        if (n.Equals("Haley", StringComparison.OrdinalIgnoreCase)) return "world.lightning.haley";
        if (n.Equals("Krobus", StringComparison.OrdinalIgnoreCase)) return "world.lightning.krobus";

        string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(npc);
        return $"world.lightning.{arch}";
    }

    private static string? GetPostFestivalKey()
    {
        string season = (Game1.currentSeason ?? string.Empty).Trim().ToLowerInvariant();
        int day = Game1.dayOfMonth;
        return (season, day) switch
        {
            ("spring", 14) => "egg",
            ("spring", 25) => "flower",
            ("summer", 12) => "luau",
            ("fall", 17) => "fair",
            ("fall", 28) => "spirits",
            ("winter", 9) => "ice",
            ("winter", 26) => "winter_star",
            _ => null
        };
    }

    private static List<string> DetectCompletedMilestones()
    {
        var result = new List<string>(4);
        var mp = Game1.MasterPlayer;
        if (mp == null) return result;

        if (mp.mailReceived.Contains("ccPantry") || mp.mailReceived.Contains("jojaPantry") || mp.mailReceived.Contains("greenhouseUnlocked"))
            result.Add("greenhouse");
        if (mp.mailReceived.Contains("ccIsComplete"))
            result.Add("community_center");
        if (mp.mailReceived.Contains("qiCave"))
            result.Add("skull_100");
        if (Game1.getFarm()?.buildings.Any(b => string.Equals(b?.buildingType?.Value, "Gold Clock", StringComparison.OrdinalIgnoreCase)) == true)
            result.Add("gold_clock");

        return result;
    }
}
