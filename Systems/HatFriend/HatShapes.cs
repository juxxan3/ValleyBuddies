using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// The things that she turns herself into. Each one is made here out of a picture of the game: its shape is filled with cloud, so
/// it also follows whatever mod has changed that picture.
/// </summary>
internal static class HatShapes
{
    internal static readonly string[] All = { "hen", "cat", "dog", "fish", "cow", "cake", "rabbit" };

    /// <summary>What nobody would say that she is, for the questions.</summary>
    internal static readonly string[] Others = { "boot", "pumpkin" };

    private sealed record Shape(Texture2D Picture, Vector2 Top, int Feet);

    private static readonly Dictionary<string, Shape?> Made = new(StringComparer.Ordinal);
    private static readonly Color[] Tones = { new(74, 100, 150), new(158, 186, 224), new(206, 224, 244), new(232, 242, 253), Color.White };

    internal static void Forget()
    {
        foreach (Shape? one in Made.Values)
            one?.Picture.Dispose();
        Made.Clear();
    }

    private static Shape? Of(string what)
    {
        if (Made.TryGetValue(what, out Shape? made) && made is not { Picture.IsDisposed: true })
            return made;
        try
        {
            made = Make(what);
        }
        catch (Exception ex)
        {
            Quiet.Note(ex);
            made = null;
        }
        return Made[what] = made;
    }

    private static (Texture2D Sheet, Rectangle Source) From(string what)
    {
        static Texture2D Load(string name) => Game1.content.Load<Texture2D>(name);
        static (Texture2D, Rectangle) Thing(string id)
        {
            var data = ItemRegistry.GetDataOrErrorItem(id);
            return (data.GetTexture(), data.GetSourceRect());
        }
        return what switch
        {
            "hen" => (Load("Animals\\White Chicken"), new Rectangle(0, 16, 16, 16)),
            "rabbit" => (Load("Animals\\Rabbit"), new Rectangle(0, 16, 16, 16)),
            "cow" => (Load("Animals\\White Cow"), new Rectangle(0, 32, 32, 32)),
            "cat" => (Load("Animals\\cat"), new Rectangle(64, 128, 32, 32)),
            "dog" => (Load("Animals\\dog"), new Rectangle(0, 32, 32, 32)),
            "fish" => Thing("(O)142"),
            "pumpkin" => Thing("(O)276"),
            _ => Thing("(O)221")
        };
    }

    private static Shape Make(string what)
    {
        (Texture2D sheet, Rectangle source) = From(what);
        source = Rectangle.Intersect(source, sheet.Bounds);
        var dots = new Color[source.Width * source.Height];
        sheet.GetData(0, source, dots, 0, dots.Length);

        // small things are made twice as large, so that all of them are about as big as she is
        int times = source.Width <= 16 ? 2 : 1, wide = source.Width * times + 6, tall = source.Height * times + 6;
        var isIn = new bool[wide * tall];
        var isDark = new bool[wide * tall];
        for (int y = 0; y < source.Height * times; y++)
        {
            for (int x = 0; x < source.Width * times; x++)
            {
                Color dot = dots[y / times * source.Width + x / times];
                if (dot.A < 120)
                    continue;
                int at = (y + 3) * wide + x + 3;
                isIn[at] = true;
                isDark[at] = dot.R * 3 + dot.G * 5 + dot.B * 2 < 1050;
            }
        }

        // a few round puffs along the edge: a cloud has no corners
        var soft = (bool[])isIn.Clone();
        for (int y = 3; y < tall - 3; y++)
        {
            for (int x = 3; x < wide - 3; x++)
            {
                if (!isIn[y * wide + x] || isIn[y * wide + x - 1] && isIn[y * wide + x + 1] && isIn[(y - 1) * wide + x] || (x * 7 + y * 5) % 6 != 0)
                    continue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                        soft[(y + dy) * wide + x + dx] = true;
                }
            }
        }

        var art = new Color[wide * tall];
        var top = new Vector2(wide / 2f, tall);
        int feet = 0;
        bool In(int x, int y) => x >= 0 && y >= 0 && x < wide && y < tall && soft[y * wide + x];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                if (!In(x, y))
                {
                    if (In(x - 1, y) || In(x + 1, y) || In(x, y - 1) || In(x, y + 1))
                        art[y * wide + x] = Tones[0];
                    continue;
                }
                feet = y + 1;
                int tone = !In(x, y + 1) || !In(x, y + 2) ? 1 : !In(x, y + 4) || !In(x + 2, y) ? 2 : (x + y * 3) % 11 == 0 ? 3 : 4;
                if (isDark[y * wide + x] && tone > 1)
                    tone = 1;
                art[y * wide + x] = Tones[tone];
            }
        }

        // where the hat goes: over the highest part
        for (int y = 0; y < tall && top.Y >= tall; y++)
        {
            int first = -1, last = -1;
            for (int x = 0; x < wide; x++)
            {
                if (!soft[y * wide + x])
                    continue;
                first = first < 0 ? x : first;
                last = x;
            }
            if (first >= 0 && last - first >= 1)
                top = new Vector2((first + last) / 2f, y);
        }
        var picture = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        picture.SetData(art);
        return new Shape(picture, top, feet);
    }

    /// <param name="middle">What she turns around, on the window.</param>
    internal static void Draw(SpriteBatch b, string what, HatLook look, Vector2 middle, Vector2 scale, float layer, Color tint, float turn, SpriteEffects side)
    {
        if (Of(what) is not { } shape)
            return;
        // its feet are where her boots would be
        var center = new Vector2(shape.Picture.Width / 2f, shape.Feet - HatArt.Under);
        b.Draw(shape.Picture, middle, null, tint, turn, center, scale, side, layer);
        if (!look.HasHat)
            return;
        // a straw hat fits over the piece where it was painted; here it goes on top of whatever she is now
        float aside = (shape.Top.X - center.X) * (side == SpriteEffects.None ? 1f : -1f), up = shape.Top.Y - center.Y + 7f;
        var offset = Vector2.Transform(new Vector2(aside * scale.X, up * scale.Y), Matrix.CreateRotationZ(turn));
        HatArt.DrawHat(b, HatArt.Straw, look.Pin, middle + offset, scale, layer + 2E-07f, tint, turn, side, 0f);
    }
}
