using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Air.Engine;

namespace ValleyBuddies.Systems.Air.Land;

/// <summary>The dots of the drawings of the game, read once from the graphics card. Only from the main thread.</summary>
internal static class Dots
{
    /// <summary>A sheet and how wide it is. The dots are shared: nobody writes on them.</summary>
    public readonly record struct Sheet(uint[] Art, int Wide)
    {
        public int Tall => Art.Length / Math.Max(1, Wide);

        public bool Has(Rectangle cut) => cut.X >= 0 && cut.Y >= 0 && cut.Width > 0 && cut.Height > 0 && cut.Right <= Wide && cut.Bottom <= Tall;
    }

    private static readonly Dictionary<Texture2D, Sheet> Read = new();

    /// <summary>The dots of a sheet; an empty one when they cannot be read.</summary>
    public static Sheet Of(Texture2D? texture)
    {
        if (texture == null || texture.IsDisposed || texture.Format != SurfaceFormat.Color)
            return new Sheet(Array.Empty<uint>(), 1);
        if (Read.TryGetValue(texture, out Sheet known))
            return known;
        var art = new uint[texture.Width * texture.Height];
        texture.GetData(art);
        return Read[texture] = new Sheet(art, texture.Width);
    }

    /// <summary>A piece of a sheet, dyed if it has to be.</summary>
    public static uint[] Cut(in Sheet sheet, Rectangle from, uint dye = uint.MaxValue)
    {
        var piece = new uint[from.Width * from.Height];
        if (!sheet.Has(from))
            return piece;
        for (int y = 0; y < from.Height; y++)
            Array.Copy(sheet.Art, (from.Y + y) * sheet.Wide + from.X, piece, y * from.Width, from.Width);
        if (dye != uint.MaxValue)
        {
            for (int k = 0; k < piece.Length; k++)
                piece[k] = Ink.Dyed(piece[k], dye);
        }
        return piece;
    }

    /// <summary>They take a lot of room: they are let go as soon as the last island is read.</summary>
    public static void Forget() => Read.Clear();
}
