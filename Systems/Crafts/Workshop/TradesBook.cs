using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The Book of Trades: an open book with a cloth tab for each trade. The left page tells how far your hands have come and
/// has a photo of the last thing they made; the right one keeps every cut, also those that are still closed, and your
/// pieces. Whatever is on a page can be taken to the table from there, and the pages turn like those of a real book.
/// </summary>
internal sealed partial class TradesBook : PaintedRoom
{
    // what can be touched: the tabs are 0 to 11, the lines of the first page 21 to 31, the cuts 40 to 63, the pieces 70 to 79
    internal const int Tab = 0, Row = 20, Cut = 40, Work = 70, Photo = 90, Table = 91, Before = 92, After = 93, Measure = 94, Close = 95;

    internal const int Home = 0, Kitchen = 11, Pages = 12, MostWorks = 10;

    /// <summary>The cue of a page that turns: a recording of the mod.</summary>
    internal const string PageCue = "juxxan.valleybuddies_page";

    private const double TurnMs = 460;

    /// <summary>The trade of each page. The first one is the index and the last one, the kitchen.</summary>
    private static readonly string[] Trades = { string.Empty, "shirt", "pants", "hat", "boots", "rug", "ring", "treat", "toy", "kite", "glass", CraftCooking.TradeKey };

    /// <summary>Where each player left the book open.</summary>
    private static readonly PerScreen<int> LastPage = new();

    private readonly Leaf?[] _leaves = new Leaf?[Pages];
    private int _page, _pageBefore = Nothing;
    private double _turnSince = -10000, _overSince;

    // ------------------------------------------------------------------ opening
    internal static void Open(int page = Nothing)
    {
        if (CraftsModule.Registry == null)
            return;
        Game1.activeClickableMenu = new TradesBook(Math.Clamp(page == Nothing ? LastPage.Value : page, 0, Pages - 1));
    }

    private TradesBook(int page)
    {
        _page = page;
        Arrange();
        if (Game1.options.SnappyMenus)
            Point(Tab + page);
        PlayPage(0f);
    }

    /// <summary>The sound of paper, a little higher or lower each time.</summary>
    private static void PlayPage(float pitch)
    {
        if (Game1.soundBank?.Exists(PageCue) == true && Game1.playSound(PageCue, out ICue sound))
            sound.Pitch = Math.Clamp(pitch + (float)(Game1.random.NextDouble() - 0.5) * 0.16f, -1f, 1f);
        else
            Game1.playSound("shwip");
    }

    // ------------------------------------------------------------------ what is written on each page
    /// <summary>What a page of the book has: numbers, words and pieces.</summary>
    private sealed class Leaf : IDisposable
    {
        internal int Number { get; init; }

        internal string Name { get; init; } = string.Empty;

        internal ICraftTrade? Trade { get; init; }

        internal int Made { get; init; }

        internal int Level { get; init; }

        internal int Masters { get; init; }

        /// <summary>How many of its cuts (or recipes) are open.</summary>
        internal int Open { get; init; }

        internal int CutCount { get; init; }

        internal CraftDesign? LastDesign { get; init; }

        internal ShowPiece? Last { get; init; }

        internal List<ShowPiece> Cuts { get; } = new();

        internal List<(ShowPiece Piece, CraftDesign Design)> Works { get; } = new();

        public void Dispose()
        {
            Last?.Dispose();
            foreach (ShowPiece cut in Cuts)
                cut.Dispose();
            foreach ((ShowPiece piece, _) in Works)
                piece.Dispose();
        }
    }

    /// <summary>A page is written the first time it is opened.</summary>
    private Leaf Of(int page) => _leaves[page] ??= Write(page);

