namespace ValleyBuddies.AgencyCore;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.GameData.Crops;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// What a companion, a spouse or a grown child picks up is worth the same as in the hands of the farmer they help. The game
/// itself does the harvest, so the level, the professions and the fertilizer count, and so does whatever other mods add to it.
/// </summary>
public static class HarvestRules
{
    /// <summary>Harvests for the game the way its junimos do, but what it picks stays here instead of going to a hut.</summary>
    private sealed class Basket : JunimoHarvester
    {
        internal readonly List<Item> Picked = new();

        public override void tryToAddItemToHut(Item i) => Picked.Add(i);
    }

    /// <summary>Far from any screen, so the game adds the leaves that fly but not its own sounds.</summary>
    private static readonly Vector2 OutOfSight = new(-64000f, -64000f);

    private static bool _isTold;

    /// <summary>Whether the host asked for everything the family picks to be of the best quality.</summary>
    private static bool IsBest => TogetherOptions.Current.HarvestQuality == TogetherOptions.QualityBest;

    /// <summary>
    /// Picks a ripe crop for a farmer and leaves the plant as the game would: gone, or growing again. The list is empty, and
    /// the plant is not touched, when there was nothing to pick.
    /// </summary>
    public static List<Item> Pick(HoeDirt soil, Vector2 tile, GameLocation place, Farmer who)
    {
        Crop crop = soil.crop;
        CropData? data = crop.GetData();
        bool isWild = crop.forageCrop.Value, isOver = true;
        List<Item> picked;
        if (isWild && crop.whichForageCrop.Value == Crop.forageCrop_gingerID)
        {
            // it only comes out with a hoe, and they bring their own
            picked = new List<Item> { ItemRegistry.Create("(O)829") };
        }
        else
        {
            if (string.IsNullOrWhiteSpace(crop.indexOfHarvest.Value) && !string.IsNullOrWhiteSpace(data?.HarvestItemId))
                crop.indexOfHarvest.Value = data.HarvestItemId;
            var basket = new Basket { currentLocation = place, Position = OutOfSight };
            picked = basket.Picked;
            try
            {
                isOver = crop.harvest((int)tile.X, (int)tile.Y, soil, basket);
            }
            catch (Exception ex)
            {
                if (!_isTold)
                    ModEntry.ModMonitor?.Log($"Another mod does not let a companion harvest {crop.indexOfHarvest.Value} ({ex.GetType().Name}: {ex.Message}), so it is harvested by the plain rules.", LogLevel.Debug);
                _isTold = true;
                if (picked.Count == 0)
                    isOver = PickPlainly(crop, soil, tile, who, picked);
            }
            if (picked.Count > 0 && !who.IsLocalPlayer && picked[0] is StardewValley.Object first)
            {
                if (isWild)
                    Grade(first, tile, place, who);
                // measured by the level of the host: here it has to be the level of the farmer they help, unless another mod decided it
                else if (first.Quality == QualityFor(crop, data, soil, tile, Game1.player))
                    first.Quality = QualityFor(crop, data, soil, tile, who);
            }
        }

        if (picked.Count == 0)
            return picked;
        foreach (Item item in picked)
            MakeBest(item, data?.HarvestMaxQuality);
        if (isOver)
            soil.destroyCrop(showAnimation: false);
        return picked;
    }

    /// <summary>
    /// Something that was lying on the ground, a truffle or a mushroom, is in their hands now: it gets the quality that it
    /// would have in the ones of the farmer, and it can be two, with the same dice of the game. An egg keeps the one it had.
    /// </summary>
    public static void Grade(StardewValley.Object found, Vector2 tile, GameLocation place, Farmer? who)
    {
        who ??= Game1.player;
        if (found.isForage())
        {
            Random dice = Utility.CreateDaySaveRandom(tile.X, tile.Y * 777f);
            found.Quality = Math.Max(found.Quality, place.GetHarvestSpawnedObjectQuality(who, true, tile, dice));
            if (who.professions.Contains(Farmer.gatherer) && dice.NextDouble() < 0.2 && !found.questItem.Value && !place.isFarmBuildingInterior())
                found.Stack++;
        }
        MakeBest(found);
    }

    /// <summary>When the host asked for the best of everything, so it is: as far as that thing can shine.</summary>
    public static void MakeBest(Item? item, int? most = null)
    {
        if (IsBest && item is StardewValley.Object { bigCraftable.Value: false } thing && CanShine(thing))
            thing.Quality = Math.Max(thing.Quality, Best(most));
    }

    /// <summary>The quality of the first piece of a crop, unless the host asked for the best.</summary>
    internal static int BestOr(int quality, CropData? data) => IsBest ? Math.Max(quality, Best(data?.HarvestMaxQuality)) : quality;

    private static int Best(int? most) => (most ?? StardewValley.Object.bestQuality) switch { >= 4 => 4, >= 2 => 2, 1 => 1, _ => 0 };

    /// <summary>What a farm gives: neither seeds, nor hay, nor fiber.</summary>
    private static bool CanShine(StardewValley.Object thing) => thing.Category is StardewValley.Object.VegetableCategory or StardewValley.Object.FruitsCategory
        or StardewValley.Object.flowersCategory or StardewValley.Object.GreensCategory or StardewValley.Object.EggCategory or StardewValley.Object.MilkCategory
        or StardewValley.Object.sellAtPierres or StardewValley.Object.sellAtPierresAndMarnies;

    private static int QualityFor(Crop crop, CropData? data, HoeDirt soil, Vector2 tile, Farmer who) =>
        GrownChildHarvestMath.RollQuality(GrownChildHarvestMath.DiceOf(tile), data, soil.GetFertilizerQualityBoostLevel(), who.FarmingLevel);

    /// <summary>The same rules, written here, for when the harvest of the game cannot be used.</summary>
    private static bool PickPlainly(Crop crop, HoeDirt soil, Vector2 tile, Farmer who, List<Item> picked)
    {
        var entries = new List<string>();
        GrownChildHarvestMath.RollVanillaHarvest(crop, soil, tile, who.FarmingLevel, entries);
        foreach (string entry in entries)
        {
            if (GrownChildHarvestMath.TryParseEntry(entry, out string id, out int quality) && ItemRegistry.Create(id, 1, quality, allowNull: true) is { } item)
                picked.Add(item);
        }
        int days = crop.GetData()?.RegrowDays ?? -1;
        if (days <= 0)
            return true;
        crop.fullyGrown.Value = true;
        crop.dayOfCurrentPhase.Value = days;
        crop.updateDrawMath(tile);
        return false;
    }
}
