using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>
/// The karts on the map of always: the ones that wait where somebody has left them, the ones in which other players go by, and the
/// one that comes down on a cloud when it is whistled for.
/// </summary>
internal static class Parking
{
    private const int PageWide = 64, PageTall = 80;
    private static readonly Point PageMiddle = new(32, 50);

    /// <summary>From how far one can touch a kart, in tiles.</summary>
    private const float Reach = 2.7f;

    /// <summary>How long a kart takes to come down, and from how high, in pixels of the map.</summary>
    private const double ComesMs = 1500, GoesMs = 700;
    private const float From = 560f;

    /// <summary>A kart that comes.</summary>
    private sealed class Coming
    {
        public Stall Stall;
        public double Since;
        public bool HasLanded;
    }

    /// <summary>Whoever goes in a kart, as they are seen from outside.</summary>
    private sealed class Rider
    {
        public Crew Crew = null!;
        public readonly Dictionary<(Paint, int), Texture2D> Pictures = new();
    }

    private static readonly Dictionary<(Paint Paint, int Side, int Season), Texture2D> Waiting = new();
    private static readonly Dictionary<long, Rider> Riders = new();
    private static readonly PerScreen<Coming?> On = new();

    // ------------------------------------------------------------------ touching
    /// <summary>The kart that the local player can touch in a place: theirs or, at home, the one that is for sale.</summary>
    private static (Stall Stall, Cart Cart, bool IsHome)? Here(GameLocation place)
    {
        Farmer me = Game1.player;
        Cart? mine = OwnKart.Of(me);
        Stall? stall = mine == null ? OwnKart.HomeOf(me) : OwnKart.Where(me);
        if (stall is not { } there || there.Place != place.NameOrUniqueName)
            return null;
        return (there, mine ?? new Cart(new Paint(Dyes.Blond, Dyes.Wood), 0), mine == null || OwnKart.LeftAt(me) == null);
    }

    /// <summary>Whether a point of the map is over a kart, and the farmer near enough.</summary>
    private static bool IsOver(Stall stall, Vector2 at) =>
        MathF.Abs(at.X - stall.At.X) < 1.05f && at.Y - stall.At.Y is > -1.35f and < 0.95f && Vector2.Distance(Game1.player.getStandingPosition() / 64f, stall.At) < Reach;

    /// <summary>Whether there is a kart there that can be touched.</summary>
    internal static bool IsUnder(Vector2 pixels) => FlightHost.Enabled && Game1.currentLocation is { } place && Here(place) is { } here && IsOver(here.Stall, pixels / 64f);

    /// <summary>Somebody touches the map. At home the kart is painted; anywhere else one gets in.</summary>
    internal static bool Touch(Vector2 pixels, Vector2 grabbed)
    {
        if (!FlightHost.Enabled || On.Value is { HasLanded: false } || Game1.currentLocation is not { } place || Here(place) is not { } here)
            return false;
        // with a gamepad there is no pointer: what counts is where the farmer looks
        if (!IsOver(here.Stall, pixels / 64f) && (DevicePieces.WasMouseVisible || !IsOver(here.Stall, grabbed + new Vector2(0.5f))))
            return false;
        // a finger is also how one walks: nobody sets off by accident. On a phone the kart is taken from the wheel of clouds
        if (PhoneScreen.IsTouch && !here.IsHome)
            return false;
        return here.IsHome ? KartBook.Open() : DriveHost.Start();
    }

