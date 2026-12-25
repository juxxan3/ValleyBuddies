using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>What is going to be cooked, with everything that is needed to show it while it is being made.</summary>
internal sealed class Recipe : IDisposable
{
    internal Recipe(int kind, int plate, Morsel main, Morsel? extra)
    {
        (Kind, Plate, Main, Extra) = (kind, plate, main, extra);
        Tint = main.Tint;
        Dish = DishPicture.Of(kind, plate, Tint, CraftCooking.GarnishOf(extra?.Item));
    }

    internal int Kind { get; }

    internal int Plate { get; }

    internal Morsel Main { get; }

    internal Morsel? Extra { get; }

    /// <summary>The color the dish takes.</summary>
    internal Color Tint { get; }

    internal DishPicture Dish { get; }

    internal Morsel FoodOf(int which) => (which & 1) == 1 && Extra != null ? Extra : Main;

    public void Dispose()
    {
        Dish.Dispose();
        Main.Dispose();
        Extra?.Dispose();
    }
}

/// <summary>
/// One of the works of the kitchen. They are done in the painted room itself, in the squares of its painting: the board and
/// the bowl on the marble, the pot and the pan on the fire, the dough on its way from one to the other.
/// </summary>
internal abstract class KitchenWork : HandWork
{
    /// <summary>The stops of the room where a work is done.</summary>
    internal const int Marble = 1, Hearth = 2;

    /// <summary>How many steps there are after the board, whatever the dish is cooked with.</summary>
    internal const int AfterBoard = 3;

    /// <summary>A piece that is waiting to go into the pot.</summary>
    internal readonly record struct Bit(Morsel Food, int Which, Vector2 At);

    protected readonly Recipe Cook;

    protected KitchenWork(Bench bench, Recipe recipe) : base(bench) => Cook = recipe;

    /// <summary>What a kind of dish is cooked with, as the texts of the mod call it.</summary>
    internal static string With(int kind) => kind switch
    {
        2 or 6 or 15 or 16 or 21 or 22 or 23 or 24 => "pot",
        3 or 9 or 18 or 20 => "pan",
        7 or 12 or 13 or 14 or 19 => "bowl",
        _ => "oven",
    };

    internal static KitchenWork Of(Bench bench, Recipe recipe, List<Bit> heap) => With(recipe.Kind) switch
    {
        "pot" => new PotWork(bench, recipe),
        "pan" => new PanWork(bench, recipe),
        "bowl" => new BowlWork(bench, recipe),
        _ => new OvenWork(bench, recipe, heap),
    };

    protected static Texture2D Bits => KitchenArt.Bits;

    /// <summary>Where the room has to be looking.</summary>
    internal abstract int Stop { get; }

    /// <summary>Where the pieces that come through the air fall, or nothing if this work takes them by itself.</summary>
    internal virtual Vector2? Mouth => null;

    /// <summary>One of the pieces has fallen in.</summary>
    internal virtual void Take(Bit bit)
    {
    }

    /// <summary>How far it has gone away, from 0 to 1, once it is done and something else comes to its place.</summary>
    internal float Exit;

    /// <summary>What was made is already under the lid, on its way to the table: only the pan, the bowl or the oven is left.</summary>
    internal bool IsServed;

    protected float Sunk => 150f * Ease(Exit);

    /// <summary>A loose piece by its middle. It only turns by quarters, so its squares stay straight.</summary>
    protected void Chunk(SpriteBatch b, Morsel food, int which, Vector2 at, int quarters = 0, float size = 1f, float strength = 1f, float shadow = 0f)
    {
        Rectangle piece = Morsel.Piece(which);
        var middle = new Vector2(Morsel.ChunkSide / 2f);
        float turn = (quarters & 3) * MathF.PI / 2f;
        if (shadow > 0f)
            Put(b, food.Pieces, piece, at.X + shadow * 0.6f, at.Y + shadow, Color.Black * (0.3f * strength), turn, middle, size);
        Put(b, food.Pieces, piece, at.X, at.Y, Color.White * strength, turn, middle, size);
    }

    protected void Tool(SpriteBatch b, Rectangle piece, Vector2 at, Vector2 pivot, float turn, float strength = 1f, float shadow = 0f) =>
        PutTurned(b, piece, at, pivot, turn, strength, shadow, KitchenArt.BitsAsset);

    protected static Color Shade(Color color, float light) => light >= 0f ? Color.Lerp(color, Color.White, light) : Color.Lerp(color, Night, -light);
}
