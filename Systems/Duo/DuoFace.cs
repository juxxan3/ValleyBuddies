using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.Duo;

/// <summary>
/// The two faces of the strike. The one of the neighbor is their portrait; the farmer has none, so the game draws the farmer
/// once where nobody can see it, with the hair, the hat and the clothes of that day, and what it drew is made four times larger
/// with the old trick that rounds the corners of pixel art. Both end up as stickers with a white edge.
/// </summary>
internal static class DuoFace
{
    /// <summary>A piece of pixel art in memory.</summary>
    internal readonly record struct Art(Color[] Pixels, int Wide, int Tall)
    {
        internal Color At(int x, int y) => x >= 0 && y >= 0 && x < Wide && y < Tall ? Pixels[y * Wide + x] : Color.Transparent;
    }

    private const int Zoom = 4, Side = 6, Above = 11, Shown = 21, Wide = 16 + Side * 2, Tall = Above + Shown + 2;

    /// <summary>How many rows of the large farmer are seen: from the hat to the shirt.</summary>
    internal const int FarmerRows = (Above + Shown) * 4;

    // ------------------------------------------------------------------ reading what the game has drawn
    /// <summary>
    /// The farmer as they look right now, from the head to the shoulders. It has to be called while the world is being drawn:
    /// it borrows a corner of the picture and leaves it as it was, all in the same frame.
    /// </summary>
    internal static Art? OfFarmer(SpriteBatch b, Farmer who, IMonitor? monitor) =>
        Small(b, who, 0, 2, flip: false, monitor) is { } small ? Twice(Twice(small)) : null;

    /// <summary>In the picture of <see cref="Small"/>: the empty columns at each side of the body, and the rows over it, for the hats.</summary>
    internal const int SmallSide = Side, SmallAbove = Above;

    /// <summary>
    /// One picture of the farmer in the size of the game's own art, from the hat to the belt, looking to this side. The same
    /// rules: only while something is being drawn on a canvas.
    /// </summary>
    internal static Art? Small(SpriteBatch b, Farmer who, int picture, int facing, bool flip, IMonitor? monitor)
    {
        GraphicsDevice device = Game1.graphics.GraphicsDevice;
        RenderTargetBinding[] bound = device.GetRenderTargets();
        if (bound.Length == 0 || bound[0].RenderTarget is not Texture2D canvas || canvas.Width < Wide * Zoom || canvas.Height < Tall * Zoom)
            return null;

        var area = new Rectangle(0, 0, Wide * Zoom, Tall * Zoom);
        Color[] before = new Color[area.Width * area.Height], drawn = new Color[area.Width * area.Height];
        bool wasForUi = FarmerRenderer.isDrawingForUI, open = true;
        Texture2D? patch = null;
        try
        {
            b.End();
            open = false;
            device.SetRenderTarget(null);
            canvas.GetData(0, area, before, 0, before.Length);
            device.SetRenderTargets(bound);
            patch = new Texture2D(device, area.Width, area.Height);
            patch.SetData(before);

            b.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp);
            b.Draw(Game1.staminaRect, area, Color.Transparent);
            b.End();
            FarmerRenderer.isDrawingForUI = true;
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
            who.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(picture, 0, false, flip), picture, new Rectangle(picture % 6 * 16, picture / 6 * 32, 16, 32), new Vector2(Side, Above) * Zoom, Vector2.Zero, 0.8f, facing, Color.White, 0f, 1f, who);
            b.End();
            FarmerRenderer.isDrawingForUI = wasForUi;
            device.SetRenderTarget(null);
            canvas.GetData(0, area, drawn, 0, drawn.Length);
            device.SetRenderTargets(bound);

