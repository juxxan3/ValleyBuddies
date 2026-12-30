using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.Games;

/// <summary>Where a ball is, and how it moves.</summary>
internal struct GolfBall
{
    internal Vector2 At, Speed;

    /// <summary>How high it is over the ground, and how fast it goes up.</summary>
    internal float High, Rise;

    internal bool IsMoving, IsIn, IsWet;

    /// <summary>How many times it has hit something, and how many it has come down: whoever listens knows when there is a sound.</summary>
    internal int Knocks, Thuds;
}

/// <summary>From where a hole is played, where the flag is, in how many strokes it is done, and how far from the flag every tile is.</summary>
internal sealed record GolfHole(Vector2 Tee, Vector2 Cup, int Par, int[] ToCup);

/// <summary>
/// v13.4.0 A piece of the valley that is a golf course for a while: what stops the ball, what slows it down and where the water is. The
/// map stays as it was. The companion tries their strokes here, in their head, before hitting the ball.
/// </summary>
internal sealed class GolfLinks
{
    private const byte Grass = 0, Road = 1, Sand = 2, Water = 3, Low = 4, Wall = 5;
    private const int Never = int.MaxValue;
    private const float Moment = 1f / 120f, Fall = 900f, Fastest = 860f, Softest = 0.14f;
    internal const float Radius = 10f, FlyFrom = 0.9f;

    private static readonly int[] Aside = { 0, 1, 0, -1, 1, 1, -1, -1 }, Below = { -1, 0, 1, 0, -1, 1, 1, -1 };

    private readonly GameLocation _place;
    private readonly int _left, _top, _cols, _rows;
    private readonly byte[] _ground;

    internal Vector2 Cup { private get; set; }

    internal GolfLinks(GameLocation place, Point middle, int reach)
    {
        _place = place;
        int wide = place.Map.Layers[0].LayerWidth, tall = place.Map.Layers[0].LayerHeight;
        _left = Math.Clamp(middle.X - reach, 0, wide - 1);
        _top = Math.Clamp(middle.Y - reach, 0, tall - 1);
        _cols = Math.Min(wide, middle.X + reach + 1) - _left;
        _rows = Math.Min(tall, middle.Y + reach + 1) - _top;
        _ground = new byte[_cols * _rows];
        bool isSandy = Swim.SwimPlace.IsSeaside(place) || place.InDesertContext();
        for (int i = 0; i < _ground.Length; i++)
            _ground[i] = KindOf(place, _left + i % _cols, _top + i / _cols, isSandy);
    }

    private static byte KindOf(GameLocation place, int x, int y, bool isSandy)
    {
        var tile = new Vector2(x, y);
        if (!place.hasTileAt(x, y, "Back"))
            return Wall;
        bool built = place.hasTileAt(x, y, "Buildings");
        if (place.isWaterTile(x, y) && !built)
            return Water;
        if (built && place.doesTileHaveProperty(x, y, "Passable", "Buildings") == null && place.doesTileHaveProperty(x, y, "Shadow", "Buildings") == null)
            return Wall;
        if (place.doesTileHaveProperty(x, y, "Passable", "Back") != null)
            return Wall;
        if (place.terrainFeatures.TryGetValue(tile, out TerrainFeature? grown) && grown is Tree or FruitTree || place.IsTileOccupiedBy(tile, CollisionMask.Buildings | CollisionMask.LocationSpecific))
            return Wall;
        if (place.IsTileOccupiedBy(tile, ~(CollisionMask.Characters | CollisionMask.Farmers | CollisionMask.Flooring), CollisionMask.TerrainFeatures | CollisionMask.Objects))
            return Low;
        return place.doesTileHaveProperty(x, y, "Type", "Back") switch
        {
            "Stone" or "Wood" => Road,
            "Dirt" => isSandy ? Sand : Road,
            "Grass" => Grass,
            _ => isSandy ? Sand : Grass
        };
    }

    // ------------------------------------------------------------------ the tiles
    private int IndexOf(Vector2 at)
    {
        int x = (int)MathF.Floor(at.X / 64f) - _left, y = (int)MathF.Floor(at.Y / 64f) - _top;
        return x < 0 || y < 0 || x >= _cols || y >= _rows ? -1 : y * _cols + x;
    }

