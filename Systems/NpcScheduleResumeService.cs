namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Pathfinding;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;

/// <summary>
/// Safely restores vanilla NPC schedule movement after temporary physical approaches
/// or companion dismissal, including physical walk-back (native PathFindController + custom A* fallback)
/// with anti-freeze watchdog (8s total or 2.5s stuck -> clean snap to schedule tile).
/// Host-only, uses unified ModEntry.CurrentTick clock.
/// </summary>
public sealed class NpcScheduleResumeService
{
    public static NpcScheduleResumeService Instance { get; } = new();

    private const ulong MaxWatchdogTicks = 3600UL;     // 60s max wait for dialogue to close
    private const ulong ReturnWalkTimeoutTicks = 480UL; // 8s max physical walk-back before clean snap
    private const ulong StuckSnapTimeoutTicks = 150UL;  // 2.5s without moving > 4px -> clean snap

    private sealed class PendingScheduleResume
    {
        public string NpcName { get; set; } = string.Empty;
        public ulong EnqueuedTick { get; set; }
        public ulong MaxWatchdogTick { get; set; }
        public ulong DelayAfterCloseTicks { get; set; }
        public ulong DialogueClosedAtTick { get; set; }

        // Physical walk-back phase
        public bool IsReturningToScheduleTile { get; set; }
        public string ReturnMapName { get; set; } = string.Empty;
        public Point ReturnWalkTile { get; set; }
        public Point ReturnTargetTile { get; set; }
        public int ReturnFacingDirection { get; set; } = 2;
        public int SourceScheduleKey { get; set; } = -1;
        public ulong WalkTimeoutTick { get; set; }
        public Vector2 LastProgressPos { get; set; }
        public ulong LastProgressTick { get; set; }
        public NpcJob ScratchJob { get; set; } = new();
    }

    private readonly Dictionary<string, PendingScheduleResume> _pending = new(StringComparer.OrdinalIgnoreCase);

    public void ResetDaily()
    {
        foreach (string npcName in _pending.Keys.ToList())
        {
            var npc = Game1.getCharacterFromName(npcName);
            if (npc != null)
            {
                npc.farmerPassesThrough = false;
                npc.followSchedule = true;
            }
        }
        _pending.Clear();
    }

    public void ResetAll() => ResetDaily();

    public bool IsNpcResuming(string? npcName)
        => !string.IsNullOrWhiteSpace(npcName) && _pending.ContainsKey(npcName);

    public void CancelForNpc(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return;
        if (_pending.Remove(npcName))
        {
            var npc = Game1.getCharacterFromName(npcName);
            if (npc != null)
            {
                bool keepPassThrough = ModEntry.Config?.WalkThroughCompanions == true
                    && NpcActionExecutor.Instance?.IsManagedCompanion(npc.Name) == true;
                if (!keepPassThrough)
                    npc.farmerPassesThrough = false;
                npc.followSchedule = true;
            }
        }
    }

