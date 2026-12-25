using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The pictures of the boat: the hull in layers, so that the two of them sit inside of it, the oars, the lamp with its bell,
/// the flowers of light and what floats around. The sides are the ones of the game: 0 up, 1 right, 2 down and 3 left.
/// </summary>
internal static class BoatInk
{
    private static readonly Rectangle SideBack = new(0, 0, 80, 44), SideFront = new(80, 0, 80, 44), SideBand = new(160, 0, 80, 44);
    private static readonly Rectangle UpBack = new(0, 44, 40, 68), UpBench = new(40, 44, 40, 68), UpFront = new(80, 44, 40, 68), UpBand = new(120, 44, 40, 68);
    private static readonly Rectangle DownBack = new(160, 44, 40, 68), DownFront = new(240, 44, 40, 68), DownBand = new(280, 44, 40, 68);
    private static readonly Rectangle LampOff = new(320, 44, 12, 22), LampOn = new(332, 44, 12, 22);

    /// <summary>The middle of the boat, where it touches the water, in each picture of the hull.</summary>
    private static readonly Vector2 SideMiddle = new(38f, 31f), TallMiddle = new(20f, 38f);

    internal static readonly Rectangle Pad = new(170, 190, 26, 12), Bottle = new(200, 182, 16, 12), Floe = new(218, 182, 30, 16), Plank = new(294, 182, 30, 11);
    internal static readonly Rectangle IconOpen = new(326, 182, 12, 9), IconBud = new(340, 182, 12, 9), Glint = new(354, 182, 9, 3), Arrow = new(365, 182, 11, 10);

    /// <summary>The seven colors of the flowers, in the order in which they are lit.</summary>
    internal static readonly Color[] Tones =
    {
        new(255, 120, 120), new(255, 176, 96), new(255, 232, 120), new(140, 230, 140), new(120, 200, 255), new(130, 140, 255), new(214, 140, 255)
    };

    internal static Texture2D Sheet => WardrobeModule.Art("assets/games/boat.png");

    internal static readonly Rectangle Moon = new(482, 112, 30, 30), FrogLeaps = new(54, 206, 22, 13);

    internal static Rectangle Mouse(bool salutes) => new(salutes ? 272 : 250, 182, 20, 22);

    /// <summary>The frog, seen from the front: 0 looks at us, 1 blinks and 2 croaks.</summary>
    internal static Rectangle Frog(int picture) => new(picture * 18, 206, 16, 13);

    // ------------------------------------------------------------------ where each one sits
    /// <summary>From the middle of the boat to the feet of the one who rows and of the one who looks at them, and where they look.</summary>
    internal static (Vector2 Mine, int MyFacing, Vector2 Theirs, int TheirFacing) Seats(int side) => side switch
    {
        0 => (new Vector2(0f, -20f), 2, new Vector2(0f, 60f), 0),
        1 => (new Vector2(8f, -4f), 3, new Vector2(-88f, -4f), 1),
        2 => (new Vector2(0f, 24f), 0, new Vector2(0f, -56f), 2),
        _ => (new Vector2(-8f, -4f), 1, new Vector2(88f, -4f), 3)
    };

    /// <summary>The little deck of the bow, where a guest can sit.</summary>
    internal static Vector2 Bow(int side) => side switch { 0 => new Vector2(0f, -96f), 1 => new Vector2(94f, -62f), 2 => new Vector2(0f, 50f), _ => new Vector2(-94f, -62f) };

    /// <summary>The depth of whoever sits there: in front of the boat when the bow is near us, and behind the two of them when it is far.</summary>
    internal static float BowDepth(float worldY, int side)
    {
        (Vector2 mine, _, Vector2 theirs, _) = Seats(side);
        float y = side == 0 ? Math.Min(mine.Y, theirs.Y) - 8f : Math.Max(mine.Y, theirs.Y) + 8f;
        return Math.Clamp((worldY + y) / 10000f, 0.00001f, 0.9998f) + 0.00005f;
    }

