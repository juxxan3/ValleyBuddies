namespace ValleyBuddies.Handlers.Farm;

using System;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;

public sealed class MineNearbyRockHandler : INpcJobHandler
{
    public JobKind Kind => JobKind.MineNearbyRock;

    public void Tick(JobExecutionContext ctx)
    {
        if (ctx.GameTick % 15 != 0) return;

        var state = ctx.Job.GetOrCreateState<MineNearbyRockState>();
        var player = ctx.Owner ?? Game1.player;

        if (string.IsNullOrEmpty(state.Phase))
            state.Phase = "mining";

        if (state.Phase == "returning")
        {
            string msg = !string.IsNullOrEmpty(state.CompletionMsg)
                ? state.CompletionMsg
                : Utilities.I18n.Get("bubble.task_finished", new { activity = Utilities.I18n.Get("activity.mining") });
            bool stillReturning = FarmTaskHelper.ReturnToPlayerAfterTask(ctx, state, msg);
            if (!stillReturning) ctx.Job.Done = true;
            return;
        }

        if (state.TaskPauseUntil > 0 && ctx.GameTick < state.TaskPauseUntil)
            return;

        var loc = FarmTaskHelper.EnsureOutdoorWorkLocation(ctx, 32);
        if (loc == null) { ctx.Job.Done = true; return; }

        ctx.Npc.speed = 2;
        ctx.Npc.addedSpeed = 0;
        FarmTaskHelper.EnsureNpcOnFreeGround(ctx, state, loc);

        int maxMine = 20;

        // FASE 1: Picar piedras
        if (state.Phase == "mining")
        {
            if (state.MinedCount >= maxMine)
            {
                state.Phase = "delivering";
                ctx.Npc.controller = null;
                ctx.Navigator.StopCleanly(ctx.Npc);
                return;
            }

            if (!state.TargetTile.HasValue
                || !loc.objects.TryGetValue(state.TargetTile.Value, out var lockedRock)
                || !IsNaturalMineRock(lockedRock, loc)
                || !FarmTaskHelper.CanCompanionAlterWorldTile(loc, state.TargetTile.Value, FarmTaskHelper.FarmWorldActionKind.BreakRock, isAutonomousOrMimic: false))
            {
                state.TargetTile = null;
                var rockCandidates = loc.objects.Pairs
                    .Where(p => IsNaturalMineRock(p.Value, loc)
                             && FarmTaskHelper.CanCompanionAlterWorldTile(loc, p.Key, FarmTaskHelper.FarmWorldActionKind.BreakRock, isAutonomousOrMimic: false)
                             && (!FarmTaskHelper.IsProtectedFarmLocation(loc) || ctx.World.IsSafePlayableFarmTile(loc, p.Key, ctx.Npc))
                             && !state.FailedRocks.Contains(p.Key))
                    .Select(p => p.Key)
                    .ToList();

                if (!state.TaskDispatchedLogged)
                {
                    state.TaskDispatchedLogged = true;
                    ModEntry.ModMonitor?.Log($"[TaskDispatch] {ctx.Npc.Name} job=MineNearbyRock loc={loc.NameOrUniqueName} candidates={rockCandidates.Count} reason={(rockCandidates.Count > 0 ? "found_targets" : "no_matching_rocks")}", LogLevel.Debug);
                }

                if (rockCandidates.Count == 0 && state.MinedCount == 0 && FarmTaskHelper.IsFarmProtectionActive(loc))
                {
                    ctx.Npc.showTextAboveHead(Utilities.I18n.Get("bubble.farm_protected"), duration: 3200);
                    ctx.Npc.doEmote(32);
                    ctx.Job.Done = true;
                    return;
                }

                var selectedRock = FarmTaskHelper.SelectBestReachableTarget(ctx, state, loc, rockCandidates, state.FailedRocks, player, out bool allBlocked);
                if (!selectedRock.HasValue)
                {
                    if (allBlocked && state.MinedCount == 0)
                    {
                        FarmTaskHelper.NotifyPathBlockedAndAbort(ctx, state, loc, "MineNearbyRock");
                        return;
                    }
                    state.Phase = "delivering";
                    return;
                }

                state.TargetTile = selectedRock.Value;
            }

            Vector2 rockTile = state.TargetTile.Value;
            float dist = Vector2.Distance(ctx.Npc.Tile, rockTile);

            if (dist > 2.2f)
            {
                if (FarmTaskHelper.TryMonitorAndRescueStuckWorker(ctx, state, loc, rockTile, rescueThreshold: 150))
                {
                    if (loc is Farm && ctx.World.TryBreakAdjacentBlockingDebris(ctx.Npc, loc, player, rockTile))
                    {
                        state.StuckTicks = 0;
                        FarmTaskHelper.ClearActiveRoute(state);
                        ctx.Job.Data["lastPathTick"] = 0UL;
                        state.TaskPauseUntil = ctx.GameTick + 35;
                        return;
                    }

                    if (!state.FailedRocks.Contains(rockTile))
                        state.FailedRocks.Add(rockTile);
                    state.TargetTile = null;
                    state.WorkTimer = 0;
                    FarmTaskHelper.ClearActiveRoute(state);
                    if (FarmTaskHelper.HandleUnreachableTaskTargets(ctx, state, loc, state.FailedRocks, "MineNearbyRock", rockTile))
                        return;
                    return;
                }

                FarmTaskHelper.NavigateAlongRouteOrDirect(ctx, state, loc, rockTile);
            }
            else
            {
                FarmTaskHelper.ResetTaskStuckState(state, ctx.Npc);
                ctx.Npc.controller = null;
                ctx.Navigator.StopCleanly(ctx.Npc);
                ctx.Npc.faceGeneralDirection(rockTile * 64f);

                var gear = Systems.CompanionGearResolver.Resolve(ctx.Npc.Name, ctx.Owner);
                int pickLvl = gear.HasPickaxe ? gear.PickaxeUpgradeLevel : 0;
                int startTimer = pickLvl >= 4 ? 15 : (pickLvl >= 2 ? 30 : 45);

                if (state.WorkTimer == 0)
                    state.WorkTimer = startTimer;

                if (state.WorkTimer == startTimer)
                {
                    loc.playSound("hammer");
                    ctx.Npc.doEmote(28);
                    Systems.ToolAnimationService.PlayPickaxeSwing(loc, ctx.Npc, new Point((int)rockTile.X, (int)rockTile.Y), toolItemId: gear.PickaxeItemId);
                }
                else if (state.WorkTimer == 30)
                {
                    loc.playSound("hammer");
                    Systems.ToolAnimationService.PlayPickaxeSwing(loc, ctx.Npc, new Point((int)rockTile.X, (int)rockTile.Y), toolItemId: gear.PickaxeItemId);
                }

                state.WorkTimer -= 15;
                if (state.WorkTimer > 0) return;

                loc.objects.TryGetValue(rockTile, out var minedRockObj);
                loc.objects.Remove(rockTile);
                Execution.NpcActionExecutor.InvalidateWalkabilityTile(loc, new Point((int)rockTile.X, (int)rockTile.Y));
                loc.playSound("stoneCrack");
                ctx.Npc.doEmote(20);

                state.MinedCount++;
                if (minedRockObj != null)
                {
                    foreach (var (dropQid, dropQty) in ResolveMinedNodeDrops(minedRockObj, loc))
                    {
                        state.AddPendingItem(dropQid, dropQty);
                    }
                }
                else
                {
                    state.AddPendingItem("(O)390", 1);
                }
                state.WorkTimer = 0;
                state.TargetTile = null;

                ctx.Npc.showTextAboveHead(Utilities.I18n.Get("bubble.mine_progress", new { count = state.MinedCount }), duration: 1200);

                if (state.MinedCount >= maxMine)
                {
                    state.Phase = "delivering";
                    return;
                }
            }
            return;
        }

        // FASE 2: Entregar piedras, menas, carbón, gemas y geodas UNA SOLA VEZ y pasar a "returning"
        if (state.Phase == "delivering")
        {
            int totalItems = state.TotalPendingItems;
            if (state.MinedCount <= 0 || totalItems <= 0)
            {
                ctx.Npc.showTextAboveHead(Utilities.I18n.Get("bubble.mine_empty"));
                ctx.Npc.doEmote(32);
                ctx.Job.Done = true;
                return;
            }

            int totalOres = state.PendingItemsByQid.Where(kv => kv.Key != "(O)390").Sum(kv => kv.Value);
            int totalStone = state.PendingItemsByQid.TryGetValue("(O)390", out int stQty) ? stQty : state.StoredStone;

            bool storeInChests = ModEntry.Config?.StoreHarvestInChests != false;
            var chestInfo = (storeInChests && loc is Farm) ? ctx.World.FindNearestChestWithTile(loc, ctx.Npc.Tile, 250f) : null;
            if (chestInfo != null)
            {
                var (chest, chestTile) = chestInfo.Value;
                float dist = Vector2.Distance(ctx.Npc.Tile, chestTile);
                if (dist > 2.2f)
                {
                    if (!state.DeliveringAnnounced)
                    {
                        ctx.Npc.showTextAboveHead(Utilities.I18n.Get("bubble.mine_store"), duration: 2500);
                        state.DeliveringAnnounced = true;
                    }
                    if (!FarmTaskHelper.TryNavigateToChest(ctx, state, loc, chestTile))
                    {
                        state.DeliverToPlayerOnArrival = true;
                        state.CompletionMsg = totalOres > 0
                            ? Utilities.I18n.Get("bubble.mining_minerals_hand", new { count = state.MinedCount, stone = totalStone, minerals = totalOres })
                            : Utilities.I18n.Get("bubble.mining_hand", new { count = state.MinedCount, items = totalItems, activity = Utilities.I18n.Get("activity.mining") });
                        ctx.RecordMemory(ctx.Npc.Name, $"I helped the farmer by mining {state.MinedCount} rocks/ores ({totalStone} stone, {totalOres} minerals) and delivered them.");
                        state.Phase = "returning";
                    }
                    return;
                }
                else
                {
                    FarmTaskHelper.ResetTaskStuckState(state, ctx.Npc);
                    ctx.Npc.controller = null;
                    ctx.Navigator.StopCleanly(ctx.Npc);
                    ctx.Npc.faceGeneralDirection(chestTile * 64f);

                    loc.playSound("openChest");
                    chest.shakeTimer = 500;

                    var itemsToStore = state.PendingItemsByQid.Count > 0
                        ? state.PendingItemsByQid.ToList()
                        : new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>> { new("(O)390", state.StoredStone) };

                    int storedCount = 0;
                    foreach (var kv in itemsToStore)
                    {
                        int remaining = kv.Value;
                        while (remaining > 0)
                        {
                            int chunk = Math.Min(remaining, 999);
                            var minedItem = ItemRegistry.Create(kv.Key, chunk, allowNull: true);
                            if (minedItem == null) break;
                            int taken = Math.Min(chunk, Math.Max(1, minedItem.maximumStackSize()));
                            minedItem.Stack = taken;
                            string disp = minedItem.DisplayName;
                            if (ctx.World.AddItemToChest(chest, minedItem))
                            {
                                ctx.RecordDepositedItem(ctx.Npc.Name, kv.Key, disp, taken, new Point((int)chestTile.X, (int)chestTile.Y));
                            }
                            else if (player != null)
                            {
                                FarmTaskHelper.DeliverItemCoopSafe(ctx, player, minedItem);
                            }
                            storedCount += taken;
                            remaining -= taken;
                        }
                    }

                    state.PendingItemsByQid.Clear();
                    state.StoredStone = 0;

                    try { player?.changeFriendship(15, ctx.Npc); } catch { }
                    loc.playSound("coin");
                    ctx.RecordMemory(ctx.Npc.Name, $"I helped the farmer by mining {state.MinedCount} rocks/ores and stored {totalStone} stone + {totalOres} ores/gems in the chest.");

                    state.CompletionMsg = totalOres > 0
                        ? Utilities.I18n.Get("bubble.mining_minerals_chest", new { stone = totalStone, minerals = totalOres })
                        : Utilities.I18n.Get("bubble.mining_chest", new { count = storedCount, activity = Utilities.I18n.Get("activity.mining") });
                    state.Phase = "returning";
                    return;
                }
            }
            else
            {
                state.DeliverToPlayerOnArrival = true;
                state.CompletionMsg = totalOres > 0
                    ? Utilities.I18n.Get("bubble.mining_minerals_hand", new { count = state.MinedCount, stone = totalStone, minerals = totalOres })
                    : Utilities.I18n.Get("bubble.mining_hand", new { count = state.MinedCount, items = totalItems, activity = Utilities.I18n.Get("activity.mining") });
                ctx.RecordMemory(ctx.Npc.Name, $"I helped the farmer by mining {state.MinedCount} rocks/ores ({totalStone} stone, {totalOres} minerals) and delivered them.");
                state.Phase = "returning";
                return;
            }
        }
    }