            b.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp);
            b.Draw(patch, area, Color.White);
            b.End();
        }
        catch (Exception ex)
        {
            monitor?.Log($"[Duo] The face of the farmer could not be drawn: {ex.Message}", LogLevel.Trace);
            return null;
        }
        finally
        {
            FarmerRenderer.isDrawingForUI = wasForUi;
            patch?.Dispose();
            if (!open)
                b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        }

        var small = new Color[Wide * Tall];
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                Color c = drawn[(y * Zoom + Zoom / 2) * area.Width + x * Zoom + Zoom / 2];
                small[y * Wide + x] = c.A > 100 ? new Color(c.R, c.G, c.B, (byte)255) : Color.Transparent;
            }
        }
        return new Art(small, Wide, Tall);
    }

    /// <summary>A piece of the world that is being drawn, one color for each pixel of the art. The corner is on the screen.</summary>
    internal static Texture2D? OfWorld(SpriteBatch b, int left, int top, int wide, int tall)
    {
        GraphicsDevice device = Game1.graphics.GraphicsDevice;
        Texture2D? world = Game1.game1.ShouldDrawOnBuffer() ? Game1.game1.screen : null;
        int width = world?.Width ?? device.PresentationParameters.BackBufferWidth, height = world?.Height ?? device.PresentationParameters.BackBufferHeight;
        var area = new Rectangle(Math.Clamp(left, 0, Math.Max(0, width - wide * Zoom)), Math.Clamp(top, 0, Math.Max(0, height - tall * Zoom)), wide * Zoom, tall * Zoom);
        if (area.Right > width || area.Bottom > height)
            return null;

        var read = new Color[area.Width * area.Height];
        RenderTargetBinding[] bound = device.GetRenderTargets();
        b.End();
        try
        {
            device.SetRenderTarget(null);
            if (world != null)
                world.GetData(0, area, read, 0, read.Length);
            else
                device.GetBackBufferData(area, read, 0, read.Length);
        }
        finally
        {
            device.SetRenderTargets(bound);
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        }

        var small = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                Color c = read[(y * Zoom + 2) * area.Width + x * Zoom + 2];
                small[y * wide + x] = new Color(c.R, c.G, c.B, (byte)255);
            }
        }
        var picture = new Texture2D(device, wide, tall);
        picture.SetData(small);
        return picture;
    }

    /// <summary>One face of the portraits of a neighbor, or nothing if this texture cannot be read.</summary>
    internal static Art? OfNeighbor(NPC who, int face, IMonitor? monitor = null)
    {
        try
        {
            if (who.Portrait is not { IsDisposed: false } sheet)
                return null;
            int faces = sheet.Width / 64 * (sheet.Height / 64);
            if (faces < 1)
                return null;
            Rectangle source = Game1.getSourceRectForStandardTileSheet(sheet, face < faces ? face : 0, 64, 64);
            var pixels = new Color[64 * 64];
            sheet.GetData(0, source, pixels, 0, pixels.Length);
            var art = new Art(pixels, 64, 64);
            // some sheets have an empty square, or one of a single color, where that face should be
            return IsFace(art) ? art : face == 0 ? null : OfNeighbor(who, 0, monitor);
        }
        catch (Exception ex)
        {
            // a sheet that lives only in the graphics card: it is drawn as it is
            monitor?.Log($"[Duo] The portrait of {who.Name} could not be read: {ex.Message}", LogLevel.Trace);
            return null;
        }
    }

    private static bool IsFace(Art art)
    {
        int solid = 0, clear = 0;
        foreach (Color c in art.Pixels)
        {
            if (c.A > 200)
                solid++;
            else if (c.A < 20)
                clear++;
        }
        return solid > 700 && clear > 120;
    }

    // ------------------------------------------------------------------ making it larger
    /// <summary>
    /// Twice as large, rounding the stairs between two tones that are nearly the same tone: each corner takes the color of the
    /// two neighbors that touch it when they agree.
    /// </summary>
    internal static Art Twice(Art from)
    {
        var large = new Color[from.Wide * 2 * from.Tall * 2];
        int wide = from.Wide * 2;
        for (int y = 0; y < from.Tall; y++)
        {
            for (int x = 0; x < from.Wide; x++)
            {
                Color middle = from.At(x, y), up = from.At(x, y - 1), right = from.At(x + 1, y), left = from.At(x - 1, y), down = from.At(x, y + 1);
                bool leftUp = Alike(left, up), upRight = Alike(up, right), downLeft = Alike(down, left), rightDown = Alike(right, down);
                large[y * 2 * wide + x * 2] = leftUp && !downLeft && !upRight ? up : middle;
                large[y * 2 * wide + x * 2 + 1] = upRight && !leftUp && !rightDown ? right : middle;
                large[(y * 2 + 1) * wide + x * 2] = downLeft && !rightDown && !leftUp ? left : middle;
                large[(y * 2 + 1) * wide + x * 2 + 1] = rightDown && !upRight && !downLeft ? down : middle;
            }
        }
        return new Art(large, wide, from.Tall * 2);
    }

    private static bool Alike(Color a, Color b)
    {
        if (a.A < 100 || b.A < 100)
            return a.A < 100 && b.A < 100;
        return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 70;
    }

    // ------------------------------------------------------------------ the sticker
    internal const int Rim = 3;

    /// <summary>
    /// The face with its white edge, cut along the slope of the band it comes out of. The cut leaves <paramref name="kept"/>
    /// rows in the middle, and goes up to the right by the slope.
    /// </summary>
    internal static Texture2D Sticker(Art face, int kept, float slope, Color edge)
    {
        int wide = face.Wide + Rim * 2, tall = kept + Rim + (int)MathF.Ceiling(face.Wide / 2f * slope);
        var done = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                int fx = x - Rim, fy = y - Rim;
                if (fy >= kept - (fx - face.Wide / 2f) * slope)
                    continue;
                Color c = face.At(fx, fy);
                if (c.A > 100)
                {
                    done[y * wide + x] = c;
                    continue;
                }
                int near = 99;
                for (int dy = -Rim; dy <= Rim; dy++)
                {
                    for (int dx = -Rim; dx <= Rim; dx++)
                    {
                        if (dx * dx + dy * dy < near && face.At(fx + dx, fy + dy).A > 100)
                            near = dx * dx + dy * dy;
                    }
                }
                if (near <= Rim * Rim + 1)
                    done[y * wide + x] = near <= 5 ? Color.White : edge;
            }
        }
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        texture.SetData(done);
        return texture;
    }
}
