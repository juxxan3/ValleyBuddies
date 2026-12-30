namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Characters;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.5.0 Marriage Playful Life &amp; Pranks:
/// 8 lighthearted, funny, interactive domestic mechanics for spouses and roommates:
/// 1. Blanket Theft &amp; Absurd Morning Dreams (06:10-07:45, 4-day cooldown)
/// 2. Character-Specific Quirky Habits at Home (11:00-19:30, max 1/day)
/// 3. Interactive Couple Pranks (10:00-20:30, 5-day cooldown: Boo, Hidden Snack, Attention Toll / Staring Contest)
/// 4. Cheeky Hints &amp; Everyday Flirting (Holding loved gift, funny hat, sweet pass-by)
/// 5. Caring Rescue if Returning Home Injured from Mines (+35 HP Co-op safe)
/// 6. Living Room Date Night (19:00-22:00, 6-day cooldown: TV Movie, Board Game, Slow Dance + Buff)
/// 7. Funny Conspiracies with Your Pet (08:30-20:30, max 1/day)
/// 8. First Day of Season Celebration + Quick Dinner/Drink Mini-Debates (5-day cooldown)
///
/// 100% isolated per "{farmerId}|{spouseName}" for Multi-Spouse &amp; Co-op Cabins.
/// Zero Harmony patches; Host-authoritative; unified ModEntry.CurrentTick; roommate-aware.
/// </summary>
public sealed class SpousePlayfulLifeService
{
    public static SpousePlayfulLifeService Instance { get; } = new();

    private const string SaveDataKey = "Juxxan.ValleyBuddies.SpousePlayfulHistory";

    private sealed class SpousePlayfulPairHistory
    {
        public int LastBlanketDay { get; set; } = -999;
        public int LastPrankDay { get; set; } = -999;
        public int LastDateNightDay { get; set; } = -999;
        public int LastDebateDay { get; set; } = -999;
        public string LastSeasonKey { get; set; } = string.Empty;
    }

    private sealed class SpousePlayfulSaveData
    {
        public Dictionary<string, SpousePlayfulPairHistory> Pairs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly HashSet<string> NamedQuirkCharacters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Abigail", "Sebastian", "Haley", "Shane", "Elliott", "Harvey", "Emily",
        "Maru", "Sam", "Alex", "Leah", "Penny", "Krobus",
        "Sophia", "Claire", "Lance", "Victor", "Olivia"
    };

