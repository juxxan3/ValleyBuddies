using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.3.11 Shared, allocation-light math for the grown-child economy:
/// <list type="bullet">
/// <item>(D1) Neutral sale price: base price x quality x <c>difficultyModifier</c>, never the player's professions.</item>
/// <item>(D7) Vanilla SDV 1.6 crop harvest roll (quality, stack, extra harvest) with real <see cref="HoeDirt"/> fertilizer.</item>
/// <item>Basket entry codec <c>qid|quality</c> shared by harvest / fish / forage baskets and the workshop backpack.</item>
/// <item>(Point 3) Crop ownership marker on <see cref="Crop.modData"/>: only crops the child itself planted are ever harvested.</item>
/// </list>
/// </summary>
internal static class GrownChildHarvestMath
{
    /// <summary>Stamped on <see cref="Crop.modData"/> when the child plants a crop. A crop replanted by a player never carries it.</summary>
    public const string ChildCropOwnerModDataKey = "Juxxan.ValleyBuddies/ChildCropOwner";

    // ─────────────────────────────────────────────────────────────────────────
    // (D1) Neutral pricing
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Exact vanilla <c>Object.sellToStorePrice</c> formula WITHOUT any farmer profession bonus:
    /// <c>max(1, (int)(Price * (1 + Quality * 0.25)) * difficultyModifier)</c>, Rice halved, tackle by uses left.
    /// Identical for single-player, host and farmhands (D1). Returns 0 for items with no sale value.
    /// </summary>
    public static int GetNeutralSellPrice(Item? item)
    {
        if (item == null)
            return 0;

        if (item is not StardewValley.Object obj || obj is StardewValley.Objects.Furniture || obj is StardewValley.Fence)
        {
            try { return Math.Max(0, item.sellToStorePrice()); }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Neutral price fallback failed for '{item.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
                return 0;
            }
        }

        int basePrice = obj.Price;
        if (basePrice <= 0)
            return 0;

        if (obj.Category == StardewValley.Object.tackleCategory)
        {
            // Vanilla: tackle = price x quality x remaining uses (no profession nor difficulty multiplier)
            int maxUses = StardewValley.Tools.FishingRod.maxTackleUses;
            return Math.Max(0, (int)(basePrice * (1f + obj.Quality * 0.25f) * ((maxUses - obj.uses.Value) / (float)maxUses)));
        }

        float price = (int)(basePrice * (1f + obj.Quality * 0.25f));
        if (obj.QualifiedItemId == "(O)493")
            price /= 2f;
        if (price <= 0f)
            return 0;

