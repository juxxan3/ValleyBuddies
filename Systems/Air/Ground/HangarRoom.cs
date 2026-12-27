using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;
using xTile;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>
/// The inside of the hangar. Each plane has its own bay, with a rug in the shape of a cloud: the ones that somebody has rest there
/// painted with their colors, and the others are only a chalk drawing. There is also a table with the chart of the sky, and a
/// desk where the cloud with the hat keeps the catalog.
/// </summary>
internal static class HangarRoom
{
    public const string MapName = "juxxan.valleybuddies_HangarRoom";

    private const string Mine = "juxxan.valleybuddies_", ChartAction = Mine + "Chart", BookAction = Mine + "Book", BayAction = Mine + "Bay", LookAction = Mine + "Look", RadioAction = Mine + "Radio", CloudAction = Mine + "Cloud";
    private const string Solid = "Buildings", SheetId = "hangar";

    /// <summary>The first tile of each bay and its size. A plane takes the two rows in the middle.</summary>
    private const int BayCols = 5, BayRows = 3;

    private static Point CornerOf(int bay) => new(2 + bay % 3 * 9, 6 + bay / 3 * 5);

    /// <summary>Which plane rests in each bay, under its own drawing of the wall: the tall ones at the back, so they do not hide the others.</summary>
    private static readonly Plane[] Bays = Array.ConvertAll(new[] { "stork", "whale", "swallow", "manta", "ladybug", "star" }, static id => Array.Find(Fleet.All, plane => plane.Id == id)!);

    /// <summary>Where the cloud floats, behind its desk, and where the radio is, in tiles.</summary>
    private static readonly Vector2 Desk = new(22f, 14.95f), Radio = new(8.5f, 15f);

    /// <summary>The tiles that the cloud covers, for whoever points at it from the other side of the desk.</summary>
    private static readonly Rectangle CloudTiles = new(21, 13, 2, 2);

    /// <summary>How many things the cloud knows how to say in its hangar.</summary>
    private const int Lines = 8;

    /// <summary>What there is on each screen, because each one has its own map.</summary>
    private sealed class Room
    {
        /// <summary>The planes that are on its map, one bit each, and the ones to draw.</summary>
        public int Dressed;
        public readonly (Plane Plane, Paint Paint)?[] Here = new (Plane, Paint)?[Bays.Length];

        /// <summary>The radio of the hangar only knows one song.</summary>
        public bool Sings;

        /// <summary>What the cloud is saying, the last thing that it said and the day it did.</summary>
        public CloudNote? Note;
        public int Line = -1, SpokeOn = -1;

        /// <summary>When its farmer came in.</summary>
        public double Since;
    }

    private static readonly PerScreen<Room> On = new(static () => new Room());

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Initialize(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += static (_, e) =>
        {
            if (e.NameWithoutLocale.IsEquivalentTo("Maps/" + MapName))
                e.LoadFromModFile<Map>("assets/hangar/room.tmx", AssetLoadPriority.Exclusive);
        };
        helper.Events.Player.Warped += static (_, e) =>
        {
            if (!e.IsLocalPlayer)
                return;
            Room room = On.Value;
            (room.Dressed, room.Note, room.Since) = (0, null, Now);
            bool isIn = Is(e.NewLocation);
            if (room.Sings && !isIn)
                Turn(false);
            if (isIn)
                Look(room);
        };
        GameLocation.RegisterTileAction(ChartAction, static (place, _, who, _) => who.IsLocalPlayer && AirPort.Greet(place));
        GameLocation.RegisterTileAction(BookAction, static (_, _, who, _) => who.IsLocalPlayer && (CloudTiles.Contains(Game1.currentCursorTile) ? Speak() : Read(null)));
        GameLocation.RegisterTileAction(BayAction, static (_, args, who, _) => who.IsLocalPlayer && Read(args.Length > 1 ? args[1] : null));
        GameLocation.RegisterTileAction(LookAction, static (_, args, who, _) => who.IsLocalPlayer && args.Length > 1 && LookAt(args[1], who));
        GameLocation.RegisterTileAction(CloudAction, static (_, _, who, _) => who.IsLocalPlayer && Speak());
        GameLocation.RegisterTileAction(RadioAction, static (_, _, who, _) =>
        {
            if (!who.IsLocalPlayer)
                return false;
            Turn(!On.Value.Sings);
            Game1.playSound(On.Value.Sings ? "dwoop" : "dwop");
            return true;
        });
    }

