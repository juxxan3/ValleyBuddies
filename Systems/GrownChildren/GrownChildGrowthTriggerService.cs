using System;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Natural morning growth trigger for eligible vanilla toddler children (Age >= 3 & toddler days >= DaysAsToddlerBeforeGrowth).
/// Works cleanly for Singleplayer, Co-op Host (FarmHouse), and Co-op Farmhands (Cabin).
/// Uses ModEntry.CurrentTick (0 Game1.ticks) and never stacks over cutscenes, dialogues, or active menus.
/// </summary>
public sealed class GrownChildGrowthTriggerService
{
    public static GrownChildGrowthTriggerService Instance { get; } = new();

    private const ulong MorningDelayTicks = 90UL; // ~1.5 seconds after day starts
    private const ulong ConfirmedRetryIntervalTicks = 60UL; // v9.0.1 re-check a confirmed growth once per second
    private const string GrowthLaunchTagPrefix = "GrowthCutscene:";

    private bool _pendingPromptArmed;
    private ulong _promptEarliestTick;
    private string? _pendingChildName;
    private int _pendingSlotIndex;
    private bool _promptShownToday;

    // v9.0.1 Player-confirmed growth for today: survives any competing dialogue/menu until the cutscene really opens
    private Farmer? _confirmedOwner;
    private Child? _confirmedChild;
    private int _confirmedSlotIndex;
    private ulong _confirmedNextRetryTick;
    private int _confirmedFailedOpens;
    private const int MaxConfirmedFailedOpens = 3;

    private GrownChildGrowthTriggerService() { }

    public void OnDayStarted()
    {
        _pendingPromptArmed = false;
        _pendingChildName = null;
        _pendingSlotIndex = 0;
        _promptShownToday = false;
        ClearConfirmedGrowth();
        GrownChildMenuLauncher.CancelByTagPrefix(GrowthLaunchTagPrefix);

        if (!Context.IsWorldReady || Game1.player == null)
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return;

        // Keep LiveQA Step 1 strictly manual (no auto-popup before `vb_gc_live next`).
        if (GrownChildLiveQaService.Instance.IsActive && GrownChildLiveQaService.Instance.GetCurrentDayStep() <= 1)
            return;

        // Defer full eligibility & slot resolution until Update() after MorningDelayTicks so Co-op Farmhands
        // always receive Host's BroadcastAllProfilesToFarmhands() before checking alreadyPromoted / deferred state.
        var home = Utility.getHomeOfFarmer(Game1.player);
        if (home != null && home.characters.OfType<Child>().Any(c => c != null && c.Age >= 3 && !c.IsInvisible))
        {
            _promptEarliestTick = ModEntry.CurrentTick + MorningDelayTicks;
            _pendingPromptArmed = true;
        }
    }

    public void OnReturnedToTitle()
    {
        _pendingPromptArmed = false;
        _pendingChildName = null;
        _pendingSlotIndex = 0;
        _promptShownToday = false;
        ClearConfirmedGrowth();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            _pendingPromptArmed = false;
            _pendingChildName = null;
            ClearConfirmedGrowth();
            GrownChildMenuLauncher.CancelByTagPrefix(GrowthLaunchTagPrefix);
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || Game1.player == null)
            return;

        // v9.0.1 A confirmed growth is retried (never silently lost) until the cutscene actually opens today
        if (_confirmedChild != null)
        {
            RetryConfirmedGrowth(gameTick);
            return;
        }

        if (!_pendingPromptArmed || _promptShownToday)
            return;

