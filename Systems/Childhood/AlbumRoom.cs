using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// The family album, open on the table. Every little one has a ribbon; every day lived with them has a drawing, a date and a few
/// words, and the empty pages tell what can still be done together.
/// </summary>
internal sealed class AlbumRoom : PaintedRoom
{
    private const int Back = 10, Next = 11, FirstTab = 30;
    private static readonly Color Ink = new(84, 58, 52), Soft = new(140, 108, 92);
    private static readonly Color[] Ribbons = { new(214, 86, 96), new(86, 142, 206), new(236, 176, 70), new(110, 172, 104), new(176, 116, 196), new(226, 132, 84), new(96, 176, 180) };

    /// <param name="Moment">Null for the page with their name.</param>
    private sealed record Page(string? Moment, bool IsLived);

    private readonly List<AlbumBook> _books;
    private readonly Texture2D _table;
    private readonly List<Page> _pages = new();
    private int _book, _spread, _way = 1;
    private double _turnedAt = -10000;

    internal AlbumRoom(string? openAt = null)
    {
        _books = AlbumBook.Of(Game1.player).Take(Ribbons.Length).ToList();
        _table = WardrobeModule.Art("assets/evening/album.png");
        _book = Math.Max(0, _books.FindIndex(book => book.Id == openAt));
        Fill();
        Arrange();
        Game1.playSound("shwip");
    }

    internal static bool HasSomething => AlbumBook.Of(Game1.player).Count > 0;

    private AlbumBook? Book => _books.Count > 0 ? _books[_book] : null;

    private int Spreads => (_pages.Count + 1) / 2;

