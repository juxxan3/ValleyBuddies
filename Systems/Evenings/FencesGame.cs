using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// A field with twenty plots and no fences. Each turn one puts up a piece; whoever closes a plot plants it and plays again.
/// The ones who think ahead do not put the third side of a plot if they can help it.
/// </summary>
internal sealed class FencesGame : TableGame
{
    private const int Columns = 5, Rows = 4, Cell = 28, First = 100, Across = (Rows + 1) * Columns, Lines = Across + Rows * (Columns + 1);
    private const float FieldX = BoardX + 4f, FieldY = BoardY + 10f;

    private static readonly Rectangle Post = new(104, 0, 6, 12), Rail = new(110, 0, 24, 9), Side = new(134, 0, 5, 24);
    private static readonly Color Soil = new(116, 74, 46), SoilDark = new(92, 56, 36);

    private readonly int[] _line = new int[Lines], _plot = new int[Columns * Rows];
    private readonly double[] _lineAt = new double[Lines], _plotAt = new double[Columns * Rows];
    private readonly string[] _crops;

    internal FencesGame(NPC who) : base(who, "fences")
    {
        _crops = Game1.season switch
        {
            Season.Spring => new[] { "(O)24", "(O)400" },
            Season.Summer => new[] { "(O)254", "(O)258" },
            Season.Fall => new[] { "(O)276", "(O)398" },
            _ => new[] { "(O)414", "(O)416" }
        };
        Begin(first: true);
    }

    protected override string TokenOf(int who) => _crops?[who] ?? "(O)24";

    protected override int Score(int who) => _plot.Count(owner => owner == who);

    protected override void Deal()
    {
        Array.Fill(_line, -1);
        Array.Fill(_plot, -1);
    }

    protected override void Offer(List<int> things)
    {
        for (int i = 0; i < Lines; i++)
        {
            if (_line[i] < 0)
                things.Add(First + i);
        }
    }

    /// <summary>Lying pieces and standing ones are touched in boxes that do not step on each other.</summary>
    protected override Rectangle PieceBox(int id)
    {
        int line = id - First;
        if (line < Across)
            return Box((int)FieldX + line % Columns * Cell + 5, (int)FieldY + line / Columns * Cell - 6, Cell - 10, 13);
        line -= Across;
        return Box((int)FieldX + line % (Columns + 1) * Cell - 6, (int)FieldY + line / (Columns + 1) * Cell + 7, 13, Cell - 14);
    }

    /// <summary>The four sides of a plot.</summary>
    private static int[] SidesOf(int plot)
    {
        int x = plot % Columns, y = plot / Columns;
        return new[] { y * Columns + x, (y + 1) * Columns + x, Across + y * (Columns + 1) + x, Across + y * (Columns + 1) + x + 1 };
    }

    protected override void Touch(int id) => PutUp(id - First);

    private void PutUp(int line)
    {
        if (_line[line] >= 0)
            return;
        (_line[line], _lineAt[line]) = (Turn, Age);
        Game1.playSound("woodyStep");
        Wait();
        int closed = 0;
        for (int plot = 0; plot < _plot.Length; plot++)
        {
            if (_plot[plot] >= 0 || !Array.TrueForAll(SidesOf(plot), side => _line[side] >= 0))
                continue;
            (_plot[plot], _plotAt[plot]) = (Turn, Age);
            Burst(MiddleOf(plot), CloudBit.Star, 3, 12f);
            closed++;
        }
        if (closed == 0)
        {
            Pass();
            return;
        }
        Game1.playSound("dirtyHit");
        Game1.playSound("harvest");
        if (Array.TrueForAll(_plot, static owner => owner >= 0))
        {
            EndGame();
            return;
        }
        Remark(Turn == You ? "yours" : "closed", Turn == You ? CloudIcons.Special : CloudIcons.Happy);
        if (Turn == They)
            Think();
        Connect();
    }

    protected override void PlayTheirs()
    {
        (int deep, float slips) = FruitRow.MindOf(Who.Name);
        List<int> free = Enumerable.Range(0, Lines).Where(line => _line[line] < 0).ToList();
        bool isAwake = Dice.NextDouble() >= slips;
        if (isAwake)
        {
            foreach (int line in free)
            {
                if (Closes(line))
                {
                    PutUp(line);
                    return;
                }
            }
        }
        // the ones who look ahead count what each piece gives away; the others only see whether it gives something
        List<(int Line, int Gift)> gifts = free.Select(line => (line, deep >= 4 ? GiftOf(line) : Math.Min(1, GiftOf(line)))).ToList();
        int least = isAwake ? gifts.Min(static gift => gift.Gift) : int.MaxValue;
        PutUp(Any(gifts.Where(gift => gift.Gift <= least).Select(static gift => gift.Line).ToList()));
    }

