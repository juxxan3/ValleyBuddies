using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Games;

/// <summary>What the couple does on a beat. The first four are a step to that side.</summary>
internal enum DanceMove { Up, Right, Down, Left, Twirl, Clap, Heart }

/// <summary>
/// The pictures of the dance: the tiles of light with their shoe prints, the clef and the bulbs of the board, the light on the
/// floor, and the dark of a room when only the couple is lit.
/// </summary>
internal static class DanceInk
{
    /// <summary>The light on the floor, wide and flat.</summary>
    internal static readonly Rectangle Floor = new(0, 40, 192, 40);

    internal static readonly Rectangle Clef = new(138, 14, 14, 25), BulbOff = new(154, 16, 7, 8), BulbOn = new(163, 16, 7, 8), Heart = new(154, 28, 7, 7), HeartOff = new(163, 28, 7, 7);

    /// <summary>One shoe print, seen from the front and from the side.</summary>
    internal static readonly Rectangle PrintUp = new(174, 16, 5, 6), PrintSide = new(180, 16, 6, 5);

    private static readonly Rectangle[] Tiles = { new(0, 16, 26, 20), new(28, 16, 26, 20), new(56, 16, 26, 20), new(84, 16, 26, 20) };
    private static readonly Rectangle Round = new(112, 16, 24, 24);

    internal static Texture2D Sheet => WardrobeModule.Art("assets/games/dance.png");

    /// <summary>The shoes that point to a side, the turn, the clap or the heart: white, to be given a color.</summary>
    internal static Rectangle IconOf(DanceMove move) => new(move switch { DanceMove.Up => 0, DanceMove.Right => 16, DanceMove.Down => 32, DanceMove.Left => 48, DanceMove.Twirl => 64, DanceMove.Heart => 80, _ => 96 }, 0, 16, 16);

    internal static Rectangle TileOf(DanceMove move) => move <= DanceMove.Left ? Tiles[(int)move] : Round;

    /// <summary>Each side has its color, so that the eye knows it before it reads the shoes.</summary>
    internal static Color ToneOf(DanceMove move) => move switch
    {
        DanceMove.Up => new Color(255, 214, 104),
        DanceMove.Right => new Color(124, 204, 255),
        DanceMove.Down => new Color(150, 232, 134),
        DanceMove.Left => new Color(255, 146, 176),
        DanceMove.Heart => new Color(255, 118, 138),
        _ => new Color(214, 176, 255)
    };

    /// <summary>One piece of the sheet by its center.</summary>
    internal static void Draw(SpriteBatch b, Rectangle piece, Vector2 center, Color tone, float scale = 4f, float turn = 0f, float depth = 1f) =>
        b.Draw(Sheet, new Vector2(MathF.Round(center.X), MathF.Round(center.Y)), piece, tone, turn, new Vector2(piece.Width / 2f, piece.Height / 2f), scale, SpriteEffects.None, depth);

    /// <summary>A soft light on the floor, under the people.</summary>
    internal static void Light(SpriteBatch b, Vector2 center, float wide, float tall, Color light, float strength, float depth)
    {
        (Texture2D texture, Rectangle source) = DuoInk.Piece(DuoInk.Sheet.Bolt, 0);
        b.Draw(texture, center, source, DuoInk.Glow(light, strength), 0f, new Vector2(source.Width / 2f, source.Height / 2f), new Vector2(wide / source.Width, tall / source.Height), SpriteEffects.None, depth);
    }

    // ------------------------------------------------------------------ the dark of the room
    private const int DarkWide = 208, DarkTall = 144;

    private static readonly Color Dark = new(16, 8, 40);
    private static Texture2D? _hole;

    /// <summary>A hole of light in the dark: nothing in the middle, and from there three checkered steps to the whole dark.</summary>
    private static Texture2D Hole
    {
        get
        {
            if (_hole is { IsDisposed: false })
                return _hole;
            var c = new SkyCanvas(DarkWide, DarkTall);
            for (int y = 0; y < DarkTall; y++)
            {
                for (int x = 0; x < DarkWide; x++)
                {
                    float dx = (x + 0.5f - DarkWide / 2f) / (DarkWide / 2f), dy = (y + 0.5f - DarkTall / 2f) / (DarkTall / 2f);
                    float strength = Math.Clamp((MathF.Sqrt(dx * dx + dy * dy) - 0.52f) / 0.46f, 0f, 1f);
                    c.Put(x, y, Dark * Math.Min(1f, SkyCanvas.Step(strength, 4, x, y)));
                }
            }
            return _hole = c.Bake();
        }
    }

    /// <summary>Only what is around this point of the screen is seen well.</summary>
    internal static void DrawDark(SpriteBatch b, Vector2 center, float strength)
    {
        if (strength <= 0.01f)
            return;
        const int scale = 5;
        int wide = DarkWide * scale, tall = DarkTall * scale, left = (int)center.X - wide / 2, top = (int)center.Y - tall / 2;
        int right = Game1.viewport.Width + 8, bottom = Game1.viewport.Height + 8;
        b.Draw(Hole, new Rectangle(left, top, wide, tall), Color.White * strength);

        Color tone = Dark * strength;
        void Fill(int x, int y, int toX, int toY)
        {
            if (toX > x && toY > y)
                b.Draw(Game1.staminaRect, new Rectangle(x, y, toX - x, toY - y), tone);
        }
        Fill(-8, -8, right, top);
        Fill(-8, top + tall, right, bottom);
        Fill(-8, Math.Max(-8, top), left, Math.Min(bottom, top + tall));
        Fill(left + wide, Math.Max(-8, top), right, Math.Min(bottom, top + tall));
    }

    internal static void Forget()
    {
        _hole?.Dispose();
        _hole = null;
    }
}
