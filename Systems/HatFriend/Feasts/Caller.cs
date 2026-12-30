using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Childhood;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>A friend who came for a moment, only for the eyes of this screen: the real one goes on with their day.</summary>
internal sealed class Caller : ScreenBody
{
    private readonly NPC _real;

    internal Caller(NPC real, GameLocation place, Vector2 at)
        : base(new AnimatedSprite("Characters\\Toddler", 0, 16, 32), place, at, "vb_caller_" + real.Name, real.displayName)
    {
        _real = real;
        Sprite.spriteTexture = real.Sprite.Texture;
        Portrait = real.Portrait;
    }

    internal void Draw(SpriteBatch b)
    {
        if (_real.Sprite?.Texture is not { IsDisposed: false } sheet || !Utility.isOnScreen(Position, 160))
            return;
        int row = FacingDirection switch { 0 => 2, 1 => 1, 3 => 3, _ => 0 };
        float layer = (Position.Y + 32f) / 10000f;
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, Position);
        b.Draw(Game1.shadowTexture, at + new Vector2(32f, 44f), null, Color.White * 0.9f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), 3.4f, SpriteEffects.None, layer - 1E-05f);
        b.Draw(sheet, at + new Vector2(0f, -80f + Hop), new Rectangle(0, row * 32, 16, 32), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer);
    }
}

/// <summary>Where the top of the head is in each picture of an animal or of a neighbor: it is looked for once.</summary>
internal static class Heads
{
    private const int Anywhere = 9;
    private static readonly Dictionary<(Texture2D, Rectangle, int), Point> Known = new();

    internal static void Forget() => Known.Clear();

    /// <param name="side">Where the face is in the picture: 1 on the right, -1 on the left, 0 in the middle. Nothing for whoever stands on two feet.</param>
    internal static Point Of(Texture2D sheet, Rectangle piece, int side = Anywhere)
    {
        if (Known.TryGetValue((sheet, piece, side), out Point head))
            return head;
        if (Known.Count > 600)
            Known.Clear();
        head = new Point(piece.Width / 2, 0);
        if (sheet.Bounds.Contains(piece) && piece is { Width: > 0, Height: > 0 })
        {
            var dots = new Color[piece.Width * piece.Height];
            sheet.GetData(0, piece, dots, 0, dots.Length);
            bool IsFull(int x, int y) => dots[y * piece.Width + x].A > 120;
            int[] wide = Enumerable.Range(0, piece.Width).Where(x => Enumerable.Range(0, piece.Height).Any(y => IsFull(x, y))).ToArray();
            if (wide.Length > 0)
            {
                // only the third of the body where the face is: the back of a sheep is higher than its head
                int part = side == Anywhere ? wide.Length : Math.Max(4, wide.Length * 2 / 5), from = side < 0 ? 0 : side > 0 ? wide.Length - part : (wide.Length - part) / 2;
                int[] look = wide.Skip(Math.Max(0, from)).Take(part).ToArray();
                for (int y = 0; y < piece.Height; y++)
                {
                    int[] row = look.Where(x => IsFull(x, y)).ToArray();
                    if (row.Length < (side == Anywhere ? 3 : 2))
                        continue;
                    head = new Point(side == 0 ? (look[0] + look[^1] + 1) / 2 : (row[0] + row[^1] + 1) / 2, y);
                    break;
                }
            }
        }
        return Known[(sheet, piece, side)] = head;
    }
}
