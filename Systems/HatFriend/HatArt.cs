using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>What the cloud looks like at this moment: the name of each piece of her sheet.</summary>
internal sealed class HatLook
{
    internal string Eyes = "open", Mouth = "smile", Hat = HatArt.Straw;

    /// <summary>What her arms do; what goes in front of her face; tears or sweat; and what is pinned to the hat.</summary>
    internal string? Arms, Front, Wet, Pin;
    internal bool IsGray, HasBoots = true, HasScarf, HasHat = true;
    internal int Boots;

    /// <summary>A hen, a cake: what she has turned herself into.</summary>
    internal string? Shape;

    /// <summary>The face of every day, with the hat and the scarf that she already had on.</summary>
    internal void Calm()
    {
        (Eyes, Mouth, Arms, Front, Wet, Shape) = ("open", "smile", null, null, null, null);
        (IsGray, HasBoots, HasHat, Boots) = (false, true, true, 0);
    }

    internal void Wear(string eyes, string mouth, string? arms = null) => (Eyes, Mouth, Arms) = (eyes, mouth, arms);
}

/// <summary>The cloud with the straw hat, drawn out of loose pieces: each of them fills the same square, so they fit one over another.</summary>
internal static class HatArt
{
    internal const string Straw = "straw";
    internal const int Cell = 48;

    /// <summary>From the middle of the body, which is what she turns around, to the soles of her boots.</summary>
    internal const float Under = 16f;
    private const int Columns = 10;
    private const float Step = 1.5E-07f;
    private static readonly Vector2 Middle = new(24f, 30f);

    private static readonly Dictionary<string, Rectangle> Places = Find(
        "tears sweat body0 gray0 body1 gray1 body2 gray2 body3 gray3 open closed half happy big sad sly tight serious left right up down smile side flat a ah o oh laugh frown wavy straw straw_snow wave0 wave1 raised carry chest cover "
        + "boots0 boots1 boots2 boots3 suitcase suitcase_open snowball hearts stars wink dizzy glasses nightcap party umbrella scarf flower leaf book mug");

    private static readonly string[] Bodies = { "body0", "body1", "body2", "body3" }, Grays = { "gray0", "gray1", "gray2", "gray3" }, Soles = { "boots0", "boots1", "boots2", "boots3" };

    private static Dictionary<string, Rectangle> Find(string names)
    {
        var places = new Dictionary<string, Rectangle>(StringComparer.Ordinal);
        foreach (string name in names.Split(' '))
            places[name] = new Rectangle(places.Count % Columns * Cell, places.Count / Columns * Cell, Cell, Cell);
        return places;
    }

    internal static Texture2D Sheet => WardrobeModule.Art("assets/clouds/hat_cloud.png");

    internal static Rectangle Piece(string name) => Places.TryGetValue(name, out Rectangle place) ? place : Rectangle.Empty;

    /// <summary>How tall she is with what she wears, in pixels of the world.</summary>
    internal static int TallOf(HatLook look) => look.Shape != null ? 150 : look.Front == "umbrella" ? 184 : look.Hat switch { "nightcap" => 152, "party" => 176, Straw => 134, _ => 142 };

    /// <param name="feet">On the window, the point under her boots.</param>
    /// <param name="press">How wide and how tall she is right now, for a jump or a breath.</param>
    internal static void Draw(SpriteBatch b, HatLook look, Vector2 feet, float size, double age, float layer, float strength = 1f, float turn = 0f, Vector2? press = null, bool isTurned = false)
    {
        Vector2 scale = (press ?? Vector2.One) * size, at = feet - new Vector2(0f, Under * scale.Y);
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
        Texture2D sheet = Sheet;
        Color tint = Color.White * strength;
        SpriteEffects side = isTurned ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        float over = 0f;

        // what she breathes lifts the hat a dot
        int puff = (int)(age / 240) % 4;
        float lift = puff is 1 or 2 ? 1f : 0f;

        void Put(string? name, float up = 0f)
        {
            if (name == null || !Places.TryGetValue(name, out Rectangle piece))
                return;
            b.Draw(sheet, at, piece, tint, turn, Middle + new Vector2(0f, up), scale, side, layer + over);
            over += Step;
        }

        if (look.Shape is { } shape)
        {
            HatShapes.Draw(b, shape, look, at, scale, layer, tint, turn, side);
            return;
        }
        if (look.HasBoots)
            Put(Soles[look.Boots & 3]);
        Put(look.IsGray ? Grays[puff] : Bodies[puff]);
        if (look.HasScarf)
            Put("scarf");
        Put(look.Wet);
        bool blinks = look.Eyes is "open" or "left" or "right" or "up" or "down" or "big" && age % 3700 < 115;
        Put(blinks ? "closed" : look.Eyes);
        Put(look.Mouth);
        if (look.Arms != "raised" && look.Front is not ("glasses" or "umbrella"))
            Put(look.Front);
        Put(look.Arms);
        if (look.Front == "glasses")
            Put("glasses");
        if (look.HasHat)
            DrawHat(b, look.Hat, look.Pin, at, scale, layer + over, tint, turn, side, lift);
        over += Step * 3f;
        if (look.Front == "umbrella")
            Put("umbrella", lift);
    }

    /// <summary>Her own hat, or one of the game that somebody has given her.</summary>
    internal static void DrawHat(SpriteBatch b, string hat, string? pin, Vector2 middle, Vector2 scale, float layer, Color tint, float turn, SpriteEffects side, float lift)
    {
        if (!hat.StartsWith("(H)", StringComparison.Ordinal))
        {
            b.Draw(Sheet, middle, Piece(hat), tint, turn, Middle + new Vector2(0f, lift), scale, side, layer);
            if (pin != null && hat == Straw)
                b.Draw(Sheet, middle, Piece(pin), tint, turn, Middle + new Vector2(0f, lift), scale, side, layer + Step);
            return;
        }
        var data = ItemRegistry.GetDataOrErrorItem(hat);
        Rectangle source = data.GetSourceRect();
        // the hats of the game are painted with room for a whole head: this is where it goes in
        b.Draw(data.GetTexture(), middle, new Rectangle(source.X, source.Y, 20, 20), tint, turn, new Vector2(side == SpriteEffects.None ? 10f : 9f, 20f + lift), scale, side, layer);
    }
}
