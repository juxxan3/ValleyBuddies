using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Objects;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>Small objects of 16 x 16 drawn by this mod and painted by the player. The shapes live in <see cref="CraftMolds"/>.</summary>
public abstract class PaintedObjectTrade : ICraftTrade
{
    private const int Side = 16;

    public abstract string Key { get; }
    public abstract char IdLetter { get; }
    public abstract string MaterialId { get; }
    protected abstract Color[][] Molds { get; }

    public string Qualifier => "(O)";
    public string DataAsset => "Data/Objects";
    public int Width => Side;
    public int Height => Side;
    public int MoldCount => Molds.Length;
    public Rectangle[] PreviewViews { get; } = { new(0, 0, Side, Side) };

    public Color[] GetMold(int mold) => (Color[])Molds[Math.Clamp(mold, 0, Molds.Length - 1)].Clone();

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        var entry = new ObjectData
        {
            Name = itemId,
            DisplayName = CraftTags.Name(Key, record, design),
            Description = CraftTags.Description(record, design),
            Texture = textureAsset,
            SpriteIndex = 0,
            ExcludeFromRandomSale = true,
            ExcludeFromFishingCollection = true,
            ExcludeFromShippingCollection = true,
        };
        Describe(entry);
        entry.Price = CraftTags.DataPrice(entry.Price, design);
        asset.AsDictionary<string, ObjectData>().Data[itemId] = entry;
    }

    /// <summary>What kind of object this is for the game.</summary>
    protected abstract void Describe(ObjectData entry);

    public virtual Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = Side;
        height = Side;
        return CraftArt.PaintOver(Molds[Math.Clamp(design.Mold, 0, Molds.Length - 1)], design);
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        // Objects read their data every time it is needed.
    }
}

/// <summary>Jeweller: a ring to wear. It is an ornament: it gives no bonus, so trading it can never unbalance a game.</summary>
public sealed class JewelerRingTrade : PaintedObjectTrade
{
    public override string Key => "ring";
    public override char IdLetter => 'G';
    public override string MaterialId => "(O)336";   // gold bar
    protected override Color[][] Molds => CraftMolds.Rings;

    protected override void Describe(ObjectData entry)
    {
        entry.Type = "Ring";
        entry.Category = StardewValley.Object.ringCategory;
        entry.Price = 200;
        entry.ContextTags = new List<string> { "item_type_ring" };
    }
}

/// <summary>Baker: a decorated sweet that can be eaten or given away.</summary>
public sealed class BakerTreatTrade : PaintedObjectTrade
{
    public override string Key => "treat";
    public override char IdLetter => 'C';
    public override string MaterialId => "(O)246";   // wheat flour
    protected override Color[][] Molds => CraftMolds.Treats;

    protected override void Describe(ObjectData entry)
    {
        entry.Type = "Cooking";
        entry.Category = StardewValley.Object.CookingCategory;
        entry.Price = 150;
        entry.Edibility = 40;
    }
}

/// <summary>Shapes drawn by this mod, row by row.</summary>
public static class CraftMolds
{
    private const string Gold = "o5a3a08 d8c5a10 gd89c20 lf8d858 Wffffff Mdce4f0 Da8b8cc";
    private const string Silver = "o3c4450 d68748a g98a8c0 lc8d4e4 Wffffff Mdce4f0 Da8b8cc";

    private static readonly string[] Band =
    {
        "................",
        "................",
        "................",
        "................",
        ".....oooooo.....",
        "...oollllllloo..",
        "..olggddddgglo..",
        ".olgdo....odglo.",
        ".ogdo......odgo.",
        ".ogdo......odgo.",
        ".ogdo......odgo.",
        ".odgdo....odgdo.",
        "..oddgddddgddo..",
        "...ooddddddoo...",
        ".....oooooo.....",
        "................",
    };

    private static readonly string[] RoundGem =
    {
        "................",
        "......oooo......",
        ".....oWWWWo.....",
        "....oWWMMMMo....",
        "....oMMMMMDo....",
        ".....oMMDDo.....",
        "...oolooooloo...",
        "..olggddddgglo..",
        ".olgdo....odglo.",
        ".ogdo......odgo.",
        ".ogdo......odgo.",
        ".odgdo....odgdo.",
        "..oddgddddgddo..",
        "...ooddddddoo...",
        ".....oooooo.....",
        "................",
    };

