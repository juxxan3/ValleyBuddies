using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Objects;
using ValleyBuddies.Systems.Crafts;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>A shirt, opened on the table: its 8 x 8 seen from the front, the right, behind and the left.</summary>
internal sealed record ShirtCut(Color[][] Views, bool HasSleeves);

/// <summary>
/// Trousers or a skirt, for the four sides and the four steps of a walk, 16 x 32 each. When they were made at our own
/// table, the brush gives the paint of any point counted from the waist, for legs longer or shorter than the farmer's.
/// </summary>
internal sealed record PantsCut(Color[][] Pictures, Func<int, int, Color?>? Brush)
{
    internal Color[] Of(int side, int step) => Pictures[side * 4 + step];
}

/// <summary>A hat, 20 x 20, from the four sides, and where each side is in its own sheet.</summary>
internal sealed record HatCut(Color[][] Views, Texture2D Sheet, Rectangle[] Sources, bool KeepsHair);

/// <summary>What somebody has on, ready to be painted.</summary>
internal sealed record Outfit(HatCut? Hat, ShirtCut? Shirt, PantsCut? Pants, Color[]? Boots)
{
    internal bool IsBare => Hat == null && Shirt == null && Pants == null && Boots == null;
}

/// <summary>Reads the pictures of any garment: made at our tables, bought, found or brought by another mod.</summary>
internal static class Garments
{
    /// <summary>The picture of the farmer that goes with each step of a villager: front, right, behind, and the right one turned over.</summary>
    internal static readonly int[][] Steps = { new[] { 0, 1, 0, 2 }, new[] { 6, 7, 6, 8 }, new[] { 12, 13, 12, 14 }, new[] { 6, 7, 6, 8 } };

    /// <summary>The game keeps front, right, left, behind; a villager's sheet goes front, right, behind, left.</summary>
    private static readonly int[] ByVillager = { 0, 1, 3, 2 };

    /// <summary>The slot a garment goes to, or nothing when it cannot be worn.</summary>
    internal static WearSlot? SlotOf(Item? item) => item switch
    {
        Hat => WearSlot.Hat,
        Boots => WearSlot.Boots,
        Clothing clothing when clothing.clothesType.Value == Clothing.ClothesType.SHIRT => WearSlot.Shirt,
        Clothing clothing when clothing.clothesType.Value == Clothing.ClothesType.PANTS => WearSlot.Pants,
        _ => null,
    };

    internal static Outfit Cut(IModHelper helper, Item? hat, Item? shirt, Item? pants, Item? boots)
        => new(CutHat(hat as Hat), CutShirt(shirt as Clothing), CutPants(pants as Clothing), CutBoots(helper, boots as Boots));

    private static ShirtCut? CutShirt(Clothing? shirt)
    {
        if (shirt == null || Sheet(shirt, out int index) is not { } sheet)
            return null;
        Color dye = shirt.isPrismatic.Value ? Utility.GetPrismaticColor() : Utility.MakeCompletelyOpaque(shirt.clothesColor.Value);
        int x = index * 8 % 128, y = index * 8 / 128 * 32;
        Color[][] views = new Color[4][];
        for (int side = 0; side < 4; side++)
        {
            int row = y + ByVillager[side] * 8;
            views[side] = Read(sheet, new Rectangle(x, row, 8, 8));
            // the right half of the game's sheet holds what takes the dye
            Color[] over = Read(sheet, new Rectangle(x + 128, row, 8, 8));
            for (int i = 0; i < over.Length; i++)
            {
                if (over[i].A > 0)
                    views[side][i] = Utility.MultiplyColor(over[i], dye);
            }
        }

        bool hasSleeves = !Game1.shirtData.TryGetValue(shirt.ItemId, out var data) || data.HasSleeves;
        return new ShirtCut(views, hasSleeves);
    }

