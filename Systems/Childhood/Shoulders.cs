using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// A little one on the shoulders of the player, or walking by their side: neighbors stop to say hello, and the child sees the
/// things that are lying around and points at them. The other players see them too.
/// </summary>
internal static class Shoulders
{
    private const string Key = "juxxan3.ValleyBuddies/shoulders";
    private const int HomeBy = 2000;

    private sealed class Ride
    {
        public Kid Kid = null!;
        public readonly HashSet<string> Greeted = new(StringComparer.Ordinal);
        public readonly HashSet<Vector2> Seen = new();
        public GameLocation? Place;
        public bool IsOnFoot;

        /// <summary>They were taken from the class, so nobody sits them down there again until they have left.</summary>
        public bool IsFromClass;
        public bool HasBeenInClass, IsToSchool;

        /// <summary>Whether they have gone through a door, and whether they have left the farm.</summary>
        public bool HasTravelled, HasBeenOut;
        public int Told;

        /// <summary>What they say depends on where they are.</summary>
        public string Root => IsOnFoot ? "child.walk." : "child.ride.";
        public double TalksAt, LooksAt, GreetsAt, CheersUntil, PointsUntil;
        public Vector2? Goal;
        public string Words = string.Empty;
    }

    private static readonly PerScreen<Ride?> Rides = new();

    /// <summary>How each one of them looks, by what is written on the farmer who carries them.</summary>
    private static readonly Dictionary<string, (Little Look, Hat? Hat, bool IsOnFoot)> Looks = new(StringComparer.Ordinal);

    /// <summary>Whoever walks by the side of each player.</summary>
    private static readonly Dictionary<long, KidPuppet> Walkers = new();

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool IsOn => Rides.Value != null;

    internal static bool IsCarried(string id) => Game1.getOnlineFarmers().Any(who => who.modData.TryGetValue(Key, out string? text) && text.StartsWith(id + "|", StringComparison.Ordinal));

    // ------------------------------------------------------------------ up and down
    internal static void Start(Kid kid, bool isOnFoot = false)
    {
        Farmer me = Game1.player;
        Stop(isTold: false);
        bool isFromClass = SchoolDays.IsAway(kid.Id) && Game1.currentLocation.NameOrUniqueName == SchoolHours.Library;
        SchoolDays.Take(kid);
        Hat? hat = kid.Own?.hat.Value;
        me.modData[Key] = string.Join('|', kid.Id, kid.Name.Replace('|', ' '), kid.Look.Asset, kid.Look.Lift, hat?.QualifiedItemId ?? string.Empty, isOnFoot ? "foot" : string.Empty);
        Walkers.Remove(me.UniqueMultiplayerID);
        if (kid.Own is { } child)
            KidCurtain.Hide(child, true);
        Grandchildren.LookAgain();
        string root = isOnFoot ? "child.walk." : "child.ride.";
        bool isToSchool = !isFromClass && SchoolDays.PupilOf(kid.Id) != null && SchoolDays.IsOnTime;
        Rides.Value = new Ride { Kid = kid, IsOnFoot = isOnFoot, IsFromClass = isFromClass, HasBeenInClass = isFromClass, IsToSchool = isToSchool, TalksAt = Now + 2500, LooksAt = Now + 9000, GreetsAt = Now + 1500, CheersUntil = Now + 1800, Words = I18n.Get(root + "up", kid.Words(me)) };
        Game1.playSound("dwop");
        Game1.addHUDMessage(new HUDMessage(I18n.Get(isToSchool ? "child.school.hint" : root + "hint", kid.Words(me)), HUDMessage.newQuest_type) { timeLeft = 6500f });
        if (!isOnFoot)
            kid.Live(ChildAlbum.Ride);
        Befriend(kid, 15);
    }

    /// <summary>Playing with a child of the player makes them love the player more, once a day for each thing.</summary>
    internal static void Befriend(Kid kid, int points)
    {
        if (kid.Own is { } child && Game1.player.friendshipData.ContainsKey(child.Name))
            Game1.player.changeFriendship(points, child);
        else if (kid.Parent is { } parent && Game1.getCharacterFromName(parent.ChildNpcId, mustBeVillager: false) is { } grown)
            Game1.player.changeFriendship(points, grown);
    }

