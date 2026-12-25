namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

public sealed class CharacterChatterLineData
{
    public string Id { get; set; } = string.Empty;
    public int Emote { get; set; } = 0;
    public string En { get; set; } = string.Empty;
    public string Es { get; set; } = string.Empty;
}

public sealed class ChatterPackFile
{
    public Dictionary<string, Dictionary<string, List<CharacterChatterLineData>>> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Dictionary<string, List<CharacterChatterLineData>>> Archetypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Per-character personal ambient commentary engine ("assets/chatter/*.json").
/// Handles both intimate companion stroll reflections (~55-85s) and spontaneous solo town observations
/// when the farmer passes nearby (<= 11 tiles), with anti-repeat memory, Co-op chat echo, and vb_test_chatter.
/// </summary>
public sealed class CharacterAmbientChatterService
{
    public static CharacterAmbientChatterService Instance { get; } = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private const float TownChatterWitnessTiles = 11.0f;
    private const float ChatterChatEchoMaxTiles = 12.0f;
    private const ulong GlobalTownChatterCooldownTicks = 55 * 60; // 55s
    private const ulong PerNpcTownCooldownTicks = 210 * 60;       // 210s
    private const int RecentLineHistoryCap = 24;

    private static readonly Color ChatterChatColor = new(220, 235, 215);

    private readonly Dictionary<string, Dictionary<string, List<CharacterChatterLineData>>> _characterBank = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, List<CharacterChatterLineData>>> _archetypeBank = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _companionNextChatterTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _npcLastChatterTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _recentLineIds = new();

    private ulong _lastTownChatterTick = 0;
    private ulong _lastUpdateTick = 0;

    public bool IsSveDetected { get; private set; }
    public int LoadedCharacterCount => _characterBank.Count;
    public int LoadedArchetypeCount => _archetypeBank.Count;
    public int TotalLinesLoaded { get; private set; }
    public int VanillaCharactersLoaded { get; private set; }
    public int SveCharactersLoaded { get; private set; }
    public int CustomCharactersLoaded { get; private set; }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _characterBank.Clear();
        _archetypeBank.Clear();
        ResetAll();

        TotalLinesLoaded = 0;
        VanillaCharactersLoaded = 0;
        SveCharactersLoaded = 0;
        CustomCharactersLoaded = 0;

        if (helper == null) return;

        string chatterDir = Path.Combine(helper.DirectoryPath, "assets", "chatter");
        if (!Directory.Exists(chatterDir))
        {
            monitor?.Log($"[CharacterChatter] Directory not found: {chatterDir}", LogLevel.Warn);
            return;
        }

        foreach (string f in Directory.GetFiles(chatterDir, "vanilla_*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            VanillaCharactersLoaded += LoadPackFile(f, monitor);

        IsSveDetected = helper.ModRegistry.IsLoaded("FlashShifter.StardewValleyExpandedCP")
                     || helper.ModRegistry.IsLoaded("FlashShifter.SVECode");
        if (IsSveDetected)
        {
            foreach (string f in Directory.GetFiles(chatterDir, "sve_*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                SveCharactersLoaded += LoadPackFile(f, monitor);
        }

        try
        {
            foreach (string f in Directory.GetFiles(chatterDir, "custom_*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                CustomCharactersLoaded += LoadPackFile(f, monitor);
        }
        catch (Exception ex)
        {
            monitor?.Log($"[CharacterChatter] Could not enumerate custom chatter packs: {ex.Message}", LogLevel.Trace);
        }

        monitor?.Log(
            $"[CharacterChatter] Loaded {LoadedCharacterCount} character banks, {LoadedArchetypeCount} archetypes, {TotalLinesLoaded} personal lines " +
            $"(Vanilla={VanillaCharactersLoaded}, SVE={SveCharactersLoaded} [installed={IsSveDetected}], Custom={CustomCharactersLoaded}).",
            LogLevel.Info);
    }

    private int LoadPackFile(string fullPath, IMonitor? monitor)
    {
        if (!File.Exists(fullPath)) return 0;

        try
        {
            string raw = File.ReadAllText(fullPath);
            var pack = JsonSerializer.Deserialize<ChatterPackFile>(raw, JsonOpts);
            if (pack == null) return 0;

            int newChars = 0;

            if (pack.Characters != null)
            {
                foreach (var (charName, catMap) in pack.Characters)
                {
                    if (string.IsNullOrWhiteSpace(charName) || catMap == null) continue;
                    string key = charName.Trim();
                    if (!_characterBank.TryGetValue(key, out var targetMap))
                    {
                        targetMap = new Dictionary<string, List<CharacterChatterLineData>>(StringComparer.OrdinalIgnoreCase);
                        _characterBank[key] = targetMap;
                        newChars++;
                    }
                    MergeCategoryMap(key, targetMap, catMap);
                }
            }

            if (pack.Archetypes != null)
            {
                foreach (var (archName, catMap) in pack.Archetypes)
                {
                    if (string.IsNullOrWhiteSpace(archName) || catMap == null) continue;
                    string key = archName.Trim();
                    if (!_archetypeBank.TryGetValue(key, out var targetMap))
                    {
                        targetMap = new Dictionary<string, List<CharacterChatterLineData>>(StringComparer.OrdinalIgnoreCase);
                        _archetypeBank[key] = targetMap;
                    }
                    MergeCategoryMap($"arch_{key}", targetMap, catMap);
                }
            }

            return newChars;
        }
        catch (Exception ex)
        {
            monitor?.Log($"[CharacterChatter] Failed to parse '{Path.GetFileName(fullPath)}': {ex.Message}", LogLevel.Warn);
            return 0;
        }
    }

    private void MergeCategoryMap(
        string ownerPrefix,
        Dictionary<string, List<CharacterChatterLineData>> dest,
        Dictionary<string, List<CharacterChatterLineData>> source)
    {
        foreach (var (catName, lines) in source)
        {
            if (string.IsNullOrWhiteSpace(catName) || lines == null) continue;
            string catKey = catName.Trim().ToLowerInvariant();
            if (!dest.TryGetValue(catKey, out var list))
            {
                list = new List<CharacterChatterLineData>();
                dest[catKey] = list;
            }

            foreach (var line in lines)
            {
                if (line == null || (string.IsNullOrWhiteSpace(line.En) && string.IsNullOrWhiteSpace(line.Es)))
                    continue;
                if (string.IsNullOrWhiteSpace(line.Id))
                    line.Id = $"{ownerPrefix}_{catKey}_{list.Count + 1}";
                list.Add(line);
                TotalLinesLoaded++;
            }
        }
    }

    public void ResetDaily()
    {
        _companionNextChatterTick.Clear();
        _npcLastChatterTick.Clear();
        _lastTownChatterTick = 0;
    }

    public void ResetAll()
    {
        ResetDaily();
        _recentLineIds.Clear();
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableCharacterAmbientChatter || cfg.QuietPhotoMode || !cfg.EnableVillagerChildRecognition))
        {
            if (!cfg.EnableMod || !cfg.EnableCharacterAmbientChatter || cfg.QuietPhotoMode)
                _companionNextChatterTick.Clear();
        }
    }

    public void Update(ulong gameTick)
    {
        _lastUpdateTick = gameTick;
        if (!Context.IsWorldReady || Game1.paused) return;
        if (Game1.IsMultiplayer && !Context.IsMainPlayer) return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableCharacterAmbientChatter == false || ModEntry.Config?.QuietPhotoMode == true) return;
        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp) return;

        // Check every 1 second (60 ticks)
        if (gameTick % 60 != 0) return;

        var farmers = GetOnlineFarmersSafe();
        if (farmers.Count == 0) return;

        // 1. Companion stroll chatter (~55-85s natural reflections toward accompanying player)
        if (TryProcessCompanionChatter(gameTick, farmers))
            return;

        // 2. Solo town ambient chatter when player passes close to villagers (<= 11 tiles)
        TryProcessTownSoloChatter(gameTick, farmers);
    }

    private bool TryProcessCompanionChatter(ulong gameTick, List<Farmer> farmers)
    {
        foreach (var farmer in farmers)
        {
            var loc = farmer.currentLocation;
            if (loc == null || loc.currentEvent != null) continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc)) continue;

            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID);
            if (follower == null || follower.currentLocation != loc || follower.isSleeping.Value || follower.IsInvisible)
                continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(follower))
                continue;