    private static PantsCut? CutPants(Clothing? pants)
    {
        if (pants == null || Sheet(pants, out int index) is not { } sheet)
            return null;
        Color dye = pants.isPrismatic.Value ? Utility.GetPrismaticColor() : Utility.MakeCompletelyOpaque(pants.clothesColor.Value);
        int left = index % 10 * 192, top = index / 10 * 688;
        Color[][] pictures = new Color[16][];
        for (int side = 0; side < 4; side++)
        {
            for (int step = 0; step < 4; step++)
            {
                int frame = Steps[side][step];
                Color[] picture = Read(sheet, new Rectangle(left + frame % 6 * 16, top + frame / 6 * 32, 16, 32));
                for (int i = 0; i < picture.Length; i++)
                {
                    if (picture[i].A > 0)
                        picture[i] = Utility.MultiplyColor(picture[i], dye);
                }

                pictures[side * 4 + step] = side == 3 ? Turn(picture, 16) : picture;
            }
        }

        Func<int, int, Color?>? brush = null;
        if (CraftsModule.Registry is { } registry && registry.TryRead(pants.ItemId, out ICraftTrade trade, out CraftDesign design, out _) && trade is TailorPantsTrade tailor)
            brush = tailor.Brush(design);
        return new PantsCut(pictures, brush);
    }

    private static HatCut? CutHat(Hat? hat)
    {
        if (hat == null || Sheet(hat, out int index) is not { } sheet)
            return null;
        int x = 20 * index % sheet.Width, y = 20 * index / sheet.Width * 80;
        Color[][] views = new Color[4][];
        Rectangle[] sources = new Rectangle[4];
        for (int side = 0; side < 4; side++)
        {
            sources[side] = new Rectangle(x, y + ByVillager[side] * 20, 20, 20);
            views[side] = Read(sheet, sources[side]);
        }

        return new HatCut(views, sheet, sources, hat.hairDrawType.Value == (int)Hat.HairDrawType.DrawFullHair);
    }

    /// <summary>The four tones of a shoe, from dark to light, the way the game reads them.</summary>
    private static Color[]? CutBoots(IModHelper helper, Boots? boots)
    {
        if (boots == null)
            return null;
        string asset = "Characters/Farmer/shoeColors", place = boots.GetBootsColorString();
        int colon = place.LastIndexOf(':');
        if (colon > -1)
        {
            asset = place[..colon];
            place = place[(colon + 1)..];
        }

        if (!int.TryParse(place, out int row))
            row = 12;
        Texture2D sheet = helper.GameContent.Load<Texture2D>(asset);
        Color[] tones = Read(sheet, new Rectangle(0, Math.Clamp(row, 0, sheet.Height - 1), 4, 1));
        return Array.TrueForAll(tones, t => t.A > 0) ? tones : null;
    }

    private static Texture2D? Sheet(Item item, out int index)
    {
        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId);
        index = item is Clothing clothing ? clothing.indexInTileSheet.Value : data.SpriteIndex;
        return data.IsErrorItem ? null : data.GetTexture();
    }

    /// <summary>A copy of one piece of a texture; what falls outside stays transparent.</summary>
    internal static Color[] Read(Texture2D sheet, Rectangle area)
    {
        Color[] pixels = new Color[area.Width * area.Height];
        Rectangle inside = Rectangle.Intersect(area, new Rectangle(0, 0, sheet.Width, sheet.Height));
        if (inside.Width <= 0 || inside.Height <= 0)
            return pixels;
        if (inside == area)
        {
            sheet.GetData(0, area, pixels, 0, pixels.Length);
            return pixels;
        }

        Color[] part = new Color[inside.Width * inside.Height];
        sheet.GetData(0, inside, part, 0, part.Length);
        for (int y = 0; y < inside.Height; y++)
            Array.Copy(part, y * inside.Width, pixels, (inside.Y - area.Y + y) * area.Width + inside.X - area.X, inside.Width);
        return pixels;
    }

    private static Color[] Turn(Color[] picture, int width)
    {
        Color[] turned = new Color[picture.Length];
        for (int i = 0; i < picture.Length; i++)
            turned[i / width * width + width - 1 - i % width] = picture[i];
        return turned;
    }
}

/// <summary>Where a garment goes on somebody.</summary>
internal enum WearSlot { Hat, Shirt, Pants, Boots }
