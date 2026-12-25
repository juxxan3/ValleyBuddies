using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Sky;

/// <summary>
/// A complete constellation, framed: a real painting of the game that hangs on any wall of a house. In the dark its stars
/// shine, and touching it opens the sky it was painted from.
/// </summary>
internal static class SkyFrame
{
    private const string Prefix = "juxxan.valleybuddies_Sky_", TextureName = "Mods/juxxan.valleybuddies/SkyFrames", WhoKey = "juxxan.valleybuddies/SkyOf";
    private const int Wide = 48, Tall = 32, Columns = 8, Edge = 3;
    private const float Unit = 1.18f;

    internal static void Register(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Furniture");
    }

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFrom(Paint, AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Furniture"))
        {
            e.Edit(asset =>
            {
                IDictionary<string, string> data = asset.AsDictionary<string, string>().Data;
                for (int i = 0; i < SkyFigure.All.Count; i++)
                {
                    SkyFigure figure = SkyFigure.All[i];
                    // three by two tiles, for a wall, never sold; the game writes the name of its neighbor in each language,
                    // also of those who have not come to the valley yet
                    string name = SkyFigure.OwnerOf(figure.Key) is { } owner ? I18n.Get("sky.frame.name", new { npcName = $@"[LocalizedText Strings\NPCNames:{owner}]" }) : I18n.Get("sky.frame.other");
                    int sprite = i % Columns * (Wide / 16) + i / Columns * (Tall / 16) * (Columns * Wide / 16);
                    data[Prefix + figure.Key] = $"Framed Sky {figure.Key}/painting/3 2/3 2/1/0/-1/{name.Replace('/', ' ')}/{sprite}/{TextureName.Replace('/', '\\')}/true";
                }
            });
        }
    }

    /// <summary>The painting of this sky, with the name of whom it is shared with.</summary>
    internal static Item Of(string who)
    {
        Item frame = ItemRegistry.Create("(F)" + Prefix + SkyFigure.Of(who).Key);
        frame.modData[WhoKey] = who;
        return frame;
    }

    /// <summary>The companion gives it: to the inventory, or to the floor when there is no room.</summary>
    internal static void Give(Farmer me, string who)
    {
        Item frame = Of(who);
        if (!me.addItemToInventoryBool(frame))
            Game1.createItemDebris(frame, me.getStandingPosition(), me.FacingDirection, me.currentLocation);
        Game1.playSound("give_gift");
        Game1.addHUDMessage(new HudNotice(I18n.Get("sky.frame.got")) { noIcon = true });
    }

    // ------------------------------------------------------------------ on the wall
    private static bool IsFrame(Furniture furniture) => furniture.ItemId.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The sky of the painting under this point of the world, for whoever is close enough to touch it.</summary>
    internal static string? SkyAt(GameLocation place, Vector2 worldPixel, Farmer me)
    {
        foreach (Furniture furniture in place.furniture)
        {
            if (!IsFrame(furniture) || !furniture.GetBoundingBox().Contains(worldPixel))
                continue;
            if (Vector2.Distance(me.Tile, furniture.TileLocation + new Vector2(1f, 1.5f)) > 5f)
                return null;
            if (furniture.modData.TryGetValue(WhoKey, out string? who) && who.Length > 0)
                return who;
            return SkyFigure.OwnerOf(furniture.ItemId[Prefix.Length..]);
        }
        return null;
    }

    /// <summary>The stars of the paintings of this place, over the dark of the night.</summary>
    internal static void Shine(SpriteBatch b, GameLocation place, double now)
    {
        if (place.furniture.Count == 0)
            return;
        float dark = DarkOf(place);
        if (dark < 0.05f)
            return;
        foreach (Furniture furniture in place.furniture)
        {
            if (!IsFrame(furniture) || !SkyFigure.TryGet(furniture.ItemId[Prefix.Length..], out SkyFigure figure))
                continue;
            Vector2 corner = Game1.GlobalToLocal(Game1.viewport, new Vector2(furniture.boundingBox.X, furniture.boundingBox.Y));
            if (corner.X < -Wide * 4 || corner.Y < -Tall * 4 || corner.X > Game1.viewport.Width || corner.Y > Game1.viewport.Height)
                continue;
            for (int i = 0; i < SkyFigure.Full; i++)
            {
                Vector2 spot = SpotOf(figure, i), at = corner + (spot + new Vector2(0.5f)) * 4f;
                if (IsCovered(place, at))
                    continue;                       // somebody is standing in front of it
                float beat = 0.62f + 0.38f * MathF.Sin((float)now * (0.0016f + i % 4 * 0.0003f) + i * 1.9f);
                SkyInk.Shine(b, at, i % 4 == 0 ? SkyInk.Medium : SkyInk.Small, i % 3 == 0, dark * beat, i % 4 == 0 ? 2.4f : 2f);
            }
        }
    }

    private static float DarkOf(GameLocation place)
    {
        if (place.IsOutdoors)
            return Game1.isDarkOut(place) ? 0.9f : 0f;
        int from = Game1.getStartingToGetDarkTime(place), minutes = Utility.ConvertTimeToMinutes(Game1.timeOfDay) - Utility.ConvertTimeToMinutes(from);
        return Math.Clamp(minutes / 120f, 0f, 1f) * 0.9f;
    }