    // ------------------------------------------------------------------ whistling
    /// <summary>The key of the kart: it comes, or one gets in if it is already there.</summary>
    internal static bool Whistle()
    {
        Farmer me = Game1.player;
        if (!FlightHost.Enabled || !Context.CanPlayerMove || OwnKart.Of(me) == null || On.Value is { HasLanded: false })
            return false;
        GameLocation place = me.currentLocation;
        if (OwnKart.Where(me) is { } waits && waits.Place == place.NameOrUniqueName && Vector2.Distance(waits.At, me.getStandingPosition() / 64f) < Reach)
            return DriveHost.Start();
        if (!DriveHost.CanStart(place) || me.isRidingHorse())
        {
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HUDMessage(I18n.Get("air.drive.nowhere"), HUDMessage.error_type));
            return true;
        }
        Vector2 at = NearTo(place, me.getStandingPosition() / 64f);
        var stall = new Stall(place.NameOrUniqueName, at, at.X < me.getStandingPosition().X / 64f ? MathHelper.PiOver2 : -MathHelper.PiOver2);
        OwnKart.Leave(me, stall);
        On.Value = new Coming { Stall = stall };
        SeasonGame.Say("flute", 1900, 0.9f);
        DelayedAction.functionAfterDelay(static () => SeasonGame.Say("flute", 2300, 0.9f), 190);
        return true;
    }

    /// <summary>Some free ground beside a point, with room for four wheels.</summary>
    internal static Vector2 NearTo(GameLocation place, Vector2 at, float heading = 0f)
    {
        (float sin, float cos) = MathF.SinCos(heading);
        foreach ((float aside, float ahead) in new[] { (-1.7f, 0f), (1.7f, 0f), (0f, -1.8f), (0f, 1.8f), (-1.6f, -1.6f), (1.6f, -1.6f), (-1.6f, 1.6f), (1.6f, 1.6f), (-1f, 0f), (1f, 0f), (0f, 1f), (0f, -1f) })
        {
            Vector2 there = at + new Vector2(aside * cos + ahead * sin, aside * sin - ahead * cos);
            if (Scout.CanStand(place, new Point((int)MathF.Floor(there.X), (int)MathF.Floor(there.Y))))
                return new Vector2(MathF.Floor(there.X) + 0.5f, MathF.Floor(there.Y) + 0.5f);
        }
        return at;
    }

    internal static void Tick()
    {
        if (On.Value is not { } coming)
            return;
        if (Game1.currentLocation?.NameOrUniqueName != coming.Stall.Place || Game1.eventUp)
        {
            On.Value = null;
            return;
        }
        if (Game1.paused || Game1.activeClickableMenu != null && !Context.IsMultiplayer)
            return;
        coming.Since += Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds;
        if (!coming.HasLanded && coming.Since >= ComesMs)
        {
            coming.HasLanded = true;
            Hum.Once(Hum.TouchCue, 0.8f, 1300, "woodyHit");
        }
        if (coming.Since >= ComesMs + GoesMs)
            On.Value = null;
    }

    // ------------------------------------------------------------------ how it looks
    private static Texture2D Bake(Paint paint, int side, int season, Crew? crew)
    {
        var page = new Miniature(PageWide, PageTall, PageMiddle);
        page.Clear();
        float heading = OwnKart.HeadingOf(side);
        VoxelModel model = crew == null ? Strips.Outdoors(Karts.Of(paint), season) : Karts.Of(paint);
        page.Add(model, heading);
        crew?.Sit(page, model, new Pose(Vector3.Zero, heading, 0f, 0f));
        page.Outline();
        var picture = new Texture2D(Game1.graphics.GraphicsDevice, PageWide, PageTall);
        picture.SetData(page.Page);
        return picture;
    }

    /// <summary>A kart that waits, seen from one of its sides.</summary>
    internal static Texture2D Resting(Paint paint, int side, int season)
    {
        if (Waiting.TryGetValue((paint, side, season), out Texture2D? known) && !known.IsDisposed)
            return known;
        if (Waiting.Count > 40)
            Clean(Waiting);
        return Waiting[(paint, side, season)] = Bake(paint, side, season, null);
    }

    /// <summary>The middle of a kart in its picture.</summary>
    internal static Vector2 RestingMiddle => PageMiddle.ToVector2();

    private static void Clean<T>(Dictionary<T, Texture2D> all) where T : notnull
    {
        foreach (Texture2D each in all.Values)
            each.Dispose();
        all.Clear();
    }

    /// <summary>Among the people of the map.</summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        if (!FlightHost.Enabled || !place.IsOutdoors || Strips.IsAside)
            return;
        string name = place.NameOrUniqueName;
        int season = (int)place.GetSeason();
        bool isSold = false;
        foreach (Farmer who in Game1.getOnlineFarmers())
        {
            if (OwnKart.Of(who) is not { } cart)
                continue;
            isSold |= who.IsLocalPlayer;
            if (OwnKart.Driving(who) is { } side)
            {
                if (!who.IsLocalPlayer && ReferenceEquals(who.currentLocation, place))
                    DrawRider(b, who, cart, side);
            }
            else if (OwnKart.Where(who) is { } stall && stall.Place == name)
            {
                Coming? coming = who.IsLocalPlayer ? On.Value : null;
                Draw(b, Resting(cart.Paint, OwnKart.SideOf(stall.Heading), season), stall.At, coming);
            }
        }
        // the one that nobody has painted yet waits for whoever does not have any
        if (!isSold && Here(place) is { } here)
            Draw(b, Resting(here.Cart.Paint, OwnKart.SideOf(here.Stall.Heading), season), here.Stall.At, null);
    }

    private static void Draw(SpriteBatch b, Texture2D picture, Vector2 at, Coming? coming)
    {
        Vector2 ground = at * 64f;
        float high = 0f, gone = 0f, line = (ground.Y + 16f) / 10000f;
        if (coming != null)
        {
            float t = Math.Clamp((float)(coming.Since / ComesMs), 0f, 1f);
            high = From * (1f - t) * (1f - t);
            gone = Math.Clamp((float)((coming.Since - ComesMs) / GoesMs), 0f, 1f);
        }
        Texture2D shade = Game1.shadowTexture;
        float near = 1f - high / From;
        b.Draw(shade, Game1.GlobalToLocal(Game1.viewport, ground), null, Color.White * (0.3f + 0.5f * near), 0f, new Vector2(shade.Width / 2f, shade.Height / 2f), new Vector2(8.5f, 6.5f) * (0.5f + 0.5f * near), SpriteEffects.None, 0.00002f);
        Vector2 lifted = Game1.GlobalToLocal(Game1.viewport, ground - new Vector2(0f, high));
        if (coming != null && gone < 1f)
        {
            // the cloud that brings it goes up again without it
            Vector2 cloud = lifted - new Vector2(0f, gone * gone * From);
            b.Draw(AirPort.Cushion, cloud + new Vector2(0f, 10f), null, Color.White * MathF.Min(1f, 2f - gone * 2f), 0f, AirPort.CushionMiddle.ToVector2(), 2.6f, SpriteEffects.None, line - 0.00001f);
        }
        b.Draw(picture, lifted, null, Color.White, 0f, PageMiddle.ToVector2(), 4f, SpriteEffects.None, line);
    }

    /// <summary>Another player goes by: the game does not draw them, so they are drawn here with their kart.</summary>
    private static void DrawRider(SpriteBatch b, Farmer who, Cart cart, int side)
    {
        if (!Riders.TryGetValue(who.UniqueMultiplayerID, out Rider? rider))
            Riders[who.UniqueMultiplayerID] = rider = new Rider { Crew = new Crew(who, null) };
        if (!rider.Crew.Ready)
        {
            rider.Crew.Sketch(b);
            return;
        }
        if (!rider.Pictures.TryGetValue((cart.Paint, side), out Texture2D? picture) || picture.IsDisposed)
            rider.Pictures[(cart.Paint, side)] = picture = Bake(cart.Paint, side, 0, rider.Crew);
        Draw(b, picture, OwnKart.SpotOf(who), null);
    }

    internal static void NewDay()
    {
        On.Value = null;
        Drop();
    }

    /// <summary>They may have changed their clothes.</summary>
    private static void Drop()
    {
        foreach (Rider rider in Riders.Values)
            Clean(rider.Pictures);
        Riders.Clear();
    }

    internal static void Forget()
    {
        On.ResetAllScreens();
        Drop();
        Clean(Waiting);
    }
}
