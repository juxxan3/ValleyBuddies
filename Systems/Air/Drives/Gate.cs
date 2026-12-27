using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>A way out of a place for somebody who drives: the exits that the map has there, seen as a door of clouds.</summary>
internal sealed class Gate
{
    /// <summary>To where it goes: the place, its name, and the tile where one appears.</summary>
    public string Place { get; private init; } = string.Empty;
    public string Name { get; private init; } = string.Empty;
    public Point Target { get; private set; }

    /// <summary>It goes under a roof, where a kart does not fit.</summary>
    public bool IsIndoors { get; private init; }

    /// <summary>The middle of its tiles, and the way in which one leaves through it, with a length of one.</summary>
    public Vector2 Middle { get; private set; }
    public Vector2 Out { get; private set; }

    private readonly List<(Vector2 At, Point Target)> _tiles = new();
    private Piece[]? _door;
    private Vector2 _low, _top;

    /// <summary>All the ways out of a place that go on under the sky, and the ones at the edge that do not.</summary>
    public static List<Gate> Of(GameLocation place, Archipelago sky)
    {
        var all = new List<Gate>();
        if (place.Map is not { Layers.Count: > 0 } map)
            return all;
        int cols = map.Layers[0].LayerWidth, rows = map.Layers[0].LayerHeight;
        foreach (Warp warp in place.warps)
        {
            if (warp.npcOnly.Value || string.IsNullOrEmpty(warp.TargetName))
                continue;
            GameLocation? there = Atlas.Today(warp.TargetName) ?? Game1.getLocationFromName(warp.TargetName);
            bool isSky = there is { IsOutdoors: true } && sky.Of(there.NameOrUniqueName) != null, isEdge = warp.X <= 0 || warp.Y <= 0 || warp.X >= cols - 1 || warp.Y >= rows - 1;
            if (there == null || !isSky && !isEdge)
                continue;
            // the exits are one tile out of the map, and nobody drives there
            var at = new Vector2(Math.Clamp(warp.X, 0, cols - 1) + 0.5f, Math.Clamp(warp.Y, 0, rows - 1) + 0.5f);
            var target = new Point(warp.TargetX, warp.TargetY);
            Gate? mine = all.Find(each => each.Place == warp.TargetName && each._tiles.Exists(tile => Vector2.DistanceSquared(tile.At, at) < 5f));
            if (mine == null)
                all.Add(mine = new Gate { Place = warp.TargetName, Name = Cockpit.NameOf(there.NameOrUniqueName), IsIndoors = !isSky, Target = target });
            mine._tiles.Add((at, target));
        }
        // a map tells its exits in any order: the ones that turn out to be side by side are a single door
        for (int k = all.Count - 1; k > 0; k--)
        {
            Gate gate = all[k];
            Gate? twin = all.Find(each => !ReferenceEquals(each, gate) && each.Place == gate.Place && each._tiles.Exists(a => gate._tiles.Exists(b => Vector2.DistanceSquared(a.At, b.At) < 26f)));
            if (twin == null)
                continue;
            twin._tiles.AddRange(gate._tiles);
            all.RemoveAt(k);
            k = all.Count;
        }
        foreach (Gate gate in all)
            gate.Measure(cols, rows);
        return all;
    }

    /// <summary>The gates that there are in the fences of a place.</summary>
    public static HashSet<Point> Fences(GameLocation place)
    {
        var all = new HashSet<Point>();
        foreach ((Vector2 tile, StardewValley.Object thing) in place.objects.Pairs)
        {
            if (thing is Fence fence && fence.isGate.Value)
                all.Add(tile.ToPoint());
        }
        return all;
    }

    /// <summary>Now that the ground is known: the exits that lie behind a wall or a slope do not count for the middle of the door.</summary>
    public void Settle(Turf turf)
    {
        var open = _tiles.FindAll(tile => !Turf.IsHard(turf.At((int)tile.At.X, (int)tile.At.Y)));
        if (open.Count == 0 || open.Count == _tiles.Count)
            return;
        Vector2 way = Out;
        _tiles.Clear();
        _tiles.AddRange(open);
        Measure(turf.Cols, turf.Rows);
        Out = way;
    }

