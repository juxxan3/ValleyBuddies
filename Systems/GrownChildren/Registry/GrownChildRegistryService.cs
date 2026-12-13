using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Characters;
using StardewValley.GameData.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Authoritative Host-driven registry for Valley Buddies grown children (v8.0.0 Fase 1A)
/// and external permanent household dependents registered via IValleyAgencyHouseholdApi.
/// Guarantees 100% save-safety: vanilla Child is NEVER deleted (hibernated in RAM, restored in OnSaving),
/// and dynamic grown-child NPC instances are removed before XML serialization and cleanly re-injected after save.
/// </summary>
public sealed partial class GrownChildRegistryService
{
    public static GrownChildRegistryService Instance { get; } = new();

    public const string SaveDataKey = "Juxxan.ValleyBuddies.GrownChildren";
    public const string CustomFieldIsPlayerChild = "Juxxan.ValleyBuddies/IsPlayerChild";
    public const string CustomFieldOwnerFarmerId = "Juxxan.ValleyBuddies/OwnerFarmerId";
    public const string CustomFieldCaveArchetype = "Juxxan.ValleyBuddies/CaveArchetype";
    public const string CustomFieldPersonality = "Juxxan.ValleyBuddies/Personality";

    private static readonly Vector2 HibernatedOffscreenPos = new(-6400f, -6400f);

    private static readonly string[] HardConflictModIds =
    {
        "Candidus42.LittleNPCs",
        "aedenthorn.FarmersChildren",
        "mushymato.FarmersChildren"
    };

    private IModHelper? _helper;
    private IMonitor? _monitor;

    private GrownChildrenSaveState _state = new();
    private readonly Dictionary<string, GrownChildProfile> _profilesById = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<GrownChildProfile> _cachedProfiles = Array.Empty<GrownChildProfile>();
    private readonly HashSet<string> _marriedPartnerNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _childCottageLocations = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasAnyPendingRobinErrand;
    private readonly Dictionary<string, ulong> _thankYouClosedTickByChild = new(StringComparer.OrdinalIgnoreCase);

    public bool HasAnyPendingRobinErrand => _hasAnyPendingRobinErrand;

    // ─────────────────────────────────────────────────────────────────────────
    // v9.0 Per-tick child NPC cache for the hot Update loops (Routine, MiniFarm, Ranch, Fisher,
    // TerritoryWork, ResourceGathering, Foraging). Avoids a full Game1.getCharacterFromName world scan per
    // child per service; each entry is re-validated once per tick (ModEntry.CurrentTick, 0 Game1.ticks).
    // ─────────────────────────────────────────────────────────────────────────

    private readonly Dictionary<string, (NPC Npc, ulong ValidatedTick)> _childNpcCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves a grown child NPC by id. Same result as <c>Game1.getCharacterFromName(id, mustBeVillager: false)</c>,
    /// but reuses the last instance while it is still the same named NPC standing in its current location.
    /// </summary>
    public bool TryGetChildNpc(string? childNpcId, out NPC? npc)
    {
        npc = null;
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;

        ulong now = ModEntry.CurrentTick;
        if (_childNpcCache.TryGetValue(childNpcId, out var entry))
        {
            NPC cached = entry.Npc;
            if (entry.ValidatedTick == now && cached != null)
            {
                npc = cached;
                return true;
            }
            if (cached != null
                && cached.currentLocation != null
                && string.Equals(cached.Name, childNpcId, StringComparison.OrdinalIgnoreCase)
                && cached.currentLocation.characters.Contains(cached))
            {
                _childNpcCache[childNpcId] = (cached, now);
                npc = cached;
                return true;
            }
        }

        NPC? found = Game1.getCharacterFromName(childNpcId, mustBeVillager: false);
        if (found != null)
            _childNpcCache[childNpcId] = (found, now);
        else
            _childNpcCache.Remove(childNpcId);
        npc = found;
        return found != null;
    }

    /// <summary>Convenience wrapper over <see cref="TryGetChildNpc"/> for <c>var npc = ...</c> call sites.</summary>
    public NPC? GetChildNpcCached(string? childNpcId)
    {
        TryGetChildNpc(childNpcId, out NPC? npc);
        return npc;
    }

