using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// The grandchildren, where anybody can see them: in the crib, crawling around their parents' house, running in front of the door,
/// and on Sundays at the house of the player. Each computer moves them on its own; nothing of this is written in the save.
/// </summary>
internal static class Grandchildren
{
    private const int CrawlsFrom = 27, TalksFrom = 34, WalksUntil = 63;

    /// <summary>They go to class once they walk, also if nobody was there to see their first steps.</summary>
    internal static bool GoesToSchool(Kid kid) => kid.Walks && (kid.Days > WalksUntil || kid.Album.Has(ChildAlbum.Steps));
    private static readonly Rectangle CribBack = new(0, 150, 30, 28), CribFront = new(32, 150, 30, 28);

    private sealed class Here
    {
        public GameLocation? Place;
        public int Time = -1, Date = -1;
        public readonly List<KidPuppet> All = new();
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);
        public string? Greeted;
    }

    private static readonly PerScreen<Here> Screens = new(static () => new Here());

    internal static IReadOnlyList<KidPuppet> All => Screens.Value.All;

    internal static void Forget() => Screens.ResetAllScreens();

    /// <summary>Somebody has just been taken up or put down.</summary>
    internal static void LookAgain() => Screens.Value.Time = -1;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    // ------------------------------------------------------------------ who is here
    internal static void Tick(uint ticks)
    {
        Here here = Screens.Value;
        GameLocation? place = Game1.currentLocation;
        if (!FamilyLife.IsOn || place == null || Game1.eventUp)
        {
            here.All.Clear();
            here.Place = null;
            return;
        }
        if (!ReferenceEquals(here.Place, place) || here.Time != Game1.timeOfDay)
            Gather(here, place);
        if (here.All.Count == 0)
            return;
        bool isFree = Moment.IsFree && !GameHost.IsOn;
        foreach (KidPuppet one in here.All)
        {
            one.Breathe(Game1.currentGameTime);
            if (Game1.activeClickableMenu == null || Game1.IsMultiplayer)
                one.Wander();
            if (isFree && ticks % 60 == 0)
                Notice(here, one, ticks);
        }
    }

    private static void Gather(Here here, GameLocation place)
    {
        if (!ReferenceEquals(here.Place, place))
            here.All.Clear();
        if (here.Date != Game1.Date.TotalDays)
        {
            here.Date = Game1.Date.TotalDays;
            here.Done.Clear();
            here.Greeted = null;
        }
        (here.Place, here.Time) = (place, Game1.timeOfDay);
        var stay = new HashSet<string>(StringComparer.Ordinal);
        foreach (Farmer elder in Game1.getAllFarmers())
        {
            foreach (GrownChildProfile parent in FamilyLife.Mine(elder))
            {
                if (Kid.Of(elder, parent) is not { } kid || Shoulders.IsCarried(kid.Id) || HideAndSeek.Plays(kid.Id) || SchoolDays.IsAway(kid.Id) || DoorFor(kid, place) is not { } door)
                    continue;
                stay.Add(kid.Id);
                KidPuppet? one = here.All.FirstOrDefault(each => each.Kid.Id == kid.Id);
                if (one == null)
                {
                    HashSet<Point> room = KidPuppet.Around(place, door);
                    if (room.Count == 0)
                        continue;
                    Point at = kid.Days < CrawlsFrom ? CribSpot(room) : room.ElementAt(Game1.random.Next(room.Count));
                    here.All.Add(one = new KidPuppet(kid, place, at) { IsInCrib = kid.Days < CrawlsFrom });
                    one.Room.UnionWith(room);
                }
                one.Kid = kid;
            }
        }
        here.All.RemoveAll(one => !stay.Contains(one.Kid.Id));
    }

    /// <summary>Next to a wall, where nobody walks by.</summary>
    private static Point CribSpot(HashSet<Point> room)
    {
        Point first = room.First();
        return room.Where(at => !room.Contains(at + new Point(0, -1)) && room.Contains(at + new Point(0, 1)))
            .OrderByDescending(at => Math.Abs(at.X - first.X) + Math.Abs(at.Y - first.Y)).DefaultIfEmpty(first).First();
    }

    /// <summary>The door they would come out of, if at this time of the day they are in this place.</summary>
    private static Point? DoorFor(Kid kid, GameLocation place)
    {
        int now = Game1.timeOfDay;
        bool isPlayTime = now is >= 900 and < 1800;
        if (IsVisiting(kid))
            return isPlayTime ? place is FarmHouse house && house.OwnerId == kid.Elder.UniqueMultiplayerID ? house.getEntryLocation() + new Point(0, -3) : null : HomeDoor(kid, place, now);
        return HomeDoor(kid, place, now);
    }

    /// <summary>On Sundays they spend the day with their grandparents.</summary>
    internal static bool IsVisiting(Kid kid) => Game1.dayOfMonth % 7 == 0 && kid.Days >= CrawlsFrom && !Utility.isFestivalDay();

    private static Point? HomeDoor(Kid kid, GameLocation place, int now)
    {
        GrownChildProfile parent = kid.Parent!;
        string home = string.IsNullOrWhiteSpace(parent.HomeLocationName) ? parent.AssignedCottageIndoorsName : parent.HomeLocationName;
        bool isOut = kid.Walks && now is >= 900 and < 1800;
        if (string.Equals(place.NameOrUniqueName, home, StringComparison.OrdinalIgnoreCase))
        {
            bool isWet = Game1.isRaining || Game1.isLightning || Game1.isSnowing;
            return now is >= 600 and < 2100 && (!isOut || isWet) && place.warps.FirstOrDefault() is { } way ? new Point(way.X, way.Y - 3) : null;
        }
        if (!isOut || !place.IsOutdoors || place.IsRainingHere() || place.IsSnowingHere() || Utility.isFestivalDay())
            return null;
        foreach (Building house in place.buildings)
        {
            if (string.Equals(house.GetIndoorsName(), home, StringComparison.OrdinalIgnoreCase))
                return house.getPointForHumanDoor() + new Point(0, 2);
        }
        ChildTerritoryData ground = parent.Territory;
        return ground.HomeDoorX >= 0 && string.Equals(place.NameOrUniqueName, ground.HomeExteriorLocationName, StringComparison.OrdinalIgnoreCase) ? new Point(ground.HomeDoorX, ground.HomeDoorY + 2) : null;
    }

    // ------------------------------------------------------------------ what they want
    /// <summary>What can only be lived once: the first word and the first steps.</summary>
    private static string? Wanted(Here here, Kid kid)
    {
        if (kid.Elder.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID || kid.Days < TalksFrom)
            return null;
        ChildAlbum album = kid.Album;
        string? moment = !kid.Walks ? album.Has(ChildAlbum.Word) ? null : ChildAlbum.Word : kid.Days <= WalksUntil && !album.Has(ChildAlbum.Steps) ? ChildAlbum.Steps : null;
        return moment != null && !here.Done.Contains(kid.Id + moment) ? moment : null;
    }

    private static void Notice(Here here, KidPuppet one, uint ticks)
    {
        if (one.IsInCrib)
        {
            if (ticks % 480 == 0)
                CloudThought.Show(one, "own:moon", 3000, CloudMood.Sleepy);
            return;
        }
        Farmer me = Game1.player;
        float far = Vector2.Distance(one.Tile, me.Tile);
        if (Wanted(here, one.Kid) is { } moment)
        {
            if (ticks % 240 == 0)
                CloudThought.Show(one, moment == ChildAlbum.Word ? "own:talk" : "own:steps", 4600, CloudMood.Sunny);
            if (far < 5f && here.Greeted != one.Kid.Id + moment)
            {
                here.Greeted = one.Kid.Id + moment;
                Game1.addHUDMessage(new HUDMessage(I18n.Get("child.hud." + moment, new { childName = one.Kid.Name }), HUDMessage.newQuest_type) { timeLeft = 7000f });
            }
            return;
        }
        if (far > 4.5f || !here.Done.Add(one.Kid.Id + "hello"))
            return;
        one.Cheer();
        Game1.playSound("dwop");
        bool isMine = one.Kid.Elder.UniqueMultiplayerID == me.UniqueMultiplayerID;
        one.Say(one.Kid.Walks ? I18n.Get((isMine ? IsVisiting(one.Kid) ? "child.hello.sunday.v" : "child.hello.walks.v" : "child.hello.other.v") + (1 + Game1.random.Next(3)), one.Kid.Words(me)) : I18n.Get("child.hello.crawls.v" + (1 + Game1.random.Next(2))));
    }

    // ------------------------------------------------------------------ a click
    private static KidPuppet? At(Vector2 world)
    {
        foreach (KidPuppet one in All)
        {
            if (Vector2.Distance(one.Tile, Game1.player.Tile) < 3.2f && new Rectangle((int)one.Position.X - 12, (int)one.Position.Y - (one.Kid.Walks ? 64 : 24), 88, one.Kid.Walks ? 132 : 92).Contains(world))
                return one;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } one)
            return false;
        Here here = Screens.Value;
        one.Stay(2500);
        if (Wanted(here, one.Kid) is not { } moment)
        {
            KidTalk.Open(one.Kid, one);
            return true;
        }
        Kid kid = one.Kid;
        Farmer me = Game1.player;
        NPC? parent = FamilyLife.NpcOf(kid.Parent!);
        CloudThought.Let(one.Name);
        me.Halt();
        void Done(string what)
        {
            here.Done.Add(kid.Id + moment);
            kid.Live(moment, what);
        }
        Game1.activeClickableMenu = moment == ChildAlbum.Word ? new WordRoom(me, kid.Look, parent, Done, isGrandchild: true) : new StepsRoom(me, kid.Look, parent, () => Done(string.Empty));
        return true;
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b)
    {
        foreach (KidPuppet one in All)
            Draw(b, one);
    }

    internal static void Draw(SpriteBatch b, KidPuppet one)
    {
        if (!Utility.isOnScreen(one.Position, 128))
            return;
        Vector2 feet = Game1.GlobalToLocal(Game1.viewport, one.Position + new Vector2(32f, 58f));
        float layer = (one.Position.Y + 40f) / 10000f;
        double age = Now + one.Name.Length * 370;
        if (one.IsInCrib)
        {
            Texture2D bits = WardrobeModule.Art("assets/evening/stage_bits.png");
            var corner = new Vector2(MathF.Round(feet.X - 60f), MathF.Round(feet.Y - 100f));
            b.Draw(bits, corner, CribBack, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer - 2E-05f);
            one.Kid.Look.Draw(b, corner + new Vector2(60f, 76f), 2, 0, 4f, 1f, age, layer: layer - 1E-05f, isAsleep: true);
            b.Draw(bits, corner, CribFront, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer);
            return;
        }
        if (one.IsSeated && one.Kid.Look.Sheet is { } sheet)
        {
            // from the waist up, and lower: the legs are folded on the cushion
            Rectangle half = one.Kid.Look.Piece(one.FacingDirection, 0, age, one.IsCheering);
            half.Height -= 6;
            Vector2 seat = feet + new Vector2(-32f, -98f + one.Hop * 0.5f);
            b.Draw(sheet, seat, half, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer);
            DrawHat(b, one, seat, layer);
            return;
        }
        int step = !one.IsWalking ? 0 : one.Kid.Walks ? (int)(age / 130) % 4 : 1 + (int)(age / 190) % 3;
        b.Draw(Game1.shadowTexture, feet, null, Color.White * 0.9f, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), one.Kid.Walks ? 2.6f : 3.2f, SpriteEffects.None, layer - 1E-05f);
        one.Kid.Look.Draw(b, feet + new Vector2(0f, one.Hop), one.FacingDirection, step, 4f, 1f, age, one.IsCheering, layer);
        DrawHat(b, one, feet + new Vector2(-32f, -128f + one.Hop), layer);
    }

    /// <param name="corner">Where their picture begins.</param>
    private static void DrawHat(SpriteBatch b, KidPuppet one, Vector2 corner, float layer) => one.Hat?.draw(b, corner + new Vector2(-2f, 6f - one.Kid.Look.Lift * 4f), 1.3333334f, 1f, layer + 1E-07f, one.FacingDirection switch { 0 => 0, 1 => 1, 3 => 3, _ => 2 });

    /// <summary>The words over their heads, which the game only draws for the people of its own list.</summary>
    internal static void DrawAbove(SpriteBatch b)
    {
        foreach (KidPuppet one in All)
            one.drawAboveAlwaysFrontLayer(b);
    }
}