    private static readonly string[] SquareGem =
    {
        "................",
        ".....oooooo.....",
        ".....oWWWMo.....",
        ".....oWMMMo.....",
        ".....oMMMDo.....",
        ".....oMDDDo.....",
        "...oooooooooo...",
        "..olggddddgglo..",
        ".olgdo....odglo.",
        ".ogdo......odgo.",
        ".ogdo......odgo.",
        ".odgdo....odgdo.",
        "..oddgddddgddo..",
        "...ooddddddoo...",
        ".....oooooo.....",
        "................",
    };

    private const string Copper = "o4a2414 d9c5030 gc87848 le8a878 Wffffff Mdce4f0 Da8b8cc";
    private const string Iridium = "o2c1c44 d5c3c94 g8460c0 lb898e8 Wffffff Mdce4f0 Da8b8cc";

    private static readonly string[] HeartGem =
    {
        ".....oo..oo.....",
        "....oWMooMMo....",
        "....oMMMMMDo....",
        ".....oMMMDo.....",
        "......oMDo......",
        ".......oo.......",
        "...oolooooloo...",
        "..olggddddgglo..",
        ".olgdo....odglo.",
        ".ogdo......odgo.",
        ".ogdo......odgo.",
        ".odgdo....odgdo.",
        "..oddgddddgddo..",
        "...ooddddddoo...",
        ".....oooooo.....",
        "................",
    };

    private static readonly string[] TwinGems =
    {
        "................",
        "................",
        "....ooo..ooo....",
        "...oWMMooWMMo...",
        "...oMMDooMMDo...",
        "....ooo..ooo....",
        "...oolooooloo...",
        "..olggddddgglo..",
        ".olgdo....odglo.",
        ".ogdo......odgo.",
        ".ogdo......odgo.",
        ".odgdo....odgdo.",
        "..oddgddddgddo..",
        "...ooddddddoo...",
        ".....oooooo.....",
        "................",
    };

    /// <summary>New shapes are only ever added at the end: the number of a mold is written inside every finished piece.</summary>
    public static readonly Color[][] Rings =
    {
        CraftArt.FromRows(16, 16, Gold, Band),
        CraftArt.FromRows(16, 16, Silver, Band),
        CraftArt.FromRows(16, 16, Gold, RoundGem),
        CraftArt.FromRows(16, 16, Silver, SquareGem),
        CraftArt.FromRows(16, 16, Copper, Band),
        CraftArt.FromRows(16, 16, Silver, RoundGem),
        CraftArt.FromRows(16, 16, Gold, HeartGem),
        CraftArt.FromRows(16, 16, Gold, SquareGem),
        CraftArt.FromRows(16, 16, Silver, TwinGems),
        CraftArt.FromRows(16, 16, Iridium, Band),
        CraftArt.FromRows(16, 16, Silver, HeartGem),
        CraftArt.FromRows(16, 16, Iridium, TwinGems),
    };

