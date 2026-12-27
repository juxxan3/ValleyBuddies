using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// The small photo that every star keeps: what the game has just drawn around the two of them, one pixel for each pixel of
/// its art, with at most sixty-four colors, so a whole sky of photos weighs less than a single screenshot.
/// </summary>
internal static class SkyShot
{
    internal const int Wide = 96, Tall = 64;

    private const int Pixel = 4, MostColors = 64;
    private const byte Version = 1;

    private sealed class Wanted
    {
        public NPC? Who;
        public Action<string?> Keep = null!;
        public Vector2? Middle;
        public string? Photo;
        public bool Taken;
        public int Frames;
    }

    /// <summary>Two companions can live something at once: one photo in each drawing of the world.</summary>
    private static readonly PerScreen<Queue<Wanted>> Next = new(() => new Queue<Wanted>());
    private static IMonitor? _monitor;

    internal static void Initialize(IMonitor monitor) => _monitor = monitor;

    /// <summary>
    /// Asks for a photo with somebody. It is taken the next time the world is drawn, before the clouds go on top of it, and
    /// handed over right after; without one (null) if this computer cannot read its own screen. With a middle of its own, in
    /// pixels of the world, it is a photo of what they are playing, with everything that game draws over the world.
    /// </summary>
    internal static void Ask(NPC who, Action<string?> keep, Vector2? middle = null)
    {
        Next.Value.Enqueue(new Wanted { Who = who, Keep = keep, Middle = middle });
    }

    /// <summary>Asks for a photo of a scene, around a place of the world: its people are actors, and they are not on any map.</summary>
    internal static void AskScene(Vector2 middle, Action<string?> keep) => Next.Value.Enqueue(new Wanted { Keep = keep, Middle = middle });

    /// <summary>Called when the world is finished and nothing of this mod floats over it yet, and again when a game has been drawn on it.</summary>
    internal static void TakeIfAsked(SpriteBatch b, bool playing = false)
    {
        if (!Next.Value.TryPeek(out Wanted? wanted) || wanted.Taken || wanted.Middle.HasValue != playing)
            return;
        wanted.Taken = true;
        if (wanted.Who != null && !ReferenceEquals(wanted.Who.currentLocation, Game1.player.currentLocation))
            return;
        try
        {
            wanted.Photo = Read(b, wanted.Middle ?? (Game1.player.getStandingPosition() + wanted.Who!.getStandingPosition()) / 2f - new Vector2(0f, 40f));
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[Sky] The photo of this moment could not be taken: {ex.Message}", LogLevel.Trace);
        }
    }

    /// <summary>Hands over the photo once it is taken. Without a drawn frame in a while, the moment goes on without it.</summary>
    internal static void Tick()
    {
        if (!Next.Value.TryPeek(out Wanted? wanted) || !wanted.Taken && ++wanted.Frames <= 30)
            return;
        Next.Value.Dequeue();
        wanted.Keep(wanted.Photo);
    }

    internal static void Forget() => Next.ResetAllScreens();

    // ------------------------------------------------------------------ reading the screen
    private static string? Read(SpriteBatch b, Vector2 middle)
    {
        GraphicsDevice device = Game1.graphics.GraphicsDevice;
        Texture2D? world = Game1.game1.ShouldDrawOnBuffer() ? Game1.game1.screen : null;
        int width = world?.Width ?? device.PresentationParameters.BackBufferWidth, height = world?.Height ?? device.PresentationParameters.BackBufferHeight;

        // on the grid of the tiles, so no pixel of the art is cut in half; near an edge the photo slides to stay inside
        Vector2 origin = Game1.GlobalToLocal(Game1.viewport, Vector2.Zero);
        int left = (int)MathF.Floor((middle.X - Wide * Pixel / 2f) / Pixel) * Pixel + (int)origin.X;
        int top = (int)MathF.Floor((middle.Y - Tall * Pixel / 2f) / Pixel) * Pixel + (int)origin.Y;
        left += (Math.Clamp(left, 0, Math.Max(0, width - Wide * Pixel)) - left) / Pixel * Pixel;
        top += (Math.Clamp(top, 0, Math.Max(0, height - Tall * Pixel)) - top) / Pixel * Pixel;
        var area = Rectangle.Intersect(new Rectangle(left, top, Wide * Pixel, Tall * Pixel), new Rectangle(0, 0, width, height));
        if (area.Width < Wide * 2 || area.Height < Tall * 2)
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

        var small = new Color[Wide * Tall];
        for (int y = 0; y < Tall; y++)
        {
            int row = Math.Clamp(top + y * Pixel + 2 - area.Y, 0, area.Height - 1) * area.Width;
            for (int x = 0; x < Wide; x++)
                small[y * Wide + x] = read[row + Math.Clamp(left + x * Pixel + 2 - area.X, 0, area.Width - 1)];
        }
        return Pack(small);
    }

    // ------------------------------------------------------------------ as text
    private readonly record struct Shade(int Key, int Count, int R, int G, int B);