        if (gameTick < _promptEarliestTick)
            return;

        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
            || Game1.fadeToBlack || Game1.globalFade || Game1.paused || Game1.currentMinigame != null
            || Game1.chatBox?.isActive() == true
            || Game1.player.isEating || Game1.player.itemToEat != null
            || Game1.player.UsingTool || !Game1.player.CanMove)
            return;

        // v9.0.1 No `afterQuestion != null` filter: a stale callback left by another mod blocked the prompt forever,
        // and "no dialogue + no menu" above already guarantees no question is on screen.
        // Waking up in the Ginger Island farmhouse is accepted as well as the farmer's own FarmHouse / Cabin.
        if (Game1.currentLocation is not FarmHouse && Game1.currentLocation is not IslandFarmHouse)
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive || (GrownChildLiveQaService.Instance.IsActive && GrownChildLiveQaService.Instance.GetCurrentDayStep() <= 1))
        {
            _pendingPromptArmed = false;
            return;
        }

        var localFarmer = Game1.player;
        var home = Utility.getHomeOfFarmer(localFarmer);
        if (home == null)
            return;
        if (Game1.currentLocation is FarmHouse
            && !string.Equals(Game1.currentLocation.NameOrUniqueName, home.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return;

        _pendingPromptArmed = false;
        if (!TryFindLocalEligibleToddler(ignoreDaysThreshold: false, out Child? child, out int slotIndex) || child == null)
            return;

        _pendingChildName = child.Name;
        _pendingSlotIndex = slotIndex;
        _promptShownToday = true;
        ShowMorningGrowthDialogue(localFarmer, child, slotIndex);
    }

    public bool TryTriggerNowForQa(out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }
        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null || Game1.currentLocation == null)
        {
            report = "Close any active menu, dialogue, or event before triggering the morning prompt.";
            return false;
        }
        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
        {
            report = reg.HasHardChildModConflict
                ? $"System disabled due to hard conflict with {reg.HardConflictModName}."
                : "EnableGrownChildren is disabled in config.";
            return false;
        }

        if (!TryFindLocalEligibleToddler(ignoreDaysThreshold: true, out Child? child, out int slot) || child == null)
        {
            report = "No unpromoted vanilla toddler Child (Age >= 3) found in your FarmHouse/Cabin.";
            return false;
        }

        ShowMorningGrowthDialogue(Game1.player, child, slot);
        report = $"Triggered growth prompt for '{child.Name}' (slot {slot}, daysOld={child.daysOld.Value}).";
        return true;
    }

    private static bool TryFindLocalEligibleToddler(bool ignoreDaysThreshold, out Child? foundChild, out int foundSlot)
    {
        foundChild = null;
        foundSlot = 0;

        var localFarmer = Game1.player;
        if (localFarmer == null) return false;

        var home = Utility.getHomeOfFarmer(localFarmer);
        if (home == null) return false;

        var reg = GrownChildRegistryService.Instance;
        int minDays = Math.Clamp(ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56, 1, 112);

        var children = home.characters
            .OfType<Child>()
            .Where(c => c != null)
            .OrderByDescending(c => c.daysOld.Value)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var ownerProfiles = reg.GetAllProfiles()
            .Where(p => p != null && p.OwnerFarmerId == localFarmer.UniqueMultiplayerID)
            .ToList();

        // v8.9.1 Staggered veteran growth: if this farmer already promoted a child naturally,
        // wait 1 full season (28 days) before prompting the next toddler so both children do not grow on the same morning.
        // Live QA mode and explicit QA commands (ignoreDaysThreshold: true) bypass this cooldown cleanly.
        if (!ignoreDaysThreshold && !GrownChildLiveQaService.Instance.IsActive && ownerProfiles.Count > 0)
        {
            int lastPromotedDay = ownerProfiles.Max(p => p.GrownOnTotalDay);
            if (lastPromotedDay > 0 && (Game1.Date.TotalDays - lastPromotedDay) < 28)
                return false;
        }

        for (int i = 0; i < children.Count; i++)
        {
            Child ch = children[i];
            if (ch.Age < 3 || ch.IsInvisible)
                continue;

            if (IsAlreadyPromoted(localFarmer.UniqueMultiplayerID, ch.Name))
                continue;

            if (!ignoreDaysThreshold && reg.IsChildDeferredToday(localFarmer.UniqueMultiplayerID, ch.Name))
                continue;

            int toddlerDays = Math.Max(0, ch.daysOld.Value - 55);
            if (!ignoreDaysThreshold && toddlerDays < minDays)
                continue;

            foundChild = ch;
            foundSlot = ResolveFreeSlot(ownerProfiles);
            return true;
        }

        return false;
    }

    private static int ResolveFreeSlot(System.Collections.Generic.IEnumerable<GrownChildProfile> ownerProfiles)
    {
        var usedSlots = ownerProfiles
            .Select(p => p.SlotIndex)
            .ToHashSet();
        int freeSlot = 0;
        while (usedSlots.Contains(freeSlot))
            freeSlot++;
        return freeSlot;
    }

    private static bool IsAlreadyPromoted(long ownerFarmerId, string? childName)
    {
        return GrownChildRegistryService.Instance.GetAllProfiles().Any(p =>
            p != null
            && p.OwnerFarmerId == ownerFarmerId
            && string.Equals(p.SourceChildName, childName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// v9.0.1 Re-validates a specific toddler right before opening its growth cutscene: still a visible Age >= 3 Child
    /// inside the owner's FarmHouse / Cabin and not promoted yet (a farmhand's request may have been applied meanwhile).
    /// </summary>
    private static bool IsStillPromotable(Farmer? owner, Child? child)
    {
        if (owner == null || child == null || !GrownChildRegistryService.Instance.IsSystemActive)
            return false;
        if (child.Age < 3 || child.IsInvisible)
            return false;
        var home = Utility.getHomeOfFarmer(owner);
        if (home == null || !home.characters.Contains(child))
            return false;
        return !IsAlreadyPromoted(owner.UniqueMultiplayerID, child.Name);
    }

    /// <summary>
    /// v9.0.1 Single entry point once the player said "yes": remembers the confirmation for the rest of the day and
    /// queues the cutscene in the launcher's protected slot (never overwritten, never dropped after 2 seconds).
    /// </summary>
    private void ConfirmGrowth(Farmer owner, Child child, int slotIndex, bool fromQuestionDialogue)
    {
        _confirmedFailedOpens = 0;
        _confirmedOwner = owner;
        _confirmedChild = child;
        _confirmedSlotIndex = slotIndex;
        _confirmedNextRetryTick = ModEntry.CurrentTick + ConfirmedRetryIntervalTicks;
        EnqueueConfirmedGrowth(fromQuestionDialogue);
    }

    private void EnqueueConfirmedGrowth(bool fromQuestionDialogue)
    {
        var owner = _confirmedOwner;
        var child = _confirmedChild;
        int slotIndex = _confirmedSlotIndex;
        if (owner == null || child == null)
            return;

        GrownChildMenuLauncher.Enqueue(
            tag: GrowthLaunchTagPrefix + child.Name,
            owner: owner,
            openAction: () => OpenConfirmedGrowthCutscene(owner, child, slotIndex),
            fromQuestionDialogue: fromQuestionDialogue,
            critical: true);
    }

    private void OpenConfirmedGrowthCutscene(Farmer owner, Child child, int slotIndex)
    {
        if (!IsStillPromotable(owner, child))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Growth] Confirmed growth for '{child?.Name}' dropped: the child is no longer promotable.", LogLevel.Debug);
            ClearConfirmedGrowth();
            return;
        }

        OpenGrowthCutscene(owner, child, slotIndex);
        if (Game1.activeClickableMenu is GrownChildGrowthCutsceneMenu)
        {
            ClearConfirmedGrowth();
            ModEntry.ModMonitor?.Log($"[GrownChildren][Growth] Growth cutscene opened for '{child.Name}' (slot {slotIndex}).", LogLevel.Info);
            return;
        }

        // Bounded retries: a cutscene that cannot be constructed (already logged as Error) is not retried forever
        _confirmedFailedOpens++;
        if (_confirmedFailedOpens >= MaxConfirmedFailedOpens)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Growth] Giving up on the growth cutscene for '{child.Name}' after {_confirmedFailedOpens} failed attempts today. Use the Family Hub button to retry.", LogLevel.Warn);
            ClearConfirmedGrowth();
        }
    }

    private void RetryConfirmedGrowth(ulong gameTick)
    {
        string tag = GrowthLaunchTagPrefix + (_confirmedChild?.Name ?? string.Empty);
        if (GrownChildMenuLauncher.IsPending(tag) || gameTick < _confirmedNextRetryTick)
            return;
        _confirmedNextRetryTick = gameTick + ConfirmedRetryIntervalTicks;

        if (!IsStillPromotable(_confirmedOwner, _confirmedChild))
        {
            ClearConfirmedGrowth();
            return;
        }

        ModEntry.ModMonitor?.Log($"[GrownChildren][Growth] Re-queuing confirmed growth cutscene for '{_confirmedChild?.Name}'.", LogLevel.Debug);
        EnqueueConfirmedGrowth(fromQuestionDialogue: false);
    }

    private void ClearConfirmedGrowth()
    {
        _confirmedOwner = null;
        _confirmedChild = null;
        _confirmedSlotIndex = 0;
        _confirmedNextRetryTick = 0UL;
        _confirmedFailedOpens = 0;
    }

    /// <summary>
    /// v9.0.1 Family Hub safety net ("Customize and grow up now"): starts the growth cutscene for a specific ready
    /// toddler from anywhere. Same eligibility as the hub card (age reached, not deferred, sibling spacing elapsed).
    /// </summary>
    public bool TryRequestGrowthFromHub(Farmer owner, string childName, out string reason)
    {
        reason = string.Empty;
        if (!Context.IsWorldReady || owner == null || string.IsNullOrWhiteSpace(childName))
        {
            reason = "WorldNotReady";
            return false;
        }

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
        {
            reason = "SystemInactive";
            return false;
        }

        var home = Utility.getHomeOfFarmer(owner);
        Child? child = home?.characters.OfType<Child>()
            .FirstOrDefault(c => c != null && string.Equals(c.Name, childName, StringComparison.OrdinalIgnoreCase));
        if (child == null || !IsStillPromotable(owner, child))
        {
            reason = "NotPromotable";
            return false;
        }
        if (reg.IsChildDeferredToday(owner.UniqueMultiplayerID, child.Name))
        {
            reason = "Deferred";
            return false;
        }

        int minDays = Math.Clamp(ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56, 1, 112);
        if (Math.Max(0, child.daysOld.Value - 55) < minDays)
        {
            reason = "TooYoung";
            return false;
        }

        var ownerProfiles = reg.GetAllProfiles()
            .Where(p => p != null && p.OwnerFarmerId == owner.UniqueMultiplayerID)
            .ToList();
        if (!GrownChildLiveQaService.Instance.IsActive && ownerProfiles.Count > 0)
        {
            int lastPromotedDay = ownerProfiles.Max(p => p.GrownOnTotalDay);
            if (lastPromotedDay > 0 && (Game1.Date.TotalDays - lastPromotedDay) < 28)
            {
                reason = "SiblingSpacing";
                return false;
            }
        }

        _promptShownToday = true;
        _pendingPromptArmed = false;
        ConfirmGrowth(owner, child, ResolveFreeSlot(ownerProfiles), fromQuestionDialogue: false);
        return true;
    }

    public static void ShowMorningGrowthDialogue(Farmer owner, Child child, int slotIndex)
    {
        if (Game1.currentLocation == null || owner == null || child == null)
            return;

        string childDisplay = string.IsNullOrWhiteSpace(child.displayName) ? child.Name : child.displayName;
        string question = I18n.Get("grown_child.growth.prompt_question", new { childName = childDisplay });

        // v9.0.1 Vanilla DialogueBox answers the LAST response on Escape / B / menu button, so the last option must be
        // the reversible 7-day deferral, never the "keep as toddler" choice (which used to lock growth permanently).
        var responses = new[]
        {
            new Response("grow_now", I18n.Get("grown_child.growth.opt_grow_now", new { childName = childDisplay })),
            new Response("keep_toddler", I18n.Get("grown_child.growth.opt_keep_toddler")),
            new Response("defer_week", I18n.Get("grown_child.growth.opt_defer_week"))
        };

        var loc = Game1.currentLocation;
        Execution.NpcActionExecutor.MarkVbDialogueOpened();
        loc.createQuestionDialogue(question, responses, (_, answer) =>
        {
            switch (answer)
            {
                case "grow_now":
                    // Defer safely past DialogueBox.receiveLeftClick() + tryOutro() shrink transition; v9.0.1 the
                    // confirmation is kept and retried until the cutscene really opens (protected launcher slot).
                    Instance.ConfirmGrowth(owner, child, slotIndex, fromQuestionDialogue: true);
                    break;

                case "defer_week":
                    GrownChildRegistryService.Instance.DeferChildGrowth(owner.UniqueMultiplayerID, child.Name, permanentKeepToddler: false, deferDays: 7);
                    Game1.addHUDMessage(new HUDMessage(I18n.Get("grown_child.growth.hud_deferred_week", new { childName = childDisplay }), HUDMessage.newQuest_type));
                    break;

                case "keep_toddler":
                    GrownChildRegistryService.Instance.DeferChildGrowth(owner.UniqueMultiplayerID, child.Name, permanentKeepToddler: true);
                    Game1.addHUDMessage(new HUDMessage(I18n.Get("grown_child.growth.hud_kept_toddler", new { childName = childDisplay }), HUDMessage.newQuest_type));
                    break;
            }
        });
    }

    public static void OpenGrowthCutscene(Farmer owner, Child? child, int slotIndex)
    {
        GrownChildMenuLauncher.TryRunImmediate("OpenGrowthCutscene", () =>
        {
            Game1.activeClickableMenu = new GrownChildGrowthCutsceneMenu(owner, child, slotIndex);
        });
    }

    public bool TryTriggerGrowthCutsceneForQa(out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }
        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null)
        {
            report = "Close any active menu, dialogue, or event first.";
            return false;
        }

        if (TryFindLocalEligibleToddler(ignoreDaysThreshold: true, out Child? child, out int slot) && child != null)
        {
            OpenGrowthCutscene(Game1.player, child, slot);
            report = $"Started atmospheric black-screen growth cutscene for toddler '{child.Name}' (slot {slot}, real promotion on confirm).";
            return true;
        }

        OpenGrowthCutscene(Game1.player, null, 0);
        report = "Started atmospheric black-screen growth cutscene in QA Preview mode (no toddler in FarmHouse; run 'vb_gc_spawn_toddler_test <Name> <male|female>' to test full promotion & Act 4 reveal).";
        return true;
    }

    public static void OpenCreatorForPromotion(Farmer owner, Child child, int slotIndex)
    {
        GrownChildMenuLauncher.TryRunImmediate("OpenCreatorForPromotion", () =>
        {
            var menu = GrownChildCreatorMenu.CreateForPromotion(owner, child, slotIndex, confirmedProfile =>
            {
                GrownChildGrowthCutsceneMenu.CompletePromotionReveal(owner, child, slotIndex, confirmedProfile);
            });

            Game1.activeClickableMenu = menu;
        });
    }
}
