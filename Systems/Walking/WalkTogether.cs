using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Pathfinding;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// Walking with somebody instead of being followed by them. The companion keeps your step at your side, changes side when a
/// wall comes, falls in line behind you where there is room for one, runs when left behind, keeps out of the way of your
/// tools and off your crops, and looks around when you stop. Only the host moves people; everybody else sees it.
/// </summary>
internal static class WalkTogether
{
    /// <summary>One companion on the way.</summary>
    internal sealed class Walk
    {
        public readonly Stride Stride = new();
        public GameLocation? Place;
        public ulong LastTick;

        // where to
        public Vector2 Goal, Aim, GoalVelocity;
        public float Limit = 3f, Spring = 0.42f, Cadence = 1f;
        public int Side = 1, GoodLooks;
        public bool Abreast, GoalInSight;
        public ulong NextSide, NextLook, NextRoute, GiveUpUntil;
        public readonly List<Vector2> Route = new();

        // at rest
        public bool Resting;
        public ulong RestSince, NextGlance, NextCuriosity;
        public Vector2 RestOwner;

        // something caught their eye
        public Curiosity? Seen;
        public bool Looking;
        public ulong LookUntil;

        /// <summary>One tick of walking, from the game's own turn to move this person.</summary>
        public void Advance(NPC who, GameLocation place, GameTime time)
        {
            Vector2 way = Aim - Trail.FeetOf(who);
            float far = way.Length();
            bool last = Vector2.DistanceSquared(Aim, Goal) < 4f;
            Vector2 wanted;
            if (last && Abreast)
            {
                // in step: your own pace and a gentle correction
                wanted = GoalVelocity + way * 0.1f;
                if (GoalVelocity.LengthSquared() < 0.25f && far > 1f)
                    wanted = way / far * Math.Clamp(far * 0.08f, 1.5f, Limit);
            }
            else
            {
                wanted = far < 0.5f ? Vector2.Zero : way / far * (last ? Math.Clamp(far * 0.08f + GoalVelocity.Length() * 0.8f, 1.5f, Limit) : Limit);
            }
            float speed = wanted.Length();
            if (speed > Limit)
                wanted *= Limit / speed;
            if (last && far < 2.5f && GoalVelocity.LengthSquared() < 0.25f)
                wanted = Vector2.Zero;
            Stride.Step(who, place, wanted, Spring, Cadence, time);
        }
    }

    /// <summary>What the game believes is a path: it only lets the walk take its step when it is this person's turn.</summary>
    private sealed class StrollController : PathFindController
    {
        public readonly Walk Walk;
        private readonly NPC _who;

        public StrollController(NPC who, GameLocation place, Walk walk)
            : base(new Stack<Point>(new[] { who.TilePoint, who.TilePoint, who.TilePoint }), place, who, who.TilePoint)
        {
            Walk = walk;
            _who = who;
            nonDestructivePathing = true;
        }

        public override bool update(GameTime time)
        {
            if (Game1.activeClickableMenu != null && !Game1.IsMultiplayer)
                return false;
            if (ModEntry.CurrentTick > Walk.LastTick + 6 || !ReferenceEquals(_who.currentLocation, location))
            {
                // nobody is leading this walk any more
                Walk.Stride.Stop(_who);
                return true;
            }
            Walk.Advance(_who, location, time);
            return false;
        }
    }

    private static readonly Dictionary<string, Walk> Walks = new(StringComparer.Ordinal);
    private static readonly Dictionary<long, List<(string Name, ulong Tick)>> Rows = new();

    internal static bool Enabled => TogetherOptions.Current.NaturalWalking;

    internal static void Forget()
    {
        Walks.Clear();
        Rows.Clear();
        Trail.Forget();
        Gait.Forget();
    }

    /// <summary>Whether this companion is walking (or standing) at somebody's side and not in line.</summary>
    internal static bool IsAbreast(string name) => Walks.TryGetValue(name, out Walk? walk) && walk.Abreast && walk.LastTick + 5 >= ModEntry.CurrentTick;

    // ------------------------------------------------------------------ doors
    /// <summary>Whether somebody who follows you lets you go first through a door. Not on a horse, and not into the middle of a scene.</summary>
    internal static bool WaitsOutside(NPC who, Farmer owner, GameLocation inside) =>
        Enabled && owner.mount == null && !who.isSleeping.Value && !Game1.eventUp && inside.currentEvent == null;