    internal static void Stop(bool isTold = true, bool isHome = false)
    {
        Game1.player?.modData.Remove(Key);
        if (Rides.Value is not { } ride)
            return;
        Rides.Value = null;
        Walkers.Remove(Game1.player!.UniqueMultiplayerID);
        if (ride.Kid.Own is { } child)
            KidCurtain.Hide(child, false);
        Grandchildren.LookAgain();
        if (!isTold)
            return;
        // whoever has been fetched from class, or taken all the way home, does not go back
        bool goesToClass = !isHome && !ride.HasBeenInClass && SchoolDays.PutDown(ride.Kid, isThere: false);
        Game1.playSound("dwop");
        Game1.addHUDMessage(new HUDMessage(I18n.Get(goesToClass ? "child.school.goes" : ride.Root + "down", ride.Kid.Words(Game1.player!)), HUDMessage.newQuest_type) { timeLeft = 5000f });
    }

    /// <summary>The player has walked them to class: they sit down, and Penny says thank you.</summary>
    private static void Deliver(Ride ride, Farmer me, GameLocation place)
    {
        Kid kid = ride.Kid;
        Stop(isTold: false);
        SchoolDays.PutDown(kid, isThere: true);
        Game1.playSound("dwop");
        Game1.addHUDMessage(new HUDMessage(I18n.Get("child.school.arrive", kid.Words(me)), HUDMessage.newQuest_type) { timeLeft = 5500f });
        Befriend(kid, 20);
        if (SchoolDays.Teacher(place) is not { } penny)
            return;
        penny.showTextAboveHead(I18n.Get("child.school.penny.arrive", kid.Words(me)), duration: 3800);
        if (me.friendshipData.ContainsKey(penny.Name))
            me.changeFriendship(10, penny);
    }

    internal static void Forget()
    {
        Rides.ResetAllScreens();
        Looks.Clear();
        Walkers.Clear();
    }

    /// <summary>What a computer that was closed in the middle of a walk may have left written.</summary>
    internal static void NewDay()
    {
        Rides.Value = null;
        Game1.player.modData.Remove(Key);
    }

    private static bool HasToGoHome(Farmer me, GameLocation place) => Game1.timeOfDay >= HomeBy || Game1.isFestival() || Game1.eventUp || place is MineShaft or VolcanoDungeon || place.Name is "Mine" or "SkullCave" or "Sewer" or "BugLand" or "Tunnel"
        || me.swimming.Value || me.isRidingHorse() || me.isInBed.Value || me.health <= 0 || place.characters.Any(static who => who.IsMonster);

