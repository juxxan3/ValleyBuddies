using StardewModdingAPI;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Systems;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Execution;

public sealed partial class NpcActionExecutor
{
    private void TickSpouseChores(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick)
    {
        if (gameTick < state.NextActionTick) return;

        var farm = Game1.getFarm();
        if (farm == null) return;

        spouse.speed = 2;
        spouse.addedSpeed = 0;

        if (state.InsideAnimalBuilding && spouse.currentLocation is AnimalHouse currentAh)
        {
            StepNpcControllerIfLocationUnattended(spouse, currentAh);
        }
        else if (state.InsideGreenhouse && spouse.currentLocation != null)
        {
            StepNpcControllerIfLocationUnattended(spouse, spouse.currentLocation);
        }

        // Throttle heavy farm/greenhouse/building chore scans to 6x/sec instead of 60x/sec (movement still runs smoothly at 60 FPS!)
        if (gameTick % 10 != 0)
            return;

        bool mustExit = state.ShouldReturnHomeAfterExitingBuilding || Game1.timeOfDay >= 1730;

        // FASE 0: Salida real por la puerta a Farm (con 2 pasos, verificación <= 1.6f y cero teletransporte)
        if (state.ChoresPhase == 0 && TickSpouseChoresExitHouse(owner, spouse, state, gameTick, farm, mustExit)) return;

        // FASE 1: Regar cultivos secos en la granja exterior
        if (state.ChoresPhase == 1 && TickSpouseChoresWaterFarm(owner, spouse, state, gameTick, farm, mustExit)) return;

        // FASE 2: Cosechar cultivos maduros en la granja exterior (con escudo anti-colmenas y cosecha directa 1x)
        if (state.ChoresPhase == 2 && TickSpouseChoresHarvestFarm(owner, spouse, state, gameTick, farm, mustExit)) return;

        // PASO 3: Invernadero (Greenhouse) — regar y cosechar adentro, saliendo físicamente a Farm
        if (state.ChoresPhase == 3 && TickSpouseChoresGreenhouse(owner, spouse, state, gameTick, farm, mustExit)) return;

        // PASO 4: Depositar TODA la cosecha y productos animales en Cofres de Farm
        if (state.ChoresPhase == 4 && TickSpouseChoresDepositHarvest(owner, spouse, state, gameTick, farm, mustExit)) return;

        // PASO 5: Ganado, productos animales y corrales (Farm exteriores + Coop/Barn interiores)
        if (state.ChoresPhase == 5 && TickSpouseChoresAnimals(owner, spouse, state, gameTick, farm, mustExit)) return;

        // PASO 6: Regreso a casa caminando físicamente (CERO teletransporte a distancia)
        if (state.ChoresPhase == 6 && TickSpouseChoresReturnHome(owner, spouse, state, gameTick, farm, mustExit)) return;
    }

    private bool TickSpouseChoresExitHouse(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        // Si ya está en Farm, saltar directo a su rol correspondiente
        if (spouse.currentLocation is Farm)
        {
            state.ChoresPhase = ResolveSharedHouseholdStartPhase(owner, spouse, farm, state);
            state.PhaseStartedTick = gameTick;
            return true;
        }

        // v7.0.0 Hogar Compartido: si hoy le tocó el rol de orden de casa y cocina, entra directo a rutina interior
        Promise promise = Tomorrow.Of(owner, spouse.Name);
        if (HasTheHouseToday(owner, spouse, promise))
        {
            ModEntry.ModMonitor?.Log($"[SpouseHome] SharedHousehold gave the house to {spouse.Name} today. Transitioning directly to IndoorLiving.", LogLevel.Debug);
            EnterIndoorLivingPhase(state, spouse, gameTick);
            return true;
        }

        // Si no hay tareas en granja hoy (o llueve y no hay animales/invernadero), pasar directamente a vida doméstica interior
        // Solo escanear una vez al iniciar la salida (evitar re-escanear toda la granja mientras camina a la puerta)
        if (state.DoorExitSubStep == 0 && !state.CurrentNavTarget.HasValue && !HasAnyFarmChores(farm, state, _config, owner))
        {
            ModEntry.ModMonitor?.Log($"[SpouseHome] No farm chores detected today for {spouse.Name}. Transitioning directly to IndoorLiving.", LogLevel.Debug);
            EnterIndoorLivingPhase(state, spouse, gameTick);
            return true;
        }

        var house = spouse.currentLocation as FarmHouse ?? GetOwnerHouse(owner);
        if (house != null && spouse.currentLocation == house)
        {
            Point entry = house.getEntryLocation();
            Point doorApproach = new Point(entry.X, Math.Max(4, entry.Y - 2));
            Point doorThreshold = new Point(entry.X, entry.Y - 1);

            if (state.DoorExitSubStep == 0)
            {
                var res = WalkPhysicallyTo(spouse, house, doorApproach, state, gameTick, 1.5f);
                if (res == WalkResult.Walking) return true;
                state.DoorExitSubStep = 1;
            }

            if (state.DoorExitSubStep == 1)
            {
                var res = WalkPhysicallyTo(spouse, house, doorThreshold, state, gameTick, 1.4f);
                float distToThreshold = Vector2.Distance(spouse.TilePoint.ToVector2(), doorThreshold.ToVector2());

                // CONDICIÓN OBLIGATORIA DE CRUCE: dist <= 1.6f o unreachable de emergencia tras 10s
                if (distToThreshold > 1.6f && res == WalkResult.Walking)
                {
                    return true;
                }

                if (res == WalkResult.Unreachable && distToThreshold > 1.6f)
                {
                    ModEntry.ModMonitor?.Log($"[SpouseHome] DoorOut fallback for {spouse.Name} after being blocked.", LogLevel.Debug);
                }

                // whoever stays at home gets a goodbye before the door closes
                if (SaysGoodbye(owner, spouse, state, house, gameTick))
                    return true;

                // Cruce físico de la puerta
                spouse.Halt();
                spouse.controller = null;
                spouse.faceDirection(2);

                if (Game1.currentLocation == house)
                {
                    Game1.playSound("doorClose");
                }

                Vector2 porchTile = GetSafeFarmPorchTile(farm, house, owner);
                SafeWarpNpc(spouse, farm, porchTile);

                if (Game1.currentLocation is Farm)
                {
                    Game1.playSound("doorClose");
                }

                spouse.speed = 2;
                spouse.addedSpeed = 0;
                spouse.controller = null;
                spouse.Halt();
                spouse.faceDirection(2);

                state.HasGoneOutToday = true;
                ModEntry.ModMonitor?.Log($"[SpouseHome] Warped {spouse.Name} out to Farm at {porchTile} for FarmChores (distToThreshold={distToThreshold:F2})", LogLevel.Debug);

                string headingOutMsg = I18n.Get(promise switch { Promise.Water => "promise.start.water", Promise.Animals => "promise.start.animals", _ => "spouse.chores.heading_out" }, new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName });
                ModEntry.ConversationBridge.ShowCompanionBubble(spouse, headingOutMsg, 3500);
            }
        }