    private static bool IsCovered(GameLocation place, Vector2 screen)
    {
        var at = new Vector2(screen.X + Game1.viewport.X, screen.Y + Game1.viewport.Y);
        bool Covers(Character who) => new Rectangle(who.StandingPixel.X - 26, who.StandingPixel.Y - 112, 52, 118).Contains(at);
        foreach (Farmer farmer in place.farmers)
        {
            if (Covers(farmer))
                return true;
        }
        foreach (NPC npc in place.characters)
        {
            if (!npc.IsInvisible && Covers(npc))
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ the painting itself
    private static Vector2 SpotOf(SkyFigure figure, int star)
    {
        Vector2 at = figure.Stars[star];
        return new Vector2(MathF.Round(Wide / 2f - 0.5f + (at.X - SkyFigure.Wide / 2f) * Unit), MathF.Round(Tall / 2f - 0.5f + (at.Y - SkyFigure.Tall / 2f) * Unit * 0.96f));
    }

    private static Texture2D Paint()
    {
        int rows = (SkyFigure.All.Count + Columns - 1) / Columns;
        var sheet = new SkyCanvas(Columns * Wide, rows * Tall);
        for (int i = 0; i < SkyFigure.All.Count; i++)
            Paint(sheet, i % Columns * Wide, i / Columns * Tall, SkyFigure.All[i], i);
        return sheet.Bake();
    }

    private static void Paint(SkyCanvas sheet, int left, int top, SkyFigure figure, int number)
    {
        var c = new SkyCanvas(Wide, Tall);
        Color high = new(20, 20, 66), low = new(74, 58, 132);
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                float mist = SkyCanvas.Cloud((x + number * 53) / 11f, y / 8f, 17, 3), level = y / (float)Tall * 0.75f + (mist - 0.5f) * 0.9f;
                Color tone = Color.Lerp(high, low, SkyCanvas.Step(Math.Clamp(level, 0f, 1f), 5, x, y));
                if (SkyCanvas.Dice(x + number * 91, y, 29) > 0.972f)
                    tone = Color.Lerp(tone, new Color(255, 246, 226), 0.3f + 0.4f * SkyCanvas.Dice(x, y + number, 30));
                c.Put(x, y, tone);
            }
        }

        // the figure, the lines and the stars
        foreach (int[] stroke in figure.Strokes)
        {
            if (stroke.Length < 4 || stroke[0] != stroke[^1])
                continue;
            var corners = Array.ConvertAll(stroke, star => SpotOf(figure, star));
            for (int y = Edge; y < Tall - Edge; y++)
            {
                for (int x = Edge; x < Wide - Edge; x++)
                {
                    if (IsInside(corners, x, y))
                        c.Mix(x, y, figure.Glow, 0.34f + 0.12f * SkyCanvas.Check(x, y));
                }
            }
        }
        foreach ((int from, int to) in figure.Lines)
        {
            Vector2 a = SpotOf(figure, from), z = SpotOf(figure, to);
            c.Line(a.X, a.Y, z.X, z.Y, new Color(214, 226, 255), 0.62f);
        }
        for (int i = 0; i < SkyFigure.Full; i++)
        {
            Vector2 at = SpotOf(figure, i);
            int x = (int)at.X, y = (int)at.Y;
            Color ray = i % 3 == 0 ? new Color(190, 214, 255) : new Color(255, 218, 130);
            c.Mix(x + 1, y, ray, 0.75f);
            c.Mix(x - 1, y, ray, 0.75f);
            c.Mix(x, y + 1, ray, 0.75f);
            c.Mix(x, y - 1, ray, 0.75f);
            c.Put(x, y, Color.White);
        }

        // the frame: old gold, with its light above and at the left
        Color dark = new(92, 54, 34), gold = new(206, 150, 66), light = new(255, 222, 134), deep = new(142, 92, 44);
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                int d = Math.Min(Math.Min(x, y), Math.Min(Wide - 1 - x, Tall - 1 - y));
                if (d >= Edge)
                    continue;
                bool lit = y <= x * Tall / Wide && y < Tall / 2 || x < Wide / 2 && x <= y;
                c.Put(x, y, d == 0 ? dark : d == 1 ? (lit ? light : gold) : lit ? gold : deep);
            }
        }
        foreach ((int x, int y) in new[] { (0, 0), (Wide - 1, 0), (0, Tall - 1), (Wide - 1, Tall - 1) })
            c.Pixels[y * Wide + x] = Color.Transparent;
        // a small star on the frame, as those of the medals
        c.Put(Wide / 2, 0, light);
        c.Put(Wide / 2 - 1, 0, gold);
        c.Put(Wide / 2 - 1, 1, Color.White);
        c.Put(Wide / 2, 1, Color.White);

        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
                sheet.Pixels[(top + y) * sheet.Width + left + x] = c.Pixels[y * Wide + x];
        }
    }

    private static bool IsInside(Vector2[] corners, float x, float y)
    {
        bool inside = false;
        for (int i = 1; i < corners.Length; i++)
        {
            Vector2 a = corners[i - 1], z = corners[i];
            if (a.Y > y != z.Y > y && x < (z.X - a.X) * (y - a.Y) / (z.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }
}