    /// <summary>The colors that are needed the most, found by cutting the box of all of them in halves.</summary>
    private static List<Color> PaletteOf(Color[] pixels)
    {
        var counts = new Dictionary<int, int>();
        foreach (Color c in pixels)
        {
            int key = c.R >> 2 << 12 | c.G >> 2 << 6 | c.B >> 2;
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        var all = new List<Shade>(counts.Count);
        foreach (var pair in counts)
            all.Add(new Shade(pair.Key, pair.Value, (pair.Key >> 12 & 63) << 2 | 2, (pair.Key >> 6 & 63) << 2 | 2, (pair.Key & 63) << 2 | 2));

        var boxes = new List<List<Shade>> { all };
        while (boxes.Count < MostColors)
        {
            int best = -1, channel = 0;
            double widest = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2)
                    continue;
                for (int c = 0; c < 3; c++)
                {
                    int low = 255, high = 0, total = 0;
                    foreach (Shade shade in boxes[i])
                    {
                        int value = c == 0 ? shade.R : c == 1 ? shade.G : shade.B;
                        low = Math.Min(low, value);
                        high = Math.Max(high, value);
                        total += shade.Count;
                    }
                    double spread = (high - low) * Math.Sqrt(total);
                    if (spread > widest)
                        (widest, best, channel) = (spread, i, c);
                }
            }
            if (best < 0)
                break;

            List<Shade> box = boxes[best];
            box.Sort((a, z) => channel == 0 ? a.R - z.R : channel == 1 ? a.G - z.G : a.B - z.B);
            int half = 0, sum = 0, cut = 1;
            foreach (Shade shade in box)
                half += shade.Count;
            for (int i = 0; i < box.Count - 1; i++)
            {
                sum += box[i].Count;
                cut = i + 1;
                if (sum * 2 >= half)
                    break;
            }
            boxes.Add(box.GetRange(cut, box.Count - cut));
            box.RemoveRange(cut, box.Count - cut);
        }

        var palette = new List<Color>(boxes.Count);
        foreach (List<Shade> box in boxes)
        {
            long r = 0, g = 0, b = 0, n = 0;
            foreach (Shade shade in box)
            {
                r += (long)shade.R * shade.Count;
                g += (long)shade.G * shade.Count;
                b += (long)shade.B * shade.Count;
                n += shade.Count;
            }
            if (n > 0)
                palette.Add(new Color((int)(r / n), (int)(g / n), (int)(b / n)));
        }
        return palette;
    }

    /// <summary>A photo of <see cref="Wide"/> by <see cref="Tall"/> as a text.</summary>
    internal static string Pack(Color[] pixels)
    {
        List<Color> palette = PaletteOf(pixels);
        var nearest = new Dictionary<int, byte>();
        var marks = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            Color c = pixels[i];
            int key = c.R >> 2 << 12 | c.G >> 2 << 6 | c.B >> 2;
            if (!nearest.TryGetValue(key, out byte mark))
            {
                int close = int.MaxValue;
                for (int p = 0; p < palette.Count; p++)
                {
                    int dr = palette[p].R - c.R, dg = palette[p].G - c.G, db = palette[p].B - c.B, far = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                    if (far < close)
                        (close, mark) = (far, (byte)p);
                }
                nearest[key] = mark;
            }
            marks[i] = mark;
        }

        using var memory = new MemoryStream();
        memory.WriteByte(Version);
        memory.WriteByte(Wide);
        memory.WriteByte(Tall);
        memory.WriteByte((byte)palette.Count);
        foreach (Color c in palette)
        {
            memory.WriteByte(c.R);
            memory.WriteByte(c.G);
            memory.WriteByte(c.B);
        }
        using (var squeeze = new DeflateStream(memory, CompressionLevel.Optimal, leaveOpen: true))
            squeeze.Write(marks, 0, marks.Length);
        return Convert.ToBase64String(memory.ToArray());
    }

    /// <summary>The picture of a photo, or null when it cannot be read. Whoever asks for it throws it away.</summary>
    internal static Texture2D? Develop(string photo)
    {
        try
        {
            using var memory = new MemoryStream(Convert.FromBase64String(photo));
            if (memory.ReadByte() != Version)
                return null;
            int width = memory.ReadByte(), height = memory.ReadByte(), colors = memory.ReadByte();
            if (width < 8 || height < 8 || colors < 1)
                return null;
            var palette = new Color[colors];
            for (int i = 0; i < colors; i++)
                palette[i] = new Color(memory.ReadByte(), memory.ReadByte(), memory.ReadByte());

            var pixels = new Color[width * height];
            using (var open = new DeflateStream(memory, CompressionMode.Decompress))
            {
                for (int i = 0; i < pixels.Length; i++)
                {
                    int mark = open.ReadByte();
                    pixels[i] = mark >= 0 && mark < colors ? palette[mark] : Color.Black;
                }
            }
            var picture = new Texture2D(Game1.graphics.GraphicsDevice, width, height);
            picture.SetData(pixels);
            return picture;
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[Sky] A photo could not be read: {ex.Message}", LogLevel.Trace);
            return null;
        }
    }
}