    /// <summary>The companion comes in a moment later, by the same door: true while it is still outside.</summary>
    internal static bool IsStillAtTheDoor(NPC who, Farmer owner, ulong tick)
    {
        // from a plane the two of them get off at the same time
        if (!Enabled || Air.Flight.FlightHost.IsFlying(owner))
            return false;
        Trail trail = Trail.Of(owner, tick);
        // the spot of a player on another computer needs a moment to settle after they change maps
        if (!owner.IsLocalPlayer && tick < trail.ArrivedAt + 24)
            return true;
        int row = RowOf(owner, who, tick);
        float gone = Vector2.Distance(trail.Feet, trail.Entrance);
        // as soon as you leave room for them; and if you stay there, once the screen is light again
        return owner.mount == null && tick < trail.ArrivedAt + (ulong)(gone > 58f + row * 46f ? 10 : 90 + row * 18);
    }

    /// <summary>The tile the player came in by, when there is room in it, or else one of those beside it.</summary>
    internal static Point? Doorstep(NPC who, Farmer owner, ulong tick)
    {
        if (!Enabled || owner.currentLocation == null)
            return null;
        Trail trail = Trail.Of(owner, tick);
        var tile = new Point((int)MathF.Floor(trail.Entrance.X / 64f), (int)MathF.Floor(trail.Entrance.Y / 64f));
        float gone = Vector2.Distance(trail.Feet, trail.Entrance);
        if (gone > 640f)
            return null;
        if (gone > 52f && NpcActionExecutor.IsTileWalkable(owner.currentLocation, tile, who))
            return tile;

        // with the player still in the door: at one side, and never where another way out begins
        Point? best = null;
        float nearest = float.MaxValue;
        for (int i = 0; i < 4; i++)
        {
            var beside = new Point(tile.X + (i == 0 ? -1 : i == 1 ? 1 : 0), tile.Y + (i == 2 ? 1 : i == 3 ? -1 : 0));
            if (!NpcActionExecutor.IsTileWalkable(owner.currentLocation, beside, who) || owner.currentLocation.isCollidingWithWarp(new Rectangle(beside.X * 64 + 8, beside.Y * 64 + 16, 48, 32), who) != null)
                continue;
            float far = i < 2 ? 0f : i;
            if (Vector2.DistanceSquared(new Vector2(beside.X * 64 + 32, beside.Y * 64 + 32), trail.Feet) < 40f * 40f)
                far += 10f;
            if (far >= nearest)
                continue;
            nearest = far;
            best = beside;
        }
        return best;
    }

