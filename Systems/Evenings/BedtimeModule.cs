using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.Pathfinding;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// The little ones of the house: they run to the door when you come home after some hours, and from seven in the evening they
/// ask for a story in bed. Whoever runs the farm keeps the stories and moves the little ones; the rest happens on the computer
/// of each player.
/// </summary>
internal static class BedtimeModule
{
    public sealed class Told
    {
        public string Who { get; set; } = string.Empty;
        public string Hero { get; set; } = string.Empty;
        public string Reply { get; set; } = string.Empty;
    }

    private const string HowKey = "juxxan3.ValleyBuddies/storyHow", Picture = "(O)102";
    private const int From = 1900, HoursAway = 120, HugMs = 12000, BringMs = 5000, AgainMs = 3000;

    /// <summary>By then the little ones are asleep, with or without a story.</summary>
    private const int Until = 2230;
    private const float Reach = 4.2f;

    private sealed class Day
    {
        public int Date = -1, LeftAt = -1;
        public bool IsSaid;
        public readonly HashSet<string> Read = new(StringComparer.Ordinal), Hugged = new(StringComparer.Ordinal);

        /// <summary>The little ones that are running to the door, and how long it is still worth waiting for them.</summary>
        public readonly Dictionary<string, double> Running = new(StringComparer.Ordinal);
    }

    private static readonly PerScreen<Day> Days = new(static () => new Day());

    /// <summary>Whoever runs the farm: which little one runs, to whom, and until when.</summary>
    private static readonly Dictionary<string, (long To, double Until)> Sent = new(StringComparer.Ordinal);
    private static readonly List<string> Over = new();

    internal static bool IsOn => TogetherOptions.Current.BedtimeStories;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private static Day Today
    {
        get
        {
            Day day = Days.Value;
            return day.Date == Game1.Date.TotalDays ? day : Days.Value = new Day { Date = Game1.Date.TotalDays };
        }
    }

    internal static void Initialize(IModHelper helper)
    {
        TogetherPost.On<Told>("story.told", static (_, note) =>
        {
            if (Context.IsMainPlayer)
                Keep(note);
        });
        TogetherPost.On<string>("story.hug", static (from, who) =>
        {
            if (Context.IsMainPlayer)
                Sent[who] = (from, Now + BringMs);
        });
        helper.Events.Player.Warped += static (_, e) =>
        {
            if (e.IsLocalPlayer && Context.IsWorldReady && ModEntry.Config.EnableMod)
                Parts.Do("BedtimeModule", static both => CameHome(both.OldLocation, both.NewLocation), e);
        };
    }

    internal static void NewDay()
    {
        Sent.Clear();
        StoryCast.Forget();
        Days.Value = new Day { Date = Game1.Date.TotalDays };
    }

    internal static void Forget()
    {
        Sent.Clear();
        Days.ResetAllScreens();
    }

    // ------------------------------------------------------------------ whose they are
    /// <summary>The little ones that walk already, of this farmer or of whoever they are married to.</summary>
    internal static IEnumerable<Child> Mine(FarmHouse house, Farmer me)
    {
        long? other = me.team.GetSpouse(me.UniqueMultiplayerID);
        foreach (NPC somebody in house.characters)
        {
            if (somebody is Child { Age: 3, IsInvisible: false } child
                && (child.idOfParent.Value == me.UniqueMultiplayerID || house.OwnerId == me.UniqueMultiplayerID || other != null && (child.idOfParent.Value == other || house.OwnerId == other)))
                yield return child;
        }
    }

    // ------------------------------------------------------------------ "you are home!"
    private static void CameHome(GameLocation before, GameLocation now)
    {
        Day day = Today;
        if (before is FarmHouse && now is not (FarmHouse or Cellar))
        {
            day.LeftAt = Game1.timeOfDay;
            return;
        }
        if (!IsOn || now is not FarmHouse house || before is FarmHouse or Cellar || day.LeftAt < 0 || Game1.timeOfDay is < 700 or >= 1850
            || Utility.CalculateMinutesBetweenTimes(day.LeftAt, Game1.timeOfDay) < HoursAway)
            return;
        foreach (Child child in Mine(house, Game1.player).Take(3))
        {
            if (!day.Hugged.Add(child.Name))
                continue;
            day.Running[child.Name] = HugMs;
            Call(child.Name);
        }
    }

    private static void Call(string child)
    {
        if (Context.IsMainPlayer)
            Sent[child] = (Game1.player.UniqueMultiplayerID, Now + BringMs);
        else
            TogetherPost.Send("story.hug", child);
    }

