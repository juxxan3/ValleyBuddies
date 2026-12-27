using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>
/// From the height of each tile to the faces of an island: meadows and slopes in pieces as big as possible, the rock wherever two
/// heights meet, and its edge, that goes around whatever is drawn and falls down to the clouds: rock where there is land and a
/// waterfall where there is water.
/// </summary>
internal sealed class Terrain
{
    private const int T = Island.T;
    private const int South = 256, West = 232, East = 204, North = 180;

    /// <summary>How far under its lowest ground an island goes, and how much of that is the fringe that melts into the clouds.</summary>
    public const float Root = 3.6f, Fringe = 2f;

    /// <summary>In how many parts the side of a tile is split to know where there is ground and where there is not.</summary>
    public const int Parts = 4;

    private readonly int _cols, _rows;
    private readonly sbyte[] _high, _climb;
    private readonly bool[] _wet, _solid, _bare;
    private readonly List<Slab> _slabs = new();
    private readonly Picture _fringe;

    private Terrain(Island island, bool[] solid, bool[] bare, bool[] wet, Picture fringe)
    {
        (_cols, _rows, _high, _climb) = (island.Cols, island.Rows, island.High, island.Climb);
        (_solid, _bare, _wet, _fringe) = (solid, bare, wet, fringe);
    }

    /// <param name="solid">In which parts of each tile there is ground.</param>
    /// <param name="bare">Which tiles do not have any.</param>
    /// <param name="wet">Which tiles are water.</param>
    /// <param name="fringe">The rock that melts into the clouds.</param>
    public static List<Slab> Of(Island island, bool[] solid, bool[] bare, bool[] wet, Picture fringe)
    {
        var terrain = new Terrain(island, solid, bare, wet, fringe);
        terrain.Floor();
        terrain.StepsAlongX();
        terrain.StepsAlongY();
        terrain.RimsAlongX();
        terrain.RimsAlongY();
        return terrain._slabs;
    }

    private int At(int x, int y) => y * _cols + x;

    /// <summary>Whether there is ground in that part. Outside of the map there is none.</summary>
    private bool Solid(int i, int j) => i >= 0 && j >= 0 && i < _cols * Parts && j < _rows * Parts && _solid[j * _cols * Parts + i];

    /// <summary>Whether a tile and the one that it has to the north, or to the west, touch: where one of them ends, it is the edge of the island.</summary>
    private bool Touches(int x, int y, bool north)
    {
        for (int k = 0; k < Parts; k++)
        {
            (int i, int j) = north ? (x * Parts + k, y * Parts) : (x * Parts, y * Parts + k);
            if (Solid(i, j) && (north ? Solid(i, j - 1) : Solid(i - 1, j)))
                return true;
        }
        return false;
    }

    /// <summary>What stays the same all along a flat piece of ground, or along a slope.</summary>
    private int Key(int at, int y) => _climb[at] == 0 ? _high[at] : _high[at] + y + 1000;