        state.ChoresPhase = ResolveSharedHouseholdStartPhase(owner, spouse, farm, state);
        state.NextActionTick = gameTick + 45; // 0.75s pausa natural
        state.PhaseStartedTick = gameTick;
        state.DoorExitSubStep = 0;
        return true;
    }

    /// <summary>When the work of the farm is shared, one of them looks after the house and does not go out.</summary>
    private bool HasTheHouseToday(Farmer owner, NPC spouse, Promise promise) =>
        _config?.EnableSharedHouseholdLife == true
        && _config.EnableSharedHouseholdChoreSplit
        && promise is not (Promise.Water or Promise.Animals)
        && SharedHouseholdService.Instance.TryGetAssignedFarmRole(owner.UniqueMultiplayerID, spouse.Name, out string role)
        && role == SharedHouseholdService.RoleHome;

    private bool GoesOutToWork(Farmer owner, NPC spouse, SpouseHomeState state, Farm? farm) =>
        farm != null && !HasTheHouseToday(owner, spouse, Tomorrow.Of(owner, spouse.Name)) && HasAnyFarmChores(farm, state, _config, owner);

    /// <summary>Once a day, at the door: a kiss for whoever is next to them, and only the words for whoever is farther inside.</summary>
    /// <returns>True when something was said, and the door has to wait a little.</returns>
    private static bool SaysGoodbye(Farmer owner, NPC spouse, SpouseHomeState state, FarmHouse house, ulong gameTick)
    {
        if (state.DidFarewellKissToday || !ReferenceEquals(owner.currentLocation, house))
            return false;
        state.DidFarewellKissToday = true;
        spouse.Halt();
        spouse.controller = null;
        spouse.faceGeneralDirection(owner.Position);
        bool isNear = Vector2.Distance(spouse.Tile, owner.Tile) <= 2.6f;
        if (isNear)
            ToolAnimationService.PlayAffectionBurst(house, spouse, owner, isKiss: !(owner.friendshipData.TryGetValue(spouse.Name, out Friendship? bond) && bond.IsRoommate()), playPlayerLean: !owner.isMoving());
        string line = $"spouse.chores.farewell_kiss.v{(isNear ? Game1.random.Next(1, 3) : 1)}";
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, I18n.Get(line, new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName }), 4000);
        state.NextActionTick = gameTick + 130;
        return true;
    }

    private bool TickSpouseChoresWaterFarm(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        if (state.ShouldReturnHomeAfterExitingBuilding)
        {
            ReleaseSpouseClaims(spouse.Name);
            state.ChoresPhase = state.HarvestBasket.Count > 0 ? 4 : 6;
            state.PhaseStartedTick = gameTick;
            return true;
        }
        state.HasStartedAgriculturalChoresToday = true;
        bool isPromised = Tomorrow.Of(owner, spouse.Name) == Promise.Water;
        if (!Game1.IsRainingHere(farm) && state.WateredCount < (isPromised ? 1500 : 150))
        {
            // O(1) reuse of active dry crop target while walking so we never re-scan Farm.terrainFeatures every step
            Point dryCrop = Point.Zero;
            if (state.CurrentNavTarget.HasValue)
            {
                Point curT = state.CurrentNavTarget.Value;
                if (!state.SkippedChoreTilesToday.Contains(curT)
                    && (!_claimedWaterTiles.TryGetValue(curT, out var curClaimer) || string.Equals(curClaimer, spouse.Name, StringComparison.OrdinalIgnoreCase))
                    && farm.terrainFeatures.TryGetValue(curT.ToVector2(), out var curTf)
                    && curTf is HoeDirt curDirt
                    && curDirt.crop != null
                    && !curDirt.crop.dead.Value
                    && !curDirt.isWatered()
                    && curDirt.state.Value == HoeDirt.dry)
                {
                    dryCrop = curT;
                }
            }
            if (dryCrop == Point.Zero)
                dryCrop = FindUnwateredCropTile(farm, spouse.TilePoint, isPromised ? 120 : 35, state.SkippedChoreTilesToday, spouse.Name);
            if (dryCrop != Point.Zero)
            {
                _claimedWaterTiles[dryCrop] = spouse.Name;
                var res = WalkPhysicallyTo(spouse, farm, dryCrop, state, gameTick, 1.5f);
                if (res == WalkResult.Walking) return true;
                if (res == WalkResult.Unreachable)
                {
                    _claimedWaterTiles.Remove(dryCrop);
                    state.SkippedChoreTilesToday.Add(dryCrop);
                    return true;
                }

                if (res == WalkResult.Arrived)
                {
                    _claimedWaterTiles.Remove(dryCrop);
                    spouse.Halt();
                    spouse.faceGeneralDirection(dryCrop.ToVector2() * 64f);
                    ToolAnimationService.PlayWateringCanPour(farm, spouse, dryCrop);
                    if (farm.terrainFeatures.TryGetValue(dryCrop.ToVector2(), out var tf) && tf is HoeDirt dirt)
                    {
                        dirt.state.Value = HoeDirt.watered;
                    }
                    state.WateredCount++;
                    if (isPromised)
                        state.WateredCount += WaterAround(farm, dryCrop);
                    state.NextActionTick = gameTick + 40; // ~0.7s pausa calmada
                    return true;
                }
            }
        }

        if (isPromised && state.WateredCount > 0)
            state.Kept = Promise.Water;
        ReleaseSpouseClaims(spouse.Name);
        state.CurrentNavTarget = null;
        state.ChoresPhase = 2; // Siguiente: Harvesting Farm
        state.PhaseStartedTick = gameTick;
        ModEntry.ModMonitor?.Log($"[SpouseHome] Chores phase transition for {spouse.Name} -> 2 (Harvesting Farm)", LogLevel.Debug);
        return true;
    }

    private bool TickSpouseChoresHarvestFarm(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        if (state.ShouldReturnHomeAfterExitingBuilding)
        {
            ReleaseSpouseClaims(spouse.Name);
            state.ChoresPhase = state.HarvestBasket.Count > 0 ? 4 : 6;
            state.PhaseStartedTick = gameTick;
            return true;
        }
        if (_config?.EnableSpouseAutoHarvest == true && state.HarvestedCount < 120)
        {
            // O(1) reuse of active ripe crop target ONLY when already approved & claimed by this spouse (preserves Bee House & Giant Crop shields!)
            Point ripeCrop = Point.Zero;
            if (state.CurrentNavTarget.HasValue)
            {
                Point curT = state.CurrentNavTarget.Value;
                if (!state.SkippedChoreTilesToday.Contains(curT)
                    && _claimedHarvestTiles.TryGetValue(curT, out var hClaimer)
                    && string.Equals(hClaimer, spouse.Name, StringComparison.OrdinalIgnoreCase)
                    && farm.terrainFeatures.TryGetValue(curT.ToVector2(), out var curTf)
                    && curTf is HoeDirt curDirt
                    && curDirt.crop != null
                    && !curDirt.crop.dead.Value
                    && curDirt.readyForHarvest()
                    && !curDirt.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.MiniFarmOwnerModDataKey))
                {
                    ripeCrop = curT;
                }
            }
            if (ripeCrop == Point.Zero)
                ripeCrop = FindHarvestableCropTile(farm, spouse.TilePoint, 35, state.SkippedChoreTilesToday, spouse.Name);
            if (ripeCrop != Point.Zero)
            {
                _claimedHarvestTiles[ripeCrop] = spouse.Name;
                var res = WalkPhysicallyTo(spouse, farm, ripeCrop, state, gameTick, 1.5f);
                if (res == WalkResult.Walking) return true;
                if (res == WalkResult.Unreachable)
                {
                    _claimedHarvestTiles.Remove(ripeCrop);
                    state.SkippedChoreTilesToday.Add(ripeCrop);
                    return true;
                }

                if (res == WalkResult.Arrived)
                {
                    _claimedHarvestTiles.Remove(ripeCrop);
                    if (farm.terrainFeatures.TryGetValue(ripeCrop.ToVector2(), out var tf) && tf is HoeDirt dirt && dirt.crop != null)
                    {
                        spouse.Halt();
                        spouse.faceGeneralDirection(ripeCrop.ToVector2() * 64f);

                        if (TryHarvestSpouseCrop(dirt, ripeCrop, farm, state, owner))
                        {
                            state.HarvestedCount++;
                            if (dirt.readyForHarvest())
                                state.SkippedChoreTilesToday.Add(ripeCrop);
                            state.NextActionTick = gameTick + 40;
                            return true;
                        }
                        state.SkippedChoreTilesToday.Add(ripeCrop);
                        return true;
                    }
                }
            }
        }

        ReleaseSpouseClaims(spouse.Name);
        state.CurrentNavTarget = null;
        state.ChoresPhase = 3; // Siguiente: Paso 3 — Invernadero (Greenhouse)
        state.PhaseStartedTick = gameTick;
        ModEntry.ModMonitor?.Log($"[SpouseHome] Chores phase transition for {spouse.Name} -> 3 (Greenhouse)", LogLevel.Debug);
        return true;
    }

    private bool TickSpouseChoresGreenhouse(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        bool isGhUnlocked = farm.greenhouseUnlocked.Value || Game1.MasterPlayer.hasOrWillReceiveMail("ccPantry");
        var gh = Game1.getLocationFromName("Greenhouse");
        Point ghDoor = GetGreenhouseDoor(farm);

        if (isGhUnlocked && gh is GameLocation validGh && ((!state.GreenhouseVisitedToday && !mustExit) || state.InsideGreenhouse))
        {
            Point ghApproach = new Point(ghDoor.X, ghDoor.Y + 1);
            bool alreadyHeadingToGh = !state.InsideGreenhouse && state.CurrentNavTarget == ghApproach;
            bool ghHasWork = state.InsideGreenhouse || alreadyHeadingToGh
                || FindUnwateredCropTile(validGh, new Point(10, 15), 25, state.SkippedChoreTilesToday, spouse.Name) != Point.Zero
                || ((_config?.EnableSpouseAutoHarvest == true) && FindHarvestableCropTile(validGh, new Point(10, 15), 25, state.SkippedChoreTilesToday, spouse.Name) != Point.Zero);

            if (ghHasWork)
            {
                if (!state.InsideGreenhouse)
                {
                    Point approach = ghApproach;
                    var res = WalkPhysicallyTo(spouse, farm, approach, state, gameTick, 1.8f);
                    if (res == WalkResult.Walking) return true;
                    if (res == WalkResult.Unreachable)
                    {
                        state.GreenhouseVisitedToday = true;
                        state.ChoresPhase = 4;
                        state.PhaseStartedTick = gameTick;
                        return true;
                    }

                    string ghMsg = I18n.Get("spouse.chores.heading_greenhouse", new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName });
                    ModEntry.ConversationBridge.ShowCompanionBubble(spouse, ghMsg, 3500);

                    if (Game1.currentLocation is Farm) Game1.playSound("doorClose");
                    Point insideTile = new Point(10, 22);
                    if (validGh.warps != null && validGh.warps.Count > 0)
                    {
                        var w = validGh.warps.FirstOrDefault(wp => wp.TargetName.Equals("Farm", StringComparison.OrdinalIgnoreCase)) ?? validGh.warps[0];
                        insideTile = new Point(w.X, Math.Max(1, w.Y - 1));
                    }

                    SafeWarpNpc(spouse, validGh, insideTile.ToVector2());
                    if (Game1.currentLocation == validGh) Game1.playSound("doorClose");
                    spouse.speed = 2;
                    spouse.addedSpeed = 0;
                    spouse.Halt();

                    state.InsideGreenhouse = true;
                    state.ActiveSubBuildingDoorMap = "Greenhouse";
                    state.ActiveSubBuildingFarmDoorTile = approach;
                    state.ActiveSubBuildingInsideExitTile = insideTile;
                    state.GreenhouseVisitedToday = true;
                    state.PhaseStartedTick = gameTick;
                    state.NextActionTick = gameTick + 40;
                    return true;
                }
                else
                {
                    if (spouse.currentLocation == validGh)
                    {
                        StepNpcControllerIfLocationUnattended(spouse, validGh);

                        if (!mustExit && state.GreenhouseWateredCount < 150)
                        {
                            Point dryCrop = FindUnwateredCropTile(validGh, spouse.TilePoint, 30, state.SkippedChoreTilesToday, spouse.Name);
                            if (dryCrop != Point.Zero)
                            {
                                var res = WalkPhysicallyTo(spouse, validGh, dryCrop, state, gameTick, 1.5f);
                                if (res == WalkResult.Walking) return true;
                                if (res == WalkResult.Unreachable)
                                {
                                    state.SkippedChoreTilesToday.Add(dryCrop);
                                    return true;
                                }

                                if (res == WalkResult.Arrived)
                                {
                                    spouse.Halt();
                                    spouse.faceGeneralDirection(dryCrop.ToVector2() * 64f);
                                    ToolAnimationService.PlayWateringCanPour(validGh, spouse, dryCrop);
                                    if (validGh.terrainFeatures.TryGetValue(dryCrop.ToVector2(), out var tf) && tf is HoeDirt dirt)
                                    {
                                        dirt.state.Value = HoeDirt.watered;
                                    }
                                    state.GreenhouseWateredCount++;
                                    state.NextActionTick = gameTick + 40;
                                    return true;
                                }
                            }
                        }

                        if (!mustExit && _config?.EnableSpouseAutoHarvest == true && state.GreenhouseHarvestedCount < 120)
                        {
                            Point ripeCrop = FindHarvestableCropTile(validGh, spouse.TilePoint, 30, state.SkippedChoreTilesToday, spouse.Name);
                            if (ripeCrop != Point.Zero)
                            {
                                var res = WalkPhysicallyTo(spouse, validGh, ripeCrop, state, gameTick, 1.5f);
                                if (res == WalkResult.Walking) return true;
                                if (res == WalkResult.Unreachable)
                                {
                                    state.SkippedChoreTilesToday.Add(ripeCrop);
                                    return true;
                                }

                                if (res == WalkResult.Arrived)
                                {
                                    if (validGh.terrainFeatures.TryGetValue(ripeCrop.ToVector2(), out var tf) && tf is HoeDirt dirt && dirt.crop != null)
                                    {
                                        spouse.Halt();
                                        spouse.faceGeneralDirection(ripeCrop.ToVector2() * 64f);

                                        if (TryHarvestSpouseCrop(dirt, ripeCrop, validGh, state, owner))
                                        {
                                            state.GreenhouseHarvestedCount++;
                                            if (dirt.readyForHarvest())
                                                state.SkippedChoreTilesToday.Add(ripeCrop);
                                            state.NextActionTick = gameTick + 40;
                                            return true;
                                        }
                                        state.SkippedChoreTilesToday.Add(ripeCrop);
                                        return true;
                                    }
                                }
                            }
                        }

                        // Caminar a la puerta interior de salida del Invernadero
                        Point insideExitTile = state.ActiveSubBuildingInsideExitTile != Point.Zero
                            ? state.ActiveSubBuildingInsideExitTile
                            : (validGh.warps != null && validGh.warps.Count > 0 ? new Point(validGh.warps[0].X, Math.Max(1, validGh.warps[0].Y - 1)) : new Point(10, 22));

                        var exitRes = WalkPhysicallyTo(spouse, validGh, insideExitTile, state, gameTick, 1.8f);
                        if (exitRes == WalkResult.Walking) return true;

                        if (Game1.currentLocation == validGh) Game1.playSound("doorClose");
                        SafeWarpNpc(spouse, farm, new Vector2(ghDoor.X, ghDoor.Y + 1));
                        if (Game1.currentLocation is Farm) Game1.playSound("doorClose");
                        spouse.speed = 2;
                        spouse.addedSpeed = 0;
                        spouse.Halt();

                        state.InsideGreenhouse = false;
                        state.ActiveSubBuildingDoorMap = null;
                        state.NextActionTick = gameTick + 40;

                        state.ChoresPhase = 4; // Siguiente: Paso 4 — Depositar cosecha en cofres
                        state.PhaseStartedTick = gameTick;
                        return true;
                    }
                    else
                    {
                        state.InsideGreenhouse = false;
                        state.ActiveSubBuildingDoorMap = null;
                    }
                }
            }
        }

        if (state.InsideGreenhouse)
        {
            if (gh is GameLocation validGh2 && spouse.currentLocation == validGh2)
            {
                Point insideExitTile = new Point(10, 22);
                var exitRes = WalkPhysicallyTo(spouse, validGh2, insideExitTile, state, gameTick, 1.8f);
                if (exitRes == WalkResult.Walking) return true;
                SafeWarpNpc(spouse, farm, new Vector2(ghDoor.X, ghDoor.Y + 1));
            }
            state.InsideGreenhouse = false;
            state.ActiveSubBuildingDoorMap = null;
        }

        state.ChoresPhase = 4; // Siguiente: Paso 4 — Depositar cosecha en cofres
        state.PhaseStartedTick = gameTick;
        ModEntry.ModMonitor?.Log($"[SpouseHome] Chores phase transition for {spouse.Name} -> 4 (Depositing Harvest in Chests)", LogLevel.Debug);
        return true;
    }

    private bool TickSpouseChoresDepositHarvest(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        static bool CanChestAcceptAnyItem(Chest c, IEnumerable<Item> items)
        {
            if (c.Items.Count < c.GetActualCapacity()) return true;
            foreach (var existing in c.Items)
            {
                if (existing == null) return true;
                foreach (var it in items)
                {
                    if (it != null && existing.canStackWith(it) && existing.Stack < existing.maximumStackSize())
                        return true;
                }
            }
            return false;
        }

        if (state.HarvestBasket.Count > 0 && spouse.currentLocation is Farm)
        {
            var chest = farm.Objects.Values.OfType<Chest>()
                .Where(c => c.playerChest.Value && !c.fridge.Value && c.SpecialChestType == Chest.SpecialChestTypes.None && !state.SkippedChoreTilesToday.Contains(new Point((int)c.TileLocation.X, (int)c.TileLocation.Y)) && CanChestAcceptAnyItem(c, state.HarvestBasket))
                .OrderBy(c => Vector2.DistanceSquared(c.TileLocation, spouse.TilePoint.ToVector2()))
                .FirstOrDefault();

            if (chest != null)
            {
                Point chestTile = new Point((int)chest.TileLocation.X, (int)chest.TileLocation.Y);
                Point standTile = FindClosestWalkableCardinalNeighbor(farm, chestTile, spouse);

                var res = WalkPhysicallyTo(spouse, farm, standTile, state, gameTick, 1.5f);
                if (res == WalkResult.Walking) return true;

                float distToChest = Vector2.Distance(spouse.TilePoint.ToVector2(), chestTile.ToVector2());
                if (res == WalkResult.Arrived && distToChest <= 2.2f)
                {
                    spouse.Halt();
                    spouse.faceGeneralDirection(chestTile.ToVector2() * 64f + new Vector2(32f, 32f));
                    farm.playSound("openChest");
                    foreach (var item in state.HarvestBasket.ToList())
                    {
                        if (chest.addItem(item) == null)
                            state.HarvestBasket.Remove(item);
                    }
                    string depMsg = state.CollectedAnimalProductsCount > 0
                        ? I18n.Get("chore.eggs_deposited_chest", new { count = state.CollectedAnimalProductsCount, playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName })
                        : I18n.Get("spouse.chores.deposited_chest", new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName });
                    if (state.HarvestBasket.Count == 0)
                        state.CollectedAnimalProductsCount = 0;
                    ModEntry.ConversationBridge.ShowCompanionBubble(spouse, depMsg, 3000);
                    state.NextActionTick = gameTick + 45;

                    // Si todavía quedan ítems (este cofre se llenó), marcar cofre como lleno hoy y buscar otro si hay disponible
                    if (state.HarvestBasket.Count > 0)
                    {
                        state.SkippedChoreTilesToday.Add(chestTile);
                        bool anotherChestAvailable = farm.Objects.Values.OfType<Chest>()
                            .Any(c => c != chest && c.playerChest.Value && !c.fridge.Value && c.SpecialChestType == Chest.SpecialChestTypes.None && !state.SkippedChoreTilesToday.Contains(new Point((int)c.TileLocation.X, (int)c.TileLocation.Y)) && CanChestAcceptAnyItem(c, state.HarvestBasket));
                        if (anotherChestAvailable)
                        {
                            return true; // Siguiente tick busca el otro cofre
                        }
                        else
                        {
                            state.HasPendingHarvestForOwner = true;
                        }
                    }
                }
                else
                {
                    state.SkippedChoreTilesToday.Add(chestTile);
                    ModEntry.ModMonitor?.Log($"[SpouseHome] {spouse.Name} could not reach or fill chest at {chestTile} (res={res}, dist={distToChest:F2}). Retaining items in basket.", LogLevel.Debug);
                    state.HasPendingHarvestForOwner = true;
                }
            }
            else
            {
                // No hay cofres disponibles con espacio: retener para entrega al dueño
                state.HasPendingHarvestForOwner = true;
            }
        }

        if (StartsWithAnimals(owner, spouse))
        {
            if (!state.HasStartedAgriculturalChoresToday && !mustExit && Game1.timeOfDay < 1600 && !state.GreenhouseVisitedToday)
            {
                state.ChoresPhase = 1; // Farmhand spouse assists with agricultural role
                state.PhaseStartedTick = gameTick;
                ModEntry.ModMonitor?.Log($"[SpouseHome] Farmhand spouse {spouse.Name} deposited livestock products ({Game1.timeOfDay}). Assisting with agricultural chores.", LogLevel.Debug);
                return true;
            }
            state.ChoresPhase = 6; // Farmhand spouse finished chores -> return home
            state.PhaseStartedTick = gameTick;
            ModEntry.ModMonitor?.Log($"[SpouseHome] Farmhand spouse {spouse.Name} finished chores. Returning home.", LogLevel.Debug);
            return true;
        }

        if (!state.LivestockCompletedToday && !mustExit && Game1.timeOfDay < 1600)
        {
            state.ChoresPhase = 5; // Host spouse assists with livestock
            state.PhaseStartedTick = gameTick;
            ModEntry.ModMonitor?.Log($"[SpouseHome] Host spouse {spouse.Name} finished agricultural chores early ({Game1.timeOfDay}). Assisting with livestock.", LogLevel.Debug);
            return true;
        }
        else
        {
            state.ChoresPhase = 6; // Return home cleanly without phase loops
            state.PhaseStartedTick = gameTick;
            ModEntry.ModMonitor?.Log($"[SpouseHome] Host spouse {spouse.Name} transitioning to ReturnHome (LivestockCompleted={state.LivestockCompletedToday}, time={Game1.timeOfDay}).", LogLevel.Debug);
            return true;
        }
    }

    /// <summary>An animal that sees somebody it knows coming stays where it is, instead of being chased all over the place.</summary>
    private static void WaitForThem(FarmAnimal animal, NPC who)
    {
        if (Vector2.DistanceSquared(animal.Tile, who.Tile) < 30f)
            animal.Halt();
    }

    private bool TickSpouseChoresAnimals(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        // 5A: Mascotas, productos en el suelo y animales exteriores en Farm
        if (!state.InsideAnimalBuilding && !mustExit)
        {
            // Acariciar mascota (Pet: gato o perro)
            var unpettedPet = farm.characters.OfType<Pet>()
                .Where(p => p != null && !state.PettedPetNamesToday.Contains(p.Name))
                .OrderBy(p => Vector2.DistanceSquared(spouse.Tile, p.Tile))
                .FirstOrDefault();
            if (unpettedPet != null)
            {
                Point petTile = unpettedPet.TilePoint;
                var res = WalkPhysicallyTo(spouse, farm, petTile, state, gameTick, 2.0f);
                if (res == WalkResult.Walking) return true;
                if (res == WalkResult.Unreachable)
                {
                    state.PettedPetNamesToday.Add(unpettedPet.Name);
                    return true;
                }

                if (res == WalkResult.Arrived)
                {
                    spouse.Halt();
                    spouse.faceGeneralDirection(unpettedPet.Position);
                    if (!spouse.IsEmoting) spouse.doEmote(20);
                    if (!unpettedPet.IsEmoting) unpettedPet.doEmote(20);

                    string petSound = unpettedPet.petType.Value.Equals("Cat", StringComparison.OrdinalIgnoreCase) ? "cat" : (unpettedPet.petType.Value.Equals("Dog", StringComparison.OrdinalIgnoreCase) ? "dog_bark" : "dwop");
                    try { unpettedPet.playContentSound(); } catch { farm.playSound(petSound); }
                    unpettedPet.friendshipTowardFarmer.Value = Math.Min(1000, unpettedPet.friendshipTowardFarmer.Value + 12);
                    unpettedPet.grantedFriendshipForPet.Value = true;
                    state.PettedPetNamesToday.Add(unpettedPet.Name);
                    state.NextActionTick = gameTick + 45;
                    return true;
                }
            }

            // Llenar cuenco de agua de la mascota si está seco
            if (!state.FilledPetBowlToday)
            {
                var dryBowl = farm.buildings.OfType<PetBowl>().FirstOrDefault(b => b != null && !b.watered.Value);
                if (dryBowl != null)
                {
                    Point bowlTile = new Point(dryBowl.tileX.Value, dryBowl.tileY.Value + 1);
                    var res = WalkPhysicallyTo(spouse, farm, bowlTile, state, gameTick, 1.8f);
                    if (res == WalkResult.Walking) return true;
                    if (res == WalkResult.Unreachable)
                    {
                        state.FilledPetBowlToday = true;
                        return true;
                    }

                    if (res == WalkResult.Arrived)
                    {
                        spouse.Halt();
                        dryBowl.watered.Value = true;
                        farm.playSound("glug");
                        if (!spouse.IsEmoting) spouse.doEmote(20);
                        state.FilledPetBowlToday = true;
                        state.NextActionTick = gameTick + 45;
                        return true;
                    }
                }
                else
                {
                    state.FilledPetBowlToday = true;
                }
            }

            // Recoger productos animales naturales en el suelo de Farm (trufas, huevos exteriores, lana, etc.)
            var extFloorProd = farm.Objects.Pairs
                .Where(kv => FarmTaskHelper.IsAnimalProductObject(farm, kv.Value) && !state.SkippedChoreTilesToday.Contains(new Point((int)kv.Key.X, (int)kv.Key.Y)))
                .OrderBy(kv => Vector2.DistanceSquared(spouse.Tile, kv.Key))
                .FirstOrDefault();

            if (extFloorProd.Value != null)
            {
                Point prodTile = new Point((int)extFloorProd.Key.X, (int)extFloorProd.Key.Y);
                var res = WalkPhysicallyTo(spouse, farm, prodTile, state, gameTick, 1.8f);
                if (res == WalkResult.Walking) return true;
                if (res == WalkResult.Unreachable)
                {
                    state.SkippedChoreTilesToday.Add(prodTile);
                    return true;
                }

                if (res == WalkResult.Arrived)
                {
                    spouse.Halt();
                    spouse.faceGeneralDirection(extFloorProd.Key * 64f);
                    farm.Objects.Remove(extFloorProd.Key);
                    HarvestRules.Grade(extFloorProd.Value, extFloorProd.Key, farm, owner);
                    AddHarvestItem(state.HarvestBasket, extFloorProd.Value);
                    farm.playSound("coin");
                    if (!spouse.IsEmoting) spouse.doEmote(20);
                    state.NextActionTick = gameTick + 35;
                    return true;
                }
            }

            if (state.PettedCount < 100)
            {
                var unpetted = farm.animals.Values
                    .Where(a => a != null && !a.wasPet.Value && !state.SkippedAnimalIdsToday.Contains(a.myID.Value) && (!_claimedAnimalIds.TryGetValue(a.myID.Value, out var claimer) || string.Equals(claimer, spouse.Name, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(a => _claimedAnimalIds.ContainsKey(a.myID.Value) ? 0 : 1).ThenBy(a => Vector2.DistanceSquared(spouse.Tile, a.Tile))
                    .FirstOrDefault();
                if (unpetted != null)
                {
                    _claimedAnimalIds[unpetted.myID.Value] = spouse.Name;
                    WaitForThem(unpetted, spouse);
                    Point animalTile = unpetted.TilePoint;
                    // (over a fence is near enough)
                    var res = WalkPhysicallyTo(spouse, farm, animalTile, state, gameTick, 2.3f);
                    if (res == WalkResult.Walking) return true;
                    if (res == WalkResult.Unreachable)
                    {
                        _claimedAnimalIds.Remove(unpetted.myID.Value);
                        state.SkippedAnimalIdsToday.Add(unpetted.myID.Value);
                        return true;
                    }

                    if (res == WalkResult.Arrived)
                    {
                        _claimedAnimalIds.Remove(unpetted.myID.Value);
                        spouse.Halt();
                        spouse.faceGeneralDirection(unpetted.Position);
                        if (!unpetted.wasPet.Value)
                        {
                            try { unpetted.pet(owner, is_auto_pet: false); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                        }
                        if (!unpetted.wasPet.Value)
                        {
                            unpetted.wasPet.Value = true;
                            unpetted.friendshipTowardFarmer.Value = Math.Min(1000, unpetted.friendshipTowardFarmer.Value + 15);
                            unpetted.happiness.Value = (byte)Math.Min(255, (int)unpetted.happiness.Value + 30);
                        }
                        if (!unpetted.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.AnimalOwnerModDataKey)
                            && FarmTaskHelper.TryHarvestAnimalProduce(unpetted, farm) is Item extProd)
                        {
                            AddHarvestItem(state.HarvestBasket, extProd);
                        }
                        if (!unpetted.IsEmoting) unpetted.doEmote(20);
                        unpetted.makeSound();
                        if (!spouse.IsEmoting) spouse.doEmote(20);

                        state.PettedCount++;
                        state.NextActionTick = gameTick + 45;
                        return true;
                    }
                }
            }

            // Ordeñar o esquilar animales exteriores con producto listo
            var harvestableExtAnimal = farm.animals.Values
                .Where(a => FarmTaskHelper.IsReadyForToolHarvest(a) && !a.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.AnimalOwnerModDataKey) && !state.SkippedAnimalIdsToday.Contains(a.myID.Value) && (!_claimedAnimalIds.TryGetValue(a.myID.Value, out var hClaim) || string.Equals(hClaim, spouse.Name, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(a => _claimedAnimalIds.ContainsKey(a.myID.Value) ? 0 : 1).ThenBy(a => Vector2.DistanceSquared(spouse.Tile, a.Tile))
                .FirstOrDefault();

            if (harvestableExtAnimal != null)
            {
                _claimedAnimalIds[harvestableExtAnimal.myID.Value] = spouse.Name;
                WaitForThem(harvestableExtAnimal, spouse);
                var res = WalkPhysicallyTo(spouse, farm, harvestableExtAnimal.TilePoint, state, gameTick, 1.8f);
                if (res == WalkResult.Walking) return true;
                if (res == WalkResult.Unreachable)
                {
                    _claimedAnimalIds.Remove(harvestableExtAnimal.myID.Value);
                    state.SkippedAnimalIdsToday.Add(harvestableExtAnimal.myID.Value);
                    return true;
                }

                if (res == WalkResult.Arrived)
                {
                    _claimedAnimalIds.Remove(harvestableExtAnimal.myID.Value);
                    spouse.Halt();
                    spouse.faceGeneralDirection(harvestableExtAnimal.Position);
                    if (FarmTaskHelper.TryHarvestAnimalProduce(harvestableExtAnimal, farm) is Item prod)
                    {
                        AddHarvestItem(state.HarvestBasket, prod);
                    }
                    if (!spouse.IsEmoting) spouse.doEmote(20);
                    state.NextActionTick = gameTick + 40;
                    return true;
                }
            }
        }

        // 5B: Corrales y establos interiores (Coop / Barn)
        var animalBuildings = farm.buildings
            .Where(b => b != null
                && !b.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.RanchOwnerModDataKey)
                && b.indoors.Value is AnimalHouse ah
                && !state.VisitedAnimalHousesToday.Contains(ah.NameOrUniqueName)
                && (!_claimedAnimalHouses.TryGetValue(ah.NameOrUniqueName, out var hClaimer) || string.Equals(hClaimer, spouse.Name, StringComparison.OrdinalIgnoreCase))
                && (ah.Objects.Pairs.Any(kv => FarmTaskHelper.IsAnimalProductObject(ah, kv.Value) && !state.SkippedChoreTilesToday.Contains(new Point((int)kv.Key.X, (int)kv.Key.Y)))
                    || ah.animals.Values.Any(a => a != null
                        && ((!a.wasPet.Value && state.PettedCount < 100) || (FarmTaskHelper.IsReadyForToolHarvest(a) && !a.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.AnimalOwnerModDataKey)))
                        && !state.SkippedAnimalIdsToday.Contains(a.myID.Value)
                        && (!_claimedAnimalIds.TryGetValue(a.myID.Value, out var aClaimer) || string.Equals(aClaimer, spouse.Name, StringComparison.OrdinalIgnoreCase)))))
            .OrderBy(b => Vector2.DistanceSquared(spouse.Tile, new Vector2(b.getPointForHumanDoor().X, b.getPointForHumanDoor().Y)))
            .ToList();

        return TickSpouseChoresInAnimalHouses(owner, spouse, state, gameTick, farm, mustExit, animalBuildings);
    }

    /// <summary>Second half of <see cref="TickSpouseChoresAnimals"/>: walk to each coop or barn, work inside and come out.</summary>
    private bool TickSpouseChoresInAnimalHouses(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit, List<StardewValley.Buildings.Building> animalBuildings)
    {
        if (!state.InsideAnimalBuilding)
        {
            if (mustExit || animalBuildings.Count == 0)
            {
                ReleaseSpouseClaims(spouse.Name);
                state.LivestockCompletedToday = true;
                if (Tomorrow.Of(owner, spouse.Name) == Promise.Animals && state.PettedCount + state.CollectedAnimalProductsCount > 0)
                    state.Kept = Promise.Animals;
                if (state.HarvestBasket.Count > 0)
                {
                    state.ChoresPhase = 4; // Depositar productos animales recogidos antes de ReturnHome
                    state.PhaseStartedTick = gameTick;
                    ModEntry.ModMonitor?.Log($"[SpouseHome] {spouse.Name} finished livestock chores with {state.HarvestBasket.Count} item stacks. Transitioning to Phase 4 (Chests).", LogLevel.Debug);
                    return true;
                }
                if (StartsWithAnimals(owner, spouse) && !state.HasStartedAgriculturalChoresToday && !mustExit && Game1.timeOfDay < 1600 && !state.GreenhouseVisitedToday)
                {
                    state.ChoresPhase = 1; // Farmhand spouse assists with agricultural role (Watering -> Harvesting -> Greenhouse)
                    state.PhaseStartedTick = gameTick;
                    ModEntry.ModMonitor?.Log($"[SpouseHome] Farmhand spouse {spouse.Name} finished livestock early ({Game1.timeOfDay}). Assisting with agricultural chores.", LogLevel.Debug);
                    return true;
                }
                else
                {
                    state.ChoresPhase = 6; // Siguiente: Paso 6 — Regreso a casa
                    state.PhaseStartedTick = gameTick;
                    ModEntry.ModMonitor?.Log($"[SpouseHome] Chores phase transition for {spouse.Name} -> 6 (Coop/Barn completed or time limit)", LogLevel.Debug);
                    return true;
                }
            }

            var targetBuilding = animalBuildings[0];
            if (targetBuilding.indoors.Value is AnimalHouse targetAhInit)
            {
                _claimedAnimalHouses[targetAhInit.NameOrUniqueName] = spouse.Name;
            }
            Point doorPt = targetBuilding.getPointForHumanDoor();
            Point approachTile = new Point(doorPt.X, doorPt.Y + 1);

            var res = WalkPhysicallyTo(spouse, farm, approachTile, state, gameTick, 1.8f);
            if (res == WalkResult.Walking) return true;
            if (res == WalkResult.Unreachable)
            {
                if (targetBuilding.indoors.Value is AnimalHouse targetAh)
                {
                    _claimedAnimalHouses.Remove(targetAh.NameOrUniqueName);
                    state.VisitedAnimalHousesToday.Add(targetAh.NameOrUniqueName);
                }
                return true;
            }

            // Entrar físicamente al corral/establo con spawn interior despejado
            if (Game1.currentLocation is Farm) Game1.playSound("doorClose");
            var ah = (AnimalHouse)targetBuilding.indoors.Value;
            Point insideExitTile = Point.Zero;
            if (ah.warps != null && ah.warps.Count > 0)
            {
                var w = ah.warps.FirstOrDefault(wp => wp.TargetName.Equals("Farm", StringComparison.OrdinalIgnoreCase)) ?? ah.warps[0];
                insideExitTile = new Point(w.X, Math.Max(1, w.Y - 1));
            }
            else
            {
                insideExitTile = new Point(ah.map.Layers[0].LayerWidth / 2, ah.map.Layers[0].LayerHeight - 2);
            }
            Point insideTile = FarmTaskHelper.FindSafeAnimalHouseEntryTile(ah, spouse);

            SafeWarpNpc(spouse, ah, insideTile.ToVector2());
            if (Game1.currentLocation == ah) Game1.playSound("doorClose");
            spouse.speed = 2;
            spouse.addedSpeed = 0;
            spouse.Halt();

            state.VisitedAnimalHousesToday.Add(ah.NameOrUniqueName);
            state.InsideAnimalBuilding = true;
            state.ActiveSubBuildingDoorMap = ah.NameOrUniqueName;
            state.ActiveSubBuildingFarmDoorTile = approachTile;
            state.ActiveSubBuildingInsideExitTile = insideExitTile;
            state.CurrentBuildingId = targetBuilding.buildingType.Value;
            state.PhaseStartedTick = gameTick;
            state.NextActionTick = gameTick + 40;
            return true;
        }
        else
        {
            var ah = spouse.currentLocation as AnimalHouse;
            if (ah != null)
            {
                StepNpcControllerIfLocationUnattended(spouse, ah);
                spouse.farmerPassesThrough = true;

                var ahExitWarp = ah.warps?.FirstOrDefault(wp => wp.TargetName.Equals("Farm", StringComparison.OrdinalIgnoreCase)) ?? ah.warps?.FirstOrDefault();
                int exitWarpY = ahExitWarp?.Y ?? (ah.map?.Layers[0]?.LayerHeight - 1 ?? 9);

                if (!mustExit)
                {
                    // 1. Acariciar animales sin acariciar ordenados por cercanía
                    var unpetted = ah.animals.Values
                        .Where(a => a != null && !a.wasPet.Value && !state.SkippedAnimalIdsToday.Contains(a.myID.Value) && (!_claimedAnimalIds.TryGetValue(a.myID.Value, out var claimer) || string.Equals(claimer, spouse.Name, StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(a => _claimedAnimalIds.ContainsKey(a.myID.Value) ? 0 : 1).ThenBy(a => Vector2.DistanceSquared(spouse.Tile, a.Tile))
                        .FirstOrDefault();
                    if (unpetted != null && state.PettedCount < 100)
                    {
                        if (spouse.TilePoint.Y >= exitWarpY)
                            FarmTaskHelper.TryNudgeAnimalHouseThresholdIfStuck(ah, spouse);

                        _claimedAnimalIds[unpetted.myID.Value] = spouse.Name;
                        WaitForThem(unpetted, spouse);
                        Point animalTile = unpetted.TilePoint;
                        var res = WalkPhysicallyTo(spouse, ah, animalTile, state, gameTick, 2.4f);
                        if (res == WalkResult.Walking) return true;
                        if (res == WalkResult.Unreachable)
                        {
                            _claimedAnimalIds.Remove(unpetted.myID.Value);
                            if (!FarmTaskHelper.TryNudgeAnimalHouseThresholdIfStuck(ah, spouse))
                                state.SkippedAnimalIdsToday.Add(unpetted.myID.Value);
                            return true;
                        }

                        if (res == WalkResult.Arrived)
                        {
                            _claimedAnimalIds.Remove(unpetted.myID.Value);
                            spouse.Halt();
                            spouse.faceGeneralDirection(unpetted.Position);
                            if (!unpetted.wasPet.Value)
                            {
                                try { unpetted.pet(owner, is_auto_pet: false); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                                if (!unpetted.wasPet.Value)
                                {
                                    unpetted.wasPet.Value = true;
                                    unpetted.friendshipTowardFarmer.Value = Math.Min(1000, unpetted.friendshipTowardFarmer.Value + 15);
                                    unpetted.happiness.Value = (byte)Math.Min(255, (int)unpetted.happiness.Value + 30);
                                    if (!unpetted.IsEmoting) unpetted.doEmote(20);
                                }
                            }
                            if (!unpetted.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.AnimalOwnerModDataKey)
                                && FarmTaskHelper.TryHarvestAnimalProduce(unpetted, ah) is Item inProd)
                            {
                                AddHarvestItem(state.HarvestBasket, inProd);
                                state.CollectedAnimalProductsCount += inProd.Stack;
                            }
                            unpetted.makeSound();
                            if (!spouse.IsEmoting) spouse.doEmote(20);

                            state.PettedCount++;
                            state.NextActionTick = gameTick + 40;
                            return true;
                        }
                    }

                    // 2. Recoger huevos y productos animales en el suelo (preservando calidad)
                    var floorProd = ah.Objects.Pairs
                        .Where(kv => FarmTaskHelper.IsAnimalProductObject(ah, kv.Value) && !state.SkippedChoreTilesToday.Contains(new Point((int)kv.Key.X, (int)kv.Key.Y)))
                        .OrderBy(kv => Vector2.DistanceSquared(spouse.Tile, kv.Key))
                        .FirstOrDefault();

                    if (floorProd.Value != null)
                    {
                        if (spouse.TilePoint.Y >= exitWarpY)
                            FarmTaskHelper.TryNudgeAnimalHouseThresholdIfStuck(ah, spouse);

                        Point prodTile = new Point((int)floorProd.Key.X, (int)floorProd.Key.Y);
                        var res = WalkPhysicallyTo(spouse, ah, prodTile, state, gameTick, 2.2f);
                        if (res == WalkResult.Walking) return true;
                        if (res == WalkResult.Unreachable)
                        {
                            if (!FarmTaskHelper.TryNudgeAnimalHouseThresholdIfStuck(ah, spouse))
                                state.SkippedChoreTilesToday.Add(prodTile);
                            return true;
                        }

                        if (res == WalkResult.Arrived)
                        {
                            spouse.Halt();
                            spouse.faceGeneralDirection(floorProd.Key * 64f);
                            ah.Objects.Remove(floorProd.Key);
                            HarvestRules.Grade(floorProd.Value, floorProd.Key, ah, owner);
                            AddHarvestItem(state.HarvestBasket, floorProd.Value);
                            state.CollectedAnimalProductsCount += floorProd.Value.Stack;
                            ah.playSound("coin");
                            if (!spouse.IsEmoting) spouse.doEmote(20);
                            state.NextActionTick = gameTick + 35;
                            return true;
                        }
                    }

                    // 3. Ordeñar/esquilar animales restantes con producto listo
                    var harvestableInAh = ah.animals.Values
                        .Where(a => FarmTaskHelper.IsReadyForToolHarvest(a) && !a.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.AnimalOwnerModDataKey) && !state.SkippedAnimalIdsToday.Contains(a.myID.Value) && (!_claimedAnimalIds.TryGetValue(a.myID.Value, out var hc) || string.Equals(hc, spouse.Name, StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(a => _claimedAnimalIds.ContainsKey(a.myID.Value) ? 0 : 1).ThenBy(a => Vector2.DistanceSquared(spouse.Tile, a.Tile))
                        .FirstOrDefault();

                    if (harvestableInAh != null)
                    {
                        _claimedAnimalIds[harvestableInAh.myID.Value] = spouse.Name;
                        var res = WalkPhysicallyTo(spouse, ah, harvestableInAh.TilePoint, state, gameTick, 2.4f);
                        if (res == WalkResult.Walking) return true;
                        if (res == WalkResult.Unreachable)
                        {
                            ReleaseAnimalClaimIfOwned(harvestableInAh.myID.Value, spouse.Name);
                            state.SkippedAnimalIdsToday.Add(harvestableInAh.myID.Value);
                            return true;
                        }

                        if (res == WalkResult.Arrived)
                        {
                            ReleaseAnimalClaimIfOwned(harvestableInAh.myID.Value, spouse.Name);
                            spouse.Halt();
                            spouse.faceGeneralDirection(harvestableInAh.Position);
                            if (FarmTaskHelper.TryHarvestAnimalProduce(harvestableInAh, ah) is Item prod)
                            {
                                AddHarvestItem(state.HarvestBasket, prod);
                                state.CollectedAnimalProductsCount += prod.Stack;
                            }
                            if (!spouse.IsEmoting) spouse.doEmote(20);
                            state.NextActionTick = gameTick + 40;
                            return true;
                        }
                    }
                }

                // Caminar físicamente hacia la puerta interior de salida del corral (siempre 1 tile sobre el warp)
                Point insideExitTile = state.ActiveSubBuildingInsideExitTile;
                if (insideExitTile == Point.Zero)
                {
                    if (ahExitWarp != null)
                    {
                        insideExitTile = new Point(ahExitWarp.X, Math.Max(1, ahExitWarp.Y - 1));
                    }
                    else
                    {
                        int mapW = ah.map?.Layers.Count > 0 ? ah.map.Layers[0].LayerWidth : 16;
                        int mapH = ah.map?.Layers.Count > 0 ? ah.map.Layers[0].LayerHeight : 12;
                        insideExitTile = new Point(mapW / 2, Math.Max(1, mapH - 2));
                    }
                }

                var exitRes = WalkPhysicallyTo(spouse, ah, insideExitTile, state, gameTick, 2.2f);
                if (exitRes == WalkResult.Walking) return true;
                if (exitRes == WalkResult.Unreachable && spouse.TilePoint.Y >= exitWarpY)
                {
                    FarmTaskHelper.TryNudgeAnimalHouseThresholdIfStuck(ah, spouse);
                }

                // Salir del corral de vuelta a Farm exactamente por la puerta exterior correspondiente
                if (Game1.currentLocation == ah) Game1.playSound("doorClose");
                Point farmDoorApproach = state.ActiveSubBuildingFarmDoorTile != Point.Zero
                    ? state.ActiveSubBuildingFarmDoorTile
                    : (farm.buildings.FirstOrDefault(b => b.indoors.Value == ah) is Building bld ? new Point(bld.getPointForHumanDoor().X, bld.getPointForHumanDoor().Y + 1) : new Point(64, 15));

                SafeWarpNpc(spouse, farm, farmDoorApproach.ToVector2());
                if (Game1.currentLocation is Farm) Game1.playSound("doorClose");
                spouse.speed = 2;
                spouse.addedSpeed = 0;
                if (_config?.WalkThroughCompanions != true || !IsManagedCompanion(spouse.Name))
                    spouse.farmerPassesThrough = false;
                spouse.Halt();

                if (state.ActiveSubBuildingDoorMap != null)
                {
                    _claimedAnimalHouses.Remove(state.ActiveSubBuildingDoorMap);
                }
                state.InsideAnimalBuilding = false;
                state.ActiveSubBuildingDoorMap = null;
                state.CurrentBuildingId = null;
                state.NextActionTick = gameTick + 40;

                if (mustExit)
                {
                    ReleaseSpouseClaims(spouse.Name);
                    state.LivestockCompletedToday = true;
                    state.ChoresPhase = (state.HarvestBasket.Count > 0) ? 4 : 6;
                    state.PhaseStartedTick = gameTick;
                }
                else
                {
                    // Al salir del corral, reevaluar 5A en Farm para animales o productos exteriores pendientes
                    return true;
                }
                return true;
            }
            else
            {
                if (state.ActiveSubBuildingDoorMap != null)
                {
                    _claimedAnimalHouses.Remove(state.ActiveSubBuildingDoorMap);
                }
                state.InsideAnimalBuilding = false;
                state.ActiveSubBuildingDoorMap = null;
                state.CurrentBuildingId = null;
            }
        }

        ReleaseSpouseClaims(spouse.Name);
        state.LivestockCompletedToday = true;
        state.ChoresPhase = (state.HarvestBasket.Count > 0) ? 4 : 6;
        state.PhaseStartedTick = gameTick;
        return true;
    }

    private bool TickSpouseChoresReturnHome(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick, Farm farm, bool mustExit)
    {
        Point farmDoor = GetOwnerHomeExteriorDoorTile(farm, owner);
        Point frontDoorApproach = new Point(farmDoor.X, farmDoor.Y + 1);
        if (!farm.isTilePassable(new xTile.Dimensions.Location(frontDoorApproach.X, frontDoorApproach.Y), Game1.viewport))
        {
            frontDoorApproach = FindClosestWalkableCardinalNeighbor(farm, farmDoor, spouse);
        }

        var walkRes = WalkPhysicallyTo(spouse, farm, frontDoorApproach, state, gameTick, 1.8f);
        float distToDoor = Vector2.Distance(spouse.TilePoint.ToVector2(), farmDoor.ToVector2());

        if (distToDoor > 2.2f && walkRes == WalkResult.Walking)
        {
            return true;
        }

        if (distToDoor <= 2.2f || walkRes == WalkResult.Arrived || walkRes == WalkResult.Unreachable)
        {
            if (walkRes == WalkResult.Unreachable && distToDoor > 2.2f)
            {
                ModEntry.ModMonitor?.Log($"[SpouseHome] ReturnHome fallback for {spouse.Name} after being blocked in Farm.", LogLevel.Debug);
            }

            // Entrar limpiamente a FarmHouse (NUNCA en el nicho de la puerta, Y >= 4)
            var house = GetOwnerHouse(owner);
            if (house != null)
            {
                if (Game1.currentLocation is Farm)
                {
                    Game1.playSound("doorClose");
                }
                Point entryLoc = house.getEntryLocation();
                Point safeInside = new Point(entryLoc.X, Math.Max(4, entryLoc.Y - 2));
                if (!house.isTilePassable(new xTile.Dimensions.Location(safeInside.X, safeInside.Y), Game1.viewport))
                {
                    safeInside = GetAdjacentWalkableTile(house, safeInside, entryLoc, spouse, 3);
                }
                if (safeInside.Y < 4) safeInside.Y = 4;

                SafeWarpNpc(spouse, house, safeInside.ToVector2());

                if (Game1.currentLocation == house)
                {
                    Game1.playSound("doorClose");
                }

                spouse.speed = 2;
                spouse.addedSpeed = 0;
                spouse.controller = null;
                spouse.Halt();
                spouse.faceDirection(0);
                // por la puerta, y no de la nada dos pasos más adentro
                if (spouse.currentLocation == house && Vector2.Distance(entryLoc.ToVector2(), safeInside.ToVector2()) <= 3f)
                {
                    spouse.Position = entryLoc.ToVector2() * 64f;
                    SlideTo(spouse, state, safeInside.ToVector2() * 64f);
                }

                string finishMsg = I18n.Get("spouse.chores.finished", new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName });
                ModEntry.ConversationBridge.ShowCompanionBubble(spouse, finishMsg, 3500);
            }

            // Transición limpia y completa a vida doméstica interior
            EnterIndoorLivingPhase(state, spouse, gameTick);
            return true;
        }
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // ENTREGA DE COSECHA RETENIDA AL REGRESAR EL JUGADOR (OnPlayerWarped)
    // ─────────────────────────────────────────────────────────────────────────

    private void TickDeliveringPendingHarvest(Farmer owner, NPC spouse, SpouseHomeState state, ulong gameTick)
    {
        if (state.HarvestBasket.Count == 0)
        {
            state.HasPendingHarvestForOwner = false;
            state.IsDeliveringPendingHarvest = false;
            return;
        }

        if (spouse.currentLocation != owner.currentLocation)
        {
            state.IsDeliveringPendingHarvest = false;
            return;
        }

        if (state.PendingDeliveryStartTick == 0) state.PendingDeliveryStartTick = gameTick;

        float dist = Vector2.Distance(spouse.TilePoint.ToVector2(), owner.TilePoint.ToVector2());
        if (dist <= 2.2f)
        {
            spouse.Halt();
            spouse.controller = null;
            spouse.faceGeneralDirection(owner.Position);
            if (!spouse.IsEmoting) spouse.doEmote(20);

            Game1.playSound("dwop");

            int v = Game1.random.Next(1, 3);
            string greetingMsg = I18n.Get($"spouse.chores.harvest_while_away.v{v}", new { playerName = owner.displayName ?? owner.Name, npcName = spouse.displayName });
            ModEntry.ConversationBridge.ShowCompanionBubble(spouse, greetingMsg, 4000);

            state.PendingDeliveryStartTick = 0;
            state.PendingDeliveryCooldownUntilTick = 0;
            DeliverHarvestBasketToPlayer(owner, spouse, state);
            return;
        }

        if (gameTick >= state.PendingDeliveryStartTick + 1200)
        {
            state.IsDeliveringPendingHarvest = false;
            state.PendingDeliveryStartTick = 0;
            state.PendingDeliveryCooldownUntilTick = gameTick + 300UL;
            spouse.Halt();
            spouse.controller = null;
            return;
        }

        HumanNavigateToTarget(GetSpouseNavJob(spouse), spouse, spouse.currentLocation, owner.TilePoint, gameTick, arrivalChebyshev: 1, maxStuckTicks: 300, tickStep: 1);
    }

    /// <summary>Picks a ripe crop into the basket, as good as if the farmer had picked it. False when there was nothing to pick.</summary>
    private static bool TryHarvestSpouseCrop(HoeDirt dirt, Point tilePt, GameLocation loc, SpouseHomeState state, Farmer owner)
    {
        // Guard: crop must actually be ready (catches regrowth edge cases)
        if (dirt.crop == null || !dirt.readyForHarvest()) return false;

        List<Item> picked = HarvestRules.Pick(dirt, tilePt.ToVector2(), loc, owner);
        if (picked.Count == 0)
            return false;
        foreach (Item item in picked)
        {
            state.PickedToday.Add(item.ItemId);
            AddHarvestItem(state.HarvestBasket, item);
        }

        loc.playSound("harvest");
        return true;
    }

    /// <summary>In the house of a farmhand they begin with the animals, and in any house if that is what they promised.</summary>
    private static bool StartsWithAnimals(Farmer owner, NPC spouse) => !owner.IsMainPlayer || Tomorrow.Of(owner, spouse.Name) == Promise.Animals;

    /// <summary>Whoever promised to water everything brings the large can: the plants around get water too.</summary>
    private static int WaterAround(Farm farm, Point middle)
    {
        int watered = 0;
        for (int x = middle.X - 1; x <= middle.X + 1; x++)
        {
            for (int y = middle.Y - 1; y <= middle.Y + 1; y++)
            {
                if (!farm.terrainFeatures.TryGetValue(new Vector2(x, y), out var feature) || feature is not HoeDirt { crop: { } crop } soil || crop.dead.Value || soil.state.Value != HoeDirt.dry)
                    continue;
                soil.state.Value = HoeDirt.watered;
                watered++;
            }
        }
        return watered;
    }

    private int ResolveSharedHouseholdStartPhase(Farmer owner, NPC spouse, Farm farm, SpouseHomeState state)
    {
        // what was promised last night goes before the turns of the house
        switch (Tomorrow.Of(owner, spouse.Name))
        {
            case Promise.Water:
                return 1;
            case Promise.Animals:
                return 5;
        }
        int defaultPhase = !owner.IsMainPlayer ? 5 : 1;
        if (_config?.EnableSharedHouseholdLife != true || !_config.EnableSharedHouseholdChoreSplit)
            return defaultPhase;

        if (!SharedHouseholdService.Instance.TryGetAssignedFarmRole(owner.UniqueMultiplayerID, spouse.Name, out string assignedRole))
            return defaultPhase;

        switch (assignedRole)
        {
            case SharedHouseholdService.RoleCrops:
                ModEntry.ModMonitor?.Log($"[SpouseHome] SharedHousehold role '{assignedRole}' -> starting {spouse.Name} on crops (Phase 1).", LogLevel.Debug);
                return 1;

            case SharedHouseholdService.RoleAnimals:
                ModEntry.ModMonitor?.Log($"[SpouseHome] SharedHousehold role '{assignedRole}' -> starting {spouse.Name} on animals/pets (Phase 5).", LogLevel.Debug);
                return 5;

            case SharedHouseholdService.RoleGreenhouse:
            {
                bool ghUnlocked = farm.greenhouseUnlocked.Value || Game1.MasterPlayer.hasOrWillReceiveMail("ccPantry");
                var gh = Game1.getLocationFromName("Greenhouse");
                if (ghUnlocked && gh != null && !state.GreenhouseVisitedToday)
                {
                    ModEntry.ModMonitor?.Log($"[SpouseHome] SharedHousehold role '{assignedRole}' -> starting {spouse.Name} on Greenhouse (Phase 3).", LogLevel.Debug);
                    return 3;
                }
                return defaultPhase;
            }

            case SharedHouseholdService.RoleYard:
            {
                // Gentle yard tidy: repair decaying farm fences before falling through to regular farm work
                int repaired = 0;
                try
                {
                    foreach (var obj in farm.Objects.Values)
                    {
                        if (obj is Fence fence && fence.health.Value < fence.maxHealth.Value)
                        {
                            fence.repair();
                            repaired++;
                            if (repaired >= 40) break;
                        }
                    }
                }
                catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
                ModEntry.ModMonitor?.Log($"[SpouseHome] SharedHousehold role '{assignedRole}' -> {spouse.Name} checked yard (repaired {repaired} fences), continuing on Phase {defaultPhase}.", LogLevel.Debug);
                return defaultPhase;
            }

            case SharedHouseholdService.RoleHome:
                ModEntry.ModMonitor?.Log($"[SpouseHome] SharedHousehold role '{assignedRole}' -> {spouse.Name} returning indoors (Phase 6).", LogLevel.Debug);
                return 6;

            default:
                return defaultPhase;
        }
    }

}