    private static Leaf Write(int page)
    {
        Farmer me = Game1.player;
        CraftRegistry registry = CraftsModule.Registry!;
        if (page == Home)
        {
            return new Leaf
            {
                Number = page, Name = I18n.Get("crafts.book.title"), Made = Enumerable.Range(1, Pages - 1).Sum(i => CraftsModule.MadeByKey(me, Trades[i])),
                Masters = Enumerable.Range(1, Pages - 1).Sum(i => CraftsModule.Masterpieces(me, Trades[i])),
            };
        }

        string key = Trades[page], name = I18n.Get($"crafts.{key}.trade");
        int made = CraftsModule.MadeByKey(me, key), level = CraftsModule.LevelFor(made), masters = CraftsModule.Masterpieces(me, key);
        if (page == Kitchen || registry.FindTrade(key) is not { } trade)
            return new Leaf { Number = page, Name = name, Made = made, Level = level, Masters = masters, Open = CraftCooking.TypesAt(level), CutCount = CraftCooking.TypeCount };

        int cuts = trade is ICraftTwoWays two ? two.Cuts : trade.MoldCount;
        CraftDesign? last = CraftsModule.LastOf(me, trade);
        var leaf = new Leaf
        {
            Number = page, Name = name, Trade = trade, Made = made, Level = level, Masters = masters, Open = CraftsModule.MoldsAt(level, trade), CutCount = cuts, LastDesign = last,
            Last = ShowPiece.Of(trade, last ?? CraftDesign.Blank(0, trade.Width, trade.Height), 58, 48),
        };
        (_, int wide, int tall, _) = GridOf(key);
        for (int i = 0; i < cuts; i++)
            leaf.Cuts.Add(ShowPiece.Of(trade, CraftDesign.Blank(i, trade.Width, trade.Height), wide - 3, tall - 3));

        string mine = CraftRecord.Clean(me.Name);
        int most = key is "rug" or "shirt" ? 8 : MostWorks;
        foreach (CraftRecord record in registry.DesignsOf(trade).Where(record => record.Maker == mine))
        {
            if (leaf.Works.Count >= most)
                break;
            if (CraftDesign.TryDecode(record.Code, trade.MoldCount, trade.Width, trade.Height, out CraftDesign design))
                leaf.Works.Add((ShowPiece.Of(trade, design, 21, 21), design));
        }
        return leaf;
    }

    /// <summary>How the cuts of a trade are laid on the page: how many in a row, the room of each and how large they are seen.</summary>
    private static (int Columns, int Wide, int Tall, float Size) GridOf(string trade) => trade switch
    {
        "shirt" => (6, 20, 16, 0.75f),
        "pants" => (8, 15, 18, 1f),
        "hat" => (8, 15, 16, 0.75f),
        "rug" => (4, 29, 18, 0.5f),
        "glass" => (8, 15, 26, 0.75f),
        "boots" or "ring" => (6, 20, 18, 1f),
        CraftCooking.TradeKey => (8, 15, 16, 0.75f),
        _ => (5, 24, 18, 1f),
    };

    private const int RightMiddle = 229, LeftMiddle = 90, CutsTop = 31, WorksBottom = 138, RowTop = 31, RowTall = 10;

    /// <summary>How your pieces are laid under the cuts. When there are few of them, they are shown larger.</summary>
    private static (int Columns, int Wide, int Tall, int Top) WorksOf(Leaf leaf)
    {
        int top = CutsBottom(leaf) + 13, room = WorksBottom - top, count = leaf.Works.Count;
        if (count <= 3)
            return (Math.Max(1, count), 40, room, top);
        int columns = leaf.Trade?.Key is "rug" or "shirt" ? 4 : 5;
        return count <= columns ? (count, 120 / columns, Math.Min(room, 34), top + Math.Max(0, room - 34) / 3) : (columns, 120 / columns, room / 2, top);
    }

    private static int CutsBottom(Leaf leaf)
    {
        (int columns, _, int tall, _) = GridOf(Trades[leaf.Number]);
        return CutsTop + (leaf.CutCount + columns - 1) / columns * tall;
    }

    // ------------------------------------------------------------------ where everything is
    protected override void Tell(List<int> things)
    {
        things.Add(Close);
        for (int i = 0; i < Pages; i++)
            things.Add(Tab + i);
        if (_page > Home)
            things.Add(Before);
        if (_page < Pages - 1)
            things.Add(After);
        if (_page == Home)
        {
            for (int i = 1; i < Pages; i++)
                things.Add(Row + i);
            return;
        }
        Leaf leaf = Of(_page);
        things.Add(Photo);
        things.Add(Measure);
        for (int i = 0; i < leaf.CutCount; i++)
            things.Add(Cut + i);
        for (int i = 0; i < leaf.Works.Count; i++)
            things.Add(Work + i);
        things.Add(Table);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        >= Tab and < Tab + Pages => Box(297, 17 + (id - Tab) * 12, 21, 12),
        > Row and < Row + Pages => Box(168, RowTop + (id - Row - 1) * RowTall, 122, RowTall),
        >= Cut and < Cut + 24 => CutBox(id - Cut),
        >= Work and < Work + MostWorks => WorkBox(id - Work),
        Photo => Box(44, 49, 92, 62),
        Table => Box(182, 139, 94, 20),
        Before => Box(26, 147, 13, 13),
        After => Box(280, 147, 13, 13),
        Measure => Box(40, 121, 100, 12),
        Close => new Rectangle(width - 16 * Px, Math.Max(0, Top) + Px, 14 * Px, 13 * Px),
        _ => Rectangle.Empty,
    };

    private Rectangle CutBox(int number)
    {
        (int columns, int wide, int tall, _) = GridOf(Trades[_page]);
        return Box(RightMiddle - columns * wide / 2 + number % columns * wide, CutsTop + number / columns * tall, wide, tall);
    }

    private Rectangle WorkBox(int number) => WorkBox(Of(_page), number);

