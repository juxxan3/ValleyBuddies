using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Bridge;

/// <summary>
/// Harmony patches that handle NPC action interception, daily conversation bypass,
/// concurrent dialogue support, and instant vanilla fallback.
/// Supports both Offline Standalone mode and AliveNpcs Integrated mode.
/// </summary>
public static class DialogueBypassPatches
{
    private static IMonitor? _monitor;
    private static FieldInfo? _aliveTalks;
    private static MethodInfo? _isAiOut;
    private static MethodInfo? _canStartTalk;
    private static MethodInfo? _canResumeTalk;
    private static MethodInfo? _talkOfToday;
    private static MethodInfo? _forgetTalk;
    private static readonly Dictionary<string, Dialogue> _linesPutBack = new(StringComparer.OrdinalIgnoreCase);
    private static PropertyInfo? _currentNpcProp;
    private static readonly HashSet<string> _dailyAiTalkedPlayers = new(StringComparer.OrdinalIgnoreCase);

    private static readonly PerScreen<string?> _lastActiveItemId = new();
    private static readonly PerScreen<int> _lastActiveItemStack = new();
    private static readonly PerScreen<bool> _lastActiveItemCanBeGift = new();
    private static readonly PerScreen<string?> _lastActiveItemDisplayName = new();
    private static readonly PerScreen<StardewValley.Object?> _lastActiveItemObject = new();
    private static readonly PerScreen<int> _lastQuestProgress = new();
    private static readonly PerScreen<ulong> _lastOfflineMenuOpenTick = new();

    public static bool AllowVanillaTalkOnce
    {
        get => OfflineConversationBridge.AllowVanillaTalkOnce;
        set => OfflineConversationBridge.AllowVanillaTalkOnce = value;
    }

    public static void ResetDaily()
    {
        _dailyAiTalkedPlayers.Clear();
        _linesPutBack.Clear();
    }

    /// <summary>
    /// Ensures that talking to an NPC in AI mode counts toward the daily talk friendship points (+20) exactly like vanilla talk.
    /// </summary>
    public static void AwardDailyTalkFriendshipIfNeeded(NPC npc, Farmer? who)
    {
        if (npc == null) return;
        Farmer player = who ?? Game1.player;
        if (player == null) return;

        string key = $"{player.UniqueMultiplayerID}_{npc.Name}_{Game1.Date?.TotalDays ?? Game1.dayOfMonth}";
        if (_dailyAiTalkedPlayers.Contains(key)) return;
        _dailyAiTalkedPlayers.Add(key);

        try
        {
            if (player.friendshipData.TryGetValue(npc.Name, out var fd))
            {
                if (!fd.TalkedToToday)
                {
                    fd.TalkedToToday = true;
                    player.changeFriendship(20, npc);
                    _monitor?.Log($"Awarded +20 friendship and marked TalkedToToday for {player.Name} with {npc.Name}.", LogLevel.Debug);
                }
            }
            else
            {
                player.changeFriendship(20, npc);
                if (player.friendshipData.TryGetValue(npc.Name, out var fdNew))
                {
                    fdNew.TalkedToToday = true;
                }
                _monitor?.Log($"Awarded initial friendship and marked TalkedToToday for {player.Name} with {npc.Name}.", LogLevel.Debug);
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"Error awarding daily AI friendship to {npc.Name}: {ex.Message}", LogLevel.Trace);
        }
    }

