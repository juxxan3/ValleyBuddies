using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.0.0 Emotive live & deferred surprise reactions when the parent helps an independent grown child's farm
/// by placing a scarecrow, sprinkler, farm decor/path/fence/lamp, or manually watering/fertilizing their plots.
/// Host-authoritative, ModEntry.CurrentTick clock (0 Game1.ticks), 0 Harmony, 0 RenderTarget2D.
/// </summary>
public sealed class GrownChildParentHelpReactionService
{
    public static GrownChildParentHelpReactionService Instance { get; } = new();

    private const float MaxHelpProximityTiles = 8.0f;
    private const ulong WalkWatchdogTicks = 180UL; // 3.0s safety watchdog
    private const ulong DirtScanIntervalTicks = 60UL; // 1.0s low-cost scan

    private sealed class ActiveHelpReaction
    {
        public string ChildNpcId { get; set; } = string.Empty;
        public string LocationName { get; set; } = "Farm";
        public long OwnerFarmerId { get; set; }
        public string Kind { get; set; } = string.Empty; // scarecrow | sprinkler | watering | decor
        public Vector2 ObjectTile { get; set; }
        public bool IsDiscovery { get; set; }
        public ulong StartedTick { get; set; }
    }

    private sealed class PendingDiscovery
    {
        public string LocationName { get; set; } = "Farm";
        public string Kind { get; set; } = string.Empty;
        public Vector2 ObjectTile { get; set; }
        public long OwnerFarmerId { get; set; }
    }

    private readonly Dictionary<string, ActiveHelpReaction> _activeReactions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PendingDiscovery> _pendingDiscoveryByChild = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reactedCategoryToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<Vector2, (int WaterState, string Fertilizer)>> _dirtSnapshotByLocation = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dirtSnapshotPrimedLocations = new(StringComparer.OrdinalIgnoreCase);

    private GrownChildParentHelpReactionService() { }

    public bool IsChildReactingToParentHelp(string? childNpcId)
        => !string.IsNullOrWhiteSpace(childNpcId) && _activeReactions.ContainsKey(childNpcId);

    public void OnDayStarted()
    {
        _activeReactions.Clear();
        _pendingDiscoveryByChild.Clear();
        _reactedCategoryToday.Clear();
        _dirtSnapshotByLocation.Clear();
        _dirtSnapshotPrimedLocations.Clear();
    }

