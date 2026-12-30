using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Characters;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMarriageService
{
    public static bool IsInRelationshipWithAnyFarmer(NPC? npc)
    {
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name))
            return false;

        foreach (var f in Game1.getAllFarmers())
        {
            if (f == null) continue;
            if (!string.IsNullOrWhiteSpace(f.spouse)
                && string.Equals(f.spouse, npc.Name, StringComparison.OrdinalIgnoreCase))
                return true;

            if (f.friendshipData != null && f.friendshipData.TryGetValue(npc.Name, out var fs) && fs != null)
            {
                if (fs.IsMarried() || fs.IsDating() || fs.IsEngaged() || fs.IsRoommate())
                    return true;
            }
        }

        return false;
    }

    public static bool IsEligibleSurprisePartnerCandidate(NPC? npc, GrownChildProfile forProfile)
    {
        if (npc == null || forProfile == null)
            return false;
        if (npc.GetType() != typeof(NPC) || !npc.IsVillager || !npc.CanSocialize || npc.IsInvisible || npc.currentLocation == null)
            return false;
        if (npc.Age == NPC.child)
            return false;

        CharacterData? data = null;
        try { data = npc.GetData(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Courtship", swallowedEx); }
        if (data == null || !data.CanBeRomanced || data.Age == NpcAge.Child)
            return false;

        // Opposite-gender partner filter (v8.5.0): Male child -> Female NPC, Female child -> Male NPC, Neutral -> any romanceable gender
        string pronouns = (forProfile.Appearance?.Pronouns ?? string.Empty).Trim();
        bool childIsNeutral = string.Equals(pronouns, "Neutral", StringComparison.OrdinalIgnoreCase);
        bool childIsMale = !childIsNeutral
            && (forProfile.Appearance?.IsMale == true || string.Equals(pronouns, "Male", StringComparison.OrdinalIgnoreCase));
        bool childIsFemale = !childIsNeutral && !childIsMale;

        if (childIsMale && (npc.Gender != Gender.Female || data.Gender != Gender.Female))
            return false;
        if (childIsFemale && (npc.Gender != Gender.Male || data.Gender != Gender.Male))
            return false;

        if (IsInRelationshipWithAnyFarmer(npc))
            return false;

        if (GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(npc))
            return false;

        // Exclude NPCs already paired with another grown child
        foreach (var other in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (other == null || string.Equals(other.ChildNpcId, forProfile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(other.PartnerNpcId)
                && string.Equals(other.PartnerNpcId, npc.Name, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public bool TrySelectSurprisePartner(GrownChildProfile profile, Farmer? owner, out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return false;
        }

        var farmer = owner ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        var allCandidates = new List<(NPC Npc, int Hearts)>();

        foreach (var npc in Utility.getAllCharacters())
        {
            if (!IsEligibleSurprisePartnerCandidate(npc, profile))
                continue;

            int hearts = farmer != null ? farmer.getFriendshipHeartLevelForNPC(npc.Name) : 0;
            allCandidates.Add((npc, hearts));
        }

        if (allCandidates.Count == 0)
        {
            report = "No eligible unmarried/non-dating romanceable villager found in the valley or installed mods.";
            return false;
        }

        // Tier 1 (Preferred): <= 3 hearts with owner
        var tier1 = allCandidates.Where(c => c.Hearts <= 3).ToList();
        // Tier 2 (Fallback): <= 6 hearts, ordered by fewest hearts first
        var tier2 = allCandidates.Where(c => c.Hearts <= 6).OrderBy(c => c.Hearts).ToList();
        // Tier 3 (Emergency fallback if player maxed friendship with everyone): fewest hearts
        var tier3 = allCandidates.OrderBy(c => c.Hearts).ToList();

        NPC chosen;
        string tierLabel;
        if (tier1.Count > 0)
        {
            chosen = tier1[Game1.random.Next(tier1.Count)].Npc;
            tierLabel = "Tier1 (<=3 hearts)";
        }
        else if (tier2.Count > 0)
        {
            int minH = tier2[0].Hearts;
            var bestBand = tier2.Where(c => c.Hearts <= minH + 1).ToList();
            chosen = bestBand[Game1.random.Next(bestBand.Count)].Npc;
            tierLabel = "Tier2 (<=6 hearts)";
        }
        else
        {
            int minH = tier3[0].Hearts;
            var bestBand = tier3.Where(c => c.Hearts <= minH + 1).ToList();
            chosen = bestBand[Game1.random.Next(bestBand.Count)].Npc;
            tierLabel = "Tier3 (lowest hearts)";
        }

        profile.PartnerNpcId = chosen.Name;
        profile.CourtshipStage = 1;
        profile.CourtshipVisitsCompleted = 0;
        profile.MarriageDeclined = false;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        report = $"Selected surprise partner '{chosen.displayName}' ({chosen.Name}) for '{profile.DisplayName}' via {tierLabel} (from {allCandidates.Count} valley/mod candidates).";
        ModEntry.ModMonitor?.Log($"[GrownChildren][Marriage] {report}", LogLevel.Info);
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2.2 - 2.5 Update Loop: Quiet-Moment Prompts, Weekly Visits & Married Life
    // ─────────────────────────────────────────────────────────────────────────

    // ─────────────────────────────────────────────────────────────
    // How long it takes: nobody gets married from one week to the next
    // ─────────────────────────────────────────────────────────────

    /// <summary>Days alone in the big house before somebody comes to visit, and from the blessing to the wedding.</summary>
    private const int AloneFor = 14, DaysToTheWedding = 7;

    /// <summary>Days after the first date before the supper with the family, and before they talk about getting married.</summary>
    internal const int AfterTheDate = 14;

    /// <summary>They see each other once a week. This is how many visits it takes before they want to get married.</summary>
    internal static int VisitsUntilBlessing => GrownChildLiveQaService.Instance.IsActive ? 1 : Math.Clamp(ModEntry.Config?.WeeksOfCourtship ?? 8, 2, 16);

    /// <summary>The first visits are only to get to know each other: the first date comes after them.</summary>
    internal static int VisitsUntilDate => Math.Max(1, VisitsUntilBlessing * 3 / 8);

    /// <summary>Whether they already are more than friends.</summary>
    internal static bool AreInLove(GrownChildProfile profile) => profile.CourtshipStage >= 2 || profile.CourtshipStage == 1 && profile.CourtshipVisitsCompleted >= VisitsUntilDate;

    /// <summary>Nobody turns up the day after the house is finished. The first morning it is written down when it can happen.</summary>
    private static bool IsTimeToMeet(GrownChildProfile profile)
    {
        if (GrownChildLiveQaService.Instance.IsActive)
            return true;
        if (profile.CourtshipStartsOn <= 0)
        {
            profile.CourtshipStartsOn = Game1.Date.TotalDays + AloneFor;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
        return Game1.Date.TotalDays >= profile.CourtshipStartsOn;
    }

    /// <summary>The first date was only some days ago: it is too soon to talk about a wedding.</summary>
    private static bool HadDateLately(GrownChildProfile profile)
    {
        var album = Childhood.ChildAlbum.Read(profile.Album);
        return !GrownChildLiveQaService.Instance.IsActive && album.Has(Childhood.ChildAlbum.Date) && Game1.Date.TotalDays < album.DayOf(Childhood.ChildAlbum.Date) + AfterTheDate;
    }

    private void TickWeeklyCourtshipVisit(GameLocation terrLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        bool isVisitWindow = Game1.timeOfDay >= 830 && Game1.timeOfDay < 1200;
        bool isActive = _activeVisitChildrenToday.Contains(profile.ChildNpcId);

        if (!isActive && !_completedVisitChildrenToday.Contains(profile.ChildNpcId) && isVisitWindow)
        {
            int dow = Game1.dayOfMonth % 7; // 3=Wed, 6=Sat
            bool dueBySchedule = (dow == 3 || dow == 6) && (Game1.Date.TotalDays - profile.LastCourtshipVisitTotalDay) >= 5;
            if (dueBySchedule)
            {
                // v9.5.0 (M-07): false while a farmer watches the partner's map or the territory; retried next tick
                isActive = BeginCourtshipVisitNow(terrLoc, childNpc, partner, profile, gameTick);
            }
        }

        if (!isActive)
            return;

        // End visit gracefully at 12:00 (unless a QA visit grace timer is still active)
        bool qaKeepActive = _qaVisitKeepUntilTick.TryGetValue(profile.ChildNpcId, out ulong keepUntil) && gameTick < keepUntil;
        if (Game1.timeOfDay >= 1200 && !qaKeepActive && FinishCourtshipVisit(partner, profile))
            return;

        // Physical helping action in child's territory + partner follows child closely when not busy helping
        if (ReferenceEquals(partner.currentLocation, terrLoc))
        {
            if (GrownChildTerritoryHelper.TryRescueNpcIfOffReachableArea(terrLoc, partner, profile, "partner:courtship"))
                return;

            bool busyHelping = TickPartnerFarmHelpStep(terrLoc, partner, profile, isMarried: false, gameTick);
            if (!busyHelping)
            {
                TickPartnerFollowChild(terrLoc, childNpc, partner, profile, gameTick);
            }

            // Trigger sweet courtship banter when child & partner are near each other and player is in territory
            if (!_triggeredVisitBanterToday.Contains(profile.ChildNpcId)
                && ReferenceEquals(childNpc.currentLocation, terrLoc)
                && Vector2.Distance(partner.Tile, childNpc.Tile) <= 9f
                && Game1.getOnlineFarmers().Any(f => ReferenceEquals(f?.currentLocation, terrLoc)))
            {
                _triggeredVisitBanterToday.Add(profile.ChildNpcId);
                AmbientTownBanterService.Instance.TryTriggerCourtshipOrMarriedBanter(profile, childNpc, partner, isMarried: false, gameTick);
            }
        }
        else if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            && ((childNpc.currentLocation != null && string.Equals(childNpc.currentLocation.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                || (partner.currentLocation != null && string.Equals(partner.currentLocation.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))))
        {
            var followLoc = childNpc.currentLocation ?? partner.currentLocation ?? terrLoc;
            TickPartnerFollowChild(followLoc, childNpc, partner, profile, gameTick);
        }
    }

    public bool BeginCourtshipVisitNow(GameLocation terrLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick, bool allowObservedArrival = false)
    {
        if (!Context.IsMainPlayer || terrLoc == null || childNpc == null || partner == null || profile == null)
            return false;
        // v9.5.0 (M-07): the partner's arrival is a remote hop, so it waits until no online farmer is on either map
        if (!allowObservedArrival
            && !ReferenceEquals(partner.currentLocation, terrLoc)
            && !GrownChildTerritoryHelper.IsWarpUnobserved(partner.currentLocation, terrLoc))
            return false;

        var terrReachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
        var reachFilter = terrReachable.Count > 0 ? terrReachable : null;

        Point porch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, terrLoc)
            ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
            : Point.Zero;
        if (porch == Point.Zero || (reachFilter != null && !reachFilter.Contains(porch)))
        {
            Point seed = GrownChildTerritoryHelper.ResolveReachabilitySeedTile(terrLoc, profile);
            if (seed != Point.Zero)
                porch = seed;
        }
        if (porch == Point.Zero)
        {
            int w = terrLoc.map?.Layers?.Count > 0 ? terrLoc.map.Layers[0].LayerWidth : 80;
            int h = terrLoc.map?.Layers?.Count > 0 ? terrLoc.map.Layers[0].LayerHeight : 65;
            porch = terrLoc is Farm ? new Point(64, 16) : new Point(Math.Max(2, w / 2), Math.Max(2, h / 2));
        }

        LockPartnerToChildHousehold(partner);
        partner.Halt();

        Point arrival = FindViewportFreeStandTile(terrLoc, new Point(porch.X + 2, porch.Y + 1), porch, partner, maxRadius: 4, reachable: reachFilter);
        if (arrival == Point.Zero)
            arrival = FindViewportFreeStandTile(terrLoc, porch, porch, partner, maxRadius: 4, reachable: reachFilter);
        if (arrival == Point.Zero)
            arrival = porch;
        Game1.warpCharacter(partner, terrLoc.NameOrUniqueName, arrival.ToVector2());
        partner.faceGeneralDirection(porch.ToVector2() * 64f);
        partner.doEmote(20);

        // v9.4.0 Anti-Teleport: NEVER warp the grown child out to the porch at 08:30 AM!
        // If they are still indoors (or on an adjacent map) and free, dispatch a real physical walk out to meet their partner.
        if (!ReferenceEquals(childNpc.currentLocation, terrLoc)
            && !GrownChildControlArbiter.IsBusyForWarpOrRespawn(childNpc.Name)
            && !GrownChildHouseholdRoutineService.Instance.HasActiveMultiMapJourney(childNpc.Name))
        {
            Point childStand = FindViewportFreeStandTile(terrLoc, porch, porch, childNpc, maxRadius: 4, reachable: reachFilter);
            if (childStand == Point.Zero) childStand = porch;
            GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                childNpc,
                profile,
                terrLoc.NameOrUniqueName,
                childStand,
                targetFacing: 2,
                blockKey: 830);
        }

        _activeVisitChildrenToday.Add(profile.ChildNpcId);
        _partnerWateredCountToday[profile.ChildNpcId] = 0;
        _partnerNextStepTick[profile.ChildNpcId] = gameTick + 30UL;
        return true;
    }

    private bool FinishCourtshipVisit(NPC partner, GrownChildProfile profile)
    {
        // v9.5.0 (M-07): the partner leaves only when no online farmer watches the hop; the visit goes on meanwhile
        if (!ReleasePartnerBackToValleySchedule(partner, requireUnobserved: true))
            return false;

        _activeVisitChildrenToday.Remove(profile.ChildNpcId);
        _completedVisitChildrenToday.Add(profile.ChildNpcId);

        profile.CourtshipVisitsCompleted++;
        profile.LastCourtshipVisitTotalDay = Game1.Date.TotalDays;

        if (profile.CourtshipStage == 1 && profile.CourtshipVisitsCompleted >= VisitsUntilBlessing && !HadDateLately(profile))
        {
            profile.CourtshipStage = 2; // Ready to announce & ask for blessing!
        }

        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        return true;
    }

    public static bool IsEligibleForBlessingAnnouncement(GrownChildProfile? profile)
    {
        if (profile == null || !HasMarriageReadyHome(profile) || profile.MarriageDeclined)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (profile.CourtshipStage != 2 || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return false;
        return Game1.Date.TotalDays >= profile.MarriageDeferredUntilTotalDay;
    }

    public static bool IsReadyForWeddingCutscene(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || profile.WeddingCutscenePlayed)
            return false;
        if (profile.CourtshipStage != 3 || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return false;
        var pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        if (pNpc != null && IsInRelationshipWithAnyFarmer(pNpc))
            return false;
        return profile.WeddingScheduledTotalDay > 0 && Game1.Date.TotalDays >= profile.WeddingScheduledTotalDay;
    }

    public static bool CanOfferMarriageTalkInProgressMenu(GrownChildProfile? profile, Farmer? farmer)
    {
        if (profile == null || farmer == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return false;
        if (profile.OwnerFarmerId != farmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;
        return (profile.CourtshipStage == 2 && (profile.MarriageDeclined || profile.MarriageDeferredUntilTotalDay > 0))
            || (profile.MarriageDeclined && profile.CourtshipStage >= 1 && profile.CourtshipStage < 3);
    }

    private void ArmWeddingOrAnnouncementIfEligible()
    {
        var localFarmer = Game1.player;
        if (localFarmer == null) return;

        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (p == null || !p.IsIndependent) continue;
            if (p.OwnerFarmerId != localFarmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
                continue;

            // Scheduled wedding day takes priority; never overwrite an already-armed countdown!
            if (!_pendingWeddingArmed && !_weddingShownToday && IsReadyForWeddingCutscene(p))
            {
                _pendingWeddingChildId = p.ChildNpcId;
                _weddingEarliestTick = ModEntry.CurrentTick + WeddingCutsceneDelayTicks;
                _pendingWeddingArmed = true;
                return;
            }
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(p))
                continue;
            if (!_pendingAnnounceArmed && !_announceShownToday && IsEligibleForBlessingAnnouncement(p))
            {
                _pendingAnnounceChildId = p.ChildNpcId;
                _announceEarliestTick = ModEntry.CurrentTick + AnnouncementDelayTicks;
                _pendingAnnounceArmed = true;
                return;
            }
        }
    }

    public void ShowMarriageAnnouncementDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null || !HasMarriageReadyHome(profile))
            return;

        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        string partnerName = partnerNpc?.displayName ?? profile.PartnerNpcId;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            partnerName
        };

        string speech = I18n.Get("grown_child.marriage.announce_speech", tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.marriage.request_question", tokens);
            var responses = new[]
            {
                new Response("approve_marriage", I18n.Get("grown_child.marriage.opt_approve", tokens)),
                new Response("defer_marriage", I18n.Get("grown_child.marriage.opt_defer")),
                new Response("decline_marriage", I18n.Get("grown_child.marriage.opt_decline"))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Clouds.CloudWheel.Ask(npc, question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer)) return;
                ApplyMarriageDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{speech}$h"));
                return;
            }
            catch (Exception swallowedEx) { GrownChildDiag.Ignored("Courtship", swallowedEx); }
        }

        openChoices();
    }

    public void ApplyMarriageDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        string partnerName = partnerNpc?.displayName ?? profile.PartnerNpcId;

        int daysUntilWedding = GrownChildLiveQaService.Instance.IsActive ? 1 : DaysToTheWedding;
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            partnerName,
            days = daysUntilWedding.ToString()
        };

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
            if (showFeedbackToLocalPlayer)
            {
                if (decision == "approve_marriage")
                {
                    Game1.playSound("getNewSpecialItem");
                    npc?.doEmote(20);
                    ShowResponse(npc, I18n.Get("grown_child.marriage.reply_approved", tokens));
                    Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.marriage.hud_engaged", tokens), HUDMessage.newQuest_type));
                }
                else if (decision == "defer_marriage")
                {
                    npc?.doEmote(32);
                    ShowResponse(npc, I18n.Get("grown_child.marriage.reply_defer", tokens));
                }
                else if (decision == "decline_marriage")
                {
                    npc?.doEmote(20);
                    ShowResponse(npc, I18n.Get("grown_child.marriage.reply_decline", tokens));
                }
                else
                {
                    Game1.playSound("smallSelect");
                }
            }
            return;
        }

        switch (decision)
        {
            case "approve_marriage":
                if (profile.CourtshipStage >= 3)
                    break;
                profile.CourtshipStage = 3;
                profile.MarriageDeclined = false;
                profile.MarriageDeferredUntilTotalDay = 0;
                profile.WeddingScheduledTotalDay = Game1.Date.TotalDays + daysUntilWedding;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                if (npc != null && owner != null)
                {
                    try { owner.changeFriendship(250, npc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Courtship", swallowedEx); }
                }
                if (showFeedbackToLocalPlayer)
                {
                    Game1.playSound("getNewSpecialItem");
                    npc?.doEmote(20);
                    ShowResponse(npc, I18n.Get("grown_child.marriage.reply_approved", tokens));
                    Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.marriage.hud_engaged", tokens), HUDMessage.newQuest_type));
                }
                break;

            case "defer_marriage":
                profile.MarriageDeferredUntilTotalDay = Game1.Date.TotalDays + 14;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                if (showFeedbackToLocalPlayer)
                {
                    npc?.doEmote(32);
                    ShowResponse(npc, I18n.Get("grown_child.marriage.reply_defer", tokens));
                }
                break;

            case "decline_marriage":
                profile.MarriageDeclined = true;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                if (showFeedbackToLocalPlayer)
                {
                    npc?.doEmote(20);
                    ShowResponse(npc, I18n.Get("grown_child.marriage.reply_decline", tokens));
                }
                break;

            case "complete_wedding":
                CompleteWeddingForProfile(profile, owner ?? Game1.MasterPlayer ?? Game1.player);
                break;
        }
    }

    public void OpenWeddingCutscene(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null)
            return;

        // v8.8.0 Primary: Live Pelican Town Square Wedding Ceremony with Mayor Lewis & dynamic guests!
        if (GrownChildTownWeddingService.Instance.TryStartTownWeddingCeremony(
            profile,
            owner,
            onCompleted: () => CompleteWeddingForProfile(profile, owner),
            out _))
        {
            return;
        }

        // Safe fallback (e.g., if a festival/event is already running or Town is unavailable)
        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);

        Game1.activeClickableMenu = new GrownChildWeddingCutsceneMenu(
            owner,
            profile,
            childNpc,
            partnerNpc,
            onCompleted: () => CompleteWeddingForProfile(profile, owner));
    }

    public void CompleteWeddingForProfile(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || profile.WeddingCutscenePlayed || profile.CourtshipStage >= 4)
            return;

        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        string partnerName = partnerNpc?.displayName ?? profile.PartnerNpcId;

        if (Context.IsMainPlayer)
        {
            profile.CourtshipStage = 4;
            profile.WeddingCutscenePlayed = true;
            profile.MarriageDeclined = false;
            profile.PartnerMarriedOnTotalDay = Game1.Date.TotalDays;

            EnsureDoubleBedInCottage(profile);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
            GrownChildRegistryService.Instance.RefreshPartnerSocialMarriageState(profile.PartnerNpcId, isMarriedToChild: true);

            // Immediately celebrate & settle the newlyweds together at their home (or porch if owner is in territory)!
            if (partnerNpc != null)
            {
                LockPartnerToChildHousehold(partnerNpc);
                partnerNpc.Halt();
                var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) ?? Game1.getFarm();
                var cottageLoc = !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    ? Game1.getLocationFromName(profile.AssignedCottageIndoorsName)
                    : null;

                if (terrLoc != null && (ReferenceEquals(owner?.currentLocation, terrLoc) || ReferenceEquals(Game1.currentLocation, terrLoc)))
                {
                    var terrReachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                    var reachFilter = terrReachable.Count > 0 ? terrReachable : null;
                    Point porch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, terrLoc)
                        ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                        : Point.Zero;
                    if (porch == Point.Zero || (reachFilter != null && !reachFilter.Contains(porch)))
                        porch = GrownChildTerritoryHelper.ResolveReachabilitySeedTile(terrLoc, profile);
                    if (porch != Point.Zero)
                    {
                        Point cPos = FindViewportFreeStandTile(terrLoc, porch, porch, childNpc, maxRadius: 4, reachable: reachFilter);
                        Point pPos = FindViewportFreeStandTile(terrLoc, new Point(porch.X + 1, porch.Y + 1), porch, partnerNpc, maxRadius: 4, reachable: reachFilter);
                        if (pPos == Point.Zero)
                            pPos = FindViewportFreeStandTile(terrLoc, porch, porch, partnerNpc, maxRadius: 4, reachable: reachFilter);
                        if (childNpc != null && GrownChildControlArbiter.GetActiveOwner(childNpc.Name) != ChildControlOwner.CompanionOrJob)
                        {
                            childNpc.controller = null;
                            childNpc.temporaryController = null;
                            childNpc.Halt();
                            Game1.warpCharacter(childNpc, terrLoc.NameOrUniqueName, (cPos != Point.Zero ? cPos : porch).ToVector2());
                            childNpc.doEmote(20);
                        }
                        Game1.warpCharacter(partnerNpc, terrLoc.NameOrUniqueName, (pPos != Point.Zero ? pPos : porch).ToVector2());
                        partnerNpc.doEmote(20);
                        if (childNpc != null)
                        {
                            partnerNpc.faceGeneralDirection(childNpc.Position);
                            childNpc.faceGeneralDirection(partnerNpc.Position);
                        }
                    }
                }
                else if (cottageLoc != null)
                {
                    Point cSpot = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex);
                    Point pSpot = FindViewportFreeStandTile(cottageLoc, new Point(cSpot.X + 1, cSpot.Y), cSpot, partnerNpc);
                    if (pSpot == Point.Zero)
                        pSpot = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);
                    if (childNpc != null && GrownChildControlArbiter.GetActiveOwner(childNpc.Name) != ChildControlOwner.CompanionOrJob)
                    {
                        childNpc.controller = null;
                        childNpc.Halt();
                        Game1.warpCharacter(childNpc, cottageLoc.NameOrUniqueName, cSpot.ToVector2());
                        childNpc.doEmote(20);
                    }
                    Game1.warpCharacter(partnerNpc, cottageLoc.NameOrUniqueName, pSpot.ToVector2());
                    partnerNpc.doEmote(20);
                    if (childNpc != null)
                    {
                        partnerNpc.faceGeneralDirection(childNpc.Position);
                        childNpc.faceGeneralDirection(partnerNpc.Position);
                    }
                }
                _partnerReturnedEveningToday.Add(profile.ChildNpcId);
            }

            if (owner != null)
            {
                if (childNpc != null) { try { owner.changeFriendship(250, childNpc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Courtship", swallowedEx); } }
                if (partnerNpc != null) { try { owner.changeFriendship(250, partnerNpc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Courtship", swallowedEx); } }
            }

            // Queue newlywed heartfelt letter for next morning's mailbox
            if (DynamicMailService.Instance != null)
            {
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                var mailTokens = new
                {
                    parentTitle,
                    childName = profile.DisplayName,
                    partnerName
                };
                DynamicMailService.Instance.QueueLetter(
                    profile.ChildNpcId,
                    I18n.Get("grown_child.mail.wedding_title", mailTokens),
                    I18n.Get("grown_child.mail.wedding_body", mailTokens),
                    itemQualifiedId: "(O)221", // Pink Cake
                    targetPlayerId: owner?.UniqueMultiplayerID ?? 0L,
                    syncService: ModEntry.MultiplayerSync);
            }
        }
        else
        {
            if (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                return;
            // Co-op Farmhand: ask Host to persist CourtshipStage=4, Double bed, friendship & wedding letter
            profile.CourtshipStage = 4;
            profile.WeddingCutscenePlayed = true;
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(profile.ChildNpcId, "complete_wedding");
        }

        string hudMsg = I18n.Get("grown_child.marriage.hud_married", new
        {
            childName = profile.DisplayName,
            partnerName
        });
        Game1.addHUDMessage(new HudNotice(hudMsg, HUDMessage.newQuest_type));
    }
}