    /// <summary>The flame of the lamp.</summary>
    internal static Vector2 Flame(int side) => side switch { 0 => new Vector2(24f, -176f), 1 => new Vector2(146f, -124f), 2 => new Vector2(24f, 28f), _ => new Vector2(-146f, -124f) };

    /// <summary>The end of the boat that leaves the wake.</summary>
    internal static Vector2 Stern(int side) => side switch { 0 => new Vector2(0f, 96f), 1 => new Vector2(-128f, 10f), 2 => new Vector2(0f, -120f), _ => new Vector2(128f, 10f) };

    /// <summary>Where the blades of the oars go into the water, for the rings.</summary>
    internal static (Vector2 Near, Vector2 Far) Blades(int side, int picture)
    {
        float t = Math.Clamp(picture, 0, 4) / 4f;                 // from the bow to the stern
        return side switch
        {
            0 => (new Vector2(-138f, -90f + 96f * t), new Vector2(138f, -90f + 96f * t)),
            2 => (new Vector2(-138f, 32f - 96f * t), new Vector2(138f, 32f - 96f * t)),
            1 => (new Vector2(60f - 160f * t, 36f), new Vector2(66f - 150f * t, -92f)),
            _ => (new Vector2(-60f + 160f * t, 36f), new Vector2(-66f + 150f * t, -92f))
        };
    }

    // ------------------------------------------------------------------ the boat
    private static void Put(SpriteBatch b, Rectangle piece, Vector2 at, Vector2 middle, Color tone, bool flip, float depth) =>
        b.Draw(Sheet, GameBoard.Snap(at), piece, tone, 0f, flip ? new Vector2(piece.Width - middle.X, middle.Y) : middle, 4f, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);

    /// <summary>
    /// The whole boat with its middle at this point of the screen. The layers go behind, between and in front of the two of
    /// them, by the depths of their feet. The oars have eight pictures: five in the water and three coming back.
    /// </summary>
    internal static void Draw(SpriteBatch b, Vector2 at, float worldY, int side, int oars, bool isLit, Color band)
    {
        (Vector2 mine, _, Vector2 theirs, _) = Seats(side);
        float DepthAt(float y) => Math.Clamp((worldY + y) / 10000f, 0.00001f, 0.9999f);
        float back = DepthAt(Math.Min(mine.Y, theirs.Y) - 8f), front = DepthAt(Math.Max(mine.Y, theirs.Y) + 8f);
        Rectangle lamp = isLit ? LampOn : LampOff;
        oars &= 7;
        if (side is 1 or 3)
        {
            bool flip = side == 3;
            float to = flip ? -1f : 1f;
            Put(b, new Rectangle(oars * 60, 146, 60, 34), at + new Vector2(-2f * to, -14f) * 4f, new Vector2(30f, 26f), Color.White, flip, back - 0.00002f);
            Put(b, SideBack, at, SideMiddle, Color.White, flip, back);
            Put(b, lamp, at + new Vector2(28f * to, -40f) * 4f, Vector2.Zero, Color.White, flip, back + 0.00002f);
            Put(b, SideFront, at, SideMiddle, Color.White, flip, front);
            Put(b, SideBand, at, SideMiddle, band, flip, front + 0.00001f);
            Put(b, new Rectangle(oars * 60, 112, 60, 34), at + new Vector2(-5f * to, -4f) * 4f, new Vector2(30f, 8f), Color.White, flip, front + 0.00003f);
            return;
        }

        bool up = side == 0;
        // seen from the stern or from the bow, the same stroke goes the other way
        int picture = up ? oars : oars < 5 ? 4 - oars : 12 - oars;
        var oar = new Rectangle(240 + picture * 30, 0, 30, 40);
        float middle = DepthAt(up ? 12f : -20f);
        Put(b, up ? UpBack : DownBack, at, TallMiddle, Color.White, false, back);
        if (up)
        {
            Put(b, lamp, at + new Vector2(-2f, -52f) * 4f, Vector2.Zero, Color.White, false, back + 0.00002f);
            Put(b, UpBench, at, TallMiddle, Color.White, false, middle);
        }
        Put(b, oar, at + new Vector2(-14f, up ? -12f : -6f) * 4f, new Vector2(27f, 20f), Color.White, false, middle + 0.00002f);
        Put(b, oar, at + new Vector2(14f, up ? -12f : -6f) * 4f, new Vector2(27f, 20f), Color.White, true, middle + 0.00002f);
        Put(b, up ? UpFront : DownFront, at, TallMiddle, Color.White, false, front);
        Put(b, up ? UpBand : DownBand, at, TallMiddle, band, false, front + 0.00001f);
        if (!up)
            Put(b, lamp, at + new Vector2(-2f, -1f) * 4f, Vector2.Zero, Color.White, false, front + 0.00003f);
    }