    public static void Apply(Harmony harmony, IMonitor monitor)
    {
        _monitor = monitor;
        try
        {
            // 1. Always active patch on NPC.checkAction for dual mode
            var put = new GamePatch(harmony, typeof(DialogueBypassPatches), monitor);
            put.On("NPC.checkAction", static () => AccessTools.Method(typeof(NPC), nameof(NPC.checkAction), new[] { typeof(Farmer), typeof(GameLocation) }),
                prefix: nameof(CheckAction_Prefix), postfix: nameof(CheckAction_Postfix));
            put.On("Child.checkAction", static () => AccessTools.DeclaredMethod(typeof(StardewValley.Characters.Child), "checkAction", new[] { typeof(Farmer), typeof(GameLocation) }),
                prefix: nameof(ChildAction_Prefix));
            put.Tell();

            // 2. AliveNpcs specific patches (if AliveNpcs is present) — isolated try/catch per patch so one failure never aborts the rest
            Type? dialoguePatchesType = AccessTools.TypeByName("AliveNpcs.Patches.DialoguePatches");
            if (dialoguePatchesType != null)
            {
                _currentNpcProp = AccessTools.Property(dialoguePatchesType, "CurrentNpc");
                _aliveTalks = AccessTools.Field(dialoguePatchesType, "_dialogueManager");

                try
                {
                    var checkActionPrefix = AccessTools.Method(dialoguePatchesType, "NpcCheckAction_Prefix");
                    if (checkActionPrefix != null)
                    {
                        harmony.Patch(checkActionPrefix,
                            prefix: new HarmonyMethod(typeof(DialogueBypassPatches), nameof(DialoguePatches_NpcCheckAction_Prefix)));
                    }
                }
                catch (Exception ex) { _monitor.Log($"DialogueBypassPatches NpcCheckAction_Prefix note: {ex.Message}", LogLevel.Warn); }

                try
                {
                    var onClosedMethod = AccessTools.Method(dialoguePatchesType, "OnDialogueBoxClosed");
                    if (onClosedMethod != null)
                    {
                        harmony.Patch(onClosedMethod,
                            postfix: new HarmonyMethod(typeof(DialogueBypassPatches), nameof(DialoguePatches_OnDialogueBoxClosed_Postfix)));
                    }
                }
                catch (Exception ex) { _monitor.Log($"DialogueBypassPatches OnDialogueBoxClosed note: {ex.Message}", LogLevel.Warn); }
            }

            Type? dialogueManagerType = AccessTools.TypeByName("AliveNpcs.Managers.DialogueManager");
            if (dialogueManagerType != null)
            {
                _isAiOut = AccessTools.Method(dialogueManagerType, "IsAiDialogueUnavailableNow", Type.EmptyTypes);
                _canStartTalk = AccessTools.Method(dialogueManagerType, "CanStartDailyDialogue", new[] { typeof(string) });
                _canResumeTalk = AccessTools.Method(dialogueManagerType, "CanResumeDailyConversation", new[] { typeof(string) });
                try
                {
                    if (_canStartTalk != null)
                    {
                        harmony.Patch(_canStartTalk,
                            prefix: new HarmonyMethod(typeof(DialogueBypassPatches), nameof(CanStartDailyDialogue_Prefix)));
                    }
                }
                catch (Exception ex) { _monitor.Log($"DialogueBypassPatches CanStartDailyDialogue note: {ex.Message}", LogLevel.Warn); }

                try
                {
                    _talkOfToday = AccessTools.Method(dialogueManagerType, "GetNpcDialogueState", new[] { typeof(string) });
                    _forgetTalk = AccessTools.Method(dialogueManagerType, "InvalidateNpcDialogueCache", new[] { typeof(string) });
                    var newTalkMethod = AccessTools.Method(dialogueManagerType, "GenerateOnDemandDialogueAsync");
                    if (newTalkMethod != null && _talkOfToday != null && _forgetTalk != null)
                    {
                        harmony.Patch(newTalkMethod,
                            prefix: new HarmonyMethod(typeof(DialogueBypassPatches), nameof(GenerateOnDemandDialogue_Prefix)));
                    }
                    else
                    {
                        _monitor.Log("This version of AliveNpcs starts its talks in another way, so companions keep its daily limit.", LogLevel.Warn);
                    }
                }
                catch (Exception ex) { _monitor.Log($"DialogueBypassPatches GenerateOnDemandDialogueAsync note: {ex.Message}", LogLevel.Warn); }
            }
        }
        catch (Exception ex)
        {
            _monitor.Log($"DialogueBypassPatches note: {ex.Message}", LogLevel.Trace);
        }
    }

