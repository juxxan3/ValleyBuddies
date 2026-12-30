using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Independent grown child mini-farm, physical step-by-step walking work machine (v8.3.0),
/// safe blocking natural debris clearing, seasonal seed shopping (Pierre's / JojaMart),
/// harvest sharing, and non-destructive weekly parent farm help.
/// Host-authoritative, ModEntry.CurrentTick clock (0 Game1.ticks), 0 changes to Pathfinding.cs,
/// 100% vanilla HoeDirt + Crops tagged only in modData for complete uninstall safety.
/// </summary>
public sealed partial class GrownChildMiniFarmService
{
    public static GrownChildMiniFarmService Instance { get; } = new();

    public const string MiniFarmOwnerModDataKey = "Juxxan.ValleyBuddies/ChildMiniFarmOwner";

    private const ulong UpdatePhaseOffset = 2UL;
    private const ulong PostTillPauseTicks = 35UL;        // ~0.58s crisp pause after hoeing before planting
    private const ulong PostGardenActionPauseTicks = 45UL; // ~0.75s natural human rhythm
    private const ulong PostChopSwingPauseTicks = 30UL;    // ~0.50s rhythmic axe chop on zone trees
    private const ulong PostHelpActionPauseTicks = 40UL;
    private const ulong OrderTimeoutTicks = 600UL;         // ~10s safety cap per step

    // Verified against Stardew Valley 1.6.15+ Data/Crops (Game1.cropData & Crop.TryGetData require UNQUALIFIED seed IDs!)
    private static readonly string[] SpringSeedIds = { "472", "477", "474" }; // Parsnip, Kale, Cauliflower
    private static readonly string[] SummerSeedIds = { "481", "479", "484" }; // Blueberry, Melon, Radish
    private static readonly string[] FallSeedIds   = { "493", "490", "491" }; // Cranberries, Pumpkin, Bok Choy

    // Stage 3+ higher-value seasonal seeds (unlocked automatically as child grows their farm)
    private static readonly string[] Stage3SpringSeedIds = { "745", "474", "478" }; // Strawberry, Cauliflower, Rhubarb
    private static readonly string[] Stage3SummerSeedIds = { "479", "481", "486" }; // Melon, Blueberry, Starfruit
    private static readonly string[] Stage3FallSeedIds   = { "490", "493", "489" }; // Pumpkin, Cranberries, Artichoke

    // Indoor Garden Pot seeds (Winter / non-diggable farms: Strawberry, Parsnip, Melon, Pumpkin)

    /// <summary>
    /// Normalizes a seed item ID to the unqualified local ID required by Crop.ResolveSeedId, Crop.TryGetData,
    /// GameLocation.CanPlantSeedsHere, and new Crop(seedId, x, y, loc) in Stardew Valley 1.6.15+.
    /// </summary>
    public static string UnqualifySeedId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
            return string.Empty;

        string trimmed = rawId.Trim();
        try
        {
            var meta = ItemRegistry.GetMetadata(trimmed);
            if (meta != null && !string.IsNullOrWhiteSpace(meta.LocalItemId))
                return meta.LocalItemId;
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        if (trimmed.StartsWith("(O)", StringComparison.OrdinalIgnoreCase))
            return trimmed.Substring(3);
        return trimmed;
    }

    private enum ChildWorkOrderKind
    {
        Till,
        Plant,
        Water,
        Harvest,
        ClearDeadCrop,
        ClearDebris,
        ChopZoneTree,
        SellAtBin,
        SellForageAtBin,
        ReturnToCottage,
        HelpWater,
        HelpPet,
        Year1HelpWater,
        Year1HelpPet,
        PotPlant,
        PotWater,
        PotHarvest
    }

    private sealed class ChildPhysicalWorkOrder
    {
        public ChildWorkOrderKind Kind { get; set; }
        public string LocationName { get; set; } = "Farm";
        public Vector2 TargetTile { get; set; }
        public long TargetAnimalId { get; set; }
        public int SeedSlotIndex { get; set; }
        /// <summary>v9.3.13 Seed chosen by the picker for this tile (trellis layout aware); empty = best owned seed.</summary>
        public string SeedId { get; set; } = string.Empty;
        public string PendingSellCropId { get; set; } = string.Empty;
        public Queue<Point> Waypoints { get; } = new();
        public Point ActiveWaypoint { get; set; }
        public ulong StartedTick { get; set; }
        public Vector2 LastTile { get; set; }
        public int StuckTicks { get; set; }
        public bool PathRequested { get; set; }
        public bool UseLongWalk { get; set; }
    }

    private readonly Dictionary<string, ChildPhysicalWorkOrder> _activeWorkOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _pauseUntilTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<Point, ulong>> _temporarilySkippedWorkTiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _qaRoutineActiveUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _year1HelpSessionUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _helpWaterCountToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _helpPetCountToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didShopBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didPlantBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didWaterBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didHelpBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didYear1ChoresBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didDebrisBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _shopDoneTickByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _seasonWitherLossByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _pendingSeasonWitherByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seasonWitherShownToday = new(StringComparer.OrdinalIgnoreCase);
    private ulong _seasonWitherEarliestTick;

    private GrownChildMiniFarmService() { }