    public static System.Collections.Generic.List<(string QualifiedItemId, int Quantity)> ResolveMinedNodeDrops(StardewValley.Object rockObj, GameLocation? loc = null)
    {
        var drops = new System.Collections.Generic.List<(string, int)>();
        string itemId = rockObj?.ItemId ?? "390";
        string name = rockObj?.Name ?? string.Empty;

        switch (itemId)
        {
            case "751":
            case "849": // Copper Node
                drops.Add(("(O)378", Game1.random.Next(1, 4)));
                if (Game1.random.NextDouble() < 0.35) drops.Add(("(O)390", 1));
                return drops;

            case "290":
            case "850": // Iron Node
                drops.Add(("(O)380", Game1.random.Next(1, 4)));
                if (Game1.random.NextDouble() < 0.30) drops.Add(("(O)390", 1));
                return drops;

            case "764": // Gold Node
                drops.Add(("(O)384", Game1.random.Next(1, 4)));
                if (Game1.random.NextDouble() < 0.25) drops.Add(("(O)390", 1));
                return drops;

            case "765": // Iridium Node
                drops.Add(("(O)386", Game1.random.Next(1, 4)));
                if (Game1.random.NextDouble() < 0.15) drops.Add(("(O)382", 1));
                if (Game1.random.NextDouble() < 0.04) drops.Add(("(O)74", 1));
                return drops;

            case "46": // Mystic Stone
                drops.Add(("(O)386", Game1.random.Next(1, 4)));
                drops.Add(("(O)384", Game1.random.Next(1, 3)));
                if (Game1.random.NextDouble() < 0.25) drops.Add(("(O)74", 1));
                return drops;

            case "95": // Radioactive Node
                drops.Add(("(O)909", Game1.random.Next(1, 3)));
                return drops;

            case "BasicCoalNode0":
            case "BasicCoalNode1":
            case "VolcanoCoalNode0":
            case "VolcanoCoalNode1":
                drops.Add(("(O)382", Game1.random.Next(1, 3)));
                if (Game1.random.NextDouble() < 0.40) drops.Add(("(O)390", 1));
                return drops;

            case "843":
            case "844": // Cinder Shard Node
                drops.Add(("(O)848", Game1.random.Next(1, 3)));
                return drops;

            case "2": // Diamond Node
                drops.Add(("(O)72", 1));
                return drops;
            case "4": // Ruby Node
                drops.Add(("(O)64", 1));
                return drops;
            case "6": // Jade Node
                drops.Add(("(O)70", 1));
                return drops;
            case "8": // Amethyst Node
                drops.Add(("(O)66", 1));
                return drops;
            case "10": // Topaz Node
                drops.Add(("(O)68", 1));
                return drops;
            case "12": // Emerald Node
                drops.Add(("(O)60", 1));
                return drops;
            case "14": // Aquamarine Node
                drops.Add(("(O)62", 1));
                return drops;
            case "44": // Gem Node (random vanilla gem)
            {
                string[] gemIds = { "(O)60", "(O)62", "(O)64", "(O)66", "(O)68", "(O)70", "(O)72" };
                drops.Add((gemIds[Game1.random.Next(gemIds.Length)], 1));
                return drops;
            }
            case "75": // Geode Node
                drops.Add(("(O)535", 1));
                if (Game1.random.NextDouble() < 0.50) drops.Add(("(O)390", 1));
                return drops;
            case "76": // Frozen Geode Node
                drops.Add(("(O)536", 1));
                if (Game1.random.NextDouble() < 0.50) drops.Add(("(O)390", 1));
                return drops;
            case "77": // Magma Geode Node
                drops.Add(("(O)537", 1));
                if (Game1.random.NextDouble() < 0.50) drops.Add(("(O)390", 1));
                return drops;
            case "819": // Omni Geode Node
                drops.Add(("(O)749", Game1.random.Next(1, 3)));
                return drops;

            case "25": // Mussel Node
                drops.Add(("(O)719", Game1.random.Next(1, 3)));
                return drops;
            case "816":
            case "817": // Bone Node
                drops.Add(("(O)881", Game1.random.Next(1, 3)));
                if (Game1.random.NextDouble() < 0.50) drops.Add(("(O)330", 1));
                return drops;
            case "818": // Clay Node
                drops.Add(("(O)330", Game1.random.Next(1, 3)));
                return drops;
        }

        if (name.Contains("Coal", StringComparison.OrdinalIgnoreCase))
        {
            drops.Add(("(O)382", Game1.random.Next(1, 3)));
            return drops;
        }

        // Piedra normal (tasa 1x fiel a vanilla + pequeña probabilidad de carbón/geoda)
        drops.Add(("(O)390", 1));
        if (Game1.random.NextDouble() < 0.04)
            drops.Add(("(O)382", 1));
        else if (Game1.random.NextDouble() < 0.025)
            drops.Add(("(O)535", 1));
        return drops;
    }

    public static bool IsNaturalMineRock(StardewValley.Object? obj, GameLocation? loc = null)
    {
        if (FarmTaskHelper.IsProtectedPlayerObject(obj) || obj == null)
            return false;

        if (obj.IsBreakableStone())
            return true;

        if (obj.ItemId is "343" or "450" or "668" or "670" or "760" or "762"
            or "751" or "290" or "764" or "765" or "46" or "95"
            or "2" or "4" or "6" or "8" or "10" or "12" or "14" or "25" or "44"
            or "75" or "76" or "77" or "816" or "817" or "818" or "819"
            or "843" or "844" or "845" or "846" or "847" or "849" or "850"
            or "BasicCoalNode0" or "BasicCoalNode1" or "VolcanoCoalNode0" or "VolcanoCoalNode1")
            return true;

        return obj.QualifiedItemId is "(O)343" or "(O)450"
            || string.Equals(obj.Name, "Stone", StringComparison.OrdinalIgnoreCase);
    }

    public void OnAbort(JobExecutionContext ctx)
    {
        if (ctx.Job.TryGetState<MineNearbyRockState>(out var state))
        {
            FarmTaskHelper.RescuePendingItemsOnAbort(ctx, state);
        }
    }
}
