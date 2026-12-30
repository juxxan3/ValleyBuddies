using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Bridge;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

public static class PostDialogueInviteMonitor
{
    private sealed class PendingSession
    {
        public string NpcName { get; set; } = string.Empty;
        public string LocationName { get; set; } = string.Empty;
        public int TicksRemaining { get; set; } = -1;
    }

    private static IMonitor? _monitor;
    private static IModHelper? _helper;

    private static readonly PerScreen<PendingSession?> _pendingSession = new();
    private static readonly PerScreen<string?> _suppressedNpc = new();
    private static readonly PerScreen<ulong> _suppressUntilTick = new();
    private static bool _isUpdateTickedSubscribed = false;

    private static readonly string[] BlockedTranslationKeyPrefixes = new[]
    {
        "AcceptGift", "AcceptBirthdayGift", "RejectGift", "RejectItem",
        "AcceptBouquet", "RejectBouquet", "RejectMermaidPendant", "RejectRoommateProposal",
        "MovieInvitation", "RejectMovieTicket", "breakUp", "divorced",
        "DumpsterDiveComment", "HitBySlingshot", "Fair_Judg", "WinterStar_", "danceRejection"
    };

    public static void Initialize(IModHelper helper, IMonitor monitor, ActionsConfig config)
    {
        _helper = helper;
        _monitor = monitor;

        helper.Events.Display.MenuChanged += OnMenuChanged;
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
    }

    public static void SuppressCurrentInteraction(string npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        _suppressedNpc.Value = npcName;
        _suppressUntilTick.Value = ModEntry.CurrentTick + 240UL;
        _pendingSession.Value = null;
        _monitor?.Log($"[PostDialogueInviteMonitor] Interaction skipped for {npcName} (gift, quest or reaction).", LogLevel.Trace);
    }

