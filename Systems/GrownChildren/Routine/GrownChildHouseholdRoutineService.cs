using System;
using System.Collections.Generic;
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
/// Structured destination resolved by Valley Buddies' own Host-side scheduler for grown children
/// (replaces vanilla Characters/schedules/* to guarantee 0 SpaceCore warnings across Farm/FarmHouse/ChildCottage).
/// </summary>
public readonly record struct ChildScheduledStop(
    string LocationName,
    Point TargetTile,
    int FacingDir,
    string ActivityTag,
    int BlockKey);

/// <summary>
/// Host-authoritative daily life & custom scheduler for grown children (Year-1 at FarmHouse/Cabin and Phase-2+ at Child Cottage):
/// - Own structured scheduler (`ResolveScheduledStop`) driving FarmHouse/Cottage <-> Farm <-> SeedShop/JojaMart <-> Valley outings with 0 SpaceCore warnings.
/// - Warm family greetings at home calling the owner by ParentTitle (max 1 morning + 1 evening per child/day, respecting BubbleBreathingDirector).
/// - Gentle bedtime rest (>= 21:30) in a Single/Child bed (NEVER the player's Double bed), evacuated cleanly before save.
/// - Yields 100% immediately when recruited by NpcActionExecutor or during events.
/// </summary>
public sealed partial class GrownChildHouseholdRoutineService
{
    public static GrownChildHouseholdRoutineService Instance { get; } = new();

    private sealed class ActiveMultiMapJourney
    {
        public Queue<string> RemainingMaps { get; } = new();
        public int RouteLength { get; init; }
        public Queue<Point> CurrentMapWaypoints { get; } = new();
        public Point ActiveWaypoint { get; set; }
        public string FinalMap { get; init; } = string.Empty;
        public Point FinalTile { get; init; }
        public int FinalFacing { get; init; }
        public int BlockKey { get; init; }
        public string CurrentMap { get; set; } = string.Empty;
        public string CurrentNextMap { get; set; } = string.Empty;
        public Point CurrentExitTile { get; set; }
        public bool WalkingToFinalTile { get; set; }
        public ulong LegStartedTick { get; set; }
        public Vector2 LastTile { get; set; }
        public float BestDistToGoal { get; set; } = float.MaxValue;
        public int StuckTicks { get; set; }
        public int ReplanCount { get; set; }
        public bool PathRequested { get; set; }
        public bool WaitingAtClosedDoor { get; set; }
        // v9.5.0 (M-04): last walked tramo from the stand tile up to the tile touching the real warp threshold
        public bool FinalApproachAttempted { get; set; }
        public ulong FinalApproachStartedTick { get; set; }
        public Point FinalApproachOriginTile { get; set; }
    }

    public readonly record struct JourneyDebugInfo(
        bool Active,
        int WaypointsCount,
        int RemainingMapsCount,
        string RemainingMapsSummary,
        string CurrentNextMap,
        bool WaitingAtClosedDoor);