    // ------------------------------------------------------------------ on the way
    internal static void Tick(uint ticks)
    {
        // a guest who goes through a door is nowhere for a moment
        if (Game1.currentLocation is not { } place)
            return;
        Follow(place, ticks);
        if (Rides.Value is not { } ride || ticks % 10 != 0)
            return;
        Farmer me = Game1.player;
        if (HasToGoHome(me, place))
        {
            Stop();
            return;
        }
        if (!Moment.IsFree || GameHost.IsOn)
            return;
        bool isLibrary = place.NameOrUniqueName == SchoolHours.Library;
        if (isLibrary && !ride.IsFromClass && SchoolDays.PupilOf(ride.Kid.Id) != null && SchoolDays.IsOnTime)
        {
            Deliver(ride, me, place);
            return;
        }
        ride.IsFromClass &= isLibrary;
        // hand in hand until the door of their own house
        if (ride.IsOnFoot && ride.HasTravelled && place is FarmHouse && ReferenceEquals(ride.Kid.Own?.currentLocation, place))
        {
            ride.Kid.Own!.setTilePosition(me.TilePoint);
            Stop(isHome: true);
            return;
        }
        if (!ReferenceEquals(ride.Place, place))
        {
            ride.HasTravelled |= ride.Place != null;
            ride.HasBeenOut |= place is not (Farm or FarmHouse) && place.GetParentLocation() is not Farm;
            (ride.Place, ride.Goal) = (place, null);
            ride.Seen.Clear();
            ride.LooksAt = Math.Max(ride.LooksAt, Now + 2500);
        }
        if (Now >= ride.GreetsAt && Greet(ride, me, place))
        {
            ride.GreetsAt = Now + 4500;
            return;
        }
        if (ride.Goal is { } goal)
        {
            if (!place.objects.ContainsKey(goal))
            {
                // found, thanks to them
                (ride.Goal, ride.CheersUntil, ride.LooksAt) = (null, Now + 1600, Now + 7000);
                Say(ride, ride.Root + "got.v" + (1 + Game1.random.Next(3)));
                Game1.playSound("dwop");
            }
            else if (Now > ride.PointsUntil)
            {
                ride.Goal = null;
                ride.LooksAt = Now + 9000;
            }
            return;
        }
        if (Now >= ride.LooksAt && place.IsOutdoors)
        {
            ride.LooksAt = Now + 6000;
            if (Look(ride, me, place))
                return;
        }
        if (Now < ride.TalksAt)
            return;
        ride.TalksAt = Now + 38000 + Game1.random.Next(14000);
        if (ride.IsToSchool && SchoolDays.IsOnTime)
        {
            Say(ride, "child.walk.school.v" + (1 + ride.Told++ % 5));
            return;
        }
        // the first words of a walk: they do not know yet where it goes
        if (!ride.HasBeenOut && place is Farm or FarmHouse)
        {
            Say(ride, ride.Root + "away.v" + (1 + ride.Told++ % 2));
            return;
        }
        if (!ride.HasTravelled && !place.IsOutdoors)
            return;
        string where = place.Name switch { "Beach" => "beach", "Town" => "town", "Forest" or "Woods" => "forest", "Mountain" or "Backwoods" => "mountain", "Farm" => "farm", _ => place.IsOutdoors ? "away" : "inside" };
        Say(ride, $"{ride.Root}{where}.v{1 + Game1.random.Next(2)}");
    }

    /// <summary>Whoever goes on foot walks by the side of their grown-up where there is room, and behind where there is not.</summary>
    private static void Follow(GameLocation place, uint ticks)
    {
        foreach (Farmer who in place.farmers)
        {
            if (!who.modData.TryGetValue(Key, out string? text) || LookOf(text) is not { IsOnFoot: true } seen)
                continue;
            long id = who.UniqueMultiplayerID;
            bool isMe = id == Game1.player.UniqueMultiplayerID;
            if (!Walkers.TryGetValue(id, out KidPuppet? body) || !text.StartsWith(body.Kid.Id + "|", StringComparison.Ordinal))
            {
                Kid kid = isMe && Rides.Value is { } mine ? mine.Kid : Kid.Guest(text.Split('|')[0], who, seen.Look);
                Walkers[id] = body = new KidPuppet(kid, place, who.TilePoint) { Hat = seen.Hat };
            }
            Trail trail = Trail.Of(who, ModEntry.CurrentTick);
            if (!ReferenceEquals(body.currentLocation, place))
            {
                body.currentLocation = place;
                body.Position = who.Position;
            }
            if (ticks % 12 == 0)
            {
                Vector2 side = Math.Abs(trail.Heading.X) > Math.Abs(trail.Heading.Y) ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
                Vector2 beside = trail.Behind(14f) + side * (side.Y > 0f ? 30f : 46f);
                body.HasRoom = KidPuppet.IsFree(place, new Point((int)(beside.X / 64f), (int)(beside.Y / 64f)));
                body.Side = side;
            }
            Vector2 goal = body.HasRoom ? trail.Behind(14f) + body.Side * (body.Side.Y > 0f ? 30f : 46f) : trail.Behind(50f);
            body.Behind(goal, who.FacingDirection, trail.Speed < 0.2f);
            body.Breathe(Game1.currentGameTime);
        }
    }

