using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Pants;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// Tailor, second table: trousers, shorts, skirts and dresses. The game animates them frame by frame, so the player does not
/// paint the garment itself: they paint a small print of 8 x 8 that repeats over the whole cut, in every frame.
/// </summary>
/// <remarks>
/// Two ways to work a cut. The print: 8 x 8 that repeats. Made to measure: the same 8 x 8 cells laid over the garment as
/// it is worn, two pixels wide and one pixel tall each, from the waist down: a belt, a hem, a stripe down the side, a
/// patch on one knee. Both ways use the same design size, so a made-to-measure piece travels like any other.
/// </remarks>
public sealed class TailorPantsTrade : ICraftTrade, ICraftTwoWays
{
    /// <summary>Where the garment starts in each 16 x 32 frame of the farmer (the waist), and in its 16 x 16 icon.</summary>
    private const int WaistRow = 22, FrameHeight = 32, IconTop = 672;
    private const string Sheet = "Characters/Farmer/pants";
    private const int BlockWidth = 192, BlockHeight = 688, PerRow = 10, Side = 8;

    /// <summary>The game's cuts used as patterns: trousers, shorts, dress, skirt, pleated skirt, tight, baggy, simple dress.</summary>
    private static readonly int[] MoldSprites = { 0, 1, 2, 3, 4, 9, 10, 11, 12, 13, 14, 15, 5, 6, 7, 8 };   // new ones go at the end

    private readonly IModHelper _helper;

    public TailorPantsTrade(IModHelper helper)
    {
        _helper = helper;
    }

    public string Key => "pants";
    public char IdLetter => 'P';
    public string Qualifier => "(P)";
    public string DataAsset => "Data/Pants";
    public int Width => Side;
    public int Height => Side;
    public int MoldCount => MoldSprites.Length * 2;
    public int Cuts => MoldSprites.Length;
    public string MaterialId => "(O)428";         // cloth

    /// <summary>The swatch (what the painter works on), then the garment as worn from the front and from the back.</summary>
    public Rectangle[] PreviewViews { get; } = { new(0, BlockHeight, Side, Side), new(0, 16, 16, 16), new(0, 80, 16, 16) };

    private bool ToMeasure(int mold) => mold >= Cuts;

    private Rectangle CutBlock(int mold)
    {
        int sprite = MoldSprites[Math.Clamp(mold, 0, MoldCount - 1) % Cuts];
        return new Rectangle(sprite % PerRow * BlockWidth, sprite / PerRow * BlockHeight, BlockWidth, BlockHeight);
    }

    public Color[] GetMold(int mold)
    {
        Color[] cloth = new Color[Side * Side];
        Color[]? front = null;
        if (ToMeasure(mold))
        {
            Rectangle block = CutBlock(mold);
            front = CraftArt.ReadRegion(_helper, Sheet, new Rectangle(block.X, block.Y + WaistRow, 16, Side));
        }

        for (int i = 0; i < cloth.Length; i++)
        {
            bool light = (i % Side + i / Side) % 2 == 0;
            // made to measure: the cut itself shows on the table, pale where the cloth is and darker around it. Every
            // cell can be painted, because a leg in mid-step reaches where the standing garment does not.
            bool onCut = front == null || front[i / Side * 16 + i % Side * 2].A > 0 || front[i / Side * 16 + i % Side * 2 + 1].A > 0;
            cloth[i] = onCut
                ? (light ? new Color(236, 228, 210) : new Color(228, 219, 199))
                : (light ? new Color(186, 172, 146) : new Color(176, 162, 136));
        }

        return cloth;
    }

