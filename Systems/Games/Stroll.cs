using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Walking;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// v13.4.0 The farmer walks without a key: in a game, to where it is their turn; and on a phone, after the finger that is on the screen,
/// because while one plays the taps are for the game.
/// </summary>
internal static class Stroll
{
    private const double StepMs = 95;
    private static readonly int[] Down = { 1, 0, 2, 0 }, Aside = { 7, 6, 8, 6 }, Up = { 13, 12, 14, 12 };
    private static readonly PerScreen<(double Walked, bool IsWalking)> Legs = new();

    /// <summary>One step towards there. True when there is nothing left to walk.</summary>
    /// <param name="speed">In pixels for each sixtieth of a second.</param>
    /// <param name="isSolid">Whether walls stop them; not when the way has already been looked for.</param>
    internal static bool Step(Farmer me, Vector2 goal, float speed, double ms, bool isSolid)
    {
        Vector2 way = goal - Trail.FeetOf(me);
        float far = way.Length(), step = speed * (float)(ms / 16.667);
        if (far <= Math.Max(step, 3f))
        {
            if (!isSolid)
                me.Position += way;
            Stop(me);
            return true;
        }
        way *= step / far;
        bool hasMoved = isSolid ? Slide(me, way) : Go(me, way);
        int facing = Math.Abs(way.X) >= Math.Abs(way.Y) * 0.9f ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0;
        double walked = Legs.Value.Walked + ms;
        int beat = (int)(walked / StepMs) % 4;
        if (hasMoved && beat % 2 == 0 && beat != (int)(Legs.Value.Walked / StepMs) % 4)
            SeasonGame.Say("grassyStep", 1000 + Game1.random.Next(400), 0.5f);
        Legs.Value = (walked, true);
        SeasonGame.Show(me, facing, (facing switch { 0 => Up, 2 => Down, _ => Aside })[beat], flip: facing == 3);
        return !hasMoved;
    }

    private static bool Go(Farmer me, Vector2 way)
    {
        me.Position += way;
        return true;
    }

    private static bool Slide(Farmer me, Vector2 way)
    {
        bool aside = Free(me, new Vector2(way.X, 0f)), down = Free(me, new Vector2(0f, way.Y));
        return aside || down;
    }

    private static bool Free(Farmer me, Vector2 part)
    {
        if (part == Vector2.Zero)
            return false;
        Rectangle body = me.GetBoundingBox();
        body.Offset((int)MathF.Round(part.X), (int)MathF.Round(part.Y));
        return !me.currentLocation.isCollidingPosition(body, Game1.viewport, true, 0, false, me) && Go(me, part);
    }

    private static void Stop(Farmer me)
    {
        if (!Legs.Value.IsWalking)
            return;
        Legs.Value = (0, false);
        SeasonGame.Stand(me, me.FacingDirection);
    }

    /// <summary>On a phone the farmer goes to where the finger is, and stops when it is lifted.</summary>
    internal static void AfterFinger(SeasonGame game, double ms)
    {
        var world = new Vector2(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);
        if (!game.CanWalk || Game1.input.GetMouseState().LeftButton != ButtonState.Pressed || !game.WalksTo(world))
            Stop(game.Me);
        else
            Step(game.Me, world, 5.4f, ms, isSolid: true);
    }
}