    /// <summary>Back at the title there is no hangar, nor a radio that is on.</summary>
    internal static void Forget() => On.ResetAllScreens();

    /// <summary>Everything that is there says something to whoever touches it.</summary>
    private static bool LookAt(string what, Farmer who)
    {
        // the bench is where things are made, for whoever has something to put on it
        if (what == "bench" && FlightHost.Enabled && who.IsLocalPlayer && Workbench.Open())
            return true;
        Game1.playSound(what switch { "engine" => "clank", "barrels" => "drumkit0", "plant" => "leafrustle", "ladder" => "woodyStep", "log" => "shwip", _ => "dwop" });
        int flights = FlightHost.FlightsOf(who);
        Game1.drawObjectDialogue(I18n.Get(what == "log" && flights == 0 ? "air.room.log.empty" : "air.room." + what, new { number = flights }));
        return true;
    }

    /// <summary>The cloud says the next of the things that it knows: it does not repeat one until it has said them all.</summary>
    private static bool Speak()
    {
        Room room = On.Value;
        string which;
        if (room.SpokeOn != Game1.Date.TotalDays && Fleet.Current(Game1.player) == null)
            which = "empty";
        else
        {
            room.Line = room.Line < 0 ? Game1.random.Next(Lines) : (room.Line + 1) % Lines;
            which = (room.Line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        room.SpokeOn = Game1.Date.TotalDays;
        string words = I18n.Get("air.room.cloud." + which, new { playerName = Game1.player.Name });
        room.Note = new CloudNote(null, words, CloudMood.Sunny, 420, CloudNote.TimeFor(words) + 1400) { Voice = Chatter.CloudsVoice };
        return true;
    }

    private static void Turn(bool on)
    {
        bool sings = On.Value.Sings = on && Game1.soundBank?.Exists(Hum.SongCue) == true;
        if (!sings)
        {
            Game1.stopMusicTrack(MusicContext.SubLocation);
            return;
        }
        Game1.changeMusicTrack(Hum.SongCue, track_interruptable: false, MusicContext.SubLocation);
        Game1.player.songsHeard.Remove(Hum.SongCue);
    }

    private static bool Read(string? plane)
    {
        if (!FlightHost.Enabled)
            return false;
        PlaneBook.Open(null, plane: plane);
        return true;
    }

    private static bool Is(GameLocation? place) => place?.mapPath.Value?.EndsWith(MapName, StringComparison.Ordinal) == true;

    // ------------------------------------------------------------------ whose is each one
    /// <summary>The plane that rests in a bay: one's own, or the one of whoever lives in this farm; nothing while it is out.</summary>
    private static (Plane Plane, Paint Paint)? In(int bay)
    {
        (Plane, Paint)? found = null;
        foreach (Farmer who in Game1.getOnlineFarmers())
        {
            bool isOut = Berths.PlaneAt(who) != null || FlightHost.IsFlying(who);
            string? current = isOut ? Fleet.Current(who)?.Plane.Id : null;
            foreach ((Plane plane, Paint paint) in Fleet.OwnedBy(who))
            {
                if (plane.Id != Bays[bay].Id || plane.Id == current)
                    continue;
                if (who.IsLocalPlayer)
                    return (plane, paint);
                found ??= (plane, paint);
            }
        }
        return found;
    }

    /// <summary>Looks at which planes are at home, and says it as one bit each.</summary>
    private static int Look(Room room)
    {
        int now = 1;
        for (int bay = 0; bay < Bays.Length; bay++)
        {
            room.Here[bay] = In(bay);
            now |= room.Here[bay] != null ? 2 << bay : 0;
        }
        return now;
    }

    /// <summary>One cannot walk through a plane, and touching it opens the catalog where it is.</summary>
    internal static void Tick()
    {
        GameLocation? place = Game1.currentLocation;
        if (place == null || !Is(place) || place.Map.GetLayer(Solid) == null)
            return;
        Room room = On.Value;
        // the first time of the day that somebody comes in, the cloud says hello
        if (room.SpokeOn != Game1.Date.TotalDays && Now - room.Since > 900 && Context.CanPlayerMove)
            Speak();
        int now = Look(room);
        if (now == room.Dressed)
            return;
        room.Dressed = now;
        for (int bay = 0; bay < Bays.Length; bay++)
        {
            Point corner = CornerOf(bay);
            for (int x = corner.X; x < corner.X + BayCols; x++)
            {
                for (int y = corner.Y; y < corner.Y + BayRows - 1; y++)
                {
                    if ((now & 2 << bay) != 0)
                        place.setMapTile(x, y, 0, Solid, SheetId, $"{BayAction} {Bays[bay].Id}");     // the first tile of the sheet is empty
                    else
                        place.removeMapTile(x, y, Solid);
                }
            }
        }
    }

    // ------------------------------------------------------------------ how it looks
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        if (!Is(place))
            return;
        double now = Now;
        Room room = On.Value;
        for (int bay = 0; bay < Bays.Length; bay++)
        {
            Point corner = CornerOf(bay);
            var middle = new Vector2(corner.X + BayCols / 2f, corner.Y + 1.9f);
            (Plane Plane, Paint Paint)? here = room.Here[bay];
            Plane plane = here?.Plane ?? Bays[bay];
            Texture2D picture = AirPort.Resting(plane, here?.Paint ?? plane.Fresh, (int)Season.Summer);
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, middle * 64f);
            // what is only a dream is thinner than air
            b.Draw(picture, at, null, here != null ? Color.White : new Color(120, 150, 220) * (0.2f + 0.05f * MathF.Sin((float)now * 0.0014f + bay)), 0f, AirPort.RestingMiddle, 4f, SpriteEffects.None, here != null ? (corner.Y + BayRows - 0.6f) * 64f / 10000f : 0.0001f);
        }
        DrawCloud(b, room, now);
        for (int i = 0; room.Sings && i < 3; i++)
        {
            // the notes go up from the antenna, one after another
            float t = (float)((now * 0.00042 + i / 3.0) % 1.0);
            Vector2 at = Radio * 64f + new Vector2(MathF.Sin(t * 7f + i * 2f) * 22f + 14f, -56f - t * 120f);
            CloudBits.Draw(b, i == 1 ? CloudBit.NotePair : CloudBit.Note, Game1.GlobalToLocal(Game1.viewport, at), Color.White * MathF.Min(1f, MathF.Min(t * 6f, (1f - t) * 3f)), 4f, MathF.Sin(t * 9f + i) * 0.2f);
        }
    }

