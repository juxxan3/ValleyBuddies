using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.2.0 Family Celebrations &amp; Post-Wedding Life module for grown children:
/// 1) Live Grown Child Birthdays (heart/star particles, family wishes, +250 friendship, cake slice, next-day letter if missed)
/// 2) Big Cottage (FarmHouse1) Dinner Invitations &amp; Evening Dinner Scene (single or married with partner, seasonal homemade dish)
/// 3) Annual Wedding Anniversary letters (with keepsake gift + special anniversary dialogue)
/// Host-authoritative state mutations, Co-op Farmhand safe, 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D, 0 Game1.viewport.
/// </summary>
public sealed class GrownChildCelebrationsService
{
    public static GrownChildCelebrationsService Instance { get; } = new();

    private const ulong CheckIntervalTicks = 30UL;
    private const ulong WarpDinnerDelayTicks = 28UL;
    private const int DinnerCooldownDays = 14;
    private const int DinnerDeclineCooldownDays = 7;
    private const int MinDaysAfterIndependenceForDinner = 5;

    private readonly HashSet<string> _todayBirthdayChildIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _birthdayAttemptedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dinnerInviteAttemptedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dinnerSceneTriggeredToday = new(StringComparer.OrdinalIgnoreCase);

    private string? _pendingWarpDinnerChildId;
    private ulong _pendingWarpDinnerEarliestTick;
    private ulong _nextCheckTick;

    private GrownChildCelebrationsService() { }

    public void OnReturnedToTitle()
    {
        ClearRuntimeState();
    }