        float difficulty = Game1.MasterPlayer?.difficultyModifier ?? 1f;
        return Math.Max(1, (int)(price * difficulty));
    }

    /// <summary>Neutral price for one unit of <paramref name="qualifiedItemId"/> at <paramref name="quality"/>.</summary>
    public static int GetNeutralUnitPrice(string? qualifiedItemId, int quality, out string displayName)
    {
        displayName = string.Empty;
        if (string.IsNullOrWhiteSpace(qualifiedItemId))
            return 0;
        try
        {
            string qid = ItemRegistry.QualifyItemId(qualifiedItemId.Trim()) ?? qualifiedItemId.Trim();
            var sample = ItemRegistry.Create(qid, 1, NormalizeQuality(quality), allowNull: true);
            if (sample == null)
                return 0;
            displayName = sample.DisplayName ?? sample.Name ?? qid;
            return GetNeutralSellPrice(sample);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Economy] Could not price '{qualifiedItemId}': {ex.Message}", LogLevel.Trace);
            return 0;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Basket entry codec "qid|quality"
    // ─────────────────────────────────────────────────────────────────────────

    public static int NormalizeQuality(int quality) => quality is 0 or 1 or 2 or 4 ? quality : 0;

    public static string EncodeEntry(string qualifiedItemId, int quality)
    {
        int q = NormalizeQuality(quality);
        string qid = qualifiedItemId.Trim();
        return q > 0 ? $"{qid}|{q}" : qid;
    }

    /// <summary>Parses <c>qid</c> or <c>qid|quality</c> (legacy entries without quality are quality 0, never a random roll).</summary>
    public static bool TryParseEntry(string? raw, out string qualifiedItemId, out int quality)
    {
        qualifiedItemId = string.Empty;
        quality = 0;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        int bar = raw.IndexOf('|');
        if (bar < 0)
        {
            qualifiedItemId = raw.Trim();
        }
        else
        {
            qualifiedItemId = raw.Substring(0, bar).Trim();
            if (int.TryParse(raw.Substring(bar + 1).Trim(), out int q))
                quality = NormalizeQuality(q);
        }
        return qualifiedItemId.Length > 0;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // (Point 3) Child crop ownership marker
    // ─────────────────────────────────────────────────────────────────────────

    public static void TagChildCrop(Crop? crop, string? childNpcId)
    {
        if (crop == null || string.IsNullOrWhiteSpace(childNpcId))
            return;
        crop.modData[ChildCropOwnerModDataKey] = childNpcId;
    }

    /// <summary>
    /// True only when the crop growing in <paramref name="hd"/> was planted by this child (marker on the crop itself).
    /// A crop planted by any player in the child's tilled soil never carries the marker, so it is never touched.
    /// </summary>
    public static bool IsChildPlantedCrop(HoeDirt? hd, string? childNpcId)
    {
        var crop = hd?.crop;
        return crop != null
            && !string.IsNullOrWhiteSpace(childNpcId)
            && crop.modData.TryGetValue(ChildCropOwnerModDataKey, out string? owner)
            && string.Equals(owner, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // (D2 / N1) Vanilla resource yields (no player skills / professions: the child has none)
    // ─────────────────────────────────────────────────────────────────────────

    public const string CoalQid = "(O)382";

    /// <summary>
    /// Exact vanilla <c>GameLocation.OnStoneDestroyed/breakStone</c> outside the mines for a plain stone node at
    /// (<paramref name="x"/>,<paramref name="y"/>): 343/450 (and other plain rocks) drop 1 Stone (+3.5% and +5% Coal rolls),
    /// 668/670/845/846/847 drop 1-2 Stone (+8% Coal). Deterministic day-save randoms like vanilla.
    /// </summary>
    public static int ResolveVanillaStoneYield(string? stoneItemId, int x, int y, out int coal)
    {
        coal = 0;
        bool daysOk = Game1.stats.DaysPlayed > 1;
        switch (stoneItemId)
        {
            case "668":
            case "670":
            case "845":
            case "846":
            case "847":
            {
                Random r = Utility.CreateDaySaveRandom(x * 4000, y);
                int stone = r.Next(1, 3);
                if (r.NextDouble() < 0.08)
                    coal = 1;
                return stone;
            }
            default:
            {
                Random first = Utility.CreateDaySaveRandom(x * 2000, y);
                first.NextDouble(); // vanilla Dwarf Statue / Mineral roll consumed first
                if (first.NextDouble() < 0.035 && daysOk)
                    coal++;
                Random generic = Utility.CreateDaySaveRandom(x * 1000, y);
                if (generic.NextDouble() < 0.05)
                    coal++;
                return 1;
            }
        }
    }

    /// <summary>
    /// Exact single-player vanilla wood of a common wild tree (no Forester, no foraging / luck skill): felling a mature tree
    /// gives 12 (Pine +1), its stump 5 (Pine +1), a bush-stage sapling (3-4) 4, a sprout (1-2) 0.
    /// </summary>
    public static int ResolveVanillaTreeWood(Tree? tree, bool includeStumpOfMature)
    {
        if (tree == null)
            return 0;
        int pine = tree.treeType.Value == "3" ? 1 : 0;
        if (tree.stump.Value)
            return 5 + pine;
        int stage = tree.growthStage.Value;
        if (stage >= Tree.treeStage)
            return 12 + pine + (includeStumpOfMature ? 5 + pine : 0);
        if (stage >= 3)
            return 4;
        return 0;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // (D7) Vanilla harvest roll
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Farming level equivalent of the child by growth stage (no player skills involved).</summary>
    public static int GetChildFarmingLevelEquivalent(GrownChildProfile? profile)
    {
        int stage = profile?.GrowthStage ?? 1;
        if (stage >= 4)
            return 8;
        if (stage >= 3)
            return 5;
        return 2;
    }

    /// <summary>The dice that the game throws for the crop of a tile on this day: always the same ones, whoever picks it.</summary>
    internal static Random DiceOf(Vector2 tile) =>
        Utility.CreateRandom((int)tile.X * 7.0, (int)tile.Y * 11.0, Game1.stats.DaysPlayed, Game1.uniqueIDForThisGame);

    /// <summary>The quality of the first piece of a crop, as <c>Crop.harvest</c> decides it for a level of farming and a fertilizer.</summary>
    internal static int RollQuality(Random dice, CropData? data, int fertilizer, int level)
    {
        double gold = 0.2 * (level / 10.0) + 0.2 * fertilizer * ((level + 2.0) / 12.0) + 0.01, silver = Math.Min(0.75, gold * 2.0);
        int quality = 0;
        if (fertilizer >= 3 && dice.NextDouble() < gold / 2.0)
            quality = 4;
        else if (dice.NextDouble() < gold)
            quality = 2;
        else if (dice.NextDouble() < silver || fertilizer >= 3)
            quality = 1;
        int least = data?.HarvestMinQuality ?? 0;
        return MathHelper.Clamp(quality, least, Math.Max(least, data?.HarvestMaxQuality ?? quality));
    }

    /// <summary>
    /// Replicates vanilla <c>Crop.harvest</c> (SDV 1.6) for a child harvest of a ready crop at <paramref name="tile"/>:
    /// deterministic <c>Utility.CreateRandom(x*7, y*11, DaysPlayed, uniqueID)</c>, real fertilizer of <paramref name="soil"/>,
    /// <c>HarvestMinQuality/HarvestMaxQuality</c>, <c>HarvestMinStack/HarvestMaxStack + level * HarvestMaxIncreasePerFarmingLevel</c>,
    /// <c>ExtraHarvestChance</c>; extras are quality 0 (Sunflower extras are 1-3 Sunflower Seeds), Wheat 40% Hay, Fiber 10% Mixed Seeds.
    /// Luck doubling is not applied (the child has no luck stat). Adds <c>qid|quality</c> entries (1 unit each) to <paramref name="output"/>
    /// and returns the main harvest qualified id (or empty when the crop yields nothing).
    /// </summary>
    public static string RollVanillaHarvest(Crop? crop, HoeDirt? soil, Vector2 tile, int farmingLevel, List<string> output)
    {
        if (crop == null || output == null)
            return string.Empty;
        string harvestId = crop.indexOfHarvest.Value;
        if (string.IsNullOrWhiteSpace(harvestId))
            return string.Empty;

        string mainQid = ItemRegistry.QualifyItemId(harvestId) ?? ("(O)" + harvestId);
        CropData? data = null;
        try { data = crop.GetData(); }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Harvest] Crop data unavailable for '{harvestId}': {ex.Message}", LogLevel.Trace);
        }

        Random r = DiceOf(tile);
        int fert = 0;
        try { fert = soil?.GetFertilizerQualityBoostLevel() ?? 0; }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Harvest] Fertilizer read failed at {tile}: {ex.Message}", LogLevel.Trace);
        }

        int level = Math.Max(0, farmingLevel);
        int quality = HarvestRules.BestOr(RollQuality(r, data, fert, level), data);

        int stack = 1;
        if (data != null)
        {
            int minStack = data.HarvestMinStack;
            int maxStack = Math.Max(minStack, data.HarvestMaxStack);
            if (data.HarvestMaxIncreasePerFarmingLevel > 0f)
                maxStack += (int)(level * data.HarvestMaxIncreasePerFarmingLevel);
            if (minStack > 1 || maxStack > 1)
                stack = r.Next(minStack, maxStack + 1);
            if (data.ExtraHarvestChance > 0.0)
            {
                double extra = Math.Min(0.9, data.ExtraHarvestChance);
                while (r.NextDouble() < extra)
                    stack++;
            }
        }
        stack = Math.Max(1, stack);

        // Vanilla draws the (luck) doubling roll for hand-picked crops before the extras: consume it so the
        // Sunflower seed / Hay / Mixed Seeds rolls stay on the exact vanilla random sequence (no doubling applied).
        if ((data?.HarvestMethod ?? HarvestMethod.Grab) == HarvestMethod.Grab)
            r.NextDouble();

        output.Add(EncodeEntry(mainQid, quality));

        string extraEntry = EncodeEntry(mainQid, HarvestRules.BestOr(0, data));
        int extras = stack - 1;
        if (harvestId == "421")
        {
            extraEntry = "(O)431";
            extras = r.Next(1, 4) - 1;
        }
        for (int i = 0; i < extras; i++)
            output.Add(extraEntry);

        if (harvestId == "262" && r.NextDouble() < 0.4)
            output.Add("(O)178");
        else if (harvestId == "771" && r.NextDouble() < 0.1)
            output.Add("(O)770");

        return mainQid;
    }
}
