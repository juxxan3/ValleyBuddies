using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using StardewValley.GameData.FloorsAndPaths;
using StardewValley.GameData.WildTrees;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.Air.Land;

/// <summary>Something that is in a place but not in its map. Everything is in tiles, except the piece of its sheet.</summary>
/// <param name="Corner">The top left corner of its drawing.</param>
/// <param name="Foot">The order in which it is painted: the line where it stands, in dots of the world.</param>
/// <param name="Flat">It lies on the ground.</param>
/// <param name="Rails">Where its rails go, if it is a piece of a fence.</param>
internal readonly record struct Sprout(Dots.Sheet Sheet, Rectangle From, Vector2 Corner, float Foot, bool Flip = false, uint Dye = uint.MaxValue, bool Flat = false, Rails? Rails = null);

/// <summary>Where the rails of a piece of a fence go. The game draws them only as they are seen from the south.</summary>
/// <param name="Seen">The piece of its sheet with rails to both sides.</param>
/// <param name="Post">The one of a post alone.</param>
/// <param name="Across">Whether it goes on towards the west or the east.</param>
internal readonly record struct Rails(Rectangle Seen, Rectangle Post, bool Across, bool North, bool South);

/// <summary>A building that somebody put there: its drawing in layers, where it is and how much ground it takes.</summary>
internal sealed record House(List<(Dots.Sheet Sheet, Rectangle From, Point At, uint Dye)> Layers, int Wide, int Tall, float X, float Foot, int Deep)
{
    /// <summary>It is made of cubes and whoever paints the flight puts it there: here only its height matters.</summary>
    public bool IsCarved => Layers.Count == 0;
}

/// <summary>
/// What a place has besides its map: paths, soil, crops, trees, bushes, grass, fences, objects and buildings, in the same order and
/// with the same rules as the game.
/// </summary>
internal static class Growth
{
    private const int Tile = 16;
    private const float Path = -3f, Dirt = -2.4f, Damp = -2.3f, Litter = -0.5f;    // what is stepped on, from bottom to top

    private static readonly (int X, int Y, byte Side)[] Around = { (0, -1, 1), (1, 0, 2), (0, 1, 4), (-1, 0, 8) };

    public static List<Sprout> Of(GameLocation place)
    {
        var all = new List<Sprout>();
        foreach ((Vector2 tile, TerrainFeature feature) in place.terrainFeatures.Pairs)
        {
            switch (feature)
            {
                case Tree tree:
                    AddTree(place, tree, tile, all);
                    break;
                case FruitTree tree:
                    AddFruitTree(tree, tile, all);
                    break;
                case HoeDirt soil:
                    AddSoil(place, soil, tile, all);
                    break;
                case Flooring path:
                    AddPath(place, path, tile, all);
                    break;
                case Grass grass:
                    AddGrass(grass, tile, all);
                    break;
            }
        }
        foreach (Bush bush in place.largeTerrainFeatures.OfType<Bush>())
        {
            int size = bush.size.Value switch { Bush.greenTeaBush => 0, Bush.walnutBush => 1, int same => same };
            bool raised = size > 0 && (!bush.townBush.Value || size != 1) && bush.size.Value != Bush.walnutBush;
            Add(all, Bush.texture.Value, bush.sourceRect.Value, new Vector2((int)bush.Tile.X, (int)bush.Tile.Y - (raised ? 2 : 1)), bush.Tile.Y * 64f + 80f);
        }
        foreach (ResourceClump lump in place.resourceClumps)
            AddLump(lump, all);
        foreach ((Vector2 tile, StardewValley.Object thing) in place.objects.Pairs)
        {
            if (thing.isTemporarilyInvisible)
                continue;
            if (thing is Fence fence)
                AddFence(fence, tile, all);
            else
                AddObject(thing, tile, all);
        }
        all.Sort(static (a, b) => a.Foot.CompareTo(b.Foot));
        return all;
    }

    private static void Add(List<Sprout> all, Texture2D? texture, Rectangle from, Vector2 corner, float foot, bool flip = false, Color? dye = null, bool flat = false)
    {
        Dots.Sheet sheet = Dots.Of(texture);
        if (sheet.Has(from))
            all.Add(new Sprout(sheet, from, corner, foot, flip, dye?.PackedValue ?? uint.MaxValue, flat));
    }

    /// <summary>The bottom line of a tile, in dots of the world.</summary>
    private static float Line(Vector2 tile) => (tile.Y + 1f) * 64f;