    // ------------------------------------------------------------------ the way
    /// <summary>
    /// Leads a companion who follows a player for this tick. False when it has no idea how to get there, and then the old way
    /// of following (tile by tile) takes care of it for a while.
    /// </summary>
    internal static bool TryLead(NPC who, Farmer owner, GameLocation place, ulong tick, int distanceTiles, bool riding, out bool resting)
    {
        resting = false;
        if (!Enabled || !ReferenceEquals(owner.currentLocation, place) || who.isSleeping.Value || who.IsInvisible)
            return false;
        if (!Walks.TryGetValue(who.Name, out Walk? walk))
            Walks[who.Name] = walk = new Walk { Side = Gait.Of(who).Side };
        if (tick < walk.GiveUpUntil)
            return false;

        Trail trail = Trail.Of(owner, tick);
        Gait gait = Gait.Of(who);
        Vector2 feet = Trail.FeetOf(who);
        if (walk.LastTick + 30 < tick || !ReferenceEquals(walk.Place, place))
        {
            // back from doing something else, or in another place
            walk.Place = place;
            walk.Resting = walk.Abreast = walk.Looking = false;
            walk.Seen = null;
            walk.Route.Clear();
            walk.NextLook = walk.NextSide = walk.NextRoute = 0;
            walk.GoodLooks = 0;
            walk.Stride.Velocity = Vector2.Zero;
            walk.NextCuriosity = tick + (ulong)Game1.random.Next(260, 700);
            ChooseSide(walk, gait, trail, feet);
        }
        walk.LastTick = tick;
        walk.Spring = riding ? 0.6f : gait.Spring;
        walk.Cadence = gait.Cadence;
        who.addedSpeed = 0;

        int row = RowOf(owner, who, tick);
        float slack = Math.Max(0, distanceTiles - 2) * 64f, apart = Vector2.Distance(feet, trail.Feet);
        bool still = tick > trail.StillSince + 12, busy = tick < trail.BusyUntil;
        bool hands = row == 0 && !riding && slack <= 0f && HandInHand.Would(who, owner);

        if (walk.Resting)
        {
            float leash = 84f + slack * 0.6f + (riding ? 60f : 0f);
            bool underfoot = busy && apart < 70f && Vector2.Dot(feet - trail.Feet, Trail.WayOf(owner.FacingDirection)) > 20f;
            if (Vector2.Distance(trail.Feet, walk.RestOwner) < leash && !underfoot)
            {
                Rest(walk, gait, who, owner, place, trail, feet, tick, riding);
                resting = walk.Seen == null || walk.Looking;
                return true;
            }
            walk.Resting = walk.Looking = false;
            walk.Seen = null;
            walk.NextLook = walk.NextSide = 0;
            ChooseSide(walk, gait, trail, feet);
        }

        // beside you, or behind on your own steps where there is no room for two
        float gap = riding ? 112f : hands ? HandInHand.Gap : 60f + gait.Space;
        if (row > 0 && FirstOf(owner) is { } first)
            walk.Side = (row & 1) == 1 ? -first.Side : first.Side;          // one at each side of you
        if (slack > 0f || busy)
        {
            walk.Abreast = false;
            walk.GoodLooks = 0;
        }
        else if (tick >= walk.NextSide)
        {
            walk.NextSide = tick + 5;
            bool good = IsGood(place, who, trail, SlotOf(trail, walk.Side, row, gap, hands), riding);
            if (!good && row == 0 && IsGood(place, who, trail, SlotOf(trail, -walk.Side, row, gap, hands), riding))
            {
                walk.Side = -walk.Side;
                good = true;
            }
            walk.GoodLooks = good ? walk.GoodLooks + 1 : 0;
            walk.Abreast = good && (walk.Abreast || walk.GoodLooks >= 2);
        }

        if (walk.Abreast)
        {
            walk.Goal = SlotOf(trail, walk.Side, row, gap, hands);
            walk.GoalVelocity = still ? Vector2.Zero : trail.Velocity;
        }
        else
        {
            walk.Goal = trail.Behind((busy ? 124f : riding ? 130f : 62f + gait.Space) + slack + row * (riding ? 100f : 52f));
            walk.GoalVelocity = still ? Vector2.Zero : trail.Velocity * 0.7f;
        }

        float need = Vector2.Distance(feet, walk.Goal);
        if (still && (need < 7f || (!walk.Abreast && apart > 36f && apart < 100f + slack + row * 52f + (busy ? 60f : 0f) && need < 40f)))
        {
            Settle(walk, who, owner, trail, tick);
            resting = true;
            return true;
        }

        if (!Aim(walk, who, place, trail, feet, tick))
        {
            walk.GiveUpUntil = tick + 90;
            walk.Stride.Stop(who);
            return false;
        }

        float legs = riding ? 11.5f : gait.Legs;
        walk.Limit = Math.Clamp(trail.Speed * 1.12f + 0.6f + Math.Max(0f, need - 40f) * 0.028f, 2.2f, legs);
        if (gait.Hops && walk.Stride.Pace > 5f && who.yJumpOffset == 0 && Game1.random.Next(50) == 0)
            who.jumpWithoutSound(3.4f);
        TakeTheReins(walk, who, place);
        return true;
    }

    private static void TakeTheReins(Walk walk, NPC who, GameLocation place)
    {
        // to look at somebody the game nails people to the ground for a while: whoever is left behind walks at once
        if (who.movementPause > 1)
            who.movementPause = 1;
        if (who.controller is StrollController stroll && ReferenceEquals(stroll.Walk, walk))
            return;
        who.controller = null;
        who.Halt();
        if (who.Sprite?.CurrentAnimation != null)
            who.Sprite.CurrentAnimation = null;
        who.controller = new StrollController(who, place, walk);
    }

    private static void ChooseSide(Walk walk, Gait gait, Trail trail, Vector2 feet)
    {
        float side = Vector2.Dot(feet - trail.Feet, RightOf(trail.Heading));
        walk.Side = Math.Abs(side) > 14f ? Math.Sign(side) : gait.Side;
    }

    private static Vector2 RightOf(Vector2 heading) => new(-heading.Y, heading.X);