    public static bool CheckAction_Prefix(NPC __instance, [HarmonyArgument(0)] Farmer who, [HarmonyArgument(1)] GameLocation l, ref bool __result)
    {
        try
        {
            if (ModEntry.Config?.EnableMod == false) return true;
            if (__instance == null || who == null) return true;

            // v4.5.3: Si es el cónyuge del jugador durmiendo en la cama dentro de la casa y SU cónyuge interactúa con él
            bool isWhoSpouse = Execution.NpcActionExecutor.GetAllSpousesAndRoommatesForFarmer(who)
                .Any(s => string.Equals(s, __instance.Name, StringComparison.OrdinalIgnoreCase));
            if (isWhoSpouse && __instance.isSleeping.Value && (__instance.currentLocation is StardewValley.Locations.FarmHouse || __instance.currentLocation is StardewValley.Locations.Cabin || __instance.currentLocation?.NameOrUniqueName.Contains("Cabin") == true))
            {
                if (Execution.NpcActionExecutor.Instance != null && Execution.NpcActionExecutor.Instance.TryGetSpouseHomeState(__instance.Name, out var sState))
                {
                    sState.WokeUpByPlayerTonight = true;
                    Execution.NpcActionExecutor.WakeAndExtractNpcFromBed(__instance, __instance.currentLocation, null, who);
                    int v = Game1.random.Next(1, 3);
                    string whisper = Utilities.I18n.Get($"spouse.home.sleep_whisper.v{v}", new { playerName = who.displayName ?? who.Name, npcName = __instance.displayName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(__instance, whisper, 3500);
                    __result = true;
                    return false;
                }
            }

            // v7.2.0: DisableCompanionMenuInMines must block accidental clicks in Mines/Skull Cavern/Volcano
            // in BOTH OfflineStandalone and AliveNpcsIntegrated modes (while still allowing explicit Talk from Quick Bar/Mini-HUD).
            if (!IsFreeChatTriggered
                && !OfflineConversationBridge.AllowVanillaTalkOnce
                && ModEntry.Config?.DisableCompanionMenuInMines == true
                && NpcActionExecutor.Instance != null
                && NpcActionExecutor.Instance.IsManagedCompanion(__instance.Name)
                && NpcActionExecutor.IsUndergroundDangerLocation(l ?? __instance.currentLocation))
            {
                __result = false;
                return false;
            }

            // v13.1.1 a phone: what they wanted to tell the player goes before the wheel of clouds and before any other talk
            if (IsToldFirst(__instance, who))
            {
                __result = true;
                return false;
            }

            if (ModEntry.ConversationBridge.Mode == ConversationBridgeMode.OfflineStandalone)
            {
                if (OfflineConversationBridge.AllowVanillaTalkOnce)
                {
                    CaptureGiftInteractionTelemetry(who, __instance);
                    return true;
                }

                bool isCompanion = NpcActionExecutor.Instance != null && NpcActionExecutor.Instance.IsManagedCompanion(__instance.Name);
                if (isCompanion)
                {
                    if (HasGiftOrQuestForNpc(who, __instance))
                    {
                        CaptureGiftInteractionTelemetry(who, __instance);
                        return true;
                    }

                    if (_lastOfflineMenuOpenTick.Value > 0UL
                        && ModEntry.CurrentTick >= _lastOfflineMenuOpenTick.Value
                        && ModEntry.CurrentTick - _lastOfflineMenuOpenTick.Value < 20UL)
                    {
                        __result = true;
                        return false;
                    }
                    _lastOfflineMenuOpenTick.Value = ModEntry.CurrentTick;

                    __result = true;
                    DelayedAction.functionAfterDelay(() =>
                    {
                        if (Context.IsWorldReady && Game1.activeClickableMenu == null && !Game1.dialogueUp)
                        {
                            NpcActionExecutor.Instance?.HandlePlayerInteraction(__instance, who);
                        }
                    }, 50);
                    return false;
                }

                // Not a companion: capture interaction telemetry
                CaptureGiftInteractionTelemetry(who, __instance);
                return true;
            }

            // Integrated mode: this only runs when AliveNpcs leaves the answer to the base game (its AI is off, or it failed),
            // so a companion needs a normal line to say
            if (who.ActiveObject == null && (IsFreeChatTriggered || HasNoDailyLimit(__instance.Name)))
                RestoreVanillaDialogue(__instance, who);

            // Also capture gift telemetry for CompanionGiftReactionService
            CaptureGiftInteractionTelemetry(who, __instance);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"Error in CheckAction_Prefix: {ex}", LogLevel.Trace);
        }

        return true;
    }

    private static bool IsToldFirst(NPC npc, Farmer who) =>
        Utilities.PhoneScreen.IsPhone && who.IsLocalPlayer && !IsFreeChatTriggered && !OfflineConversationBridge.AllowVanillaTalkOnce && Systems.TogetherModule.Greets(npc);

    /// <summary>v13.1.1 The little ones answer in their own way when the game talks to them, so on a phone what they want is asked here.</summary>
    public static bool ChildAction_Prefix(StardewValley.Characters.Child __instance, [HarmonyArgument(0)] Farmer who, ref bool __result)
    {
        try
        {
            if (ModEntry.Config?.EnableMod == false || __instance == null || who == null || !IsToldFirst(__instance, who))
                return true;
            __result = true;
            return false;
        }
        catch (Exception ex)
        {
            _monitor?.Log($"Error in ChildAction_Prefix: {ex}", LogLevel.Trace);
            return true;
        }
    }

    private static void CaptureGiftInteractionTelemetry(Farmer who, NPC npc)
    {
        var activeObj = who?.ActiveObject;
        _lastActiveItemId.Value = activeObj?.QualifiedItemId;
        _lastActiveItemStack.Value = activeObj?.Stack ?? 0;
        _lastActiveItemCanBeGift.Value = activeObj != null && (activeObj.canBeGivenAsGift() || activeObj.QualifiedItemId == "(O)458");
        _lastActiveItemDisplayName.Value = activeObj?.DisplayName;
        _lastActiveItemObject.Value = activeObj;
        _lastQuestProgress.Value = who != null && npc != null ? CaptureQuestProgress(who, npc) : 0;
    }

    public static void CheckAction_Postfix(NPC __instance, [HarmonyArgument(0)] Farmer who, [HarmonyArgument(1)] GameLocation l, ref bool __result)
    {
        try
        {
            if (__instance == null || who == null) return;

            int currentStack = who.ActiveObject?.Stack ?? 0;
            string? currentId = who.ActiveObject?.QualifiedItemId;

            bool objectConsumedOrReduced = _lastActiveItemStack.Value > 0 &&
                (currentId != _lastActiveItemId.Value || currentStack < _lastActiveItemStack.Value);

            int currentQuest = CaptureQuestProgress(who, __instance);
            bool questAdvanced = currentQuest > _lastQuestProgress.Value;
            bool wasGiftable = _lastActiveItemCanBeGift.Value;
            string? giftedItemName = _lastActiveItemDisplayName.Value;
            StardewValley.Object? giftedItemObj = _lastActiveItemObject.Value;

            _lastActiveItemStack.Value = 0;
            _lastActiveItemCanBeGift.Value = false;
            _lastActiveItemDisplayName.Value = null;
            _lastActiveItemObject.Value = null;

            if (ModEntry.ConversationBridge.Mode == ConversationBridgeMode.OfflineStandalone)
            {
                if (objectConsumedOrReduced || questAdvanced)
                {
                    PostDialogueInviteMonitor.SuppressCurrentInteraction(__instance.Name);
                }
            }

            if (objectConsumedOrReduced && !questAdvanced && wasGiftable)
            {
                CompanionGiftReactionService.Instance.TryReactToGiftGiven(who, __instance, giftedItemName, giftedItem: giftedItemObj);
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"Error in CheckAction_Postfix: {ex}", LogLevel.Trace);
        }
    }

    private static bool HasGiftOrQuestForNpc(Farmer who, NPC npc)
    {
        if (who == null || npc == null) return false;

        if (who.ActiveObject != null)
        {
            var obj = who.ActiveObject;
            if (obj.canBeGivenAsGift())
                return true;

            if (obj.QualifiedItemId == "(O)458" || obj.QualifiedItemId == "(O)460" || obj.QualifiedItemId == "(O)809")
                return true;

            if (who.questLog != null)
            {
                foreach (var q in who.questLog)
                {
                    if (q is ItemDeliveryQuest idq && !idq.completed.Value)
                    {
                        if (string.Equals(idq.target.Value, npc.Name, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(idq.target.Value, npc.displayName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (idq.ItemId.Value == obj.QualifiedItemId || idq.ItemId.Value == obj.ItemId)
                                return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static int CaptureQuestProgress(Farmer who, NPC npc)
    {
        int progress = 0;
        try
        {
            if (who.questLog != null)
            {
                foreach (var q in who.questLog)
                {
                    if (q.completed.Value) progress += 1000;
                    if (q is ItemDeliveryQuest idq)
                    {
                        if (string.Equals(idq.target.Value, npc.Name, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(idq.target.Value, npc.displayName, StringComparison.OrdinalIgnoreCase))
                        {
                            progress += 100;
                        }
                    }
                }
            }
            if (Game1.player?.team?.specialOrders != null)
            {
                foreach (var so in Game1.player.team.specialOrders)
                {
                    if (so.objectives != null)
                    {
                        foreach (var obj in so.objectives)
                        {
                            progress += obj.GetCount();
                        }
                    }
                }
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        return progress;
    }

    /// <summary>Whether AliveNpcs still has something to say for this neighbor today: a talk to go on with, or a new one.</summary>
    private static bool HasMoreToSay(string npcName)
    {
        try
        {
            object? talks = _aliveTalks?.GetValue(null);
            if (talks == null || _isAiOut?.Invoke(talks, null) is not false) return false;

            object[] who = { npcName };
            return _canStartTalk?.Invoke(talks, who) is true || _canResumeTalk?.Invoke(talks, who) is true;
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"AliveNpcs could not be asked whether it has more to say: {ex.Message}", LogLevel.Trace);
            return false;
        }
    }

    /// <summary>
    /// The normal line of the day, which is put back after each talk, is only for when AliveNpcs has nothing else to say.
    /// If it stayed there, the neighbor would say it again instead of going on with the talk.
    /// </summary>
    private static void TakeAwayLinePutBack(NPC npc)
    {
        if (_linesPutBack.TryGetValue(npc.Name, out var line) && npc.CurrentDialogue is { Count: > 0 } lines
            && ReferenceEquals(lines.Peek(), line) && HasMoreToSay(npc.Name))
            lines.Clear();
    }

    private static bool HasNoDailyLimit(string npcName) =>
        ModEntry.Config?.BypassDailyLimitWhenFollowing == true && NpcActionExecutor.Instance?.IsManagedCompanion(npcName) == true;

    public static bool CanStartDailyDialogue_Prefix([HarmonyArgument(0)] string npcName, ref bool __result)
    {
        try
        {
            if (HasNoDailyLimit(npcName))
            {
                __result = true;
                return false;
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        return true;
    }

    /// <summary>
    /// AliveNpcs decides by itself whether a talk was left halfway, and goes on with it from the last line. It only comes here for a new talk.
    /// If today's talk with a companion is already over, it is put away first, so the next one starts with a new line that knows
    /// what was said before, and not with the first line of the day again.
    /// </summary>
    public static void GenerateOnDemandDialogue_Prefix(object __instance, [HarmonyArgument(0)] string npcName)
    {
        try
        {
            if (!HasNoDailyLimit(npcName)) return;

            object? talk = _talkOfToday?.Invoke(__instance, new object[] { npcName });
            if (talk != null && AccessTools.Property(talk.GetType(), "TalkedToday")?.GetValue(talk) is true)
                _forgetTalk?.Invoke(__instance, new object[] { npcName });
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"The next talk with {npcName} could not be prepared: {ex.Message}", LogLevel.Trace);
        }
    }

    public static bool DialoguePatches_NpcCheckAction_Prefix([HarmonyArgument("__instance")] NPC? npc, Farmer who, GameLocation l, ref bool __result)
    {
        try
        {
            if (npc == null) return true;
            if (!IsFreeChatTriggered
                && !OfflineConversationBridge.AllowVanillaTalkOnce
                && ModEntry.Config?.DisableCompanionMenuInMines == true
                && NpcActionExecutor.Instance != null
                && NpcActionExecutor.Instance.IsManagedCompanion(npc.Name)
                && NpcActionExecutor.IsUndergroundDangerLocation(l ?? npc.currentLocation))
            {
                __result = false;
                return false;
            }
            // v13.1.1 a phone: what they wanted to tell the player goes first here as well
            if (who != null && IsToldFirst(npc, who))
            {
                __result = false;
                return false;
            }
            AwardDailyTalkFriendshipIfNeeded(npc, who);
            TakeAwayLinePutBack(npc);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        return true;
    }

    public static void DialoguePatches_OnDialogueBoxClosed_Postfix()
    {
        try
        {
            NPC? npc = null;
            if (_currentNpcProp != null)
            {
                npc = _currentNpcProp.GetValue(null) as NPC;
            }
            if (npc == null && Game1.currentSpeaker != null)
            {
                npc = Game1.currentSpeaker;
            }
            if (npc == null) return;

            Farmer player = Game1.player;
            AwardDailyTalkFriendshipIfNeeded(npc, player);
            RestoreVanillaDialogue(npc, player);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }

    /// <summary>
    /// Loads canonical Stardew Valley dialogue for the NPC if empty without clearing daily friendship talk state.
    /// </summary>
    public static void RestoreVanillaDialogue(NPC npc, Farmer? who)
    {
        if (npc == null) return;
        try
        {
            Farmer player = who ?? Game1.player;
            AwardDailyTalkFriendshipIfNeeded(npc, player);

            // Drop stale endOfRouteMessage if the NPC is no longer at their active schedule destination map
            if (!string.IsNullOrEmpty(npc.endOfRouteMessage.Value) && npc.Schedule != null && npc.Schedule.Count > 0)
            {
                int? latestKey = null;
                foreach (int k in npc.Schedule.Keys)
                {
                    if (k <= Game1.timeOfDay && (!latestKey.HasValue || k > latestKey.Value))
                        latestKey = k;
                }
                if (latestKey.HasValue && npc.Schedule.TryGetValue(latestKey.Value, out var schedDesc) && schedDesc != null)
                {
                    if (!string.IsNullOrWhiteSpace(schedDesc.targetLocationName) &&
                        !string.Equals(schedDesc.targetLocationName, npc.currentLocation?.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        npc.endOfRouteMessage.Value = null;
                    }
                }
            }

            // Load vanilla canonical dialogue stack if empty
            if (npc.CurrentDialogue == null || npc.CurrentDialogue.Count == 0)
            {
                MethodInfo? loadMethod = AccessTools.Method(typeof(NPC), "loadCurrentDialogue");
                if (loadMethod != null)
                {
                    var st = loadMethod.Invoke(npc, null) as Stack<Dialogue>;
                    if (st != null && st.Count > 0)
                    {
                        npc.CurrentDialogue = st;
                        _linesPutBack[npc.Name] = st.Peek();
                        return;
                    }
                }

                // Fallback from raw character dialogue dict if loadCurrentDialogue produced 0 lines
                var dict = Game1.content.Load<Dictionary<string, string>>($"Characters/Dialogue/{npc.Name}");
                if (dict != null && dict.Count > 0)
                {
                    string dayKey = Game1.shortDayDisplayNameFromDayOfSeason(Game1.dayOfMonth);
                    if (!dict.TryGetValue(dayKey, out var line) || string.IsNullOrEmpty(line))
                    {
                        line = dict.Values.FirstOrDefault();
                    }
                    if (!string.IsNullOrEmpty(line))
                    {
                        npc.CurrentDialogue = new Stack<Dialogue>();
                        npc.CurrentDialogue.Push(new Dialogue(npc, null, line));
                        _linesPutBack[npc.Name] = npc.CurrentDialogue.Peek();
                    }
                }
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }

    public static bool IsFreeChatTriggered { get; set; } = false;

    /// <summary>
    /// Starts to talk with a companion, or goes on with the talk that was left halfway: AliveNpcs knows which of the two it is.
    /// </summary>
    public static void TriggerFreeChat(NPC npc, Farmer? targetFarmer = null)
    {
        Farmer who = targetFarmer ?? Game1.player;
        if (npc == null || who == null) return;
        var loc = who.currentLocation ?? Game1.currentLocation;
        if (loc == null) return;

        try
        {
            IsFreeChatTriggered = true;
            npc.controller = null;
            npc.Halt();
            npc.faceTowardFarmerForPeriod(3000, 3, false, who);

            who.CanMove = true;
            if (Game1.activeClickableMenu is DialogueBox)
            {
                Game1.exitActiveMenu();
                Game1.dialogueUp = false;
            }

            bool bypassDaily = NpcActionExecutor.Instance?.IsManagedCompanion(npc.Name) == true
                && ModEntry.Config?.BypassDailyLimitWhenFollowing == true;

            int pointsBefore = who.friendshipData.TryGetValue(npc.Name, out var fdBefore) ? fdBefore.Points : 0;
            bool hadTalkedBefore = fdBefore?.TalkedToToday == true;

            AwardDailyTalkFriendshipIfNeeded(npc, who);
            int pointsAfterDailyAward = who.friendshipData.TryGetValue(npc.Name, out var fdAfterDaily) ? fdAfterDaily.Points : pointsBefore;

            if (bypassDaily)
            {
                if (who != null && who.friendshipData.TryGetValue(npc.Name, out var fd))
                {
                    fd.TalkedToToday = false;
                }
            }

            RestoreVanillaDialogue(npc, who);

            bool actionHandled = npc.checkAction(who, loc);

            // Prevent infinite +20 daily talk friendship exploit when bypassDaily cleared TalkedToToday
            if (bypassDaily && who != null && who.friendshipData.TryGetValue(npc.Name, out var fdPost))
            {
                if (hadTalkedBefore || fdPost.Points > pointsAfterDailyAward)
                {
                    fdPost.Points = pointsAfterDailyAward;
                }
                fdPost.TalkedToToday = true;
            }
            // The normal line is for when AliveNpcs cannot talk. If it can, it may still be thinking of what to say, and nothing else is opened in the meantime
            if (!actionHandled && !HasMoreToSay(npc.Name) && Game1.activeClickableMenu == null && npc.CurrentDialogue != null && npc.CurrentDialogue.Count > 0)
            {
                var d = npc.CurrentDialogue.Pop();
                Game1.activeClickableMenu = new DialogueBox(d);
            }
        }
        catch (Exception ex)
        {
            _monitor?.Log($"TriggerFreeChat error: {ex.Message}", LogLevel.Trace);
            try
            {
                who.CanMove = true;
                if (npc.CurrentDialogue != null && npc.CurrentDialogue.Count > 0)
                {
                    var d = npc.CurrentDialogue.Pop();
                    Game1.activeClickableMenu = new DialogueBox(d);
                }
                else
                {
                    npc.checkAction(who, loc);
                }
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }
        finally
        {
            IsFreeChatTriggered = false;
        }
    }
}
