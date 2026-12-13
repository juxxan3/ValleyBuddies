using System;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.4.0 Act 3 Endgame ("La Gran Expansión" / Family Business Empire):
/// After 112 days (1 full in-game year) of independent living (and Big Cottage upgraded unless using
/// IslandFarmHouse), the grown child approaches their parent in a quiet moment to propose expanding
/// their territory into a full multi-tasking family estate (farming, forestry, artisan, plus fishing/ranching
/// when supported by the map).
/// Host-authoritative (Co-op Farmhands route decisions through MsgRequestChildIndependence),
/// unified ModEntry.CurrentTick clock (0 Game1.ticks), 0 Harmony patches.
/// </summary>
public sealed class GrownChildExpansionService
{
    public static GrownChildExpansionService Instance { get; } = new();

    public const int RequiredDaysIndependentForExpansion = 112;
    public const int DeferExpansionDays = 14;
    private const ulong PromptScanIntervalTicks = 60UL;
    private const ulong InitialPromptDelayTicks = 180UL;

    private bool _promptShownToday;
    private bool _approachInFlight;
    private ulong _earliestPromptTick;

    private GrownChildExpansionService() { }

    public static bool IsExpansionSystemActive()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && (ModEntry.Config?.EnableGrownChildren ?? true);
    }

    public void OnReturnedToTitle()
    {
        _promptShownToday = false;
        _approachInFlight = false;
        _earliestPromptTick = 0UL;
    }

    public void OnSaveLoaded()
    {
        _promptShownToday = false;
        _approachInFlight = false;
        _earliestPromptTick = ModEntry.CurrentTick + InitialPromptDelayTicks;
    }

    public void OnDayStarted()
    {
        _promptShownToday = false;
        _approachInFlight = false;
        _earliestPromptTick = ModEntry.CurrentTick + InitialPromptDelayTicks;
    }

    public void OnDayEnding()
    {
        _approachInFlight = false;
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            _approachInFlight = false;
            _promptShownToday = false;
        }
    }

    /// <summary>
    /// Evaluates whether <paramref name="profile"/> qualifies for the Act 3 "Grand Expansion" proposal.
    /// </summary>
    public static bool IsEligibleForExpansionProposal(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || profile.Territory == null)
            return false;

        if (profile.Territory.ExpansionUnlocked || profile.Territory.ExpansionPrompted)
            return false;

        if (Game1.Date.TotalDays < profile.Territory.ExpansionDeferredUntilTotalDay)
            return false;

        if (profile.IndependentOnTotalDay <= 0
            || (Game1.Date.TotalDays - profile.IndependentOnTotalDay) < RequiredDaysIndependentForExpansion)
        {
            return false;
        }

        if (!profile.Territory.UsesExistingHouse && !profile.BigCottageUpgraded)
            return false;

        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;

        return true;
    }

    /// <summary>
    /// Populates the baseline Act 3 multitask capabilities appropriate for <paramref name="terrLoc"/>.
    /// </summary>
    public static void PopulateDefaultMultitaskCapabilities(GrownChildProfile? profile, GameLocation? terrLoc)
    {
        if (profile == null)
            return;

        profile.Territory ??= new ChildTerritoryData();
        profile.Territory.UnlockTask("farming");
        profile.Territory.UnlockTask("forestry");
        profile.Territory.UnlockTask("artisan");

        if (GrownChildFisherService.IsFishingMapForProfile(terrLoc, profile)
            || GrownChildFisherService.LocationHasFishableWater(terrLoc))
        {
            profile.Territory.UnlockTask("fishing");
        }

        if (terrLoc != null && terrLoc.IsBuildableLocation())
        {
            profile.Territory.UnlockTask("ranching");
            profile.Territory.UnlockTask("fish_pond");
        }

        profile.Territory.NormalizeAndSanitize();
    }

    public void Update(ulong gameTick)
    {
        if (gameTick % PromptScanIntervalTicks != 0)
            return;

        if (!Context.IsWorldReady || Game1.player == null || !IsExpansionSystemActive())
            return;

        if (_promptShownToday || _approachInFlight || gameTick < _earliestPromptTick)
            return;

        if (!IsQuietMomentForExpansionDialogue())
            return;

        var localFarmer = Game1.player;
        var currentLoc = Game1.currentLocation;
        if (currentLoc == null)
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        GrownChildProfile? candidate = null;
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            if (p == null)
                continue;

            bool isOwner = (!Game1.IsMultiplayer && Context.IsMainPlayer)
                || p.OwnerFarmerId == localFarmer.UniqueMultiplayerID;
            if (!isOwner)
                continue;

            if (!IsEligibleForExpansionProposal(p))
                continue;

            if (!IsPlayerInValidLocationForChildProposal(currentLoc, p))
                continue;

            candidate = p;
            break;
        }

        if (candidate == null)
            return;

        _approachInFlight = true;
        var targetProfile = candidate;
        GrownChildApproachService.Instance.RequestApproachAndSpeak(
            targetProfile,
            localFarmer,
            onArrived: () =>
            {
                _approachInFlight = false;
                if (!Context.IsWorldReady || _promptShownToday || !IsEligibleForExpansionProposal(targetProfile))
                    return;

                _promptShownToday = true;
                ShowExpansionProposalDialogue(targetProfile, localFarmer);
            },
            onCancelled: () =>
            {
                _approachInFlight = false;
                if (!_promptShownToday)
                    _earliestPromptTick = ModEntry.CurrentTick + 120UL;
            });
    }

    /// <summary>
    /// Opens the Act 3 "Grand Expansion" dialogue + 3-way parent decision prompt.
    /// Can also be triggered directly by QA (<c>vb_gc_estate prompt_expansion</c>).
    /// </summary>
    public void ShowExpansionProposalDialogue(GrownChildProfile profile, Farmer owner)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string locationLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
        bool isFemale = string.Equals(profile.Appearance?.Pronouns, "Female", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(profile.Appearance?.Pronouns) && profile.Appearance?.IsMale == false);
        string gender = isFemale ? "f" : "m";
        bool isMarried = profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId);
        string partnerName = ResolvePartnerDisplayName(profile);

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            location = locationLabel,
            partnerName
        };

        string speechKey = isMarried
            ? $"grown_child.expansion.proposal_married_{gender}"
            : $"grown_child.expansion.proposal_single_{gender}";
        string speech = I18n.Get(speechKey, tokens);

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.expansion.question", tokens);
            var responses = new[]
            {
                new Response("accept_expansion", I18n.Get("grown_child.expansion.opt_accept", tokens)),
                new Response("defer_expansion", I18n.Get("grown_child.expansion.opt_defer", tokens)),
                new Response("decline_expansion", I18n.Get("grown_child.expansion.opt_decline", tokens))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;

                ApplyExpansionDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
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
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Expansion] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    /// <summary>
    /// Applies the parent's decision (<c>accept_expansion</c>, <c>defer_expansion</c>, or <c>decline_expansion</c>).
    /// Host-authoritative: Co-op Farmhands forward the decision to the Host via <see cref="MultiplayerSyncService.MsgRequestChildIndependence"/>.
    /// </summary>
    public bool ApplyExpansionDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return false;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile == null)
            return false;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player ?? Game1.MasterPlayer;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string locationLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        string cleanDecision = decision.Trim().ToLowerInvariant();
        bool applied = !Context.IsMainPlayer;

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, cleanDecision);
        }
        else
        {
            profile.Territory ??= new ChildTerritoryData();
            switch (cleanDecision)
            {
                case "accept_expansion":
                    profile.Territory.ExpansionUnlocked = true;
                    profile.Territory.ExpansionPrompted = true;
                    profile.Territory.ExpansionDeferredUntilTotalDay = 0;
                    profile.Territory.ExpansionUnlockedOnTotalDay = Game1.Date.TotalDays;
                    profile.Territory.ExpansionLevel = Math.Max(2, profile.Territory.ExpansionLevel);
                    if (profile.BranchFoundedYear <= 0)
                        profile.BranchFoundedYear = Math.Max(1, Game1.year);
                    PopulateDefaultMultitaskCapabilities(profile, terrLoc);
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile);
                    applied = true;
                    break;

                case "defer_expansion":
                    profile.Territory.ExpansionDeferredUntilTotalDay = Game1.Date.TotalDays + DeferExpansionDays;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    applied = true;
                    break;

                case "decline_expansion":
                    profile.Territory.ExpansionPrompted = true;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    applied = true;
                    break;

                default:
                    return false;
            }
        }

        if (!showFeedbackToLocalPlayer || !applied)
            return applied;

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            location = locationLabel,
            partnerName = ResolvePartnerDisplayName(profile)
        };

        switch (cleanDecision)
        {
            case "accept_expansion":
                try
                {
                    Game1.playSound("reward");
                    Game1.playSound("dwop");
                    npc?.doEmote(20);
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Expansion] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

                Game1.addHUDMessage(new HUDMessage(
                    I18n.Get("grown_child.expansion.hud_unlocked", tokens),
                    HUDMessage.achievement_type));

                bool shouldOfferBoundsPicker = (profile.Territory == null || !profile.Territory.HasBounds)
                    && GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) != null;

                Action? afterAccept = null;
                if (shouldOfferBoundsPicker && owner != null)
                {
                    string targetChildId = profile.ChildNpcId;
                    afterAccept = () =>
                    {
                        GrownChildMenuLauncher.Enqueue(
                            tag: $"ExpansionTerritoryBounds:{targetChildId}",
                            owner: owner,
                            openAction: () =>
                            {
                                if (!GrownChildRegistryService.Instance.TryGetProfile(targetChildId, out var liveProf) || liveProf == null)
                                    return;
                                if (liveProf.Territory != null && liveProf.Territory.HasBounds)
                                    return;
                                // v8.4.0: map selector first when 2+ expansion maps are unlocked
                                GrownChildExpansionMapSelectorMenu.OpenTerritoryZoneFlow(owner, liveProf);
                            },
                            fromQuestionDialogue: false,
                            minDelayTicks: 3UL,
                            maxWaitTicks: 150UL);
                    };
                }

                ShowReply(npc, I18n.Get("grown_child.expansion.reply_accept", tokens), afterAccept);
                break;

            case "defer_expansion":
                try { npc?.doEmote(32); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Expansion] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                ShowReply(npc, I18n.Get("grown_child.expansion.reply_defer", tokens), null);
                break;

            case "decline_expansion":
                try { npc?.doEmote(20); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Expansion] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                ShowReply(npc, I18n.Get("grown_child.expansion.reply_decline", tokens), null);
                break;
        }

        return applied;
    }

    /// <summary>
    /// Host QA helper used by <c>vb_gc_estate unlock_expansion</c> to unlock Act 3 immediately.
    /// </summary>
    public bool UnlockExpansionForQa(GrownChildProfile? profile)
    {
        if (!Context.IsMainPlayer || profile == null)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        profile.Territory ??= new ChildTerritoryData();
        profile.Territory.ExpansionUnlocked = true;
        profile.Territory.ExpansionPrompted = true;
        profile.Territory.ExpansionDeferredUntilTotalDay = 0;
        if (profile.Territory.ExpansionUnlockedOnTotalDay <= 0)
            profile.Territory.ExpansionUnlockedOnTotalDay = Game1.Date.TotalDays;
        profile.Territory.ExpansionLevel = Math.Max(2, profile.Territory.ExpansionLevel);
        if (profile.BranchFoundedYear <= 0)
            profile.BranchFoundedYear = Math.Max(1, Game1.year);
        PopulateDefaultMultitaskCapabilities(profile, terrLoc);
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile);
        return true;
    }

    private static bool IsQuietMomentForExpansionDialogue()
    {
        return !Game1.eventUp
            && !Game1.dialogueUp
            && Game1.activeClickableMenu == null
            && !Game1.fadeToBlack
            && !Game1.globalFade
            && !Game1.paused
            && Game1.currentMinigame == null
            && Game1.chatBox?.isActive() != true
            && Game1.currentLocation != null
            && Game1.currentLocation.afterQuestion == null
            && !GrownChildApproachService.Instance.HasActiveApproach;
    }

    private static bool IsPlayerInValidLocationForChildProposal(GameLocation currentLoc, GrownChildProfile profile)
    {
        if (currentLoc is FarmHouse)
            return true;

        string curName = currentLoc.NameOrUniqueName ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            && string.Equals(curName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc != null
            && (ReferenceEquals(currentLoc, terrLoc)
                || string.Equals(curName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static string ResolvePartnerDisplayName(GrownChildProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return string.Empty;

        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        if (!string.IsNullOrWhiteSpace(partnerNpc?.displayName))
            return partnerNpc!.displayName;

        return profile.PartnerNpcId;
    }

    private static void ShowReply(NPC? npc, string text, Action? afterDialogue)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            afterDialogue?.Invoke();
            return;
        }

        if (npc != null)
        {
            try
            {
                if (afterDialogue != null)
                    Game1.afterDialogues = () => afterDialogue();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{text}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Expansion] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        if (afterDialogue != null)
            Game1.afterDialogues = () => afterDialogue();
        Game1.drawObjectDialogue(text);
    }
}
