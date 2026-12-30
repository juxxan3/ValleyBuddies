using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Pathfinding;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.4.0 Save-Safe Grown Child Courtship, Weekly Helping Visits, Blessing Prompt, Wedding & Married Life Service:
/// - Universal partner selection across Vanilla, SVE, East Scarp, and any third-party expansion mods (never modifies Data/Characters).
/// - Strictly excludes player spouses, boyfriends/girlfriends, fiances, roommates, children, and already-paired NPCs.
/// - Respects partner's 11:00-18:00 vanilla/mod work & shop schedule so clinic/saloon/shops never break.
/// - Evacuates partner from bed and restores followSchedule/ignoreScheduleToday flags on save for 100% uninstall safety.
/// - 0 Harmony patches, 0 Game1.ticks (unified ModEntry.CurrentTick), 0 Pathfinding.cs edits.
/// </summary>
public sealed partial class GrownChildMarriageService
{
    public static GrownChildMarriageService Instance { get; } = new();

    private const ulong AnnouncementDelayTicks = 155UL;
    private const ulong WeddingCutsceneDelayTicks = 105UL;
    private const ulong PartnerTickInterval = 15UL;

    private readonly HashSet<string> _activeVisitChildrenToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _completedVisitChildrenToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _triggeredVisitBanterToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _marriedHelpDoneToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _partnerWateredRealCropToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _partnerReleasedAfternoonToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _partnerReturnedEveningToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _partnerSentToBedTonight = new(StringComparer.OrdinalIgnoreCase);
    // v9.5.0 (M-05): partners whose walked bed entry failed tonight fall back to resting beside the bed
    private readonly HashSet<string> _partnerBedEntryFallbackTonight = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _partnerWateredCountToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerNextStepTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _qaVisitKeepUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Vector2> _partnerLastTile = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _partnerStuckTicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _lastCoupleEmoteTick = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>v9.3.13 Child tile the partner's current follow walk was planned toward (re-plan only when it moves > 2 tiles).</summary>
    private readonly Dictionary<string, Point> _partnerFollowChildAnchor = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _partnerBreakfastPhase = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerCookUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _partnerIndoorTaskStartedTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Vector2> _partnerIndoorLastTile = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _partnerIndoorStuckTicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _partnerDinnerDoneToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _partnerEveningCareDoneToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string PartnerNpcId, string CottageName, Vector2 SavedTile)> _partnersWarpedOutForSave = new();

    private bool _pendingAnnounceArmed;
    private ulong _announceEarliestTick;
    private string? _pendingAnnounceChildId;
    private bool _announceShownToday;

    private bool _pendingWeddingArmed;
    private ulong _weddingEarliestTick;
    private string? _pendingWeddingChildId;
    private bool _weddingShownToday;

    private GrownChildMarriageService() { }

    public static bool IsMarriageEnabled()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableGrownChildMarriage != false;
    }

    public static bool HasMarriageReadyHome(GrownChildProfile? profile)
    {
        return profile != null
            && profile.IsIndependent
            && (profile.BigCottageUpgraded || profile.Territory?.UsesExistingHouse == true);
    }

    private static bool IsQuietLocationForProfile(GameLocation? loc, GrownChildProfile? profile)
    {
        if (loc == null)
            return false;
        if (loc is Farm or FarmHouse or DecoratableLocation)
            return true;
        if (profile != null)
        {
            string locName = loc.NameOrUniqueName ?? string.Empty;
            if (string.Equals(locName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && string.Equals(locName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public void OnDayStarted()
    {
        ClearDailyMemory();

        if (!Context.IsWorldReady || !IsMarriageEnabled())
            return;

        if (Context.IsMainPlayer)
        {
            foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (profile == null || !profile.IsIndependent)
                    continue;

                // Validate existing partner is still available (e.g., player didn't just date/marry them)
                if (!string.IsNullOrWhiteSpace(profile.PartnerNpcId) && profile.CourtshipStage < 4)
                {
                    var pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                    if (pNpc == null || IsInRelationshipWithAnyFarmer(pNpc))
                    {
                        profile.PartnerNpcId = string.Empty;
                        profile.CourtshipStage = 0;
                        profile.CourtshipVisitsCompleted = 0;
                        profile.LastCourtshipVisitTotalDay = 0;
                        profile.CourtshipStartsOn = 0;
                        profile.WeddingScheduledTotalDay = 0;
                        profile.MarriageDeferredUntilTotalDay = 0;
                        profile.WeddingCutscenePlayed = false;
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    }
                }

                // Auto-start surprise courtship once child has a marriage-ready home (Big Cottage or existing IslandFarmHouse)
                if (profile.CourtshipStage == 0 && !profile.MarriageDeclined && HasMarriageReadyHome(profile) && IsTimeToMeet(profile))
                {
                    var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                    TrySelectSurprisePartner(profile, owner, out _);
                }

                // Morning home spawn for married partner (06:00-07:30 inside child's cottage)
                if (profile.IsMarried && !Utility.isFestivalDay() && !Game1.weddingToday)
                {
                    PlaceMarriedPartnerInCottageForMorning(profile);
                }
            }
        }

        if (Context.IsMainPlayer)
        {
            GrownChildRegistryService.Instance.ReapplyAllMarriedPartnerSocialStates();
        }

        ArmWeddingOrAnnouncementIfEligible();
    }

    public void OnSaveLoaded()
    {
        ClearDailyMemory();
        if (Context.IsWorldReady && IsMarriageEnabled())
        {
            GrownChildRegistryService.Instance.ReapplyAllMarriedPartnerSocialStates();
        }
    }

    public void OnReturnedToTitle()
    {
        ClearDailyMemory();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableGrownChildMarriage)
        {
            if (Context.IsWorldReady && Context.IsMainPlayer)
            {
                var reg = GrownChildRegistryService.Instance;
                reg.RestoreAllPartnerDatableFlagsBeforeSave();
                foreach (var profile in reg.GetAllProfiles())
                {
                    if (profile == null || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                        continue;
                    var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                    if (partner != null)
                        ReleasePartnerBackToValleySchedule(partner);
                }
            }
            GrownChildRegistryService.Instance.InvalidateAllGrownChildAssets();
            ClearDailyMemory();
        }
    }

    /// <summary>
    /// Called on OnSaving: restores vanilla/mod schedule flags for every partner NPC and warps any partner
    /// currently inside a custom Child Cottage out to their vanilla DefaultMap so uninstalling Valley Buddies
    /// never leaves a villager serialized inside a missing custom building.
    /// </summary>
    public void RestoreAllPartnerScheduleFlagsBeforeSave()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        _partnersWarpedOutForSave.Clear();
        var reg = GrownChildRegistryService.Instance;
        reg.RestoreAllPartnerDatableFlagsBeforeSave();

        foreach (var profile in reg.GetAllProfiles())
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                continue;
            var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
            if (partner == null)
                continue;

            partner.ignoreScheduleToday = false;
            partner.followSchedule = true;

            // v8.4.0 Generic existing homes (possibly provided by another content pack) are treated like cottages for
            // uninstall-safe serialization; the vanilla IslandFarmHouse keeps its previous behavior.
            bool inGenericExistingHome = partner.currentLocation != null
                && profile.Territory?.UsesExistingHouse == true
                && !string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase)
                && string.Equals(partner.currentLocation.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase);
            // v13.2.0 The shop is a building of this mod too: nobody is saved inside it, and they wake up at home
            bool isInShop = Storefront.ShopHouse.Is(partner.currentLocation);
            if (partner.currentLocation != null && (reg.IsChildCottageLocation(partner.currentLocation) || inGenericExistingHome || isInShop))
            {
                string prevCottage = isInShop ? profile.AssignedCottageIndoorsName ?? string.Empty : partner.currentLocation.NameOrUniqueName;
                Vector2 prevTile = isInShop ? Vector2.One : partner.Tile;
                string safeMap = !string.IsNullOrWhiteSpace(partner.DefaultMap) && Game1.getLocationFromName(partner.DefaultMap) != null
                    ? partner.DefaultMap
                    : "BusStop";
                Vector2 safeTile = safeMap == partner.DefaultMap && partner.DefaultPosition != Vector2.Zero
                    ? partner.DefaultPosition / 64f
                    : new Vector2(12, 10);

                _partnersWarpedOutForSave.Add((partner.Name, prevCottage, prevTile));
                partner.controller = null;
                partner.temporaryController = null;
                partner.Halt();
                Game1.warpCharacter(partner, safeMap, safeTile);
            }
        }
    }

    /// <summary>
    /// Called on OnSaved: if the save session continues, restores partners who were temporarily warped
    /// out of custom child cottages for uninstall-safe XML serialization.
    /// </summary>
    public void OnSaved()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            _partnersWarpedOutForSave.Clear();
            return;
        }

        if (!IsMarriageEnabled() || Utility.isFestivalDay() || Game1.weddingToday)
        {
            _partnersWarpedOutForSave.Clear();
            if (IsMarriageEnabled())
                GrownChildRegistryService.Instance.ReapplyAllMarriedPartnerSocialStates();
            return;
        }

        foreach (var (partnerId, cottageName, savedTile) in _partnersWarpedOutForSave)
        {
            var partner = Game1.getCharacterFromName(partnerId, mustBeVillager: false);
            var cottageLoc = Game1.getLocationFromName(cottageName);
            if (partner == null || cottageLoc == null || IsInRelationshipWithAnyFarmer(partner))
                continue;

            LockPartnerToChildHousehold(partner);
            partner.controller = null;
            partner.Halt();
            Vector2 restoreTile = savedTile;
            if (!cottageLoc.IsOutdoors)
            {
                var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(cottageLoc);
                if (indoorReach.Count > 0 && !indoorReach.Contains(savedTile.ToPoint()))
                {
                    Point safeIndoor = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, savedTile.ToPoint());
                    if (safeIndoor != Point.Zero)
                        restoreTile = safeIndoor.ToVector2();
                }
            }
            Game1.warpCharacter(partner, cottageName, restoreTile);
        }

        _partnersWarpedOutForSave.Clear();
        GrownChildRegistryService.Instance.ReapplyAllMarriedPartnerSocialStates();
    }

    private void ClearDailyMemory()
    {
        ForgetShopDay();
        _activeVisitChildrenToday.Clear();
        _completedVisitChildrenToday.Clear();
        _triggeredVisitBanterToday.Clear();
        _marriedHelpDoneToday.Clear();
        _partnerWateredRealCropToday.Clear();
        _partnerReleasedAfternoonToday.Clear();
        _partnerReturnedEveningToday.Clear();
        _partnerSentToBedTonight.Clear();
        _partnerBedEntryFallbackTonight.Clear();
        _partnerWateredCountToday.Clear();
        _partnerNextStepTick.Clear();
        _qaVisitKeepUntilTick.Clear();
        _partnerLastTile.Clear();
        _partnerStuckTicks.Clear();
        _lastCoupleEmoteTick.Clear();
        _partnerFollowChildAnchor.Clear();
        _partnerBreakfastPhase.Clear();
        _partnerCookUntilTick.Clear();
        _partnerIndoorTaskStartedTick.Clear();
        _partnerIndoorLastTile.Clear();
        _partnerIndoorStuckTicks.Clear();
        _partnerDinnerDoneToday.Clear();
        _partnerEveningCareDoneToday.Clear();
        _partnersWarpedOutForSave.Clear();
        _pendingAnnounceArmed = false;
        _announceEarliestTick = 0UL;
        _pendingAnnounceChildId = null;
        _announceShownToday = false;
        _pendingWeddingArmed = false;
        _weddingEarliestTick = 0UL;
        _pendingWeddingChildId = null;
        _weddingShownToday = false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2.1 Universal Smart Partner Selection (Vanilla + SVE + third-party expansion mods)
    // ─────────────────────────────────────────────────────────────────────────

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || Game1.player == null || !IsMarriageEnabled())
            return;

        // 0. Demolition Safety: while Robin's CarpenterMenu is open, proactively evacuate any partner/child
        //    from inside Child Cottages so demolishing a cottage NEVER deletes an NPC from Game1.locations!
        if (Context.IsMainPlayer && gameTick % 15 == 0 && Game1.activeClickableMenu is StardewValley.Menus.CarpenterMenu)
        {
            EvacuateCottageResidentsForCarpenterMenu();
            return;
        }

        // 0B. Periodic live re-arm so newly eligible weddings/announcements don't miss the morning check
        if (gameTick % 120 == 0 && ((!_pendingWeddingArmed && !_weddingShownToday) || (!_pendingAnnounceArmed && !_announceShownToday)))
        {
            ArmWeddingOrAnnouncementIfEligible();
        }

        // 1. Local UI quiet-moment checks (Wedding Cutscene & Blessing Announcement)
        if (!Game1.eventUp && !Game1.dialogueUp && Game1.activeClickableMenu == null
            && !Game1.fadeToBlack && !Game1.globalFade && !Game1.paused && Game1.currentMinigame == null
            && Game1.chatBox?.isActive() != true
            && !Game1.player.isEating && Game1.player.itemToEat == null
            && !Game1.player.UsingTool && Game1.player.CanMove && !Game1.player.isRidingHorse())
        {
            if (_pendingWeddingArmed && !_weddingShownToday && gameTick >= _weddingEarliestTick)
            {
                if (!string.IsNullOrWhiteSpace(_pendingWeddingChildId)
                    && GrownChildRegistryService.Instance.TryGetProfile(_pendingWeddingChildId, out var wedProf)
                    && wedProf != null
                    && IsReadyForWeddingCutscene(wedProf))
                {
                    if (IsQuietLocationForProfile(Game1.currentLocation, wedProf) && Game1.currentLocation.afterQuestion == null)
                    {
                        _pendingWeddingArmed = false;
                        _weddingShownToday = true;
                        OpenWeddingCutscene(wedProf, Game1.player);
                        return;
                    }
                }
                else
                {
                    _pendingWeddingArmed = false;
                }
            }

            if (_pendingAnnounceArmed && !_announceShownToday && gameTick >= _announceEarliestTick
                && !GrownChildApproachService.Instance.HasActiveApproach)
            {
                if (!string.IsNullOrWhiteSpace(_pendingAnnounceChildId)
                    && GrownChildRegistryService.Instance.TryGetProfile(_pendingAnnounceChildId, out var annProf)
                    && annProf != null
                    && IsEligibleForBlessingAnnouncement(annProf))
                {
                    if (IsQuietLocationForProfile(Game1.currentLocation, annProf) && Game1.currentLocation.afterQuestion == null)
                    {
                        _pendingAnnounceArmed = false;
                        var localFarmer = Game1.player;
                        GrownChildApproachService.Instance.RequestApproachAndSpeak(
                            annProf,
                            localFarmer,
                            onArrived: () =>
                            {
                                if (!Context.IsWorldReady || _announceShownToday || !IsEligibleForBlessingAnnouncement(annProf))
                                    return;
                                _announceShownToday = true;
                                ShowMarriageAnnouncementDialogue(annProf, localFarmer);
                            },
                            onCancelled: () =>
                            {
                                if (!_announceShownToday)
                                {
                                    _pendingAnnounceArmed = true;
                                    _announceEarliestTick = ModEntry.CurrentTick + 90UL;
                                }
                            });
                        return;
                    }
                }
                else
                {
                    _pendingAnnounceArmed = false;
                }
            }
        }

        if (!Context.IsMainPlayer || Game1.eventUp || Utility.isFestivalDay() || Game1.weddingToday)
            return;

        if (gameTick % PartnerTickInterval != 0)
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                continue;

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc == null)
                continue;

            var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (partner == null || partner.IsInvisible || childNpc == null || childNpc.IsInvisible)
                continue;
            if (IsInRelationshipWithAnyFarmer(partner))
                continue;

            // Yield 100% if player recruited either partner or child as a companion
            if (GrownChildControlArbiter.GetActiveOwner(partner.Name) == ChildControlOwner.CompanionOrJob)
                continue;
            // v9.5.0: the partner is posing in the season's end family portrait
            if (GrownChildFamilyPortraitService.Instance.IsNpcInPortrait(partner.Name))
                continue;

            if (profile.CourtshipStage == 1)
            {
                TickWeeklyCourtshipVisit(terrLoc, childNpc, partner, profile, gameTick);
            }
            else if (profile.CourtshipStage >= 4)
            {
                TickMarriedPartnerDailyLife(terrLoc, childNpc, partner, profile, gameTick);
            }
        }
    }

    /// <summary>
    /// Clears all vanilla/mod schedule controllers on a partner NPC so Stardew Valley cannot pull them
    /// back to their old house during courtship visits or married cohabitation inside the Big Cottage.
    /// </summary>
    public static void LockPartnerToChildHousehold(NPC? partner)
    {
        if (partner == null)
            return;

        partner.Schedule?.Clear();
        partner.queuedSchedulePaths.Clear();
        partner.DirectionsToNewLocation = null;
        partner.followSchedule = false;
        partner.ignoreScheduleToday = true;
        partner.controller = null;
        partner.temporaryController = null;
        // v10.0.0: a partner who walked a real valley schedule today (the doctor coming back from the clinic) keeps the
        // "walks through anything" flag of that walk. Left on, the next step indoors went straight through the cottage wall
        // and out of the map, over and over. Back at home they walk like everybody else.
        partner.isCharging = false;
    }

    /// <summary>
    /// Cleanly releases a partner NPC from Farm / Child Cottage back to their real vanilla/mod valley schedule
    /// with 0 SpaceCore pathfinding warnings so clinics, shops, saloons, and modded schedules resume smoothly.
    /// </summary>
    /// <param name="requireUnobserved">
    /// v9.5.0 (M-07): routine releases pass true, so the remote hop off the farm / cottage (and the jump to the active
    /// schedule block) only happens when no online farmer is on the source or destination map. Returns false, with
    /// nothing changed, when the release must wait. Divorce / QA / save paths keep the immediate release.
    /// </param>
    internal static bool ReleasePartnerBackToValleySchedule(NPC partner, bool requireUnobserved = false)
    {
        if (partner == null)
            return false;

        string curLocName = partner.currentLocation?.NameOrUniqueName ?? string.Empty;
        bool onFarmOrCottage = partner.currentLocation is Farm
            || GrownChildRegistryService.Instance.IsChildCottageLocation(partner.currentLocation)
            || (!string.IsNullOrWhiteSpace(curLocName) && GrownChildRegistryService.Instance.GetAllProfiles().Any(p =>
                p != null && (
                    string.Equals(p.EffectiveTerritoryLocationName, curLocName, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(p.AssignedCottageIndoorsName)
                        && string.Equals(p.AssignedCottageIndoorsName, curLocName, StringComparison.OrdinalIgnoreCase)))));

        if (requireUnobserved && onFarmOrCottage)
        {
            string checkDefaultMap = !string.IsNullOrWhiteSpace(partner.DefaultMap) && Game1.getLocationFromName(partner.DefaultMap) != null
                ? partner.DefaultMap
                : "BusStop";
            if (!GrownChildTerritoryHelper.IsWarpUnobserved(partner.currentLocation, Game1.getLocationFromName(checkDefaultMap)))
                return false;
        }

        partner.controller = null;
        partner.temporaryController = null;
        partner.Halt();
        partner.ignoreScheduleToday = false;
        partner.followSchedule = true;

        if (onFarmOrCottage)
        {
            string safeDefaultMap = !string.IsNullOrWhiteSpace(partner.DefaultMap)
                && Game1.getLocationFromName(partner.DefaultMap) != null
                ? partner.DefaultMap
                : "BusStop";
            Vector2 safeDefaultTile = safeDefaultMap == partner.DefaultMap && partner.DefaultPosition != Vector2.Zero
                ? partner.DefaultPosition / 64f
                : new Vector2(12, 10);
            Game1.warpCharacter(partner, safeDefaultMap, safeDefaultTile);
        }

        try { partner.TryLoadSchedule(); }
        catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Marriage] Schedule reload skipped for '{partner.Name}': {ex.Message}", LogLevel.Trace); }

        // Resolve active schedule block <= Game1.timeOfDay and place cleanly in the target valley location
        try
        {
            if (partner.Schedule != null && partner.Schedule.Count > 0)
            {
                SchedulePathDescription? activeBlock = null;
                int bestTime = -1;
                foreach (var kv in partner.Schedule)
                {
                    if (kv.Key <= Game1.timeOfDay && kv.Key > bestTime && kv.Value != null)
                    {
                        bestTime = kv.Key;
                        activeBlock = kv.Value;
                    }
                }

                if (activeBlock != null && !string.IsNullOrWhiteSpace(activeBlock.targetLocationName))
                {
                    var destLoc = Game1.getLocationFromName(activeBlock.targetLocationName);
                    // v9.5.0 (M-07): a watched source or destination keeps the partner where it is; vanilla checkSchedule walks it on
                    if (destLoc != null
                        && (!requireUnobserved || GrownChildTerritoryHelper.IsWarpUnobserved(partner.currentLocation, destLoc)))
                    {
                        Point tile = activeBlock.targetTile;
                        if (!destLoc.isTileOnMap(tile.ToVector2()))
                            tile = new Point(Math.Max(2, destLoc.map.Layers[0].LayerWidth / 2), Math.Max(2, destLoc.map.Layers[0].LayerHeight / 2));

                        Game1.warpCharacter(partner, destLoc.NameOrUniqueName, tile.ToVector2());
                        partner.faceDirection(Math.Clamp(activeBlock.facingDirection, 0, 3));
                    }
                }
            }

            partner.checkSchedule(Game1.timeOfDay);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Marriage] Valley schedule placement skipped for '{partner.Name}': {ex.Message}", LogLevel.Trace);
        }
        return true;
    }

    private static void EvacuateCottageResidentsForCarpenterMenu()
    {
        var reg = GrownChildRegistryService.Instance;
        foreach (var profile in reg.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent)
                continue;

            if (!string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            {
                var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                if (partner?.currentLocation != null && (reg.IsChildCottageLocation(partner.currentLocation) || Storefront.ShopHouse.Is(partner.currentLocation)))
                {
                    ReleasePartnerBackToValleySchedule(partner);
                }
            }

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) ?? Game1.getFarm();
            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (childNpc?.currentLocation != null && (reg.IsChildCottageLocation(childNpc.currentLocation) || Storefront.ShopHouse.Is(childNpc.currentLocation)) && terrLoc != null)
            {
                var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                Point porch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, terrLoc)
                    ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                    : Point.Zero;
                if (porch == Point.Zero || (reachable.Count > 0 && !reachable.Contains(porch)))
                {
                    Point seed = GrownChildTerritoryHelper.ResolveReachabilitySeedTile(terrLoc, profile);
                    if (seed != Point.Zero)
                        porch = seed;
                }
                if (porch == Point.Zero)
                {
                    int w = terrLoc.map?.Layers?.Count > 0 ? terrLoc.map.Layers[0].LayerWidth : 80;
                    int h = terrLoc.map?.Layers?.Count > 0 ? terrLoc.map.Layers[0].LayerHeight : 65;
                    porch = terrLoc is Farm ? new Point(64, 17) : new Point(Math.Max(2, w / 2), Math.Max(2, h / 2));
                }
                Point safeStand = FindViewportFreeStandTile(terrLoc, porch, porch, childNpc, maxRadius: 4, reachable: reachable.Count > 0 ? reachable : null);
                if (safeStand == Point.Zero)
                    safeStand = porch;
                childNpc.controller = null;
                childNpc.temporaryController = null;
                childNpc.Halt();
                Game1.warpCharacter(childNpc, terrLoc.NameOrUniqueName, safeStand.ToVector2());
            }
        }
    }

    internal static Point FindViewportFreeStandTile(
        GameLocation? loc,
        Point targetTile,
        Point fromTile,
        NPC? npc,
        int maxRadius = 2,
        HashSet<Point>? reachable = null)
    {
        if (loc == null)
            return Point.Zero;
        if ((reachable == null || reachable.Contains(targetTile))
            && GrownChildMiniFarmService.IsLocationTileStaticPassable(loc, targetTile.X, targetTile.Y, npc, allowFarmGrassAndFlatDirt: true))
            return targetTile;

        Point best = Point.Zero;
        int bestDistSq = int.MaxValue;
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    int nx = targetTile.X + dx;
                    int ny = targetTile.Y + dy;
                    if (reachable != null && !reachable.Contains(new Point(nx, ny)))
                        continue;
                    if (!GrownChildMiniFarmService.IsLocationTileStaticPassable(loc, nx, ny, npc, allowFarmGrassAndFlatDirt: true))
                        continue;
                    int dSq = (nx - fromTile.X) * (nx - fromTile.X) + (ny - fromTile.Y) * (ny - fromTile.Y);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        best = new Point(nx, ny);
                    }
                }
            }
            if (best != Point.Zero)
                return best;
        }
        return Point.Zero;
    }

    private void ClearDailyMemoryForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        ForgetShopDay(childNpcId);
        _activeVisitChildrenToday.Remove(childNpcId);
        _completedVisitChildrenToday.Remove(childNpcId);
        _triggeredVisitBanterToday.Remove(childNpcId);
        _marriedHelpDoneToday.Remove(childNpcId);
        _partnerWateredRealCropToday.Remove(childNpcId);
        _partnerReleasedAfternoonToday.Remove(childNpcId);
        _partnerReturnedEveningToday.Remove(childNpcId);
        _partnerSentToBedTonight.Remove(childNpcId);
        _partnerBedEntryFallbackTonight.Remove(childNpcId);
        _partnerWateredCountToday.Remove(childNpcId);
        _partnerNextStepTick.Remove(childNpcId);
        _qaVisitKeepUntilTick.Remove(childNpcId);
        _partnerLastTile.Remove(childNpcId);
        _partnerStuckTicks.Remove(childNpcId);
        _lastCoupleEmoteTick.Remove(childNpcId);
        _partnerFollowChildAnchor.Remove(childNpcId);
        _partnerBreakfastPhase.Remove(childNpcId);
        _partnerCookUntilTick.Remove(childNpcId);
        _partnerDinnerDoneToday.Remove(childNpcId);
        _partnerEveningCareDoneToday.Remove(childNpcId);
        // v9.0.0 Divorce / QA revert: drop the partner's zone-clearing order, reservation and counters too
        GrownChildTerritoryWorkDirector.Instance.ClearPartnerZoneStateForChild(childNpcId, resetDailyCount: true);

        string breakfastPrefix = $"breakfast:{childNpcId}:";
        string dinnerKey = $"dinner:{childNpcId}";
        string potPrefix = $"pot:{childNpcId}:";
        string bedKey = $"bed:{childNpcId}";
        foreach (string k in _partnerIndoorTaskStartedTick.Keys.ToList())
        {
            if (k.StartsWith(breakfastPrefix, StringComparison.OrdinalIgnoreCase)
                || k.StartsWith(potPrefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, dinnerKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, bedKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, $"bedentry:{childNpcId}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, $"doorin:{childNpcId}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, $"doorout:{childNpcId}", StringComparison.OrdinalIgnoreCase))
            {
                ResetIndoorPartnerTaskTimer(k);
            }
        }

        if (string.Equals(_pendingAnnounceChildId, childNpcId, StringComparison.OrdinalIgnoreCase))
        {
            _pendingAnnounceArmed = false;
            _announceEarliestTick = 0UL;
            _pendingAnnounceChildId = null;
        }
        if (string.Equals(_pendingWeddingChildId, childNpcId, StringComparison.OrdinalIgnoreCase))
        {
            _pendingWeddingArmed = false;
            _weddingEarliestTick = 0UL;
            _pendingWeddingChildId = null;
        }
    }

    private static void ShowResponse(NPC? npc, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        if (npc != null)
        {
            try
            {
                Game1.DrawDialogue(new Dialogue(npc, null, $"{text}$h"));
                return;
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Marriage] Dialogue box skipped for '{npc.Name}', using HUD message: {ex.Message}", LogLevel.Trace);
            }
        }

        Game1.addHUDMessage(new Utilities.HudNotice(text, HUDMessage.newQuest_type));
    }
}
