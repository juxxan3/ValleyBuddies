using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildHomeDecorService
{
    // ─────────────────────────────────────────────────────────────────────────
    // v9.5.0 Dynamic Layout Plans (Fase 2A, Bloque 1)
    // Root cause fixed: every cottage of the same type got the same fixed coordinates and the universal anchors were
    // unseeded argmax. Each child now owns a persisted plan (A..D) plus a generation counter:
    //   A = legacy proven layout, B = mirror of A, C = alternative ("loft") layout, D = mirror of C.
    // Seed = FNV-1a(childId | themeId | generation). Own xorshift PRNG (never Game1.random), so every client and every
    // reload resolves the same plan. A plan is only committed after a full-house BFS validation; otherwise the next
    // seeded plan is tried and, if none fits, the previous furniture is restored untouched.
    // ─────────────────────────────────────────────────────────────────────────

    private static readonly char[] LayoutPlanIds = { 'A', 'B', 'C', 'D' };

    private readonly record struct DecorLayoutPlan(char Id)
    {
        public bool Mirror => Id is 'B' or 'D';
        public bool Alt => Id is 'C' or 'D';
        public bool IsLegacy => !Mirror && !Alt;
        public static DecorLayoutPlan Legacy => new('A');
    }

    private struct LayoutRng
    {
        private uint _state;

        public LayoutRng(uint seed)
        {
            _state = seed == 0 ? 0x9E3779B9u : seed;
        }

        public uint Next()
        {
            uint x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return x;
        }

        public int NextInt(int maxExclusive) => maxExclusive <= 1 ? 0 : (int)(Next() % (uint)maxExclusive);
    }

    private sealed class LayoutPassResult
    {
        public int Removed;
        public int ReinstalledSteps;
        public int PlacedPieces;
        public readonly List<string> MissedSteps = new();
    }

    private static DecorLayoutPlan ResolveLayoutPlan(GrownChildProfile? profile)
    {
        string raw = profile?.DecorLayoutPlanId ?? string.Empty;
        if (raw.Length > 0)
        {
            char c = char.ToUpperInvariant(raw[0]);
            if (c is >= 'A' and <= 'D')
                return new DecorLayoutPlan(c);
        }
        return DecorLayoutPlan.Legacy;
    }

    private static bool HasAssignedLayoutPlan(GrownChildProfile? profile)
        => !string.IsNullOrWhiteSpace(profile?.DecorLayoutPlanId);

    private static uint ComputeLayoutSeed(GrownChildProfile profile)
    {
        string key = $"{profile.ChildNpcId}|{profile.DecorThemeId}|{profile.DecorLayoutGeneration}";
        uint h = 2166136261u;
        unchecked
        {
            for (int i = 0; i < key.Length; i++)
            {
                h ^= char.ToLowerInvariant(key[i]);
                h *= 16777619u;
            }
        }
        return h == 0 ? 0x9E3779B9u : h;
    }

    /// <summary>Seeded order of the 4 plans; the previous plan goes last so a relayout always changes the house.</summary>
    private static List<char> BuildLayoutPlanOrder(GrownChildProfile profile, char? previousPlan)
    {
        var rng = new LayoutRng(ComputeLayoutSeed(profile));
        var order = new List<char>(LayoutPlanIds);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        if (previousPlan.HasValue && order.Count > 1 && order[0] == previousPlan.Value)
        {
            order.RemoveAt(0);
            order.Add(previousPlan.Value);
        }

        // The proven legacy plan A is the last resort unless the seed picked it first.
        int aIndex = order.IndexOf('A');
        if (aIndex > 0 && aIndex < order.Count - 1 && !(previousPlan.HasValue && previousPlan.Value == 'A'))
        {
            order.RemoveAt(aIndex);
            order.Add('A');
        }
        return order;
    }

    /// <summary>Bounded deterministic tie-break bias for the universal scanner anchors (0 while no plan is assigned).</summary>
    private static int LayoutJitter(VignetteSessionContext ctx, int x, int y, int salt, int amplitude)
    {
        if (!ctx.JitterActive || amplitude <= 0)
            return 0;
        uint h;
        unchecked
        {
            h = ctx.LayoutSeed ^ (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
        }
        return (int)(h % (uint)(amplitude * 2 + 1)) - amplitude;
    }

    private static Vector2[] PlanCandidates(DecorLayoutPlan plan, Vector2[] alternative, Vector2[] legacy)
    {
        if (!plan.Alt || alternative.Length == 0)
            return legacy;
        var merged = new List<Vector2>(alternative.Length + legacy.Length);
        for (int i = 0; i < alternative.Length; i++)
        {
            if (!merged.Contains(alternative[i]))
                merged.Add(alternative[i]);
        }
        for (int i = 0; i < legacy.Length; i++)
        {
            if (!merged.Contains(legacy[i]))
                merged.Add(legacy[i]);
        }
        return merged.ToArray();
    }

    // ── Mirror transform: x' = minX + maxX - x - (w - 1), per room so fixed kitchens/doorways stay where they are ──

    private static bool TryGetPlanMirrorBounds(InteriorLayoutKind kind, int mapWidth, int x, int w, out int minX, out int maxX)
    {
        minX = 0;
        maxX = 0;
        if (kind == InteriorLayoutKind.ShedSingleRoom)
        {
            minX = 1;
            maxX = Math.Max(2, mapWidth - 2);
        }
        else if (kind == InteriorLayoutKind.FarmHouse1MultiRoom)
        {
            // Living room x:7..17 and bedroom x:20..28; the built-in kitchen (x<=6) and dividing wall (18..19) never mirror.
            if (x >= 7 && x + w - 1 <= 17)
            {
                minX = 7;
                maxX = 17;
            }
            else if (x >= 20 && x + w - 1 <= 28)
            {
                minX = 20;
                maxX = 28;
            }
            else
            {
                return false;
            }
        }
        else
        {
            return false;
        }
        return x >= minX && x + w - 1 <= maxX;
    }

    private static int MirrorPlanX(int x, int w, int minX, int maxX) => minX + maxX - x - (w - 1);

    /// <summary>Explicit candidates of a Shed/FarmHouse1 spec transformed by the child's plan (mirror + east/west rotation swap).</summary>
    private static Vector2[] ResolvePlanExplicitCandidates(VignetteSessionContext ctx, string qualifiedId, VignettePieceSpec spec, out int rotations)
    {
        rotations = spec.Rotations;
        var source = spec.ExplicitCandidates;
        if (source == null || source.Length == 0)
            return Array.Empty<Vector2>();
        if (!ctx.UsesPlanCoordinates || !ctx.Plan.Mirror)
            return source;
        if (!TryCreateValidatedFurniture(qualifiedId, spec.Rotations, spec.RequireTv, out var probe, out int tw, out _))
            return source;

        int validRots = Math.Max(1, probe.rotations.Value);
        if (validRots == 4)
        {
            int r = ((spec.Rotations % 4) + 4) % 4;
            if (r == 1)
                rotations = 3;
            else if (r == 3)
                rotations = 1;
        }

        var result = new Vector2[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            int x = (int)source[i].X;
            result[i] = TryGetPlanMirrorBounds(ctx.Blueprint.LayoutKind, ctx.Blueprint.MapWidth, x, tw, out int minX, out int maxX)
                ? new Vector2(MirrorPlanX(x, tw, minX, maxX), source[i].Y)
                : source[i];
        }
        return result;
    }

    /// <summary>Bed spots of the child's plan, tried before the legacy candidates (Shed and FarmHouse1 cottages only).</summary>
    private static void AddPlanBedCandidates(InteriorLayoutKind kind, int mapWidth, bool wantsDouble, DecorLayoutPlan plan, Action<Vector2> add)
    {
        if (plan.IsLegacy || kind is not (InteriorLayoutKind.ShedSingleRoom or InteriorLayoutKind.FarmHouse1MultiRoom))
            return;

        int w = wantsDouble ? 3 : 2;
        var spots = new List<int>(3);
        if (kind == InteriorLayoutKind.FarmHouse1MultiRoom)
        {
            if (plan.Alt)
            {
                spots.Add(20);
                spots.Add(21);
            }
            else
            {
                spots.Add(wantsDouble ? 23 : 24);
                spots.Add(wantsDouble ? 22 : 23);
            }
        }
        else
        {
            int maxX = Math.Max(7, mapWidth - 2);
            if (plan.Alt)
            {
                int centred = Math.Max(1, (1 + maxX + 1 - w) / 2);
                spots.Add(centred);
                spots.Add(centred + 1);
                spots.Add(centred - 1);
            }
            else
            {
                spots.Add(maxX - w + 1);
                spots.Add(maxX - w);
            }
        }

        for (int i = 0; i < spots.Count; i++)
        {
            int x = spots[i];
            if (plan.Mirror && TryGetPlanMirrorBounds(kind, mapWidth, x, w, out int minX, out int maxX))
                x = MirrorPlanX(x, w, minX, maxX);
            if (x >= 1)
                add(new Vector2(x, 4));
        }
    }

    // ── Starter placeholders re-created at the plan's positions (only while their upgrading step is not earned) ──

    private static void RestoreStarterPiecesForPlan(DecoratableLocation decor, GrownChildProfile profile, ISet<string> earnedSteps)
    {
        var bp = GrownChildInteriorGeometryScanner.Scan(decor, profile.ChildNpcId);
        if (!bp.IsValid || bp.LayoutKind is not (InteriorLayoutKind.ShedSingleRoom or InteriorLayoutKind.FarmHouse1MultiRoom))
            return;

        var plan = ResolveLayoutPlan(profile);
        bool isFh1 = bp.LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom;
        BedFurniture? bed = decor.furniture.OfType<BedFurniture>().FirstOrDefault(b => b != null);

        // 1. Rug: Shed living rug (upgraded by step_01) / FarmHouse1 bedside rug at the foot of the bed (upgraded by step_07)
        if (!isFh1 && !earnedSteps.Contains("step_01_living_rug"))
        {
            int maxX = Math.Max(8, bp.MapWidth - 2);
            Vector2 rugTile = plan.Alt ? new Vector2(maxX - 3, 6) : new Vector2(2, 6);
            TryAddPlanStarterPiece(decor, bp, plan, "(F)1742", rugTile, isRug: true, mirror: true);
        }
        else if (isFh1 && bed != null && !earnedSteps.Contains("step_07_bedroom_rug_window"))
        {
            GetFurnitureTileRect(bed, out int bx, out int by, out _, out int bh);
            TryAddPlanStarterPiece(decor, bp, plan, "(F)1742", new Vector2(bx, by + bh), isRug: true, mirror: false);
        }

        // 2. Bedside end table next to the bed's head (upgraded in place by step_03)
        if (bed != null && !earnedSteps.Contains("step_03_bedroom_lamp"))
        {
            GetFurnitureTileRect(bed, out int bx, out int by, out int bw, out _);
            var left = new Vector2(bx - 1, by);
            var right = new Vector2(bx + bw, by);
            bool preferRight = plan.Mirror;
            if (!TryAddPlanStarterPiece(decor, bp, plan, "(F)1391", preferRight ? right : left, isRug: false, mirror: false))
                TryAddPlanStarterPiece(decor, bp, plan, "(F)1391", preferRight ? left : right, isRug: false, mirror: false);
        }

        // 3. Corner plant (upgraded in place by step_06)
        if (!earnedSteps.Contains("step_06_entry_plants"))
        {
            Vector2 plantTile = isFh1 ? new Vector2(17, 4) : new Vector2(1, Math.Clamp(bp.MapHeight - 2, 10, 12));
            TryAddPlanStarterPiece(decor, bp, plan, "(F)1376", plantTile, isRug: false, mirror: true);
        }
    }

    private static bool TryAddPlanStarterPiece(
        DecoratableLocation decor,
        InteriorBlueprintMap bp,
        DecorLayoutPlan plan,
        string qualifiedId,
        Vector2 legacyTile,
        bool isRug,
        bool mirror)
    {
        if (ItemRegistry.Create(qualifiedId, allowNull: true) is not Furniture probe)
            return false;
        int tw = Math.Max(1, Math.Max(probe.getTilesWide(), probe.boundingBox.Width / 64));
        int th = Math.Max(1, Math.Max(probe.getTilesHigh(), probe.boundingBox.Height / 64));

        int tx = (int)legacyTile.X;
        int ty = (int)legacyTile.Y;
        if (mirror && plan.Mirror && TryGetPlanMirrorBounds(bp.LayoutKind, bp.MapWidth, tx, tw, out int minX, out int maxX))
            tx = MirrorPlanX(tx, tw, minX, maxX);
        if (tx < 1 || ty < 1 || tx + tw > bp.MapWidth - 1 || ty + th > bp.MapHeight - 1)
            return false;

        bool isFh1 = bp.LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom;
        if (isFh1 && IsTileInvalidInFarmHouse1(decor, tx, ty, tw, th, bp.MapWidth, bp.MapHeight, isWall: false))
            return false;
        if (!isRug)
        {
            if (isFh1 && BlocksFarmHouse1Walkways(tx, ty, tw, th, bp.ExitTile))
                return false;
            if (!isFh1 && BlocksExitCorridor(tx, ty, tw, th, bp.ExitTile))
                return false;
            for (int dx = 0; dx < tw; dx++)
            {
                for (int dy = 0; dy < th; dy++)
                {
                    var p = new Point(tx + dx, ty + dy);
                    if (!bp.ReachableFloor.Contains(p) || bp.PlayerProtectedTiles.Contains(p))
                        return false;
                    if (bp.SacredTiles.Contains(p) && !(tw == 1 && th == 1 && IsValidBedsideHeadTile(decor, p)))
                        return false;
                }
            }
        }

        Rectangle pixelProbe = new(tx * 64, ty * 64, tw * 64, th * 64);
        if (bp.IntersectsPlayerProtectedFloor(pixelProbe))
            return false;
        if (!IsFloorRectClear(decor, tx, ty, tw, th, pixelProbe, isPlacingRug: isRug))
            return false;

        return GrownChildBuildingCatalogService.TryAddStarterFurniture(decor, qualifiedId, new Vector2(tx, ty), insertAtZero: isRug) != null;
    }

    private static void GetFurnitureTileRect(Furniture f, out int tx, out int ty, out int tw, out int th)
    {
        tx = (int)f.TileLocation.X;
        ty = (int)f.TileLocation.Y;
        tw = Math.Max(1, Math.Max(f.getTilesWide(), f.boundingBox.Width / 64));
        th = Math.Max(1, Math.Max(f.getTilesHigh(), f.boundingBox.Height / 64));
    }

    // ── Full-house BFS validator (entry -> doors/warps, bed apron, kitchen/fridge, player chests & machines) ──

    /// <summary>
    /// Evaluates every reachability target of the house on its CURRENT furniture: each unblocked SacredTile (entry apron,
    /// warps/doors, kitchen and fridge fronts, bed aprons, player chest fronts), every bed's side, and the front of every
    /// object (player chests, machines, the child's indoor pots). Key -> reachable from the entry.
    /// </summary>
    private static Dictionary<string, bool> EvaluateLayoutTargets(GameLocation homeLoc, string childNpcId)
    {
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        var bp = GrownChildInteriorGeometryScanner.Scan(homeLoc, childNpcId);
        if (!bp.IsValid)
        {
            result["blueprint"] = false;
            return result;
        }

        var blocked = new HashSet<Point>();
        if (homeLoc.furniture != null)
        {
            for (int i = 0; i < homeLoc.furniture.Count; i++)
            {
                var f = homeLoc.furniture[i];
                if (f == null)
                    continue;
                int ft = f.furniture_type.Value;
                if (ft is Furniture.rug or Furniture.painting or Furniture.window or Furniture.sconce)
                    continue;
                GetFurnitureTileRect(f, out int tx, out int ty, out int tw, out int th);
                for (int dx = 0; dx < tw; dx++)
                {
                    for (int dy = 0; dy < th; dy++)
                        blocked.Add(new Point(tx + dx, ty + dy));
                }
            }
        }
        if (homeLoc.objects != null)
        {
            foreach (var kv in homeLoc.objects.Pairs)
            {
                if (kv.Value != null)
                    blocked.Add(kv.Key.ToPoint());
            }
        }

        Point seed = bp.EntrySeedTile;
        if (!bp.ReachableFloor.Contains(seed) || blocked.Contains(seed))
        {
            int bestSq = int.MaxValue;
            bool any = false;
            foreach (Point p in bp.ReachableFloor)
            {
                if (blocked.Contains(p))
                    continue;
                int dx = p.X - bp.ExitTile.X;
                int dy = p.Y - bp.ExitTile.Y;
                int dSq = dx * dx + dy * dy;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    seed = p;
                    any = true;
                }
            }
            if (!any)
            {
                result["entry"] = false;
                return result;
            }
        }

        var reach = new HashSet<Point> { seed };
        var queue = new Queue<Point>();
        queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            Point cur = queue.Dequeue();
            for (int i = 0; i < ExistingCardinalOffsets.Length; i++)
            {
                Point next = new(cur.X + ExistingCardinalOffsets[i].X, cur.Y + ExistingCardinalOffsets[i].Y);
                if (reach.Contains(next) || blocked.Contains(next) || !bp.ReachableFloor.Contains(next))
                    continue;
                reach.Add(next);
                queue.Enqueue(next);
            }
        }
        result["entry"] = true;

        foreach (Point s in bp.SacredTiles)
        {
            if (!bp.ReachableFloor.Contains(s) || blocked.Contains(s))
                continue;
            result[$"s:{s.X},{s.Y}"] = reach.Contains(s);
        }

        bool anyBed = false;
        bool bedsReachable = true;
        if (homeLoc.furniture != null)
        {
            for (int i = 0; i < homeLoc.furniture.Count; i++)
            {
                var f = homeLoc.furniture[i];
                if (f == null)
                    continue;
                bool isBed = f is BedFurniture;
                bool isPlayerStorage = f is StorageFurniture && !IsModOwnedDecor(f, childNpcId);
                if (!isBed && !isPlayerStorage)
                    continue;
                GetFurnitureTileRect(f, out int tx, out int ty, out int tw, out int th);
                bool sideReachable = IsAnyRectNeighbourReachable(reach, tx, ty, tw, th);
                if (isBed)
                {
                    anyBed = true;
                    bedsReachable &= sideReachable;
                }
                else
                {
                    result[$"pf:{tx},{ty}"] = sideReachable;
                }
            }
        }
        result["bed_present"] = anyBed;
        if (anyBed)
            result["beds_reachable"] = bedsReachable;

        if (homeLoc.objects != null)
        {
            foreach (var kv in homeLoc.objects.Pairs)
            {
                if (kv.Value == null)
                    continue;
                Point t = kv.Key.ToPoint();
                result[$"o:{t.X},{t.Y}"] = IsAnyRectNeighbourReachable(reach, t.X, t.Y, 1, 1);
            }
        }

        return result;
    }

    private static bool IsAnyRectNeighbourReachable(HashSet<Point> reach, int tx, int ty, int tw, int th)
    {
        for (int dx = 0; dx < tw; dx++)
        {
            if (reach.Contains(new Point(tx + dx, ty - 1)) || reach.Contains(new Point(tx + dx, ty + th)))
                return true;
        }
        for (int dy = 0; dy < th; dy++)
        {
            if (reach.Contains(new Point(tx - 1, ty + dy)) || reach.Contains(new Point(tx + tw, ty + dy)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// A new layout is accepted only if every target it exposes is reachable, except targets that were ALREADY unreachable
    /// before the relayout (a pocket the player built themselves is never blamed on the plan).
    /// </summary>
    private static bool AreLayoutTargetsPreserved(Dictionary<string, bool> baseline, Dictionary<string, bool> after, out string failedKey)
    {
        failedKey = string.Empty;
        foreach (var kv in after)
        {
            if (kv.Value)
                continue;
            if (baseline.TryGetValue(kv.Key, out bool wasOk) && !wasOk)
                continue;
            failedKey = kv.Key;
            return false;
        }

        string[] mustSurvive = { "entry", "bed_present" };
        for (int i = 0; i < mustSurvive.Length; i++)
        {
            string key = mustSurvive[i];
            if (baseline.TryGetValue(key, out bool before) && before && (!after.TryGetValue(key, out bool now) || !now))
            {
                failedKey = key;
                return false;
            }
        }
        return true;
    }

    private static void RestoreFurnitureSnapshot(GameLocation homeLoc, List<Furniture> snapshot)
    {
        var snapSet = new HashSet<Furniture>(snapshot, ReferenceEqualityComparer.Instance);
        var added = homeLoc.furniture.Where(f => f != null && !snapSet.Contains(f)).ToList();
        for (int i = 0; i < added.Count; i++)
            homeLoc.furniture.Remove(added[i]);

        var current = new HashSet<Furniture>(homeLoc.furniture, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < snapshot.Count; i++)
        {
            if (!current.Contains(snapshot[i]))
                homeLoc.furniture.Add(snapshot[i]);
        }
    }

    /// <summary>
    /// One layout pass with the profile's current plan: remove only this child's mod decor (player items rescued), place
    /// the themed bed at the plan's spot, re-create the starter placeholders still needed, and replay every earned step.
    /// </summary>
    private static LayoutPassResult RunLayoutPass(
        GameLocation homeLoc,
        GrownChildProfile profile,
        GrownChildDecorTheme palette,
        bool isExistingHouse,
        bool isBig,
        HashSet<string> wantedSteps)
    {
        var pass = new LayoutPassResult
        {
            Removed = ClearAllModDecorForQa(homeLoc, profile, out _)
        };

        EnsureThemedBedInHome(homeLoc, profile, palette, isExistingHouse, isFh1Hint: null, preferredBedTile: null);
        if (!isExistingHouse && homeLoc is DecoratableLocation decor)
            RestoreStarterPiecesForPlan(decor, profile, wantedSteps);

        foreach (var step in DecorSteps)
        {
            if (!wantedSteps.Contains(step.StepId))
                continue;
            if (step.RequiresBigCottage && !isBig)
                continue;
            var furnitureBefore = new HashSet<Furniture>(homeLoc.furniture, ReferenceEqualityComparer.Instance);
            var outcome = TryInstallDecorStepViaVignettes(homeLoc, profile, palette, step.StepId, isExistingHouse, isBig);
            bool tvMissing = string.Equals(step.StepId, "step_08_living_tv", StringComparison.OrdinalIgnoreCase)
                && !homeLoc.furniture.Any(f => f is TV && !furnitureBefore.Contains(f));
            if (outcome.RequiredExpected <= 0 || outcome.RequiredPlaced < outcome.RequiredExpected || outcome.PlacedCount <= 0 || tvMissing)
            {
                RollbackPartialDecorStep(homeLoc, furnitureBefore);
                pass.MissedSteps.Add(step.StepId);
            }
            else
            {
                pass.ReinstalledSteps++;
                pass.PlacedPieces += outcome.PlacedCount;
            }
        }
        return pass;
    }

    private static int CountEligibleEarnedSteps(HashSet<string> wantedSteps, bool isBig)
    {
        int count = 0;
        foreach (var step in DecorSteps)
        {
            if (wantedSteps.Contains(step.StepId) && (!step.RequiresBigCottage || isBig))
                count++;
        }
        return count;
    }
}