    /// <summary>How far to the side of the door somebody is who drives towards it, to be led gently to it; zero when they are not.</summary>
    public Vector2 Lead(Vector2 from, Vector2 ahead)
    {
        if (IsIndoors || Vector2.Dot(ahead, Out) < 0.7f)
            return Vector2.Zero;
        var side = new Vector2(-Out.Y, Out.X);
        float far = Vector2.Dot(Middle - from, Out), aside = Vector2.Dot(Middle - from, side), free = MathF.Abs(Vector2.Dot(_top - _low, side)) / 2f;
        return far is < 0f or > 7f || MathF.Abs(aside) <= free * 0.6f || MathF.Abs(aside) > free + 2.2f ? Vector2.Zero : side * aside;
    }

    private void Measure(int cols, int rows)
    {
        (_low, _top) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        Vector2 sum = Vector2.Zero;
        foreach ((Vector2 at, _) in _tiles)
        {
            sum += at;
            (_low, _top) = (Vector2.Min(_low, at), Vector2.Max(_top, at));
        }
        Middle = sum / _tiles.Count;
        // the nearest edge of the map, of the two across which its tiles lie
        bool isRow = _top.X - _low.X > _top.Y - _low.Y || _top == _low && MathF.Min(Middle.Y, rows - Middle.Y) < MathF.Min(Middle.X, cols - Middle.X);
        Out = isRow ? new Vector2(0f, Middle.Y < rows / 2f ? -1f : 1f) : new Vector2(Middle.X < cols / 2f ? -1f : 1f, 0f);
    }

    /// <summary>How far somebody is from it. The tile where they will appear is the one of the exit that they have before them.</summary>
    public float Away(Vector2 from)
    {
        float least = float.MaxValue;
        foreach ((Vector2 at, Point target) in _tiles)
        {
            float far = Vector2.Distance(at, from);
            if (far < least)
                (least, Target) = (far, target);
        }
        return least;
    }

    /// <summary>Why nobody can drive through it now: the end of a key of the texts, or nothing when they can.</summary>
    public string? WhyClosed() => IsIndoors ? "indoors" : Strips.WhyClosed(Atlas.Today(Place)?.NameOrUniqueName ?? Place) == "festival" ? "festival" : null;

    /// <summary>The door: two pillars of cloud and an arch between them, that breathe.</summary>
    public void Gather(Chase chase, List<Piece> clouds, float clock)
    {
        if (IsIndoors)
            return;
        const int many = 15;
        Picture[] puffs = CloudStuff.Puffs;
        _door ??= Array.ConvertAll(new int[many], static _ => new Piece { Shape = Shape.Cloud });
        var side = new Vector2(-Out.Y, Out.X);
        float half = MathF.Max(1.3f, MathF.Abs(Vector2.Dot(_top - _low, side)) / 2f + 1f), high = 2.3f + half * 0.28f;
        for (int k = 0; k < many; k++)
        {
            float turn = MathF.PI * k / (many - 1f), swell = 0.62f + 0.12f * MathF.Sin(clock * 1.3f + k * 1.7f) + (k % 3 == 0 ? 0.16f : 0f);
            Vector2 at = Middle + Out * 0.35f + side * (MathF.Cos(turn) * half);
            Picture art = puffs[k % puffs.Length];
            Piece piece = _door[k];
            float tall = swell * 2f * art.Tall[0] / art.Wide[0];
            Vector3 spot = chase.SpotOf(at, MathF.Sin(turn) * high - tall * 0.35f);
            (piece.Art, piece.X, piece.Foot, piece.Base, piece.Half, piece.High, piece.Flip) = (art, spot.X, spot.Y, spot.Z, swell, tall, (k & 1) == 0);
            clouds.Add(piece);
        }
    }
}
