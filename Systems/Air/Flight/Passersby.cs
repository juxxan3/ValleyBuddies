using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Monsters;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Land;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// Whoever is down there right now, going about their day: the neighbors, the animals of the farm and the pets. They are where
/// the game says, and they are seen from the side from which one is looking.
/// </summary>
internal sealed class Passersby
{
    /// <summary>Farther than this nobody can be told from a flower.</summary>
    private const float Sight = 64f;

    private readonly Dictionary<(Texture2D, Rectangle), Picture?> _known = new();
    private readonly List<Piece> _pool = new();
    private int _used, _fresh;
    private float _nearest;

    /// <summary>A neighbor that is so near and so in sight that anybody would say hello.</summary>
    public NPC? Seen { get; private set; }

    /// <param name="but">Who is not down there, although the game thinks so: whoever is flying.</param>
    public void Gather(Archipelago sky, Scene scene, Func<Character, bool> but)
    {
        (_used, _fresh, _nearest, Seen) = (0, 3, 26f, null);
        var eye = new Vector2(scene.Lens.X, scene.Lens.Y);
        int quarter = (int)MathF.Round(scene.Lens.Heading / MathHelper.PiOver2) & 3;
        foreach (Haven haven in sky.All)
        {
            if (haven.Shown is not { } island || haven.Plot.Away(eye.X, eye.Y) > Sight || Atlas.Today(haven.Plot.Name) is not { } place)
                continue;
            foreach (NPC who in place.characters)
            {
                if (!who.IsInvisible && !but(who))
                    Add(who, who is not (Horse or Monster), false, island, eye, quarter, scene);
            }
            foreach (FarmAnimal animal in place.animals.Values)
                Add(animal, true, animal.GetAnimalData()?.UseFlippedRightForLeft ?? false, island, eye, quarter, scene);
        }
    }

    /// <param name="turns">Its sheet has a row for each side, as those of the neighbors do.</param>
    /// <param name="mirrors">It has no row for the left: it is the one of the right in a mirror.</param>
    private void Add(Character who, bool turns, bool mirrors, Island island, Vector2 eye, int quarter, Scene scene)
    {
        if (who.Sprite is not { Texture: { IsDisposed: false } sheet } sprite)
            return;
        Rectangle box = who.GetBoundingBox();
        float x = island.X + box.Center.X / 64f, y = island.Y + box.Bottom / 64f;
        if (!island.Has(x, y) || Vector2.DistanceSquared(eye, new Vector2(x, y)) > Sight * Sight)
            return;

        Rectangle from = sprite.SourceRect;
        bool flip = who.flip;
        if (turns && sprite.currentFrame < 16)
        {
            int seen = (who.FacingDirection - quarter + 4) & 3, row = seen switch { 0 => 2, 1 => 1, 2 => 0, _ => mirrors ? 1 : 3 }, columns = Math.Max(1, sheet.Width / Math.Max(1, sprite.SpriteWidth));
            int frame = row * 4 + (sprite.currentFrame & 3);
            from = new Rectangle(frame % columns * sprite.SpriteWidth, frame / columns * sprite.SpriteHeight, sprite.SpriteWidth, sprite.SpriteHeight);
            flip = mirrors && seen == 3;
        }
        if (Of(sheet, from) is not { } art)
            return;
        if (_used == _pool.Count)
            _pool.Add(new Piece { Shape = Shape.Stand });
        Piece piece = _pool[_used++];
        (piece.Art, piece.X, piece.Foot, piece.Base, piece.Flip) = (art, x, y, island.HighAt(x, y - 0.1f), flip);
        (piece.Half, piece.High) = (art.Wide[0] / 2f / Island.T, art.Tall[0] / (float)Island.T);
        scene.Folk.Add(piece);
        if (who is not NPC { IsVillager: true } friend || !Game1.player.friendshipData.ContainsKey(friend.Name))
            return;
        float dx = x - eye.X, dy = y - eye.Y, away = MathF.Sqrt(dx * dx + dy * dy);
        if (away < _nearest && dx * scene.Lens.AheadX + dy * scene.Lens.AheadY > away * 0.7f)
            (Seen, _nearest) = (friend, away);
    }

    /// <summary>The picture of somebody. Only a few new ones are read in each frame, so nobody notices.</summary>
    private Picture? Of(Texture2D sheet, Rectangle from)
    {
        if (_known.TryGetValue((sheet, from), out Picture? art))
            return art;
        if (_fresh-- <= 0)
            return null;
        if (_known.Count > 700)
            _known.Clear();
        Dots.Sheet dots = Dots.Of(sheet);
        return _known[(sheet, from)] = dots.Has(from) ? new Picture(Dots.Cut(dots, from), from.Width, from.Height) : null;
    }
}
