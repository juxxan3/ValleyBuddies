using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>Whoever a story can be about, with the pictures that the game itself has of them.</summary>
internal static class StoryCast
{
    private static readonly Dictionary<string, Texture2D> Sheets = new(StringComparer.Ordinal);

    internal static Texture2D Sheet(string name)
    {
        if (!Sheets.TryGetValue(name, out Texture2D? sheet) || sheet.IsDisposed)
            Sheets[name] = sheet = Game1.content.Load<Texture2D>(name);
        return sheet;
    }

    /// <summary>Another language or another mod may bring other pictures.</summary>
    internal static void Forget() => Sheets.Clear();

    /// <param name="feet">The point under their feet.</param>
    /// <param name="size">1 is their size in a story.</param>
    /// <param name="px">The side of a square of the room, in pixels.</param>
    /// <param name="step">Which of the four pictures of their walk.</param>
    internal static void Draw(SpriteBatch b, string hero, Vector2 feet, float size, int px, double age, int step, bool isMoving, float strength)
    {
        Texture2D sheet;
        Rectangle source;
        float scale = 2f, foot = 0f;
        switch (hero)
        {
            case "hen":
                (sheet, source) = (Sheet("Animals\\White Chicken"), new Rectangle(step * 16, 16, 16, 16));
                break;
            case "cow":
                (sheet, source, scale, foot) = (Sheet("Animals\\White Cow"), new Rectangle(step * 32, 32, 32, 32), 1f, 1f);
                break;
            case "rabbit":
                (sheet, source) = (Sheet("Animals\\Rabbit"), new Rectangle(step * 16, 16, 16, 16));
                break;
            case "crab":
                // without its shell: it is a crab at its ease
                (sheet, source) = (Sheet("Characters\\Monsters\\Rock Crab"), new Rectangle(step * 16, 96, 16, 24));
                break;
            case "bee":
                (sheet, source, scale) = (WardrobeModule.Art("assets/evening/story_bits.png"), new Rectangle((int)(age / 90) % 2 * 24, 0, 24, 20), 1f);
                foot = -13f + 3f * MathF.Sin((float)age * 0.005f);
                break;
            default:
                ParsedItemData thing = ItemRegistry.GetDataOrErrorItem(hero switch { "fish" => "(O)145", "octopus" => "(O)149", "pumpkin" => "(O)276", _ => "(BC)8" });
                (sheet, source) = (thing.GetTexture(), thing.GetSourceRect());
                scale = hero == "scarecrow" ? 1f : 2f;
                // whoever has no legs goes in little jumps
                foot = isMoving ? -MathF.Abs(MathF.Sin((float)age * 0.012f)) * 6f : 0f;
                break;
        }
        Vector2 at = feet + new Vector2(0f, foot * px * size);
        b.Draw(sheet, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), source, Color.White * strength, 0f, new Vector2(source.Width / 2f, source.Height), scale * size * px, SpriteEffects.None, 1f);
    }
}