    public void OnSaveLoaded()
    {
        ClearRuntimeState();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren)
        {
            ClearRuntimeState();
        }
    }

    private void ClearRuntimeState()
    {
        _todayBirthdayChildIds.Clear();
        _birthdayAttemptedToday.Clear();
        _dinnerInviteAttemptedToday.Clear();
        _dinnerSceneTriggeredToday.Clear();
        _pendingWarpDinnerChildId = null;
        _pendingWarpDinnerEarliestTick = 0UL;
        _nextCheckTick = 0UL;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Daily Lifecycle (Birthdays, Missed-Birthday Fallback Letter, Anniversaries)
    // ─────────────────────────────────────────────────────────────────────────

    public void OnDayStarted()
    {
        ClearRuntimeState();

        if (!Context.IsWorldReady || !GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableMod == false)
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        int today = Game1.Date.TotalDays;
        string currentSeason = NormalizeSeason(Game1.currentSeason);
        int currentDay = Math.Clamp(Game1.dayOfMonth, 1, 28);
        int currentYear = Math.Max(1, Game1.year);

        ResolveYesterdayDate(currentSeason, currentDay, currentYear, out string ySeason, out int yDay, out int yYear);

        foreach (var profile in profiles)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            // Track today's birthdays (used by Update on both Host and Farmhand owner clients)
            if (IsBirthdayMatch(profile, currentSeason, currentDay) && profile.LastBirthdayCelebratedYear < currentYear)
            {
                _todayBirthdayChildIds.Add(profile.ChildNpcId);
            }

            if (!Context.IsMainPlayer)
                continue;

            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            if (owner == null)
                continue;

            // 1. Missed-birthday warm next-day letter fallback (Host authoritative)
            if (yYear >= 1
                && today - profile.GrownOnTotalDay >= 1
                && IsBirthdayMatch(profile, ySeason, yDay)
                && profile.LastBirthdayCelebratedYear < yYear)
            {
                profile.LastBirthdayCelebratedYear = yYear;
                bool deliverNow = owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
                SendBirthdayFallbackLetter(profile, owner, yYear, deliverNow, out _);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
            }

            // 2. Clear stale scheduled dinner from a previous day
            if (profile.DinnerScheduledTotalDay > 0 && profile.DinnerScheduledTotalDay < today)
            {
                profile.DinnerScheduledTotalDay = 0;
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
            }

            // 3. Annual Wedding Anniversary letter (Host authoritative, gated by EnableGrownChildMarriage)
            if (IsWeddingAnniversaryToday(profile, out int yearsMarried)
                && profile.LastAnniversaryLetterYear < currentYear)
            {
                profile.LastAnniversaryLetterYear = currentYear;
                bool deliverNow = owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
                SendAnniversaryLetter(profile, owner, yearsMarried, deliverNow, out _);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
            }
        }

        _nextCheckTick = ModEntry.CurrentTick + 90UL;
    }

    public void OnPlayerWarped(GameLocation? newLocation)
    {
        if (!Context.IsWorldReady || newLocation == null || Game1.player == null)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableMod == false)
            return;

        string locName = newLocation.NameOrUniqueName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(locName))
            return;

        // Clear stale armed dinner if player warped away from that cottage before fade finished
        if (!string.IsNullOrWhiteSpace(_pendingWarpDinnerChildId)
            && GrownChildRegistryService.Instance.TryGetProfile(_pendingWarpDinnerChildId, out var armedProf)
            && armedProf != null
            && !string.Equals(armedProf.AssignedCottageIndoorsName, locName, StringComparison.OrdinalIgnoreCase))
        {
            _pendingWarpDinnerChildId = null;
        }

        int today = Game1.Date.TotalDays;
        bool isDinnerTime = Game1.timeOfDay >= 1700 && Game1.timeOfDay <= 2230;
        if (!isDinnerTime)
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !HasDinnerReadyHome(profile))
                continue;
            if (!IsLocalPlayerOwner(profile))
                continue;
            if (profile.DinnerScheduledTotalDay != today || _dinnerSceneTriggeredToday.Contains(profile.ChildNpcId))
                continue;
            if (!string.Equals(profile.AssignedCottageIndoorsName, locName, StringComparison.OrdinalIgnoreCase))
                continue;

            _pendingWarpDinnerChildId = profile.ChildNpcId;
            _pendingWarpDinnerEarliestTick = ModEntry.CurrentTick + WarpDinnerDelayTicks;
            return;
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || Game1.player == null)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableMod == false)
            return;

        // Fast check for armed Big Cottage dinner right after entering FarmHouse1
        if (!string.IsNullOrWhiteSpace(_pendingWarpDinnerChildId) && gameTick >= _pendingWarpDinnerEarliestTick)
        {
            if (IsQuietMoment(Game1.player))
            {
                string childId = _pendingWarpDinnerChildId;
                _pendingWarpDinnerChildId = null;
                if (GrownChildRegistryService.Instance.TryGetProfile(childId, out var dinnerProf)
                    && dinnerProf != null
                    && dinnerProf.DinnerScheduledTotalDay == Game1.Date.TotalDays
                    && !_dinnerSceneTriggeredToday.Contains(childId)
                    && Game1.currentLocation != null
                    && string.Equals(Game1.currentLocation.NameOrUniqueName, dinnerProf.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                {
                    ExecuteBigCottageDinnerScene(dinnerProf, Game1.player, Game1.currentLocation, isQa: false);
                    return;
                }
            }
        }

        if (gameTick % CheckIntervalTicks != 0UL || gameTick < _nextCheckTick)
            return;

        var localPlayer = Game1.player;
        if (!IsQuietMoment(localPlayer))
            return;

        var loc = Game1.currentLocation;
        if (loc == null)
            return;

        // 1. Evening dinner inside FarmHouse1 if player was already inside when 17:00 hit
        if (Game1.timeOfDay >= 1700 && Game1.timeOfDay <= 2230)
        {
            int today = Game1.Date.TotalDays;
            foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (profile == null || !HasDinnerReadyHome(profile))
                    continue;
                if (!IsLocalPlayerOwner(profile))
                    continue;
                if (profile.DinnerScheduledTotalDay != today || _dinnerSceneTriggeredToday.Contains(profile.ChildNpcId))
                    continue;
                if (!string.Equals(loc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                    continue;

                ExecuteBigCottageDinnerScene(profile, localPlayer, loc, isQa: false);
                _nextCheckTick = gameTick + 120UL;
                return;
            }
        }

        // 2. Live Birthday celebration (06:10 - 21:00 in FarmHouse, Cabin, Farm, or child's cottage)
        // Re-evaluate directly against live profiles so Co-op Farmhands who receive Host sync after OnDayStarted never miss birthdays!
        if (Game1.timeOfDay >= 610 && Game1.timeOfDay <= 2100)
        {
            RefreshTodayBirthdaysFromLiveProfiles();
            if (_todayBirthdayChildIds.Count > 0 && TryStartLiveBirthdayCelebration(localPlayer, loc, gameTick))
                return;
        }

        // 3. Morning/Midday Dinner Invitation (08:00 - 15:30 on Farm, FarmHouse, Cabin, IslandWest, or child's external farm)
        if (Game1.timeOfDay >= 800 && Game1.timeOfDay <= 1530
            && (loc is Farm || loc is FarmHouse || loc.IsOutdoors))
        {
            TryStartBigCottageDinnerInvite(localPlayer, loc, gameTick);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. Live Grown Child Birthday
    // ─────────────────────────────────────────────────────────────────────────

    private void RefreshTodayBirthdaysFromLiveProfiles()
    {
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        string currentSeason = NormalizeSeason(Game1.currentSeason);
        int currentDay = Math.Clamp(Game1.dayOfMonth, 1, 28);
        int currentYear = Math.Max(1, Game1.year);

        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            if (p == null || string.IsNullOrWhiteSpace(p.ChildNpcId))
                continue;
            if (p.LastBirthdayCelebratedYear < currentYear
                && !_birthdayAttemptedToday.Contains(p.ChildNpcId)
                && IsBirthdayMatch(p, currentSeason, currentDay))
            {
                _todayBirthdayChildIds.Add(p.ChildNpcId);
            }
        }
    }

    private bool TryStartLiveBirthdayCelebration(Farmer localPlayer, GameLocation loc, ulong gameTick)
    {
        if (GrownChildApproachService.Instance.HasActiveApproach)
            return false;

        int currentYear = Math.Max(1, Game1.year);
        foreach (string childId in _todayBirthdayChildIds.ToList())
        {
            if (_birthdayAttemptedToday.Contains(childId))
                continue;
            if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var profile) || profile == null)
                continue;
            if (!IsLocalPlayerOwner(profile) || profile.LastBirthdayCelebratedYear >= currentYear)
            {
                _todayBirthdayChildIds.Remove(childId);
                continue;
            }
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;

            bool isValidBirthdayMap = loc is Farm
                || loc is FarmHouse
                || string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(loc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));
            if (!isValidBirthdayMap)
                continue;

            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation != loc)
                continue;
            if (!GrownChildControlArbiter.IsFreeForSpontaneousSocial(profile.ChildNpcId))
                continue;

            _birthdayAttemptedToday.Add(childId);
            _nextCheckTick = gameTick + 120UL;

            bool started = GrownChildApproachService.Instance.RequestApproachAndSpeak(
                profile,
                localPlayer,
                onArrived: () => ExecuteLiveBirthdayCelebration(profile, localPlayer, isQa: false),
                onCancelled: () =>
                {
                    _birthdayAttemptedToday.Remove(childId);
                    _nextCheckTick = ModEntry.CurrentTick + 150UL;
                });

            if (started)
                return true;

            _birthdayAttemptedToday.Remove(childId);
        }

        return false;
    }

    private void ExecuteLiveBirthdayCelebration(GrownChildProfile profile, Farmer owner, bool isQa)
    {
        if (!Context.IsWorldReady || profile == null || owner == null)
            return;

        int currentYear = Math.Max(1, Game1.year);
        if (!isQa && profile.LastBirthdayCelebratedYear >= currentYear)
            return;

        bool isRealBirthdayToday = IsBirthdayMatch(profile, NormalizeSeason(Game1.currentSeason), Math.Clamp(Game1.dayOfMonth, 1, 28));
        bool shouldPersistCelebratedYear = !isQa || isRealBirthdayToday;

        string cakeQualifiedId = currentYear % 2 == 1 ? "(O)221" : "(O)220"; // Pink Cake / Chocolate Cake
        var cakeItem = ItemRegistry.Create(cakeQualifiedId, 1, allowNull: true);
        string giftName = cakeItem?.DisplayName ?? cakeQualifiedId;

        bool gaveCakeInInventory = cakeItem != null
            && owner.freeSpotsInInventory() > 0
            && owner.addItemToInventoryBool(cakeItem, makeActiveObject: false);
        bool needsCakeMailOverflow = cakeItem != null && !gaveCakeInInventory;

        if (shouldPersistCelebratedYear)
        {
            _todayBirthdayChildIds.Remove(profile.ChildNpcId);
            _birthdayAttemptedToday.Add(profile.ChildNpcId);
            profile.LastBirthdayCelebratedYear = currentYear;

            if (Context.IsMainPlayer)
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
            }
            else
            {
                ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(
                    profile.ChildNpcId,
                    needsCakeMailOverflow ? "complete_child_birthday_mail" : "complete_child_birthday");
            }
        }
        else if (!Context.IsMainPlayer && needsCakeMailOverflow)
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(profile.ChildNpcId, "send_child_birthday_cake_mail");
        }

        var loc = owner.currentLocation ?? Game1.currentLocation;
        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string childName = profile.DisplayName;

        var tokens = new { parentTitle, childName, giftName };
        string liveLine = I18n.Get($"grown_child.celebration.birthday_live.{g}", tokens);

        if (childNpc != null && loc != null)
        {
            if (childNpc.currentLocation == loc)
            {
                childNpc.faceGeneralDirection(owner.Position);
                childNpc.doEmote(20);
                try { childNpc.jump(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }
                BroadcastFestiveParticles(loc, childNpc.Position);
            }
            try { loc.playSound("reward"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }

            if (childNpc.currentLocation == loc)
            {
                ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, liveLine, 5600);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, childNpc, ModEntry.CurrentTick, 5600, isPrioritySpeech: true);
            }
            else
            {
                Game1.addHUDMessage(new HudNotice($"{childName}: {liveLine}", HUDMessage.newQuest_type));
            }

            try { owner.changeFriendship(250, childNpc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }

            // Spouse or sibling in the same map turns toward birthday child and congratulates them
            ScheduleFamilyBirthdayWishes(loc, profile, owner, childNpc);
        }

        if (gaveCakeInInventory)
        {
            string hud = I18n.Get("grown_child.celebration.birthday_cake_hud", tokens);
            Game1.addHUDMessage(new HudNotice(hud, HUDMessage.newQuest_type));
        }
        else if (needsCakeMailOverflow && Context.IsMainPlayer)
        {
            SendBirthdayCakeOverflowMail(profile, owner, cakeQualifiedId, giftName);
        }
    }

    private static void ScheduleFamilyBirthdayWishes(GameLocation loc, GrownChildProfile birthdayProfile, Farmer owner, NPC birthdayNpc)
    {
        if (loc == null || birthdayNpc.currentLocation != loc)
            return;

        NPC? spouseNpc = null;
        if (owner.isMarriedOrRoommates() && !string.IsNullOrWhiteSpace(owner.spouse))
        {
            var cand = Game1.getCharacterFromName(owner.spouse, mustBeVillager: false);
            if (cand != null
                && !cand.IsInvisible
                && cand.currentLocation == loc
                && !NpcActionExecutor.Instance.IsManagedCompanion(cand.Name))
            {
                spouseNpc = cand;
            }
        }

        NPC? siblingNpc = null;
        foreach (var other in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (other == null || string.Equals(other.ChildNpcId, birthdayProfile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (other.OwnerFarmerId != birthdayProfile.OwnerFarmerId)
                continue;
            var cand = Game1.getCharacterFromName(other.ChildNpcId, mustBeVillager: false);
            if (cand != null
                && !cand.IsInvisible
                && cand.currentLocation == loc
                && !NpcActionExecutor.Instance.IsManagedCompanion(cand.Name))
            {
                siblingNpc = cand;
                break;
            }
        }

        if (spouseNpc == null && siblingNpc == null)
            return;

        string childName = birthdayProfile.DisplayName;
        string expectedLocName = loc.NameOrUniqueName ?? string.Empty;
        string? spouseNameId = spouseNpc?.Name;
        string? siblingNameId = siblingNpc?.Name;

        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || Game1.fadeToBlack || Game1.currentLocation == null)
                return;
            if (!string.Equals(Game1.currentLocation.NameOrUniqueName, expectedLocName, StringComparison.OrdinalIgnoreCase))
                return;

            var bNpc = Game1.getCharacterFromName(birthdayProfile.ChildNpcId, mustBeVillager: false);
            if (bNpc == null || bNpc.currentLocation != Game1.currentLocation)
                return;

            if (!string.IsNullOrWhiteSpace(spouseNameId))
            {
                var sp = Game1.getCharacterFromName(spouseNameId, mustBeVillager: false);
                if (sp != null && !sp.IsInvisible && sp.currentLocation == Game1.currentLocation
                    && !NpcActionExecutor.Instance.IsManagedCompanion(sp.Name))
                {
                    sp.faceGeneralDirection(bNpc.Position);
                    sp.doEmote(20);
                    string wish = I18n.Get("grown_child.celebration.birthday_spouse_wish", new { childName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(sp, wish, 4200);
                }
            }

            if (!string.IsNullOrWhiteSpace(siblingNameId))
            {
                var sib = Game1.getCharacterFromName(siblingNameId, mustBeVillager: false);
                if (sib != null && !sib.IsInvisible && sib.currentLocation == Game1.currentLocation
                    && !NpcActionExecutor.Instance.IsManagedCompanion(sib.Name))
                {
                    sib.faceGeneralDirection(bNpc.Position);
                    sib.doEmote(20);
                    string wish = I18n.Get("grown_child.celebration.birthday_sibling_wish", new { childName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(sib, wish, 4200);
                }
            }
        }, 1200);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. Big Cottage (FarmHouse1) Dinner Invitations & Evening Scene
    // ─────────────────────────────────────────────────────────────────────────

    public static bool HasDinnerReadyHome(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
            return false;
        return profile.BigCottageUpgraded || profile.Territory?.UsesExistingHouse == true;
    }

    public static bool IsEligibleForDinnerInvite(GrownChildProfile? profile, int today)
    {
        if (!HasDinnerReadyHome(profile) || profile == null)
            return false;
        if (profile.Territory?.UsesExistingHouse != true && !profile.BigCottageCelebrationPlayed)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return false;
        if (profile.DinnerScheduledTotalDay == today)
            return false;
        if (Game1.getLocationFromName(profile.AssignedCottageIndoorsName) == null)
            return false;

        if (profile.LastDinnerInviteTotalDay > 0)
        {
            return today - profile.LastDinnerInviteTotalDay >= DinnerCooldownDays;
        }

        return profile.IndependentOnTotalDay <= 0 || today - profile.IndependentOnTotalDay >= MinDaysAfterIndependenceForDinner;
    }

    private void TryStartBigCottageDinnerInvite(Farmer localPlayer, GameLocation loc, ulong gameTick)
    {
        if (GrownChildApproachService.Instance.HasActiveApproach)
            return;

        int today = Game1.Date.TotalDays;
        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !IsLocalPlayerOwner(profile))
                continue;
            if (_dinnerInviteAttemptedToday.Contains(profile.ChildNpcId))
                continue;
            if (!IsEligibleForDinnerInvite(profile, today))
                continue;

            bool isValidDinnerInviteMap = loc is Farm
                || loc is FarmHouse
                || string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);
            if (!isValidDinnerInviteMap)
                continue;

            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation != loc)
                continue;
            if (!GrownChildControlArbiter.IsFreeForSpontaneousSocial(profile.ChildNpcId))
                continue;

            _dinnerInviteAttemptedToday.Add(profile.ChildNpcId);
            _nextCheckTick = gameTick + 120UL;

            bool started = GrownChildApproachService.Instance.RequestApproachAndSpeak(
                profile,
                localPlayer,
                onArrived: () => ShowDinnerInviteDialogue(profile, localPlayer),
                onCancelled: () =>
                {
                    _dinnerInviteAttemptedToday.Remove(profile.ChildNpcId);
                    _nextCheckTick = ModEntry.CurrentTick + 150UL;
                });

            if (started)
                return;

            _dinnerInviteAttemptedToday.Remove(profile.ChildNpcId);
        }
    }

    public void ShowDinnerInviteDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (!Context.IsWorldReady || profile == null || owner == null || Game1.currentLocation == null)
            return;

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string partnerName = ResolvePartnerDisplayName(profile);
        bool isMarriedWithPartner = profile.IsMarried && !string.IsNullOrWhiteSpace(partnerName);

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            partnerName
        };

        string speechKey = isMarriedWithPartner
            ? $"grown_child.celebration.dinner_invite_married.{g}"
            : $"grown_child.celebration.dinner_invite_speech.{g}";
        string speech = I18n.Get(speechKey, tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.celebration.dinner_invite_question", tokens);
            var responses = new[]
            {
                new Response("accept_child_dinner", I18n.Get("grown_child.celebration.dinner_opt_accept")),
                new Response("defer_child_dinner", I18n.Get("grown_child.celebration.dinner_opt_decline"))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;

                ApplyDinnerInviteDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
            });
        };

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc != null && !npc.IsInvisible)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{speech}$h"));
                return;
            }
            catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }
        }

        openChoices();
    }

    public void ApplyDinnerInviteDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;

        int today = Game1.Date.TotalDays;
        bool accepted = string.Equals(decision, "accept_child_dinner", StringComparison.OrdinalIgnoreCase);

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            // Optimistic local mirror so entering FarmHouse1 works immediately before broadcast returns
            if (accepted)
            {
                profile.DinnerScheduledTotalDay = today;
                profile.LastDinnerInviteTotalDay = today;
            }
            else
            {
                profile.DinnerScheduledTotalDay = 0;
                profile.LastDinnerInviteTotalDay = Math.Max(0, today - DinnerDeclineCooldownDays);
            }
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
        }
        else if (Context.IsMainPlayer)
        {
            if (accepted)
            {
                profile.DinnerScheduledTotalDay = today;
                profile.LastDinnerInviteTotalDay = today;
            }
            else
            {
                profile.DinnerScheduledTotalDay = 0;
                profile.LastDinnerInviteTotalDay = Math.Max(0, today - DinnerDeclineCooldownDays);
            }
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
        }

        if (!showFeedbackToLocalPlayer)
            return;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player;
        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName };
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        if (accepted)
        {
            string reply = I18n.Get($"grown_child.celebration.dinner_accept_reply.{g}", tokens);
            if (npc != null && !npc.IsInvisible && npc.currentLocation == Game1.currentLocation)
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, reply, 4800);
            }
            string hud = I18n.Get("grown_child.celebration.dinner_hud_reminder", tokens);
            Game1.addHUDMessage(new HudNotice(hud, HUDMessage.newQuest_type));
        }
        else
        {
            string reply = I18n.Get($"grown_child.celebration.dinner_decline_reply.{g}", tokens);
            if (npc != null && !npc.IsInvisible && npc.currentLocation == Game1.currentLocation)
            {
                npc.faceGeneralDirection(owner.Position);
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, reply, 4200);
            }
        }
    }

    public void ApplyCelebrationDecisionFromCoop(string childNpcId, string decision, long fromFarmerId)
    {
        if (!Context.IsMainPlayer || string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;
        if (profile.OwnerFarmerId != fromFarmerId)
            return;

        switch (decision)
        {
            case "accept_child_dinner":
            case "defer_child_dinner":
                ApplyDinnerInviteDecision(childNpcId, decision, fromFarmerId, showFeedbackToLocalPlayer: false);
                break;

            case "complete_child_dinner":
            case "complete_child_dinner_mail":
                profile.DinnerScheduledTotalDay = 0;
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
                if (decision == "complete_child_dinner_mail")
                {
                    var dinnerOwner = Game1.GetPlayer(fromFarmerId, onlyOnline: false);
                    if (dinnerOwner != null)
                    {
                        string dishId = ResolveSeasonalDinnerDishId(NormalizeSeason(Game1.currentSeason));
                        string dishLabel = ItemRegistry.Create(dishId, 1, allowNull: true)?.DisplayName ?? dishId;
                        SendDinnerLeftoversMail(profile, dinnerOwner, dishId, dishLabel);
                    }
                }
                break;

            case "complete_child_birthday":
            case "complete_child_birthday_mail":
                profile.LastBirthdayCelebratedYear = Math.Max(profile.LastBirthdayCelebratedYear, Math.Max(1, Game1.year));
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
                if (decision == "complete_child_birthday_mail")
                {
                    var bdayOwner = Game1.GetPlayer(fromFarmerId, onlyOnline: false);
                    if (bdayOwner != null)
                    {
                        string cakeId = Math.Max(1, Game1.year) % 2 == 1 ? "(O)221" : "(O)220";
                        string cakeLabel = ItemRegistry.Create(cakeId, 1, allowNull: true)?.DisplayName ?? cakeId;
                        SendBirthdayCakeOverflowMail(profile, bdayOwner, cakeId, cakeLabel);
                    }
                }
                break;

            case "send_child_birthday_cake_mail":
                {
                    var qaOwner = Game1.GetPlayer(fromFarmerId, onlyOnline: false);
                    if (qaOwner != null)
                    {
                        string cakeId = Math.Max(1, Game1.year) % 2 == 1 ? "(O)221" : "(O)220";
                        string cakeLabel = ItemRegistry.Create(cakeId, 1, allowNull: true)?.DisplayName ?? cakeId;
                        SendBirthdayCakeOverflowMail(profile, qaOwner, cakeId, cakeLabel);
                    }
                }
                break;
        }
    }

    private void ExecuteBigCottageDinnerScene(GrownChildProfile profile, Farmer owner, GameLocation cottageLoc, bool isQa)
    {
        if (!Context.IsWorldReady || profile == null || owner == null || cottageLoc == null)
            return;

        string season = NormalizeSeason(Game1.currentSeason);
        string dishQualifiedId = ResolveSeasonalDinnerDishId(season);
        var dishItem = ItemRegistry.Create(dishQualifiedId, 1, allowNull: true);
        string dishName = dishItem?.DisplayName ?? dishQualifiedId;

        bool gaveDishInInventory = dishItem != null
            && owner.freeSpotsInInventory() > 0
            && owner.addItemToInventoryBool(dishItem, makeActiveObject: false);
        bool needsDishMailOverflow = dishItem != null && !gaveDishInInventory;

        // Idempotent clear BEFORE running scene so it can never fire twice
        _dinnerSceneTriggeredToday.Add(profile.ChildNpcId);
        _pendingWarpDinnerChildId = null;
        profile.DinnerScheduledTotalDay = 0;

        if (Context.IsMainPlayer)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
        }
        else
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(
                profile.ChildNpcId,
                needsDishMailOverflow ? "complete_child_dinner_mail" : "complete_child_dinner");
        }

        string expectedLocName = cottageLoc.NameOrUniqueName ?? string.Empty;
        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        NPC? partnerNpc = profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
            ? Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false)
            : null;

        // Host gently brings child inside near kitchen (4,5) if not already there and not recruited as companion/job
        if (Context.IsMainPlayer && childNpc != null
            && !NpcActionExecutor.Instance.IsManagedCompanion(profile.ChildNpcId)
            && !NpcActionExecutor.Instance.HasActiveJob(profile.ChildNpcId))
        {
            GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

            if (childNpc.currentLocation != cottageLoc)
            {
                Point kitchenSpot = ResolveSafeKitchenSpot(cottageLoc, profile);
                childNpc.controller = null;
                childNpc.temporaryController = null;
                childNpc.Halt();
                Game1.warpCharacter(childNpc, expectedLocName, kitchenSpot.ToVector2());
            }
            else
            {
                childNpc.controller = null;
                childNpc.temporaryController = null;
                childNpc.Halt();
                GrownChildTerritoryHelper.TryRescueNpcIfOffIndoorReachableArea(cottageLoc, childNpc, profile, "dinner:child");
            }
            childNpc.faceGeneralDirection(owner.Position);
            childNpc.doEmote(20);
        }

        bool partnerPresent = partnerNpc != null
            && !partnerNpc.IsInvisible
            && partnerNpc.currentLocation == cottageLoc;

        if (partnerPresent && partnerNpc != null)
        {
            if (Context.IsMainPlayer
                && !NpcActionExecutor.Instance.IsManagedCompanion(partnerNpc.Name)
                && !NpcActionExecutor.Instance.HasActiveJob(partnerNpc.Name))
            {
                partnerNpc.controller = null;
                partnerNpc.temporaryController = null;
                partnerNpc.Halt();
                GrownChildTerritoryHelper.TryRescueNpcIfOffIndoorReachableArea(cottageLoc, partnerNpc, profile, "dinner:partner");
            }
            partnerNpc.faceGeneralDirection(owner.Position);
            partnerNpc.doEmote(20);
        }

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string partnerName = ResolvePartnerDisplayName(profile);

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            partnerName,
            dishName
        };

        try { cottageLoc.playSound("dwop"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }
        if (childNpc != null && childNpc.currentLocation == cottageLoc)
        {
            BroadcastFestiveParticles(cottageLoc, childNpc.Position);
        }

        string line1Key = (profile.IsMarried && !string.IsNullOrWhiteSpace(partnerName))
            ? $"grown_child.celebration.dinner_scene_1_married.{g}"
            : $"grown_child.celebration.dinner_scene_1_single.{g}";
        string line1 = I18n.Get(line1Key, tokens);

        if (childNpc != null && childNpc.currentLocation == cottageLoc)
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, line1, 4600);
            BubbleBreathingDirector.Instance.RecordSpeech(cottageLoc, childNpc, ModEntry.CurrentTick, 4600, isPrioritySpeech: true);
        }

        // Rewards: +150 child friendship, +100 partner friendship if married, seasonal homemade dish
        if (childNpc != null)
        {
            try { owner.changeFriendship(150, childNpc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }
        }
        if (profile.IsMarried && partnerNpc != null)
        {
            try { owner.changeFriendship(100, partnerNpc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }
        }

        if (gaveDishInInventory)
        {
            string hud = I18n.Get("grown_child.celebration.dinner_dish_hud", tokens);
            Game1.addHUDMessage(new HudNotice(hud, HUDMessage.newQuest_type));
        }
        else if (needsDishMailOverflow && Context.IsMainPlayer)
        {
            SendDinnerLeftoversMail(profile, owner, dishQualifiedId, dishName);
        }

        string? partnerIdCaptured = partnerPresent ? partnerNpc?.Name : null;

        // Line 2 (2.6s)
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || Game1.fadeToBlack || Game1.currentLocation == null)
                return;
            if (!string.Equals(Game1.currentLocation.NameOrUniqueName, expectedLocName, StringComparison.OrdinalIgnoreCase))
                return;

            try { Game1.currentLocation.playSound("eat"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }

            if (!string.IsNullOrWhiteSpace(partnerIdCaptured))
            {
                var pNow = Game1.getCharacterFromName(partnerIdCaptured, mustBeVillager: false);
                if (pNow != null && !pNow.IsInvisible && pNow.currentLocation == Game1.currentLocation)
                {
                    pNow.faceGeneralDirection(owner.Position);
                    pNow.doEmote(20);
                    string line2 = I18n.Get("grown_child.celebration.dinner_scene_2_partner", tokens);
                    ModEntry.ConversationBridge.ShowCompanionBubble(pNow, line2, 4600);
                    return;
                }
            }

            var cNow = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (cNow != null && !cNow.IsInvisible && cNow.currentLocation == Game1.currentLocation)
            {
                cNow.faceGeneralDirection(owner.Position);
                cNow.doEmote(32);
                string line2 = I18n.Get($"grown_child.celebration.dinner_scene_2_single.{g}", tokens);
                ModEntry.ConversationBridge.ShowCompanionBubble(cNow, line2, 4600);
            }
        }, 2600);

        // Line 3 (5.3s)
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || Game1.fadeToBlack || Game1.currentLocation == null)
                return;
            if (!string.Equals(Game1.currentLocation.NameOrUniqueName, expectedLocName, StringComparison.OrdinalIgnoreCase))
                return;

            var cNow = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (cNow != null && !cNow.IsInvisible && cNow.currentLocation == Game1.currentLocation)
            {
                cNow.faceGeneralDirection(owner.Position);
                cNow.doEmote(20);
                BroadcastFestiveParticles(Game1.currentLocation, cNow.Position);
                string line3 = I18n.Get($"grown_child.celebration.dinner_scene_3.{g}", tokens);
                ModEntry.ConversationBridge.ShowCompanionBubble(cNow, line3, 4800);
            }
        }, 5300);

        _ = isQa;
    }

    private static Point ResolveSafeKitchenSpot(GameLocation cottageLoc, GrownChildProfile profile)
    {
        int slotIndex = profile.SlotIndex;
        var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(cottageLoc);
        Point preferred = new(4, 5);
        Point alt = new(5, 5);

        if (indoorReach.Count > 0)
        {
            // In existing houses (UsesExistingHouse == true), never assume FarmHouse1 coordinates blindly;
            // only accept tiles strictly inside the door-connected indoor BFS (Back.Tiles != null, passable, furniture-free).
            if (profile.Territory?.UsesExistingHouse != true)
            {
                if (indoorReach.Contains(preferred))
                    return preferred;
                if (indoorReach.Contains(alt))
                    return alt;
            }
            else
            {
                Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(cottageLoc);
                Point nearPreferred = GrownChildTerritoryHelper.FindNearestValidIndoorTile(
                    cottageLoc,
                    preferred,
                    avoidNearTile: exitTile != Point.Zero ? exitTile : null,
                    minAvoidDist: 1.5f);
                if (nearPreferred != Point.Zero)
                    return nearPreferred;
            }

            Point safeBfs = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, slotIndex);
            if (indoorReach.Contains(safeBfs))
                return safeBfs;
            Point fallbackBfs = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, safeBfs);
            if (fallbackBfs != Point.Zero)
                return fallbackBfs;
        }

        int mapW = cottageLoc.map?.Layers?.Count > 0 ? cottageLoc.map.Layers[0].LayerWidth : 0;
        int mapH = cottageLoc.map?.Layers?.Count > 0 ? cottageLoc.map.Layers[0].LayerHeight : 0;
        var backLayer = cottageLoc.map?.GetLayer("Back");

        bool IsOpenFloor(Point p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= mapW || p.Y >= mapH)
                return false;
            if (backLayer == null || p.X >= backLayer.LayerWidth || p.Y >= backLayer.LayerHeight || backLayer.Tiles[p.X, p.Y] == null)
                return false;
            return cottageLoc.isTileLocationOpen(new xTile.Dimensions.Location(p.X, p.Y))
                && !cottageLoc.objects.ContainsKey(p.ToVector2())
                && !cottageLoc.IsTileOccupiedBy(p.ToVector2(), CollisionMask.Furniture);
        }

        if (IsOpenFloor(preferred))
            return preferred;
        if (IsOpenFloor(alt))
            return alt;

        return GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, slotIndex);
    }

    private static string ResolveSeasonalDinnerDishId(string season)
    {
        return season switch
        {
            "summer" => "(O)206", // Pizza
            "fall" => "(O)236",   // Pumpkin Soup
            "winter" => "(O)219", // Trout Soup
            _ => "(O)196"         // Salad
        };
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Annual Wedding Anniversary & Mailbox Helpers
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsWeddingAnniversaryToday(GrownChildProfile? profile, out int yearsMarried)
    {
        yearsMarried = 0;
        if (!GrownChildMarriageService.IsMarriageEnabled())
            return false;
        if (profile == null || !profile.IsMarried || profile.PartnerMarriedOnTotalDay <= 0 || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return false;

        int daysMarried = Game1.Date.TotalDays - profile.PartnerMarriedOnTotalDay;
        if (daysMarried >= 112 && daysMarried % 112 == 0)
        {
            yearsMarried = Math.Max(1, daysMarried / 112);
            return true;
        }

        return false;
    }

    private static bool SendAnniversaryLetter(
        GrownChildProfile profile,
        Farmer owner,
        int yearsMarried,
        bool deliverTodayNow,
        out string report)
    {
        report = string.Empty;
        var mail = DynamicMailService.Instance;
        if (mail == null)
        {
            report = "DynamicMailService is not initialized.";
            return false;
        }

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);
        string partnerName = ResolvePartnerDisplayName(profile);
        if (string.IsNullOrWhiteSpace(partnerName))
            partnerName = I18n.Get("grown_child.letter.partner_fallback");

        string giftQualifiedId = yearsMarried % 2 == 1
            ? "(O)221" // Pink Cake on odd years
            : (yearsMarried % 4 == 0 ? "(O)253" : "(O)340"); // Triple Shot Espresso / Honey on even years
        string giftName = ItemRegistry.Create(giftQualifiedId, 1, allowNull: true)?.DisplayName ?? giftQualifiedId;

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName = profile.DisplayName,
            partnerName,
            years = Math.Max(1, yearsMarried).ToString(),
            giftName
        };

        string title = I18n.Get("grown_child.celebration.anniversary_letter.title", tokens);
        string body = I18n.Get($"grown_child.celebration.anniversary_letter.{g}", tokens);

        if (hasSpouse)
        {
            string spousePs = I18n.Get("grown_child.letter.spouse_ps", tokens);
            if (!string.IsNullOrWhiteSpace(spousePs))
                body = $"{body}^^{spousePs}";
        }

        string safeChild = SanitizeId(profile.ChildNpcId);
        string season = NormalizeSeason(Game1.currentSeason);
        string mailId = $"ValleyBuddies_ChildAnniversary_{safeChild}_Y{Game1.year}_{season}_D{Game1.dayOfMonth}_{Game1.random.Next(100, 999)}";
        string fullPayload = $"{body}%item id {giftQualifiedId} 1 %%[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);

        bool deliveredDirect = deliverTodayNow && owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (deliveredDirect)
        {
            owner.mailForTomorrow.Remove(mailId);
            if (!owner.mailbox.Contains(mailId))
                owner.mailbox.Add(mailId);
        }

        report = deliveredDirect
            ? $"Delivered Year-{yearsMarried} anniversary letter from '{profile.DisplayName}' & '{partnerName}' directly to mailbox (gift={giftQualifiedId})."
            : $"Scheduled Year-{yearsMarried} anniversary letter from '{profile.DisplayName}' & '{partnerName}' via synced mail queue (gift={giftQualifiedId}).";
        return true;
    }

    private static bool SendBirthdayFallbackLetter(GrownChildProfile profile, Farmer owner, int birthdayYear, bool deliverTodayNow, out string report)
    {
        report = string.Empty;
        var mail = DynamicMailService.Instance;
        if (mail == null)
        {
            report = "DynamicMailService is not initialized.";
            return false;
        }

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);
        string cakeQualifiedId = birthdayYear % 2 == 1 ? "(O)221" : "(O)220";

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName = profile.DisplayName
        };

        string title = I18n.Get("grown_child.celebration.birthday_letter.title", tokens);
        string body = I18n.Get($"grown_child.celebration.birthday_letter.{g}", tokens);

        if (hasSpouse)
        {
            string spousePs = I18n.Get("grown_child.letter.spouse_ps", tokens);
            if (!string.IsNullOrWhiteSpace(spousePs))
                body = $"{body}^^{spousePs}";
        }

        string safeChild = SanitizeId(profile.ChildNpcId);
        string mailId = $"ValleyBuddies_ChildBdayLetter_{safeChild}_Y{birthdayYear}_D{Game1.dayOfMonth}_{Game1.random.Next(100, 999)}";
        string fullPayload = $"{body}%item id {cakeQualifiedId} 1 %%[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);

        if (deliverTodayNow && owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
        {
            owner.mailForTomorrow.Remove(mailId);
            if (!owner.mailbox.Contains(mailId))
                owner.mailbox.Add(mailId);
        }

        report = $"Delivered birthday letter from '{profile.DisplayName}' with cake ({cakeQualifiedId}).";
        return true;
    }

    private static void SendBirthdayCakeOverflowMail(GrownChildProfile profile, Farmer owner, string cakeQualifiedId, string giftName)
    {
        var mail = DynamicMailService.Instance;
        if (mail == null)
            return;

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName, giftName };

        string title = I18n.Get("grown_child.celebration.birthday_letter.title", tokens);
        string body = I18n.Get($"grown_child.celebration.birthday_cake_mail.{g}", tokens);
        string safeChild = SanitizeId(profile.ChildNpcId);
        string mailId = $"ValleyBuddies_ChildBdayCake_{safeChild}_Y{Game1.year}_D{Game1.dayOfMonth}_{Game1.random.Next(100, 999)}";
        string fullPayload = $"{body}%item id {cakeQualifiedId} 1 %%[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);
    }

    private static void SendDinnerLeftoversMail(GrownChildProfile profile, Farmer owner, string dishQualifiedId, string dishName)
    {
        var mail = DynamicMailService.Instance;
        if (mail == null)
            return;

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName, dishName };

        string title = I18n.Get("grown_child.celebration.dinner_leftovers_mail.title", tokens);
        string body = I18n.Get($"grown_child.celebration.dinner_leftovers_mail.{g}", tokens);
        string safeChild = SanitizeId(profile.ChildNpcId);
        string mailId = $"ValleyBuddies_ChildDinnerDish_{safeChild}_Y{Game1.year}_D{Game1.dayOfMonth}_{Game1.random.Next(100, 999)}";
        string fullPayload = $"{body}%item id {dishQualifiedId} 1 %%[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QA Command Handler (vb_gc_celebrate)
    // ─────────────────────────────────────────────────────────────────────────

    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
        string? childArg = args.Length >= 2 ? args[1] : null;

        if (sub == "status")
        {
            var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
            if (profiles.Count == 0)
            {
                report = "No promoted grown children found.";
                return true;
            }

            int today = Game1.Date.TotalDays;
            var lines = new List<string> { $"Celebrations Status (Today=Y{Game1.year} {Game1.currentSeason} {Game1.dayOfMonth}, TotalDay={today}):" };
            foreach (var p in profiles)
            {
                int daysUntilDinner = p.LastDinnerInviteTotalDay > 0
                    ? Math.Max(0, DinnerCooldownDays - (today - p.LastDinnerInviteTotalDay))
                    : 0;
                string annivStr = "not married";
                if (p.IsMarried && p.PartnerMarriedOnTotalDay > 0)
                {
                    int daysMarried = Math.Max(0, today - p.PartnerMarriedOnTotalDay);
                    int nextIn = daysMarried == 0 ? 112 : (112 - (daysMarried % 112)) % 112;
                    annivStr = $"partner={p.PartnerNpcId}, marriedDays={daysMarried}, nextAnnivIn={nextIn}d, lastAnnivYear={p.LastAnniversaryLetterYear}";
                }
                lines.Add(
                    $"  - {p.DisplayName} ({p.ChildNpcId}): Birthday={p.BirthdaySeason} {p.BirthdayDay} (lastCelebratedY={p.LastBirthdayCelebratedYear}) | " +
                    $"Dinner=[BigCottage={p.BigCottageUpgraded}, scheduledDay={p.DinnerScheduledTotalDay}, lastInviteDay={p.LastDinnerInviteTotalDay}, cooldown={daysUntilDinner}d] | " +
                    $"Anniversary=[{annivStr}]");
            }
            report = string.Join("\n", lines);
            return true;
        }

        var profile = GrownChildIndependenceService.ResolveTargetProfile(childArg);
        if (profile == null)
        {
            report = "No promoted grown child found.";
            return false;
        }

        switch (sub)
        {
            case "birthday":
                ExecuteLiveBirthdayCelebration(profile, Game1.player, isQa: true);
                report = $"Triggered live birthday celebration for '{profile.DisplayName}' ({profile.ChildNpcId}).";
                return true;

            case "dinner":
                if (!HasDinnerReadyHome(profile))
                {
                    report = $"'{profile.DisplayName}' does not have a Big Cottage (FarmHouse1) yet. Run 'vb_gc_economy upgrade_now' first.";
                    return false;
                }
                ShowDinnerInviteDialogue(profile, Game1.player);
                report = $"Opened Big Cottage dinner invitation dialogue for '{profile.DisplayName}'.";
                return true;

            case "dinner_now":
                if (!HasDinnerReadyHome(profile) || string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
                {
                    report = $"'{profile.DisplayName}' does not have a Big Cottage (FarmHouse1) yet. Run 'vb_gc_economy upgrade_now' first.";
                    return false;
                }
                var targetLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
                if (targetLoc == null)
                {
                    report = $"Could not resolve Big Cottage interior location '{profile.AssignedCottageIndoorsName}'.";
                    return false;
                }
                _dinnerSceneTriggeredToday.Remove(profile.ChildNpcId);
                profile.DinnerScheduledTotalDay = Game1.Date.TotalDays;
                if (Game1.currentLocation != null
                    && string.Equals(Game1.currentLocation.NameOrUniqueName, targetLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                {
                    ExecuteBigCottageDinnerScene(profile, Game1.player, targetLoc, isQa: true);
                    report = $"Triggered Big Cottage dinner scene for '{profile.DisplayName}' in '{targetLoc.NameOrUniqueName}'.";
                    return true;
                }
                // Player is outside FarmHouse1: warp cleanly inside and arm the dinner scene right after the warp fade!
                Point entryTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(targetLoc);
                int warpX = entryTile != Point.Zero ? entryTile.X : 3;
                int warpY = entryTile != Point.Zero ? Math.Max(2, entryTile.Y - 1) : 9;
                _pendingWarpDinnerChildId = profile.ChildNpcId;
                _pendingWarpDinnerEarliestTick = ModEntry.CurrentTick + WarpDinnerDelayTicks;
                Game1.warpFarmer(targetLoc.NameOrUniqueName, warpX, warpY, 0);
                report = $"Warping into '{targetLoc.NameOrUniqueName}' to play Big Cottage dinner scene for '{profile.DisplayName}'.";
                return true;

            case "anniversary":
                if (!Context.IsMainPlayer)
                {
                    report = "vb_gc_celebrate anniversary runs on the Host.";
                    return false;
                }
                if (!profile.IsMarried || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                {
                    report = $"'{profile.DisplayName}' is not married yet. Run 'vb_gc_marriage marry_now' first.";
                    return false;
                }
                int years = profile.PartnerMarriedOnTotalDay > 0
                    ? Math.Max(1, (Game1.Date.TotalDays - profile.PartnerMarriedOnTotalDay) / 112)
                    : 1;
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                return SendAnniversaryLetter(profile, owner, years, deliverTodayNow: true, out report);

            default:
                report = "Usage: vb_gc_celebrate <status|birthday|dinner|dinner_now|anniversary> [childNpcId]";
                return false;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Private Utilities
    // ─────────────────────────────────────────────────────────────────────────

    private static bool IsLocalPlayerOwner(GrownChildProfile profile)
    {
        if (Game1.player == null)
            return false;
        return profile.OwnerFarmerId == Game1.player.UniqueMultiplayerID
            || (!Game1.IsMultiplayer && Context.IsMainPlayer);
    }

    private static bool IsQuietMoment(Farmer player)
    {
        return !Game1.eventUp
            && !Game1.dialogueUp
            && Game1.activeClickableMenu == null
            && !Game1.fadeToBlack
            && !Game1.globalFade
            && !Game1.paused
            && Game1.currentMinigame == null
            && Game1.chatBox?.isActive() != true
            && !player.isEating
            && player.itemToEat == null
            && !player.UsingTool
            && player.CanMove
            && !player.isRidingHorse()
            && Game1.currentLocation != null
            && Game1.currentLocation.afterQuestion == null;
    }

    private static bool IsBirthdayMatch(GrownChildProfile profile, string season, int day)
    {
        return string.Equals(NormalizeSeason(profile.BirthdaySeason), season, StringComparison.OrdinalIgnoreCase)
            && Math.Clamp(profile.BirthdayDay, 1, 28) == day;
    }

    private static string NormalizeSeason(string? season)
    {
        string s = (season ?? "spring").Trim().ToLowerInvariant();
        return s is "spring" or "summer" or "fall" or "winter" ? s : "spring";
    }

    private static void ResolveYesterdayDate(string season, int day, int year, out string ySeason, out int yDay, out int yYear)
    {
        if (day > 1)
        {
            ySeason = season;
            yDay = day - 1;
            yYear = year;
            return;
        }

        yDay = 28;
        switch (season)
        {
            case "summer":
                ySeason = "spring";
                yYear = year;
                break;
            case "fall":
                ySeason = "summer";
                yYear = year;
                break;
            case "winter":
                ySeason = "fall";
                yYear = year;
                break;
            default:
                ySeason = "winter";
                yYear = year - 1;
                break;
        }
    }

    private static string ResolvePartnerDisplayName(GrownChildProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return string.Empty;
        var npc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        return npc?.displayName ?? profile.PartnerNpcId;
    }

    private static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Child";
        return new string(raw.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
    }

    private static void BroadcastFestiveParticles(GameLocation loc, Vector2 npcPosition)
    {
        try
        {
            Vector2 basePos = npcPosition + new Vector2(0f, -64f);
            var sprites = new[]
            {
                new TemporaryAnimatedSprite(
                    "LooseSprites\\Cursors",
                    new Rectangle(211, 428, 7, 6),
                    950f,
                    1,
                    0,
                    basePos + new Vector2(-12f, -4f),
                    flicker: false,
                    flipped: false,
                    layerDepth: 1f,
                    alphaFade: 0.015f,
                    color: Color.White,
                    scale: 3.5f,
                    scaleChange: 0f,
                    rotation: 0f,
                    rotationChange: 0f)
                {
                    motion = new Vector2(-0.25f, -0.7f),
                    acceleration = new Vector2(0f, -0.01f)
                },
                new TemporaryAnimatedSprite(
                    "LooseSprites\\Cursors",
                    new Rectangle(346, 400, 8, 8),
                    850f,
                    1,
                    0,
                    basePos + new Vector2(18f, -12f),
                    flicker: false,
                    flipped: false,
                    layerDepth: 1f,
                    alphaFade: 0.015f,
                    color: Color.Gold,
                    scale: 3.2f,
                    scaleChange: 0f,
                    rotation: 0f,
                    rotationChange: 0.04f)
                {
                    motion = new Vector2(0.3f, -0.8f),
                    acceleration = new Vector2(0f, -0.01f)
                },
                new TemporaryAnimatedSprite(
                    "LooseSprites\\Cursors",
                    new Rectangle(346, 392, 8, 8),
                    900f,
                    1,
                    0,
                    basePos + new Vector2(-22f, -18f),
                    flicker: false,
                    flipped: false,
                    layerDepth: 1f,
                    alphaFade: 0.015f,
                    color: Color.HotPink,
                    scale: 2.8f,
                    scaleChange: 0f,
                    rotation: 0f,
                    rotationChange: -0.04f)
                {
                    motion = new Vector2(-0.32f, -0.75f),
                    acceleration = new Vector2(0f, -0.01f)
                }
            };

            Game1.Multiplayer.broadcastSprites(loc, sprites);
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("Celebrations", swallowedEx); }
    }
}
