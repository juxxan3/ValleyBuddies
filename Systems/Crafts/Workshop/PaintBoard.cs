using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>What the hand mirror repeats: nothing, the other side, above and below, or the four corners.</summary>
internal enum Twins { None, Sides, UpDown, Corners }

/// <summary>
/// The piece on the table as something that is painted: brushes of several sizes, lines, boxes and circles, floods, stamps,
/// patterns of two or three dyes, the whole drawing moved with the hand, a mirror, and as many steps back as one may want.
/// It knows nothing of the screen.
/// </summary>
internal sealed class PaintBoard
{
    private const int MostSteps = 80;

    /// <summary>The whole piece at one moment: the cut, the dyes and the paint.</summary>
    private sealed record Moment(int Mold, Color[] Dyes, byte[] Cells);

    private readonly ICraftTrade _trade;
    private readonly List<Moment> _past = new(), _future = new();
    private readonly Stack<int> _open = new();
    private Moment? _before;

    internal PaintBoard(ICraftTrade trade)
    {
        _trade = trade;
        Design = CraftDesign.Blank(0, trade.Width, trade.Height);
        Mold = trade.GetMold(0);
    }

    internal CraftDesign Design { get; }

    /// <summary>The cut as the painter sees it: transparent is not cloth.</summary>
    internal Color[] Mold { get; private set; }

    internal Twins Twins { get; set; }

    /// <summary>It grows with every change, so whoever draws knows when to draw again.</summary>
    internal int Version { get; private set; }

    internal int Width => _trade.Width;

    internal int Height => _trade.Height;

    internal bool CanUndo => _past.Count > 0;

    internal bool CanRedo => _future.Count > 0;

    internal bool IsInside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    internal bool IsCloth(int x, int y) => IsInside(x, y) && Mold[y * Width + x].A != 0;

    internal byte DyeAt(int x, int y) => IsCloth(x, y) ? Design.Cells[y * Width + x] : (byte)0;

    /// <summary>Whether there is any paint on it.</summary>
    internal bool IsPainted => Array.Exists(Design.Cells, static cell => cell != 0);

    // ------------------------------------------------------------------ steps back and forward
    private Moment Take() => new(Design.Mold, (Color[])Design.Dyes.Clone(), (byte[])Design.Cells.Clone());

    private bool IsLike(Moment moment) => moment.Mold == Design.Mold && moment.Cells.AsSpan().SequenceEqual(Design.Cells) && moment.Dyes.AsSpan().SequenceEqual(Design.Dyes);

    /// <summary>The brush touches the cloth: whatever is done until <see cref="End"/> is one single step.</summary>
    internal void Begin() => _before ??= Take();

    /// <summary>The brush leaves the cloth. True if something changed.</summary>
    internal bool End()
    {
        if (_before is not { } before)
            return false;
        _before = null;
        if (IsLike(before))
            return false;
        if (_past.Count >= MostSteps)
            _past.RemoveAt(0);
        _past.Add(before);
        _future.Clear();
        return true;
    }

    internal bool Undo() => Travel(_past, _future);

    internal bool Redo() => Travel(_future, _past);

    private bool Travel(List<Moment> from, List<Moment> to)
    {
        End();
        if (from.Count == 0)
            return false;
        to.Add(Take());
        Moment moment = from[^1];
        from.RemoveAt(from.Count - 1);
        Lay(moment.Mold, moment.Dyes, moment.Cells);
        return true;
    }

    private void Lay(int mold, Color[] dyes, byte[] cells)
    {
        if (mold != Design.Mold)
        {
            Design.SetMold(mold);
            Mold = _trade.GetMold(mold);
        }
        Array.Copy(dyes, Design.Dyes, Design.Dyes.Length);
        for (int i = 0; i < Design.Cells.Length; i++)
            Design.Cells[i] = Mold[i].A == 0 ? (byte)0 : cells[i];
        Version++;
    }

    // ------------------------------------------------------------------ painting
    /// <summary>One cell and its twins. True if any of them changed.</summary>
    internal bool Put(int x, int y, byte dye)
    {
        bool changed = One(x, y, dye);
        if (Twins is Twins.Sides or Twins.Corners)
            changed |= One(Width - 1 - x, y, dye);
        if (Twins is Twins.UpDown or Twins.Corners)
            changed |= One(x, Height - 1 - y, dye);
        if (Twins == Twins.Corners)
            changed |= One(Width - 1 - x, Height - 1 - y, dye);
        return changed;
    }

