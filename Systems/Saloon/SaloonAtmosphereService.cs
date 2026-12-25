using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Saloon;

/// <summary>
/// Modular Stardrop Saloon atmosphere specialist (Host-safe, `ModEntry.CurrentTick`, 90-tick throttle, 0 Harmony).
/// - All visible lines resolve from `01_Codigo_v4.0\i18n\*.json` (11 SMAPI languages natively).
/// - Strict `UmbraPreDawnGate` enforcement before selecting candidates AND before every multi-turn beat.
/// - Allows bar staff (Gus, Emily) to speak naturally behind the counter without being silenced by `ShopDutyDetector`.
/// - Priority inside `Saloon`: Iconic Trio (20%) -> Iconic Duo (45%) -> Character Solo (35% / 100%) -> Universal SDV 1.6 Archetype.
/// </summary>
public sealed class SaloonAtmosphereService
{
    public static SaloonAtmosphereService Instance { get; } = new();

    public const ulong ScanIntervalTicks = 90UL;
    public const ulong PerNpcCooldownTicks = 2400UL; // ~40s per individual NPC inside Saloon
    public const float WitnessRadiusTiles = 15.0f;
    public const float DuoMaxSeparationTiles = 8.5f;
    public const float TrioMaxSeparationTiles = 10.0f;
    public const float SaloonMainHallRoomWideRadiusTiles = 13.5f;
    public const int SaloonMainHallMaxX = 27;
    public const int BubbleDurationMs = 3900;
    public const int MinVillagersForGenericVenue = 3;
    public const int MinVillagersForFallbackOutdoorPlaza = 4;

    private const string SocialTavernVenueKey = "social_tavern_hub";
    private const string CustomPlazaVenueKey = "custom_outdoor_plaza";

    private static readonly string[] GenericSocialVenueKeywords =
    {
        "Tavern", "Inn", "Pub", "Bar", "Cafe", "Coffee", "Teahouse", "CoffeeHouse",
        "Bakery", "Lounge", "Club", "Cantina", "Bistro", "Saloon"
    };

    // v9.5.0 (S-04): "Hall" also names town / guild / city halls, so it only counts as a tavern with >= 3 villagers present
    private static readonly string[] HallVenueKeywords =
    {
        "Hall"
    };

    private static readonly string[] SocialHouseExceptionKeywords =
    {
        "Teahouse", "CoffeeHouse"
    };

    private static readonly string[] AlwaysExcludedIndoorKeywords =
    {
        "Bedroom", "Basement", "Attic", "Trailer", "Shed", "Barn", "Coop", "Cellar", "Greenhouse",
        "Cave", "Mine", "Sewer", "Dungeon", "Clinic", "Hospital", "BathHouse", "Locker", "Guild"
    };

    private static readonly string[] PrivateRoomOrHomeKeywords =
    {
        "Home", "Room", "Cottage"
    };

    private static readonly string[] PrivateHouseKeyword =
    {
        "House"
    };

    private static readonly string[] NonTavernIndoorFallbackExcludedKeywords =
    {
        "Shop", "Store", "Market", "Manor", "Villa", "Apartment", "Flat", "Shack", "Hut",
        "Tower", "School", "Library", "Museum", "Church", "Chapel", "Temple", "Shrine",
        "Office", "Station", "Basement", "Attic", "Lab", "Workshop", "Forge", "Studio"
    };

    private static readonly string[] OutdoorExcludedKeywords =
    {
        "Farm", "Ranch", "Forest", "Woods", "Mountain", "Cave", "Mine", "Dungeon",
        "Swamp", "Marsh", "Bog", "Badlands", "Highlands", "Desert", "Graveyard",
        "Cemetery", "Crypt", "Ruin", "Sewer", "Volcano", "Beach", "Island",
        "Backwoods", "Summit", "Temp"
    };

    private static readonly string[] OutdoorPositivePlazaKeywords =
    {
        "Town", "Village", "Square", "Plaza", "Market", "Center",
        "District", "Promenade", "Harbor", "Boardwalk"
    };

    private static readonly HashSet<string> VanillaExcludedIndoors = new(StringComparer.OrdinalIgnoreCase)
    {
        "FarmHouse", "Cabin", "Cellar", "Greenhouse", "FarmCave", "Shed", "BigShed",
        "Barn", "BigBarn", "DeluxeBarn", "Coop", "BigCoop", "DeluxeCoop", "SlimeHutch",
        "Hospital", "HarveyRoom", "SeedShop", "JojaMart", "Blacksmith", "ArchaeologyHouse",
        "AnimalShop", "ScienceHouse", "SebastianRoom", "JoshHouse", "HaleyHouse", "SamHouse",
        "Trailer", "Trailer_Big", "ElliottHouse", "LeahHouse", "WizardHouse", "WizardHouseBasement",
        "WitchHut", "WitchWarpCave", "WitchSwamp", "Tent", "FishShop", "BoatTunnel", "Tunnel",
        "Submarine", "AdventureGuild", "Mine", "SkullCave", "Sewer", "BugLand",
        "BathHouse_Entry", "BathHouse_MensLocker", "BathHouse_WomensLocker", "BathHouse_Pool",
        "CommunityCenter", "MovieTheater", "SandyHouse", "Club", "Sunroom",
        "IslandFarmHouse", "IslandFarmCave", "IslandFieldOffice", "IslandHut", "CaptainRoom",
        "LeoTreeHouse", "QiNutRoom", "VolcanoDungeon0", "MasteryCave", "ChildCottage", "Temp"
    };

    private static readonly HashSet<string> VanillaExcludedOutdoors = new(StringComparer.OrdinalIgnoreCase)
    {
        "Farm", "Town", "Mountain", "Forest", "Beach", "BusStop", "Backwoods",
        "Railroad", "Desert", "Woods", "IslandSouth", "IslandNorth", "IslandWest",
        "IslandEast", "IslandSouthEast", "IslandSouthEastCave", "IslandFarmCave",
        "IslandShrine", "Summit", "Caldera", "BeachNightMarket", "DesertFestival", "Temp"
    };

    private sealed class ActiveSaloonConversation
    {
        public string ConversationId { get; init; } = string.Empty;
        public string LocationName { get; init; } = "Saloon";
        public string NpcAName { get; init; } = string.Empty;
        public string NpcBName { get; init; } = string.Empty;
        public string? NpcCName { get; init; }
        public string WitnessFarmerName { get; init; } = string.Empty;
        public List<SaloonTurnEntry> Turns { get; init; } = new();
        public int NextTurnIndex { get; set; }
        public ulong NextTurnTick { get; set; }
        public string? LastSpeakerName { get; set; }
    }

    private readonly SaloonBankLoader _loader = new();
    private readonly SaloonSessionMemory _memory = new();
    private readonly Dictionary<string, ulong> _npcLastSpokeTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveSaloonConversation> _activeConversationsByLoc = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _occupiedVenuesLastScan = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _locKeysScratch = new(4);

    // S-15: per-venue result of the last scan: true when at least 1 villager near a farmer could speak once its
    // cooldown ends. `ShouldClaimSaloon` yields the map to the generic ambient systems when this is false.
    private readonly Dictionary<string, bool> _venueHasReachableSpeakers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>First gate that keeps a villager from speaking in a venue (read by the scan and by `vb_saloon_status`).</summary>
    private enum SaloonNpcGate
    {
        Ready,
        NotVillager,
        HiddenOrSleeping,
        Child,
        UmbraSuppressed,
        InTownBanter,
        InVignette,
        InGossip,
        WalkingApproach,
        OnOuting,
        Performing,
        ManagedCompanion,
        SaloonCooldown,
        BubbleBreathingGap
    }

    public enum SaloonForceKind
    {
        Auto,
        Solo,
        Duo,
        Trio
    }

    public SaloonBankLoader BankLoader => _loader;
    public SaloonSessionMemory SessionMemory => _memory;

