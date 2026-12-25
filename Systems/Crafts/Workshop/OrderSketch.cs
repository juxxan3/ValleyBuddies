using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What somebody wants, as they would draw it with crayons: an outline that trembles, a few lines inside and a color that
/// goes a little over the edge. It is drawn before the eyes, stroke by stroke, in the order a hand would do it.
/// </summary>
internal sealed class OrderSketch : IDisposable
{
    /// <summary>How long a hand takes to draw it.</summary>
    internal const double DrawMs = 2300;

    /// <summary>When the outline is done and the lines inside begin, and when the color does.</summary>
    private const float LinesFrom = 0.30f, ColorFrom = 0.40f;

    private const int StrokeWide = 4;

    private static readonly Color Pencil = new(84, 50, 54), PaleLine = new(168, 156, 190);

    private readonly Color[] _whole, _seen, _hands;
    private readonly int[] _turns;
    private readonly float[] _when;
    private readonly Texture2D _paper;
    private int _done;

    private OrderSketch(int side, Color[] whole, Color[] hands, List<(float When, int At)> strokes)
    {
        Side = side;
        _whole = whole;
        _hands = hands;
        _seen = new Color[whole.Length];
        strokes.Sort(static (a, b) => a.When.CompareTo(b.When));
        _turns = strokes.ConvertAll(static stroke => stroke.At).ToArray();
        _when = strokes.ConvertAll(static stroke => stroke.When).ToArray();
        _paper = CraftRegistry.ToTexture(_seen, side, side);
    }

    /// <summary>Its paper is a square of this many squares of the painting.</summary>
    internal int Side { get; }

    /// <summary>Where the tip of the crayon is, in squares from the corner, and which crayon it is.</summary>
    internal Vector2 Tip { get; private set; }

    internal Color Crayon { get; private set; } = Pencil;

    internal bool IsDone => _done >= _turns.Length;

    /// <summary>The hand goes on until this moment, from 0 (the paper is blank) to 1 (it is finished).</summary>
    internal void Go(float until)
    {
        int before = _done;
        while (_done < _turns.Length && _when[_done] <= until)
        {
            int at = _turns[_done++];
            _seen[at] = _whole[at];
        }
        if (_done == before)
            return;
        int last = _turns[_done - 1];
        Tip = new Vector2(last % Side + 0.5f, last / Side + 0.5f);
        Crayon = _hands[last];
        _paper.SetData(_seen);
    }

    internal void Draw(SpriteBatch b, Vector2 corner, float px, float strength = 1f)
        => b.Draw(_paper, corner, null, Color.White * strength, 0f, Vector2.Zero, px, SpriteEffects.None, 1f);

    public void Dispose() => _paper.Dispose();

    // ------------------------------------------------------------------ what is drawn
    /// <summary>The piece it is drawn from: where there is something and how light it is.</summary>
    private sealed class Model
    {
        private readonly bool[] _filled;
        private readonly float[] _light;