    private static KidPuppet? Walker => Rides.Value is { IsOnFoot: true } && Walkers.TryGetValue(Game1.player.UniqueMultiplayerID, out KidPuppet? body) ? body : null;

    private static void Say(Ride ride, string key, object? tokens = null) => (ride.Words, ride.TalksAt) = (I18n.Get(key, tokens ?? ride.Kid.Words(Game1.player)), Math.Max(ride.TalksAt, Now + 9000));

    /// <summary>Every neighbor who comes near says hello once a day.</summary>
    private static bool Greet(Ride ride, Farmer me, GameLocation place)
    {
        foreach (NPC who in place.characters)
        {
            if (who is Child || !who.IsVillager || who.IsInvisible || who.isSleeping.Value || !who.CanSocialize || who.Name == ride.Kid.Own?.Name || Vector2.Distance(who.Tile, me.Tile) > 3.4f || !ride.Greeted.Add(who.Name))
                continue;
            bool isShort = who.Age == NPC.child;
            string key = isShort ? ride.Root + "hello.child.v" + (1 + ride.Greeted.Count % 2) : ride.Root + "hello.v" + (1 + (who.Name.Length + Game1.dayOfMonth) % 6);
            ModEntry.ConversationBridge.ShowCompanionBubble(who, I18n.Get(key, ride.Kid.Words(me)), 3400);
            who.doEmote(Character.heartEmote, false);
            if (me.friendshipData.ContainsKey(who.Name))
                me.changeFriendship(12, who);
            ride.CheersUntil = Now + 1500;
            return true;
        }
        return false;
    }

    /// <summary>The closest thing lying on the ground that has not been pointed at yet.</summary>
    private static bool Look(Ride ride, Farmer me, GameLocation place)
    {
        Vector2? best = null;
        float least = 34f;
        foreach (var (tile, thing) in place.objects.Pairs)
        {
            if (!thing.IsSpawnedObject && thing.QualifiedItemId is not ("(O)590" or "(O)SeedSpot") || ride.Seen.Contains(tile))
                continue;
            float far = Vector2.Distance(tile, me.Tile);
            if (far < least && far > 2.5f)
                (best, least) = (tile, far);
        }
        if (best is not { } goal)
            return false;
        ride.Seen.Add(goal);
        (ride.Goal, ride.PointsUntil) = (goal, Now + 26000);
        StardewValley.Object found = place.objects[goal];
        bool isHole = !found.IsSpawnedObject;
        Say(ride, isHole ? ride.Root + "sees.hole" : ride.Root + "sees.v" + (1 + Game1.random.Next(3)), new { childName = ride.Kid.Name, title = ride.Kid.TitleOf(me), item = found.DisplayName });
        return true;
    }

    // ------------------------------------------------------------------ a click over the head
    private static bool IsOver(Vector2 world)
    {
        if (Rides.Value == null)
            return false;
        if (Walker is { } body)
            return new Rectangle((int)body.Position.X - 6, (int)body.Position.Y - 56, 76, 124).Contains(world);
        Vector2 at = Game1.player.Position;
        return new Rectangle((int)at.X - 2, (int)at.Y - 156, 68, 76).Contains(world);
    }

    internal static bool IsUnder(Vector2 world) => IsOver(world);

    internal static bool Press(Vector2 world, bool isMouse)
    {
        if (!isMouse || !IsOver(world))
            return false;
        if (Walker is { } body)
            KidTalk.OpenOnTheWay(body.Kid, body);
        else
            Stop();
        return true;
    }

