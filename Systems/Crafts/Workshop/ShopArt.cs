using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The paintings of the workshop: the long room with a hole where its window is, so the real sky is seen through it; the
/// things that stand in it, each on its own; and the light around each thing, in the same place of a sheet of its own.
/// </summary>
internal static class ShopArt
{
    internal static Texture2D Room => WardrobeModule.Art("assets/workshop/shop.png");

    internal static Texture2D Bits => WardrobeModule.Art("assets/workshop/shop_bits.png");

    internal static Texture2D Rims => WardrobeModule.Art("assets/workshop/shop_rims.png");

    internal static readonly Rectangle
        Form = new(204, 14, 42, 84), Sewing = new(274, 214, 60, 66), Block = new(218, 214, 28, 68), Cobbler = new(166, 316, 58, 56), Loom = new(128, 214, 62, 74),
        Jeweller = new(362, 214, 56, 64), Oven = new(110, 14, 66, 88), Toys = new(252, 316, 62, 54), Window = new(14, 14, 68, 92), Stove = new(14, 316, 52, 62),
        Lectern = new(94, 316, 44, 60), Orders = new(430, 316, 56, 44), Arch = new(274, 14, 42, 84), Counter = new(342, 316, 60, 50);

    internal static readonly Rectangle
        Needle = new(1, 421, 5, 13), Shuttle = new(126, 421, 18, 8), Loupe = new(1, 393, 26, 26), Peel = new(146, 421, 26, 7), Reel = new(391, 393, 14, 16),
        Lead = new(75, 201, 38, 75), Pots = new(262, 393, 60, 20), Grate = new(407, 393, 24, 16), Pot = new(29, 393, 32, 24), Lid = new(72, 421, 30, 9),
        Drape = new(433, 201, 18, 64), Tag = new(375, 393, 14, 18), Medal = new(247, 393, 13, 21), Cushion = new(467, 393, 44, 14), Cloud = new(44, 421, 26, 10),
        StarOn = new(104, 421, 9, 9), StarOff = new(115, 421, 9, 9);

    /// <summary>The bird of the clock, with its beak closed and singing.</summary>
    internal static readonly Rectangle[] Cuckoo = { new(8, 421, 16, 13), new(26, 421, 16, 13) };

    internal static readonly Rectangle[]
        Wheel = { new(433, 393, 15, 15), new(450, 393, 15, 15) },
        Book = { new(63, 393, 44, 24), new(109, 393, 44, 24), new(155, 393, 44, 24), new(201, 393, 44, 24) },
        Notes = { new(324, 393, 15, 18), new(341, 393, 15, 18), new(358, 393, 15, 18) },
        Hills = { new(223, 121, 72, 78), new(297, 121, 72, 78), new(371, 121, 72, 78), new(1, 201, 72, 78) };

    /// <summary>The skies behind the window: dawn, day, sunset, night and the gray one of rain and snow.</summary>
    internal static readonly Rectangle[] Skies = { new(331, 1, 72, 78), new(405, 1, 72, 78), new(1, 121, 72, 78), new(75, 121, 72, 78), new(149, 121, 72, 78) };
}

/// <summary>
/// A finished piece as it is shown in the workshop, square by square of the painting: clothes laid out as they were cut and
/// everything else as it is in the bag. It brings its own rim, to light up with the thing that holds it.
/// </summary>
internal sealed class ShowPiece : IDisposable
{
    private ShowPiece(Color[] pixels, int wide, int tall)
    {
        (Wide, Tall) = (wide, tall);
        Texture = CraftRegistry.ToTexture(pixels, wide, tall);
        int w = wide + 2, h = tall + 2;
        var rim = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (Is(x - 1, y - 1))
                    Filled = Filled.IsEmpty ? new Rectangle(x - 1, y - 1, 1, 1) : Rectangle.Union(Filled, new Rectangle(x - 1, y - 1, 1, 1));
                else if (Is(x - 2, y - 1) || Is(x, y - 1) || Is(x - 1, y - 2) || Is(x - 1, y))
                    rim[y * w + x] = Color.White;
            }
        }
        Rim = CraftRegistry.ToTexture(rim, w, h);

        bool Is(int x, int y) => x >= 0 && y >= 0 && x < wide && y < tall && pixels[y * wide + x].A > 40;
    }

    internal Texture2D Texture { get; }

    internal Texture2D Rim { get; }

    /// <summary>The part of the picture where there is something.</summary>
    internal Rectangle Filled { get; }

    internal int Wide { get; }

    internal int Tall { get; }

    internal static ShowPiece Of(ICraftTrade trade, CraftDesign design, int mostWide, int mostTall)
    {
        if (FlatGarment.Lay(new Bench(trade, design, 1), mostWide, mostTall) is { } flat)
            return new ShowPiece(flat.Pixels, flat.Wide, flat.Tall);
        Color[] all = trade.BuildPixels(design, out int wide, out _);
        Rectangle view = trade.PreviewViews[0];
        var pixels = new Color[view.Width * view.Height];
        for (int y = 0; y < view.Height; y++)
            Array.Copy(all, (view.Y + y) * wide + view.X, pixels, y * view.Width, view.Width);
        return new ShowPiece(pixels, view.Width, view.Height);
    }

    /// <summary>By its middle.</summary>
    internal void Draw(SpriteBatch b, Vector2 middle, float size, Color tint, float turn = 0f, float glow = 0f, Vector2? stretch = null)
    {
        Vector2 scale = (stretch ?? Vector2.One) * size;
        if (glow > 0.01f)
            b.Draw(Rim, middle, null, new Color(255, 226, 130) * glow, turn, new Vector2(Wide / 2f + 1f, Tall / 2f + 1f), scale, SpriteEffects.None, 1f);
        b.Draw(Texture, middle, null, tint, turn, new Vector2(Wide / 2f, Tall / 2f), scale, SpriteEffects.None, 1f);
    }

    public void Dispose()
    {
        Texture.Dispose();
        Rim.Dispose();
    }
}
