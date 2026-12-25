using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Shirts;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// Tailor: a shirt cut from one of the game's own shirt shapes and painted by hand.
/// The game draws every shirt as 8 x 8 pixels, so that is the whole canvas: one cell is one pixel on the farmer.
/// </summary>
public sealed class TailorShirtTrade : ICraftTrade
{
    private const string ShirtSheet = "Characters/Farmer/shirts";
    private const int Side = 8;
    private const int SheetColumns = 16;          // shirts per row in the game's sheet (the right half holds the dye masks)
    private const int Views = 4;                  // front, right, left, back
    private const int OutWidth = 256;             // same layout as the game's sheet, so every reader of shirt pixels stays in bounds
    private const int OutHeight = Side * Views;

    /// <summary>The game's shirts used as cutting patterns.</summary>
    /// New ones are only ever added at the end: the number of a mold is written inside every finished piece.
    private static readonly int[] MoldSprites = { 0, 1, 2, 4, 9, 16, 26, 41, 19, 38, 159, 209, 48, 10, 123, 28 };

    private readonly IModHelper _helper;
    private Color[]? _sheet;
    private int _sheetWidth;

    public TailorShirtTrade(IModHelper helper)
    {
        _helper = helper;
    }

    public string Key => "shirt";
    public char IdLetter => 'S';
    public string Qualifier => "(S)";
    public string DataAsset => "Data/Shirts";
    public int Width => Side;
    public int Height => Side;
    public int MoldCount => MoldSprites.Length;
    public string MaterialId => "(O)428";         // cloth

    public Rectangle[] PreviewViews { get; } =
    {
        new(0, 0, Side, Side), new(0, Side, Side, Side), new(0, Side * 2, Side, Side), new(0, Side * 3, Side, Side),
    };

    public Color[] GetMold(int mold) => ReadView(mold, 0);

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        asset.AsDictionary<string, ShirtData>().Data[itemId] = new ShirtData
        {
            Name = itemId,
            DisplayName = CraftTags.Name(Key, record, design),
            Description = CraftTags.Description(record, design, "crafts.signed", "crafts.unsigned"),
            Price = CraftTags.DataPrice(120, design),
            Texture = textureAsset,
            SpriteIndex = 0,
            CanBeDyed = false,
            HasSleeves = true,
            CanChooseDuringCharacterCustomization = false,
        };
    }

    public Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = OutWidth;
        height = OutHeight;
        Color[] pixels = new Color[OutWidth * OutHeight];
        for (int view = 0; view < Views; view++)
        {
            Color[] cut = ReadView(design.Mold, view);
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    Color cloth = cut[y * Side + x];
                    if (cloth.A == 0)
                        continue;

                    // The painter works on the front. The back repeats it; the left side is its mirror.
                    int sx = view == 2 ? Side - 1 - x : x;
                    byte paint = design.Cells[y * Side + sx];
                    pixels[(view * Side + y) * OutWidth + x] = paint == 0 ? cloth : CraftPaint.Shade(design.Dyes[paint], cloth);
                }
            }
        }

        return pixels;
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        if (item is Clothing clothing)
            reflection.GetMethod(clothing, "LoadData").Invoke(false, true);
    }

    private Color[] ReadView(int mold, int view)
    {
        if (_sheet == null)
        {
            Texture2D sheet = _helper.GameContent.Load<Texture2D>(ShirtSheet);
            _sheet = new Color[sheet.Width * sheet.Height];
            sheet.GetData(_sheet);
            _sheetWidth = sheet.Width;
        }

        int sprite = MoldSprites[Math.Clamp(mold, 0, MoldSprites.Length - 1)];
        int x0 = sprite % SheetColumns * Side;
        int y0 = sprite / SheetColumns * OutHeight + view * Side;
        Color[] cut = new Color[Side * Side];
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                int i = (y0 + y) * _sheetWidth + x0 + x;
                if (i < _sheet.Length)
                    cut[y * Side + x] = _sheet[i];
            }
        }

        return cut;
    }
}