    /// <summary>Drops every cached NPC reference (day start, title, profile set changes, spawn/despawn).</summary>
    public void ClearChildNpcCache()
    {
        _childNpcCache.Clear();
    }

    private void RebuildFastLookupCaches()
    {
        _marriedPartnerNames.Clear();
        _childCottageLocations.Clear();
        _hasAnyPendingRobinErrand = false;

        if (_profilesById.Count == 0)
        {
            _cachedProfiles = Array.Empty<GrownChildProfile>();
            return;
        }

        var snapshot = new List<GrownChildProfile>(_profilesById.Count);
        foreach (var p in _profilesById.Values)
        {
            if (p == null)
                continue;
            snapshot.Add(p);
            if (p.IsMarried && !string.IsNullOrWhiteSpace(p.PartnerNpcId))
                _marriedPartnerNames.Add(p.PartnerNpcId);
            if (p.IsIndependent
                && p.Territory?.UsesExistingHouse != true
                && !string.IsNullOrWhiteSpace(p.AssignedCottageIndoorsName)
                && !string.Equals(p.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase))
            {
                _childCottageLocations.Add(p.AssignedCottageIndoorsName);
            }
            if (!string.IsNullOrWhiteSpace(p.PendingRobinErrandKind))
                _hasAnyPendingRobinErrand = true;
        }
        _cachedProfiles = snapshot;
    }
    private readonly Dictionary<string, ExternalHouseholdDependentRecord> _externalDependentsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _originalPartnerDatableById = new(StringComparer.OrdinalIgnoreCase);

    public bool HasHardChildModConflict { get; private set; }
    public string? HardConflictModName { get; private set; }
    public bool HasSoftFamilyModWarning { get; private set; }
    public string? SoftFamilyModName { get; private set; }

    private GrownChildRegistryService() { }

    public bool IsSystemActive =>
        ModEntry.Config?.EnableGrownChildren != false && !HasHardChildModConflict;

    /// <summary>
    /// v8.9.2 Centralized Milestone Priority Guard (Single Source of Truth):
    /// Priority 1 (Absolute): ThankYouScenePlayed after Cottage completion (plus a 180-tick breathing window after closing it).
    /// Priority 1B: Active physical errand to Robin's Carpenter Shop (ScienceHouse) so no other prompt interrupts it.
    /// Blocks loans, autonomous purchases, news walk-overs, Ranch requests, Big Cottage requests, and Courtship until resolved!
    /// </summary>
    public bool HasBlockingMilestonePending(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;

        if (profile.IsIndependent && !profile.ThankYouScenePlayed)
            return true;

        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return true;

        if (_thankYouClosedTickByChild.TryGetValue(profile.ChildNpcId, out ulong closedTick)
            && ModEntry.CurrentTick < closedTick + 180UL)
        {
            return true;
        }

        return false;
    }

