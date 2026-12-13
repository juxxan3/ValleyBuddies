using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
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

        // 06:00-07:30: Lively morning together inside home — cook breakfast at kitchen (4,5), serve to child with warm reply, then stroll!
        if (Game1.timeOfDay < 730)
        {
            EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false);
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
                EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false);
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

                if (!_marriedHelpDoneToday.Contains(profile.ChildNpcId))
                {
                    if (profile.IsRancher)
                    {
                        foreach (var (a, _) in GrownChildRanchService.GetOwnedAnimals(profile))
                        {
                            if (!a.wasPet.Value)
                            {
                                a.wasPet.Value = true;
                                a.happiness.Value = Math.Min(255, a.happiness.Value + 32);
                                a.doEmote(20);
                            }
                        }
                    }
                    TryGrantMarriedDailyBonus(terrLoc, partner, profile, profile.IsRancher, gameTick);
                }
                return;
            }

            // Sunny non-winter 07:30-11:30: Come out to territory together, help water/pet, and physically follow the child!
            if (!ReferenceEquals(partner.currentLocation, terrLoc) && !_partnerReleasedAfternoonToday.Contains(profile.ChildNpcId))
            {
                if (childNpc.currentLocation == cottageLoc)
                {
                    EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false);
                    TickPartnerFollowChild(cottageLoc, childNpc, partner, profile, gameTick);
                    return;
                }

                // QA Fix B (Q13): the porch tile belongs to the HOME's exterior map. When the home is on another map than
                // the territory (existing house, cottage kept on the old map, non-buildable territory), never warp onto
                // the territory with those coordinates: join the child beside them on the territory, else stay home.
                if (!GrownChildTerritoryHelper.IsHomeExteriorOnTerritory(profile))
                {
                    Point besideChild = ReferenceEquals(childNpc.currentLocation, terrLoc)
                        ? FindViewportFreeStandTile(terrLoc, new Point(childNpc.TilePoint.X + 1, childNpc.TilePoint.Y), childNpc.TilePoint, partner, maxRadius: 3)
                        : Point.Zero;
                    if (besideChild == Point.Zero)
                    {
                        EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false);
                        GrownChildHouseholdRoutineService.Instance.TickIndoorLivingWanderForNpc(partner, cottageLoc, $"partner:{partner.Name}", gameTick);
                        return;
                    }
                    LockPartnerToChildHousehold(partner);
                    partner.Halt();
                    Game1.warpCharacter(partner, terrLoc.NameOrUniqueName, besideChild.ToVector2());
                }

                Point porch = !ReferenceEquals(partner.currentLocation, terrLoc)
                    ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                    : Point.Zero;
                if (porch != Point.Zero)
                {
                    LockPartnerToChildHousehold(partner);
                    partner.Halt();
                    Point stand = FindViewportFreeStandTile(terrLoc, new Point(porch.X + 1, porch.Y + 1), porch, partner);
                    if (stand == Point.Zero) stand = porch;
                    if (Game1.currentLocation == cottageLoc)
                    {
                        PlayPartnerHouseholdSound(cottageLoc, "doorClose");
                    }
                    Game1.warpCharacter(partner, terrLoc.NameOrUniqueName, stand.ToVector2());
                    if (ReferenceEquals(Game1.currentLocation, terrLoc))
                    {
                        PlayPartnerHouseholdSound(terrLoc, "doorClose");
                    }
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
            bool hasTownDutyToday = !isRaining && !isWinter && !isWeekend && ShopDutyDetector.HasValleyShopOrWorkDuty(partner);
            if (hasTownDutyToday)
            {
                if (!_partnerReleasedAfternoonToday.Contains(profile.ChildNpcId))
                {
                    _partnerReleasedAfternoonToday.Add(profile.ChildNpcId);
                    ReleasePartnerBackToValleySchedule(partner);
                }
                return;
            }

            // Stay with the child in their territory or inside their home
            if (ReferenceEquals(childNpc.currentLocation, terrLoc) && !isRaining && !isWinter)
            {
                // v9.0.0 Keeps clearing the zone beside the child before simply strolling with them
                TickPartnerTerritoryHelp(terrLoc, childNpc, partner, profile, gameTick, includeFarmHelp: false);
            }
            else
            {
                EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false);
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
            EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: Game1.currentLocation == cottageLoc);
        }
        else
        {
            EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: false);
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

        // 21:30+: Walk physically to the right side of the Big Cottage Double Bed (safely evacuated before XML save!)
        if (!_partnerSentToBedTonight.Contains(profile.ChildNpcId) && partner.currentLocation == cottageLoc)
        {
            if (cottageLoc is DecoratableLocation decor)
            {
                var doubleBed = decor.furniture.OfType<BedFurniture>()
                    .FirstOrDefault(b => b != null && b.bedType == BedFurniture.BedType.Double);
                var anyBed = doubleBed ?? decor.furniture.OfType<BedFurniture>().FirstOrDefault(b => b != null);
                if (anyBed != null)
                {
                    Point spot = anyBed.GetBedSpot();
                    Point partnerBedSpot;
                    if (doubleBed != null && cottageLoc.isTileOnMap(new Vector2(spot.X + 1, spot.Y)))
                    {
                        partnerBedSpot = new Point(spot.X + 1, spot.Y);
                    }
                    else
                    {
                        partnerBedSpot = FindViewportFreeStandTile(cottageLoc, spot, partner.TilePoint, partner);
                        if (partnerBedSpot == Point.Zero || !cottageLoc.isTileOnMap(partnerBedSpot.ToVector2()))
                            partnerBedSpot = partner.TilePoint;
                    }

                    string bedKey = $"bed:{profile.ChildNpcId}";
                    if (Vector2.Distance(partner.Tile, partnerBedSpot.ToVector2()) <= 2.4f
                        || TrackIndoorPartnerStuckOrTimeout(bedKey, partner, gameTick, maxStuckTicks: 120, maxTotalTicks: 420UL))
                    {
                        ResetIndoorPartnerTaskTimer(bedKey);
                        _partnerSentToBedTonight.Add(profile.ChildNpcId);
                        partner.controller = null;
                        partner.Halt();
                        partner.setTileLocation(partnerBedSpot.ToVector2());
                        partner.faceDirection(2);
                        partner.doEmote(24);
                    }
                    else if (partner.controller == null)
                    {
                        Point approach = FindViewportFreeStandTile(cottageLoc, partnerBedSpot, partner.TilePoint, partner);
                        if (approach == Point.Zero || !TryStartAStarWalk(cottageLoc, partner, approach))
                        {
                            ResetIndoorPartnerTaskTimer(bedKey);
                            _partnerSentToBedTonight.Add(profile.ChildNpcId);
                            partner.Halt();
                            partner.setTileLocation(partnerBedSpot.ToVector2());
                            partner.faceDirection(2);
                            partner.doEmote(24);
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

    /// <summary>
    /// v9.0.0 Married partner's territory priorities, one step per partner tick: watering / animal care first
    /// (<see cref="TickPartnerFarmHelpStep"/>), then helping clear the zone through the Work Director (same safety rules,
    /// materials into the child's Backpack), and only when neither has work, the follow-child stroll. While the partner
    /// holds a zone order the stroll never runs, so the two never fight over <c>partner.controller</c>.
    /// </summary>
    private void TickPartnerTerritoryHelp(GameLocation terrLoc, NPC childNpc, NPC partner, GrownChildProfile profile, ulong gameTick, bool includeFarmHelp)
    {
        var director = GrownChildTerritoryWorkDirector.Instance;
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

        var path = GrownChildHouseholdRoutineService.ComputeFullMapAStarPath(loc, npc.TilePoint, goalTile, npc, maxExpansions: 6500);
        if (path != null && path.Count > 1)
        {
            var stack = new Stack<Point>(path.Count - 1);
            for (int i = path.Count - 1; i >= 1; i--)
                stack.Push(path[i]);
            npc.Halt();
            npc.controller = new PathFindController(stack, loc, npc, goalTile)
            {
                nonDestructivePathing = true
            };
            return true;
        }

        return NpcActionExecutor.TryStartPathTo(npc, loc, goalTile, allowWarpExit: false);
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
        Point kitchenSpot = GrownChildBuildingCatalogService.IsFarmHouse1Layout(cottageLoc)
            ? new Point(4, 5)
            : new Point(3, 5);
        kitchenSpot = FindViewportFreeStandTile(cottageLoc, kitchenSpot, partner.TilePoint, partner);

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
                Point adj = FindViewportFreeStandTile(cottageLoc, childNpc.TilePoint, partner.TilePoint, partner);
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
            Point kitchenSpot = GrownChildBuildingCatalogService.IsFarmHouse1Layout(cottageLoc)
                ? new Point(4, 5)
                : new Point(3, 5);
            kitchenSpot = FindViewportFreeStandTile(cottageLoc, kitchenSpot, partner.TilePoint, partner);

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

    private static void EnsurePartnerInsideCottage(NPC partner, GameLocation cottageLoc, GrownChildProfile profile, bool playDoorSound)
    {
        if (partner == null || cottageLoc == null)
            return;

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
            Point homeTile = exitTile != Point.Zero
                ? NpcActionExecutor.GetAdjacentWalkableTile(cottageLoc, new Point(exitTile.X, Math.Max(2, exitTile.Y - 1)), exitTile, partner)
                : GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);
            if (homeTile == Point.Zero)
                homeTile = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(cottageLoc, profile.SlotIndex + 1);

            Game1.warpCharacter(partner, cottageLoc.NameOrUniqueName, homeTile.ToVector2());
            if (playDoorSound && Game1.currentLocation == cottageLoc)
            {
                PlayPartnerHouseholdSound(cottageLoc, "doorClose");
            }
        }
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
                // QA Fix B (Q13): home on another map than the territory -> step out beside the child, never at the
                // home-map porch coordinates reinterpreted on the territory.
                bool homeOnTerritory = GrownChildTerritoryHelper.IsHomeExteriorOnTerritory(profile);
                Point porch = homeOnTerritory
                    ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                    : childNpc.TilePoint;
                if (porch != Point.Zero)
                {
                    LockPartnerToChildHousehold(partner);
                    partner.Halt();
                    Point stand = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, porch, porch, partner);
                    if (stand == Point.Zero) stand = porch;
                    if (Game1.currentLocation == cottageLoc)
                    {
                        PlayPartnerHouseholdSound(cottageLoc, "doorClose");
                    }
                    Game1.warpCharacter(partner, terrLoc.NameOrUniqueName, stand.ToVector2());
                    if (ReferenceEquals(Game1.currentLocation, terrLoc))
                    {
                        PlayPartnerHouseholdSound(terrLoc, "doorClose");
                    }
                }
            }
            else if (childNpc.currentLocation == cottageLoc && terrLoc != null && ReferenceEquals(partner.currentLocation, terrLoc) && cottageLoc != null)
            {
                if (ReferenceEquals(Game1.currentLocation, terrLoc))
                {
                    PlayPartnerHouseholdSound(terrLoc, "doorClose");
                }
                EnsurePartnerInsideCottage(partner, cottageLoc, profile, playDoorSound: true);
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
            if (partner.controller == null || dist > 5.0f)
            {
                Point adjToChild = NpcActionExecutor.GetAdjacentWalkableTile(loc, childNpc.TilePoint, partner.TilePoint, partner);
                if (adjToChild != Point.Zero && adjToChild != partner.TilePoint)
                {
                    TryStartAStarWalk(loc, partner, adjToChild);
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

        if (profile.IsRancher)
        {
            // Pet own child animals ONLY (strictly tagged with ChildAnimalOwner!) in child's real territory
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
                    unpet.Animal.wasPet.Value = true;
                    unpet.Animal.happiness.Value = Math.Min(255, unpet.Animal.happiness.Value + 32);
                    unpet.Animal.doEmote(20);
                    partner.doEmote(20);
                    _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                    _partnerNextStepTick[profile.ChildNpcId] = gameTick + 55UL;
                    _partnerStuckTicks[profile.ChildNpcId] = 0;

                    if (isMarried)
                        TryGrantMarriedDailyBonus(terrLoc, partner, profile, isRancher: true, gameTick);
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
                    Point walk = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, unpet.Animal.TilePoint, partner.TilePoint, partner);
                    TryStartAStarWalk(terrLoc, partner, walk);
                }
                return true;
            }
            else if (isMarried && !_marriedHelpDoneToday.Contains(profile.ChildNpcId))
            {
                // Pet inside child's Coop/Barn if animals stayed indoors & grant married couple bonus
                foreach (var (a, _) in GrownChildRanchService.GetOwnedAnimals(profile))
                {
                    if (!a.wasPet.Value)
                    {
                        a.wasPet.Value = true;
                        a.happiness.Value = Math.Min(255, a.happiness.Value + 32);
                        a.doEmote(20);
                    }
                }
                TryGrantMarriedDailyBonus(terrLoc, partner, profile, isRancher: true, gameTick);
            }
            return false;
        }
        else
        {
            if (GrownChildTerritoryHelper.CanPerformFarming(profile))
            {
                // Water ONLY dry HoeDirt explicitly tagged with child's MiniFarmOwnerModDataKey!
                Vector2 dryTile = Vector2.Zero;
                HoeDirt? dryDirt = null;
                float bestDist = float.MaxValue;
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
                        _partnerWateredCountToday[profile.ChildNpcId] = doneCount + 1;
                        _partnerNextStepTick[profile.ChildNpcId] = gameTick + 55UL;
                        _partnerStuckTicks[profile.ChildNpcId] = 0;

                        if (isMarried)
                            TryGrantMarriedDailyBonus(terrLoc, partner, profile, isRancher: false, gameTick);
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
                        Point walk = NpcActionExecutor.GetAdjacentWalkableTile(terrLoc, dryTile.ToPoint(), partner.TilePoint, partner);
                        TryStartAStarWalk(terrLoc, partner, walk);
                    }
                    return true;
                }
                else if (profile.HasCustomMiniFarmZone && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false)
                {
                    // v8.9.6 Partner also helps clear a natural weed/grass inside the child's custom mini-farm zone!
                    Rectangle customZone = profile.GetCustomMiniFarmRect();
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
                                bool isObjWeed = terrLoc.objects.TryGetValue(cand, out var wObj)
                                    && wObj != null
                                    && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(terrLoc, cand, wObj, out bool isTw, out bool isSt)
                                    && !isTw && !isSt;
                                bool isGrass = !isObjWeed && !terrLoc.objects.ContainsKey(cand)
                                    && terrLoc.terrainFeatures.TryGetValue(cand, out var tfg) && tfg is Grass;
                                if (!isObjWeed && !isGrass) continue;
                                if (!GrownChildMiniFarmService.HasImmediateWalkableNeighbor(terrLoc, cand.ToPoint())) continue;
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
                            if (isMarried)
                                TryGrantMarriedDailyBonus(terrLoc, partner, profile, isRancher: false, gameTick);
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
                            TryStartAStarWalk(terrLoc, partner, walk);
                        }
                        return true;
                    }
                }
            }

            if (isMarried && !_marriedHelpDoneToday.Contains(profile.ChildNpcId))
            {
                TryGrantMarriedDailyBonus(terrLoc, partner, profile, isRancher: false, gameTick);
            }
            return false;
        }
    }

    private void TryGrantMarriedDailyBonus(GameLocation terrLoc, NPC partner, GrownChildProfile profile, bool isRancher, ulong gameTick)
    {
        if (_marriedHelpDoneToday.Contains(profile.ChildNpcId))
            return;
        _marriedHelpDoneToday.Add(profile.ChildNpcId);

        int bonus = Game1.random.Next(75, 151);
        profile.SavingsGold += bonus;
        profile.TotalGoldEarned += bonus;
        GrownChildEconomyService.Instance.EvaluateGrowthStageProgression(profile, announce: false);
        GrownChildEconomyService.Instance.RecordLedgerTransaction(
            profile,
            bonus,
            "partner_bonus",
            I18n.Get("grown_child.ledger.kind.partner_bonus", new { partnerName = partner.displayName ?? profile.PartnerNpcId }),
            notifyParentIfSale: true);

        if (ReferenceEquals(Game1.currentLocation, terrLoc) && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(terrLoc, partner, gameTick))
        {
            int v = 1 + (Math.Abs(Game1.Date.TotalDays + profile.SlotIndex) % 2);
            bool useRancherHelpLine = isRancher && GrownChildRanchService.HasCompletedCoop(profile);
            string key = useRancherHelpLine ? $"grown_child.married.help_rancher.v{v}" : $"grown_child.married.help_farmer.v{v}";
            string line = I18n.Get(key, new
            {
                childName = profile.DisplayName,
                gold = bonus.ToString()
            });
            partner.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(partner, line, 4400);
            BubbleBreathingDirector.Instance.RecordSpeech(terrLoc, partner, gameTick, 4400, isPrioritySpeech: false);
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
            || (Game1.timeOfDay >= 1130 && Game1.timeOfDay < 1530 && ShopDutyDetector.HasValleyShopOrWorkDuty(partner)))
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
