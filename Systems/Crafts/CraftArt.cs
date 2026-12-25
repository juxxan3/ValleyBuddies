using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>A trade whose item needs a second small texture (boots: the four tones of the shoe on the farmer).</summary>
public interface ICraftSecondTexture
{
    Color[] BuildSecond(CraftDesign design, out int width, out int height);
}

/// <summary>Pixel helpers shared by the trades. Everything happens on the CPU.</summary>
public static class CraftArt
{
    /// <summary>Suffix of the second texture of a piece, after its id.</summary>
    public const string SecondSuffix = "_c";

    private static readonly Dictionary<string, (Color[] Pixels, int Width, int Height)> Sheets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A copy of one region of a game sheet. Pixels outside the sheet stay transparent.</summary>
    public static Color[] ReadRegion(IModHelper helper, string asset, Rectangle region)
    {
        if (!Sheets.TryGetValue(asset, out var sheet))
        {
            Texture2D texture = helper.GameContent.Load<Texture2D>(asset);
            Color[] all = new Color[texture.Width * texture.Height];
            texture.GetData(all);
            sheet = (all, texture.Width, texture.Height);
            Sheets[asset] = sheet;
        }

        Color[] cut = new Color[region.Width * region.Height];
        for (int y = 0; y < region.Height; y++)
        {
            int sy = region.Y + y;
            if (sy < 0 || sy >= sheet.Height)
                continue;
            for (int x = 0; x < region.Width; x++)
            {
                int sx = region.X + x;
                if (sx >= 0 && sx < sheet.Width)
                    cut[y * region.Width + x] = sheet.Pixels[sy * sheet.Width + sx];
            }
        }

        return cut;
    }

    /// <summary>Game sheets can be replaced by other mods at any time: forget the copies when that happens.</summary>
    public static void Forget(IAssetName name)
    {
        foreach (string key in new List<string>(Sheets.Keys))
        {
            if (name.IsEquivalentTo(key))
                Sheets.Remove(key);
        }
    }

    /// <summary>Small drawings written as rows of letters. A dot or a space is transparent; the palette is "letter RRGGBB" pairs.</summary>
    public static Color[] FromRows(int width, int height, string palette, params string[] rows)
    {
        var colors = new Dictionary<char, Color>();
        foreach (string pair in palette.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (pair.Length == 7)
                colors[pair[0]] = new Color(Convert.ToInt32(pair.Substring(1, 2), 16), Convert.ToInt32(pair.Substring(3, 2), 16), Convert.ToInt32(pair.Substring(5, 2), 16));
        }

        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height && y < rows.Length; y++)
        {
            for (int x = 0; x < width && x < rows[y].Length; x++)
            {
                if (colors.TryGetValue(rows[y][x], out Color color))
                    pixels[y * width + x] = color;
            }
        }

        return pixels;
    }

    /// <summary>Paints the design over a mold of the same size, keeping the shading of the mold.</summary>
    public static Color[] PaintOver(Color[] mold, CraftDesign design)
    {
        Color[] pixels = (Color[])mold.Clone();
        for (int i = 0; i < pixels.Length && i < design.Cells.Length; i++)
        {
            if (pixels[i].A != 0 && design.Cells[i] != 0)
                pixels[i] = CraftPaint.Shade(design.Dyes[design.Cells[i]], pixels[i]);
        }

        return pixels;
    }

    /// <summary>The paint used the most in a design, or null when nothing was painted.</summary>
    public static Color? MainPaint(CraftDesign design, Color[] mold)
    {
        int[] uses = new int[CraftDesign.DyeCount];
        for (int i = 0; i < design.Cells.Length && i < mold.Length; i++)
        {
            if (mold[i].A != 0)
                uses[design.Cells[i]]++;
        }

        int best = 0;
        for (int i = 1; i < uses.Length; i++)
        {
            if (uses[i] > uses[best] || best == 0 && uses[i] > 0)
                best = i;
        }

        return best == 0 || uses[best] == 0 ? null : design.Dyes[best];
    }

    public static Color Scale(Color color, float k)
        => new((int)Math.Clamp(color.R * k, 0, 255), (int)Math.Clamp(color.G * k, 0, 255), (int)Math.Clamp(color.B * k, 0, 255), 255);
}