    /// <summary>Whoever runs the farm brings them to the farmer, wherever the farmer goes inside the house.</summary>
    private static void Bring()
    {
        double now = Now;
        Over.Clear();
        foreach (var (name, (to, until)) in Sent)
        {
            Farmer? farmer = Game1.GetPlayer(to);
            if (now > until || farmer?.currentLocation is not FarmHouse house || house.characters.OfType<Child>().FirstOrDefault(each => each.Name == name) is not { } child)
            {
                Over.Add(name);
                continue;
            }
            float away = Vector2.Distance(child.Tile, farmer.Tile);
            if (away < 1.7f)
            {
                child.controller = null;
                child.Halt();
                child.faceGeneralDirection(farmer.getStandingPosition());
                Over.Add(name);
                continue;
            }
            if (child.controller?.pathToEndPoint is { Count: > 0 } way && Vector2.Distance(way.Last().ToVector2(), farmer.Tile) < 1.8f)
                continue;
            if (Beside(house, farmer.TilePoint, child) is not { } spot)
                continue;
            child.Halt();
            child.Sprite.ClearAnimation();
            child.controller = new PathFindController(child, house, spot, -1);
            if (child.controller.pathToEndPoint == null)
                child.controller = null;
        }
        foreach (string name in Over)
            Sent.Remove(name);
    }

