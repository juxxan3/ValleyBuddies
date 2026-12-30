using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// The notebook of whoever is going to tidy up. Each chest is there as it is, with a sticker for each group of things that
/// would go in it. A sticker can be moved to another chest, and a chest can be locked so nobody touches it; the plan changes
/// at once, and it is the one that they follow afterwards.
/// </summary>
internal sealed class TidyMenu : IClickableMenu
{
    private const int CellTall = 164, Around = 40, Top = 112, LeastBottom = 168, CellWide = 372, FewestWide = 1000, GoLeast = 240;
    private const int Big = 52, Small = 38, ChestSide = 88, LockSide = 40;
    private const int Nothing = -1, Go = 900, Close = 901, Before = 902, After = 903, Tab = 910, Lock = 1000, Stuck = 2000;
    private const double FlipMs = 260, OpenMs = 260;

    private static readonly Color Paper = new(255, 249, 229), PaperShade = new(236, 220, 184), PaperEdge = new(150, 104, 66), Line = new(208, 222, 226), Margin = new(240, 176, 168);

    /// <summary>A chest on the page.</summary>
    private sealed class Cell
    {
        internal TidyPlan.Spot Spot = null!;
        internal int Index = -1;                                    // in the plan; -1 when nobody touches it
        internal bool IsKept;
        internal string Name = string.Empty;
        internal int Filled, Leaving;
    }

    /// <summary>A group of things, on the chest where it goes.</summary>
    private sealed class Sticker
    {
        internal TidyKind Kind;
        internal int Cell, Many;
        internal bool IsPinned;
        internal Vector2 At, Goal;
        internal float Size, Swell;
        internal ParsedItemData Picture = null!;
    }

    private static Texture2D? _bits;

    private readonly NPC _who;
    private readonly Farmer _me;
    private readonly List<GameLocation> _places;
    private readonly List<Cell> _cells = new();
    private readonly List<Sticker> _stickers = new();

    private TidyPlan _plan = null!;
    private int _place, _scroll, _columns = 1, _rows = 1, _cellWide = CellWide, _bottom = LeastBottom, _over = Nothing;
    private int _things, _moves, _trips, _price, _messy, _lying;
    private double _openedAt, _flippedAt = -10000;
    private float _hop;
    private CloudNote? _note, _oldNote;
    private string _words = string.Empty;

    // the sticker in the hand
    private Sticker? _held;
    private bool _hasMoved, _isCarried;
    private Vector2 _grabbedAt, _heldAt;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    // ------------------------------------------------------------------ opening
    internal static void Open(NPC who, Farmer me)
    {
        if (!Context.IsWorldReady || Game1.eventUp || Game1.activeClickableMenu != null)
            return;
        var places = new List<GameLocation>();
        foreach (GameLocation place in TidyPlaces.Of(me))
        {
            if (place.IsActiveLocation() && TidyPlan.AllChests(place) > 0)
                places.Add(place);
        }
        if (places.Count == 0)
            return;
        if (places.Remove(me.currentLocation))
            places.Insert(0, me.currentLocation);
        Game1.activeClickableMenu = new TidyMenu(who, me, places);
    }

