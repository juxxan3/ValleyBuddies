using System;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Objects;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>A piece of furniture drawn by this mod and painted by the player.</summary>
public abstract class PaintedFurnitureTrade : ICraftTrade
{
    public abstract string Key { get; }
    public abstract char IdLetter { get; }
    public abstract string MaterialId { get; }
    public abstract int Width { get; }
    public abstract int Height { get; }
    public abstract int MoldCount { get; }

    /// <summary>The furniture kind and its size in tiles, as the game writes them: "decor/1 1/1 1".</summary>
    protected abstract string Kind { get; }
    protected abstract int Price { get; }

    public string Qualifier => "(F)";
    public string DataAsset => "Data/Furniture";
    public Rectangle[] PreviewViews => new[] { new Rectangle(0, 0, Width, Height) };

    public abstract Color[] GetMold(int mold);

    public void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record)
    {
        // Furniture has no description of its own, so the signature lives in the name.
        string name = CraftTags.Name(Key, record, design);
        asset.AsDictionary<string, string>().Data[itemId] =
            $"{itemId}/{Kind}/1/{CraftTags.DataPrice(Price, design)}/-1/{name.Replace('/', ' ')}/0/{textureAsset.Replace('/', '\\')}/true";
    }

    public virtual Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = Width;
        height = Height;
        return CraftArt.PaintOver(GetMold(design.Mold), design);
    }

    public void Refresh(Item item, IReflectionHelper reflection)
    {
        // Furniture reads its data when it is created; one that was unknown stays as it is until the next load.
    }
}

/// <summary>Toymaker: soft toys to put anywhere in the house. They squeak when someone pokes them.</summary>
public sealed class ToymakerTrade : PaintedFurnitureTrade
{
    public override string Key => "toy";
    public override char IdLetter => 'T';
    public override string MaterialId => "(O)440";   // wool
    public override int Width => 16;
    public override int Height => 16;
    public override int MoldCount => PlayMolds.Toys.Length;
    protected override string Kind => "decor/1 1/1 1";
    protected override int Price => 250;

    public override Color[] GetMold(int mold) => (Color[])PlayMolds.Toys[Math.Clamp(mold, 0, PlayMolds.Toys.Length - 1)].Clone();

    public override Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = Width;
        height = Height;
        int mold = Math.Clamp(design.Mold, 0, PlayMolds.Toys.Length - 1);
        return PlayMolds.PaintSoft(PlayMolds.Toys[mold], PlayMolds.ToyFixed[mold], design);
    }

    /// <summary>What each toy says when it is poked: the game's own animal sounds where there is one.</summary>
    public static string VoiceOf(int mold) => PlayMolds.ToyVoices[Math.Clamp(mold, 0, PlayMolds.ToyVoices.Length - 1)];
}

/// <summary>
/// Glazier: a stained-glass window for the wall. By day the sun comes through and lays its colours on the floor;
/// at night the glass goes dark. The sheet holds the window twice: lit and unlit, as the game expects of a window.
/// </summary>
public sealed class GlazierTrade : PaintedFurnitureTrade
{
    private const int W = 16, H = 32;

    public override string Key => "glass";
    public override char IdLetter => 'V';
    public override string MaterialId => "(O)338";   // refined quartz
    public override int Width => W;
    public override int Height => H;
    public override int MoldCount => PlayMolds.GlassCount;
    protected override string Kind => "window/1 2/1 2";
    protected override int Price => 150;

    public override Color[] GetMold(int mold) => PlayMolds.Glass(Math.Clamp(mold, 0, PlayMolds.GlassCount - 1));

