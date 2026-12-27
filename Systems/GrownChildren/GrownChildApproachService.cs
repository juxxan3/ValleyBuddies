using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.5.0 Lightweight physical approach coordinator for grown child emotional milestones:
/// When a grown child has something important to ask or celebrate with Mom/Dad (Cottage request,
/// Thank-You scene, Coop/Barn request, Big Cottage request/celebration, Marriage blessing),
/// the child physically emotes "!", walks over to stand face-to-face with the player
/// (crossing from the door/porch if needed), and only then opens the dialogue.
/// Host-driven + Co-op safe, unified ModEntry.CurrentTick clock (0 Game1.ticks), 0 Harmony patches.
/// </summary>
public sealed class GrownChildApproachService
{
    public static GrownChildApproachService Instance { get; } = new();

    private const ulong ApproachTickInterval = 5UL;
    private const ulong MaxApproachTicks = 900UL; // 15s generous walking budget for full-map Farm approach
    private const ulong HardMaxApproachTicks = 1800UL; // 30s absolute ceiling while actively making progress

    private sealed class ActiveApproach
    {
        public GrownChildProfile Profile { get; init; } = null!;
        public Farmer TargetFarmer { get; init; } = null!;
        public GameLocation TargetLocation { get; init; } = null!;
        public Action OnArrived { get; init; } = null!;
        public Action? OnCancelled { get; init; }
        public ulong StartedTick { get; init; }
        public int OriginalSpeed { get; init; }
        public Vector2 LastFarmerTile { get; set; }
        public Vector2 LastNpcTile { get; set; }
        public float BestDist { get; set; } = float.MaxValue;
        public ulong LastProgressTick { get; set; }
        public ulong LastReplanTick { get; set; }
        public int StuckTicks { get; set; }
    }

    private ActiveApproach? _active;

    private GrownChildApproachService() { }

    public bool HasActiveApproach => _active != null;

