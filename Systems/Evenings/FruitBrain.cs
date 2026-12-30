using System;
using System.Collections.Generic;
using System.Numerics;
using Point = Microsoft.Xna.Framework.Point;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// Four in a row, on a board of seven columns and six rows, and somebody who thinks about it. The fruit of each one is a row of
/// bits: column by column, from the bottom up, with an empty bit over each column.
/// </summary>
internal sealed class FruitBrain
{
    internal const int Columns = 7, Rows = 6, Cells = Columns * Rows;
    private const int High = Rows + 1, Won = 100000;

    private static readonly int[] Order = { 3, 2, 4, 1, 5, 0, 6 };
    private static readonly ulong[] Fours = AllFours();

    /// <summary>What each one has: first you, and then them.</summary>
    private readonly ulong[] _has = new ulong[2];
    private readonly int[] _tall = new int[Columns];

    internal int Count { get; private set; }

    internal bool IsFull => Count >= Cells;

    internal bool CanDrop(int column) => column is >= 0 and < Columns && _tall[column] < Rows;

    /// <returns>The row where it stops, from the bottom.</returns>
    internal int Drop(int column, int who)
    {
        int row = _tall[column]++;
        _has[who] |= 1UL << (column * High + row);
        Count++;
        return row;
    }

    private void Take(int column, int who)
    {
        _has[who] &= ~(1UL << (column * High + --_tall[column]));
        Count--;
    }

    private static bool HasFour(ulong has)
    {
        foreach (int step in new[] { 1, High, High - 1, High + 1 })
        {
            ulong two = has & (has >> step);
            if ((two & (two >> (2 * step))) != 0)
                return true;
        }
        return false;
    }

    internal bool HasWon(int who) => HasFour(_has[who]);

    /// <summary>The four that won, as column and row.</summary>
    internal List<Point> Line(int who)
    {
        foreach (ulong four in Fours)
        {
            if ((_has[who] & four) != four)
                continue;
            var line = new List<Point>();
            for (int bit = 0; bit < 64; bit++)
            {
                if ((four >> bit & 1) != 0)
                    line.Add(new Point(bit / High, bit % High));
            }
            return line;
        }
        return new List<Point>();
    }

    /// <summary>Whether somebody would win right now by dropping there.</summary>
    internal bool Wins(int column, int who)
    {
        if (!CanDrop(column))
            return false;
        Drop(column, who);
        bool wins = HasWon(who);
        Take(column, who);
        return wins;
    }

    /// <param name="deep">How many moves ahead they look.</param>
    /// <param name="slips">How often they do not think at all, from 0 to 1.</param>
    internal int Choose(int who, int deep, float slips, Random dice)
    {
        // nobody misses the move that wins
        foreach (int column in Order)
        {
            if (Wins(column, who))
                return column;
        }
        if (dice.NextDouble() < slips)
        {
            for (int tries = 0; tries < 20; tries++)
            {
                int any = Order[dice.Next(Columns)];
                if (CanDrop(any))
                    return any;
            }
        }
        int best = -1, most = int.MinValue;
        foreach (int column in Order)
        {
            if (!CanDrop(column))
                continue;
            Drop(column, who);
            int worth = -Look(1 - who, deep - 1, -Won * 2, Won * 2) * 4 + dice.Next(4);
            Take(column, who);
            if (worth > most)
                (most, best) = (worth, column);
        }
        return best;
    }

    private int Look(int who, int deep, int least, int most)
    {
        if (HasWon(1 - who))
            return -Won - deep;
        if (IsFull)
            return 0;
        if (deep <= 0)
            return Worth(who);
        int best = -Won * 2;
        foreach (int column in Order)
        {
            if (!CanDrop(column))
                continue;
            Drop(column, who);
            int worth = -Look(1 - who, deep - 1, -most, -least);
            Take(column, who);
            best = Math.Max(best, worth);
            least = Math.Max(least, worth);
            if (least >= most)
                break;
        }
        return best;
    }

    private int Worth(int who)
    {
        ulong mine = _has[who], theirs = _has[1 - who];
        int worth = 0;
        foreach (ulong four in Fours)
        {
            int a = BitOperations.PopCount(mine & four), b = BitOperations.PopCount(theirs & four);
            if (b == 0)
                worth += a * a * a;
            else if (a == 0)
                worth -= b * b * b;
        }
        return worth;
    }

    private static ulong[] AllFours()
    {
        var all = new List<ulong>();
        foreach ((int dx, int dy) in new[] { (0, 1), (1, 0), (1, 1), (1, -1) })
        {
            for (int x = 0; x < Columns; x++)
            {
                for (int y = 0; y < Rows; y++)
                {
                    if (x + 3 * dx >= Columns || y + 3 * dy is < 0 or >= Rows)
                        continue;
                    ulong four = 0;
                    for (int i = 0; i < 4; i++)
                        four |= 1UL << ((x + i * dx) * High + y + i * dy);
                    all.Add(four);
                }
            }
        }
        return all.ToArray();
    }
}
