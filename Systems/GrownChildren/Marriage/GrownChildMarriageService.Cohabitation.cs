using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMarriageService
{
    private void TickMarriedPartnerDailyLife(GameLocation terrLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        string cottageName = profile.AssignedCottageIndoorsName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cottageName))
            return;

        var cottageLoc = Game1.getLocationFromName(cottageName);
        if (cottageLoc == null)
            return;

        bool isAllSeason = GrownChildTerritoryHelper.IsAllSeasonTerritory(terrLoc);
        bool isRaining = Game1.IsRainingHere(terrLoc);
        bool isWinter = !isAllSeason && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);
        int dow = Game1.dayOfMonth % 7; // 6=Sat, 0=Sun
        bool isWeekend = dow == 6 || dow == 0;
        bool qaKeepActive = _qaVisitKeepUntilTick.TryGetValue(profile.ChildNpcId, out ulong keepUntil) && gameTick < keepUntil;

        // QA help grace timer keeps partner actively helping & following in child's territory regardless of hour
        if (qaKeepActive && ReferenceEquals(partner.currentLocation, terrLoc))
        {
            TickPartnerTerritoryHelp(terrLoc, childNpc, partner, profile, gameTick, includeFarmHelp: true);
            return;
        }

        // v13.2.0 The shop: the morning behind the counter, a hand in the afternoon, and the walk of the day off
        if (TickPartnerShop(cottageLoc, childNpc, partner, profile, gameTick))
            return;

        // 06:00-07:30: Lively morning together inside home — cook breakfast at kitchen (4,5), serve to child with warm reply, then stroll!
        if (Game1.timeOfDay < 730)
        {
            if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false))
                return;
            if (!TickPartnerMorningBreakfast(cottageLoc, childNpc, partner, profile, gameTick))
            {
                GrownChildHouseholdRoutineService.Instance.TickIndoorLivingWanderForNpc(partner, cottageLoc, $"partner:{partner.Name}", gameTick);
            }
            return;
        }

        // 07:30-11:30: Shared morning life!
        if (Game1.timeOfDay < 1130)
        {
            if (isRaining || isWinter)
            {
                // Rain / Winter: both stay warmly inside the home strolling together + physically walk to water indoor pots + daily couple bonus
                if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false))
                    return;
                bool tendingPot = false;
                if (GrownChildTerritoryHelper.CanPerformFarming(profile))
                {
                    foreach (var (potTile, pot) in GrownChildMiniFarmService.GetOwnedIndoorPots(cottageLoc, profile.ChildNpcId))
                    {
                        if (pot.hoeDirt.Value?.crop != null && !pot.hoeDirt.Value.crop.dead.Value && pot.hoeDirt.Value.state.Value == HoeDirt.dry)
                        {
                            string potKey = $"pot:{profile.ChildNpcId}:{(int)potTile.X},{(int)potTile.Y}";
                            float potDist = Vector2.Distance(partner.Tile, potTile);
                            if (potDist <= 2.3f)
                            {
                                ResetIndoorPartnerTaskTimer(potKey);
                                partner.controller = null;
                                partner.Halt();
                                partner.faceGeneralDirection(potTile * 64f);
                                pot.Water();
                                ToolAnimationService.PlayWateringCanPour(cottageLoc, partner, potTile.ToPoint());
                                partner.doEmote(20);
                            }
                            else if (TrackIndoorPartnerStuckOrTimeout(potKey, partner, gameTick, maxStuckTicks: 105, maxTotalTicks: 300UL))
                            {
                                // Unreachable indoor pot (e.g. boxed in by furniture) -> skip cleanly instead of stalling all morning!
                                partner.controller = null;
                                partner.Halt();
                                continue;
                            }
                            else if (partner.controller == null)
                            {
                                Point adjPot = FindViewportFreeStandTile(cottageLoc, potTile.ToPoint(), partner.TilePoint, partner);
                                if (adjPot == Point.Zero || !TryStartAStarWalk(cottageLoc, partner, adjPot))
                                    continue;
                            }
                            tendingPot = true;
                            break;
                        }
                    }
                }
                if (!tendingPot)
                {
                    if (childNpc.currentLocation == cottageLoc && Vector2.Distance(partner.Tile, childNpc.Tile) > 3.4f)
                        TickPartnerFollowChild(cottageLoc, childNpc, partner, profile, gameTick);
                    else
                        GrownChildHouseholdRoutineService.Instance.TickIndoorLivingWanderForNpc(partner, cottageLoc, $"partner:{partner.Name}", gameTick);
                }
                return;
            }

            // Sunny non-winter 07:30-11:30: Come out to territory together, help water/harvest/pet/clear, and physically follow the child!
            if (!ReferenceEquals(partner.currentLocation, terrLoc) && !_partnerReleasedAfternoonToday.Contains(profile.ChildNpcId))
            {
                if (childNpc.currentLocation == cottageLoc)
                {
                    if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false))
                        return;
                    TickPartnerFollowChild(cottageLoc, childNpc, partner, profile, gameTick);
                    return;
                }

                if (!TryBringPartnerOutToTerritory(terrLoc, cottageLoc, childNpc, partner, profile, out bool partnerDoorWalking))
                {
                    if (partnerDoorWalking)
                        return;
                    if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false))
                        return;
                    GrownChildHouseholdRoutineService.Instance.TickIndoorLivingWanderForNpc(partner, cottageLoc, $"partner:{partner.Name}", gameTick);
                    return;
                }
            }

            if (ReferenceEquals(partner.currentLocation, terrLoc))
            {
                TickPartnerTerritoryHelp(terrLoc, childNpc, partner, profile, gameTick, includeFarmHelp: true);

                if (!_triggeredVisitBanterToday.Contains(profile.ChildNpcId)
                    && ReferenceEquals(childNpc.currentLocation, terrLoc)
                    && Vector2.Distance(partner.Tile, childNpc.Tile) <= 9f
                    && Game1.getOnlineFarmers().Any(f => ReferenceEquals(f?.currentLocation, terrLoc)))
                {
                    _triggeredVisitBanterToday.Add(profile.ChildNpcId);
                    AmbientTownBanterService.Instance.TryTriggerCourtshipOrMarriedBanter(profile, childNpc, partner, isMarried: true, gameTick);
                }
            }
            return;
        }

        // 11:30-15:30: Only partners with a real valley shop/clinic/work duty visit town on sunny weekdays;
        // on weekends, rain/winter, or for non-shopkeeper partners, they stay living with the child at home/territory!
        if (Game1.timeOfDay < 1530)
        {
            // v9.3.11 (point 12): only when the partner's shop really opens today (no shift at a closed counter)
            bool hasTownDutyToday = !isRaining && !isWinter && !isWeekend && ShopDutyDetector.IsValleyShopOpenToday(partner);
            if (hasTownDutyToday)
            {
                if (_partnerReleasedAfternoonToday.Contains(profile.ChildNpcId))
                    return;
                // v9.5.0 (M-07): the hop to the valley shift waits until no online farmer watches; meanwhile life goes on at home
                if (ReleasePartnerBackToValleySchedule(partner, requireUnobserved: true))
                {
                    _partnerReleasedAfternoonToday.Add(profile.ChildNpcId);
                    return;
                }
            }

            // Stay with the child in their territory or inside their home
            if (ReferenceEquals(childNpc.currentLocation, terrLoc) && !isRaining && !isWinter)
            {
                // v9.3.3 Ensure partner actually steps out onto terrLoc if still indoors before ticking zone clearing!
                if (!ReferenceEquals(partner.currentLocation, terrLoc))
                    TryBringPartnerOutToTerritory(terrLoc, cottageLoc, childNpc, partner, profile, out _);

                if (ReferenceEquals(partner.currentLocation, terrLoc))
                    TickPartnerTerritoryHelp(terrLoc, childNpc, partner, profile, gameTick, includeFarmHelp: false);
            }
            else
            {
                if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false))
                    return;
                if (childNpc.currentLocation == cottageLoc && Vector2.Distance(partner.Tile, childNpc.Tile) > 3.2f)
                    TickPartnerFollowChild(cottageLoc, childNpc, partner, profile, gameTick);
                else
                    GrownChildHouseholdRoutineService.Instance.TickIndoorLivingWanderForNpc(partner, cottageLoc, $"partner:{partner.Name}", gameTick);
            }
            return;
        }

        // 15:30-24:00: Living together inside the Big Cottage! (Watchdog re-locks every 15 ticks so SDV never pulls them away!)
        if (!_partnerReturnedEveningToday.Contains(profile.ChildNpcId))
        {
            _partnerReturnedEveningToday.Add(profile.ChildNpcId);
            if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: Game1.currentLocation == cottageLoc))
                return;
        }
        else
        {
            if (!EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false))
                return;
        }

        // 15:30-21:20: Lively evening inside Big Cottage — warm dinner cooking (17:30-19:30), affectionate couple gesture, & full cross-room stroll!
        if (Game1.timeOfDay < 2130)
        {
            if (TickPartnerEveningLife(cottageLoc, childNpc, partner, profile, gameTick))
                return;

            if (!_partnerEveningCareDoneToday.Contains(profile.ChildNpcId)
                && childNpc.currentLocation == cottageLoc
                && Vector2.Distance(partner.Tile, childNpc.Tile) > 4.2f
                && partner.controller == null)
            {
                TickPartnerFollowChild(cottageLoc, childNpc, partner, profile, gameTick);
            }
            else
            {
                GrownChildHouseholdRoutineService.Instance.TickIndoorLivingWanderForNpc(partner, cottageLoc, $"partner:{partner.Name}", gameTick);
            }
            return;
        }

        TickMarriedPartnerEvening(partner, profile, gameTick, cottageLoc);
    }

    /// <summary>Second half of <see cref="TickMarriedPartnerDailyLife"/>: from 21:30, bed time and the rest of the night.</summary>
    private void TickMarriedPartnerEvening(NPC partner, GrownChildProfile profile, ulong gameTick, GameLocation cottageLoc)
    {
        // 21:30+: Walk physically to the right side of the Big Cottage Double Bed (safely evacuated before XML save!)
        if (!_partnerSentToBedTonight.Contains(profile.ChildNpcId) && partner.currentLocation == cottageLoc)
        {
            if (cottageLoc is DecoratableLocation decor)
            {
                var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(cottageLoc);
                var reachFilter = indoorReach.Count > 0 ? indoorReach : null;
                var backLayer = cottageLoc.map?.GetLayer("Back");

                bool IsValidBedTile(Point p)
                {
                    if (!cottageLoc.isTileOnMap(p.ToVector2()))
                        return false;
                    if (backLayer == null || p.X < 0 || p.Y < 0 || p.X >= backLayer.LayerWidth || p.Y >= backLayer.LayerHeight || backLayer.Tiles[p.X, p.Y] == null)
                        return false;
                    return reachFilter == null || reachFilter.Contains(p) || GrownChildTerritoryHelper.HasReachableAdjacentTile(reachFilter, p);
                }

                var doubleBed = decor.furniture.OfType<BedFurniture>()
                    .FirstOrDefault(b => b != null && b.bedType == BedFurniture.BedType.Double);
                var anyBed = doubleBed ?? decor.furniture.OfType<BedFurniture>().FirstOrDefault(b => b != null);
                // v9.5.0 (M-05): walked entry onto the RIGHT column of the double bed (the child takes the LEFT one).
                if (doubleBed != null && TickPartnerBedEntry(cottageLoc, doubleBed, partner, profile, reachFilter, gameTick))
                    return;

                if (anyBed != null)
                {
                    Point spot = anyBed.GetBedSpot();
                    Point partnerBedSpot;
                    if (doubleBed != null && IsValidBedTile(new Point(spot.X + 1, spot.Y)))
                    {
                        partnerBedSpot = new Point(spot.X + 1, spot.Y);
                    }
                    else
                    {
                        partnerBedSpot = FindViewportFreeStandTile(cottageLoc, spot, partner.TilePoint, partner, maxRadius: 2, reachable: reachFilter);
                        if (partnerBedSpot == Point.Zero && reachFilter != null)
                            partnerBedSpot = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, spot);
                        if (partnerBedSpot == Point.Zero || !cottageLoc.isTileOnMap(partnerBedSpot.ToVector2()))
                            partnerBedSpot = partner.TilePoint;
                    }

                    Point approach = FindViewportFreeStandTile(cottageLoc, partnerBedSpot, partnerBedSpot, partner, maxRadius: 2, reachable: reachFilter);
                    if (approach == Point.Zero && reachFilter != null)
                        approach = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, partnerBedSpot);
                    Point walkTarget = approach != Point.Zero ? approach : partnerBedSpot;

                    string bedKey = $"bed:{profile.ChildNpcId}";
                    bool arrivedAtBed = Vector2.Distance(partner.Tile, walkTarget.ToVector2()) <= 1.25f
                        || Vector2.Distance(partner.Tile, partnerBedSpot.ToVector2()) <= 1.5f;
                    if (arrivedAtBed
                        || TrackIndoorPartnerStuckOrTimeout(bedKey, partner, gameTick, maxStuckTicks: 120, maxTotalTicks: 420UL))
                    {
                        ResetIndoorPartnerTaskTimer(bedKey);
                        GrownChildNavigationService.Instance.ClearWatch(partner.Name, partner);
                        _partnerSentToBedTonight.Add(profile.ChildNpcId);
                        partner.controller = null;
                        partner.Halt();
                        partner.faceDirection(2);
                        partner.doEmote(24);
                    }
                    else
                    {
                        var bedNav = GrownChildNavigationService.Instance.TickNavigationWatchdog(
                            partner,
                            cottageLoc,
                            walkTarget,
                            gameTick,
                            isIntermediateLeg: false,
                            profile: profile,
                            maxExpansions: 2500);

                        if (bedNav == NavigationWatchdogAction.AbortOrAdvanceLeg)
                        {
                            ResetIndoorPartnerTaskTimer(bedKey);
                            GrownChildNavigationService.Instance.ClearWatch(partner.Name, partner);
                            _partnerSentToBedTonight.Add(profile.ChildNpcId);
                            partner.controller = null;
                            partner.Halt();
                            partner.faceDirection(2);
                            partner.doEmote(24);
                        }
                        else if (partner.controller == null)
                        {
                            bool startedBedWalk = walkTarget != Point.Zero
                                && (GrownChildNavigationService.Instance.TryAssignPath(partner, cottageLoc, walkTarget, avoidOccupiedTiles: true, maxExpansions: 2500, preserveWatchProgress: true)
                                    || GrownChildNavigationService.Instance.TryAssignPath(partner, cottageLoc, walkTarget, avoidOccupiedTiles: false, maxExpansions: 2500, preserveWatchProgress: true));
                            if (!startedBedWalk)
                            {
                                ResetIndoorPartnerTaskTimer(bedKey);
                                GrownChildNavigationService.Instance.ClearWatch(partner.Name, partner);
                                _partnerSentToBedTonight.Add(profile.ChildNpcId);
                                partner.controller = null;
                                partner.Halt();
                                partner.faceDirection(2);
                                partner.doEmote(24);
                            }
                        }
                    }
                }
                else
                {
                    _partnerSentToBedTonight.Add(profile.ChildNpcId);
                }
            }
        }
    }

    private bool TryBringPartnerOutToTerritory(GameLocation terrLoc, GameLocation cottageLoc, NPC childNpc, NPC partner, GrownChildProfile profile, out bool walking)
    {
        walking = false;
        var terrReachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
        var reachFilter = terrReachable.Count > 0 ? terrReachable : null;

        if (!GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, terrLoc))
        {
            Point besideChild = ReferenceEquals(childNpc.currentLocation, terrLoc)
                ? FindViewportFreeStandTile(terrLoc, new Point(childNpc.TilePoint.X + 1, childNpc.TilePoint.Y), childNpc.TilePoint, partner, maxRadius: 3, reachable: reachFilter)
                : Point.Zero;
            if (besideChild == Point.Zero)
                return false;
            // v9.5.0 (M-07): walk out through the cottage door; the hop to a territory on another map waits until unobserved
            return TickPartnerCottageDoorExit(cottageLoc, terrLoc, besideChild, partner, profile, out walking);
        }

        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        if (porch == Point.Zero)
            porch = GrownChildTerritoryHelper.ResolveReachabilitySeedTile(terrLoc, profile);
        if (porch == Point.Zero)
            return false;

        Point stand = FindViewportFreeStandTile(terrLoc, new Point(porch.X + 1, porch.Y + 1), porch, partner, maxRadius: 3, reachable: reachFilter);
        if (stand == Point.Zero && (reachFilter == null || reachFilter.Contains(porch)))
            stand = porch;
        if (stand == Point.Zero)
            stand = GrownChildTerritoryHelper.ResolveReachabilitySeedTile(terrLoc, profile);
        if (stand == Point.Zero)
            return false;

        // v9.5.0 (M-07): real walk to the cottage exit door, then a normal door crossing onto the porch side
        return TickPartnerCottageDoorExit(cottageLoc, terrLoc, stand, partner, profile, out walking);
    }

    /// <summary>
    /// v9.0.0 Married partner's territory priorities, one step per partner tick: watering / animal care first
    /// (<see cref="TickPartnerFarmHelpStep"/>), then helping clear the zone through the Work Director (same safety rules,
    /// materials into the child's Backpack), and only when neither has work, the follow-child stroll. While the partner
    /// holds a zone order the stroll never runs, so the two never fight over <c>partner.controller</c>.
    /// </summary>
    private void TickPartnerTerritoryHelp(GameLocation terrLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick, bool includeFarmHelp)
    {
        var director = GrownChildTerritoryWorkDirector.Instance;
        // v9.2.0 Gentle auto-rescue if partner is stranded off the BFS walkable area (e.g. cliff edge)
        if (GrownChildTerritoryHelper.TryRescueNpcIfOffReachableArea(terrLoc, partner, profile, "partner:help"))
        {
            if (director.HasActivePartnerZoneOrder(profile.ChildNpcId))
                director.ClearPartnerZoneStateForChild(profile.ChildNpcId, resetDailyCount: false);
            return;
        }

        if (includeFarmHelp && TickPartnerFarmHelpStep(terrLoc, partner, profile, isMarried: true, gameTick))
        {
            // Crops / animals outrank the zone: drop any zone order so its reservation does not block the child
            if (director.HasActivePartnerZoneOrder(profile.ChildNpcId))
                director.ClearPartnerZoneStateForChild(profile.ChildNpcId, resetDailyCount: false);
            return;
        }

        if (director.TickPartnerZoneClearing(terrLoc, partner, profile, gameTick, (int)PartnerTickInterval))
            return;

        TickPartnerFollowChild(terrLoc, childNpc, partner, profile, gameTick);
    }

    /// <summary>Plays a household sound cue; a missing cue is logged at Trace instead of being silently swallowed.</summary>
    private static void PlayPartnerHouseholdSound(GameLocation? loc, string cue, Vector2? tile = null)
    {
        if (loc == null)
            return;
        try
        {
            if (tile.HasValue)
                loc.playSound(cue, tile.Value);
            else
                loc.playSound(cue);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Marriage] Sound '{cue}' skipped on '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
        }
    }

    private static bool TryStartAStarWalk(GameLocation loc, NPC npc, Point goalTile)
    {
        if (loc == null || npc == null || goalTile == Point.Zero)
            return false;

        if (loc.IsOutdoors)
            NpcActionExecutor.AutoOpenNearbyGate(loc, npc);

        if (GrownChildNavigationService.Instance.TryAssignPath(npc, loc, goalTile, avoidOccupiedTiles: true, maxExpansions: 6500))
            return true;

        return GrownChildNavigationService.Instance.TryAssignPath(npc, loc, goalTile, avoidOccupiedTiles: false, maxExpansions: 6500);
    }

    /// <summary>
    /// v9.5.0 (M-05): walks the partner to the free tile beside the RIGHT column of the double bed and then 1-2 tiles onto
    /// the mattress (public <c>EnableBedExitNoClip</c>, ZERO teleport). Returns false when the caller must use the old
    /// "rest beside the bed" logic (entry blocked, unreachable or timed out).
    /// </summary>
    private bool TickPartnerBedEntry(GameLocation cottageLoc, BedFurniture doubleBed, NPC partner, GrownChildProfile profile, IReadOnlySet<Point>? reachFilter, ulong gameTick)
    {
        if (_partnerBedEntryFallbackTonight.Contains(profile.ChildNpcId))
            return false;

        string entryKey = $"bedentry:{profile.ChildNpcId}";
        void FinishResting()
        {
            ResetIndoorPartnerTaskTimer(entryKey);
            GrownChildBedEntryHelper.Clear(partner.Name);
            GrownChildNavigationService.Instance.ClearWatch(partner.Name, partner);
            _partnerSentToBedTonight.Add(profile.ChildNpcId);
            partner.controller = null;
            partner.Halt();
            partner.faceDirection(2);
            partner.doEmote(24);
        }
        bool FallBack()
        {
            ResetIndoorPartnerTaskTimer(entryKey);
            GrownChildNavigationService.Instance.ClearWatch(partner.Name, partner);
            _partnerBedEntryFallbackTonight.Add(profile.ChildNpcId);
            partner.controller = null;
            return false;
        }

        var status = GrownChildBedEntryHelper.Tick(partner, gameTick);
        if (status == GrownChildBedEntryHelper.BedEntryStatus.InProgress)
            return true;
        if (status != GrownChildBedEntryHelper.BedEntryStatus.None)
        {
            FinishResting();
            return true;
        }

        if (!GrownChildBedEntryHelper.TryResolveBedEntry(cottageLoc, doubleBed, GrownChildBedEntryHelper.SideRight, reachFilter, partner, out Point entryTile, out Point inBedTile))
            return FallBack();

        if (partner.TilePoint == entryTile)
        {
            ResetIndoorPartnerTaskTimer(entryKey);
            if (!GrownChildBedEntryHelper.TryBeginWalkIntoBed(partner, cottageLoc, entryTile, inBedTile, gameTick))
                FinishResting();
            return true;
        }

        if (TrackIndoorPartnerStuckOrTimeout(entryKey, partner, gameTick, maxStuckTicks: 120, maxTotalTicks: 420UL))
            return FallBack();

        var nav = GrownChildNavigationService.Instance.TickNavigationWatchdog(
            partner,
            cottageLoc,
            entryTile,
            gameTick,
            isIntermediateLeg: false,
            profile: profile,
            maxExpansions: 2500);
        if (nav == NavigationWatchdogAction.AbortOrAdvanceLeg)
            return FallBack();

        if (partner.controller == null
            && !GrownChildNavigationService.Instance.TryAssignPath(partner, cottageLoc, entryTile, avoidOccupiedTiles: true, maxExpansions: 2500, preserveWatchProgress: true)
            && !GrownChildNavigationService.Instance.TryAssignPath(partner, cottageLoc, entryTile, avoidOccupiedTiles: false, maxExpansions: 2500, preserveWatchProgress: true))
            return FallBack();

        return true;
    }

    private bool TrackIndoorPartnerStuckOrTimeout(string taskKey, NPC partner, ulong gameTick, int maxStuckTicks = 150, ulong maxTotalTicks = 600UL)
    {
        if (!_partnerIndoorTaskStartedTick.TryGetValue(taskKey, out ulong started))
        {
            _partnerIndoorTaskStartedTick[taskKey] = gameTick;
            _partnerIndoorLastTile[taskKey] = partner.Tile;
            _partnerIndoorStuckTicks[taskKey] = 0;
            return false;
        }

        int stuck = _partnerIndoorStuckTicks.TryGetValue(taskKey, out int prevStuck) ? prevStuck : 0;
        if (_partnerIndoorLastTile.TryGetValue(taskKey, out Vector2 lastT) && Vector2.Distance(partner.Tile, lastT) < 0.08f)
            stuck += (int)PartnerTickInterval;
        else
            stuck = 0;

        _partnerIndoorLastTile[taskKey] = partner.Tile;
        _partnerIndoorStuckTicks[taskKey] = stuck;
        return stuck >= maxStuckTicks || gameTick >= started + maxTotalTicks;
    }

    private void ResetIndoorPartnerTaskTimer(string taskKey)
    {
        _partnerIndoorTaskStartedTick.Remove(taskKey);
        _partnerIndoorLastTile.Remove(taskKey);
        _partnerIndoorStuckTicks.Remove(taskKey);
    }

    private bool TickPartnerMorningBreakfast(GameLocation cottageLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        int phase = _partnerBreakfastPhase.TryGetValue(profile.ChildNpcId, out int p) ? p : 0;
        if (phase >= 4)
            return false;

        string taskKey = $"breakfast:{profile.ChildNpcId}:{phase}";
        var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(cottageLoc);
        var reachFilter = indoorReach.Count > 0 ? indoorReach : null;
        Point rawKitchen = GrownChildBuildingCatalogService.IsFarmHouse1Layout(cottageLoc)
            ? new Point(4, 5)
            : new Point(3, 5);
        Point kitchenSpot = FindViewportFreeStandTile(cottageLoc, rawKitchen, partner.TilePoint, partner, maxRadius: 2, reachable: reachFilter);
        if (kitchenSpot == Point.Zero && reachFilter != null)
            kitchenSpot = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, rawKitchen);

        if (phase == 0)
        {
            if (kitchenSpot != Point.Zero && Vector2.Distance(partner.Tile, kitchenSpot.ToVector2()) <= 1.6f)
            {
                ResetIndoorPartnerTaskTimer(taskKey);
                partner.controller = null;
                partner.Halt();
                partner.faceDirection(0); // Face stove/counter
                partner.doEmote(56);
                if (Game1.currentLocation == cottageLoc)
                {
                    PlayPartnerHouseholdSound(cottageLoc, "dwop");
                }
                _partnerBreakfastPhase[profile.ChildNpcId] = 1;
                _partnerCookUntilTick[profile.ChildNpcId] = gameTick + 65UL;
            }
            else if (TrackIndoorPartnerStuckOrTimeout(taskKey, partner, gameTick))
            {
                ResetIndoorPartnerTaskTimer(taskKey);
                partner.controller = null;
                partner.Halt();
                _partnerBreakfastPhase[profile.ChildNpcId] = 2;
            }
            else if (partner.controller == null)
            {
                if (kitchenSpot == Point.Zero || !TryStartAStarWalk(cottageLoc, partner, kitchenSpot))
                {
                    ResetIndoorPartnerTaskTimer(taskKey);
                    _partnerBreakfastPhase[profile.ChildNpcId] = 2;
                }
            }
            return true;
        }

        if (phase == 1)
        {
            if (_partnerCookUntilTick.TryGetValue(profile.ChildNpcId, out ulong cookDone) && gameTick < cookDone)
                return true;
            _partnerBreakfastPhase[profile.ChildNpcId] = 2;
            return true;
        }

        if (phase == 2)
        {
            if (childNpc.currentLocation != cottageLoc)
            {
                ResetIndoorPartnerTaskTimer(taskKey);
                _partnerBreakfastPhase[profile.ChildNpcId] = 4;
                return false;
            }

            if (Vector2.Distance(partner.Tile, childNpc.Tile) <= 2.4f)
            {
                ResetIndoorPartnerTaskTimer(taskKey);
                partner.controller = null;
                partner.Halt();
                partner.faceGeneralDirection(childNpc.Position);
                partner.doEmote(20);
                childNpc.faceGeneralDirection(partner.Position);

                if (Game1.currentLocation == cottageLoc)
                {
                    int bv = 1 + (Math.Abs(Game1.Date.TotalDays + profile.SlotIndex) % 3);
                    string pLine = I18n.Get($"grown_child.married.partner_breakfast.v{bv}", new
                    {
                        childName = profile.DisplayName,
                        partnerName = partner.displayName ?? partner.Name
                    });
                    ModEntry.ConversationBridge.ShowCompanionBubble(partner, pLine, 4200);
                    BubbleBreathingDirector.Instance.RecordSpeech(cottageLoc, partner, gameTick, 4200, isPrioritySpeech: false);

                    string capturedChildId = profile.ChildNpcId;
                    string capturedPartnerName = partner.displayName ?? partner.Name;
                    int rv = 1 + (Math.Abs(Game1.Date.TotalDays) % 2);
                    DelayedAction.functionAfterDelay(() =>
                    {
                        if (!Context.IsWorldReady) return;
                        var cNpc = Game1.getCharacterFromName(capturedChildId, mustBeVillager: false);
                        if (cNpc == null || cNpc.IsInvisible || cNpc.currentLocation != cottageLoc) return;
                        cNpc.doEmote(20);
                        string cLine = I18n.Get($"grown_child.married.child_breakfast_reply.v{rv}", new
                        {
                            partnerName = capturedPartnerName,
                            childName = profile.DisplayName
                        });
                        ModEntry.ConversationBridge.ShowCompanionBubble(cNpc, cLine, 3800);
                        BubbleBreathingDirector.Instance.RecordSpeech(cottageLoc, cNpc, ModEntry.CurrentTick, 3800, isPrioritySpeech: false);
                    }, 1500);
                }

                _partnerBreakfastPhase[profile.ChildNpcId] = 4;
                return true;
            }
            else if (TrackIndoorPartnerStuckOrTimeout(taskKey, partner, gameTick))
            {
                ResetIndoorPartnerTaskTimer(taskKey);
                partner.controller = null;
                partner.Halt();
                _partnerBreakfastPhase[profile.ChildNpcId] = 4;
                return false;
            }
            else if (partner.controller == null)
            {
                Point adj = FindViewportFreeStandTile(cottageLoc, childNpc.TilePoint, partner.TilePoint, partner, maxRadius: 2, reachable: reachFilter);
                if (adj == Point.Zero || !TryStartAStarWalk(cottageLoc, partner, adj))
                {
                    ResetIndoorPartnerTaskTimer(taskKey);
                    _partnerBreakfastPhase[profile.ChildNpcId] = 4;
                }
            }
            return true;
        }

        _partnerBreakfastPhase[profile.ChildNpcId] = 4;
        return false;
    }

    private bool TickPartnerEveningLife(GameLocation cottageLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        // 1. Warm dinner prep at FarmHouse1 kitchen (4,5) between 17:30 and 19:30 once per day
        if (Game1.timeOfDay >= 1730 && Game1.timeOfDay < 1930 && !_partnerDinnerDoneToday.Contains(profile.ChildNpcId))
        {
            string dinnerKey = $"dinner:{profile.ChildNpcId}";
            var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(cottageLoc);
            var reachFilter = indoorReach.Count > 0 ? indoorReach : null;
            Point rawKitchen = GrownChildBuildingCatalogService.IsFarmHouse1Layout(cottageLoc)
                ? new Point(4, 5)
                : new Point(3, 5);
            Point kitchenSpot = FindViewportFreeStandTile(cottageLoc, rawKitchen, partner.TilePoint, partner, maxRadius: 2, reachable: reachFilter);
            if (kitchenSpot == Point.Zero && reachFilter != null)
                kitchenSpot = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, rawKitchen);

            if (kitchenSpot != Point.Zero && Vector2.Distance(partner.Tile, kitchenSpot.ToVector2()) <= 1.6f)
            {
                ResetIndoorPartnerTaskTimer(dinnerKey);
                partner.controller = null;
                partner.Halt();
                partner.faceDirection(0);
                partner.doEmote(56);
                if (Game1.currentLocation == cottageLoc)
                {
                    PlayPartnerHouseholdSound(cottageLoc, "dwop");
                }
                _partnerDinnerDoneToday.Add(profile.ChildNpcId);
                return true;
            }
            if (TrackIndoorPartnerStuckOrTimeout(dinnerKey, partner, gameTick, maxStuckTicks: 135, maxTotalTicks: 480UL))
            {
                ResetIndoorPartnerTaskTimer(dinnerKey);
                partner.controller = null;
                partner.Halt();
                _partnerDinnerDoneToday.Add(profile.ChildNpcId);
                return false;
            }
            if (partner.controller == null)
            {
                if (kitchenSpot != Point.Zero && TryStartAStarWalk(cottageLoc, partner, kitchenSpot))
                    return true;
                ResetIndoorPartnerTaskTimer(dinnerKey);
                _partnerDinnerDoneToday.Add(profile.ChildNpcId);
            }
            else
            {
                return true;
            }
        }

        // 2. Warm evening affectionate gesture with child inside Big Cottage (once per evening)
        if (!_partnerEveningCareDoneToday.Contains(profile.ChildNpcId)
            && childNpc.currentLocation == cottageLoc
            && Vector2.Distance(partner.Tile, childNpc.Tile) <= 4.5f
            && partner.controller == null
            && Game1.currentLocation == cottageLoc
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(cottageLoc, partner, gameTick))
        {
            _partnerEveningCareDoneToday.Add(profile.ChildNpcId);
            partner.faceGeneralDirection(childNpc.Position);
            partner.doEmote(20);
            childNpc.faceGeneralDirection(partner.Position);
            childNpc.doEmote(20);

            int ev = 1 + (Math.Abs(Game1.Date.TotalDays + profile.SlotIndex) % 3);
            string line = I18n.Get($"grown_child.married.evening_care.v{ev}", new
            {
                childName = profile.DisplayName,
                partnerName = partner.displayName ?? partner.Name
            });
            ModEntry.ConversationBridge.ShowCompanionBubble(partner, line, 4400);
            BubbleBreathingDirector.Instance.RecordSpeech(cottageLoc, partner, gameTick, 4400, isPrioritySpeech: false);
            return true;
        }

        return false;
    }

    /// <summary>
    /// v9.5.0 (M-07): true when the partner may cross into the cottage now. On the cottage's exterior map the partner first
    /// walks to the porch (the crossing is then a normal door transition). From any other map, or when the porch walk is
    /// impossible, the hop only happens when no online farmer is on the source or the cottage map.
    /// </summary>
    private bool IsPartnerReadyToEnterCottage(NPC partner, GameLocation cottageLoc, GrownChildProfile profile)
    {
        var fromLoc = partner.currentLocation;
        if (fromLoc == null)
            return true;

        ulong gameTick = ModEntry.CurrentTick;
        string key = $"doorin:{profile.ChildNpcId}";
        bool onExterior = string.Equals(
            fromLoc.NameOrUniqueName,
            GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile),
            StringComparison.OrdinalIgnoreCase);
        if (onExterior)
        {
            Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
            if (porch != Point.Zero)
            {
                if (Vector2.Distance(partner.Tile, porch.ToVector2()) <= 1.25f)
                {
                    ResetIndoorPartnerTaskTimer(key);
                    return true;
                }

                bool firstTick = !_partnerIndoorTaskStartedTick.ContainsKey(key);
                if (!TrackIndoorPartnerStuckOrTimeout(key, partner, gameTick, maxStuckTicks: 150, maxTotalTicks: 900UL))
                {
                    LockPartnerToChildHousehold(partner);
                    if (firstTick)
                        partner.controller = null;
                    if (partner.controller != null || TryStartAStarWalk(fromLoc, partner, porch))
                        return false;
                }
            }
        }

        if (GrownChildTerritoryHelper.IsWarpUnobserved(fromLoc, cottageLoc))
        {
            ResetIndoorPartnerTaskTimer(key);
            return true;
        }
        return false;
    }

    /// <summary>
    /// v9.5.0 (M-07): walks the partner from inside the cottage to its exit door, then crosses it onto
    /// <paramref name="destTile"/>. When <paramref name="destLoc"/> is not the cottage's exterior map the crossing also waits
    /// until no online farmer is on <paramref name="destLoc"/>. Returns true once the partner is on <paramref name="destLoc"/>;
    /// <paramref name="walking"/> tells the caller to leave the partner alone this tick.
    /// </summary>
    private bool TickPartnerCottageDoorExit(GameLocation cottageLoc, GameLocation destLoc, Point destTile, NPC partner, GrownChildProfile profile, out bool walking)
    {
        walking = false;
        if (destTile == Point.Zero || destLoc == null)
            return false;
        if (ReferenceEquals(partner.currentLocation, destLoc))
            return true;

        ulong gameTick = ModEntry.CurrentTick;
        string key = $"doorout:{profile.ChildNpcId}";
        bool destIsHomeExterior = string.Equals(
            destLoc.NameOrUniqueName,
            GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile),
            StringComparison.OrdinalIgnoreCase);

        if (!ReferenceEquals(partner.currentLocation, cottageLoc))
        {
            // Not inside the cottage (another map): a remote hop, only when nobody is watching either map
            if (!GrownChildTerritoryHelper.IsWarpUnobserved(partner.currentLocation, destLoc))
                return false;
        }
        else
        {
            Point exit = GrownChildHouseholdRoutineService.FindIndoorExitTile(cottageLoc);
            Point doorStand = exit != Point.Zero ? new Point(exit.X, Math.Max(1, exit.Y - 1)) : Point.Zero;
            bool atDoor = doorStand == Point.Zero || Vector2.Distance(partner.Tile, doorStand.ToVector2()) <= 1.25f;
            if (!atDoor)
            {
                bool firstTick = !_partnerIndoorTaskStartedTick.ContainsKey(key);
                if (!TrackIndoorPartnerStuckOrTimeout(key, partner, gameTick, maxStuckTicks: 150, maxTotalTicks: 600UL))
                {
                    LockPartnerToChildHousehold(partner);
                    if (firstTick)
                        partner.controller = null;
                    if (partner.controller != null || TryStartAStarWalk(cottageLoc, partner, doorStand))
                    {
                        walking = true;
                        return false;
                    }
                }

                // Door unreachable: only hop when nobody watches either map
                if (!GrownChildTerritoryHelper.IsWarpUnobserved(cottageLoc, destLoc))
                    return false;
            }
            else if (!destIsHomeExterior && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(destLoc))
            {
                // The cottage door does not open onto destLoc: wait calmly at the door until nobody watches it
                partner.controller = null;
                partner.Halt();
                walking = true;
                return false;
            }
        }

        ResetIndoorPartnerTaskTimer(key);
        LockPartnerToChildHousehold(partner);
        partner.controller = null;
        partner.Halt();
        bool fromCottage = ReferenceEquals(partner.currentLocation, cottageLoc);
        if (fromCottage && Game1.currentLocation == cottageLoc)
            PlayPartnerHouseholdSound(cottageLoc, "doorClose");
        Game1.warpCharacter(partner, destLoc.NameOrUniqueName, destTile.ToVector2());
        if (fromCottage && ReferenceEquals(Game1.currentLocation, destLoc))
            PlayPartnerHouseholdSound(destLoc, "doorClose");
        return true;
    }

    private bool EnsurePartnerInsideCottage(NPC partner, GameLocation cottageLoc, GrownChildProfile profile, bool playDoorSound)
    {
        if (partner == null || cottageLoc == null)
            return false;

        // v9.5.0 (M-07): walk to the porch first (or wait for an unobserved hop) without touching the partner's schedule
        if (partner.currentLocation != cottageLoc && !IsPartnerReadyToEnterCottage(partner, cottageLoc, profile))
            return false;

        // Always keep schedule flags locked while living in the cottage
        if (partner.followSchedule || !partner.ignoreScheduleToday || (partner.Schedule != null && partner.Schedule.Count > 0))
        {
            partner.Schedule?.Clear();
            partner.queuedSchedulePaths.Clear();
            partner.DirectionsToNewLocation = null;
            partner.followSchedule = false;
            partner.ignoreScheduleToday = true;
        }

        if (partner.currentLocation != cottageLoc)
        {
            LockPartnerToChildHousehold(partner);
            partner.Halt();

            Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(cottageLoc);
            Point homeTile = Point.Zero;
            var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(cottageLoc);
            if (indoorReach.Count > 0)
            {
                // v9.4.0 Offset partner spawn 1–2 tiles laterally away from the 1-tile door axis (exit.X, exit.Y - 1)
                // so the partner NEVER blocks the grown child entering or leaving the cottage doorway!
                if (exitTile != Point.Zero)
                {
                    Point[] lateralOffsets =
                    {
                        new(exitTile.X + 1, Math.Max(2, exitTile.Y - 2)),
                        new(exitTile.X - 1, Math.Max(2, exitTile.Y - 2)),
                        new(exitTile.X + 2, Math.Max(2, exitTile.Y - 1)),
                        new(exitTile.X - 2, Math.Max(2, exitTile.Y - 1)),
                        new(exitTile.X + 1, Math.Max(2, exitTile.Y - 1)),
                        new(exitTile.X - 1, Math.Max(2, exitTile.Y - 1))
                    };
                    for (int i = 0; i < lateralOffsets.Length; i++)
                    {
                        Point cand = lateralOffsets[i];
                        if (indoorReach.Contains(cand) && GrownChildHouseholdRoutineService.IsStaticPassable(cottageLoc, cand, partner))
                        {
                            homeTile = cand;
                            break;
                        }
                    }
                }
                if (homeTile == Point.Zero)
                {
                    Point desired = exitTile != Point.Zero
                        ? new Point(exitTile.X + 1, Math.Max(2, exitTile.Y - 2))
                        : GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);
                    homeTile = GrownChildTerritoryHelper.FindNearestValidIndoorTile(cottageLoc, desired);
                }
            }
            if (homeTile == Point.Zero)
            {
                homeTile = exitTile != Point.Zero
                    ? NpcActionExecutor.GetAdjacentWalkableTile(cottageLoc, new Point(exitTile.X + 1, Math.Max(2, exitTile.Y - 2)), exitTile, partner)
                    : GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);
            }
            if (homeTile == Point.Zero)
                homeTile = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);

            Game1.warpCharacter(partner, cottageLoc.NameOrUniqueName, homeTile.ToVector2());
            if (playDoorSound && Game1.currentLocation == cottageLoc)
            {
                PlayPartnerHouseholdSound(cottageLoc, "doorClose");
            }
        }
        else
        {
            // v9.3.3 Auto-rescue partner back onto valid indoor BFS floor if stranded in black void (e.g. UsesExistingHouse)
            GrownChildTerritoryHelper.TryRescueNpcIfOffIndoorReachableArea(cottageLoc, partner, profile, "partner:indoor");
        }
        return ReferenceEquals(partner.currentLocation, cottageLoc);
    }

    /// <summary>
    /// Makes the partner physically follow the grown child across Farm / Big Cottage doors and walk warmly
    /// beside/behind them during courtship visits and married shared hours.
    /// </summary>
    private void TickPartnerFollowChild(GameLocation preferredLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick)
    {
        if (childNpc == null || partner == null || childNpc.currentLocation == null)
            return;

        string cottageName = profile.AssignedCottageIndoorsName ?? string.Empty;
        var cottageLoc = !string.IsNullOrWhiteSpace(cottageName) ? Game1.getLocationFromName(cottageName) : null;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);

        // Follow child smoothly through the Cottage/Home <-> Territory door during shared hours
        if (partner.currentLocation != childNpc.currentLocation)
        {
            if (terrLoc != null && ReferenceEquals(childNpc.currentLocation, terrLoc) && partner.currentLocation == cottageLoc)
            {
                // QA Fix B (Q13) & v9.2.1 BFS filter: home on another map than the territory -> step out onto a BFS-reachable
                // tile beside the child, never onto an unreachable cliff or reinterpreted porch coordinates.
                var terrReachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                var reachFilter = terrReachable.Count > 0 ? terrReachable : null;
                bool homeOnTerritory = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, terrLoc);
                Point porch = homeOnTerritory
                    ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                    : childNpc.TilePoint;
                if (porch != Point.Zero)
                {
                    // v9.4.0 Offset partner exterior spawn 1–2 tiles laterally south of the porch stair lane
                    // so the partner NEVER stands dead-center on the porch threshold or left flowerpot corner blocking the child!
                    Point stand = Point.Zero;
                    Point[] exteriorLateralOffsets =
                    {
                        new(porch.X + 1, porch.Y + 1),
                        new(porch.X - 1, porch.Y + 1),
                        new(porch.X + 2, porch.Y + 1),
                        new(porch.X - 2, porch.Y + 1),
                        new(porch.X + 1, porch.Y + 2),
                        new(porch.X - 1, porch.Y + 2)
                    };
                    for (int i = 0; i < exteriorLateralOffsets.Length; i++)
                    {
                        Point cand = exteriorLateralOffsets[i];
                        if (cand == childNpc.TilePoint)
                            continue;
                        if (reachFilter != null && !reachFilter.Contains(cand))
                            continue;
                        if (terrLoc.getBuildingAt(cand.ToVector2()) != null)
                            continue;
                        if (GrownChildHouseholdRoutineService.IsStaticPassable(terrLoc, cand, partner))
                        {
                            stand = cand;
                            break;
                        }
                    }
                    if (stand == Point.Zero)
                        stand = FindViewportFreeStandTile(terrLoc, new Point(porch.X + 1, porch.Y + 1), porch, partner, maxRadius: 3, reachable: reachFilter);
                    if (stand == Point.Zero && (reachFilter == null || reachFilter.Contains(porch)))
                        stand = porch;
                    if (stand != Point.Zero && cottageLoc != null)
                    {
                        // v9.5.0 (M-07): real walk to the cottage exit door, then the door crossing (ZERO pop-in)
                        if (!TickPartnerCottageDoorExit(cottageLoc, terrLoc, stand, partner, profile, out _))
                            return;
                    }
                }
            }
            else if (childNpc.currentLocation == cottageLoc && terrLoc != null && ReferenceEquals(partner.currentLocation, terrLoc) && cottageLoc != null)
            {
                // v9.5.0 (M-07): the partner first walks to the porch; the door cue plays only on the real crossing
                if (EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: true)
                    && ReferenceEquals(Game1.currentLocation, terrLoc))
                {
                    PlayPartnerHouseholdSound(terrLoc, "doorClose");
                }
            }
            else
            {
                return;
            }
        }

        var loc = partner.currentLocation ?? preferredLoc;
        if (loc == null || childNpc.currentLocation != loc)
            return;
        var childOwner = GrownChildControlArbiter.GetActiveOwner(childNpc.Name);
        if (childOwner is ChildControlOwner.MultiMapJourney or ChildControlOwner.DoorTransition)
            return;

        float dist = Vector2.Distance(partner.Tile, childNpc.Tile);
        if (dist > 2.6f)
        {
            GrownChildNavigationService.Instance.TickNavigationWatchdog(
                partner,
                loc,
                childNpc.TilePoint,
                gameTick,
                isIntermediateLeg: false,
                profile: profile);

            // v9.3.13 Re-plan only without a live walk or once the child moved > 2 tiles from the planned anchor
            // (re-planning + Halt every 15 ticks used to leave the partner stuttering in place in narrow passes).
            bool childMovedAway = !_partnerFollowChildAnchor.TryGetValue(profile.ChildNpcId, out Point plannedAnchor)
                || Vector2.Distance(plannedAnchor.ToVector2(), childNpc.Tile) > 2f;
            if (partner.controller == null || childMovedAway)
            {
                Point adjToChild = NpcActionExecutor.GetAdjacentWalkableTile(loc, childNpc.TilePoint, partner.TilePoint, partner);
                if (!loc.IsOutdoors)
                {
                    var indoorReach = GrownChildTerritoryHelper.GetReachableIndoorTiles(loc);
                    if (indoorReach.Count > 0 && (adjToChild == Point.Zero || !indoorReach.Contains(adjToChild)))
                        adjToChild = GrownChildTerritoryHelper.FindNearestValidIndoorTile(loc, childNpc.TilePoint);
                }
                bool goalSafe = adjToChild != Point.Zero && adjToChild != partner.TilePoint;
                if (goalSafe && terrLoc != null && ReferenceEquals(loc, terrLoc)
                    && !GrownChildTerritoryHelper.IsTileReachableFromTerritoryAnchor(terrLoc, profile, adjToChild))
                {
                    goalSafe = false;
                }
                if (goalSafe)
                {
                    TryStartAStarWalk(loc, partner, adjToChild);
                    if (partner.controller != null)
                        _partnerFollowChildAnchor[profile.ChildNpcId] = childNpc.TilePoint;
                }
            }
        }
        else if (partner.controller == null && childNpc.controller == null)
        {
            partner.faceGeneralDirection(childNpc.Position);
            if (!_lastCoupleEmoteTick.TryGetValue(profile.ChildNpcId, out ulong lastEmote) || gameTick >= lastEmote + 450UL)
            {
                _lastCoupleEmoteTick[profile.ChildNpcId] = gameTick;
                partner.doEmote(Game1.random.NextDouble() < 0.65 ? 20 : 32);
                if (!GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.ParentHelpReaction))
                {
                    childNpc.faceGeneralDirection(partner.Position);
                }
            }
        }
    }

    private bool TickPartnerFarmHelpStep(GameLocation terrLoc, NPC partner, GrownChildProfile profile, bool isMarried, ulong gameTick)
    {
        // v9.3.3 Partner ONLY performs real physical farm/ranch help while actually standing in terrLoc (never remotely from indoors!)
        if (terrLoc == null || partner == null || !ReferenceEquals(partner.currentLocation, terrLoc))
            return false;

        if (_partnerNextStepTick.TryGetValue(profile.ChildNpcId, out ulong waitUntil) && gameTick < waitUntil)
            return false;

        int doneCount = _partnerWateredCountToday.TryGetValue(profile.ChildNpcId, out int c) ? c : 0;
        if (doneCount >= 6)
            return false;

        // Track stuck watchdog so partner never freezes indefinitely behind a fence or bush
        int stuck = _partnerStuckTicks.TryGetValue(profile.ChildNpcId, out int st) ? st : 0;
        if (_partnerLastTile.TryGetValue(profile.ChildNpcId, out Vector2 lastT) && Vector2.Distance(partner.Tile, lastT) < 0.08f)
            stuck += (int)PartnerTickInterval;
        else
            stuck = 0;
        _partnerLastTile[profile.ChildNpcId] = partner.Tile;
        _partnerStuckTicks[profile.ChildNpcId] = stuck;

        return TickPartnerFarmHelpByCareer(terrLoc, partner, profile, isMarried, gameTick, doneCount, stuck);
    }

    /// <summary>Second half of <see cref="TickPartnerFarmHelpStep"/>: the help itself, ranch or crops.</summary>
    private bool TickPartnerFarmHelpByCareer(GameLocation terrLoc, NPC partner, GrownChildProfile profile, bool isMarried, ulong gameTick, int doneCount, int stuck)
    {
        if (profile.IsRancher)
        {
            // Pet own child animals ONLY (strictly tagged with ChildAnimalOwner!) physically present in child's real territory
            var unpet = GrownChildRanchService.GetOwnedAnimals(profile)
                .FirstOrDefault(x => x.Animal != null && !x.Animal.wasPet.Value && ReferenceEquals(x.Location, terrLoc));
            if (unpet.Animal != null)
            {
                float dist = Vector2.Distance(partner.Tile, unpet.Animal.Tile);
                if (dist <= 2.1f || (stuck >= 90 && dist <= 3.2f))
                {
                    partner.controller = null;
                    partner.Halt();
                    partner.faceGeneralDirection(unpet.Animal.Position);
                    // v9.3.11: the partner's petting is a real vanilla pet (friendship +15 too), same rule as the child's
                    GrownChildRanchService.PetOwnedChildAnimalShared(unpet.Animal, terrLoc, showEmote: true);
                    partner.doEmote(20);
                    _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                    _partnerNextStepTick[profile.ChildNpcId] = gameTick + 55UL;
                    _partnerStuckTicks[profile.ChildNpcId] = 0;
                }
                else if (stuck >= 90)
                {
                    // Skip unreachable animal gracefully
                    partner.controller = null;
                    partner.Halt();
                    _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                    _partnerStuckTicks[profile.ChildNpcId] = 0;
                    _partnerNextStepTick[profile.ChildNpcId] = gameTick + 30UL;
                }
                else if (partner.controller == null)
                {
                    var reach = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                    Point walk = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, unpet.Animal.TilePoint, partner.TilePoint, partner);
                    if (walk == Point.Zero || (reach.Count > 0 && !reach.Contains(walk)))
                        walk = FindViewportFreeStandTile(terrLoc, unpet.Animal.TilePoint, partner.TilePoint, partner, maxRadius: 2, reachable: reach.Count > 0 ? reach : null);
                    if (walk != Point.Zero && GrownChildTerritoryHelper.IsTileReachableFromTerritoryAnchor(terrLoc, profile, walk))
                        TryStartAStarWalk(terrLoc, partner, walk);
                }
                return true;
            }
            return false;
        }
        else
        {
            if (GrownChildTerritoryHelper.CanPerformFarming(profile))
            {
                // 1. Water ONLY real dry HoeDirt explicitly tagged with child's MiniFarmOwnerModDataKey (when not raining!)
                Vector2 dryTile = Vector2.Zero;
                HoeDirt? dryDirt = null;
                float bestDist = float.MaxValue;
                if (!terrLoc.IsRainingHere())
                {
                    foreach (var kv in terrLoc.terrainFeatures.Pairs)
                    {
                        if (kv.Value is HoeDirt hd
                            && GrownChildMiniFarmService.IsOwnedMiniFarmDirt(hd, profile.ChildNpcId)
                            && hd.crop != null
                            && !hd.crop.dead.Value
                            && hd.state.Value == HoeDirt.dry)
                        {
                            float d = Vector2.Distance(partner.Tile, kv.Key);
                            if (d < bestDist)
                            {
                                bestDist = d;
                                dryTile = kv.Key;
                                dryDirt = hd;
                            }
                        }
                    }
                }

                if (dryDirt != null)
                {
                    if (bestDist <= 2.1f || (stuck >= 90 && bestDist <= 3.2f))
                    {
                        partner.controller = null;
                        partner.Halt();
                        partner.faceGeneralDirection(dryTile * 64f);
                        dryDirt.state.Value = HoeDirt.watered;
                        ToolAnimationService.PlayWateringCanPour(terrLoc, partner, dryTile.ToPoint());
                        partner.doEmote(20);
                        _partnerWateredRealCropToday.Add(profile.ChildNpcId);
                        _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                        _partnerNextStepTick[profile.ChildNpcId] = gameTick + 55UL;
                        _partnerStuckTicks[profile.ChildNpcId] = 0;
                    }
                    else if (stuck >= 90)
                    {
                        partner.controller = null;
                        partner.Halt();
                        _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                        _partnerStuckTicks[profile.ChildNpcId] = 0;
                        _partnerNextStepTick[profile.ChildNpcId] = gameTick + 30UL;
                    }
                    else if (partner.controller == null)
                    {
                        var reach = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                        Point walk = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, dryTile.ToPoint(), partner.TilePoint, partner);
                        if (walk == Point.Zero || (reach.Count > 0 && !reach.Contains(walk)))
                            walk = FindViewportFreeStandTile(terrLoc, dryTile.ToPoint(), partner.TilePoint, partner, maxRadius: 2, reachable: reach.Count > 0 ? reach : null);
                        if (walk != Point.Zero && GrownChildTerritoryHelper.IsTileReachableFromTerritoryAnchor(terrLoc, profile, walk))
                            TryStartAStarWalk(terrLoc, partner, walk);
                    }
                    return true;
                }

                // 2. Harvest ONLY real mature owned crops on terrLoc (crediting exact real vanilla sellToStorePrice(), 0 phantom gold!)
                Vector2 readyTile = Vector2.Zero;
                HoeDirt? readyDirt = null;
                float bestReadyDist = float.MaxValue;
                foreach (var kv in terrLoc.terrainFeatures.Pairs)
                {
                    if (kv.Value is HoeDirt hd
                        && GrownChildMiniFarmService.IsOwnedMiniFarmDirt(hd, profile.ChildNpcId)
                        && GrownChildMiniFarmService.IsChildHarvestableCrop(hd, profile.ChildNpcId))
                    {
                        float d = Vector2.Distance(partner.Tile, kv.Key);
                        if (d < bestReadyDist)
                        {
                            bestReadyDist = d;
                            readyTile = kv.Key;
                            readyDirt = hd;
                        }
                    }
                }

                if (readyDirt != null)
                {
                    if (bestReadyDist <= 2.1f || (stuck >= 90 && bestReadyDist <= 3.2f))
                    {
                        partner.controller = null;
                        partner.Halt();
                        partner.faceGeneralDirection(readyTile * 64f);

                        bool retiredTile = GrownChildMiniFarmService.IsRetiredMiniFarmTile(terrLoc, profile, (int)readyTile.X, (int)readyTile.Y);
                        // v9.3.11 (D7): vanilla quality / stack / extra harvest, every real unit credited at its neutral price
                        var harvestEntries = GrownChildMiniFarmService.HarvestChildCropVanilla(readyDirt, readyTile, profile, forceRemove: retiredTile, showAnimation: false);

                        if (retiredTile)
                            GrownChildMiniFarmService.TryRestoreRetiredMiniFarmTile(terrLoc, profile, readyTile, npc: partner, playVisualAndAudio: true);

                        PlayPartnerHouseholdSound(terrLoc, "harvest", readyTile);
                        partner.doEmote(20);

                        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                        int realGold = 0;
                        var toSell = new List<string>(harvestEntries.Count);
                        for (int hi = 0; hi < harvestEntries.Count; hi++)
                        {
                            if (GrownChildEstateBuilderService.TryDivertRealCropToBackpackForWorkshop(profile, harvestEntries[hi]))
                                profile.TotalCropsHarvested++;
                            else
                                toSell.Add(harvestEntries[hi]);
                        }
                        if (toSell.Count > 0)
                        {
                            realGold = GrownChildEconomyService.Instance.RecordBatchHarvestSale(
                                terrLoc, null, profile, owner, toSell, gameTick, forceBubble: false);
                        }
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                        if (isMarried && realGold > 0 && !_marriedHelpDoneToday.Contains(profile.ChildNpcId)
                            && terrLoc.IsOutdoors
                            && ReferenceEquals(partner.currentLocation, terrLoc)
                            && ReferenceEquals(Game1.currentLocation, terrLoc)
                            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(terrLoc, partner, gameTick))
                        {
                            _marriedHelpDoneToday.Add(profile.ChildNpcId);
                            string key = _partnerWateredRealCropToday.Contains(profile.ChildNpcId)
                                ? "grown_child.married.help_farmer.v1"
                                : "grown_child.married.help_farmer.v2";
                            string line = I18n.Get(key, new
                            {
                                childName = profile.DisplayName,
                                gold = realGold.ToString()
                            });
                            ModEntry.ConversationBridge.ShowCompanionBubble(partner, line, 4400);
                            BubbleBreathingDirector.Instance.RecordSpeech(terrLoc, partner, gameTick, 4400, isPrioritySpeech: false);
                        }

                        _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                        _partnerNextStepTick[profile.ChildNpcId] = gameTick + 55UL;
                        _partnerStuckTicks[profile.ChildNpcId] = 0;
                    }
                    else if (stuck >= 90)
                    {
                        partner.controller = null;
                        partner.Halt();
                        _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                        _partnerStuckTicks[profile.ChildNpcId] = 0;
                        _partnerNextStepTick[profile.ChildNpcId] = gameTick + 30UL;
                    }
                    else if (partner.controller == null)
                    {
                        var reach = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                        Point walk = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, readyTile.ToPoint(), partner.TilePoint, partner);
                        if (walk == Point.Zero || (reach.Count > 0 && !reach.Contains(walk)))
                            walk = FindViewportFreeStandTile(terrLoc, readyTile.ToPoint(), partner.TilePoint, partner, maxRadius: 2, reachable: reach.Count > 0 ? reach : null);
                        if (walk != Point.Zero && GrownChildTerritoryHelper.IsTileReachableFromTerritoryAnchor(terrLoc, profile, walk))
                            TryStartAStarWalk(terrLoc, partner, walk);
                    }
                    return true;
                }

                // 3. Clear real natural weeds/grass inside the child's custom mini-farm zone (BFS-filtered, 0 phantom gold)
                if (profile.HasCustomMiniFarmZone && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false)
                {
                    Rectangle customZone = profile.GetCustomMiniFarmRect();
                    var reach = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                    Vector2 weedTile = Vector2.Zero;
                    bool weedIsObj = false;
                    float bestWeedDist = float.MaxValue;
                    if (customZone != Rectangle.Empty)
                    {
                        for (int y = customZone.Top; y < customZone.Bottom; y++)
                        {
                            for (int x = customZone.Left; x < customZone.Right; x++)
                            {
                                Vector2 cand = new(x, y);
                                if (!terrLoc.isTileOnMap(cand)) continue;
                                Point candPt = new(x, y);
                                if (reach.Count > 0
                                    && !reach.Contains(candPt)
                                    && !GrownChildTerritoryHelper.HasReachableAdjacentTile(reach, candPt))
                                {
                                    continue;
                                }
                                bool isObjWeed = terrLoc.objects.TryGetValue(cand, out var wObj)
                                    && wObj != null
                                    && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(terrLoc, cand, wObj, out bool isTw, out bool isSt)
                                    && !isTw && !isSt;
                                bool isGrass = !isObjWeed && !terrLoc.objects.ContainsKey(cand)
                                    && terrLoc.terrainFeatures.TryGetValue(cand, out var tfg) && tfg is Grass;
                                if (!isObjWeed && !isGrass) continue;
                                if (!GrownChildMiniFarmService.HasImmediateWalkableNeighbor(terrLoc, candPt)) continue;
                                float d = Vector2.Distance(partner.Tile, cand);
                                if (d < bestWeedDist)
                                {
                                    bestWeedDist = d;
                                    weedTile = cand;
                                    weedIsObj = isObjWeed;
                                }
                            }
                        }
                    }
                    if (weedTile != Vector2.Zero)
                    {
                        NpcActionExecutor.AutoOpenNearbyGate(terrLoc, partner);
                        if (bestWeedDist <= 2.1f || (stuck >= 90 && bestWeedDist <= 3.2f))
                        {
                            partner.controller = null;
                            partner.Halt();
                            partner.faceGeneralDirection(weedTile * 64f);
                            PlayPartnerHouseholdSound(terrLoc, "cut", weedTile);
                            if (weedIsObj) terrLoc.objects.Remove(weedTile);
                            else terrLoc.terrainFeatures.Remove(weedTile);
                            NpcActionExecutor.InvalidateWalkabilityTile(terrLoc, weedTile.ToPoint());
                            partner.doEmote(20);
                            _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                            _partnerNextStepTick[profile.ChildNpcId] = gameTick + 55UL;
                            _partnerStuckTicks[profile.ChildNpcId] = 0;
                        }
                        else if (stuck >= 140)
                        {
                            partner.controller = null;
                            partner.Halt();
                            _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                            _partnerStuckTicks[profile.ChildNpcId] = 0;
                        }
                        else if (partner.controller == null)
                        {
                            Point walk = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, weedTile.ToPoint(), partner.TilePoint, partner);
                            if (walk == Point.Zero || (reach.Count > 0 && !reach.Contains(walk)))
                                walk = FindViewportFreeStandTile(terrLoc, weedTile.ToPoint(), partner.TilePoint, partner, maxRadius: 2, reachable: reach.Count > 0 ? reach : null);
                            if (walk != Point.Zero && GrownChildTerritoryHelper.IsTileReachableFromTerritoryAnchor(terrLoc, profile, walk))
                                TryStartAStarWalk(terrLoc, partner, walk);
                        }
                        return true;
                    }
                }
            }

            return false;
        }
    }

    /// <summary>
    /// v8.4.0 Home relocation: moves the married partner into the child's NEW home right away (Host-only), unless a
    /// player is watching the partner's current map (then the next morning placement / bedtime routine handles it,
    /// since both always resolve <c>AssignedCottageIndoorsName</c>).
    /// </summary>
    internal void RelocatePartnerToChildHome(GrownChildProfile? profile)
    {
        if (!Context.IsMainPlayer || profile == null || !profile.IsMarried || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return;
        var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        if (partner == null)
            return;
        if (string.Equals(partner.currentLocation?.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
            return;
        if (partner.currentLocation != null && GrownChildTerritoryHelper.HasAnyOnlineFarmerInLocation(partner.currentLocation))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Partner '{partner.Name}' is being watched; joins '{profile.AssignedCottageIndoorsName}' at the next routine step.", LogLevel.Trace);
            return;
        }
        // QA Fix B (Q13): a partner working their valley shop / clinic shift is not pulled out mid-shift by a home move;
        // the 15:30 evening return of the cohabitation routine brings them to the NEW home (AssignedCottageIndoorsName).
        if (_partnerReleasedAfternoonToday.Contains(profile.ChildNpcId)
            || (Game1.timeOfDay >= 1130 && Game1.timeOfDay < 1530 && ShopDutyDetector.IsValleyShopOpenToday(partner)))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Home] Partner '{partner.Name}' is on shop / work duty; moves into '{profile.AssignedCottageIndoorsName}' at the evening return.", LogLevel.Trace);
            return;
        }
        PlaceMarriedPartnerInCottageForMorning(profile);
    }

    private void PlaceMarriedPartnerInCottageForMorning(GrownChildProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName) || string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            return;

        var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        var cottageLoc = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
        if (partner == null || cottageLoc == null || IsInRelationshipWithAnyFarmer(partner))
            return;
        if (GrownChildControlArbiter.GetActiveOwner(partner.Name) == ChildControlOwner.CompanionOrJob)
            return;

        LockPartnerToChildHousehold(partner);
        partner.Halt();
        Point tile = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);
        Game1.warpCharacter(partner, cottageLoc.NameOrUniqueName, tile.ToVector2());
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2.3 Blessing Announcement & 2.4 Wedding Cutscene + Double Bed + Mail
    // ─────────────────────────────────────────────────────────────────────────

    internal static void EnsureDoubleBedInCottage(GrownChildProfile profile)
    {
        // Strictly preserve player's existing house (e.g., IslandFarmHouse) — NEVER alter furniture there!
        if (profile == null
            || profile.Territory?.UsesExistingHouse == true
            || string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase))
            return;

        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottage?.GetIndoors() is not DecoratableLocation decor)
            return;

        // If cottage already has a Double bed, do not disturb player's decor
        if (decor.furniture.OfType<BedFurniture>().Any(b => b.bedType == BedFurniture.BedType.Double))
            return;

        // Only auto-replace the child's starter Single bed (never delete a player-bought custom Single bed!)
        var singleBed = decor.furniture.OfType<BedFurniture>()
            .FirstOrDefault(b => b.bedType == BedFurniture.BedType.Single
                && b.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey));

        bool isFh1 = GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor);

        try
        {
            var created = ItemRegistry.Create("(F)2058", allowNull: true) as BedFurniture;
            if (created == null)
                return;

            int bedW = Math.Max(192, created.boundingBox.Width);
            int bedH = Math.Max(192, created.boundingBox.Height);

            bool IsDoubleBedSlotClear(Vector2 t, Furniture? ignore)
            {
                Rectangle probe = new((int)t.X * 64, (int)t.Y * 64, bedW, bedH);
                int tw = bedW / 64;
                int th = bedH / 64;
                for (int x = (int)t.X; x < (int)t.X + tw; x++)
                {
                    for (int y = (int)t.Y; y < (int)t.Y + th; y++)
                    {
                        Vector2 v = new(x, y);
                        if (!decor.isTileOnMap(v) || decor.objects.ContainsKey(v))
                            return false;
                        if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(decor, x, y))
                            return false;
                    }
                }
                foreach (var f in decor.furniture)
                {
                    if (f == null || f == ignore) continue;
                    int ft = f.furniture_type.Value;
                    if (ft == Furniture.rug || ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce)
                        continue;
                    if (f.boundingBox.Value.Intersects(probe))
                        return false;
                }
                return true;
            }

            // In FarmHouse1, prefer the private right-wing Bedroom (x: 23..25, y: 4) so the couple sleeps in the real bedroom!
            var candidates = new List<Vector2>();
            if (isFh1)
            {
                candidates.Add(new Vector2(23, 4));
                candidates.Add(new Vector2(24, 4));
                candidates.Add(new Vector2(22, 4));
                candidates.Add(new Vector2(25, 4));
                candidates.Add(new Vector2(21, 4));
            }
            if (singleBed != null)
            {
                Vector2 shifted = new(Math.Max(1, singleBed.TileLocation.X - 1), singleBed.TileLocation.Y);
                candidates.Add(shifted);
                candidates.Add(singleBed.TileLocation);
            }
            if (!isFh1)
            {
                candidates.Add(new Vector2(9, 4));
                candidates.Add(new Vector2(8, 4));
                candidates.Add(new Vector2(1, 4));
                candidates.Add(new Vector2(7, 5));
            }

            foreach (var t in candidates)
            {
                if (!IsDoubleBedSlotClear(t, singleBed))
                    continue;

                if (singleBed != null)
                    decor.furniture.Remove(singleBed);

                created.TileLocation = t;
                created.boundingBox.Value = new Rectangle((int)t.X * 64, (int)t.Y * 64, bedW, bedH);
                created.updateDrawPosition();
                created.modData[GrownChildBuildingCatalogService.StarterDecorModDataKey] = "true";
                decor.furniture.Add(created);
                return;
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Marriage] Could not place Double bed in cottage: {ex.Message}", LogLevel.Trace);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QA Command Helper (`vb_gc_marriage`)
    // ─────────────────────────────────────────────────────────────────────────
}