    public override Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = W * 2;
        height = H;
        Color[] day = Paint(design);
        Color[] sheet = new Color[width * height];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                Color c = day[y * W + x];
                sheet[y * width + x] = c;
                // Night: no sun behind the glass
                sheet[y * width + W + x] = c.A == 0 ? c : new Color((int)(c.R * .42f), (int)(c.G * .46f), (int)(c.B * .62f), 255);
            }
        }

        return sheet;
    }

    /// <summary>Glass takes the dye whole and keeps the gleam of the pane; the lead between panes cannot be painted.</summary>
    public static Color[] Paint(CraftDesign design)
    {
        Color[] pixels = PlayMolds.Glass(Math.Clamp(design.Mold, 0, PlayMolds.GlassCount - 1));
        for (int i = 0; i < pixels.Length; i++)
        {
            byte paint = design.Cells[i];
            if (paint == 0 || pixels[i].A == 0 || !PlayMolds.IsPane(pixels[i]))
                continue;
            float gleam = pixels[i].R >= 236 ? 1.18f : 1f;
            Color dye = design.Dyes[paint];
            pixels[i] = new Color((int)Math.Min(255, dye.R * gleam + 14), (int)Math.Min(255, dye.G * gleam + 14), (int)Math.Min(255, dye.B * gleam + 14), 255);
        }

        return pixels;
    }
}

/// <summary>Kitemaker: a kite that really flies. Hold it outdoors and run: it climbs; stand still and it comes down, unless the wind is up.</summary>
public sealed class KitemakerTrade : PaintedObjectTrade
{
    public override string Key => "kite";
    public override char IdLetter => 'K';
    public override string MaterialId => "(O)428";   // cloth
    protected override Color[][] Molds => PlayMolds.Kites;

    public override Color[] BuildPixels(CraftDesign design, out int width, out int height)
    {
        width = Width;
        height = Height;
        int mold = Math.Clamp(design.Mold, 0, PlayMolds.Kites.Length - 1);
        return PlayMolds.PaintSoft(PlayMolds.Kites[mold], PlayMolds.KiteFixed[mold], design);
    }

    protected override void Describe(ObjectData entry)
    {
        entry.Type = "Basic";
        entry.Category = 0;
        entry.Price = 180;
    }
}

/// <summary>Shapes of the toys, kites and windows, drawn by this mod.</summary>
public static class PlayMolds
{
    /// <summary>A toy is drawn as its left half; the right half is its mirror.</summary>
    private static string[] Whole(params string[] half) => half.Select(row => row + new string(row.Reverse().ToArray())).ToArray();

    // o outline, b body, d darker body, l lighter body, w white, k black, p pink, s beak or accent
    private const string Brown = "o4a2c14 bb07840 d8c5a2c lcc9a60 wf4e4c8 k2a1c18 pf0a0a8 se8a030";
    private const string Cream = "o6a5440 bf4ecdc dd8ccb8 lffffff wffffff k2a1c18 pf4a8b4 se8a030";
    private const string Ginger = "o5a3010 be89038 dc87028 lf4b060 wfff0d8 k2a1c18 pf4a0a8 se8a030";
    private const string Tan = "o4a3018 bd8b078 d8a5c34 le8c898 wfff4e0 k2a1c18 pf4a0a8 se8a030";
    private const string Yellow = "o6a4a08 bf8d848 de0b830 lfff088 wffffff k2a1c18 pf4a0a8 sf08828";
    private const string Green = "o1c4a20 b68b850 d489838 l98d878 wffffff k1c2a18 pf4a0a8 se8a030";
    private const string Pink = "o7a3848 bf8b0c0 de090a4 lffd0d8 wffffff k2a1c18 pe87890 se8a030";
    private const string Night = "o14141c b3c4458 d2a3040 l586078 wffffff k14141c pf4a0a8 sf0a030";
    private const string Plum = "o3a1c4a b9868c0 d7a4ca4 lb890d8 wffffff k2a1c30 pf4a0c8 se8a030";
    private const string Grey = "o3c3c48 ba8a8b8 d8888a0 lc8c8d4 wffffff k2a2a34 pf4a8b4 se8a030";
    private const string Coal = "o101014 b38383f d28282e l50505a wf0f0f0 k101014 pf4a0a8 s78d060";

    private static readonly string[] Bear = Whole(
        "........", ".oo.....", "obbo.ooo", "obpbobbb", ".obbbbbb", ".obbbbbb", ".obbkbbb", ".obbbbww",
        ".obbbwwk", "..obbbww", "..ooobbb", ".obbobww", "obbbobww", "obbbobww", ".oobbbbb", "...ooooo");

    private static readonly string[] Bunny = Whole(
        "..oo....", ".obbo...", ".obpo...", ".obpo...", ".obbo.oo", ".obbobbb", ".obbbbbb", ".obbkbbb",
        ".obbbbwk", ".obpbbww", "..obbbbb", "..ooobbb", ".obbobww", "obbbobww", ".oobbbbb", "...ooooo");