    private Vector2 CenterOf(int index) => new((_left + index % _cols) * 64 + 32, (_top + index / _cols) * 64 + 32);

    private byte At(Vector2 at) => IndexOf(at) is >= 0 and var index ? _ground[index] : Wall;

    /// <summary>Whether one can walk from here to the flag, without a fence or water all around.</summary>
    internal bool IsReached(Vector2 at, int[] toCup) => IndexOf(at) is >= 0 and var index && toCup[index] != Never;

    /// <summary>Whether somebody can stand here.</summary>
    internal bool IsOpen(Vector2 at) => At(at) < Water;

    /// <summary>Whether a ball that rolls gets from one place to the other without touching anything.</summary>
    internal bool IsClear(Vector2 from, Vector2 to)
    {
        Vector2 way = to - from;
        int steps = Math.Max(1, (int)(way.Length() / 14f));
        for (int i = 0; i <= steps; i++)
        {
            if (At(from + way * i / steps) >= Water)
                return false;
        }
        return true;
    }

    /// <summary>How far every tile is from there on foot, ten for each tile.</summary>
    private int[] Far(Vector2 from)
    {
        var far = new int[_ground.Length];
        Array.Fill(far, Never);
        int start = IndexOf(from);
        if (start < 0)
            return far;
        var line = new Queue<int>();
        far[start] = 0;
        line.Enqueue(start);
        while (line.Count > 0)
        {
            int at = line.Dequeue(), x = at % _cols, y = at / _cols;
            for (int way = 0; way < 8; way++)
            {
                int nx = x + Aside[way], ny = y + Below[way];
                if (nx < 0 || ny < 0 || nx >= _cols || ny >= _rows || _ground[ny * _cols + nx] >= Water)
                    continue;
                bool isSlanted = way > 3;
                if (isSlanted && (_ground[y * _cols + nx] >= Low || _ground[ny * _cols + x] >= Low))
                    continue;
                int cost = far[at] + (isSlanted ? 14 : 10), next = ny * _cols + nx;
                if (cost >= far[next])
                    continue;
                far[next] = cost;
                line.Enqueue(next);
            }
        }
        return far;
    }

    private int Nearer(int at, int[] far)
    {
        int best = at, x = at % _cols, y = at / _cols;
        for (int way = 0; way < 8; way++)
        {
            int nx = x + Aside[way], ny = y + Below[way];
            if (nx < 0 || ny < 0 || nx >= _cols || ny >= _rows)
                continue;
            int next = ny * _cols + nx;
            if (far[next] < far[best] && (way < 4 || _ground[y * _cols + nx] < Low && _ground[ny * _cols + x] < Low))
                best = next;
        }
        return best;
    }

    /// <summary>The way on foot from one place to another, tile by tile; nothing when there is none.</summary>
    internal List<Vector2> Path(Vector2 from, Vector2 to)
    {
        var way = new List<Vector2>();
        int[] far = Far(to);
        int at = IndexOf(from);
        if (at < 0 || far[at] == Never)
            return way;
        while (far[at] > 0 && way.Count < 200)
        {
            int next = Nearer(at, far);
            if (next == at)
                break;
            way.Add(CenterOf(at = next));
        }
        return way;
    }