    public bool IsChildApproaching(string? childNpcId)
    {
        return _active != null
            && !string.IsNullOrWhiteSpace(childNpcId)
            && string.Equals(_active.Profile.ChildNpcId, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    public void OnDayStarted() => CancelActive(invokeCancelled: false);

    public void OnReturnedToTitle() => CancelActive(invokeCancelled: false);

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
            CancelActive(invokeCancelled: false);
    }

    /// <summary>
    /// Modular alias for <see cref="RequestApproachAndSpeak"/> so career and estate services
    /// can trigger a physical child approach before opening any milestone or building review dialogue.
    /// </summary>
    public bool BeginApproach(
        GrownChildProfile? profile,
        Farmer? targetFarmer,
        Action onArrived,
        Action? onCancelled = null,
        bool preferCottageDoor = false)
    {
        return RequestApproachAndSpeak(profile, targetFarmer, onArrived, onCancelled, preferCottageDoor);
    }

    /// <summary>
    /// Requests the grown child to physically walk over to <paramref name="targetFarmer"/> before running
    /// <paramref name="onArrived"/>. Returns false if another approach is already in progress.
    /// </summary>
    public bool RequestApproachAndSpeak(
        GrownChildProfile? profile,
        Farmer? targetFarmer,
        Action onArrived,
        Action? onCancelled = null,
        bool preferCottageDoor = false)
    {
        if (profile == null || targetFarmer == null || onArrived == null)
            return false;

        if (_active != null || Air.Flight.FlightHost.IsFlying(targetFarmer))
        {
            // Multi-child & same-child safety: always notify caller via onCancelled so no milestone is silently dropped!
            // The same while Mom or Dad is up in the air: nobody opens a conversation with a plane.
            try { onCancelled?.Invoke(); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onCancelled error for '{profile.ChildNpcId}': {ex}", LogLevel.Error); }
            return false;
        }

        var farmerLoc = targetFarmer.currentLocation;
        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (farmerLoc == null || childNpc == null || childNpc.IsInvisible)
        {
            try { onArrived(); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onArrived error (missing/invisible NPC) for '{profile.ChildNpcId}': {ex}", LogLevel.Error); }
            return true;
        }

        bool sameMap = childNpc.currentLocation != null
            && string.Equals(childNpc.currentLocation.NameOrUniqueName, farmerLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);

        // Co-op Farmhand cannot directly mutate host NPC controllers or warp across maps — open dialogue cleanly
        if (!Context.IsMainPlayer)
        {
            if (sameMap)
            {
                childNpc.faceGeneralDirection(targetFarmer.Position);
                childNpc.doEmote(16);
            }
            try { onArrived(); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onArrived error (farmhand) for '{profile.ChildNpcId}': {ex}", LogLevel.Error); }
            return true;
        }

        // Respect GrownChildControlArbiter (CompanionOrJob = IsManagedCompanion || HasActiveJob has priority 100 > 90)
        // or if already right next to the player in the same map, face them and speak immediately.
        if (GrownChildControlArbiter.GetActiveOwner(profile.ChildNpcId) == ChildControlOwner.CompanionOrJob
            || (sameMap && Vector2.Distance(childNpc.Tile, targetFarmer.Tile) <= 2.6f))
        {
            if (GrownChildControlArbiter.GetActiveOwner(profile.ChildNpcId) != ChildControlOwner.CompanionOrJob)
            {
                childNpc.controller = null;
                childNpc.temporaryController = null;
                childNpc.Halt();
            }
            childNpc.faceGeneralDirection(targetFarmer.Position);
            childNpc.doEmote(16);
            try { onArrived(); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onArrived error (immediate) for '{profile.ChildNpcId}': {ex}", LogLevel.Error); }
            return true;
        }

        // If in another map, bring the child to the door/porch when player is on Farm, FarmHouse, child's territory, or child's home
        if (!sameMap)
        {
            string farmerLocName = farmerLoc.NameOrUniqueName ?? string.Empty;
            bool canEnterFromDoor = farmerLoc is Farm
                || farmerLoc is FarmHouse
                || GrownChildRegistryService.Instance.IsChildCottageLocation(farmerLoc)
                || string.Equals(farmerLocName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(farmerLocName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));

            if (!canEnterFromDoor)
            {
                try { onArrived(); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onArrived error (remote map) for '{profile.ChildNpcId}': {ex}", LogLevel.Error); }
                return true;
            }

            Point doorEntry = ResolveDoorEntryTile(farmerLoc, profile, targetFarmer, childNpc, preferCottageDoor);
            // v9.5.0 (M-06): the door pop-in is a cross-map warp; with any online farmer on the child's map or on the
            // destination map it would be seen, so the approach resolves remotely (same path as a non-door map).
            if (doorEntry != Point.Zero && !GrownChildTerritoryHelper.IsWarpUnobserved(childNpc.currentLocation, farmerLoc))
                doorEntry = Point.Zero;
            if (doorEntry == Point.Zero)
            {
                try { onArrived(); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onArrived error (no door entry) for '{profile.ChildNpcId}': {ex}", LogLevel.Error); }
                return true;
            }

            childNpc.controller = null;
            childNpc.temporaryController = null;
            childNpc.Halt();
            Game1.warpCharacter(childNpc, farmerLoc.NameOrUniqueName, doorEntry.ToVector2());
            try { farmerLoc.playSound("doorClose"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Approach", swallowedEx); }
            if (preferCottageDoor)
                childNpc.doEmote(20);
        }

        // Yield competing routine/work walks cleanly while child approaches Mom/Dad
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

        int origSpeed = childNpc.speed > 0 ? childNpc.speed : 2;
        childNpc.speed = 3;
        childNpc.controller = null;
        childNpc.temporaryController = null;
        childNpc.doEmote(16);

        _active = new ActiveApproach
        {
            Profile = profile,
            TargetFarmer = targetFarmer,
            TargetLocation = farmerLoc,
            OnArrived = onArrived,
            OnCancelled = onCancelled,
            StartedTick = ModEntry.CurrentTick,
            OriginalSpeed = origSpeed,
            LastFarmerTile = targetFarmer.Tile,
            LastNpcTile = childNpc.Tile,
            BestDist = Vector2.Distance(childNpc.Tile, targetFarmer.Tile),
            LastProgressTick = ModEntry.CurrentTick,
            LastReplanTick = ModEntry.CurrentTick,
            StuckTicks = 0
        };

        StartWalkTowardFarmer(childNpc, farmerLoc, targetFarmer, profile, ModEntry.CurrentTick);
        return true;
    }

    public void Update(ulong gameTick)
    {
        if (_active == null || gameTick % ApproachTickInterval != 0)
            return;

        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            CancelActive(invokeCancelled: false);
            return;
        }

        var a = _active;
        var farmer = a.TargetFarmer;
        var childNpc = Game1.getCharacterFromName(a.Profile.ChildNpcId, mustBeVillager: false);

        // Cancel cleanly & let caller retry later if player left map, opened menu, is eating/using tool, or entered an event
        if (farmer == null
            || childNpc == null
            || childNpc.IsInvisible
            || farmer.currentLocation != a.TargetLocation
            || childNpc.currentLocation != a.TargetLocation
            || a.TargetLocation.afterQuestion != null
            || Game1.eventUp
            || Game1.dialogueUp
            || Game1.activeClickableMenu != null
            || Game1.fadeToBlack
            || Game1.globalFade
            || Game1.paused
            || Game1.currentMinigame != null
            || Game1.chatBox?.isActive() == true
            || farmer.isEating
            || farmer.itemToEat != null
            || farmer.UsingTool
            || !farmer.CanMove
            || Air.Flight.FlightHost.IsFlying(farmer)
            || GrownChildControlArbiter.GetActiveOwner(a.Profile.ChildNpcId) == ChildControlOwner.CompanionOrJob)
        {
            CancelActive(invokeCancelled: true);
            return;
        }

        float dist = Vector2.Distance(childNpc.Tile, farmer.Tile);
        if (dist + 0.25f < a.BestDist)
        {
            a.BestDist = dist;
            a.LastProgressTick = gameTick;
        }
        bool stalledTimeout = gameTick >= a.StartedTick + MaxApproachTicks && gameTick >= a.LastProgressTick + 240UL;
        bool hardTimeout = gameTick >= a.StartedTick + HardMaxApproachTicks;
        bool timedOut = stalledTimeout || hardTimeout;

        if (dist <= 2.6f || timedOut)
        {
            Action callback = a.OnArrived;
            string childId = a.Profile.ChildNpcId;
            RestoreNpcSpeedAndHalt(childNpc, a.OriginalSpeed, farmer.Position);
            _active = null;
            try { callback(); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onArrived error (completed/timeout={timedOut}) for '{childId}': {ex}", LogLevel.Error); }
            return;
        }

        // Stuck tracking + unified NavigationService watchdog (DriftGuard + 1.5s dynamic detour + 2.5s entity pass-through)
        if (Vector2.Distance(childNpc.Tile, a.LastNpcTile) < 0.1f)
            a.StuckTicks += (int)ApproachTickInterval;
        else
        {
            a.StuckTicks = 0;
            a.LastNpcTile = childNpc.Tile;
        }

        // Always evaluate NavigationService watchdog while approach is active (even if controller dropped to null)
        GrownChildNavigationService.Instance.TickNavigationWatchdog(
            childNpc,
            a.TargetLocation,
            farmer.TilePoint,
            gameTick,
            isIntermediateLeg: false,
            profile: a.Profile,
            speed: 3);

        bool farmerMoved = Vector2.Distance(farmer.Tile, a.LastFarmerTile) >= 2.2f
            && (childNpc.controller == null || gameTick >= a.LastReplanTick + 25UL);
        if (a.StuckTicks >= 90 && a.TargetLocation.IsOutdoors)
        {
            if (GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(a.TargetLocation, childNpc, a.Profile, farmer.Tile, gameTick))
            {
                a.StuckTicks = 0;
                StartWalkTowardFarmer(childNpc, a.TargetLocation, farmer, a.Profile, gameTick, preserveWatchProgress: true);
                return;
            }
        }
        if (farmerMoved || childNpc.controller == null)
        {
            a.LastFarmerTile = farmer.Tile;
            a.LastReplanTick = gameTick;
            StartWalkTowardFarmer(childNpc, a.TargetLocation, farmer, a.Profile, gameTick, preserveWatchProgress: !farmerMoved);
        }
    }

    private void CancelActive(bool invokeCancelled)
    {
        if (_active == null)
            return;

        var a = _active;
        _active = null;

        if (Context.IsWorldReady)
        {
            try
            {
                var childNpc = Game1.getCharacterFromName(a.Profile.ChildNpcId, mustBeVillager: false);
                GrownChildNavigationService.Instance.ClearWatch(a.Profile.ChildNpcId, childNpc);
                if (childNpc != null)
                {
                    childNpc.speed = a.OriginalSpeed;
                    childNpc.controller = null;
                    childNpc.temporaryController = null;
                    childNpc.Halt();
                }
            }
            catch (Exception swallowedEx) { GrownChildDiag.Ignored("Approach", swallowedEx); }
        }
        else
        {
            GrownChildNavigationService.Instance.ClearWatch(a.Profile.ChildNpcId);
        }

        if (invokeCancelled)
        {
            try { a.OnCancelled?.Invoke(); }
            catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Approach] onCancelled error for '{a.Profile.ChildNpcId}': {ex}", LogLevel.Error); }
        }
    }

    private static void RestoreNpcSpeedAndHalt(NPC npc, int originalSpeed, Vector2 facePixelPos)
    {
        GrownChildNavigationService.Instance.ClearWatch(npc.Name, npc);
        npc.speed = originalSpeed > 0 ? originalSpeed : 2;
        npc.controller = null;
        npc.temporaryController = null;
        npc.Halt();
        npc.faceGeneralDirection(facePixelPos);
    }

    private static void StartWalkTowardFarmer(NPC childNpc, GameLocation loc, Farmer farmer, GrownChildProfile profile, ulong gameTick, bool preserveWatchProgress = false)
    {
        Point adj = NpcActionExecutor.GetAdjacentWalkableTile(loc, farmer.TilePoint, childNpc.TilePoint, childNpc);
        if (adj == Point.Zero)
            adj = farmer.TilePoint;

        // v9.4.0 Use unified GrownChildNavigationService (aligned stack + dynamic entity detour + watchdog)
        bool started = GrownChildNavigationService.Instance.TryAssignPath(childNpc, loc, adj, avoidOccupiedTiles: true, speed: 3, preserveWatchProgress: preserveWatchProgress);
        if (!started)
            started = GrownChildNavigationService.Instance.TryAssignPath(childNpc, loc, adj, avoidOccupiedTiles: false, speed: 3, preserveWatchProgress: preserveWatchProgress);
        if (!started)
            started = NpcActionExecutor.TryStartPathTo(childNpc, loc, adj, allowWarpExit: false);

        if (!started && loc.IsOutdoors)
        {
            if (GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(loc, childNpc, profile, farmer.Tile, gameTick))
            {
                if (!GrownChildNavigationService.Instance.TryAssignPath(childNpc, loc, adj, avoidOccupiedTiles: false, speed: 3, preserveWatchProgress: preserveWatchProgress))
                {
                    NpcActionExecutor.TryStartPathTo(childNpc, loc, adj, allowWarpExit: false);
                }
            }
        }
    }

    private static Point ResolveDoorEntryTile(GameLocation loc, GrownChildProfile profile, Farmer farmer, NPC childNpc, bool preferCottageDoor = false)
    {
        if (loc is FarmHouse fh)
        {
            Point entry = fh.getEntryLocation();
            Point inside = new(entry.X, Math.Max(1, entry.Y - 1));
            return NpcActionExecutor.IsTileWalkable(loc, inside, childNpc, ignoreDynamicCharacters: true, allowWarpTile: false)
                ? inside
                : NpcActionExecutor.GetAdjacentWalkableTile(loc, inside, inside, childNpc);
        }

        if (loc.IsOutdoors)
        {
            Point porch = profile.IsIndependent && GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, loc)
                ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                : Point.Zero;
            Point housePorch = loc is Farm farmLoc
                ? GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(farmLoc, farmer, childNpc)
                : Point.Zero;

            // Thank-You scene always exits directly from the child's own cottage/house door!
            Point chosen;
            if (preferCottageDoor && porch != Point.Zero)
            {
                chosen = porch;
            }
            else if (porch != Point.Zero && housePorch != Point.Zero)
            {
                // Pick whichever door/porch is closer to the player on Farm so the child walks naturally
                chosen = Vector2.Distance(porch.ToVector2(), farmer.Tile) <= Vector2.Distance(housePorch.ToVector2(), farmer.Tile)
                    ? porch
                    : housePorch;
            }
            else
            {
                chosen = porch != Point.Zero ? porch : housePorch;
            }

            if (chosen == Point.Zero)
                return Point.Zero;

            // Never spawn/teleport the child out of thin air mid-yard in front of the player:
            // always emerge naturally from their real Cottage door or FarmHouse porch and walk physically!
            if (NpcActionExecutor.IsTileWalkable(loc, chosen, childNpc, ignoreDynamicCharacters: true, allowWarpTile: false))
                return chosen;

            // Never step north into the cottage/house front wall when picking a fallback around the front door!
            Point[] southProbes =
            {
                new Point(chosen.X, chosen.Y + 1),
                new Point(chosen.X - 1, chosen.Y),
                new Point(chosen.X + 1, chosen.Y),
                new Point(chosen.X - 1, chosen.Y + 1),
                new Point(chosen.X + 1, chosen.Y + 1)
            };
            foreach (var sp in southProbes)
            {
                if (loc.getBuildingAt(sp.ToVector2()) != null)
                    continue;
                if (NpcActionExecutor.IsTileWalkable(loc, sp, childNpc, ignoreDynamicCharacters: true, allowWarpTile: false))
                    return sp;
            }

            return chosen;
        }

        // Inside Child Cottage / Big Child Cottage: step in from the exit door
        Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(loc);
        if (exitTile != Point.Zero)
        {
            Point inside = new(exitTile.X, Math.Max(2, exitTile.Y - 1));
            return NpcActionExecutor.IsTileWalkable(loc, inside, childNpc, ignoreDynamicCharacters: true, allowWarpTile: false)
                ? inside
                : NpcActionExecutor.GetAdjacentWalkableTile(loc, inside, inside, childNpc);
        }

        return GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(loc, profile.SlotIndex);
    }
}
