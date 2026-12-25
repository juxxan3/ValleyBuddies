using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildRegistryService
{
    public bool TryRegisterExternalHouseholdDependent(string dependentNpcId, long ownerFarmerId, string guardianNpcId, string sourceEffectId)
    {
        if (string.IsNullOrWhiteSpace(dependentNpcId))
            return false;

        _externalDependentsById[dependentNpcId] = new ExternalHouseholdDependentRecord
        {
            DependentNpcId = dependentNpcId,
            OwnerFarmerId = ownerFarmerId,
            GuardianNpcId = guardianNpcId ?? string.Empty,
            SourceEffectId = sourceEffectId ?? string.Empty
        };

        _monitor?.Log(
            $"[GrownChildren] Registered external household dependent '{dependentNpcId}' (owner={ownerFarmerId}, guardian={guardianNpcId}, effect={sourceEffectId}).",
            LogLevel.Info);
        return true;
    }

    public bool IsPermanentHouseholdDependent(string dependentNpcId, long ownerFarmerId)
    {
        if (string.IsNullOrWhiteSpace(dependentNpcId))
            return false;

        if (_profilesById.TryGetValue(dependentNpcId, out var profile))
            return ownerFarmerId == 0L || profile.OwnerFarmerId == ownerFarmerId;

        if (_externalDependentsById.TryGetValue(dependentNpcId, out var ext))
            return ownerFarmerId == 0L || ext.OwnerFarmerId == ownerFarmerId;

        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Discovery of eligible vanilla Child toddlers (FarmHouse + all Cabins)
    // ─────────────────────────────────────────────────────────────────────────

    // v9.3.5 Quarantine guard: if reading SaveData fails, never silently overwrite the save with an empty state
    private bool _loadFailed;
    private bool _loadFailedSaveWarned;

    /// <summary>
    /// CRITICAL SAVE-SAFETY HOOK: runs BEFORE Stardew Valley writes the save XML.
    /// Removes all dynamic grown-child NPCs from every GameLocation so zero custom NPCs are serialized
    /// into XML, and restores every vanilla Child visible at a valid tile inside their FarmHouse/Cabin.
    /// </summary>
    public void OnSaving()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        DeactivateAllProfilesInWorld(restoreVanillaChildren: true);
        RemoveAnyOrphanGrownChildNpcsBeforeSave();
        PersistStateToSave(explicitMutation: false);
    }

    private static void RemoveAnyOrphanGrownChildNpcsBeforeSave()
    {
        Utility.ForEachLocation(loc =>
        {
            if (loc?.characters != null)
            {
                for (int i = loc.characters.Count - 1; i >= 0; i--)
                {
                    var ch = loc.characters[i];
                    if (ch != null
                        && ch.GetType() == typeof(NPC)
                        && !string.IsNullOrWhiteSpace(ch.Name)
                        && ch.Name.StartsWith("VB_Child_", StringComparison.OrdinalIgnoreCase))
                    {
                        loc.characters.RemoveAt(i);
                    }
                }
            }
            return true;
        });
    }

    /// <summary>
    /// Runs right after save completes: if the player stays in session, re-hibernates promoted vanilla Children
    /// and re-spawns the grown child NPCs cleanly.
    /// </summary>
    public void OnSaved()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !IsSystemActive || _profilesById.Count == 0)
            return;

        ActivateAllProfilesInWorld();
    }

    private void LoadStateFromSave()
    {
        _profilesById.Clear();
        CavePersonalityRegistry.ClearDynamicProfiles();
        _loadFailed = false;
        _loadFailedSaveWarned = false;

        try
        {
            _state = _helper?.Data.ReadSaveData<GrownChildrenSaveState>(SaveDataKey) ?? new GrownChildrenSaveState();
            _state.Profiles ??= new List<GrownChildProfile>();
            _state.DeferredChildKeys = _state.DeferredChildKeys != null
                ? new HashSet<string>(_state.DeferredChildKeys, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _state.DeferredUntilTotalDay = _state.DeferredUntilTotalDay != null
                ? new Dictionary<string, int>(_state.DeferredUntilTotalDay, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _state.LiveQa ??= new LiveQaCampaignState();

            bool migratingPreV841 = _state.SchemaVersion < 2;
            foreach (var p in _state.Profiles)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.ChildNpcId))
                    continue;
                // v8.2.0-v8.4.1 safe migration & full null/bounds sanitization for existing and legacy saves
                p.SourceChildName ??= string.Empty;
                p.DisplayName = !string.IsNullOrWhiteSpace(p.DisplayName)
                    ? p.DisplayName.Trim()
                    : (!string.IsNullOrWhiteSpace(p.SourceChildName) ? p.SourceChildName.Trim() : p.ChildNpcId);
                p.ParentTitle ??= string.Empty;
                p.SpouseParentTitle ??= string.Empty;
                p.HomeLocationName = string.IsNullOrWhiteSpace(p.HomeLocationName) ? "FarmHouse" : p.HomeLocationName;
                p.BirthdaySeason = p.BirthdaySeason?.Trim().ToLowerInvariant() is "spring" or "summer" or "fall" or "winter"
                    ? p.BirthdaySeason.Trim().ToLowerInvariant()
                    : "spring";
                p.BirthdayDay = Math.Clamp(p.BirthdayDay, 1, 28);
                p.PersonalityArchetype = string.IsNullOrWhiteSpace(p.PersonalityArchetype) ? "Adventurous" : p.PersonalityArchetype;
                p.CaveArchetype = string.IsNullOrWhiteSpace(p.CaveArchetype) ? "MinerArtisan" : p.CaveArchetype;
                p.AssignedCottageIndoorsName ??= string.Empty;
                p.LastSeedPurchaseSeason ??= string.Empty;
                p.PendingRobinErrandKind ??= string.Empty;
                if (p.SavingsGold < 0) p.SavingsGold = 0;
                if (p.TotalGoldEarned < 0) p.TotalGoldEarned = 0;
                if (p.TotalGoldSpent < 0) p.TotalGoldSpent = 0;
                if (p.TotalCropsHarvested < 0) p.TotalCropsHarvested = 0;
                if (p.TotalAnimalProductsSold < 0) p.TotalAnimalProductsSold = 0;
                if (p.CourtshipStage < 0 || p.CourtshipStage > 4) p.CourtshipStage = Math.Clamp(p.CourtshipStage, 0, 4);
                if (p.CourtshipVisitsCompleted < 0) p.CourtshipVisitsCompleted = 0;
                p.PurchasedItemIds ??= new List<string>();
                p.InstalledDecorStepIds ??= new List<string>();
                p.RecentLedger = p.RecentLedger != null
                    ? p.RecentLedger.Where(e => e != null).ToList()
                    : new List<ChildLedgerEntry>();
                p.SeedInventory = p.SeedInventory != null
                    ? new Dictionary<string, int>(p.SeedInventory.Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value > 0), StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                p.ForageBasketIds ??= new List<string>();
                if (p.LoanOwedToParentGold < 0) p.LoanOwedToParentGold = 0;
                p.DecorThemeId ??= string.Empty;
                p.DecorLayoutPlanId ??= string.Empty;
                p.FamilyPortraitAlbum ??= new List<string>();
                p.CareerPath = GrownChildCareerRegistry.NormalizeCareerId(p.CareerPath);
                p.AssignedCoopIndoorsName ??= string.Empty;
                p.AssignedBarnIndoorsName ??= string.Empty;
                p.PartnerNpcId ??= string.Empty;
                if (migratingPreV841 && p.BigCottageUpgraded)
                    p.BigCottageCelebrationPlayed = true;
                if (p.IsIndependent && p.IndependentOnTotalDay <= 0)
                    p.IndependentOnTotalDay = Game1.Date.TotalDays;
                if (p.BigCottageUpgraded && p.GrowthStage < 4)
                    p.GrowthStage = 4;
                else if (p.IsIndependent && p.GrowthStage < 2)
                    p.GrowthStage = 2;
                else if (p.GrowthStage < 1)
                    p.GrowthStage = 1;

                // v8.9.5 Safe migration for custom mini-farm zone fields:
                // sanitize invalid bounds and mark existing pre-v8.9.5 independent farmers who already tilled plots as prompted
                if (!p.HasCustomMiniFarmZone || p.MiniFarmZoneX < 0 || p.MiniFarmZoneY < 0 || p.MiniFarmZoneWidth <= 0 || p.MiniFarmZoneHeight <= 0)
                {
                    p.HasCustomMiniFarmZone = false;
                    p.MiniFarmZoneX = -1;
                    p.MiniFarmZoneY = -1;
                    p.MiniFarmZoneWidth = 0;
                    p.MiniFarmZoneHeight = 0;
                }
                if (p.IsIndependent && p.ThankYouScenePlayed && (p.TotalCropsHarvested > 0 || p.HasBoughtSeedsThisSeason))
                {
                    p.FarmZonePrompted = true;
                }
                p.Appearance ??= new GrownChildAppearance();
                p.Appearance.HairColorHex = string.IsNullOrWhiteSpace(p.Appearance.HairColorHex) ? "#5A3825" : p.Appearance.HairColorHex;
                p.Appearance.EyeColorHex = string.IsNullOrWhiteSpace(p.Appearance.EyeColorHex) ? "#3A7D44" : p.Appearance.EyeColorHex;
                p.Appearance.ShirtId = string.IsNullOrWhiteSpace(p.Appearance.ShirtId) ? GrownChildSpriteBaker.DefaultDyeableShirtId : p.Appearance.ShirtId;
                p.Appearance.ShirtTintHex = string.IsNullOrWhiteSpace(p.Appearance.ShirtTintHex) ? "#FFFFFF" : p.Appearance.ShirtTintHex;
                p.Appearance.PantsId = string.IsNullOrWhiteSpace(p.Appearance.PantsId) ? "0" : p.Appearance.PantsId;
                p.Appearance.PantsColorHex = string.IsNullOrWhiteSpace(p.Appearance.PantsColorHex) ? "#2E4F7A" : p.Appearance.PantsColorHex;
                p.Appearance.PortraitId ??= string.Empty;
                NormalizeAppearanceGender(p.Appearance);
                if (p.CoopTier < 0 || p.CoopTier > 3) p.CoopTier = !string.IsNullOrWhiteSpace(p.AssignedCoopIndoorsName) ? 1 : 0;
                if (p.BarnTier < 0 || p.BarnTier > 3) p.BarnTier = !string.IsNullOrWhiteSpace(p.AssignedBarnIndoorsName) ? 1 : 0;
                if (p.PendingRanchTileX < 0 || p.PendingRanchTileY < 0)
                {
                    p.PendingRanchTileX = -1;
                    p.PendingRanchTileY = -1;
                }
                p.SentProgressLetterIds ??= new List<string>();
                if (p.LastProgressLetterTotalDay < 0)
                    p.LastProgressLetterTotalDay = 0;
                p.PendingParentHelpLetterKind ??= string.Empty;
                if (p.LastBirthdayCelebratedYear < 0)
                    p.LastBirthdayCelebratedYear = 0;
                if (p.LastDinnerInviteTotalDay < 0)
                    p.LastDinnerInviteTotalDay = 0;
                if (p.DinnerScheduledTotalDay < 0)
                    p.DinnerScheduledTotalDay = 0;
                if (p.LastAnniversaryLetterYear < 0)
                    p.LastAnniversaryLetterYear = 0;
                if (p.TotalFishCaught < 0)
                    p.TotalFishCaught = 0;
                p.FishingRodTier = Math.Clamp(p.FishingRodTier <= 0 ? 1 : p.FishingRodTier, 1, 3);
                p.FishBasketIds ??= new List<string>();
                p.NonBuildableRanchStrategy = p.NonBuildableRanchStrategy?.Trim().ToLowerInvariant() is "artisan_workshop" or "liquidated"
                    ? p.NonBuildableRanchStrategy.Trim().ToLowerInvariant()
                    : string.Empty;
                p.BranchCustomName = p.BranchCustomName?.Trim() ?? string.Empty;
                if (p.BranchFoundedYear < 0)
                    p.BranchFoundedYear = 0;
                p.BranchSignLocationName = p.BranchSignLocationName?.Trim() ?? string.Empty;
                if (p.BranchSignTileX < 0 || p.BranchSignTileY < 0)
                {
                    p.BranchSignTileX = -1;
                    p.BranchSignTileY = -1;
                }
                p.Territory ??= new ChildTerritoryData();
                p.Territory.NormalizeAndSanitize();
                // v9.3.5 Rebuild BackpackItems with case-insensitive comparer and sanitize duplicate/legacy keys (e.g. "(O)395" vs "395")
                p.BackpackItems = new Dictionary<string, int>(
                    p.BackpackItems ?? new Dictionary<string, int>(),
                    StringComparer.OrdinalIgnoreCase);
                p.SanitizeBackpack();

                _profilesById[p.ChildNpcId] = p;
                RegisterDynamicCaveProfile(p);
            }
            RebuildFastLookupCaches();
            if (migratingPreV841)
            {
                _state.SchemaVersion = 2;
            }
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            _state = new GrownChildrenSaveState();
            RebuildFastLookupCaches();
            _monitor?.Log($"[GrownChildren] Error reading SaveData (quarantine enabled to prevent overwriting existing save with empty state): {ex.Message}", LogLevel.Warn);
        }
    }

    /// <summary>
    /// v9.0 Orphaned territory safety (Host). Runs at day start, after every mod finished creating its locations:
    /// - A territory whose map no longer exists (uninstalled map mod) keeps its name in <c>OrphanedLocationName</c>
    ///   and loses its bounds, so its coordinates are never reinterpreted on the host's Farm.
    /// - When that map exists again (mod reinstalled), the orphan marker is cleared so the parent can reassign it cleanly.
    /// Returns true when any profile changed.
    /// </summary>
    internal bool ReconcileOrphanedTerritories()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || _profilesById.Count == 0)
            return false;

        bool anyChanged = false;
        foreach (var p in _profilesById.Values)
        {
            if (p == null)
                continue;
            p.Territory ??= new ChildTerritoryData();
            var terr = p.Territory;
            bool changed = false;
            bool justOrphaned = false;

            // QA Fix B (Q16): any non-Farm territory whose map is gone is recovered, with or without bounds
            if (!string.IsNullOrWhiteSpace(terr.LocationName)
                && !string.Equals(terr.LocationName.Trim(), "Farm", StringComparison.OrdinalIgnoreCase)
                && Game1.getLocationFromName(terr.LocationName.Trim()) == null)
            {
                terr.OrphanedLocationName = terr.LocationName.Trim();
                terr.SetBoundsRect(Rectangle.Empty);
                terr.LocationName = "Farm";
                terr.ColoredZones?.Clear();
                terr.ClearEntireReachableMap = false;
                // Coordinates picked on the removed map are meaningless on the Farm
                p.HasCustomMiniFarmZone = false;
                p.MiniFarmZoneX = -1;
                p.MiniFarmZoneY = -1;
                p.MiniFarmZoneWidth = 0;
                p.MiniFarmZoneHeight = 0;
                // The Farm is buildable: a workshop strategy chosen for the old non-buildable map no longer applies
                if (string.Equals(p.NonBuildableRanchStrategy, "artisan_workshop", StringComparison.OrdinalIgnoreCase))
                    p.NonBuildableRanchStrategy = string.Empty;
                changed = true;
                justOrphaned = true;
                _monitor?.Log($"[GrownChildren][Territory] '{p.DisplayName}': territory map '{terr.OrphanedLocationName}' no longer exists (mod removed?). Recovered to the Farm (bounds, mini-farm zone, workshop strategy and whole-map clearing mode cleared); choose a new territory in the Family Hub.", LogLevel.Warn);
                if (Game1.player != null && Context.IsMainPlayer)
                {
                    Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.territory.orphaned_recovered_hud", new
                    {
                        childName = p.DisplayName,
                        location = terr.OrphanedLocationName
                    }), HUDMessage.error_type));
                }
            }

            // QA Fix B (Q16): branch sign coordinates on a removed map are dropped (re-placed by the sign service)
            if (!string.IsNullOrWhiteSpace(p.BranchSignLocationName)
                && Game1.getLocationFromName(p.BranchSignLocationName) == null)
            {
                _monitor?.Log($"[GrownChildren][Territory] '{p.DisplayName}': branch sign map '{p.BranchSignLocationName}' no longer exists; sign coordinates cleared.", LogLevel.Info);
                p.BranchSignLocationName = string.Empty;
                p.BranchSignTileX = -1;
                p.BranchSignTileY = -1;
                changed = true;
            }

            // QA Fix B (Q16): home exterior (existing-house door) on a removed map
            if (!string.IsNullOrWhiteSpace(terr.HomeExteriorLocationName)
                && Game1.getLocationFromName(terr.HomeExteriorLocationName) == null)
            {
                _monitor?.Log($"[GrownChildren][Territory] '{p.DisplayName}': home exterior map '{terr.HomeExteriorLocationName}' no longer exists; door data cleared.", LogLevel.Info);
                terr.HomeExteriorLocationName = string.Empty;
                terr.HomeDoorX = -1;
                terr.HomeDoorY = -1;
                changed = true;
            }

            // QA Fix B (Q16): a home that no longer exists falls back to the child's cottage, else the FarmHouse; the
            // independence reconciliation re-links a parked / surviving cottage later in the same day start.
            if (!string.IsNullOrWhiteSpace(p.HomeLocationName)
                && Game1.getLocationFromName(p.HomeLocationName) == null)
            {
                var ownerForHome = Game1.GetPlayer(p.OwnerFarmerId, onlyOnline: false);
                string ownerHome = ownerForHome != null ? Utility.getHomeOfFarmer(ownerForHome)?.NameOrUniqueName ?? "FarmHouse" : "FarmHouse";
                string fallbackHome = !string.IsNullOrWhiteSpace(p.AssignedCottageIndoorsName)
                    && Game1.getLocationFromName(p.AssignedCottageIndoorsName) != null
                        ? p.AssignedCottageIndoorsName
                        : ownerHome;
                _monitor?.Log($"[GrownChildren][Territory] '{p.DisplayName}': home '{p.HomeLocationName}' no longer exists; using '{fallbackHome}'.", LogLevel.Warn);
                p.HomeLocationName = fallbackHome;
                changed = true;
            }

            if (!justOrphaned
                && !string.IsNullOrWhiteSpace(terr.OrphanedLocationName)
                && Game1.getLocationFromName(terr.OrphanedLocationName) != null)
            {
                _monitor?.Log($"[GrownChildren][Territory] '{p.DisplayName}': map '{terr.OrphanedLocationName}' is available again; it can be reassigned from the Family Hub.", LogLevel.Info);
                terr.OrphanedLocationName = string.Empty;
                changed = true;
            }

            // v9.2.1 Purge residual ranch/buildings colored zones if a mod map changed to Buildable == false
            if (!justOrphaned && terr.ColoredZones != null && terr.ColoredZones.Count > 0)
            {
                var liveTerrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
                if (liveTerrLoc != null && !liveTerrLoc.IsBuildableLocation())
                {
                    int removedCount = terr.ColoredZones.RemoveAll(z =>
                        z != null && (string.Equals(z.Kind, TerritoryColoredZone.KindRanch, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(z.Kind, TerritoryColoredZone.KindBuildings, StringComparison.OrdinalIgnoreCase)));
                    if (removedCount > 0)
                    {
                        if (terr.ColoredZones.Count > 0)
                            terr.SetBoundsRect(GrownChildTerritoryHelper.ComputeBoundingRect(terr.ColoredZones));
                        else
                            terr.SetBoundsRect(Rectangle.Empty);
                        terr.NormalizeAndSanitize();
                        _monitor?.Log($"[GrownChildren][Territory] '{p.DisplayName}': purged {removedCount} non-buildable colored zone(s) on '{liveTerrLoc.NameOrUniqueName}'.", LogLevel.Info);
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                terr.NormalizeAndSanitize();
                anyChanged = true;
            }
        }

        if (anyChanged)
            PersistStateToSave();
        return anyChanged;
    }

    private void PersistStateToSave(bool explicitMutation = true)
    {
        if (!Context.IsMainPlayer || _helper == null)
            return;

        if (_loadFailed)
        {
            if (!explicitMutation || (_profilesById.Count == 0 && (_state.Profiles == null || _state.Profiles.Count == 0)))
            {
                if (!_loadFailedSaveWarned)
                {
                    _loadFailedSaveWarned = true;
                    _monitor?.Log("[GrownChildren] Skipping SaveData write because initial load failed (quarantine active to protect player save).", LogLevel.Warn);
                }
                return;
            }
            // Explicit legitimate mutation with real profiles lifts quarantine
            _loadFailed = false;
            _loadFailedSaveWarned = false;
        }

        try
        {
            _helper.Data.WriteSaveData(SaveDataKey, _state);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[GrownChildren] Error writing SaveData: {ex.Message}", LogLevel.Warn);
        }
    }
}
