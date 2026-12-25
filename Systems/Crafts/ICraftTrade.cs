using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// One trade (tailor, weaver, cook...). Each trade is a self-contained module: it knows its molds, how a design becomes
/// game data and pixels, and what it costs. Adding a trade means adding one class and one line in <see cref="CraftsModule"/>.
/// </summary>
public interface ICraftTrade
{
    /// <summary>Short key, used in i18n (<c>crafts.{Key}.*</c>), in the console command and in the map action.</summary>
    string Key { get; }

    /// <summary>One letter that marks this trade inside an item id.</summary>
    char IdLetter { get; }

    /// <summary>Item type qualifier, such as <c>(S)</c>.</summary>
    string Qualifier { get; }

    /// <summary>The game data asset this trade adds entries to.</summary>
    string DataAsset { get; }

    /// <summary>Canvas size, in cells.</summary>
    int Width { get; }
    int Height { get; }

    int MoldCount { get; }

    /// <summary>Qualified id of the material one piece consumes.</summary>
    string MaterialId { get; }

    /// <summary>Where each finished view sits inside the texture of <see cref="BuildPixels"/>, for the preview.</summary>
    Rectangle[] PreviewViews { get; }

    /// <summary>The mold as the painter sees it, row by row. Transparent = cannot be painted.</summary>
    Color[] GetMold(int mold);

    /// <summary>Adds the entry for one design to the trade's data asset.</summary>
    void AddEntry(IAssetData asset, string itemId, string textureAsset, CraftDesign design, CraftRecord record);

    /// <summary>Paints the full item texture on the CPU. Returns its size.</summary>
    Color[] BuildPixels(CraftDesign design, out int width, out int height);

    /// <summary>Asks the game to re-read an item's data after its entry appeared.</summary>
    void Refresh(Item item, IReflectionHelper reflection);
}

/// <summary>
/// A trade whose cuts can be worked in two ways (trousers and skirts: a print that repeats, or the garment painted as it
/// is worn). Its molds are the cuts twice: the second half is the same cuts in the second way. The way is part of the
/// mold number, so it travels inside the design code with no extra letter.
/// </summary>
public interface ICraftTwoWays
{
    /// <summary>How many cuts there are. Levels open cuts, never ways: both ways are there from the first day.</summary>
    int Cuts { get; }
}

/// <summary>Shared painting helpers for trades.</summary>
public static class CraftPaint
{
    /// <summary>Paint over cloth: keeps a little of the shading of what is underneath.</summary>
    public static Color Shade(Color paint, Color under)
    {
        float light = System.Math.Clamp((under.R * .3f + under.G * .59f + under.B * .11f) / 255f, 0f, 1f);
        float k = .82f + .18f * light;
        return new Color((int)(paint.R * k), (int)(paint.G * k), (int)(paint.B * k), 255);
    }
}