    private bool Closes(int line)
    {
        for (int plot = 0; plot < _plot.Length; plot++)
        {
            int[] sides = SidesOf(plot);
            if (_plot[plot] < 0 && Array.IndexOf(sides, line) >= 0 && sides.Count(side => _line[side] < 0) == 1)
                return true;
        }
        return false;
    }

    /// <summary>How many plots the other one could close in a row after this piece.</summary>
    private int GiftOf(int line)
    {
        bool[] up = Array.ConvertAll(_line, static owner => owner >= 0);
        up[line] = true;
        int gift = 0;
        for (bool goesOn = true; goesOn;)
        {
            goesOn = false;
            for (int plot = 0; plot < _plot.Length; plot++)
            {
                int[] sides = SidesOf(plot);
                if (sides.Count(side => !up[side]) != 1)
                    continue;
                up[Array.Find(sides, side => !up[side])] = true;
                gift++;
                goesOn = true;
            }
        }
        return gift;
    }

    private Vector2 MiddleOf(int plot) => Spot(FieldX + plot % Columns * Cell + Cell / 2f, FieldY + plot / Columns * Cell + Cell / 2f);

    protected override void DrawGame(SpriteBatch b)
    {
        DrawTray(b, new Color(104, 156, 72));
        for (int i = 0; i < 46; i++)
            Fill(b, BoardX + 3f + i * 37 % 142, BoardY + 3f + i * 53 % 122, 2f, 1f, i % 3 == 0 ? new Color(136, 186, 92) : new Color(82, 130, 60));
        for (int plot = 0; plot < _plot.Length; plot++)
        {
            if (_plot[plot] < 0)
                continue;
            float x = FieldX + plot % Columns * Cell, y = FieldY + plot / Columns * Cell, open = Ease((float)Math.Clamp((Age - _plotAt[plot]) / 260, 0, 1));
            Fill(b, x + 2f, y + 2f, Cell - 4f, Cell - 4f, Soil);
            for (int furrow = 0; furrow < 4; furrow++)
                Fill(b, x + 3f, y + 6f + furrow * 6f, Cell - 6f, 1f, SoilDark);
            DrawToken(b, _plot[plot], MiddleOf(plot) - new Vector2(0f, MathF.Sin(open * MathF.PI) * 5f * Px), Math.Max(0.1f, open));
        }
        // from the back to the front, so that each piece covers what is behind it
        for (int y = 0; y <= Rows; y++)
        {
            for (int x = 0; x < Columns; x++)
                DrawLine(b, y * Columns + x, Rail, FieldX + x * Cell + Cell / 2f, FieldY + y * Cell - 2f);
            for (int x = 0; x <= Columns; x++)
                DrawPiece(b, Post, Spot(FieldX + x * Cell, FieldY + y * Cell - 3f));
            for (int x = 0; x <= Columns && y < Rows; x++)
                DrawLine(b, Across + y * (Columns + 1) + x, Side, FieldX + x * Cell, FieldY + y * Cell + Cell / 2f - 1f);
        }
    }

    private void DrawLine(SpriteBatch b, int line, Rectangle piece, float x, float y)
    {
        if (_line[line] >= 0)
        {
            float drop = Math.Max(0f, 1f - (float)(Age - _lineAt[line]) / 140f) * 7f;
            DrawPiece(b, piece, Spot(x, y - drop));
        }
        else if (Turn == You && Winner < 0 && Over == First + line)
        {
            DrawPiece(b, piece, Spot(x, y), tint: Gold * 0.75f);
        }
        else
        {
            bool isLying = piece.Width > piece.Height;
            Color trace = new Color(226, 244, 178) * (Turn == You ? 0.62f : 0.34f);
            for (int k = -1; k <= 1; k++)
                Fill(b, x + (isLying ? k * 7f - 2f : -1f), y + (isLying ? 3f : k * 7f - 1f), isLying ? 4f : 2f, isLying ? 2f : 4f, trace);
        }
    }
}
