using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// The sheet of paper with rolled ends at the foot of the painted rooms: one line in dark ink and another, paler, under it.
/// It is as wide as its words ask for, and its grain is repeated, never stretched.
/// </summary>
internal sealed class PaperSign
{
    private static readonly Rectangle Piece = new(20, 52, 36, 24);
    internal static readonly Color Ink = new(86, 44, 28), Pale = new(136, 88, 56);
    private const int Edge = 7, Middle = 12;

    private readonly Dictionary<(string, int, int), CloudText> _texts = new();

    /// <summary>What it covered the last time, in UI pixels.</summary>
    internal Rectangle Area { get; private set; }

    internal void Forget() => _texts.Clear();

    private CloudText TextOf(string text, int widest, int px)
    {
        if (!_texts.TryGetValue((text, widest, px), out CloudText? words))
        {
            if (_texts.Count > 80)
                _texts.Clear();
            _texts[(text, widest, px)] = words = CloudText.InRoom(text, widest, px);
        }
        return words;
    }

    /// <summary>A distance between words, that grows with them in a large window.</summary>
    private static float Air(float pixels, int px) => pixels * Math.Max(1f, px / 4f);

    private const int StripTop = 7, StripBottom = 8;

    /// <summary>How tall the strip of a single line is, in squares of the room.</summary>
    internal const int StripRows = StripTop + StripBottom;

    /// <summary>
    /// The same paper with a single line: what a thing is and, beside it and paler, what can be done with it. When both do not
    /// fit in the window they take turns, and a text that is too long on its own gets the whole sheet.
    /// </summary>
    /// <param name="age">How long these words have been there, in milliseconds.</param>
    internal void DrawStrip(SpriteBatch b, int px, int width, int height, string first, string second, double age)
    {
        int widest = width - 2 * (Edge + 5) * px, never = 100000;
        float between = Air(26f, px);
        CloudText title = TextOf(first, never, px), more = TextOf(second, never, px);
        bool both = second.Length > 0 && title.Width + between + more.Width <= widest;
        if (Math.Max(title.Width, more.Width) > widest)
        {
            Draw(b, px, width, height, 6 * px, first, second);
            return;
        }

        float words = both ? title.Width + between + more.Width : Math.Max(title.Width, second.Length > 0 ? more.Width : 0f);
        int inside = (int)(words + Air(26f, px)), wide = inside + 2 * Edge * px, tall = StripRows * px, x = (width - wide) / 2, y = height - tall - Math.Max(2, px / 2);
        Area = new Rectangle(x, y, wide, tall);
        Texture2D bits = WardrobeModule.Art(FittingMenu.BitsAsset);
        b.Draw(Game1.staminaRect, new Rectangle(x + 3 * px, y + 4 * px, wide - 6 * px, tall - 4 * px), Color.Black * 0.22f);
        for (int from = x + (Edge - 1) * px, until = x + wide - (Edge - 1) * px; from < until; from += Middle * px)
        {
            int part = Math.Min(Middle * px, until - from);
            Slice(from, part, Piece.X + 12, Math.Max(1, part / px));
        }
        Slice(x, Edge * px, Piece.X, Edge);
        Slice(x + wide - Edge * px, Edge * px, Piece.Right - Edge, Edge);

        float middle = y + tall / 2f;
        if (both)
        {
            float left = width / 2f - words / 2f;
            title.Draw(b, new Vector2(left + title.Width / 2f, middle), Ink);
            more.Draw(b, new Vector2(left + words - more.Width / 2f, middle), Pale);
            return;
        }
        if (second.Length == 0)
        {
            title.Draw(b, new Vector2(width / 2f, middle), Ink);
            return;
        }

        // first what it is, then what it does, and again
        const double titleMs = 1500, moreMs = 3600, changeMs = 160;
        double t = age % (titleMs + moreMs);
        bool isTitle = t < titleMs;
        double since = isTitle ? t : t - titleMs, left2 = (isTitle ? titleMs : moreMs) - since;
        float strength = (float)Math.Clamp(Math.Min(isTitle && age < titleMs ? 1 : since / changeMs, left2 / changeMs), 0, 1);
        (isTitle ? title : more).Draw(b, new Vector2(width / 2f, middle), (isTitle ? Ink : Pale) * strength);

        void Slice(int at, int part, int source, int columns)
        {
            b.Draw(bits, new Rectangle(at, y, part, StripTop * px), new Rectangle(source, Piece.Y, columns, StripTop), Color.White);
            b.Draw(bits, new Rectangle(at, y + StripTop * px, part, StripBottom * px), new Rectangle(source, Piece.Bottom - StripBottom, columns, StripBottom), Color.White);
        }
    }

