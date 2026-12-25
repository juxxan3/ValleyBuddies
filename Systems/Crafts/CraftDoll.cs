using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// The fitting doll of the clothing tables: a copy of the player that wears the piece being painted, walks on the spot
/// and turns around, so the maker sees the piece on a body before spending any cloth. The game itself dresses it: the
/// piece on the table is a real item for as long as the table is open (see <see cref="CraftRegistry.SetLive"/>).
/// </summary>
internal sealed class CraftDoll
{
    private const double TurnEveryMs = 2600;

    private readonly ICraftTrade _trade;
    private readonly CraftRegistry _registry;
    private readonly Farmer _doll;
    private int _facing = 2;
    private double _sinceTurn;

    private CraftDoll(ICraftTrade trade, CraftRegistry registry, Farmer doll)
    {
        _trade = trade;
        _registry = registry;
        _doll = doll;
    }

    /// <summary>A doll for a trade whose pieces are worn. Null for the others, or if the game could not dress one.</summary>
    public static CraftDoll? For(ICraftTrade trade, CraftDesign design)
    {
        CraftRegistry? registry = CraftsModule.Registry;
        if (registry == null || trade.Key is not ("shirt" or "pants" or "hat" or "boots"))
            return null;
        try
        {
            string id = registry.SetLive(trade, design);
            Farmer doll = Game1.player.CreateFakeEventFarmer();
            Item piece = ItemRegistry.Create(trade.Qualifier + id);
            switch (piece)
            {
                case Clothing shirt when trade.Key == "shirt":
                    doll.shirtItem.Value = shirt;
                    break;
                case Clothing pants when trade.Key == "pants":
                    doll.pantsItem.Value = pants;
                    break;
                case Hat hat:
                    doll.hat.Value = hat;
                    break;
                case Boots boots:
                    doll.boots.Value = boots;
                    doll.changeShoeColor(boots.GetBootsColorString());
                    break;
                default:
                    registry.ClearLive(trade);
                    return null;
            }

            doll.UpdateClothing();
            doll.FarmerRenderer.MarkSpriteDirty();
            doll.faceDirection(2);
            return new CraftDoll(trade, registry, doll);
        }
        catch (Exception ex)
        {
            registry.ClearLive(trade);
            ModEntry.ModMonitor?.Log($"[Crafts] The fitting doll could not be dressed ({trade.Key}): {ex.Message}", LogLevel.Trace);
            return null;
        }
    }

    /// <summary>The design changed: the doll's piece is repainted where the game already holds it.</summary>
    public void Repaint(CraftDesign design)
    {
        _registry.SetLive(_trade, design);
        _registry.RepaintShoes(_doll, _trade, design);
        // Shoes and sleeves are painted into the body's own drawing (the game reads the sleeve colours from the shirt),
        // so the body has to be drawn again
        if (_trade.Key is "boots" or "shirt")
            _doll.FarmerRenderer.MarkSpriteDirty();
    }

    public void Turn()
    {
        _facing = (_facing + 3) % 4;      // down, right, up, left
        _sinceTurn = 0;
    }

    public void Update(GameTime time)
    {
        _sinceTurn += time.ElapsedGameTime.TotalMilliseconds;
        if (_sinceTurn >= TurnEveryMs)
            Turn();
        _doll.faceDirection(_facing);
        _doll.FarmerSprite.animate(_facing switch
        {
            0 => FarmerSprite.walkUp,
            1 => FarmerSprite.walkRight,
            3 => FarmerSprite.walkLeft,
            _ => FarmerSprite.walkDown,
        }, time);
    }

    /// <summary>Draws the doll with its feet at the bottom of a box 64 wide and 128 tall.</summary>
    public void Draw(SpriteBatch b, Vector2 position)
    {
        _doll.FarmerRenderer.draw(b, _doll.FarmerSprite.CurrentAnimationFrame, _doll.FarmerSprite.CurrentFrame, _doll.FarmerSprite.SourceRect,
            position, Vector2.Zero, 0.9f, Color.White, 0f, 1f, _doll);
    }

    public void Close() => _registry.ClearLive(_trade);
}