    /// <summary>A free tile next to somebody, on the side the little one comes from.</summary>
    private static Point? Beside(FarmHouse house, Point tile, Child child)
    {
        Point? best = null;
        float least = float.MaxValue;
        foreach (Point way in new[] { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) })
        {
            var spot = new Point(tile.X + way.X, tile.Y + way.Y);
            float far = Vector2.DistanceSquared(spot.ToVector2(), child.Tile);
            if (far < least && house.isTileOnMap(spot.ToVector2()) && !house.IsTileBlockedBy(spot.ToVector2(), CollisionMask.All, CollisionMask.All))
                (least, best) = (far, spot);
        }
        return best;
    }

    /// <summary>The little one has arrived, and jumps.</summary>
    private static void Welcome(FarmHouse house, Farmer me, Day day)
    {
        Over.Clear();
        foreach (string name in day.Running.Keys.ToList())
        {
            // the wait stops while somebody is talking to the farmer, and then they are called again
            double left = day.Running[name] -= 100;
            if (left <= 0)
            {
                Over.Add(name);
                continue;
            }
            if (left % AgainMs == 0)
                Call(name);
            if (Mine(house, me).FirstOrDefault(each => each.Name == name) is not { } child || Vector2.Distance(child.Tile, me.Tile) >= 1.9f)
                continue;
            Over.Add(name);
            child.jump(7f);
            if (!me.isMoving() && !me.UsingTool)
                me.faceGeneralDirection(child.getStandingPosition());
            LittleThings.Hearts(house, child.getStandingPosition() - new Vector2(0f, 70f), 4);
            if (!me.friendshipData.ContainsKey(child.Name))
                me.friendshipData.Add(child.Name, new Friendship(250));
            me.changeFriendship(8, child);
            StoryMemory memory = StoryMemory.Of(child);
            bool isAboutTale = memory.LastHero != null && memory.IsFrom(Game1.Date.TotalDays - 1);
            string words = isAboutTale ? I18n.Get("story.hello.tale", new { hero = StoryShelf.NameOf(memory.LastHero!) }) : EveningModule.Turned("story.hello", 4);
            ModEntry.ConversationBridge.ShowCompanionBubble(child, words, 3600);
        }
        foreach (string name in Over)
            day.Running.Remove(name);
    }

    // ------------------------------------------------------------------ "tell me a story"
    internal static bool Asks(Child child) =>
        IsOn && Game1.timeOfDay is >= From and < Until && !StoryMemory.Of(child).IsFrom(Game1.Date.TotalDays) && !Today.Read.Contains(child.Name);

    internal static void Tick(uint ticks)
    {
        if (!IsOn || !Game1.shouldTimePass() && !Context.IsMultiplayer)
            return;
        if (Context.IsMainPlayer && Sent.Count > 0 && ticks % 20 == 0)
            Bring();
        Farmer me = Game1.player;
        if (Game1.currentLocation is not FarmHouse house || ticks % 6 != 0 || !Moment.IsFree)
            return;
        Day day = Today;
        if (day.Running.Count > 0)
            Welcome(house, me, day);
        if (ticks % 240 != 0 || Game1.timeOfDay < From || GameHost.IsOn)
            return;
        bool isFirst = true;
        foreach (Child child in Mine(house, me))
        {
            if (!Asks(child))
            {
                // whoever has had their story is fast asleep
                if (ticks % 720 == 0 && !child.isMoving() && !child.IsEmoting)
                    child.doEmote(Character.sleepEmote);
                continue;
            }
            CloudThought.Show(child, Picture, 4600, CloudMood.Night);
            if (!isFirst)
                continue;
            isFirst = false;
            if (!me.modData.ContainsKey(HowKey))
            {
                // one thing at a time: a child who is afraid of the storm comes first
                if (Childhood.ChildhoodModule.IsAsking)
                    continue;
                me.modData[HowKey] = "1";
                Game1.addHUDMessage(new HUDMessage(I18n.Get("story.hud.how", new { childName = child.displayName }), HUDMessage.newQuest_type) { timeLeft = 9000f });
            }
            else if (!day.IsSaid && !child.isMoving() && EveningModule.AtHome(house) is { } mate && Vector2.Distance(mate.Tile, me.Tile) < 14f)
            {
                day.IsSaid = true;
                ModEntry.ConversationBridge.ShowCompanionBubble(mate, EveningModule.Turned("evening.bedtime", 2, new { childName = child.displayName }), 5200);
            }
        }
    }

    /// <summary>The little one whose story is being asked for with a click: on them, on the cloud over their head or on their bed.</summary>
    private static Child? At(Vector2 world)
    {
        if (!IsOn || Game1.timeOfDay < From || Game1.currentLocation is not FarmHouse house || Game1.player.CurrentItem is Hat)
            return null;
        Vector2 feet = Game1.player.Tile;
        foreach (Child child in Mine(house, Game1.player))
        {
            if (Asks(child) && Vector2.Distance(child.Tile, feet) <= Reach && (TogetherModule.IsOn(child.Position, world) || ReferenceEquals(CloudThought.At(world), child)))
                return child;
        }
        foreach (Furniture each in house.furniture)
        {
            if (each is not BedFurniture { bedType: BedFurniture.BedType.Child } bed || !bed.GetBoundingBox().Contains(world))
                continue;
            Rectangle around = bed.GetBoundingBox();
            around.Inflate(32, 48);
            return Mine(house, Game1.player).FirstOrDefault(child => around.Contains(child.StandingPixel) && Asks(child) && Vector2.Distance(child.Tile, feet) <= Reach);
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => At(world) != null;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } child)
            return false;
        Open(child);
        return true;
    }

    internal static void Open(Child child)
    {
        Farmer me = Game1.player;
        if (!me.friendshipData.ContainsKey(child.Name))
            me.friendshipData.Add(child.Name, new Friendship(250));
        if (!me.hasTalkedToFriendToday(child.Name))
            me.talkToFriend(child);
        CloudThought.Let(child.Name);
        me.Halt();
        Game1.activeClickableMenu = new StoryRoom(child, Game1.currentLocation is FarmHouse house ? EveningModule.AtHome(house) : null);
    }

    /// <summary>The story is over: it is kept with the little one.</summary>
    internal static void Finish(Child child, string hero, string reply)
    {
        if (!Today.Read.Add(child.Name))
            return;
        Game1.player.changeFriendship(20, child);
        var note = new Told { Who = child.Name, Hero = hero, Reply = reply };
        if (Context.IsMainPlayer)
            Keep(note);
        else
            TogetherPost.Send("story.told", note);
    }

    private static void Keep(Told note)
    {
        Utility.ForEachLocation(place =>
        {
            if (place is not FarmHouse || place.characters.OfType<Child>().FirstOrDefault(each => each.Name == note.Who) is not { } child)
                return true;
            StoryMemory memory = StoryMemory.Of(child);
            if (memory.IsFrom(Game1.Date.TotalDays) || !StoryShelf.Heroes.Contains(note.Hero) || !StoryShelf.Replies.Contains(note.Reply))
                return false;
            memory.Tell(note.Hero, note.Reply, Game1.Date.TotalDays);
            memory.Write(child);
            ModEntry.ModMonitor?.Log($"[Stories] {child.Name} was told a story about the {note.Hero} ({memory.Count} so far; {memory.Career ?? "too soon to know"}, {memory.Nature ?? "too soon to know"}).", LogLevel.Trace);
            return false;
        });
    }

    // ------------------------------------------------------------------ what is said about it the next day
    /// <summary>What the other parent tells at dinner about the stories, if there is something to tell.</summary>
    internal static string? AtDinner(FarmHouse house, Farmer me)
    {
        if (!IsOn)
            return null;
        foreach (Child child in Mine(house, me))
        {
            StoryMemory memory = StoryMemory.Of(child);
            if (memory.LastHero is not { } hero || !memory.IsFrom(Game1.Date.TotalDays - 1))
                continue;
            if (memory.Career is { } career && memory.Count % 4 == 0)
                return I18n.Get("evening.day.likes." + career.ToLowerInvariant(), new { childName = child.displayName });
            return EveningModule.Turned("evening.day.story", 2, new { childName = child.displayName, hero = StoryShelf.NameOf(hero) });
        }
        return null;
    }
}
