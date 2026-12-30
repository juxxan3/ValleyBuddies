using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildRegistryService
{
    public void SaveAndSyncProfileMutation(GrownChildProfile profile, bool refreshAssetsAndNpc = false, bool warpToHome = false)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return;

        _state.Profiles.RemoveAll(p => string.Equals(p.ChildNpcId, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase));
        _state.Profiles.Add(profile);
        _profilesById[profile.ChildNpcId] = profile;
        RebuildFastLookupCaches();

        if (Context.IsMainPlayer)
        {
            // The full state is persisted + broadcast right now: any coalesced dirty mark is satisfied as well
            _dirtyProfileIds.Clear();
            _lastCoalescedFlushTick = ModEntry.CurrentTick;
            PersistStateToSave();
            if (refreshAssetsAndNpc)
            {
                InvalidateAssetsForProfile(profile);
                EnsureCharacterDataLoadedImmediately(profile);
                RegisterDynamicCaveProfile(profile);
                SpawnOrRefreshGrownNpc(profile, warpToHome: warpToHome);
            }
            BroadcastAllProfilesToFarmhands();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.0 Coalesced save for high-frequency, non-interactive bursts only (per-item forage pickups, routine
    // ledger lines, offscreen 10-minute batches). Interactive / structural mutations keep using the immediate
    // SaveAndSyncProfileMutation. Flushed at most once per second, and forced before saving, at day end,
    // on return to title and when a farmhand connects (0 data loss).
    // ─────────────────────────────────────────────────────────────────────────

    private const ulong CoalescedFlushIntervalTicks = 60UL;
    private readonly HashSet<string> _dirtyProfileIds = new(StringComparer.OrdinalIgnoreCase);
    private ulong _lastCoalescedFlushTick;

    public bool HasDirtyProfilesPendingSave => _dirtyProfileIds.Count > 0;

    /// <summary>
    /// Marks an already-registered, in-place mutated profile for the next coalesced persist + Co-op broadcast.
    /// Falls back to the immediate path when the instance is not the registered one (never loses a mutation).
    /// </summary>
    public void MarkProfileDirtyForCoalescedSave(GrownChildProfile profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return;

        if (!Context.IsMainPlayer
            || !_profilesById.TryGetValue(profile.ChildNpcId, out var registered)
            || !ReferenceEquals(registered, profile)
            || !IsInstanceInSaveState(profile))
        {
            SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return;
        }

        _dirtyProfileIds.Add(profile.ChildNpcId);
    }

    /// <summary>
    /// Persists + broadcasts once if any profile is dirty. <paramref name="force"/> = false honors the 60-tick
    /// throttle (UpdateTicked); true flushes immediately (OnSaving, OnDayEnding, ReturnedToTitle, PeerConnected,
    /// end of an offscreen batch).
    /// </summary>
    public void FlushDirtyProfilesIfNeeded(bool force)
    {
        if (_dirtyProfileIds.Count == 0)
            return;

        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            // No loaded host save to write to (title screen / farmhand): nothing can be persisted
            _monitor?.Log($"[GrownChildren][Registry] Dropped {_dirtyProfileIds.Count} coalesced dirty profile mark(s): no host world loaded.", LogLevel.Trace);
            _dirtyProfileIds.Clear();
            return;
        }

        ulong now = ModEntry.CurrentTick;
        if (!force && now >= _lastCoalescedFlushTick && now - _lastCoalescedFlushTick < CoalescedFlushIntervalTicks)
            return;

        _lastCoalescedFlushTick = now;
        _dirtyProfileIds.Clear();
        RebuildFastLookupCaches();
        PersistStateToSave();
        BroadcastAllProfilesToFarmhands();
    }

    private bool IsInstanceInSaveState(GrownChildProfile profile)
    {
        var list = _state.Profiles;
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], profile))
                return true;
        }
        return false;
    }

    public bool PromoteVanillaChild(Farmer owner, Child vanillaChild, int slotIndex, GrownChildProfile profile, out string message)
    {
        message = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            message = "Host-only operation requires a loaded world.";
            return false;
        }
        if (!IsSystemActive)
        {
            message = HasHardChildModConflict
                ? $"Disabled due to hard conflict with {HardConflictModName}."
                : "EnableGrownChildren is disabled in config.";
            return false;
        }
        if (owner == null || vanillaChild == null || profile == null)
        {
            message = "Invalid owner, child, or profile.";
            return false;
        }

        var house = vanillaChild.currentLocation as FarmHouse ?? Utility.getHomeOfFarmer(owner);
        string homeName = house?.NameOrUniqueName ?? "FarmHouse";

        // Multi-child safety: never overwrite a different child's promoted profile on the same slot!
        int resolvedSlot = Math.Max(0, slotIndex);
        string childNpcId = string.IsNullOrWhiteSpace(profile.ChildNpcId)
            ? BuildDeterministicChildNpcId(owner.UniqueMultiplayerID, resolvedSlot)
            : profile.ChildNpcId;

        if (_profilesById.TryGetValue(childNpcId, out var existingAtSlot)
            && existingAtSlot != null
            && !string.Equals(existingAtSlot.SourceChildName, vanillaChild.Name, StringComparison.OrdinalIgnoreCase))
        {
            while (_profilesById.ContainsKey(BuildDeterministicChildNpcId(owner.UniqueMultiplayerID, resolvedSlot)))
                resolvedSlot++;
            childNpcId = BuildDeterministicChildNpcId(owner.UniqueMultiplayerID, resolvedSlot);
        }

        profile.ChildNpcId = childNpcId;
        profile.OwnerFarmerId = owner.UniqueMultiplayerID;
        profile.SlotIndex = resolvedSlot;
        profile.SourceChildName = vanillaChild.Name;
        // the pages of when they were little go on with those of their life
        if (string.IsNullOrEmpty(profile.Album))
        {
            var album = Childhood.ChildAlbum.Of(vanillaChild);
            album.Add(Childhood.ChildAlbum.Grown, Game1.Date.TotalDays);
            profile.Album = album.Line();
        }
        profile.Appearance ??= new GrownChildAppearance();
        NormalizeAppearanceGender(profile.Appearance);
        profile.CareerPath = GrownChildCareerRegistry.NormalizeCareerId(profile.CareerPath);
        GrownChildCareerRegistry.Resolve(profile).OnCareerAssigned(profile);
        profile.Territory ??= new ChildTerritoryData();
        profile.Territory.NormalizeAndSanitize();
        if (string.IsNullOrWhiteSpace(profile.DisplayName))
            profile.DisplayName = string.IsNullOrWhiteSpace(vanillaChild.displayName) ? vanillaChild.Name : vanillaChild.displayName;
        profile.HomeLocationName = homeName;

        Point safeTile = ResolveSafeHomeTile(house, vanillaChild.TilePoint, resolvedSlot);
        profile.OriginalChildTileX = safeTile.X;
        profile.OriginalChildTileY = safeTile.Y;

        if (string.IsNullOrWhiteSpace(profile.BirthdaySeason) || profile.BirthdayDay < 1 || profile.BirthdayDay > 28)
        {
            ComputeDeterministicBirthday(vanillaChild.daysOld.Value, out string season, out int day);
            profile.BirthdaySeason = season;
            profile.BirthdayDay = day;
        }

        if (profile.GrownOnTotalDay <= 0)
            profile.GrownOnTotalDay = Game1.Date.TotalDays;

        // Upsert profile
        _state.Profiles.RemoveAll(p => string.Equals(p.ChildNpcId, childNpcId, StringComparison.OrdinalIgnoreCase));
        _state.Profiles.Add(profile);
        _profilesById[childNpcId] = profile;
        RebuildFastLookupCaches();

        // Copy accumulated friendship points from vanilla Child -> grown NPC without touching vanilla Child entry
        try
        {
            if (owner.friendshipData.TryGetValue(vanillaChild.Name, out var childFs) && childFs != null)
            {
                if (!owner.friendshipData.ContainsKey(childNpcId))
                {
                    owner.friendshipData.Add(childNpcId, new Friendship(childFs.Points));
                }
            }
            else if (!owner.friendshipData.ContainsKey(childNpcId))
            {
                owner.friendshipData.Add(childNpcId, new Friendship(1000));
            }
        }
        catch (Exception ex) { LogLifecycleWarn("CopyFriendship", childNpcId, ex); }

        PersistStateToSave();
        InvalidateAssetsForProfile(profile);
        EnsureCharacterDataLoadedImmediately(profile);
        HibernateVanillaChild(profile);
        SpawnOrRefreshGrownNpc(profile);
        BroadcastAllProfilesToFarmhands();
        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        message = $"Promoted vanilla Child '{vanillaChild.Name}' (slot {resolvedSlot}) -> NPC '{childNpcId}' (DisplayName='{profile.DisplayName}', Home='{profile.HomeLocationName}', Birthday={profile.BirthdaySeason} {profile.BirthdayDay}).";
        _monitor?.Log($"[GrownChildren] {message}", LogLevel.Info);
        return true;
    }

    /// <summary>
    /// Updates an already promoted grown child's appearance, portrait, ParentTitle, personality, or combat profile live.
    /// </summary>
    public bool UpdatePromotedChild(GrownChildProfile updatedProfile, out string message)
    {
        message = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            message = "Host-only operation requires a loaded world.";
            return false;
        }
        if (updatedProfile == null || string.IsNullOrWhiteSpace(updatedProfile.ChildNpcId))
        {
            message = "Invalid grown child profile.";
            return false;
        }
        if (!_profilesById.TryGetValue(updatedProfile.ChildNpcId, out var existing))
        {
            message = $"No promoted child found with ID '{updatedProfile.ChildNpcId}'.";
            return false;
        }

        // Preserve immutable ownership, origin, and Phase 2 independence/mini-farm metadata
        updatedProfile.OwnerFarmerId = existing.OwnerFarmerId;
        updatedProfile.SlotIndex = existing.SlotIndex;
        updatedProfile.SourceChildName = existing.SourceChildName;
        updatedProfile.HomeLocationName = existing.HomeLocationName;
        updatedProfile.OriginalChildTileX = existing.OriginalChildTileX;
        updatedProfile.OriginalChildTileY = existing.OriginalChildTileY;
        updatedProfile.GrownOnTotalDay = existing.GrownOnTotalDay;
        updatedProfile.IndependentOnTotalDay = existing.IndependentOnTotalDay;
        updatedProfile.IsIndependent = existing.IsIndependent;
        updatedProfile.IndependenceRequested = existing.IndependenceRequested;
        updatedProfile.IndependenceApproved = existing.IndependenceApproved;
        updatedProfile.IndependenceDeclinedStayHome = existing.IndependenceDeclinedStayHome;
        updatedProfile.IndependenceDeferredUntilTotalDay = existing.IndependenceDeferredUntilTotalDay;
        updatedProfile.AssignedCottageIndoorsName = existing.AssignedCottageIndoorsName;
        updatedProfile.AssignedCottageTileX = existing.AssignedCottageTileX;
        updatedProfile.AssignedCottageTileY = existing.AssignedCottageTileY;
        updatedProfile.ThankYouScenePlayed = existing.ThankYouScenePlayed;
        updatedProfile.HasBoughtSeedsThisSeason = existing.HasBoughtSeedsThisSeason;
        updatedProfile.LastSeedPurchaseSeason = existing.LastSeedPurchaseSeason;
        updatedProfile.LastHarvestGiftTotalDay = existing.LastHarvestGiftTotalDay;
        updatedProfile.LastFarmHelpTotalDay = existing.LastFarmHelpTotalDay;
        updatedProfile.CropOwnerMarkersMigrated = existing.CropOwnerMarkersMigrated;
        updatedProfile.SavingsGold = existing.SavingsGold;
        updatedProfile.TotalGoldEarned = existing.TotalGoldEarned;
        updatedProfile.TotalCropsHarvested = existing.TotalCropsHarvested;
        updatedProfile.GrowthStage = existing.GrowthStage;
        updatedProfile.PurchasedItemIds = existing.PurchasedItemIds != null ? new List<string>(existing.PurchasedItemIds) : new List<string>();
        updatedProfile.LastAutonomousPurchaseTotalDay = existing.LastAutonomousPurchaseTotalDay;
        updatedProfile.BigCottageUpgradeRequested = existing.BigCottageUpgradeRequested;
        updatedProfile.BigCottageUpgraded = existing.BigCottageUpgraded;
        updatedProfile.BigCottageCelebrationPlayed = existing.BigCottageCelebrationPlayed;
        updatedProfile.BigCottageDeferredUntilTotalDay = existing.BigCottageDeferredUntilTotalDay;
        updatedProfile.CareerPath = GrownChildCareerRegistry.NormalizeCareerId(updatedProfile.CareerPath);
        updatedProfile.AssignedCoopIndoorsName = existing.AssignedCoopIndoorsName;
        updatedProfile.AssignedCoopTileX = existing.AssignedCoopTileX;
        updatedProfile.AssignedCoopTileY = existing.AssignedCoopTileY;
        updatedProfile.CoopRequested = existing.CoopRequested;
        updatedProfile.CoopTier = existing.CoopTier;
        updatedProfile.AssignedBarnIndoorsName = existing.AssignedBarnIndoorsName;
        updatedProfile.AssignedBarnTileX = existing.AssignedBarnTileX;
        updatedProfile.AssignedBarnTileY = existing.AssignedBarnTileY;
        updatedProfile.BarnRequested = existing.BarnRequested;
        updatedProfile.BarnTier = existing.BarnTier;
        updatedProfile.PendingRanchTileX = existing.PendingRanchTileX;
        updatedProfile.PendingRanchTileY = existing.PendingRanchTileY;
        updatedProfile.RanchDeferredUntilTotalDay = existing.RanchDeferredUntilTotalDay;
        updatedProfile.TotalAnimalProductsSold = existing.TotalAnimalProductsSold;
        updatedProfile.LastMarnieVisitTotalDay = existing.LastMarnieVisitTotalDay;
        updatedProfile.PartnerNpcId = existing.PartnerNpcId;
        updatedProfile.CourtshipStage = existing.CourtshipStage;
        updatedProfile.CourtshipVisitsCompleted = existing.CourtshipVisitsCompleted;
        updatedProfile.LastCourtshipVisitTotalDay = existing.LastCourtshipVisitTotalDay;
        updatedProfile.WeddingScheduledTotalDay = existing.WeddingScheduledTotalDay;
        updatedProfile.PartnerMarriedOnTotalDay = existing.PartnerMarriedOnTotalDay;
        updatedProfile.MarriageDeferredUntilTotalDay = existing.MarriageDeferredUntilTotalDay;
        updatedProfile.WeddingCutscenePlayed = existing.WeddingCutscenePlayed;
        updatedProfile.MarriageDeclined = existing.MarriageDeclined;
        updatedProfile.DecorThemeId = existing.DecorThemeId ?? string.Empty;
        updatedProfile.InstalledDecorStepIds = existing.InstalledDecorStepIds != null ? new List<string>(existing.InstalledDecorStepIds) : new List<string>();
        updatedProfile.AppliedWallpaperAndFloor = existing.AppliedWallpaperAndFloor;
        updatedProfile.DecorLayoutPlanId = existing.DecorLayoutPlanId ?? string.Empty;
        updatedProfile.DecorLayoutGeneration = existing.DecorLayoutGeneration;
        updatedProfile.FamilyPortraitAlbum = existing.FamilyPortraitAlbum != null ? new List<string>(existing.FamilyPortraitAlbum) : new List<string>();
        updatedProfile.TotalGoldSpent = existing.TotalGoldSpent;
        updatedProfile.RecentLedger = existing.RecentLedger != null ? existing.RecentLedger.ConvertAll(e => e.Clone()) : new List<ChildLedgerEntry>();
        updatedProfile.SeedInventory = existing.SeedInventory != null
            ? new Dictionary<string, int>(existing.SeedInventory, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        updatedProfile.ForageBasketIds = existing.ForageBasketIds != null
            ? new List<string>(existing.ForageBasketIds)
            : new List<string>();
        // v8.4.0 fix: the Creator draft is a Clone taken when the menu opened; keep the LIVE harvest basket and
        // Backpack so editing appearance mid-day never loses (or re-sells) crops and gathered items.
        updatedProfile.HarvestBasketIds = existing.HarvestBasketIds != null
            ? new List<string>(existing.HarvestBasketIds)
            : new List<string>();
        updatedProfile.BackpackItems = existing.BackpackItems != null
            ? new Dictionary<string, int>(existing.BackpackItems, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        updatedProfile.LoanOwedToParentGold = existing.LoanOwedToParentGold;
        updatedProfile.LoanDeferredUntilTotalDay = existing.LoanDeferredUntilTotalDay;
        updatedProfile.LowFundsSinceTotalDay = existing.LowFundsSinceTotalDay;
        updatedProfile.PendingRobinErrandKind = existing.PendingRobinErrandKind ?? string.Empty;
        updatedProfile.HasCustomMiniFarmZone = existing.HasCustomMiniFarmZone;
        updatedProfile.MiniFarmZoneX = existing.MiniFarmZoneX;
        updatedProfile.MiniFarmZoneY = existing.MiniFarmZoneY;
        updatedProfile.MiniFarmZoneWidth = existing.MiniFarmZoneWidth;
        updatedProfile.MiniFarmZoneHeight = existing.MiniFarmZoneHeight;
        updatedProfile.FarmZonePrompted = existing.FarmZonePrompted;
        updatedProfile.SentProgressLetterIds = existing.SentProgressLetterIds != null
            ? new List<string>(existing.SentProgressLetterIds)
            : new List<string>();
        updatedProfile.LastProgressLetterTotalDay = existing.LastProgressLetterTotalDay;
        updatedProfile.PendingParentHelpLetterKind = existing.PendingParentHelpLetterKind ?? string.Empty;
        updatedProfile.PendingRanchPlacementReviewKind = existing.PendingRanchPlacementReviewKind ?? string.Empty;
        updatedProfile.PendingMarnieAnimalPurchaseKind = existing.PendingMarnieAnimalPurchaseKind ?? string.Empty;
        updatedProfile.LastBirthdayCelebratedYear = existing.LastBirthdayCelebratedYear;
        updatedProfile.LastDinnerInviteTotalDay = existing.LastDinnerInviteTotalDay;
        updatedProfile.DinnerScheduledTotalDay = existing.DinnerScheduledTotalDay;
        updatedProfile.LastAnniversaryLetterYear = existing.LastAnniversaryLetterYear;
        updatedProfile.TotalFishCaught = existing.TotalFishCaught;
        updatedProfile.FishingRodTier = Math.Clamp(existing.FishingRodTier <= 0 ? 1 : existing.FishingRodTier, 1, 3);
        updatedProfile.FishBasketIds = existing.FishBasketIds != null
            ? new List<string>(existing.FishBasketIds)
            : new List<string>();
        updatedProfile.SentEmpire50kMilestoneLetter = existing.SentEmpire50kMilestoneLetter;
        updatedProfile.NonBuildableRanchStrategy = existing.NonBuildableRanchStrategy ?? string.Empty;
        updatedProfile.BranchCustomName = existing.BranchCustomName ?? string.Empty;
        updatedProfile.Album = existing.Album ?? string.Empty;
        updatedProfile.BranchFoundedYear = existing.BranchFoundedYear;
        updatedProfile.BranchSignLocationName = existing.BranchSignLocationName ?? string.Empty;
        updatedProfile.BranchSignTileX = existing.BranchSignTileX;
        updatedProfile.BranchSignTileY = existing.BranchSignTileY;
        updatedProfile.BranchSignRemovedByPlayer = existing.BranchSignRemovedByPlayer;
        // Territory (incl. v9.0 LastRelocationTotalDay) is preserved whole from the live profile
        updatedProfile.Territory = existing.Territory?.Clone() ?? new ChildTerritoryData();
        updatedProfile.Territory.NormalizeAndSanitize();
        updatedProfile.Appearance ??= new GrownChildAppearance();
        NormalizeAppearanceGender(updatedProfile.Appearance);
        updatedProfile.DisplayName = !string.IsNullOrWhiteSpace(updatedProfile.DisplayName)
            ? updatedProfile.DisplayName.Trim()
            : existing.DisplayName;
        updatedProfile.ParentTitle = updatedProfile.ParentTitle?.Trim() ?? string.Empty;
        updatedProfile.SpouseParentTitle = updatedProfile.SpouseParentTitle?.Trim() ?? string.Empty;
        updatedProfile.BirthdaySeason = updatedProfile.BirthdaySeason?.Trim().ToLowerInvariant() is "spring" or "summer" or "fall" or "winter"
            ? updatedProfile.BirthdaySeason.Trim().ToLowerInvariant()
            : (string.IsNullOrWhiteSpace(existing.BirthdaySeason) ? "spring" : existing.BirthdaySeason);
        updatedProfile.BirthdayDay = updatedProfile.BirthdayDay is >= 1 and <= 28
            ? updatedProfile.BirthdayDay
            : Math.Clamp(existing.BirthdayDay, 1, 28);
        updatedProfile.PersonalityArchetype = !string.IsNullOrWhiteSpace(updatedProfile.PersonalityArchetype)
            ? updatedProfile.PersonalityArchetype.Trim()
            : existing.PersonalityArchetype;
        updatedProfile.CaveArchetype = !string.IsNullOrWhiteSpace(updatedProfile.CaveArchetype)
            ? updatedProfile.CaveArchetype.Trim()
            : existing.CaveArchetype;

        bool careerChanged = !string.Equals(existing.CareerPath, updatedProfile.CareerPath, StringComparison.OrdinalIgnoreCase);
        // v9.1.1 (Q08): same guards as the Hub button (no switch while Robin works on the child's buildings)
        if (careerChanged
            && ((existing.IsIndependent && !GrownChildCareerRegistry.Resolve(existing).CanSwitchAwayFromCareer(existing))
                || !string.IsNullOrWhiteSpace(existing.PendingRobinErrandKind)))
        {
            updatedProfile.CareerPath = existing.CareerPath;
            careerChanged = false;
        }
        if (careerChanged)
            GrownChildCareerRegistry.Resolve(updatedProfile).OnCareerAssigned(updatedProfile);

        _state.Profiles.RemoveAll(p => string.Equals(p.ChildNpcId, updatedProfile.ChildNpcId, StringComparison.OrdinalIgnoreCase));
        _state.Profiles.Add(updatedProfile);
        _profilesById[updatedProfile.ChildNpcId] = updatedProfile;
        RebuildFastLookupCaches();

        if (careerChanged)
        {
            GrownChildCareerRegistry.ClearAllActiveWorkForChild(updatedProfile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(updatedProfile.ChildNpcId);
        }

        PersistStateToSave();
        InvalidateAssetsForProfile(updatedProfile);
        EnsureCharacterDataLoadedImmediately(updatedProfile);
        RegisterDynamicCaveProfile(updatedProfile);
        SpawnOrRefreshGrownNpc(updatedProfile);
        if (careerChanged)
            GrownChildCareerRegistry.ApplyHostPostCareerChangeEffects(updatedProfile);
        BroadcastAllProfilesToFarmhands();

        message = $"Updated grown child '{updatedProfile.ChildNpcId}' (DisplayName='{updatedProfile.DisplayName}', ParentTitle='{updatedProfile.ParentTitle}', Portrait='{updatedProfile.Appearance.PortraitId}').";
        _monitor?.Log($"[GrownChildren] {message}", LogLevel.Info);
        return true;
    }

    /// <summary>
    /// Host handler for Farmhand Co-op promotion or live appearance edit requests.
    /// Strictly validates ownership against fromPlayerId before mutating state.
    /// </summary>
    public void HandleUpsertRequestFromFarmhand(long fromPlayerId, GrownChildProfile? draftProfile, bool isNewPromotion, int slotIndex, string? sourceChildName)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || draftProfile == null)
            return;

        var owner = Game1.GetPlayer(fromPlayerId, onlyOnline: false);
        if (owner == null)
            return;

        if (isNewPromotion)
        {
            var house = Utility.getHomeOfFarmer(owner);
            Child? targetChild = house?.characters.OfType<Child>()
                .FirstOrDefault(c => c != null && string.Equals(c.Name, sourceChildName, StringComparison.OrdinalIgnoreCase));

            if (targetChild == null)
            {
                _monitor?.Log($"[GrownChildren] Rejected Co-op promotion from farmer {fromPlayerId}: child '{sourceChildName}' not found in their Cabin.", LogLevel.Warn);
                return;
            }

            if (_profilesById.Values.Any(p => p.OwnerFarmerId == fromPlayerId && string.Equals(p.SourceChildName, targetChild.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _monitor?.Log($"[GrownChildren] Ignored duplicate Co-op promotion from farmer {fromPlayerId}: child '{targetChild.Name}' is already promoted.", LogLevel.Trace);
                return;
            }

            // Compute authoritative lowest free slot on Host (ignore client-supplied slotIndex to prevent overwrites)
            var usedSlots = _profilesById.Values
                .Where(p => p.OwnerFarmerId == fromPlayerId)
                .Select(p => p.SlotIndex)
                .ToHashSet();
            int hostSlot = 0;
            while (usedSlots.Contains(hostSlot))
                hostSlot++;

            draftProfile.OwnerFarmerId = fromPlayerId;
            draftProfile.ChildNpcId = string.Empty; // Force deterministic ID from hostSlot
            if (PromoteVanillaChild(owner, targetChild, hostSlot, draftProfile, out _))
            {
                var grownNpc = Game1.getCharacterFromName(draftProfile.ChildNpcId, mustBeVillager: false);
                if (grownNpc != null)
                {
                    string parentTitle = ResolveEffectiveParentTitle(draftProfile, owner);
                    string greet = I18n.Get("grown_child.growth.first_greeting", new { parentTitle, childName = draftProfile.DisplayName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(grownNpc, greet, 4200);
                }
            }
        }
        else
        {
            if (!_profilesById.TryGetValue(draftProfile.ChildNpcId, out var existing) || existing.OwnerFarmerId != fromPlayerId)
            {
                _monitor?.Log($"[GrownChildren] Rejected Co-op edit from farmer {fromPlayerId} for '{draftProfile.ChildNpcId}' (ownership mismatch).", LogLevel.Warn);
                return;
            }
            UpdatePromotedChild(draftProfile, out _);
        }
    }

    private static void LogLifecycleWarn(string operation, string? childNpcId, Exception ex)
    {
        ModEntry.ModMonitor?.Log($"[GrownChildren][Registry] {operation} failed for '{childNpcId}': {ex.Message}", LogLevel.Warn);
    }

    public bool RevertPromotedChild(string childNpcId, out string message)
    {
        message = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            message = "Host-only operation requires a loaded world.";
            return false;
        }
        if (!_profilesById.TryGetValue(childNpcId, out var profile))
        {
            message = $"No promoted child profile found with ID '{childNpcId}'.";
            return false;
        }

        try
        {
            if (NpcActionExecutor.Instance.IsManagedCompanion(profile.ChildNpcId)
                || NpcActionExecutor.Instance.HasActiveJob(profile.ChildNpcId))
            {
                var ownerForRescue = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                CompanionBackpackService.Instance.RescueBackpackForNpc(profile.ChildNpcId, ownerForRescue);
                NpcActionExecutor.Instance.DismissCompanion(profile.ChildNpcId);
                NpcActionExecutor.Instance.AbortCurrentJob(profile.ChildNpcId);
            }
        }
        catch (Exception ex) { LogLifecycleWarn("RescueCompanionOnRevert", profile.ChildNpcId, ex); }

        string prevPartnerId = profile.PartnerNpcId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(prevPartnerId))
        {
            var pNpc = Game1.getCharacterFromName(prevPartnerId, mustBeVillager: false);
            if (pNpc != null)
            {
                GrownChildMarriageService.ReleasePartnerBackToValleySchedule(pNpc);
            }
        }

        RemoveDynamicNpcFromAllLocations(profile.ChildNpcId);
        _childNpcCache.Remove(profile.ChildNpcId);
        string restoredHouseName = RestoreVanillaChild(profile);

        GrownChildCareerRegistry.ClearAllActiveWorkForChild(childNpcId);
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(childNpcId);
        _profilesById.Remove(childNpcId);
        RebuildFastLookupCaches();
        _thankYouClosedTickByChild.Remove(childNpcId);
        _state.Profiles.RemoveAll(p => string.Equals(p.ChildNpcId, childNpcId, StringComparison.OrdinalIgnoreCase));
        CavePersonalityRegistry.UnregisterDynamicProfile(childNpcId);
        try { Game1.characterData?.Remove(childNpcId); } catch (Exception ex) { LogLifecycleWarn("RemoveCharacterData", childNpcId, ex); }
        PersistStateToSave();
        InvalidateAssetsForProfile(profile);
        if (!string.IsNullOrWhiteSpace(prevPartnerId))
        {
            RefreshPartnerSocialMarriageState(prevPartnerId, isMarriedToChild: false);
        }
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
        BroadcastAllProfilesToFarmhands();
        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        message = $"Reverted '{childNpcId}' and restored vanilla Child '{profile.SourceChildName}' at ({profile.OriginalChildTileX},{profile.OriginalChildTileY}) in {restoredHouseName}.";
        _monitor?.Log($"[GrownChildren] {message}", LogLevel.Info);
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Co-op sync receiver (Farmhands receive lightweight recipes and bake locally)
    // ─────────────────────────────────────────────────────────────────────────

    public void ApplySyncedProfilesFromHost(
        IEnumerable<GrownChildProfile>? syncedProfiles,
        IEnumerable<string>? deferredKeys = null,
        Dictionary<string, int>? deferredUntil = null)
    {
        if (Context.IsMainPlayer)
            return;

        var previousChildIds = new HashSet<string>(_profilesById.Keys, StringComparer.OrdinalIgnoreCase);

        _profilesById.Clear();
        _state.Profiles.Clear();
        CavePersonalityRegistry.ClearDynamicProfiles();

        if (deferredKeys != null)
        {
            _state.DeferredChildKeys = new HashSet<string>(deferredKeys, StringComparer.OrdinalIgnoreCase);
        }
        if (deferredUntil != null)
        {
            _state.DeferredUntilTotalDay = new Dictionary<string, int>(deferredUntil, StringComparer.OrdinalIgnoreCase);
        }

        if (syncedProfiles != null)
        {
            foreach (var p in syncedProfiles)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.ChildNpcId))
                    continue;
                var clone = p.Clone();
                clone.Territory ??= new ChildTerritoryData();
                clone.Territory.NormalizeAndSanitize();
                _state.Profiles.Add(clone);
                _profilesById[clone.ChildNpcId] = clone;
                EnsureCharacterDataLoadedImmediately(clone);
                RegisterDynamicCaveProfile(clone);
            }
        }
        RebuildFastLookupCaches();

        // Clean up assets and CharacterData for any child that was reverted on Host
        var removedIds = new List<string>();
        foreach (string removedId in previousChildIds)
        {
            if (!_profilesById.ContainsKey(removedId))
            {
                try { Game1.characterData?.Remove(removedId); } catch (Exception ex) { LogLifecycleWarn("RemoveCharacterData", removedId, ex); }
                removedIds.Add(removedId);
            }
        }

        if (removedIds.Count > 0)
            InvalidateChildAssetKeys(removedIds, clearBakerCache: true);

        InvalidateAllGrownChildAssets();
        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        // Track currently married partners so any reset/reverted partner gets restored on Co-op Farmhands too!
        var activeMarriedPartners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Refresh sprites/portraits on any already-present instances on the client + sync partner SocialPage state!
        foreach (var profile in _profilesById.Values)
        {
            // GC-02: una operacion independiente por try, con log; un fallo no omite las demas.
            NPC? npc = null;
            try
            {
                npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                if (npc != null)
                {
                    npc.displayName = profile.DisplayName;
                    npc.reloadData();
                    npc.Gender = BuildCharacterData(profile).Gender;
                    npc.Portrait = null;
                }
            }
            catch (Exception ex)
            {
                LogLifecycleWarn("RefreshNpcData", profile.ChildNpcId, ex);
            }

            if (npc != null)
            {
                try
                {
                    if (npc.Sprite != null)
                    {
                        npc.Sprite.loadedTexture = null;
                        npc.Sprite.spriteTexture = null;
                        npc.Sprite.textureName.Value = $"Characters/{profile.ChildNpcId}";
                        npc.Sprite.LoadTexture($"Characters/{profile.ChildNpcId}");
                    }
                }
                catch (Exception ex)
                {
                    LogLifecycleWarn("ReloadSpriteTexture", profile.ChildNpcId, ex);
                }

                try
                {
                    npc.reloadSprite(onlyAppearance: false);
                }
                catch (Exception ex)
                {
                    LogLifecycleWarn("ReloadSprite", profile.ChildNpcId, ex);
                }

                try
                {
                    npc.ChooseAppearance();
                }
                catch (Exception ex)
                {
                    LogLifecycleWarn("ChooseAppearance", profile.ChildNpcId, ex);
                }
            }

            try
            {
                if (profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                {
                    activeMarriedPartners.Add(profile.PartnerNpcId);
                    RefreshPartnerSocialMarriageState(profile.PartnerNpcId, isMarriedToChild: true);
                }
            }
            catch (Exception ex)
            {
                LogLifecycleWarn("RefreshPartnerMarriageState", profile.ChildNpcId, ex);
            }
        }

        foreach (string prevPartner in _originalPartnerDatableById.Keys.ToList())
        {
            if (!activeMarriedPartners.Contains(prevPartner))
            {
                RefreshPartnerSocialMarriageState(prevPartner, isMarriedToChild: false);
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.8.0 Save-Safe Partner SocialPage Married State (Removes "(Single)")
    // ─────────────────────────────────────────────────────────────────────────

    public void RefreshPartnerSocialMarriageState(string? partnerNpcId, bool isMarriedToChild)
    {
        if (string.IsNullOrWhiteSpace(partnerNpcId) || !Context.IsWorldReady)
            return;

        var partnerNpc = Game1.getCharacterFromName(partnerNpcId, mustBeVillager: false);
        if (isMarriedToChild && partnerNpc != null && GrownChildMarriageService.IsInRelationshipWithAnyFarmer(partnerNpc))
            return;

        try
        {
            _helper?.GameContent.InvalidateCache("Data/Characters");
            // The dialogue is cached under a localized name (Characters/Dialogue/X.es-ES...), which the plain key does not match.
            string dialogueKey = $"Characters/Dialogue/{partnerNpcId}";
            _helper?.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.IsEquivalentTo(dialogueKey));
        }
        catch (Exception ex) { LogLifecycleWarn("InvalidatePartnerAssets", partnerNpcId, ex); }

        try
        {
            if (Game1.characterData != null && Game1.characterData.TryGetValue(partnerNpcId, out var cData) && cData != null)
            {
                if (isMarriedToChild)
                {
                    if (!_originalPartnerDatableById.ContainsKey(partnerNpcId))
                        _originalPartnerDatableById[partnerNpcId] = cData.CanBeRomanced;
                    cData.CanBeRomanced = false;
                }
                else
                {
                    bool orig = _originalPartnerDatableById.TryGetValue(partnerNpcId, out bool saved) ? saved : true;
                    cData.CanBeRomanced = orig;
                }
            }
        }
        catch (Exception ex) { LogLifecycleWarn("UpdatePartnerCharacterData", partnerNpcId, ex); }

        if (partnerNpc != null)
        {
            try
            {
                if (isMarriedToChild)
                {
                    if (!_originalPartnerDatableById.ContainsKey(partnerNpcId))
                        _originalPartnerDatableById[partnerNpcId] = partnerNpc.datable.Value;
                    partnerNpc.datable.Value = false;
                }
                else
                {
                    bool orig = _originalPartnerDatableById.TryGetValue(partnerNpcId, out bool saved) ? saved : true;
                    partnerNpc.datable.Value = orig;
                    _originalPartnerDatableById.Remove(partnerNpcId);
                }
                partnerNpc.reloadData();
            }
            catch (Exception ex) { LogLifecycleWarn("UpdatePartnerNpcDatable", partnerNpcId, ex); }
        }
        else if (!isMarriedToChild)
        {
            _originalPartnerDatableById.Remove(partnerNpcId);
        }
    }

    /// <summary>
    /// Called on OnSaving / CancelIfDisabled: restores every partner NPC's original XML-serialized
    /// datable.Value so uninstalling Valley Buddies leaves 0 mutations in the save file.
    /// </summary>
    public void RestoreAllPartnerDatableFlagsBeforeSave()
    {
        if (!Context.IsWorldReady || _originalPartnerDatableById.Count == 0)
            return;

        foreach (var kv in _originalPartnerDatableById.ToList())
        {
            try
            {
                var partnerNpc = Game1.getCharacterFromName(kv.Key, mustBeVillager: false);
                if (partnerNpc != null)
                {
                    partnerNpc.datable.Value = kv.Value;
                }
            }
            catch (Exception ex) { LogLifecycleWarn("RestorePartnerDatable", kv.Key, ex); }
        }
    }

    /// <summary>
    /// Called on OnSaveLoaded, OnSaved, and OnDayStarted to keep married partners' SocialPage cleanly updated.
    /// </summary>
    public void ReapplyAllMarriedPartnerSocialStates()
    {
        if (!Context.IsWorldReady || !IsSystemActive)
            return;

        foreach (var profile in _profilesById.Values)
        {
            if (profile != null && profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            {
                RefreshPartnerSocialMarriageState(profile.PartnerNpcId, isMarriedToChild: true);
            }
        }
    }

    public void BroadcastAllProfilesToFarmhands(long? specificPeerId = null)
    {
        if (!Game1.IsMultiplayer || !Context.IsMainPlayer)
            return;

        ModEntry.MultiplayerSync?.SendChildAppearanceSync(
            GetAllProfiles(),
            GetDeferredKeysSnapshot(),
            GetDeferredUntilSnapshot(),
            specificPeerId);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // AssetRequested provider (0 Harmony patches — pure SDV 1.6 content API)
    // ─────────────────────────────────────────────────────────────────────────

    internal void EnsureCharacterDataLoadedImmediately(GrownChildProfile profile)
    {
        try
        {
            if (Game1.characterData != null)
            {
                Game1.characterData[profile.ChildNpcId] = BuildCharacterData(profile);
            }
        }
        catch (Exception ex) { LogLifecycleWarn("EnsureCharacterData", profile.ChildNpcId, ex); }
    }

    private void ActivateAllProfilesInWorld(bool warpToHome = false)
    {
        // NPC instances may be (re)spawned below: drop cached references first
        ClearChildNpcCache();
        foreach (var profile in _profilesById.Values)
        {
            EnsureCharacterDataLoadedImmediately(profile);
            RegisterDynamicCaveProfile(profile);
            HibernateVanillaChild(profile);
            SpawnOrRefreshGrownNpc(profile, warpToHome: warpToHome);
        }
    }

    private void DeactivateAllProfilesInWorld(bool restoreVanillaChildren)
    {
        // Grown NPCs are removed from the world below: never keep stale references
        ClearChildNpcCache();
        foreach (var profile in _profilesById.Values)
        {
            try
            {
                if (NpcActionExecutor.Instance.IsManagedCompanion(profile.ChildNpcId)
                    || NpcActionExecutor.Instance.HasActiveJob(profile.ChildNpcId))
                {
                    var ownerForRescue = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                    CompanionBackpackService.Instance.RescueBackpackForNpc(profile.ChildNpcId, ownerForRescue);
                    NpcActionExecutor.Instance.DismissCompanion(profile.ChildNpcId);
                    NpcActionExecutor.Instance.AbortCurrentJob(profile.ChildNpcId);
                }
            }
            catch (Exception ex) { LogLifecycleWarn("DeactivateRescueCompanion", profile.ChildNpcId, ex); }

            RemoveDynamicNpcFromAllLocations(profile.ChildNpcId);

            if (restoreVanillaChildren)
            {
                RestoreVanillaChild(profile);
            }
        }
    }

    private void ReanchorHibernatedChildren()
    {
        foreach (var profile in _profilesById.Values)
        {
            HibernateVanillaChild(profile);
        }
    }

    private Child? FindVanillaChildForProfile(GrownChildProfile profile, out FarmHouse? house)
    {
        house = Game1.getLocationFromName(profile.HomeLocationName) as FarmHouse;
        if (house == null)
        {
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false);
            house = owner != null ? Utility.getHomeOfFarmer(owner) : Game1.getLocationFromName("FarmHouse") as FarmHouse;
        }

        if (house != null)
        {
            var found = house.characters
                .OfType<Child>()
                .FirstOrDefault(c => c != null && string.Equals(c.Name, profile.SourceChildName, StringComparison.OrdinalIgnoreCase));
            if (found != null)
                return found;
        }

        // Fallback across all FarmHouse + Cabin homes (handles independent children & Farmhand Cabin relocations safely)
        Child? anyMatch = null;
        FarmHouse? anyHouse = null;
        foreach (var (candidateHouse, candidateOwner) in EnumerateAllFarmerHomes())
        {
            var match = candidateHouse.characters
                .OfType<Child>()
                .FirstOrDefault(c => c != null && string.Equals(c.Name, profile.SourceChildName, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                continue;

            if (profile.OwnerFarmerId != 0L && candidateOwner != null && candidateOwner.UniqueMultiplayerID == profile.OwnerFarmerId)
            {
                house = candidateHouse;
                return match;
            }

            anyMatch ??= match;
            anyHouse ??= candidateHouse;
        }

        if (anyMatch != null)
        {
            house = anyHouse;
            return anyMatch;
        }

        return null;
    }

    private void HibernateVanillaChild(GrownChildProfile profile)
    {
        var child = FindVanillaChildForProfile(profile, out _);
        if (child == null)
            return;

        child.IsInvisible = true;
        child.controller = null;
        child.temporaryController = null;
        child.Halt();
        child.Position = HibernatedOffscreenPos;
    }

    private string RestoreVanillaChild(GrownChildProfile profile)
    {
        var child = FindVanillaChildForProfile(profile, out var house);
        if (child == null)
            return house?.NameOrUniqueName ?? "FarmHouse";

        Point safeTile = ResolveSafeHomeTile(house, new Point(profile.OriginalChildTileX, profile.OriginalChildTileY), profile.SlotIndex);
        child.IsInvisible = false;
        child.controller = null;
        child.temporaryController = null;
        child.Halt();
        child.setTileLocation(new Vector2(safeTile.X, safeTile.Y));
        return house?.NameOrUniqueName ?? "FarmHouse";
    }

    private void SpawnOrRefreshGrownNpc(GrownChildProfile profile, bool warpToHome = false)
    {
        // v9.5.0 On the road with a travel backpack: the child is not in this world until the day of the return
        if (GrownChildTravelService.Instance.IsAway(profile.ChildNpcId))
        {
            RemoveDynamicNpcFromAllLocations(profile.ChildNpcId);
            return;
        }

        var homeLoc = Game1.getLocationFromName(profile.HomeLocationName)
            ?? (Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) is Farmer ow ? Utility.getHomeOfFarmer(ow) : null)
            ?? Game1.getLocationFromName("FarmHouse");

        if (homeLoc == null)
            return;

        Point spawnTile = ResolveSafeGrownChildSpawnTile(homeLoc, profile.SlotIndex);

        var existing = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (existing != null)
        {
            existing.reloadData();
            existing.Gender = BuildCharacterData(profile).Gender;
            existing.Portrait = null;
            try
            {
                if (existing.Sprite != null)
                {
                    // Force AnimatedSprite.loadTexture() past its `loadedTexture == text` no-op guard
                    existing.Sprite.loadedTexture = null;
                    existing.Sprite.spriteTexture = null;
                    existing.Sprite.textureName.Value = $"Characters/{profile.ChildNpcId}";
                    existing.Sprite.LoadTexture($"Characters/{profile.ChildNpcId}");
                }
            }
            catch (Exception ex) { LogLifecycleWarn("ReloadExistingSpriteTexture", profile.ChildNpcId, ex); }
            existing.reloadSprite(onlyAppearance: false);
            existing.ChooseAppearance();
            existing.displayName = profile.DisplayName;
            existing.DefaultMap = homeLoc.NameOrUniqueName;
            existing.DefaultPosition = new Vector2(spawnTile.X * 64f, spawnTile.Y * 64f);
            bool isFree = !NpcActionExecutor.Instance.IsManagedCompanion(profile.ChildNpcId)
                && !NpcActionExecutor.Instance.HasActiveJob(profile.ChildNpcId);
            bool inActiveJourney = Game1.timeOfDay > 600
                && GrownChildHouseholdRoutineService.Instance.HasActiveMultiMapJourney(profile.ChildNpcId);
            // v9.5.0 (M-06): "watching" means ANY online farmer (host or farmhand) on the child's map or on the home map,
            // not only the local player.
            bool playerWatchingInSameMap = existing.currentLocation != null
                && Game1.timeOfDay > 600
                && !GrownChildTerritoryHelper.IsWarpUnobserved(existing.currentLocation, homeLoc);
            if (isFree && !inActiveJourney && (existing.currentLocation == null || (warpToHome && !playerWatchingInSameMap)))
            {
                existing.controller = null;
                existing.temporaryController = null;
                existing.Halt();
                Game1.warpCharacter(existing, homeLoc.NameOrUniqueName, new Vector2(spawnTile.X, spawnTile.Y));
            }
            TryKickstartDailyScheduleIfFree(existing);
            return;
        }

        try
        {
            var sprite = new AnimatedSprite($"Characters/{profile.ChildNpcId}", 0, 16, 32);
            sprite.loadedTexture = null;
            sprite.spriteTexture = null;
            sprite.LoadTexture($"Characters/{profile.ChildNpcId}");
            var npc = new NPC(
                sprite,
                new Vector2(spawnTile.X * 64f, spawnTile.Y * 64f),
                homeLoc.NameOrUniqueName,
                2,
                profile.ChildNpcId,
                null,
                false)
            {
                displayName = profile.DisplayName
            };

            npc.reloadData();
            npc.Gender = BuildCharacterData(profile).Gender;
            npc.Portrait = null;
            npc.reloadSprite(onlyAppearance: false);
            npc.ChooseAppearance();
            homeLoc.addCharacter(npc);
            TryKickstartDailyScheduleIfFree(npc);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[GrownChildren] Error spawning grown NPC '{profile.ChildNpcId}': {ex.Message}", LogLevel.Warn);
        }
    }

    private static void TryKickstartDailyScheduleIfFree(NPC npc)
    {
        if (npc == null) return;
        try
        {
            if (NpcActionExecutor.Instance.IsManagedCompanion(npc.Name)
                || NpcActionExecutor.Instance.HasActiveJob(npc.Name))
            {
                return;
            }
            npc.Schedule?.Clear();
            npc.queuedSchedulePaths.Clear();
            npc.followSchedule = false;
            npc.ignoreScheduleToday = true;

            if (Instance.TryGetProfile(npc.Name, out var profile) && profile != null)
            {
                GrownChildHouseholdRoutineService.Instance.ApplyScheduleStepForChild(npc, profile, forceReapply: true);
            }
        }
        catch (Exception ex) { LogLifecycleWarn("ApplyScheduleStepForChild", npc.Name, ex); }
    }

    private static void RemoveDynamicNpcFromAllLocations(string childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;

        Utility.ForEachLocation(loc =>
        {
            if (loc?.characters != null)
            {
                for (int i = loc.characters.Count - 1; i >= 0; i--)
                {
                    var ch = loc.characters[i];
                    if (ch != null
                        && ch.GetType() == typeof(NPC)
                        && string.Equals(ch.Name, childNpcId, StringComparison.OrdinalIgnoreCase))
                    {
                        loc.characters.RemoveAt(i);
                    }
                }
            }
            return true;
        });
    }

    private static Point ResolveSafeHomeTile(FarmHouse? house, Point preferred, int slotIndex)
    {
        if (house == null)
            return preferred != Point.Zero ? preferred : new Point(10 + slotIndex, 6);

        if (preferred.X > 0 && preferred.Y > 0
            && preferred.X < house.map.Layers[0].LayerWidth
            && preferred.Y < house.map.Layers[0].LayerHeight
            && GrownChildMiniFarmService.IsTileLayersPassableViewportFree(house, preferred.X, preferred.Y))
        {
            return preferred;
        }

        Point childBed = house.GetChildBedSpot(slotIndex);
        if (childBed != Point.Zero)
            return childBed;

        Point entry = house.getEntryLocation();
        return new Point(entry.X, Math.Max(4, entry.Y - 3));
    }

    /// <summary>
    /// Picks a clean spawn spot inside FarmHouse/Cabin that stays clear of kitchenSpot (06:00-08:30 spouse breakfast)
    /// and the entry corridor (entry.Y - 2..entry.Y).
    /// </summary>
    internal static Point ResolveSafeGrownChildSpawnTile(GameLocation homeLoc, int slotIndex)
    {
        if (homeLoc == null)
            return new Point(8 + slotIndex, 6);

        if (!homeLoc.IsOutdoors && homeLoc is not FarmHouse)
        {
            var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(homeLoc);
            if (indoorReach.Count > 0)
            {
                bool isExistingHouse = GrownChildTerritoryHelper.IsExistingHouseInteriorForAnyProfile(homeLoc);
                bool isFh1 = !isExistingHouse && GrownChildBuildingCatalogService.IsFarmHouse1Layout(homeLoc);
                Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(homeLoc);

                Point anchor;
                if (isFh1)
                {
                    anchor = new Point(9 + (slotIndex % 2), 7);
                }
                else
                {
                    // Centroid of the genuinely reachable indoor floor tiles (never biased by black void margins!)
                    long sumX = 0, sumY = 0;
                    foreach (Point pt in indoorReach)
                    {
                        sumX += pt.X;
                        sumY += pt.Y;
                    }
                    int cx = (int)(sumX / indoorReach.Count) + (slotIndex % 2);
                    int cy = (int)(sumY / indoorReach.Count);
                    anchor = new Point(cx, cy);
                }

                Point chosen = GrownChildTerritoryHelper.FindNearestValidIndoorTile(
                    homeLoc,
                    anchor,
                    avoidNearTile: exitTile != Point.Zero ? exitTile : null,
                    minAvoidDist: 2.2f);
                if (chosen != Point.Zero)
                    return chosen;
            }
        }

        if (homeLoc is FarmHouse fh)
        {
            Point kitchen = fh.getKitchenStandingSpot();
            Point entry = fh.getEntryLocation();

            // 1. Prefer a Single or Child bed bedside tile away from Double bed
            var singleOrChildBeds = fh.furniture
                .OfType<BedFurniture>()
                .Where(b => b != null && (b.bedType == BedFurniture.BedType.Single || b.bedType == BedFurniture.BedType.Child))
                .ToList();

            if (singleOrChildBeds.Count > 0)
            {
                var bed = singleOrChildBeds[slotIndex % singleOrChildBeds.Count];
                Point spot = bed.GetBedSpot();
                Point beside = new Point(spot.X, spot.Y + 2);
                if (IsCleanHomeTile(fh, beside, kitchen, entry))
                    return beside;
                if (IsCleanHomeTile(fh, spot, kitchen, entry))
                    return spot;
            }

            Point childBedSpot = fh.GetChildBedSpot(slotIndex);
            if (childBedSpot != Point.Zero && IsCleanHomeTile(fh, childBedSpot, kitchen, entry))
                return childBedSpot;

            // Fallback: scan near center-left away from kitchen & entry
            for (int r = 2; r <= 8; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        Point cand = new Point(entry.X + dx, entry.Y - 3 + dy);
                        if (IsCleanHomeTile(fh, cand, kitchen, entry))
                            return cand;
                    }
                }
            }
        }
        else if (homeLoc is DecoratableLocation decor)
        {
            // Independent Child Cottage interior (Maps/Shed 13x14 or Maps/FarmHouse1 30x12):
            // Dynamically compute a safe living-room tile clear of exit corridor, kitchen counters & dividing wall!
            int mapW = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerWidth : 13;
            int mapH = decor.map?.Layers?.Count > 0 ? decor.map.Layers[0].LayerHeight : 14;
            bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);
            Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(decor);
            Point anchor = isFh1
                ? new Point(9 + (slotIndex % 2), 7)
                : new Point(Math.Clamp((exitTile != Point.Zero ? exitTile.X : mapW / 2) + (slotIndex % 2), 4, Math.Max(4, mapW - 4)), Math.Clamp(mapH / 2, 5, Math.Max(5, mapH - 5)));

            bool IsCleanCottageSpawn(Point c)
            {
                if (c.X < 2 || c.Y < 4 || c.X >= mapW - 2 || c.Y >= mapH - 2)
                    return false;
                if (isFh1 && (c.X <= 6 && c.Y <= 5))
                    return false;
                if (isFh1 && (c.X == 18 || c.X == 19))
                    return false;
                if (exitTile != Point.Zero && Math.Abs(c.X - exitTile.X) <= 1 && c.Y >= exitTile.Y - 2)
                    return false;
                return NpcActionExecutor.IsTileWalkable(decor, c, null, ignoreDynamicCharacters: true, allowWarpTile: false);
            }

            if (IsCleanCottageSpawn(anchor))
                return anchor;

            for (int r = 1; r <= 7; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        Point cand = new(anchor.X + dx, anchor.Y + dy);
                        if (IsCleanCottageSpawn(cand))
                            return cand;
                    }
                }
            }
            return isFh1 ? new Point(9, 7) : new Point(6, 7);
        }

        // v9.0.0 Hotfix: generic existing homes (Case A, any modded interior): never a blind tile. Spiral from the map
        // center to the first walkable, non-warp tile at least 2 tiles away from every exit warp / map edge.
        if (homeLoc.map?.Layers?.Count > 0)
        {
            int gw = homeLoc.map.Layers[0].LayerWidth;
            int gh = homeLoc.map.Layers[0].LayerHeight;
            Point center = new(gw / 2 + (slotIndex % 2), gh / 2);

            bool IsCleanGenericSpawn(Point c)
            {
                if (c.X < 2 || c.Y < 2 || c.X >= gw - 2 || c.Y >= gh - 2)
                    return false;
                if (homeLoc.warps != null)
                {
                    for (int i = 0; i < homeLoc.warps.Count; i++)
                    {
                        var w = homeLoc.warps[i];
                        if (w != null && Math.Abs(w.X - c.X) <= 1 && Math.Abs(w.Y - c.Y) <= 2)
                            return false;
                    }
                }
                return NpcActionExecutor.IsTileWalkable(homeLoc, c, null, ignoreDynamicCharacters: true, allowWarpTile: false);
            }

            int maxR = Math.Max(gw, gh) / 2;
            for (int r = 0; r <= maxR; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
                            continue;
                        Point cand = new(center.X + dx, center.Y + dy);
                        if (IsCleanGenericSpawn(cand))
                            return cand;
                    }
                }
            }
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] No clean spawn tile found in '{homeLoc.NameOrUniqueName}'; using its map center.", LogLevel.Debug);
            return center;
        }

        return new Point(8 + slotIndex, 6);
    }

    private static bool IsCleanHomeTile(FarmHouse fh, Point p, Point kitchen, Point entry)
    {
        if (p.X < 2 || p.Y < 4) return false;
        if (fh.map?.Layers == null || fh.map.Layers.Count == 0) return false;
        if (p.X >= fh.map.Layers[0].LayerWidth - 1 || p.Y >= fh.map.Layers[0].LayerHeight - 1) return false;
        if (Vector2.Distance(p.ToVector2(), kitchen.ToVector2()) < 2.5f) return false;
        if (Math.Abs(p.X - entry.X) <= 1 && p.Y >= entry.Y - 2 && p.Y <= entry.Y) return false;

        return NpcActionExecutor.IsTileWalkable(fh, p, null, ignoreDynamicCharacters: true, allowWarpTile: false);
    }
}