    /// <summary>The same paper as large as it is told, for a note of several lines: its middle is repeated both ways.</summary>
    internal static void DrawCard(SpriteBatch b, int px, Rectangle area)
    {
        Texture2D bits = WardrobeModule.Art(FittingMenu.BitsAsset);
        int body = Piece.Height - StripTop - StripBottom;
        b.Draw(Game1.staminaRect, new Rectangle(area.X + 3 * px, area.Y + 5 * px, area.Width - 6 * px, area.Height - 5 * px), Color.Black * 0.22f);
        for (int from = area.X + (Edge - 1) * px, until = area.Right - (Edge - 1) * px; from < until; from += Middle * px)
        {
            int part = Math.Min(Middle * px, until - from);
            Column(from, part, Piece.X + 12, Math.Max(1, part / px));
        }
        Column(area.X, Edge * px, Piece.X, Edge);
        Column(area.Right - Edge * px, Edge * px, Piece.Right - Edge, Edge);

        void Column(int at, int part, int source, int columns)
        {
            b.Draw(bits, new Rectangle(at, area.Y, part, StripTop * px), new Rectangle(source, Piece.Y, columns, StripTop), Color.White);
            for (int from = area.Y + StripTop * px, until = area.Bottom - StripBottom * px; from < until; from += body * px)
            {
                int rows = Math.Min(body * px, until - from);
                b.Draw(bits, new Rectangle(at, from, part, rows), new Rectangle(source, Piece.Y + StripTop, columns, Math.Max(1, rows / px)), Color.White);
            }
            b.Draw(bits, new Rectangle(at, area.Bottom - StripBottom * px, part, StripBottom * px), new Rectangle(source, Piece.Bottom - StripBottom, columns, StripBottom), Color.White);
        }
    }

    /// <param name="px">The side of a square of the room, in UI pixels.</param>
    /// <param name="aside">What has to be left free at each side of the window.</param>
    internal void Draw(SpriteBatch b, int px, int width, int height, int aside, string first, string second)
    {
        Texture2D bits = WardrobeModule.Art(FittingMenu.BitsAsset);
        int widest = Math.Min(width - 2 * aside - 28 * px - 16, (int)Air(860f, px));
        CloudText title = TextOf(first, widest, px), more = TextOf(second, widest, px);
        float gap = Air(11f, px), words = title.Height + (second.Length > 0 ? gap + more.Height : 0f);
        int size = Math.Max(px, (int)MathF.Ceiling((words + Air(26f, px)) / Piece.Height)), inside = (int)(MathF.Max(title.Width, second.Length > 0 ? more.Width : 0f) + Air(22f, px));
        int wide = inside + 2 * Edge * size, tall = Piece.Height * size, x = (width - wide) / 2, y = height - tall - Math.Max(6, px);
        Area = new Rectangle(x, y, wide, tall);

        b.Draw(Game1.staminaRect, new Rectangle(x + 3 * size, y + 5 * size, wide - 6 * size, tall - 5 * size), Color.Black * 0.22f);
        for (int from = x + (Edge - 1) * size, until = x + wide - (Edge - 1) * size; from < until; from += Middle * size)
        {
            int part = Math.Min(Middle * size, until - from);
            b.Draw(bits, new Rectangle(from, y, part, tall), new Rectangle(Piece.X + 12, Piece.Y, Math.Max(1, part / size), Piece.Height), Color.White);
        }
        b.Draw(bits, new Rectangle(x, y, Edge * size, tall), new Rectangle(Piece.X, Piece.Y, Edge, Piece.Height), Color.White);
        b.Draw(bits, new Rectangle(x + wide - Edge * size, y, Edge * size, tall), new Rectangle(Piece.Right - Edge, Piece.Y, Edge, Piece.Height), Color.White);

        float top = y + size + (tall - 2f * size - words) / 2f;
        title.Draw(b, new Vector2(width / 2f, top + title.Height / 2f), Ink);
        if (second.Length > 0)
            more.Draw(b, new Vector2(width / 2f, top + title.Height + gap + more.Height / 2f), Pale);
    }
}
