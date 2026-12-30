using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Execution;

/// <summary>
/// The whole way across a farm, from door to field. It is looked for a little at every moment, so a big farm does not make the
/// game stop to think, and it knows when there is no way at all: then nobody stays in front of a fence for the whole morning.
/// </summary>
internal sealed class LongWalk
{
    /// <summary>How many tiles are looked at in one go.</summary>
    private const int AtOnce = 320;

    private static readonly Point[] Sides = { new(0, 1), new(0, -1), new(1, 0), new(-1, 0) };

    private readonly NPC _who;
    private readonly int _width, _height;
    private readonly int[] _cost, _from;
    private readonly bool[] _closed;
    private readonly PriorityQueue<int, int> _open = new();
    private int _nearest;
    private float _away = float.MaxValue;

    internal GameLocation Place { get; }
    internal Point Start { get; }
    internal Point Goal { get; }

    /// <summary>The tile where the way ends: the one that was asked for, or the nearest one that can be reached.</summary>
    internal Point End => PointOf(_nearest);

    internal LongWalk(GameLocation place, NPC who, Point start, Point goal)
    {
        (Place, _who, Start, Goal) = (place, who, start, goal);
        _width = place.Map.Layers[0].LayerWidth;
        _height = place.Map.Layers[0].LayerHeight;
        _cost = new int[_width * _height];
        _from = new int[_width * _height];
        _closed = new bool[_width * _height];
        _nearest = IndexOf(start);
        if (!IsInside(start))
            return;
        Array.Fill(_cost, int.MaxValue);
        _cost[_nearest] = 0;
        _from[_nearest] = _nearest;
        _open.Enqueue(_nearest, 0);
    }

    private bool IsInside(Point tile) => tile.X >= 0 && tile.Y >= 0 && tile.X < _width && tile.Y < _height;
    private int IndexOf(Point tile) => IsInside(tile) ? tile.Y * _width + tile.X : 0;
    private Point PointOf(int index) => new(index % _width, index / _width);

    /// <summary>Goes on looking.</summary>
    /// <returns>True when there is nothing else to look for.</returns>
    internal bool Look()
    {
        int looked = 0;
        while (_open.Count > 0)
        {
            if (looked++ >= AtOnce)
                return false;
            int at = _open.Dequeue();
            if (_closed[at])
                continue;
            _closed[at] = true;
            Point here = PointOf(at), before = PointOf(_from[at]);
            float away = Vector2.DistanceSquared(here.ToVector2(), Goal.ToVector2());
            if (away < _away)
                (_away, _nearest) = (away, at);
            if (here == Goal)
                return true;

            foreach (Point side in Sides)
            {
                var next = new Point(here.X + side.X, here.Y + side.Y);
                if (!IsInside(next))
                    continue;
                int index = IndexOf(next);
                if (_closed[index] || !NpcActionExecutor.IsTileWalkable(Place, next, _who))
                    continue;
                int cost = _cost[at] + 10;
                if (at != _from[at] && (side.X != here.X - before.X || side.Y != here.Y - before.Y))
                    cost += 3;
                // people walk on the paths of the farm when there are any, and keep away from the ways out
                if (!Place.terrainFeatures.TryGetValue(next.ToVector2(), out TerrainFeature? ground) || ground is not Flooring)
                    cost += 2;
                if (NpcActionExecutor.IsAdjacentToWarp(Place, next))
                    cost += 80;
                if (cost >= _cost[index])
                    continue;
                _cost[index] = cost;
                _from[index] = at;
                _open.Enqueue(index, cost + (Math.Abs(Goal.X - next.X) + Math.Abs(Goal.Y - next.Y)) * 10);
            }
        }
        return true;
    }

    /// <summary>The tiles, one after another, from the first step.</summary>
    internal Stack<Point> Steps()
    {
        var steps = new Stack<Point>();
        int start = IndexOf(Start);
        for (int at = _nearest; at != start; at = _from[at])
            steps.Push(PointOf(at));
        if (steps.Count == 0)
            return steps;
        // whoever stands between two tiles goes back to the middle of theirs before turning
        Point first = steps.Peek();
        Rectangle body = _who.GetBoundingBox(), tile = new(Start.X * 64 + 2, Start.Y * 64, 60, 64);
        if (first.X != Start.X && (body.Top < tile.Top || body.Bottom > tile.Bottom) || first.Y != Start.Y && (body.Left < tile.Left || body.Right > tile.Right))
            steps.Push(Start);
        return steps;
    }
}
