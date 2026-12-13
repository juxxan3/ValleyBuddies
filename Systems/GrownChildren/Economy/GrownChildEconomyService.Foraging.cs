using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildEconomyService
{
    private sealed class ActiveForagePick
    {
        public string LocationName { get; init; } = string.Empty;
        public Vector2 ObjectTile { get; init; }
        public Vector2 LastNpcTile { get; set; }
        public int StuckTicks { get; set; }
        public ulong StartedTick { get; init; }
    }

    internal const int MaxForageBasketItems = 16;
    private const float TransitForageDetectRadius = 14.0f;
    private const float StrollForageDetectRadius = 30.0f;
    /// <summary>v9.0.0 Bootstrap Foraging round: wide (whole-map) search while earning the first career goal.</summary>
    private const float BootstrapForageDetectRadius = 90.0f;
    private const int ForageAStarMaxExpansions = 5500;
    private const int ForageMaxCandidatesToTry = 6;
    private const ulong ForageWalkTimeoutTicks = 1100UL;

    private readonly Dictionary<string, ActiveForagePick> _activeForagePicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _forageBubbleShownByChildMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unreachableForageTilesToday = new(StringComparer.OrdinalIgnoreCase);

    public bool IsActivelyPickingValleyForage(string? childNpcId)
    {
        return !string.IsNullOrWhiteSpace(childNpcId) && _activeForagePicks.ContainsKey(childNpcId);
    }

    internal static bool IsPublicForageableValleyMap(string? mapName)
    {
        return mapName is "BusStop" or "Backwoods" or "Mountain" or "Forest" or "Beach" or "Town";
    }

    /// <summary>
    /// v8.9.9 Real Physical Valley Foraging (replaces phantom outing forage income):
    /// Independent children physically notice, walk over to, and pick up real world forageable objects
    /// (obj.isForage() &amp;&amp; !obj.bigCraftable.Value) on public valley maps (NEVER on Farm!),
    /// storing them in ForageBasketIds to carry home and ship physically at the Farm Shipping Bin.
    /// </summary>
    private void TickPhysicalValleyForaging(ulong gameTick)
    {
        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var npc = GrownChildRegistryService.Instance.GetChildNpcCached(profile.ChildNpcId);
            if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            {
                _activeForagePicks.Remove(profile.ChildNpcId);
                continue;
            }

            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.ValleyForagePick))
            {
                _activeForagePicks.Remove(profile.ChildNpcId);
                continue;
            }

            var loc = npc.currentLocation;
            string locName = loc.NameOrUniqueName ?? string.Empty;
            if (!IsPublicForageableValleyMap(locName))
            {
                _activeForagePicks.Remove(profile.ChildNpcId);
                continue;
            }

            // Do not detour when urgently walking to Robin, Marnie starter-animal purchase, or any indoor shop
            if ((!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) && GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow())
                || (GrownChildRanchService.TryGetPendingMarnieAnimalPurchaseKind(profile, out _) && GrownChildHouseholdRoutineService.IsMarnieDispatchWindowNow())
                || GrownChildHouseholdRoutineService.Instance.IsWalkingToIndoorShop(profile.ChildNpcId))
            {
                _activeForagePicks.Remove(profile.ChildNpcId);
                continue;
            }

            profile.ForageBasketIds ??= new List<string>();

            // A) Tick an active physical walk toward a ground forage item
            if (_activeForagePicks.TryGetValue(profile.ChildNpcId, out var pick))
            {
                if (!string.Equals(pick.LocationName, locName, StringComparison.OrdinalIgnoreCase)
                    || !loc.objects.TryGetValue(pick.ObjectTile, out var liveObj)
                    || !IsPickableWildValleyForage(liveObj))
                {
                    npc.controller = null;
                    _activeForagePicks.Remove(profile.ChildNpcId);
                    continue;
                }

                float dist = Vector2.Distance(npc.Tile, pick.ObjectTile);
                if (dist <= 1.95f)
                {
                    npc.controller = null;
                    npc.Halt();
                    if (profile.ForageBasketIds.Count >= MaxForageBasketItems)
                    {
                        _activeForagePicks.Remove(profile.ChildNpcId);
                        continue;
                    }

                    npc.faceGeneralDirection(new Vector2(pick.ObjectTile.X * 64f + 32f, pick.ObjectTile.Y * 64f + 32f));
                    try { loc.playSound("pickUpItem", pick.ObjectTile); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Foraging] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                    npc.doEmote(Game1.random.Next(2) == 0 ? 32 : 56);

                    string qid = liveObj!.QualifiedItemId;
                    int quality = Math.Clamp(liveObj.Quality, 0, 4);
                    string itemName = liveObj.DisplayName ?? liveObj.Name ?? qid;
                    loc.objects.Remove(pick.ObjectTile);
                    NpcActionExecutor.InvalidateWalkabilityTile(loc, pick.ObjectTile.ToPoint());

                    profile.ForageBasketIds.Add($"{qid}|{quality}");
                    // v9.0 Per-item pickups are a burst: coalesced to at most one persist + Co-op sync per second
                    GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
                    _activeForagePicks.Remove(profile.ChildNpcId);

                    string bubbleKey = $"{profile.ChildNpcId}|{locName}";
                    bool playerNearby = Game1.getOnlineFarmers().Any(f => f != null && ReferenceEquals(f.currentLocation, loc) && Vector2.Distance(f.Tile, npc.Tile) <= 14f);
                    if (playerNearby && !_forageBubbleShownByChildMap.Contains(bubbleKey)
                        && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
                    {
                        _forageBubbleShownByChildMap.Add(bubbleKey);
                        string line = I18n.Get("grown_child.forage.picked_item", new
                        {
                            itemName,
                            childName = profile.DisplayName
                        });
                        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
                        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600, isPrioritySpeech: false);
                    }
                    continue;
                }

                if (Vector2.Distance(npc.Tile, pick.LastNpcTile) < 0.12f)
                    pick.StuckTicks += 15;
                else
                {
                    pick.StuckTicks = 0;
                    pick.LastNpcTile = npc.Tile;
                }

                if (pick.StuckTicks >= 105 || gameTick >= pick.StartedTick + ForageWalkTimeoutTicks || npc.controller == null)
                {
                    npc.controller = null;
                    _unreachableForageTilesToday.Add($"{locName}|{(int)pick.ObjectTile.X},{(int)pick.ObjectTile.Y}");
                    _activeForagePicks.Remove(profile.ChildNpcId);
                }
                continue;
            }

            // B) Look for reachable real nearby ground forageable objects (cap 16 pieces per basket; scan every 45 ticks to save CPU)
            if (gameTick % 45 != 0 || profile.ForageBasketIds.Count >= MaxForageBasketItems || Game1.timeOfDay >= 2040)
                continue;

            var jInfo = GrownChildHouseholdRoutineService.Instance.GetActiveJourneyDebugInfo(profile.ChildNpcId);
            if (jInfo.WaitingAtClosedDoor)
                continue;

            // v9.0.0 Bootstrap round: once arrived on a public valley map, scan the whole map for real forage
            // (still capped by ForageAStarMaxExpansions, claim checks and the unreachable-today list). In transit the
            // classic small radius is kept, so opportunistic roadside picking stays unchanged after the first goal.
            bool bootstrapRound = !jInfo.Active
                && GrownChildCareerRegistry.Resolve(profile).NeedsBootstrapForaging(profile, GrownChildTerritoryHelper.ResolveTerritoryLocation(profile));
            float maxRadius = jInfo.Active
                ? TransitForageDetectRadius
                : (bootstrapRound ? BootstrapForageDetectRadius : StrollForageDetectRadius);
            float maxRadiusSq = maxRadius * maxRadius;

            var candidates = new List<(Vector2 Tile, float DistSq)>(8);
            foreach (var kv in loc.objects.Pairs)
            {
                var obj = kv.Value;
                if (!IsPickableWildValleyForage(obj))
                    continue;
                float dSq = Vector2.DistanceSquared(npc.Tile, kv.Key);
                if (dSq > maxRadiusSq)
                    continue;
                if (_unreachableForageTilesToday.Contains($"{locName}|{(int)kv.Key.X},{(int)kv.Key.Y}"))
                    continue;
                if (IsForageTileClaimedByOtherChild(profile.ChildNpcId, locName, kv.Key))
                    continue;
                candidates.Add((kv.Key, dSq));
            }

            if (candidates.Count == 0)
                continue;

            candidates.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
            int maxTry = Math.Min(ForageMaxCandidatesToTry, candidates.Count);
            for (int ci = 0; ci < maxTry; ci++)
            {
                Vector2 candTile = candidates[ci].Tile;
                Point targetPt = candTile.ToPoint();
                Point standTile = ResolveRadius1ForageStandTile(loc, targetPt, npc);

                bool started = Vector2.Distance(npc.Tile, candTile) <= 1.95f;
                if (!started)
                {
                    npc.speed = 2;
                    npc.addedSpeed = 0;
                    var astar = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(loc, npc.TilePoint, standTile, npc, maxExpansions: ForageAStarMaxExpansions);
                    if (astar != null && astar.Count > 1)
                    {
                        var st = new Stack<Point>(astar.Count - 1);
                        for (int pi = astar.Count - 1; pi >= 1; pi--)
                            st.Push(astar[pi]);
                        npc.Halt();
                        npc.controller = new StardewValley.Pathfinding.PathFindController(st, loc, npc, standTile)
                        {
                            nonDestructivePathing = true
                        };
                        started = npc.controller != null;
                    }
                    else if (standTile != targetPt)
                    {
                        var directPath = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(loc, npc.TilePoint, targetPt, npc, maxExpansions: ForageAStarMaxExpansions);
                        if (directPath != null && directPath.Count > 1)
                        {
                            var st = new Stack<Point>(directPath.Count - 1);
                            for (int pi = directPath.Count - 1; pi >= 1; pi--)
                                st.Push(directPath[pi]);
                            npc.Halt();
                            npc.controller = new StardewValley.Pathfinding.PathFindController(st, loc, npc, targetPt)
                            {
                                nonDestructivePathing = true
                            };
                            started = npc.controller != null;
                        }
                    }
                }

                if (started)
                {
                    _activeForagePicks[profile.ChildNpcId] = new ActiveForagePick
                    {
                        LocationName = locName,
                        ObjectTile = candTile,
                        LastNpcTile = npc.Tile,
                        StuckTicks = 0,
                        StartedTick = gameTick
                    };
                    break;
                }
                else
                {
                    _unreachableForageTilesToday.Add($"{locName}|{(int)candTile.X},{(int)candTile.Y}");
                }
            }
        }
    }

    internal static bool IsPickableWildValleyForage(StardewValley.Object? obj)
    {
        return obj != null
            && obj.IsSpawnedObject
            && obj.isForage()
            && !obj.bigCraftable.Value
            && !obj.questItem.Value
            && obj.heldObject.Value == null
            && !FarmTaskHelper.IsProtectedPlayerObject(obj);
    }

    /// <summary>
    /// v9.0.0 Counts real wild forage lying on <paramref name="loc"/> right now (stops at <paramref name="stopAt"/>) and returns
    /// the first one found, used to pick the bootstrap round map. Allocation-free, never per frame.
    /// </summary>
    internal static int CountPickableValleyForage(GameLocation? loc, int stopAt, out Vector2 firstTile)
    {
        firstTile = Vector2.Zero;
        if (loc?.objects == null)
            return 0;
        int count = 0;
        foreach (var kv in loc.objects.Pairs)
        {
            if (!IsPickableWildValleyForage(kv.Value))
                continue;
            if (count == 0)
                firstTile = kv.Key;
            count++;
            if (count >= stopAt)
                break;
        }
        return count;
    }

    /// <summary>
    /// v9.0.0 Offscreen bootstrap pickup (Host-only, nobody watching the map): moves at most ONE real, existing,
    /// non-player wild forage object from <paramref name="loc"/> into the child's basket (closest to the child).
    /// It is shipped later at its exact sellToStorePrice() - no gold is ever invented.
    /// </summary>
    internal bool TryPickOneForageOffscreen(GrownChildProfile profile, GameLocation loc, Vector2 nearTile)
    {
        if (!Context.IsMainPlayer || profile == null || loc?.objects == null)
            return false;
        profile.ForageBasketIds ??= new List<string>();
        if (profile.ForageBasketIds.Count >= MaxForageBasketItems)
            return false;

        string locName = loc.NameOrUniqueName ?? string.Empty;
        Vector2 bestTile = Vector2.Zero;
        float bestDistSq = float.MaxValue;
        StardewValley.Object? best = null;
        foreach (var kv in loc.objects.Pairs)
        {
            if (!IsPickableWildValleyForage(kv.Value))
                continue;
            if (IsForageTileClaimedByOtherChild(profile.ChildNpcId, locName, kv.Key))
                continue;
            float dSq = Vector2.DistanceSquared(nearTile, kv.Key);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestTile = kv.Key;
                best = kv.Value;
            }
        }
        if (best == null)
            return false;

        string qid = best.QualifiedItemId;
        int quality = Math.Clamp(best.Quality, 0, 4);
        loc.objects.Remove(bestTile);
        NpcActionExecutor.InvalidateWalkabilityTile(loc, bestTile.ToPoint());
        profile.ForageBasketIds.Add($"{qid}|{quality}");
        GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
        return true;
    }

    private bool IsForageTileClaimedByOtherChild(string selfChildNpcId, string locName, Vector2 tile)
    {
        foreach (var kv in _activeForagePicks)
        {
            if (string.Equals(kv.Key, selfChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(kv.Value.LocationName, locName, StringComparison.OrdinalIgnoreCase)
                && kv.Value.ObjectTile == tile)
                return true;
        }
        return false;
    }

    private static Point ResolveRadius1ForageStandTile(GameLocation loc, Point targetPt, NPC npc)
    {
        Point best = targetPt;
        int bestDistSq = int.MaxValue;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                    continue;
                int nx = targetPt.X + dx;
                int ny = targetPt.Y + dy;
                if (!GrownChildMiniFarmService.IsLocationTileStaticPassable(loc, nx, ny, npc, allowFarmGrassAndFlatDirt: true))
                    continue;
                int dSq = (nx - npc.TilePoint.X) * (nx - npc.TilePoint.X) + (ny - npc.TilePoint.Y) * (ny - npc.TilePoint.Y);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = new Point(nx, ny);
                }
            }
        }
        return best;
    }

    /// <summary>
    /// v8.9.9 Ships all real valley forageables physically collected in profile.ForageBasketIds
    /// at their exact Stardew Valley Item.sellToStorePrice() preserving each item's real quality.
    /// </summary>
    public int RecordForageBasketSale(
        GameLocation? farm,
        NPC? npc,
        GrownChildProfile profile,
        Farmer? owner,
        ulong gameTick,
        bool forceBubble)
    {
        if (!Context.IsMainPlayer || profile == null || !IsEconomyEnabled())
            return 0;
        if (profile.ForageBasketIds == null || profile.ForageBasketIds.Count == 0)
            return 0;

        var rawItems = new List<string>(profile.ForageBasketIds);
        profile.ForageBasketIds.Clear();

        int totalEarned = 0;
        var countsByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (string entry in rawItems)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            string[] parts = entry.Split('|');
            string qid = parts[0].Trim();
            int quality = (parts.Length > 1 && int.TryParse(parts[1], out int q)) ? Math.Clamp(q, 0, 4) : 0;

            try
            {
                var sample = ItemRegistry.Create(qid, 1, quality, allowNull: true);
                if (sample == null)
                    continue;
                int unitPrice = Math.Max(0, sample.sellToStorePrice());
                if (unitPrice <= 0)
                    continue;
                totalEarned += unitPrice;
                string disp = sample.DisplayName ?? sample.Name ?? qid;
                countsByName[disp] = countsByName.TryGetValue(disp, out int c) ? c + 1 : 1;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Foraging] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        if (totalEarned <= 0)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return 0;
        }

        string detailText = string.Join(", ", countsByName
            .OrderByDescending(kv => kv.Value)
            .Take(3)
            .Select(kv => $"{kv.Value}x {kv.Key}"));

        profile.SavingsGold += totalEarned;
        profile.TotalGoldEarned += totalEarned;
        EvaluateGrowthStageProgression(profile, announce: true);
        RecordLedgerTransaction(profile, totalEarned, "sale_forage", detailText, notifyParentIfSale: true);

        if (npc != null && farm != null)
        {
            try
            {
                if (Game1.currentLocation == farm)
                {
                    farm.playSound("Ship");
                    farm.playSound("coin");
                }
                npc.doEmote(20);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Foraging] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            if (forceBubble || BubbleBreathingDirector.Instance.CanStartAmbientSpeech(farm, npc, gameTick))
            {
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                string line = I18n.Get("grown_child.economy.sold_forage", new
                {
                    gold = totalEarned.ToString("N0"),
                    savings = profile.SavingsGold.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4200);
                BubbleBreathingDirector.Instance.RecordSpeech(farm, npc, gameTick, 4200, isPrioritySpeech: forceBubble);
            }
        }

        ArmBigCottageUpgradePromptIfEligible();
        return totalEarned;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // B) 6 Progressive Autonomous Purchases (Paid From Child's SavingsGold)
    // ─────────────────────────────────────────────────────────────────────────
}