    private TidyMenu(NPC who, Farmer me, List<GameLocation> places)
    {
        _who = who;
        _me = me;
        _places = places;
        _openedAt = Now;
        Arrange();
        Read();
        Say(Thought());
        Game1.playSound("newRecipe");
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>v12.1.3 Always 1 on a computer. On a phone the notebook keeps one size on the glass, wherever the zoom of the map is.</summary>
    private static float Size => PhoneScreen.Size;

    /// <summary>The notebook is as large as it needs to be, and never larger than the window.</summary>
    private void Arrange()
    {
        (int w, int h) = PhoneScreen.View(Size);
        int most = 1;
        foreach (GameLocation place in _places)
            most = Math.Max(most, TidyPlan.AllChests(place));
        int room = Math.Min(1580, w - (_places.Count > 1 ? 176 : 72));
        _columns = Math.Clamp(Math.Min((int)Math.Ceiling(Math.Sqrt(most * 1.6)), (room - Around * 2) / 320), 1, 4);
        width = Math.Clamp(_columns * CellWide + Around * 2, Math.Min(FewestWide, room), room) / 4 * 4;
        _cellWide = (width - Around * 2) / _columns;
        int fit = Math.Max(1, (h - 88 - Top - _bottom) / CellTall);
        _rows = Math.Clamp((most + _columns - 1) / _columns, 1, fit);
        height = Top + _rows * CellTall + _bottom;
        xPositionOnScreen = (w - width) / 2 / 4 * 4;
        yPositionOnScreen = Math.Max(28, (h - height) / 2 + 12) / 4 * 4;
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        LetGo();
        _bottom = LeastBottom;
        _scroll = 0;
        Arrange();
        Read();
        Reset();
        _words = string.Empty;
        Say(Thought());
    }

    // ------------------------------------------------------------------ what is written on the page
    private void Read()
    {
        GameLocation place = _places[_place];
        List<Item> lying = TidyModule.ThingsOnGround(place);
        _lying = lying.Count;
        _plan = TidyPlan.Of(place, lying);
        _cells.Clear();
        for (int i = 0; i < _plan.Spots.Count; i++)
        {
            TidyPlan.Spot spot = _plan.Spots[i];
            _cells.Add(new Cell { Spot = spot, Index = i, Name = Capital(TidyWords.ChestName(_plan, i) ?? string.Empty), Filled = spot.Filled, Leaving = _plan.OutOfPlace(i).Count });
        }
        foreach (var (spot, isKept) in _plan.Apart)
            _cells.Add(new Cell { Spot = spot, IsKept = isKept, Name = I18n.Get(isKept ? "tidy.page.kept" : "tidy.page.fed"), Filled = spot.Filled });
        _cells.Sort(static (a, b) => a.Spot.Tile.Y != b.Spot.Tile.Y ? a.Spot.Tile.Y.CompareTo(b.Spot.Tile.Y) : a.Spot.Tile.X.CompareTo(b.Spot.Tile.X));
        for (int i = 0; i < _cells.Count; i++)
        {
            if (_cells[i].Name.Length == 0)
                _cells[i].Name = I18n.Get("tidy.page.number", new { number = i + 1 });
        }
        _scroll = Math.Clamp(_scroll, 0, MostScroll);

        var many = new int[TidyKinds.Count];
        foreach (TidyPlan.Spot spot in _plan.Spots)
        {
            foreach (Item thing in spot.Things)
                many[(int)TidySorter.KindOf(thing)]++;
        }
        var before = new List<Sticker>(_stickers);
        _stickers.Clear();
        for (int i = 0; i < _cells.Count; i++)
        {
            if (_cells[i].Index < 0)
                continue;
            List<TidyKind> said = TidyMarks.SaidFor(_cells[i].Spot.Chest), kinds = _plan.KindsOf(_cells[i].Index);
            foreach (TidyKind kind in said)
            {
                if (!kinds.Contains(kind))
                    kinds.Add(kind);
            }
            foreach (TidyKind kind in kinds)
            {
                // each one keeps its own sticker, or takes the one that has just been moved somewhere else
                Sticker? old = before.Find(one => one.Kind == kind && one.Cell == i) ?? before.Find(one => one.Kind == kind);
                if (old != null)
                    before.Remove(old);
                _stickers.Add(new Sticker
                {
                    Kind = kind, Cell = i, Many = many[(int)kind], IsPinned = said.Contains(kind), Picture = ItemRegistry.GetDataOrErrorItem(TidyWords.PictureOf(kind)),
                    At = old?.At ?? new Vector2(-1f), Swell = old?.Swell ?? 0f
                });
            }
        }
        Settle();
        foreach (Sticker sticker in _stickers)
        {
            if (sticker.At.X < 0f)
                sticker.At = sticker.Goal;
        }

        _things = _moves = _messy = 0;
        foreach (var (_, things, moves) in TidyTalk.Messy(_me))
        {
            _things += things;
            _moves += moves;
            _messy++;
        }
        int hands = TidyModule.HandsOf(_who, _me);
        _trips = (_moves + hands - 1) / hands;
        _price = TidyTalk.PriceInBook(_who, _me, _things);
        Connect();
    }

    /// <summary>What they would do here, or what the farmer can do when there is nothing to put in order.</summary>
    private string Thought()
    {
        var (moves, joins, scattered, _) = _plan.Mess();
        return moves + joins + scattered + _lying > 0 ? TidyWords.Plan(_plan, TidyModule.HandsOf(_who, _me), _lying) : I18n.Get("tidy.page.hint");
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    private void Say(string words)
    {
        if (words == _words)
            return;
        _words = words;
        _note?.Leave(Now);
        _oldNote = _note;
        _note = new CloudNote(_who, words, CloudMood.Sunny, Math.Max(220, GoBox.X - NoteLeft - 60));
        _hop = 1f;
        if (_note.Height + 24 <= _bottom)
            return;
        // so many words need a taller page
        _bottom = (_note.Height + 24) / 4 * 4 + 4;
        Arrange();
        Reset();
    }

    /// <summary>Everything goes at once to its place on the page.</summary>
    private void Reset()
    {
        _scroll = Math.Clamp(_scroll, 0, MostScroll);
        Settle();
        foreach (Sticker sticker in _stickers)
            sticker.At = sticker.Goal;
        Connect();
    }

    // ------------------------------------------------------------------ where everything is
    private int AllRows => (_cells.Count + _columns - 1) / _columns;

    private int MostScroll => Math.Max(0, AllRows - _rows);

    private Rectangle CellBox(int cell) => new(xPositionOnScreen + Around + cell % _columns * _cellWide, yPositionOnScreen + Top + (cell / _columns - _scroll) * CellTall, _cellWide - 12, CellTall - 12);

    private bool IsSeen(int cell) => cell / _columns >= _scroll && cell / _columns < _scroll + _rows;

    private Rectangle GoBox => new(xPositionOnScreen + width - Around - GoWide, yPositionOnScreen + height - 108, GoWide, 72);

    private int GoWide => Math.Max(GoLeast, (int)Game1.smallFont.MeasureString(GoText).X + 56);

    private string GoText => _price > 0 ? I18n.Get("tidy.deal.yes", new { price = _price }) : I18n.Get("tidy.page.go");

    private int NoteLeft => xPositionOnScreen + Around + 118;

    private Rectangle CloseBox => new(xPositionOnScreen + width - 36, yPositionOnScreen - 12, 48, 48);

    private Rectangle TabBox(int tab) => new(xPositionOnScreen + width - 4, yPositionOnScreen + 84 + tab * 76, 64, 68);

    private Rectangle LockBox(int cell) => CellBox(cell) is var box ? new Rectangle(box.Right - LockSide - 4, box.Y + 2, LockSide, LockSide) : Rectangle.Empty;

    private Rectangle ArrowBox(int step) => new(xPositionOnScreen + width - Around + 2, step < 0 ? yPositionOnScreen + Top + 4 : yPositionOnScreen + Top + _rows * CellTall - 60, 44, 48);

    private static Rectangle StickerBox(Sticker sticker) => new((int)(sticker.Goal.X - sticker.Size / 2f), (int)(sticker.Goal.Y - sticker.Size / 2f), (int)sticker.Size, (int)sticker.Size);

    private bool IsPinTouched(Sticker sticker, int x, int y) => sticker.IsPinned && StickerBox(sticker) is var box && new Rectangle(box.Right - 18, box.Y - 6, 24, 24).Contains(x, y);

    /// <summary>Gives each sticker its place on its chest.</summary>
    private void Settle()
    {
        var on = new int[_cells.Count];
        foreach (Sticker sticker in _stickers)
            on[sticker.Cell]++;
        var at = new int[_cells.Count];
        foreach (Sticker sticker in _stickers)
        {
            Rectangle box = CellBox(sticker.Cell);
            int room = box.Width - ChestSide - 14, side = on[sticker.Cell] > room / Big * 2 ? Small : Big, inRow = Math.Max(1, room / side), i = at[sticker.Cell]++;
            sticker.Size = side - 6;
            sticker.Goal = new Vector2(box.X + ChestSide + 8 + (i % inRow + 0.5f) * side, box.Y + 40 + (i / inRow + 0.5f) * side);
        }
    }

    private IEnumerable<(int Id, Rectangle Box)> Everything()
    {
        for (int i = 0; i < _stickers.Count; i++)
        {
            if (IsSeen(_stickers[i].Cell) && !ReferenceEquals(_stickers[i], _held))
                yield return (Stuck + i, StickerBox(_stickers[i]));
        }
        for (int i = 0; i < _cells.Count; i++)
        {
            if (IsSeen(i) && CanLock(_cells[i]))
                yield return (Lock + i, LockBox(i));
        }
        for (int i = 0; i < _places.Count && _places.Count > 1; i++)
            yield return (Tab + i, TabBox(i));
        if (MostScroll > 0)
        {
            yield return (Before, ArrowBox(-1));
            yield return (After, ArrowBox(1));
        }
        yield return (Go, GoBox);
        yield return (Close, CloseBox);
    }

    private static bool CanLock(Cell cell) => !cell.Spot.IsFridge && (cell.Index >= 0 || cell.IsKept);

    private void Connect()
    {
        const int near = ClickableComponent.SNAP_AUTOMATIC;
        allClickableComponents = new List<ClickableComponent>();
        foreach (var (id, box) in Everything())
            allClickableComponents.Add(new ClickableComponent(box, "tidy") { myID = id, leftNeighborID = near, rightNeighborID = near, upNeighborID = near, downNeighborID = near });
        if (currentlySnappedComponent != null)
            currentlySnappedComponent = getComponentWithID(currentlySnappedComponent.myID) ?? getComponentWithID(Go);
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(Go);
        snapCursorToCurrentSnappedComponent();
    }

    private int At(int x, int y)
    {
        foreach (var (id, box) in Everything())
        {
            if (box.Contains(x, y))
                return id;
        }
        return Nothing;
    }

    private int CellAt(int x, int y)
    {
        for (int i = 0; i < _cells.Count; i++)
        {
            if (IsSeen(i) && CellBox(i).Contains(x, y))
                return i;
        }
        return Nothing;
    }

    // ------------------------------------------------------------------ the life of the page
    public override void update(GameTime time)
    {
        base.update(time);
        float past = (float)time.ElapsedGameTime.TotalMilliseconds, near = 1f - MathF.Exp(-past * 0.013f);
        _hop *= MathF.Exp(-past * 0.0085f);
        if (_oldNote?.IsGone(Now) == true)
            _oldNote = null;
        for (int i = 0; i < _stickers.Count; i++)
        {
            Sticker sticker = _stickers[i];
            sticker.Swell += ((_over == Stuck + i && _held == null ? 1.14f : 1f) - sticker.Swell) * near;
            if (!ReferenceEquals(sticker, _held))
                sticker.At += (sticker.Goal - sticker.At) * near;
        }
        // whoever else is on the farm can take a chest away while the page is open
        foreach (Cell cell in _cells)
        {
            if (cell.Spot.IsThere(_plan.Place))
                continue;
            LetGo();
            Read();
            break;
        }
    }

    // ------------------------------------------------------------------ touching
    public override void performHoverAction(int x, int y)
    {
        (x, y) = (PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        base.performHoverAction(x, y);
        if (_isCarried)
            _heldAt = new Vector2(x, y);
        int over = At(x, y);
        if (over == _over)
            return;
        _over = over;
        if (over >= Stuck && _held == null)
            Game1.playSound("smallSelect");
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        (x, y) = (PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        if (_held != null)
        {
            _isCarried = false;
            Drop(x, y);
            return;
        }
        int at = At(x, y);
        if (at >= Stuck)
        {
            Sticker sticker = _stickers[at - Stuck];
            if (IsPinTouched(sticker, x, y))
            {
                Unpin(sticker);
                return;
            }
            _held = sticker;
            _hasMoved = _isCarried = false;
            _grabbedAt = _heldAt = new Vector2(x, y);
            Game1.playSound("pickUpItem");
        }
        else if (at >= Lock)
        {
            Turn(at - Lock);
        }
        else if (at >= Tab)
        {
            Flip(at - Tab);
        }
        else
        {
            switch (at)
            {
                case Go: Start(); break;
                case Close: exitThisMenu(); break;
                case Before: Scroll(-1); break;
                case After: Scroll(1); break;
            }
        }
    }

    public override void leftClickHeld(int x, int y)
    {
        if (_held == null || _isCarried)
            return;
        _heldAt = new Vector2(PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        _hasMoved |= Vector2.Distance(_heldAt, _grabbedAt) > 10f;
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (_held == null || _isCarried)
            return;
        // with a simple click it goes with the pointer until the next one
        if (!_hasMoved)
            _isCarried = true;
        else
            Drop(PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        (x, y) = (PhoneScreen.In(x, Size), PhoneScreen.In(y, Size));
        if (_held != null)
        {
            LetGo();
            return;
        }
        int at = At(x, y);
        if (at >= Stuck && _stickers[at - Stuck].IsPinned)
            Unpin(_stickers[at - Stuck]);
        else if (at >= Lock && at < Stuck)
            Turn(at - Lock);
        else
            exitThisMenu();
    }

    /// <summary>Nothing changes: it goes back to its chest.</summary>
    private void LetGo()
    {
        if (_held == null)
            return;
        _held.At = _heldAt;
        _held = null;
        _isCarried = false;
        Game1.playSound("smallSelect");
    }

    private void Drop(int x, int y)
    {
        Sticker held = _held!;
        int to = CellAt(x, y);
        held.At = new Vector2(x, y);
        _held = null;
        if (to < 0 || to == held.Cell)
        {
            Game1.playSound("smallSelect");
            return;
        }
        Cell cell = _cells[to];
        if (cell.Index < 0)
        {
            Refuse(I18n.Get(cell.IsKept ? "tidy.page.no.kept" : "tidy.page.no.fed"));
            return;
        }
        if (cell.Spot.IsFridge && !TidySorter.IsForTheKitchen(held.Kind))
        {
            Refuse(I18n.Get("tidy.page.no.fridge"));
            return;
        }
        foreach (Cell other in _cells)
        {
            List<TidyKind> said = TidyMarks.SaidFor(other.Spot.Chest);
            bool isHere = ReferenceEquals(other, cell);
            if (isHere == said.Contains(held.Kind))
                continue;
            if (isHere)
                said.Add(held.Kind);
            else
                said.Remove(held.Kind);
            TidyMarks.SetSaid(other.Spot.Chest, said);
        }
        string name = TidyWords.ChestName(_plan, cell.Index) ?? I18n.Get("tidy.chest.that");
        Read();
        Game1.playSound("dwop");
        Say(I18n.Get("tidy.page.moved", new { kind = TidyWords.Name(held.Kind), chest = name }));
    }

    private void Refuse(string words)
    {
        Game1.playSound("cancel");
        Say(words);
    }

    /// <summary>The farmer lets them choose the chest for a group again.</summary>
    private void Unpin(Sticker sticker)
    {
        List<TidyKind> said = TidyMarks.SaidFor(_cells[sticker.Cell].Spot.Chest);
        said.Remove(sticker.Kind);
        TidyMarks.SetSaid(_cells[sticker.Cell].Spot.Chest, said);
        Read();
        Game1.playSound("smallSelect");
        Say(I18n.Get("tidy.page.unpinned", new { kind = TidyWords.Name(sticker.Kind) }));
    }

    /// <summary>The padlock of a chest is closed or opened.</summary>
    private void Turn(int cell)
    {
        bool isKept = !_cells[cell].IsKept;
        TidyMarks.SetKept(_cells[cell].Spot.Chest, isKept);
        TidyShow.LookAgain();
        Read();
        Game1.playSound(isKept ? "doorClose" : "openChest");
        Say(I18n.Get(isKept ? "tidy.page.locked" : "tidy.page.unlocked"));
    }

    private void Flip(int place)
    {
        if (place == _place)
            return;
        LetGo();
        _place = place;
        _scroll = 0;
        _stickers.Clear();
        _flippedAt = Now;
        Read();
        Game1.playSound("shwip");
        Say(Thought());
    }

    private void Scroll(int step)
    {
        int to = Math.Clamp(_scroll + step, 0, MostScroll);
        if (to == _scroll)
            return;
        _scroll = to;
        Reset();
        Game1.playSound("shwip");
    }

    private void Start()
    {
        if (_things == 0)
        {
            Refuse(I18n.Get("tidy.page.nothing"));
            return;
        }
        exitThisMenuNoSound();
        TidyTalk.FromTheBook(_who, _me);
    }

    public override void receiveScrollWheelAction(int direction) => Scroll(direction > 0 ? -1 : 1);

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.None)
            return;
        bool isPad = Crafts.Workshop.PaintedRoom.IsFromPad(key);
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            if (isPad && !Game1.input.GetGamePadState().IsButtonDown(Buttons.B))
                return;
            if (_held != null)
                LetGo();
            else
                exitThisMenu();
            return;
        }
        if (Game1.options.SnappyMenus)
            base.receiveKeyPress(key);
        else if (key is Keys.Tab or Keys.PageDown && _places.Count > 1)
            Flip((_place + 1) % _places.Count);
        else if (key == Keys.PageUp && _places.Count > 1)
            Flip((_place + _places.Count - 1) % _places.Count);
        else if (key == Keys.Down || Game1.options.doesInputListContain(Game1.options.moveDownButton, key))
            Scroll(1);
        else if (key == Keys.Up || Game1.options.doesInputListContain(Game1.options.moveUpButton, key))
            Scroll(-1);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b is Buttons.LeftShoulder or Buttons.RightShoulder && _places.Count > 1)
            Flip((_place + (b == Buttons.RightShoulder ? 1 : _places.Count - 1)) % _places.Count);
        else if (b is Buttons.LeftTrigger or Buttons.RightTrigger)
            Scroll(b == Buttons.LeftTrigger ? -1 : 1);
        else
            base.receiveGamePadButton(b);
    }

    public override bool readyToClose() => _held == null;

    protected override void cleanupBeforeExit()
    {
        TidyShow.LookAgain();
        base.cleanupBeforeExit();
    }

    // ------------------------------------------------------------------ drawing
    public override void draw(SpriteBatch b)
    {
        double now = Now;
        float open = (float)Math.Clamp((now - _openedAt) / OpenMs, 0, 1);
        if (!Game1.options.showClearBackgrounds)
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * (0.55f * open));
        float phone = Size;
        PhoneScreen.Open(b, phone);

        for (int i = 0; i < _places.Count && _places.Count > 1; i++)
            DrawTab(b, i);
        DrawSheet(b);
        CompanionUiTheme.DrawEllipsisText(b, Game1.dialogueFont, I18n.Get("tidy.page.title", new { where = TidyPlaces.Where(_places[_place]) }),
            new Vector2(xPositionOnScreen + Around + 8, yPositionOnScreen + 46), width - Around * 2 - 60, Game1.textColor);
        for (int i = 0; i < _cells.Count; i++)
        {
            if (IsSeen(i))
                DrawCell(b, i);
        }
        foreach (Sticker sticker in _stickers)
        {
            if (IsSeen(sticker.Cell) && !ReferenceEquals(sticker, _held))
                DrawSticker(b, sticker, sticker.At, sticker.Swell, 1f);
        }
        if (MostScroll > 0)
        {
            DrawArrow(b, ArrowBox(-1), new Rectangle(421, 459, 11, 12), _scroll > 0, _over == Before);
            DrawArrow(b, ArrowBox(1), new Rectangle(421, 472, 11, 12), _scroll < MostScroll, _over == After);
        }

        // the page that has just been turned goes up
        float flip = (float)Math.Clamp((now - _flippedAt) / FlipMs, 0, 1);
        if (flip < 1f)
        {
            int left = (int)((height - _bottom - 40) * (1f - flip) * (1f - flip)) / 4 * 4;
            var page = new Rectangle(xPositionOnScreen + 4, yPositionOnScreen + 36, width - 8, left);
            b.Draw(Game1.staminaRect, page, Paper);
            b.Draw(Game1.staminaRect, new Rectangle(page.X, page.Bottom, page.Width, 8), PaperEdge);
            b.Draw(Game1.staminaRect, new Rectangle(page.X, page.Bottom + 8, page.Width, 12), Color.Black * 0.12f);
        }
        DrawRings(b);
        DrawBottom(b, now, open);
        b.Draw(Game1.mouseCursors, new Vector2(CloseBox.X, CloseBox.Y), new Rectangle(337, 494, 12, 12), Color.White, 0f, Vector2.Zero, _over == Close ? 4.3f : 4f, SpriteEffects.None, 1f);

        if (_held != null)
            DrawSticker(b, _held, _heldAt, 1.3f, 1f, isHeld: true);
        PhoneScreen.Close(b, phone);
        if (_held == null && TipFor(_over) is { Length: > 0 } tip)
            drawHoverText(b, Game1.parseText(tip, Game1.smallFont, 440), Game1.smallFont);
        drawMouse(b);
    }

    private void DrawSheet(SpriteBatch b)
    {
        int x = xPositionOnScreen, y = yPositionOnScreen;
        b.Draw(Game1.staminaRect, new Rectangle(x + 12, y + 20, width, height), Color.Black * 0.28f);
        // the pages that are still to come
        b.Draw(Game1.staminaRect, new Rectangle(x + 8, y + 8, width, height), PaperEdge);
        b.Draw(Game1.staminaRect, new Rectangle(x + 8, y + 12, width - 4, height - 8), PaperShade);
        b.Draw(Game1.staminaRect, new Rectangle(x, y, width, height), PaperEdge);
        b.Draw(Game1.staminaRect, new Rectangle(x + 4, y + 4, width - 8, height - 8), Paper);
        for (int line = y + 100; line < y + height - 20; line += 40)
            b.Draw(Game1.staminaRect, new Rectangle(x + 4, line, width - 8, 2), Line);
        b.Draw(Game1.staminaRect, new Rectangle(x + 28, y + 4, 4, height - 8), Margin);
    }

    private void DrawRings(SpriteBatch b)
    {
        int many = (width - 60) / 48, start = xPositionOnScreen + (width - many * 48) / 2 + 12;
        for (int i = 0; i < many; i++)
            b.Draw(Bits, new Vector2(start + i * 48, yPositionOnScreen - 16), RingArt, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
    }

    private void DrawTab(SpriteBatch b, int tab)
    {
        Rectangle box = TabBox(tab);
        bool isOpen = tab == _place;
        int out_ = isOpen ? 8 : _over == Tab + tab ? 4 : 0;
        Color color = TabColors[tab % TabColors.Length];
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y + 6, box.Width + out_, box.Height), Color.Black * 0.22f);
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, box.Width + out_, box.Height), Color.Lerp(color, Color.Black, 0.45f));
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y + 4, box.Width + out_ - 4, box.Height - 8), isOpen ? Color.Lerp(color, Color.White, 0.35f) : color);
        ParsedItemData picture = ItemRegistry.GetDataOrErrorItem(TidyPlaces.PictureOf(_places[tab]));
        Rectangle source = picture.GetSourceRect();
        float scale = 44f / Math.Max(source.Width, source.Height);
        b.Draw(picture.GetTexture(), new Vector2(box.X + 32 + out_, box.Center.Y), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), Math.Min(3f, scale), SpriteEffects.None, 1f);
    }

    private static readonly Color[] TabColors = { new(244, 180, 96), new(142, 200, 124), new(124, 178, 226), new(232, 140, 150), new(190, 158, 222), new(240, 214, 104) };

    private void DrawCell(SpriteBatch b, int i)
    {
        Cell cell = _cells[i];
        Rectangle box = CellBox(i);
        bool isAway = cell.Index < 0, isGoal = _held != null && box.Contains((int)_heldAt.X, (int)_heldAt.Y) && _held.Cell != i;
        Color fill = isGoal ? isAway ? new Color(250, 214, 204) : new Color(255, 238, 180) : isAway ? new Color(238, 230, 214) : new Color(255, 253, 244);
        b.Draw(Game1.staminaRect, new Rectangle(box.X + 4, box.Y + 6, box.Width, box.Height), Color.Black * 0.10f);
        b.Draw(Game1.staminaRect, box, isGoal ? new Color(224, 154, 60) : new Color(206, 180, 140));
        b.Draw(Game1.staminaRect, new Rectangle(box.X + 3, box.Y + 3, box.Width - 6, box.Height - 6), fill);

        // the chest as it is in the room; the fridge of the kitchen has no picture of its own
        float faded = isAway ? 0.55f : 1f;
        int left = box.X + 14, foot = box.Y + 118;
        if (ReferenceEquals(cell.Spot.Chest, _plan.Place.GetFridge()))
        {
            ParsedItemData fridge = ItemRegistry.GetDataOrErrorItem("(BC)216");
            b.Draw(fridge.GetTexture(), new Vector2(left, foot - 116), fridge.GetSourceRect(), Color.White * faded, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.9f);
        }
        else
        {
            cell.Spot.Chest.draw(b, left, foot - 64, faded, local: true);
        }
        float full = Math.Min(1f, cell.Filled / (float)Math.Max(1, cell.Spot.Room));
        CompanionUiTheme.DrawProgressBar(b, new Rectangle(box.X + 14, box.Bottom - 22, 64, 10), full, full > 0.95f ? CompanionUiTheme.MoraleRed : full > 0.75f ? CompanionUiTheme.MoraleAmber : CompanionUiTheme.MoraleGreen, new Color(214, 196, 160));

        bool canLock = CanLock(cell);
        float room = box.Width - ChestSide - 20 - (canLock ? LockSide : 0), size = Math.Clamp((room - 1f) / Math.Max(1f, Game1.smallFont.MeasureString(cell.Name).X), 0.76f, 1f);
        CompanionUiTheme.DrawEllipsisText(b, Game1.smallFont, cell.Name, new Vector2(box.X + ChestSide + 10, box.Y + 8 + (1f - size) * 16f), room, isAway ? CompanionUiTheme.MutedText : Game1.textColor, size);
        if (canLock)
        {
            bool isOver = _over == Lock + i;
            Rectangle at = LockBox(i), art = cell.IsKept ? ClosedArt : OpenArt;
            b.Draw(Bits, new Vector2(at.Center.X, at.Center.Y), art, Color.White * (cell.IsKept || isOver ? 1f : 0.5f), 0f, new Vector2(art.Width / 2, art.Height / 2), isOver ? 4f : 3f, SpriteEffects.None, 1f);
        }
    }

    private static void DrawSticker(SpriteBatch b, Sticker sticker, Vector2 at, float swell, float strength, bool isHeld = false)
    {
        if (swell <= 0.02f)
            return;
        int side = (int)(sticker.Size * swell) / 2 * 2;
        var box = new Rectangle((int)at.X - side / 2, (int)at.Y - side / 2, side, side);
        int lift = isHeld ? 14 : 3;
        b.Draw(Game1.staminaRect, new Rectangle(box.X + lift, box.Y + lift, side, side), Color.Black * (isHeld ? 0.18f : 0.14f));
        b.Draw(Game1.staminaRect, box, sticker.IsPinned ? new Color(214, 116, 96) : new Color(178, 146, 104));
        b.Draw(Game1.staminaRect, new Rectangle(box.X + 3, box.Y + 3, side - 6, side - 6), sticker.IsPinned ? new Color(255, 238, 214) : Color.White);
        Rectangle source = sticker.Picture.GetSourceRect();
        float scale = (side - 10f) / Math.Max(16, Math.Max(source.Width, source.Height));
        b.Draw(sticker.Picture.GetTexture(), new Vector2(box.Center.X, box.Center.Y), source, Color.White * strength, 0f, new Vector2(source.Width / 2f, source.Height / 2f), scale, SpriteEffects.None, 1f);
        if (sticker.IsPinned)
            b.Draw(Bits, new Vector2(box.Right - 14, box.Y - 8), PinArt, Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 1f);
    }

    private static void DrawArrow(SpriteBatch b, Rectangle box, Rectangle source, bool isThere, bool isOver) =>
        b.Draw(Game1.mouseCursors, new Vector2(box.X, box.Y), source, Color.White * (isThere ? 1f : 0.3f), 0f, Vector2.Zero, isThere && isOver ? 4.3f : 4f, SpriteEffects.None, 1f);

    /// <summary>Who has thought of it, what they say, how much there is to do, and the way to say yes.</summary>
    private void DrawBottom(SpriteBatch b, double now, float open)
    {
        SkyKind sky = SkyDisc.Over(Game1.currentLocation);
        var face = new Vector2(xPositionOnScreen + Around + 44, yPositionOnScreen + height - 80);
        float hop = (_note?.IsBeingSaid == true ? MathF.Abs(MathF.Sin((float)now * 0.0125f)) * 1.9f : 0f) + _hop * 4f;
        CloudMedallion.Draw(b, _who, CloudIcons.Happy, sky, SkyDisc.CloudsOf(sky), face, 1f, open, 1f, now, hop);
        Rectangle go = GoBox;
        float middle = yPositionOnScreen + height - _bottom / 2;
        _oldNote?.Draw(b, new Vector2(NoteLeft + _oldNote.Width / 2f, middle), null, now);
        if (_note != null && open >= 1f)
            _note.Draw(b, new Vector2(NoteLeft + _note.Width / 2f, middle), face + new Vector2(30f, 0f), now);

        bool isReady = _things > 0, isOver = _over == Go && isReady;
        string count = !isReady ? I18n.Get("tidy.page.tidy") : _moves == 0 ? I18n.Get("tidy.page.inner")
            : I18n.Get(_trips == 1 ? "tidy.page.count.one" : _messy > 1 ? "tidy.page.count.all" : "tidy.page.count", new { things = _moves, trips = _trips });
        Vector2 size = Game1.smallFont.MeasureString(count);
        float room = Math.Min(1f, (go.Width + 24f) / size.X);
        b.DrawString(Game1.smallFont, count, new Vector2(go.Right - size.X * room, go.Y - size.Y * room - 2f), Game1.textColor * 0.8f, 0f, Vector2.Zero, room, SpriteEffects.None, 1f);
        if (isOver)
            go.Inflate(4, 4);
        drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), go.X, go.Y, go.Width, go.Height, isReady ? Color.White : new Color(190, 180, 170), 4f, drawShadow: false);
        Vector2 words = Game1.smallFont.MeasureString(GoText);
        Utility.drawTextWithShadow(b, GoText, Game1.smallFont, new Vector2(go.Center.X - words.X / 2f, go.Center.Y - words.Y / 2f + 4f), Game1.textColor * (isReady ? 1f : 0.55f));
    }

    private string TipFor(int over)
    {
        if (over >= Stuck)
        {
            if (over - Stuck >= _stickers.Count)
                return string.Empty;
            Sticker sticker = _stickers[over - Stuck];
            return I18n.Get("tidy.page.sticker", new { kind = Capital(TidyWords.Name(sticker.Kind)), count = sticker.Many }) + Environment.NewLine
                + (sticker.IsPinned ? I18n.Get("tidy.page.pinned", new { npcName = _who.displayName }) : I18n.Get("tidy.page.drag"));
        }
        if (over >= Lock)
            return over - Lock < _cells.Count ? I18n.Get(_cells[over - Lock].IsKept ? "tidy.page.lock.on" : "tidy.page.lock.off") : string.Empty;
        if (over >= Tab)
            return I18n.Get("tidy.page.tab", new { where = TidyPlaces.Where(_places[over - Tab]) });
        if (over != Nothing)
            return string.Empty;
        int at = CellAt(PhoneScreen.In(Game1.getMouseX(ui_scale: true), Size), PhoneScreen.In(Game1.getMouseY(ui_scale: true), Size));
        if (at < 0)
            return string.Empty;
        Cell cell = _cells[at];
        string words = I18n.Get("tidy.page.inside", new { filled = cell.Filled, room = cell.Spot.Room });
        if (cell.Index < 0)
            return I18n.Get(cell.IsKept ? "tidy.page.no.kept" : "tidy.page.no.fed") + Environment.NewLine + words;
        return cell.Name + Environment.NewLine + words + (cell.Leaving == 0 ? string.Empty : Environment.NewLine + I18n.Get(cell.Leaving == 1 ? "tidy.page.leaving.one" : "tidy.page.leaving", new { count = cell.Leaving }));
    }

    // ------------------------------------------------------------------ painted here
    private static readonly Rectangle RingArt = new(0, 0, 6, 12), ClosedArt = new(7, 0, 9, 11), OpenArt = new(17, 0, 9, 11), PinArt = new(27, 0, 6, 7);

    /// <summary>A ring of the notebook, a padlock closed and open, and a pin.</summary>
    private static Texture2D Bits
    {
        get
        {
            if (_bits is { IsDisposed: false })
                return _bits;
            _bits = new Texture2D(Game1.graphics.GraphicsDevice, 33, 12);
            _bits.SetData(new Color[_bits.Width * _bits.Height]);
            Put(RingArt, "k4A4A5E wF2F4FA gB4B8C8 h7A5A3C",
                ".kkkk.",
                "kwwggk",
                "kwk.kk",
                "kgk...",
                "kwk...",
                "kwk...",
                "kgk...",
                "kwk...",
                "kwk.hh",
                "kgkkhh",
                "kwgghh",
                ".kkkhh");
            Put(ClosedArt, "k5A3418 gD8DCE6 sA2A8B8 yF8D060 oD09030",
                "..kkkkk..",
                ".kgggssk.",
                ".kgkkksk.",
                ".kgk.ksk.",
                "kkkkkkkkk",
                "kyyyyyyok",
                "kyyykyyok",
                "kyyykyyok",
                "kyyyyyyok",
                "kooooooook",
                "kkkkkkkkk");
            Put(OpenArt, "k5A3418 gD8DCE6 sA2A8B8 yF8D060 oD09030",
                ".kkkkk...",
                "kgggssk..",
                "kgkkksk..",
                "kgk.kkk..",
                "kkkkkkkkk",
                "kyyyyyyok",
                "kyyykyyok",
                "kyyykyyok",
                "kyyyyyyok",
                "kooooooook",
                "kkkkkkkkk");
            Put(PinArt, "rD84838 RFF9A84 dA02C28 sC8CCD8",
                ".rrrr.",
                "rRRrrd",
                "rRrrrd",
                "rrrrdd",
                ".dddd.",
                "..ss..",
                "..s...");
            return _bits;
        }
    }

    private static void Put(Rectangle at, string palette, params string[] rows)
    {
        Color[] pixels = CraftArt.FromRows(at.Width, at.Height, palette, rows);
        _bits!.SetData(0, at, pixels, 0, pixels.Length);
    }
}
