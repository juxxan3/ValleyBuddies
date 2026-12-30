using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.Tools;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.HatFriend;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>
/// Something that goes wrong at home, or on a walk, and that really happens in the room: it can be seen, touched and put right.
/// The farmer walks around all the time and may also leave: then whoever lives there puts it right without them.
/// </summary>
internal abstract class Mishap
{
    internal NPC Who = null!;
    internal Farmer Me = null!;
    internal GameLocation Place = null!;
    internal string Id = string.Empty;

    /// <summary>The time of this scene, in milliseconds. It stands still while the game does.</summary>
    internal double Clock;

    internal readonly List<Thing> Things = new();
    protected readonly Random Dice = new();

    /// <summary>Where one can walk to from here.</summary>
    protected HashSet<Point> Floor = null!;

    /// <summary>How it ended, for whoever remembers it later: at night, or the next time.</summary>
    internal string Outcome = string.Empty;

    /// <summary>Whether they are only paying attention: they can be touched too.</summary>
    internal readonly Thing Body = new(string.Empty, Vector2.Zero) { HasArrow = false };

    internal string? Answer;
    private Thing? _touched;

    /// <summary>Every press counts, wherever it is: for what is done with strength and not with aim.</summary>
    internal bool TakesAnyPress;
    private int _presses;

    internal abstract IEnumerator Tale();

    /// <summary>What goes on by itself while the tale is told.</summary>
    internal virtual void Tick(double ms)
    {
    }

    /// <summary>Among the people of the place, and over everything.</summary>
    internal virtual void Draw(SpriteBatch b)
    {
    }

    internal virtual void DrawAbove(SpriteBatch b)
    {
    }

    /// <summary>It is over, also when it was left in the middle. Whatever was changed in the place is put back here.</summary>
    internal virtual void End()
    {
    }

    protected FarmHouse House => (FarmHouse)Place;

    // ------------------------------------------------------------------ the room
    private static readonly Point[] Ways = { new(0, 1), new(-1, 0), new(1, 0), new(0, -1) };

    internal void Look(int most = 900)
    {
        Floor = new HashSet<Point>();
        var next = new Queue<Point>();
        foreach (Point start in new[] { Who.TilePoint, Me.TilePoint })
        {
            if (Floor.Add(start))
                next.Enqueue(start);
        }
        while (next.Count > 0 && Floor.Count < most)
        {
            Point at = next.Dequeue();
            foreach (Point way in Ways)
            {
                Point to = at + way;
                if (!Floor.Contains(to) && KidPuppet.IsFree(Place, to) && Floor.Add(to))
                    next.Enqueue(to);
            }
        }
    }

    protected static Vector2 Feet(Point tile) => new(tile.X * 64f + 32f, tile.Y * 64f + 32f);
    protected static Point TileOf(Vector2 at) => new((int)MathF.Floor(at.X / 64f), (int)MathF.Floor(at.Y / 64f));
    protected Vector2 WhoFeet => Trail.FeetOf(Who);
    protected Vector2 MyFeet => Trail.FeetOf(Me);

    /// <summary>The way from a tile to another, without the first; nothing when there is none.</summary>
    protected List<Point>? WayTo(Point from, Point to)
    {
        if (from == to)
            return new List<Point>();
        var before = new Dictionary<Point, Point> { [from] = from };
        var next = new Queue<Point>();
        next.Enqueue(from);
        while (next.Count > 0)
        {
            Point at = next.Dequeue();
            foreach (Point way in Ways)
            {
                Point step = at + way;
                if (before.ContainsKey(step) || !Floor.Contains(step))
                    continue;
                before[step] = at;
                if (step == to)
                {
                    var path = new List<Point>();
                    for (Point back = to; back != from; back = before[back])
                        path.Add(back);
                    path.Reverse();
                    return path;
                }
                next.Enqueue(step);
            }
        }
        return null;
    }

    /// <summary>The free tiles closest to a point, the closest first.</summary>
    protected IEnumerable<Point> Near(Point at, float reach) =>
        Floor.Where(tile => Vector2.Distance(tile.ToVector2(), at.ToVector2()) <= reach).OrderBy(tile => Vector2.DistanceSquared(tile.ToVector2(), at.ToVector2()));

    /// <summary>Free tiles that are seen on the screen, in any order.</summary>
    protected List<Point> InView(int margin = 80)
    {
        xTile.Dimensions.Rectangle view = Game1.viewport;
        var seen = new Rectangle(view.X + margin, view.Y + margin + 60, view.Width - 2 * margin, view.Height - 2 * margin - 130);
        List<Point> all = Floor.Where(tile => seen.Contains(Feet(tile).ToPoint())).OrderBy(_ => Dice.Next()).ToList();
        return all.Count > 5 ? all : Floor.OrderBy(tile => Vector2.DistanceSquared(Feet(tile), MyFeet)).Take(40).OrderBy(_ => Dice.Next()).ToList();
    }