    /// <summary>The cloud at its desk: it floats, looks at whoever comes near, and hops while it speaks.</summary>
    private static void DrawCloud(SpriteBatch b, Room room, double now)
    {
        float hop = room.Note is { IsBeingSaid: true } ? -MathF.Round(MathF.Abs(MathF.Sin((float)now * 0.012f)) * 2f) : MathF.Round(MathF.Sin((float)now * 0.0021f) * 2f) - 1f;
        Texture2D sheet = AirPort.CloudSheet;
        Vector2 way = Game1.player.Tile + new Vector2(0.5f, 0f) - Desk;
        int side = MathF.Abs(way.X) > MathF.Abs(way.Y) + 1f ? way.X > 0f ? 1 : 3 : way.Y < 0f ? 0 : 2;
        int wide = sheet.Width / 4;
        b.Draw(sheet, Game1.GlobalToLocal(Game1.viewport, Desk * 64f + new Vector2(0f, hop * 4f)), new Rectangle(side * wide, 0, wide, sheet.Height), Color.White, 0f, new Vector2(wide / 2f, sheet.Height), 4f, SpriteEffects.None, (Desk.Y - 0.2f) * 64f / 10000f);
        b.Draw(Game1.shadowTexture, Game1.GlobalToLocal(Game1.viewport, Desk * 64f + new Vector2(0f, 6f)), null, Color.White * 0.7f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), 5f + hop * 0.2f, SpriteEffects.None, 0.0002f);
    }

    /// <summary>What the cloud says, over its desk and over everything else.</summary>
    internal static void DrawSigns(SpriteBatch b)
    {
        Room room = On.Value;
        if (room.Note is not { } note || !Is(Game1.currentLocation) || Game1.activeClickableMenu != null || Game1.eventUp || Game1.game1.takingMapScreenshot)
            return;
        double now = Now;
        if (note.IsGone(now))
        {
            room.Note = null;
            return;
        }
        Vector2 hat = Utility.ModifyCoordinatesForUIScale(Game1.GlobalToLocal(Game1.viewport, Desk * 64f - new Vector2(0f, AirPort.CloudSheet.Height * 4f + 14f)));
        float half = note.Width / 2f + 24f, x = Math.Clamp(hat.X, half, Math.Max(half, Game1.uiViewport.Width - half));
        note.Draw(b, new Vector2(x, hat.Y - 40f - note.Height / 2f), hat, now);
    }
}
