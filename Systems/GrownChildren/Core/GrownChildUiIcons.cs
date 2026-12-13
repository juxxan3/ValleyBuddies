using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.0 Native item icon resolved ONCE (layout / page refresh) from <see cref="ItemRegistry"/> (vanilla
/// <c>Maps/springobjects</c> / <c>TileSheets/Craftables</c> sprites) so menus can draw it every frame with
/// 0 allocations, 0 RenderTarget2D and no texture ownership (vanilla textures are never disposed here).
/// </summary>
public readonly struct GrownChildUiIcon
{
    public readonly Texture2D? Texture;
    public readonly Rectangle Source;

    public GrownChildUiIcon(Texture2D? texture, Rectangle source)
    {
        Texture = texture;
        Source = source;
    }

    public bool IsValid => Texture != null && !Texture.IsDisposed && Source.Width > 0 && Source.Height > 0;

    public static GrownChildUiIcon FromCursors(Rectangle source) => new(Game1.mouseCursors, source);

    /// <summary>Resolves a qualified item id (e.g. <c>(O)24</c>, <c>(BC)12</c>) to its native sprite. Never per frame.</summary>
    public static GrownChildUiIcon FromItem(string qualifiedItemId)
    {
        try
        {
            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(qualifiedItemId);
            return new GrownChildUiIcon(data.GetTexture(), data.GetSourceRect());
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][UI] Icon '{qualifiedItemId}' unavailable: {ex.Message}", LogLevel.Trace);
            return default;
        }
    }

    /// <summary>Draws the icon centered inside <paramref name="dest"/>, keeping its aspect ratio (pixel-perfect integer-ish scale).</summary>
    public void DrawFitted(SpriteBatch b, Rectangle dest, Color tint)
    {
        if (!IsValid || dest.Width <= 0 || dest.Height <= 0)
            return;
        float scale = Math.Min(dest.Width / (float)Source.Width, dest.Height / (float)Source.Height);
        float w = Source.Width * scale;
        float h = Source.Height * scale;
        b.Draw(Texture, new Vector2(dest.X + (dest.Width - w) / 2f, dest.Y + (dest.Height - h) / 2f), Source, tint, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.9f);
    }
}