    private bool One(int x, int y, byte dye)
    {
        if (!IsCloth(x, y) || Design.Cells[y * Width + x] == dye)
            return false;
        Design.Cells[y * Width + x] = dye;
        Version++;
        return true;
    }

    internal bool Put(List<Point> cells, byte dye)
    {
        bool changed = false;
        foreach (Point cell in cells)
            changed |= Put(cell.X, cell.Y, dye);
        return changed;
    }

    /// <summary>Fills the patch of one color around a cell, and that of its twins.</summary>
    internal bool Flood(int x, int y, byte dye)
    {
        bool changed = Pour(x, y, dye);
        if (Twins is Twins.Sides or Twins.Corners)
            changed |= Pour(Width - 1 - x, y, dye);
        if (Twins is Twins.UpDown or Twins.Corners)
            changed |= Pour(x, Height - 1 - y, dye);
        if (Twins == Twins.Corners)
            changed |= Pour(Width - 1 - x, Height - 1 - y, dye);
        return changed;
    }

    private bool Pour(int x, int y, byte dye)
    {
        if (!IsCloth(x, y))
            return false;
        byte[] cells = Design.Cells;
        byte from = cells[y * Width + x];
        if (from == dye)
            return false;
        _open.Clear();
        _open.Push(y * Width + x);
        while (_open.Count > 0)
        {
            int i = _open.Pop();
            if (Mold[i].A == 0 || cells[i] != from)
                continue;
            cells[i] = dye;
            int cx = i % Width;
            if (cx > 0) _open.Push(i - 1);
            if (cx < Width - 1) _open.Push(i + 1);
            if (i >= Width) _open.Push(i - Width);
            if (i < cells.Length - Width) _open.Push(i + Width);
        }
        Version++;
        return true;
    }

    /// <summary>The patch of one color around a cell: what the bucket would fill. Nothing is painted.</summary>
    internal void SameAround(List<Point> into, int x, int y)
    {
        if (!IsCloth(x, y))
            return;
        byte[] cells = Design.Cells;
        byte from = cells[y * Width + x];
        var seen = new bool[cells.Length];
        _open.Clear();
        _open.Push(y * Width + x);
        while (_open.Count > 0)
        {
            int i = _open.Pop();
            if (seen[i] || Mold[i].A == 0 || cells[i] != from)
                continue;
            seen[i] = true;
            int cx = i % Width;
            into.Add(new Point(cx, i / Width));
            if (cx > 0) _open.Push(i - 1);
            if (cx < Width - 1) _open.Push(i + 1);
            if (i >= Width) _open.Push(i - Width);
            if (i < cells.Length - Width) _open.Push(i + Width);
        }
    }

    /// <summary>Which cells of the piece a list of cells and its twins fall on.</summary>
    internal void Mark(List<Point> cells, bool[] into)
    {
        Array.Clear(into, 0, into.Length);
        foreach (Point cell in cells)
        {
            One(cell.X, cell.Y);
            if (Twins is Twins.Sides or Twins.Corners)
                One(Width - 1 - cell.X, cell.Y);
            if (Twins is Twins.UpDown or Twins.Corners)
                One(cell.X, Height - 1 - cell.Y);
            if (Twins == Twins.Corners)
                One(Width - 1 - cell.X, Height - 1 - cell.Y);
        }

        void One(int x, int y)
        {
            if (IsCloth(x, y))
                into[y * Width + x] = true;
        }
    }

    /// <summary>Covers a piece with a pattern of the bank in up to three dyes.</summary>
    internal static void Cover(CraftDesign design, Color[] mold, int pattern, byte first, byte second, byte third)
    {
        int w = design.Width, h = design.Height;
        for (int i = 0; i < design.Cells.Length; i++)
        {
            if (mold[i].A != 0)
                design.Cells[i] = CraftBank.Pattern(pattern, i % w, i / w, w, h) switch { 0 => first, 1 => second, _ => third };
        }
    }

    internal void Cover(int pattern, byte first, byte second, byte third)
    {
        Begin();
        Cover(Design, Mold, pattern, first, second, third);
        Version++;
        End();
    }

    /// <summary>Washes all the paint away. False if there was none.</summary>
    internal bool Wash()
    {
        Begin();
        Array.Clear(Design.Cells, 0, Design.Cells.Length);
        Version++;
        return End();
    }

    /// <summary>All the dyes at once, in one step.</summary>
    internal bool Soak(Color[] dyes)
    {
        Begin();
        Array.Copy(dyes, Design.Dyes, Design.Dyes.Length);
        Version++;
        return End();
    }

