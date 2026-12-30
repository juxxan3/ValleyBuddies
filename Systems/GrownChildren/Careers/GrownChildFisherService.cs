using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.3.0 Pluggable Fisher vocation service for independent grown children (`CareerPath == "Fisher"`):
/// - Real physical fishing at validated Beach (X &lt; 58), Mountain lake, and Cindersap Forest river spots
///   using static passability + ComputeFullMapAStarPath (0 Game1.viewport, 0 Game1.ticks, 0 Harmony).
/// - Authentic seasonal/map/weather/rod-tier Stardew Valley 1.6 fish catalog verified via ItemRegistry.Create.
/// - Live bobber, rod visual, water ripples (broadcastSprites), and whitelisted audio cues.
/// - Autonomous Fiberglass (1,800g) and Iridium (7,500g) rod upgrades at Willy's FishShop.
/// - Every-3-day fresh fish gift to Mom/Dad (in-hand or mailbox letter) and real Farm Shipping Bin sales
///   at exact Item.sellToStorePrice() plus DayEnding flush safety net.
/// </summary>
public sealed class GrownChildFisherService
{
    public static GrownChildFisherService Instance { get; } = new();

    public const int MaxFishBasket = 12;
    private const ulong UpdatePhaseOffset = 6UL;
    public const int FiberglassRodCostGold = 1800;
    public const int IridiumRodCostGold = 7500;

    private enum FisherOrderPhase
    {
        WalkToSpot,
        FishingWait,
        BiteReel,
        DeliverToBin
    }

    private sealed class ActiveFisherOrder
    {
        public FisherOrderPhase Phase { get; set; }
        public string LocationName { get; init; } = string.Empty;
        public Point StandTile { get; init; }
        public Point WaterTile { get; init; }
        public int FacingDir { get; init; }
        public Vector2 BinTile { get; init; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong StartedTick { get; init; }
        public ulong WalkTimeoutTicks { get; init; } = 900UL;
        public ulong PhaseUntilTick { get; set; }
        public ulong NextRippleTick { get; set; }
        public bool PlayedMidSlosh { get; set; }
    }

    private readonly record struct FishingSpotCandidate(Point Stand, int FacingDir, Point DefaultWater);

    private static readonly FishingSpotCandidate[] BeachSpots =
    {
        new(new Point(28, 34), 2, new Point(28, 36)),
        new(new Point(29, 34), 2, new Point(29, 36)),
        new(new Point(18, 35), 2, new Point(18, 37)),
        new(new Point(22, 34), 2, new Point(22, 36))
    };

    private static readonly FishingSpotCandidate[] MountainSpots =
    {
        new(new Point(48, 32), 0, new Point(48, 30)),
        new(new Point(50, 32), 0, new Point(50, 30)),
        new(new Point(46, 32), 0, new Point(46, 30)),
        new(new Point(52, 32), 0, new Point(52, 30))
    };

    private static readonly FishingSpotCandidate[] ForestSpots =
    {
        new(new Point(70, 50), 2, new Point(70, 52)),
        new(new Point(52, 46), 2, new Point(52, 48)),
        new(new Point(54, 46), 2, new Point(54, 48)),
        new(new Point(68, 50), 2, new Point(68, 52))
    };

    private static readonly FishingSpotCandidate[] IslandWestSpots =
    {
        new(new Point(72, 76), 2, new Point(72, 78)), // South tropical beach
        new(new Point(66, 76), 2, new Point(66, 78)),
        new(new Point(79, 75), 2, new Point(79, 77)),
        new(new Point(54, 71), 2, new Point(54, 73))
    };

    private readonly Dictionary<string, ActiveFisherOrder> _activeOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _pauseUntilTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _catchBubblesByChildMapToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _fishCaughtTodayByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didWillyVisitToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didFishGiftToday = new(StringComparer.OrdinalIgnoreCase);

    private GrownChildFisherService() { }

    /// <summary>
    /// Progressive daily fish catch cap scaled by FishingRodTier:
    /// - Tier 1 (Bamboo — beginner): 3 fish/day (~120-280g/day)
    /// - Tier 2 (Fiberglass — upgraded at Willy's): 5 fish/day
    /// - Tier 3 (Iridium — Stage 3+ upgraded at Willy's): 7 fish/day
    /// </summary>
    public static int GetDailyFishCatchCap(GrownChildProfile? profile)
    {
        int rodTier = Math.Clamp(profile == null || profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3);
        int baseCap = (rodTier >= 3 && (profile == null || profile.GrowthStage >= 3))
            ? 7
            : (rodTier >= 2 ? 5 : 3);
        bool hasWormBin = profile?.PurchasedItemIds != null
            && profile.PurchasedItemIds.Contains("fisher_worm_bin", StringComparer.OrdinalIgnoreCase)
            && HasPhysicalOwnedCatalogMachine(profile, smoker: false);
        return baseCap + (hasWormBin ? 1 : 0);
    }

    // v9.1.1 (Q10): catalog bonuses (Worm Bin +1 cap, Fish Smoker x2) require the physical child-owned machine.
    // Scans outdoor maps at most once every ~10 s per child (never per frame).
    private const ulong CatalogMachineScanIntervalTicks = 600;
    private static readonly Dictionary<string, (ulong Tick, bool WormBin, bool Smoker)> s_catalogMachineScan = new(StringComparer.OrdinalIgnoreCase);

