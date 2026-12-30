using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Whoever grows up is still the same person: the color of their hair, of their skin and of their favorite clothes are read from
/// the picture of the little one, whatever mod it comes from, and the eyes are the ones of the farmer who raised them.
/// </summary>
internal static class Likeness
{
    private const int Wide = 16, Tall = 32;

    internal static void Keep(Child child, Farmer parent, GrownChildAppearance look)
    {
        try
        {
            look.EyeColorHex = GrownChildAppearance.ToHexColor(parent.newEyeColor.Value);
            // a sheet of another size has another drawing in it
            if (child.Sprite?.Texture is not { IsDisposed: false, Width: 64 } sheet || sheet.Height < Tall)
                return;
            Color[] all = Pixels.Read<Color>(sheet);
            int top = Enumerable.Range(0, Tall).FirstOrDefault(y => Enumerable.Range(0, Wide).Any(x => all[y * sheet.Width + x].A > 200));
            // they look at us in the first picture: hair, face and clothes, from top to bottom
            if (Brightest(all, sheet.Width, top, top + 5) is { } hair)
                look.HairColorHex = GrownChildAppearance.ToHexColor(hair);
            if (Commonest(all, sheet.Width, top + 6, top + 11) is { } skin)
                look.SkinIndex = GrownChildSpriteBaker.NearestSkin(skin);
            if (Commonest(all, sheet.Width, top + 12, Tall) is { } clothes)
                look.ShirtTintHex = GrownChildAppearance.ToHexColor(clothes);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren] What {child.Name} looks like could not be read, so they begin with other colors: {ex.Message}", LogLevel.Trace);
        }
    }

    private static Dictionary<Color, int> Count(Color[] all, int wide, int from, int to)
    {
        var count = new Dictionary<Color, int>();
        for (int y = from; y < Math.Min(to, Tall); y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                Color dot = all[y * wide + x];
                // the line around them says nothing
                if (dot.A > 200 && Math.Max(dot.R, Math.Max(dot.G, dot.B)) >= 60)
                    count[dot] = count.GetValueOrDefault(dot) + 1;
            }
        }
        return count;
    }

    private static Color? Commonest(Color[] all, int wide, int from, int to) =>
        Count(all, wide, from, to) is { Count: > 0 } count ? count.OrderByDescending(static each => each.Value).First().Key : null;

    /// <summary>The light of the hair, because its color is painted over a drawing that has shades of its own.</summary>
    private static Color? Brightest(Color[] all, int wide, int from, int to)
    {
        var count = Count(all, wide, from, to).Where(static each => each.Value >= 5).ToList();
        return count.Count == 0 ? null : count.OrderByDescending(static each => each.Key.R + each.Key.G + each.Key.B).First().Key;
    }
}