    // v9.3.13 Garden session: keeps the child on the garden between consecutive till / plant / water / harvest steps
    // (the 35-45 tick pause between seeds used to leave HasActivePhysicalOrder false, so the TerritoryWorkDirector's
    // artisan / pond / clearing work grabbed the child mid-row). Runtime-only, never saved.
    private const ulong GardenSessionKeepAliveTicks = 150UL; // covers the post-step pause + one 10-tick picker pass
    private const int GardenSessionMaxFailStreak = 6;        // consecutive failed steps -> session closes
    private const ulong GardenSessionCooldownTicks = 600UL;  // ~10 in-game minutes before a no-progress session reopens
    private readonly Dictionary<string, ulong> _gardenSessionUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _gardenSessionFailStreak = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _gardenSessionBlockedUntilTick = new(StringComparer.OrdinalIgnoreCase);

    public bool HasActivePhysicalOrder(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId)
            && (_activeWorkOrders.ContainsKey(childNpcId) || IsGardenSessionOpen(childNpcId, ModEntry.CurrentTick));
    }

    private bool IsGardenSessionOpen(string childNpcId, ulong gameTick)
    {
        return _gardenSessionUntilTick.TryGetValue(childNpcId, out ulong until) && gameTick < until;
    }

    private static bool IsGardenSessionKind(ChildWorkOrderKind kind)
    {
        return kind is ChildWorkOrderKind.Till or ChildWorkOrderKind.Plant or ChildWorkOrderKind.Water
            or ChildWorkOrderKind.Harvest or ChildWorkOrderKind.ClearDeadCrop or ChildWorkOrderKind.SellAtBin;
    }

    /// <summary>v9.3.13 Opens / extends the garden session after a garden step; repeated failures close it for a while.</summary>
    private void NoteGardenSessionStep(string childNpcId, bool succeeded, ulong gameTick)
    {
        if (_gardenSessionBlockedUntilTick.TryGetValue(childNpcId, out ulong blockedUntil) && gameTick < blockedUntil)
            return;

        int streak = succeeded ? 0 : (_gardenSessionFailStreak.TryGetValue(childNpcId, out int s) ? s : 0) + 1;
        if (streak >= GardenSessionMaxFailStreak)
        {
            EndGardenSession(childNpcId, "no_progress");
            _gardenSessionBlockedUntilTick[childNpcId] = gameTick + GardenSessionCooldownTicks;
            return;
        }
        _gardenSessionFailStreak[childNpcId] = streak;
        _gardenSessionUntilTick[childNpcId] = gameTick + GardenSessionKeepAliveTicks;
    }

    private void EndGardenSession(string childNpcId, string reason)
    {
        _gardenSessionFailStreak.Remove(childNpcId);
        if (_gardenSessionUntilTick.Remove(childNpcId))
            ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] Garden session closed for '{childNpcId}' ({reason}).", LogLevel.Trace);
    }

    private void ClearGardenSessions()
    {
        _gardenSessionUntilTick.Clear();
        _gardenSessionFailStreak.Clear();
        _gardenSessionBlockedUntilTick.Clear();
    }

    public void ArmYear1PostPromotionHelpSession(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _year1HelpSessionUntilTick[childNpcId] = ModEntry.CurrentTick + 3600UL; // 60s real-time Year-1 farm help session
    }

    /// <summary>
    /// Immediately kicks off the Farmer child's live Till -> Plant -> Water mini-farm routine
    /// (called right after the Cottage Thank-You cutscene closes or when starting a fresh cottage day).
    /// </summary>
    public void KickstartImmediateGardenRoutine(GrownChildProfile? profile)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.eventUp || profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
            return;

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (farm == null || npc == null || npc.IsInvisible || npc.isSleeping.Value)
            return;

        if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.MiniFarmOrRanchWork))
            return;

        _activeWorkOrders.Remove(profile.ChildNpcId);
        _pauseUntilTickByChild.Remove(profile.ChildNpcId);

        if (ShouldUseIndoorPots(farm, profile) && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            if (Game1.timeOfDay < 1700)
                _qaRoutineActiveUntilTick[profile.ChildNpcId] = ModEntry.CurrentTick + 3600UL;
            return;
        }

        if (Game1.timeOfDay >= 1700)
            return;

        _qaRoutineActiveUntilTick[profile.ChildNpcId] = ModEntry.CurrentTick + 3600UL;

        Point gardenAnchor = GetMiniFarmWalkAnchorTile(farm, profile);
        if (npc.currentLocation == farm && gardenAnchor != Point.Zero)
        {
            var firstOrder = TryPickNextMiniFarmOrder(farm, npc, profile, ModEntry.CurrentTick);
            if (firstOrder != null)
            {
                firstOrder.LocationName = farm.NameOrUniqueName ?? "Farm";
                _activeWorkOrders[profile.ChildNpcId] = firstOrder;
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                TickPhysicalWorkOrder(farm, npc, profile, owner, firstOrder, ModEntry.CurrentTick);
            }
            else if (Vector2.Distance(npc.Tile, gardenAnchor.ToVector2()) > 1.8f)
            {
                NpcActionExecutor.TryStartPathTo(npc, farm, gardenAnchor, allowWarpExit: false);
            }
        }
    }

    /// <summary>
    /// v9.3.11 Host-only, once per profile: crops already growing in the child's own soil / pots before v9.3.11 were
    /// planted by the child (the old rules never let it harvest anything else), so they receive the child crop marker.
    /// From then on only crops planted by the child carry it; a crop a player plants in that soil never does.
    /// </summary>
    private static bool MigrateLegacyChildCropMarkers(GrownChildProfile profile, GameLocation? childLoc)
    {
        if (profile.CropOwnerMarkersMigrated || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;

        int stamped = 0;
        if (childLoc != null)
        {
            foreach (var (_, hd) in GetOwnedMiniFarmPlots(childLoc, profile.ChildNpcId))
            {
                if (hd.crop != null && !hd.crop.modData.ContainsKey(GrownChildHarvestMath.ChildCropOwnerModDataKey))
                {
                    GrownChildHarvestMath.TagChildCrop(hd.crop, profile.ChildNpcId);
                    stamped++;
                }
            }
        }
        var cottageLoc = string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            ? null
            : Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
        if (cottageLoc != null)
        {
            var pots = GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId);
            for (int i = 0; i < pots.Count; i++)
            {
                var potCrop = pots[i].Pot.hoeDirt.Value?.crop;
                if (potCrop != null && !potCrop.modData.ContainsKey(GrownChildHarvestMath.ChildCropOwnerModDataKey))
                {
                    GrownChildHarvestMath.TagChildCrop(potCrop, profile.ChildNpcId);
                    stamped++;
                }
            }
        }

        profile.CropOwnerMarkersMigrated = true;
        if (stamped > 0)
            ModEntry.ModMonitor?.Log($"[GrownChildren][MiniFarm] v9.3.11 crop marker migration for '{profile.DisplayName}': {stamped} legacy crop(s) stamped.", LogLevel.Trace);
        return true;
    }

    public void OnDayStarted()
    {
        _activeWorkOrders.Clear();
        _pauseUntilTickByChild.Clear();
        ClearGardenSessions();
        _temporarilySkippedWorkTiles.Clear();
        _qaRoutineActiveUntilTick.Clear();
        _year1HelpSessionUntilTick.Clear();
        _helpWaterCountToday.Clear();
        _helpDoneAt.Clear();
        _helpPetCountToday.Clear();
        _didShopBubbleToday.Clear();
        _didPlantBubbleToday.Clear();
        _didWaterBubbleToday.Clear();
        _didHelpBubbleToday.Clear();
        _didYear1ChoresBubbleToday.Clear();
        _didDebrisBubbleToday.Clear();
        _shopDoneTickByChild.Clear();
        _seasonWitherLossByChild.Clear();
        _pendingSeasonWitherByChild.Clear();
        _seasonWitherShownToday.Clear();
        _seasonWitherEarliestTick = 0UL;

        if (!Context.IsWorldReady)
            return;

        string curSeason = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();

        // Co-op Farmhand: detect Day-1 withered crops for THIS farmhand's own Farmer child so they receive the sad scene too!
        if (!Context.IsMainPlayer)
        {
            if (Game1.dayOfMonth == 1 && Game1.player != null)
            {
                foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
                {
                    if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformFarming(profile))
                        continue;
                    if (profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                        continue;

                    var childLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
                    if (childLoc == null || IsAllSeasonTerritory(childLoc))
                        continue;

                    int deadCount = 0;
                    foreach (var (_, hd) in GetOwnedMiniFarmPlots(childLoc, profile.ChildNpcId))
                    {
                        if (hd.crop != null && hd.crop.dead.Value)
                            deadCount++;
                    }
                    if (deadCount > 0)
                    {
                        _seasonWitherLossByChild[profile.ChildNpcId] = deadCount;
                        int cheapSeed = GrownChildEconomyService.GetCheapestSeasonalSeedPrice(curSeason, isJojaMart: false, Game1.player);
                        int restartBudget = Math.Max(500, cheapSeed * Math.Max(4, Math.Min(deadCount, 10)));
                        if (profile.SavingsGold < restartBudget)
                            ArmSeasonWitherSadEvent(profile, deadCount);
                    }
                }
            }
            return;
        }

        var allowedSeeds = GrownChildEconomyService.GetAllowedSeedIdsForSeason(curSeason);
        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent)
                continue;

            var childLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            bool allSeason = IsAllSeasonTerritory(childLoc);

            bool mutated = MigrateLegacyChildCropMarkers(profile, childLoc);
            if (profile.HasBoughtSeedsThisSeason && !string.Equals(profile.LastSeedPurchaseSeason, curSeason, StringComparison.OrdinalIgnoreCase))
            {
                profile.HasBoughtSeedsThisSeason = false;
                mutated = true;
            }

            // v8.9.1 Season-change unlock: liquidate out-of-season seeds that can no longer be planted
            // in the new season (skipped on all-season territories like IslandWest where crops grow year-round!).
            if (GrownChildTerritoryHelper.CanPerformFarming(profile) && !allSeason && profile.SeedInventory != null && profile.SeedInventory.Count > 0)
            {
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                var obsoleteKeys = new List<string>();
                int refundedGold = 0;
                int refundedCount = 0;

                foreach (var kv in profile.SeedInventory)
                {
                    string clean = UnqualifySeedId(kv.Key);
                    if (kv.Value <= 0)
                    {
                        obsoleteKeys.Add(kv.Key);
                        continue;
                    }
                    if (!allowedSeeds.Contains(clean))
                    {
                        int unitPrice = GrownChildEconomyService.GetRealSeedUnitPrice(clean, isJojaMart: false, owner);
                        refundedGold += unitPrice * kv.Value;
                        refundedCount += kv.Value;
                        obsoleteKeys.Add(kv.Key);
                    }
                }

                if (obsoleteKeys.Count > 0)
                {
                    foreach (string k in obsoleteKeys)
                        profile.SeedInventory.Remove(k);
                    mutated = true;

                    if (refundedGold > 0)
                    {
                        profile.SavingsGold += refundedGold;
                        GrownChildEconomyService.Instance.RecordLedgerTransaction(
                            profile,
                            refundedGold,
                            "unused_seeds_refund",
                            I18n.Get("grown_child.ledger.kind.unused_seeds_refund"),
                            notifyParentIfSale: false);
                        ModEntry.ModMonitor?.Log(
                            $"[GrownChildren] Refunded {refundedCount} out-of-season seed(s) for '{profile.DisplayName}' (+{refundedGold}g -> {profile.SavingsGold}g) on {curSeason} Day {Game1.dayOfMonth}.",
                            LogLevel.Info);
                        mutated = false; // RecordLedgerTransaction already saved & synced
                    }
                }
            }

            if (mutated)
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }

            // E-4: In Spring, remove empty child-owned IndoorPots if the territory now has outdoor diggable plots
            if (curSeason == "spring"
                && childLoc != null
                && !ShouldUseIndoorPots(childLoc, profile)
                && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
            {
                var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
                CleanupEmptyIndoorPotsOnSpring(cottageLoc, profile.ChildNpcId);
            }

            // Ensure every owned HoeDirt plot has explicit Location & Tile references so SDV 1.6 overnight crop growth always advances cleanly
            // v8.9.6 Also detect Day-1 season-change withered crops and arm the heartfelt sad scene if savings are low (skipped on IslandWest!).
            if (childLoc != null && GrownChildTerritoryHelper.CanPerformFarming(profile))
            {
                int growingCount = 0;
                int readyCount = 0;
                int deadCount = 0;
                foreach (var (tile, hd) in GetOwnedMiniFarmPlots(childLoc, profile.ChildNpcId))
                {
                    if (hd.Location == null) hd.Location = childLoc;
                    if (hd.Tile != tile) hd.Tile = tile;
                    if (hd.crop != null)
                    {
                        if (hd.crop.dead.Value) deadCount++;
                        else if (hd.readyForHarvest()) readyCount++;
                        else growingCount++;
                    }
                }
                if (!allSeason && Game1.dayOfMonth == 1 && deadCount > 0)
                {
                    _seasonWitherLossByChild[profile.ChildNpcId] = deadCount;
                    var ownerForCheck = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                    int cheapSeed = GrownChildEconomyService.GetCheapestSeasonalSeedPrice(curSeason, isJojaMart: false, ownerForCheck);
                    int restartBudget = Math.Max(500, cheapSeed * Math.Max(4, Math.Min(deadCount, 10)));
                    if (profile.SavingsGold < restartBudget)
                    {
                        ArmSeasonWitherSadEvent(profile, deadCount);
                    }
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren] Day-1 season wither detected for '{profile.DisplayName}': dead={deadCount}, savings={profile.SavingsGold}g, armedSadScene={profile.SavingsGold < restartBudget}.",
                        LogLevel.Info);
                }
                if (growingCount > 0 || readyCount > 0)
                {
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren] Mini-farm day start for '{profile.DisplayName}': growing={growingCount}, ready={readyCount}.",
                        LogLevel.Trace);
                }
            }

            // v9.2.2 Clean zone migration (host, every career incl. a liquidated Rancher / Act 3): restore the child's
            // empty plots left on retired tiles, then move the idle Sprinkler / Scarecrow into the green crops zones.
            // On Day 1 withered plots stay until the child clears them live, so the season-wither scene (also counted
            // by Co-op farmhands at their own day start) always sees the real loss.
            if (childLoc != null)
            {
                bool includeWithered = allSeason || Game1.dayOfMonth != 1;
                int restoredPlots = RestoreRetiredMiniFarmTiles(childLoc, profile, int.MaxValue, includeWithered);
                int movedEquipment = GrownChildEconomyService.MigrateRetiredGardenEquipment(profile, childLoc);
                if (restoredPlots > 0 || movedEquipment > 0)
                {
                    ModEntry.ModMonitor?.Log(
                        $"[GrownChildren][ZoneMigration] Day start for '{profile.DisplayName}' on '{childLoc.NameOrUniqueName}': restoredRetiredPlots={restoredPlots}, movedGardenEquipment={movedEquipment}.",
                        LogLevel.Info);
                }
            }
        }
    }

    public void OnReturnedToTitle()
    {
        _activeWorkOrders.Clear();
        _pauseUntilTickByChild.Clear();
        ClearGardenSessions();
        _temporarilySkippedWorkTiles.Clear();
        _qaRoutineActiveUntilTick.Clear();
        _year1HelpSessionUntilTick.Clear();
        _helpWaterCountToday.Clear();
        _helpDoneAt.Clear();
        _helpPetCountToday.Clear();
        _didShopBubbleToday.Clear();
        _didPlantBubbleToday.Clear();
        _didWaterBubbleToday.Clear();
        _didHelpBubbleToday.Clear();
        _didYear1ChoresBubbleToday.Clear();
        _didDebrisBubbleToday.Clear();
        _shopDoneTickByChild.Clear();
        _seasonWitherLossByChild.Clear();
        _pendingSeasonWitherByChild.Clear();
        _seasonWitherShownToday.Clear();
        _seasonWitherEarliestTick = 0UL;
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        // v9.3.11 (point 4): toggles drop live orders only (pending bin crops go back to the basket); today's help
        // counters, bubbles and wither summaries are kept until DayStarted / load / title.
        if (Context.IsWorldReady && Context.IsMainPlayer
            && (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableIndependentChildMiniFarm))
        {
            ReturnPendingSellCropsToBaskets();
        }
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableIndependentChildMiniFarm)
            ClearGardenSessions();
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            _activeWorkOrders.Clear();
            _pauseUntilTickByChild.Clear();
            _temporarilySkippedWorkTiles.Clear();
            _qaRoutineActiveUntilTick.Clear();
            _year1HelpSessionUntilTick.Clear();
            return;
        }
        if (!cfg.EnableIndependentChildMiniFarm && !cfg.EnableIndependentChildFarmHelp)
        {
            _activeWorkOrders.Clear();
            _pauseUntilTickByChild.Clear();
            _qaRoutineActiveUntilTick.Clear();
            _temporarilySkippedWorkTiles.Clear();
            return;
        }
        if (!cfg.EnableIndependentChildMiniFarm)
        {
            _qaRoutineActiveUntilTick.Clear();
            _temporarilySkippedWorkTiles.Clear();
            foreach (var key in _activeWorkOrders.Keys.ToList())
            {
                var k = _activeWorkOrders[key].Kind;
                if (k is not (ChildWorkOrderKind.HelpWater or ChildWorkOrderKind.HelpPet or ChildWorkOrderKind.Year1HelpWater or ChildWorkOrderKind.Year1HelpPet or ChildWorkOrderKind.SellForageAtBin))
                    _activeWorkOrders.Remove(key);
            }
        }
        if (!cfg.EnableIndependentChildFarmHelp)
        {
            foreach (var key in _activeWorkOrders.Keys.ToList())
            {
                var k = _activeWorkOrders[key].Kind;
                if (k is ChildWorkOrderKind.HelpWater or ChildWorkOrderKind.HelpPet)
                    _activeWorkOrders.Remove(key);
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Seed Shop Routing (Pierre vs JojaMart)
    // ─────────────────────────────────────────────────────────────────────────

    public void Update(ulong gameTick)
    {
        // v9.0 Phase offset 2: staggered against the other child services' 10-tick loops (no shared spike frame).
        // Nested % 30 checks below use the same phase so they keep firing.
        if ((gameTick + UpdatePhaseOffset) % 10 != 0)
            return;

        if (!Context.IsWorldReady || Game1.eventUp)
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.IsSystemActive)
            return;

        var profiles = reg.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        // v8.9.6 Quiet-moment trigger for Day-1 Season-Wither Sad Scene (runs for BOTH Host and Co-op Farmhands!)
        if ((gameTick + UpdatePhaseOffset) % 30 == 0 && _pendingSeasonWitherByChild.Count > 0 && gameTick >= _seasonWitherEarliestTick)
        {
            TryTriggerPendingSeasonWitherScene(gameTick);
        }

        if (!Context.IsMainPlayer)
            return;

        foreach (var profile in profiles)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            // Yield 100% if higher-priority system OR any other level-40 work engine owns this child
            if (!GrownChildControlArbiter.CanTakeWorkControl(profile.ChildNpcId, ChildWorkEngineKind.MiniFarmWork))
            {
                if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.MiniFarmOrRanchWork))
                    FlushPendingBinSaleIfAny(profile, gameTick);
                _activeWorkOrders.Remove(profile.ChildNpcId);
                EndGardenSession(profile.ChildNpcId, "yielded");
                continue;
            }

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.currentLocation == null)
            {
                FlushPendingBinSaleIfAny(profile, gameTick);
                _activeWorkOrders.Remove(profile.ChildNpcId);
                EndGardenSession(profile.ChildNpcId, "npc_unavailable");
                continue;
            }

            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: true)
                ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false)
                ?? Game1.MasterPlayer
                ?? Game1.player;

            // ── YEAR-1 CHILD FARM CHORES ON PARENT'S FARM (v8.5.0) ──
            if (!profile.IsIndependent)
            {
                if (npc.currentLocation is not Farm y1Farm)
                {
                    _activeWorkOrders.Remove(profile.ChildNpcId);
                    continue;
                }

                if (_activeWorkOrders.TryGetValue(profile.ChildNpcId, out var y1Order))
                {
                    if (!string.Equals(y1Order.LocationName, "Farm", StringComparison.OrdinalIgnoreCase))
                    {
                        _activeWorkOrders.Remove(profile.ChildNpcId);
                        continue;
                    }
                    TickPhysicalWorkOrder(y1Farm, npc, profile, owner, y1Order, gameTick);
                    continue;
                }

                if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong y1Pause) && gameTick < y1Pause)
                    continue;

                bool y1Session = _year1HelpSessionUntilTick.TryGetValue(profile.ChildNpcId, out ulong y1Until) && gameTick < y1Until;
                bool inY1Window = y1Session || (Game1.timeOfDay >= 900 && Game1.timeOfDay < 1430);
                if (inY1Window)
                {
                    Point parentPorch = GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(y1Farm, owner, npc);
                    var y1Next = TryPickNextYear1ParentChoreOrder(y1Farm, npc, profile, parentPorch, gameTick);
                    if (y1Next != null)
                    {
                        _activeWorkOrders[profile.ChildNpcId] = y1Next;
                        TickPhysicalWorkOrder(y1Farm, npc, profile, owner, y1Next, gameTick);
                    }
                    else if (y1Session)
                    {
                        _year1HelpSessionUntilTick.Remove(profile.ChildNpcId);
                    }
                    else
                    {
                        // Avoid re-scanning Farm.terrainFeatures & Farm.animals 6x/sec while idle
                        _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
                    }
                }
                continue;
            }

            // 1. Seed shopping dialogue inside SeedShop or JojaMart (checked every 30 ticks)
            if (npc.currentLocation.NameOrUniqueName is "SeedShop" or "JojaMart")
            {
                FlushPendingBinSaleIfAny(profile, gameTick);
                _activeWorkOrders.Remove(profile.ChildNpcId);
                if ((gameTick + UpdatePhaseOffset) % 30 == 0)
                    TickSeedShopVisit(npc, profile, owner, gameTick);
                continue;
            }

            bool qaRoutineForced = _qaRoutineActiveUntilTick.TryGetValue(profile.ChildNpcId, out ulong qaUntil) && gameTick < qaUntil;

            // 1B. Winter / Non-Diggable Farm Indoor Garden Pots inside child's own Cottage (v8.5.0, 60 FPS guarded)
            if (GrownChildTerritoryHelper.CanPerformFarming(profile)
                && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && string.Equals(npc.currentLocation.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
            {
                var cottageLoc = npc.currentLocation;
                if (!qaRoutineForced && !GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(cottageLoc))
                {
                    _activeWorkOrders.Remove(profile.ChildNpcId);
                    continue;
                }
                if (ModEntry.Config?.EnableIndependentChildMiniFarm != false
                    && ShouldUseIndoorPots(GrownChildTerritoryHelper.ResolveTerritoryLocation(profile), profile)
                    && (qaRoutineForced || (Game1.timeOfDay >= 700 && Game1.timeOfDay <= 1600)))
                {
                    if (_activeWorkOrders.TryGetValue(profile.ChildNpcId, out var potOrd))
                    {
                        if (!string.Equals(potOrd.LocationName, cottageLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
                        {
                            _activeWorkOrders.Remove(profile.ChildNpcId);
                            continue;
                        }
                        TickIndoorPotWorkOrder(cottageLoc, npc, profile, owner, potOrd, gameTick);
                        continue;
                    }

                    if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong potPause) && gameTick < potPause)
                        continue;

                    EnsureIndoorGardenPots(cottageLoc, profile);
                    var nextPotOrder = TryPickNextIndoorPotOrder(cottageLoc, npc, profile, gameTick);
                    if (nextPotOrder != null)
                    {
                        _activeWorkOrders[profile.ChildNpcId] = nextPotOrder;
                        TickIndoorPotWorkOrder(cottageLoc, npc, profile, owner, nextPotOrder, gameTick);
                    }
                    else if (qaRoutineForced)
                    {
                        _qaRoutineActiveUntilTick.Remove(profile.ChildNpcId);
                    }
                    else
                    {
                        _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
                    }
                }
                else
                {
                    _activeWorkOrders.Remove(profile.ChildNpcId);
                }
                continue;
            }

            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (terrLoc == null || npc.currentLocation != terrLoc)
            {
                FlushPendingBinSaleIfAny(profile, gameTick);
                _activeWorkOrders.Remove(profile.ChildNpcId);
                EndGardenSession(profile.ChildNpcId, "left_territory");
                continue;
            }
            var farm = terrLoc;
            string terrLocName = farm.NameOrUniqueName ?? "Farm";

            // 60 FPS Dual-Engine Guard: when NO online player is in this territory or the child's home,
            // clear active A* orders and let GrownChildOffscreenSimService advance crops every 10 minutes!
            if (!qaRoutineForced && !GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(profile, farm))
            {
                if (farm is Farm && Game1.timeOfDay is >= 1100 and < 1430)
                    _helpDoneAt.TryAdd(profile.ChildNpcId, Game1.timeOfDay);
                FlushPendingBinSaleIfAny(profile, gameTick);
                _activeWorkOrders.Remove(profile.ChildNpcId);
                EndGardenSession(profile.ChildNpcId, "offscreen");
                continue;
            }

            // 2. If child already has an active physical step-by-step order in their territory, tick it every 10 ticks!
            if (_activeWorkOrders.TryGetValue(profile.ChildNpcId, out var activeOrder))
            {
                if (!string.Equals(activeOrder.LocationName, terrLocName, StringComparison.OrdinalIgnoreCase))
                {
                    _activeWorkOrders.Remove(profile.ChildNpcId);
                    continue;
                }
                TickPhysicalWorkOrder(farm, npc, profile, owner, activeOrder, gameTick);
                continue;
            }

            // 3. Respect natural pause between completed physical tasks
            if (_pauseUntilTickByChild.TryGetValue(profile.ChildNpcId, out ulong pauseUntil) && gameTick < pauseUntil)
                continue;

            // 3B (v8.9.9): Real valley forageables picked up during outings -> walk physically to the Shipping Bin in territory!
            if (GrownChildEconomyService.IsEconomyEnabled()
                && profile.ForageBasketIds != null && profile.ForageBasketIds.Count > 0 && Game1.timeOfDay <= 2100)
            {
                Vector2 forageBin = FindNearestShippingBinTile(farm, npc.Tile);
                if (forageBin != Vector2.Zero)
                {
                    var forageOrder = new ChildPhysicalWorkOrder
                    {
                        Kind = ChildWorkOrderKind.SellForageAtBin,
                        LocationName = terrLocName,
                        TargetTile = forageBin,
                        StartedTick = gameTick,
                        LastTile = npc.Tile,
                        UseLongWalk = true
                    };
                    _activeWorkOrders[profile.ChildNpcId] = forageOrder;
                    TickPhysicalWorkOrder(farm, npc, profile, owner, forageOrder, gameTick);
                    continue;
                }
                GrownChildEconomyService.Instance.RecordForageBasketSale(farm, npc, profile, owner, gameTick, forceBubble: false);
            }

            bool isWinter = string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);
            bool allSeason = IsAllSeasonTerritory(farm);

            // 4. Expanded Mini-Garden physical routine (06:30-19:00 continuously in territory; all-season on IslandWest)
            bool inGardenWindow = qaRoutineForced
                || ((allSeason || !isWinter) && Game1.timeOfDay >= 630 && Game1.timeOfDay <= 1900);

            // Morning primary-vocation priority: secondary Act 3 farming yields to a Rancher's morning animal care (07:30-10:30)
            if (!qaRoutineForced
                && !profile.IsFarmer
                && profile.IsRancher
                && Game1.timeOfDay >= GrownChildRanchService.MorningRanchRoutineStartTime
                && Game1.timeOfDay < 1030
                && GrownChildTerritoryHelper.CanPerformRanching(profile)
                && GrownChildRanchService.Instance.HasPendingMorningRanchWork(profile))
            {
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 60UL;
                continue;
            }

            if (ModEntry.Config?.EnableIndependentChildMiniFarm != false && GrownChildTerritoryHelper.CanPerformFarming(profile) && inGardenWindow)
            {
                bool hasZoneOrAnchor = (profile.HasCustomMiniFarmZone && profile.GetCustomMiniFarmRect() != Rectangle.Empty)
                    || GetMiniFarmWalkAnchorTile(farm, profile) != Point.Zero;
                if (hasZoneOrAnchor)
                {
                    var nextOrder = TryPickNextMiniFarmOrder(farm, npc, profile, gameTick);
                    if (nextOrder != null)
                    {
                        nextOrder.LocationName = terrLocName;
                        _activeWorkOrders[profile.ChildNpcId] = nextOrder;
                        TickPhysicalWorkOrder(farm, npc, profile, owner, nextOrder, gameTick);
                        continue;
                    }
                    else if (qaRoutineForced)
                    {
                        EndGardenSession(profile.ChildNpcId, "no_work");
                        _qaRoutineActiveUntilTick.Remove(profile.ChildNpcId);
                    }
                    else
                    {
                        EndGardenSession(profile.ChildNpcId, "no_work");
                        bool startedTrip = false;
                        // v9.3.3 Never pull the child off terrLoc for a seed-shop walk during 06:30-14:30 while
                        // TerritoryWorkDirector still has pending zone-clearing obstacles (prevents enter/exit ping-pong!).
                        bool holdForZoneClearing = !profile.IsFisher
                            && Game1.timeOfDay >= GrownChildTerritoryWorkDirector.ZoneClearingStartTime
                            && Game1.timeOfDay < 1430
                            && !Utility.isFestivalDay(Game1.dayOfMonth, Game1.season)
                            && !Game1.isLightning
                            && GrownChildTerritoryWorkDirector.Instance.HasPendingZoneClearingWork(farm, profile);

                        if (!holdForZoneClearing
                            && GrownChildTerritoryHelper.IsFarmingWorkUnlocked(profile)
                            && Game1.timeOfDay >= 700 && Game1.timeOfDay <= 1630)
                        {
                            // v8.9.1 / v8.3.0 / v8.4.0 Immediate seasonal seed shopping (all-season aware on IslandWest!) or parent loan unlock
                            string curSeasonNow = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
                            if (GrownChildEconomyService.GetMaturableSeasonalSeedsCount(profile, curSeasonNow, Game1.dayOfMonth, isIndoorPot: false, farm) == 0)
                            {
                                var safePlots = GetSafeMiniFarmTiles(farm, profile);
                                int activePlanted = CountActivePlantedPlotsInZone(farm, profile, safePlots);

                                if (activePlanted < Math.Max(1, safePlots.Count))
                                {
                                    bool anyMaturableNow = GrownChildEconomyService.HasAnyMaturableSeedInCatalog(
                                        curSeasonNow, profile.GrowthStage, Game1.dayOfMonth, isIndoorPot: false, farm);

                                    if (!anyMaturableNow)
                                    {
                                        // Late-season saving mode (Days 25-28): keep gold for next season instead of walking to the shop!
                                        GrownChildEconomyService.Instance.TryEmitSavingForNextSeasonBubble(farm, npc, profile, owner, gameTick);
                                        if (GrownChildEconomyService.IsEligibleForParentLoanRequest(profile))
                                        {
                                            GrownChildEconomyService.Instance.ArmParentLoanOrRepaymentIfEligible();
                                        }
                                    }
                                    else
                                    {
                                        int shopCutoff = farm.IsRainingHere() ? 1230 : 1600;
                                        bool shopOpen = !Utility.isFestivalDay(Game1.dayOfMonth, Game1.season);
                                        string shopLocName = ResolveSeedShopLocation(owner);
                                        bool isJojaNow = string.Equals(shopLocName, "JojaMart", StringComparison.OrdinalIgnoreCase);
                                        if (!isJojaNow && Game1.dayOfMonth % 7 == 3 && Game1.MasterPlayer?.hasCompletedCommunityCenter() != true)
                                            shopOpen = false;
                                        int cheapestNow = GrownChildEconomyService.GetCheapestMaturableSeasonalSeedPrice(
                                            curSeasonNow, profile.GrowthStage, Game1.dayOfMonth, isIndoorPot: false, isJojaNow, owner, farm);

                                        if (shopOpen
                                            && Game1.timeOfDay >= 800 && Game1.timeOfDay <= shopCutoff
                                            && cheapestNow != int.MaxValue
                                            && profile.SavingsGold >= cheapestNow
                                            && !IsReadyToLeaveSeedShopNow(profile.ChildNpcId, gameTick))
                                        {
                                            Point shopCounter = isJojaNow ? new Point(10, 23) : new Point(6, 19);
                                            if (GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                                                npc, profile, shopLocName, shopCounter, targetFacing: 0, blockKey: 800))
                                            {
                                                startedTrip = true;
                                            }
                                        }
                                        else if (GrownChildEconomyService.IsEligibleForParentLoanRequest(profile))
                                        {
                                            GrownChildEconomyService.Instance.ArmParentLoanOrRepaymentIfEligible();
                                        }
                                    }
                                }
                            }
                        }

                        if (startedTrip)
                            continue;

                        // Idle cooldown (2s) so large custom zones (200-400+ tiles) are NEVER re-scanned 6x/sec when idle!
                        bool inMorningFarmWaterWindow = farm is Farm
                            && ModEntry.Config?.EnableIndependentChildFarmHelp != false
                            && !farm.IsRainingHere()
                            && !isWinter
                            && Game1.timeOfDay >= 630 && Game1.timeOfDay < 900;
                        bool mightDoParentHelp = inMorningFarmWaterWindow
                            || (farm is Farm
                                && ModEntry.Config?.EnableIndependentChildFarmHelp != false
                                && Game1.timeOfDay >= 1100 && Game1.timeOfDay <= 1430
                                && IsFarmHelpDayOfWeek());
                        if (!mightDoParentHelp)
                            _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
                    }
                }
            }

            // 5A. v9.3.6 Daily + Festival Morning Parent Farm Watering Help (06:30-09:00 on main Farm for ANY career: Farmer, Rancher, Fisher!)
            if (farm is Farm morningHelpFarm
                && ModEntry.Config?.EnableIndependentChildFarmHelp != false
                && !morningHelpFarm.IsRainingHere()
                && !isWinter
                && Game1.timeOfDay >= 630 && Game1.timeOfDay < 900)
            {
                Point parentPorch = GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(morningHelpFarm, owner, npc);
                Point cottagePorch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, morningHelpFarm)
                    ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                    : Point.Zero;
                var morningWaterOrder = TryPickNextParentFarmHelpOrder(
                    morningHelpFarm, npc, profile, owner, parentPorch, gameTick,
                    waterOnly: true, secondaryAnchor: cottagePorch, maxCropRadius: 24f);
                if (morningWaterOrder != null)
                {
                    morningWaterOrder.LocationName = terrLocName;
                    _activeWorkOrders[profile.ChildNpcId] = morningWaterOrder;
                    TickPhysicalWorkOrder(morningHelpFarm, npc, profile, owner, morningWaterOrder, gameTick);
                    continue;
                }
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
            }

            // 5B. Weekly Parent Farm Help physical routine (Tue/Fri/Sun 11:00-14:30 on main Farm)
            if (farm is Farm parentFarm
                && ModEntry.Config?.EnableIndependentChildFarmHelp != false
                && Game1.timeOfDay >= 1100 && Game1.timeOfDay <= 1430
                && IsFarmHelpDayOfWeek())
            {
                Point parentPorch = GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(parentFarm, owner, npc);
                if (Vector2.Distance(npc.Tile, parentPorch.ToVector2()) <= 20f)
                {
                    var helpOrder = TryPickNextParentFarmHelpOrder(parentFarm, npc, profile, owner, parentPorch, gameTick);
                    if (helpOrder != null)
                    {
                        _helpDoneAt.Remove(profile.ChildNpcId);
                        helpOrder.LocationName = terrLocName;
                        _activeWorkOrders[profile.ChildNpcId] = helpOrder;
                        TickPhysicalWorkOrder(parentFarm, npc, profile, owner, helpOrder, gameTick);
                        continue;
                    }
                    _helpDoneAt.TryAdd(profile.ChildNpcId, Game1.timeOfDay);
                }
                _pauseUntilTickByChild[profile.ChildNpcId] = gameTick + 120UL;
            }
        }
    }

    private static bool IsFarmHelpDayOfWeek()
    {
        int dow = Game1.dayOfMonth % 7; // 2=Tue, 5=Fri, 0=Sun
        return dow is 2 or 5 or 0;
    }

    public void ClearActiveOrderForChild(string? childNpcId)
    {
        if (string.IsNullOrWhiteSpace(childNpcId))
            return;
        _activeWorkOrders.Remove(childNpcId);
        _temporarilySkippedWorkTiles.Remove(childNpcId);
        EndGardenSession(childNpcId, "cleared");
    }
}
