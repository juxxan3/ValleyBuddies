using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// What the playful pieces do once they are out of the workshop: a kite flies over whoever holds it outdoors, a soft toy
/// squeaks when it is poked, and a stained-glass window lays its colours on the floor while the sun is up.
/// Everything here is drawing and sound on this machine only: nothing in the world changes, so it is safe in co-op.
/// </summary>
public static class CraftPlay
{
    private const string KitePrefix = CraftRegistry.IdPrefix + "K.";
    private const string ToyPrefix = CraftRegistry.IdPrefix + "T.";
    private const string GlassPrefix = CraftRegistry.IdPrefix + "V.";

    private static CraftRegistry? _registry;

    /// <summary>How high each player's kite is, 0 on the ground to 1 at the end of the string.</summary>
    private static readonly Dictionary<long, float> KiteHeight = new();
    private static readonly Dictionary<long, Vector2> KiteSpot = new();
    private static readonly Dictionary<string, (Color A, Color B)> Ribbons = new();
    private static readonly Dictionary<string, Texture2D> Floors = new();
    private static double _pokeAt;

    public static void Register(IModHelper helper, CraftRegistry registry)
    {
        _registry = registry;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Forget();
        helper.Events.Player.Warped += (_, e) =>
        {
            if (e.IsLocalPlayer)
                KiteHeight.Clear();
        };
    }

    private static void Forget()
    {
        KiteHeight.Clear();
        KiteSpot.Clear();
        Ribbons.Clear();
        foreach (Texture2D floor in Floors.Values)
            floor.Dispose();
        Floors.Clear();
    }

    public static bool IsKite(Item? item) => item != null && item.ItemId.StartsWith(KitePrefix, StringComparison.Ordinal);

    /// <summary>Whether a kite can be up right now in this place.</summary>
    public static bool KiteWeather(GameLocation? where) => where != null && where.IsOutdoors && !where.IsRainingHere() && !where.IsLightningHere();