    private static readonly HashSet<string> NamedLovedGiftHintCharacters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Abigail", "Haley", "Sebastian", "Shane", "Penny", "Elliott", "Leah",
        "Harvey", "Maru", "Sam", "Alex", "Emily", "Krobus"
    };

    private static readonly string[] FunnyHatKeywords =
    {
        "Trash", "Blobfish", "Knight", "Skeleton", "Dinosaur", "Copper Pan",
        "Cone", "Goggles", "Pumpkin"
    };

    private IModHelper? _helper;
    private IMonitor? _monitor;
    private SpousePlayfulSaveData _saveData = new();

    // Daily in-memory sets isolated by "{farmerId}|{spouseName}"
    private readonly HashSet<string> _didInteractiveToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didBlanketToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didQuirkToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didPrankToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didHintToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didInjuredRescueToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didDateNightToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didPetTalkToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didSeasonWelcomeToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didDebateToday = new(StringComparer.OrdinalIgnoreCase);

    private ulong _dayStartedTick;
    private ulong _lastQuickScanTick;
    private ulong _lastSlowScanTick;
    private readonly Dictionary<long, string> _lastLocationByFarmerId = new();

    private SpousePlayfulLifeService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
    }

    public void OnSaveLoaded()
    {
        ResetDailyInternal();
        _saveData = new SpousePlayfulSaveData();
        if (!Context.IsMainPlayer || _helper == null)
            return;

        try
        {
            var loaded = _helper.Data.ReadSaveData<SpousePlayfulSaveData>(SaveDataKey);
            if (loaded != null)
            {
                _saveData = new SpousePlayfulSaveData
                {
                    Pairs = new Dictionary<string, SpousePlayfulPairHistory>(
                        loaded.Pairs ?? new Dictionary<string, SpousePlayfulPairHistory>(),
                        StringComparer.OrdinalIgnoreCase)
                };
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpousePlayful] Failed reading SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    public void OnDayStarted()
    {
        ResetDailyInternal();
        _dayStartedTick = ModEntry.CurrentTick;
        _lastQuickScanTick = ModEntry.CurrentTick;
        _lastSlowScanTick = ModEntry.CurrentTick;
    }

    public void OnDayEnding()
    {
        ResetDailyInternal();
    }

    public void ResetAll()
    {
        ResetDailyInternal();
        _saveData = new SpousePlayfulSaveData();
    }

    public void CancelIfDisabled(ActionsConfig cfg)
    {
        if (cfg == null) return;
        if (!cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpousePlayfulMoments)
        {
            // Passive state-driven service; clearing transient timers ensures instant silence
            _lastQuickScanTick = ModEntry.CurrentTick;
            _lastSlowScanTick = ModEntry.CurrentTick;
        }
    }

    private void ResetDailyInternal()
    {
        _didInteractiveToday.Clear();
        _didBlanketToday.Clear();
        _didQuirkToday.Clear();
        _didPrankToday.Clear();
        _didHintToday.Clear();
        _didInjuredRescueToday.Clear();
        _didDateNightToday.Clear();
        _didPetTalkToday.Clear();
        _didSeasonWelcomeToday.Clear();
        _didDebateToday.Clear();
        _lastLocationByFarmerId.Clear();
    }

    private SpousePlayfulPairHistory GetOrCreateHistory(string pairKey)
    {
        if (!_saveData.Pairs.TryGetValue(pairKey, out var h) || h == null)
        {
            h = new SpousePlayfulPairHistory();
            _saveData.Pairs[pairKey] = h;
        }
        return h;
    }

    private void SaveHistory()
    {
        if (!Context.IsMainPlayer || _helper == null)
            return;
        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _saveData);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[SpousePlayful] Failed saving SaveData: {ex.Message}", LogLevel.Trace);
        }
    }

    private static bool IsServiceEnabled()
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnableSpouseLivingHome || !cfg.EnableSpousePlayfulMoments || cfg.QuietPhotoMode)
            return false;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return false;
        if (Game1.paused || (!Context.IsMultiplayer && Game1.activeClickableMenu != null))
            return false;
        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
            return false;
        return true;
    }

    private static string MakePairKey(Farmer farmer, NPC spouse) => $"{farmer.UniqueMultiplayerID}|{spouse.Name}";

    private static int GetCurrentTotalDays() => Game1.Date?.TotalDays ?? ((Game1.year - 1) * 112 + Game1.dayOfMonth);

    private static string GetCurrentSeasonYearKey() => $"{(Game1.currentSeason ?? "spring").ToLowerInvariant()}_Y{Game1.year}";

    private static bool IsRoommate(Farmer farmer, NPC spouse)
    {
        if (spouse == null) return false;
        if (spouse.Name.Equals("Krobus", StringComparison.OrdinalIgnoreCase)
            || spouse.Name.Equals("Apples", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return farmer != null
            && farmer.friendshipData.TryGetValue(spouse.Name, out var fd)
            && fd != null
            && fd.IsRoommate();
    }

    private static IEnumerable<NPC> EnumerateFarmerSpouses(Farmer farmer)
    {
        var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in farmer.friendshipData.Pairs)
        {
            if (kv.Value == null || (!kv.Value.IsMarried() && !kv.Value.IsRoommate()))
                continue;
            if (string.IsNullOrWhiteSpace(kv.Key) || !yielded.Add(kv.Key))
                continue;
            var npc = Game1.getCharacterFromName(kv.Key);
            if (npc != null)
                yield return npc;
        }

        if (!string.IsNullOrWhiteSpace(farmer.spouse) && farmer.isMarriedOrRoommates() && yielded.Add(farmer.spouse))
        {
            var npc = Game1.getCharacterFromName(farmer.spouse);
            if (npc != null)
                yield return npc;
        }
    }

    private static bool IsSpouseAvailableForPlayfulMoment(NPC spouse)
    {
        if (spouse == null || spouse.currentLocation == null)
            return false;
        if (spouse.isSleeping.Value || spouse.IsInvisible || spouse.EventActor)
            return false;
        if (NpcActionExecutor.Instance.IsManagedCompanion(spouse.Name))
            return false;
        return true;
    }

    private static bool IsOwnerHouseLocation(GameLocation? loc, Farmer farmer)
    {
        var house = NpcActionExecutor.GetOwnerHouse(farmer);
        if (loc == null || house == null)
            return false;
        return string.Equals(loc.NameOrUniqueName, house.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool CanSpeakAmbient(NPC spouse, bool isTestOverride = false)
    {
        if (!isTestOverride && ModEntry.Config?.QuietPhotoMode == true)
            return false;
        return BubbleBreathingDirector.Instance.CanStartAmbientSpeech(
            spouse.currentLocation,
            spouse,
            ModEntry.CurrentTick,
            isTestOverride: isTestOverride);
    }

    private static void SpeakBubble(NPC spouse, string text, int durationMs = 4200)
    {
        if (spouse == null || string.IsNullOrWhiteSpace(text)) return;
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, text, durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(
            spouse.currentLocation,
            spouse,
            ModEntry.CurrentTick,
            durationMs,
            isPrioritySpeech: true);
    }

    private static void DeliverItemCoopSafe(Farmer farmer, NPC spouse, string qualifiedItemId)
    {
        var item = SafeItemResolver.TryCreateValidItem(qualifiedItemId, 1);
        if (farmer == null || item == null) return;

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal)
        {
            try { Game1.player!.addItemByMenuIfNecessaryElseHoldUp(item); }
            catch
            {
                try { Game1.player!.addItemToInventoryBool(item); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            }
        }
        else
        {
            ModEntry.MultiplayerSync?.SendSpouseGift(farmer.UniqueMultiplayerID, item.QualifiedItemId, item.Stack, spouse.Name);
        }
    }

    private static void GrantStaminaCoopSafe(Farmer farmer, NPC spouse, float amount)
    {
        if (farmer == null || amount <= 0f) return;
        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal)
        {
            farmer.Stamina = Math.Min(farmer.MaxStamina, farmer.Stamina + amount);
        }
        else
        {
            ModEntry.MultiplayerSync?.SendSupportHeal(farmer.UniqueMultiplayerID, 0, amount, spouse.Name);
        }
    }

    private static bool CanOpenInteractivePrompt(Farmer farmer, string pairKey, bool isTestOverride)
    {
        if (!isTestOverride && _instanceInteractiveBusy(pairKey))
            return false;
        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (!isLocal)
            return false;
        if (Game1.dialogueUp || Game1.activeClickableMenu != null || !isTestOverride && Tidy.TidyModule.IsBusyFor(farmer))
            return false;
        return isTestOverride || ValleyBuddies.Utilities.Moment.IsFree;
    }

    private static bool _instanceInteractiveBusy(string pairKey) => Instance._didInteractiveToday.Contains(pairKey);

    // ═══════════════════════════════════════════════════════════════════════
    // MAIN TICK & WARP HOOKS
    // ═══════════════════════════════════════════════════════════════════════

    public void OnPlayerWarped(WarpedEventArgs e)
    {
        if (!IsServiceEnabled() || e == null || e.Player == null || e.NewLocation == null)
            return;

        Farmer farmer = e.Player;
        string newLocName = e.NewLocation.NameOrUniqueName ?? e.NewLocation.Name ?? string.Empty;
        _lastLocationByFarmerId[farmer.UniqueMultiplayerID] = newLocName;
        CheckInjuredRescueOnHouseEntry(farmer, e.NewLocation, e.OldLocation?.NameOrUniqueName);
    }

    private void CheckInjuredRescueOnHouseEntry(Farmer farmer, GameLocation newLoc, string? oldLocName)
    {
        if (farmer == null || newLoc == null)
            return;
        if (!IsOwnerHouseLocation(newLoc, farmer))
            return;

        // Coming in from outside (not same house)
        if (!string.IsNullOrEmpty(oldLocName)
            && string.Equals(oldLocName, newLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 5. Caring Rescue if Returning Home Injured from Mines (< 55% HP)
        if (farmer.health < farmer.maxHealth * 0.55f)
        {
            foreach (NPC spouse in EnumerateFarmerSpouses(farmer))
            {
                if (!IsSpouseAvailableForPlayfulMoment(spouse))
                    continue;
                if (!IsOwnerHouseLocation(spouse.currentLocation, farmer))
                    continue;

                string pairKey = MakePairKey(farmer, spouse);
                if (_didInjuredRescueToday.Contains(pairKey))
                    continue;

                TriggerInjuredRescue(farmer, spouse, pairKey, isTest: false);
                return;
            }
        }
    }

    public void Update(ulong gameTick)
    {
        if (!IsServiceEnabled())
            return;

        // Fast scan every ~4 seconds (240 ticks): Blanket morning, Season Day 1, Cheeky hints, Interactive prompts
        bool doQuickScan = gameTick >= _lastQuickScanTick + 240;
        // Slow scan every ~45 seconds (2700 ticks): Quirky habits & Pet conspiracies
        bool doSlowScan = gameTick >= _lastSlowScanTick + 2700;

        if (!doQuickScan && !doSlowScan)
            return;

        if (doQuickScan) _lastQuickScanTick = gameTick;
        if (doSlowScan) _lastSlowScanTick = gameTick;

        var farmers = Game1.getOnlineFarmers();
        if (farmers == null) return;

        foreach (Farmer farmer in farmers)
        {
            if (farmer == null || farmer.currentLocation == null || Air.Flight.FlightHost.IsFlying(farmer))
                continue;

            string curLocName = farmer.currentLocation.NameOrUniqueName ?? farmer.currentLocation.Name ?? string.Empty;
            bool hasPrevLoc = _lastLocationByFarmerId.TryGetValue(farmer.UniqueMultiplayerID, out string? prevLocName);
            _lastLocationByFarmerId[farmer.UniqueMultiplayerID] = curLocName;

            if (hasPrevLoc
                && !string.Equals(prevLocName, curLocName, StringComparison.OrdinalIgnoreCase)
                && farmer.UniqueMultiplayerID != Game1.player?.UniqueMultiplayerID)
            {
                CheckInjuredRescueOnHouseEntry(farmer, farmer.currentLocation, prevLocName);
            }

            // whoever wants to be the one who begins the talks is only taken care of, when they come back hurt
            if (farmer.IsLocalPlayer && Clouds.TalkAmount.IsSilent)
                continue;

            bool farmerInHouse = IsOwnerHouseLocation(farmer.currentLocation, farmer);

            foreach (NPC spouse in EnumerateFarmerSpouses(farmer))
            {
                // nobody starts a joke in the middle of a game, or while the breakfast is on fire
                if (!IsSpouseAvailableForPlayfulMoment(spouse) || TogetherModule.Holds(spouse.Name))
                    continue;
                if (spouse.currentLocation != farmer.currentLocation)
                    continue;

                string pairKey = MakePairKey(farmer, spouse);
                float dist = Vector2.Distance(farmer.Tile, spouse.Tile);

                if (doQuickScan && farmerInHouse)
                {
                    // 8A. First Day of Season Welcome (06:20-12:00)
                    if (TryCheckSeasonWelcome(farmer, spouse, pairKey, dist))
                        continue;

                    // 1. Blanket Theft & Absurd Dreams (06:10-07:45)
                    if (TryCheckBlanketDream(farmer, spouse, pairKey, dist, gameTick))
                        continue;

                    // 4. Cheeky Hints & Everyday Flirting
                    if (TryCheckCheekyHint(farmer, spouse, pairKey, dist))
                        continue;

                    // 6. Living Room Date Night (19:00-22:00)
                    if (TryCheckDateNight(farmer, spouse, pairKey, dist))
                        continue;

                    // 8B. Quick Dinner/Drink Mini-Debates (16:00-20:30)
                    if (TryCheckMiniDebate(farmer, spouse, pairKey, dist))
                        continue;

                    // 3. Interactive Couple Pranks (10:00-20:30)
                    if (TryCheckPrank(farmer, spouse, pairKey, dist))
                        continue;
                }

                if (doSlowScan)
                {
                    // 2. Quirky Character Habits at Home (11:00-19:30)
                    if (farmerInHouse && TryCheckQuirkyHabit(farmer, spouse, pairKey, dist))
                        continue;

                    // 7. Funny Conspiracies with Pet (08:30-20:30, House or Farm)
                    if ((farmerInHouse || farmer.currentLocation is Farm) && TryCheckPetConspiracy(farmer, spouse, pairKey))
                        continue;
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 1. BLANKET THEFT & ABSURD MORNING DREAMS (06:10 - 07:45)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckBlanketDream(Farmer farmer, NPC spouse, string pairKey, float dist, ulong gameTick)
    {
        if (_didBlanketToday.Contains(pairKey)) return false;
        if (Game1.timeOfDay < 610 || Game1.timeOfDay > 745) return false;
        if (gameTick < _dayStartedTick + 100) return false;
        if (dist > 7.0f) return false;

        var hist = GetOrCreateHistory(pairKey);
        int today = GetCurrentTotalDays();
        if (today - hist.LastBlanketDay < 4) return false;

        _didBlanketToday.Add(pairKey);
        if (Game1.random.NextDouble() > 0.30) return false;
        if (!CanSpeakAmbient(spouse)) return false;

        TriggerBlanketDream(farmer, spouse, pairKey, isTest: false);
        return true;
    }

    private void TriggerBlanketDream(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest)
        {
            _didBlanketToday.Add(pairKey);
            var hist = GetOrCreateHistory(pairKey);
            hist.LastBlanketDay = GetCurrentTotalDays();
            SaveHistory();
        }

        bool roommate = IsRoommate(farmer, spouse);
        string key = roommate
            ? $"spouse.fun.blanket.roommate.v{Game1.random.Next(1, 3)}"
            : $"spouse.fun.blanket.v{Game1.random.Next(1, 5)}";

        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(Game1.random.Next(2) == 0 ? 32 : 24);
        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        });
        SpeakBubble(spouse, text, 4600);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 2. CHARACTER-SPECIFIC QUIRKY HABITS AT HOME (11:00 - 19:30)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckQuirkyHabit(Farmer farmer, NPC spouse, string pairKey, float dist)
    {
        if (_didQuirkToday.Contains(pairKey)) return false;
        if (Game1.timeOfDay < 1100 || Game1.timeOfDay > 1930) return false;
        if (dist > 8.5f) return false;
        if (spouse.isMoving() || spouse.controller != null) return false;
        if (Game1.random.NextDouble() > 0.22) return false;
        if (!CanSpeakAmbient(spouse)) return false;

        TriggerQuirkyHabit(farmer, spouse, pairKey, isTest: false);
        return true;
    }

    private void TriggerQuirkyHabit(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        GameLocation? loc = spouse.currentLocation;
        Vector2 headPixel = new Vector2(spouse.Position.X + 32f, spouse.Position.Y - 48f);
        string key;
        string lowerName = spouse.Name.ToLowerInvariant();

        if (NamedQuirkCharacters.Contains(spouse.Name) && I18n.Has($"spouse.fun.quirk.{lowerName}"))
        {
            key = $"spouse.fun.quirk.{lowerName}";
        }
        else
        {
            string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(spouse);
            string archKey = arch switch
            {
                "adventurous" => "spouse.fun.quirk.arch.adventurous",
                "poetic" => "spouse.fun.quirk.arch.poetic",
                "cozy" => "spouse.fun.quirk.arch.cozy",
                "technical" => "spouse.fun.quirk.arch.technical",
                _ => "spouse.fun.quirk.arch.general"
            };
            key = I18n.Has(archKey) ? archKey : "spouse.fun.quirk.arch.general";
        }
        // it is not the hour or the weather for it: maybe later
        if (!isTest && !LineMoment.Fits(key, spouse))
            return;
        if (!isTest)
            _didQuirkToday.Add(pairKey);

        // Character-specific micro-FX
        if (spouse.Name.Equals("Maru", StringComparison.OrdinalIgnoreCase))
        {
            try { loc?.playSound("shiny4"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            LivingVisualFxService.SpawnDustPuff(loc, headPixel);
            spouse.doEmote(56);
        }
        else if (spouse.Name.Equals("Sam", StringComparison.OrdinalIgnoreCase))
        {
            LivingVisualFxService.SpawnMusicalNote(loc, headPixel, 0);
            try { loc?.playSound("dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            spouse.doEmote(56);
        }
        else if (spouse.Name.Equals("Alex", StringComparison.OrdinalIgnoreCase))
        {
            spouse.jumpWithoutSound(2.6f);
            spouse.doEmote(32);
        }
        else if (spouse.Name.Equals("Krobus", StringComparison.OrdinalIgnoreCase))
        {
            LivingVisualFxService.SpawnWarmSteam(loc, headPixel);
            spouse.doEmote(20);
        }
        else
        {
            spouse.doEmote(spouse.Name is "Sebastian" or "Shane" or "Harvey" ? 8 : 32);
        }

        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        });
        SpeakBubble(spouse, text, 4600);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 3. INTERACTIVE COUPLE PRANKS (10:00 - 20:30, 5-day cooldown)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckPrank(Farmer farmer, NPC spouse, string pairKey, float dist)
    {
        if (_didPrankToday.Contains(pairKey) || _didInteractiveToday.Contains(pairKey) || Evenings.EveningModule.IsTimeForTwo(spouse)) return false;
        if (Game1.timeOfDay < 1000 || Game1.timeOfDay > 2030) return false;
        if (dist > 6.5f) return false;

        var hist = GetOrCreateHistory(pairKey);
        if (GetCurrentTotalDays() - hist.LastPrankDay < 5) return false;
        if (Game1.random.NextDouble() > 0.16) return false;

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocal && !CanOpenInteractivePrompt(farmer, pairKey, isTestOverride: false))
            return false;
        if (!isLocal && !CanSpeakAmbient(spouse))
            return false;

        TriggerPrank(farmer, spouse, pairKey, isTest: false);
        return true;
    }

    private void TriggerPrank(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest)
        {
            _didPrankToday.Add(pairKey);
            _didInteractiveToday.Add(pairKey);
            var hist = GetOrCreateHistory(pairKey);
            hist.LastPrankDay = GetCurrentTotalDays();
            SaveHistory();
        }

        bool roommate = IsRoommate(farmer, spouse);
        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        var tokens = new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        };

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);

        if (!isLocal)
        {
            spouse.jumpWithoutSound(3.0f);
            spouse.doEmote(16);
            SpeakBubble(spouse, I18n.Get(roommate ? "spouse.fun.prank.remote.roommate" : "spouse.fun.prank.remote", tokens), 4200);
            return;
        }

        int kind = Game1.random.Next(3); // 0=Boo, 1=Hidden Snack, 2=Toll/Staring Contest
        GameLocation? loc = spouse.currentLocation ?? farmer.currentLocation;

        if (kind == 0)
        {
            // A) Susto "Boo!"
            spouse.jumpWithoutSound(3.2f);
            spouse.doEmote(16);
            try { loc?.playSound("dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

            string intro = I18n.Get(roommate ? "spouse.fun.prank.boo.intro.roommate" : "spouse.fun.prank.boo.intro", tokens);
            string prompt = I18n.Get("spouse.fun.prank.boo.prompt", tokens);
            var options = new[]
            {
                new Response("hug", I18n.Get(roommate ? "spouse.fun.prank.boo.opt_hug.roommate" : "spouse.fun.prank.boo.opt_hug")),
                new Response("faint", I18n.Get("spouse.fun.prank.boo.opt_faint"))
            };

            PortraitDialogueHelper.ShowPortraitThenQuestion(spouse, intro, "$h", prompt, options, (who, ans) =>
            {
                Farmer target = who ?? farmer;
                if (ans == "hug")
                {
                    try { target.changeFriendship(25, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    GrantStaminaCoopSafe(target, spouse, 15f);
                    ToolAnimationService.PlayAffectionBurst(loc, spouse, target, isKiss: !roommate, broadcast: true, playPlayerLean: false);
                    PortraitDialogueHelper.ShowPortraitDialogue(
                        spouse,
                        I18n.Get(roommate ? "spouse.fun.prank.boo.reply_hug.roommate" : "spouse.fun.prank.boo.reply_hug", tokens),
                        roommate ? "$h" : "$l");
                }
                else if (ans == "faint")
                {
                    try { target.changeFriendship(20, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    spouse.doEmote(16);
                    PortraitDialogueHelper.ShowPortraitDialogue(
                        spouse,
                        I18n.Get("spouse.fun.prank.boo.reply_faint", tokens),
                        "$u");
                }
            });
        }
        else if (kind == 1)
        {
            // B) Hidden Snack Riddle
            spouse.doEmote(32);
            string intro = I18n.Get(roommate ? "spouse.fun.prank.snack.intro.roommate" : "spouse.fun.prank.snack.intro", tokens);
            string prompt = I18n.Get("spouse.fun.prank.snack.prompt", tokens);
            var options = new[]
            {
                new Response("left", I18n.Get("spouse.fun.prank.snack.opt_left")),
                new Response("right", I18n.Get("spouse.fun.prank.snack.opt_right"))
            };

            PortraitDialogueHelper.ShowPortraitThenQuestion(spouse, intro, "$h", prompt, options, (who, ans) =>
            {
                if (ans != "left" && ans != "right") return;
                Farmer target = who ?? farmer;
                bool guessedRight = Game1.random.Next(2) == 0;
                string itemId = Game1.random.Next(2) == 0 ? "(O)395" : "(O)223"; // Coffee or Cookie
                DeliverItemCoopSafe(target, spouse, itemId);
                try { target.changeFriendship(20, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                try { loc?.playSound("coin"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                spouse.doEmote(20);

                string replyKey = guessedRight ? "spouse.fun.prank.snack.reply_win" : "spouse.fun.prank.snack.reply_tease";
                PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get(replyKey, tokens), "$h");
            });
        }
        else
        {
            // C) Attention Toll / Staring Contest
            spouse.doEmote(20);
            string intro = I18n.Get(roommate ? "spouse.fun.prank.toll.intro.roommate" : "spouse.fun.prank.toll.intro", tokens);
            string prompt = I18n.Get(roommate ? "spouse.fun.prank.toll.prompt.roommate" : "spouse.fun.prank.toll.prompt", tokens);
            var options = new[]
            {
                new Response("pay", I18n.Get(roommate ? "spouse.fun.prank.toll.opt_pay.roommate" : "spouse.fun.prank.toll.opt_pay")),
                new Response("stare", I18n.Get("spouse.fun.prank.toll.opt_stare"))
            };

            PortraitDialogueHelper.ShowPortraitThenQuestion(spouse, intro, roommate ? "$h" : "$l", prompt, options, (who, ans) =>
            {
                Farmer target = who ?? farmer;
                if (ans == "pay")
                {
                    try { target.changeFriendship(25, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    ToolAnimationService.PlayAffectionBurst(loc, spouse, target, isKiss: !roommate, broadcast: true, playPlayerLean: false);
                    PortraitDialogueHelper.ShowPortraitDialogue(
                        spouse,
                        I18n.Get(roommate ? "spouse.fun.prank.toll.reply_pay.roommate" : "spouse.fun.prank.toll.reply_pay", tokens),
                        roommate ? "$h" : "$l");
                }
                else if (ans == "stare")
                {
                    try { target.changeFriendship(20, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    bool playerWon = Game1.random.Next(2) == 0;
                    string replyKey = playerWon ? "spouse.fun.prank.toll.reply_stare_win" : "spouse.fun.prank.toll.reply_stare_lose";
                    spouse.doEmote(32);
                    PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get(replyKey, tokens), "$h");
                }
            });
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 4. CHEEKY HINTS & EVERYDAY FLIRTING (max 1/day/pair)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckCheekyHint(Farmer farmer, NPC spouse, string pairKey, float dist)
    {
        if (_didHintToday.Contains(pairKey)) return false;
        if (!CanSpeakAmbient(spouse)) return false;

        // 4A. Holding spouse's loved gift (<= 5.5 tiles)
        if (dist <= 5.5f && farmer.ActiveItem != null)
        {
            int taste = -1;
            try { taste = spouse.getGiftTasteForThisItem(farmer.ActiveItem); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            if (taste == NPC.gift_taste_love)
            {
                TriggerLovedGiftHint(farmer, spouse, pairKey, farmer.ActiveItem.DisplayName, isTest: false);
                return true;
            }
        }

        // 4B. Funny hat at home (<= 6.0 tiles)
        if (dist <= 6.0f && farmer.hat.Value != null && IsFunnyHat(farmer.hat.Value.Name, farmer.hat.Value.ItemId))
        {
            TriggerFunnyHatHint(farmer, spouse, pairKey, farmer.hat.Value.DisplayName, isTest: false);
            return true;
        }

        // 4C. Sweet pass-by hint (<= 3.5 tiles, not talked today, 18% chance)
        if (dist <= 3.5f)
        {
            bool talkedToday = farmer.friendshipData.TryGetValue(spouse.Name, out var fd) && fd != null && fd.TalkedToToday;
            if (!talkedToday && Game1.random.NextDouble() <= 0.18)
            {
                TriggerPassByHint(farmer, spouse, pairKey, isTest: false);
                return true;
            }
        }

        return false;
    }

    private static bool IsFunnyHat(string? hatName, string? itemId)
    {
        string combined = $"{hatName ?? string.Empty} {itemId ?? string.Empty}";
        for (int i = 0; i < FunnyHatKeywords.Length; i++)
        {
            if (combined.Contains(FunnyHatKeywords[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void TriggerLovedGiftHint(Farmer farmer, NPC spouse, string pairKey, string? itemDisplayName, bool isTest)
    {
        if (!isTest) _didHintToday.Add(pairKey);

        bool roommate = IsRoommate(farmer, spouse);
        string lower = spouse.Name.ToLowerInvariant();
        string key;
        if (NamedLovedGiftHintCharacters.Contains(spouse.Name) && I18n.Has($"spouse.fun.hint.love.{lower}"))
            key = $"spouse.fun.hint.love.{lower}";
        else
            key = roommate ? "spouse.fun.hint.love.roommate" : "spouse.fun.hint.love.fallback";

        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);
        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name,
            itemName = string.IsNullOrWhiteSpace(itemDisplayName) ? I18n.Get("common.gift_item") : itemDisplayName
        });
        SpeakBubble(spouse, text, 4500);
    }

    private void TriggerFunnyHatHint(Farmer farmer, NPC spouse, string pairKey, string? hatDisplayName, bool isTest)
    {
        if (!isTest) _didHintToday.Add(pairKey);

        bool roommate = IsRoommate(farmer, spouse);
        string key = roommate
            ? "spouse.fun.hint.hat.roommate"
            : $"spouse.fun.hint.hat.v{Game1.random.Next(1, 3)}";

        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(32);
        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            hatName = string.IsNullOrWhiteSpace(hatDisplayName) ? I18n.Get("spouse.fun.hint.hat_fallback") : hatDisplayName
        });
        SpeakBubble(spouse, text, 4400);
    }

    private void TriggerPassByHint(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest) _didHintToday.Add(pairKey);

        bool roommate = IsRoommate(farmer, spouse);
        string key = roommate
            ? $"spouse.fun.hint.passby.roommate.v{Game1.random.Next(1, 3)}"
            : $"spouse.fun.hint.passby.v{Game1.random.Next(1, 3)}";

        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(roommate ? 32 : 20);
        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        });
        SpeakBubble(spouse, text, 4200);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 5. CARING RESCUE WHEN RETURNING HOME INJURED (+35 HP Co-op safe)
    // ═══════════════════════════════════════════════════════════════════════

    private void TriggerInjuredRescue(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest)
            _didInjuredRescueToday.Add(pairKey);

        GameLocation? loc = spouse.currentLocation ?? farmer.currentLocation;
        bool roommate = IsRoommate(farmer, spouse);

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(16);

        bool isLocal = farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        int healAmount = Math.Min(35, Math.Max(0, farmer.maxHealth - farmer.health));
        if (isTest && healAmount == 0)
            healAmount = 35;

        if (isLocal)
        {
            if (farmer.health < farmer.maxHealth)
            {
                int gained = Math.Min(35, farmer.maxHealth - farmer.health);
                farmer.health += gained;
                loc?.debris.Add(new Debris(gained, new Vector2(farmer.getStandingPosition().X + 8, farmer.getStandingPosition().Y), Color.LimeGreen, 1f, farmer));
            }
        }
        else if (healAmount > 0)
        {
            ModEntry.MultiplayerSync?.SendSupportHeal(farmer.UniqueMultiplayerID, healAmount, 0f, spouse.Name);
        }

        try { loc?.playSound("healSound"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        ToolAnimationService.PlayAffectionBurst(loc, spouse, farmer, isKiss: false, broadcast: true, playPlayerLean: false);

        string key = roommate
            ? "spouse.fun.injured.roommate"
            : $"spouse.fun.injured.v{Game1.random.Next(1, 3)}";

        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        });
        SpeakBubble(spouse, text, 4800);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 6. LIVING ROOM DATE NIGHT (19:00 - 22:00, 6-day cooldown)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckDateNight(Farmer farmer, NPC spouse, string pairKey, float dist)
    {
        // the evening at home already brings films, games and dances, and real ones
        if (Config.TogetherOptions.Current.HomeEvenings) return false;
        if (_didDateNightToday.Contains(pairKey) || _didInteractiveToday.Contains(pairKey)) return false;
        if (Game1.timeOfDay < 1900 || Game1.timeOfDay > 2200) return false;
        if (dist > 7.5f) return false;

        var hist = GetOrCreateHistory(pairKey);
        if (GetCurrentTotalDays() - hist.LastDateNightDay < 6) return false;
        if (Game1.random.NextDouble() > 0.25) return false;
        if (!CanOpenInteractivePrompt(farmer, pairKey, isTestOverride: false)) return false;

        TriggerDateNight(farmer, spouse, pairKey, isTest: false);
        return true;
    }

    private void TriggerDateNight(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest)
        {
            _didDateNightToday.Add(pairKey);
            _didInteractiveToday.Add(pairKey);
            var hist = GetOrCreateHistory(pairKey);
            hist.LastDateNightDay = GetCurrentTotalDays();
            SaveHistory();
        }

        bool roommate = IsRoommate(farmer, spouse);
        GameLocation? loc = spouse.currentLocation ?? farmer.currentLocation;
        var tokens = new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        };

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);

        string intro = I18n.Get(roommate ? "spouse.fun.datenight.intro.roommate" : "spouse.fun.datenight.intro", tokens);
        string prompt = I18n.Get(roommate ? "spouse.fun.datenight.prompt.roommate" : "spouse.fun.datenight.prompt", tokens);
        var options = new[]
        {
            new Response("movie", I18n.Get("spouse.fun.datenight.opt_movie")),
            new Response("boardgame", I18n.Get("spouse.fun.datenight.opt_boardgame")),
            new Response("dance", I18n.Get(roommate ? "spouse.fun.datenight.opt_dance.roommate" : "spouse.fun.datenight.opt_dance"))
        };

        PortraitDialogueHelper.ShowPortraitThenQuestion(spouse, intro, roommate ? "$h" : "$l", prompt, options, (who, ans) =>
        {
            Farmer target = who ?? farmer;
            if (ans == "movie")
            {
                try { loc?.playSound("dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                GrantStaminaCoopSafe(target, spouse, 15f);
                try { target.changeFriendship(20, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                spouse.doEmote(32);
                PortraitDialogueHelper.ShowPortraitDialogue(
                    spouse,
                    I18n.Get(roommate ? "spouse.fun.datenight.reply_movie.roommate" : "spouse.fun.datenight.reply_movie", tokens),
                    "$h");
            }
            else if (ans == "boardgame")
            {
                try { loc?.playSound("smallSelect"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                try { target.changeFriendship(25, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                bool spouseWon = Game1.random.Next(2) == 0;
                spouse.doEmote(spouseWon ? 56 : 16);
                string key = spouseWon ? "spouse.fun.datenight.reply_game_spouse_win" : "spouse.fun.datenight.reply_game_player_win";
                PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get(key, tokens), "$h");
            }
            else if (ans == "dance")
            {
                LivingVisualFxService.SpawnMusicalNotesWave(loc, spouse, 6);
                GrantStaminaCoopSafe(target, spouse, 20f);
                try { target.changeFriendship(25, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                spouse.doEmote(20);

                if (target.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
                {
                    try
                    {
                        var buff = new Buff(
                            id: "ValleyBuddies_CozyDateNight",
                            displayName: I18n.Get("spouse.fun.datenight.buff_name"),
                            iconTexture: Game1.buffsIcons,
                            iconSheetIndex: 4,
                            duration: 120000,
                            effects: new BuffEffects { LuckLevel = { 1f } });
                        Game1.player?.applyBuff(buff);
                    }
                    catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                }

                PortraitDialogueHelper.ShowPortraitDialogue(
                    spouse,
                    I18n.Get(roommate ? "spouse.fun.datenight.reply_dance.roommate" : "spouse.fun.datenight.reply_dance", tokens),
                    roommate ? "$h" : "$l");
            }
        });
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 7. FUNNY CONSPIRACIES WITH YOUR PET (08:30 - 20:30, max 1/day)
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckPetConspiracy(Farmer farmer, NPC spouse, string pairKey)
    {
        if (_didPetTalkToday.Contains(pairKey)) return false;
        if (Game1.timeOfDay < 830 || Game1.timeOfDay > 2030) return false;
        if (spouse.currentLocation?.characters == null) return false;
        if (!CanSpeakAmbient(spouse)) return false;

        Pet? nearPet = FindNearbyPet(spouse.currentLocation, spouse.Tile, 4.5f);
        if (nearPet == null) return false;

        TriggerPetConspiracy(farmer, spouse, nearPet, pairKey, isTest: false);
        return true;
    }

    private static Pet? FindNearbyPet(GameLocation loc, Vector2 originTile, float maxTiles)
    {
        if (loc.characters == null) return null;
        Pet? best = null;
        float bestDist = maxTiles;
        for (int i = 0; i < loc.characters.Count; i++)
        {
            if (loc.characters[i] is Pet p)
            {
                float d = Vector2.Distance(originTile, p.Tile);
                if (d <= bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
        }
        return best;
    }

    private void TriggerPetConspiracy(Farmer farmer, NPC spouse, Pet? pet, string pairKey, bool isTest)
    {
        if (!isTest)
            _didPetTalkToday.Add(pairKey);

        GameLocation? loc = spouse.currentLocation ?? farmer.currentLocation;
        string petName = pet?.displayName ?? pet?.Name ?? I18n.Get("spouse.fun.pet.fallback_name");

        if (pet != null)
        {
            spouse.faceGeneralDirection(pet.Position);
            pet.faceGeneralDirection(spouse.Position);
            pet.doEmote(20);
            string sound = (pet.petType.Value ?? string.Empty).Contains("Cat", StringComparison.OrdinalIgnoreCase)
                ? "cat"
                : ((pet.petType.Value ?? string.Empty).Contains("Dog", StringComparison.OrdinalIgnoreCase) ? "dog_bark" : "dwop");
            try { loc?.playSound(sound); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }
        else
        {
            try { loc?.playSound("dwop"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        spouse.doEmote(32);
        string key = $"spouse.fun.pet.v{Game1.random.Next(1, 5)}";
        string text = I18n.Get(key, new
        {
            petName,
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        });
        SpeakBubble(spouse, text, 4600);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 8. FIRST DAY OF SEASON WELCOME + QUICK MINI-DEBATES
    // ═══════════════════════════════════════════════════════════════════════

    private bool TryCheckSeasonWelcome(Farmer farmer, NPC spouse, string pairKey, float dist)
    {
        if (Game1.dayOfMonth != 1) return false;
        if (_didSeasonWelcomeToday.Contains(pairKey)) return false;
        if (Game1.timeOfDay < 620 || Game1.timeOfDay > 1200) return false;
        if (dist > 8.0f) return false;

        string seasonKey = GetCurrentSeasonYearKey();
        var hist = GetOrCreateHistory(pairKey);
        if (string.Equals(hist.LastSeasonKey, seasonKey, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!CanSpeakAmbient(spouse)) return false;

        TriggerSeasonWelcome(farmer, spouse, pairKey, isTest: false);
        return true;
    }

    private void TriggerSeasonWelcome(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest)
        {
            _didSeasonWelcomeToday.Add(pairKey);
            var hist = GetOrCreateHistory(pairKey);
            hist.LastSeasonKey = GetCurrentSeasonYearKey();
            SaveHistory();
        }

        bool roommate = IsRoommate(farmer, spouse);
        string season = (Game1.currentSeason ?? "spring").ToLowerInvariant();
        if (season is not ("spring" or "summer" or "fall" or "winter"))
            season = "spring";

        string key = roommate ? $"spouse.fun.season.{season}.roommate" : $"spouse.fun.season.{season}";
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(20);
        string text = I18n.Get(key, new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        });
        SpeakBubble(spouse, text, 4600);
    }

    private bool TryCheckMiniDebate(Farmer farmer, NPC spouse, string pairKey, float dist)
    {
        if (_didDebateToday.Contains(pairKey) || _didInteractiveToday.Contains(pairKey) || Evenings.EveningModule.IsTimeForTwo(spouse)) return false;
        if (Game1.timeOfDay < 1600 || Game1.timeOfDay > 2030) return false;
        if (dist > 7.0f) return false;

        var hist = GetOrCreateHistory(pairKey);
        if (GetCurrentTotalDays() - hist.LastDebateDay < 5) return false;
        if (Game1.random.NextDouble() > 0.18) return false;
        if (!CanOpenInteractivePrompt(farmer, pairKey, isTestOverride: false)) return false;

        TriggerMiniDebate(farmer, spouse, pairKey, isTest: false);
        return true;
    }

    private void TriggerMiniDebate(Farmer farmer, NPC spouse, string pairKey, bool isTest)
    {
        if (!isTest)
        {
            _didDebateToday.Add(pairKey);
            _didInteractiveToday.Add(pairKey);
            var hist = GetOrCreateHistory(pairKey);
            hist.LastDebateDay = GetCurrentTotalDays();
            SaveHistory();
        }

        bool roommate = IsRoommate(farmer, spouse);
        GameLocation? loc = spouse.currentLocation ?? farmer.currentLocation;
        var tokens = new
        {
            playerName = farmer.displayName ?? farmer.Name,
            npcName = spouse.displayName ?? spouse.Name
        };

        spouse.Halt();
        spouse.faceGeneralDirection(farmer.Position);
        spouse.doEmote(8);

        bool foodDebate = Game1.random.Next(2) == 0;
        if (foodDebate)
        {
            string intro = I18n.Get(roommate ? "spouse.fun.debate.food.intro.roommate" : "spouse.fun.debate.food.intro", tokens);
            string prompt = I18n.Get("spouse.fun.debate.food.prompt", tokens);
            var options = new[]
            {
                new Response("pizza", I18n.Get("spouse.fun.debate.food.opt_pizza")),
                new Response("salad", I18n.Get("spouse.fun.debate.food.opt_salad"))
            };

            PortraitDialogueHelper.ShowPortraitThenQuestion(spouse, intro, "$h", prompt, options, (who, ans) =>
            {
                Farmer target = who ?? farmer;
                if (ans == "pizza")
                {
                    DeliverItemCoopSafe(target, spouse, "(O)206");
                    try { target.changeFriendship(15, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    try { loc?.playSound("coin"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get("spouse.fun.debate.food.reply_pizza", tokens), "$h");
                }
                else if (ans == "salad")
                {
                    DeliverItemCoopSafe(target, spouse, "(O)196");
                    try { target.changeFriendship(15, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    try { loc?.playSound("coin"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get("spouse.fun.debate.food.reply_salad", tokens), "$h");
                }
            });
        }
        else
        {
            string intro = I18n.Get(roommate ? "spouse.fun.debate.drink.intro.roommate" : "spouse.fun.debate.drink.intro", tokens);
            string prompt = I18n.Get("spouse.fun.debate.drink.prompt", tokens);
            var options = new[]
            {
                new Response("coffee", I18n.Get("spouse.fun.debate.drink.opt_coffee")),
                new Response("tea", I18n.Get("spouse.fun.debate.drink.opt_tea"))
            };

            PortraitDialogueHelper.ShowPortraitThenQuestion(spouse, intro, "$h", prompt, options, (who, ans) =>
            {
                Farmer target = who ?? farmer;
                if (ans == "coffee")
                {
                    DeliverItemCoopSafe(target, spouse, "(O)395");
                    try { target.changeFriendship(15, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    try { loc?.playSound("coin"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get("spouse.fun.debate.drink.reply_coffee", tokens), "$h");
                }
                else if (ans == "tea")
                {
                    DeliverItemCoopSafe(target, spouse, "(O)614");
                    try { target.changeFriendship(15, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    try { loc?.playSound("coin"); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    PortraitDialogueHelper.ShowPortraitDialogue(spouse, I18n.Get("spouse.fun.debate.drink.reply_tea", tokens), "$h");
                }
            });
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // QA COMMAND: vb_test_spouse_fun <kind> [npcName]
    // ═══════════════════════════════════════════════════════════════════════

    public bool TryTriggerTestFun(string? kindArg, string? npcNameArg, out string report)
    {
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first before running vb_test_spouse_fun.";
            return false;
        }

        string kind = (kindArg ?? string.Empty).Trim().ToLowerInvariant();
        if (kind is not ("blanket" or "quirk" or "prank" or "hint" or "injured" or "date_night" or "pet_talk" or "season_debate"))
        {
            report = "Usage: vb_test_spouse_fun <blanket|quirk|prank|hint|injured|date_night|pet_talk|season_debate> [npcName]";
            return false;
        }

        Farmer farmer = Game1.player;
        NPC? spouse = null;
        bool unmarriedFallback = false;

        if (!string.IsNullOrWhiteSpace(npcNameArg))
        {
            spouse = Game1.getCharacterFromName(npcNameArg.Trim());
            if (spouse == null)
            {
                report = $"Villager '{npcNameArg}' not found.";
                return false;
            }
            unmarriedFallback = !EnumerateFarmerSpouses(farmer).Any(s => string.Equals(s.Name, spouse.Name, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            spouse = EnumerateFarmerSpouses(farmer).FirstOrDefault();
            if (spouse == null)
            {
                unmarriedFallback = true;
                var loc = farmer.currentLocation;
                if (loc?.characters != null)
                {
                    spouse = loc.characters
                        .Where(c => c != null && c.IsVillager && !c.IsInvisible)
                        .OrderBy(c => Vector2.Distance(c.Tile, farmer.Tile))
                        .FirstOrDefault();
                }
                spouse ??= Game1.getCharacterFromName("Abigail");
            }
        }

        if (spouse == null)
        {
            report = "Could not resolve any spouse or villager to test.";
            return false;
        }

        string pairKey = MakePairKey(farmer, spouse);
        string fallbackNote = unmarriedFallback ? " (QA unmarried fallback)" : string.Empty;

        switch (kind)
        {
            case "blanket":
                TriggerBlanketDream(farmer, spouse, pairKey, isTest: true);
                report = $"Triggered 'blanket' for {spouse.Name}{fallbackNote}.";
                return true;
            case "quirk":
                TriggerQuirkyHabit(farmer, spouse, pairKey, isTest: true);
                report = $"Triggered 'quirk' for {spouse.Name}{fallbackNote}.";
                return true;
            case "prank":
                TriggerPrank(farmer, spouse, pairKey, isTest: true);
                report = $"Triggered interactive 'prank' for {spouse.Name}{fallbackNote}.";
                return true;
            case "hint":
                if (farmer.ActiveItem != null && spouse.getGiftTasteForThisItem(farmer.ActiveItem) == NPC.gift_taste_love)
                    TriggerLovedGiftHint(farmer, spouse, pairKey, farmer.ActiveItem.DisplayName, isTest: true);
                else if (farmer.hat.Value != null && IsFunnyHat(farmer.hat.Value.Name, farmer.hat.Value.ItemId))
                    TriggerFunnyHatHint(farmer, spouse, pairKey, farmer.hat.Value.DisplayName, isTest: true);
                else
                    TriggerPassByHint(farmer, spouse, pairKey, isTest: true);
                report = $"Triggered 'hint' for {spouse.Name}{fallbackNote}.";
                return true;
            case "injured":
                TriggerInjuredRescue(farmer, spouse, pairKey, isTest: true);
                report = $"Triggered 'injured' rescue (+35 HP) for {spouse.Name}{fallbackNote}.";
                return true;
            case "date_night":
                TriggerDateNight(farmer, spouse, pairKey, isTest: true);
                report = $"Triggered 'date_night' for {spouse.Name}{fallbackNote}.";
                return true;
            case "pet_talk":
                var pet = spouse.currentLocation != null ? FindNearbyPet(spouse.currentLocation, spouse.Tile, 25f) : null;
                TriggerPetConspiracy(farmer, spouse, pet, pairKey, isTest: true);
                report = $"Triggered 'pet_talk' for {spouse.Name} (pet='{pet?.Name ?? "fallback"}'){fallbackNote}.";
                return true;
            case "season_debate":
                TriggerSeasonWelcome(farmer, spouse, pairKey, isTest: true);
                DelayedAction.functionAfterDelay(() =>
                {
                    try { TriggerMiniDebate(farmer, spouse, pairKey, isTest: true); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                }, 400);
                report = $"Triggered 'season_debate' (season welcome + dinner/drink mini-debate) for {spouse.Name}{fallbackNote}.";
                return true;
        }

        report = "Unknown test kind.";
        return false;
    }
}
