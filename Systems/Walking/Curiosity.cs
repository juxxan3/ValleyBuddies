using System;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.Walking;

/// <summary>Something worth a few steps while waiting: a flower, an animal, the water, a fish tank...</summary>
internal sealed class Curiosity
{
    /// <summary>The thing itself, in pixels.</summary>
    internal Vector2 At { get; private init; }

    /// <summary>Where to stand to look at it.</summary>
    internal Vector2 From { get; private init; }

    /// <summary>What comes to mind, as a picture for a thought.</summary>
    internal string Picture { get; private init; } = string.Empty;

    private const int Reach = 5;

    private static readonly Point[] Sides = { new(0, 1), new(-1, 0), new(1, 0), new(0, -1) };

    /// <summary>The most interesting thing in sight that is not too far from the player, or nothing.</summary>
    internal static Curiosity? Around(GameLocation place, NPC who, Vector2 feet, Vector2 player)
    {
        var middle = new Point((int)MathF.Floor(feet.X / 64f), (int)MathF.Floor(feet.Y / 64f));
        Curiosity? best = null;
        double most = 1.0;
        for (int dy = -Reach; dy <= Reach; dy++)
        {
            for (int dx = -Reach; dx <= Reach; dx++)
            {
                if (Math.Abs(dx) + Math.Abs(dy) < 2)
                    continue;
                var tile = new Point(middle.X + dx, middle.Y + dy);
                double worth = Worth(place, tile, out string picture);
                if (worth <= 0)
                    continue;
                worth += Game1.random.NextDouble() * 3.0 - (Math.Abs(dx) + Math.Abs(dy)) * 0.25;
                if (worth <= most)
                    continue;

                var at = new Vector2(tile.X * 64 + 32, tile.Y * 64 + 32);
                foreach (Point side in Sides)
                {
                    Vector2 from = at + new Vector2(side.X * 60f, side.Y * 60f);
                    if (Vector2.DistanceSquared(from, player) > 330f * 330f || Vector2.DistanceSquared(from, player) < 52f * 52f)
                        continue;
                    if (Stride.Tender(place, from) || !Stride.Stands(place, who, from) || !Stride.Clear(place, who, feet, from))
                        continue;
                    best = new Curiosity { At = at, From = from, Picture = picture };
                    most = worth;
                    break;
                }
            }
        }
        return best ?? Animal(place, who, feet, player);
    }

    private static double Worth(GameLocation place, Point tile, out string picture)
    {
        picture = string.Empty;
        var at = new Vector2(tile.X, tile.Y);
        if (place.objects.TryGetValue(at, out StardewValley.Object? thing))
        {
            if (thing.isForage())
            {
                picture = thing.QualifiedItemId;
                return 6;
            }
            if (thing.heldObject.Value != null && thing.readyForHarvest.Value)
            {
                picture = thing.heldObject.Value.QualifiedItemId;
                return 3;
            }
            return 0;
        }
        if (place.terrainFeatures.TryGetValue(at, out TerrainFeature? ground))
        {
            switch (ground)
            {
                case HoeDirt { crop: { } crop } when !crop.dead.Value && crop.currentPhase.Value >= crop.phaseDays.Count - 1 && !string.IsNullOrEmpty(crop.indexOfHarvest.Value):
                    picture = "(O)" + crop.indexOfHarvest.Value;
                    return 4;
                case FruitTree { fruit.Count: > 0 } tree:
                    picture = tree.fruit[0].QualifiedItemId;
                    return 5;
            }
            return 0;
        }
        foreach (Furniture furniture in place.furniture)
        {
            if (furniture is FishTankFurniture && furniture.boundingBox.Value.Contains(tile.X * 64 + 32, tile.Y * 64 + 32))
            {
                picture = "(O)142";
                return 5;
            }
        }
        if (place.IsOutdoors && place.isWaterTile(tile.X, tile.Y) && !place.isWaterTile(tile.X, tile.Y + 2))
        {
            picture = "(O)145";
            return 1.5;
        }
        return 0;
    }

    private static Curiosity? Animal(GameLocation place, NPC who, Vector2 feet, Vector2 player)
    {
        foreach (FarmAnimal animal in place.animals.Values)
        {
            Vector2 at = Trail.FeetOf(animal);
            float far = Vector2.Distance(at, feet);
            if (far is < 90f or > 360f)
                continue;
            Vector2 from = at + (feet - at) / far * 84f;
            if (Vector2.DistanceSquared(from, player) < 330f * 330f && Stride.Clear(place, who, feet, from))
                return new Curiosity { At = at, From = from, Picture = "own:heart" };
        }
        return null;
    }
}