    // ------------------------------------------------------------------ trees
    private static void AddTree(GameLocation place, Tree tree, Vector2 at, List<Sprout> all)
    {
        if (tree.isTemporarilyInvisible || Bark(place, tree) is not { } bark)
            return;
        bool flip = tree.flipped.Value;
        if (tree.growthStage.Value < Tree.treeStage)
        {
            Rectangle young = tree.growthStage.Value switch { 0 => new(32, 128, 16, 16), 1 => new(0, 128, 16, 16), 2 => new(16, 128, 16, 16), _ => new(0, 96, 16, 32) };
            Add(all, bark, young, new Vector2(at.X, at.Y + 1 - young.Height / Tile), Line(at), flip);
            return;
        }
        int moss = tree.hasMoss.Value ? 96 : 0;
        Add(all, bark, Inside(bark, Tree.stumpSourceRect, moss), new Vector2(at.X, at.Y - 1f), Line(at), flip);
        if (tree.stump.Value)
            return;
        WildTreeData? data = tree.GetData();
        bool other = data != null && (data.UseAlternateSpriteWhenSeedReady && tree.hasSeed.Value || data.UseAlternateSpriteWhenNotShaken && !tree.wasShakenToday.Value);
        Add(all, bark, Inside(bark, Tree.treeTopSourceRect, moss > 0 ? moss : other ? 48 : 0), new Vector2(at.X - 1f, at.Y - 5f), Line(at) + 2f, flip);
    }

    /// <summary>The sheet of a tree in the season of its place. A tree does not know that it has changed until somebody goes by.</summary>
    private static Texture2D? Bark(GameLocation place, Tree tree)
    {
        Season now = place.IsGreenhouse ? Season.Spring : place.GetSeason();
        WildTreeTextureData? coat = tree.GetData()?.Textures?.Find(each => (each.Season == null || each.Season == now) && (each.Condition == null || GameStateQuery.CheckConditions(each.Condition, place)));
        return coat == null || coat.Texture == tree.TextureName ? tree.texture?.Value : Game1.content.Load<Texture2D>(coat.Texture);
    }

    /// <summary>The same piece, farther to the right; if the sheet does not get there, the usual one.</summary>
    private static Rectangle Inside(Texture2D sheet, Rectangle cut, int right) => cut.Right + right <= sheet.Width ? cut with { X = cut.X + right } : cut;

    private static void AddFruitTree(FruitTree tree, Vector2 at, List<Sprout> all)
    {
        if (tree.texture is not { } bark || tree.isTemporarilyInvisible)
            return;
        int row = tree.GetSpriteRowNumber() * 80, season = (12 + (int)tree.GetCosmeticSeason() * 3) * Tile;
        bool flip = tree.flipped.Value;
        if (tree.growthStage.Value < FruitTree.treeStage)
        {
            Add(all, bark, new Rectangle(tree.growthStage.Value * 48, row, 48, 80), new Vector2(at.X - 1f, at.Y - 4f), Line(at), flip);
            return;
        }
        Add(all, bark, new Rectangle(384, row + 48, 48, 32), new Vector2(at.X - 1f, at.Y - 1f), Line(at), flip);
        if (tree.stump.Value)
            return;
        Add(all, bark, new Rectangle(season, row + 64, 48, 16), new Vector2(at.X - 1f, at.Y), Litter, flip, flat: true);
        Add(all, bark, new Rectangle(season, row, 48, 64), new Vector2(at.X - 1f, at.Y - 4f), Line(at) + 2f, flip);
    }

    /// <summary>A big stump, a boulder, a fallen log or a giant crop.</summary>
    private static void AddLump(ResourceClump lump, List<Sprout> all)
    {
        Vector2 at = lump.Tile;
        if (lump is GiantCrop crop)
        {
            if (crop.GetData() is { } data)
                Add(all, Game1.content.Load<Texture2D>(data.Texture), new Rectangle(data.TexturePosition.X, data.TexturePosition.Y, data.TileSize.X * Tile, (data.TileSize.Y + 1) * Tile), new Vector2(at.X, at.Y - 1f), (at.Y + data.TileSize.Y) * 64f);
            return;
        }
        Texture2D sheet = lump.textureName.Value is { } own ? Game1.content.Load<Texture2D>(own) : Game1.objectSpriteSheet;
        Rectangle from = Game1.getSourceRectForStandardTileSheet(sheet, lump.parentSheetIndex.Value, Tile, Tile);
        Add(all, sheet, new Rectangle(from.X, from.Y, lump.width.Value * Tile, lump.height.Value * Tile), at, Line(at));
    }

