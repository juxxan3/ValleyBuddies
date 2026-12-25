using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Objects;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The things in your bag as dyes: the orange and the green of a pumpkin, the blues of a sardine. A drawing can be dressed
/// in the colors of any of them, the dark ones where it was dark and the light ones where it was light.
/// </summary>
internal static class ItemDyes
{
    private const int Most = 8;

    /// <summary>The colors of a thing from dark to light, and the one it is remembered by.</summary>
    internal sealed record Palette(Color[] Colors, Color Main);

    private static readonly Dictionary<string, Palette?> Known = new(StringComparer.Ordinal);

    internal static Palette? Of(Item item)
    {
        Color? own = item switch
        {
            ColoredObject colored => colored.color.Value,
            Clothing clothing => clothing.clothesColor.Value,
            _ => null,
        };
        string key = item.QualifiedItemId + "|" + own?.PackedValue;
        if (Known.TryGetValue(key, out Palette? palette))
            return palette;
        if (Known.Count > 300)
            Known.Clear();
        return Known[key] = Read(item, own);
    }

    private static Palette? Read(Item item, Color? own)
    {
        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId);
        if (data.IsErrorItem)
            return null;
        Texture2D texture = data.GetTexture();
        Color[] pixels = Garments.Read(texture, data.GetSourceRect());
        if (item is ColoredObject colored && own is { } dye)
        {
            // a flower keeps its stem: only the layer that goes over it takes the color
            Color[] over = colored.ColorSameIndexAsParentSheetIndex ? pixels : Garments.Read(texture, data.GetSourceRect(1));
            for (int i = 0; i < pixels.Length && i < over.Length; i++)
            {
                if (over[i].A > 0)
                    pixels[i] = Utility.MultiplyColor(over[i], dye);
            }
        }
        else if (item is Clothing clothing && own is { } cloth && clothing.clothesType.Value == Clothing.ClothesType.PANTS)
        {
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Utility.MultiplyColor(pixels[i], cloth);
        }

        var counted = new Dictionary<uint, int>();
        foreach (Color pixel in pixels)
        {
            if (pixel.A > 200)
                BodyTones.Add(counted, pixel.PackedValue);
        }

        // the black line around a drawing says nothing about it, unless there is nothing else
        List<(Color Color, float Weight)> tones = Weigh(counted, darkest: 0.2f);
        if (tones.Count == 0)
            tones = Weigh(counted, darkest: 0f);
        if (tones.Count == 0)
            return null;

        var main = new List<(Color Color, float Weight)>();
        foreach (var tone in tones.OrderByDescending(t => t.Weight))
        {
            int near = main.FindIndex(m => Apart(m.Color, tone.Color) < 34f);
            if (near >= 0)
                main[near] = (main[near].Color, main[near].Weight + tone.Weight);
            else
                main.Add(tone);
        }
        Color[] chosen = main.OrderByDescending(m => m.Weight).Take(Most).Select(m => m.Color).ToArray();
        Color first = chosen[0];
        return new Palette(chosen.OrderBy(BodyTones.Light).ToArray(), first);
    }

    private static List<(Color Color, float Weight)> Weigh(Dictionary<uint, int> counted, float darkest)
    {
        var tones = new List<(Color, float)>();
        foreach (var (packed, count) in counted)
        {
            var color = new Color { PackedValue = packed, A = 255 };
            Vector3 v = BodyTones.Hsv(color);
            if (v.Z >= darkest)
                tones.Add((color, count * (0.55f + v.Y)));
        }
        return tones;
    }

    private static float Apart(Color a, Color b)
    {
        int r = a.R - b.R, g = a.G - b.G, l = a.B - b.B;
        return MathF.Sqrt(r * r * 0.9f + g * g * 1.4f + l * l * 0.7f);
    }

    /// <summary>The dyes of a drawing changed for the colors of a thing. What was darker goes on being darker.</summary>
    internal static Color[] Dress(CraftDesign design, Palette palette)
    {
        Color[] dyes = (Color[])design.Dyes.Clone(), colors = palette.Colors;
        var used = new List<int>();
        foreach (byte cell in design.Cells)
        {
            if (cell != 0 && !used.Contains(cell))
                used.Add(cell);
        }
        used.Sort((a, b) => BodyTones.Light(design.Dyes[a]).CompareTo(BodyTones.Light(design.Dyes[b])));
        for (int i = 0; i < used.Count; i++)
        {
            float place = used.Count == 1 ? 0f : i * (colors.Length - 1f) / (used.Count - 1);
            int from = (int)place;
            dyes[used[i]] = used.Count == 1 ? palette.Main
                : used.Count <= colors.Length ? colors[(int)MathF.Round(place)]
                : Color.Lerp(colors[from], colors[Math.Min(colors.Length - 1, from + 1)], place - from);
        }

        // the pots that nothing was painted with take the same colors, then lighter ones, then darker ones
        int next = 0;
        for (int i = 1; i < dyes.Length; i++)
        {
            if (used.Contains(i))
                continue;
            Color color = colors[next % colors.Length];
            dyes[i] = (next++ / colors.Length) switch { 0 => color, 1 => MixingBowl.Drop(MixingBowl.Drop(color, 1), 1), 2 => MixingBowl.Drop(color, 0), _ => MixingBowl.Drop(color, next % 6) };
        }
        for (int i = 1; i < dyes.Length; i++)
            dyes[i].A = 255;
        return dyes;
    }
}