    public static readonly Color[][] Treats =
    {
        CraftArt.FromRows(16, 16, "o5a3018 wfff4e0 Wffffff bd8a060 cf8e8c8 rc02030 Rf06070 pd0d8e8",
            "................",
            ".......rr.......",
            "......rRRr......",
            "...oooorroooo...",
            "..owwwwwwwwwwo..",
            ".owWWwwwwwwWWwo.",
            ".owwwwwwwwwwwwo.",
            ".owwowwwowwwowo.",
            ".obbobbbobbbobo.",
            ".obbbbbbbbbbbbo.",
            ".occcccccccccco.",
            ".obbbbbbbbbbbbo.",
            ".obbbbbbbbbbbbo.",
            "..oooooooooooo..",
            ".pppppppppppppp.",
            "..pppppppppppp.."),
        CraftArt.FromRows(16, 16, "o5a3410 lf0c878 cd09840 bc88838 da86828",
            "................",
            "................",
            "................",
            "....oooooooo....",
            "..oollcllcllloo.",
            ".olclllcllcllco.",
            ".occlclllclllco.",
            "olllclcllclcllco",
            "olclllclcllcllco",
            "occccccccccccccd",
            ".odbbbbbbbbbbdo.",
            ".odbbbbbbbbbbdo.",
            "..oddddddddddo..",
            "...oooooooooo...",
            "................",
            "................"),
        CraftArt.FromRows(16, 16, "o5a3410 le8b868 bc89040 k5a2c14",
            "................",
            "................",
            ".....oooooo.....",
            "...oollllllloo..",
            "..olllkllllllo..",
            ".olllllllkkllbo.",
            ".ollkklllkklllo.",
            ".ollkkllllllllo.",
            ".olllllllllkllo.",
            ".obllllkklllllo.",
            ".obbllllkllllbo.",
            "..obblllllllbo..",
            "...oobbbbbboo...",
            ".....oooooo.....",
            "................",
            "................"),
        CraftArt.FromRows(16, 16, "o5a3410 lf0b860 be09840 wfff0c8 cf8e4b0",
            "................",
            "................",
            "................",
            "....oooooooo....",
            "..oolllllllloo..",
            ".ollwlllwlllwlo.",
            ".olllllllllllbo.",
            "olllwlllwlllwlbo",
            "ollllllllllllbbo",
            "obllllllllllbbbo",
            "obbbbbbbbbbbbbbo",
            ".occcccccccccco.",
            ".occcccccccccco.",
            "..oooooooooooo..",
            "................",
            "................"),
        // cupcake
        CraftArt.FromRows(16, 16, "o5a3018 ff8b0c8 Fe080a0 Wffffff rc02030 cd8a060 Cb07838",
            "................",
            ".......rr.......",
            "......orro......",
            ".....offffo.....",
            "....offWfffo....",
            "...offfffffFo...",
            "..offWfffffFFo..",
            "..offfffffFFFo..",
            "..oFFFFFFFFFFo..",
            "..occCccCccCco..",
            "...ocCccCccCo...",
            "...ocCccCccCo...",
            "...ocCccCccCo...",
            "....oooooooo....",
            "................",
            "................"),
        // glazed ring
        CraftArt.FromRows(16, 16, "o5a3018 dd89850 Db07030 gf080b0 Gf8b8d0 sffffff",
            "................",
            "................",
            "................",
            "....oooooooo....",
            "..ooggGGgggsoo..",
            ".oggsggggggggso.",
            ".ogggggoooggggo.",
            "oggGggo..oggsggo",
            "ogggggo..oggggdo",
            "odggggoooogggddo",
            ".oddggggggggddo.",
            ".oDddddddddddDo.",
            "..ooDDDDDDDDoo..",
            "....oooooooo....",
            "................",
            "................"),
        // lollipop
        CraftArt.FromRows(16, 16, "o5a3018 re04050 Rf890a0 wffffff se8e0d0",
            "................",
            ".....oooooo.....",
            "...oorrwwrroo...",
            "..orrwwrrrwwro..",
            "..orwrrRRrrwro..",
            ".orwrrRwwRrrwro.",
            ".orwrRwrrwRrwro.",
            ".orwrRwrrwRrwro.",
            ".orwrrRwwRrrwro.",
            "..orwrrRRrrwro..",
            "..orrwwrrrwwro..",
            "...oorrwwrroo...",
            ".....ooosoo.....",
            ".......oso......",
            ".......oso......",
            ".......oso......"),
        // ice cream cone
        CraftArt.FromRows(16, 16, "o5a3018 vf8e8c0 Ve0c890 Wffffff cd8a050 Cb88030",
            "................",
            "......oooo......",
            "....oovvvvoo....",
            "...ovvWvvvvVo...",
            "...ovWvvvvvVo...",
            "..ovvvvvvvvVVo..",
            "..ovvvvvvvVVVo..",
            "..oVvVVvVVvVVo..",
            "...occCccCcco...",
            "...ocCccCccCo...",
            "....ocCccCco....",
            "....oCccCcco....",
            ".....ocCcco.....",
            ".....oCcco......",
            "......occo......",
            ".......oo......."),
        // bread loaf
        CraftArt.FromRows(16, 16, "o5a3410 le8b868 bc89040 da06828 wf8e0a8",
            "................",
            "................",
            "................",
            "................",
            "...oooooooooo...",
            "..ollwllwllwlo..",
            ".ollwllwllwlllo.",
            ".olllllllllllbo.",
            ".olllllllllllbo.",
            ".obllllllllllbo.",
            ".obbbbbbbbbbbbo.",
            ".oddddddddddddo.",
            "..oooooooooooo..",
            "................",
            "................",
            "................"),
        // wrapped candy
        CraftArt.FromRows(16, 16, "o5a3018 pf070a0 Pf8a8c8 wffffff",
            "................",
            "................",
            "................",
            "................",
            "o....oooooo....o",
            "oo..oPPwppwo..oo",
            "opoopPwppwppoopo",
            "oppopwppwppwoppo",
            "oppoppwppwppoppo",
            "opoopwppwppwoopo",
            "oo..oppwppwo..oo",
            "o....oooooo....o",
            "................",
            "................",
            "................",
            "................"),
    };
}