    /// <summary>
    /// Made to measure: cells left unpainted take the paint of the nearest painted cell of their row, then of the nearest
    /// painted row, so a stride or a swirl of the skirt never shows bare cloth beside a painted leg.
    /// </summary>
    private static byte[] Spread(byte[] cells)
    {
        byte[] full = new byte[Side * Side];
        bool[] has = new bool[Side];
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                byte paint = cells[y * Side + x];
                for (int d = 1; paint == 0 && d < Side; d++)
                {
                    if (x - d >= 0 && cells[y * Side + x - d] != 0)
                        paint = cells[y * Side + x - d];
                    else if (x + d < Side && cells[y * Side + x + d] != 0)
                        paint = cells[y * Side + x + d];
                }

                full[y * Side + x] = paint;
                has[y] |= paint != 0;
            }
        }

        for (int y = 0; y < Side; y++)
        {
            if (has[y])
                continue;
            for (int d = 1; d < Side; d++)
            {
                int from = y - d >= 0 && has[y - d] ? y - d : y + d < Side && has[y + d] ? y + d : -1;
                if (from < 0)
                    continue;
                Array.Copy(full, from * Side, full, y * Side, Side);
                break;
            }
        }

        return full;
    }

    /// <summary>
    /// The paint at any point of the garment as it is worn, counted from the left and from the waist down: for dressing
    /// somebody whose legs are longer or shorter than the farmer's without stretching the print.
    /// </summary>
    public Func<int, int, Color?> Brush(CraftDesign design)
    {
        byte[]? measured = ToMeasure(design.Mold) ? Spread(design.Cells) : null;
        return (across, down) =>
        {
            byte paint = measured != null
                ? measured[Math.Clamp(down, 0, Side - 1) * Side + Math.Clamp(across, 0, 15) / 2]
                : design.Cells[(Math.Max(0, down) + WaistRow) % Side * Side + Math.Clamp(across, 0, 15) % Side];
            return paint == 0 ? null : design.Dyes[paint];
        };
    }

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        asset.AsDictionary<string, PantsData>().Data[itemId] = new PantsData
        {
            Name = itemId,
            DisplayName = CraftTags.Name(Key, record, design),
            Description = CraftTags.Description(record, design),
            Price = CraftTags.DataPrice(120, design),
            Texture = textureAsset,
            SpriteIndex = 0,
            DefaultColor = "255 255 255",
            CanBeDyed = false,
            CanChooseDuringCharacterCustomization = false,
        };
    }

    /// <summary>
    /// The little picture of the bag keeps its dark outline, which is also what tells one leg from the other, and more of
    /// its shading: with the soft paint of the garment that is worn it was only a patch of color.
    /// </summary>
    private static Color InTheBag(Color paint, Color cloth)
    {
        float light = (cloth.R * .3f + cloth.G * .59f + cloth.B * .11f) / 255f, k = light < .32f ? .26f : .58f + .42f * light;
        return new Color((int)(paint.R * k), (int)(paint.G * k), (int)(paint.B * k + (light < .32f ? 14f : 0f)), 255);
    }

    public Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = BlockWidth;
        height = BlockHeight + Side;
        Color[] cut = CraftArt.ReadRegion(_helper, Sheet, CutBlock(design.Mold));
        byte[]? measured = ToMeasure(design.Mold) ? Spread(design.Cells) : null;
        Color[] pixels = new Color[width * height];
        for (int y = 0; y < BlockHeight; y++)
        {
            // made to measure: one cell is two pixels wide; rows run one by one from the waist (the icon is twice as tall)
            int row = y >= IconTop ? (y - IconTop) / 2 : Math.Clamp(y % FrameHeight - WaistRow, 0, Side - 1);
            for (int x = 0; x < BlockWidth; x++)
            {
                Color cloth = cut[y * BlockWidth + x];
                if (cloth.A == 0)
                    continue;
                byte paint = measured != null ? measured[row * Side + x % 16 / 2] : design.Cells[y % Side * Side + x % Side];
                pixels[y * width + x] = paint == 0 ? cloth : y >= IconTop ? InTheBag(design.Dyes[paint], cloth) : CraftPaint.Shade(design.Dyes[paint], cloth);
            }
        }

        Color[] swatch = CraftArt.PaintOver(GetMold(design.Mold), design);
        for (int i = 0; i < swatch.Length; i++)
            pixels[(BlockHeight + i / Side) * width + i % Side] = swatch[i];
        return pixels;
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        if (item is Clothing clothing)
            reflection.GetMethod(clothing, "LoadData").Invoke(false, true);
    }
}

/// <summary>Hatter: one of the game's hat shapes, painted by hand. A hat is 20 x 20; the sides and the back follow the front.</summary>
public sealed class HatterTrade : ICraftTrade
{
    private const string Sheet = "Characters/Farmer/hats";
    private const int Side = 20, Views = 4, PerRow = 12;

    /// <summary>Cowboy, bowler, top hat, sombrero, straw hat, bow, sailor cap, beanie.</summary>
    /// Then: official cap, santa hat, mushroom cap, chef hat, flat topped hat, witch hat, white cowboy hat, wide hat. New ones go at the end.
    private static readonly int[] MoldSprites = { 0, 1, 2, 3, 4, 14, 17, 20, 5, 25, 42, 61, 63, 70, 73, 47 };

    private readonly IModHelper _helper;

    public HatterTrade(IModHelper helper)
    {
        _helper = helper;
    }

    public string Key => "hat";
    public char IdLetter => 'H';
    public string Qualifier => "(H)";
    public string DataAsset => "Data/hats";
    public int Width => Side;
    public int Height => Side;
    public int MoldCount => MoldSprites.Length;
    public string MaterialId => "(O)440";         // wool

    public Rectangle[] PreviewViews { get; } =
    {
        new(0, 0, Side, Side), new(0, Side, Side, Side), new(0, Side * 2, Side, Side), new(0, Side * 3, Side, Side),
    };

