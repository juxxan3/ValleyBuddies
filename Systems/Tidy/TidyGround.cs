using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>What has been left lying on the ground. The game does not save it, so it is lost if nobody picks it up.</summary>
internal static class TidyGround
{
    private const float FarFromWhoWorks = 9f, FarFromWhoDropped = 2.5f;     // tiles

    /// <summary>What somebody could pick up in a place without taking it from the hands of a farmer.</summary>
    internal static List<(Debris What, Vector2 Tile)> In(GameLocation place)
    {
        var lying = new List<(Debris, Vector2)>();
        foreach (Debris what in place.debris)
        {
            if (!IsLying(what))
                continue;
            Vector2 at = what.Chunks[0].position.Value;
            var tile = new Vector2(MathF.Floor((at.X + 32f) / 64f), MathF.Floor((at.Y + 32f) / 64f));
            if (place.doesTileSinkDebris((int)tile.X, (int)tile.Y, what.debrisType.Value))
                continue;                                           // it is on its way to the bottom
            float far = what.DroppedByPlayerID.Value != 0 ? FarFromWhoDropped : FarFromWhoWorks;
            bool isWatched = false;
            foreach (Farmer farmer in place.farmers)
                isWatched |= Vector2.Distance(farmer.Tile, tile) < far;
            if (!isWatched)
                lying.Add((what, tile));
        }
        return lying;
    }

    /// <summary>Whether it is a thing that has stopped rolling and nobody is about to get.</summary>
    internal static bool IsLying(Debris what) =>
        what.Chunks.Count > 0 && what.chunksMoveTowardPlayer && what.player.Value == null && !what.isEssentialItem()
        && (what.item != null || !string.IsNullOrEmpty(what.itemId.Value) && what.debrisType.Value is Debris.DebrisType.OBJECT or Debris.DebrisType.RESOURCE);

    /// <summary>What it will be once it is in the hand.</summary>
    internal static Item? See(Debris what) => what.item ?? (string.IsNullOrEmpty(what.itemId.Value) ? null : ItemRegistry.Create(what.itemId.Value, Math.Max(1, what.Chunks.Count), what.itemQuality, allowNull: true));

    /// <summary>Picks it up. Null when somebody has been faster.</summary>
    internal static Item? Take(GameLocation place, Debris what)
    {
        if (!place.debris.Contains(what) || !IsLying(what) || See(what) is not { } thing)
            return null;
        what.item = null;
        place.debris.Remove(what);
        return thing;
    }
}