            if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(follower.Name))
                continue;
            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(follower.Name))
                continue;
            if (ValleyGossipService.Instance.IsNpcInActiveGossip(follower.Name))
                continue;
            if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(follower.Name))
                continue;
            if (LivingEventManager.Instance.IsNpcWalkingInApproach(follower.Name))
                continue;
            if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(follower.Name))
                continue;
            if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(follower.Name))
                continue;
            if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(follower.Name))
                continue;
            if (LivingTownPerformancesService.Instance.IsNpcPerforming(follower.Name))
                continue;
            if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(follower.Name, out _))
                continue;
            if (NpcActionExecutor.Instance.IsNpcDismissingOrReturning(follower.Name))
                continue;

            if (!_companionNextChatterTick.TryGetValue(follower.Name, out ulong nextTick))
            {
                // Initial stagger 40-70s after recruiting
                _companionNextChatterTick[follower.Name] = gameTick + (ulong)Game1.random.Next(2400, 4200);
                continue;
            }

            if (gameTick < nextTick) continue;
            if (Vector2.Distance(follower.Tile, farmer.Tile) > 8.0f) continue;

            // Next cadence 80-120 seconds (4800-7200 ticks)
            _companionNextChatterTick[follower.Name] = gameTick + (ulong)Game1.random.Next(4800, 7200);
            _npcLastChatterTick[follower.Name] = gameTick;

            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, follower, gameTick))
                continue;

            // ~38% probabilidad reducida para evitar comentarios encadenados
            if (Game1.random.NextDouble() > 0.62)
                continue;

            string cat = ResolveBestCategory(follower, loc, isCompanionMode: true);
            if (EmitChatterLine(follower, loc, farmer, cat, faceTarget: farmer.Tile, isCompanionMode: true))
                return true;
        }
        return false;
    }

    private void TryProcessTownSoloChatter(ulong gameTick, List<Farmer> farmers)
    {
        if (_lastTownChatterTick > 0 && gameTick < _lastTownChatterTick + GlobalTownChatterCooldownTicks)
            return;

        var checkedLocs = new HashSet<GameLocation>();
        var candidates = new List<(NPC Npc, Farmer Witness, GameLocation Loc)>();

        foreach (var farmer in farmers)
        {
            var loc = farmer.currentLocation;
            if (loc == null || loc.currentEvent != null) continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc)) continue;
            if (Saloon.SaloonAtmosphereService.Instance.ShouldClaimSaloon(loc)) continue;
            if (!checkedLocs.Add(loc)) continue;

            foreach (var ch in loc.characters)
            {
                if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value)
                    continue;
                if (UmbraPreDawnGate.IsSuppressedNpc(ch))
                    continue;
                if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(ch.Name))
                    continue;
                if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(ch.Name))
                    continue;
                if (ValleyGossipService.Instance.IsNpcInActiveGossip(ch.Name))
                    continue;
                if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(ch.Name))
                    continue;
                if (LivingEventManager.Instance.IsNpcWalkingInApproach(ch.Name))
                    continue;
                if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(ch.Name))
                    continue;
                if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(ch.Name))
                    continue;
                if (PlayerBirthdayService.Instance.IsNpcApproachingForBirthday(ch.Name))
                    continue;
                if (LivingTownPerformancesService.Instance.IsNpcPerforming(ch.Name))
                    continue;
                if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(ch.Name, out bool isManaged) || isManaged)
                    continue;
                if (NpcActionExecutor.Instance.IsNpcDismissingOrReturning(ch.Name))
                    continue;
                if (_npcLastChatterTick.TryGetValue(ch.Name, out ulong lastSpoke) && gameTick < lastSpoke + PerNpcTownCooldownTicks)
                    continue;
                if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, ch, gameTick))
                    continue;

                Farmer? witness = farmers.FirstOrDefault(f =>
                    f.currentLocation == loc && Vector2.Distance(f.Tile, ch.Tile) <= TownChatterWitnessTiles);
                if (witness == null)
                    continue;

                candidates.Add((ch, witness, loc));
            }
        }

        if (candidates.Count == 0) return;

        // ~35% menos probabilidad en paseos por el pueblo
        if (Game1.random.NextDouble() > 0.65)
        {
            _lastTownChatterTick = gameTick;
            return;
        }

        var picked = candidates[Game1.random.Next(candidates.Count)];
        string cat = ResolveBestCategory(picked.Npc, picked.Loc, isCompanionMode: false);

        if (EmitChatterLine(picked.Npc, picked.Loc, picked.Witness, cat, faceTarget: null, isCompanionMode: false))
        {
            _lastTownChatterTick = gameTick;
            _npcLastChatterTick[picked.Npc.Name] = gameTick;
        }
    }

    private string ResolveBestCategory(NPC npc, GameLocation loc, bool isCompanionMode)
    {
        var choices = new List<(string Cat, int Weight)>();
        string locName = loc.NameOrUniqueName ?? string.Empty;

        if (LocationClimateHelper.IsSnowingEffectively(loc)) choices.Add(("snow", 5));
        else if (LocationClimateHelper.IsRainingEffectively(loc)) choices.Add(("rain", 5));

        if (Game1.timeOfDay >= 1800) choices.Add(("evening", 4));

        if (LocationClimateHelper.IsTropicalOrIsland(loc))
        {
            choices.Add(("island", 6));
            choices.Add(("beach", 4));
        }
        else if (LocationClimateHelper.IsDesertOrArid(loc))
        {
            choices.Add(("desert", 6));
        }
        else if (loc is Farm || loc.IsGreenhouse || locName.Contains("Greenhouse", StringComparison.OrdinalIgnoreCase))
            choices.Add(("farm", 5));
        else if (locName.Equals("Saloon", StringComparison.OrdinalIgnoreCase) || locName.Contains("Saloon", StringComparison.OrdinalIgnoreCase))
            choices.Add(("saloon", 5));
        else if (loc is Beach || locName.Contains("Beach", StringComparison.OrdinalIgnoreCase))
            choices.Add(("beach", 5));

        choices.Add((isCompanionMode ? "companion_stroll" : "town_solo", 6));

        var bank = ResolveBankForNpc(npc);
        if (bank != null)
        {
            var valid = choices.Where(c => bank.ContainsKey(c.Cat) && bank[c.Cat].Count > 0).ToList();
            if (valid.Count > 0)
            {
                int total = valid.Sum(v => v.Weight);
                int roll = Game1.random.Next(total);
                int run = 0;
                foreach (var v in valid)
                {
                    run += v.Weight;
                    if (roll < run) return v.Cat;
                }
            }
            var anyNonEmpty = bank.Keys.Where(k => bank[k].Count > 0).ToList();
            if (anyNonEmpty.Count > 0)
                return anyNonEmpty[Game1.random.Next(anyNonEmpty.Count)];
        }

        return isCompanionMode ? "companion_stroll" : "town_solo";
    }

    private Dictionary<string, List<CharacterChatterLineData>>? ResolveBankForNpc(NPC npc)
    {
        if (_characterBank.TryGetValue(npc.Name, out var exact))
            return exact;

        string archetype = ResolveArchetypeKey(npc);
        if (_archetypeBank.TryGetValue(archetype, out var archMap))
            return archMap;

        return _archetypeBank.Values.FirstOrDefault();
    }

    private static string ResolveArchetypeKey(NPC npc)
    {
        if (npc.Age == NPC.child || CavePersonalityRegistry.ResolveProfile(npc).IsChildProtected)
            return "child_playful";

        return npc.Manners switch
        {
            1 => "warm",
            2 => "reserved",
            _ => npc.SocialAnxiety == 0 ? "cheerful" : "practical"
        };
    }

    private bool EmitChatterLine(
        NPC speaker,
        GameLocation loc,
        Farmer witness,
        string category,
        Vector2? faceTarget,
        bool isCompanionMode)
    {
        // Dedicated youthful family voice for grown children (never generic adult villager chatter)
        if (GrownChildren.GrownChildRegistryService.Instance.TryGetProfile(speaker.Name, out var childProfile) && childProfile != null)
        {
            return EmitGrownChildChatterLine(speaker, childProfile, loc, witness, faceTarget, isCompanionMode);
        }

        // v8.4.0 Occasional warm pride line from the player's spouse when an expanded child is running a family branch (22%)
        if (witness != null
            && !string.IsNullOrWhiteSpace(witness.spouse)
            && string.Equals(witness.spouse, speaker.Name, StringComparison.OrdinalIgnoreCase)
            && Game1.random.NextDouble() < 0.22
            && TryEmitSpouseOrPartnerEmpireChatter(speaker, loc, witness, faceTarget, isCompanionMode, isSpouseMode: true))
        {
            return true;
        }

        // v8.4.0 Occasional warm commentary from a child's married partner helping on an expanded estate (28%)
        if (witness != null
            && ModEntry.Config?.EnableGrownChildMarriage != false
            && GrownChildren.GrownChildRegistryService.Instance.IsPartnerOfGrownChild(speaker, out var marriedChild)
            && marriedChild != null && marriedChild.IsMarried && marriedChild.IsExpansionActive
            && Game1.random.NextDouble() < 0.28
            && TryEmitSpouseOrPartnerEmpireChatter(speaker, loc, witness, faceTarget, isCompanionMode, isSpouseMode: false, forcedChild: marriedChild))
        {
            return true;
        }

        // Occasional warm valley-wide villager recognition chatter admiring the farmer's grown child (12%)
        if (ModEntry.Config?.EnableVillagerChildRecognition != false
            && speaker.Age != 2
            && !GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(speaker)
            && !GrownChildren.GrownChildRegistryService.Instance.IsPartnerOfGrownChild(speaker)
            && !string.Equals(witness?.spouse, speaker.Name, StringComparison.OrdinalIgnoreCase)
            && Game1.random.NextDouble() < 0.12
            && TryEmitVillagerChildAdmirationChatter(speaker, loc, witness, faceTarget, isCompanionMode))
        {
            return true;
        }

        var bank = ResolveBankForNpc(speaker);
        if (bank == null) return false;

        List<CharacterChatterLineData>? list = null;
        if (!bank.TryGetValue(category, out list) || list.Count == 0)
        {
            list = bank.Values.FirstOrDefault(v => v.Count > 0);
        }
        if (list == null || list.Count == 0) return false;

        var fresh = list.Where(l => !_recentLineIds.Contains(l.Id)).ToList();
        var pool = fresh.Count > 0 ? fresh : list;
        var chosen = pool[Game1.random.Next(pool.Count)];

        _recentLineIds.Enqueue(chosen.Id);
        while (_recentLineIds.Count > RecentLineHistoryCap)
            _recentLineIds.Dequeue();

        if (faceTarget.HasValue && !speaker.isMoving())
            speaker.faceGeneralDirection(faceTarget.Value * 64f);
        if (chosen.Emote > 0)
            speaker.doEmote(chosen.Emote);

        string activeLang = ValleyBuddies.Utilities.I18n.GetActiveLanguageCode();
        string enRendered = FormatText(chosen.En, speaker, witness, "en");
        string esRendered = FormatText(chosen.Es, speaker, witness, "es");
        string localTemplate = ValleyBuddies.Utilities.AssetLocalizationService.Resolve(chosen.En, chosen.Es);
        string localText = FormatText(localTemplate, speaker, witness, activeLang);

        if (string.IsNullOrWhiteSpace(localText)) return false;

        int durationMs = Math.Clamp(2300 + localText.Length * 45, 2900, 5600);
        speaker.showTextAboveHead(localText, duration: durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, _lastUpdateTick, durationMs);

        string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
        string modeTag = isCompanionMode ? "Chatter-Buddy" : "Chatter-Solo";
        AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
            $"[{stamp} @ {loc.NameOrUniqueName} ({modeTag}/{category})] {speaker.displayName}: {localText}");

        var chatTokens = BuildChatterTokens(speaker, witness, activeLang);

        var onlineFarmers = GetOnlineFarmersSafe();
        foreach (var farmer in onlineFarmers)
        {
            if (farmer?.currentLocation == null) continue;
            if (!string.Equals(farmer.currentLocation.NameOrUniqueName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Vector2.Distance(farmer.Tile, speaker.Tile) > ChatterChatEchoMaxTiles)
                continue;

            if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            {
                if (ModEntry.Config?.EchoNpcConversationsToChat != false && !string.Equals(ModEntry.Config?.BubbleDisplayMode, "OverheadOnly", StringComparison.OrdinalIgnoreCase))
                {
                    Utilities.NpcChatEcho.Add(speaker, speaker.displayName, localText, ChatterChatColor);
                }
            }
            else if (Game1.IsMultiplayer)
            {
                ModEntry.MultiplayerSync?.SendBanterChatEcho(
                    farmer.UniqueMultiplayerID,
                    speaker,
                    localText,
                    enRendered,
                    esRendered,
                    isCompanionChat: false,
                    isPersonalChatter: true,
                    maxDistanceTiles: ChatterChatEchoMaxTiles,
                    enTemplate: chosen.En,
                    esTemplate: chosen.Es,
                    chatTokens: chatTokens);
            }
        }

        return true;
    }

    private static Dictionary<string, string> BuildChatterTokens(NPC speaker, Farmer? viewer, string langCode)
    {
        // v9.0.2: token fallbacks resolved through i18n (11 languages) instead of EN/ES/ZH-only literals
        string farmerName = GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(speaker)
            ? GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(speaker, viewer)
            : (viewer?.displayName ?? viewer?.Name ?? Utilities.AssetLocalizationService.GetFarmerFallback(langCode));
        string rawFarm = viewer?.farmName?.Value ?? Game1.player?.farmName?.Value ?? string.Empty;
        string farmLabel = Utilities.AssetLocalizationService.FormatFarmLabel(rawFarm, langCode);

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["{farmer}"] = farmerName,
            ["{farm}"] = farmLabel,
            ["{npc}"] = speaker.displayName ?? speaker.Name
        };
    }

    private static string FormatText(string? raw, NPC speaker, Farmer? viewer, string langCode)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var tokens = BuildChatterTokens(speaker, viewer, langCode);
        string rendered = raw;
        foreach (var (key, val) in tokens)
        {
            rendered = Utilities.AssetLocalizationService.PutToken(rendered, key, val);
        }
        return rendered;
    }

    public bool TryTriggerTestChatter(string? npcName, string? category, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded world to test character ambient chatter.";
            return false;
        }
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            report = "Character ambient chatter runs on the multiplayer host.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        NPC? target = !string.IsNullOrWhiteSpace(npcName) ? Game1.getCharacterFromName(npcName) : null;
        if (target == null)
        {
            target = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(Game1.player.UniqueMultiplayerID)
                ?? loc.characters
                    .Where(c => c != null && c.IsVillager && !c.IsInvisible)
                    .OrderBy(c => Vector2.Distance(c.Tile, Game1.player.Tile))
                    .FirstOrDefault();
        }

        if (target == null)
        {
            report = $"No eligible villager found near you on '{loc.NameOrUniqueName}'. Pass an NPC name: vb_test_chatter Penny";
            return false;
        }

        var targetLoc = target.currentLocation ?? loc;

        // FIX 3a: Evaluate IsNpcBusyForAmbientBanter separately so isComp is populated before use.
        NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(target.Name, out bool isComp);
        string cat = !string.IsNullOrWhiteSpace(category)
            ? category.Trim().ToLowerInvariant()
            : ResolveBestCategory(target, targetLoc, isCompanionMode: isComp);

        // Pass isComp so the transcript tag (Chatter-Buddy vs Chatter-Solo) is accurate.
        if (!EmitChatterLine(target, targetLoc, Game1.player, cat, faceTarget: Game1.player.Tile, isCompanionMode: isComp))
        {
            report = $"No chatter line available for {target.Name} (category={cat}).";
            return false;
        }

        _ = _lastUpdateTick;
        report = $"Triggered personal chatter for {target.Name} [{cat}] at {targetLoc.NameOrUniqueName}.";
        return true;
    }

    private bool TryEmitVillagerChildAdmirationChatter(
        NPC speaker,
        GameLocation loc,
        Farmer? witness,
        Vector2? faceTarget,
        bool isCompanionMode)
    {
        if (witness == null || loc == null)
            return false;

        var reg = GrownChildren.GrownChildRegistryService.Instance;
        var ownerChildren = reg.GetAllProfiles()
            .Where(p => p != null && (p.OwnerFarmerId == witness.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)))
            .ToList();
        if (ownerChildren.Count == 0)
            return false;

        var child = ownerChildren[Game1.random.Next(ownerChildren.Count)];
        var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(child);
        string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, child.EffectiveTerritoryLocationName);

        bool useEmpireGossip = child.IsExpansionActive && Game1.random.NextDouble() < 0.50;
        string poolKey;
        int maxVariants;
        if (useEmpireGossip)
        {
            poolKey = "empire_gossip";
            maxVariants = 4;
        }
        else if (child.IsExpansionActive)
        {
            poolKey = "empire";
            maxVariants = 6;
        }
        else if (child.BigCottageUpgraded)
        {
            poolKey = "big_cottage";
            maxVariants = 4;
        }
        else if (child.IsIndependent && child.IsRancher)
        {
            poolKey = "rancher";
            maxVariants = 4;
        }
        else if (child.IsIndependent && child.IsFisher)
        {
            poolKey = "fisher";
            maxVariants = 3;
        }
        else if (child.IsIndependent)
        {
            poolKey = "farmer";
            maxVariants = 4;
        }
        else
        {
            poolKey = "home";
            maxVariants = 5;
        }

        var variants = Enumerable.Range(1, maxVariants).ToList();
        var fresh = variants.Where(v => !_recentLineIds.Contains($"gc_chatter_admire_{poolKey}_v{v}")).ToList();
        var pool = fresh.Count > 0 ? fresh : variants;
        int chosen = pool[Game1.random.Next(pool.Count)];
        string lineId = $"gc_chatter_admire_{poolKey}_v{chosen}";

        string i18nKey = useEmpireGossip
            ? $"grown_child.villager_gossip.empire.v{chosen}"
            : $"grown_child.villager_praise.{poolKey}.v{chosen}";
        string localText = ValleyBuddies.Utilities.I18n.Get(i18nKey, new
        {
            childName = child.DisplayName,
            farmerName = witness.displayName ?? witness.Name,
            villagerName = speaker.displayName ?? speaker.Name,
            location = childLocLabel
        });
        if (string.IsNullOrWhiteSpace(localText))
            return false;

        _recentLineIds.Enqueue(lineId);
        while (_recentLineIds.Count > RecentLineHistoryCap)
            _recentLineIds.Dequeue();

        if (faceTarget.HasValue && !speaker.isMoving())
            speaker.faceGeneralDirection(faceTarget.Value * 64f);
        speaker.doEmote(20);

        int durationMs = Math.Clamp(2400 + localText.Length * 45, 3000, 5600);
        speaker.showTextAboveHead(localText, duration: durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, _lastUpdateTick, durationMs);

        string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
        string modeTag = isCompanionMode ? "Chatter-Buddy" : "Chatter-Solo";
        AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
            $"[{stamp} @ {loc.NameOrUniqueName} ({modeTag}/villager_child_praise)] {speaker.displayName}: {localText}");
        return true;
    }

    private const int SpouseEmpirePrideVariants = 4;
    private const int PartnerEmpireVariants = 12;
    private const int MarriedLoveChatterVariants = 8;

    private bool TryEmitSpouseOrPartnerEmpireChatter(
        NPC speaker,
        GameLocation loc,
        Farmer witness,
        Vector2? faceTarget,
        bool isCompanionMode,
        bool isSpouseMode,
        GrownChildren.GrownChildProfile? forcedChild = null)
    {
        GrownChildren.GrownChildProfile? targetChild = forcedChild;
        if (targetChild == null)
        {
            var expanded = GrownChildren.GrownChildRegistryService.Instance.GetAllProfiles()
                .Where(p => p != null && p.IsExpansionActive
                    && (p.OwnerFarmerId == witness.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)))
                .ToList();
            if (expanded.Count == 0)
                return false;
            targetChild = expanded[Game1.random.Next(expanded.Count)];
        }

        var terrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(targetChild);
        string locLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, targetChild.EffectiveTerritoryLocationName);
        string prefix = isSpouseMode ? "grown_child.spouse_empire_pride" : "grown_child.partner_empire";
        // spouse_empire_pride has v1..v4; partner_empire grew to v1..v12 with the Couple Heart & Banter Pack.
        var variants = Enumerable.Range(1, isSpouseMode ? SpouseEmpirePrideVariants : PartnerEmpireVariants).ToList();
        var fresh = variants.Where(v => !_recentLineIds.Contains($"{prefix}.v{v}")).ToList();
        var pool = fresh.Count > 0 ? fresh : variants;
        int chosen = pool[Game1.random.Next(pool.Count)];
        string lineKey = $"{prefix}.v{chosen}";

        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(targetChild, witness);
        string localText = ValleyBuddies.Utilities.I18n.Get(lineKey, new
        {
            childName = targetChild.DisplayName,
            location = locLabel,
            parentTitle
        });
        if (string.IsNullOrWhiteSpace(localText))
            return false;

        _recentLineIds.Enqueue(lineKey);
        while (_recentLineIds.Count > RecentLineHistoryCap)
            _recentLineIds.Dequeue();

        if (faceTarget.HasValue && !speaker.isMoving())
            speaker.faceGeneralDirection(faceTarget.Value * 64f);
        speaker.doEmote(20);

        int durationMs = Math.Clamp(2400 + localText.Length * 45, 3000, 5600);
        speaker.showTextAboveHead(localText, duration: durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, _lastUpdateTick, durationMs);

        string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
        string modeTag = isCompanionMode ? "Chatter-Buddy" : "Chatter-Solo";
        AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
            $"[{stamp} @ {loc.NameOrUniqueName} ({modeTag}/{(isSpouseMode ? "spouse_empire" : "partner_empire")})] {speaker.displayName}: {localText}");
        return true;
    }

    private static string ResolvePartnerDisplayName(GrownChildren.GrownChildProfile profile)
    {
        string partnerId = profile.PartnerNpcId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(partnerId))
            return string.Empty;
        var partner = Game1.getCharacterFromName(partnerId, mustBeVillager: false);
        return partner?.displayName ?? partnerId;
    }

    private bool EmitGrownChildChatterLine(
        NPC speaker,
        GrownChildren.GrownChildProfile profile,
        GameLocation loc,
        Farmer witness,
        Vector2? faceTarget,
        bool isCompanionMode)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? witness ?? Game1.player;
        string parentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = GrownChildren.GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);

        // v8.2.0 Contextual Mega-Bank: real location (~28%), weather/time mood (~22%), career (when independent, ~16%),
        // personality (v1..v4), gendered m/f bank, and classic Year-1/general pool — all anti-repeat filtered via _recentLineIds.
        string archKey = (profile.PersonalityArchetype ?? "Cozy").Trim().ToLowerInvariant();
        if (archKey is not ("adventurous" or "cozy" or "scholarly" or "shy" or "playful"))
            archKey = "cozy";
        string genderSuffix = GrownChildren.GrownChildRegistryService.ResolveGenderSuffix(profile);
        string? locKey = ResolveGrownChildLocationKey(speaker, profile, loc);
        string? moodKey = ResolveGrownChildMoodKey(loc);

        string PickFreshFrom(List<string> keys)
        {
            var freshList = keys.Where(k => !_recentLineIds.Contains(k)).ToList();
            var activePool = freshList.Count > 0 ? freshList : keys;
            return activePool[Game1.random.Next(activePool.Count)];
        }

        // Dynamic weighted bucket selection over ONLY eligible pools so absent location/mood never distorts probabilities
        var childTerrLoc = GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string childLocLabel = GrownChildren.GrownChildTerritoryHelper.ResolveLocationDisplayLabel(childTerrLoc, profile.EffectiveTerritoryLocationName);
        bool onIslandNow = GrownChildren.GrownChildTerritoryHelper.IsAllSeasonTerritory(loc)
            || string.Equals(loc.NameOrUniqueName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase);
        bool isEmpireBranch = profile.IsIndependent
            && (profile.IsExpansionActive
                || !string.Equals(profile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase));

        int wIsland = onIslandNow ? 34 : 0;
        int wEmpire = isEmpireBranch ? 28 : 0;
        int wLoc = locKey != null ? 24 : 0;
        int wMood = moodKey != null ? 18 : 0;
        int wCareer = profile.IsIndependent ? 14 : 0;
        bool hasMarriedPartner = profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId);
        int wLove = hasMarriedPartner ? 16 : 0;
        const int wPers = 12;
        const int wGendered = 11;
        const int wClassic = 6;
        int totalWeight = wIsland + wEmpire + wLoc + wMood + wCareer + wLove + wPers + wGendered + wClassic;
        int roll = Game1.random.Next(totalWeight);

        string chosenKey;
        if (roll < wIsland)
        {
            chosenKey = PickFreshFrom(new List<string>
            {
                $"grown_child.chatter.island.{genderSuffix}.v1",
                $"grown_child.chatter.island.{genderSuffix}.v2",
                $"grown_child.chatter.island.{genderSuffix}.v3",
                $"grown_child.chatter.island.{genderSuffix}.v4",
                $"grown_child.chatter.island.{genderSuffix}.v5"
            });
        }
        else if ((roll -= wIsland) < wEmpire)
        {
            chosenKey = PickFreshFrom(new List<string>
            {
                $"grown_child.chatter.empire.{genderSuffix}.v1",
                $"grown_child.chatter.empire.{genderSuffix}.v2",
                $"grown_child.chatter.empire.{genderSuffix}.v3",
                $"grown_child.chatter.empire.{genderSuffix}.v4",
                $"grown_child.chatter.empire.{genderSuffix}.v5"
            });
        }
        else if ((roll -= wEmpire) < wLoc)
        {
            chosenKey = PickFreshFrom(new List<string>
            {
                $"grown_child.chatter.loc.{locKey}.v1",
                $"grown_child.chatter.loc.{locKey}.v2",
                $"grown_child.chatter.loc.{locKey}.v3"
            });
        }
        else if ((roll -= wLoc) < wMood)
        {
            var moodKeys = new List<string>(4);
            if (loc.IsOutdoors || !string.Equals(moodKey, "morning", StringComparison.OrdinalIgnoreCase))
                moodKeys.Add($"grown_child.chatter.mood.{moodKey}.v1");
            moodKeys.Add($"grown_child.chatter.mood.{moodKey}.v2");
            moodKeys.Add($"grown_child.chatter.mood.{moodKey}.v3");
            moodKeys.Add($"grown_child.chatter.mood.{moodKey}.v4");
            chosenKey = PickFreshFrom(moodKeys);
        }
        else if ((roll -= wMood) < wCareer)
        {
            string careerKey = GrownChildren.GrownChildCareerRegistry.Resolve(profile).CareerI18nSlug;
            chosenKey = PickFreshFrom(new List<string>
            {
                $"grown_child.chatter.career.{careerKey}.{genderSuffix}.v1",
                $"grown_child.chatter.career.{careerKey}.{genderSuffix}.v2",
                $"grown_child.chatter.career.{careerKey}.{genderSuffix}.v3",
                $"grown_child.chatter.career.{careerKey}.{genderSuffix}.v4"
            });
        }
        else if ((roll -= wCareer) < wLove)
        {
            // Couple Heart & Banter Pack: affectionate lines about the married partner (only when wLove > 0).
            var loveKeys = new List<string>(MarriedLoveChatterVariants);
            for (int i = 1; i <= MarriedLoveChatterVariants; i++)
                loveKeys.Add($"grown_child.chatter.married_love.v{i}");
            chosenKey = PickFreshFrom(loveKeys);
        }
        else if ((roll -= wLove) < wPers)
        {
            var persKeys = new List<string>(4)
            {
                $"grown_child.chatter.pers.{archKey}.v1",
                $"grown_child.chatter.pers.{archKey}.v2",
                $"grown_child.chatter.pers.{archKey}.v4"
            };
            if (loc.IsOutdoors || !string.Equals(archKey, "cozy", StringComparison.OrdinalIgnoreCase))
                persKeys.Add($"grown_child.chatter.pers.{archKey}.v3");
            chosenKey = PickFreshFrom(persKeys);
        }
        else if ((roll -= wPers) < wGendered)
        {
            // v1..v8 are universal (valley/mountain/forest/beach/family/dreams); v9..v10 celebrate cottage/independence!
            int maxGenderIdx = profile.IsIndependent ? 10 : 8;
            var genderKeys = new List<string>(maxGenderIdx);
            for (int i = 1; i <= maxGenderIdx; i++)
            {
                if (!loc.IsOutdoors && i == 1 && string.Equals(genderSuffix, "m", StringComparison.OrdinalIgnoreCase))
                    continue;
                genderKeys.Add($"grown_child.chatter.{genderSuffix}.v{i}");
            }

            chosenKey = PickFreshFrom(genderKeys);
        }
        else
        {
            // Filter out savings/mini-farm lines while !IsIndependent or SavingsGold <= 0; add Year-1 home lines when living at home!
            bool canMentionSavingsAndGarden = profile.IsIndependent && profile.SavingsGold > 0;
            var candidateKeys = new List<string>(10);
            if (!profile.IsIndependent)
            {
                candidateKeys.Add("grown_child.chatter.home.v1");
                candidateKeys.Add("grown_child.chatter.home.v2");
                candidateKeys.Add("grown_child.chatter.home.v3");
            }

            int maxIdx = hasSpouse ? 8 : 6;
            for (int i = 1; i <= maxIdx; i++)
            {
                if (!canMentionSavingsAndGarden && (i == 2 || i == 4))
                    continue;
                candidateKeys.Add($"grown_child.chatter.v{i}");
            }

            chosenKey = PickFreshFrom(candidateKeys);
        }

        _recentLineIds.Enqueue(chosenKey);
        while (_recentLineIds.Count > RecentLineHistoryCap)
            _recentLineIds.Dequeue();

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName = profile.DisplayName,
            location = childLocLabel,
            savings = profile.SavingsGold.ToString(),
            partnerName = ResolvePartnerDisplayName(profile)
        };

        string localText = ValleyBuddies.Utilities.I18n.Get(chosenKey, tokens);
        if (string.IsNullOrWhiteSpace(localText))
            return false;

        if (faceTarget.HasValue && !speaker.isMoving())
            speaker.faceGeneralDirection(faceTarget.Value * 64f);
        speaker.doEmote(chosenKey.Length % 2 == 0 ? 20 : 32);

        int durationMs = Math.Clamp(2300 + localText.Length * 45, 2900, 5600);
        speaker.showTextAboveHead(localText, duration: durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, _lastUpdateTick, durationMs);

        string stamp = Game1.getTimeOfDayString(Game1.timeOfDay);
        string modeTag = isCompanionMode ? "Chatter-ChildBuddy" : "Chatter-ChildSolo";
        AmbientTownBanterService.Instance.RecordExternalTranscriptLine(
            $"[{stamp} @ {loc.NameOrUniqueName} ({modeTag})] {speaker.displayName}: {localText}");

        var onlineFarmers = GetOnlineFarmersSafe();
        foreach (var farmer in onlineFarmers)
        {
            if (farmer?.currentLocation == null) continue;
            if (!string.Equals(farmer.currentLocation.NameOrUniqueName, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Vector2.Distance(farmer.Tile, speaker.Tile) > ChatterChatEchoMaxTiles)
                continue;

            if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            {
                if (ModEntry.Config?.EchoNpcConversationsToChat != false && !string.Equals(ModEntry.Config?.BubbleDisplayMode, "OverheadOnly", StringComparison.OrdinalIgnoreCase))
                {
                    Utilities.NpcChatEcho.Add(speaker, speaker.displayName, localText, ChatterChatColor);
                }
            }
            else if (Game1.IsMultiplayer)
            {
                ModEntry.MultiplayerSync?.SendBanterChatEcho(
                    farmer.UniqueMultiplayerID,
                    speaker,
                    localText,
                    localText,
                    localText,
                    isCompanionChat: false,
                    isPersonalChatter: true,
                    maxDistanceTiles: ChatterChatEchoMaxTiles);
            }
        }

        return true;
    }

    private static string? ResolveGrownChildLocationKey(NPC speaker, GrownChildren.GrownChildProfile profile, GameLocation loc)
    {
        if (loc == null)
            return null;

        string locName = loc.NameOrUniqueName ?? string.Empty;

        // Cottage interior or porch (only for independent children!)
        if (profile.IsIndependent)
        {
            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && string.Equals(locName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
            {
                return "cottage";
            }

            if (loc is Farm)
            {
                Point porch = GrownChildren.GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
                if (porch != Point.Zero && Vector2.Distance(speaker.Tile, porch.ToVector2()) <= 6.5f)
                    return "cottage";
            }
        }

        if (string.Equals(locName, "Mountain", StringComparison.OrdinalIgnoreCase)
            || string.Equals(locName, "Backwoods", StringComparison.OrdinalIgnoreCase))
            return "mountain";
        if (string.Equals(locName, "Forest", StringComparison.OrdinalIgnoreCase)
            || string.Equals(locName, "Woods", StringComparison.OrdinalIgnoreCase))
            return "forest";
        if (loc is Beach || locName.Contains("Beach", StringComparison.OrdinalIgnoreCase))
            return "beach";
        if (string.Equals(locName, "Town", StringComparison.OrdinalIgnoreCase))
            return "town";
        if (string.Equals(locName, "ArchaeologyHouse", StringComparison.OrdinalIgnoreCase))
            return "museum";
        if (string.Equals(locName, "SeedShop", StringComparison.OrdinalIgnoreCase)
            || string.Equals(locName, "JojaMart", StringComparison.OrdinalIgnoreCase))
            return "seedshop";
        if (string.Equals(locName, "AnimalShop", StringComparison.OrdinalIgnoreCase))
            return "animalshop";
        if (string.Equals(locName, "ScienceHouse", StringComparison.OrdinalIgnoreCase))
            return "sciencehouse";

        return null;
    }

    private static string? ResolveGrownChildMoodKey(GameLocation loc)
    {
        if (loc != null)
        {
            if (LocationClimateHelper.IsLightningEffectively(loc) || (loc.InValleyContext() && Game1.isLightning))
                return "storm";
            if (LocationClimateHelper.IsSnowingEffectively(loc) || (loc.IsOutdoors && loc.InValleyContext() && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase)))
                return "snow";
            if (LocationClimateHelper.IsRainingEffectively(loc) || (loc.InValleyContext() && Game1.isRaining && !Game1.isLightning))
                return "rain";
        }

        if (Game1.timeOfDay < 1000)
            return "morning";
        if (Game1.timeOfDay >= 1400 && Game1.timeOfDay < 1800)
            return "afternoon";
        if (Game1.timeOfDay >= 1800)
            return "evening";

        return null;
    }

    private static List<Farmer> GetOnlineFarmersSafe()
    {
        if (Game1.IsMultiplayer)
            return Game1.getOnlineFarmers().Where(f => f != null).ToList();
        return Game1.player != null ? new List<Farmer> { Game1.player } : new List<Farmer>();
    }
}
