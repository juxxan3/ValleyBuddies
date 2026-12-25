using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>Weaver: a floor rug of 3 x 2 tiles. Every pixel of it is the player's: 48 x 32 cells.</summary>
public sealed class WeaverRugTrade : ICraftTrade
{
    private const int W = 48, H = 32;

    /// <summary>Wool colours of the blank rugs: (weave, darker thread, fringe).</summary>
    private static readonly (Color Weave, Color Thread, Color Fringe)[] Wools =
    {
        (new Color(236, 224, 196), new Color(214, 198, 164), new Color(250, 244, 226)),
        (new Color(150, 96, 70), new Color(126, 78, 58), new Color(214, 186, 150)),
        (new Color(92, 110, 140), new Color(74, 90, 120), new Color(220, 224, 232)),
        (new Color(70, 66, 76), new Color(54, 50, 60), new Color(170, 166, 176)),
        // new wools go at the end: the number of a mold is written inside every finished piece
        (new Color(176, 58, 54), new Color(148, 44, 44), new Color(240, 214, 170)),      // red
        (new Color(74, 128, 84), new Color(58, 106, 70), new Color(226, 232, 200)),      // green
        (new Color(222, 176, 74), new Color(196, 148, 56), new Color(250, 236, 190)),    // mustard
        (new Color(214, 150, 170), new Color(190, 124, 148), new Color(250, 232, 236)),  // rose
        (new Color(120, 86, 150), new Color(98, 68, 126), new Color(226, 214, 236)),     // purple
        (new Color(84, 160, 160), new Color(66, 134, 138), new Color(220, 240, 236)),    // teal
        (new Color(212, 122, 62), new Color(184, 98, 48), new Color(246, 220, 180)),     // orange
        (new Color(248, 246, 240), new Color(228, 226, 220), new Color(200, 196, 188)),  // white
    };

    public string Key => "rug";
    public char IdLetter => 'R';
    public string Qualifier => "(F)";
    public string DataAsset => "Data/Furniture";
    public int Width => W;
    public int Height => H;
    public int MoldCount => Wools.Length;
    public string MaterialId => "(O)440";         // wool

    public Rectangle[] PreviewViews { get; } = { new(0, 0, W, H) };

    /// <summary>A blank rug: plain weave with a thread every other row, rounded corners and a fringe at both ends.</summary>
    public Color[] GetMold(int mold)
    {
        (Color weave, Color thread, Color fringe) = Wools[System.Math.Clamp(mold, 0, Wools.Length - 1)];
        Color[] cut = new Color[W * H];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                bool corner = (x < 3 || x >= W - 3) && (y == 0 || y == H - 1);
                if (corner)
                    continue;
                bool edge = x < 2 || x >= W - 2;
                cut[y * W + x] = edge ? (y % 2 == 0 ? fringe : thread) : (y % 2 == 1 && (x + y / 2) % 3 == 0 ? thread : weave);
            }
        }

        return cut;
    }

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        // Furniture has no description of its own, so the signature lives in the name.
        string name = CraftTags.Name(Key, record, design);
        asset.AsDictionary<string, string>().Data[itemId] = $"{itemId}/rug/3 2/3 2/1/{CraftTags.DataPrice(300, design)}/-1/{name.Replace('/', ' ')}/0/{textureAsset.Replace('/', '\\')}/true";
    }

    public Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = W;
        height = H;
        Color[] pixels = GetMold(design.Mold);
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].A != 0 && design.Cells[i] != 0)
                pixels[i] = CraftPaint.Shade(design.Dyes[design.Cells[i]], pixels[i]);
        }

        return pixels;
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        // A rug reads its data when it is created; one that was unknown stays as it is until the next load.
    }
}