    /// <summary>The place at the side of the player: the first two walk abreast, the rest make rows behind.</summary>
    private static Vector2 SlotOf(Trail trail, int side, int row, float gap, bool hands)
    {
        Vector2 heading = trail.Heading;
        bool level = Math.Abs(heading.X) > Math.Abs(heading.Y) * 1.1f;
        if (hands)                                  // arms are at the sides: hand in hand people are always on the same row
            return trail.Feet + new Vector2(level ? -Math.Sign(heading.X) * gap : side * Math.Sign(heading.Y == 0f ? 1f : -heading.Y) * gap, 0f);
        // one above the other they need less room than one beside the other
        float across = gap * (level ? 0.86f : 1f), back = 10f + row / 2 * 62f;
        return trail.Feet + RightOf(heading) * (side * across) - heading * back;
    }

    private static bool IsGood(GameLocation place, NPC who, Trail trail, Vector2 slot, bool riding)
    {
        if (!Stride.Stands(place, who, slot) || !Stride.Clear(place, who, trail.Feet, slot))
            return false;
        if (!riding && Stride.Tender(place, slot) && !Stride.Tender(place, trail.Feet))
            return false;
        return trail.Speed < 1f || Stride.Stands(place, who, slot + trail.Heading * 44f);
    }

    /// <summary>The walk of whoever came first: the others arrange themselves around it.</summary>
    private static Walk? FirstOf(Farmer owner) =>
        Rows.TryGetValue(owner.UniqueMultiplayerID, out var list) && list.Count > 0 && Walks.TryGetValue(list[0].Name, out Walk? walk) ? walk : null;