    // ------------------------------------------------------------------ where the flags go
    /// <summary>A flag needs room around it, no door beside it, and nothing over it that hides it.</summary>
    private bool IsFair(int index)
    {
        int x = index % _cols, y = index / _cols;
        if (x < 2 || y < 2 || x >= _cols - 2 || y >= _rows - 2)
            return false;
        for (int way = 0; way < 8; way++)
        {
            if (_ground[(y + Below[way]) * _cols + x + Aside[way]] >= Water)
                return false;
        }
        int tx = _left + x, ty = _top + y;
        for (int up = 0; up < 2; up++)
        {
            if (_place.hasTileAt(tx, ty - up, "Front") || _place.hasTileAt(tx, ty - up, "AlwaysFront"))
                return false;
        }
        for (int down = 1; down < 6; down++)
        {
            for (int side = -1; side < 2; side++)
            {
                if (_place.terrainFeatures.TryGetValue(new Vector2(tx + side, ty + down), out TerrainFeature? grown) && grown is Tree or FruitTree)
                    return false;
            }
        }
        foreach (Warp warp in _place.warps)
        {
            if (Math.Abs(warp.X - tx) < 4 && Math.Abs(warp.Y - ty) < 4)
                return false;
        }
        foreach (Point door in _place.doors.Keys)
        {
            if (Math.Abs(door.X - tx) < 2 && ty - door.Y is >= 0 and < 3)
                return false;
        }
        return true;
    }

    /// <summary>The holes of a round: each one begins beside the flag of the one before. False when there is no room for them.</summary>
    internal bool Plan(Vector2 start, int many, Random dice, List<GolfHole> holes)
    {
        holes.Clear();
        Vector2 tee = start;
        for (int hole = 0; hole < many; hole++)
        {
            int[] far = Far(tee);
            int best = -1;
            // first as long as it should be, and shorter if this place is small
            for (int least = 60 + hole * 20; best < 0 && least >= 40; least -= 20)
            {
                float most = float.MinValue;
                for (int i = 0; i < _ground.Length; i++)
                {
                    if (far[i] < least || far[i] > 110 + hole * 35 || !IsFair(i))
                        continue;
                    Vector2 cup = CenterOf(i);
                    float mark = (float)dice.NextDouble() * 3f + (IsClear(tee, cup) ? 0f : hole * 1.1f);
                    foreach (GolfHole other in holes)
                        mark -= Vector2.Distance(other.Cup, cup) < 400f ? 4f : 0f;
                    if (mark > most)
                        (most, best) = (mark, i);
                }
            }
            if (best < 0)
                return false;
            Vector2 at = CenterOf(best);
            int par = Math.Clamp((far[best] < 85 ? 2 : far[best] < 140 ? 3 : 4) + (IsClear(tee, at) ? 0 : 1), 2, 5);
            holes.Add(new GolfHole(tee, at, par, Far(at)));
            tee = at + new Vector2(0f, 64f);
        }
        return true;
    }

    // ------------------------------------------------------------------ the ball
    /// <param name="power">From nothing to one. With all of it, the ball flies.</param>
    internal static void Strike(ref GolfBall ball, Vector2 way, float power)
    {
        ball.Speed = way * Fastest * (Softest + (1f - Softest) * power);
        (ball.IsMoving, ball.IsIn, ball.IsWet, ball.Knocks, ball.Thuds) = (true, false, false, 0, 0);
        if (power >= FlyFrom)
            (ball.High, ball.Rise) = (1f, 340f);
    }

    private bool Stops(Vector2 at, float high) => At(at) is var ground && (ground == Wall || ground == Low && high < 20f);

    internal void Move(ref GolfBall ball, float seconds)
    {
        for (float left = seconds; left > 0f && ball.IsMoving; left -= Moment)
            Step(ref ball, Math.Min(left, Moment));
    }