    public void RecordThankYouSceneClosed(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _thankYouClosedTickByChild[childNpcId] = ModEntry.CurrentTick;
    }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        GrownChildPortraitBankService.Instance.Initialize(helper.DirectoryPath);
        DetectIncompatibleChildMods(helper, monitor);
    }

    private void DetectIncompatibleChildMods(IModHelper helper, IMonitor monitor)
    {
        HasHardChildModConflict = false;
        HardConflictModName = null;
        HasSoftFamilyModWarning = false;
        SoftFamilyModName = null;

        try
        {
            foreach (string modId in HardConflictModIds)
            {
                if (helper.ModRegistry.IsLoaded(modId))
                {
                    var info = helper.ModRegistry.Get(modId);
                    HasHardChildModConflict = true;
                    HardConflictModName = info?.Manifest?.Name ?? modId;
                    monitor.Log(
                        $"[GrownChildren] Incompatible child-NPC mod detected: '{HardConflictModName}' ({modId}). " +
                        "Valley Buddies Grown Children promotion & hibernation has been automatically disabled to prevent duplicate child NPCs.",
                        LogLevel.Warn);
                    break;
                }
            }

            foreach (var mod in helper.ModRegistry.GetAll())
            {
                string uid = mod.Manifest.UniqueID ?? string.Empty;
                if (uid.Contains("ImmersiveFamily", StringComparison.OrdinalIgnoreCase))
                {
                    HasSoftFamilyModWarning = true;
                    SoftFamilyModName = mod.Manifest.Name ?? uid;
                    monitor.Log(
                        $"[GrownChildren] Notice: '{SoftFamilyModName}' ({uid}) is loaded alongside Valley Buddies Grown Children. " +
                        "Both mods may trigger independent family events.",
                        LogLevel.Info);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            monitor.Log($"[GrownChildren] Error checking child mod compatibility: {ex.Message}", LogLevel.Trace);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Fast central predicates (used by all 16 guards & IValleyAgencyHouseholdApi)
    // ─────────────────────────────────────────────────────────────────────────

    public bool IsPlayerChildNpcName(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return false;

        if (_profilesById.ContainsKey(npcName))
            return true;

        try
        {
            if (Game1.characterData != null
                && Game1.characterData.TryGetValue(npcName, out var cData)
                && cData?.CustomFields != null
                && cData.CustomFields.TryGetValue(CustomFieldIsPlayerChild, out string? flag)
                && string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Registry] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        return false;
    }

    public bool IsPlayerChildNpc(NPC? npc)
    {
        if (npc == null) return false;
        return IsPlayerChildNpcName(npc.Name);
    }

    public bool IsPlayerChildOrNonRomanticDependent(NPC? npc)
    {
        if (npc == null) return false;
        return IsPlayerChildOrNonRomanticDependentName(npc.Name);
    }

    public bool IsPlayerChildOrNonRomanticDependentName(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return false;

        return IsPlayerChildNpcName(npcName) || _externalDependentsById.ContainsKey(npcName);
    }

    public bool IsResidentInFarmerHome(NPC? npc)
    {
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
            return false;

        if (_profilesById.TryGetValue(npc.Name, out var profile))
            return !profile.IsIndependent;

        if (_externalDependentsById.ContainsKey(npc.Name))
            return true;

        return false;
    }

    public bool IsLivingOnPlayerFarm(NPC? npc)
    {
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
            return false;

        if (_profilesById.Count == 0 && _externalDependentsById.Count == 0)
            return false;

        if (_profilesById.ContainsKey(npc.Name))
            return true;

        if (_externalDependentsById.ContainsKey(npc.Name))
            return true;

        if (_marriedPartnerNames.Contains(npc.Name))
            return true;

        return false;
    }

    public bool IsPartnerOfGrownChild(NPC? npc)
    {
        return IsPartnerOfGrownChild(npc, out _);
    }

    public bool IsPartnerOfGrownChild(NPC? npc, out GrownChildProfile? childProfile)
    {
        childProfile = null;
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
            return false;

        foreach (var p in _profilesById.Values)
        {
            if (p != null
                && !string.IsNullOrWhiteSpace(p.PartnerNpcId)
                && p.CourtshipStage >= 1
                && string.Equals(p.PartnerNpcId, npc.Name, StringComparison.OrdinalIgnoreCase))
            {
                childProfile = p;
                return true;
            }
        }

        return false;
    }

    public LiveQaCampaignState GetLiveQaState()
    {
        _state.LiveQa ??= new LiveQaCampaignState();
        return _state.LiveQa;
    }

    public void SaveLiveQaState()
    {
        if (Context.IsMainPlayer)
            PersistStateToSave();
    }

    public bool IsChildCottageLocation(GameLocation? loc)
    {
        if (loc == null || _childCottageLocations.Count == 0 || string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
            return false;
        if (string.Equals(loc.NameOrUniqueName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase))
            return false;

        return _childCottageLocations.Contains(loc.NameOrUniqueName);
    }

    public string? GetResidentHomeLocationName(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName))
            return null;

        if (_profilesById.TryGetValue(npcName, out var profile) && !string.IsNullOrWhiteSpace(profile.HomeLocationName))
            return profile.HomeLocationName;

        if (_externalDependentsById.TryGetValue(npcName, out var ext))
        {
            var owner = Game1.GetPlayer(ext.OwnerFarmerId, onlyOnline: false);
            var home = owner != null ? Utility.getHomeOfFarmer(owner) : null;
            return home?.NameOrUniqueName ?? "FarmHouse";
        }

        return null;
    }

    public bool TryGetProfile(string? childNpcId, out GrownChildProfile? profile)
    {
        profile = null;
        if (string.IsNullOrWhiteSpace(childNpcId))
            return false;
        return _profilesById.TryGetValue(childNpcId, out profile);
    }

    public IReadOnlyList<GrownChildProfile> GetAllProfiles()
    {
        return _cachedProfiles;
    }

    public HashSet<string> GetDeferredKeysSnapshot()
    {
        return new HashSet<string>(_state.DeferredChildKeys, StringComparer.OrdinalIgnoreCase);
    }

    public Dictionary<string, int> GetDeferredUntilSnapshot()
    {
        return new Dictionary<string, int>(_state.DeferredUntilTotalDay, StringComparer.OrdinalIgnoreCase);
    }

    public static string MakeChildDeferKey(long ownerFarmerId, string childName)
    {
        return $"{ownerFarmerId}:{childName ?? string.Empty}";
    }

    public bool IsChildDeferredToday(long ownerFarmerId, string childName)
    {
        string key = MakeChildDeferKey(ownerFarmerId, childName);
        if (_state.DeferredChildKeys.Contains(key))
            return true;
        if (_state.DeferredUntilTotalDay.TryGetValue(key, out int untilDay) && untilDay > Game1.Date.TotalDays)
            return true;
        return false;
    }

    public void DeferChildGrowth(long ownerFarmerId, string childName, bool permanentKeepToddler, int deferDays = 7)
    {
        if (string.IsNullOrWhiteSpace(childName)) return;

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildGrowthDeferRequest(ownerFarmerId, childName, permanentKeepToddler, deferDays);
            string localKey = MakeChildDeferKey(ownerFarmerId, childName);
            if (permanentKeepToddler)
                _state.DeferredChildKeys.Add(localKey);
            else
                _state.DeferredUntilTotalDay[localKey] = Game1.Date.TotalDays + Math.Max(1, deferDays);
            return;
        }

        string key = MakeChildDeferKey(ownerFarmerId, childName);
        if (permanentKeepToddler)
        {
            _state.DeferredChildKeys.Add(key);
            _state.DeferredUntilTotalDay.Remove(key);
        }
        else
        {
            _state.DeferredChildKeys.Remove(key);
            _state.DeferredUntilTotalDay[key] = Game1.Date.TotalDays + Math.Max(1, deferDays);
        }

        PersistStateToSave();
        BroadcastAllProfilesToFarmhands();
    }

    /// <summary>v9.0.1 Co-op wire sentinel: a farmhand defer request with this day count means "reactivate growth".</summary>
    public const int ReactivateGrowthDeferDaysSentinel = -1;

    /// <summary>
    /// v9.0.1 Undoes "Keep as a toddler for now" (permanent) and "Ask me again in 7 days" for one child, so the
    /// Family Hub promise in vanilla_guide_deferred is real. Host persists + broadcasts; a farmhand asks the host.
    /// </summary>
    public void ReactivateChildGrowth(long ownerFarmerId, string childName)
    {
        if (string.IsNullOrWhiteSpace(childName)) return;

        string key = MakeChildDeferKey(ownerFarmerId, childName);
        _state.DeferredChildKeys.Remove(key);
        _state.DeferredUntilTotalDay.Remove(key);

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildGrowthDeferRequest(ownerFarmerId, childName, permanentKeepToddler: false, deferDays: ReactivateGrowthDeferDaysSentinel);
            return;
        }

        _monitor?.Log($"[GrownChildren] Growth reactivated for vanilla child '{childName}' (owner {ownerFarmerId}).", LogLevel.Info);
        PersistStateToSave();
        BroadcastAllProfilesToFarmhands();
    }

    public bool IsSpouseOfChildOwner(GrownChildProfile? profile, NPC? candidateNpc)
    {
        if (profile == null || candidateNpc == null)
            return false;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        if (owner == null || string.IsNullOrWhiteSpace(owner.spouse))
            return false;

        if (string.Equals(owner.spouse, candidateNpc.Name, StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            if (owner.friendshipData.TryGetValue(candidateNpc.Name, out var fs) && fs != null && (fs.IsMarried() || fs.IsRoommate()))
                return true;
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Registry] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // IValleyAgencyHouseholdApi backing (Untold Stories + sibling mods)
    // ─────────────────────────────────────────────────────────────────────────

    public List<(Child Child, Farmer Owner, int SlotIndex, int DaysAsToddler)> GetEligibleVanillaChildrenForGrowth()
    {
        var results = new List<(Child, Farmer, int, int)>();
        if (!Context.IsWorldReady || !IsSystemActive)
            return results;

        int minDays = Math.Clamp(ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 1, 1, 112);

        foreach (var (house, owner) in EnumerateAllFarmerHomes())
        {
            var children = house.characters
                .OfType<Child>()
                .Where(c => c != null)
                .OrderByDescending(c => c.daysOld.Value)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            for (int slot = 0; slot < children.Count; slot++)
            {
                Child ch = children[slot];
                if (ch.Age < 3)
                    continue;

                if (IsVanillaChildAlreadyPromoted(owner.UniqueMultiplayerID, ch.Name, slot))
                    continue;

                int daysAsToddler = Math.Max(0, ch.daysOld.Value - 55);
                if (daysAsToddler >= minDays)
                {
                    results.Add((ch, owner, slot, daysAsToddler));
                }
            }
        }

        return results;
    }

    public List<(Child Child, Farmer Owner, string HouseName, int SlotIndex, bool IsPromoted)> InspectAllVanillaChildren()
    {
        var list = new List<(Child, Farmer, string, int, bool)>();
        if (!Context.IsWorldReady)
            return list;

        foreach (var (house, owner) in EnumerateAllFarmerHomes())
        {
            var children = house.characters
                .OfType<Child>()
                .Where(c => c != null)
                .OrderByDescending(c => c.daysOld.Value)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            for (int slot = 0; slot < children.Count; slot++)
            {
                Child ch = children[slot];
                bool promoted = IsVanillaChildAlreadyPromoted(owner.UniqueMultiplayerID, ch.Name, slot);
                list.Add((ch, owner, house.NameOrUniqueName, slot, promoted));
            }
        }

        return list;
    }

    private bool IsVanillaChildAlreadyPromoted(long ownerFarmerId, string childName, int slotIndex)
    {
        _ = slotIndex;
        return _profilesById.Values.Any(p =>
            p.OwnerFarmerId == ownerFarmerId
            && string.Equals(p.SourceChildName, childName, StringComparison.OrdinalIgnoreCase));
    }

    private static List<(FarmHouse House, Farmer Owner)> EnumerateAllFarmerHomes()
    {
        var homes = new List<(FarmHouse, Farmer)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var farmer in Game1.getAllFarmers())
        {
            if (farmer == null) continue;
            var house = Utility.getHomeOfFarmer(farmer);
            if (house != null && seen.Add(house.NameOrUniqueName))
            {
                homes.Add((house, farmer));
            }
        }

        if (Game1.getLocationFromName("FarmHouse") is FarmHouse mainHouse && seen.Add(mainHouse.NameOrUniqueName))
        {
            homes.Add((mainHouse, Game1.MasterPlayer ?? Game1.player));
        }

        var farm = Game1.getFarm();
        if (farm?.buildings != null)
        {
            foreach (var b in farm.buildings)
            {
                if (b?.GetIndoors() is Cabin cabin && seen.Add(cabin.NameOrUniqueName))
                {
                    homes.Add((cabin, cabin.owner ?? Game1.MasterPlayer ?? Game1.player));
                }
            }
        }

        return homes;
    }

    public static string BuildDeterministicChildNpcId(long ownerFarmerId, int slotIndex)
    {
        uint hash = (uint)(ownerFarmerId ^ (ownerFarmerId >> 32));
        string shortHex = (hash & 0xFFFFFFu).ToString("X6");
        return $"VB_Child_{shortHex}_{Math.Max(0, slotIndex)}";
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Lifecycle (100% Save-Safe: Saving restores Child & removes dynamic NPC)
    // ─────────────────────────────────────────────────────────────────────────

    public void OnSaveLoaded()
    {
        if (!Context.IsWorldReady)
            return;

        GrownChildPortraitBankService.Instance.ReloadCatalog();
        GrownChildSpriteBaker.Instance.ClearCache();

        if (Context.IsMainPlayer)
        {
            LoadStateFromSave();
            if (IsSystemActive && _profilesById.Count > 0)
            {
                // Reconcile cottage links/moves/demolitions BEFORE spawning grown NPCs
                GrownChildIndependenceService.Instance.ReconcileCottagesOnFarm();
                InvalidateAllGrownChildAssets();
                ActivateAllProfilesInWorld(warpToHome: true);
                BroadcastAllProfilesToFarmhands();
            }
        }
    }

    public void OnDayStarted()
    {
        _childNpcCache.Clear();
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        if (!IsSystemActive)
        {
            DeactivateAllProfilesInWorld(restoreVanillaChildren: true);
            return;
        }

        if (_profilesById.Count > 0)
        {
            // v9.0 Neutralize territories whose map was removed BEFORE any service resolves them onto the Farm
            ReconcileOrphanedTerritories();
            InvalidateAllGrownChildAssets();
            ActivateAllProfilesInWorld(warpToHome: true);
            BroadcastAllProfilesToFarmhands();
        }
    }

    public void OnTimeChanged()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !IsSystemActive || _profilesById.Count == 0)
            return;

        // Neutralize vanilla Child.tenMinuteUpdate wandering while hibernated
        ReanchorHibernatedChildren();
        // Drive cross-map schedule transitions for grown children (Cottage/FarmHouse <-> Farm <-> Town/Shop)
        GrownChildHouseholdRoutineService.Instance.OnTimeChanged();
    }

    public void OnPlayerWarped(GameLocation? newLocation)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !IsSystemActive || _profilesById.Count == 0)
            return;

        if (newLocation is FarmHouse)
        {
            ReanchorHibernatedChildren();
        }
    }

    public void OnReturnedToTitle()
    {
        var childIdsToInvalidate = new List<string>(_profilesById.Count);
        var partnerIdsToInvalidate = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _profilesById.Values)
        {
            if (p == null)
                continue;
            if (!string.IsNullOrWhiteSpace(p.ChildNpcId))
                childIdsToInvalidate.Add(p.ChildNpcId);
            if (!string.IsNullOrWhiteSpace(p.PartnerNpcId))
                partnerIdsToInvalidate.Add(p.PartnerNpcId);
        }
        foreach (string cachedPartner in _originalPartnerDatableById.Keys)
        {
            if (!string.IsNullOrWhiteSpace(cachedPartner))
                partnerIdsToInvalidate.Add(cachedPartner);
        }

        _state = new GrownChildrenSaveState();
        _profilesById.Clear();
        _childNpcCache.Clear();
        RebuildFastLookupCaches();
        _externalDependentsById.Clear();
        _originalPartnerDatableById.Clear();
        _thankYouClosedTickByChild.Clear();
        GrownChildSpriteBaker.Instance.ClearCache();
        CavePersonalityRegistry.ClearDynamicProfiles();

        // Prevent cross-save cache pollution (Data/Characters, Data/Buildings, VB_Child_* & partner dialogues across all locales)
        try
        {
            InvalidateChildAssetKeys(childIdsToInvalidate, partnerIdsToInvalidate, clearBakerCache: true);
            GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Registry] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
    }

    public void CancelIfDisabled(ActionsConfig cfg)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        if (cfg == null || !cfg.EnableGrownChildren || HasHardChildModConflict)
        {
            DeactivateAllProfilesInWorld(restoreVanillaChildren: true);
        }
        else if (_profilesById.Count > 0)
        {
            InvalidateAllGrownChildAssets();
            ActivateAllProfilesInWorld();
            BroadcastAllProfilesToFarmhands();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Programmatic promotion & test reversion (Fase 1A + Fase 1B Creator Menu)
    // ─────────────────────────────────────────────────────────────────────────

    public static void ComputeDeterministicBirthday(int daysOld, out string season, out int day)
    {
        int totalDays = (int)(Game1.stats?.DaysPlayed ?? 1u);
        int birthTotal = totalDays - Math.Max(0, daysOld);
        int dayOfYear = ((birthTotal % 112) + 112) % 112;
        int seasonIdx = (dayOfYear / 28) % 4;
        day = (dayOfYear % 28) + 1;
        season = seasonIdx switch
        {
            1 => "summer",
            2 => "fall",
            3 => "winter",
            _ => "spring"
        };
    }
}