    /// <summary>The whole drawing pushed this far from where it was when the hand took it; what leaves by one side comes back by the other.</summary>
    internal void Push(int right, int down)
    {
        if (_before is not { } before)
            return;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x, sx = ((x - right) % Width + Width) % Width, sy = ((y - down) % Height + Height) % Height;
                Design.Cells[i] = Mold[i].A == 0 ? (byte)0 : before.Cells[sy * Width + sx];
            }
        }
        Version++;
    }

    // ------------------------------------------------------------------ the cut and the dyes
    internal void Cut(int mold)
    {
        Begin();
        Lay(mold, (Color[])Design.Dyes.Clone(), (byte[])Design.Cells.Clone());
        End();
    }

    /// <summary>Mixes one dye again: everything painted with it changes at once.</summary>
    internal bool Mix(byte dye, Color color)
    {
        color.A = 255;
        if (Design.Dyes[dye] == color)
            return false;
        Design.Dyes[dye] = color;
        Version++;
        return true;
    }

    /// <summary>Lays another design on the table, in one step: its cut (if it is known), its dyes and its paint.</summary>
    internal void Lay(CraftDesign other, int mold)
    {
        Begin();
        Lay(mold, other.Dyes, other.Cells);
        End();
    }

    // ------------------------------------------------------------------ shapes, as lists of cells
    /// <summary>The cells a brush of this size covers. Large brushes are round.</summary>
    internal static void Brush(List<Point> into, int x, int y, int size)
    {
        int from = -(size - 1) / 2, to = from + size - 1;
        for (int dy = from; dy <= to; dy++)
        {
            for (int dx = from; dx <= to; dx++)
            {
                bool isCorner = size >= 4 && (dx == from || dx == to) && (dy == from || dy == to);
                if (!isCorner)
                    into.Add(new Point(x + dx, y + dy));
            }
        }
    }

    internal static void Line(List<Point> into, Point a, Point b, int size)
    {
        int dx = Math.Abs(b.X - a.X), dy = -Math.Abs(b.Y - a.Y), sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1, error = dx + dy, x = a.X, y = a.Y;
        while (true)
        {
            Brush(into, x, y, size);
            if (x == b.X && y == b.Y)
                return;
            int twice = 2 * error;
            if (twice >= dy)
            {
                error += dy;
                x += sx;
            }
            if (twice <= dx)
            {
                error += dx;
                y += sy;
            }
        }
    }

    internal static void Box(List<Point> into, Point a, Point b, int size, bool isFull)
    {
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (isFull || x < x0 + size || x > x1 - size || y < y0 + size || y > y1 - size)
                    into.Add(new Point(x, y));
            }
        }
    }

    internal static void Circle(List<Point> into, Point a, Point b, int size, bool isFull)
    {
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        float cx = (x0 + x1) / 2f, cy = (y0 + y1) / 2f, rx = (x1 - x0 + 1) / 2f, ry = (y1 - y0 + 1) / 2f;
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (Within(x - cx, y - cy, rx, ry) && (isFull || !Within(x - cx, y - cy, rx - size, ry - size)))
                    into.Add(new Point(x, y));
            }
        }

        static bool Within(float dx, float dy, float rx, float ry) => rx > 0f && ry > 0f && dx * dx / (rx * rx) + dy * dy / (ry * ry) <= 1.02f;
    }

    /// <summary>A stamp around a cell, turned by quarters and enlarged.</summary>
    internal static void Stamp(List<Point> into, CraftBank.Stamp stamp, int x, int y, int quarters, int size)
    {
        bool isTurned = quarters % 2 == 1;
        int wide = isTurned ? stamp.Height : stamp.Width, tall = isTurned ? stamp.Width : stamp.Height, left = x - wide * size / 2, top = y - tall * size / 2;
        for (int v = 0; v < tall; v++)
        {
            for (int u = 0; u < wide; u++)
            {
                (int su, int sv) = (quarters % 4) switch
                {
                    1 => (v, stamp.Height - 1 - u),
                    2 => (stamp.Width - 1 - u, stamp.Height - 1 - v),
                    3 => (stamp.Width - 1 - v, u),
                    _ => (u, v),
                };
                if (!stamp.Cells[sv * stamp.Width + su])
                    continue;
                for (int j = 0; j < size; j++)
                {
                    for (int i = 0; i < size; i++)
                        into.Add(new Point(left + u * size + i, top + v * size + j));
                }
            }
        }
    }
}