    private static readonly string[] Cat = Whole(
        "........", ".o......", "obo.....", "obbo.ooo", "obpbobbb", ".obbbbbb", ".obbbbbb", ".obkbbbb",
        ".obbbbwk", ".obbbwww", "..obbbbb", "..ooobbb", ".obbobww", "obbbobww", ".oobbbbb", "...ooooo");

    private static readonly string[] Dog = Whole(
        "........", "........", "..oooooo", ".odbbbbb", "oddbbbbb", "oddbbbbb", "oddbkbbb", "oddbbbww",
        ".oobbwwk", "..obbbww", "..ooobbb", ".obbobww", "obbbobww", "obbbobww", ".oobbbbb", "...ooooo");

    private static readonly string[] Duck = Whole(
        "........", "........", "...ooooo", "..obbbbb", ".obbbbbb", ".obbkbbb", ".obbbbss", ".obbbsss",
        "..obbbss", "..ooobbb", ".obbobbb", "obbbobll", "obbbobll", ".oobbbbb", "..osoooo", "..oo....");

    private static readonly string[] Frog = Whole(
        "........", "..ooo...", ".owwwo..", ".owkwooo", ".obbbbbb", "obbbbbbb", "obbbbbbb", "obbbbbbb",
        "obbkkkkk", ".obbbbbb", "..ooobbb", ".obbobll", "obbbobll", "obbooobl", ".oo..ooo", "........");

    private static readonly string[] Pig = Whole(
        "........", "........", ".oo.oooo", "obpobbbb", ".obbbbbb", ".obbbbbb", ".obkbbbb", ".obbbppp",
        ".obbbpkp", "..obbppp", "..ooobbb", ".obbobbb", "obbbobbb", "obbbobbb", ".oobbbbb", "...ooooo");

    private static readonly string[] Penguin = Whole(
        "........", "........", "...ooooo", "..obbbbb", ".obbbbbb", ".obbwwww", ".obwkwww", ".obwwwss",
        ".obwwwws", "..obwwww", ".oobwwww", "obbbwwww", "obbbwwww", ".oobwwww", "..osoooo", "..oo....");

    private static readonly string[] Owl = Whole(
        "........", "........", ".o...ooo", "obo.obbb", "obbobbbb", "obwwwbbb", "obwkwwbb", "obwwwwss",
        "obbwwbbs", "oddbbbll", "oddbblll", "oddbblll", ".odbbbll", "..oobbbb", "..osoooo", "........");

    private static readonly string[] Octopus = Whole(
        "........", "........", "...ooooo", "..obbbbb", ".obllbbb", ".oblbbbb", ".obbbbbb", ".obbkbbb",
        ".obbbbbb", ".obpbbkk", ".obbbbbb", "oobbbbbb", "obobbobb", "obo.obo.", ".o...o..", "........");

    /// <summary>New toys only ever go at the end: the number of a mold is written inside every finished piece.</summary>
    private static readonly (string Palette, string[] Rows)[] ToyShapes =
    {
        (Brown, Bear), (Cream, Bunny), (Ginger, Cat), (Tan, Dog), (Yellow, Duck), (Green, Frog), (Pink, Pig),
        (Night, Penguin), (Tan, Owl), (Plum, Octopus), (Cream, Bear), (Grey, Bunny), (Coal, Cat), (Brown, Dog),
    };

    public static readonly Color[][] Toys = ToyShapes.Select(s => CraftArt.FromRows(16, 16, s.Palette, s.Rows)).ToArray();

    /// <summary>The cells of each toy that dye never covers: its outline, its eyes and its nose. A painted toy keeps its face.</summary>
    public static readonly bool[][] ToyFixed = ToyShapes.Select(s => Fixed(s.Rows, "ok")).ToArray();

    private static bool[] Fixed(string[] rows, string letters) => rows.SelectMany(row => row.Select(c => letters.Contains(c))).ToArray();