    // ── Toys ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Poking a soft toy: it squeaks with its own voice and a little heart comes out. The toy stays where it is.</summary>
    private static void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!ValleyBuddies.Utilities.Moment.IsFree || !ValleyBuddies.Utilities.PhoneScreen.IsAction(e.Button) || _registry == null || Game1.player.ActiveObject != null && Game1.player.ActiveObject is Furniture)
            return;
        foreach (Vector2 tile in ValleyBuddies.Utilities.PhoneScreen.IsTap(e.Button) ? new[] { e.Cursor.Tile } : new[] { e.Cursor.GrabTile, Game1.player.GetGrabTile() })
        {
            if (Vector2.Distance(tile, Game1.player.Tile) <= 2.2f && Poke(Game1.currentLocation, tile))
                return;
        }
    }

    /// <summary>Pokes the soft toy on a tile, if there is one. True if a toy was there.</summary>
    public static bool Poke(GameLocation where, Vector2 tile)
    {
        if (_registry == null)
            return false;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        foreach (Furniture piece in where.furniture)
        {
            if (!piece.ItemId.StartsWith(ToyPrefix, StringComparison.Ordinal) || piece.TileLocation != tile && !piece.GetBoundingBox().Contains((int)tile.X * 64 + 32, (int)tile.Y * 64 + 32))
                continue;
            if (now - _pokeAt < 350)
                return true;
            _pokeAt = now;
            int mold = _registry.TryRead(piece.ItemId, out _, out CraftDesign design, out _) ? design.Mold : 0;
            where.localSound(ToymakerTrade.VoiceOf(mold));
            Rectangle box = piece.GetBoundingBox();
            // A heart floats up from the toy: the game's own little heart, for this player only
            where.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(211, 428, 7, 6), 2000f, 1, 0,
                new Vector2(box.Center.X - 14, box.Y - 40), flicker: false, flipped: false, 1f, 0f, Color.White, 4f, 0f, 0f, 0f)
            {
                motion = new Vector2(0f, -0.8f),
                alphaFade = 0.014f,
            });
            return true;
        }

        return false;
    }

    // ── Drawing over the world ──────────────────────────────────────────────────────────────

    private static void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        GameLocation? where = Game1.currentLocation;
        if (where == null || _registry == null || Game1.eventUp && Game1.CurrentEvent?.isFestival != true)
            return;

        try
        {
            if (!where.IsOutdoors)
                DrawWindowLight(e.SpriteBatch, where);
            else if (KiteWeather(where))
                DrawKites(e.SpriteBatch, where);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.LogOnce($"[Crafts] Could not draw a kite or a window light: {ex.Message}", LogLevel.Trace);
        }
    }

    /// <summary>Sunlight through stained glass: the window's own colours, upside down and soft, on the floor under it.</summary>
    private static void DrawWindowLight(SpriteBatch b, GameLocation where)
    {
        if (Game1.timeOfDay >= Game1.getTrulyDarkTime(where) || where.IsRainingHere())
            return;
        // The light is strongest at noon and fades toward both ends of the day
        float sun = 1f - Math.Abs(Game1.timeOfDay - 1300) / 1100f;
        float strength = Math.Clamp(.16f + sun * .26f, .1f, .42f);
        float shimmer = 1f + .06f * (float)Math.Sin((Game1.currentGameTime?.TotalGameTime.TotalSeconds ?? 0) * 1.3);
        foreach (Furniture piece in where.furniture)
        {
            if (!piece.ItemId.StartsWith(GlassPrefix, StringComparison.Ordinal) || !Utility.isOnScreen(piece.TileLocation * 64f, 320))
                continue;
            Texture2D? floor = FloorOf(piece.ItemId);
            if (floor == null)
                continue;
            Rectangle box = piece.GetBoundingBox();
            Vector2 at = Game1.GlobalToLocal(new Vector2(box.X - 8, box.Bottom + 6));
            b.Draw(floor, new Rectangle((int)at.X, (int)at.Y, 80, 176), null, Color.White * (strength * shimmer));
        }
    }

    /// <summary>The patch of light of one window, baked once on the CPU: the painted panes upside down, fading as they go.</summary>
    private static Texture2D? FloorOf(string itemId)
    {
        if (Floors.TryGetValue(itemId, out Texture2D? known))
            return known;
        if (_registry == null || !_registry.TryRead(itemId, out _, out CraftDesign design, out _))
            return null;
        const int w = 16, h = 32;
        Color[] glass = GlazierTrade.Paint(design);
        Color[] light = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float fade = 1f - y / (float)h * .75f;
            for (int x = 0; x < w; x++)
            {
                Color c = glass[(h - 1 - y) * w + x];
                if (c.A == 0)
                    continue;
                // Lead and frame cast a faint shadow; glass casts its colour (premultiplied, as the game draws)
                bool pane = c.R + c.G + c.B > 200 || PlayMolds.IsPane(c);
                float a = (pane ? 1f : .25f) * fade;
                light[y * w + x] = pane ? new Color((int)(c.R * a), (int)(c.G * a), (int)(c.B * a), (int)(255 * a)) : new Color(0, 0, 0, (int)(255 * a));
            }
        }

        Texture2D texture = CraftRegistry.ToTexture(light, w, h);
        Floors[itemId] = texture;
        return texture;
    }

    private static void DrawKites(SpriteBatch b, GameLocation where)
    {
        double seconds = Game1.currentGameTime?.TotalGameTime.TotalSeconds ?? 0;
        float step = (float)(Game1.currentGameTime?.ElapsedGameTime.TotalSeconds ?? 0);
        bool windy = Game1.isDebrisWeather;
        foreach (Farmer who in where.farmers)
        {
            long id = who.UniqueMultiplayerID;
            Item? held = who.ActiveObject;
            KiteHeight.TryGetValue(id, out float height);
            if (!IsKite(held))
            {
                if (height > 0)
                    KiteHeight.Remove(id);
                continue;
            }

            // Running pulls the kite up; standing lets it sink to a low hover. A windy day holds it high by itself.
            // "Running" is read from the ground actually covered, so a horse, a slope or another player's farmer all count
            bool moved = KiteSpot.TryGetValue(id, out Vector2 before) && Vector2.DistanceSquared(before, who.Position) > .25f;
            KiteSpot[id] = who.Position;
            float target = moved ? 1f : windy ? .85f : .3f;
            if (!Game1.paused && Game1.activeClickableMenu == null)
                height += Math.Sign(target - height) * Math.Min(Math.Abs(target - height), step * (target > height ? .42f : .22f));
            height = Math.Clamp(height, .12f, 1f);
            KiteHeight[id] = height;

            ParsedKite kite = Parse(held!);
            if (kite.Texture == null)
                continue;

            // The kite hangs downwind of the player: behind them when they run, with the breeze when they stand
            float side = who.FacingDirection == 1 ? -1f : who.FacingDirection == 3 ? 1f : (float)Math.Sin(seconds * .31 + id % 7);
            float sway = (float)Math.Sin(seconds * 1.7 + id % 5) * (10f + 14f * height);
            float bob = (float)Math.Sin(seconds * 2.3 + id % 3) * 8f;
            Vector2 hand = Game1.GlobalToLocal(who.Position + new Vector2(32f, -84f));
            Vector2 at = hand + new Vector2(side * (40f + 150f * height) + sway, -(70f + 330f * height) + bob);
            float tilt = side * .22f + sway * .006f;

            // String: a curve that sags, in short straight pieces
            Vector2 last = hand;
            for (int i = 1; i <= 10; i++)
            {
                float t = i / 10f;
                Vector2 point = Vector2.Lerp(hand, at, t) + new Vector2(0f, (float)Math.Sin(t * Math.PI) * 26f * (1.2f - height));
                Line(b, last, point, Color.White * .75f);
                last = point;
            }

            // Ribbons of the kite's own colours trail behind and wave
            for (int i = 1; i <= 7; i++)
            {
                float wave = (float)Math.Sin(seconds * 5.2 - i * .8 + id % 5) * (3f + i * 1.6f);
                Vector2 ribbon = at + new Vector2(-side * i * 5f + wave, 30f + i * 11f);
                b.Draw(Game1.staminaRect, new Rectangle((int)ribbon.X - 3, (int)ribbon.Y, 7, 8), i % 2 == 0 ? kite.A : kite.B);
            }

            // A soft shadow far below tells how high it is
            b.Draw(Game1.shadowTexture, hand + new Vector2(side * (40f + 150f * height) + sway, 110f), Game1.shadowTexture.Bounds,
                Color.White * (.5f - .3f * height), 0f, new Vector2(Game1.shadowTexture.Bounds.Center.X, Game1.shadowTexture.Bounds.Center.Y), 2.2f - height, SpriteEffects.None, 0f);
            b.Draw(kite.Texture, at, kite.Source, Color.White, tilt, new Vector2(8f, 8f), 4f + height, SpriteEffects.None, 1f);
        }
    }

    private readonly record struct ParsedKite(Texture2D? Texture, Rectangle Source, Color A, Color B);

    private static ParsedKite Parse(Item kite)
    {
        var data = ItemRegistry.GetDataOrErrorItem(kite.QualifiedItemId);
        if (data.IsErrorItem)
            return default;
        if (!Ribbons.TryGetValue(kite.ItemId, out (Color A, Color B) ribbons))
        {
            ribbons = (new Color(224, 72, 72), new Color(248, 216, 72));
            if (_registry != null && _registry.TryRead(kite.ItemId, out _, out CraftDesign design, out _))
            {
                // The two dyes the maker used most
                int[] used = new int[CraftDesign.DyeCount];
                foreach (byte cell in design.Cells)
                    used[cell]++;
                used[0] = 0;
                int first = Array.IndexOf(used, Math.Max(1, MaxOf(used)));
                if (first > 0)
                {
                    used[first] = 0;
                    int second = Array.IndexOf(used, Math.Max(1, MaxOf(used)));
                    ribbons = (design.Dyes[first], second > 0 ? design.Dyes[second] : Color.White);
                }
            }

            Ribbons[kite.ItemId] = ribbons;
        }

        return new ParsedKite(data.GetTexture(), data.GetSourceRect(), ribbons.A, ribbons.B);
    }

    private static int MaxOf(int[] values)
    {
        int best = 0;
        foreach (int value in values)
            best = Math.Max(best, value);
        return best;
    }

    private static void Line(SpriteBatch b, Vector2 from, Vector2 to, Color color)
    {
        Vector2 delta = to - from;
        b.Draw(Game1.staminaRect, from, null, color, (float)Math.Atan2(delta.Y, delta.X), Vector2.Zero, new Vector2(delta.Length(), 2f), SpriteEffects.None, 1f);
    }
}