    public void QueueResumeAfterDialogue(NPC? npc, ulong delayTicksAfterDialogueCloses = 30UL)
    {
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name)) return;
        if (!Context.IsWorldReady || !Context.IsMainPlayer) return;

        ulong now = ModEntry.CurrentTick;
        ulong delay = delayTicksAfterDialogueCloses == 0UL ? 1UL : delayTicksAfterDialogueCloses;

        _pending[npc.Name] = new PendingScheduleResume
        {
            NpcName = npc.Name,
            EnqueuedTick = now,
            MaxWatchdogTick = now + MaxWatchdogTicks,
            DelayAfterCloseTicks = delay,
            DialogueClosedAtTick = 0UL
        };
    }

    /// <summary>
    /// Walks an NPC physically back to their active schedule tile on expectedMapName using native PathFindController,
    /// falling back to ValleyBuddies A* (FindCustomPath) and an anti-freeze watchdog (8s / 2.5s stuck -> clean snap).
    /// </summary>
    public void WalkBackToScheduleTileOrSnap(NPC? npc, string expectedMapName, Point targetTile, int targetFacing)
    {
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name)) return;
        if (!Context.IsWorldReady || !Context.IsMainPlayer) return;

        var loc = npc.currentLocation;
        if (loc == null) return;
        if (!string.Equals(loc.Name, expectedMapName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(loc.NameOrUniqueName, expectedMapName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        int clampedFacing = Math.Clamp(targetFacing, 0, 3);
        npc.DirectionsToNewLocation = null;

        // Already at or right next to targetTile: finalize cleanly
        if (Vector2.Distance(npc.Tile, targetTile.ToVector2()) <= 1.2f)
        {
            FinalizeNpcAtScheduleSpot(npc, clampedFacing);
            _pending.Remove(npc.Name);
            return;
        }

        Point walkTile = NpcActionExecutor.IsTileWalkable(loc, targetTile, npc, ignoreDynamicCharacters: true)
            ? targetTile
            : NpcActionExecutor.GetAdjacentWalkableTile(loc, targetTile, npc.TilePoint, npc);

        if (Vector2.Distance(npc.Tile, walkTile.ToVector2()) <= 1.2f)
        {
            FinalizeNpcAtScheduleSpot(npc, clampedFacing);
            _pending.Remove(npc.Name);
            return;
        }

        // Step 1: Try native PathFindController
        npc.controller = null;
        npc.temporaryController = null;
        try
        {
            npc.controller = new PathFindController(npc, loc, walkTile, clampedFacing);
        }
        catch
        {
            npc.controller = null;
        }

        // Step 2: If native path failed, immediately build A* path via NpcActionExecutor.FindCustomPath
        if (npc.controller?.pathToEndPoint == null || npc.controller.pathToEndPoint.Count == 0)
        {
            npc.controller = null;
            try
            {
                Stack<Point>? customPath = NpcActionExecutor.FindCustomPath(loc, npc.TilePoint, walkTile, npc, maxExpansions: 4500);
                if (customPath != null && customPath.Count > 0)
                {
                    npc.controller = new PathFindController(customPath, npc, loc)
                    {
                        finalFacingDirection = clampedFacing
                    };
                }
            }
            catch
            {
                npc.controller = null;
            }
        }

        ulong now = ModEntry.CurrentTick;
        npc.farmerPassesThrough = true;
        npc.followSchedule = true;
        npc.ignoreScheduleToday = false;

        _pending[npc.Name] = new PendingScheduleResume
        {
            NpcName = npc.Name,
            EnqueuedTick = now,
            MaxWatchdogTick = now + ReturnWalkTimeoutTicks,
            IsReturningToScheduleTile = true,
            ReturnMapName = loc.NameOrUniqueName,
            ReturnWalkTile = walkTile,
            ReturnTargetTile = targetTile,
            ReturnFacingDirection = clampedFacing,
            SourceScheduleKey = FindLatestScheduleKey(npc) ?? -1,
            WalkTimeoutTick = now + ReturnWalkTimeoutTicks,
            LastProgressPos = npc.Position,
            LastProgressTick = now,
            ScratchJob = new NpcJob
            {
                NpcName = npc.Name,
                Kind = JobKind.ComeHere,
                CreatedTick = unchecked((int)now)
            }
        };
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer) return;
        if (_pending.Count == 0) return;

        foreach (var kv in _pending.ToList())
        {
            var entry = kv.Value;
            var npc = Game1.getCharacterFromName(entry.NpcName);
            if (npc == null)
            {
                _pending.Remove(kv.Key);
                continue;
            }

            if (ShouldAbortResumeBecauseNpcWasClaimed(npc.Name))
            {
                bool keepPassThrough = ModEntry.Config?.WalkThroughCompanions == true
                    && NpcActionExecutor.Instance?.IsManagedCompanion(npc.Name) == true;
                if (!keepPassThrough)
                    npc.farmerPassesThrough = false;
                _pending.Remove(kv.Key);
                continue;
            }

            if (entry.IsReturningToScheduleTile)
            {
                AdvancePhysicalReturnToScheduleTile(npc, entry, gameTick, kv.Key);
                continue;
            }

            bool watchdogExpired = gameTick >= entry.MaxWatchdogTick;
            bool inDialogueWithNpc = Game1.dialogueUp && ReferenceEquals(Game1.currentSpeaker, npc);
            bool inEvent = Game1.eventUp || npc.currentLocation?.currentEvent != null;

            if (!watchdogExpired && (inDialogueWithNpc || inEvent))
            {
                entry.DialogueClosedAtTick = 0UL;
                continue;
            }

            if (!watchdogExpired)
            {
                if (entry.DialogueClosedAtTick == 0UL)
                {
                    entry.DialogueClosedAtTick = gameTick;
                    continue;
                }

                if (gameTick - entry.DialogueClosedAtTick < entry.DelayAfterCloseTicks)
                    continue;
            }

            if (!TryRestoreVanillaOrQueuePhysicalReturn(npc, entry, gameTick))
            {
                _pending.Remove(kv.Key);
            }
        }
    }

    private void AdvancePhysicalReturnToScheduleTile(NPC npc, PendingScheduleResume entry, ulong gameTick, string key)
    {
        bool inEvent = Game1.eventUp || npc.currentLocation?.currentEvent != null;
        if (inEvent || npc.currentLocation == null
            || !string.Equals(npc.currentLocation.NameOrUniqueName, entry.ReturnMapName, StringComparison.OrdinalIgnoreCase))
        {
            FinalizeNpcAtScheduleSpot(npc, entry.ReturnFacingDirection);
            _pending.Remove(key);
            return;
        }

        // If the vanilla schedule just rolled over to a newer block, let vanilla take over cleanly
        int? latestKeyNow = FindLatestScheduleKey(npc);
        if (latestKeyNow.HasValue && entry.SourceScheduleKey >= 0 && latestKeyNow.Value > entry.SourceScheduleKey)
        {
            FinalizeNpcAtScheduleSpot(npc, entry.ReturnFacingDirection);
            try { npc.checkSchedule(latestKeyNow.Value); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
            _pending.Remove(key);
            return;
        }

        // Track actual movement progress
        if (Vector2.Distance(npc.Position, entry.LastProgressPos) > 4f)
        {
            entry.LastProgressPos = npc.Position;
            entry.LastProgressTick = gameTick;
        }

        float distWalk = Vector2.Distance(npc.Tile, entry.ReturnWalkTile.ToVector2());
        float distTarget = Vector2.Distance(npc.Tile, entry.ReturnTargetTile.ToVector2());
        if (distWalk <= 1.25f || distTarget <= 1.25f)
        {
            FinalizeNpcAtScheduleSpot(npc, entry.ReturnFacingDirection);
            _pending.Remove(key);
            return;
        }

        bool totalTimedOut = gameTick >= entry.WalkTimeoutTick;
        bool stuckTimedOut = gameTick >= entry.LastProgressTick + StuckSnapTimeoutTicks;

        if (totalTimedOut || stuckTimedOut)
        {
            // Clean anti-freeze snap to safe schedule tile so the NPC NEVER freezes facing a wall
            var loc = npc.currentLocation;
            Point snapTile = (loc.isTileOnMap(entry.ReturnWalkTile) && NpcActionExecutor.IsTileWalkable(loc, entry.ReturnWalkTile, npc, ignoreDynamicCharacters: true))
                ? entry.ReturnWalkTile
                : (loc.isTileOnMap(entry.ReturnTargetTile) ? entry.ReturnTargetTile : npc.TilePoint);

            npc.Position = new Vector2(snapTile.X * 64f, snapTile.Y * 64f);
            FinalizeNpcAtScheduleSpot(npc, entry.ReturnFacingDirection);
            _pending.Remove(key);
            return;
        }

        // If controller dropped early while still far away, step via MoveTowardsInternal
        if ((npc.controller == null || npc.controller.pathToEndPoint == null || npc.controller.pathToEndPoint.Count == 0) && gameTick % 10 == 0)
        {
            NpcActionExecutor.MoveTowardsInternal(entry.ScratchJob, npc, npc.currentLocation, entry.ReturnWalkTile, gameTick);
        }
    }

    private static void FinalizeNpcAtScheduleSpot(NPC npc, int facingDirection)
    {
        npc.DirectionsToNewLocation = null;
        npc.controller = null;
        npc.temporaryController = null;
        npc.Halt();
        npc.faceDirection(Math.Clamp(facingDirection, 0, 3));
        npc.farmerPassesThrough = false;
        npc.followSchedule = true;
        npc.ignoreScheduleToday = false;
    }

    private static bool ShouldAbortResumeBecauseNpcWasClaimed(string npcName)
    {
        var executor = NpcActionExecutor.Instance;
        if (executor != null && (executor.IsManagedCompanion(npcName) || executor.IsSpouseInHomeRoutine(npcName) || executor.HasActiveJob(npcName)))
            return true;

        if (NpcOutingInvitationService.Instance.IsNpcWaitingAtDoor(npcName)
            || NpcOutingInvitationService.Instance.HasActiveOutingForNpc(npcName))
            return true;

        return false;
    }

    private static int? FindLatestScheduleKey(NPC npc)
    {
        int? latest = null;
        if (npc.Schedule != null && npc.Schedule.Count > 0)
        {
            foreach (int key in npc.Schedule.Keys)
            {
                if (key <= Game1.timeOfDay && (!latest.HasValue || key > latest.Value))
                {
                    latest = key;
                }
            }
        }
        return latest;
    }

    private bool TryRestoreVanillaOrQueuePhysicalReturn(NPC npc, PendingScheduleResume entry, ulong gameTick)
    {
        if (ShouldAbortResumeBecauseNpcWasClaimed(npc.Name))
            return false;

        npc.farmerPassesThrough = false;

        npc.Halt();
        npc.followSchedule = true;
        npc.ignoreScheduleToday = false;
        npc.DirectionsToNewLocation = null;

        if (npc.Schedule == null || npc.Schedule.Count == 0)
        {
            try { npc.TryLoadSchedule(); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        int? latestScheduleKey = FindLatestScheduleKey(npc);
        SchedulePathDescription? pathDesc = null;

        if (latestScheduleKey.HasValue)
        {
            try { npc.checkSchedule(latestScheduleKey.Value); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

            if (npc.Schedule != null && npc.Schedule.TryGetValue(latestScheduleKey.Value, out pathDesc) && pathDesc != null && npc.controller == null)
            {
                bool differentMap = !string.IsNullOrWhiteSpace(pathDesc.targetLocationName)
                    && !string.Equals(pathDesc.targetLocationName, npc.currentLocation?.Name, StringComparison.OrdinalIgnoreCase);
                bool farFromTarget = npc.TilePoint != pathDesc.targetTile;

                if (differentMap || farFromTarget)
                {
                    try { npc.checkSchedule(Game1.timeOfDay); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                }
            }
        }
        else
        {
            try { npc.checkSchedule(Game1.timeOfDay); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        bool hasActiveControllerRoute = npc.controller?.pathToEndPoint != null && npc.controller.pathToEndPoint.Count > 0;
        if (!hasActiveControllerRoute && pathDesc != null && npc.currentLocation != null && !string.IsNullOrWhiteSpace(pathDesc.targetLocationName))
        {
            bool sameMap = string.Equals(pathDesc.targetLocationName, npc.currentLocation.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(pathDesc.targetLocationName, npc.currentLocation.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
            if (sameMap)
            {
                if (Vector2.Distance(npc.Tile, pathDesc.targetTile.ToVector2()) > 1.2f)
                {
                    WalkBackToScheduleTileOrSnap(npc, pathDesc.targetLocationName, pathDesc.targetTile, pathDesc.facingDirection);
                    return _pending.ContainsKey(npc.Name);
                }
            }
            else
            {
                // Different map and vanilla schedule queue is already empty: safely return NPC to their real scheduled destination
                if (NpcActionExecutor.ResolveCurrentScheduleDestination(npc, out string dMap, out Vector2 dTile, out int dFacing, out string? dEndMsg))
                {
                    GameLocation? dLoc = Game1.getLocationFromName(dMap);
                    if (dLoc != null)
                    {
                        NpcActionExecutor.SafeWarpNpc(npc, dLoc, dTile);
                        NpcActionExecutor.ClearStaleLocationDialogue(npc);
                        if (!string.IsNullOrWhiteSpace(dEndMsg))
                            npc.endOfRouteMessage.Value = dEndMsg;
                        FinalizeNpcAtScheduleSpot(npc, dFacing);
                    }
                }
            }
        }

        return false;
    }
}