    /// <summary>
    /// Dye over a drawn shape that keeps its form: the fixed cells stay as drawn, and the rest takes the dye darker
    /// where the shape is dark and lighter where it is light, so a belly, an ear or a fold still shows.
    /// </summary>
    public static Color[] PaintSoft(Color[] mold, bool[] keep, CraftDesign design)
    {
        Color[] pixels = (Color[])mold.Clone();
        float top = 1f;
        foreach (Color c in mold)
        {
            if (c.A != 0)
                top = Math.Max(top, c.R * .3f + c.G * .59f + c.B * .11f);
        }

        for (int i = 0; i < pixels.Length; i++)
        {
            byte paint = design.Cells[i];
            if (paint == 0 || pixels[i].A == 0 || keep[i])
                continue;
            Color under = pixels[i], dye = design.Dyes[paint];
            float k = .62f + .44f * Math.Clamp((under.R * .3f + under.G * .59f + under.B * .11f) / top, 0f, 1f);
            pixels[i] = new Color((int)Math.Min(255f, dye.R * k), (int)Math.Min(255f, dye.G * k), (int)Math.Min(255f, dye.B * k), 255);
        }

        return pixels;
    }

    public static readonly string[] ToyVoices =
    {
        "dwop", "dwop", "cat", "dog_bark", "Duck", "croak", "pig", "dwop", "owl", "bubbles", "dwop", "dwop", "cat", "dog_bark",
    };

    // o outline, c cloth, d darker cloth, l lighter cloth, s stick, t ribbon, w white, k black
    private const string Sail = "o5a4a3c cf4ecd8 dd8ccb0 lffffff s8a5a2c te04848 wffffff k2a1c18";
    private const string RedSail = "o5a1c1c ce04848 db83030 lf87878 s8a5a2c tf8d848 wffffff k2a1c18";
    private const string BlueSail = "o1c2c5a c4888e0 d3068b8 l80b0f8 s8a5a2c tf8d848 wffffff k14203a";
    private const string SunSail = "o6a4a08 cf8d048 de0a830 lfff090 s8a5a2c te04848 wffffff k2a1c18";

    private static readonly string[] Diamond = Whole(
        ".......o", "......os", ".....ocs", "....occs", "...oclcs", "..occccs", ".ossssss", "..odddds",
        "...oddds", "....odds", ".....ods", "......os", ".......o", ".......t", "......t.", ".......t");

    private static readonly string[] Delta = Whole(
        "........", ".......o", "......oc", ".....occ", "....occs", "...occcs", "..occccs", ".ocllccs",
        "occllccs", "oooccccs", "...ooccs", ".....oos", ".......o", ".......t", "......t.", ".......t");

    private static readonly string[] Box = Whole(
        "........", "..oooooo", "..occccc", "..oclccc", "..occccc", "..oooooo", "..s....s", "..s....s",
        "..s....s", "..oooooo", "..oddddd", "..oddddd", "..oddddd", "..oooooo", "........", "........");

    private static readonly string[] Bird = Whole(
        "........", "........", ".......o", "oo....oc", "occo..oc", "occcoocc", ".occcccc", ".occlccc",
        "..occccc", "...ocdcc", "....oodc", "......oc", "......oc", ".....occ", ".....ooo", "........");

    private static readonly string[] Butterfly = Whole(
        "........", ".oo.....", "occo...o", "ocllo.o.", "occllo.s", "occcccos", ".occccos", "..ooooss",
        ".oddddos", "oddlldos", "oddldo.s", "odddo...", ".ooo....", "........", "........", "........");

    private static readonly string[] Star = Whole(
        ".......o", "......oc", "......oc", ".....occ", "oooooocc", "occcclcc", ".occcllc", "..occccc",
        "..occccc", ".occcccc", ".occcooc", "occoo.oo", "ooo.....", ".......t", "......t.", ".......t");

    private static readonly string[] Face = Whole(
        "........", "...ooooo", "..occccc", ".occcccc", ".ocwwccc", "occwkccc", "occcccdd", "occccccd",
        "occckccc", ".occckkk", ".occcccc", "..occccc", "...ooooo", ".......t", "......t.", ".......t");