        internal Model(Color[] pixels, int wide, int tall)
        {
            (Wide, Tall) = (wide, tall);
            _filled = new bool[pixels.Length];
            _light = new float[pixels.Length];
            int left = wide, top = tall, right = 0, bottom = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A < 100)
                    continue;
                _filled[i] = true;
                _light[i] = Bench.LightOf(pixels[i]);
                (left, top, right, bottom) = (Math.Min(left, i % wide), Math.Min(top, i / wide), Math.Max(right, i % wide + 1), Math.Max(bottom, i / wide + 1));
            }
            Content = right > left ? new Rectangle(left, top, right - left, bottom - top) : new Rectangle(0, 0, wide, tall);
        }

        internal int Wide { get; }

        internal int Tall { get; }

        internal Rectangle Content { get; }

        private bool Has(int x, int y) => x >= 0 && y >= 0 && x < Wide && y < Tall && _filled[y * Wide + x];

        /// <summary>A square with something on every side: the edges are drawn apart.</summary>
        private bool IsDeep(int x, int y) => Has(x, y) && Has(x - 1, y) && Has(x + 1, y) && Has(x, y - 1) && Has(x, y + 1);

        /// <summary>How much of it there is at a point, softened, so that its squares become curves.</summary>
        internal float AmountAt(Vector2 at)
        {
            float u = at.X - 0.5f, v = at.Y - 0.5f;
            int x = (int)MathF.Floor(u), y = (int)MathF.Floor(v);
            float a = u - x, c = v - y;
            return ((Has(x, y) ? 1f - a : 0f) + (Has(x + 1, y) ? a : 0f)) * (1f - c) + ((Has(x, y + 1) ? 1f - a : 0f) + (Has(x + 1, y + 1) ? a : 0f)) * c;
        }

        internal float LightAt(Vector2 at)
        {
            int x = Math.Clamp((int)at.X, 0, Wide - 1), y = Math.Clamp((int)at.Y, 0, Tall - 1);
            return _filled[y * Wide + x] ? _light[y * Wide + x] : 0.6f;
        }

        /// <summary>How different the light is between two points, if both are well inside.</summary>
        internal float Step(Vector2 a, Vector2 b)
        {
            int ax = (int)MathF.Floor(a.X), ay = (int)MathF.Floor(a.Y), bx = (int)MathF.Floor(b.X), by = (int)MathF.Floor(b.Y);
            return (ax != bx || ay != by) && IsDeep(ax, ay) && IsDeep(bx, by) ? MathF.Abs(_light[ay * Wide + ax] - _light[by * Wide + bx]) : 0f;
        }
    }

    /// <param name="cut">The cut that is drawn, whichever way it is worked.</param>
    /// <param name="side">How many squares each side of the drawing has.</param>
    internal static OrderSketch Of(Order order, ICraftTrade trade, int cut, int side)
    {
        int margin = side >= 48 ? 4 : 2, strokesAcross = 2 * side / StrokeWide + 1;
        Model model = ModelOf(trade, cut, side - 2 * margin);
        Rectangle content = model.Content;
        bool isLarge = side >= 48, isDark = Array.IndexOf(order.Tones, OrderTone.Black) >= 0;
        float size = (side - 2 * margin) / (float)Math.Max(content.Width, content.Height), sway = side / 64f, seed = order.Look * 0.7f + 1f, half = side / 2f, softly = isLarge ? 0.13f : 0.19f;
        var center = new Vector2(content.X + content.Width / 2f, content.Y + content.Height / 2f);

        // where the hand is on the model: it trembles
        Vector2 From(float x, float y)
        {
            float dx = (MathF.Sin(y * 0.31f / sway + seed) * 0.8f + MathF.Sin(y * 0.11f / sway + seed * 1.7f) * 0.9f) * sway, dy = (MathF.Sin(x * 0.27f / sway + seed * 0.6f) * 0.8f + MathF.Sin(x * 0.13f / sway + seed * 2.3f) * 0.8f) * sway;
            return new Vector2((x + 0.5f + dx - half) / size + center.X, (y + 0.5f + dy - half) / size + center.Y);
        }

        var isIn = new bool[side * side];
        for (int i = 0; i < isIn.Length; i++)
            isIn[i] = model.AmountAt(From(i % side, i / side)) >= 0.5f;
        bool In(int x, int y) => x >= 0 && y >= 0 && x < side && y < side && isIn[y * side + x];
        bool Near(int x, int y, bool wanted) => In(x - 1, y) == wanted || In(x + 1, y) == wanted || In(x, y - 1) == wanted || In(x, y + 1) == wanted;

        Color[] whole = new Color[side * side], hands = new Color[side * side];
        var strokes = new List<(float When, int At)>(side * side);
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                int at = y * side + x, dice = Hash(x, y) % 100;

                // the color: leaning strokes that do not quite cover the paper, harder where the model is dark
                Color under = Color.Transparent, crayon = Color.Transparent;
                float when = 0f;
                Vector2 beside = From(x - 1.4f * sway, y - 0.7f * sway);
                if (model.AmountAt(beside) >= 0.28f)
                {
                    int lean = x + y + (int)MathF.Round(MathF.Sin((x - y) * 0.12f / sway + seed) * 1.2f), stroke = lean / StrokeWide;
                    float press = 0.66f + 0.30f * (1f - model.LightAt(beside)) + (Hash(stroke, (x - y + 2 * side) / 9) % 100 - 50) * 0.002f;
                    press *= (lean % StrokeWide == StrokeWide - 1 ? 0.52f : 1f) * (dice < 9 ? 0.3f : dice < 26 ? 0.72f : 1f) * (order.Tones.Length == 0 ? 0.45f : 1f);
                    crayon = CrayonAt(order, x, y, side, seed);
                    under = crayon * Math.Clamp(press, 0f, 0.96f);
                    float along = Math.Clamp((x - y + side) / (2f * side), 0f, 1f);
                    when = ColorFrom + (1f - ColorFrom) * (stroke + ((stroke & 1) == 0 ? along : 1f - along)) / strokesAcross;
                }

                // the lines go on top of it: the outline and, inside, wherever the light changes at once
                bool isRim = In(x, y) ? Near(x, y, wanted: false) : isLarge && Near(x, y, wanted: true);
                float line = isRim ? dice < 12 ? 0.45f : dice < 30 ? 0.75f : 0.96f : 0f;
                if (!isRim && In(x, y) && Math.Max(model.Step(From(x, y), From(x + 1, y)), model.Step(From(x, y), From(x, y + 1))) > softly)
                    line = dice < 20 ? 0.4f : 0.72f;
                if (line <= 0f)
                {
                    if (under.A == 0)
                        continue;
                    (whole[at], hands[at]) = (under, crayon);
                    strokes.Add((when, at));
                    continue;
                }

                Color pen = !isRim && isDark ? PaleLine : Pencil, ink = pen * line;
                float left = 1f - line;
                whole[at] = new Color((int)(under.R * left + ink.R), (int)(under.G * left + ink.G), (int)(under.B * left + ink.B), (int)(under.A * left + ink.A));
                hands[at] = pen;
                // the outline goes around, from the top
                float around = MathF.Atan2(x + 0.5f - half, half - y - 0.5f) / MathF.Tau;
                strokes.Add((isRim ? LinesFrom * (around - MathF.Floor(around)) : LinesFrom + (ColorFrom - LinesFrom) * y / side, at));
            }
        }
        return new OrderSketch(side, whole, hands, strokes);
    }

    /// <summary>The crayon that goes over this place: one, two that share the drawing, or a whole box of them.</summary>
    private static Color CrayonAt(Order order, int x, int y, int side, float seed)
    {
        if (order.Tones.Length == 0)
            return OrderTones.Crayon(OrderTone.Any);
        if (order.Tones[0] == OrderTone.Many)
            return OrderTones.Crayon(OrderTone.Many, (int)MathF.Floor((x + y * 0.55f + MathF.Sin(y * 0.2f + seed) * side * 0.03f) / (side * 1.4f / 7f)));
        if (order.Tones.Length == 1)
            return OrderTones.Crayon(order.Tones[0]);
        bool isFirst = x - side / 2f + (y - side / 2f) * 0.45f + MathF.Sin(y * 0.3f + seed) * side * 0.03f < 0f;
        return OrderTones.Crayon(order.Tones[isFirst ? 0 : 1]);
    }

    /// <summary>The piece without any paint, as it would be when finished.</summary>
    private static Model ModelOf(ICraftTrade trade, int cut, int most)
    {
        if (trade.Key == "rug")
            return RugModel(hasBorder: most > 40);
        CraftDesign blank = CraftDesign.Blank(cut, trade.Width, trade.Height);
        if (FlatGarment.Lay(new Bench(trade, blank, 1), most, most) is { } flat)
            return new Model(flat.Pixels, flat.Wide, flat.Tall);
        Color[] all = trade.BuildPixels(blank, out int across, out _);
        Rectangle view = trade.PreviewViews[0];
        var pixels = new Color[view.Width * view.Height];
        for (int y = 0; y < view.Height; y++)
            Array.Copy(all, (view.Y + y) * across + view.X, pixels, y * view.Width, view.Width);
        return new Model(pixels, view.Width, view.Height);
    }

    /// <summary>A rug without paint is a plain rectangle, but nobody draws it like that: it has fringes, something in the middle and, if there is room, a border.</summary>
    private static Model RugModel(bool hasBorder)
    {
        const int fringe = 4, wide = 48 + 2 * fringe, tall = 32, border = 5;
        Color light = new(236, 236, 236), deep = new(120, 120, 120);
        var pixels = new Color[wide * tall];
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                bool isFringe = x < fringe || x >= wide - fringe;
                if (isFringe && y % 8 is not (3 or 4))
                    continue;
                int inside = Math.Min(Math.Min(x - fringe, wide - fringe - 1 - x), Math.Min(y, tall - 1 - y));
                bool isDiamond = Math.Abs(x + 0.5f - wide / 2f) / 14f + Math.Abs(y + 0.5f - tall / 2f) / 8f < 1f;
                pixels[y * wide + x] = isFringe || hasBorder && inside < border || isDiamond ? light : deep;
            }
        }
        return new Model(pixels, wide, tall);
    }

    private static int Hash(int x, int y)
    {
        unchecked
        {
            uint n = (uint)(x * 374761393 + y * 668265263 + 1274126177);
            n = (n ^ (n >> 13)) * 1274126177u;
            return (int)((n ^ (n >> 16)) & 0xFFFF);
        }
    }
}