    // ------------------------------------------------------------------ drawing
    private static (Little Look, Hat? Hat, bool IsOnFoot)? LookOf(string text)
    {
        if (Looks.TryGetValue(text, out var known))
            return known;
        string[] part = text.Split('|');
        if (part.Length < 5)
            return null;
        Little look = Little.Of(part[1], part[2], int.TryParse(part[3], out int lift) ? lift : 0);
        return Looks[text] = (look, part[4].Length > 0 ? ItemRegistry.Create(part[4], allowNull: true) as Hat : null, part.Length > 5 && part[5] == "foot");
    }

    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        foreach (Farmer who in place.farmers)
        {
            if (!who.modData.TryGetValue(Key, out string? text) || LookOf(text) is not { } seen || seen.Look.Sheet is not { } sheet || FarmerRenderer.isDrawingForUI)
                continue;
            if (seen.IsOnFoot)
            {
                if (Walkers.TryGetValue(who.UniqueMultiplayerID, out KidPuppet? body) && ReferenceEquals(body.currentLocation, place))
                    Grandchildren.Draw(b, body);
                continue;
            }
            bool isMine = who.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID && Rides.Value != null, cheers = isMine && Now < Rides.Value!.CheersUntil;
            int facing = who.FacingDirection;
            Rectangle piece = seen.Look.Piece(facing, 0, Now, cheers);
            // the legs are behind the head
            piece.Height -= 6;
            float bob = who.isMoving() ? MathF.Round(MathF.Abs(MathF.Sin((float)Now / 105f))) * 4f : 0f, back = facing == 0 ? 2E-04f : -2E-05f;
            Vector2 corner = who.getLocalPosition(Game1.viewport) + new Vector2(facing switch { 1 => -6f, 3 => 6f, _ => 0f }, (facing == 0 ? -164f : -176f) - bob);
            float layer = Math.Max(0f, who.getDrawLayer() + back);
            b.Draw(sheet, corner, piece, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer);
            seen.Hat?.draw(b, corner + new Vector2(-2f, 6f - seen.Look.Lift * 4f), 1.3333334f, 1f, layer + 1E-07f, facing switch { 0 => 0, 1 => 1, 3 => 3, _ => 2 });
        }
    }

    /// <summary>What they say, and the arrow towards what they have seen.</summary>
    internal static void DrawAbove(SpriteBatch b)
    {
        if (Rides.Value is not { } ride || Game1.eventUp)
            return;
        Farmer me = Game1.player;
        if (Walker is { } body)
        {
            if (ride.Words.Length > 0)
                body.Say(ride.Words, 4200);
            body.drawAboveAlwaysFrontLayer(b);
        }
        else if (!ride.IsOnFoot)
        {
            if (ride.Words.Length > 0)
                Speaker.Say(ride.Kid, ride.Words, 4200);
            Speaker.Follow(me.Position + new Vector2(0f, -112f), b);
        }
        ride.Words = string.Empty;
        if (ride.Goal is not { } goal || !Moment.IsFree)
            return;
        Vector2 from = Game1.GlobalToLocal(Game1.viewport, me.Position + new Vector2(32f, -20f)), way = Game1.GlobalToLocal(Game1.viewport, goal * 64f + new Vector2(32f)) - from;
        if (way.Length() < 90f)
            return;
        way.Normalize();
        float beat = MathF.Sin((float)Now / 180f) * 6f;
        b.Draw(Game1.mouseCursors, from + way * (118f + beat), new Rectangle(412, 495, 5, 4), Color.White, MathF.Atan2(way.Y, way.X) + MathF.PI / 2f, new Vector2(2.5f, 2f), 6f, SpriteEffects.None, 1f);
    }

    /// <summary>The voice of whoever is up there: somebody has to have the cloud over their head.</summary>
    private static class Speaker
    {
        private static readonly PerScreen<KidPuppet?> Voices = new();

        internal static void Say(Kid kid, string words, int ms)
        {
            if (Voices.Value?.Kid.Id != kid.Id)
                Voices.Value = new KidPuppet(kid, Game1.currentLocation, Game1.player.TilePoint);
            Voices.Value!.Say(words, ms);
        }

        internal static void Follow(Vector2 at, SpriteBatch b)
        {
            if (Voices.Value is not { } voice)
                return;
            voice.currentLocation = Game1.currentLocation;
            voice.Position = at;
            voice.Breathe(Game1.currentGameTime);
            voice.drawAboveAlwaysFrontLayer(b);
        }
    }
}
