using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildHomeDecorService
{
    // ─────────────────────────────────────────────────────────────────────────
    // v9.4.0 Phase 2B — Unified Claude-Style Atomic Vignette Composer
    // Works universally across ChildCottage (Maps/Shed 13x14), BigChildCottage
    // (Maps/FarmHouse1 30x12), relocated cottages, IslandFarmHouse, and ANY
    // modded/custom interior (DecoratableLocation or generic GameLocation).
    // ─────────────────────────────────────────────────────────────────────────

    private enum VignetteAnchorKind
    {
        ExplicitCandidates = 0,
        RoomRugCenter = 1,
        EntryWelcomeMat = 2,
        LivingCouchAnchored = 3,
        LivingCoffeeTableAnchored = 4,
        LivingArmchairAnchored = 5,
        RoomNorthWallFloor = 6,
        BedsideTableOrLamp = 7,
        BedFootRug = 8,
        DiningSetAnchor = 9,
        RoomWallSpan = 10,
        CornerPlantSlot = 11,
        CornerOrSideFloor = 12,
        FocalFloorPiece = 13
    }

    private sealed record VignettePieceSpec(
        string QualifiedId,
        VignetteAnchorKind Anchor,
        InteriorRoomRole TargetRole = InteriorRoomRole.LivingRoom,
        Vector2[]? ExplicitCandidates = null,
        int Rotations = 0,
        bool IsWallItem = false,
        bool IsRug = false,
        bool IsPlant = false,
        bool IsRequired = true,
        bool AllowDuplicatePair = false,
        bool RequireTv = false,
        string? HeldObjectQualifiedId = null,
        string? FallbackQualifiedId = null);

    private sealed class VignetteStepOutcome
    {
        public int PlacedCount;
        public int RequiredExpected;
        public int RequiredPlaced;
        public readonly List<string> PlacedLog = new();
    }

    private sealed record VignetteSessionContext(
        GameLocation HomeLoc,
        GrownChildProfile Profile,
        GrownChildDecorTheme Theme,
        CareerSignatureSet Career,
        InteriorBlueprintMap Blueprint,
        bool IsExistingHouse,
        bool IsBigLayout,
        HashSet<Point> LiveWalkableFloor,
        DecorLayoutPlan Plan,
        uint LayoutSeed,
        bool JitterActive)
    {
        public int MaxPlantsAllowed => Blueprint.LayoutKind == InteriorLayoutKind.ShedSingleRoom ? 2 : 3;

        /// <summary>v9.5.0: plan coordinates (mirror/alternative) only apply to the mod's own Shed / FarmHouse1 cottages.</summary>
        public bool UsesPlanCoordinates => !IsExistingHouse
            && Blueprint.LayoutKind is InteriorLayoutKind.ShedSingleRoom or InteriorLayoutKind.FarmHouse1MultiRoom;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Entry Point Used by TryInstallNextDecorStepInternal & Reinstall
    // ─────────────────────────────────────────────────────────────────────────

    private static VignetteStepOutcome TryInstallDecorStepViaVignettes(
        GameLocation homeLoc,
        GrownChildProfile profile,
        GrownChildDecorTheme theme,
        string stepId,
        bool isExistingHouse,
        bool isBigLayout,
        int maxPieces = int.MaxValue)
    {
        var outcome = new VignetteStepOutcome();
        if (homeLoc == null || profile == null || theme == null || string.IsNullOrWhiteSpace(stepId))
            return outcome;

        var blueprint = GrownChildInteriorGeometryScanner.Scan(homeLoc, profile.ChildNpcId);
        if (!blueprint.IsValid || blueprint.ReachableFloor.Count < 8)
            return outcome;

        var career = GrownChildDecorThemes.GetCareerSignature(profile);
        var liveWalkable = BuildLiveWalkableFloor(homeLoc, blueprint);

        var ctx = new VignetteSessionContext(
            HomeLoc: homeLoc,
            Profile: profile,
            Theme: theme,
            Career: career,
            Blueprint: blueprint,
            IsExistingHouse: isExistingHouse,
            IsBigLayout: isBigLayout,
            LiveWalkableFloor: liveWalkable,
            Plan: ResolveLayoutPlan(profile),
            LayoutSeed: ComputeLayoutSeed(profile),
            JitterActive: HasAssignedLayoutPlan(profile));

        // Route by real scanned interior kind (covers Shed, FarmHouse1, relocated cottages, IslandFarmHouse & all mod maps)
        List<VignettePieceSpec> specs = blueprint.LayoutKind switch
        {
            InteriorLayoutKind.FarmHouse1MultiRoom when !isExistingHouse => BuildFarmHouse1VignetteSpecs(stepId, theme, career, ctx.Plan),
            InteriorLayoutKind.ShedSingleRoom when !isExistingHouse => BuildShedVignetteSpecs(stepId, theme, career, blueprint, isBigLayout, ctx.Plan),
            _ => BuildUniversalScannerVignetteSpecs(stepId, theme, career, blueprint, isBigLayout)
        };

        if (specs.Count == 0)
            return outcome;

        // Special atomic multi-piece dining vignette for universal scanner houses (Table + Rug + 2 Facing Chairs)
        if (string.Equals(stepId, "step_10_dining_set", StringComparison.OrdinalIgnoreCase)
            && specs.Count == 1
            && specs[0].Anchor == VignetteAnchorKind.DiningSetAnchor)
        {
            TryPlaceUniversalDiningVignette(ctx, outcome, maxPieces);
            return outcome;
        }

        // Count required pieces up front
        for (int i = 0; i < specs.Count; i++)
        {
            if (specs[i].IsRequired)
                outcome.RequiredExpected++;
        }

        for (int i = 0; i < specs.Count; i++)
        {
            if (outcome.PlacedCount >= maxPieces)
                break;

            var spec = specs[i];
            if (TryPlaceVignettePiece(ctx, spec, out Vector2 placedTile, out string usedId))
            {
                outcome.PlacedCount++;
                if (spec.IsRequired)
                    outcome.RequiredPlaced++;
                outcome.PlacedLog.Add($"{usedId}@({placedTile.X},{placedTile.Y})");
            }
            else if (spec.IsRequired)
            {
                // Fail fast inside atomic step (caller rolls back partial pieces cleanly)
                break;
            }
        }

        return outcome;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. FarmHouse1MultiRoom Vignettes (BigChildCottage 30x12 — Claude Zoned Plan)
    //    North wall: Bookcase(7..8) | gap(9..10) | Fireplace(11..12) | gap(13) | TV(14..16)
    //    Living Pit: Large Rug(11,6) + CoffeeTable(12,6) + Couch facing N(11,8) + Armchair facing W(15,6)
    //    Kitchen:    DiningRug(2,7) + DiningTable(3,7)+CareerHeld + Chair E(2,7) + Chair W(5,7)
    //    Bedroom:    Themed Bed(23..25,4) + LampEndTable(22,4) + Dresser(20,4) + BedRug(23,7)
    // ─────────────────────────────────────────────────────────────────────────

    private static List<VignettePieceSpec> BuildFarmHouse1VignetteSpecs(
        string stepId,
        GrownChildDecorTheme t,
        CareerSignatureSet career,
        DecorLayoutPlan plan)
    {
        // v9.5.0: plans C/D move the bed to the bedroom's west wall (20..22,4), swap TV <-> bookcase in the living room
        // and push the dresser east; plans B/D are mirrored per room at placement time (kitchen never mirrors).
        var list = new List<VignettePieceSpec>(5);

        switch (stepId)
        {
            case "step_01_living_rug":
                // Large living rug centered in front of hearth (5x4 Modern Rug shifts up 1 row to y=5..8)
                bool isTallLargeRug = string.Equals(t.LivingRugLargeId, "(F)2875", StringComparison.OrdinalIgnoreCase);
                Vector2[] rugTiles = isTallLargeRug
                    ? new[] { new Vector2(11, 5), new Vector2(12, 5), new Vector2(11, 6), new Vector2(12, 6) }
                    : new[] { new Vector2(11, 6), new Vector2(12, 6), new Vector2(11, 5), new Vector2(12, 5) };
                list.Add(new VignettePieceSpec(
                    t.ResolveLivingRugId(preferLarge: true),
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: rugTiles,
                    IsRug: true,
                    FallbackQualifiedId: t.LivingRugCompactId));
                list.Add(new VignettePieceSpec(
                    t.EntryMatId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(8, 10), new Vector2(9, 10), new Vector2(8, 9) },
                    IsRug: true,
                    IsRequired: false));
                break;

            case "step_02_living_couch":
                // Couch (3x1) facing NORTH (Rotations=2) at south edge of living rug facing the coffee table & fireplace!
                list.Add(new VignettePieceSpec(
                    t.CouchId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(11, 8), new Vector2(12, 8), new Vector2(11, 9), new Vector2(11, 4) },
                    Rotations: 2));
                break;

            case "step_03_bedroom_lamp":
                // Built-in glowing LampEndTable beside bed (upgrades plain starter EndTable cleanly) + distant floor lamp
                list.Add(new VignettePieceSpec(
                    t.LampEndTableId,
                    VignetteAnchorKind.BedsideTableOrLamp,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(22, 4), new Vector2(23, 4) },
                        new[] { new Vector2(22, 4), new Vector2(26, 4), new Vector2(21, 4) }),
                    FallbackQualifiedId: t.EndTableId));
                list.Add(new VignettePieceSpec(
                    t.Lamp1Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(17, 6), new Vector2(17, 5), new Vector2(28, 6), new Vector2(20, 6) }));
                break;

            case "step_04_wall_art":
                // Painting1 on clear Living Room column pair (9..10) + spaced Wall Sconce on clear gap column 13
                // (never behind bookcase 7..8, fireplace 11..12 or BigTV 14..16; A1).
                list.Add(new VignettePieceSpec(
                    t.Painting1Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(9, 1), new Vector2(10, 1), new Vector2(12, 1), new Vector2(8, 1) },
                    IsWallItem: true));
                list.Add(new VignettePieceSpec(
                    t.WallSconceId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(13, 1), new Vector2(17, 1), new Vector2(8, 1) },
                    IsWallItem: true,
                    IsRequired: false));
                break;

            case "step_05_hobby_bookcase":
                // Left Living Room wall bookcase (x:7..8, y:4) with 2-tile breathing sightline from door before hearth
                list.Add(new VignettePieceSpec(
                    t.Bookcase1Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(15, 4), new Vector2(14, 4) },
                        new[] { new Vector2(7, 4), new Vector2(8, 4), new Vector2(20, 4) })));
                break;

            case "step_06_entry_plants":
                // Strictly corner-anchored plants (Living NE corner upgrades starter plant in-place; Bedroom SE/NE corners)
                list.Add(new VignettePieceSpec(
                    t.Plant1Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(17, 4), new Vector2(7, 10), new Vector2(28, 10) },
                    IsPlant: true));
                list.Add(new VignettePieceSpec(
                    t.Plant2Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(28, 10), new Vector2(28, 4), new Vector2(17, 4) },
                    IsPlant: true,
                    IsRequired: false));
                break;

            case "step_07_bedroom_rug_window":
                list.Add(new VignettePieceSpec(
                    t.BedroomRugId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(20, 7), new Vector2(21, 7) },
                        new[] { new Vector2(23, 7), new Vector2(24, 7), new Vector2(22, 7) }),
                    IsRug: true));
                list.Add(new VignettePieceSpec(
                    t.WindowId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(24, 1), new Vector2(23, 1), new Vector2(25, 1), new Vector2(26, 1) },
                    IsWallItem: true));
                break;

            case "step_08_living_tv":
                // Big TV flanking right of centered Fireplace (x:14..16 or 15..17, y:4)
                list.Add(new VignettePieceSpec(
                    t.BigTvId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(7, 4), new Vector2(8, 4) },
                        new[] { new Vector2(14, 4), new Vector2(15, 4), new Vector2(13, 4), new Vector2(7, 4) }),
                    RequireTv: true,
                    FallbackQualifiedId: t.StarterTvId));
                break;

            case "step_09_living_table_chair":
                // Unique themed Coffee/Tea Table centered on living rug with heldObject + perpendicular Armchair facing West (rot=3)
                list.Add(new VignettePieceSpec(
                    t.CoffeeTableId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(12, 6), new Vector2(11, 6), new Vector2(13, 6) },
                    HeldObjectQualifiedId: t.TableHeldItem1));
                list.Add(new VignettePieceSpec(
                    t.ArmchairId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(15, 6), new Vector2(15, 7), new Vector2(16, 6), new Vector2(16, 7) },
                    Rotations: 3));
                break;

            case "step_10_dining_set":
                // Kitchen/Dining Left Wing: symmetric 4x3 dining rug covering (2..5) under table & chairs + table + 2 facing chairs
                list.Add(new VignettePieceSpec(
                    string.IsNullOrWhiteSpace(t.DiningRugLargeId) ? t.DiningRugId : t.DiningRugLargeId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Kitchen,
                    ExplicitCandidates: new[] { new Vector2(2, 6), new Vector2(2, 7), new Vector2(3, 6) },
                    IsRug: true,
                    FallbackQualifiedId: t.DiningRugId));
                list.Add(new VignettePieceSpec(
                    t.DiningTableId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Kitchen,
                    ExplicitCandidates: new[] { new Vector2(3, 7), new Vector2(4, 7), new Vector2(3, 6) },
                    HeldObjectQualifiedId: career.TableHeldPropId));
                list.Add(new VignettePieceSpec(
                    t.ChairId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Kitchen,
                    ExplicitCandidates: new[] { new Vector2(2, 7), new Vector2(2, 8) },
                    Rotations: 1,
                    AllowDuplicatePair: true));
                list.Add(new VignettePieceSpec(
                    t.ChairId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Kitchen,
                    ExplicitCandidates: new[] { new Vector2(5, 7), new Vector2(5, 8) },
                    Rotations: 3,
                    AllowDuplicatePair: true));
                break;

            case "step_11_fireplace":
                // Centered Living Room hearth (x:11..12, y:4) directly across from Coffee Table & North-facing Couch!
                list.Add(new VignettePieceSpec(
                    t.FireplaceId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(11, 4), new Vector2(10, 4), new Vector2(9, 4), new Vector2(12, 4) }));
                break;

            case "step_12_study_nook":
                // Authentic Claude Bedroom: Dresser on north wall + Bookcase2 + EndTable with lived-in heldObject (TableHeldItem2)
                // + real hero CentrepieceId on the bedroom south wall row (fallback cleanly to AccentId).
                list.Add(new VignettePieceSpec(
                    t.DresserId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(25, 4), new Vector2(26, 4) },
                        new[] { new Vector2(20, 4), new Vector2(26, 4), new Vector2(27, 4) })));
                list.Add(new VignettePieceSpec(
                    t.EndTableId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(28, 7), new Vector2(27, 8), new Vector2(20, 7), new Vector2(28, 6) },
                    HeldObjectQualifiedId: t.TableHeldItem2));
                list.Add(new VignettePieceSpec(
                    t.Bookcase2Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(27, 4) },
                        new[] { new Vector2(27, 4), new Vector2(26, 4), new Vector2(20, 6) }),
                    IsRequired: false));
                list.Add(new VignettePieceSpec(
                    t.CentrepieceId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(25, 10), new Vector2(24, 10), new Vector2(26, 10), new Vector2(27, 10) },
                    FallbackQualifiedId: t.AccentId));
                break;

            case "step_13_wall_gallery":
                // Rhythm across north wall: Living Window + Bedroom Painting2 + Career Wall Signature Prop (bonus).
                // C3: AllowDuplicatePair on the 2nd window (living col 17, or bedroom col 26 for tall-plant themes).
                list.Add(new VignettePieceSpec(
                    t.WindowId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(17, 1), new Vector2(13, 1), new Vector2(10, 1), new Vector2(26, 1), new Vector2(23, 1) },
                    IsWallItem: true,
                    AllowDuplicatePair: true));
                list.Add(new VignettePieceSpec(
                    t.Painting2Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(25, 1), new Vector2(26, 1), new Vector2(21, 1), new Vector2(22, 1) },
                    IsWallItem: true));
                list.Add(new VignettePieceSpec(
                    career.WallPropId,
                    VignetteAnchorKind.RoomWallSpan,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(20, 1), new Vector2(26, 1), new Vector2(21, 1), new Vector2(22, 1) },
                    IsWallItem: true,
                    IsRequired: false,
                    FallbackQualifiedId: career.WallPropFallbackId));
                break;

            case "step_14_cozy_finishing":
                // Career Floor Signature Prop + Warm Secondary Lamp (Manhattan >= 3) + 3rd Corner Plant (explicit corners only)
                // + AccentId finishing touch (optional, placed last so career/tables are never starved).
                list.Add(new VignettePieceSpec(
                    career.FloorPropId,
                    VignetteAnchorKind.FocalFloorPiece,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(20, 6), new Vector2(16, 4), new Vector2(26, 7), new Vector2(6, 9) },
                    FallbackQualifiedId: career.FloorPropFallbackId));
                list.Add(new VignettePieceSpec(
                    t.Lamp2Id,
                    VignetteAnchorKind.CornerOrSideFloor,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(28, 8), new Vector2(20, 10), new Vector2(6, 10), new Vector2(17, 7) }));
                list.Add(new VignettePieceSpec(
                    t.Plant3Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(20, 10), new Vector2(28, 4), new Vector2(17, 4), new Vector2(28, 10) },
                    IsPlant: true,
                    IsRequired: false));
                list.Add(new VignettePieceSpec(
                    t.AccentId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(26, 8), new Vector2(26, 9), new Vector2(28, 6), new Vector2(22, 9), new Vector2(21, 10) },
                    IsRequired: false));
                break;
        }

        return list;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. ShedSingleRoom Vignettes (ChildCottage 13x14 — Claude FerrymanHouse Plan)
    //    Alcove (NE):  Bed(10..11,4..6) + LampEndTable(9,4) + BedRug(9..10,7..8)
    //    Living (W):   Bookcase(1..2,4) + StarterTV(4..5,4) + CompactRug(2..4,6..7)
    //                  + EndTable+Cup(1,7) + Couch facing N(2..4,8)
    //    Entry & Ends: EntryMat(5..6,11) + SW Plant(1,12) + SE Corner Plant/Lamp(11,12)
    //    v9.5.0 plan C ("loft"): Bed centred on the north wall (5..6/5..7,4) with bedside tables on both sides + BedRug at
    //    its foot, living corner moved EAST (TV 9..10,4 + Rug 8,6 + Couch facing N 8..10,8 + end tables 7/11,8), career
    //    prop in the freed west side. Plans B/D mirror A/C across the door axis at placement time.
    // ─────────────────────────────────────────────────────────────────────────

    private static List<VignettePieceSpec> BuildShedVignetteSpecs(
        string stepId,
        GrownChildDecorTheme t,
        CareerSignatureSet career,
        InteriorBlueprintMap bp,
        bool isBig,
        DecorLayoutPlan plan)
    {
        int maxX = Math.Max(8, bp.MapWidth - 2);
        int maxY = Math.Max(9, bp.MapHeight - 2); // In Shed 13x14, walkable bottom row is y=12 (mapH - 2)
        int doorX = bp.ExitTile != Point.Zero ? bp.ExitTile.X : bp.MapWidth / 2;
        int loftBedX = Math.Max(1, (maxX + 2 - 2) / 2); // single bed centred on the north wall (x:5..6 in a 13-wide Shed)

        var list = new List<VignettePieceSpec>(4);

        switch (stepId)
        {
            case "step_01_living_rug":
                list.Add(new VignettePieceSpec(
                    t.ResolveLivingRugId(preferLarge: false),
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(maxX - 3, 6), new Vector2(maxX - 4, 6) },
                        new[] { new Vector2(2, 6), new Vector2(3, 6), new Vector2(2, 5) }),
                    IsRug: true));
                list.Add(new VignettePieceSpec(
                    t.EntryMatId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.EntryZone,
                    ExplicitCandidates: new[] { new Vector2(Math.Max(1, doorX - 1), maxY - 1), new Vector2(Math.Max(1, doorX - 1), maxY) },
                    IsRug: true,
                    IsRequired: false));
                break;

            case "step_02_living_couch":
                // Couch facing NORTH (rot=2) across living rug toward north-wall TV + cozy side table with heldObject
                list.Add(new VignettePieceSpec(
                    t.CouchId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(maxX - 3, 8), new Vector2(maxX - 3, 9) },
                        new[] { new Vector2(2, 8), new Vector2(1, 8), new Vector2(2, 9) }),
                    Rotations: 2));
                list.Add(new VignettePieceSpec(
                    t.EndTableId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(maxX, 8), new Vector2(maxX, 7) },
                        new[] { new Vector2(1, 7), new Vector2(1, 6), new Vector2(5, 7) }),
                    HeldObjectQualifiedId: t.TableHeldItem1,
                    IsRequired: false));
                // v9.4.0 Phase 2B.5 (A2): real secondary table (IsTable() == true) carrying TableHeldItem2
                list.Add(new VignettePieceSpec(
                    t.EndTableId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(maxX - 4, 8), new Vector2(maxX, 9) },
                        new[] { new Vector2(5, 8), new Vector2(1, 6), new Vector2(5, 9) }),
                    HeldObjectQualifiedId: t.TableHeldItem2,
                    IsRequired: false,
                    AllowDuplicatePair: true));
                break;

            case "step_08_living_tv":
                // TV on clear north-wall columns 3..4, leaving 6..7 free for the 2x2 indoor-pot greenhouse nook
                list.Add(new VignettePieceSpec(
                    isBig ? t.BigTvId : t.StarterTvId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(maxX - 2, 4), new Vector2(maxX - 3, 4) },
                        new[] { new Vector2(3, 4), new Vector2(4, 4), new Vector2(5, 4), new Vector2(2, 4), new Vector2(6, 4), new Vector2(7, 4) }),
                    RequireTv: true,
                    FallbackQualifiedId: t.StarterTvId));
                break;

            case "step_03_bedroom_lamp":
                // Built-in glowing LampEndTable beside Bed (upgrades plain starter EndTable) + cozy BedRug + corner standing lamp
                list.Add(new VignettePieceSpec(
                    t.LampEndTableId,
                    VignetteAnchorKind.BedsideTableOrLamp,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(loftBedX - 1, 4), new Vector2(loftBedX + 2, 4), new Vector2(loftBedX + 3, 4) },
                        new[] { new Vector2(maxX - 2, 4), new Vector2(maxX - 3, 4), new Vector2(maxX, 7) }),
                    FallbackQualifiedId: t.EndTableId));
                list.Add(new VignettePieceSpec(
                    t.Lamp1Id,
                    VignetteAnchorKind.CornerOrSideFloor,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(1, 9), new Vector2(maxX, 8), new Vector2(maxX, 9), new Vector2(1, 6) }));
                list.Add(new VignettePieceSpec(
                    t.BedroomRugId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(loftBedX, 7), new Vector2(loftBedX - 1, 7) },
                        new[] { new Vector2(maxX - 2, 7), new Vector2(maxX - 3, 7) }),
                    IsRug: true,
                    IsRequired: false));
                break;

            case "step_04_wall_art":
                // Balanced north wall art (clear of TV/bookcase columns) + warm wall sconce (spaced >= 3 from window at x=7)
                list.Add(new VignettePieceSpec(
                    t.Painting1Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(2, 1), new Vector2(3, 1) },
                        new[] { new Vector2(3, 1), new Vector2(8, 1), new Vector2(9, 1), new Vector2(6, 1), new Vector2(10, 1) }),
                    IsWallItem: true));
                list.Add(new VignettePieceSpec(
                    t.WallSconceId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.Bedroom,
                    ExplicitCandidates: new[] { new Vector2(10, 1), new Vector2(9, 1), new Vector2(5, 1) },
                    IsWallItem: true,
                    IsRequired: false));
                break;

            case "step_05_hobby_bookcase":
                // West corner bookcase (1..2, 4) + career floor prop tidy mid-room / side spot (never blocking nook columns 6..7)
                list.Add(new VignettePieceSpec(
                    t.Bookcase1Id,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(1, 4), new Vector2(6, 4), new Vector2(7, 4) }));
                list.Add(new VignettePieceSpec(
                    career.FloorPropId,
                    VignetteAnchorKind.ExplicitCandidates,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: PlanCandidates(plan,
                        new[] { new Vector2(2, 7), new Vector2(3, 9), new Vector2(2, 10) },
                        new[] { new Vector2(8, 6), new Vector2(7, 9), new Vector2(8, 10) }),
                    FallbackQualifiedId: career.FloorPropFallbackId,
                    IsRequired: false));
                break;

            case "step_06_entry_plants":
                // Strictly corner-anchored (SW corner upgrades starter plant in-place; far SE corner optional if IndoorPots live there)
                list.Add(new VignettePieceSpec(
                    t.Plant1Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(1, maxY), new Vector2(1, maxY - 1), new Vector2(maxX, maxY) },
                    IsPlant: true));
                list.Add(new VignettePieceSpec(
                    t.Plant2Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.LivingRoom,
                    ExplicitCandidates: new[] { new Vector2(maxX, maxY), new Vector2(maxX, maxY - 1), new Vector2(1, maxY) },
                    IsPlant: true,
                    IsRequired: false));
                break;

            // Legacy Shed2 (steps 07..14) delegates cleanly to universal scanner specs
            default:
                return BuildUniversalScannerVignetteSpecs(stepId, t, career, bp, isBig);
        }

        return list;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Universal Scanner Vignette Specs
    //    (IslandFarmHouse, Modded Farmhouses / Expansion Homes, Custom Cabins —
    //     both DecoratableLocation & generic GameLocation!)
    // ─────────────────────────────────────────────────────────────────────────

    private static List<VignettePieceSpec> BuildUniversalScannerVignetteSpecs(
        string stepId,
        GrownChildDecorTheme t,
        CareerSignatureSet career,
        InteriorBlueprintMap bp,
        bool isBig)
    {
        var list = new List<VignettePieceSpec>(4);
        var livingRoom = bp.FindPrimaryRoom(InteriorRoomRole.LivingRoom);
        bool preferLargeRug = isBig && (livingRoom == null || livingRoom.Area >= 34);

        switch (stepId)
        {
            case "step_01_living_rug":
                list.Add(new VignettePieceSpec(
                    preferLargeRug ? t.ResolveLivingRugId(true) : t.ResolveLivingRugId(false),
                    VignetteAnchorKind.RoomRugCenter,
                    InteriorRoomRole.LivingRoom,
                    IsRug: true,
                    FallbackQualifiedId: t.LivingRugCompactId));
                list.Add(new VignettePieceSpec(
                    t.EntryMatId,
                    VignetteAnchorKind.EntryWelcomeMat,
                    InteriorRoomRole.EntryZone,
                    IsRug: true,
                    IsRequired: false));
                break;

            case "step_02_living_couch":
                list.Add(new VignettePieceSpec(
                    t.CouchId,
                    VignetteAnchorKind.LivingCouchAnchored,
                    InteriorRoomRole.LivingRoom,
                    FallbackQualifiedId: t.ArmchairId));
                break;

            case "step_08_living_tv":
                list.Add(new VignettePieceSpec(
                    isBig ? t.BigTvId : t.StarterTvId,
                    VignetteAnchorKind.RoomNorthWallFloor,
                    InteriorRoomRole.LivingRoom,
                    RequireTv: true,
                    FallbackQualifiedId: t.StarterTvId));
                break;

            case "step_03_bedroom_lamp":
                list.Add(new VignettePieceSpec(
                    t.LampEndTableId,
                    VignetteAnchorKind.BedsideTableOrLamp,
                    InteriorRoomRole.Bedroom,
                    FallbackQualifiedId: t.EndTableId));
                list.Add(new VignettePieceSpec(
                    t.Lamp1Id,
                    VignetteAnchorKind.CornerOrSideFloor,
                    InteriorRoomRole.LivingRoom));
                break;

            case "step_04_wall_art":
                // ZERO plant fallback! Only wall spans (falls back to compact WallAccentId on wall, never floor plant)
                list.Add(new VignettePieceSpec(
                    t.Painting1Id,
                    VignetteAnchorKind.RoomWallSpan,
                    InteriorRoomRole.LivingRoom,
                    IsWallItem: true,
                    FallbackQualifiedId: t.WallAccentId));
                list.Add(new VignettePieceSpec(
                    t.WallSconceId,
                    VignetteAnchorKind.RoomWallSpan,
                    InteriorRoomRole.LivingRoom,
                    IsWallItem: true,
                    IsRequired: false));
                break;

            case "step_05_hobby_bookcase":
                // v9.4.0 Phase 2B.5: north wall preferred; clean corner/side fallback for cramped existing houses
                list.Add(new VignettePieceSpec(
                    t.Bookcase1Id,
                    VignetteAnchorKind.FocalFloorPiece,
                    InteriorRoomRole.LivingRoom,
                    FallbackQualifiedId: t.Bookcase2Id));
                break;

            case "step_06_entry_plants":
                list.Add(new VignettePieceSpec(
                    t.Plant1Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.LivingRoom,
                    IsPlant: true));
                list.Add(new VignettePieceSpec(
                    t.Plant2Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.Bedroom,
                    IsPlant: true,
                    IsRequired: false));
                break;

            case "step_07_bedroom_rug_window":
                list.Add(new VignettePieceSpec(
                    t.BedroomRugId,
                    VignetteAnchorKind.BedFootRug,
                    InteriorRoomRole.Bedroom,
                    IsRug: true));
                list.Add(new VignettePieceSpec(
                    t.WindowId,
                    VignetteAnchorKind.RoomWallSpan,
                    InteriorRoomRole.Bedroom,
                    IsWallItem: true,
                    IsRequired: false));
                break;

            case "step_09_living_table_chair":
                list.Add(new VignettePieceSpec(
                    t.CoffeeTableId,
                    VignetteAnchorKind.LivingCoffeeTableAnchored,
                    InteriorRoomRole.LivingRoom,
                    HeldObjectQualifiedId: t.TableHeldItem1));
                list.Add(new VignettePieceSpec(
                    t.ArmchairId,
                    VignetteAnchorKind.LivingArmchairAnchored,
                    InteriorRoomRole.LivingRoom));
                break;

            case "step_10_dining_set":
                // Handled atomically by TryPlaceUniversalDiningVignette (Rug + Table + 2 Facing Chairs!)
                list.Add(new VignettePieceSpec(
                    t.DiningTableId,
                    VignetteAnchorKind.DiningSetAnchor,
                    InteriorRoomRole.Kitchen));
                break;

            case "step_11_fireplace":
                list.Add(new VignettePieceSpec(
                    t.FireplaceId,
                    VignetteAnchorKind.RoomNorthWallFloor,
                    InteriorRoomRole.LivingRoom,
                    FallbackQualifiedId: t.Lamp2Id));
                break;

            case "step_12_study_nook":
                list.Add(new VignettePieceSpec(
                    t.DresserId,
                    VignetteAnchorKind.RoomNorthWallFloor,
                    InteriorRoomRole.Bedroom,
                    FallbackQualifiedId: t.Bookcase2Id));
                list.Add(new VignettePieceSpec(
                    t.EndTableId,
                    VignetteAnchorKind.CornerOrSideFloor,
                    InteriorRoomRole.Bedroom,
                    HeldObjectQualifiedId: t.TableHeldItem2));
                list.Add(new VignettePieceSpec(
                    t.CentrepieceId,
                    VignetteAnchorKind.RoomNorthWallFloor,
                    InteriorRoomRole.StudyOrExtra,
                    FallbackQualifiedId: t.AccentId,
                    IsRequired: false));
                break;

            case "step_13_wall_gallery":
                // ZERO plant fallback — Bedroom wall art + Career wall prop (bonus)
                list.Add(new VignettePieceSpec(
                    t.Painting2Id,
                    VignetteAnchorKind.RoomWallSpan,
                    InteriorRoomRole.Bedroom,
                    IsWallItem: true,
                    FallbackQualifiedId: t.WallAccentId));
                list.Add(new VignettePieceSpec(
                    career.WallPropId,
                    VignetteAnchorKind.RoomWallSpan,
                    InteriorRoomRole.LivingRoom,
                    IsWallItem: true,
                    IsRequired: false,
                    FallbackQualifiedId: career.WallPropFallbackId));
                break;

            case "step_14_cozy_finishing":
                list.Add(new VignettePieceSpec(
                    career.FloorPropId,
                    VignetteAnchorKind.FocalFloorPiece,
                    InteriorRoomRole.LivingRoom,
                    FallbackQualifiedId: career.FloorPropFallbackId));
                list.Add(new VignettePieceSpec(
                    t.Lamp2Id,
                    VignetteAnchorKind.CornerOrSideFloor,
                    InteriorRoomRole.Bedroom,
                    IsRequired: false));
                list.Add(new VignettePieceSpec(
                    t.Plant3Id,
                    VignetteAnchorKind.CornerPlantSlot,
                    InteriorRoomRole.StudyOrExtra,
                    IsPlant: true,
                    IsRequired: false));
                list.Add(new VignettePieceSpec(
                    t.AccentId,
                    VignetteAnchorKind.FocalFloorPiece,
                    InteriorRoomRole.LivingRoom,
                    IsRequired: false));
                break;
        }

        return list;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Atomic Universal Dining Vignette (Rug + Table+Held + 2 Facing Chairs)
    // ─────────────────────────────────────────────────────────────────────────

    private static void TryPlaceUniversalDiningVignette(
        VignetteSessionContext ctx,
        VignetteStepOutcome outcome,
        int maxPieces)
    {
        outcome.RequiredExpected = 2; // DiningTable + at least 1 facing Chair

        // Instantiate table & chair probes to measure exact rotated footprints
        if (!TryCreateValidatedFurniture(ctx.Theme.DiningTableId, 0, requireTv: false, out var tableProbe, out int tw, out int th))
            return;
        if (!TryCreateValidatedFurniture(ctx.Theme.ChairId, 1, requireTv: false, out var chairProbe, out int cw, out int ch))
            return;

        // v9.4.0 Phase 2B.5: try rooms in priority order (Kitchen -> StudyOrExtra -> LivingRoom -> any) so tight layouts
        // like IslandFarmHouse's kitchen corridor cleanly place the atomic dining set in the next suitable room.
        var roomCandidates = new List<InteriorRoomZone>(4);
        InteriorRoomRole[] roleOrder = { InteriorRoomRole.Kitchen, InteriorRoomRole.StudyOrExtra, InteriorRoomRole.LivingRoom };
        for (int ri = 0; ri < roleOrder.Length; ri++)
        {
            var candidateRoom = ctx.Blueprint.FindPrimaryRoom(roleOrder[ri]);
            if (candidateRoom != null && !roomCandidates.Contains(candidateRoom))
                roomCandidates.Add(candidateRoom);
        }
        for (int ri = 0; ri < ctx.Blueprint.Rooms.Count; ri++)
        {
            if (!roomCandidates.Contains(ctx.Blueprint.Rooms[ri]))
                roomCandidates.Add(ctx.Blueprint.Rooms[ri]);
        }

        Point bestTable = Point.Zero;
        bool bestHorizontal = true;
        int bestScore = int.MinValue;
        bool found = false;

        for (int rc = 0; rc < roomCandidates.Count && !found; rc++)
        {
            bestTable = Point.Zero;
            bestHorizontal = true;
            bestScore = int.MinValue;
            found = false;
            var candidateTiles = roomCandidates[rc].Tiles;

            foreach (Point pt in candidateTiles)
            {
                // Check table footprint
                if (!IsFloorPlacementValid(ctx, pt.X, pt.Y, tw, th, isRug: false, isPlant: false, isLight: false, out _, incoming: tableProbe))
                    continue;

                // Option A: Horizontal pair (Left chair rot=1 facing East, Right chair rot=3 facing West)
                bool leftOk = IsFloorPlacementValid(ctx, pt.X - cw, pt.Y, cw, ch, isRug: false, isPlant: false, isLight: false, out _, incoming: chairProbe);
                bool rightOk = IsFloorPlacementValid(ctx, pt.X + tw, pt.Y, cw, ch, isRug: false, isPlant: false, isLight: false, out _, incoming: chairProbe);
                if (leftOk || rightOk)
                {
                    int score = (leftOk && rightOk ? 300 : 120) + CountOpenPerimeter(ctx.LiveWalkableFloor, pt.X, pt.Y, tw, th) * 12
                        + LayoutJitter(ctx, pt.X, pt.Y, salt: 11, amplitude: 30); // v9.5.0: seeded horizontal/vertical dining
                    if (!found || score > bestScore)
                    {
                        bestScore = score;
                        bestTable = pt;
                        bestHorizontal = true;
                        found = true;
                    }
                }

                // Option B: Vertical pair (Top chair rot=0 facing South, Bottom chair rot=2 facing North)
                bool topOk = IsFloorPlacementValid(ctx, pt.X, pt.Y - ch, cw, ch, isRug: false, isPlant: false, isLight: false, out _, incoming: chairProbe);
                bool bottomOk = IsFloorPlacementValid(ctx, pt.X, pt.Y + th, cw, ch, isRug: false, isPlant: false, isLight: false, out _, incoming: chairProbe);
                if (topOk || bottomOk)
                {
                    int score = (topOk && bottomOk ? 260 : 100) + CountOpenPerimeter(ctx.LiveWalkableFloor, pt.X, pt.Y, tw, th) * 12
                        + LayoutJitter(ctx, pt.X, pt.Y, salt: 12, amplitude: 30);
                    if (!found || score > bestScore)
                    {
                        bestScore = score;
                        bestTable = pt;
                        bestHorizontal = false;
                        found = true;
                    }
                }
            }
        }

        if (!found)
            return;

        // 1. Optional Dining Rug centered under the dining set
        if (outcome.PlacedCount < maxPieces && !HasDuplicateDecorPiece(ctx, ctx.Theme.DiningRugId, allowDuplicatePair: false, isSconce: false))
        {
            Point rugPt = bestHorizontal
                ? new Point(bestTable.X - 1, bestTable.Y)
                : new Point(bestTable.X, bestTable.Y);
            if (TryPlaceExactFurniture(ctx, ctx.Theme.DiningRugId, rugPt, rotations: 0, isWall: false, isRug: true, isPlant: false,
                requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out Vector2 placedRug))
            {
                outcome.PlacedCount++;
                outcome.PlacedLog.Add($"{ctx.Theme.DiningRugId}@({placedRug.X},{placedRug.Y})");
            }
        }

        // 2. Dining Table with Career Signature heldObject (zero bare tables!)
        string diningHeld = GrownChildDecorThemes.IsValidVanillaObjectId(ctx.Career.TableHeldPropId)
            ? ctx.Career.TableHeldPropId
            : ctx.Theme.TableHeldItem3;
        if (outcome.PlacedCount < maxPieces
            && TryPlaceExactFurniture(ctx, ctx.Theme.DiningTableId, bestTable, rotations: 0, isWall: false, isRug: false, isPlant: false,
                requireTv: false, allowDuplicatePair: false, heldObjectQid: diningHeld, out Vector2 placedTbl))
        {
            outcome.PlacedCount++;
            outcome.RequiredPlaced++;
            outcome.PlacedLog.Add($"{ctx.Theme.DiningTableId}@({placedTbl.X},{placedTbl.Y})");
        }
        else
        {
            return;
        }

        // 3. Facing Chair Pair (rot=1 East & rot=3 West, or rot=0 South & rot=2 North)
        (Point Tile, int Rot)[] chairSlots = bestHorizontal
            ? new[] { (new Point(bestTable.X - cw, bestTable.Y), 1), (new Point(bestTable.X + tw, bestTable.Y), 3) }
            : new[] { (new Point(bestTable.X, bestTable.Y - ch), 0), (new Point(bestTable.X, bestTable.Y + th), 2) };

        int chairsPlaced = 0;
        for (int i = 0; i < chairSlots.Length && outcome.PlacedCount < maxPieces; i++)
        {
            if (TryPlaceExactFurniture(ctx, ctx.Theme.ChairId, chairSlots[i].Tile, chairSlots[i].Rot, isWall: false, isRug: false, isPlant: false,
                requireTv: false, allowDuplicatePair: true, heldObjectQid: null, out Vector2 placedChair))
            {
                outcome.PlacedCount++;
                chairsPlaced++;
                outcome.PlacedLog.Add($"{ctx.Theme.ChairId}@({placedChair.X},{placedChair.Y})");
            }
        }

        if (chairsPlaced > 0)
            outcome.RequiredPlaced++;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Core Piece Placement & Anchor Resolution (Anti-Clutter Enforced)
    // ─────────────────────────────────────────────────────────────────────────

    private static bool TryPlaceVignettePiece(
        VignetteSessionContext ctx,
        VignettePieceSpec spec,
        out Vector2 placedTile,
        out string usedId)
    {
        placedTile = Vector2.Zero;
        usedId = spec.QualifiedId;

        if (TryPlaceVignetteCandidate(ctx, spec.QualifiedId, spec, out placedTile))
            return true;

        if (!string.IsNullOrWhiteSpace(spec.FallbackQualifiedId)
            && !string.Equals(spec.FallbackQualifiedId, spec.QualifiedId, StringComparison.OrdinalIgnoreCase))
        {
            usedId = spec.FallbackQualifiedId;
            if (TryPlaceVignetteCandidate(ctx, spec.FallbackQualifiedId, spec, out placedTile))
                return true;
        }

        return false;
    }

    private static bool TryPlaceVignetteCandidate(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        if (GrownChildDecorThemes.IsBlacklistedFurnitureId(qualifiedId))
            return false;

        // v9.5.0: explicit coordinates follow the child's layout plan (B/D mirror them per room, swapping east/west facing).
        Vector2[] planCandidates = ResolvePlanExplicitCandidates(ctx, qualifiedId, spec, out int planRotations);

        bool isPlant = spec.IsPlant || IsDecorativePlantId(qualifiedId);
        if (isPlant && CountDecorativePlants(ctx.HomeLoc, ctx.Profile.ChildNpcId, ignoreStarterAt: null) >= ctx.MaxPlantsAllowed)
        {
            // Only allow if upgrading an existing starter plant in-place!
            if (planCandidates.Length == 0 || !HasUpgradeableStarterPlantAtAny(ctx.HomeLoc, planCandidates))
                return false;
        }

        bool allowBedsideApron = spec.Anchor == VignetteAnchorKind.BedsideTableOrLamp;

        // 1. Explicit blueprint candidates (FarmHouse1 / Shed)
        if (planCandidates.Length > 0)
        {
            for (int i = 0; i < planCandidates.Length; i++)
            {
                Point pt = planCandidates[i].ToPoint();
                if (TryPlaceExactFurniture(ctx, qualifiedId, pt, planRotations, spec.IsWallItem, spec.IsRug, isPlant,
                    spec.RequireTv, spec.AllowDuplicatePair, spec.HeldObjectQualifiedId, out placedTile, allowBedsideApron))
                {
                    return true;
                }
            }
            if (spec.Anchor == VignetteAnchorKind.ExplicitCandidates)
                return false;
        }

        // 2. Dynamic scanner anchor resolution (universal across IslandFarmHouse & ALL modded houses!)
        return spec.Anchor switch
        {
            VignetteAnchorKind.RoomWallSpan => TryPlaceOnScannedWallSpan(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.CornerPlantSlot => TryPlacePlantInScannedCorner(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.RoomRugCenter => TryPlaceRugInScannedRoom(ctx, qualifiedId, spec.TargetRole, out placedTile),
            VignetteAnchorKind.EntryWelcomeMat => TryPlaceEntryMat(ctx, qualifiedId, out placedTile),
            VignetteAnchorKind.LivingCouchAnchored => TryPlaceAnchoredCouch(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.LivingCoffeeTableAnchored => TryPlaceAnchoredCoffeeTable(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.LivingArmchairAnchored => TryPlaceAnchoredArmchair(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.BedsideTableOrLamp => TryPlaceBedsidePiece(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.BedFootRug => TryPlaceBedFootRug(ctx, qualifiedId, out placedTile),
            VignetteAnchorKind.RoomNorthWallFloor => TryPlaceOnNorthWallFloor(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.CornerOrSideFloor => TryPlaceInCornerOrSide(ctx, qualifiedId, spec, out placedTile),
            VignetteAnchorKind.FocalFloorPiece => TryPlaceFocalFloorPiece(ctx, qualifiedId, spec, out placedTile),
            _ => false
        };
    }

    private static bool TryPlaceOnScannedWallSpan(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        if (!TryCreateValidatedFurniture(qualifiedId, 0, requireTv: false, out var probe, out int tw, out _))
            return false;

        bool isLight = probe.furniture_type.Value is Furniture.sconce or Furniture.lamp;

        // Order spans: matching target role first, then widest spans
        var orderedSpans = ctx.Blueprint.WallSpans
            .Where(s => s.Width >= tw)
            .OrderByDescending(s => s.RoomRole == spec.TargetRole ? 1 : 0)
            .ThenByDescending(s => s.Width)
            .ToList();

        Point bestWall = Point.Zero;
        int bestScore = int.MinValue;
        bool found = false;

        for (int si = 0; si < orderedSpans.Count; si++)
        {
            var span = orderedSpans[si];
            int center = span.StartX + (span.Width - tw) / 2;
            for (int wx = span.StartX; wx <= span.EndX - tw + 1; wx++)
            {
                Point cand = new(wx, span.WallY);
                if (!IsWallPlacementValid(ctx, cand.X, cand.Y, tw, probe, isLight, out _))
                    continue;

                int minWallSpacing = ComputeMinHorizontalWallSpacing(ctx.HomeLoc, cand.X, cand.Y, tw);
                if (minWallSpacing < 0)
                    continue;

                // v9.4.0 Phase 2B.5: edge bonus keeps contiguous free span space for later gallery pieces.
                int leftFree = wx - span.StartX;
                int rightFree = span.EndX - (wx + tw - 1);
                int edgeBonus = (leftFree == 0 || rightFree == 0) ? 40 : 0;
                int score = (span.RoomRole == spec.TargetRole ? 200 : 0)
                    + Math.Min(minWallSpacing, 6) * 25
                    + (span.WallHeight >= 3 ? 30 : 0)
                    - Math.Abs(wx - center) * 6
                    + edgeBonus
                    + LayoutJitter(ctx, wx, span.WallY, salt: 21, amplitude: 45); // v9.5.0: seeded wall slot (never beats the role bonus)

                if (!found || score > bestScore)
                {
                    bestScore = score;
                    bestWall = cand;
                    found = true;
                }
            }
        }

        return found && TryPlaceExactFurniture(ctx, qualifiedId, bestWall, 0, isWall: true, isRug: false, isPlant: false,
            requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile);
    }

    private static bool TryPlacePlantInScannedCorner(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;

        var orderedCorners = ctx.Blueprint.CornerSlots
            .OrderByDescending(c => c.RoomRole == spec.TargetRole ? 1 : 0)
            .ThenByDescending(c => c.DistanceFromExit + LayoutJitter(ctx, c.Tile.X, c.Tile.Y, salt: 31, amplitude: 6)) // v9.5.0: seeded corner order
            .ToList();

        for (int i = 0; i < orderedCorners.Count; i++)
        {
            Point pt = orderedCorners[i].Tile;
            if (TryPlaceExactFurniture(ctx, qualifiedId, pt, 0, isWall: false, isRug: false, isPlant: true,
                requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryPlaceRugInScannedRoom(
        VignetteSessionContext ctx,
        string qualifiedId,
        InteriorRoomRole targetRole,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        if (!TryCreateValidatedFurniture(qualifiedId, 0, requireTv: false, out _, out int tw, out int th))
            return false;

        var room = ctx.Blueprint.FindPrimaryRoom(targetRole)
            ?? ctx.Blueprint.FindPrimaryRoom(InteriorRoomRole.LivingRoom);
        IEnumerable<Point> pool = room != null ? room.Tiles : ctx.Blueprint.ReachableFloor;
        Point roomCenter = room?.Center ?? ctx.Blueprint.EntrySeedTile;

        Point best = Point.Zero;
        int bestScore = int.MinValue;
        bool found = false;

        foreach (Point pt in pool)
        {
            if (!IsFloorPlacementValid(ctx, pt.X, pt.Y, tw, th, isRug: true, isPlant: false, isLight: false, out _))
                continue;

            int cx = pt.X + tw / 2;
            int cy = pt.Y + th / 2;
            int distCenter = Math.Abs(cx - roomCenter.X) + Math.Abs(cy - roomCenter.Y);
            int openPerim = CountOpenPerimeter(ctx.LiveWalkableFloor, pt.X, pt.Y, tw, th);
            int score = openPerim * 18 - distCenter * 20 + LayoutJitter(ctx, pt.X, pt.Y, salt: 41, amplitude: 40); // v9.5.0: seeded rug centre
            if (!found || score > bestScore)
            {
                bestScore = score;
                best = pt;
                found = true;
            }
        }

        return found && TryPlaceExactFurniture(ctx, qualifiedId, best, 0, isWall: false, isRug: true, isPlant: false,
            requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile);
    }

    private static bool TryPlaceEntryMat(
        VignetteSessionContext ctx,
        string qualifiedId,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        Point seed = ctx.Blueprint.EntrySeedTile;
        if (seed == Point.Zero)
            return false;

        Point[] candidates =
        {
            new(seed.X - 1, seed.Y),
            new(seed.X, seed.Y),
            new(seed.X - 1, seed.Y - 1),
            new(seed.X, seed.Y - 1)
        };
        for (int i = 0; i < candidates.Length; i++)
        {
            if (TryPlaceExactFurniture(ctx, qualifiedId, candidates[i], 0, isWall: false, isRug: true, isPlant: false,
                requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile))
            {
                return true;
            }
        }
        return false;
    }

    private static Furniture? FindChildAutoLivingRug(VignetteSessionContext ctx)
    {
        if (ctx.HomeLoc.furniture == null)
            return null;

        Furniture? best = null;
        int bestArea = 0;
        for (int i = 0; i < ctx.HomeLoc.furniture.Count; i++)
        {
            var f = ctx.HomeLoc.furniture[i];
            if (f == null || f.furniture_type.Value != Furniture.rug)
                continue;
            if (!IsAutoDecorOfChild(f, ctx.Profile.ChildNpcId))
                continue;
            int area = Math.Max(1, f.getTilesWide()) * Math.Max(1, f.getTilesHigh());
            if (area > bestArea)
            {
                bestArea = area;
                best = f;
            }
        }
        return best;
    }

    private static bool TryPlaceAnchoredCouch(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        var rug = FindChildAutoLivingRug(ctx);
        if (rug != null)
        {
            int rx = (int)rug.TileLocation.X;
            int ry = (int)rug.TileLocation.Y;
            int rw = Math.Max(2, rug.getTilesWide());
            int rh = Math.Max(2, rug.getTilesHigh());

            // Prefer couch on south edge of rug facing North (rot=2), then north edge facing South (rot=0), then side edges
            (Point Pt, int Rot)[] ring =
            {
                (new Point(rx + Math.Max(0, (rw - 3) / 2), ry + rh - 1), 2),
                (new Point(rx + Math.Max(0, (rw - 3) / 2), ry + rh), 2),
                (new Point(rx + Math.Max(0, (rw - 3) / 2), ry - 1), 0),
                (new Point(rx + Math.Max(0, (rw - 3) / 2), ry), 0),
                (new Point(rx - 1, ry), 1),
                (new Point(rx + rw, ry), 3)
            };

            for (int i = 0; i < ring.Length; i++)
            {
                if (TryPlaceExactFurniture(ctx, qualifiedId, ring[i].Pt, ring[i].Rot, isWall: false, isRug: false, isPlant: false,
                    requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile))
                {
                    return true;
                }
            }
        }

        // Fallback: north-wall floor in LivingRoom facing South (rot=0)
        return TryPlaceOnNorthWallFloor(ctx, qualifiedId, spec with { Rotations = 0 }, out placedTile);
    }

    private static bool TryPlaceAnchoredCoffeeTable(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        string held = spec.HeldObjectQualifiedId ?? ctx.Theme.TableHeldItem1;
        var rug = FindChildAutoLivingRug(ctx);
        if (rug != null)
        {
            int rx = (int)rug.TileLocation.X;
            int ry = (int)rug.TileLocation.Y;
            int rw = Math.Max(2, rug.getTilesWide());
            int rh = Math.Max(2, rug.getTilesHigh());

            Point[] rugCenters =
            {
                new(rx + Math.Max(0, (rw - 2) / 2), ry),
                new(rx + Math.Max(0, (rw - 2) / 2), ry + Math.Max(0, (rh - 2) / 2)),
                new(rx, ry),
                new(rx + 1, ry)
            };
            for (int i = 0; i < rugCenters.Length; i++)
            {
                if (TryPlaceExactFurniture(ctx, qualifiedId, rugCenters[i], 0, isWall: false, isRug: false, isPlant: false,
                    requireTv: false, allowDuplicatePair: false, heldObjectQid: held, out placedTile))
                {
                    return true;
                }
            }
        }

        return TryPlaceFocalFloorPiece(ctx, qualifiedId, spec with { HeldObjectQualifiedId = held }, out placedTile);
    }

    private static bool TryPlaceAnchoredArmchair(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        // Look for the child's CoffeeTable or LivingRug to orient the armchair inward!
        Furniture? coffee = ctx.HomeLoc.furniture?
            .FirstOrDefault(f => f != null
                && IsAutoDecorOfChild(f, ctx.Profile.ChildNpcId)
                && string.Equals(f.QualifiedItemId, ctx.Theme.CoffeeTableId, StringComparison.OrdinalIgnoreCase));

        if (coffee != null)
        {
            int tx = (int)coffee.TileLocation.X;
            int ty = (int)coffee.TileLocation.Y;
            int tw = Math.Max(1, coffee.getTilesWide());
            int th = Math.Max(1, coffee.getTilesHigh());

            // Real rotation facing the coffee table!
            (Point Pt, int Rot)[] seats =
            {
                (new Point(tx + tw + 1, ty), 3),   // East of table, facing West (rot=3)
                (new Point(tx - 2, ty), 1),        // West of table, facing East (rot=1)
                (new Point(tx + tw, ty), 3),
                (new Point(tx - 1, ty), 1),
                (new Point(tx, ty + th + 1), 2),   // South of table, facing North (rot=2)
                (new Point(tx, ty - 2), 0)         // North of table, facing South (rot=0)
            };
            for (int i = 0; i < seats.Length; i++)
            {
                if (TryPlaceExactFurniture(ctx, qualifiedId, seats[i].Pt, seats[i].Rot, isWall: false, isRug: false, isPlant: false,
                    requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile))
                {
                    return true;
                }
            }
        }

        return TryPlaceInCornerOrSide(ctx, qualifiedId, spec with { Rotations = 0 }, out placedTile);
    }

    private static bool TryPlaceBedsidePiece(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        var bed = ctx.HomeLoc.furniture?.OfType<BedFurniture>().FirstOrDefault(b => b != null);
        if (bed != null)
        {
            int bx = (int)bed.TileLocation.X;
            int by = (int)bed.TileLocation.Y;
            int bw = Math.Max(2, bed.getTilesWide());

            Point[] bedside =
            {
                new(bx - 1, by),
                new(bx + bw, by),
                new(bx - 2, by),
                new(bx + bw + 1, by)
            };
            for (int i = 0; i < bedside.Length; i++)
            {
                if (TryPlaceExactFurniture(ctx, qualifiedId, bedside[i], 0, isWall: false, isRug: false, isPlant: false,
                    requireTv: false, allowDuplicatePair: false, heldObjectQid: spec.HeldObjectQualifiedId, out placedTile, allowBedsideApron: true))
                {
                    return true;
                }
            }
        }

        return TryPlaceInCornerOrSide(ctx, qualifiedId, spec, out placedTile);
    }

    private static bool TryPlaceBedFootRug(
        VignetteSessionContext ctx,
        string qualifiedId,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        var bed = ctx.HomeLoc.furniture?.OfType<BedFurniture>().FirstOrDefault(b => b != null);
        if (bed != null)
        {
            int bx = (int)bed.TileLocation.X;
            int by = (int)bed.TileLocation.Y;
            int bh = Math.Max(3, bed.getTilesHigh());

            Point[] foot =
            {
                new(bx, by + bh),
                new(bx - 1, by + bh),
                new(bx + 1, by + bh)
            };
            for (int i = 0; i < foot.Length; i++)
            {
                if (TryPlaceExactFurniture(ctx, qualifiedId, foot[i], 0, isWall: false, isRug: true, isPlant: false,
                    requireTv: false, allowDuplicatePair: false, heldObjectQid: null, out placedTile))
                {
                    return true;
                }
            }
        }

        return TryPlaceRugInScannedRoom(ctx, qualifiedId, InteriorRoomRole.Bedroom, out placedTile);
    }

    private static bool TryPlaceOnNorthWallFloor(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        if (!TryCreateValidatedFurniture(qualifiedId, spec.Rotations, spec.RequireTv, out var probe, out int tw, out int th))
            return false;

        bool isLight = probe.furniture_type.Value is Furniture.lamp or Furniture.fireplace or Furniture.sconce;
        bool isPlant = spec.IsPlant || IsDecorativePlantId(qualifiedId); // v9.4.0 (A3): never bypass plant rules in dynamic anchors
        var room = ctx.Blueprint.FindPrimaryRoom(spec.TargetRole)
            ?? ctx.Blueprint.FindPrimaryRoom(InteriorRoomRole.LivingRoom);
        IEnumerable<Point> pool = room != null ? room.Tiles : ctx.Blueprint.ReachableFloor;

        Point best = Point.Zero;
        int bestScore = int.MinValue;
        bool found = false;

        foreach (Point pt in pool)
        {
            // North wall floor: tile directly above every column is NOT reachable floor
            bool northBacked = true;
            for (int dx = 0; dx < tw; dx++)
            {
                if (ctx.Blueprint.ReachableFloor.Contains(new Point(pt.X + dx, pt.Y - 1)))
                {
                    northBacked = false;
                    break;
                }
            }
            if (!northBacked)
                continue;
            if (!IsFloorPlacementValid(ctx, pt.X, pt.Y, tw, th, isRug: false, isPlant: isPlant, isLight: isLight, out _, incoming: probe))
                continue;

            int autoDistSq = ComputeMinAutoFloorDistSq(ctx.HomeLoc, ctx.Profile.ChildNpcId, pt.X, pt.Y);
            bool frontOpen = ctx.LiveWalkableFloor.Contains(new Point(pt.X + tw / 2, pt.Y + th));
            // Encourage spacing along north wall (>= 1 tile breathing gap, avoiding cramped single-file wall)
            int score = Math.Min(autoDistSq, 25) * 14 + (frontOpen ? 80 : 0) + LayoutJitter(ctx, pt.X, pt.Y, salt: 51, amplitude: 60);
            if (!found || score > bestScore)
            {
                bestScore = score;
                best = pt;
                found = true;
            }
        }

        return found && TryPlaceExactFurniture(ctx, qualifiedId, best, spec.Rotations, isWall: false, isRug: false, isPlant: isPlant,
            spec.RequireTv, spec.AllowDuplicatePair, spec.HeldObjectQualifiedId, out placedTile);
    }

    private static bool TryPlaceInCornerOrSide(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        placedTile = Vector2.Zero;
        if (!TryCreateValidatedFurniture(qualifiedId, spec.Rotations, spec.RequireTv, out var probe, out int tw, out int th))
            return false;

        bool isLight = probe.furniture_type.Value is Furniture.lamp or Furniture.fireplace or Furniture.sconce;
        bool isPlant = spec.IsPlant || IsDecorativePlantId(qualifiedId); // v9.4.0 (A3): never bypass plant rules in dynamic anchors
        var room = ctx.Blueprint.FindPrimaryRoom(spec.TargetRole);
        IEnumerable<Point> pool = room != null ? room.Tiles : ctx.Blueprint.ReachableFloor;

        Point best = Point.Zero;
        int bestScore = int.MinValue;
        bool found = false;

        foreach (Point pt in pool)
        {
            if (!IsFloorPlacementValid(ctx, pt.X, pt.Y, tw, th, isRug: false, isPlant: isPlant, isLight: isLight, out _, incoming: probe))
                continue;

            int wallSides = CountWallSides(ctx.Blueprint.ReachableFloor, pt.X, pt.Y, tw, th);
            if (wallSides == 0)
                continue;

            int autoDistSq = ComputeMinAutoFloorDistSq(ctx.HomeLoc, ctx.Profile.ChildNpcId, pt.X, pt.Y);
            int score = wallSides * 90 + Math.Min(autoDistSq, 36) * 8 + LayoutJitter(ctx, pt.X, pt.Y, salt: 61, amplitude: 40);
            if (!found || score > bestScore)
            {
                bestScore = score;
                best = pt;
                found = true;
            }
        }

        return found && TryPlaceExactFurniture(ctx, qualifiedId, best, spec.Rotations, isWall: false, isRug: false, isPlant: isPlant,
            spec.RequireTv, spec.AllowDuplicatePair, spec.HeldObjectQualifiedId, out placedTile);
    }

    private static bool TryPlaceFocalFloorPiece(
        VignetteSessionContext ctx,
        string qualifiedId,
        VignettePieceSpec spec,
        out Vector2 placedTile)
    {
        if (TryPlaceOnNorthWallFloor(ctx, qualifiedId, spec, out placedTile))
            return true;
        return TryPlaceInCornerOrSide(ctx, qualifiedId, spec, out placedTile);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Exact Placement Execution + All 5 Anti-Clutter Validation Gates
    // ─────────────────────────────────────────────────────────────────────────

    private static bool TryPlaceExactFurniture(
        VignetteSessionContext ctx,
        string qualifiedId,
        Point tile,
        int rotations,
        bool isWall,
        bool isRug,
        bool isPlant,
        bool requireTv,
        bool allowDuplicatePair,
        string? heldObjectQid,
        out Vector2 placedTile,
        bool allowBedsideApron = false)
    {
        placedTile = Vector2.Zero;
        if (!TryCreateValidatedFurniture(qualifiedId, rotations, requireTv, out var furniture, out int tw, out int th))
            return false;

        int ft = furniture.furniture_type.Value;
        bool actualWall = isWall || ft is Furniture.painting or Furniture.window or Furniture.sconce;
        bool actualRug = isRug || ft == Furniture.rug;
        bool isSconce = ft == Furniture.sconce;
        bool isLight = ft is Furniture.lamp or Furniture.sconce or Furniture.fireplace;

        // Rule 1: Zero duplicates (except intentional dining chair pairs, distant wall sconces, or a 2nd window in another room)
        if (HasDuplicateDecorPiece(ctx, qualifiedId, allowDuplicatePair, isSconce, tile))
            return false;

        Furniture? starterToUpgrade = null;
        if (actualWall)
        {
            if (!IsWallPlacementValid(ctx, tile.X, tile.Y, tw, furniture, isLight, out starterToUpgrade))
                return false;
        }
        else
        {
            if (!IsFloorPlacementValid(ctx, tile.X, tile.Y, tw, th, actualRug, isPlant, isLight, out starterToUpgrade, allowBedsideApron, furniture))
                return false;
        }

        if (starterToUpgrade != null)
        {
            RescuePlayerItemsFromFurniture(starterToUpgrade, ctx.Profile.ChildNpcId);
            ctx.HomeLoc.furniture.Remove(starterToUpgrade);
        }

        Vector2 tileVec = tile.ToVector2();
        // v9.4.0 Phase 2B.5 (B2): TileLocation invokes RecalculateBoundingBox() -> updateRotation(), so no manual bbox overwrite.
        furniture.TileLocation = tileVec;
        furniture.updateDrawPosition();
        furniture.modData[AutoDecorModDataKey] = ctx.Profile.ChildNpcId;

        // Rule 3: Zero bare tables — every placed table gets a verified themed heldObject!
        if (furniture.IsTable() && furniture.heldObject.Value == null)
        {
            string? resolvedHeld = ResolveBestHeldObject(heldObjectQid, ctx.Theme);
            if (!string.IsNullOrWhiteSpace(resolvedHeld))
            {
                try
                {
                    if (ItemRegistry.Create(resolvedHeld, 1, allowNull: true) is StardewValley.Object heldObj)
                    {
                        heldObj.modData[AutoDecorHeldModDataKey] = ctx.Profile.ChildNpcId;
                        // v9.4.0 Phase 2B.5 (B2): SetHeldObject also syncs heldObj.TileLocation with the table.
                        furniture.SetHeldObject(heldObj);
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Vignettes] Held object attach skipped: {ex.Message}", LogLevel.Trace);
                }
            }
        }

        ctx.HomeLoc.furniture.Add(furniture);

        if (!actualWall && !actualRug)
        {
            for (int dx = 0; dx < tw; dx++)
            {
                for (int dy = 0; dy < th; dy++)
                    ctx.LiveWalkableFloor.Remove(new Point(tile.X + dx, tile.Y + dy));
            }
        }

        placedTile = tileVec;
        return true;
    }

    private static bool TryCreateValidatedFurniture(
        string qualifiedId,
        int rotations,
        bool requireTv,
        out Furniture furniture,
        out int tilesW,
        out int tilesH)
    {
        furniture = null!;
        tilesW = 1;
        tilesH = 1;

        if (GrownChildDecorThemes.IsBlacklistedFurnitureId(qualifiedId))
            return false;

        try
        {
            Item? created = ItemRegistry.Create(qualifiedId, allowNull: true);
            if (created is not Furniture f)
                return false;
            if (requireTv && f is not TV)
                return false;

            // v9.4.0 Phase 2B.5 (M1): SDV 1.6 rotate() steps currentRotation by +1 (rotations==4) or +2 (rotations==2).
            int validRots = Math.Max(1, f.rotations.Value);
            int steps;
            if (validRots == 4)
                steps = ((rotations % 4) + 4) % 4;
            else if (validRots == 2)
                steps = (rotations == 1 || rotations == 2) ? 1 : 0;
            else
                steps = Math.Max(0, rotations % validRots);
            for (int r = 0; r < steps; r++)
            {
                try { f.rotate(); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Vignettes] Rotate skipped for '{qualifiedId}': {ex.Message}", LogLevel.Trace); }
            }

            furniture = f;
            tilesW = Math.Max(1, Math.Max(f.getTilesWide(), f.boundingBox.Width / 64));
            tilesH = Math.Max(1, Math.Max(f.getTilesHigh(), f.boundingBox.Height / 64));
            return true;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Vignettes] Create skipped for '{qualifiedId}': {ex.Message}", LogLevel.Trace);
            return false;
        }
    }

    private static bool IsWallPlacementValid(
        VignetteSessionContext ctx,
        int tx,
        int ty,
        int tilesW,
        Furniture incoming,
        bool isLight,
        out Furniture? starterWallToUpgrade)
    {
        starterWallToUpgrade = null;
        if (ty < 1 || tx < 1 || tx + tilesW > ctx.Blueprint.MapWidth - 1)
            return false;

        // Verify full horizontal range sits inside a valid scanned north WallSpan
        bool coveredBySpan = false;
        int spanFloorY = ty + 3;
        for (int i = 0; i < ctx.Blueprint.WallSpans.Count; i++)
        {
            var span = ctx.Blueprint.WallSpans[i];
            if (span.WallY == ty && tx >= span.StartX && tx + tilesW - 1 <= span.EndX)
            {
                coveredBySpan = true;
                spanFloorY = span.FloorY;
                break;
            }
        }
        if (!coveredBySpan)
            return false;

        Rectangle wallProbe = new(tx * 64, ty * 64, tilesW * 64, 128);
        if (ctx.Blueprint.IntersectsPlayerProtectedWall(wallProbe))
            return false;

        if (ctx.HomeLoc is DecoratableLocation decor)
            starterWallToUpgrade = FindUpgradeableStarterWallPlaceholder(decor, wallProbe, incoming);

        if (ctx.HomeLoc.furniture != null)
        {
            for (int i = 0; i < ctx.HomeLoc.furniture.Count; i++)
            {
                var ex = ctx.HomeLoc.furniture[i];
                if (ex == null || ex == starterWallToUpgrade)
                    continue;
                int ft = ex.furniture_type.Value;
                if (ft is not (Furniture.painting or Furniture.window or Furniture.sconce))
                    continue;
                Rectangle exRect = new((int)ex.TileLocation.X * 64, (int)ex.TileLocation.Y * 64, Math.Max(64, ex.boundingBox.Width), 128);
                if (exRect.Intersects(wallProbe))
                    return false;

                // Sconces: enforce >= 4 tile separation between duplicate sconces
                if (incoming.furniture_type.Value == Furniture.sconce && ft == Furniture.sconce)
                {
                    int manhattan = Math.Abs(tx - (int)ex.TileLocation.X) + Math.Abs(ty - (int)ex.TileLocation.Y);
                    if (manhattan < 4)
                        return false;
                }
            }

            // v9.4.0 Phase 2B.5 (A1): zero vertical occlusion by tall floor furniture standing on span FloorY below [tx..tx+tilesW-1].
            // Fireplaces (sprite height >= 5) cover the entire wall column; any piece with sprite height >= 3 (BigTV, Bookcase 2x3,
            // China Cabinet, etc.) blocks wall items of visual height >= 2 reaching row y=2.
            int wallSpriteH = Math.Max(1, incoming.defaultSourceRect.Height / 16);
            int wallTopRow = ty;
            int wallBottomRow = ty + wallSpriteH - 1;
            for (int i = 0; i < ctx.HomeLoc.furniture.Count; i++)
            {
                var ex = ctx.HomeLoc.furniture[i];
                if (ex == null || ex == starterWallToUpgrade)
                    continue;
                int exFt = ex.furniture_type.Value;
                if (exFt is Furniture.painting or Furniture.window or Furniture.sconce or Furniture.rug)
                    continue;
                int exY = (int)ex.TileLocation.Y;
                if (exY != spanFloorY)
                    continue;
                int exX = (int)ex.TileLocation.X;
                int exW = Math.Max(1, Math.Max(ex.getTilesWide(), ex.boundingBox.Width / 64));
                if (exX > tx + tilesW - 1 || exX + exW - 1 < tx)
                    continue;
                int exH = Math.Max(1, Math.Max(ex.getTilesHigh(), ex.boundingBox.Height / 64));
                int exSpriteH = Math.Max(1, ex.defaultSourceRect.Height / 16);
                bool exIsFireplace = exFt == Furniture.fireplace || exSpriteH >= 5;
                int exTopRow = exY + exH - exSpriteH;
                int exBottomRow = exY + exH - 1;
                bool verticalOverlap = wallTopRow <= exBottomRow && wallBottomRow >= exTopRow;
                if (!verticalOverlap)
                    continue;
                if (exIsFireplace)
                    return false;
                if (exSpriteH >= 3 && wallSpriteH >= 2 && wallBottomRow >= 2)
                    return false;
            }
        }

        // Rule 4: Light separation Manhattan >= 3
        if (isLight && ViolatesLightSpacing(ctx.HomeLoc, tx, ty, ignore: starterWallToUpgrade))
            return false;

        return true;
    }

    private static bool IsFloorPlacementValid(
        VignetteSessionContext ctx,
        int tx,
        int ty,
        int tilesW,
        int tilesH,
        bool isRug,
        bool isPlant,
        bool isLight,
        out Furniture? starterToUpgrade,
        bool allowBedsideApron = false,
        Furniture? incoming = null)
    {
        starterToUpgrade = null;
        if (tx < 1 || ty < 1 || tx + tilesW > ctx.Blueprint.MapWidth - 1 || ty + tilesH > ctx.Blueprint.MapHeight - 1)
            return false;

        // v9.4.0 (M3): never apply FarmHouse1 hardcoded exclusions to existing/modded player houses.
        bool isFh1 = ctx.Blueprint.LayoutKind == InteriorLayoutKind.FarmHouse1MultiRoom && ctx.HomeLoc is DecoratableLocation && !ctx.IsExistingHouse;
        if (isFh1 && IsTileInvalidInFarmHouse1((DecoratableLocation)ctx.HomeLoc, tx, ty, tilesW, tilesH, ctx.Blueprint.MapWidth, ctx.Blueprint.MapHeight, isWall: false))
            return false;

        if (!isRug)
        {
            if (isFh1 && BlocksFarmHouse1Walkways(tx, ty, tilesW, tilesH, ctx.Blueprint.ExitTile))
                return false;
            if (ctx.Blueprint.LayoutKind == InteriorLayoutKind.ShedSingleRoom
                && BlocksExitCorridor(tx, ty, tilesW, tilesH, ctx.Blueprint.ExitTile))
                return false;
        }

        Rectangle probe = new(tx * 64, ty * 64, tilesW * 64, tilesH * 64);

        // 100% Player Protection: never overlap any player furniture, rug, or object
        if (ctx.Blueprint.IntersectsPlayerProtectedFloor(probe))
            return false;

        // 1. Check existing furniture collisions FIRST so upgradeable starter placeholders are identified
        //    before evaluating live walkability (a starter piece occupies its own tile until replaced!).
        if (ctx.HomeLoc.furniture != null)
        {
            for (int i = 0; i < ctx.HomeLoc.furniture.Count; i++)
            {
                var ex = ctx.HomeLoc.furniture[i];
                if (ex == null)
                    continue;
                int exFt = ex.furniture_type.Value;
                if (exFt is Furniture.painting or Furniture.window or Furniture.sconce)
                    continue;
                if (!ex.boundingBox.Value.Intersects(probe))
                    continue;

                // Solid piece may sit on top of child's own auto-rug (or starter rug)
                if (!isRug && exFt == Furniture.rug && IsModOwnedDecor(ex, ctx.Profile.ChildNpcId))
                    continue;
                // Rug may slide under non-bed child decor only if not overlapping another rug
                if (isRug && exFt != Furniture.rug && exFt != Furniture.bed && IsModOwnedDecor(ex, ctx.Profile.ChildNpcId))
                    continue;

                // Upgradeable starter placeholder check (never beds, never player items)
                if (starterToUpgrade == null
                    && ex is not BedFurniture
                    && ex.modData != null
                    && ex.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
                {
                    if (isRug && exFt == Furniture.rug)
                    {
                        starterToUpgrade = ex;
                        continue;
                    }
                    if (!isRug && isPlant && exFt == Furniture.decor && IsDecorativePlantId(ex.QualifiedItemId))
                    {
                        starterToUpgrade = ex;
                        continue;
                    }
                    if (!isRug && ex.IsTable() && ex.heldObject.Value == null)
                    {
                        starterToUpgrade = ex;
                        continue;
                    }
                }

                return false;
            }
        }

        // 2. Verify every tile of footprint is in ReachableFloor, clear of objects, farmers, NPCs, and SacredTiles
        bool allTilesCoveredByStarter = starterToUpgrade != null;
        for (int dx = 0; dx < tilesW; dx++)
        {
            for (int dy = 0; dy < tilesH; dy++)
            {
                Point p = new(tx + dx, ty + dy);
                if (!ctx.Blueprint.ReachableFloor.Contains(p))
                    return false;

                bool coveredByStarter = starterToUpgrade != null
                    && starterToUpgrade.boundingBox.Value.Intersects(new Rectangle(p.X * 64, p.Y * 64, 64, 64));
                if (!coveredByStarter)
                    allTilesCoveredByStarter = false;

                Vector2 v = p.ToVector2();
                if (!isRug)
                {
                    if (ctx.Blueprint.SacredTiles.Contains(p))
                    {
                        bool bedsideOk = allowBedsideApron && tilesW == 1 && tilesH == 1 && IsValidBedsideHeadTile(ctx.HomeLoc, p);
                        if (!bedsideOk)
                            return false;
                    }
                    if (!coveredByStarter && !ctx.LiveWalkableFloor.Contains(p))
                        return false;
                    if (ctx.HomeLoc.objects != null && ctx.HomeLoc.objects.ContainsKey(v))
                        return false;
                    if (ctx.HomeLoc.terrainFeatures != null && ctx.HomeLoc.terrainFeatures.ContainsKey(v))
                        return false;
                }
                else
                {
                    // Never lay a rug under player objects/chests or on top of player rugs
                    if (ctx.Blueprint.PlayerProtectedTiles.Contains(p))
                        return false;
                }
            }
        }

        // Solid pieces never land on a farmer or character standing inside
        if (!isRug)
        {
            Rectangle tileRect = new(tx, ty, tilesW, tilesH);
            foreach (var farmer in ctx.HomeLoc.farmers)
            {
                if (farmer != null && tileRect.Contains(farmer.TilePoint))
                    return false;
            }
            if (ctx.HomeLoc.characters != null)
            {
                for (int i = 0; i < ctx.HomeLoc.characters.Count; i++)
                {
                    var ch = ctx.HomeLoc.characters[i];
                    if (ch != null && tileRect.Contains(ch.TilePoint))
                        return false;
                }
            }
        }

        // Rule 2: Strict Plant Rules (corner-only, max cap, Manhattan >= 4 from plants & >= 3 from IndoorPots)
        if (isPlant)
        {
            if (starterToUpgrade == null && CountWallSides(ctx.Blueprint.ReachableFloor, tx, ty, tilesW, tilesH) < 2)
                return false;
            if (CountDecorativePlants(ctx.HomeLoc, ctx.Profile.ChildNpcId, ignoreStarterAt: starterToUpgrade) >= ctx.MaxPlantsAllowed)
                return false;
            if (ViolatesPlantSpacing(ctx.HomeLoc, tx, ty, ignore: starterToUpgrade))
                return false;
        }

        // Rule 4: Light separation Manhattan >= 3
        if (isLight && ViolatesLightSpacing(ctx.HomeLoc, tx, ty, ignore: starterToUpgrade))
            return false;

        // Rule 5: Guaranteed BFS connectivity after solid placement (exact 1:1 starter swap preserves connectivity trivially)
        if (!isRug && !allTilesCoveredByStarter
            && !PreservesIndoorConnectivity(ctx.LiveWalkableFloor, tx, ty, tilesW, tilesH, ctx.Blueprint.ExitTile))
            return false;

        // v9.4.0 Phase 2B.5 (A1 symmetric guard): placing a tall floor piece must never occlude an existing wall item.
        if (!isRug && incoming != null && ctx.HomeLoc.furniture != null)
        {
            int inFt = incoming.furniture_type.Value;
            int inSpriteH = Math.Max(1, incoming.defaultSourceRect.Height / 16);
            if (inFt == Furniture.fireplace || inSpriteH >= 3)
            {
                int inTopRow = ty + tilesH - inSpriteH;
                int inBottomRow = ty + tilesH - 1;
                for (int i = 0; i < ctx.HomeLoc.furniture.Count; i++)
                {
                    var exWall = ctx.HomeLoc.furniture[i];
                    if (exWall == null)
                        continue;
                    int exWallFt = exWall.furniture_type.Value;
                    if (exWallFt is not (Furniture.painting or Furniture.window or Furniture.sconce))
                        continue;
                    int exX = (int)exWall.TileLocation.X;
                    int exY = (int)exWall.TileLocation.Y;
                    int exW = Math.Max(1, Math.Max(exWall.getTilesWide(), exWall.boundingBox.Width / 64));
                    if (tx > exX + exW - 1 || tx + tilesW - 1 < exX)
                        continue;
                    int exWallSpriteH = Math.Max(1, exWall.defaultSourceRect.Height / 16);
                    int exWallBottomRow = exY + exWallSpriteH - 1;
                    bool rowsOverlap = exY <= inBottomRow && exWallBottomRow >= inTopRow;
                    if (!rowsOverlap)
                        continue;
                    if (inFt == Furniture.fireplace)
                        return false;
                    if (inSpriteH >= 3 && exWallSpriteH >= 2 && exWallBottomRow >= 2)
                        return false;
                }
            }
        }

        return true;
    }

    private static bool IsValidBedsideHeadTile(GameLocation homeLoc, Point p)
    {
        if (homeLoc.furniture == null)
            return false;
        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            if (homeLoc.furniture[i] is not BedFurniture bed)
                continue;
            int bx = (int)bed.TileLocation.X;
            int by = (int)bed.TileLocation.Y;
            int bw = Math.Max(2, bed.getTilesWide());
            if (p.Y == by && (p.X == bx - 1 || p.X == bx + bw))
                return true;
        }
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Anti-Clutter Helpers (Duplicates, Plants, Lights, HeldObjects, Geometry)
    // ─────────────────────────────────────────────────────────────────────────

    private static bool HasDuplicateDecorPiece(
        VignetteSessionContext ctx,
        string qualifiedId,
        bool allowDuplicatePair,
        bool isSconce,
        Point? incomingTile = null)
    {
        if (allowDuplicatePair || ctx.HomeLoc.furniture == null)
            return false;

        int existingCount = 0;
        Furniture? firstMatch = null;
        for (int i = 0; i < ctx.HomeLoc.furniture.Count; i++)
        {
            var f = ctx.HomeLoc.furniture[i];
            if (f == null || !IsModOwnedDecor(f, ctx.Profile.ChildNpcId))
                continue;
            if (string.Equals(f.QualifiedItemId, qualifiedId, StringComparison.OrdinalIgnoreCase))
            {
                // Starter placeholder of same ID doesn't block upgrading it
                if (f.modData != null && f.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
                    continue;
                existingCount++;
                firstMatch ??= f;
            }
        }

        if (isSconce)
            return existingCount >= 2;

        // v9.4.0 Phase 2B.5 (C3): allow up to 2 windows when they are in different rooms or separated >= 5 tiles.
        if (existingCount < 2 && incomingTile.HasValue && firstMatch != null && firstMatch.furniture_type.Value == Furniture.window)
        {
            Point exTile = firstMatch.TileLocation.ToPoint();
            int manhattan = Math.Abs(exTile.X - incomingTile.Value.X) + Math.Abs(exTile.Y - incomingTile.Value.Y);
            string? exRoom = null;
            string? inRoom = null;
            for (int i = 0; i < ctx.Blueprint.WallSpans.Count; i++)
            {
                var span = ctx.Blueprint.WallSpans[i];
                if (span.WallY == exTile.Y && exTile.X >= span.StartX && exTile.X <= span.EndX)
                    exRoom = span.RoomId;
                if (span.WallY == incomingTile.Value.Y && incomingTile.Value.X >= span.StartX && incomingTile.Value.X <= span.EndX)
                    inRoom = span.RoomId;
            }
            bool differentRoom = !string.IsNullOrWhiteSpace(exRoom) && !string.IsNullOrWhiteSpace(inRoom)
                && !string.Equals(exRoom, inRoom, StringComparison.OrdinalIgnoreCase);
            if (manhattan >= 5 || differentRoom)
                return false;
        }

        return existingCount >= 1;
    }

    internal static bool IsDecorativePlantId(string? qualifiedId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedId))
            return false;

        string raw = qualifiedId.StartsWith("(F)", StringComparison.OrdinalIgnoreCase)
            ? qualifiedId.Substring(3)
            : qualifiedId;

        if (int.TryParse(raw, out int num))
        {
            if (num is (>= 1376 and <= 1390) or 1294 or 1296 or 1297 or 1307 or 1747 or 1748)
                return true;
        }

        return raw.Contains("Plant", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("Flower", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("Tree", StringComparison.OrdinalIgnoreCase);
    }

    private static int CountDecorativePlants(GameLocation homeLoc, string childNpcId, Furniture? ignoreStarterAt)
    {
        if (homeLoc.furniture == null)
            return 0;

        int count = 0;
        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            var f = homeLoc.furniture[i];
            if (f == null || f == ignoreStarterAt)
                continue;
            if (!IsModOwnedDecor(f, childNpcId))
                continue;
            if (IsDecorativePlantId(f.QualifiedItemId))
                count++;
        }
        return count;
    }

    private static bool HasUpgradeableStarterPlantAtAny(GameLocation homeLoc, Vector2[] candidates)
    {
        if (homeLoc.furniture == null)
            return false;

        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            var f = homeLoc.furniture[i];
            if (f == null || f.modData == null || !f.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
                continue;
            if (!IsDecorativePlantId(f.QualifiedItemId))
                continue;
            for (int c = 0; c < candidates.Length; c++)
            {
                if (f.TileLocation == candidates[c])
                    return true;
            }
        }
        return false;
    }

    private static bool ViolatesPlantSpacing(GameLocation homeLoc, int tx, int ty, Furniture? ignore)
    {
        // Manhattan >= 4 from any other decorative plant
        if (homeLoc.furniture != null)
        {
            for (int i = 0; i < homeLoc.furniture.Count; i++)
            {
                var f = homeLoc.furniture[i];
                if (f == null || f == ignore)
                    continue;
                if (!IsDecorativePlantId(f.QualifiedItemId))
                    continue;
                int dist = Math.Abs(tx - (int)f.TileLocation.X) + Math.Abs(ty - (int)f.TileLocation.Y);
                if (dist < 4)
                    return true;
            }
        }

        // Manhattan >= 3 from any IndoorPot (player or child)
        if (homeLoc.objects != null)
        {
            foreach (var kv in homeLoc.objects.Pairs)
            {
                if (kv.Value is not IndoorPot)
                    continue;
                int dist = Math.Abs(tx - (int)kv.Key.X) + Math.Abs(ty - (int)kv.Key.Y);
                if (dist < 3)
                    return true;
            }
        }

        return false;
    }

    private static bool ViolatesLightSpacing(GameLocation homeLoc, int tx, int ty, Furniture? ignore)
    {
        if (homeLoc.furniture == null)
            return false;

        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            var f = homeLoc.furniture[i];
            if (f == null || f == ignore)
                continue;
            int ft = f.furniture_type.Value;
            if (ft is not (Furniture.lamp or Furniture.sconce or Furniture.fireplace))
                continue;
            int dist = Math.Abs(tx - (int)f.TileLocation.X) + Math.Abs(ty - (int)f.TileLocation.Y);
            if (dist < 3)
                return true;
        }
        return false;
    }

    private static string? ResolveBestHeldObject(string? preferredQid, GrownChildDecorTheme theme)
    {
        if (!string.IsNullOrWhiteSpace(preferredQid) && GrownChildDecorThemes.IsValidVanillaObjectId(preferredQid))
            return preferredQid;
        if (GrownChildDecorThemes.IsValidVanillaObjectId(theme.TableHeldItem1))
            return theme.TableHeldItem1;
        if (GrownChildDecorThemes.IsValidVanillaObjectId(theme.TableHeldItem2))
            return theme.TableHeldItem2;
        if (GrownChildDecorThemes.IsValidVanillaObjectId(theme.TableHeldItem3))
            return theme.TableHeldItem3;
        return "(O)395"; // Coffee guaranteed vanilla fallback
    }

    private static HashSet<Point> BuildLiveWalkableFloor(GameLocation homeLoc, InteriorBlueprintMap bp)
    {
        var live = new HashSet<Point>(bp.ReachableFloor);

        if (homeLoc.objects != null)
        {
            foreach (var kv in homeLoc.objects.Pairs)
            {
                if (kv.Value != null)
                    live.Remove(kv.Key.ToPoint());
            }
        }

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
                int tx = (int)f.TileLocation.X;
                int ty = (int)f.TileLocation.Y;
                int tw = Math.Max(1, Math.Max(f.getTilesWide(), f.boundingBox.Width / 64));
                int th = Math.Max(1, Math.Max(f.getTilesHigh(), f.boundingBox.Height / 64));
                for (int dx = 0; dx < tw; dx++)
                {
                    for (int dy = 0; dy < th; dy++)
                        live.Remove(new Point(tx + dx, ty + dy));
                }
            }
        }

        // Keep only the main door-connected component so a pre-existing player-blocked pocket never breaks connectivity checks
        Point seed = bp.EntrySeedTile;
        if (!live.Contains(seed))
        {
            int bestSq = int.MaxValue;
            foreach (Point p in live)
            {
                int dx = p.X - bp.ExitTile.X;
                int dy = p.Y - bp.ExitTile.Y;
                int dSq = dx * dx + dy * dy;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    seed = p;
                }
            }
        }
        if (live.Count == 0 || !live.Contains(seed))
            return live;

        var connected = new HashSet<Point>(live.Count) { seed };
        var q = new Queue<Point>(live.Count);
        q.Enqueue(seed);
        while (q.Count > 0)
        {
            Point cur = q.Dequeue();
            for (int i = 0; i < ExistingCardinalOffsets.Length; i++)
            {
                Point next = new(cur.X + ExistingCardinalOffsets[i].X, cur.Y + ExistingCardinalOffsets[i].Y);
                if (!live.Contains(next) || connected.Contains(next))
                    continue;
                connected.Add(next);
                q.Enqueue(next);
            }
        }
        return connected;
    }

    private static int CountWallSides(IReadOnlySet<Point> reachableFloor, int tx, int ty, int tw, int th)
    {
        bool nBlocked = true;
        bool sBlocked = true;
        bool wBlocked = true;
        bool eBlocked = true;

        for (int dx = 0; dx < tw; dx++)
        {
            if (reachableFloor.Contains(new Point(tx + dx, ty - 1))) nBlocked = false;
            if (reachableFloor.Contains(new Point(tx + dx, ty + th))) sBlocked = false;
        }
        for (int dy = 0; dy < th; dy++)
        {
            if (reachableFloor.Contains(new Point(tx - 1, ty + dy))) wBlocked = false;
            if (reachableFloor.Contains(new Point(tx + tw, ty + dy))) eBlocked = false;
        }

        return (nBlocked ? 1 : 0) + (sBlocked ? 1 : 0) + (wBlocked ? 1 : 0) + (eBlocked ? 1 : 0);
    }

    private static int CountOpenPerimeter(HashSet<Point> liveWalkable, int tx, int ty, int tw, int th)
    {
        int open = 0;
        for (int dx = 0; dx < tw; dx++)
        {
            if (liveWalkable.Contains(new Point(tx + dx, ty - 1))) open++;
            if (liveWalkable.Contains(new Point(tx + dx, ty + th))) open++;
        }
        for (int dy = 0; dy < th; dy++)
        {
            if (liveWalkable.Contains(new Point(tx - 1, ty + dy))) open++;
            if (liveWalkable.Contains(new Point(tx + tw, ty + dy))) open++;
        }
        return open;
    }

    private static int ComputeMinAutoFloorDistSq(GameLocation homeLoc, string childNpcId, int tx, int ty)
    {
        int minSq = 100;
        if (homeLoc.furniture == null)
            return minSq;

        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            var ex = homeLoc.furniture[i];
            if (ex == null || !IsAutoDecorOfChild(ex, childNpcId))
                continue;
            int ft = ex.furniture_type.Value;
            if (ft is Furniture.rug or Furniture.painting or Furniture.window or Furniture.sconce)
                continue;
            int dx = tx - (int)ex.TileLocation.X;
            int dy = ty - (int)ex.TileLocation.Y;
            minSq = Math.Min(minSq, dx * dx + dy * dy);
        }
        return minSq;
    }

    private static int ComputeMinHorizontalWallSpacing(GameLocation homeLoc, int tx, int ty, int tw)
    {
        int minGap = 20;
        if (homeLoc.furniture == null)
            return minGap;

        for (int i = 0; i < homeLoc.furniture.Count; i++)
        {
            var ex = homeLoc.furniture[i];
            if (ex == null)
                continue;
            int ft = ex.furniture_type.Value;
            if (ft is not (Furniture.painting or Furniture.window or Furniture.sconce))
                continue;
            if (Math.Abs((int)ex.TileLocation.Y - ty) > 1)
                continue;
            int exStart = (int)ex.TileLocation.X;
            int exEnd = exStart + Math.Max(1, ex.getTilesWide()) - 1;
            int candEnd = tx + tw - 1;
            int gap = candEnd < exStart
                ? (exStart - candEnd - 1)
                : (tx > exEnd ? (tx - exEnd - 1) : -1);
            minGap = Math.Min(minGap, gap);
        }
        return minGap;
    }
}
