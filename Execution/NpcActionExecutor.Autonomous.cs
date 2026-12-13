using System;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Handlers.Farm;
using ValleyBuddies.Systems;

namespace ValleyBuddies.Execution;

public sealed partial class NpcActionExecutor
{
    /// <summary>
    /// Updates the unified owner idle counter on CompanionState without modifying Pathfinding.cs.
    /// Used by autonomous idle fishing and other idle-triggered companion behaviors.
    /// </summary>
    private static void UpdateOwnerIdleTracker(CompanionState comp, NPC npc, Farmer owner)
    {
        if (comp == null || npc == null || owner == null)
            return;

        if (npc.currentLocation == null || npc.currentLocation != owner.currentLocation)
        {
            comp.OwnerIdleTicks = 0;
            comp.LastOwnerIdleCheckPos = owner.Position;
            return;
        }

        if (owner.isMoving()
            || owner.UsingTool
            || Vector2.Distance(owner.Position, comp.LastOwnerIdleCheckPos) > 4f)
        {
            comp.OwnerIdleTicks = 0;
            comp.LastOwnerIdleCheckPos = owner.Position;
            return;
        }

        if (comp.OwnerIdleTicks < 36000)
            comp.OwnerIdleTicks++;
    }

    /// <summary>
    /// Bloque 2 (v7.2.0): Strictly assists the owner on the EXACT single Tree tile the owner actively hits with an Axe.
    /// Never chains to neighboring trees, never touches tapped/decorative town trees, respects ProtectFarmFromCompanion.
    /// Zero Harmony patches, Host-authoritative, Co-op safe.
    /// </summary>
    private bool TryTickAxeMimicking(NpcJob job, NPC npc, CompanionState comp, Farmer owner, ulong gameTick)
    {
        if (Game1.IsMultiplayer && (!Game1.IsMasterGame || !Context.IsMainPlayer))
            return false;

        var loc = npc.currentLocation;
        if (loc == null || loc != owner.currentLocation || IsUndergroundDangerLocation(loc))
        {
            ClearAxeMimicState(comp);
            return false;
        }

        // 1. Detect an active real Axe strike by the owner on a single valid Tree tile
        if (owner.UsingTool && owner.CurrentTool is Axe)
        {
            Vector2? hitTile = ResolveOwnerAxeTreeTile(loc, owner);
            if (hitTile.HasValue
                && loc.terrainFeatures.TryGetValue(hitTile.Value, out var tf)
                && tf is Tree candTree
                && IsEligibleAxeMimicTree(loc, hitTile.Value, candTree))
            {
                bool sameTrackedTile = comp.LastOwnerAxeTargetTile.HasValue && comp.LastOwnerAxeTargetTile.Value == hitTile.Value;
                bool healthDropped = sameTrackedTile && comp.LastOwnerAxeTreeHealth > 0f && candTree.health.Value < comp.LastOwnerAxeTreeHealth - 0.01f;
                bool ownerHitConfirmed = candTree.lastPlayerToHit.Value == owner.UniqueMultiplayerID
                    && (healthDropped || candTree.health.Value < 10f);

                if (ownerHitConfirmed)
                {
                    comp.ActiveMimicTreeTile = hitTile.Value;
                    comp.ActiveMimicTreeLocation = loc.NameOrUniqueName;
                }

                comp.LastOwnerAxeTargetTile = hitTile.Value;
                comp.LastOwnerAxeTreeHealth = candTree.health.Value;
            }
        }
        else if (comp.LastOwnerAxeTargetTile.HasValue)
        {
            // Check if the strike registered on the tick right after UsingTool finished
            Vector2 trackedTile = comp.LastOwnerAxeTargetTile.Value;
            if (loc.terrainFeatures.TryGetValue(trackedTile, out var trackedTf)
                && trackedTf is Tree trackedTree
                && IsEligibleAxeMimicTree(loc, trackedTile, trackedTree)
                && trackedTree.lastPlayerToHit.Value == owner.UniqueMultiplayerID
                && comp.LastOwnerAxeTreeHealth > 0f
                && trackedTree.health.Value < comp.LastOwnerAxeTreeHealth - 0.01f)
            {
                comp.ActiveMimicTreeTile = trackedTile;
                comp.ActiveMimicTreeLocation = loc.NameOrUniqueName;
            }
            comp.LastOwnerAxeTargetTile = null;
            comp.LastOwnerAxeTreeHealth = -1f;
        }

        // 2. If not locked onto an active player-chopped tree, yield back to normal follow
        if (!comp.ActiveMimicTreeTile.HasValue)
            return false;

        Vector2 targetTile = comp.ActiveMimicTreeTile.Value;
        if (!string.Equals(comp.ActiveMimicTreeLocation, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
            || Vector2.Distance(npc.Tile, owner.Tile) > 7.5f
            || Vector2.Distance(targetTile, owner.Tile) > 7.5f
            || !loc.terrainFeatures.TryGetValue(targetTile, out var activeTf)
            || activeTf is not Tree activeTree
            || !IsEligibleAxeMimicTree(loc, targetTile, activeTree))
        {
            ClearAxeMimicState(comp);
            return false;
        }

        // 3. Walk to an adjacent walkable tile next to that exact tree
        float distToTree = Vector2.Distance(npc.Tile, targetTile);
        if (distToTree > 2.2f)
        {
            Point adjTile = GetAdjacentWalkableTile(loc, targetTile.ToPoint(), npc.TilePoint, npc);
            if (adjTile == Point.Zero)
            {
                ClearAxeMimicState(comp);
                return false;
            }

            npc.speed = 2;
            npc.addedSpeed = 0;
            var navRes = HumanNavigateToTarget(job, npc, loc, adjTile, gameTick, arrivalChebyshev: 1, maxStuckTicks: 150, tickStep: 1);
            if (navRes == HumanNavResult.Unreachable)
            {
                ClearAxeMimicState(comp);
                return false;
            }
            return true;
        }

        // 4. In chopping range: stop cleanly, face tree, and swing scaled Axe
        StopNpcCleanly(npc);
        npc.addedSpeed = 0;
        npc.faceGeneralDirection(targetTile * 64f);

        var gear = CompanionGearResolver.Resolve(npc.Name, owner);
        int axeLevel = gear.HasAxe ? gear.AxeUpgradeLevel : 0;
        ulong swingInterval = (ulong)Math.Clamp(48 - axeLevel * 5, 24, 50);

        if (gameTick < comp.LastMimicAxeSwingTick + swingInterval)
            return true;

        comp.LastMimicAxeSwingTick = gameTick;

        loc.playSound("axchop");
        activeTree.shake(targetTile, true);
        ToolAnimationService.PlayAxeSwing(loc, npc, targetTile.ToPoint(), playSound: false, toolItemId: gear.AxeItemId);

        float axeDamage = axeLevel switch
        {
            >= 4 => 3.5f,
            3 => 2.85f,
            2 => 2.25f,
            1 => 1.67f,
            _ => 1.25f
        };

        bool wasStump = activeTree.stump.Value;
        activeTree.lastPlayerToHit.Value = owner.UniqueMultiplayerID;
        activeTree.health.Value -= axeDamage;

        if (activeTree.health.Value <= 0f)
        {
            bool isMahogany = activeTree.treeType.Value == "8";
            if (!wasStump)
            {
                activeTree.stump.Value = true;
                activeTree.health.Value = 4.0f;
                loc.playSound("treecrack");
                loc.playSound("treethud");
                npc.doEmote(20);

                if (isMahogany)
                {
                    CollectOrDropCaveItem(npc, loc, owner, ItemRegistry.Create("(O)709", 8), targetTile);
                    CollectOrDropCaveItem(npc, loc, owner, ItemRegistry.Create("(O)388", 4), targetTile);
                }
                else
                {
                    CollectOrDropCaveItem(npc, loc, owner, ItemRegistry.Create("(O)388", 12), targetTile);
                }
            }
            else
            {
                loc.terrainFeatures.Remove(targetTile);
                InvalidateWalkabilityTile(loc, targetTile.ToPoint());
                loc.playSound("woodWhack");
                loc.playSound("stumpCrack");
                npc.doEmote(20);

                if (isMahogany)
                {
                    CollectOrDropCaveItem(npc, loc, owner, ItemRegistry.Create("(O)709", 4), targetTile);
                }
                else
                {
                    CollectOrDropCaveItem(npc, loc, owner, ItemRegistry.Create("(O)388", 5), targetTile);
                }

                ClearAxeMimicState(comp);
                return false;
            }
        }

        return true;
    }

    private static Vector2? ResolveOwnerAxeTreeTile(GameLocation loc, Farmer owner)
    {
        Vector2 toolPixel = owner.GetToolLocation();
        Vector2 primaryTile = new Vector2((int)(toolPixel.X / 64f), (int)(toolPixel.Y / 64f));
        if (loc.terrainFeatures.TryGetValue(primaryTile, out var tf1) && tf1 is Tree)
            return primaryTile;

        Point facingDelta = owner.FacingDirection switch
        {
            0 => new Point(0, -1),
            1 => new Point(1, 0),
            2 => new Point(0, 1),
            3 => new Point(-1, 0),
            _ => Point.Zero
        };

        Vector2 fallbackTile = new Vector2(owner.TilePoint.X + facingDelta.X, owner.TilePoint.Y + facingDelta.Y);
        if (loc.terrainFeatures.TryGetValue(fallbackTile, out var tf2) && tf2 is Tree)
            return fallbackTile;

        return null;
    }

    private static bool IsEligibleAxeMimicTree(GameLocation loc, Vector2 tile, Tree tree)
    {
        if (tree == null) return false;
        if (tree.tapped.Value || tree.falling.Value) return false;
        if (tree.growthStage.Value < 5 && !tree.stump.Value) return false;

        // Protect decorative Town trees (west of Joja/Quarry bridge, non-green-rain)
        if (loc is Town && tile.X < 100f && !tree.isTemporaryGreenRainTree.Value)
            return false;

        return FarmTaskHelper.CanCompanionAlterWorldTile(
            loc,
            tile,
            FarmTaskHelper.FarmWorldActionKind.ChopTree,
            isAutonomousOrMimic: true,
            activePlayerChoppedTreeTile: tile);
    }

    private static void ClearAxeMimicState(CompanionState comp)
    {
        comp.ActiveMimicTreeTile = null;
        comp.ActiveMimicTreeLocation = null;
        comp.LastOwnerAxeTargetTile = null;
        comp.LastOwnerAxeTreeHealth = -1f;
    }

    /// <summary>
    /// Bloque 5B (v7.2.0): Autonomous Quarry mining when EnableAutonomousQuarryMining is ON (OFF by default).
    /// Strictly restricted to the Mountain Quarry plateau (X >= 100, Y <= 40) within close tether to the owner.
    /// </summary>
    private bool TryTickAutonomousQuarryMining(NpcJob job, NPC npc, CompanionState comp, Farmer owner, ulong gameTick)
    {
        if (_config?.EnableAutonomousQuarryMining != true)
        {
            comp.AutonomousQuarryRockTarget = null;
            return false;
        }

        if (Game1.IsMultiplayer && (!Game1.IsMasterGame || !Context.IsMainPlayer))
            return false;

        var loc = npc.currentLocation;
        if (loc is not Mountain || loc != owner.currentLocation)
        {
            comp.AutonomousQuarryRockTarget = null;
            return false;
        }

        // Owner must be in or right beside the Quarry plateau
        if (owner.Tile.X < 96f || owner.Tile.Y > 44f)
        {
            comp.AutonomousQuarryRockTarget = null;
            return false;
        }

        float distOwner = Vector2.Distance(npc.Tile, owner.Tile);
        if (distOwner > 8.5f || (owner.isMoving() && distOwner > 6.0f))
        {
            comp.AutonomousQuarryRockTarget = null;
            return false;
        }

        // Validate locked quarry rock target
        StardewValley.Object? rockObj = null;
        if (comp.AutonomousQuarryRockTarget.HasValue)
        {
            Vector2 lockedTile = comp.AutonomousQuarryRockTarget.Value;
            if (lockedTile.X >= 100f && lockedTile.Y <= 40f
                && Vector2.Distance(lockedTile, owner.Tile) <= 8.0f
                && loc.objects.TryGetValue(lockedTile, out var foundRock)
                && MineNearbyRockHandler.IsNaturalMineRock(foundRock, loc)
                && FarmTaskHelper.CanCompanionAlterWorldTile(loc, lockedTile, FarmTaskHelper.FarmWorldActionKind.BreakRock, isAutonomousOrMimic: true))
            {
                rockObj = foundRock;
            }
            else
            {
                comp.AutonomousQuarryRockTarget = null;
                job.Data.Remove("quarry_rock_hp");
            }
        }

        if (rockObj == null)
        {
            if (gameTick < comp.AutonomousQuarryCooldownUntilTick)
                return false;

            if (gameTick % 15 != 0)
                return false;

            var candidate = loc.objects.Pairs
                .Where(p => p.Key.X >= 100f && p.Key.Y <= 40f
                         && Vector2.Distance(p.Key, owner.Tile) <= 7.5f
                         && MineNearbyRockHandler.IsNaturalMineRock(p.Value, loc)
                         && FarmTaskHelper.CanCompanionAlterWorldTile(loc, p.Key, FarmTaskHelper.FarmWorldActionKind.BreakRock, isAutonomousOrMimic: true))
                .OrderBy(p => Vector2.Distance(npc.Tile, p.Key))
                .FirstOrDefault();

            if (candidate.Value == null)
            {
                comp.AutonomousQuarryCooldownUntilTick = gameTick + 60UL;
                return false;
            }

            comp.AutonomousQuarryRockTarget = candidate.Key;
            job.Data["quarry_rock_hp"] = Math.Max(1, candidate.Value.MinutesUntilReady > 0 ? candidate.Value.MinutesUntilReady : 2);
            rockObj = candidate.Value;
        }

        Vector2 rockTile = comp.AutonomousQuarryRockTarget!.Value;
        float distToRock = Vector2.Distance(npc.Tile, rockTile);
        if (distToRock > 2.2f)
        {
            Point adjTile = GetAdjacentWalkableTile(loc, rockTile.ToPoint(), npc.TilePoint, npc);
            if (adjTile == Point.Zero)
            {
                comp.AutonomousQuarryRockTarget = null;
                comp.AutonomousQuarryCooldownUntilTick = gameTick + 90UL;
                return false;
            }

            npc.speed = 2;
            npc.addedSpeed = 0;
            var navRes = HumanNavigateToTarget(job, npc, loc, adjTile, gameTick, arrivalChebyshev: 1, maxStuckTicks: 150, tickStep: 1);
            if (navRes == HumanNavResult.Unreachable)
            {
                comp.AutonomousQuarryRockTarget = null;
                comp.AutonomousQuarryCooldownUntilTick = gameTick + 90UL;
                return false;
            }
            return true;
        }

        StopNpcCleanly(npc);
        npc.addedSpeed = 0;
        npc.faceGeneralDirection(rockTile * 64f);

        var gear = CompanionGearResolver.Resolve(npc.Name, owner);
        int pickLvl = gear.HasPickaxe ? gear.PickaxeUpgradeLevel : 0;
        ulong swingInterval = (ulong)Math.Clamp(42 - pickLvl * 5, 20, 42);
        ulong lastSwing = job.Data.TryGetValue("quarry_last_swing", out var lsObj) && lsObj is ulong ls ? ls : 0UL;
        if (gameTick < lastSwing + swingInterval)
            return true;

        job.Data["quarry_last_swing"] = gameTick;
        loc.playSound("hammer");
        ToolAnimationService.PlayPickaxeSwing(loc, npc, rockTile.ToPoint(), toolItemId: gear.PickaxeItemId);

        int pickPower = pickLvl switch
        {
            >= 4 => 24,
            3 => 16,
            2 => 12,
            1 => 8,
            _ => 6
        };

        int hp = job.Data.TryGetValue("quarry_rock_hp", out var hpObj) && hpObj is int h ? h : 2;
        hp -= Math.Max(1, pickPower / 6);

        if (hp <= 0)
        {
            loc.objects.Remove(rockTile);
            InvalidateWalkabilityTile(loc, rockTile.ToPoint());
            loc.playSound("stoneCrack");
            npc.doEmote(20);

            foreach (var (dropQid, dropQty) in MineNearbyRockHandler.ResolveMinedNodeDrops(rockObj, loc))
            {
                var dropItem = ItemRegistry.Create(dropQid, dropQty);
                if (dropItem != null)
                {
                    CollectOrDropCaveItem(npc, loc, owner, dropItem, rockTile);
                }
            }

            comp.AutonomousQuarryRockTarget = null;
            job.Data.Remove("quarry_rock_hp");
            comp.AutonomousQuarryCooldownUntilTick = gameTick + 25UL;
        }
        else
        {
            job.Data["quarry_rock_hp"] = hp;
        }

        return true;
    }

    /// <summary>
    /// Bloque 5C (v7.2.0): Autonomous short-range wild foraging when EnableAutonomousForaging is ON (OFF by default).
    /// Respects IsProtectedPlayerObject, CanCompanionAlterWorldTile, Farmer.botanist Iridium quality, and Backpack/Co-op delivery.
    /// </summary>
    private bool TryTickAutonomousForaging(NpcJob job, NPC npc, CompanionState comp, Farmer owner, ulong gameTick)
    {
        if (_config?.EnableAutonomousForaging != true)
        {
            comp.AutonomousForageTarget = null;
            return false;
        }

        if (Game1.IsMultiplayer && (!Game1.IsMasterGame || !Context.IsMainPlayer))
            return false;

        var loc = npc.currentLocation;
        if (loc == null || loc != owner.currentLocation || IsUndergroundDangerLocation(loc))
        {
            comp.AutonomousForageTarget = null;
            return false;
        }

        if (Vector2.Distance(npc.Tile, owner.Tile) > 8.5f)
        {
            comp.AutonomousForageTarget = null;
            return false;
        }

        StardewValley.Object? forageObj = null;
        if (comp.AutonomousForageTarget.HasValue)
        {
            Vector2 lockedTile = comp.AutonomousForageTarget.Value;
            if (Vector2.Distance(lockedTile, owner.Tile) <= 6.5f
                && loc.objects.TryGetValue(lockedTile, out var foundObj)
                && foundObj != null
                && foundObj.isForage()
                && !FarmTaskHelper.IsProtectedPlayerObject(foundObj)
                && FarmTaskHelper.CanCompanionAlterWorldTile(loc, lockedTile, FarmTaskHelper.FarmWorldActionKind.HarvestForage, isAutonomousOrMimic: true))
            {
                forageObj = foundObj;
            }
            else
            {
                comp.AutonomousForageTarget = null;
            }
        }

        if (forageObj == null)
        {
            if (gameTick < comp.AutonomousForageCooldownUntilTick)
                return false;

            if (gameTick % 20 != 0)
                return false;

            var candidate = loc.objects.Pairs
                .Where(p => p.Value != null
                         && p.Value.isForage()
                         && !FarmTaskHelper.IsProtectedPlayerObject(p.Value)
                         && FarmTaskHelper.CanCompanionAlterWorldTile(loc, p.Key, FarmTaskHelper.FarmWorldActionKind.HarvestForage, isAutonomousOrMimic: true)
                         && Vector2.Distance(p.Key, owner.Tile) <= 5.5f
                         && Vector2.Distance(p.Key, npc.Tile) <= 6.5f)
                .OrderBy(p => Vector2.Distance(npc.Tile, p.Key))
                .FirstOrDefault();

            if (candidate.Value == null)
            {
                comp.AutonomousForageCooldownUntilTick = gameTick + 60UL;
                return false;
            }

            comp.AutonomousForageTarget = candidate.Key;
            forageObj = candidate.Value;
        }

        Vector2 forageTile = comp.AutonomousForageTarget!.Value;
        float distToForage = Vector2.Distance(npc.Tile, forageTile);
        if (distToForage > 2.0f)
        {
            Point adjTile = GetAdjacentWalkableTile(loc, forageTile.ToPoint(), npc.TilePoint, npc);
            if (adjTile == Point.Zero)
            {
                comp.AutonomousForageTarget = null;
                comp.AutonomousForageCooldownUntilTick = gameTick + 120UL;
                return false;
            }

            npc.speed = 2;
            npc.addedSpeed = 0;
            var navRes = HumanNavigateToTarget(job, npc, loc, adjTile, gameTick, arrivalChebyshev: 1, maxStuckTicks: 140, tickStep: 1);
            if (navRes == HumanNavResult.Unreachable)
            {
                comp.AutonomousForageTarget = null;
                comp.AutonomousForageCooldownUntilTick = gameTick + 120UL;
                return false;
            }
            return true;
        }

        StopNpcCleanly(npc);
        npc.addedSpeed = 0;
        npc.faceGeneralDirection(forageTile * 64f);

        loc.objects.Remove(forageTile);
        loc.playSound("pickUpItem");
        npc.doEmote(20);

        if (owner.professions.Contains(Farmer.botanist))
        {
            forageObj.Quality = StardewValley.Object.bestQuality;
        }

        CollectOrDropCaveItem(npc, loc, owner, forageObj, forageTile);
        comp.AutonomousForageTarget = null;
        comp.AutonomousForageCooldownUntilTick = gameTick + 45UL;
        return false;
    }
}