    // ------------------------------------------------------------------ the ground
    private static void AddGrass(Grass grass, Vector2 at, List<Sprout> all)
    {
        // each tuft has its own blade; which one it is only matters to the game, so any that is always the same will do
        for (int k = 0; k < Math.Min(4, grass.numberOfWeeds.Value); k++)
        {
            int seed = (int)at.X * 7 + (int)at.Y * 13 + k * 5;
            var foot = new Vector2(at.X + 0.24f + k % 2 * 0.5f + (seed % 5 - 2) * 0.045f, at.Y + 0.66f + k / 2 * 0.42f + (seed % 3 - 1) * 0.05f);
            Add(all, grass.texture?.Value, new Rectangle(seed % 3 * 15, grass.grassSourceOffset.Value, 15, 20), new Vector2(foot.X - 0.47f, foot.Y - 1.1f), foot.Y * 64f, (seed & 1) == 0);
        }
    }

    /// <summary>The soil, with its edges as its neighbors want, the water on top and whatever grows on it.</summary>
    private static void AddSoil(GameLocation place, HoeDirt soil, Vector2 at, List<Sprout> all)
    {
        Rectangle Edge(bool wet)
        {
            byte sides = Sides(at, tile => place.terrainFeatures.TryGetValue(tile, out TerrainFeature? near) && near is HoeDirt other && (!wet || other.state.Value == HoeDirt.watered));
            int index = HoeDirt.drawGuide is { } guide && guide.TryGetValue(sides, out int known) ? known : 0;
            return new Rectangle(index % 4 * Tile + (wet ? 64 : 0), index / 4 * Tile, Tile, Tile);
        }
        Texture2D? ground = place.GetSeason() == Season.Winter && !place.SeedsIgnoreSeasonsHere() ? HoeDirt.snowTexture : HoeDirt.lightTexture;
        if (ground != null && soil.state.Value != HoeDirt.invisible)
        {
            Add(all, ground, Edge(false), at, Dirt, flat: true);
            if (soil.state.Value == HoeDirt.watered)
                Add(all, ground, Edge(true), at, Damp, flat: true);
        }
        if (soil.crop is not { } crop || crop.DrawnCropTexture is not { } leaves)
            return;
        var corner = new Vector2(at.X, at.Y - 1f);
        Add(all, leaves, crop.sourceRect, corner, at.Y * 64f + 32f, crop.flip.Value);
        if (crop.tintColor.Value is { A: > 0 } dye && dye != Color.White && crop.currentPhase.Value == crop.phaseDays.Count - 1 && !crop.dead.Value)
            Add(all, leaves, crop.coloredSourceRect, corner, at.Y * 64f + 32.5f, crop.flip.Value, dye);
    }

    /// <summary>Which neighbors of a tile are like it: north 1, east 2, south 4, west 8.</summary>
    private static byte Sides(Vector2 at, Func<Vector2, bool> same) => (byte)Around.Sum(each => same(new Vector2(at.X + each.X, at.Y + each.Y)) ? each.Side : 0);

    private static void AddPath(GameLocation place, Flooring path, Vector2 at, List<Sprout> all)
    {
        if (path.GetData() is not { } data)
            return;
        byte sides = Sides(at, tile => !place.isTileOnMap(tile) || place.terrainFeatures.TryGetValue(tile, out TerrainFeature? near) && near is Flooring other && other.whichFloor.Value == path.whichFloor.Value);
        int index = data.ConnectType == FloorPathConnectType.Random ? Flooring.drawGuideList[path.whichView.Value % Flooring.drawGuideList.Count] : Flooring.drawGuide[sides];
        Point corner = path.GetTextureCorner();
        Add(all, path.GetTexture(), new Rectangle(corner.X + index * Tile % 256, corner.Y + index / Tile * Tile, Tile, Tile), at, Path, flat: true);
    }

    // ------------------------------------------------------------------ what somebody put
    private static void AddFence(Fence fence, Vector2 at, List<Sprout> all)
    {
        if (fence.fenceTexture?.Value is not { } wood || fence.GetData() == null)
            return;
        bool sound = fence.health.Value > 1f || fence.repairQueued.Value;
        // the game adds up its neighbors: 10 for the west, 100 for the east, 500 for the south and 1000 for the north
        int joined = fence.getDrawSum();
        int index = !sound ? 1 : fence.isGate.Value ? 17 : Fence.fenceDrawGuide.GetValueOrDefault(joined, 5);
        Dots.Sheet sheet = Dots.Of(wood);
        Rectangle PieceAt(int k) => new(k * Fence.fencePieceWidth % wood.Width, k * Fence.fencePieceWidth / wood.Width * Fence.fencePieceHeight, Fence.fencePieceWidth, Fence.fencePieceHeight);
        Rectangle from = PieceAt(index), seen = PieceAt(Fence.fenceDrawGuide.GetValueOrDefault(110, 7)), post = PieceAt(Fence.fenceDrawGuide.GetValueOrDefault(0, 5));
        if (!sheet.Has(from))
            return;
        Rails? rails = sound && joined > 0 && sheet.Has(seen) && sheet.Has(post) ? new Rails(seen, post, joined % 500 > 0, joined >= 1000, joined % 1000 >= 500) : null;
        all.Add(new Sprout(sheet, from, new Vector2(at.X, at.Y - 1f), at.Y * 64f + 32f, Rails: rails));
    }