    public void OnReturnedToTitle()
    {
        OnDayStarted();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren)
        {
            _activeReactions.Clear();
            _pendingDiscoveryByChild.Clear();
        }
    }

    /// <summary>
    /// Called from World.ObjectListChanged on Host when an object is added on Farm.
    /// </summary>
    public void OnFarmObjectPlaced(Farm? farm, Vector2 tile, StardewValley.Object? obj)
        => OnTerritoryObjectPlaced(farm, tile, obj);

    /// <summary>
    /// Called from World.ObjectListChanged on Host when an object is added in any outdoor child territory (Farm, modded farms, IslandWest).
    /// </summary>
    public void OnTerritoryObjectPlaced(GameLocation? loc, Vector2 tile, StardewValley.Object? obj)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || loc == null || !loc.IsOutdoors || obj == null)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableMod == false)
            return;
        if (Game1.eventUp || Utility.isFestivalDay())
            return;

        // Ignore mod/child-placed objects and natural debris/spawns
        if (obj.modData != null
            && (obj.modData.ContainsKey(GrownChildMiniFarmService.MiniFarmOwnerModDataKey)
                || obj.modData.ContainsKey(GrownChildRanchService.RanchOwnerModDataKey)))
            return;
        if (obj.IsSpawnedObject || obj.IsWeeds() || obj.IsTwig() || obj.IsBreakableStone())
            return;

        string? helpKind = ClassifyPlacedFarmObject(obj);
        if (string.IsNullOrWhiteSpace(helpKind))
            return;

        TryRegisterParentHelpEvent(loc, tile, helpKind);
    }

    /// <summary>
    /// Called from World.TerrainFeatureListChanged on Host when the player places paths/flooring near a child's farm.
    /// </summary>
    public void OnFarmFlooringPlaced(Farm? farm, Vector2 tile, TerrainFeature? tf)
        => OnTerritoryFlooringPlaced(farm, tile, tf);

    /// <summary>
    /// Called from World.TerrainFeatureListChanged on Host when the player places paths/flooring in any outdoor child territory.
    /// </summary>
    public void OnTerritoryFlooringPlaced(GameLocation? loc, Vector2 tile, TerrainFeature? tf)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || loc == null || !loc.IsOutdoors || tf is not Flooring)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableMod == false)
            return;
        if (Game1.eventUp || Utility.isFestivalDay())
            return;

        TryRegisterParentHelpEvent(loc, tile, "decor");
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.paused)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive || ModEntry.Config?.EnableMod == false)
            return;
        if (Game1.eventUp || Utility.isFestivalDay())
            return;

        // 1. Tick active walk-over reactions across all territories (every 10 ticks)
        if (_activeReactions.Count > 0 && gameTick % 10UL == 0UL)
        {
            TickActiveReactions(gameTick);
        }

        // 2. Check deferred discoveries when child returns to their territory (every 45 ticks)
        if (_pendingDiscoveryByChild.Count > 0 && gameTick % 45UL == 0UL)
        {
            TickPendingDiscoveries(gameTick);
        }

        // 3. Low-cost scan for manual parent watering or fertilizing of child-owned plots across active territories (every 60 ticks)
        if (gameTick % DirtScanIntervalTicks == 0UL)
        {
            TickManualWateringOrFertilizerScan();
        }
    }

    private static string? ClassifyPlacedFarmObject(StardewValley.Object obj)
    {
        if (obj.IsScarecrow())
            return "scarecrow";
        if (obj.IsSprinkler())
            return "sprinkler";

        if (obj is Fence || obj is Torch || obj is StardewValley.Objects.Furniture)
            return "decor";

        string name = obj.Name ?? string.Empty;
        if (name.Contains("Lamp", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Torch", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Brazier", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Sign", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Statue", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Plant", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Flower", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tub", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Planter", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Owl", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Plush", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Bench", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Fence", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Gate", StringComparison.OrdinalIgnoreCase))
        {
            return "decor";
        }

        return null;
    }

    private static int GetKindPriority(string kind) => kind switch
    {
        "sprinkler" => 4,
        "scarecrow" => 3,
        "watering" => 2,
        _ => 1
    };

    private void TryRegisterParentHelpEvent(GameLocation loc, Vector2 tile, string helpKind)
    {
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        string locName = loc.NameOrUniqueName ?? string.Empty;
        GrownChildProfile? bestChild = null;
        Farmer? bestOwner = null;
        float bestDist = float.MaxValue;

        foreach (var profile in profiles)
        {
            if (profile == null || !profile.IsIndependent || !profile.ThankYouScenePlayed)
                continue;
            if (!string.Equals(locName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;

            string catKey = $"{profile.ChildNpcId}:{helpKind}";
            if (_reactedCategoryToday.Contains(catKey))
                continue;

            var owner = ResolveNearbyParentFarmer(loc, profile, tile, maxFarmerDist: 6.5f);
            if (owner == null)
                continue;

            float dist = ComputeDistanceToChildFarmArea(loc, profile, tile);
            if (dist <= MaxHelpProximityTiles && dist < bestDist)
            {
                bestDist = dist;
                bestChild = profile;
                bestOwner = owner;
            }
        }

        if (bestChild == null || bestOwner == null)
            return;

        TriggerOrQueueReaction(loc, bestChild, bestOwner, helpKind, tile, ModEntry.CurrentTick);
    }

    private static Farmer? ResolveNearbyParentFarmer(GameLocation loc, GrownChildProfile profile, Vector2 tile, float maxFarmerDist)
    {
        foreach (var farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || !ReferenceEquals(farmer.currentLocation, loc))
                continue;

            bool isOwnerOrSpouse = farmer.UniqueMultiplayerID == profile.OwnerFarmerId
                || (!Game1.IsMultiplayer && Context.IsMainPlayer);
            if (!isOwnerOrSpouse)
            {
                try
                {
                    long? spId = farmer.team?.GetSpouse(profile.OwnerFarmerId);
                    if (spId.HasValue && spId.Value == farmer.UniqueMultiplayerID)
                        isOwnerOrSpouse = true;
                }
                catch (Exception swallowedEx) { GrownChildDiag.Ignored("ParentHelp", swallowedEx); }
            }
            if (!isOwnerOrSpouse)
                continue;

            if (Vector2.Distance(farmer.Tile, tile) <= maxFarmerDist)
                return farmer;
        }
        return null;
    }

    private static float ComputeDistanceToChildFarmArea(GameLocation loc, GrownChildProfile profile, Vector2 tile)
    {
        if (loc == null || profile == null
            || !string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            return float.MaxValue;
        }

        float best = float.MaxValue;

        // 1. Colored crop zones (v9.2.1) and custom assigned mini-farm zone rectangle
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindCrops))
        {
            var cropZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindCrops);
            for (int i = 0; i < cropZones.Count; i++)
            {
                Rectangle zr = cropZones[i].ToRectangle();
                if (zr.IsEmpty) continue;
                float clampedX = Math.Clamp(tile.X, zr.Left, zr.Right - 1);
                float clampedY = Math.Clamp(tile.Y, zr.Top, zr.Bottom - 1);
                float d = Vector2.Distance(tile, new Vector2(clampedX, clampedY));
                if (d < best) best = d;
            }
        }
        Rectangle zone = profile.GetCustomMiniFarmRect();
        if (!zone.IsEmpty)
        {
            float clampedX = Math.Clamp(tile.X, zone.Left, zone.Right - 1);
            float clampedY = Math.Clamp(tile.Y, zone.Top, zone.Bottom - 1);
            float d = Vector2.Distance(tile, new Vector2(clampedX, clampedY));
            if (d < best) best = d;
        }

        // 2. Cottage / IslandFarmHouse exterior porch
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        if (porch != Point.Zero)
        {
            float d = Vector2.Distance(tile, porch.ToVector2());
            if (d < best) best = d;
        }

        // 3. Any owned HoeDirt plot in child's territory
        if (best > MaxHelpProximityTiles)
        {
            foreach (var kv in loc.terrainFeatures.Pairs)
            {
                if (kv.Value is HoeDirt hd && GrownChildMiniFarmService.IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
                {
                    float d = Vector2.Distance(tile, kv.Key);
                    if (d < best)
                    {
                        best = d;
                        if (best <= 2.0f) break;
                    }
                }
            }
        }

        return best;
    }

    private void TriggerOrQueueReaction(GameLocation loc, GrownChildProfile profile, Farmer owner, string kind, Vector2 objectTile, ulong gameTick)
    {
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        bool canReactLiveNow = npc != null
            && !npc.IsInvisible
            && !npc.isSleeping.Value
            && ReferenceEquals(npc.currentLocation, loc)
            && GrownChildControlArbiter.IsFreeForSpontaneousSocial(profile.ChildNpcId)
            && !_activeReactions.ContainsKey(profile.ChildNpcId);

        if (canReactLiveNow && npc != null)
        {
            BeginWalkOverReaction(loc, npc, profile, owner, kind, objectTile, isDiscovery: false, gameTick);
            return;
        }

        // Case 2: Child is away from territory (or currently busy) -> store surprise discovery for when they walk back!
        if (!_pendingDiscoveryByChild.TryGetValue(profile.ChildNpcId, out var existing)
            || GetKindPriority(kind) >= GetKindPriority(existing.Kind))
        {
            _pendingDiscoveryByChild[profile.ChildNpcId] = new PendingDiscovery
            {
                LocationName = loc.NameOrUniqueName ?? profile.EffectiveTerritoryLocationName,
                Kind = kind,
                ObjectTile = objectTile,
                OwnerFarmerId = owner.UniqueMultiplayerID
            };
        }

        // Also guarantee a next-day thank-you letter for scarecrow/sprinkler (once per season) even if the player sleeps early
        if (kind is "scarecrow" or "sprinkler"
            && !GrownChildLettersService.Instance.HasSentParentHelpLetterThisSeason(profile, kind))
        {
            profile.PendingParentHelpLetterKind = kind;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
        }
    }

    private void BeginWalkOverReaction(
        GameLocation loc,
        NPC npc,
        GrownChildProfile profile,
        Farmer owner,
        string kind,
        Vector2 objectTile,
        bool isDiscovery,
        ulong gameTick)
    {
        _reactedCategoryToday.Add($"{profile.ChildNpcId}:{kind}");
        npc.doEmote(16); // Surprised / noticed (!)

        Point targetStand = GrownChildMarriageService.FindViewportFreeStandTile(loc, objectTile.ToPoint(), npc.TilePoint, npc);
        if (targetStand == Point.Zero)
            targetStand = objectTile.ToPoint();

        if (Vector2.Distance(npc.Tile, targetStand.ToVector2()) > 2.2f)
        {
            NpcActionExecutor.TryStartPathTo(npc, loc, targetStand, allowWarpExit: false);
        }

        _activeReactions[profile.ChildNpcId] = new ActiveHelpReaction
        {
            ChildNpcId = profile.ChildNpcId,
            LocationName = loc.NameOrUniqueName ?? profile.EffectiveTerritoryLocationName,
            OwnerFarmerId = owner.UniqueMultiplayerID,
            Kind = kind,
            ObjectTile = objectTile,
            IsDiscovery = isDiscovery,
            StartedTick = gameTick
        };
    }

    private void TickActiveReactions(ulong gameTick)
    {
        var toFinish = new List<(ActiveHelpReaction Reaction, GameLocation Loc)>();
        var toAbort = new List<string>();

        foreach (var reaction in _activeReactions.Values)
        {
            var loc = Game1.getLocationFromName(reaction.LocationName);
            var npc = Game1.getCharacterFromName(reaction.ChildNpcId, mustBeVillager: false);
            if (loc == null || npc == null || npc.IsInvisible || npc.isSleeping.Value || !ReferenceEquals(npc.currentLocation, loc)
                || !IsPlacedHelpStillPresent(loc, reaction.Kind, reaction.ObjectTile)
                || GrownChildControlArbiter.IsYieldedToHigherPriority(reaction.ChildNpcId, ChildControlOwner.ParentHelpReaction))
            {
                toAbort.Add(reaction.ChildNpcId);
                continue;
            }

            float distToObj = Vector2.Distance(npc.Tile, reaction.ObjectTile);
            var owner = Game1.GetPlayer(reaction.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
            float distToParent = owner != null && ReferenceEquals(owner.currentLocation, loc)
                ? Vector2.Distance(npc.Tile, owner.Tile)
                : float.MaxValue;

            bool arrived = distToObj <= 2.4f || distToParent <= 2.4f;
            bool timedOut = gameTick >= reaction.StartedTick + WalkWatchdogTicks;

            if (arrived || timedOut)
            {
                toFinish.Add((reaction, loc));
            }
        }

        foreach (string id in toAbort)
            _activeReactions.Remove(id);

        foreach (var (reaction, loc) in toFinish)
        {
            _activeReactions.Remove(reaction.ChildNpcId);
            CompleteHelpReaction(loc, reaction, gameTick);
        }
    }

    private void CompleteHelpReaction(GameLocation loc, ActiveHelpReaction reaction, ulong gameTick)
    {
        if (!GrownChildRegistryService.Instance.TryGetProfile(reaction.ChildNpcId, out var profile) || profile == null)
            return;

        var npc = Game1.getCharacterFromName(reaction.ChildNpcId, mustBeVillager: false);
        if (npc == null || npc.IsInvisible || !ReferenceEquals(npc.currentLocation, loc))
            return;

        var owner = Game1.GetPlayer(reaction.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;

        npc.controller = null;
        npc.Halt();
        if (owner != null && ReferenceEquals(owner.currentLocation, loc))
            npc.faceGeneralDirection(owner.Position);
        else
            npc.faceGeneralDirection(reaction.ObjectTile * 64f);

        npc.jump();
        npc.doEmote(20); // Heart!

        string sound = reaction.Kind is "scarecrow" or "sprinkler" ? "yoba" : "dwop";
        try { loc.playSound(sound, npc.Tile); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("ParentHelp", swallowedEx); }

        SpawnJoyfulHeartAndStarParticles(loc, npc);

        if (owner != null)
        {
            try { owner.changeFriendship(100, npc); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("ParentHelp", swallowedEx); }
        }

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName
        };

        string key = reaction.IsDiscovery
            ? $"grown_child.parent_help.discover_{reaction.Kind}.{g}"
            : $"grown_child.parent_help.{reaction.Kind}.{g}.v{Game1.random.Next(1, 4)}";

        string line = I18n.Get(key, tokens);
        if (!string.IsNullOrWhiteSpace(line))
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4800);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4800, isPrioritySpeech: true);
        }

        // Queue next-day surprise thank-you letter (scarecrow/sprinkler guaranteed; watering/decor once per season)
        if (reaction.Kind is "scarecrow" or "sprinkler" or "watering" or "decor")
        {
            GrownChildLettersService.Instance.QueueParentHelpThankYouLetterForTomorrow(profile, owner, reaction.Kind);
        }
    }

    private void TickPendingDiscoveries(ulong gameTick)
    {
        var readyIds = new List<string>();

        foreach (var kv in _pendingDiscoveryByChild)
        {
            string childId = kv.Key;
            var disc = kv.Value;

            if (_activeReactions.ContainsKey(childId))
                continue;
            if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var profile) || profile == null)
            {
                readyIds.Add(childId);
                continue;
            }
            var loc = Game1.getLocationFromName(disc.LocationName) ?? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            if (loc == null || !IsPlacedHelpStillPresent(loc, disc.Kind, disc.ObjectTile))
            {
                readyIds.Add(childId);
                continue;
            }
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;

            var npc = Game1.getCharacterFromName(childId, mustBeVillager: false);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || !ReferenceEquals(npc.currentLocation, loc))
                continue;
            if (!GrownChildControlArbiter.IsFreeForSpontaneousSocial(childId))
                continue;

            var owner = Game1.GetPlayer(disc.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            if (owner == null || !ReferenceEquals(owner.currentLocation, loc))
                continue;

            // Only fire when parent is visible in territory watching their child come home!
            if (Vector2.Distance(npc.Tile, disc.ObjectTile) <= 22.0f)
            {
                readyIds.Add(childId);
                BeginWalkOverReaction(loc, npc, profile, owner, disc.Kind, disc.ObjectTile, isDiscovery: true, gameTick);
            }
        }

        foreach (string id in readyIds)
            _pendingDiscoveryByChild.Remove(id);
    }

    private void TickManualWateringOrFertilizerScan()
    {
        // Collect outdoor territory names that currently have at least one eligible farming child
        var eligibleTerritoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (p != null && p.IsIndependent && GrownChildTerritoryHelper.CanPerformFarming(p) && p.ThankYouScenePlayed
                && !_reactedCategoryToday.Contains($"{p.ChildNpcId}:watering"))
            {
                eligibleTerritoryNames.Add(p.EffectiveTerritoryLocationName);
            }
        }
        if (eligibleTerritoryNames.Count == 0)
            return;

        // Scan ONLY locations where at least one online farmer is currently present (60 FPS zero-overhead on empty maps!)
        var scannedLocs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Game1.getOnlineFarmers())
        {
            var loc = f?.currentLocation;
            if (loc == null || !loc.IsOutdoors)
                continue;
            string locName = loc.NameOrUniqueName ?? string.Empty;
            if (!eligibleTerritoryNames.Contains(locName) || !scannedLocs.Add(locName))
                continue;

            ScanLocationForManualWateringOrFertilizer(loc, locName);
        }
    }

    private void ScanLocationForManualWateringOrFertilizer(GameLocation loc, string locName)
    {
        if (!_dirtSnapshotByLocation.TryGetValue(locName, out var snapshot))
        {
            snapshot = new Dictionary<Vector2, (int WaterState, string Fertilizer)>();
            _dirtSnapshotByLocation[locName] = snapshot;
        }

        bool isPrimed = _dirtSnapshotPrimedLocations.Contains(locName);
        bool isRaining = loc.IsRainingHere();

        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            if (kv.Value is not HoeDirt hd || hd.modData == null)
                continue;
            if (!hd.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? ownerChildId)
                || string.IsNullOrWhiteSpace(ownerChildId))
                continue;

            int waterNow = hd.state.Value;
            string fertNow = hd.fertilizer.Value ?? string.Empty;

            if (!snapshot.TryGetValue(kv.Key, out var prev))
            {
                snapshot[kv.Key] = (waterNow, fertNow);
                continue;
            }

            bool wateredByHand = !isRaining && prev.WaterState == HoeDirt.dry && waterNow == HoeDirt.watered;
            bool fertilizedByHand = string.IsNullOrEmpty(prev.Fertilizer) && !string.IsNullOrEmpty(fertNow);

            snapshot[kv.Key] = (waterNow, fertNow);

            if (!isPrimed || (!wateredByHand && !fertilizedByHand))
                continue;

            if (!GrownChildRegistryService.Instance.TryGetProfile(ownerChildId, out var profile)
                || profile == null || !profile.IsIndependent || !profile.ThankYouScenePlayed)
                continue;
            if (!string.Equals(locName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
                continue;
            if (_reactedCategoryToday.Contains($"{ownerChildId}:watering"))
                continue;

            // Exclude child's own watering order
            var childNpc = Game1.getCharacterFromName(ownerChildId, mustBeVillager: false);
            if (childNpc != null && ReferenceEquals(childNpc.currentLocation, loc)
                && Vector2.Distance(childNpc.Tile, kv.Key) <= 1.85f
                && GrownChildMiniFarmService.Instance.HasActivePhysicalOrder(ownerChildId))
            {
                continue;
            }

            // Confirm parent is standing near the plot (up to 5.2 tiles for upgraded charged watering cans, or <= 2.6 tiles for direct interaction)
            var parent = ResolveNearbyParentFarmer(loc, profile, kv.Key, maxFarmerDist: 5.2f);
            if (parent == null)
                continue;
            float distParent = Vector2.Distance(parent.Tile, kv.Key);
            bool holdingWaterOrFert = parent.CurrentTool is StardewValley.Tools.WateringCan
                || parent.ActiveObject?.Category == StardewValley.Object.fertilizerCategory;
            if (distParent > 2.6f && !holdingWaterOrFert)
                continue;

            TriggerOrQueueReaction(loc, profile, parent, "watering", kv.Key, ModEntry.CurrentTick);
            break;
        }

        _dirtSnapshotPrimedLocations.Add(locName);
    }

    private static void SpawnJoyfulHeartAndStarParticles(GameLocation loc, NPC npc)
    {
        try
        {
            Vector2 basePos = new(npc.Position.X + 8f, npc.Position.Y - 96f);
            var sprites = new[]
            {
                // Warm heart sprite from LooseSprites\Cursors (0 RenderTarget2D)
                new TemporaryAnimatedSprite(
                    "LooseSprites\\Cursors",
                    new Rectangle(211, 428, 7, 6),
                    900f,
                    1,
                    0,
                    basePos + new Vector2(-12f, 0f),
                    flicker: false,
                    flipped: false,
                    layerDepth: 1f,
                    alphaFade: 0.015f,
                    color: Color.White,
                    scale: 3.5f,
                    scaleChange: 0f,
                    rotation: 0f,
                    rotationChange: 0f)
                {
                    motion = new Vector2(-0.25f, -0.7f),
                    acceleration = new Vector2(0f, -0.01f)
                },
                // Sparkling star accent
                new TemporaryAnimatedSprite(
                    "LooseSprites\\Cursors",
                    new Rectangle(346, 400, 8, 8),
                    850f,
                    1,
                    0,
                    basePos + new Vector2(20f, -10f),
                    flicker: false,
                    flipped: false,
                    layerDepth: 1f,
                    alphaFade: 0.015f,
                    color: Color.Gold,
                    scale: 3.0f,
                    scaleChange: 0f,
                    rotation: 0f,
                    rotationChange: 0.04f)
                {
                    motion = new Vector2(0.3f, -0.8f),
                    acceleration = new Vector2(0f, -0.01f)
                }
            };

            Game1.Multiplayer.broadcastSprites(loc, sprites);
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("ParentHelp", swallowedEx); }
    }

    private static bool IsPlacedHelpStillPresent(GameLocation loc, string kind, Vector2 tile)
    {
        if (string.Equals(kind, "watering", StringComparison.OrdinalIgnoreCase))
            return true;
        if (loc.objects.TryGetValue(tile, out var obj) && obj != null)
            return true;
        if (string.Equals(kind, "decor", StringComparison.OrdinalIgnoreCase)
            && loc.terrainFeatures.TryGetValue(tile, out var tf) && tf is Flooring)
            return true;
        return false;
    }
}