    private SaloonAtmosphereService() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _loader.LoadAll(helper, monitor);
    }

    public void OnSaveLoaded()
    {
        _activeConversationsByLoc.Clear();
        _occupiedVenuesLastScan.Clear();
        _npcLastSpokeTick.Clear();
        _venueHasReachableSpeakers.Clear();
        _memory.ResetSession();
    }

    public void OnDayStarted()
    {
        _activeConversationsByLoc.Clear();
        _occupiedVenuesLastScan.Clear();
        _npcLastSpokeTick.Clear();
        _venueHasReachableSpeakers.Clear();
        _memory.AdvanceNight();
        LogDailyConfigNotice();
    }

    public void OnDayEnding()
    {
        _activeConversationsByLoc.Clear();
        _occupiedVenuesLastScan.Clear();
        _npcLastSpokeTick.Clear();
        _venueHasReachableSpeakers.Clear();
        _memory.AdvanceNight();
    }

    public void OnReturnedToTitle()
    {
        _activeConversationsByLoc.Clear();
        _occupiedVenuesLastScan.Clear();
        _npcLastSpokeTick.Clear();
        _venueHasReachableSpeakers.Clear();
        _memory.ResetSession();
    }

    /// <summary>
    /// S-12: returns why the config keeps the whole Saloon engine silent (null when it may run). The Saloon has no
    /// GMCM toggle of its own: it follows "Villager personal lines" (`EnableCharacterAmbientChatter`).
    /// </summary>
    public static string? DescribeConfigBlocker(ActionsConfig? cfg)
    {
        if (cfg == null)
            return null;
        if (!cfg.EnableMod)
            return "'EnableMod' is off.";
        if (!cfg.EnableCharacterAmbientChatter)
            return "'EnableCharacterAmbientChatter' (GMCM: Character Personal Chatter) is off, and the Saloon atmosphere follows that toggle. Turn it on, or apply the 'Full Living World' quick profile.";
        if (cfg.QuietPhotoMode)
            return "'QuietPhotoMode' is on (photo mode silences every ambient bubble).";
        return null;
    }

    /// <summary>S-12: one INFO line per day when the config silences the Saloon, so the cause is visible in the SMAPI log.</summary>
    private static void LogDailyConfigNotice()
    {
        if (!Context.IsMainPlayer)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || cfg.QuietPhotoMode)
            return;

        if (!cfg.EnableCharacterAmbientChatter)
        {
            ModEntry.ModMonitor?.Log(
                $"[Saloon] Stardrop Saloon atmosphere is inactive today: {DescribeConfigBlocker(cfg)} Run 'vb_saloon_status' for details.",
                LogLevel.Info);
        }
        else if (!cfg.EnableAmbientTownConversations)
        {
            ModEntry.ModMonitor?.Log(
                "[Saloon] Saloon duos / trios are off today because 'EnableAmbientTownConversations' (GMCM: Living Town Conversations) is off; only solo lines will play.",
                LogLevel.Info);
        }
    }

    public void OnPlayerWarped(GameLocation? oldLoc, GameLocation? newLoc)
    {
        if (!Context.IsMainPlayer)
            return;

        string oldName = oldLoc?.NameOrUniqueName ?? string.Empty;
        string newName = newLoc?.NameOrUniqueName ?? string.Empty;
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
            return;

        if (!string.IsNullOrWhiteSpace(oldName)
            && ResolveVenueType(oldLoc) != SaloonVenueType.None
            && !AnyOnlineFarmerInLocation(oldName))
        {
            _memory.ResetVisit(oldName);
            _activeConversationsByLoc.Remove(oldName);
            _occupiedVenuesLastScan.Remove(oldName);
            _venueHasReachableSpeakers.Remove(oldName);
        }

        if (!string.IsNullOrWhiteSpace(newName)
            && ResolveVenueType(newLoc) != SaloonVenueType.None
            && _occupiedVenuesLastScan.Add(newName))
        {
            _memory.ResetVisit(newName);
        }
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null
            || !cfg.EnableMod
            || !cfg.EnableCharacterAmbientChatter
            || !cfg.EnableAmbientTownConversations
            || cfg.QuietPhotoMode)
        {
            _activeConversationsByLoc.Clear();
        }
    }

    public static bool IsSaloonLocation(GameLocation? loc)
    {
        if (loc == null)
            return false;
        return string.Equals(loc.Name, "Saloon", StringComparison.OrdinalIgnoreCase)
            || string.Equals(loc.NameOrUniqueName, "Saloon", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Classifies a location into one of the 3 supported social venues while enforcing strict
    /// `UmbraPreDawnGate` suppression and vanilla/private-building exclusions (zero third-party IDs).
    /// </summary>
    public SaloonVenueType ResolveVenueType(GameLocation? loc)
    {
        if (loc == null || UmbraPreDawnGate.IsSuppressedLocation(loc))
            return SaloonVenueType.None;

        if (IsSaloonLocation(loc))
            return SaloonVenueType.StardropSaloon;

        string locName = loc.Name ?? string.Empty;
        string uniqueName = loc.NameOrUniqueName ?? locName;
        if (string.IsNullOrWhiteSpace(locName) && string.IsNullOrWhiteSpace(uniqueName))
            return SaloonVenueType.None;

        if (loc.IsOutdoors)
        {
            if (loc is Farm || VanillaExcludedOutdoors.Contains(locName) || VanillaExcludedOutdoors.Contains(uniqueName))
                return SaloonVenueType.None;
            if (!_loader.HasVenueBank(CustomPlazaVenueKey))
                return SaloonVenueType.None;
            if (ContainsVenueKeyword(locName, OutdoorExcludedKeywords)
                || ContainsVenueKeyword(uniqueName, OutdoorExcludedKeywords))
                return SaloonVenueType.None;
            if (HasActiveMonstersInLocation(loc))
                return SaloonVenueType.None;

            bool matchesPositivePlaza = ContainsVenueKeyword(locName, OutdoorPositivePlazaKeywords)
                || ContainsVenueKeyword(uniqueName, OutdoorPositivePlazaKeywords);
            int requiredVillagers = matchesPositivePlaza
                ? MinVillagersForGenericVenue
                : MinVillagersForFallbackOutdoorPlaza;

            return CountEligibleVillagersInLocation(loc) >= requiredVillagers
                ? SaloonVenueType.CustomOutdoorPlaza
                : SaloonVenueType.None;
        }

        // Indoor non-vanilla social tavern / inn / cafe / hall detection
        if (loc.IsGreenhouse
            || loc is FarmHouse or Cabin or AnimalHouse or MineShaft or VolcanoDungeon
            or MovieTheater or LibraryMuseum or BathHousePool or CommunityCenter or Cellar)
            return SaloonVenueType.None;

        if (VanillaExcludedIndoors.Contains(locName) || VanillaExcludedIndoors.Contains(uniqueName))
            return SaloonVenueType.None;

        if (GrownChildren.GrownChildRegistryService.Instance.IsChildCottageLocation(loc))
            return SaloonVenueType.None;

        if (!_loader.HasVenueBank(SocialTavernVenueKey))
            return SaloonVenueType.None;

        if (ContainsVenueKeyword(locName, AlwaysExcludedIndoorKeywords)
            || ContainsVenueKeyword(uniqueName, AlwaysExcludedIndoorKeywords))
        {
            return SaloonVenueType.None;
        }

        // Prioritize private-home / room exclusions above Hall/Inn, preserving clean Teahouse/CoffeeHouse exceptions
        if (ContainsVenueKeyword(locName, PrivateRoomOrHomeKeywords)
            || ContainsVenueKeyword(uniqueName, PrivateRoomOrHomeKeywords))
        {
            return SaloonVenueType.None;
        }

        bool isSocialHouseException = ContainsVenueKeyword(locName, SocialHouseExceptionKeywords)
            || ContainsVenueKeyword(uniqueName, SocialHouseExceptionKeywords);
        if (!isSocialHouseException
            && (ContainsVenueKeyword(locName, PrivateHouseKeyword)
                || ContainsVenueKeyword(uniqueName, PrivateHouseKeyword)))
        {
            return SaloonVenueType.None;
        }

        bool matchesSocialKeyword = ContainsVenueKeyword(locName, GenericSocialVenueKeywords)
            || ContainsVenueKeyword(uniqueName, GenericSocialVenueKeywords);
        if (matchesSocialKeyword)
            return SaloonVenueType.SocialTavernHub;

        // v9.5.0 (S-04): "Hall" maps need a real crowd before they behave like a tavern
        if ((ContainsVenueKeyword(locName, HallVenueKeywords) || ContainsVenueKeyword(uniqueName, HallVenueKeywords))
            && CountEligibleVillagersInLocation(loc) >= MinVillagersForGenericVenue)
            return SaloonVenueType.SocialTavernHub;

        // Generic >= 3 villagers fallback ONLY when the indoor map is not a shop/institution/residence
        if (!ContainsVenueKeyword(locName, NonTavernIndoorFallbackExcludedKeywords)
            && !ContainsVenueKeyword(uniqueName, NonTavernIndoorFallbackExcludedKeywords)
            && CountEligibleVillagersInLocation(loc) >= MinVillagersForGenericVenue)
        {
            return SaloonVenueType.SocialTavernHub;
        }

        return SaloonVenueType.None;
    }

    public bool IsActiveForLocation(GameLocation? loc)
        => IsActiveForLocation(loc, out _);

    public bool IsActiveForLocation(GameLocation? loc, out SaloonVenueType venueType)
    {
        venueType = SaloonVenueType.None;
        if (!Context.IsWorldReady || !_loader.IsLoaded || loc == null)
            return false;
        var cfg = ModEntry.Config;
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableCharacterAmbientChatter || cfg.QuietPhotoMode))
            return false;

        venueType = ResolveVenueType(loc);
        return venueType != SaloonVenueType.None;
    }

    /// <summary>
    /// Exclusivity claim for `CharacterAmbientChatterService`, `AmbientTownBanterService` and `ValleyWorldReactionsService`:
    /// strictly `true` ONLY for the vanilla Stardrop `"Saloon"`. Generic third-party venues
    /// (`SocialTavernHub`, `CustomOutdoorPlaza`) cooperate via `BubbleBreathingDirector` without claiming exclusivity.
    /// S-15: the claim is kept only while a Saloon conversation runs, or while the last scan found at least 1 villager
    /// near a farmer who can speak once its cooldown ends (not evaluated yet = claim, as before). Otherwise the map is
    /// yielded so it never goes mute.
    /// </summary>
    public bool ShouldClaimSaloon(GameLocation? loc)
    {
        // v9.5.0 (S-05): only the vanilla Saloon can claim, so every other map skips the full keyword / villager scan
        if (loc == null || !IsSaloonLocation(loc) || !IsActiveForLocation(loc, out var venueType) || venueType != SaloonVenueType.StardropSaloon)
            return false;

        string locKey = loc.NameOrUniqueName ?? loc.Name ?? "Saloon";
        if (HasActiveSessionInLocation(locKey))
            return true;
        return !_venueHasReachableSpeakers.TryGetValue(locKey, out bool hasSpeakers) || hasSpeakers;
    }

    public bool HasActiveSessionInLocation(string? mapKey)
    {
        return !string.IsNullOrWhiteSpace(mapKey) && _activeConversationsByLoc.ContainsKey(mapKey);
    }

    public bool IsNpcInActiveSaloonChat(string? npcName)
    {
        if (_activeConversationsByLoc.Count == 0 || string.IsNullOrWhiteSpace(npcName))
            return false;

        foreach (var session in _activeConversationsByLoc.Values)
        {
            if (string.Equals(session.NpcAName, npcName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.NpcBName, npcName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(session.NpcCName)
                    && string.Equals(session.NpcCName, npcName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.paused)
            return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null)
            return;

        var cfg = ModEntry.Config;
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableCharacterAmbientChatter || cfg.QuietPhotoMode))
        {
            _activeConversationsByLoc.Clear();
            return;
        }

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
        {
            _activeConversationsByLoc.Clear();
            return;
        }

        if (cfg != null && !cfg.EnableAmbientTownConversations && _activeConversationsByLoc.Count > 0)
        {
            _activeConversationsByLoc.Clear();
        }

        if (_activeConversationsByLoc.Count > 0)
        {
            _locKeysScratch.Clear();
            foreach (string key in _activeConversationsByLoc.Keys)
                _locKeysScratch.Add(key);

            for (int i = 0; i < _locKeysScratch.Count; i++)
            {
                string key = _locKeysScratch[i];
                if (_activeConversationsByLoc.TryGetValue(key, out var session))
                    TickActiveConversation(key, session, gameTick);
            }
            _locKeysScratch.Clear();
        }

        if (!_loader.IsLoaded || gameTick % ScanIntervalTicks != 0)
            return;

        SyncVenueOccupancy();
        TryStartSaloonMoment(gameTick);
    }

    private void SyncVenueOccupancy()
    {
        var currentVenues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Farmer f in Game1.getOnlineFarmers())
        {
            var loc = f?.currentLocation;
            if (loc == null)
                continue;
            string locKey = loc.NameOrUniqueName ?? loc.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(locKey) || currentVenues.Contains(locKey))
                continue;
            // v9.5.0 (S-02): a venue detected by villager count stays "occupied" while a farmer remains on the map, so a
            // villager walking in / out never wipes the anti-repeat memory or cuts the running duo. Umbra still wins.
            bool stickyVenue = _occupiedVenuesLastScan.Contains(locKey) && !UmbraPreDawnGate.IsSuppressedLocation(loc);
            if (stickyVenue || ResolveVenueType(loc) != SaloonVenueType.None)
                currentVenues.Add(locKey);
        }

        if (_occupiedVenuesLastScan.Count > 0)
        {
            _locKeysScratch.Clear();
            foreach (string prevKey in _occupiedVenuesLastScan)
            {
                if (!currentVenues.Contains(prevKey))
                    _locKeysScratch.Add(prevKey);
            }
            for (int i = 0; i < _locKeysScratch.Count; i++)
            {
                string departed = _locKeysScratch[i];
                _occupiedVenuesLastScan.Remove(departed);
                _memory.ResetVisit(departed);
                _activeConversationsByLoc.Remove(departed);
                _venueHasReachableSpeakers.Remove(departed);
            }
            _locKeysScratch.Clear();
        }

        foreach (string activeKey in currentVenues)
        {
            if (_occupiedVenuesLastScan.Add(activeKey))
                _memory.ResetVisit(activeKey);
        }
    }

    private void TickActiveConversation(string locKey, ActiveSaloonConversation session, ulong gameTick)
    {
        if (gameTick < session.NextTurnTick)
            return;

        if (!AnyOnlineFarmerInLocation(session.LocationName))
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        GameLocation? loc = Game1.getLocationFromName(session.LocationName);
        if (loc == null || loc.currentEvent != null || UmbraPreDawnGate.IsSuppressedLocation(loc))
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        if (session.NextTurnIndex >= session.Turns.Count)
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        NPC? npcA = Game1.getCharacterFromName(session.NpcAName);
        NPC? npcB = Game1.getCharacterFromName(session.NpcBName);
        NPC? npcC = !string.IsNullOrWhiteSpace(session.NpcCName) ? Game1.getCharacterFromName(session.NpcCName) : null;

        if (npcA == null || npcB == null
            || npcA.currentLocation != loc || npcB.currentLocation != loc
            || npcA.IsInvisible || npcB.IsInvisible || npcA.isSleeping.Value || npcB.isSleeping.Value
            || UmbraPreDawnGate.IsSuppressedContext(loc, npcA, npcB, npcC))
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        if (!string.IsNullOrWhiteSpace(session.NpcCName)
            && (npcC == null || npcC.currentLocation != loc || npcC.IsInvisible || npcC.isSleeping.Value))
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        // Cancel cleanly if any participant entered direct player dialogue (host via dialogueUp; Co-op farmhands via
        // the v9.5.0 S-03 proximity + facing heuristic, since dialogueUp / currentSpeaker are host-local)
        if ((Game1.dialogueUp && Game1.currentSpeaker != null
                && (ReferenceEquals(Game1.currentSpeaker, npcA)
                    || ReferenceEquals(Game1.currentSpeaker, npcB)
                    || (npcC != null && ReferenceEquals(Game1.currentSpeaker, npcC))))
            || (Context.IsMultiplayer
                && (IsAnyFarmerFacingNpcClosely(npcA) || IsAnyFarmerFacingNpcClosely(npcB) || IsAnyFarmerFacingNpcClosely(npcC))))
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        var turn = session.Turns[session.NextTurnIndex];
        NPC? speaker = ResolveTurnSpeaker(turn.Speaker, npcA, npcB, npcC);
        if (speaker == null || UmbraPreDawnGate.IsSuppressedContext(loc, speaker))
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        NPC? listener = ReferenceEquals(speaker, npcA) ? npcB : npcA;
        if (listener != null
            && (speaker.isMoving() || listener.isMoving())
            && Vector2.DistanceSquared(speaker.Tile, listener.Tile) > 14.0f * 14.0f)
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }
        if (npcC != null && !ReferenceEquals(speaker, npcC)
            && (speaker.isMoving() || npcC.isMoving())
            && Vector2.DistanceSquared(speaker.Tile, npcC.Tile) > 14.0f * 14.0f)
        {
            _activeConversationsByLoc.Remove(locKey);
            return;
        }

        string line = ResolveLocalizedSaloonText(turn.TextKey, speaker, witnessFarmer: null, session.WitnessFarmerName);
        if (!string.IsNullOrWhiteSpace(line))
        {
            // Shorten previous speaker's overhead bubble cleanly so turns don't overlap visually
            if (!string.IsNullOrWhiteSpace(session.LastSpeakerName)
                && !string.Equals(session.LastSpeakerName, speaker.Name, StringComparison.OrdinalIgnoreCase))
            {
                NPC? prevSpeaker = Game1.getCharacterFromName(session.LastSpeakerName);
                ValleyBuddies.Bridge.TextAboveHeadPatches.ShortenBubbleForHandoff(prevSpeaker);
            }

            if (listener != null && !speaker.isMoving() && speaker.controller == null && !ShopDutyDetector.IsShopkeeperOnDuty(speaker, loc))
                speaker.faceGeneralDirection(listener.Position);

            if (turn.Emote.HasValue)
                speaker.doEmote(turn.Emote.Value);
            if (!string.IsNullOrWhiteSpace(turn.Sound))
            {
                PlaySaloonCue(loc, turn.Sound);
            }

            ModEntry.ConversationBridge.ShowCompanionBubble(speaker, line, BubbleDurationMs);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, speaker, gameTick, BubbleDurationMs);
            _npcLastSpokeTick[speaker.Name] = gameTick;
            session.LastSpeakerName = speaker.Name;
        }

        session.NextTurnIndex++;
        if (session.NextTurnIndex >= session.Turns.Count)
        {
            _activeConversationsByLoc.Remove(locKey);
        }
        else
        {
            int delay = Math.Clamp(turn.DelayTicks > 0 ? turn.DelayTicks : 180, 140, 270);
            session.NextTurnTick = gameTick + (ulong)delay;
        }
    }

    private void TryStartSaloonMoment(ulong gameTick)
    {
        var venueGroups = new List<(GameLocation Loc, SaloonVenueType Venue, List<Farmer> Witnesses)>(2);

        foreach (Farmer f in Game1.getOnlineFarmers())
        {
            if (f?.currentLocation == null)
                continue;
            if (!IsActiveForLocation(f.currentLocation, out var venueType))
                continue;
            if (f.currentLocation.currentEvent != null)
                continue;
            if (f == Game1.player && (Game1.activeClickableMenu != null || Game1.dialogueUp))
                continue;

            int existingIdx = -1;
            for (int i = 0; i < venueGroups.Count; i++)
            {
                if (ReferenceEquals(venueGroups[i].Loc, f.currentLocation))
                {
                    existingIdx = i;
                    break;
                }
            }

            if (existingIdx >= 0)
            {
                venueGroups[existingIdx].Witnesses.Add(f);
            }
            else
            {
                venueGroups.Add((f.currentLocation, venueType, new List<Farmer>(4) { f }));
            }
        }

        if (venueGroups.Count == 0)
            return;

        // Evaluate each occupied venue independently (Co-op multi-venue support: Host in Saloon + Farmhand in custom hub never block each other)
        for (int pass = 0; pass < 2; pass++)
        {
            bool wantStardrop = pass == 0;
            for (int g = 0; g < venueGroups.Count; g++)
            {
                var (activeLoc, activeVenue, witnesses) = venueGroups[g];
                if ((activeVenue == SaloonVenueType.StardropSaloon) != wantStardrop)
                    continue;
                string locKey = activeLoc.NameOrUniqueName ?? activeLoc.Name ?? string.Empty;
                if (HasActiveSessionInLocation(locKey))
                    continue;
                TryRunVenueMoment(activeLoc, activeVenue, witnesses, gameTick);
            }
        }
    }

    private bool TryRunVenueMoment(GameLocation activeLoc, SaloonVenueType activeVenue, List<Farmer> witnesses, ulong gameTick, bool ignoreCooldowns = false)
    {
        string venueLocKey = activeLoc.NameOrUniqueName ?? activeLoc.Name ?? "Saloon";
        if (witnesses.Count == 0 || activeLoc.characters == null || activeLoc.characters.Count == 0)
        {
            _venueHasReachableSpeakers[venueLocKey] = false;
            return false;
        }

        if (UmbraPreDawnGate.IsSuppressedLocation(activeLoc))
            return false;

        var allEligible = CollectEligibleSaloonNpcs(activeLoc, witnesses, gameTick, ignoreCooldowns, out var witnessedEligible, out int reachableSpeakers);
        _venueHasReachableSpeakers[venueLocKey] = reachableSpeakers > 0;
        if (witnessedEligible.Count == 0)
            return false;

        ReadVenueContext(activeLoc, out string timeBand, out string dayName, out string weather, out string season);

        // Generic third-party social venues (`SocialTavernHub` / `CustomOutdoorPlaza`) use neutral SDV 1.6 archetype banks
        if (activeVenue != SaloonVenueType.StardropSaloon)
        {
            string venueKey = activeVenue == SaloonVenueType.SocialTavernHub ? SocialTavernVenueKey : CustomPlazaVenueKey;
            return TryStartGenericVenueMoment(activeLoc, venueKey, witnessedEligible, timeBand, dayName, weather, season, gameTick);
        }

        // Respect GMCM EnableAmbientTownConversations toggle for multi-NPC Duos & Trios (Solos remain under EnableCharacterAmbientChatter)
        bool allowMultiNpcBanter = ModEntry.Config?.EnableAmbientTownConversations != false;
        var trioCandidates = allowMultiNpcBanter && _loader.HasTrios
            ? FindEligibleTrios(activeLoc, allEligible, timeBand, dayName, weather, season)
            : null;
        var duoCandidates = allowMultiNpcBanter && _loader.HasDuos
            ? FindEligibleDuos(activeLoc, allEligible, timeBand, dayName, weather, season)
            : null;

        bool hasTrios = trioCandidates != null && trioCandidates.Count > 0;
        bool hasDuos = duoCandidates != null && duoCandidates.Count > 0;

        // Priority inside Stardrop Saloon:
        // - With Trios + Duos: 25% Trio / 45% Duo / 30% Solo
        // - Without Trios (Duos only): 55% Duo / 45% Solo
        int roll = Game1.random.Next(100);
        if (hasTrios && hasDuos)
        {
            if (roll < 25 && TryStartTrio(activeLoc, trioCandidates!, gameTick))
                return true;
            if (roll >= 25 && roll < 70 && TryStartDuo(activeLoc, duoCandidates!, gameTick))
                return true;
        }
        else if (hasTrios)
        {
            if (roll < 25 && TryStartTrio(activeLoc, trioCandidates!, gameTick))
                return true;
        }
        else if (hasDuos)
        {
            if (roll < 55 && TryStartDuo(activeLoc, duoCandidates!, gameTick))
                return true;
        }

        if (TryStartSoloOrArchetype(activeLoc, witnessedEligible, timeBand, dayName, weather, season, gameTick))
            return true;

        // Fallback if solo had no eligible match while a duo/trio was ready
        if (hasDuos && TryStartDuo(activeLoc, duoCandidates!, gameTick))
            return true;
        if (hasTrios && TryStartTrio(activeLoc, trioCandidates!, gameTick))
            return true;

        return false;
    }

    private bool TryStartGenericVenueMoment(
        GameLocation loc,
        string venueKey,
        List<(NPC Npc, Farmer Witness)> eligible,
        string timeBand,
        string dayName,
        string weather,
        string season,
        ulong gameTick)
    {
        var pool = new List<(NPC Npc, Farmer Witness, List<SaloonSoloEntry> Entries)>(eligible.Count);
        for (int i = 0; i < eligible.Count; i++)
        {
            var (npc, witness) = eligible[i];
            if (UmbraPreDawnGate.IsSuppressedContext(loc, npc))
                continue;

            int hearts = witness.getFriendshipHeartLevelForNPC(npc.Name);
            bool onDuty = ShopDutyDetector.IsShopkeeperOnDuty(npc, loc);
            string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(npc);

            if (_loader.TryGetVenueArchetypeEntries(venueKey, arch, out var archEntries) && archEntries != null)
            {
                var matched = FilterSoloEntries(archEntries, timeBand, dayName, weather, season, hearts, onDuty);
                if (matched.Count > 0)
                    pool.Add((npc, witness, matched));
            }
        }

        if (pool.Count == 0)
            return false;

        string locKey = loc.NameOrUniqueName ?? loc.Name ?? SocialTavernVenueKey;
        var withUnseen = pool.Where(c => c.Entries.Any(e => !_memory.HasSeenThisVisit(locKey, e.Id))).ToList();
        var speakerPool = withUnseen.Count > 0 ? withUnseen : pool;
        var picked = speakerPool[Game1.random.Next(speakerPool.Count)];

        var contextual = picked.Entries.Where(HasSpecificContextFilter).ToList();
        SaloonSoloEntry? entry = null;
        if (contextual.Count > 0 && contextual.Any(e => !_memory.HasSeenThisVisit(locKey, e.Id)))
        {
            if (_memory.TryPickWeightedFresh(locKey, contextual, e => e.Id, e => e.Weight, out var ctxPicked))
                entry = ctxPicked;
        }
        if (entry == null && _memory.TryPickWeightedFresh(locKey, picked.Entries, e => e.Id, e => e.Weight, out var anyPicked))
            entry = anyPicked;
        if (entry == null || UmbraPreDawnGate.IsSuppressedContext(loc, picked.Npc))
            return false;

        string line = ResolveLocalizedSaloonText(entry.TextKey, picked.Npc, picked.Witness, witnessNameOverride: null);
        if (string.IsNullOrWhiteSpace(line))
            return false;

        if (entry.Emote.HasValue)
            picked.Npc.doEmote(entry.Emote.Value);
        if (!string.IsNullOrWhiteSpace(entry.Sound))
        {
            PlaySaloonCue(loc, entry.Sound);
        }

        ModEntry.ConversationBridge.ShowCompanionBubble(picked.Npc, line, BubbleDurationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, picked.Npc, gameTick, BubbleDurationMs);
        _npcLastSpokeTick[picked.Npc.Name] = gameTick;
        _memory.RecordShown(locKey, entry.Id);
        return true;
    }

    private List<(NPC Npc, Farmer? Witness)> CollectEligibleSaloonNpcs(
        GameLocation saloon,
        List<Farmer> witnesses,
        ulong gameTick,
        bool ignoreCooldowns,
        out List<(NPC Npc, Farmer Witness)> witnessedOnly,
        out int reachableSpeakers)
    {
        var allEligible = new List<(NPC, Farmer?)>(16);
        witnessedOnly = new List<(NPC, Farmer)>(16);
        reachableSpeakers = 0;

        for (int i = 0; i < saloon.characters.Count; i++)
        {
            var ch = saloon.characters[i];
            var gate = EvaluateNpcGate(saloon, ch, gameTick, ignoreCooldowns);
            if (gate != SaloonNpcGate.Ready && !IsCooldownGate(gate))
                continue;

            Farmer? closest = FindClosestWitness(witnesses, ch.Tile);
            if (closest != null)
                reachableSpeakers++;
            if (gate != SaloonNpcGate.Ready)
                continue;

            allEligible.Add((ch, closest));
            if (closest != null)
                witnessedOnly.Add((ch, closest));
        }

        return allEligible;
    }

    private static bool IsCooldownGate(SaloonNpcGate gate)
        => gate is SaloonNpcGate.SaloonCooldown or SaloonNpcGate.BubbleBreathingGap;

    /// <summary>
    /// Single source of truth for per-villager eligibility (scan + `vb_saloon_status`). Returns the FIRST gate that
    /// blocks the villager; cooldown gates are skipped when <paramref name="ignoreCooldowns"/> is set (`vb_saloon_now`).
    /// </summary>
    private SaloonNpcGate EvaluateNpcGate(GameLocation loc, NPC? ch, ulong gameTick, bool ignoreCooldowns)
    {
        if (ch == null || !ch.IsVillager)
            return SaloonNpcGate.NotVillager;
        if (ch.IsInvisible || ch.isSleeping.Value)
            return SaloonNpcGate.HiddenOrSleeping;
        if (ch.Age == NPC.child)
            return SaloonNpcGate.Child;
        if (UmbraPreDawnGate.IsSuppressedContext(loc, ch))
            return SaloonNpcGate.UmbraSuppressed;
        if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(ch.Name))
            return SaloonNpcGate.InTownBanter;
        if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(ch.Name))
            return SaloonNpcGate.InVignette;
        if (ValleyGossipService.Instance.IsNpcInActiveGossip(ch.Name))
            return SaloonNpcGate.InGossip;
        if (LivingEventManager.Instance.IsNpcWalkingInApproach(ch.Name))
            return SaloonNpcGate.WalkingApproach;
        if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(ch.Name))
            return SaloonNpcGate.OnOuting;
        if (LivingTownPerformancesService.Instance.IsNpcPerforming(ch.Name))
            return SaloonNpcGate.Performing;
        if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(ch.Name, out bool isManaged) || isManaged)
            return SaloonNpcGate.ManagedCompanion;
        if (ignoreCooldowns)
            return SaloonNpcGate.Ready;
        if (_npcLastSpokeTick.TryGetValue(ch.Name, out ulong lastSpoke) && gameTick < lastSpoke + PerNpcCooldownTicks)
            return SaloonNpcGate.SaloonCooldown;
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, ch, gameTick))
            return SaloonNpcGate.BubbleBreathingGap;
        return SaloonNpcGate.Ready;
    }

    private static Farmer? FindClosestWitness(List<Farmer> witnesses, Vector2 tile)
    {
        Farmer? closest = null;
        float bestSq = WitnessRadiusTiles * WitnessRadiusTiles;
        for (int w = 0; w < witnesses.Count; w++)
        {
            float dSq = Vector2.DistanceSquared(witnesses[w].Tile, tile);
            if (dSq <= bestSq)
            {
                bestSq = dSq;
                closest = witnesses[w];
            }
        }
        return closest;
    }

    private static void ReadVenueContext(GameLocation loc, out string timeBand, out string dayName, out string weather, out string season)
    {
        timeBand = GetTimeBand(Game1.timeOfDay);
        dayName = GetDayOfWeekName(Game1.dayOfMonth);
        weather = GetEffectiveSaloonWeather(loc);
        season = LocationClimateHelper.GetEffectiveSeasonKey(loc);
    }

    private bool TryStartSoloOrArchetype(
        GameLocation saloon,
        List<(NPC Npc, Farmer Witness)> eligible,
        string timeBand,
        string dayName,
        string weather,
        string season,
        ulong gameTick)
    {
        // Prefer characters who have dedicated Saloon lines (with unseen lines tonight prioritized)
        var namedPool = new List<(NPC Npc, Farmer Witness, List<SaloonSoloEntry> Entries)>(eligible.Count);
        var fallbackPool = new List<(NPC Npc, Farmer Witness, List<SaloonSoloEntry> Entries)>(eligible.Count);

        for (int i = 0; i < eligible.Count; i++)
        {
            var (npc, witness) = eligible[i];
            int hearts = witness.getFriendshipHeartLevelForNPC(npc.Name);
            bool onDuty = ShopDutyDetector.IsShopkeeperOnDuty(npc, saloon);

            if (_loader.SoloByNpc.TryGetValue(npc.Name, out var npcEntries) && npcEntries.Count > 0)
            {
                var matched = FilterSoloEntries(npcEntries, timeBand, dayName, weather, season, hearts, onDuty);
                if (matched.Count > 0)
                {
                    namedPool.Add((npc, witness, matched));
                    continue;
                }
            }

            // Universal SDV 1.6 CharacterData archetype fallback (works for any vanilla or external mod NPC with 0 hardcoded third-party IDs)
            string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(npc);
            if (_loader.Archetypes.TryGetValue(arch, out var archEntries)
                || _loader.Archetypes.TryGetValue("chill", out archEntries))
            {
                var matchedArch = FilterSoloEntries(archEntries, timeBand, dayName, weather, season, hearts, onDuty);
                if (matchedArch.Count > 0)
                    fallbackPool.Add((npc, witness, matchedArch));
            }
        }

        var chosenPool = namedPool.Count > 0
            ? (fallbackPool.Count > 0 && Game1.random.NextDouble() < 0.18 ? fallbackPool : namedPool)
            : fallbackPool;

        if (chosenPool.Count == 0)
            return false;

        // Pick an NPC who still has unseen lines this visit if possible
        string locKey = saloon.NameOrUniqueName ?? saloon.Name ?? "Saloon";
        var withUnseen = chosenPool
            .Where(c => c.Entries.Any(e => !_memory.HasSeenThisVisit(locKey, e.Id)))
            .ToList();
        var speakerPool = withUnseen.Count > 0 ? withUnseen : chosenPool;
        var picked = speakerPool[Game1.random.Next(speakerPool.Count)];

        // Prefer context-specific entries (Friday / rain / late) when they match tonight, otherwise full pool
        var contextual = picked.Entries.Where(HasSpecificContextFilter).ToList();
        SaloonSoloEntry? entry = null;
        if (contextual.Count > 0 && contextual.Any(e => !_memory.HasSeenThisVisit(locKey, e.Id)))
        {
            if (_memory.TryPickWeightedFresh(locKey, contextual, e => e.Id, e => e.Weight, out var ctxPicked))
                entry = ctxPicked;
        }
        if (entry == null && _memory.TryPickWeightedFresh(locKey, picked.Entries, e => e.Id, e => e.Weight, out var anyPicked))
            entry = anyPicked;
        if (entry == null)
            return false;

        if (UmbraPreDawnGate.IsSuppressedContext(saloon, picked.Npc))
            return false;

        string line = ResolveLocalizedSaloonText(entry.TextKey, picked.Npc, picked.Witness, witnessNameOverride: null);
        if (string.IsNullOrWhiteSpace(line))
            return false;

        if (entry.Emote.HasValue)
            picked.Npc.doEmote(entry.Emote.Value);
        if (!string.IsNullOrWhiteSpace(entry.Sound))
        {
            PlaySaloonCue(saloon, entry.Sound);
        }

        ModEntry.ConversationBridge.ShowCompanionBubble(picked.Npc, line, BubbleDurationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(saloon, picked.Npc, gameTick, BubbleDurationMs);
        _npcLastSpokeTick[picked.Npc.Name] = gameTick;
        _memory.RecordShown(locKey, entry.Id);
        return true;
    }

    private static bool IsSameSaloonZone(GameLocation loc, NPC a, NPC b)
    {
        if (!IsSaloonLocation(loc))
            return true;
        bool aMainHall = a.TilePoint.X <= SaloonMainHallMaxX;
        bool bMainHall = b.TilePoint.X <= SaloonMainHallMaxX;
        return aMainHall == bMainHall;
    }

    private static bool IsInSaloonMainHall(GameLocation loc, NPC npc)
        => IsSaloonLocation(loc) && npc.TilePoint.X <= SaloonMainHallMaxX;

    private static bool IsBarStaff(NPC npc)
        => string.Equals(npc.Name, "Gus", StringComparison.OrdinalIgnoreCase)
            || string.Equals(npc.Name, "Emily", StringComparison.OrdinalIgnoreCase);

    private static bool IsMainHallRoomWideDuo(NPC a, NPC b)
    {
        if (IsBarStaff(a) || IsBarStaff(b))
            return true;

        string pairKey = SaloonBankLoader.MakePairKey(a.Name, b.Name);
        return string.Equals(pairKey, "Pam|Willy", StringComparison.OrdinalIgnoreCase)
            || string.Equals(pairKey, "Marnie|Shane", StringComparison.OrdinalIgnoreCase);
    }

    private List<(SaloonDuoConversation Def, NPC NpcA, NPC NpcB, Farmer Witness)> FindEligibleDuos(
        GameLocation saloon,
        List<(NPC Npc, Farmer? Witness)> eligible,
        string timeBand,
        string dayName,
        string weather,
        string season)
    {
        var results = new List<(SaloonDuoConversation, NPC, NPC, Farmer)>();

        for (int i = 0; i < eligible.Count - 1; i++)
        {
            for (int j = i + 1; j < eligible.Count; j++)
            {
                var (a, witnessA) = eligible[i];
                var (b, witnessB) = eligible[j];

                // At least 1 participant must be within WitnessRadiusTiles (15.0f) of an online farmer
                Farmer? witness = witnessA ?? witnessB;
                if (witness == null)
                    continue;

                // Never allow cross-wall chatter between Saloon main hall (X <= 27) and arcade/pool room (X >= 28)
                if (!IsSameSaloonZone(saloon, a, b))
                    continue;

                bool allowRoomWide = IsInSaloonMainHall(saloon, a)
                    && IsInSaloonMainHall(saloon, b)
                    && IsMainHallRoomWideDuo(a, b);
                float maxSep = allowRoomWide ? SaloonMainHallRoomWideRadiusTiles : DuoMaxSeparationTiles;
                if (Vector2.DistanceSquared(a.Tile, b.Tile) > maxSep * maxSep)
                    continue;

                string key = SaloonBankLoader.MakePairKey(a.Name, b.Name);
                if (!_loader.DuosByPair.TryGetValue(key, out var convos) || convos.Count == 0)
                    continue;

                int minHearts = Math.Min(witness.getFriendshipHeartLevelForNPC(a.Name), witness.getFriendshipHeartLevelForNPC(b.Name));
                bool anyOnDuty = ShopDutyDetector.IsShopkeeperOnDuty(a, saloon) || ShopDutyDetector.IsShopkeeperOnDuty(b, saloon);

                for (int c = 0; c < convos.Count; c++)
                {
                    var def = convos[c];
                    if (anyOnDuty && !def.AllowOnDuty)
                        continue;
                    if (!MatchesContext(def.TimeBand, def.Days, def.Weather, def.Seasons, def.MinHearts, timeBand, dayName, weather, season, minHearts))
                        continue;

                    NPC orderedA = string.Equals(a.Name, def.NpcA, StringComparison.OrdinalIgnoreCase) ? a : b;
                    NPC orderedB = ReferenceEquals(orderedA, a) ? b : a;
                    results.Add((def, orderedA, orderedB, witness));
                }
            }
        }

        return results;
    }

    private List<(SaloonTrioConversation Def, NPC NpcA, NPC NpcB, NPC NpcC, Farmer Witness)> FindEligibleTrios(
        GameLocation saloon,
        List<(NPC Npc, Farmer? Witness)> eligible,
        string timeBand,
        string dayName,
        string weather,
        string season)
    {
        var results = new List<(SaloonTrioConversation, NPC, NPC, NPC, Farmer)>();
        var byName = new Dictionary<string, (NPC Npc, Farmer? Witness)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < eligible.Count; i++)
            byName[eligible[i].Npc.Name] = eligible[i];

        for (int i = 0; i < _loader.Trios.Count; i++)
        {
            var def = _loader.Trios[i];
            if (!byName.TryGetValue(def.NpcA, out var eA)
                || !byName.TryGetValue(def.NpcB, out var eB)
                || !byName.TryGetValue(def.NpcC, out var eC))
                continue;

            // At least 1 participant must be within WitnessRadiusTiles (15.0f) of an online farmer
            Farmer? witness = eA.Witness ?? eB.Witness ?? eC.Witness;
            if (witness == null)
                continue;

            // All 3 participants must be in the same Saloon room (never talk through the pool-room wall)
            if (!IsSameSaloonZone(saloon, eA.Npc, eB.Npc) || !IsSameSaloonZone(saloon, eA.Npc, eC.Npc))
                continue;

            bool allowRoomWide = IsInSaloonMainHall(saloon, eA.Npc)
                && IsInSaloonMainHall(saloon, eB.Npc)
                && IsInSaloonMainHall(saloon, eC.Npc)
                && (IsBarStaff(eA.Npc) || IsBarStaff(eB.Npc) || IsBarStaff(eC.Npc));
            float maxSep = allowRoomWide ? SaloonMainHallRoomWideRadiusTiles : TrioMaxSeparationTiles;
            float maxSepSq = maxSep * maxSep;

            // Validate ALL 3 pairwise distances: (A, B), (A, C), and (B, C)
            if (Vector2.DistanceSquared(eA.Npc.Tile, eB.Npc.Tile) > maxSepSq
                || Vector2.DistanceSquared(eA.Npc.Tile, eC.Npc.Tile) > maxSepSq
                || Vector2.DistanceSquared(eB.Npc.Tile, eC.Npc.Tile) > maxSepSq)
                continue;

            bool anyOnDuty = ShopDutyDetector.IsShopkeeperOnDuty(eA.Npc, saloon)
                || ShopDutyDetector.IsShopkeeperOnDuty(eB.Npc, saloon)
                || ShopDutyDetector.IsShopkeeperOnDuty(eC.Npc, saloon);
            if (anyOnDuty && !def.AllowOnDuty)
                continue;

            int minHearts = Math.Min(
                witness.getFriendshipHeartLevelForNPC(eA.Npc.Name),
                Math.Min(witness.getFriendshipHeartLevelForNPC(eB.Npc.Name), witness.getFriendshipHeartLevelForNPC(eC.Npc.Name)));

            if (!MatchesContext(def.TimeBand, def.Days, def.Weather, def.Seasons, def.MinHearts, timeBand, dayName, weather, season, minHearts))
                continue;

            results.Add((def, eA.Npc, eB.Npc, eC.Npc, witness));
        }

        return results;
    }

    private bool TryStartDuo(GameLocation saloon, List<(SaloonDuoConversation Def, NPC NpcA, NPC NpcB, Farmer Witness)> candidates, ulong gameTick)
    {
        string locKey = saloon.NameOrUniqueName ?? saloon.Name ?? "Saloon";
        if (!_memory.TryPickWeightedFresh(locKey, candidates, c => c.Def.Id, c => c.Def.Weight, out var chosen))
            return false;
        if (UmbraPreDawnGate.IsSuppressedContext(saloon, chosen.NpcA, chosen.NpcB))
            return false;

        var session = new ActiveSaloonConversation
        {
            ConversationId = chosen.Def.Id,
            LocationName = locKey,
            NpcAName = chosen.NpcA.Name,
            NpcBName = chosen.NpcB.Name,
            WitnessFarmerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(chosen.NpcA, chosen.Witness),
            Turns = chosen.Def.Turns,
            NextTurnIndex = 0,
            NextTurnTick = gameTick
        };
        _activeConversationsByLoc[locKey] = session;
        TickActiveConversation(locKey, session, gameTick);
        if (session.NextTurnIndex <= 0)
            return false;

        _memory.RecordShown(locKey, chosen.Def.Id);
        return true;
    }

    private bool TryStartTrio(GameLocation saloon, List<(SaloonTrioConversation Def, NPC NpcA, NPC NpcB, NPC NpcC, Farmer Witness)> candidates, ulong gameTick)
    {
        string locKey = saloon.NameOrUniqueName ?? saloon.Name ?? "Saloon";
        if (!_memory.TryPickWeightedFresh(locKey, candidates, c => c.Def.Id, c => c.Def.Weight, out var chosen))
            return false;
        if (UmbraPreDawnGate.IsSuppressedContext(saloon, chosen.NpcA, chosen.NpcB, chosen.NpcC))
            return false;

        var session = new ActiveSaloonConversation
        {
            ConversationId = chosen.Def.Id,
            LocationName = locKey,
            NpcAName = chosen.NpcA.Name,
            NpcBName = chosen.NpcB.Name,
            NpcCName = chosen.NpcC.Name,
            WitnessFarmerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(chosen.NpcA, chosen.Witness),
            Turns = chosen.Def.Turns,
            NextTurnIndex = 0,
            NextTurnTick = gameTick
        };
        _activeConversationsByLoc[locKey] = session;
        TickActiveConversation(locKey, session, gameTick);
        if (session.NextTurnIndex <= 0)
            return false;

        _memory.RecordShown(locKey, chosen.Def.Id);
        return true;
    }

    private static List<SaloonSoloEntry> FilterSoloEntries(
        List<SaloonSoloEntry> source,
        string timeBand,
        string dayName,
        string weather,
        string season,
        int hearts,
        bool isOnDuty)
    {
        var list = new List<SaloonSoloEntry>(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            var e = source[i];
            if (isOnDuty && !e.AllowOnDuty)
                continue;
            if (MatchesContext(e.TimeBand, e.Days, e.Weather, e.Seasons, e.MinHearts, timeBand, dayName, weather, season, hearts))
                list.Add(e);
        }
        return list;
    }

    private static bool HasSpecificContextFilter(SaloonSoloEntry entry)
    {
        return !string.IsNullOrWhiteSpace(entry.TimeBand)
            || (entry.Days != null && entry.Days.Length > 0)
            || (entry.Weather != null && entry.Weather.Length > 0)
            || (entry.Seasons != null && entry.Seasons.Length > 0);
    }

    private static bool MatchesContext(
        string? reqTimeBand,
        string[]? reqDays,
        string[]? reqWeather,
        string[]? reqSeasons,
        int? minHearts,
        string curTimeBand,
        string curDayName,
        string curWeather,
        string curSeason,
        int curHearts)
    {
        if (minHearts.HasValue && curHearts < minHearts.Value)
            return false;
        if (!string.IsNullOrWhiteSpace(reqTimeBand) && !string.Equals(reqTimeBand.Trim(), curTimeBand, StringComparison.OrdinalIgnoreCase))
            return false;
        if (reqDays != null && reqDays.Length > 0 && !reqDays.Any(d => string.Equals(d?.Trim(), curDayName, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (reqWeather != null && reqWeather.Length > 0 && !reqWeather.Any(w => string.Equals(w?.Trim(), curWeather, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (reqSeasons != null && reqSeasons.Length > 0 && !reqSeasons.Any(s => string.Equals(s?.Trim(), curSeason, StringComparison.OrdinalIgnoreCase)))
            return false;
        return true;
    }

    private static NPC? ResolveTurnSpeaker(string? spec, NPC npcA, NPC npcB, NPC? npcC)
    {
        if (string.IsNullOrWhiteSpace(spec) || spec.Equals("A", StringComparison.OrdinalIgnoreCase))
            return npcA;
        if (spec.Equals("B", StringComparison.OrdinalIgnoreCase))
            return npcB;
        if (spec.Equals("C", StringComparison.OrdinalIgnoreCase))
            return npcC;
        if (string.Equals(spec, npcA.Name, StringComparison.OrdinalIgnoreCase))
            return npcA;
        if (string.Equals(spec, npcB.Name, StringComparison.OrdinalIgnoreCase))
            return npcB;
        if (npcC != null && string.Equals(spec, npcC.Name, StringComparison.OrdinalIgnoreCase))
            return npcC;
        return npcA;
    }

    private static string ResolveLocalizedSaloonText(string textKey, NPC speaker, Farmer? witnessFarmer, string? witnessNameOverride)
    {
        if (string.IsNullOrWhiteSpace(textKey))
            return string.Empty;

        string pName = !string.IsNullOrWhiteSpace(witnessNameOverride)
            ? witnessNameOverride
            : (witnessFarmer != null
                ? GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(speaker, witnessFarmer)
                : (Game1.player?.displayName ?? Game1.player?.Name ?? "Farmer"));

        string line = I18n.Get(textKey, new { playerName = pName, npcName = speaker.displayName ?? speaker.Name });
        if (string.IsNullOrWhiteSpace(line) || string.Equals(line, textKey, StringComparison.Ordinal))
            return string.Empty;
        return line;
    }

    /// <summary>v9.5.0: plays a bank sound cue; a missing / invalid cue is logged at Trace (no silent catch).</summary>
    private static void PlaySaloonCue(GameLocation? loc, string? cue)
    {
        if (loc == null || string.IsNullOrWhiteSpace(cue))
            return;
        try
        {
            loc.playSound(cue);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[Saloon] Sound cue '{cue}' skipped on '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
        }
    }

    /// <summary>
    /// v9.5.0 (S-03): Co-op heuristic for "a farmer is talking to this NPC". <c>Game1.dialogueUp</c> / <c>currentSpeaker</c>
    /// only describe the host, so a farmhand within 1.5 tiles who faces the NPC is treated as being in dialogue with it.
    /// S-16: the host (<c>Game1.player</c>) is skipped: its real dialogue is already caught by <c>dialogueUp</c>, and a
    /// host simply standing at the bar facing Gus / Emily must not cancel the bar duo before its first turn.
    /// </summary>
    private static bool IsAnyFarmerFacingNpcClosely(NPC? npc)
    {
        if (npc?.currentLocation == null)
            return false;

        foreach (var f in Game1.getOnlineFarmers())
        {
            if (f == null || ReferenceEquals(f, Game1.player) || !ReferenceEquals(f.currentLocation, npc.currentLocation))
                continue;
            Vector2 delta = npc.Tile - f.Tile;
            if (delta.LengthSquared() > 1.5f * 1.5f)
                continue;

            int towardNpc = Math.Abs(delta.X) >= Math.Abs(delta.Y)
                ? (delta.X >= 0f ? 1 : 3)
                : (delta.Y >= 0f ? 2 : 0);
            if (f.FacingDirection == towardNpc)
                return true;
        }
        return false;
    }

    private static bool AnyOnlineFarmerInLocation(string? locName)
    {
        if (string.IsNullOrWhiteSpace(locName))
            return false;

        foreach (var f in Game1.getOnlineFarmers())
        {
            if (f?.currentLocation != null
                && (string.Equals(f.currentLocation.NameOrUniqueName, locName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(f.currentLocation.Name, locName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ContainsVenueKeyword(string text, string[] keywords)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        // Enforce word / separator / PascalCase boundaries for ALL keywords (including > 4 chars)
        for (int i = 0; i < keywords.Length; i++)
        {
            string kw = keywords[i];
            int idx = 0;
            while ((idx = text.IndexOf(kw, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                bool leftOk = idx == 0
                    || !char.IsLetter(text[idx - 1])
                    || (char.IsLower(text[idx - 1]) && char.IsUpper(text[idx]));
                int end = idx + kw.Length;
                bool rightOk = end >= text.Length
                    || !char.IsLetter(text[end])
                    || char.IsUpper(text[end])
                    || ((text[end] == 's' || text[end] == 'S')
                        && (end + 1 >= text.Length || !char.IsLetter(text[end + 1]) || char.IsUpper(text[end + 1])));
                if (leftOk && rightOk)
                    return true;
                idx += 1;
            }
        }
        return false;
    }

    private static bool HasActiveMonstersInLocation(GameLocation loc)
    {
        if (loc.characters == null || loc.characters.Count == 0)
            return false;

        for (int i = 0; i < loc.characters.Count; i++)
        {
            if (loc.characters[i] is Monster)
                return true;
        }
        return false;
    }

    private static int CountEligibleVillagersInLocation(GameLocation loc)
    {
        if (loc.characters == null || loc.characters.Count == 0)
            return 0;

        int count = 0;
        for (int i = 0; i < loc.characters.Count; i++)
        {
            var ch = loc.characters[i];
            if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value || ch.Age == NPC.child)
                continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(ch))
                continue;
            count++;
        }
        return count;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // S-12: console diagnostics (`vb_saloon_status` / `vb_saloon_now`). Read-only except the forced moment, which
    // reuses the normal start paths (memory, RecordSpeech, cooldowns afterwards) and only skips cooldown gates.
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>`vb_saloon_status`: toggles, banks, venue, claim, session, gaps and the first gate of every villager here.</summary>
    public string BuildStatusReport(Farmer farmer)
    {
        var sb = new StringBuilder(1024);
        var cfg = ModEntry.Config;
        ulong now = ModEntry.CurrentTick;
        GameLocation? loc = farmer.currentLocation;
        string locKey = loc?.NameOrUniqueName ?? loc?.Name ?? "(none)";

        sb.AppendLine($"[Saloon] Status @ '{locKey}' | time {Game1.timeOfDay} ({GetTimeBand(Game1.timeOfDay)}) | {GetDayOfWeekName(Game1.dayOfMonth)}");
        sb.AppendLine(
            $"Config: EnableMod={OnOff(cfg.EnableMod)} | EnableCharacterAmbientChatter={OnOff(cfg.EnableCharacterAmbientChatter)}"
            + $" | EnableAmbientTownConversations={OnOff(cfg.EnableAmbientTownConversations)} | QuietPhotoMode={OnOff(cfg.QuietPhotoMode)}"
            + $" | Pacing={cfg.LivingPacingPreset} gap={Secs(BubbleBreathingDirector.Instance.GetEffectiveGapTicks())}s");

        string? blocker = DescribeConfigBlocker(cfg) ?? DescribeWorldBlocker(loc);
        sb.AppendLine($"Blocker: {blocker ?? "none"}");
        if (blocker == null && !cfg.EnableAmbientTownConversations)
            sb.AppendLine("Note: duos / trios are off ('EnableAmbientTownConversations' is off); solo lines only.");
        sb.AppendLine(
            $"Banks: loaded={YesNo(_loader.IsLoaded)} solo={_loader.TotalSoloCount} ({_loader.SoloByNpc.Count} NPCs)"
            + $" archetype={_loader.TotalArchetypeCount} venue={_loader.TotalVenueEntryCount} duos={_loader.TotalDuoCount} trios={_loader.TotalTrioCount}");

        if (loc == null)
            return sb.ToString().TrimEnd();

        var venue = ResolveVenueType(loc);
        sb.Append($"Venue: {venue}");
        if (IsSaloonLocation(loc))
        {
            string scanned = _venueHasReachableSpeakers.TryGetValue(locKey, out bool reachable) ? YesNo(reachable) : "not scanned yet";
            sb.Append($" | claim={YesNo(ShouldClaimSaloon(loc))} | reachable speakers (last scan)={scanned}");
        }
        if (_activeConversationsByLoc.TryGetValue(locKey, out var session))
            sb.Append($" | session='{session.ConversationId}' turn {session.NextTurnIndex}/{session.Turns.Count}");
        else
            sb.Append(" | session=none");
        if (BubbleBreathingDirector.Instance.TryGetMapReadyTick(locKey, out ulong mapReady) && mapReady > now)
            sb.Append($" | map gap {Secs(mapReady - now)}s");
        else
            sb.Append(" | map gap ready");
        sb.AppendLine();

        if (venue == SaloonVenueType.None)
        {
            sb.AppendLine("This map is not a supported social venue right now (Stardrop Saloon, tavern-like hub or busy plaza).");
            return sb.ToString().TrimEnd();
        }

        if (loc.characters == null || loc.characters.Count == 0)
        {
            sb.AppendLine("NPCs: none on this map.");
            return sb.ToString().TrimEnd();
        }

        var witnesses = CollectWitnessesInLocation(loc);
        ReadVenueContext(loc, out string timeBand, out string dayName, out string weather, out string season);
        sb.AppendLine($"Context: band={timeBand} day={dayName} weather={weather} season={season} | witness radius {WitnessRadiusTiles.ToString("0.#", CultureInfo.InvariantCulture)} tiles");

        int listed = 0;
        for (int i = 0; i < loc.characters.Count; i++)
        {
            var ch = loc.characters[i];
            if (ch == null || !ch.IsVillager)
                continue;
            listed++;

            var gate = EvaluateNpcGate(loc, ch, now, ignoreCooldowns: false);
            Farmer? witness = FindClosestWitness(witnesses, ch.Tile);
            float nearest = NearestDistance(witnesses, ch.Tile);
            bool onDuty = ShopDutyDetector.IsShopkeeperOnDuty(ch, loc);
            string zone = IsSaloonLocation(loc) ? (IsInSaloonMainHall(loc, ch) ? " main-hall" : " side-room") : string.Empty;

            string verdict = gate switch
            {
                SaloonNpcGate.Ready when witness == null => "OUT_OF_RANGE",
                SaloonNpcGate.SaloonCooldown => $"SaloonCooldown {Secs(RemainingSaloonCooldown(ch.Name, now))}s",
                SaloonNpcGate.BubbleBreathingGap => DescribeBreathingGap(locKey, ch, now),
                SaloonNpcGate.Ready => "READY",
                _ => gate.ToString()
            };

            string lines = DescribeMatchingLines(venue, ch, witness ?? farmer, onDuty, timeBand, dayName, weather, season);
            string dist = float.IsPositiveInfinity(nearest) ? "-" : nearest.ToString("0.0", CultureInfo.InvariantCulture);
            sb.AppendLine($"  - {ch.Name} @ ({ch.TilePoint.X},{ch.TilePoint.Y}){zone} dist={dist}{(onDuty ? " on-duty" : string.Empty)}: {verdict} | lines {lines}");
        }

        if (listed == 0)
            sb.AppendLine("NPCs: no villagers on this map.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// `vb_saloon_now [auto|solo|duo|trio]`: forces one moment here, skipping ONLY cooldown gates. A disabled toggle,
    /// a festival / event, a non-venue map or a running conversation aborts with the exact reason.
    /// </summary>
    public bool TryForceMoment(Farmer? farmer, string? kindArg, out string report)
    {
        if (!Context.IsWorldReady || farmer?.currentLocation == null)
        {
            report = "You must be in-game.";
            return false;
        }
        if (!TryParseForceKind(kindArg, out var kind))
        {
            report = $"Unknown mode '{kindArg}'. Usage: vb_saloon_now [auto|solo|duo|trio]";
            return false;
        }

        var cfg = ModEntry.Config;
        string? configBlocker = DescribeConfigBlocker(cfg);
        if (configBlocker != null)
        {
            report = $"Aborted, blocked by config: {configBlocker}";
            return false;
        }
        if (kind is SaloonForceKind.Duo or SaloonForceKind.Trio && !cfg.EnableAmbientTownConversations)
        {
            report = "Aborted, blocked by config: 'EnableAmbientTownConversations' (GMCM: Living Town Conversations) is off, so Saloon duos / trios are disabled. Solos still work: vb_saloon_now solo";
            return false;
        }

        GameLocation loc = farmer.currentLocation;
        string locKey = loc.NameOrUniqueName ?? loc.Name ?? "Saloon";
        string? worldBlocker = DescribeWorldBlocker(loc);
        if (worldBlocker != null)
        {
            report = $"Aborted: {worldBlocker}";
            return false;
        }
        if (!_loader.IsLoaded)
        {
            report = "Aborted: no Saloon banks are loaded ('assets/saloon' is missing or empty).";
            return false;
        }
        if (!IsActiveForLocation(loc, out var venue))
        {
            report = $"Aborted: '{locKey}' is not a supported social venue right now.";
            return false;
        }
        if (venue != SaloonVenueType.StardropSaloon && kind is SaloonForceKind.Duo or SaloonForceKind.Trio)
        {
            report = $"Aborted: '{locKey}' is a {venue}; generic venues only play solo archetype lines. Use: vb_saloon_now solo";
            return false;
        }
        if (HasActiveSessionInLocation(locKey))
        {
            report = "A Saloon conversation is already running here; wait for it to finish.";
            return false;
        }

        ulong tick = ModEntry.CurrentTick;
        var witnesses = CollectWitnessesInLocation(loc);
        bool started;
        if (kind == SaloonForceKind.Auto)
        {
            started = TryRunVenueMoment(loc, venue, witnesses, tick, ignoreCooldowns: true);
        }
        else
        {
            var allEligible = CollectEligibleSaloonNpcs(loc, witnesses, tick, ignoreCooldowns: true, out var witnessed, out _);
            if (witnessed.Count == 0)
            {
                report = $"No villager can speak here: none passes the eligibility gates within {WitnessRadiusTiles.ToString("0.#", CultureInfo.InvariantCulture)} tiles of a farmer. Run vb_saloon_status.";
                return false;
            }

            ReadVenueContext(loc, out string timeBand, out string dayName, out string weather, out string season);
            switch (kind)
            {
                case SaloonForceKind.Solo:
                    started = venue == SaloonVenueType.StardropSaloon
                        ? TryStartSoloOrArchetype(loc, witnessed, timeBand, dayName, weather, season, tick)
                        : TryStartGenericVenueMoment(loc, venue == SaloonVenueType.SocialTavernHub ? SocialTavernVenueKey : CustomPlazaVenueKey,
                            witnessed, timeBand, dayName, weather, season, tick);
                    break;
                case SaloonForceKind.Duo:
                    var duos = _loader.HasDuos ? FindEligibleDuos(loc, allEligible, timeBand, dayName, weather, season) : null;
                    started = duos != null && duos.Count > 0 && TryStartDuo(loc, duos, tick);
                    break;
                default:
                    var trios = _loader.HasTrios ? FindEligibleTrios(loc, allEligible, timeBand, dayName, weather, season) : null;
                    started = trios != null && trios.Count > 0 && TryStartTrio(loc, trios, tick);
                    break;
            }
        }

        if (!started)
        {
            report = $"No {kind.ToString().ToLowerInvariant()} moment could start here: no bank entry matches the villagers present, their distance or tonight's context. Run vb_saloon_status.";
            return false;
        }

        report = DescribeStartedMoment(locKey, tick);
        return true;
    }

    private static bool TryParseForceKind(string? arg, out SaloonForceKind kind)
    {
        kind = SaloonForceKind.Auto;
        if (string.IsNullOrWhiteSpace(arg) || arg.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return true;
        if (arg.Equals("solo", StringComparison.OrdinalIgnoreCase)) { kind = SaloonForceKind.Solo; return true; }
        if (arg.Equals("duo", StringComparison.OrdinalIgnoreCase)) { kind = SaloonForceKind.Duo; return true; }
        if (arg.Equals("trio", StringComparison.OrdinalIgnoreCase)) { kind = SaloonForceKind.Trio; return true; }
        return false;
    }

    private string DescribeStartedMoment(string locKey, ulong tick)
    {
        if (_activeConversationsByLoc.TryGetValue(locKey, out var session))
        {
            string who = string.IsNullOrWhiteSpace(session.NpcCName)
                ? $"{session.NpcAName} + {session.NpcBName}"
                : $"{session.NpcAName} + {session.NpcBName} + {session.NpcCName}";
            return $"Started '{session.ConversationId}' ({who}), {session.Turns.Count} turns. Cooldowns skipped.";
        }

        foreach (var kv in _npcLastSpokeTick)
        {
            if (kv.Value == tick)
                return $"'{kv.Key}' spoke a solo line. Cooldowns skipped.";
        }
        return "Moment started. Cooldowns skipped.";
    }

    /// <summary>Non-config reasons the engine never runs (Co-op host authority, festivals, events).</summary>
    private static string? DescribeWorldBlocker(GameLocation? loc)
    {
        if (!Context.IsMainPlayer)
            return "only the host runs the Saloon engine (this player is a farmhand).";
        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
            return "festival day, wedding or event in progress (the Saloon engine never runs then).";
        if (loc?.currentEvent != null)
            return "an event is running on this map.";
        return null;
    }

    private string DescribeMatchingLines(
        SaloonVenueType venue, NPC npc, Farmer witness, bool onDuty,
        string timeBand, string dayName, string weather, string season)
    {
        int hearts = witness.getFriendshipHeartLevelForNPC(npc.Name);
        string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(npc);

        if (venue == SaloonVenueType.StardropSaloon)
        {
            if (_loader.SoloByNpc.TryGetValue(npc.Name, out var own) && own.Count > 0)
            {
                int ownCount = FilterSoloEntries(own, timeBand, dayName, weather, season, hearts, onDuty).Count;
                if (ownCount > 0)
                    return $"own={ownCount}";
            }
            if (_loader.Archetypes.TryGetValue(arch, out var archEntries) || _loader.Archetypes.TryGetValue("chill", out archEntries))
                return $"archetype '{arch}'={FilterSoloEntries(archEntries, timeBand, dayName, weather, season, hearts, onDuty).Count}";
            return "0";
        }

        string venueKey = venue == SaloonVenueType.SocialTavernHub ? SocialTavernVenueKey : CustomPlazaVenueKey;
        if (_loader.TryGetVenueArchetypeEntries(venueKey, arch, out var venueEntries) && venueEntries != null)
            return $"venue '{arch}'={FilterSoloEntries(venueEntries, timeBand, dayName, weather, season, hearts, onDuty).Count}";
        return "0";
    }

    private string DescribeBreathingGap(string locKey, NPC npc, ulong now)
    {
        if (BubbleBreathingDirector.HasActiveBubble(npc))
            return "BubbleBreathing (bubble still visible)";
        if (BubbleBreathingDirector.Instance.TryGetMapReadyTick(locKey, out ulong mapReady) && mapReady > now)
            return $"BubbleBreathing (map gap {Secs(mapReady - now)}s)";
        if (BubbleBreathingDirector.Instance.TryGetNpcReadyTick(npc.Name, out ulong npcReady) && npcReady > now)
            return $"BubbleBreathing (npc gap {Secs(npcReady - now)}s)";
        return "BubbleBreathing (another ambient session runs on this map)";
    }

    private ulong RemainingSaloonCooldown(string npcName, ulong now)
        => _npcLastSpokeTick.TryGetValue(npcName, out ulong lastSpoke) && lastSpoke + PerNpcCooldownTicks > now
            ? lastSpoke + PerNpcCooldownTicks - now
            : 0UL;

    private static List<Farmer> CollectWitnessesInLocation(GameLocation loc)
    {
        var list = new List<Farmer>(4);
        foreach (Farmer f in Game1.getOnlineFarmers())
        {
            if (f != null && ReferenceEquals(f.currentLocation, loc))
                list.Add(f);
        }
        return list;
    }

    private static float NearestDistance(List<Farmer> witnesses, Vector2 tile)
    {
        float best = float.PositiveInfinity;
        for (int i = 0; i < witnesses.Count; i++)
            best = Math.Min(best, Vector2.Distance(witnesses[i].Tile, tile));
        return best;
    }

    private static string Secs(ulong ticks) => (ticks / 60.0).ToString("0.0", CultureInfo.InvariantCulture);
    private static string OnOff(bool value) => value ? "on" : "OFF";
    private static string YesNo(bool value) => value ? "yes" : "no";

    public static string GetTimeBand(int timeOfDay)
    {
        if (timeOfDay < 1700) return "afternoon";
        if (timeOfDay < 2100) return "evening";
        return "late";
    }

    public static string GetDayOfWeekName(int dayOfMonth)
    {
        return (dayOfMonth % 7) switch
        {
            1 => "Monday",
            2 => "Tuesday",
            3 => "Wednesday",
            4 => "Thursday",
            5 => "Friday",
            6 => "Saturday",
            _ => "Sunday"
        };
    }

    private static string GetEffectiveSaloonWeather(GameLocation loc)
    {
        if (loc.IsOutdoors)
        {
            if (LocationClimateHelper.IsSnowingEffectively(loc)) return "snow";
            if (LocationClimateHelper.IsLightningEffectively(loc)) return "storm";
            if (LocationClimateHelper.IsRainingEffectively(loc)) return "rain";
            return "clear";
        }

        if (!LocationClimateHelper.IsWarmClimate(loc) && (loc.IsSnowingHere() || (loc.InValleyContext() && Game1.isSnowing)))
            return "snow";
        if (!LocationClimateHelper.IsDesertOrArid(loc) && (loc.IsLightningHere() || (loc.InValleyContext() && Game1.isLightning)))
            return "storm";
        if (!LocationClimateHelper.IsDesertOrArid(loc) && (loc.IsRainingHere() || (loc.InValleyContext() && (Game1.isRaining || Game1.isGreenRain))))
            return "rain";
        return "clear";
    }
}
