using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Monsters;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Crafts;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// Everybody leaves footprints in the snow and in the sand, and the wind takes them after a while. Nothing is kept: they are
/// only drawn on the ground of the place each player is looking at.
/// </summary>
internal static class Footprints
{
    private const int Most = 260;
    private const float StepLength = 33f;
    private const double LifeMs = 15000;

    private struct Print
    {
        public Vector2 At;
        public double Born;
        public byte Way;            // 0 up, 1 right, 2 down, 3 left
        public bool Snow, Small;
    }

    private sealed class Ground
    {
        public GameLocation? Place;
        public readonly Print[] Prints = new Print[Most];
        public int Head, Count;
        public readonly Dictionary<Character, (Vector2 At, bool Left)> Last = new(ReferenceEqualityComparer.Instance as IEqualityComparer<Character>);
    }

    private static readonly PerScreen<Ground> Grounds = new(() => new Ground());
    private static Texture2D? _sheet;

    // ------------------------------------------------------------------ leaving them
    internal static void Tick()
    {
        GameLocation? place = Game1.currentLocation;
        Ground ground = Grounds.Value;
        if (!ReferenceEquals(ground.Place, place))
        {
            ground.Place = place;
            ground.Head = ground.Count = 0;
            ground.Last.Clear();
        }
        if (place == null || !TogetherOptions.Current.Footprints || !Soft(place))
            return;

        foreach (Farmer farmer in place.farmers)
        {
            if (!farmer.isRidingHorse() && !farmer.swimming.Value && !farmer.IsSitting())
                Walk(ground, place, farmer, small: false);
        }
        foreach (NPC who in place.characters)
        {
            if (who is not Monster && !who.IsInvisible && !who.swimming.Value && who.yJumpOffset == 0)
                Walk(ground, place, who, who.Age == NPC.child || who.Sprite.SpriteWidth != 16 || who.Sprite.SpriteHeight != 32);
        }
    }

    private static void Walk(Ground ground, GameLocation place, Character who, bool small)
    {
        Vector2 feet = Trail.FeetOf(who);
        if (!ground.Last.TryGetValue(who, out var last))
        {
            ground.Last[who] = (feet, false);
            return;
        }
        Vector2 way = feet - last.At;
        float far = way.Length();
        if (far < StepLength)
            return;
        ground.Last[who] = (feet, !last.Left);
        if (far > 120f || !IsSoft(place, feet, out bool snow))
            return;

        way /= far;
        bool level = MathF.Abs(way.X) > MathF.Abs(way.Y);
        Vector2 side = new Vector2(-way.Y, way.X) * (last.Left ? -7f : 7f);
        Vector2 at = feet + side + new Vector2(0f, 9f);
        ground.Prints[ground.Head] = new Print
        {
            At = new Vector2(MathF.Round(at.X / 4f) * 4f, MathF.Round(at.Y / 4f) * 4f),
            Born = Game1.currentGameTime.TotalGameTime.TotalMilliseconds,
            Way = (byte)(level ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0),
            Snow = snow,
            Small = small
        };
        ground.Head = (ground.Head + 1) % Most;
        ground.Count = Math.Min(ground.Count + 1, Most);
    }

    private static bool Soft(GameLocation place) => place.IsOutdoors && (place.IsWinterHere() || Sandy(place));

    private static bool Sandy(GameLocation place) => place is StardewValley.Locations.Beach or StardewValley.Locations.Desert or StardewValley.Locations.IslandLocation || place.Name is "Beach" or "BeachNightMarket";

    private static bool IsSoft(GameLocation place, Vector2 feet, out bool snow)
    {
        int x = (int)MathF.Floor(feet.X / 64f), y = (int)MathF.Floor(feet.Y / 64f);
        snow = place.IsWinterHere() && !Sandy(place);
        if (place.isWaterTile(x, y) || (place.terrainFeatures.TryGetValue(new Vector2(x, y), out TerrainFeature? feature) && feature is Flooring) || place.hasTileAt(x, y, "Buildings"))
            return false;
        string? kind = place.doesTileHaveProperty(x, y, "Type", "Back");
        if (kind is "Wood" or "Stone")
            return false;
        return snow ? kind != "Dirt" : kind != "Grass";
    }

    // ------------------------------------------------------------------ drawing
    /// <summary>Drawn together with the people and the plants of the map, but at the very back: they are on the ground.</summary>
    internal static void Draw(SpriteBatch b)
    {
        Ground ground = Grounds.Value;
        if (ground.Count == 0 || !ReferenceEquals(ground.Place, Game1.currentLocation))
            return;
        double now = Game1.currentGameTime.TotalGameTime.TotalMilliseconds;
        var view = new Rectangle(Game1.viewport.X - 32, Game1.viewport.Y - 32, Game1.viewport.Width + 64, Game1.viewport.Height + 64);
        for (int i = 0; i < ground.Count; i++)
        {
            ref Print print = ref ground.Prints[(ground.Head - 1 - i + Most * 2) % Most];
            double age = now - print.Born;
            if (age > LifeMs)
                break;                          // the rest are older
            if (!view.Contains((int)print.At.X, (int)print.At.Y))
                continue;
            float fade = (float)Math.Clamp((LifeMs - age) / 5000.0, 0, 1);
            var source = new Rectangle((print.Small ? 20 : 0) + print.Way * 5, 0, 5, 5);
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, print.At);
            Color dark = print.Snow ? new Color(96, 128, 186) * (0.55f * fade) : new Color(140, 92, 44) * (0.42f * fade);
            Color light = print.Snow ? Color.White * (0.6f * fade) : new Color(255, 240, 200) * (0.35f * fade);
            b.Draw(Sheet, at + new Vector2(0f, 4f), source, light, 0f, new Vector2(2.5f, 2.5f), 4f, SpriteEffects.None, 0f);
            b.Draw(Sheet, at, source, dark, 0f, new Vector2(2.5f, 2.5f), 4f, SpriteEffects.None, 0.0000004f);
        }
    }

    private static Texture2D Sheet
    {
        get
        {
            if (_sheet != null && !_sheet.IsDisposed)
                return _sheet;
            _sheet = new Texture2D(Game1.graphics.GraphicsDevice, 40, 5);
            // up, right, down and left of a shoe, and the same four of a small foot
            _sheet.SetData(CraftArt.FromRows(40, 5, "xFFFFFF",
                ".xx.." + "....." + ".xx.." + "....." + "....." + "....." + "....." + ".....",
                ".xx.." + "x.xx." + "....." + ".xx.x" + "..x.." + "....." + "..x.." + ".....",
                "....." + "x.xx." + ".xx.." + ".xx.x" + "..x.." + ".xx.." + "..x.." + ".xx..",
                ".xx.." + "....." + ".xx.." + "....." + "....." + "....." + "....." + ".....",
                "....." + "....." + "....." + "....." + "....." + "....." + "....." + "....."));
            return _sheet;
        }
    }

    internal static void Forget() => Grounds.ResetAllScreens();
}