    private void Floor()
    {
        var done = (bool[])_bare.Clone();
        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                if (done[At(x, y)])
                    continue;
                int key = Key(At(x, y), y), right = x + 1, down = y + 1;
                while (right < _cols && !done[At(right, y)] && Key(At(right, y), y) == key)
                    right++;
                bool goes = true;
                while (goes && down < _rows)
                {
                    for (int k = x; k < right && goes; k++)
                        goes = !done[At(k, down)] && Key(At(k, down), down) == key;
                    if (goes)
                        down++;
                }
                for (int j = y; j < down; j++)
                    Array.Fill(done, true, At(x, j), right - x);
                bool slope = _climb[At(x, y)] != 0;
                float north = _high[At(x, y)] + _climb[At(x, y)], south = _high[At(x, down - 1)];
                _slabs.Add(new Slab(Slab.Kind.Ground, slope ? 250 : 256,
                    new(x, y, north), new(x * T, y * T), new(right, y, north), new(right * T, y * T),
                    new(right, down, south), new(right * T, down * T), new(x, down, south), new(x * T, down * T)));
            }
        }
    }

    /// <summary>Walls that look north or south.</summary>
    private void StepsAlongX()
    {
        for (int y = 1; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                int above = _high[At(x, y - 1)], below = _high[At(x, y)] + _climb[At(x, y)];
                if (above == below || !Touches(x, y, north: true))
                    continue;
                int right = x + 1;
                while (right < _cols && _high[At(right, y - 1)] == above && _high[At(right, y)] + _climb[At(right, y)] == below && Touches(right, y, north: true))
                    right++;
                AddAlongX(x, right, y, Math.Max(above, below), Math.Min(above, below), above > below ? South : North);
                x = right - 1;
            }
        }
    }

    private void AddAlongX(float x0, float x1, float y, float top, float low, int tone, Slab.Kind kind = Slab.Kind.Wall, Picture? art = null)
    {
        float v = (top - low) * T;
        _slabs.Add(new Slab(kind, tone, new(x0, y, top), new(x0 * T, 0f), new(x1, y, top), new(x1 * T, 0f), new(x1, y, low), new(x1 * T, v), new(x0, y, low), new(x0 * T, v), art));
    }

    /// <summary>Walls that look east or west. Their edges can climb with the slopes that they touch.</summary>
    private void StepsAlongY()
    {
        for (int x = 1; x < _cols; x++)
        {
            for (int y = 0; y < _rows; y++)
            {
                int l = At(x - 1, y), r = At(x, y);
                int south = _high[l] - _high[r], north = south + _climb[l] - _climb[r];
                if (south == 0 && north == 0 || !Touches(x, y, north: false))
                    continue;
                bool leftUp = south + north > 0;
                int down = y + 1;
                while (down < _rows && Key(At(x - 1, down), down) == Key(l, y) && Key(At(x, down), down) == Key(r, y) && Touches(x, down, north: false))
                    down++;
                int last = At(x - 1, down - 1), lastRight = At(x, down - 1);
                float ln = _high[l] + _climb[l], rn = _high[r] + _climb[r], ls = _high[last], rs = _high[lastRight];
                AddAlongY(x, y, down, MathF.Max(ln, rn), MathF.Min(ln, rn), MathF.Max(ls, rs), MathF.Min(ls, rs), leftUp ? East : West);
                y = down - 1;
            }
        }
    }

    private void AddAlongY(float x, float y0, float y1, float topNorth, float lowNorth, float topSouth, float lowSouth, int tone, Slab.Kind kind = Slab.Kind.Wall, Picture? art = null)
    {
        float top = MathF.Max(topNorth, topSouth);
        _slabs.Add(new Slab(kind, tone,
            new(x, y0, topNorth), new(y0 * T, (top - topNorth) * T), new(x, y1, topSouth), new(y1 * T, (top - topSouth) * T),
            new(x, y1, lowSouth), new(y1 * T, (top - lowSouth) * T), new(x, y0, lowNorth), new(y0 * T, (top - lowNorth) * T), art));
    }

    // ------------------------------------------------------------------ the edge of the island
    /// <summary>How high a tile of that row is at one of the lines that split it.</summary>
    private float HighAt(int at, int row, int j) => _high[at] + _climb[at] * (1f - (j / (float)Parts - row));

    /// <summary>Wherever there is ground at one side and nothing at the other, it falls down to the clouds.</summary>
    private void RimsAlongX()
    {
        for (int j = 0; j <= _rows * Parts; j++)
        {
            for (int i = 0; i < _cols * Parts; i++)
            {
                bool north = Solid(i, j - 1);
                if (north == Solid(i, j))
                    continue;
                int row = (north ? j - 1 : j) / Parts, at = At(i / Parts, row), right = i + 1;
                float top = HighAt(at, row, j), line = j / (float)Parts;
                while (right < _cols * Parts && Solid(right, j - 1) == north && Solid(right, j) != north && _wet[At(right / Parts, row)] == _wet[at] && HighAt(At(right / Parts, row), row, j) == top)
                    right++;
                float x0 = i / (float)Parts, x1 = right / (float)Parts;
                int tone = north ? South : North;
                if (_wet[at])
                {
                    AddAlongX(x0, x1, line, top, -Root, tone, Slab.Kind.Falls);
                }
                else
                {
                    AddAlongX(x0, x1, line, top, Fringe - Root, tone);
                    AddAlongX(x0, x1, line, Fringe - Root, -Root, tone, art: _fringe);
                }
                i = right - 1;
            }
        }
    }

    private void RimsAlongY()
    {
        for (int i = 0; i <= _cols * Parts; i++)
        {
            for (int j = 0; j < _rows * Parts; j++)
            {
                bool west = Solid(i - 1, j);
                if (west == Solid(i, j))
                    continue;
                int col = (west ? i - 1 : i) / Parts, row = j / Parts, at = At(col, row), down = j + 1;
                while (down < _rows * Parts && Solid(i - 1, down) == west && Solid(i, down) != west && _wet[At(col, down / Parts)] == _wet[at] && Key(At(col, down / Parts), down / Parts) == Key(at, row))
                    down++;
                int last = (down - 1) / Parts, tone = west ? East : West;
                float line = i / (float)Parts, y0 = j / (float)Parts, y1 = down / (float)Parts, north = HighAt(at, row, j), south = HighAt(At(col, last), last, down);
                if (_wet[at])
                {
                    AddAlongY(line, y0, y1, north, -Root, south, -Root, tone, Slab.Kind.Falls);
                }
                else
                {
                    AddAlongY(line, y0, y1, north, Fringe - Root, south, Fringe - Root, tone);
                    AddAlongY(line, y0, y1, Fringe - Root, -Root, Fringe - Root, -Root, tone, art: _fringe);
                }
                j = down - 1;
            }
        }
    }

    // ------------------------------------------------------------------ thick forests
    /// <summary>A forest so thick that only its top is drawn: it is raised in one piece, with leaves all around.</summary>
    /// <param name="has">Which tiles have it.</param>
    /// <param name="top">Its drawing, as big as the map.</param>
    /// <param name="leaves">What its sides are made of.</param>
    public static void Raise(Island island, bool[] has, Picture top, Picture leaves, float tall, List<Slab> slabs)
    {
        int cols = island.Cols, rows = island.Rows;
        var level = new int[cols * rows];
        for (int k = 0; k < level.Length; k++)
            level[k] = has[k] ? island.High[k] + island.Climb[k] : int.MinValue;
        var done = new bool[cols * rows];
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                int at = y * cols + x, here = level[at];
                if (here == int.MinValue)
                    continue;
                Sides(x, y, here);
                if (done[at])
                    continue;
                int right = x + 1, down = y + 1;
                while (right < cols && !done[y * cols + right] && level[y * cols + right] == here)
                    right++;
                bool goes = true;
                while (goes && down < rows)
                {
                    for (int k = x; k < right && goes; k++)
                        goes = !done[down * cols + k] && level[down * cols + k] == here;
                    if (goes)
                        down++;
                }
                for (int j = y; j < down; j++)
                    Array.Fill(done, true, j * cols + x, right - x);
                float z = here + tall;
                slabs.Add(new Slab(Slab.Kind.Leaves, 256, new(x, y, z), new(x * T, y * T), new(right, y, z), new(right * T, y * T), new(right, down, z), new(right * T, down * T), new(x, down, z), new(x * T, down * T), top));
            }
        }

        int Level(int x, int y) => x < 0 || y < 0 || x >= cols || y >= rows ? int.MinValue : level[y * cols + x];

        void Sides(int x, int y, int here)
        {
            float z = here + tall, foot = island.High[y * cols + x], v = (z - foot) * T;
            if (Level(x, y + 1) < here)
                slabs.Add(new Slab(Slab.Kind.Wall, South, new(x, y + 1, z), new(x * T, 0f), new(x + 1, y + 1, z), new(x * T + T, 0f), new(x + 1, y + 1, foot), new(x * T + T, v), new(x, y + 1, foot), new(x * T, v), leaves));
            if (Level(x, y - 1) < here)
                slabs.Add(new Slab(Slab.Kind.Wall, North, new(x, y, z), new(x * T, 0f), new(x + 1, y, z), new(x * T + T, 0f), new(x + 1, y, foot), new(x * T + T, v), new(x, y, foot), new(x * T, v), leaves));
            if (Level(x - 1, y) < here)
                slabs.Add(new Slab(Slab.Kind.Wall, West, new(x, y, z), new(y * T, 0f), new(x, y + 1, z), new(y * T + T, 0f), new(x, y + 1, foot), new(y * T + T, v), new(x, y, foot), new(y * T, v), leaves));
            if (Level(x + 1, y) < here)
                slabs.Add(new Slab(Slab.Kind.Wall, East, new(x + 1, y, z), new(y * T, 0f), new(x + 1, y + 1, z), new(y * T + T, 0f), new(x + 1, y + 1, foot), new(y * T + T, v), new(x + 1, y, foot), new(y * T, v), leaves));
        }
    }
}
