using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>The street of the shop: the building that Robin raised on the farm, with the ground and the trees of the game itself.</summary>
internal sealed partial class LifeScene
{
    /// <summary>One square of a drawing in squares of the stage, one tile of the ground, and how far down the stage starts, so that the whole roof can be seen.</summary>
    private const float Dot = 1.5f, Tile = 16f * Dot, RoofLift = 66f;

    /// <summary>The page of the building: its left edge, and where its wall meets the ground. Its first tile starts eight squares further in.</summary>
    private const float HouseLeft = 83f, HouseFoot = 126f, GroundLeft = HouseLeft + 8f * Dot;
    private const int PageWide = 112, PageTall = 128, HouseTiles = 6, Cobbles = 8;

    /// <summary>What stands on the shelf of the window, and the board with the name.</summary>
    private static readonly Vector2 Pane = new(HouseLeft + 39f * Dot, HouseFoot - 26f * Dot), Board = new(HouseLeft + 56f * Dot, HouseFoot - 60.5f * Dot + 9f), Chimney = new(HouseLeft + 97.5f * Dot, HouseFoot - 121f * Dot);

    /// <summary>Which piece of a path goes where, by its neighbours: 1 up, 2 right, 4 down, 8 left.</summary>
    private static readonly int[] Joins = { 0, 48, 49, 33, 16, 32, 1, 17, 51, 35, 50, 34, 3, 19, 2, 18 };

    private static readonly (float X, float Foot, int Kind)[] Trees = { (28f, 96f, 1), (300f, 90f, 2), (-22f, 62f, 2), (346f, 60f, 1) };
    private static readonly (float X, float Foot, int Look)[] Tufts = { (66f, 122f, 0), (78f, 118f, 1), (258f, 121f, 2), (270f, 117f, 0), (12f, 112f, 1), (318f, 110f, 2), (24f, 192f, 0), (118f, 196f, 2), (286f, 194f, 1), (222f, 190f, 0) };

    private double _streetAt = -1;

    private void AtTheStreet()
    {
        Go(null);
        _glass = Rectangle.Empty;
        (Doll, Lift, _streetAt) = (Dot, RoofLift, Age);
        (Falls, FallsIn) = Game1.season switch
        {
            Season.Spring => (CloudBit.Petal, new Color(255, 196, 214)),
            Season.Fall => (CloudBit.Leaf, new Color(246, 160, 70)),
            Season.Winter => (CloudBit.FlakeSmall, Color.White),
            _ => ((CloudBit?)null, Color.White)
        };
        string career = _profile.IsFisher ? "fisher" : _profile.IsRancher ? "rancher" : "farmer", season = Game1.currentSeason;
        Texture2D house = WardrobeModule.Art($"assets/shop/house_{career}.png");
        Put((b, foot, _) => DrawHouse(b, house, foot), HouseLeft + PageWide * Dot / 2f, HouseFoot, PageWide * Dot, PageTall * Dot).Depth = 0f;
        foreach ((float x, float ground, int kind) in Trees)
        {
            Texture2D tree = Game1.content.Load<Texture2D>($"TerrainFeatures\\tree{kind}_{season}");
            Put((b, foot, _) => DrawTree(b, tree, foot), x, ground, 48f * Dot, 96f * Dot).Depth = ground - 200f;
        }
        Texture2D grass = Game1.content.Load<Texture2D>("TerrainFeatures\\grass");
        int row = Game1.season switch { Season.Spring => 0, Season.Summer => 20, Season.Fall => 40, _ => 80 };
        foreach ((float x, float ground, int look) in Tufts)
            Put((b, foot, _) => b.Draw(grass, foot, new Rectangle(look * 15, row, 15, 20), Color.White, MathF.Sin((float)Age * 0.0013f + x) * 0.06f, new Vector2(7.5f, 19f), Dot * Px, SpriteEffects.None, 1f), x, ground, 22f, 30f)
                .Depth = ground < HouseFoot ? 0.5f : ground;
    }

