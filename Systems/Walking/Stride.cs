using System;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// One person taking steps: in any direction and not only in four, speeding up and slowing down, sliding along what is in the
/// way. It never takes a step where the game says there is something solid. The gates are opened and closed elsewhere.
/// </summary>
internal sealed class Stride
{
    private const float HalfWidth = 22f, HalfHeight = 14f;

    /// <summary>The game asks for the camera to know what is solid, but does not look at it.</summary>
    private static readonly xTile.Dimensions.Rectangle NoCamera = new(0, 0, 64, 64);

    /// <summary>In pixels per tick.</summary>
    internal Vector2 Velocity;

    /// <summary>What was really walked in the last tick.</summary>
    internal float Pace { get; private set; }

    private float _dust;

    // ------------------------------------------------------------------ looking at the ground
    /// <summary>Whether somebody can stand with their feet here.</summary>
    internal static bool Stands(GameLocation place, NPC who, Vector2 feet)
    {
        int left = (int)MathF.Floor((feet.X - HalfWidth) / 64f), right = (int)MathF.Floor((feet.X + HalfWidth) / 64f);
        int top = (int)MathF.Floor((feet.Y - HalfHeight) / 64f), bottom = (int)MathF.Floor((feet.Y + HalfHeight) / 64f);
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                if (!NpcActionExecutor.IsTileWalkable(place, new Point(x, y), who))
                    return false;
            }
        }
        return true;
    }

    /// <summary>Whether they can walk straight from here to there.</summary>
    internal static bool Clear(GameLocation place, NPC who, Vector2 from, Vector2 to)
    {
        Vector2 way = to - from;
        int steps = Math.Max(1, (int)MathF.Ceiling(way.Length() / 21f));
        for (int i = 1; i <= steps; i++)
        {
            if (!Stands(place, who, from + way * (i / (float)steps)))
                return false;
        }
        return true;
    }

    /// <summary>Whether there is something growing here that deserves not to be stepped on.</summary>
    internal static bool Tender(GameLocation place, Vector2 feet) =>
        place.terrainFeatures.TryGetValue(new Vector2(MathF.Floor(feet.X / 64f), MathF.Floor(feet.Y / 64f)), out TerrainFeature? ground) && ground is HoeDirt { crop: not null };

    private static bool Blocked(GameLocation place, NPC who, Vector2 move)
    {
        Rectangle box = who.GetBoundingBox();
        Vector2 at = who.Position + move;
        box.Offset((int)at.X - (int)who.Position.X, (int)at.Y - (int)who.Position.Y);
        if (place.isCollidingPosition(box, NoCamera, isFarmer: false, 0, glider: false, who, pathfinding: true))
            return true;
        // on the farm a companion with somewhere to go does not feel the walls of the map: the ground is asked instead
        return place is Farm && !Stands(place, who, Trail.FeetOf(who) + move);
    }

    // ------------------------------------------------------------------ taking the step
    /// <summary>Takes a step with this velocity in mind. Returns how much was walked.</summary>
    internal float Step(NPC who, GameLocation place, Vector2 wanted, float spring, float cadence, GameTime time)
    {
        float ticks = Math.Clamp((float)time.ElapsedGameTime.TotalMilliseconds / 16.667f, 0.1f, 2.5f);
        Vector2 change = wanted - Velocity;
        float most = spring * ticks * (wanted.LengthSquared() < Velocity.LengthSquared() ? 1.6f : 1f);
        if (change.LengthSquared() > most * most)
            change *= most / change.Length();
        Velocity += change;

        Vector2 move = Velocity * ticks;
        if (move.LengthSquared() < 0.0025f)
        {
            Stop(who);
            return 0f;
        }

        Vector2 done = Allowed(who, place, move);
        if (done != move)
            Velocity = done / ticks;
        if (done != Vector2.Zero)
        {
            who.Position += done;
            Rustle(who, place, done);
        }

        Pace = done.Length() / ticks;
        Animate(who, done, cadence, time);
        Dust(who, place, ticks);
        return Pace;
    }

    internal void Stop(NPC who)
    {
        Velocity = Vector2.Zero;
        if (Pace > 0f || who.isMoving())
            who.Halt();
        Pace = 0f;
    }

    /// <summary>The part of a step the ground allows: all of it, a slide along the wall or a nudge around a corner.</summary>
    private static Vector2 Allowed(NPC who, GameLocation place, Vector2 move)
    {
        if (!Blocked(place, who, move))
            return move;
        if (Blocked(place, who, Vector2.Zero))
        {
            // already inside of something (a bed, a chair that was just placed): the way out is always allowed
            Vector2 out_ = Trail.FeetOf(who) + move * 12f;
            return NpcActionExecutor.IsTileWalkable(place, new Point((int)MathF.Floor(out_.X / 64f), (int)MathF.Floor(out_.Y / 64f)), who) ? move : Vector2.Zero;
        }

        bool level = Math.Abs(move.X) >= Math.Abs(move.Y);
        Vector2 main = level ? new Vector2(move.X, 0f) : new Vector2(0f, move.Y), other = move - main;
        if (Math.Abs(level ? main.X : main.Y) > 0.05f && !Blocked(place, who, main))
            return main;

        // a corner: a little to one side and there is room
        float size = Math.Max(1.4f, move.Length() * 0.8f);
        Vector2 ahead = main * (10f / Math.Max(0.1f, main.Length()));
        for (int reach = 8; reach <= 32; reach += 8)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 aside = level ? new Vector2(0f, side * reach) : new Vector2(side * reach, 0f);
                if (Blocked(place, who, aside + ahead) || Blocked(place, who, aside))
                    continue;
                return aside * (Math.Min(size, reach) / reach);
            }
        }
        return other.LengthSquared() > 0.0025f && !Blocked(place, who, other) ? other : Vector2.Zero;
    }

    /// <summary>The grass and the crops move when somebody goes through them.</summary>
    private static void Rustle(NPC who, GameLocation place, Vector2 move)
    {
        Rectangle box = who.GetBoundingBox();
        int speed = Math.Max(1, (int)move.Length());
        for (int i = 0; i < 4; i++)
        {
            var tile = new Vector2(((i & 1) == 0 ? box.Left : box.Right) / 64, (i < 2 ? box.Top : box.Bottom) / 64);
            if (place.terrainFeatures.TryGetValue(tile, out TerrainFeature? ground) && ground.getBoundingBox().Intersects(box))
                ground.doCollisionAction(box, speed, tile, who);
        }
    }

    // ------------------------------------------------------------------ how it looks
    private static void Animate(NPC who, Vector2 done, float cadence, GameTime time)
    {
        if (done.LengthSquared() < 0.01f)
        {
            who.Halt();
            return;
        }

        // the side they look to only changes when it is clearly another one
        float level = Math.Abs(done.X), tall = Math.Abs(done.Y);
        int facing = who.FacingDirection;
        bool lookingLevel = facing is 1 or 3;
        if (lookingLevel ? level * 1.35f >= tall : level > tall * 1.35f)
            facing = done.X >= 0f ? 1 : 3;
        else
            facing = done.Y >= 0f ? 2 : 0;
        who.faceTowardFarmerTimer = 0;
        if (who.FacingDirection != facing)
            who.faceDirection(facing);
        else
            who.faceTowardFarmer = false;

        float pace = done.Length() / Math.Clamp((float)time.ElapsedGameTime.TotalMilliseconds / 16.667f, 0.1f, 2.5f);
        int hurry = (int)Math.Clamp((2f - pace * cadence) * 24f, -118f, 90f);
        string step = Utility.isOnScreen(who.TilePoint, 1, who.currentLocation) ? "Cowboy_Footstep" : string.Empty;
        switch (facing)
        {
            case 0:
                who.SetMovingOnlyUp();
                who.Sprite.AnimateUp(time, hurry, step);
                break;
            case 1:
                who.SetMovingOnlyRight();
                who.Sprite.AnimateRight(time, hurry, step);
                break;
            case 3:
                who.SetMovingOnlyLeft();
                who.Sprite.AnimateLeft(time, hurry, step);
                break;
            default:
                who.SetMovingOnlyDown();
                who.Sprite.AnimateDown(time, hurry, step);
                break;
        }
    }

    /// <summary>Somebody who runs to catch up raises a little dust.</summary>
    private void Dust(NPC who, GameLocation place, float ticks)
    {
        if (Pace < 6.2f || !place.IsOutdoors || !ReferenceEquals(place, Game1.currentLocation))
            return;
        _dust += ticks;
        if (_dust < 11f)
            return;
        _dust = 0f;
        Vector2 at = Trail.FeetOf(who) + new Vector2(Game1.random.Next(-14, 6), Game1.random.Next(-6, 6));
        place.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(372, 1956, 10, 10), at, flipped: false, 0.022f, new Color(206, 186, 150))
        {
            alpha = 0.7f,
            motion = new Vector2(-Velocity.X * 0.08f, -0.5f),
            acceleration = new Vector2(0f, 0.004f),
            interval = 99999f,
            layerDepth = Math.Max(0f, (at.Y - 16f) / 10000f),
            scale = 1.5f,
            scaleChange = 0.03f,
            rotationChange = Game1.random.Next(-5, 6) * MathF.PI / 256f
        });
    }
}