    /// <summary>Where they cook: the tile to stand on, and the middle of the stove, in pixels of the map.</summary>
    protected (Point Stand, Vector2 Top) Kitchen()
    {
        Point stand = House.getKitchenStandingSpot();
        Point? stove = null;
        float best = float.MaxValue;
        for (int x = stand.X - 6; x <= stand.X + 6; x++)
        {
            for (int y = stand.Y - 4; y <= stand.Y + 3; y++)
            {
                if (x < 0 || y < 0 || House.doesTileHaveProperty(x, y, "Action", "Buildings") != "kitchen")
                    continue;
                float far = Vector2.DistanceSquared(new Vector2(x, y), stand.ToVector2());
                if (far < best)
                    (best, stove) = (far, new Point(x, y));
            }
        }
        Point top = stove ?? new Point(stand.X, stand.Y - 1);
        if (!Floor.Contains(stand))
            stand = Near(new Point(top.X, top.Y + 1), 4f).FirstOrDefault(Who.TilePoint);
        return (stand, new Vector2(top.X * 64f + 32f, top.Y * 64f + 6f));
    }

    /// <summary>Where the dishes are washed, and where one stands to do it. In a house without a sink it is the stove.</summary>
    protected (Point Stand, Vector2 Top) Sink()
    {
        (Point stand, Vector2 top) = Kitchen();
        Point stove = TileOf(top);
        for (int reach = 1; reach <= 6; reach++)
        {
            for (int y = stove.Y - 1; y <= stove.Y + 1; y++)
            {
                foreach (int x in new[] { stove.X + reach, stove.X - reach })
                {
                    if (x >= 0 && House.doesTileHaveProperty(x, y, "Action", "Buildings") == "kitchen" && House.CanRefillWateringCanOnTile(x, y))
                        return (Near(new Point(x, y + 1), 2f).FirstOrDefault(stand), new Vector2(x * 64f + 32f, y * 64f + 6f));
                }
            }
        }
        return (stand, top);
    }

    /// <summary>In their hands, wherever they look.</summary>
    protected static void Hold(Thing thing, Character who, float height)
    {
        float aside = who.FacingDirection switch { 1 => 24f, 3 => -24f, _ => 0f };
        (thing.At, thing.Height, thing.Front) = (Trail.FeetOf(who) + new Vector2(aside, 0f), height - who.yJumpOffset, who.FacingDirection == 0 ? -40f : 30f);
    }

    // ------------------------------------------------------------------ what they do
    /// <summary>They walk there, around whatever is in the way.</summary>
    protected IEnumerator Go(Point to, float speed = 2.6f, int facing = -1)
    {
        List<Point>? way = WayTo(Who.TilePoint, to);
        if (way == null)
            yield break;
        for (int i = 0; i < way.Count; i++)
        {
            // only the corners matter
            if (i + 1 < way.Count && i > 0 && way[i + 1] - way[i] == way[i] - way[i - 1])
                continue;
            Vector2 feet = Feet(way[i]);
            double since = Clock, most = 700 + Vector2.Distance(WhoFeet, feet) / speed * 26.0;
            while (Vector2.Distance(WhoFeet, feet) > 9f && Clock - since < most)
            {
                Puppet.Walk(Who, feet, speed);
                yield return null;
            }
        }
        if (Vector2.Distance(WhoFeet, Feet(to)) > 40f)
            Puppet.Put(Who, Feet(to), facing < 0 ? 2 : facing);
        else
            Puppet.Stay(Who, facing < 0 ? Who.FacingDirection : facing);
        yield return null;
    }

    /// <summary>They stay still, and look at a point; at the farmer, if none is given.</summary>
    protected void FaceTo(Vector2? where = null)
    {
        Vector2 way = (where ?? MyFeet) - WhoFeet;
        Puppet.Stay(Who, MathF.Abs(way.X) > MathF.Abs(way.Y) * 0.9f ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0);
    }

    protected void Hop(Character who, float force = 5f)
    {
        if (who.yJumpOffset == 0)
            who.jumpWithoutSound(force);
    }

    /// <summary>The little ones and the pets of the house see it too.</summary>
    protected void Crowd(int emote = 32)
    {
        foreach (NPC somebody in Place.characters)
        {
            if (somebody is not (Child or Pet) || Vector2.Distance(somebody.Position, Who.Position) > 900f || somebody.isSleeping.Value)
                continue;
            if (somebody is Child { Age: < 3 })
                continue;
            Hop(somebody, 4f);
            if (!somebody.IsEmoting)
                somebody.doEmote(emote);
        }
    }

    // ------------------------------------------------------------------ what they say
    protected virtual object Words => new { playerName = GrownChildRegistryService.ResolveFarmerAddressName(Who, Me), npcName = Who.displayName };

    protected string Text(string key, object? words = null) => I18n.Get(key.StartsWith("living.", StringComparison.Ordinal) ? key : "mishap." + key, words ?? Words);

    /// <summary>They say it in a cloud, and it tells how long it takes to read.</summary>
    protected double Say(string key, object? words = null)
    {
        string line = Plain(Text(key, words));
        int ms = 1500 + line.Length * 52;
        HatBody.Whisper(Who, line, ms);
        return ms + 180;
    }