    /// <summary>
    /// The hull upside down, as the water shows it. Each column begins just where that part of the wood touches the water,
    /// because the bow and the stern are higher than the middle. The corner is measured from the middle of the boat.
    /// </summary>
    internal static (Rectangle Piece, Vector2 Corner) Under(int side) => side switch
    {
        0 => (new Rectangle(424, 44, 40, 27), new Vector2(-80f, 56f)),
        2 => (new Rectangle(464, 44, 40, 59), new Vector2(-80f, 8f)),
        3 => (new Rectangle(344, 44, 80, 43), new Vector2(-168f, -80f)),
        _ => (new Rectangle(344, 44, 80, 43), new Vector2(-152f, -80f))
    };

    /// <summary>Where the water touches the wood under the two of them, and where the wood stops hiding them.</summary>
    internal static (float Water, float Rail) Edge(int side) => side switch { 0 => (108f, 52f), 2 => (120f, -4f), _ => (24f, -28f) };

    // ------------------------------------------------------------------ the flowers of light
    /// <summary>A flower on its leaf: closed, half open or open, and with its flame when it is lit.</summary>
    internal static void Flower(SpriteBatch b, Vector2 at, int open, Color tone, int flame, float depth, float scale = 4f, float strength = 1f, bool hasLeaf = true)
    {
        open = Math.Clamp(open, 0, 2);
        var middle = new Vector2(13f, 15f);
        Vector2 snap = GameBoard.Snap(at);
        if (hasLeaf)
            b.Draw(Sheet, snap, new Rectangle(84 + open * 28, 182, 26, 20), Color.White * strength, 0f, middle, scale, SpriteEffects.None, depth);
        b.Draw(Sheet, snap, new Rectangle(open * 28, 182, 26, 20), tone * strength, 0f, middle, scale, SpriteEffects.None, depth + 0.000001f);
        if (flame >= 0)
            b.Draw(Sheet, snap, new Rectangle(170 + flame % 3 * 6, 182, 5, 7), Color.White * strength, 0f, new Vector2(2.5f, 9.5f), scale, SpriteEffects.None, depth + 0.000002f);
    }

    /// <summary>A piece of the sheet by its center.</summary>
    internal static void Piece(SpriteBatch b, Rectangle piece, Vector2 center, Color tone, float scale = 4f, float turn = 0f, float depth = 1f, bool flip = false) =>
        b.Draw(Sheet, GameBoard.Snap(center), piece, tone, turn, new Vector2(piece.Width / 2f, piece.Height / 2f), scale, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);

    /// <summary>A soft light that belongs to the world, at its own depth.</summary>
    internal static void Light(SpriteBatch b, Vector2 center, float wide, float tall, Color light, float strength, float depth) =>
        DanceInk.Light(b, center, wide, tall, light, strength, depth);

    /// <summary>A soft light over everything.</summary>
    internal static void Halo(SpriteBatch b, Vector2 center, float wide, float tall, Color light, float strength) => DuoInk.Soft(b, center, wide, tall, light, strength);
}