    /// <summary>Which row somebody walks in: the first who came walks at your side.</summary>
    private static int RowOf(Farmer owner, NPC who, ulong tick)
    {
        if (!Rows.TryGetValue(owner.UniqueMultiplayerID, out var list))
            Rows[owner.UniqueMultiplayerID] = list = new List<(string, ulong)>();
        int mine = -1;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Name == who.Name)
            {
                mine = i;
                list[i] = (who.Name, tick);
            }
            else if (list[i].Tick + 240 < tick)
            {
                list.RemoveAt(i--);
            }
        }
        if (mine < 0)
        {
            list.Add((who.Name, tick));
            mine = list.Count - 1;
        }
        return Math.Min(mine, list.Count - 1);
    }

    /// <summary>
    /// The next point to walk to: the goal itself if nothing is in between, or the last crumb of the player that can be seen,
    /// or a path. False when there is no way at all.
    /// </summary>
    private static bool Aim(Walk walk, NPC who, GameLocation place, Trail trail, Vector2 feet, ulong tick)
    {
        if (walk.Route.Count > 0)
            return FollowRoute(walk, who, place, feet, tick);

        bool reached = Vector2.DistanceSquared(walk.Aim, feet) < 16f * 16f;
        if (tick < walk.NextLook && !reached)
        {
            if (walk.GoalInSight)
                walk.Aim = AroundThePlayer(walk, trail, feet);
            return true;
        }

        walk.NextLook = tick + 6;
        walk.GoalInSight = Stride.Clear(place, who, feet, walk.Goal);
        if (walk.GoalInSight)
        {
            walk.Aim = AroundThePlayer(walk, trail, feet);
            return true;
        }
        for (int i = 0; i < trail.Crumbs; i += i < 8 ? 2 : 4)
        {
            Vector2 crumb = trail.Crumb(i);
            if (Vector2.DistanceSquared(crumb, feet) < 20f * 20f || !Stride.Clear(place, who, feet, crumb))
                continue;
            walk.Aim = crumb;
            return true;
        }
        if (tick < walk.NextRoute)
            return true;

        // out of sight of everything: a real path, and not very often
        walk.NextRoute = tick + 60;
        var goal = new Point((int)MathF.Floor(trail.Feet.X / 64f), (int)MathF.Floor(trail.Feet.Y / 64f));
        Stack<Point>? path = NpcActionExecutor.FindCustomPath(place, who.TilePoint, goal, who, 3000);
        if (path == null || path.Count == 0)
            return false;
        foreach (Point tile in path)
            walk.Route.Add(new Vector2(tile.X * 64 + 32, tile.Y * 64 + 32));
        return FollowRoute(walk, who, place, feet, tick);
    }

    private static bool FollowRoute(Walk walk, NPC who, GameLocation place, Vector2 feet, ulong tick)
    {
        // as soon as the goal can be seen, the rest of the path is not needed
        if (tick >= walk.NextLook)
        {
            walk.NextLook = tick + 6;
            if (Stride.Clear(place, who, feet, walk.Goal))
            {
                walk.Route.Clear();
                walk.GoalInSight = true;
                walk.Aim = walk.Goal;
                return true;
            }
            int skip = 0;
            for (int i = 1; i < walk.Route.Count && i <= 6; i++)
            {
                if (!Stride.Clear(place, who, feet, walk.Route[i]))
                    break;
                skip = i;
            }
            if (skip > 0)
                walk.Route.RemoveRange(0, skip);
        }
        while (walk.Route.Count > 0 && Vector2.DistanceSquared(walk.Route[0], feet) < 14f * 14f)
            walk.Route.RemoveAt(0);
        walk.GoalInSight = false;
        walk.Aim = walk.Route.Count > 0 ? walk.Route[0] : walk.Goal;
        return true;
    }

    /// <summary>To change side one goes around the back of a friend, not through.</summary>
    private static Vector2 AroundThePlayer(Walk walk, Trail trail, Vector2 feet)
    {
        Vector2 way = walk.Goal - feet, toPlayer = trail.Feet - feet;
        float far = way.Length();
        if (!walk.Abreast || far < 70f)
            return walk.Goal;
        way /= far;
        float along = Vector2.Dot(toPlayer, way);
        if (along < 0f || along > far || (toPlayer - way * along).LengthSquared() > 30f * 30f)
            return walk.Goal;
        return trail.Feet - trail.Heading * 58f;
    }

    // ------------------------------------------------------------------ standing
    private static void Settle(Walk walk, NPC who, Farmer owner, Trail trail, ulong tick)
    {
        walk.Resting = true;
        walk.RestSince = tick;
        walk.RestOwner = trail.Feet;
        walk.Route.Clear();
        walk.Stride.Stop(who);
        if (who.controller is StrollController)
            who.controller = null;
        who.Halt();
        // a moment looking at the same thing as you, and then at you
        if (Vector2.DistanceSquared(Trail.FeetOf(who), trail.Feet) < 110f * 110f && who.FacingDirection != owner.FacingDirection)
            who.faceDirection(owner.FacingDirection);
        walk.NextGlance = tick + (ulong)Game1.random.Next(50, 110);
        walk.NextCuriosity = Math.Max(walk.NextCuriosity, tick + (ulong)Game1.random.Next(200, 420));
    }

    private static void Rest(Walk walk, Gait gait, NPC who, Farmer owner, GameLocation place, Trail trail, Vector2 feet, ulong tick, bool riding)
    {
        if (walk.Seen is { } seen)
        {
            LookAt(walk, seen, who, place, feet, tick);
            return;
        }
        if (who.controller is StrollController)
        {
            who.controller = null;
            who.Halt();
        }
        if (tick >= walk.NextGlance && !who.isMoving())
        {
            bool first = walk.NextGlance < walk.RestSince + 120;
            if (first || Game1.random.NextDouble() < 0.6)
                who.faceTowardFarmerForPeriod(first ? 1800 : 1500, 4, false, owner);
            else
                who.faceDirection(Game1.random.Next(4));
            walk.NextGlance = tick + (ulong)Game1.random.Next(280, 540);
        }
        if (riding || tick < walk.NextCuriosity || !TogetherOptions.Current.CuriousSteps || Game1.eventUp)
            return;

        walk.NextCuriosity = tick + (ulong)(Game1.random.Next(900, 1700) / gait.Curiosity);
        walk.Seen = Curiosity.Around(place, who, feet, trail.Feet);
        walk.Looking = false;
        if (walk.Seen != null)
        {
            walk.Abreast = false;
            walk.Goal = walk.Aim = walk.Seen.From;
            walk.GoalVelocity = Vector2.Zero;
            walk.Limit = 2.1f;
            walk.LookUntil = tick + 420;
        }
    }

    /// <summary>A few steps to look at something from close by, a moment there, and back.</summary>
    private static void LookAt(Walk walk, Curiosity seen, NPC who, GameLocation place, Vector2 feet, ulong tick)
    {
        if (!walk.Looking)
        {
            if (Vector2.DistanceSquared(feet, seen.From) > 9f * 9f && tick < walk.LookUntil)
            {
                TakeTheReins(walk, who, place);
                return;
            }
            walk.Looking = true;
            walk.LookUntil = tick + (ulong)Game1.random.Next(190, 330);
            walk.Stride.Stop(who);
            who.controller = null;
            who.Halt();
            who.faceGeneralDirection(seen.At);
            CloudThought.Show(who, seen.Picture, 2600);
            return;
        }
        if (tick < walk.LookUntil)
            return;
        // enough: back to your side
        walk.Seen = null;
        walk.Resting = walk.Looking = false;
        walk.NextLook = walk.NextSide = 0;
    }
}