    /// <summary>The lines that were written for a portrait carry the face at the end.</summary>
    private static string Plain(string line)
    {
        int face = line.LastIndexOf('$');
        return face > 0 && face >= line.Length - 3 ? line[..face] : line;
    }

    /// <summary>What to do with the hands, at the corner of the screen.</summary>
    protected void Hint(string key, object? words = null) => Game1.addHUDMessage(new HUDMessage(Text(key, words), HUDMessage.newQuest_type) { timeLeft = 7000f });

    /// <summary>A question with the wheel. The answer stays in <see cref="Answer"/>, empty when nobody chose anything.</summary>
    protected IEnumerator Ask(string title, params (string Key, string Text)[] answers)
    {
        while (!Moment.IsFree || Me.UsingTool)
            yield return null;
        Answer = null;
        FaceTo();
        Me.Halt();
        Place.createQuestionDialogue(Plain(Text(title)), answers.Select(answer => new Response("mishap_" + answer.Key, Plain(Text(answer.Text)))).ToArray(), (_, key) => Answer = key.StartsWith("mishap_", StringComparison.Ordinal) ? key["mishap_".Length..] : key, Who);
        CloudWheel.TakeOver(Who, everyAnswer: true);
        yield return null;
        for (double free = 0; Answer == null;)
        {
            free = Moment.IsFree ? free + 16.7 : 0;
            if (free > 700)
                Answer = string.Empty;
            yield return null;
        }
        yield return 120.0;
    }

    // ------------------------------------------------------------------ things
    protected Thing Put(string picture, Vector2 at, float height = 0f, float front = 0f, bool canTouch = false)
    {
        var thing = new Thing(picture, at) { Height = height, Front = front, CanTouch = canTouch, Born = Clock };
        Things.Add(thing);
        return thing;
    }

    protected void Touch(Thing thing) => _touched = thing;

    /// <summary>The thing that has just been touched, only once.</summary>
    protected Thing? Taken()
    {
        Thing? thing = _touched;
        _touched = null;
        return thing;
    }

    protected int Presses()
    {
        int many = _presses;
        _presses = 0;
        return many;
    }

    /// <summary>The farmer reaches out to a point of the room. False if there is nothing there.</summary>
    internal bool Press(Vector2 at, bool isMouse)
    {
        if (TakesAnyPress)
        {
            _presses++;
            return true;
        }
        if (Pick(at, isMouse) is not { } thing)
            return false;
        if (!Me.UsingTool && Me.CanMove)
            Me.faceGeneralDirection(thing.At);
        _touched = thing;
        return true;
    }

    internal bool IsUnder(Vector2 at) => TakesAnyPress || Pick(at, true) != null;

    private Thing? Pick(Vector2 at, bool isMouse)
    {
        Body.At = WhoFeet + new Vector2(0f, 16f);
        Body.Area = new Rectangle((int)Who.Position.X - 4, (int)Who.Position.Y - 68, 72, 132);
        Thing? best = null;
        float near = float.MaxValue;
        foreach (Thing thing in Things.Append(Body))
        {
            if (!thing.CanTouch)
                continue;
            Rectangle seen = thing.Seen;
            float far = Vector2.Distance(seen.Center.ToVector2(), at);
            Rectangle room = seen;
            room.Inflate(isMouse ? 18 : 34, isMouse ? 18 : 60);
            // the hand of a gamepad reaches the tile in front; the floor below something that hangs or floats counts too
            bool isThere = room.Contains(at) || !isMouse && Vector2.Distance(thing.At, at) < 96f;
            if (isThere && far < near)
                (best, near) = (thing, far);
        }
        return best;
    }

    // ------------------------------------------------------------------ small effects
    protected void Smoke(Vector2 at, int count = 1, float strength = 0.85f) => LittleThings.Puffs(Place, at, new Color(92, 86, 96) * strength, count, 4f, 0.9f, 0.25f);
    protected void Steam(Vector2 at, int count = 2) => LittleThings.Puffs(Place, at, Color.White * 0.9f, count, 3f, 0.8f, 0.2f);

    protected static void Sound(string cue, int? pitch = null, float? volume = null) => LiveSound.Once(cue, volume, pitch);

    protected void Friend(int points) => Me.changeFriendship(points, Who);
    protected void Energy(float much) => Me.Stamina = Math.Min(Me.MaxStamina, Me.Stamina + much);

    protected void Give(string id, int count = 1)
    {
        if (ItemRegistry.Create(id, count, 0, allowNull: true) is { } item)
            NpcActionExecutor.GiveItemToFarmerDirectly(Me, item);
    }

    protected bool HasWateringCan => Me.CurrentTool is WateringCan;

    /// <summary>The top of their hair, in pixels of the map.</summary>
    protected Vector2 Head => new(Who.StandingPixel.X, Who.StandingPixel.Y - Who.Sprite.SpriteHeight * 4 + 26 + Who.yJumpOffset);

    /// <summary>From 0 to 1, in this many milliseconds since a moment.</summary>
    protected float Since(double moment, double ms) => (float)Math.Clamp((Clock - moment) / ms, 0, 1);
}
