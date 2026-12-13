using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Bridge;

/// <summary>
/// Harmony patches that protect player chests, machines, sprinklers, torches, campfires, fences, and crops from being destroyed
/// by walking NPCs, while allowing harmless passage through weeds/grass so NPCs never get stuck.
/// </summary>
public static class PreventObjectDestructionPatches
{
    private static IMonitor? _monitor;

    public static void Apply(Harmony harmony, IMonitor monitor)
    {
        _monitor = monitor;
        try
        {
            var destroyMethod = AccessTools.Method(
                typeof(GameLocation),
                nameof(GameLocation.characterDestroyObjectWithinRectangle),
                new[] { typeof(Rectangle), typeof(bool) }
            );

            if (destroyMethod != null)
            {
                harmony.Patch(
                    destroyMethod,
                    prefix: new HarmonyMethod(typeof(PreventObjectDestructionPatches), nameof(CharacterDestroyObjectWithinRectangle_Prefix))
                );
                _monitor.Log("PreventObjectDestructionPatches applied: player chests, machines, torches, campfires, fences, and crops protected from destruction.", LogLevel.Debug);
            }

            var trampleMethod = AccessTools.Method(
                typeof(GameLocation),
                nameof(GameLocation.characterTrampleTile),
                new[] { typeof(Vector2) }
            );

            if (trampleMethod != null)
            {
                harmony.Patch(
                    trampleMethod,
                    prefix: new HarmonyMethod(typeof(PreventObjectDestructionPatches), nameof(CharacterTrampleTile_Prefix))
                );
                _monitor.Log("PreventObjectDestructionPatches applied: characterTrampleTile protected.", LogLevel.Debug);
            }
        }
        catch (Exception ex)
        {
            _monitor.Log($"PreventObjectDestructionPatches failed to apply: {ex.Message}", LogLevel.Error);
        }
    }

    /// <summary>
    /// Protects all player-placed items (chests, craftables, machines, sprinklers, torches, campfires, fences, crops, tents)
    /// while allowing ordinary path clearance for harmless wild weeds/debris so NPC movement stays fluid.
    /// </summary>
    public static bool CharacterDestroyObjectWithinRectangle_Prefix(GameLocation __instance, Rectangle rect, bool showDestroyedObject, ref bool __result)
    {
        if (__instance == null) return true;

        int leftTileX = rect.X / 64;
        int topTileY = rect.Y / 64;
        int rightTileX = Math.Max(rect.X, rect.Right - 1) / 64;
        int bottomTileY = Math.Max(rect.Y, rect.Bottom - 1) / 64;

        for (int corner = 0; corner < 4; corner++)
        {
            int tx = (corner & 1) == 0 ? leftTileX : rightTileX;
            int ty = (corner & 2) == 0 ? topTileY : bottomTileY;
            Vector2 tile = new Vector2(tx, ty);

            // Protect all player-placed objects: chests, machines, sprinklers, torches, campfires, fences, scarecrows, etc.
            // Harmless wild weeds and wild debris (twigs, small stones) are allowed to be cleared so NPCs never freeze.
            if (__instance.objects.TryGetValue(tile, out var obj) && obj != null)
            {
                if (ValleyBuddies.AgencyCore.FarmTaskHelper.IsProtectedPlayerObject(obj))
                {
                    __result = false;
                    return false;
                }

                bool isWildDebris = obj.IsWeeds()
                    || obj.IsTwig()
                    || obj.QualifiedItemId is "(O)294" or "(O)295" or "(O)343" or "(O)450";

                if (!isWildDebris)
                {
                    __result = false;
                    return false; // Skip destruction! NEVER destroy player objects!
                }
            }

            // Protect player-grown crops, fruit trees, wild/planted trees, bushes, and camping tents
            if (__instance.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
            {
                if ((tf is HoeDirt hd && hd.crop != null)
                    || tf is FruitTree
                    || tf is Tree
                    || tf is Bush
                    || tf.GetType().Name.Contains("Tent", StringComparison.OrdinalIgnoreCase))
                {
                    __result = false;
                    return false; // Skip destruction!
                }
            }
        }

        // Allow default behavior for harmless wild weeds/debris so NPC movement stays fluid
        return true;
    }

    /// <summary>
    /// Prevents NPCs from instantly destroying young trees, crops, and tents when stepping on tiles.
    /// </summary>
    public static bool CharacterTrampleTile_Prefix(GameLocation __instance, Vector2 tile)
    {
        if (__instance != null && __instance.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
        {
            if ((tf is HoeDirt hd && hd.crop != null)
                || tf is FruitTree
                || tf is Tree
                || tf is Bush
                || tf.GetType().Name.Contains("Tent", StringComparison.OrdinalIgnoreCase))
            {
                return false; // Never trample crops, fruit trees, trees, bushes, or tents!
            }
        }
        return true;
    }
}
