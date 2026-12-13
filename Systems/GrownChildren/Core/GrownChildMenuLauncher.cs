using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Tick-driven, race-free menu & chained-dialogue launcher for Systems/GrownChildren.
/// Solves the SDV 1.6 DialogueBox.tryOutro() (~180-250ms shrink) race where fixed-ms
/// DelayedAction callbacks guarded by `Game1.activeClickableMenu != null` silently aborted
/// before DialogueBox cleared Game1.activeClickableMenu.
/// Zero Game1.ticks, zero Game1.viewport, zero Harmony patches, and mandatory error logging.
/// </summary>
public static class GrownChildMenuLauncher
{
    private sealed class PendingLaunch
    {
        public string Tag { get; init; } = string.Empty;
        public Farmer? Owner { get; init; }
        public Action OpenAction { get; init; } = null!;
        public bool FromQuestionDialogue { get; init; }
        public bool AllowDuringEvent { get; init; }
        public ulong EarliestTick { get; set; }
        public ulong ExpireTick { get; set; }
        public bool ForcedDialogueCleanup { get; set; }
        public bool Critical { get; init; }
        // v9.1.1 (Q04) FIFO queue: timers start when the launch reaches the head of the queue
        public ulong DelayTicks { get; init; }
        public ulong WaitTicks { get; init; }
        public bool Activated { get; set; }
    }

    /// <summary>v9.1.1 (Q04) Queued follow-ups wait for the previous dialogue to be answered (up to ~2 minutes).</summary>
    private const ulong QueuedFollowUpMinWaitTicks = 7200UL;
    private const int MaxQueuedLaunches = 8;

    /// <summary>
    /// v9.0.1 Player-confirmed launches (growth cutscene) wait up to ~10 minutes of real time for the game to be free
    /// (another NPC / spouse / birthday dialogue being read) instead of being dropped after ~2 seconds.
    /// </summary>
    private const ulong CriticalMaxWaitTicks = 36000UL;

    /// <summary>
    /// v9.1.1 (Q04) Regular launches are served in FIFO order (one per free frame) instead of "latest wins", so two
    /// decisions raised by the same action (e.g. old cottage + remote ranch strategy) are both shown. A launch with
    /// the same tag as a waiting one replaces it in place (deduplication).
    /// </summary>
    private static readonly List<PendingLaunch> _queue = new();

    /// <summary>
    /// v9.0.1 Protected slot: a regular <see cref="Enqueue"/> can never overwrite a pending critical launch.
    /// The critical launch is always served first.
    /// </summary>
    private static PendingLaunch? _criticalPending;