    /// <summary>New kites only ever go at the end.</summary>
    private static readonly (string Palette, string[] Rows)[] KiteShapes =
    {
        (Sail, Diamond), (Sail, Delta), (Sail, Box), (Sail, Bird), (Sail, Butterfly), (Sail, Star), (SunSail, Face),
        (RedSail, Diamond), (BlueSail, Delta), (RedSail, Butterfly),
    };

    public static readonly Color[][] Kites = KiteShapes.Select(s => CraftArt.FromRows(16, 16, s.Palette, s.Rows)).ToArray();

    /// <summary>The cells of each kite that dye never covers: its outline, its sticks and its face.</summary>
    public static readonly bool[][] KiteFixed = KiteShapes.Select(s => Fixed(s.Rows, "osk")).ToArray();

    // ── Stained glass ─────────────────────────────────────────────────────────────────────

    public const int GlassCount = 8;
    private const int GW = 16, GH = 32;
    private static readonly Color Frame = new(92, 62, 40), FrameLight = new(128, 90, 58), Lead = new(44, 44, 56);
    private static readonly Color Pane = new(206, 226, 236), PaneLight = new(240, 248, 252), PaneDeep = new(186, 210, 226);

    /// <summary>True for a pixel of clear glass (the part that takes dye), false for frame and lead.</summary>
    public static bool IsPane(Color c) => c == Pane || c == PaneLight || c == PaneDeep;

    /// <summary>
    /// A blank window of 16 x 32: a wooden frame, lead lines and clear panes. The shapes: four panes, round arch, rose,
    /// diamonds, pointed arch, sunburst, one pane, small squares.
    /// </summary>
    public static Color[] Glass(int mold)
    {
        Color[] cut = new Color[GW * GH];
        bool arch = mold is 1 or 2 or 5, pointed = mold == 4;
        for (int y = 0; y < GH; y++)
        {
            for (int x = 0; x < GW; x++)
            {
                if (!Inside(x, y, arch, pointed, 0))
                    continue;
                Color c;
                if (!Inside(x, y, arch, pointed, 1))
                    c = x < GW / 2 && y < GH - 2 ? FrameLight : Frame;
                else if (IsLead(mold, x, y))
                    c = Lead;
                else
                    c = (x + y * 2) % 11 == 0 ? PaneLight : (x * 3 + y) % 7 == 0 ? PaneDeep : Pane;
                cut[y * GW + x] = c;
            }
        }

        return cut;
    }

    /// <summary>Whether a point is inside the window outline, shrunk by <paramref name="inset"/> pixels.</summary>
    private static bool Inside(int x, int y, bool arch, bool pointed, int inset)
    {
        if (x < inset || x >= GW - inset || y < inset + 1 || y >= GH - 1 - inset)
            return false;
        float cx = x - 7.5f;
        if (arch && y < 9)
        {
            float cy = y - 9f, r = 8f - inset;
            return cx * cx + cy * cy <= r * r;
        }

        if (pointed && y < 11)
            return Math.Abs(cx) <= (y - inset) * .72f + .5f - inset * .3f;
        return true;
    }

    private static bool IsLead(int mold, int x, int y)
    {
        bool middle = x is 7 or 8;
        float cx = x - 7.5f;
        switch (mold)
        {
            case 0:     // four panes
                return middle || y is 15 or 16;
            case 1:     // round arch over two tall panes
                return middle && y >= 10 || y == 10;
            case 2:     // rose: a circle up high, panes below
            {
                float cy = y - 9f, d = cx * cx + cy * cy;
                return d is >= 17f and <= 27f || y == 17 || middle && y > 17 || y is 24 && true;
            }
            case 3:     // diamonds
                return (x + y) % 8 == 0 || (x - y + 64) % 8 == 0;
            case 4:     // pointed arch, a cross low down
                return middle && y >= 12 || y == 12 || y == 22;
            case 5:     // sunburst from the foot of the arch
            {
                if (y == 10)
                    return true;
                if (y < 10)
                {
                    float cy = 10f - y;
                    double angle = Math.Atan2(cy, cx);
                    return Math.Abs(Math.IEEERemainder(angle, Math.PI / 5)) < .09 + .02 * cy;
                }

                return middle || y == 21;
            }
            case 6:     // one clear pane
                return false;
            default:    // small squares
                return x % 5 == 0 || y % 5 == 0;
        }
    }
}
