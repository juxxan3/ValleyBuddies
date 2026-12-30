using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>Something that is seen in the room while a mishap lasts, and that perhaps can be touched. It is never in the save.</summary>
internal sealed class Thing
{
    /// <summary>A piece of the sheet, or the id of an item of the game, like "(O)176".</summary>
    internal string Picture;

    /// <summary>The point of the floor where it stands, in pixels of the map.</summary>
    internal Vector2 At;

    /// <summary>How high over that point it is, and how much further in front it is drawn.</summary>
    internal float Height, Front;
    internal float Scale = 4f, Turn, Alpha = 1f;
    internal int Frame;

    /// <summary>How long each picture lasts, in milliseconds; nothing for a still one.</summary>
    internal double Pace;
    internal bool IsTurned, HasShadow, CanTouch, HasArrow = true;
    internal Vector2 Press = Vector2.One;

    /// <summary>For what has no picture of its own, like a piece of furniture: where it can be touched.</summary>
    internal Rectangle? Area;

    /// <summary>When it came, and until when it shakes, in the time of its scene.</summary>
    internal double Born, ShakesUntil;

    /// <summary>What it is for its scene.</summary>
    internal int Number;
    internal string Tag = string.Empty;

    /// <summary>For what the sheet does not have. It gets the point of the floor on the screen, and its layer.</summary>
    internal Action<SpriteBatch, Thing, Vector2, float, double>? Paint;

    internal Thing(string picture, Vector2 at) => (Picture, At) = (picture, at);

    private Vector2 Size => MishapArt.Pieces.TryGetValue(Picture, out var piece) ? new Vector2(piece.Width, piece.Height) * Scale : new Vector2(16f * Scale);

    /// <summary>What is seen of it, in pixels of the map.</summary>
    internal Rectangle Seen
    {
        get
        {
            if (Area is { } area)
                return area;
            Vector2 size = Size;
            return new Rectangle((int)(At.X - size.X / 2f), (int)(At.Y - Height - size.Y), (int)size.X, (int)size.Y);
        }
    }

    internal void Draw(SpriteBatch b, double clock)
    {
        if (Alpha <= 0f || Picture.Length == 0 && Paint == null)
            return;
        Vector2 floor = Game1.GlobalToLocal(Game1.viewport, At);
        float layer = Math.Clamp((At.Y + Front) / 10000f, 0.0001f, 0.999f);
        if (HasShadow)
            b.Draw(Game1.shadowTexture, floor, null, Color.White * (0.7f * Alpha), 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), Math.Max(1.2f, 3f - Height / 80f), SpriteEffects.None, layer - 2E-06f);
        if (Paint != null)
        {
            Paint(b, this, floor, layer, clock);
            return;
        }
        Vector2 at = floor - new Vector2(clock < ShakesUntil ? MathF.Sin((float)clock / 16f) * 5f : 0f, Height);
        SpriteEffects side = IsTurned ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        if (MishapArt.Pieces.TryGetValue(Picture, out var piece))
        {
            Rectangle source = piece.Frame(Pace > 0 ? Frame + (int)((clock - Born) / Pace) : Frame);
            b.Draw(MishapArt.Sheet, at - new Vector2(0f, piece.Height * Scale * Press.Y / 2f), source, Color.White * Alpha, Turn, new Vector2(piece.Width, piece.Height) / 2f, Press * Scale, side, layer);
            return;
        }
        ParsedItemData item = ItemRegistry.GetDataOrErrorItem(Picture);
        Rectangle picture = item.GetSourceRect();
        b.Draw(item.GetTexture(), at - new Vector2(0f, picture.Height * Scale * Press.Y / 2f), picture, Color.White * Alpha, Turn, new Vector2(picture.Width, picture.Height) / 2f, Press * Scale, side, layer);
    }

    /// <summary>A little arrow that says: here.</summary>
    internal void DrawArrow(SpriteBatch b, double clock)
    {
        if (!CanTouch || !HasArrow || Alpha <= 0.3f || clock - Born < 500)
            return;
        Rectangle seen = Seen;
        var piece = MishapArt.Pieces["arrow"];
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, new Vector2(seen.Center.X, seen.Top - 10f - MathF.Abs(MathF.Sin((float)clock / 240f)) * 10f));
        b.Draw(MishapArt.Sheet, at, piece.Frame(0), Color.White * 0.95f, 0f, piece.Foot, 3f, SpriteEffects.None, 1f);
    }
}
