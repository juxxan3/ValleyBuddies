using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>The drawings the children make with their crayons: one for each hero of the stories, and some of their own life.</summary>
internal static class Crayons
{
    internal const int Wide = 30, Tall = 24;
    private const int InRow = 5;

    /// <summary>After the heroes, in the order of the sheet.</summary>
    private static readonly string[] Own = { "mom", "dad", "home", "school", "storm", "grandpa", "night", "steps", "ride", "hide", "tooth", "grown", "date", "supper", "ring", "wedding", "quarrel", "news", "birth", "shop", "rain", "shopyear", "market", "hug", "album", "peek", "homework", "friends", "essay", "diploma", "lend", "walk", "learn" };

    internal static Texture2D Sheet => WardrobeModule.Art("assets/evening/drawings.png");

    internal static Rectangle? Piece(string what)
    {
        int which = Array.IndexOf(StoryShelf.Heroes, what);
        if (which < 0 && Array.IndexOf(Own, what) is var own and >= 0)
            which = StoryShelf.Heroes.Length + own;
        return which < 0 ? null : new Rectangle(which % InRow * Wide, which / InRow * Tall, Wide, Tall);
    }

    internal static void Draw(SpriteBatch b, string what, Vector2 middle, float size, float turn = 0f, float strength = 1f)
    {
        if (Piece(what) is { } piece)
            b.Draw(Sheet, new Vector2(MathF.Round(middle.X), MathF.Round(middle.Y)), piece, Color.White * strength, turn, new Vector2(Wide / 2f, Tall / 2f), size, SpriteEffects.None, 1f);
    }
}
