using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Modular, profession-agnostic autonomous resource-gathering service for all grown children
/// (Farmer, Rancher, Fisher, and any future IGrownChildCareerModule):
/// - Detects real Wood/Stone needs for upcoming builds (Rancher Coop/Barn, Act 3 Estate builds).
/// - Sends children map-by-map to Cindersap Forest for Wood (twigs & wild untapped trees, NEVER player Farm/tapped/chests/crops)
///   and to the Mountain Quarry (when bridge unlocked) or safe Mountain/Backwoods loose stones (when locked, NEVER crossing broken bridge).
/// - Protects rare Quarry ores/gems/geodes/mystic nodes for the player (mines ONLY common Stone rocks).
/// - Mirrors exact daily caps and Quarry bridge state in 60 FPS offscreen simulation when no player is watching.
/// 100% Host-authoritative, 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D.
/// </summary>
public sealed class GrownChildResourceGatheringService
{
    public static GrownChildResourceGatheringService Instance { get; } = new();

    public const string ActivityTagForestWood = "gathering_wood_forest";
    public const string ActivityTagQuarryStone = "gathering_stone_quarry";
    public const string ActivityTagMountainStone = "gathering_stone_mountain";

    public const int MaxDailyWoodGathered = 20;         // Balanced 15-25 Wood/day
    public const int MaxDailyQuarryStoneGathered = 16;  // Balanced 10-20 Stone/day (Quarry unlocked)
    public const int MaxDailyLockedStoneGathered = 10;  // Modest 6-12 Stone/day (Quarry locked)

    private const ulong TickInterval = 10UL;
    private const ulong UpdatePhaseOffset = 1UL;
    private const int MaxStuckTicks = 90;
    private const int QuarryMinX = 104;
    private const int QuarryMaxX = 127;
    private const int QuarryMinY = 16;
    private const int QuarryMaxY = 36;
    private const int LockedMountainMaxX = 86; // Strictly west of the broken Quarry bridge!

    private enum GatherOrderKind
    {
        ForestTwig,
        ForestWildTree,
        StoneNode
    }

    private sealed class ActiveGatherOrder
    {
        public GatherOrderKind Kind { get; init; }
        public string LocationName { get; init; } = string.Empty;
        public string ActivityTag { get; init; } = string.Empty;
        public Vector2 TargetTile { get; init; }
        public Point StandTile { get; init; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong StartedTick { get; init; }
    }

    private readonly Dictionary<string, ActiveGatherOrder> _activeOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _pauseUntilTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _woodGatheredTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _stoneGatheredTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<Point, ulong>> _skippedTilesByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didWoodBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didStoneBubbleToday = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Point[] CardinalOffsets =
    {
        new(0, 1), new(1, 0), new(-1, 0), new(0, -1)
    };

    private GrownChildResourceGatheringService() { }

    // ─────────────────────────────────────────────────────────────────────────
    // Lifecycle & Cleanup
    // ─────────────────────────────────────────────────────────────────────────

    public void OnReturnedToTitle() => ClearRuntimeState();
    public void OnSaveLoaded() => ClearRuntimeState();
    public void OnDayStarted() => ClearRuntimeState();

    public void OnDayEnding()
    {
        _activeOrders.Clear();
        _pauseUntilTickByChild.Clear();
        _skippedTilesByChild.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        // v9.3.11 (point 4): a GMCM toggle only cancels live orders; daily caps / once-per-day bubbles are kept,
        // so toggling off and on can never re-grant today's quota (they reset only on DayStarted / load / title)
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            ClearForecastCache();
            _activeOrders.Clear();
            _pauseUntilTickByChild.Clear();
            _skippedTilesByChild.Clear();
        }
    }

    private void ClearRuntimeState()
    {
        ClearForecastCache();
        _activeOrders.Clear();
        _pauseUntilTickByChild.Clear();
        _woodGatheredTodayByChild.Clear();
        _stoneGatheredTodayByChild.Clear();
        _skippedTilesByChild.Clear();
        _didWoodBubbleToday.Clear();
        _didStoneBubbleToday.Clear();
        _sourceScanKey = (-1, -1);
        GrownChildRobinMaterialsService.ClearDailyState();
    }

    public bool HasActivePhysicalOrder(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _activeOrders.ContainsKey(childNpcId);
    }

    public bool TryGetActiveOrderActivityTag(string? childNpcId, out string activityTag)
    {
        activityTag = string.Empty;
        if (string.IsNullOrWhiteSpace(childNpcId) || !_activeOrders.TryGetValue(childNpcId, out var order))
            return false;
        activityTag = order.ActivityTag;
        return !string.IsNullOrWhiteSpace(activityTag);
    }

    public void ClearActiveOrderForChild(string? childNpcId)
    {
        if (!string.IsNullOrWhiteSpace(childNpcId))
            _activeOrders.Remove(childNpcId);
    }

    public int GetDailyWoodGathered(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        return _woodGatheredTodayByChild.TryGetValue(childNpcId, out int count) ? count : 0;
    }

    public int GetDailyStoneGathered(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        return _stoneGatheredTodayByChild.TryGetValue(childNpcId, out int count) ? count : 0;
    }

    public static int GetDailyStoneCap()
    {
        return IsQuarryBridgeUnlocked() ? MaxDailyQuarryStoneGathered : MaxDailyLockedStoneGathered;
    }

    public bool HasReachedDailyWoodCap(string? childNpcId) => GetDailyWoodGathered(childNpcId) >= MaxDailyWoodGathered;
    public bool HasReachedDailyStoneCap(string? childNpcId) => GetDailyStoneGathered(childNpcId) >= GetDailyStoneCap();

    public static bool IsGatheringActivityTag(string? tag)
    {
        return string.Equals(tag, ActivityTagForestWood, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, ActivityTagMountainStone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, GrownChildRobinMaterialsService.ActivityTag, StringComparison.OrdinalIgnoreCase);
    }

    // v9.4.1 What the valley really offers right now, scanned at most once per 10-minute game step for all children.
    // Without it a child "gathered" for hours on a map with nothing to gather and never finished its first building.
    private static (int Day, int Time) _sourceScanKey = (-1, -1);
    private static bool _forestHasWood;
    private static bool _quarryHasStone;
    private static bool _mountainHasStone;
    private static bool _backwoodsHasStone;