    public Color[] GetMold(int mold) => ReadView(mold, 0);

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        IDictionary<string, string> data = asset.AsDictionary<string, string>().Data;
        // The shape decides how the hair sits under the hat: copy that from the game's own hat.
        string hair = "false/true";
        if (data.TryGetValue(MoldSprites[Math.Clamp(design.Mold, 0, MoldSprites.Length - 1)].ToString(), out string? source))
        {
            string[] fields = source.Split('/');
            if (fields.Length > 3)
                hair = $"{fields[2]}/{fields[3]}";
        }

        string name = CraftTags.Name(Key, record, design);
        string description = CraftTags.Description(record, design);
        // The fields are split at every slash: the texture name travels with backslashes.
        data[itemId] = $"{itemId}/{description.Replace('/', ' ')}/{hair}//{name.Replace('/', ' ')}/0/{textureAsset.Replace('/', '\\')}";
    }

    public Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = Side;
        height = Side * Views;
        Color[] pixels = new Color[width * height];
        for (int view = 0; view < Views; view++)
        {
            Color[] cut = ReadView(design.Mold, view);
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    Color felt = cut[y * Side + x];
                    if (felt.A == 0)
                        continue;
                    // Rows of the sheet: front, right, left, back. The left side is the mirror of the painted front.
                    int sx = view == 2 ? Side - 1 - x : x;
                    byte paint = design.Cells[y * Side + sx];
                    pixels[(view * Side + y) * width + x] = paint == 0 ? felt : CraftPaint.Shade(design.Dyes[paint], felt);
                }
            }
        }

        return pixels;
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        // A hat reads its data every time it is drawn.
    }

    private Color[] ReadView(int mold, int view)
    {
        int sprite = MoldSprites[Math.Clamp(mold, 0, MoldSprites.Length - 1)];
        return CraftArt.ReadRegion(_helper, Sheet, new Rectangle(sprite % PerRow * Side, sprite / PerRow * Side * Views + view * Side, Side, Side));
    }
}

/// <summary>
/// Cobbler: boots painted on their own picture. On the farmer a shoe is only four tones, so those come from the paint
/// used the most, from dark to light.
/// </summary>
public sealed class CobblerBootsTrade : ICraftTrade, ICraftSecondTexture
{
    private const string Sheet = "Maps/springobjects";
    private const int Side = 16, PerRow = 24;

    /// <summary>Sneakers, rubber boots, leather boots, work boots.</summary>
    /// Then: combat, tundra, thermal, dark, firewalker, genie, space and cowboy boots. New ones go at the end.
    private static readonly int[] MoldSprites = { 504, 505, 506, 507, 508, 509, 510, 511, 512, 513, 514, 515 };

    private readonly IModHelper _helper;

    public CobblerBootsTrade(IModHelper helper)
    {
        _helper = helper;
    }

    public string Key => "boots";
    public char IdLetter => 'B';
    public string Qualifier => "(B)";
    public string DataAsset => "Data/Boots";
    public int Width => Side;
    public int Height => Side;
    public int MoldCount => MoldSprites.Length;
    public string MaterialId => "(O)428";         // cloth

    public Rectangle[] PreviewViews { get; } = { new(0, 0, Side, Side) };

    public Color[] GetMold(int mold)
    {
        int sprite = MoldSprites[Math.Clamp(mold, 0, MoldSprites.Length - 1)];
        return CraftArt.ReadRegion(_helper, Sheet, new Rectangle(sprite % PerRow * Side, sprite / PerRow * Side, Side, Side));
    }

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        string name = CraftTags.Name(Key, record, design);
        string description = CraftTags.Description(record, design);
        // name / description / price / defense / immunity / colour row / display name / colour texture / sprite / texture
        // The fields are split at every slash: the texture names travel with backslashes.
        string texture = textureAsset.Replace('/', '\\');
        asset.AsDictionary<string, string>().Data[itemId] =
            $"{itemId}/{description.Replace('/', ' ')}/{CraftTags.DataPrice(100, design)}/1/1/0/{name.Replace('/', ' ')}/{texture}{CraftArt.SecondSuffix}/0/{texture}";
    }

    public Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = Side;
        height = Side;
        return CraftArt.PaintOver(GetMold(design.Mold), design);
    }

    /// <summary>One row of four tones, dark to light: the shoe as the game paints it on the farmer.</summary>
    public Color[] BuildSecond(CraftDesign design, out int width, out int height)
    {
        width = 4;
        height = 1;
        Color main = CraftArt.MainPaint(design, GetMold(design.Mold)) ?? new Color(150, 96, 60);
        return new[] { CraftArt.Scale(main, .38f), CraftArt.Scale(main, .6f), CraftArt.Scale(main, .82f), CraftArt.Scale(main, 1.05f) };
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        if (item is Boots boots)
            boots.reloadData();
    }
}
