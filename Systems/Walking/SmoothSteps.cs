using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Pathfinding;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// The other walks of a companion (to a tree, to the well, to a rock of the mine) used to go tile by tile, in four directions.
/// The way is the same and whoever asked for it still finds it in the same place; the steps are the ones of a person now.
/// </summary>
internal static class SmoothSteps
{
    private static readonly Dictionary<string, (Stride Stride, ulong Tick)> Strides = new(StringComparer.Ordinal);

    /// <summary>Takes the way that somebody was given and walks it better.</summary>
    internal static void Upgrade(NPC? who)
    {
        if (who?.controller is not { } plain || plain.GetType() != typeof(PathFindController) || !TogetherOptions.Current.NaturalWalking)
            return;
        if (plain.NPCSchedule || !plain.nonDestructivePathing || plain.pathToEndPoint is not { Count: > 0 } || !ReferenceEquals(plain.location, who.currentLocation))
            return;

        // whoever was already walking does not start again from zero
        ulong tick = ModEntry.CurrentTick;
        Stride stride = Strides.TryGetValue(who.Name, out var kept) && kept.Tick + 12 >= tick ? kept.Stride : new Stride();
        Strides[who.Name] = (stride, tick);
        who.controller = new Way(who, plain, stride);
    }

    internal static void Forget() => Strides.Clear();

    private sealed class Way : PathFindController
    {
        private readonly NPC _who;
        private readonly Stride _stride;
        private readonly Gait _gait;
        private int _look;

        public Way(NPC who, PathFindController plain, Stride stride)
            : base(plain.pathToEndPoint, plain.location, who, plain.endPoint)
        {
            _who = who;
            _stride = stride;
            _gait = Gait.Of(who);
            nonDestructivePathing = true;
            finalFacingDirection = plain.finalFacingDirection;
            endBehaviorFunction = plain.endBehaviorFunction;
            timerSinceLastCheckPoint = plain.timerSinceLastCheckPoint;
            pausedTimer = plain.pausedTimer;
            allowPlayerPathingInEvent = plain.allowPlayerPathingInEvent;
        }

        protected override void moveCharacter(GameTime time)
        {
            Strides[_who.Name] = (_stride, ModEntry.CurrentTick);
            Vector2 feet = Trail.FeetOf(_who);
            if (--_look <= 0)
            {
                _look = 5;
                CutCorners(feet);
            }

            Vector2 way = Middle(pathToEndPoint.Peek()) - feet;
            float far = way.Length();
            bool last = pathToEndPoint.Count == 1;
            if (far < (last ? 5f : 20f))
            {
                pathToEndPoint.Pop();
                timerSinceLastCheckPoint = 0;
                if (!last)
                    return;
                _stride.Stop(_who);
                _who.Halt();
                if (finalFacingDirection > 0)
                    _who.faceDirection(finalFacingDirection);
                endBehaviorFunction?.Invoke(_who, location);
                return;
            }

            float speed = Math.Max(1f, _who.speed + _who.addedSpeed);
            if (last)
                speed = Math.Min(speed, 1.3f + far * 0.09f);
            float walked = _stride.Step(_who, location, way / far * speed, _gait.Spring, _gait.Cadence, time);
            if (walked < 0.05f && far < 34f)
            {
                // something stands on the very end of the way: this is as close as one gets
                pausedTimer += 200;
                if (last && pausedTimer > 1500)
                {
                    pathToEndPoint.Pop();
                    _stride.Stop(_who);
                }
            }

            Rectangle next = _who.GetBoundingBox();
            next.Offset((int)MathF.Round(way.X / far * (speed + 2f)), (int)MathF.Round(way.Y / far * (speed + 2f)));
            handleWarps(next);
        }

        /// <summary>The points of the way that can be reached in a straight line are not needed one by one.</summary>
        private void CutCorners(Vector2 feet)
        {
            int at = 0, skip = 0;
            foreach (Point tile in pathToEndPoint)
            {
                if (at > 0)
                {
                    if (!Stride.Clear(location, _who, feet, Middle(tile)))
                        break;
                    skip = at;
                }
                if (++at > 7)
                    break;
            }
            for (int i = 0; i < skip; i++)
                pathToEndPoint.Pop();
            if (skip > 0)
                timerSinceLastCheckPoint = 0;
        }

        private static Vector2 Middle(Point tile) => new(tile.X * 64 + 32, tile.Y * 64 + 32);
    }
}