    private static void OnMenuChanged(object? sender, MenuChangedEventArgs e)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod)
            return;

        // Interactive Thank-You Scene fallback (works regardless of EnablePostDialogueInvitePrompt or bridge mode):
        // If the parent talks directly to their newly independent grown child while !ThankYouScenePlayed,
        // launch the Thank-You cutscene immediately instead of a generic greeting (or right after a gift reaction closes).
        if (Context.IsWorldReady && Game1.player != null && cfg.EnableGrownChildren)
        {
            if (e.NewMenu is DialogueBox directBox && !directBox.isQuestion)
            {
                NPC? directSpeaker = directBox.characterDialogue?.speaker;
                string? directKey = directBox.characterDialogue?.TranslationKey;
                bool isGiftOrEventReaction = !string.IsNullOrEmpty(directKey)
                    && (directKey.Contains("Gift", StringComparison.OrdinalIgnoreCase)
                        || directKey.Contains("Bouquet", StringComparison.OrdinalIgnoreCase)
                        || directKey.Contains("Pendant", StringComparison.OrdinalIgnoreCase));
                if (directSpeaker != null && !isGiftOrEventReaction
                    && !Game1.eventUp
                    && Game1.afterDialogues == null
                    && Game1.currentLocation?.afterQuestion == null
                    && GrownChildren.GrownChildRegistryService.Instance.TryGetProfile(directSpeaker.Name, out var pendingThankYouProf)
                    && pendingThankYouProf != null
                    && pendingThankYouProf.IsIndependent
                    && !pendingThankYouProf.ThankYouScenePlayed
                    && (pendingThankYouProf.OwnerFarmerId == Game1.player.UniqueMultiplayerID || (!Game1.IsMultiplayer && Context.IsMainPlayer)))
                {
                    _pendingSession.Value = null;
                    SuppressCurrentInteraction(directSpeaker.Name);
                    try { directBox.exitThisMenuNoSound(); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                    Game1.dialogueUp = false;
                    Game1.activeClickableMenu = null;
                    GrownChildren.GrownChildIndependenceService.Instance.TryTriggerThankYouFromDirectTalk(directSpeaker, Game1.player);
                    return;
                }
            }
            else if (e.OldMenu is DialogueBox closedBox && !closedBox.isQuestion && e.NewMenu == null)
            {
                NPC? closedSpeaker = closedBox.characterDialogue?.speaker;
                if (closedSpeaker != null
                    && GrownChildren.GrownChildIndependenceService.Instance.TryTriggerThankYouFromDirectTalk(closedSpeaker, Game1.player))
                {
                    _pendingSession.Value = null;
                    return;
                }
            }
        }

        if (!cfg.EnablePostDialogueInvitePrompt)
            return;

        if (ModEntry.ConversationBridge.Mode != ConversationBridgeMode.OfflineStandalone)
            return;

        // Stage 1: DialogueBox opened
        if (e.NewMenu is DialogueBox box)
        {
            _pendingSession.Value = null;

            if (box.isQuestion)
                return;

            NPC? speaker = box.characterDialogue?.speaker;
            if (speaker == null)
                return;

            // Check if suppressed by recent ValleyBuddies reaction / gift / quest
            if (!string.IsNullOrEmpty(_suppressedNpc.Value) &&
                string.Equals(_suppressedNpc.Value, speaker.Name, StringComparison.OrdinalIgnoreCase) &&
                ModEntry.CurrentTick <= _suppressUntilTick.Value)
            {
                _suppressedNpc.Value = null;
                _suppressUntilTick.Value = 0UL;
                return;
            }

            _suppressedNpc.Value = null;
            _suppressUntilTick.Value = 0UL;

            // Check if already companion
            if (NpcActionExecutor.Instance != null && NpcActionExecutor.Instance.IsManagedCompanion(speaker.Name))
                return;

            // Check blocked TranslationKeys
            string? translationKey = box.characterDialogue?.TranslationKey;
            if (!string.IsNullOrEmpty(translationKey))
            {
                foreach (string prefix in BlockedTranslationKeyPrefixes)
                {
                    if (translationKey.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                        return;
                }
            }

            // Check eligibility
            if (!ShopDutyDetector.IsNpcEligibleForOfflineRecruitment(speaker, cfg))
                return;

            // Check if direct-click shopkeeper on duty (e.g. Krobus, Dwarf)
            if (ShopDutyDetector.IsDirectClickShopkeeperOnDuty(speaker, speaker.currentLocation))
                return;

            // Valid session started
            _pendingSession.Value = new PendingSession
            {
                NpcName = speaker.Name,
                LocationName = speaker.currentLocation?.NameOrUniqueName ?? string.Empty,
                TicksRemaining = -1
            };
            return;
        }

        // If any non-DialogueBox menu opened, cancel pending session
        if (e.NewMenu != null)
        {
            _pendingSession.Value = null;
            return;
        }

        // Stage 2: DialogueBox closed and no new menu opened
        if (e.OldMenu is DialogueBox && e.NewMenu == null)
        {
            var session = _pendingSession.Value;
            if (session != null && session.TicksRemaining == -1)
            {
                session.TicksRemaining = 2; // Defer 2 ticks
                SubscribeUpdateTicked();
            }
        }
    }

    private static void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod || !cfg.EnablePostDialogueInvitePrompt)
        {
            _pendingSession.Value = null;
            CheckUnsubscribeUpdateTicked();
            return;
        }

        var session = _pendingSession.Value;
        if (session == null)
        {
            CheckUnsubscribeUpdateTicked();
            return;
        }

        session.TicksRemaining--;
        if (session.TicksRemaining > 0)
            return;

        // Session expired / ready to check
        string targetNpcName = session.NpcName;
        string targetLocationName = session.LocationName;
        _pendingSession.Value = null;
        CheckUnsubscribeUpdateTicked();

        // Stage 3: Real-time verification
        if (Game1.activeClickableMenu != null) return;
        if (!ValleyBuddies.Utilities.Moment.IsFree) return;
        if (Game1.eventUp || Game1.CurrentEvent != null || Game1.isFestival() || Utility.isFestivalDay()) return;

        var loc = Game1.player.currentLocation;
        if (loc == null || !string.Equals(loc.NameOrUniqueName, targetLocationName, StringComparison.OrdinalIgnoreCase))
            return;

        var npc = loc.getCharacterFromName(targetNpcName);
        if (npc == null || npc.isSleeping.Value || (npc.CurrentDialogue != null && npc.CurrentDialogue.Count > 0))
            return;

        float dist = Vector2.Distance(npc.Tile, Game1.player.Tile);
        if (dist > 4.5f)
            return;

        if (ModEntry.Config != null && !ShopDutyDetector.IsNpcEligibleForOfflineRecruitment(npc, ModEntry.Config))
            return;

        if (NpcActionExecutor.Instance != null && NpcActionExecutor.Instance.IsManagedCompanion(npc.Name))
            return;

        // Passed all validations! Show the recruitment prompt
        ShowOfflineInviteQuestion(npc, Game1.player);
    }

    public static void ShowOfflineInviteQuestion(NPC npc, Farmer who)
    {
        if (npc == null || who == null || Game1.currentLocation == null) return;

        bool isSpouse = string.Equals(who.spouse, npc.Name, StringComparison.OrdinalIgnoreCase)
            || (who.friendshipData.TryGetValue(npc.Name, out var spFs) && (spFs.IsMarried() || spFs.IsRoommate()));
        bool showFamilyHub = isSpouse
            && ModEntry.Config?.EnableGrownChildren != false
            && ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.HasAnyChildForOwner(who);

        var responses = new List<Response>
        {
            new Response("vb_offline_invite_yes", I18n.Get("offline.invite.yes", new { npcName = npc.displayName }))
        };
        if (showFamilyHub)
        {
            responses.Add(new Response("vb_spouse_family_hub", I18n.Get("menu.hub.spouse_family_hub")));
        }
        if (Tidy.TidyTalk.CanBeAsked(npc, who))
        {
            responses.Add(new Response("vb_tidy_chests", I18n.Get("menu.tasks.tidy_chests")));
        }
        responses.Add(new Response("vb_offline_invite_no", I18n.Get("offline.invite.no")));

        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(
            I18n.Get("offline.invite.prompt", new { npcName = npc.displayName }),
            responses.ToArray(),
            (Farmer f, string answer) =>
            {
                if (answer == "vb_offline_invite_yes")
                {
                    NpcActionExecutor.Instance.HandleOfflineInviteConfirmed(npc, f);
                }
                else if (answer == "vb_spouse_family_hub")
                {
                    DelayedAction.functionAfterDelay(() =>
                    {
                        NpcActionExecutor.PrepareTransitionFromQuestionDialogue(f, Game1.currentLocation);
                        Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildFamilyHubMenu(f);
                    }, 60);
                }
                else if (answer == "vb_tidy_chests")
                {
                    DelayedAction.functionAfterDelay(() => Tidy.TidyTalk.Ask(npc), 120);
                }
            }
        );
        Clouds.CloudWheel.TakeOver(npc, everyAnswer: true);
    }

    private static void SubscribeUpdateTicked()
    {
        if (!_isUpdateTickedSubscribed && _helper != null)
        {
            _helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            _isUpdateTickedSubscribed = true;
        }
    }

    private static void CheckUnsubscribeUpdateTicked()
    {
        // Unsubscribe only when NO split-screen player has a pending session
        if (_isUpdateTickedSubscribed && _helper != null && !_pendingSession.GetActiveValues().Any(kv => kv.Value != null))
        {
            _helper.Events.GameLoop.UpdateTicked -= OnUpdateTicked;
            _isUpdateTickedSubscribed = false;
        }
    }

    public static void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnablePostDialogueInvitePrompt)
        {
            ResetAllScreens();
        }
    }

    private static void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        ResetAllScreens();
    }

    private static void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        ResetAllScreens();
    }

    public static void ResetAllScreens()
    {
        _pendingSession.ResetAllScreens();
        _suppressedNpc.ResetAllScreens();
        _suppressUntilTick.ResetAllScreens();
        if (_isUpdateTickedSubscribed && _helper != null)
        {
            _helper.Events.GameLoop.UpdateTicked -= OnUpdateTicked;
            _isUpdateTickedSubscribed = false;
        }
    }
}