    public static bool HasPhysicalOwnedCatalogMachine(GrownChildProfile? profile, bool smoker)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId) || !Context.IsWorldReady)
            return false;

        ulong now = ModEntry.CurrentTick;
        if (s_catalogMachineScan.TryGetValue(profile.ChildNpcId, out var cached)
            && now >= cached.Tick && now - cached.Tick < CatalogMachineScanIntervalTicks)
        {
            return smoker ? cached.Smoker : cached.WormBin;
        }

        bool worm = false;
        bool smk = false;
        void ScanObjects(GameLocation? l)
        {
            if (l?.objects == null || l.objects.Length == 0)
                return;
            foreach (var kv in l.objects.Pairs)
            {
                var obj = kv.Value;
                if (!GrownChildTerritoryHelper.IsChildOwnedMachine(obj, profile.ChildNpcId))
                    continue;
                string qid = obj.QualifiedItemId ?? string.Empty;
                if (qid.Equals("(BC)154", StringComparison.OrdinalIgnoreCase))
                    worm = true;
                // v9.3.11 (N6): only a real Fish Smoker counts (a Keg is never a smoker)
                else if (qid.Equals("(BC)FishSmoker", StringComparison.OrdinalIgnoreCase))
                    smk = true;
                if (worm && smk)
                    return;
            }
        }

        var locs = Game1.locations;
        if (locs != null)
        {
            // v9.3.11: building interiors too (the estate workshop keeps its smoker indoors); cached ~10 s per child
            for (int i = 0; i < locs.Count && !(worm && smk); i++)
            {
                var loc = locs[i];
                if (loc == null)
                    continue;
                ScanObjects(loc);
                if (loc.buildings == null)
                    continue;
                for (int b = 0; b < loc.buildings.Count && !(worm && smk); b++)
                    ScanObjects(loc.buildings[b]?.GetIndoors());
            }
        }

        s_catalogMachineScan[profile.ChildNpcId] = (now, worm, smk);
        return smoker ? smk : worm;
    }

    public bool HasCompletedWillyVisitToday(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _didWillyVisitToday.Contains(childNpcId);
    }

    public int GetFishCaughtToday(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        return _fishCaughtTodayByChild.TryGetValue(childNpcId, out int count) ? count : 0;
    }

    public bool HasReachedDailyFishCap(GrownChildProfile? profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return true;
        return GetFishCaughtToday(profile.ChildNpcId) >= GetDailyFishCatchCap(profile);
    }

    public void RecordFishCaughtToday(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _fishCaughtTodayByChild[childNpcId] = GetFishCaughtToday(childNpcId) + 1;
    }

    public static bool IsFisherSystemActive()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableIndependentChildMiniFarm != false;
    }

    public static string GetLocalizedRodName(int rodTier)
    {
        int clamped = Math.Clamp(rodTier, 1, 3);
        return I18n.Get($"grown_child.fisher.rod_tier.{clamped}");
    }

    public static bool IsFishingMap(string? mapName)
    {
        return !string.IsNullOrWhiteSpace(mapName)
            && (mapName.Equals("Beach", StringComparison.OrdinalIgnoreCase)
                || mapName.Equals("Mountain", StringComparison.OrdinalIgnoreCase)
                || mapName.Equals("Forest", StringComparison.OrdinalIgnoreCase)
                || mapName.Equals("IslandWest", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// v9.3.11 (D3): the live 11:00-14:30 territory fishing window of an Act 3 Farmer / Rancher (fishing unlocked,
    /// fishable water in their own territory, daily cap and basket not full, no festival / storm). Shared by the
    /// schedule (stay home to fish instead of leaving at 11:30) and the Director (zone clearing yields meanwhile).
    /// </summary>
    public static bool IsSecondaryTerritoryFishingWindowOpen(GrownChildProfile? profile, GameLocation? terrLoc, int timeOfDay)
    {
        if (profile == null || profile.IsFisher || terrLoc == null || !profile.IsIndependent)
            return false;
        if (timeOfDay < 1100 || timeOfDay >= 1430 || Game1.isLightning || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return false;
        if (!IsFisherSystemActive() || !GrownChildTerritoryHelper.CanPerformFishing(profile))
            return false;
        if (Instance.HasReachedDailyFishCap(profile) || (profile.FishBasketIds?.Count ?? 0) >= MaxFishBasket)
            return false;
        return IsFishingMapForProfile(terrLoc, profile) || LocationHasFishableWater(terrLoc);
    }

    public static bool LocationHasFishableWater(GameLocation? loc)
    {
        if (loc == null || !loc.IsOutdoors || string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
            return false;
        if (IsFishingMap(loc.NameOrUniqueName))
            return true;
        // v9.3.11 (Fisher perf): the water scan runs at most once per map per day (cleared on DayStarted / load / title)
        string key = loc.NameOrUniqueName;
        if (s_fishableWaterCache.TryGetValue(key, out bool cached))
            return cached;
        bool has = TryResolveFishingSpotInLocation(loc, 0, null, out _, out _, out _);
        s_fishableWaterCache[key] = has;
        return has;
    }

    private static readonly Dictionary<string, bool> s_fishableWaterCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>v9.1.1 (Q06) Per-map cache of <see cref="IsIsolatedWithoutFishableWater"/> (cleared with the runtime state).</summary>
    private static readonly Dictionary<string, bool> s_isolatedNoWaterCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// v9.1.1 (Q06) True for a territory map with no fishable water that also has no walking route to the valley
    /// (Beach / Mountain / Forest): a Fisher living there could never fish physically.
    /// </summary>
    public static bool IsIsolatedWithoutFishableWater(GameLocation? loc)
    {
        if (loc == null || string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
            return false;
        string key = loc.NameOrUniqueName;
        if (s_isolatedNoWaterCache.TryGetValue(key, out bool cached))
            return cached;
        bool isolated = !LocationHasFishableWater(loc)
            && !GrownChildHouseholdRoutineService.CanReachValleyFromLocation(key);
        s_isolatedNoWaterCache[key] = isolated;
        return isolated;
    }

    /// <summary>
    /// v9.1.1 (Q06) Backup fishing map for an isolated Fisher: the Beach (the child takes the boat / cart there while
    /// nobody watches), so the career never earns 0g. Null when the Beach is not loaded or a player is standing there.
    /// </summary>
    public static GameLocation? ResolveBackupFishingLocation(GrownChildProfile? profile, GameLocation? terrLoc)
    {
        if (profile == null || !profile.IsFisher || !IsIsolatedWithoutFishableWater(terrLoc))
            return null;
        var beach = Game1.getLocationFromName("Beach");
        if (beach == null || beach.farmers.Any())
            return null;
        return beach;
    }

    public static bool IsFishingMapForProfile(GameLocation? loc, GrownChildProfile? profile)
    {
        if (loc == null || string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
            return false;
        if (IsFishingMap(loc.NameOrUniqueName))
            return true;
        if (profile != null
            && !string.Equals(profile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase)
            && string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            return TryResolveFishingSpotInLocation(loc, profile.SlotIndex, null, out _, out _, out _);
        }
        return false;
    }

    /// <summary>
    /// Deterministic daily fishing map and validated stand tile for an independent Fisher child
    /// (supports IslandWest and modded secondary farms with fishable water, plus Beach/Mountain/Forest).
    /// </summary>
    public static (string Map, Point Tile, int Facing) ResolveDailyFishingSpot(GrownChildProfile profile)
    {
        int slot = profile?.SlotIndex ?? 0;

        // If the Fisher child lives on IslandWest or a secondary modded farm that has fishable water, fish directly in their territory!
        if (profile != null && !string.Equals(profile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase))
        {
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc != null
                && !string.Equals(terrLoc.NameOrUniqueName, "Farm", StringComparison.OrdinalIgnoreCase)
                && TryResolveFishingSpotInLocation(terrLoc, slot, null, out Point terrStand, out _, out int terrFacing))
            {
                return (terrLoc.NameOrUniqueName, terrStand, terrFacing);
            }
        }

        int seasonBias = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant() switch
        {
            "summer" => 0, // Beach-forward
            "winter" => 1, // Mountain-forward
            "fall" => 2,   // Forest-forward
            _ => 0
        };
        int pick = Math.Abs(Game1.dayOfMonth + slot + seasonBias) % 3;
        string map = pick switch
        {
            0 => "Beach",
            1 => "Mountain",
            _ => "Forest"
        };

        var loc = Game1.getLocationFromName(map);
        if (loc != null && TryResolveFishingSpotInLocation(loc, slot, null, out Point stand, out _, out int facing))
            return (map, stand, facing);

        var candidates = GetSpotCandidatesForMap(map);
        var fb = candidates[Math.Abs(slot) % candidates.Length];
        return (map, fb.Stand, fb.FacingDir);
    }

    public bool HasActivePhysicalOrder(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _activeOrders.ContainsKey(childNpcId);
    }

    public void ClearActiveOrderForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;

        if (_activeOrders.TryGetValue(childNpcId, out var ord))
        {
            var loc = Game1.getLocationFromName(ord.LocationName);
            ToolAnimationService.BroadcastFishingStop(loc, childNpcId);
            _activeOrders.Remove(childNpcId);
        }
        _pauseUntilTickByChild.Remove(childNpcId);
    }

    private void ClearAllRuntimeState(bool haltNpcs = false, bool keepDailyCounters = false)
    {
        foreach (var kv in _activeOrders)
        {
            var loc = Game1.getLocationFromName(kv.Value.LocationName);
            ToolAnimationService.BroadcastFishingStop(loc, kv.Key);
            if (haltNpcs)
            {
                var npc = Game1.getCharacterFromName(kv.Key, mustBeVillager: false);
                if (npc != null)
                {
                    npc.controller = null;
                    npc.Halt();
                }
            }
        }
        _activeOrders.Clear();
        _pauseUntilTickByChild.Clear();
        s_catalogMachineScan.Clear();
        // v9.3.11 (point 4): a GMCM toggle never resets today's catch cap / Willy visit / gift / bubbles
        if (keepDailyCounters)
            return;
        _catchBubblesByChildMapToday.Clear();
        _fishCaughtTodayByChild.Clear();
        _didWillyVisitToday.Clear();
        _didFishGiftToday.Clear();
        s_isolatedNoWaterCache.Clear();
        s_fishableWaterCache.Clear();
    }

    public static bool CanAffordNextFishingRodUpgrade(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || !profile.IsFisher || !GrownChildEconomyService.IsEconomyEnabled())
            return false;
        int curTier = Math.Clamp(profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3);
        if (curTier == 1)
            return profile.SavingsGold >= FiberglassRodCostGold;
        if (curTier == 2)
            return profile.GrowthStage >= 3 && profile.SavingsGold >= IridiumRodCostGold;
        return false;
    }

    public void OnReturnedToTitle() => ClearAllRuntimeState();
    public void OnSaveLoaded() => ClearAllRuntimeState();

    public void OnDayStarted()
    {
        ClearAllRuntimeState();
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !IsFisherSystemActive())
            return;

        // Mail-order rod upgrade fallback for Fisher children living on disconnected modded territories
        // that have no DynamicWarpGraph path to FishShop.
        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !CanAffordNextFishingRodUpgrade(profile))
                continue;
            if (GrownChildHouseholdRoutineService.CanReachValleyFromLocation(profile.EffectiveTerritoryLocationName))
                continue;

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            if (TryUpgradeFishingRodAtWilly(terrLoc, null, profile, owner, ModEntry.CurrentTick, forceForQa: false, out string rodReport))
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Fisher] Disconnected-territory rod upgrade: {rodReport}", LogLevel.Info);
            }
        }
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableIndependentChildMiniFarm)
        {
            ClearAllRuntimeState(haltNpcs: true, keepDailyCounters: true);
        }
    }

    public void FlushAllPendingBinSalesBeforeSleep()
    {
        ClearAllRuntimeState();
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || profile.FishBasketIds == null || profile.FishBasketIds.Count == 0)
                continue;

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            GrownChildEconomyService.Instance.RecordFishBasketSale(terrLoc, null, profile, owner, ModEntry.CurrentTick, forceBubble: false);
        }
    }

    public void Update(ulong gameTick)
    {
        // v9.0 Phase offset 6: staggered against the other child services' 10-tick loops (no shared spike frame)
        if (!Context.IsWorldReady || !Context.IsMainPlayer || (gameTick + UpdatePhaseOffset) % 10 != 0)
            return;
        if (Game1.eventUp || Game1.paused)
            return;
        if (!IsFisherSystemActive())
            return;

        bool isFestival = Utility.isFestivalDay(Game1.dayOfMonth, Game1.season);

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFishing(profile) || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            bool isSecondaryMultitaskFishing = !profile.IsFisher;

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            {
                ClearActiveOrderForChild(profile.ChildNpcId);
                continue;
            }

            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.FisherWork))
            {
                ClearActiveOrderForChild(profile.ChildNpcId);
                continue;
            }

            var loc = npc.currentLocation;
            string locName = loc.NameOrUniqueName ?? string.Empty;
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;

            // 1. Willy's FishShop visit & autonomous rod upgrades (primary Fisher, 09:00-17:00, open days only)
            if (locName.Equals("FishShop", StringComparison.OrdinalIgnoreCase))
            {
                ClearActiveOrderForChild(profile.ChildNpcId);
                if (!isSecondaryMultitaskFishing && !isFestival && Game1.timeOfDay >= 900 && Game1.timeOfDay < 1700 && (gameTick + UpdatePhaseOffset) % 30 == 0)
                {
                    TickWillyShopVisit(loc, npc, profile, owner, gameTick);
                }
                continue;
            }

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            bool inOwnTerritory = terrLoc != null && loc == terrLoc;

            // 60 FPS Dual-Engine Guard: when NO online player is in this map, skip A* fishing/delivery
            // and let GrownChildOffscreenSimService handle offscreen fishing every 20 minutes!
            // v9.3.11 (point 11): inside the territory, a player in the child's home/owned buildings also counts (the
            // offscreen batch is skipped then, so live fishing must cover that window)
            if (!GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(loc)
                && !(inOwnTerritory && GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(profile, terrLoc)))
            {
                ClearActiveOrderForChild(profile.ChildNpcId);
                continue;
            }

            // Secondary multitask fishing (Act 3 non-Fisher) only operates in own territory and yields to urgent Farm/Ranch/Director work
            if (isSecondaryMultitaskFishing)
            {
                if (!inOwnTerritory
                    || GrownChildMiniFarmService.Instance.HasActivePhysicalOrder(profile.ChildNpcId)
                    || GrownChildRanchService.Instance.HasActivePhysicalOrder(profile.ChildNpcId)
                    || GrownChildTerritoryWorkDirector.Instance.HasActivePhysicalWork(profile.ChildNpcId))
                {
                    ClearActiveOrderForChild(profile.ChildNpcId);
                    continue;
                }
            }

            // 2. Tick an active order (WalkToSpot / FishingWait / BiteReel / DeliverToBin)
            if (_activeOrders.TryGetValue(profile.ChildNpcId, out var activeOrder))
            {
                if (!string.Equals(activeOrder.LocationName, locName, StringComparison.OrdinalIgnoreCase))
                {
                    ClearActiveOrderForChild(profile.ChildNpcId);
                    continue;
                }

                if (activeOrder.Phase == FisherOrderPhase.DeliverToBin)
                {
                    if (inOwnTerritory)
                        TickBinDeliveryOrder(loc, npc, profile, owner, activeOrder, gameTick);
                    else
                        ClearActiveOrderForChild(profile.ChildNpcId);
                }
                else
                {
                    TickFishingOrder(loc, npc, profile, owner, activeOrder, gameTick, isFestival);
                }
                continue;
            }

            if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong pauseUntil) && gameTick < pauseUntil)
                continue;

            int fishingStartTime = isSecondaryMultitaskFishing ? 1100 : 730;
            bool inFishingHours = Game1.timeOfDay >= fishingStartTime && Game1.timeOfDay <= 1430;
            // v9.3.11 (Fisher perf): the map/water check only runs inside fishing hours (cached per map per day)
            bool canFishHere = inFishingHours
                && (isSecondaryMultitaskFishing
                    ? (inOwnTerritory && (IsFishingMapForProfile(loc, profile) || LocationHasFishableWater(loc)))
                    : IsFishingMapForProfile(loc, profile));

            // 3. In territory with caught fish in basket before 21:00 -> walk physically to nearest Shipping Bin!
            //    When fishing directly inside a territory (e.g. IslandWest or Act 3 multitask), deliver when daily cap/basket is reached or after 14:30.
            bool reachedDailyCap = HasReachedDailyFishCap(profile);
            bool inTerritoryFishingShift = inOwnTerritory
                && (isSecondaryMultitaskFishing || !string.Equals(locName, "Farm", StringComparison.OrdinalIgnoreCase))
                && !isFestival && !Game1.isLightning
                && inFishingHours
                && canFishHere
                && !reachedDailyCap;
            bool readyToDeliverBasket = profile.FishBasketIds != null && profile.FishBasketIds.Count > 0 && Game1.timeOfDay < 2100
                && (!inTerritoryFishingShift || reachedDailyCap || profile.FishBasketIds.Count >= MaxFishBasket);

            if (inOwnTerritory && readyToDeliverBasket)
            {
                StartOrExecuteBinDelivery(loc, npc, profile, owner, gameTick);
                continue;
            }

            // 4. On Beach / Mountain / Forest / IslandWest / fishable territory during fishing hours
            if (!isFestival
                && !Game1.isLightning
                && canFishHere
                && inFishingHours)
            {
                profile.FishBasketIds ??= new List<string>();
                if (reachedDailyCap || profile.FishBasketIds.Count >= MaxFishBasket)
                {
                    _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 180UL;
                    continue;
                }

                if (TryStartFishingSession(loc, npc, profile, gameTick))
                    continue;

                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. Live Physical Fishing Engine (Walk -> Cast -> Bobber Wait -> Catch)
    // ─────────────────────────────────────────────────────────────────────────

    private bool TryStartFishingSession(GameLocation loc, NPC npc, GrownChildProfile profile, ulong gameTick)
    {
        if (!TryResolveFishingSpotInLocation(loc, profile.SlotIndex, npc, out Point standTile, out Point waterTile, out int facingDir))
            return false;

        string locName = loc.NameOrUniqueName ?? string.Empty;
        bool alreadyAtSpot = Vector2.Distance(npc.Tile, standTile.ToVector2()) <= 1.25f;

        if (!alreadyAtSpot)
        {
            if (!TryStartStaticAStarWalk(loc, npc, standTile, maxExpansions: 5000))
                return false;
        }

        var order = new ActiveFisherOrder
        {
            Phase = alreadyAtSpot ? FisherOrderPhase.FishingWait : FisherOrderPhase.WalkToSpot,
            LocationName = locName,
            StandTile = standTile,
            WaterTile = waterTile,
            FacingDir = facingDir,
            LastTile = npc.Tile,
            StuckTicks = 0,
            StartedTick = gameTick,
            // v9.3.11 (Fisher perf): walk timeout scales with the route length (~32 ticks per tile at NPC speed, x1.5 margin)
            WalkTimeoutTicks = (ulong)Math.Clamp(
                (Math.Abs(standTile.X - npc.TilePoint.X) + Math.Abs(standTile.Y - npc.TilePoint.Y)) * 48 + 300, 900, 3600)
        };
        _activeOrders[profile.ChildNpcId] = order;

        if (alreadyAtSpot)
        {
            BeginCastAtWater(loc, npc, profile, order, gameTick);
        }

        return true;
    }

    private void BeginCastAtWater(GameLocation loc, NPC npc, GrownChildProfile profile, ActiveFisherOrder order, ulong gameTick)
    {
        npc.controller = null;
        npc.Halt();
        npc.faceDirection(order.FacingDir);

        int rodTier = Math.Clamp(profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3);
        bool isExpert = rodTier >= 2;

        order.Phase = FisherOrderPhase.FishingWait;
        // Relaxed, natural bite cadence (~12-22 seconds per cast) so 3-7 fish spread comfortably across the morning
        ulong baseMin = rodTier >= 3 ? 720UL : (rodTier == 2 ? 840UL : 960UL);
        ulong waitTicks = baseMin + (ulong)Game1.random.Next(0, 360);
        order.PhaseUntilTick = gameTick + waitTicks;
        order.NextRippleTick = gameTick + 140UL;
        order.PlayedMidSlosh = false;

        bool anyPlayerInLoc = HasAnyOnlineFarmerInLocation(loc);
        ToolAnimationService.SyncRemoteFishingState(npc.Name, true, order.LocationName, order.WaterTile, isExpert);
        if (anyPlayerInLoc)
        {
            ToolAnimationService.PlayFishingCastAndBobber(loc, npc, order.WaterTile, isExpert, broadcast: true);
            BroadcastWaterSplashSprite(loc, order.WaterTile, isBigSplash: false);
        }
    }

    private void TickFishingOrder(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ActiveFisherOrder order,
        ulong gameTick,
        bool isFestival)
    {
        if (isFestival || Game1.isLightning || Game1.timeOfDay > 1440 || HasReachedDailyFishCap(profile))
        {
            ClearActiveOrderForChild(profile.ChildNpcId);
            return;
        }

        if (order.Phase == FisherOrderPhase.WalkToSpot)
        {
            if (Vector2.Distance(npc.Tile, order.StandTile.ToVector2()) <= 1.25f)
            {
                BeginCastAtWater(loc, npc, profile, order, gameTick);
                return;
            }

            if (Vector2.Distance(npc.Tile, order.LastTile) < 0.12f)
                order.StuckTicks += 10;
            else
            {
                order.StuckTicks = 0;
                order.LastTile = npc.Tile;
            }

            // Always evaluate watchdog while walking to fishing spot (even if controller dropped to null)
            GrownChildNavigationService.Instance.TickNavigationWatchdog(
                npc,
                loc,
                order.StandTile,
                gameTick,
                isIntermediateLeg: false,
                profile: profile,
                maxExpansions: 5000);

            if (npc.controller == null)
            {
                if (!TryStartStaticAStarWalk(loc, npc, order.StandTile, maxExpansions: 5000))
                {
                    GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                    ClearActiveOrderForChild(profile.ChildNpcId);
                    _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 150UL;
                }
            }
            else if (order.StuckTicks >= 240 || gameTick >= order.StartedTick + order.WalkTimeoutTicks)
            {
                npc.controller = null;
                npc.Halt();
                GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
                ClearActiveOrderForChild(profile.ChildNpcId);
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 150UL;
            }
            return;
        }

        if (order.Phase == FisherOrderPhase.FishingWait)
        {
            npc.controller = null;
            npc.Halt();
            npc.faceDirection(order.FacingDir);

            bool anyPlayerInLoc = HasAnyOnlineFarmerInLocation(loc);
            if (anyPlayerInLoc && gameTick >= order.NextRippleTick)
            {
                order.NextRippleTick = gameTick + 120UL;
                BroadcastWaterSplashSprite(loc, order.WaterTile, isBigSplash: false);
                if (!order.PlayedMidSlosh && gameTick >= order.StartedTick + 180UL)
                {
                    order.PlayedMidSlosh = true;
                    PlayLocalWhitelistedSound(loc, "waterSlosh");
                }
            }

            if (gameTick >= order.PhaseUntilTick)
            {
                // Bite!
                order.Phase = FisherOrderPhase.BiteReel;
                order.PhaseUntilTick = gameTick + 40UL;
                npc.doEmote(16); // '!'
                if (anyPlayerInLoc)
                {
                    PlayLocalWhitelistedSound(loc, "waterSlosh");
                    BroadcastWaterSplashSprite(loc, order.WaterTile, isBigSplash: true);
                }
            }
            return;
        }

        if (order.Phase == FisherOrderPhase.BiteReel)
        {
            npc.controller = null;
            npc.Halt();
            npc.faceDirection(order.FacingDir);

            if (gameTick < order.PhaseUntilTick)
                return;

            CompleteFishCatch(loc, npc, profile, owner, order, gameTick, forceBubble: false);
        }
    }

    private string CompleteFishCatch(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        ActiveFisherOrder? order,
        ulong gameTick,
        bool forceBubble)
    {
        string locName = loc.NameOrUniqueName ?? "Beach";
        ToolAnimationService.BroadcastFishingStop(loc, profile.ChildNpcId);
        _activeOrders.Remove(profile.ChildNpcId);
        _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + (ulong)Game1.random.Next(420, 660);

        bool isRaining = Game1.IsRainingHere(loc) || Game1.isRaining;
        int rodTier = Math.Clamp(profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3);
        var (qid, quality, fishName) = ResolveRealisticCaughtFish(loc, isRaining, rodTier, profile.GrowthStage);

        bool anyPlayerInLoc = HasAnyOnlineFarmerInLocation(loc);
        if (anyPlayerInLoc)
        {
            PlayLocalWhitelistedSound(loc, Game1.random.Next(2) == 0 ? "pullItemFromWater" : "fishSlap");
            if (order != null)
                BroadcastWaterSplashSprite(loc, order.WaterTile, isBigSplash: true);
        }
        npc.doEmote(Game1.random.Next(2) == 0 ? 20 : 32);

        profile.TotalFishCaught++;
        RecordFishCaughtToday(profile.ChildNpcId);
        profile.FishBasketIds ??= new List<string>();

        // Fresh Fish Gift for Mom/Dad every 3 days (reusing LastHarvestGiftTotalDay)
        bool giftedToParent = TryDeliverFreshFishGiftToParent(loc, npc, profile, owner, qid, quality, fishName, gameTick);
        if (!giftedToParent && profile.FishBasketIds.Count < MaxFishBasket)
        {
            profile.FishBasketIds.Add($"{qid}|{quality}");
        }

        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        // Once daily catch cap (3/5/7) is reached, promptly re-evaluate schedule so child heads home to sell at the Shipping Bin!
        if (HasReachedDailyFishCap(profile))
        {
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        }

        if (!giftedToParent)
        {
            string bubbleKey = $"{profile.ChildNpcId}|{locName}";
            int shownCount = _catchBubblesByChildMapToday.TryGetValue(bubbleKey, out int prev) ? prev : 0;
            bool playerNear = forceBubble || Game1.getOnlineFarmers().Any(f =>
                f?.currentLocation != null
                && ReferenceEquals(f.currentLocation, loc)
                && Vector2.Distance(f.Tile, npc.Tile) <= 14f);

            if (playerNear && (forceBubble || shownCount < 2)
                && (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick)))
            {
                _catchBubblesByChildMapToday[bubbleKey] = shownCount + 1;
                string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get($"grown_child.fisher.caught_fish.{g}", new
                {
                    fishName,
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000, isPrioritySpeech: forceBubble);
            }
        }

        return $"{fishName} ({qid}, q={quality})";
    }

    private bool TryDeliverFreshFishGiftToParent(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer? owner,
        string qid,
        int quality,
        string fishName,
        ulong gameTick)
    {
        if (owner == null || _didFishGiftToday.Contains(profile.ChildNpcId))
            return false;
        if ((Game1.Date.TotalDays - profile.LastHarvestGiftTotalDay) < 3)
            return false;

        _didFishGiftToday.Add(profile.ChildNpcId);
        profile.LastHarvestGiftTotalDay = Game1.Date.TotalDays;

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new
        {
            fishName,
            parentTitle,
            childName = profile.DisplayName
        };

        // Hand directly to local Host parent if right nearby with free inventory slot
        bool ownerIsLocalHost = Game1.player != null && owner.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID;
        if (ownerIsLocalHost
            && ReferenceEquals(owner.currentLocation, loc)
            && Vector2.Distance(owner.Tile, npc.Tile) <= 10f
            && !Game1.eventUp && !Game1.dialogueUp
            && owner.freeSpotsInInventory() > 0)
        {
            Item? giftItem = ItemRegistry.Create(qid, 1, quality, allowNull: true);
            if (giftItem != null && owner.addItemToInventoryBool(giftItem))
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                PlayLocalWhitelistedSound(loc, "dwop");
                string line = I18n.Get($"grown_child.fisher.gift_hand.{g}", tokens);
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4600);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4600, isPrioritySpeech: true);
                return true;
            }
        }

        // Otherwise send warm fresh-catch mailbox letter with the real fish attached
        if (DynamicMailService.Instance != null)
        {
            string title = I18n.Get("grown_child.fisher.gift_letter.title", tokens);
            string body = I18n.Get($"grown_child.fisher.gift_letter.{g}", tokens);
            DynamicMailService.Instance.QueueLetter(
                profile.ChildNpcId,
                title,
                body,
                itemQualifiedId: qid,
                targetPlayerId: owner.UniqueMultiplayerID,
                syncService: ModEntry.MultiplayerSync,
                itemQuality: quality);
            return true;
        }

        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. Authentic Seasonal / Map / Weather / Rod-Tier Fish Table (SDV 1.6)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// v9.3.11 (D7/N7): real fish of the map from <c>Data/Locations</c> (season, GSQ condition, chance, min level) filtered by
    /// <c>Data/Fish</c> (time window, weather, season, difficulty vs. the child's rod). Maps without a fish table use the
    /// freshwater lake table (Mountain) - never ocean fish on a farm/custom map. Falls back to the curated tables only if
    /// the game data yields nothing.
    /// </summary>
    public static (string QualifiedId, int Quality, string DisplayName) ResolveRealisticCaughtFish(
        GameLocation? loc,
        bool isRaining,
        int rodTier,
        int growthStage)
    {
        int tier = Math.Clamp(rodTier <= 0 ? 1 : rodTier, 1, 3);
        string? picked = null;
        try
        {
            var ownData = loc?.GetData();
            bool hasOwnTable = ownData?.Fish != null && ownData.Fish.Any(f => f != null && !string.IsNullOrWhiteSpace(f.ItemId));
            if (hasOwnTable)
                picked = PickRealFishFromLocationData(ownData!, loc, isRaining, tier, growthStage);
            if (picked == null)
            {
                var all = DataLoader.Locations(Game1.content);
                if (all != null && all.TryGetValue("Mountain", out var lake) && lake != null)
                    picked = PickRealFishFromLocationData(lake, loc, isRaining, tier, growthStage);
            }
        }
        catch (Exception vbEx)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Fisher] Data/Locations fish lookup failed for '{loc?.NameOrUniqueName}': {vbEx.Message}", LogLevel.Trace);
            picked = null;
        }

        if (picked == null)
        {
            string? name = loc?.NameOrUniqueName;
            string legacyMap = IsFishingMap(name) ? name! : "Mountain";
            return ResolveRealisticCaughtFish(legacyMap, Game1.currentSeason, isRaining, tier, growthStage);
        }

        int quality = RollChildFishQuality(tier, growthStage);
        Item? verified = ItemRegistry.Create(picked, 1, quality, allowNull: true);
        if (verified == null)
            return ResolveRealisticCaughtFish("Mountain", Game1.currentSeason, isRaining, tier, growthStage);
        return (verified.QualifiedItemId, quality, string.IsNullOrWhiteSpace(verified.DisplayName) ? picked : verified.DisplayName);
    }

    private static string? PickRealFishFromLocationData(
        StardewValley.GameData.Locations.LocationData data,
        GameLocation? loc,
        bool isRaining,
        int tier,
        int growthStage)
    {
        if (data.Fish == null || data.Fish.Count == 0)
            return null;

        var fishData = DataLoader.Fish(Game1.content);
        int childLevel = tier >= 3 ? (growthStage >= 4 ? 10 : 8) : (tier == 2 ? 6 : 3);
        int maxDifficulty = tier >= 3 ? (growthStage >= 3 ? 110 : 85) : (tier == 2 ? 75 : 50);
        int time = Game1.timeOfDay;
        Season season = Game1.season;
        string seasonKey = Game1.currentSeason ?? "spring";

        var candidates = new List<(string Qid, float Weight)>(8);
        foreach (var f in data.Fish)
        {
            if (f == null || string.IsNullOrWhiteSpace(f.ItemId) || f.IsBossFish || f.RequireMagicBait || f.CatchLimit >= 0)
                continue;
            if (f.PlayerPosition.HasValue || f.BobberPosition.HasValue)
                continue;
            if (f.Season.HasValue && f.Season.Value != season)
                continue;
            if (f.MinFishingLevel > childLevel || f.Chance <= 0f)
                continue;

            string qid = f.ItemId.Trim();
            if (!qid.StartsWith("(O)", StringComparison.OrdinalIgnoreCase))
            {
                if (qid.Contains(' ') || qid.Contains('_'))
                    continue; // item queries / random entries are skipped
                qid = "(O)" + qid;
            }
            string bareId = qid.Substring(3);

            if (fishData == null || !fishData.TryGetValue(bareId, out string? raw) || string.IsNullOrWhiteSpace(raw))
                continue; // not a real fish (trash, algae, items)
            string[] p = raw.Split('/');
            if (p.Length < 8 || p[1] == "trap")
                continue;
            if (int.TryParse(p[1], out int difficulty) && difficulty > maxDifficulty)
                continue;
            if (!FishTimeMatches(p[5], time))
                continue;
            if (!p[6].Contains(seasonKey, StringComparison.OrdinalIgnoreCase))
                continue;
            string weather = p[7];
            if ((weather == "rainy" && !isRaining) || (weather == "sunny" && isRaining))
                continue;
            if (p.Length > 12 && int.TryParse(p[12], out int minLevel) && minLevel > childLevel)
                continue;
            if (!string.IsNullOrWhiteSpace(f.Condition) && !GameStateQuery.CheckConditions(f.Condition, loc))
                continue;

            candidates.Add((qid, Math.Clamp(f.Chance, 0.01f, 1f)));
        }

        if (candidates.Count == 0)
            return null;
        float total = 0f;
        foreach (var c in candidates)
            total += c.Weight;
        double roll = Game1.random.NextDouble() * total;
        foreach (var c in candidates)
        {
            roll -= c.Weight;
            if (roll <= 0)
                return c.Qid;
        }
        return candidates[candidates.Count - 1].Qid;
    }

    private static bool FishTimeMatches(string? spans, int time)
    {
        if (string.IsNullOrWhiteSpace(spans))
            return true;
        string[] t = spans.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < t.Length; i += 2)
        {
            if (int.TryParse(t[i], out int from) && int.TryParse(t[i + 1], out int to) && time >= from && time < to)
                return true;
        }
        return false;
    }

    private static int RollChildFishQuality(int tier, int growthStage)
    {
        double roll = Game1.random.NextDouble();
        if (tier >= 3 && growthStage >= 4)
            return roll < 0.14 ? 4 : (roll < 0.54 ? 2 : (roll < 0.88 ? 1 : 0));
        if (tier >= 3)
            return roll < 0.36 ? 2 : (roll < 0.78 ? 1 : 0);
        if (tier == 2)
            return roll < 0.20 ? 2 : (roll < 0.62 ? 1 : 0);
        return roll < 0.20 ? 1 : 0;
    }

    public static (string QualifiedId, int Quality, string DisplayName) ResolveRealisticCaughtFish(
        string? mapName,
        string? season,
        bool isRaining,
        int rodTier,
        int growthStage)
    {
        // v9.3.11 (N7): unknown maps use the freshwater (Mountain lake) table, never the ocean
        string map = (mapName ?? "Mountain").Trim().ToLowerInvariant();
        string s = (season ?? Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        int tier = Math.Clamp(rodTier <= 0 ? 1 : rodTier, 1, 3);

        var pool = new List<string>(8);

        if (map == "islandwest")
        {
            // Authentic Ginger Island West tropical fish catalog tiered by FishingRodTier
            pool.AddRange(new[] { "(O)131", "(O)150", "(O)701" }); // Sardine, Red Snapper, Tilapia (Tier 1+)
            if (tier >= 2) pool.AddRange(new[] { "(O)130", "(O)836", "(O)837" }); // Tuna, Blue Discus, Lionfish
            if (tier >= 3 && growthStage >= 3) pool.Add("(O)838"); // Stingray (Iridium Tier 3+)
        }
        else if (map != "forest" && map != "beach")
        {
            // Mountain lake + every map without its own curated table (freshwater only)
            switch (s)
            {
                case "summer":
                    pool.AddRange(new[] { "(O)142", "(O)138" }); // Carp, Rainbow Trout (Tier 1)
                    if (tier >= 2) pool.Add("(O)136"); // Largemouth Bass (Tier 2+)
                    if (tier >= 3 && growthStage >= 3) pool.Add("(O)698"); // Sturgeon (Tier 3+)
                    break;
                case "fall":
                    pool.AddRange(new[] { "(O)142", "(O)700" }); // Carp, Bullhead (Tier 1)
                    if (tier >= 2) pool.Add("(O)136"); // Largemouth Bass
                    if (tier >= 2 && isRaining) pool.Add("(O)140"); // Walleye
                    if (tier >= 3 && growthStage >= 3) pool.Add("(O)269"); // Midnight Carp
                    break;
                case "winter":
                    pool.AddRange(new[] { "(O)141", "(O)142" }); // Perch, Carp (Tier 1)
                    if (tier >= 2) pool.Add("(O)144"); // Pike
                    if (tier >= 3 && growthStage >= 3) { pool.Add("(O)698"); pool.Add("(O)707"); } // Sturgeon, Lingcod
                    break;
                default: // spring
                    pool.AddRange(new[] { "(O)142", "(O)700" }); // Carp, Bullhead (Tier 1)
                    if (tier >= 2) pool.Add("(O)136"); // Largemouth Bass
                    break;
            }
        }
        else if (map == "forest")
        {
            switch (s)
            {
                case "summer":
                    pool.AddRange(new[] { "(O)145", "(O)138" }); // Sunfish, Rainbow Trout (Tier 1)
                    if (tier >= 2) pool.Add("(O)144"); // Pike
                    if (tier >= 3 && growthStage >= 3) pool.Add("(O)704"); // Dorado
                    break;
                case "fall":
                    pool.AddRange(new[] { "(O)137", "(O)139" }); // Smallmouth Bass, Salmon (Tier 1)
                    if (tier >= 2) pool.Add("(O)699"); // Tiger Trout
                    if (tier >= 2 && isRaining) pool.Add("(O)706"); // Shad
                    if (tier >= 3 && growthStage >= 3 && isRaining) pool.Add("(O)143"); // Catfish
                    break;
                case "winter":
                    pool.AddRange(new[] { "(O)141", "(O)144" }); // Perch, Pike (Tier 1)
                    if (tier >= 2) pool.Add("(O)699"); // Tiger Trout
                    if (tier >= 3 && growthStage >= 3) pool.Add("(O)707"); // Lingcod
                    break;
                default: // spring
                    pool.AddRange(new[] { "(O)145", "(O)137" }); // Sunfish, Smallmouth Bass (Tier 1)
                    if (tier >= 2 && isRaining) pool.Add("(O)706"); // Shad
                    if (tier >= 3 && growthStage >= 3 && isRaining) pool.Add("(O)143"); // Catfish
                    break;
            }
        }
        else // Beach (ocean)
        {
            switch (s)
            {
                case "summer":
                    pool.AddRange(new[] { "(O)131", "(O)150", "(O)701" }); // Sardine, Red Snapper, Tilapia (Tier 1)
                    if (tier >= 2) pool.Add("(O)130"); // Tuna (Tier 2+)
                    if (tier >= 3 && growthStage >= 3) { pool.Add("(O)128"); pool.Add("(O)155"); } // Pufferfish, Super Cucumber
                    break;
                case "fall":
                    pool.AddRange(new[] { "(O)131", "(O)147", "(O)150" }); // Sardine, Herring, Red Snapper (Tier 1)
                    if (tier >= 2) pool.Add("(O)705"); // Albacore (Tier 2+)
                    if (tier >= 2 && isRaining) pool.Add("(O)148"); // Eel
                    break;
                case "winter":
                    pool.AddRange(new[] { "(O)147", "(O)131", "(O)151" }); // Herring, Sardine, Squid (Tier 1)
                    if (tier >= 2) { pool.Add("(O)708"); pool.Add("(O)705"); } // Halibut, Albacore
                    break;
                default: // spring
                    pool.AddRange(new[] { "(O)131", "(O)129", "(O)147" }); // Sardine, Anchovy, Herring (Tier 1)
                    if (tier >= 2) pool.Add("(O)708"); // Halibut
                    if (tier >= 2 && isRaining) pool.Add("(O)148"); // Eel
                    break;
            }
        }

        if (pool.Count == 0)
            pool.Add("(O)131");

        // Realistic quality scaling with FishingRodTier and GrowthStage
        double roll = Game1.random.NextDouble();
        int quality;
        if (tier >= 3 && growthStage >= 4)
            quality = roll < 0.14 ? 4 : (roll < 0.54 ? 2 : (roll < 0.88 ? 1 : 0));
        else if (tier >= 3)
            quality = roll < 0.36 ? 2 : (roll < 0.78 ? 1 : 0);
        else if (tier == 2)
            quality = roll < 0.20 ? 2 : (roll < 0.62 ? 1 : 0);
        else
            quality = roll < 0.20 ? 1 : 0;

        string chosenQid = pool[Game1.random.Next(pool.Count)];
        Item? verified = null;
        try { verified = ItemRegistry.Create(chosenQid, 1, quality, allowNull: true); }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Fisher] Catch item '{chosenQid}' could not be created: {vbEx.Message}", LogLevel.Warn); }
        if (verified == null)
        {
            chosenQid = "(O)131";
            try { verified = ItemRegistry.Create(chosenQid, 1, quality, allowNull: true); }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Fisher] Fallback catch item '{chosenQid}' could not be created: {vbEx.Message}", LogLevel.Warn); }
        }

        string displayName = !string.IsNullOrWhiteSpace(verified?.DisplayName)
            ? verified!.DisplayName
            : chosenQid;
        return (chosenQid, quality, displayName);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Willy's FishShop Visit & Autonomous Rod Upgrades (1,800g / 7,500g)
    // ─────────────────────────────────────────────────────────────────────────

    private void TickWillyShopVisit(GameLocation fishShop, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        if (Game1.dayOfMonth % 7 == 6 && !Game1.isRaining && !Game1.isLightning)
            return; // Willy closes on sunny Saturdays

        if (TryUpgradeFishingRodAtWilly(fishShop, npc, profile, owner, gameTick, forceForQa: false, out _))
        {
            _didWillyVisitToday.Add(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            return;
        }

        if (_didWillyVisitToday.Contains(profile.ChildNpcId))
            return;

        bool playerInShop = HasAnyOnlineFarmerInLocation(fishShop);
        if (!playerInShop)
        {
            _didWillyVisitToday.Add(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            return;
        }
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(fishShop, npc, gameTick))
            return;

        _didWillyVisitToday.Add(profile.ChildNpcId);
        npc.faceDirection(0);
        npc.doEmote(32);

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string line = I18n.Get($"grown_child.fisher.willy_shop.{g}", new
        {
            parentTitle,
            childName = profile.DisplayName
        });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
        BubbleBreathingDirector.Instance.RecordSpeech(fishShop, npc, gameTick, 4400, isPrioritySpeech: false);
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
    }

    public bool TryUpgradeFishingRodAtWilly(
        GameLocation? loc,
        NPC? npc,
        GrownChildProfile profile,
        Farmer? owner,
        ulong gameTick,
        bool forceForQa,
        out string report)
    {
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null || !GrownChildEconomyService.IsEconomyEnabled())
        {
            report = "Host-only or economy disabled.";
            return false;
        }

        int curTier = Math.Clamp(profile.FishingRodTier <= 0 ? 1 : profile.FishingRodTier, 1, 3);
        int nextTier;
        int cost;
        if (curTier == 1)
        {
            if (!forceForQa && profile.SavingsGold < FiberglassRodCostGold)
            {
                report = $"Needs {FiberglassRodCostGold}g for Fiberglass Rod (has {profile.SavingsGold}g).";
                return false;
            }
            nextTier = 2;
            cost = FiberglassRodCostGold;
        }
        else if (curTier == 2)
        {
            if (!forceForQa && (profile.GrowthStage < 3 || profile.SavingsGold < IridiumRodCostGold))
            {
                report = $"Needs GrowthStage >= 3 and {IridiumRodCostGold}g for Iridium Rod (Stage={profile.GrowthStage}, Savings={profile.SavingsGold}g).";
                return false;
            }
            nextTier = 3;
            cost = IridiumRodCostGold;
        }
        else
        {
            report = $"'{profile.DisplayName}' already owns the Iridium Rod (Tier 3/3).";
            return false;
        }

        int actualDeduct = Math.Min(profile.SavingsGold, cost);
        if (!forceForQa && actualDeduct < cost)
            return false;

        profile.SavingsGold = Math.Max(0, profile.SavingsGold - actualDeduct);
        profile.FishingRodTier = nextTier;
        string rodName = GetLocalizedRodName(nextTier);

        if (actualDeduct > 0)
        {
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                -actualDeduct,
                "buy_gear",
                LedgerWords.Of($"grown_child.fisher.rod_tier.{nextTier}"),
                notifyParentIfSale: false);
        }
        else
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        if (loc != null && HasAnyOnlineFarmerInLocation(loc))
        {
            PlayLocalWhitelistedSound(loc, "coin");
            if (nextTier >= 3)
                PlayLocalWhitelistedSound(loc, "reward");
        }

        if (npc != null)
        {
            npc.doEmote(20);
            if (loc != null && (forceForQa || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick)))
            {
                string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get($"grown_child.fisher.upgraded_rod.{g}", new
                {
                    rodName,
                    cost = cost.ToString("N0"),
                    savings = profile.SavingsGold.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4800);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4800, isPrioritySpeech: true);
            }
        }

        GrownChildEconomyService.Instance.QueueChildNewsToShare(profile, rodName);
        report = $"'{profile.DisplayName}' upgraded to {rodName} (Tier {nextTier}/3, -{actualDeduct}g, Savings={profile.SavingsGold}g).";
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. Physical Farm Shipping Bin Delivery
    // ─────────────────────────────────────────────────────────────────────────

    private void StartOrExecuteBinDelivery(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ulong gameTick)
    {
        Vector2 binTile = GrownChildMiniFarmService.FindNearestShippingBinTile(farm, npc.Tile);
        if (binTile == Vector2.Zero || Vector2.Distance(npc.Tile, binTile) <= 2.4f)
        {
            GrownChildEconomyService.Instance.RecordFishBasketSale(farm, npc, profile, owner, gameTick, forceBubble: false);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 90UL;
            return;
        }

        Point standGoal = ResolveApproachTileForBin(farm, binTile.ToPoint(), npc);
        if (!TryStartStaticAStarWalk(farm, npc, standGoal, maxExpansions: 5500))
        {
            // Fallback clean sale if Shipping Bin is fenced off by player
            GrownChildEconomyService.Instance.RecordFishBasketSale(farm, npc, profile, owner, gameTick, forceBubble: false);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 90UL;
            return;
        }

        _activeOrders[profile.ChildNpcId] = new ActiveFisherOrder
        {
            Phase = FisherOrderPhase.DeliverToBin,
            LocationName = farm.NameOrUniqueName ?? "Farm",
            StandTile = standGoal,
            BinTile = binTile,
            LastTile = npc.Tile,
            StuckTicks = 0,
            StartedTick = gameTick
        };
    }

    private void TickBinDeliveryOrder(GameLocation farm, NPC npc, GrownChildProfile profile, Farmer? owner, ActiveFisherOrder order, ulong gameTick)
    {
        if (profile.FishBasketIds == null || profile.FishBasketIds.Count == 0)
        {
            _activeOrders.Remove(profile.ChildNpcId);
            return;
        }

        float distToBin = Vector2.Distance(npc.Tile, order.BinTile);
        float distToGoal = Vector2.Distance(npc.Tile, order.StandTile.ToVector2());
        if (distToBin <= 2.5f || distToGoal <= 1.4f)
        {
            npc.controller = null;
            npc.Halt();
            npc.faceGeneralDirection(order.BinTile * 64f + new Vector2(32f, 32f));
            _activeOrders.Remove(profile.ChildNpcId);
            GrownChildEconomyService.Instance.RecordFishBasketSale(farm, npc, profile, owner, gameTick, forceBubble: false);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 90UL;
            return;
        }

        if (Vector2.Distance(npc.Tile, order.LastTile) < 0.12f)
            order.StuckTicks += 10;
        else
        {
            order.StuckTicks = 0;
            order.LastTile = npc.Tile;
        }

        // Always evaluate watchdog while walking fish basket to Shipping Bin (even if controller dropped to null)
        GrownChildNavigationService.Instance.TickNavigationWatchdog(
            npc,
            farm,
            order.StandTile,
            gameTick,
            isIntermediateLeg: false,
            profile: profile,
            maxExpansions: 5500);

        if (order.StuckTicks >= 240 || gameTick >= order.StartedTick + 1000UL || npc.controller == null)
        {
            npc.controller = null;
            npc.Halt();
            GrownChildNavigationService.Instance.ClearWatch(profile.ChildNpcId, npc);
            _activeOrders.Remove(profile.ChildNpcId);
            GrownChildEconomyService.Instance.RecordFishBasketSale(farm, npc, profile, owner, gameTick, forceBubble: false);
            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 90UL;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. Static Passability, Spot Resolution & Broadcast Visuals (0 viewport!)
    // ─────────────────────────────────────────────────────────────────────────

    private static FishingSpotCandidate[] GetSpotCandidatesForMap(string mapName)
    {
        if (mapName.Equals("IslandWest", StringComparison.OrdinalIgnoreCase))
            return IslandWestSpots;
        if (mapName.Equals("Mountain", StringComparison.OrdinalIgnoreCase))
            return MountainSpots;
        if (mapName.Equals("Forest", StringComparison.OrdinalIgnoreCase))
            return ForestSpots;
        if (mapName.Equals("Beach", StringComparison.OrdinalIgnoreCase))
            return BeachSpots;
        return Array.Empty<FishingSpotCandidate>();
    }

    private static bool TryResolveFishingSpotInLocation(
        GameLocation loc,
        int slotIndex,
        NPC? npc,
        out Point standTile,
        out Point waterTile,
        out int facingDir)
    {
        standTile = Point.Zero;
        waterTile = Point.Zero;
        facingDir = 2;

        string mapName = loc.NameOrUniqueName ?? string.Empty;
        bool isBeach = mapName.Equals("Beach", StringComparison.OrdinalIgnoreCase);
        var candidates = GetSpotCandidatesForMap(mapName);
        if (candidates.Length > 0)
        {
            int startIdx = Math.Abs(slotIndex) % candidates.Length;

            for (int i = 0; i < candidates.Length; i++)
            {
                var c = candidates[(startIdx + i) % candidates.Length];
                if (isBeach && c.Stand.X >= 58)
                    continue;

                if (TryValidateStandAndWater(loc, c.Stand, c.FacingDir, c.DefaultWater, npc, out standTile, out waterTile, out facingDir))
                    return true;

                // Search immediate radius-2 passable shoreline tiles around the candidate
                for (int r = 1; r <= 2; r++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                                continue;
                            Point alt = new(c.Stand.X + dx, c.Stand.Y + dy);
                            if (isBeach && alt.X >= 58)
                                continue;
                            if (TryValidateStandAndWater(loc, alt, c.FacingDir, c.DefaultWater, npc, out standTile, out waterTile, out facingDir))
                                return true;
                        }
                    }
                }
            }
        }

        // Dynamic shoreline scan for IslandWest or modded secondary farms with water (100% viewport-free)
        if (!mapName.Equals("Beach", StringComparison.OrdinalIgnoreCase)
            && !mapName.Equals("Mountain", StringComparison.OrdinalIgnoreCase)
            && !mapName.Equals("Forest", StringComparison.OrdinalIgnoreCase)
            && TryScanDynamicShorelineSpot(loc, npc, out standTile, out waterTile, out facingDir))
        {
            return true;
        }

        return false;
    }

    private static bool TryScanDynamicShorelineSpot(
        GameLocation loc,
        NPC? npc,
        out Point standTile,
        out Point waterTile,
        out int facingDir)
    {
        standTile = Point.Zero;
        waterTile = Point.Zero;
        facingDir = 2;

        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        int step = Math.Max(1, Math.Min(3, Math.Max(mapW, mapH) / 50));

        for (int y = 4; y < mapH - 4; y += step)
        {
            for (int x = 4; x < mapW - 4; x += step)
            {
                if (!loc.isWaterTile(x, y))
                    continue;

                Point[] adj = { new(x, y - 1), new(x, y + 1), new(x - 1, y), new(x + 1, y) };
                int[] dir = { 2, 0, 1, 3 };
                for (int k = 0; k < 4; k++)
                {
                    Point st = adj[k];
                    if (st.X < 2 || st.Y < 4 || st.X >= mapW - 2 || st.Y >= mapH - 2)
                        continue;
                    if (TryValidateStandAndWater(loc, st, dir[k], new Point(x, y), npc, out standTile, out waterTile, out facingDir))
                        return true;
                }
            }
        }

        return false;
    }

    private static bool TryValidateStandAndWater(
        GameLocation loc,
        Point candidateStand,
        int preferredFacing,
        Point fallbackWater,
        NPC? npc,
        out Point standTile,
        out Point waterTile,
        out int facingDir)
    {
        standTile = Point.Zero;
        waterTile = Point.Zero;
        facingDir = preferredFacing;

        if (!GrownChildMiniFarmService.IsLocationTileStaticPassable(loc, candidateStand.X, candidateStand.Y, npc, allowFarmGrassAndFlatDirt: true))
            return false;

        // Check preferred facing first, then other cardinal directions for real water 1-3 tiles away
        int[] dirs = { preferredFacing, 2, 0, 1, 3 };
        foreach (int dir in dirs)
        {
            Point step = dir switch
            {
                0 => new Point(0, -1),
                1 => new Point(1, 0),
                2 => new Point(0, 1),
                _ => new Point(-1, 0)
            };

            for (int dist = 1; dist <= 3; dist++)
            {
                int wx = candidateStand.X + step.X * dist;
                int wy = candidateStand.Y + step.Y * dist;
                if (loc.isTileOnMap(new Vector2(wx, wy)) && loc.isWaterTile(wx, wy))
                {
                    standTile = candidateStand;
                    waterTile = new Point(wx, wy);
                    facingDir = dir;
                    return true;
                }
            }
        }

        // Accept fallbackWater if it is confirmed water on this map
        if (loc.isTileOnMap(fallbackWater.ToVector2()) && loc.isWaterTile(fallbackWater.X, fallbackWater.Y))
        {
            standTile = candidateStand;
            waterTile = fallbackWater;
            facingDir = preferredFacing;
            return true;
        }

        return false;
    }

    internal static Point ResolveApproachTileForBin(GameLocation farm, Point binPt, NPC npc)
    {
        Point[] offsets =
        {
            new(0, 1), new(1, 1), new(-1, 1), new(0, 2), new(1, 2), new(-1, 0), new(2, 0)
        };
        Point best = new(binPt.X, binPt.Y + 1);
        int bestDistSq = int.MaxValue;
        foreach (var off in offsets)
        {
            int nx = binPt.X + off.X;
            int ny = binPt.Y + off.Y;
            if (!GrownChildMiniFarmService.IsLocationTileStaticPassable(farm, nx, ny, npc, allowFarmGrassAndFlatDirt: true))
                continue;
            int dSq = (nx - npc.TilePoint.X) * (nx - npc.TilePoint.X) + (ny - npc.TilePoint.Y) * (ny - npc.TilePoint.Y);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = new Point(nx, ny);
            }
        }
        return best;
    }

    private static bool TryStartStaticAStarWalk(GameLocation loc, NPC npc, Point destTile, int maxExpansions)
    {
        if (GrownChildNavigationService.Instance.TryAssignPath(npc, loc, destTile, avoidOccupiedTiles: true, maxExpansions: maxExpansions))
            return true;

        return GrownChildNavigationService.Instance.TryAssignPath(npc, loc, destTile, avoidOccupiedTiles: false, maxExpansions: maxExpansions);
    }

    private static bool HasAnyOnlineFarmerInLocation(GameLocation loc)
    {
        foreach (var f in Game1.getOnlineFarmers())
        {
            if (f?.currentLocation != null && ReferenceEquals(f.currentLocation, loc))
                return true;
        }
        return false;
    }

    private static void PlayLocalWhitelistedSound(GameLocation loc, string cue)
    {
        try
        {
            if (Game1.currentLocation != null && ReferenceEquals(Game1.currentLocation, loc))
                loc.playSound(cue);
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Fisher] Cosmetic effect skipped: {vbEx.Message}", LogLevel.Trace); }
    }

    private static void BroadcastWaterSplashSprite(GameLocation loc, Point waterTile, bool isBigSplash)
    {
        try
        {
            Effects.LittleThings.Splash(loc, new Vector2(waterTile.X * 64f + 32f, waterTile.Y * 64f + 40f), isBigSplash ? 4f : 2f);
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Fisher] Cosmetic effect skipped: {vbEx.Message}", LogLevel.Trace); }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 6. QA Command Handler (`vb_gc_fisher`)
    // ─────────────────────────────────────────────────────────────────────────

    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
        string? childId = args.Length > 1 ? args[1] : null;
        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first.";
            return false;
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        switch (sub)
        {
            case "status":
            {
                string rodName = GetLocalizedRodName(profile.FishingRodTier);
                var spot = ResolveDailyFishingSpot(profile);
                bool active = HasActivePhysicalOrder(profile.ChildNpcId);
                string locStr = npc?.currentLocation != null ? $"{npc.currentLocation.NameOrUniqueName}@({npc.TilePoint.X},{npc.TilePoint.Y})" : "NONE";
                report = $"'{profile.DisplayName}' ({profile.ChildNpcId}): Career={profile.CareerPath} | Rod=Tier {profile.FishingRodTier}/3 ({rodName}) | TotalFishCaught={profile.TotalFishCaught} | FishBasket={profile.FishBasketIds?.Count ?? 0}/{MaxFishBasket} | Savings={profile.SavingsGold}g | ActiveOrder={active} | TodaySpot={spot.Map}@({spot.Tile.X},{spot.Tile.Y}) | Live={locStr}";
                return true;
            }

            case "setcareer":
            {
                if (!Context.IsMainPlayer)
                {
                    report = "Host-only command.";
                    return false;
                }
                if (!GrownChildCareerRegistry.Resolve(profile).CanSwitchAwayFromCareer(profile))
                {
                    report = $"Cannot switch '{profile.DisplayName}' away from {profile.CareerPath} while they still own a Coop or Barn.";
                    return false;
                }
                profile.CareerPath = "Fisher";
                if (profile.FishingRodTier <= 0)
                    profile.FishingRodTier = 1;
                GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                report = $"Switched '{profile.DisplayName}' to Fisher (Rod Tier {profile.FishingRodTier}/3).";
                return true;
            }

            case "fish_now":
            {
                if (!Context.IsMainPlayer)
                {
                    report = "Host-only command.";
                    return false;
                }
                if (npc == null)
                {
                    report = $"NPC '{profile.ChildNpcId}' is not currently spawned.";
                    return false;
                }
                profile.CareerPath = "Fisher";
                var spot = ResolveDailyFishingSpot(profile);
                var loc = Game1.getLocationFromName(spot.Map) ?? npc.currentLocation;
                if (loc == null)
                {
                    report = $"Target fishing map '{spot.Map}' not found.";
                    return false;
                }
                if (!ReferenceEquals(npc.currentLocation, loc))
                {
                    npc.controller = null;
                    npc.Halt();
                    Game1.warpCharacter(npc, loc.NameOrUniqueName, spot.Tile.ToVector2());
                }
                string caughtSummary = CompleteFishCatch(loc, npc, profile, owner, null, ModEntry.CurrentTick, forceBubble: true);
                report = $"'{profile.DisplayName}' caught {caughtSummary} at {loc.NameOrUniqueName}! TotalCaught={profile.TotalFishCaught}, Basket={profile.FishBasketIds?.Count ?? 0}/{MaxFishBasket}.";
                return true;
            }

            case "willy":
            {
                if (!Context.IsMainPlayer)
                {
                    report = "Host-only command.";
                    return false;
                }
                if (npc == null)
                {
                    report = $"NPC '{profile.ChildNpcId}' is not currently spawned.";
                    return false;
                }
                var fishShop = Game1.getLocationFromName("FishShop");
                if (fishShop == null)
                {
                    report = "FishShop location not found.";
                    return false;
                }
                npc.controller = null;
                npc.Halt();
                Game1.warpCharacter(npc, "FishShop", new Vector2(5, 6));
                npc.faceDirection(0);
                _didWillyVisitToday.Remove(profile.ChildNpcId);
                if (TryUpgradeFishingRodAtWilly(fishShop, npc, profile, owner, ModEntry.CurrentTick, forceForQa: false, out string upgRep))
                {
                    report = $"Warped '{profile.DisplayName}' to Willy's FishShop -> {upgRep}";
                    return true;
                }
                string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get($"grown_child.fisher.willy_shop.{g}", new { parentTitle, childName = profile.DisplayName });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4400);
                report = $"Warped '{profile.DisplayName}' to Willy's FishShop (5,6). {upgRep}";
                return true;
            }

            case "sell":
            {
                if (!Context.IsMainPlayer)
                {
                    report = "Host-only command.";
                    return false;
                }
                var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
                if (profile.FishBasketIds == null || profile.FishBasketIds.Count == 0)
                {
                    report = $"'{profile.DisplayName}' has 0 fish in FishBasketIds. Run 'vb_gc_fisher fish_now' first.";
                    return false;
                }
                int count = profile.FishBasketIds.Count;
                int earned = GrownChildEconomyService.Instance.RecordFishBasketSale(farm, npc, profile, owner, ModEntry.CurrentTick, forceBubble: true);
                report = $"Sold {count} fish from '{profile.DisplayName}'s basket for +{earned}g (Savings={profile.SavingsGold}g).";
                return true;
            }

            case "upgrade_rod":
            {
                if (!Context.IsMainPlayer)
                {
                    report = "Host-only command.";
                    return false;
                }
                var loc = npc?.currentLocation ?? Game1.currentLocation;
                return TryUpgradeFishingRodAtWilly(loc, npc, profile, owner, ModEntry.CurrentTick, forceForQa: true, out report);
            }

            default:
                report = "Usage: vb_gc_fisher <status|setcareer|fish_now|willy|sell|upgrade_rod> [childNpcId]";
                return false;
        }
    }
}