    private static void RefreshRealSources()
    {
        var key = (Game1.Date.TotalDays, Game1.timeOfDay);
        if (_sourceScanKey == key)
            return;
        _sourceScanKey = key;
        _forestHasWood = HasRealWood(Game1.getLocationFromName("Forest"));
        var mountain = Game1.getLocationFromName("Mountain");
        bool quarryOpen = IsQuarryBridgeUnlocked();
        _quarryHasStone = quarryOpen && HasRealStone(mountain, quarryOnly: true);
        _mountainHasStone = !quarryOpen && HasRealStone(mountain, quarryOnly: false);
        _backwoodsHasStone = !quarryOpen && HasRealStone(Game1.getLocationFromName("Backwoods"), quarryOnly: false);
    }

    private static bool HasRealWood(GameLocation? loc)
    {
        if (loc == null)
            return false;
        foreach (var kv in loc.objects.Pairs)
        {
            if (IsSafeForestTwig(loc, kv.Key, kv.Value))
                return true;
        }
        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            if (kv.Value is Tree && IsSafeForestWildTree(loc, kv.Key, out Tree? tree)
                && GrownChildHarvestMath.ResolveVanillaTreeWood(tree, includeStumpOfMature: true) > 0)
                return true;
        }
        return false;
    }

    private static bool HasRealStone(GameLocation? loc, bool quarryOnly)
    {
        if (loc == null)
            return false;
        bool isMountain = string.Equals(loc.NameOrUniqueName, "Mountain", StringComparison.OrdinalIgnoreCase);
        foreach (var kv in loc.objects.Pairs)
        {
            Point pt = kv.Key.ToPoint();
            if (quarryOnly
                ? (pt.X < QuarryMinX || pt.X > QuarryMaxX || pt.Y < QuarryMinY || pt.Y > QuarryMaxY)
                : (isMountain && pt.X > LockedMountainMaxX))
                continue;
            if (IsSafeCommonStoneNode(loc, kv.Key, kv.Value))
                return true;
        }
        return false;
    }

    /// <summary>Wood / Stone still missing that no valley map can provide today (what Robin's shop is for).</summary>
    internal static void GetAmountsWithoutRealSource(int missingWood, int missingStone, out int woodToBuy, out int stoneToBuy)
    {
        RefreshRealSources();
        woodToBuy = _forestHasWood ? 0 : missingWood;
        stoneToBuy = _quarryHasStone || _mountainHasStone || _backwoodsHasStone ? 0 : missingStone;
    }

    /// <summary>What this child takes to Robin's counter: what the valley cannot give, or the last pieces of a first Coop.</summary>
    private static void GetAmountsToBuy(GrownChildProfile profile, int missingWood, int missingStone, out int woodToBuy, out int stoneToBuy)
    {
        if (GrownChildRobinMaterialsService.ShouldFinishFirstCoopAtRobin(profile, missingWood, missingStone))
        {
            woodToBuy = missingWood;
            stoneToBuy = missingStone;
            return;
        }
        GetAmountsWithoutRealSource(missingWood, missingStone, out woodToBuy, out stoneToBuy);
    }

    /// <summary>
    /// v9.4.1 True while stone cannot be had for a reasonable effort: none lies in the valley (the quarry is still closed)
    /// and Robin asks more than this child can justify. Building plans that need stone step aside instead of blocking the others.
    /// </summary>
    internal static bool IsStoneOutOfReach(GrownChildProfile profile, int missingStone)
    {
        if (!Context.IsWorldReady)
            return false;
        RefreshRealSources();
        return !_quarryHasStone && !_mountainHasStone && !_backwoodsHasStone
            && !GrownChildRobinMaterialsService.IsStoneWorthBuying(profile, missingStone);
    }

    public static bool IsQuarryBridgeUnlocked()
    {
        if (!Context.IsWorldReady)
            return false;
        if (Game1.MasterPlayer?.mailReceived?.Contains("ccCraftsRoom") == true
            || Game1.MasterPlayer?.mailReceived?.Contains("jojaCraftsRoom") == true)
        {
            return true;
        }

        // Physical fallback: if a custom mod repaired the Mountain Quarry bridge tile directly without mail
        var mountain = Game1.getLocationFromName("Mountain");
        if (mountain != null && GrownChildHouseholdRoutineService.IsStaticPassable(mountain, new Point(95, 26), null))
            return true;

        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. Modular Material Need Detection (All Professions)
    // ─────────────────────────────────────────────────────────────────────────

    // v9.3.10 (B4b): the build forecast runs a full estate spot search; it is polled every 10 ticks, so it is cached per
    // child for one 10-minute game step and recomputed at once when gold, wood or stone change.
    private readonly record struct ForecastCacheKey(int TotalDays, int TimeOfDay, int Gold, int Wood, int Stone);
    private static readonly Dictionary<string, (ForecastCacheKey Key, EstateNextBuildForecast Forecast)> _forecastCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static EstateNextBuildForecast GetCachedBuildForecast(GrownChildProfile profile)
    {
        var key = new ForecastCacheKey(
            Game1.Date.TotalDays,
            Game1.timeOfDay,
            profile.SavingsGold,
            profile.Territory?.WoodCount ?? 0,
            profile.Territory?.StoneCount ?? 0);
        if (_forecastCache.TryGetValue(profile.ChildNpcId, out var entry) && entry.Key == key)
            return entry.Forecast;

        var forecast = GrownChildEstateBuilderService.EvaluateNextBuildForecast(profile);
        _forecastCache[profile.ChildNpcId] = (key, forecast);
        return forecast;
    }

    /// <summary>v9.3.10 (B4b): drops every cached forecast (save loaded / day start / return to title).</summary>
    internal static void ClearForecastCache() => _forecastCache.Clear();

    public static bool TryGetMaterialNeedForChild(
        GrownChildProfile? profile,
        out bool needsWood,
        out bool needsStone,
        out int missingWood,
        out int missingStone)
    {
        needsWood = false;
        needsStone = false;
        missingWood = 0;
        missingStone = 0;

        if (profile == null || !profile.IsIndependent)
            return false;

        // Respect explicit parent toggle disabling forestry/material gathering in Act 3
        if (profile.Territory?.IsTaskDisabled("forestry") == true)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
            return false;

        // 1. Rancher Stage 2/3 real Coop / Barn material needs (buildable territories only)
        if (profile.IsRancher && terrLoc.IsBuildableLocation())
        {
            var ownedCoop = GrownChildRanchService.FindOwnedCoop(profile);
            if (ownedCoop == null && !profile.CoopRequested)
            {
                GrownChildRanchService.GetRanchBuildCostsAndShortfall(
                    profile, "Coop",
                    out _, out _, out _,
                    out _, out int missW, out int missS);
                missingWood = Math.Max(missingWood, missW);
                missingStone = Math.Max(missingStone, missS);
            }
            else if (profile.GrowthStage >= 3 && ownedCoop != null
                && GrownChildRanchService.FindOwnedBarn(profile) == null
                && !profile.BarnRequested)
            {
                GrownChildRanchService.GetRanchBuildCostsAndShortfall(
                    profile, "Barn",
                    out _, out _, out _,
                    out _, out int missW, out int missS);
                missingWood = Math.Max(missingWood, missW);
                missingStone = Math.Max(missingStone, missS);
            }
        }

        // 2. Act 3 Expansion material needs for ANY profession (Farmer, Rancher, Fisher, future careers)
        if (profile.IsExpansionActive)
        {
            var forecast = GetCachedBuildForecast(profile);
            if (forecast != null
                && (string.Equals(forecast.StatusKind, "needs_resources", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(forecast.StatusKind, "cooldown", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(forecast.StatusKind, "ready_next_day", StringComparison.OrdinalIgnoreCase)))
            {
                int estMissW = Math.Max(0, forecast.RequiredWood - forecast.CurrentWood);
                int estMissS = Math.Max(0, forecast.RequiredStone - forecast.CurrentStone);
                missingWood = Math.Max(missingWood, estMissW);
                missingStone = Math.Max(missingStone, estMissS);
            }
        }

        needsWood = missingWood > 0;
        needsStone = missingStone > 0;
        return needsWood || needsStone;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. Schedule Integration Helper (Forest Wood & Quarry/Mountain Stone)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TryResolveExpeditionStop(
        GrownChildProfile profile,
        int timeOfDay,
        int siblingOffsetX,
        bool isEarlyRancherWindow,
        out string mapName,
        out Point standTile,
        out int facing,
        out string activityTag,
        out int blockStartTime)
    {
        mapName = string.Empty;
        standTile = Point.Zero;
        facing = 2;
        activityTag = string.Empty;
        blockStartTime = 1130;

        if (!Context.IsWorldReady || profile == null || !profile.IsIndependent)
            return false;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) || Game1.isLightning)
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return false;

        int minStart = isEarlyRancherWindow ? 900 : 1130;
        if (timeOfDay < minStart || timeOfDay >= 1630)
            return false;

        string terrMap = profile.EffectiveTerritoryLocationName;
        if (!string.Equals(terrMap, "Farm", StringComparison.OrdinalIgnoreCase)
            && !GrownChildHouseholdRoutineService.CanReachValleyFromLocation(terrMap))
        {
            return false;
        }

        if (!TryGetMaterialNeedForChild(profile, out bool needsWood, out bool needsStone, out int missingWood, out int missingStone))
            return false;

        GetAmountsToBuy(profile, missingWood, missingStone, out int woodToBuy, out int stoneToBuy);
        if ((woodToBuy > 0 || stoneToBuy > 0)
            && GrownChildRobinMaterialsService.ShouldVisitRobin(profile, timeOfDay, woodToBuy, stoneToBuy))
        {
            mapName = "ScienceHouse";
            standTile = GrownChildRobinMaterialsService.CounterStand;
            facing = 0;
            activityTag = GrownChildRobinMaterialsService.ActivityTag;
            blockStartTime = minStart;
            return true;
        }

        // Robin closed, out of hours or already visited today: whatever the valley still has is gathered by hand as always
        GetAmountsWithoutRealSource(missingWood, missingStone, out woodToBuy, out stoneToBuy);
        bool canGatherWood = needsWood && woodToBuy <= 0 && !HasReachedDailyWoodCap(profile.ChildNpcId);
        bool canGatherStone = needsStone && stoneToBuy <= 0 && !HasReachedDailyStoneCap(profile.ChildNpcId);
        if (!canGatherWood && !canGatherStone)
            return false;

        bool chooseWood;
        if (canGatherWood && !canGatherStone)
        {
            chooseWood = true;
        }
        else if (!canGatherWood && canGatherStone)
        {
            chooseWood = false;
        }
        else
        {
            // Both Wood & Stone needed: alternate cleanly by day/slot (biasing Wood if Stone shortfall is small)
            chooseWood = ((Game1.dayOfMonth + profile.SlotIndex) % 2 == 0) || (missingWood >= missingStone * 3 && Game1.dayOfMonth % 3 != 0);
        }

        blockStartTime = minStart;

        if (chooseWood)
        {
            mapName = "Forest";
            Point rawForest = (profile.SlotIndex % 2 == 0) ? new Point(54, 42) : new Point(70, 48);
            standTile = ResolveValidatedPublicStandTile("Forest", rawForest, siblingOffsetX, quarryOnly: false, lockedMountainOnly: false);
            facing = 2;
            activityTag = ActivityTagForestWood;
            return true;
        }

        if (IsQuarryBridgeUnlocked())
        {
            mapName = "Mountain";
            Point rawQuarry = (profile.SlotIndex % 2 == 0) ? new Point(112, 26) : new Point(118, 28);
            standTile = ResolveValidatedPublicStandTile("Mountain", rawQuarry, siblingOffsetX, quarryOnly: true, lockedMountainOnly: false);
            facing = 2;
            activityTag = ActivityTagQuarryStone;
            return true;
        }

        // Quarry bridge still locked: collect loose common stones strictly west of the broken bridge on Mountain or Backwoods
        bool useBackwoods = _backwoodsHasStone && (!_mountainHasStone || (Game1.dayOfMonth + profile.SlotIndex) % 2 == 1);
        if (useBackwoods)
        {
            mapName = "Backwoods";
            standTile = ResolveValidatedPublicStandTile("Backwoods", new Point(26, 16), siblingOffsetX, quarryOnly: false, lockedMountainOnly: false);
        }
        else
        {
            mapName = "Mountain";
            standTile = ResolveValidatedPublicStandTile("Mountain", new Point(52, 24), siblingOffsetX, quarryOnly: false, lockedMountainOnly: true);
        }
        facing = 2;
        activityTag = ActivityTagMountainStone;
        return true;
    }

    private static Point ResolveValidatedPublicStandTile(
        string mapName,
        Point desired,
        int siblingOffsetX,
        bool quarryOnly,
        bool lockedMountainOnly)
    {
        var loc = Game1.getLocationFromName(mapName);
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return desired;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        int minX = quarryOnly ? QuarryMinX : 2;
        int maxX = quarryOnly ? Math.Min(QuarryMaxX, mapW - 2) : (lockedMountainOnly ? Math.Min(LockedMountainMaxX, mapW - 2) : Math.Max(2, mapW - 2));
        int minY = quarryOnly ? QuarryMinY : 2;
        int maxY = quarryOnly ? Math.Min(QuarryMaxY, mapH - 2) : Math.Max(2, mapH - 2);

        Point shifted = new(Math.Clamp(desired.X + siblingOffsetX, minX, maxX), Math.Clamp(desired.Y, minY, maxY));
        if (GrownChildHouseholdRoutineService.IsStaticPassable(loc, shifted, null))
            return shifted;

        for (int r = 1; r <= 8; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    Point cand = new(shifted.X + dx, shifted.Y + dy);
                    if (cand.X < minX || cand.X > maxX || cand.Y < minY || cand.Y > maxY)
                        continue;
                    if (GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand, null))
                        return cand;
                }
            }
        }

        return shifted;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Real-Time Physical A* Gathering Loop (When a Player Observes)
    // ─────────────────────────────────────────────────────────────────────────

    public void Update(ulong gameTick)
    {
        // v9.0 Phase offset 1: staggered against the other child services' 10-tick loops (no shared spike frame)
        if (!Context.IsWorldReady || !Context.IsMainPlayer || (gameTick + UpdatePhaseOffset) % TickInterval != 0)
            return;
        if (Game1.eventUp || Game1.paused || !GrownChildRegistryService.Instance.IsSystemActive)
            return;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) || Game1.isLightning)
        {
            if (_activeOrders.Count > 0)
                _activeOrders.Clear();
            return;
        }

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.ResourceGathering))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            var loc = npc.currentLocation;
            // NEVER touch the player's Farm (or any child territory — TerritoryWorkDirector handles territory forestry)
            if (loc is Farm)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            // 60 FPS Dual-Engine Guard: run live physical A* ONLY when at least one online farmer is watching this map
            if (!GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            string locName = loc.NameOrUniqueName ?? string.Empty;
            var scheduled = GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(profile, Game1.timeOfDay);
            bool inForestWood = string.Equals(scheduled.ActivityTag, ActivityTagForestWood, StringComparison.OrdinalIgnoreCase)
                && string.Equals(locName, "Forest", StringComparison.OrdinalIgnoreCase);
            bool inQuarryStone = string.Equals(scheduled.ActivityTag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase)
                && string.Equals(locName, "Mountain", StringComparison.OrdinalIgnoreCase)
                && IsQuarryBridgeUnlocked();
            bool inMountainStone = string.Equals(scheduled.ActivityTag, ActivityTagMountainStone, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(locName, "Mountain", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(locName, "Backwoods", StringComparison.OrdinalIgnoreCase));

            if (string.Equals(scheduled.ActivityTag, GrownChildRobinMaterialsService.ActivityTag, StringComparison.OrdinalIgnoreCase))
            {
                _activeOrders.Remove(profile.ChildNpcId);
                if (TryGetMaterialNeedForChild(profile, out _, out _, out int shopMissW, out int shopMissS))
                {
                    GetAmountsToBuy(profile, shopMissW, shopMissS, out int shopW, out int shopS);
                    if (GrownChildRobinMaterialsService.TryBuyAtCounter(profile, npc, watched: true, shopW, shopS, gameTick))
                        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
                }
                continue;
            }

            if (!inForestWood && !inQuarryStone && !inMountainStone)
            {
                _activeOrders.Remove(profile.ChildNpcId);
                continue;
            }

            if (_activeOrders.TryGetValue(profile.ChildNpcId, out var activeOrder))
            {
                if (!string.Equals(activeOrder.LocationName, locName, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(activeOrder.ActivityTag, scheduled.ActivityTag, StringComparison.OrdinalIgnoreCase))
                {
                    _activeOrders.Remove(profile.ChildNpcId);
                    continue;
                }

                TickActiveOrder(loc, npc, profile, activeOrder, gameTick);
                continue;
            }

            if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong pauseUntil) && gameTick < pauseUntil)
                continue;

            ActiveGatherOrder? nextOrder = null;
            if (inForestWood)
            {
                if (!HasReachedDailyWoodCap(profile.ChildNpcId)
                    && TryGetMaterialNeedForChild(profile, out bool needsW, out _, out _, out _)
                    && needsW)
                {
                    nextOrder = TryPickNextForestWoodOrder(loc, npc, profile, gameTick);
                }
            }
            else if (inQuarryStone || inMountainStone)
            {
                if (!HasReachedDailyStoneCap(profile.ChildNpcId)
                    && TryGetMaterialNeedForChild(profile, out _, out bool needsS, out _, out _)
                    && needsS)
                {
                    nextOrder = TryPickNextStoneOrder(loc, npc, profile, inQuarryStone, scheduled.ActivityTag, gameTick);
                }
            }

            if (nextOrder != null)
            {
                _activeOrders[profile.ChildNpcId] = nextOrder;
                TickActiveOrder(loc, npc, profile, nextOrder, gameTick);
            }
            else
            {
                // Cap reached or need fulfilled -> let schedule re-evaluate smoothly without polling every frame
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 180UL;
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            }
        }
    }

    private void TickActiveOrder(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        ActiveGatherOrder order,
        ulong gameTick)
    {
        if (!IsOrderStillValid(loc, order))
        {
            _activeOrders.Remove(profile.ChildNpcId);
            return;
        }

        float distToTarget = Vector2.Distance(npc.Tile, order.TargetTile);
        float distToStand = Vector2.Distance(npc.Tile, order.StandTile.ToVector2());
        if (distToTarget <= 1.75f || distToStand <= 0.90f)
        {
            npc.controller = null;
            npc.Halt();
            npc.faceGeneralDirection(new Vector2(order.TargetTile.X * 64f + 32f, order.TargetTile.Y * 64f + 32f));

            bool mutated = ExecuteOrderAction(loc, npc, profile, order, gameTick);
            if (mutated)
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }

            _activeOrders.Remove(profile.ChildNpcId);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 75UL;

            // If cap or material target was reached, release schedule block cleanly so child continues their day
            if ((order.ActivityTag == ActivityTagForestWood && HasReachedDailyWoodCap(profile.ChildNpcId))
                || ((order.ActivityTag == ActivityTagQuarryStone || order.ActivityTag == ActivityTagMountainStone)
                    && HasReachedDailyStoneCap(profile.ChildNpcId))
                || !TryGetMaterialNeedForChild(profile, out _, out _, out _, out _))
            {
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            }
            return;
        }

        // Anti-stuck watchdog (90 ticks)
        if (Vector2.DistanceSquared(npc.Tile, order.LastTile) < 0.01f)
        {
            order.StuckTicks += (int)TickInterval;
            if (order.StuckTicks >= MaxStuckTicks)
            {
                npc.controller = null;
                npc.Halt();
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 1200UL);
                _activeOrders.Remove(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
                return;
            }
        }
        else
        {
            order.LastTile = npc.Tile;
            order.StuckTicks = 0;
        }

        if (npc.controller == null)
        {
            if (!TryStartAStarWalk(loc, npc, order.StandTile, maxExpansions: 8000))
            {
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 1200UL);
                _activeOrders.Remove(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 30UL;
            }
        }
    }

    private bool ExecuteOrderAction(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        ActiveGatherOrder order,
        ulong gameTick)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;

        if (order.Kind is GatherOrderKind.ForestTwig or GatherOrderKind.ForestWildTree)
        {
            int remainingCap = Math.Max(0, MaxDailyWoodGathered - GetDailyWoodGathered(profile.ChildNpcId));
            if (remainingCap <= 0)
                return false;

            // v9.3.11 (D2): exact vanilla yields from REAL objects only (twig 1, mature tree 12 + stump 5, Pine +1,
            // bush-stage sapling 4). A target whose yield exceeds the remaining daily cap is left intact: nothing wasted.
            if (!TryResolveWoodTargetYield(loc, order, out int rawWood, out bool fellMature)
                || rawWood > remainingCap
                || rawWood > BackpackRoom(profile, GrownChildProfile.MaterialWood))
            {
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 3600UL);
                return false;
            }

            if (order.Kind == GatherOrderKind.ForestTwig)
                loc.objects.Remove(order.TargetTile);
            else
                loc.terrainFeatures.Remove(order.TargetTile);
            NpcActionExecutor.InvalidateWalkabilityTile(loc, order.TargetTile.ToPoint());

            int actuallyAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, rawWood);
            if (actuallyAdded <= 0)
                return false;

            _woodGatheredTodayByChild[profile.ChildNpcId] = GetDailyWoodGathered(profile.ChildNpcId) + actuallyAdded;

            try
            {
                ToolAnimationService.PlayAxeSwing(loc, npc, order.TargetTile.ToPoint(), playSound: false);
                if (Game1.currentLocation == loc)
                {
                    loc.playSound("axchop", order.TargetTile);
                    loc.playSound("woodWhack", order.TargetTile);
                    if (fellMature)
                    {
                        loc.playSound("treecrack", order.TargetTile);
                        loc.playSound("treethud", order.TargetTile);
                    }
                }
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            TryShowGatherBubble(loc, npc, profile, owner, isWood: true, gameTick);
            return true;
        }
        else
        {
            int cap = GetDailyStoneCap();
            int remainingCap = Math.Max(0, cap - GetDailyStoneGathered(profile.ChildNpcId));
            if (remainingCap <= 0)
                return false;

            // v9.3.11 (D2/N1): only real stone nodes, exact vanilla yield (+ vanilla Coal roll kept by the child)
            if (order.Kind != GatherOrderKind.StoneNode
                || !loc.objects.TryGetValue(order.TargetTile, out var rockObj)
                || !IsSafeCommonStoneNode(loc, order.TargetTile, rockObj))
            {
                return false;
            }

            int rawStone = GrownChildHarvestMath.ResolveVanillaStoneYield(rockObj.ItemId, (int)order.TargetTile.X, (int)order.TargetTile.Y, out int coal);
            if (rawStone > remainingCap || rawStone > BackpackRoom(profile, GrownChildProfile.MaterialStone))
            {
                MarkTileTemporarilySkipped(profile.ChildNpcId, order.TargetTile.ToPoint(), gameTick + 3600UL);
                return false;
            }

            loc.objects.Remove(order.TargetTile);
            NpcActionExecutor.InvalidateWalkabilityTile(loc, order.TargetTile.ToPoint());

            int actuallyAdded = profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, rawStone);
            if (actuallyAdded <= 0)
                return false;
            if (coal > 0)
                profile.AddMaterialToBackpack(GrownChildHarvestMath.CoalQid, coal);

            _stoneGatheredTodayByChild[profile.ChildNpcId] = GetDailyStoneGathered(profile.ChildNpcId) + actuallyAdded;

            try
            {
                ToolAnimationService.PlayPickaxeSwing(loc, npc, order.TargetTile.ToPoint());
                if (Game1.currentLocation == loc)
                    loc.playSound("stoneCrack", order.TargetTile);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            TryShowGatherBubble(loc, npc, profile, owner, isWood: false, gameTick);
            return true;
        }
    }

    private static int BackpackRoom(GrownChildProfile profile, string material)
    {
        return Math.Max(0, GrownChildProfile.MaxBackpackStackPerItem - profile.GetMaterialCountInBackpack(material));
    }

    /// <summary>v9.3.11 (D2): vanilla wood of a still-valid real target (twig 1; wild tree via <see cref="GrownChildHarvestMath.ResolveVanillaTreeWood"/>).</summary>
    private static bool TryResolveWoodTargetYield(GameLocation loc, ActiveGatherOrder order, out int wood, out bool fellMature)
    {
        wood = 0;
        fellMature = false;
        if (order.Kind == GatherOrderKind.ForestTwig)
        {
            if (!loc.objects.TryGetValue(order.TargetTile, out var twigObj) || !IsSafeForestTwig(loc, order.TargetTile, twigObj))
                return false;
            wood = 1;
            return true;
        }
        if (order.Kind == GatherOrderKind.ForestWildTree)
        {
            if (!IsSafeForestWildTree(loc, order.TargetTile, out Tree? tree) || tree == null)
                return false;
            fellMature = !tree.stump.Value && tree.growthStage.Value >= Tree.treeStage;
            wood = GrownChildHarvestMath.ResolveVanillaTreeWood(tree, includeStumpOfMature: true);
            return wood > 0;
        }
        return false;
    }

    private void TryShowGatherBubble(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        bool isWood,
        ulong gameTick)
    {
        var set = isWood ? _didWoodBubbleToday : _didStoneBubbleToday;
        if (set.Contains(profile.ChildNpcId))
            return;
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            return;

        set.Add(profile.ChildNpcId);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string key = isWood
            ? "grown_child.gather.bubble.forest_wood"
            : (IsQuarryBridgeUnlocked() && string.Equals(loc.NameOrUniqueName, "Mountain", StringComparison.OrdinalIgnoreCase)
                ? "grown_child.gather.bubble.quarry_stone"
                : "grown_child.gather.bubble.mountain_stone");
        string line = I18n.Get(key, new { parentTitle, childName = profile.DisplayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600, isPrioritySpeech: false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. Safe Target Scanners (Forest Twigs/Wild Trees & Common Stone Nodes)
    // ─────────────────────────────────────────────────────────────────────────

    private ActiveGatherOrder? TryPickNextForestWoodOrder(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        Point fromTile = npc.TilePoint;
        float bestDistSq = float.MaxValue;
        Vector2 bestTile = Vector2.Zero;
        Point bestStand = Point.Zero;
        GatherOrderKind bestKind = GatherOrderKind.ForestTwig;
        bool found = false;

        // 1. Prefer natural twigs in Forest (0 visual disruption, always safe)
        if (loc.objects != null)
        {
            foreach (var kv in loc.objects.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;
                if (!IsSafeForestTwig(loc, kv.Key, kv.Value))
                    continue;

                float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), kv.Key);
                if (dSq > 36f * 36f || dSq >= bestDistSq)
                    continue;
                if (!TryFindAdjacentStandTile(loc, pt, fromTile, out Point stand))
                    continue;

                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                bestKind = GatherOrderKind.ForestTwig;
                found = true;
            }
        }

        // 2. Wild common untapped trees in Forest (NEVER tapped, NEVER fertilized, NEVER fruit/specialty trees, NEVER near player chests/machines)
        int woodRoom = Math.Min(
            Math.Max(0, MaxDailyWoodGathered - GetDailyWoodGathered(profile.ChildNpcId)),
            BackpackRoom(profile, GrownChildProfile.MaterialWood));
        if (!found && loc.terrainFeatures != null)
        {
            foreach (var kv in loc.terrainFeatures.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;
                if (!IsSafeForestWildTree(loc, kv.Key, out Tree? wildTree))
                    continue;
                // v9.3.11 (D2): never pick a tree whose real vanilla wood would overflow today's cap (no waste)
                int treeWood = GrownChildHarvestMath.ResolveVanillaTreeWood(wildTree, includeStumpOfMature: true);
                if (treeWood <= 0 || treeWood > woodRoom)
                    continue;

                float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), kv.Key);
                if (dSq > 34f * 34f || dSq >= bestDistSq)
                    continue;
                if (!TryFindAdjacentStandTile(loc, pt, fromTile, out Point stand))
                    continue;

                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                bestKind = GatherOrderKind.ForestWildTree;
                found = true;
            }
        }

        // v9.3.11 (D2): no real twig or tree left -> nothing to gather (0 invented wood)
        if (!found)
            return null;

        return new ActiveGatherOrder
        {
            Kind = bestKind,
            LocationName = loc.NameOrUniqueName ?? "Forest",
            ActivityTag = ActivityTagForestWood,
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private ActiveGatherOrder? TryPickNextStoneOrder(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        bool quarryMode,
        string activityTag,
        ulong gameTick)
    {
        Point fromTile = npc.TilePoint;
        float bestDistSq = float.MaxValue;
        Vector2 bestTile = Vector2.Zero;
        Point bestStand = Point.Zero;
        GatherOrderKind bestKind = GatherOrderKind.StoneNode;
        bool found = false;

        bool isMountain = string.Equals(loc.NameOrUniqueName, "Mountain", StringComparison.OrdinalIgnoreCase);

        if (loc.objects != null)
        {
            foreach (var kv in loc.objects.Pairs)
            {
                Point pt = kv.Key.ToPoint();
                if (quarryMode)
                {
                    if (pt.X < QuarryMinX || pt.X > QuarryMaxX || pt.Y < QuarryMinY || pt.Y > QuarryMaxY)
                        continue;
                }
                else if (isMountain && pt.X > LockedMountainMaxX)
                {
                    // NEVER cross or target anything past the broken Quarry bridge!
                    continue;
                }

                if (IsTileTemporarilySkipped(profile.ChildNpcId, pt, gameTick))
                    continue;
                if (!IsSafeCommonStoneNode(loc, kv.Key, kv.Value))
                    continue;

                float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), kv.Key);
                if (dSq > 32f * 32f || dSq >= bestDistSq)
                    continue;
                if (!TryFindAdjacentStandTile(loc, pt, fromTile, out Point stand))
                    continue;
                if (quarryMode && (stand.X < QuarryMinX - 1 || stand.X > QuarryMaxX + 1))
                    continue;
                if (!quarryMode && isMountain && stand.X > LockedMountainMaxX)
                    continue;

                bestDistSq = dSq;
                bestTile = kv.Key;
                bestStand = stand;
                bestKind = GatherOrderKind.StoneNode;
                found = true;
            }
        }

        // v9.3.11 (D2): no real stone node left -> nothing to gather (0 invented stone)
        if (!found)
            return null;

        return new ActiveGatherOrder
        {
            Kind = bestKind,
            LocationName = loc.NameOrUniqueName ?? "Mountain",
            ActivityTag = activityTag,
            TargetTile = bestTile,
            StandTile = bestStand,
            LastTile = npc.Tile,
            StartedTick = gameTick
        };
    }

    private static bool IsSafeForestTwig(GameLocation loc, Vector2 tile, StardewValley.Object? obj)
    {
        if (loc == null || loc is Farm || obj == null)
            return false;
        if (FarmTaskHelper.IsProtectedPlayerObject(obj) || obj.bigCraftable.Value || obj.heldObject.Value != null || obj.HasBeenInInventory)
            return false;
        if (loc.terrainFeatures.ContainsKey(tile))
            return false;
        return obj.IsTwig() || obj.ItemId is "294" or "295";
    }

    private static bool IsSafeForestWildTree(GameLocation loc, Vector2 tile, out Tree? tree)
    {
        tree = null;
        if (loc == null || loc is Farm)
            return false;
        if (loc.objects.ContainsKey(tile))
            return false;

        // Protect any tile adjacent to a player-placed chest, machine, or big craftable in Forest
        if (HasNearbyPlayerCraftable(loc, tile.ToPoint(), radius: 1))
            return false;

        if (!GrownChildMiniFarmService.IsChoppableWildZoneTree(loc, tile, out tree) || tree == null)
            return false;

        // Strictly common Oak ("1"), Maple ("2"), Pine ("3") wild trees only
        return tree.treeType.Value is "1" or "2" or "3";
    }

    /// <summary>
    /// Returns true ONLY for plain common Stone nodes (never Copper/Iron/Gold/Iridium/Mystic/Gem/Geode/Radioactive nodes,
    /// never player chests/machines/furniture/craftables).
    /// </summary>
    private static bool IsSafeCommonStoneNode(GameLocation loc, Vector2 tile, StardewValley.Object? obj)
    {
        if (loc == null || loc is Farm || obj == null)
            return false;
        if (FarmTaskHelper.IsProtectedPlayerObject(obj) || obj.bigCraftable.Value || obj.heldObject.Value != null || obj.HasBeenInInventory)
            return false;
        if (loc.terrainFeatures.ContainsKey(tile))
            return false;

        return obj.ItemId is "343" or "450" or "668" or "670" or "760" or "762" or "845" or "846" or "847";
    }

    private static bool HasNearbyPlayerCraftable(GameLocation loc, Point center, int radius)
    {
        if (loc.objects == null || loc.objects.Length == 0)
            return false;

        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                Vector2 probe = new(center.X + dx, center.Y + dy);
                if (loc.objects.TryGetValue(probe, out var obj) && obj != null
                    && (obj.bigCraftable.Value || FarmTaskHelper.IsProtectedPlayerObject(obj)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool IsOrderStillValid(GameLocation loc, ActiveGatherOrder order)
    {
        return order.Kind switch
        {
            GatherOrderKind.ForestTwig => loc.objects.TryGetValue(order.TargetTile, out var o) && IsSafeForestTwig(loc, order.TargetTile, o),
            GatherOrderKind.ForestWildTree => IsSafeForestWildTree(loc, order.TargetTile, out _),
            GatherOrderKind.StoneNode => loc.objects.TryGetValue(order.TargetTile, out var s) && IsSafeCommonStoneNode(loc, order.TargetTile, s),
            _ => false
        };
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. 60 FPS Offscreen Gathering Batch (Called by GrownChildOffscreenSimService)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TryRunOffscreenGatheringBatch(
        GrownChildProfile profile,
        int newTime,
        bool forceAllCadences,
        out int woodAdded,
        out int stoneAdded)
    {
        woodAdded = 0;
        stoneAdded = 0;

        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) || Game1.isLightning)
            return false;

        // Cadence: every 30 in-game minutes during the child's gathering window
        int totalMinutes = (newTime / 100) * 60 + (newTime % 100);
        if (!forceAllCadences && totalMinutes % 30 != 0)
            return false;

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var npcLoc = npc?.currentLocation;
        if (npcLoc != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(npcLoc))
            return false;

        var scheduled = GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(profile, newTime);
        if (!IsGatheringActivityTag(scheduled.ActivityTag))
            return false;

        // Only simulate offscreen gathering once the child has actually reached the target map (or in QA forceAllCadences)
        if (!forceAllCadences
            && (npcLoc == null || !string.Equals(npcLoc.NameOrUniqueName, scheduled.LocationName, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var targetLoc = Game1.getLocationFromName(scheduled.LocationName);
        if (targetLoc != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(targetLoc))
            return false;

        if (!TryGetMaterialNeedForChild(profile, out bool needsWood, out bool needsStone, out int missW, out int missS))
            return false;

        ClearActiveOrderForChild(profile.ChildNpcId);

        // v9.4.1 Nothing real left in the valley: the child pays Robin for it with its own savings (saved by the caller)
        if (string.Equals(scheduled.ActivityTag, GrownChildRobinMaterialsService.ActivityTag, StringComparison.OrdinalIgnoreCase))
        {
            GetAmountsToBuy(profile, missW, missS, out int shopW, out int shopS);
            int woodBefore = profile.GetMaterialCountInBackpack(GrownChildProfile.MaterialWood);
            int stoneBefore = profile.GetMaterialCountInBackpack(GrownChildProfile.MaterialStone);
            if (!GrownChildRobinMaterialsService.TryBuyAtCounter(profile, npc, watched: false, shopW, shopS, ModEntry.CurrentTick))
                return false;
            woodAdded = profile.GetMaterialCountInBackpack(GrownChildProfile.MaterialWood) - woodBefore;
            stoneAdded = profile.GetMaterialCountInBackpack(GrownChildProfile.MaterialStone) - stoneBefore;
            return true;
        }

        if (string.Equals(scheduled.ActivityTag, ActivityTagForestWood, StringComparison.OrdinalIgnoreCase))
        {
            if (!needsWood)
                return false;
            int rem = Math.Min(
                Math.Max(0, MaxDailyWoodGathered - GetDailyWoodGathered(profile.ChildNpcId)),
                BackpackRoom(profile, GrownChildProfile.MaterialWood));
            if (rem <= 0 || targetLoc == null)
                return false;

            // v9.3.11 (D2): consume up to 2 REAL twigs / wild trees on the map with exact vanilla yields (0 invented wood)
            int added = ConsumeRealWoodTargetsOffscreen(targetLoc, profile, rem, maxTargets: 2);
            if (added <= 0)
                return false;

            _woodGatheredTodayByChild[profile.ChildNpcId] = GetDailyWoodGathered(profile.ChildNpcId) + added;
            woodAdded = added;
            if (HasReachedDailyWoodCap(profile.ChildNpcId))
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            return true;
        }

        if (string.Equals(scheduled.ActivityTag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(scheduled.ActivityTag, ActivityTagMountainStone, StringComparison.OrdinalIgnoreCase))
        {
            if (!needsStone)
                return false;
            int cap = GetDailyStoneCap();
            int rem = Math.Min(
                Math.Max(0, cap - GetDailyStoneGathered(profile.ChildNpcId)),
                BackpackRoom(profile, GrownChildProfile.MaterialStone));
            if (rem <= 0 || targetLoc == null)
                return false;

            // v9.3.11 (D2/N1): break up to 2 REAL stone nodes with vanilla yield + vanilla Coal roll (0 invented stone)
            bool quarryMode = string.Equals(scheduled.ActivityTag, ActivityTagQuarryStone, StringComparison.OrdinalIgnoreCase);
            int added = ConsumeRealStoneNodesOffscreen(targetLoc, profile, rem, quarryMode, maxTargets: 2);
            if (added <= 0)
                return false;

            _stoneGatheredTodayByChild[profile.ChildNpcId] = GetDailyStoneGathered(profile.ChildNpcId) + added;
            stoneAdded = added;
            if (HasReachedDailyStoneCap(profile.ChildNpcId))
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            return true;
        }

        return false;
    }

    /// <summary>
    /// v9.3.11 (D2): offscreen batch on real map targets only (no A*, no animation: nobody is watching this map).
    /// A target is consumed only if its whole vanilla yield fits in <paramref name="room"/>.
    /// </summary>
    private int ConsumeRealWoodTargetsOffscreen(GameLocation loc, GrownChildProfile profile, int room, int maxTargets)
    {
        int gathered = 0;
        int consumed = 0;

        if (loc.objects != null && loc.objects.Length > 0)
        {
            List<Vector2>? twigs = null;
            foreach (var kv in loc.objects.Pairs)
            {
                if (consumed + (twigs?.Count ?? 0) >= maxTargets || gathered + (twigs?.Count ?? 0) >= room)
                    break;
                if (IsSafeForestTwig(loc, kv.Key, kv.Value))
                    (twigs ??= new List<Vector2>(maxTargets)).Add(kv.Key);
            }
            if (twigs != null)
            {
                foreach (var tile in twigs)
                {
                    loc.objects.Remove(tile);
                    NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
                    gathered += profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, 1);
                    consumed++;
                }
            }
        }

        if (consumed < maxTargets && gathered < room && loc.terrainFeatures != null)
        {
            List<(Vector2 Tile, int Wood)>? trees = null;
            int planned = gathered;
            foreach (var kv in loc.terrainFeatures.Pairs)
            {
                if (consumed + (trees?.Count ?? 0) >= maxTargets)
                    break;
                if (!IsSafeForestWildTree(loc, kv.Key, out Tree? tree))
                    continue;
                int wood = GrownChildHarvestMath.ResolveVanillaTreeWood(tree, includeStumpOfMature: true);
                if (wood <= 0 || planned + wood > room)
                    continue;
                planned += wood;
                (trees ??= new List<(Vector2, int)>(maxTargets)).Add((kv.Key, wood));
            }
            if (trees != null)
            {
                foreach (var (tile, wood) in trees)
                {
                    loc.terrainFeatures.Remove(tile);
                    NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
                    gathered += profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood);
                    consumed++;
                }
            }
        }

        if (gathered > 0)
            ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Offscreen: {profile.DisplayName} gathered {gathered} real wood from {consumed} target(s) in {loc.NameOrUniqueName}.", LogLevel.Trace);
        return gathered;
    }

    private int ConsumeRealStoneNodesOffscreen(GameLocation loc, GrownChildProfile profile, int room, bool quarryMode, int maxTargets)
    {
        if (loc.objects == null || loc.objects.Length == 0)
            return 0;

        bool isMountain = string.Equals(loc.NameOrUniqueName, "Mountain", StringComparison.OrdinalIgnoreCase);
        var picks = new List<(Vector2 Tile, int Stone, int Coal)>(maxTargets);
        int planned = 0;
        foreach (var kv in loc.objects.Pairs)
        {
            if (picks.Count >= maxTargets)
                break;
            Point pt = kv.Key.ToPoint();
            if (quarryMode)
            {
                if (pt.X < QuarryMinX || pt.X > QuarryMaxX || pt.Y < QuarryMinY || pt.Y > QuarryMaxY)
                    continue;
            }
            else if (isMountain && pt.X > LockedMountainMaxX)
            {
                continue;
            }
            if (!IsSafeCommonStoneNode(loc, kv.Key, kv.Value))
                continue;
            int stone = GrownChildHarvestMath.ResolveVanillaStoneYield(kv.Value.ItemId, pt.X, pt.Y, out int coal);
            if (planned + stone > room)
                continue;
            planned += stone;
            picks.Add((kv.Key, stone, coal));
        }

        int gathered = 0;
        foreach (var (tile, stone, coal) in picks)
        {
            loc.objects.Remove(tile);
            NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
            gathered += profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone);
            if (coal > 0)
                profile.AddMaterialToBackpack(GrownChildHarvestMath.CoalQid, coal);
        }

        if (gathered > 0)
            ModEntry.ModMonitor?.Log($"[GrownChildren][Gathering] Offscreen: {profile.DisplayName} broke {picks.Count} real stone node(s) in {loc.NameOrUniqueName} (+{gathered} stone).", LogLevel.Trace);
        return gathered;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 6. Pathing & Skip Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static bool TryFindAdjacentStandTile(GameLocation loc, Point targetTile, Point fromTile, out Point bestStand)
    {
        bestStand = Point.Zero;
        float bestDistSq = float.MaxValue;
        bool found = false;

        for (int i = 0; i < CardinalOffsets.Length; i++)
        {
            Point cand = new(targetTile.X + CardinalOffsets[i].X, targetTile.Y + CardinalOffsets[i].Y);
            if (!GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand))
                continue;

            float dSq = Vector2.DistanceSquared(fromTile.ToVector2(), cand.ToVector2());
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestStand = cand;
                found = true;
            }
        }

        return found;
    }

    private static bool TryStartAStarWalk(GameLocation loc, NPC npc, Point destTile, int maxExpansions)
    {
        var path = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(loc, npc.TilePoint, destTile, npc, maxExpansions: maxExpansions);
        if (path == null || path.Count <= 1)
            return false;

        // v9.3.12 Keeps the start tile when misaligned so moveRight never latches into a +X escape
        var st = GrownChildHouseholdRoutineService.BuildAlignedPathStack(loc, npc, path);

        npc.speed = 2;
        npc.addedSpeed = 0;
        npc.Halt();
        npc.controller = new PathFindController(st, loc, npc, destTile)
        {
            nonDestructivePathing = true
        };
        return npc.controller != null;
    }

    private bool IsTileTemporarilySkipped(string childNpcId, Point tile, ulong gameTick)
    {
        if (!_skippedTilesByChild.TryGetValue(childNpcId, out var map) || map == null)
            return false;
        return map.TryGetValue(tile, out ulong untilTick) && gameTick < untilTick;
    }

    private void MarkTileTemporarilySkipped(string childNpcId, Point tile, ulong untilTick)
    {
        if (!_skippedTilesByChild.TryGetValue(childNpcId, out var map) || map == null)
        {
            map = new Dictionary<Point, ulong>();
            _skippedTilesByChild[childNpcId] = map;
        }
        map[tile] = untilTick;
    }
}