    private static void AddObject(StardewValley.Object thing, Vector2 at, List<Sprout> all)
    {
        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(thing.QualifiedItemId);
        Texture2D sheet = data.GetTexture();
        bool big = thing.bigCraftable.Value;
        var corner = new Vector2(at.X, at.Y - (big ? 1f : 0f));
        if (thing is Chest { playerChest.Value: true } chest)
        {
            foreach ((int index, bool dyed) in Lids(chest))
                Add(all, sheet, data.GetSourceRect(0, index), corner, Line(at) - 24f, dye: dyed ? chest.playerChoiceColor.Value : null);
            return;
        }
        Rectangle from = data.GetSourceRect(big && thing.showNextIndex.Value ? 1 : 0, thing.ParentSheetIndex);
        Add(all, sheet, from, corner, big ? Line(at) - 24f : thing.isPassable() ? at.Y * 64f : Line(at) - 1f, !big && thing.flipped.Value, flat: !big && thing.isPassable());
    }

    /// <summary>A closed chest in pieces: the box, the lid and, when it is painted, its metal.</summary>
    private static (int Index, bool Dyed)[] Lids(Chest chest)
    {
        int lid = chest.startingLidFrame.Value;
        if (chest.playerChoiceColor.Value.Equals(Color.Black) || chest.QualifiedItemId is not ("(BC)130" or "(BC)232" or "(BC)BigChest" or "(BC)BigStoneChest"))
            return new[] { (chest.ParentSheetIndex, false), (lid, false) };
        (int box, int top, int trim) = chest.QualifiedItemId switch
        {
            "(BC)130" => (168, lid + 38, lid + 46),
            "(BC)BigChest" => (312, lid + 8, lid + 16),
            _ => (chest.ParentSheetIndex, lid, lid + 8)
        };
        return new[] { (box, true), (top, true), (trim, false) };
    }

    // ------------------------------------------------------------------ buildings
    public static List<House> Buildings(GameLocation place)
    {
        var all = new List<House>();
        foreach (Building building in place.buildings)
        {
            if (building.buildingType.Value == Ground.Strips.PostId)
                continue;                                       // it is drawn apart, with its cloud, and nobody runs into it
            if (building.buildingType.Value is Ground.Strips.BuildingId or Ground.Hangar.BuildingId)
            {
                bool isHangar = building.buildingType.Value == Ground.Hangar.BuildingId;
                if (building.daysOfConstructionLeft.Value <= 0 && !building.isMoving)
                    all.Add(new House(new(), building.tilesWide.Value * Tile, isHangar ? Craft.Fieldworks.HangarTall : Tile, building.tileX.Value, building.tileY.Value + building.tilesHigh.Value, building.tilesHigh.Value));
                continue;
            }
            Rectangle from = building.getSourceRect();
            Dots.Sheet sheet = Dots.Of(building.paintedTexture ?? building.texture.Value);
            if (building.isMoving || building.daysOfConstructionLeft.Value > 0 || !sheet.Has(from) || from.Width < 8)
                continue;
            uint dye = building.color == Color.White ? uint.MaxValue : building.color.PackedValue;
            var layers = new List<(Dots.Sheet, Rectangle, Point, uint)>();
            BuildingData? data = building.GetData();
            AddLayers(true);
            layers.Add((sheet, from, Point.Zero, dye));
            AddLayers(false);
            Vector2 off = data?.DrawOffset ?? Vector2.Zero;
            all.Add(new House(layers, from.Width, from.Height, building.tileX.Value + off.X / Tile, building.tileY.Value + building.tilesHigh.Value + off.Y / Tile, building.tilesHigh.Value));

            void AddLayers(bool behind)
            {
                foreach (BuildingDrawLayer layer in data?.DrawLayers ?? Enumerable.Empty<BuildingDrawLayer>())
                {
                    if (layer.DrawInBackground != behind || layer.OnlyDrawIfChestHasContents != null)
                        continue;
                    Dots.Sheet own = layer.Texture == null ? sheet : Dots.Of(Game1.content.Load<Texture2D>(layer.Texture));
                    Rectangle cut = building.ApplySourceRectOffsets(layer.GetSourceRect(0));
                    if (own.Has(cut))
                        layers.Add((own, cut, layer.DrawPosition.ToPoint(), dye));
                }
            }
        }
        return all;
    }
}