    private Rectangle WorkBox(Leaf leaf, int number)
    {
        (int columns, int wide, int tall, int top) = WorksOf(leaf);
        int count = leaf.Works.Count, row = number / columns, inRow = Math.Min(columns, count - row * columns);
        return Box(RightMiddle - inRow * wide / 2 + number % columns * wide, top + row * tall, wide, tall);
    }

    // ------------------------------------------------------------------ turning the pages
    /// <summary>How far the page that is turning has gone, from 0 to 1. It is 1 when none is.</summary>
    private float Turning => _pageBefore == Nothing ? 1f : (float)Math.Clamp((Age - _turnSince) / TurnMs, 0, 1);

    private void TurnTo(int page)
    {
        page = Math.Clamp(page, 0, Pages - 1);
        if (page == _page || IsLeaving)
            return;
        int over = Over;
        (_pageBefore, _page, _turnSince) = (_page, page, Age);
        PlayPage(page > _pageBefore ? 0.06f : -0.06f);
        Connect();
        // the hand stays on what it had, if the new page has something there
        if (over is not (>= Tab and < Tab + Pages) && !IsThere(over))
            over = Game1.options.SnappyMenus ? Tab + page : Nothing;
        Over = over;
        _overSince = Age;
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (_pageBefore != Nothing && Turning >= 1f)
        {
            _pageBefore = Nothing;
            if (!Game1.options.SnappyMenus && Mouse.X >= 0)
                Point(IsLeaving ? Nothing : At(Mouse.X, Mouse.Y));
        }
    }

    // ------------------------------------------------------------------ touching
    protected override void Point(int over)
    {
        if (over == Over)
            return;
        Over = over;
        _overSince = Age;
        if (over != Nothing)
            Game1.playSound("smallSelect");
    }

    protected override void Do(int id)
    {
        switch (id)
        {
            case Close:
                GoBack();
                return;
            case >= Tab and < Tab + Pages:
                if (id - Tab == _page)
                    No(id);
                TurnTo(id - Tab);
                return;
            case > Row and < Row + Pages:
                TurnTo(id - Row);
                return;
            case Before:
                TurnTo(_page - 1);
                return;
            case After:
                TurnTo(_page + 1);
                return;
        }

        Leaf leaf = Of(_page);
        switch (id)
        {
            case Table:
                ToTheTable(id, leaf);
                return;
            case Photo when leaf.LastDesign != null || leaf.Number == Kitchen:
                ToTheTable(id, leaf, leaf.LastDesign);
                return;
            case >= Cut and < Cut + 24 when id - Cut < leaf.Open:
                ToTheTable(id, leaf, null, id - Cut);
                return;
            case >= Work and < Work + MostWorks when id - Work < leaf.Works.Count:
                ToTheTable(id, leaf, leaf.Works[id - Work].Design);
                return;
            default:
                No(id);
                return;
        }
    }

    /// <summary>The book is closed and its trade begins, with a cut or a design already laid on the table.</summary>
    private void ToTheTable(int id, Leaf leaf, CraftDesign? design = null, int cut = Nothing)
    {
        if (IsLeaving)
            return;
        Game1.playSound("bigSelect");
        Burst(BoxOf(id).Center.ToVector2(), CloudBit.Sparkle, 7, 13f);
        Leave(() =>
        {
            if (leaf.Trade is { } trade)
                WorkTable.Open(trade, design, cut);
            else
                KitchenRoom.Open(cut + 1);
            if (ReferenceEquals(Game1.activeClickableMenu, this))
                exitThisMenuNoSound();
        });
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (!IsLeaving && Age - _turnSince > 120)
            TurnTo(_page + (direction > 0 ? -1 : 1));
    }

    public override void receiveKeyPress(Keys key)
    {
        if (!IsLeaving && !IsFromPad(key) && key is Keys.Tab or Keys.PageDown or Keys.PageUp)
        {
            bool isBack = key == Keys.PageUp || (key == Keys.Tab && (Game1.input.GetKeyboardState().IsKeyDown(Keys.LeftShift) || Game1.input.GetKeyboardState().IsKeyDown(Keys.RightShift)));
            TurnTo(_page + (isBack ? -1 : 1));
            return;
        }
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons button)
    {
        if (IsLeaving)
            return;
        if (button is Buttons.LeftShoulder or Buttons.LeftTrigger)
            TurnTo(_page - 1);
        else if (button is Buttons.RightShoulder or Buttons.RightTrigger)
            TurnTo(_page + 1);
        else
            base.receiveGamePadButton(button);
    }

    protected override void GoBack()
    {
        if (IsLeaving)
            return;
        PlayPage(-0.3f);
        Leave();
    }

    protected override void Finish()
    {
        LastPage.Value = _page;
        foreach (Leaf? leaf in _leaves)
            leaf?.Dispose();
    }
}