    /// <summary>
    /// Enqueues a menu or chained dialogue to open cleanly on a subsequent UpdateTicked frame,
    /// safely past any active DialogueBox.receiveLeftClick / tryOutro() or IClickableMenu.exitThisMenuNoSound().
    /// </summary>
    public static void Enqueue(
        string tag,
        Farmer? owner,
        Action openAction,
        bool fromQuestionDialogue = false,
        ulong minDelayTicks = 2UL,
        ulong maxWaitTicks = 120UL,
        bool allowDuringEvent = false,
        bool critical = false)
    {
        if (openAction == null)
            return;

        ulong now = ModEntry.CurrentTick;
        ulong delay = Math.Max(1UL, minDelayTicks);
        ulong wait = Math.Max(delay + 30UL, critical ? Math.Max(maxWaitTicks, CriticalMaxWaitTicks) : maxWaitTicks);
        string safeTag = string.IsNullOrWhiteSpace(tag) ? "UnnamedMenu" : tag;

        var req = new PendingLaunch
        {
            Tag = safeTag,
            Owner = owner,
            OpenAction = openAction,
            FromQuestionDialogue = fromQuestionDialogue,
            AllowDuringEvent = allowDuringEvent,
            EarliestTick = now + delay,
            ExpireTick = now + wait,
            ForcedDialogueCleanup = false,
            Critical = critical,
            DelayTicks = delay,
            WaitTicks = wait,
            Activated = true
        };

        if (critical)
        {
            if (_criticalPending != null && !string.Equals(_criticalPending.Tag, safeTag, StringComparison.Ordinal))
            {
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][MenuLauncher] Critical launch '{_criticalPending.Tag}' replaced by '{safeTag}'.",
                    LogLevel.Warn);
            }
            _criticalPending = req;
            return;
        }

        // Deduplicate: same tag replaces the waiting launch in place (keeps its turn in the queue)
        for (int i = 0; i < _queue.Count; i++)
        {
            if (string.Equals(_queue[i].Tag, safeTag, StringComparison.Ordinal))
            {
                if (i > 0)
                    Deactivate(req);
                _queue[i] = req;
                return;
            }
        }

        if (_queue.Count >= MaxQueuedLaunches)
        {
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][MenuLauncher] Launch queue full ({MaxQueuedLaunches}): oldest '{_queue[0].Tag}' dropped for '{safeTag}'.",
                LogLevel.Warn);
            _queue.RemoveAt(0);
            if (_queue.Count > 0)
                Activate(_queue[0], now);
        }

        if (_queue.Count > 0)
        {
            Deactivate(req);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][MenuLauncher] Launch '{safeTag}' queued behind '{_queue[_queue.Count - 1].Tag}' ({_queue.Count} waiting).",
                LogLevel.Trace);
        }
        _queue.Add(req);
    }

    private static void Deactivate(PendingLaunch req)
    {
        req.Activated = false;
    }

    /// <summary>Starts the timers of a launch that just reached the head of the FIFO queue.</summary>
    private static void Activate(PendingLaunch req, ulong now)
    {
        if (req.Activated)
            return;
        req.Activated = true;
        req.EarliestTick = now + req.DelayTicks;
        req.ExpireTick = now + Math.Max(req.WaitTicks, QueuedFollowUpMinWaitTicks);
        req.ForcedDialogueCleanup = false;
    }

    /// <summary>v9.0.1 True while a launch with this exact tag is waiting in the critical slot or the queue.</summary>
    public static bool IsPending(string tag)
    {
        if (_criticalPending != null && string.Equals(_criticalPending.Tag, tag, StringComparison.Ordinal))
            return true;
        for (int i = 0; i < _queue.Count; i++)
        {
            if (string.Equals(_queue[i].Tag, tag, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>v9.0.1 Drops any waiting launch whose tag starts with the given prefix (e.g. at day start).</summary>
    public static void CancelByTagPrefix(string tagPrefix)
    {
        if (string.IsNullOrEmpty(tagPrefix))
            return;
        if (_criticalPending != null && _criticalPending.Tag.StartsWith(tagPrefix, StringComparison.Ordinal))
            _criticalPending = null;
        bool headRemoved = _queue.Count > 0 && _queue[0].Tag.StartsWith(tagPrefix, StringComparison.Ordinal);
        _queue.RemoveAll(r => r.Tag.StartsWith(tagPrefix, StringComparison.Ordinal));
        if (headRemoved && _queue.Count > 0)
            Activate(_queue[0], ModEntry.CurrentTick);
    }

    private static void ClearSlot(PendingLaunch req, ulong now)
    {
        if (ReferenceEquals(_criticalPending, req))
        {
            _criticalPending = null;
            return;
        }
        int idx = _queue.IndexOf(req);
        if (idx < 0)
            return;
        _queue.RemoveAt(idx);
        if (idx == 0 && _queue.Count > 0)
            Activate(_queue[0], now);
    }

    /// <summary>
    /// Runs a menu/dialogue opening action immediately with full exception logging so no failure is ever silent.
    /// </summary>
    public static bool TryRunImmediate(string tag, Action openAction)
    {
        if (openAction == null)
            return false;

        try
        {
            openAction();
            return true;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][MenuLauncher] Failed immediate launch '{tag}': {ex}", LogLevel.Error);
            return false;
        }
    }

    public static void ClearAll()
    {
        _queue.Clear();
        _criticalPending = null;
    }

    /// <summary>
    /// Ticked every frame from SMAPI GameLoop.UpdateTicked (via GrownChildrenModuleHost)
    /// so it continues advancing cleanly even while a closing DialogueBox holds Game1.activeClickableMenu in Singleplayer.
    /// </summary>
    public static void OnUpdateTicked(ulong currentTick)
    {
        if (!Context.IsWorldReady || Game1.player == null)
        {
            _queue.Clear();
            _criticalPending = null;
            return;
        }

        // v9.0.1 A regular launch that expires while a critical one is being served is still dropped (and logged)
        if (_criticalPending != null && _queue.Count > 0 && _queue[0].Activated && currentTick > _queue[0].ExpireTick)
        {
            LogTimeout(_queue[0]);
            ClearSlot(_queue[0], currentTick);
        }

        PendingLaunch? req = _criticalPending;
        if (req == null && _queue.Count > 0)
        {
            req = _queue[0];
            Activate(req, currentTick);
        }
        if (req == null)
            return;

        if (currentTick < req.EarliestTick)
            return;

        if (currentTick > req.ExpireTick)
        {
            LogTimeout(req);
            ClearSlot(req, currentTick);
            return;
        }

        if ((!req.AllowDuringEvent && (Game1.eventUp || Game1.CurrentEvent != null))
            || Game1.fadeToBlack
            || Game1.globalFade
            || Game1.isWarping)
        {
            return;
        }

        // If transitioning out of a createQuestionDialogue, DialogueBox.tryOutro() keeps Game1.activeClickableMenu
        // assigned for ~180-250ms while shrinking. Finalize the closing question DialogueBox cleanly once we are
        // past receiveLeftClick(), then execute on the very next tick once Game1.activeClickableMenu is null.
        if (req.FromQuestionDialogue && Game1.activeClickableMenu is DialogueBox db)
        {
            if (!req.ForcedDialogueCleanup)
            {
                req.ForcedDialogueCleanup = true;
                try
                {
                    NpcActionExecutor.PrepareTransitionFromQuestionDialogue(req.Owner, Game1.currentLocation);
                    if (ReferenceEquals(Game1.activeClickableMenu, db))
                    {
                        db.closeDialogue();
                    }
                    if (ReferenceEquals(Game1.activeClickableMenu, db))
                    {
                        Game1.exitActiveMenu();
                    }
                    if (Game1.activeClickableMenu == null)
                    {
                        Game1.dialogueUp = false;
                        Game1.currentSpeaker = null;
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][MenuLauncher] Cleanup warning for '{req.Tag}': {ex.Message}", LogLevel.Debug);
                }
            }
            return;
        }

        // Wait cleanly if another menu or NPC dialogue is still finishing its close animation
        if (Game1.activeClickableMenu != null || Game1.dialogueUp)
            return;

        ClearSlot(req, currentTick);

        try
        {
            if (req.FromQuestionDialogue)
            {
                NpcActionExecutor.PrepareTransitionFromQuestionDialogue(req.Owner, Game1.currentLocation);
            }
            req.OpenAction();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][MenuLauncher] Failed to launch '{req.Tag}': {ex}", LogLevel.Error);
            try
            {
                NpcActionExecutor.EnsurePlayerControlReleased(req.Owner ?? Game1.player, Game1.currentLocation, forceWhileMenuClosing: true, allowForceCanMove: true);
            }
            catch (Exception releaseEx)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][MenuLauncher] Control release after failed launch '{req.Tag}' skipped: {releaseEx.Message}", LogLevel.Debug);
            }
        }
    }

    private static void LogTimeout(PendingLaunch req)
    {
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][MenuLauncher] Timed out waiting to launch '{req.Tag}' (critical={req.Critical}, activeMenu={Game1.activeClickableMenu?.GetType().Name ?? "null"}, dialogueUp={Game1.dialogueUp}, eventUp={Game1.eventUp}).",
            LogLevel.Warn);
    }
}