    private static readonly Dictionary<string, string[]> StaticValleyMapGraph = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Farm"]             = new[] { "BusStop", "Backwoods", "Forest" },
        ["BusStop"]          = new[] { "Farm", "Town" },
        ["Backwoods"]        = new[] { "Farm", "Mountain" },
        ["Mountain"]         = new[] { "Backwoods", "Town", "ScienceHouse" },
        ["ScienceHouse"]     = new[] { "Mountain" },
        ["Forest"]           = new[] { "Farm", "Town", "AnimalShop" },
        ["AnimalShop"]       = new[] { "Forest" },
        ["Town"]             = new[] { "BusStop", "SeedShop", "JojaMart", "ArchaeologyHouse", "Beach", "Mountain", "Forest" },
        ["SeedShop"]         = new[] { "Town" },
        ["JojaMart"]         = new[] { "Town" },
        ["ArchaeologyHouse"] = new[] { "Town" },
        ["Beach"]            = new[] { "Town", "FishShop" },
        ["FishShop"]         = new[] { "Beach" }
    };

    private sealed class IndoorWanderState
    {
        public Point TargetTile { get; set; }
        public int TargetFacing { get; set; }
        public ulong NextMoveTick { get; set; }
        public bool ArrivedEmoted { get; set; }
    }

    private readonly HashSet<string> _didMorningGreetingToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didEveningGreetingToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _sentToBedTonight = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _year1ChoresFinishedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _momBreakfastSharedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _robinErrandDeferredToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _lastSleepEmoteTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int BlockKey, string LocationName)> _lastAppliedScheduleBlock = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Point DestTile, Vector2 LastTile, int StuckTicks)> _farmScheduleWalk = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveMultiMapJourney> _activeJourneys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Map, Vector2 Pos)> _lastObservedJourneyPos = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IndoorWanderState> _indoorWanderStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IndoorWanderState> _year1YardStrollStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string FriendName, string Map, Point Tile)> _dailyFriendVisitByChildLeg = new(StringComparer.OrdinalIgnoreCase);

    private GrownChildHouseholdRoutineService() { }

    public void MarkRobinErrandDeferredToNextOpenDay(string? childNpcId)
    {
        if (!string.IsNullOrWhiteSpace(childNpcId))
            _robinErrandDeferredToday.Add(childNpcId);
    }

    /// <summary>
    /// Called by GrownChildMiniFarmService once a Year-1 child finishes helping on the parent's Farm
    /// (or if there are no dry crops / unpetted animals today) so they immediately head to Town or watch TV — zero idle statues!
    /// </summary>
    public bool IsWalkingToIndoorShop(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeJourneys.TryGetValue(childNpcId, out var j))
            return false;
        string dest = j.FinalMap ?? string.Empty;
        return dest.Equals("ScienceHouse", StringComparison.OrdinalIgnoreCase)
            || dest.Equals("SeedShop", StringComparison.OrdinalIgnoreCase)
            || dest.Equals("JojaMart", StringComparison.OrdinalIgnoreCase)
            || dest.Equals("FishShop", StringComparison.OrdinalIgnoreCase)
            || dest.Equals("AnimalShop", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v8.6.0 Year-1 family breakfast moment: when the player's spouse prepares/serves morning breakfast in FarmHouse/Cabin,
    /// any Year-1 grown child still living at home walks physically toward the kitchen/table and shares a warm exchange.
    /// STRICT RULE: only fires while !profile.IsIndependent.
    /// </summary>
    public bool TryInviteYear1ChildToMomBreakfast(NPC spouse, Farmer owner, FarmHouse house, ulong gameTick)
    {
        if (!Context.IsMainPlayer || spouse == null || owner == null || house == null)
            return false;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return false;

        foreach (var profile in reg.GetAllProfiles())
        {
            if (profile == null || profile.IsIndependent)
                continue;
            if (profile.OwnerFarmerId != owner.UniqueMultiplayerID && Game1.IsMultiplayer)
                continue;
            if (_momBreakfastSharedToday.Contains(profile.ChildNpcId))
                continue;
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.ParentHelpReaction))
                continue;

            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation != house)
                continue;

            _momBreakfastSharedToday.Add(profile.ChildNpcId);

            Point kitchenAnchor = spouse.TilePoint;
            Point standSpot = NpcActionExecutor.GetAdjacentWalkableTile(house, kitchenAnchor, childNpc.TilePoint, childNpc, maxRadius: 3);
            if (standSpot != Point.Zero && Vector2.Distance(childNpc.Tile, standSpot.ToVector2()) > 1.5f)
            {
                NpcActionExecutor.TryStartPathTo(childNpc, house, standSpot, allowWarpExit: false);
            }

            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
            string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
            if (string.IsNullOrWhiteSpace(spouseParentTitle))
                spouseParentTitle = spouse.displayName ?? spouse.Name;

            int v = Game1.random.Next(1, 3);
            string momLine = I18n.Get($"grown_child.year1.mom_breakfast.v{v}", new
            {
                childName = profile.DisplayName,
                playerName = owner.displayName ?? owner.Name,
                parentTitle
            });

            spouse.faceGeneralDirection(childNpc.Position);
            if (!spouse.IsEmoting) spouse.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(spouse, momLine, 3800);
            BubbleBreathingDirector.Instance.RecordSpeech(house, spouse, gameTick, 3800, isPrioritySpeech: false);

            DelayedAction.functionAfterDelay(() =>
            {
                try
                {
                    if (!Context.IsWorldReady || childNpc.currentLocation != house || childNpc.IsInvisible)
                        return;
                    childNpc.faceGeneralDirection(spouse.Position);
                    childNpc.doEmote(20);
                    int rv = Game1.random.Next(1, 3);
                    string reply = I18n.Get($"grown_child.year1.child_breakfast_reply.v{rv}", new
                    {
                        spouseParentTitle,
                        parentTitle,
                        childName = profile.DisplayName
                    });
                    ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, reply, 3800);
                    BubbleBreathingDirector.Instance.RecordSpeech(house, childNpc, ModEntry.CurrentTick, 3800, isPrioritySpeech: false);
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Routine] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }, 2200);

            return true;
        }

        return false;
    }

    public void ClearScheduleBlockForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId)) return;
        _lastAppliedScheduleBlock.Remove(childNpcId);
        _farmScheduleWalk.Remove(childNpcId);
        _activeJourneys.Remove(childNpcId);
        _lastObservedJourneyPos.Remove(childNpcId);
        _indoorWanderStates.Remove(childNpcId);
        _year1YardStrollStates.Remove(childNpcId);
        _socialStrollStates.Remove(childNpcId);
        GrownChildNavigationService.Instance.ClearWatch(childNpcId);
    }

    /// <summary>
    /// Called immediately after the Growth Cutscene reveal dialogue closes so the newly grown child
    /// starts moving naturally right away (indoor stroll or stepping out to help on Farm) and never freezes.
    /// </summary>
    public void TriggerImmediateLivingMotionAfterPromotion(GrownChildProfile? profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId) || !Context.IsMainPlayer)
            return;

        ClearScheduleBlockForChild(profile.ChildNpcId);
        GrownChildMiniFarmService.Instance.ArmYear1PostPromotionHelpSession(profile.ChildNpcId);

        _indoorWanderStates[profile.ChildNpcId] = new IndoorWanderState
        {
            TargetTile = Point.Zero,
            TargetFacing = 2,
            NextMoveTick = ModEntry.CurrentTick + 25UL,
            ArrivedEmoted = true
        };

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc != null && !npc.IsInvisible)
        {
            ApplyScheduleStepForChild(npc, profile, forceReapply: true);
        }
    }

    public void OnDayStarted()
    {
        _didMorningGreetingToday.Clear();
        _didEveningGreetingToday.Clear();
        _sentToBedTonight.Clear();
        GrownChildBedEntryHelper.ClearAll();
        _year1ChoresFinishedToday.Clear();
        _momBreakfastSharedToday.Clear();
        _robinErrandDeferredToday.Clear();
        _lastSleepEmoteTick.Clear();
        _lastAppliedScheduleBlock.Clear();
        _standing.Clear();
        _farmScheduleWalk.Clear();
        _activeJourneys.Clear();
        _lastObservedJourneyPos.Clear();
        _indoorWanderStates.Clear();
        _year1YardStrollStates.Clear();
        _dailyFriendVisitByChildLeg.Clear();
        _socialStrollStates.Clear();
        _lastStrollChatVariantByChild.Clear();
        _bootstrapForageMapByChild.Clear();
        GrownChildBootstrapGoals.ClearCache();
        InvalidateDynamicWarpGraphCache();
    }

    public void OnReturnedToTitle()
    {
        OnDayStarted();
        InvalidateDynamicWarpGraphCache();
    }

    public void OnSaveLoaded()
    {
        InvalidateDynamicWarpGraphCache();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            OnDayStarted();
        }
    }

    /// <summary>
    /// Host-driven 10-minute scheduler tick for all free grown children.
    /// Completely replaces vanilla TryLoadSchedule/WarpPathfindingCache so SpaceCore emits 0 path warnings.
    /// </summary>
    public void OnTimeChanged()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.eventUp)
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return;

        foreach (var profile in reg.GetAllProfiles())
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            if (GrownChildControlArbiter.GetActiveOwner(profile.ChildNpcId) == ChildControlOwner.CompanionOrJob)
            {
                continue;
            }

            var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (npc == null || npc.IsInvisible)
                continue;

            ApplyScheduleStepForChild(npc, profile, forceReapply: false);
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.eventUp)
            return;

        // v8.9.4 True 1.0x Vanilla Walking Speed (ZERO Double-Stepping):
        // Verified in Stardew Valley.dll 1.6.15+ (Game1.UpdateLocations -> Utility.ForEachLocation(..., includeInteriors: true)
        // -> GameLocation.updateEvenIfFarmerIsntHere -> updateCharacters -> npc.update -> controller.update):
        // Stardew Valley Host ALREADY updates every loaded outdoor map (Farm, BusStop, Town, Backwoods, Mountain, Forest)
        // and building interior (ChildCottage, SeedShop, ScienceHouse, etc.) every single frame!
        // Only manually step npc.controller if the location is NOT updated by Game1.UpdateLocations.
        SettleFinishedLongTrips();
        if (_activeJourneys.Count > 0)
        {
            foreach (var childId in _activeJourneys.Keys)
            {
                var journeyNpc = Game1.getCharacterFromName(childId, mustBeVillager: false);
                if (journeyNpc != null && !journeyNpc.IsInvisible && journeyNpc.currentLocation != null && journeyNpc.controller != null)
                {
                    int pace = ResolveJourneySpeed(childId, _activeJourneys[childId], journeyNpc.currentLocation);
                    if (journeyNpc.speed != pace) journeyNpc.speed = pace;
                    if (journeyNpc.addedSpeed != 0) journeyNpc.addedSpeed = 0;
                    if (!IsLocationUpdatedByGame1(journeyNpc.currentLocation))
                    {
                        StepJourneyNpcAtNaturalSpeed(childId, journeyNpc, journeyNpc.currentLocation);
                    }
                }
            }
        }
        else if (GrownChildRegistryService.Instance.IsSystemActive && GrownChildRegistryService.Instance.HasAnyPendingRobinErrand)
        {
            // Also step any child finishing a short walk inside a non-standard location not updated by Game1.UpdateLocations
            var allProfiles = GrownChildRegistryService.Instance.GetAllProfiles();
            for (int i = 0; i < allProfiles.Count; i++)
            {
                var p = allProfiles[i];
                if (p == null || string.IsNullOrWhiteSpace(p.PendingRobinErrandKind)) continue;
                var errNpc = Game1.getCharacterFromName(p.ChildNpcId, mustBeVillager: false);
                if (errNpc != null && !errNpc.IsInvisible && errNpc.controller != null
                    && errNpc.currentLocation != null
                    && string.Equals(errNpc.currentLocation.NameOrUniqueName, "ScienceHouse", StringComparison.OrdinalIgnoreCase)
                    && !IsLocationUpdatedByGame1(errNpc.currentLocation))
                {
                    StepJourneyNpcAtNaturalSpeed(p.ChildNpcId, errNpc, errNpc.currentLocation);
                }
            }
        }

        // v8.3.0 Dynamic NPC-to-NPC Valley Social Stroll (exact 15-tick cadence on Town/Beach/Forest/Mountain, Host-only)
        if (gameTick % 15 == 0 && !Game1.paused && !Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
        {
            TickValleySocialStroll(gameTick);
        }

        if (gameTick % 10 != 0)
            return;

        UpdateRoutines(gameTick);
    }

    /// <summary>Second half of <see cref="Update"/>: the routine of each grown child, six times a second.</summary>
    private void UpdateRoutines(ulong gameTick)
    {
        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return;

        var profiles = reg.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        foreach (var profile in profiles)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            // Yield 100% if recruited, running any Valley Buddies job, actively walking to speak to Mom/Dad, reacting to parent help, or playing with a sibling
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.FamilyBondWalk))
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                var yieldedNpc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
                GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, yieldedNpc);
                continue;
            }

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.currentLocation == null)
            {
                _activeJourneys.Remove(profile.ChildNpcId);
                GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                continue;
            }

            // 0. Yield briefly while picking up a real ground forageable along the way (preserves ActiveMultiMapJourney!)
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.DoorTransition))
                continue;

            // 0B. Tick active real multi-map journey every 10 ticks (even across maps not currently containing player!)
            if (_activeJourneys.TryGetValue(profile.ChildNpcId, out var journey))
            {
                TickActiveMultiMapJourney(npc, profile, journey, gameTick);
                continue;
            }

            if (gameTick % 30 != 0)
                continue;

            // v8.9.4 Physical Robin Carpenter Shop (ScienceHouse) Errand Monitor
            // Respects real vanilla Robin hours: CLOSED Tuesdays (aerobics) & festivals; Fri 09:00-16:00; other open days 09:00-17:00.
            if (profile.IsIndependent
                && !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
                && IsRobinDispatchWindowNow()
                && CanReachValleyFromLocation(profile.EffectiveTerritoryLocationName))
            {
                bool inScienceHouse = string.Equals(npc.currentLocation.NameOrUniqueName, "ScienceHouse", StringComparison.OrdinalIgnoreCase);
                Point robinCounterStand = new(8, 20);
                if (inScienceHouse && Vector2.Distance(npc.Tile, robinCounterStand.ToVector2()) <= 4.6f)
                {
                    if (IsRobinOpenNow())
                        CompletePendingRobinErrandAtCounter(npc, profile, gameTick, silentBeforeSleep: false);
                }
                else if (inScienceHouse)
                {
                    var robinNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(npc, npc.currentLocation, robinCounterStand, gameTick, isIntermediateLeg: false, profile: profile);
                    if (robinNav != NavigationWatchdogAction.AbortOrAdvanceLeg && npc.controller == null)
                    {
                        Point goalTile = FindNearestStaticPassableTile(npc.currentLocation, robinCounterStand, npc, maxRadius: 2) ?? robinCounterStand;
                        GrownChildNavigationService.Instance.TryAssignPath(npc, npc.currentLocation, goalTile, avoidOccupiedTiles: true, preserveWatchProgress: true);
                    }
                }
                else if (!inScienceHouse)
                {
                    if (!GrownChildNavigationService.Instance.WasJourneyRecentlyExhausted(
                        profile.ChildNpcId,
                        gameTick,
                        windowTicks: GrownChildNavigationService.DefaultExhaustedCooldownTicks,
                        targetFinalMap: "ScienceHouse"))
                    {
                        TryStartDirectMultiMapWalk(npc, profile, "ScienceHouse", robinCounterStand, targetFacing: 0, blockKey: 800);
                    }
                }
                continue;
            }

            // Physical Marnie's Ranch (AnimalShop) Starter Animal Purchase Monitor
            // Respects real vanilla Marnie hours: Open Wed-Sun 09:00-16:00; CLOSED Mon, Tue & festivals.
            // If already inside AnimalShop, allow finishing the counter purchase right up to 16:00 close (not cut off at 15:30)!
            if (profile.IsIndependent
                && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
                && GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out string pendingMarnieKind)
                && CanReachValleyFromLocation(profile.EffectiveTerritoryLocationName))
            {
                bool inAnimalShop = string.Equals(npc.currentLocation.NameOrUniqueName, "AnimalShop", StringComparison.OrdinalIgnoreCase);
                bool canCompleteInsideNow = inAnimalShop && IsMarnieOpenNow();
                bool canDispatchOutsideNow = !inAnimalShop && IsMarnieDispatchWindowNow();
                if (canCompleteInsideNow || canDispatchOutsideNow)
                {
                    Point marnieCounterStand = new(12, 16);
                    if (inAnimalShop && Vector2.Distance(npc.Tile, marnieCounterStand.ToVector2()) <= 4.6f)
                    {
                        if (IsMarnieOpenNow())
                        {
                            GrownChildRanchService.Instance.CompleteMarnieStarterAnimalPurchase(
                                profile, pendingMarnieKind, npc, silentBackground: false, gameTick);
                        }
                    }
                    else if (inAnimalShop)
                    {
                        var marnieNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(npc, npc.currentLocation, marnieCounterStand, gameTick, isIntermediateLeg: false, profile: profile);
                        if (marnieNav != NavigationWatchdogAction.AbortOrAdvanceLeg && npc.controller == null)
                        {
                            Point goalTile = FindNearestStaticPassableTile(npc.currentLocation, marnieCounterStand, npc, maxRadius: 2) ?? marnieCounterStand;
                            GrownChildNavigationService.Instance.TryAssignPath(npc, npc.currentLocation, goalTile, avoidOccupiedTiles: true, preserveWatchProgress: true);
                        }
                    }
                    else if (!inAnimalShop)
                    {
                        if (!GrownChildNavigationService.Instance.WasJourneyRecentlyExhausted(
                            profile.ChildNpcId,
                            gameTick,
                            windowTicks: GrownChildNavigationService.DefaultExhaustedCooldownTicks,
                            targetFinalMap: "AnimalShop"))
                        {
                            TryStartDirectMultiMapWalk(npc, profile, "AnimalShop", marnieCounterStand, targetFacing: 0, blockKey: 800);
                        }
                    }
                    continue;
                }
            }

            // Yield Farm schedule walk if MiniFarm or Rancher has an active physical walking order (zero tug-of-war)
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.HouseholdRoutine))
            {
                _farmScheduleWalk.Remove(profile.ChildNpcId);
            }
            // Monitor physical schedule walking on Farm via unified NavigationService (DriftGuard + 3-tier anti-stuck)
            else if (npc.currentLocation is Farm walkFarm
                && _farmScheduleWalk.TryGetValue(profile.ChildNpcId, out var walkState))
            {
                if (Vector2.Distance(npc.Tile, walkState.DestTile.ToVector2()) <= 2.5f)
                {
                    _farmScheduleWalk.Remove(profile.ChildNpcId);
                    GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                }
                else
                {
                    int stuck = Vector2.Distance(npc.Tile, walkState.LastTile) < 0.2f ? walkState.StuckTicks + 30 : 0;
                    var farmWalkNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(
                        npc,
                        walkFarm,
                        walkState.DestTile,
                        gameTick,
                        isIntermediateLeg: false,
                        profile: profile);

                    if (farmWalkNav == NavigationWatchdogAction.AbortOrAdvanceLeg || stuck >= 390)
                    {
                        _farmScheduleWalk.Remove(profile.ChildNpcId);
                        GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                        continue;
                    }
                    else if (stuck >= 45 && GrownChildMiniFarmService.TryClearBlockingNaturalDebrisForChild(walkFarm, npc, profile, walkState.DestTile.ToVector2(), gameTick))
                    {
                        GrownChildNavigationService.Instance.TryAssignPath(npc, walkFarm, walkState.DestTile, avoidOccupiedTiles: true, preserveWatchProgress: true);
                        stuck = 0;
                    }
                    else if (npc.controller == null)
                    {
                        GrownChildNavigationService.Instance.TryAssignPath(npc, walkFarm, walkState.DestTile, avoidOccupiedTiles: true, preserveWatchProgress: true);
                    }
                    _farmScheduleWalk[profile.ChildNpcId] = (walkState.DestTile, npc.Tile, stuck);
                }
            }

            // Year-1 gentle front-yard stroll on Farm (09:00-14:30 when no active MiniFarm chore order -> zero statues!)
            if (!profile.IsIndependent
                && npc.currentLocation is Farm year1Farm
                && Game1.timeOfDay >= 900 && Game1.timeOfDay < 1430
                && GrownChildControlArbiter.CanTakeControl(profile.ChildNpcId, ChildControlOwner.HouseholdRoutine)
                && !_farmScheduleWalk.ContainsKey(profile.ChildNpcId))
            {
                TickYear1FarmYardStroll(year1Farm, npc, profile, gameTick);
            }
            // v9.4.1 Same gentle stroll around their own cottage or coop for independent children with nothing to do
            // (festival days, Marnie / Robin closed, chores done early): no more standing still for hours
            else if (profile.IsIndependent)
            {
                // On the land of another map (custom farm, island) the stroll only runs while a farmer is there to see it
                var ownYard = npc.currentLocation;
                if (ownYard.IsOutdoors
                    && (ownYard is Farm
                        || (string.Equals(ownYard.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                            && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(ownYard)))
                    && Game1.timeOfDay >= 700 && Game1.timeOfDay < 1730
                    && GrownChildControlArbiter.CanTakeControl(profile.ChildNpcId, ChildControlOwner.HouseholdRoutine)
                    && !_farmScheduleWalk.ContainsKey(profile.ChildNpcId))
                {
                    TickYear1FarmYardStroll(ownYard, npc, profile, gameTick);
                }
                else
                {
                    _year1YardStrollStates.Remove(profile.ChildNpcId);
                }
            }

            bool isAtHome = string.Equals(npc.currentLocation.NameOrUniqueName, profile.HomeLocationName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(npc.currentLocation.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));
            if (!isAtHome)
                continue;

            // v9.3.3 Auto-rescue child back onto valid indoor BFS floor if stranded in black void (e.g. UsesExistingHouse)
            if (GrownChildTerritoryHelper.TryRescueNpcIfOffIndoorReachableArea(npc.currentLocation, npc, profile, "child:home"))
                continue;

            var owner = Game1.IsMultiplayer
                ? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: true)
                : (Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: true) ?? Game1.player);

            // 1. Bedtime rest at >= 21:30 in own Single/Child bed (or Double bed ONLY inside married child's own cottage)
            if (Game1.timeOfDay >= 2130)
            {
                if (npc.currentLocation is DecoratableLocation decorHome)
                {
                    TickBedtimeRest(npc, profile, decorHome, gameTick);
                }
                continue;
            }

            // 2. Natural indoor living wander (06:00-21:20, zero statues!)
            if (Game1.timeOfDay < 2120
                && GrownChildControlArbiter.CanTakeControl(profile.ChildNpcId, ChildControlOwner.HouseholdRoutine))
            {
                TickIndoorLivingWanderForNpc(npc, npc.currentLocation, profile.ChildNpcId, gameTick);
            }

            // 3. Warm morning / evening greeting when owner walks nearby inside FarmHouse/Cabin or Child Cottage
            if (owner != null
                && !npc.isSleeping.Value
                && owner.currentLocation != null
                && string.Equals(owner.currentLocation.NameOrUniqueName, npc.currentLocation.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                && Vector2.Distance(npc.Tile, owner.Tile) <= 4.5f)
            {
                TryGreetParentAtHome(npc, profile, owner, npc.currentLocation, gameTick);
            }
        }
    }
}
