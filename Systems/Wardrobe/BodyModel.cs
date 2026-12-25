using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// Somebody who tries on a piece that is still on the table: a small sheet of their own, with the four sides and the four
/// steps of a walk, painted again every time the piece changes. What they wear in the valley is not touched.
/// </summary>
internal sealed class BodyModel : IDisposable
{
    private const int Wide = 64;

    private readonly Color[] _bare;
    private Texture2D? _sheet;
    private WardrobeModule.Fit? _fit;
    private HatCut? _hat;

    private BodyModel(NPC who, Color[] bare, int tall)
    {
        Who = who;
        _bare = bare;
        Tall = tall;
    }

    internal NPC Who { get; }

    /// <summary>The height of their pictures.</summary>
    internal int Tall { get; }

    /// <summary>A model for this person, or nothing when their pictures cannot be dressed.</summary>
    internal static BodyModel? Of(NPC who) => WardrobeModule.Bare(who, out int tall) is { } bare ? new BodyModel(who, bare, tall) : null;

    internal void Wear(Item piece)
    {
        Outfit outfit = WardrobeModule.With(Who.Name, piece);
        Color[] painted = WardrobeModule.TryOn(Who.Name, _bare, Tall, outfit, out _fit);
        _hat = outfit.Hat;
        _sheet ??= new Texture2D(Game1.graphics.GraphicsDevice, Wide, Tall * 4);
        _sheet.SetData(painted);
    }

    /// <summary>Draws one picture of the walk by the point between the feet.</summary>
    /// <param name="facing">0 the front, 1 the right, 2 the back, 3 the left.</param>
    internal void Draw(SpriteBatch b, int facing, int step, Vector2 feet, float scale, Color tint)
    {
        if (_sheet == null)
            return;
        var source = new Rectangle(step * 16, facing * Tall, 16, Tall);
        Vector2 at = feet - new Vector2(8f, Tall) * scale;
        b.Draw(_sheet, at, source, tint, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.9f);
        if (_hat != null && _fit != null)
            WardrobeModule.DrawBrim(b, _hat, _fit, source, at, 0f, Vector2.Zero, scale, false, tint, 0.9f);
    }

    public void Dispose()
    {
        _sheet?.Dispose();
        _sheet = null;
    }
}