    private void Step(ref GolfBall ball, float dt)
    {
        Vector2 way = ball.Speed * dt;
        if (way.X != 0f && Stops(ball.At + new Vector2(way.X + MathF.Sign(way.X) * Radius, 0f), ball.High))
        {
            ball.Speed = new Vector2(ball.Speed.X * -0.7f, ball.Speed.Y * 0.95f);
            ball.Knocks++;
        }
        else
        {
            ball.At.X += way.X;
        }
        if (way.Y != 0f && Stops(ball.At + new Vector2(0f, way.Y + MathF.Sign(way.Y) * Radius), ball.High))
        {
            ball.Speed = new Vector2(ball.Speed.X * 0.95f, ball.Speed.Y * -0.7f);
            ball.Knocks++;
        }
        else
        {
            ball.At.Y += way.Y;
        }
        byte under = At(ball.At);
        if (ball.High > 0f || ball.Rise > 0f)
        {
            ball.Rise -= Fall * dt;
            ball.High += ball.Rise * dt;
            if (ball.High > 0f)
                return;
            ball.High = 0f;
            ball.Thuds++;
            if (under == Low)
            {
                (ball.Rise, ball.Speed) = (230f, ball.Speed * 0.85f);       // it has come down on a fence or a bush, and jumps off
                return;
            }
            ball.Rise = under != Sand && ball.Rise < -150f ? ball.Rise * -0.34f : 0f;
            ball.Speed *= under == Sand ? 0.4f : 0.68f;
        }
        if (under == Water)
        {
            (ball.IsWet, ball.IsMoving, ball.Speed) = (true, false, Vector2.Zero);
            return;
        }
        float speed = ball.Speed.Length(), less = ((under == Road ? 230f : under == Sand ? 640f : 320f) + speed * 0.35f) * dt;
        if (ball.High <= 0f && Vector2.Distance(ball.At, Cup) is var off && off < 44f)
        {
            if (off < 19f && speed < 600f)
            {
                (ball.IsIn, ball.IsMoving, ball.Speed, ball.At) = (true, false, Vector2.Zero, Cup);
                return;
            }
            if (off < 19f && ball.Rise <= 0f)
                (ball.Rise, ball.High, ball.Speed) = (120f, 1f, ball.Speed * 0.7f);     // too fast: it jumps over the edge
            else if (speed < 170f && off > 1f)
                ball.Speed += (Cup - ball.At) / off * 330f * dt;                          // the ground goes down a little around the hole
        }
        if (speed <= less)
        {
            (ball.IsMoving, ball.Speed) = (false, Vector2.Zero);
            return;
        }
        ball.Speed *= (speed - less) / speed;
    }

    // ------------------------------------------------------------------ somebody thinks
    private float CostAt(Vector2 at, int[] toCup) =>
        IndexOf(at) is >= 0 and var index && toCup[index] != Never ? toCup[index] + Vector2.Distance(at, Cup) / 32f : 3000f;

    /// <summary>The farthest place on the way to the flag that is seen from here.</summary>
    internal Vector2 Ahead(Vector2 from, int[] toCup)
    {
        if (IsClear(from, Cup))
            return Cup;
        int at = IndexOf(from);
        Vector2 seen = Cup;
        if (at < 0 || toCup[at] == Never)
            return seen;
        for (int i = 0; i < 60; i++)
        {
            int next = Nearer(at, toCup);
            if (next == at || i > 0 && !IsClear(from, CenterOf(next)))
                break;
            seen = CenterOf(at = next);
        }
        return seen;
    }

    /// <summary>Tries some strokes in the head, and keeps the best of them.</summary>
    internal (Vector2 Way, float Power) Think(GolfBall ball, int[] toCup, int tries, Random dice)
    {
        Vector2 way = Ahead(ball.At, toCup) - ball.At;
        float straight = MathF.Atan2(way.Y, way.X), need = MathF.Sqrt(2f * 400f * Math.Max(12f, way.Length()));
        float power = Math.Clamp((need / Fastest - Softest) / (1f - Softest), 0.03f, 0.88f), least = float.MaxValue;
        (Vector2, float) best = (new Vector2(MathF.Cos(straight), MathF.Sin(straight)), power);
        for (int i = 0; i < tries; i++)
        {
            float turn = straight + (i == 0 ? 0f : ((float)dice.NextDouble() - 0.5f) * (i % 3 == 0 ? 1.8f : 0.4f));
            float force = i % 9 == 8 ? 1f : Math.Clamp(power * (i == 0 ? 1f : 0.65f + (float)dice.NextDouble() * 0.8f), 0.02f, 0.89f);
            var there = new Vector2(MathF.Cos(turn), MathF.Sin(turn));
            GolfBall trial = ball;
            Strike(ref trial, there, force);
            Move(ref trial, 8f);
            float cost = trial.IsIn ? force - 1000f : trial.IsWet ? 2000f : CostAt(trial.At, toCup);
            if (cost < least)
                (least, best) = (cost, (there, force));
        }
        return best;
    }
}