    private void Fill()
    {
        _pages.Clear();
        _spread = 0;
        if (Book is not { } book)
            return;
        _pages.Add(new Page(null, true));
        _pages.AddRange(ChildAlbum.Moments.Where(book.Album.Has).OrderBy(book.Album.DayOf).Select(static moment => new Page(moment, true)));
        _pages.AddRange(book.ToCome().Take(6).Select(static moment => new Page(moment, false)));
    }

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        for (int i = 0; i < _books.Count && _books.Count > 1; i++)
            things.Add(FirstTab + i);
        if (_spread > 0)
            things.Add(Back);
        if (_spread < Spreads - 1)
            things.Add(Next);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        Back => Box(18, 24, 26, 134),
        Next => Box(276, 24, 26, 134),
        _ => Box(30 + (id - FirstTab) * TabStep, id - FirstTab == _book ? 1 : 5, TabStep - 3, 16)
    };

    private int TabStep => Math.Min(52, 262 / Math.Max(1, _books.Count));

    protected override int Natural => _spread < Spreads - 1 ? Next : _spread > 0 ? Back : base.Natural;

    protected override void Do(int id)
    {
        if (id >= FirstTab)
        {
            if (id - FirstTab == _book)
                return;
            _way = id - FirstTab > _book ? 1 : -1;
            _book = id - FirstTab;
            Fill();
        }
        else
        {
            _way = id == Next ? 1 : -1;
            _spread = Math.Clamp(_spread + _way, 0, Math.Max(0, Spreads - 1));
        }
        _turnedAt = Age;
        Game1.playSound("shwip");
        Arrange();
    }

    protected override void GoBack()
    {
        Game1.playSound("bigDeSelect");
        Leave();
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (direction < 0 && _spread < Spreads - 1)
            Do(Next);
        else if (direction > 0 && _spread > 0)
            Do(Back);
    }

    // ------------------------------------------------------------------ drawing
    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), new Color(28, 18, 26));
        b.Draw(_table, Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        for (int i = 0; i < _books.Count && _books.Count > 1; i++)
            DrawTab(b, i);
        float shown = (float)Math.Clamp((Age - _turnedAt - 90) / 260, 0, 1);
        if (Book is { } book)
        {
            for (int side = 0; side < 2; side++)
            {
                if (_spread * 2 + side < _pages.Count)
                    DrawLeaf(b, book, _pages[_spread * 2 + side], side == 0 ? 92f : 228f, shown, side);
            }
        }
        else
        {
            Words(I18n.Get("child.album.empty"), 104).Draw(b, Spot(92f, 84f), Ink);
        }
        DrawTurning(b);
        DrawArrow(b, Back, -1, _spread > 0);
        DrawArrow(b, Next, 1, _spread < Spreads - 1);
        DrawSparks(b);
        DrawDark(b);
        if (!IsLeaving)
            drawMouse(b, false, Over is Back or Next or >= FirstTab ? DevicePieces.GrabCursor : -1);
    }

    private void DrawTab(SpriteBatch b, int i)
    {
        Rectangle box = BoxOf(FirstTab + i);
        bool isOpen = i == _book;
        Color tone = Ribbons[i % Ribbons.Length];
        if (Over == FirstTab + i)
            box.Y -= Px;
        b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + Px, box.Width, box.Height), Color.Black * 0.22f);
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, box.Width, box.Height), isOpen ? tone : Color.Lerp(tone, new Color(70, 44, 52), 0.35f));
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, box.Width, Px), Color.White * 0.4f);
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, Px, box.Height), Color.White * 0.18f);
        string name = _books[i].Name;
        while (name.Length > 3 && Words(name, 200).Width > (TabStep - 7) * Px)
            name = name[..^1];
        Words(name, 200).Draw(b, new Vector2(box.Center.X, box.Y + 8f * Px), Color.White);
    }

    private void DrawLeaf(SpriteBatch b, AlbumBook book, Page page, float middle, float shown, int side)
    {
        Color ink = Ink * shown, soft = Soft * shown;
        if (page.Moment is not { } moment)
        {
            DrawFirst(b, book, middle, shown);
            return;
        }
        float turn = (Hash(moment.Length * 7 + side * 3, _spread) % 100 / 100f - 0.5f) * 0.09f;
        Vector2 photo = Spot(middle, 58f);
        string what = book.Album.WhatOf(moment);
        string drawing = moment switch { ChildAlbum.Word => Crayons.Piece(what) != null && what is not ("mom" or "dad") ? what : what is "mom" or "dad" ? what : "album", ChildAlbum.Story or ChildAlbum.Drawing => Crayons.Piece(what) != null ? what : "album", ChildAlbum.House => "home", _ => moment };
        if (page.IsLived)
        {
            var paper = new Rectangle((int)photo.X - 34 * Px, (int)photo.Y - 27 * Px, 68 * Px, 54 * Px);
            Bend(b, photo, turn, 1f, photo);
            b.Draw(Game1.staminaRect, new Rectangle(paper.X + Px, paper.Y + 2 * Px, paper.Width, paper.Height), Color.Black * (0.2f * shown));
            b.Draw(Game1.staminaRect, paper, new Color(255, 253, 246) * shown);
            Crayons.Draw(b, drawing, photo, 2f * Px, 0f, shown);
            b.Draw(Game1.staminaRect, new Rectangle((int)photo.X - 9 * Px, paper.Y - 3 * Px, 18 * Px, 7 * Px), Ribbons[(moment.Length + side) % Ribbons.Length] * (0.72f * shown));
            Unbend(b);
        }
        else
        {
            Crayons.Draw(b, drawing, photo, 2f * Px, 0f, shown * 0.2f);
        }
        object tokens = new { childName = book.Name, word = what.Length > 0 && moment == ChildAlbum.Word ? WordRoom.NameOf(what) : string.Empty, what = moment is ChildAlbum.Story or ChildAlbum.Drawing && what.Length > 0 ? I18n.Get("child.keep." + what) : string.Empty };
        Words(I18n.Get($"child.album.{moment}.title", tokens), 118).Draw(b, Spot(middle, 95f), page.IsLived ? ink : soft);
        if (page.IsLived)
            Words(FamilyLife.DateOf(book.Album.DayOf(moment)), 118).Draw(b, Spot(middle, 106f), soft);
        Words(I18n.Get($"child.album.{moment}.{(page.IsLived ? "text" : "hint")}", tokens), 114).Draw(b, Spot(middle, page.IsLived ? 131f : 122f), page.IsLived ? ink : soft);
    }

    /// <summary>Who this part is about, and how many days they have filled.</summary>
    private void DrawFirst(SpriteBatch b, AlbumBook book, float middle, float shown)
    {
        Vector2 feet = Spot(middle, 96f);
        var frame = new Rectangle((int)feet.X - 30 * Px, (int)feet.Y - 68 * Px, 60 * Px, 74 * Px);
        b.Draw(Game1.staminaRect, new Rectangle(frame.X + Px, frame.Y + 2 * Px, frame.Width, frame.Height), Color.Black * (0.2f * shown));
        b.Draw(Game1.staminaRect, frame, new Color(196, 140, 78) * shown);
        frame.Inflate(-3 * Px, -3 * Px);
        b.Draw(Game1.staminaRect, frame, new Color(214, 236, 244) * shown);
        b.Draw(Game1.staminaRect, new Rectangle(frame.X, frame.Bottom - 12 * Px, frame.Width, 12 * Px), new Color(168, 208, 132) * shown);
        if (book.Kid is { } kid)
            kid.Look.Draw(b, feet - new Vector2(0f, 4f * Px), 2, 0, 2f * Px, shown, Age, layer: 1f);
        else if (FamilyLife.NpcOf(book.Grown!) is { } grown)
            DrawNeighbor(b, grown, null, feet - new Vector2(0f, 2f * Px), 2, 0, shown);
        DrawLarge(b, book.Name, Spot(middle, 114f), 4f, 116, 14, Color.Lerp(Color.Transparent, Ink, shown), Color.Transparent);
        Words(I18n.Get("child.album.count", new { childName = book.Name, many = book.Album.Count }), 112).Draw(b, Spot(middle, 134f), Soft * shown);
    }

    /// <summary>The leaf that goes from one side to the other.</summary>
    private void DrawTurning(SpriteBatch b)
    {
        float t = (float)((Age - _turnedAt) / 300);
        if (t is < 0f or >= 1f)
            return;
        float along = MathF.Cos(t * MathF.PI) * _way, wide = 130f * Math.Abs(along);
        float left = along > 0f ? 160f : 160f - wide;
        b.Draw(Game1.staminaRect, new Rectangle((int)Spot(left, 0f).X, (int)Spot(0f, 20f).Y, (int)(wide * Px), 142 * Px), Color.Lerp(new Color(250, 242, 222), new Color(206, 184, 150), 1f - Math.Abs(along)));
    }

    private void DrawArrow(SpriteBatch b, int id, int way, bool isThere)
    {
        if (!isThere)
            return;
        float nod = Over == id ? MathF.Sin((float)Age / 160f) * 1.5f : 0f;
        Vector2 at = Spot((way < 0 ? 30f : 290f) + nod * way, 156f);
        b.Draw(Game1.mouseCursors, at, way < 0 ? new Rectangle(352, 495, 12, 11) : new Rectangle(365, 495, 12, 11), Color.White * (Over == id ? 1f : 0.75f), 0f, new Vector2(6f, 5.5f), Px, SpriteEffects.None, 1f);
    }
}