    /// <summary>It starts at the roof and goes down to the people.</summary>
    private void LookDown()
    {
        if (_streetAt < 0)
            return;
        float t = (float)Math.Clamp((Age - _streetAt - 700) / 2600, 0, 1);
        Lift = RoofLift * (1f - t * t * (3f - 2f * t));
    }

    /// <summary>Until everybody can be seen.</summary>
    private Beat Below() => Wait(Lift < 0.5f ? 1 : Math.Max(1, _streetAt + 3300 - Age));

    private static int Chance(int x, int y) => (int)(((uint)(x * 73856093 ^ y * 19349663) * 2654435761u >> 16) % 100);

    private void DrawStreet(SpriteBatch b)
    {
        Texture2D ground = Game1.content.Load<Texture2D>($"Maps\\{Game1.currentSeason}_outdoorsTileSheet");
        Texture2D paths = Game1.content.Load<Texture2D>(Game1.season == Season.Winter ? "TerrainFeatures\\Flooring_winter" : "TerrainFeatures\\Flooring");
        float size = Dot * Px, side = Tile * Px;
        Vector2 zero = Spot(GroundLeft, HouseFoot);
        int left = (int)MathF.Floor(-zero.X / side), right = (int)MathF.Ceiling((width - zero.X) / side), top = (int)MathF.Floor(-zero.Y / side), bottom = (int)MathF.Ceiling((height - zero.Y) / side);
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                Vector2 at = zero + new Vector2(x, y) * side;
                int piece = Chance(x, y) switch { < 74 => 175, < 82 => 150, < 86 => 151, < 90 => 152, < 95 => 254, _ => 255 };
                b.Draw(ground, at, Game1.getSourceRectForStandardTileSheet(ground, piece, 16, 16), Color.White, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
                if (y is not (0 or 1))
                    continue;
                int part = Joins[(y == 1 ? 1 : 0) | 2 | (y == 0 ? 4 : 0) | 8];
                b.Draw(paths, at, new Rectangle(Cobbles % 4 * 64 + part % 16 * 16, Cobbles / 4 * 64 + part / 16 * 16, 16, 16), Color.White, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
            }
        }
    }

    private void DrawHouse(SpriteBatch b, Texture2D house, Vector2 foot)
    {
        float size = Dot * Px;
        for (int i = 0; i < HouseTiles; i++)
        {
            // the shade that the game puts under its own buildings
            int from = i == 0 ? 656 : i == HouseTiles - 1 ? 688 : 672;
            b.Draw(Game1.mouseCursors, Spot(GroundLeft + i * Tile, HouseFoot), new Rectangle(from, 394, 16, 16), Color.White, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        }
        b.Draw(house, foot, new Rectangle(Game1.seasonIndex * PageWide, 0, PageWide, PageTall), Color.White, 0f, new Vector2(PageWide / 2f, PageTall), size, SpriteEffects.None, 1f);
        for (int i = 0; i < 3; i++)
        {
            float t = (float)((Age / 3200 + i / 3.0) % 1);
            b.Draw(Game1.mouseCursors, Spot(Chimney.X + t * t * 9f, Chimney.Y - t * 30f), new Rectangle(372, 1956, 10, 10), Color.Gray * (0.7f * (1f - t)), t * 1.4f, new Vector2(5f), (0.6f + t) * size, SpriteEffects.None, 1f);
        }
    }

    private void DrawTree(SpriteBatch b, Texture2D tree, Vector2 foot)
    {
        float size = Dot * Px;
        b.Draw(Game1.mouseCursors, foot - new Vector2(20.5f, 20f) * size, new Rectangle(663, 1011, 41, 30), Color.White, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        b.Draw(tree, foot, new Rectangle(32, 96, 16, 32), Color.White, 0f, new Vector2(8f, 32f), size, SpriteEffects.None, 1f);
        b.Draw(tree, foot, new Rectangle(0, 0, 48, 96), Color.White, MathF.Sin((float)Age * 0.0007f + foot.X) * 0.006f, new Vector2(24f, 96f), size, SpriteEffects.None, 1f);
    }
}
