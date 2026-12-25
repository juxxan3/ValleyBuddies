using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The table of a trade. Every trade has its own, painted with its own things: a cutting mat, a loom, a jeweller's velvet, a
/// baking tray, a light box. On it, the piece; around it, fifteen pots of dye, a leather roll with the tools, a drawer with
/// cloths, stamps and designs, paper patterns to cut from and a picture of the piece as it will be in life.
/// This part keeps what is on the table and what the hand does.
/// </summary>
internal sealed partial class WorkTable : PaintedRoom
{
    /// <summary>The tools of the roll in their order; a stamp comes from the drawer.</summary>
    internal enum Tool { Brush, Bucket, Sponge, Dropper, Line, Box, Circle, Hand, Stamp }

    // what can be touched: the tools are 0 to 11, the pots 21 to 35, the cells of the drawer 50 to 67
    internal const int Mirror = 8, Back = 9, Forth = 10, Wash = 11, Pot = 20, Tab = 40, Cell = 50, PageBefore = 70, PageAfter = 71, Ribbon = 72, Field = 73, Chip = 74,
        MoldBefore = 80, MoldAfter = 81, MoldSheet = 82, Way = 83, View = 90, Model = 91, Cloth = 92, Sign = 93, Close = 94;

    internal const int Pots = CraftDesign.DyeCount - 1, Chips = 6;

    private readonly ICraftTrade _trade;
    private readonly PaintBoard _board;
    private readonly LiveView _live;
    private readonly MixingBowl _bowl = new();
    private readonly ParsedItemData _material;
    private readonly int _side, _cuts, _ways;
    private int _open, _level;

    private Tool _tool = Tool.Brush, _toolBefore = Tool.Brush;
    private byte _dye = 4, _second = 1, _third = 6;
    private int _size = 1, _stamp, _quarters, _stampSize = 1, _sheet, _shownVersion = -1;
    private bool _isFull, _isDown, _usesKeys, _isSettled = true;
    private int _mixing = Nothing;
    private Point _cell = new(-99, -99), _from, _last;
    private readonly List<Point> _cells = new(), _ghost = new();
    private readonly bool[] _marked;
    private double _noteAt;
    private CraftDesign? _peek;
    private float _stir;

    /// <param name="start">A design to begin with, instead of what was left on the table.</param>
    /// <param name="cut">A cut to begin with, if it is open.</param>
    /// <param name="order">The note of the board it is for.</param>
    internal static void Open(ICraftTrade trade, CraftDesign? start = null, int cut = Nothing, Order? order = null)
    {
        Game1.activeClickableMenu = new WorkTable(trade, start, cut, order);
    }

    private WorkTable(ICraftTrade trade, CraftDesign? start, int cut, Order? order)
    {
        _trade = trade;
        _board = new PaintBoard(trade);
        _marked = new bool[trade.Width * trade.Height];
        _live = new LiveView(trade, _board.Design);
        _material = ItemRegistry.GetDataOrErrorItem(trade.MaterialId);
        _ways = trade is ICraftTwoWays ? 2 : 1;
        _cuts = trade.MoldCount / _ways;
        _level = CraftsModule.LevelFor(CraftsModule.Made(Game1.player, trade));
        _open = CraftsModule.MoldsOpen(Game1.player, trade);
        _side = trade.Key switch { "shirt" or "pants" => 16, "hat" => 6, "rug" => 3, "glass" => 4, _ => 8 };
        // the drawing one left here is still on the table
        if (DesignBook.LeftOn(trade) is { } left)
        {
            _board.Lay(left, MoldFor(left));
            _sheet = Cut0;
        }
        if (start != null)
        {
            // what was there is not lost: it stays among the sketches of the book of designs
            if (_board.IsPainted)
                DesignBook.Keep(trade, _board.Design);
            _board.Lay(start, MoldFor(start));
            _sheet = Cut0;
        }
        else if (cut >= 0 && cut < _open && cut != Cut0)
        {
            _board.Cut(Way0 * _cuts + cut);
            _sheet = cut;
        }
        ReadOrders(order);
        _bowl.Take(_board.Design.Dyes[_dye]);
        ReadWords();
        ReadThings();
        Arrange();
        Refresh();
        Game1.playSound(trade.Key switch { "glass" or "ring" => "crystal", "treat" => "openBox", _ => "openChest" });
    }

    // ------------------------------------------------------------------ where everything is
    private int Way0 => _board.Design.Mold / _cuts;

    /// <summary>The cut on the table, whichever way it is worked.</summary>
    private int Cut0 => _board.Design.Mold % _cuts;

    protected override void Tell(List<int> things)
    {
        if (!TellStage(things))
            return;
        things.Add(Close);
        if (Wanted != null)
            things.Add(OrderCard);
        if (_live.HasFriends)
            things.Add(Model);
        if (_ways > 1)
            things.Add(Way);
        things.Add(Cloth);
        for (int i = 0; i < 12; i++)
            things.Add(i);
        for (int i = 1; i <= Pots; i++)
            things.Add(Pot + i);
        for (int i = 0; i < 5; i++)
            things.Add(Tab + i);
        TellDrawer(things);
        things.Add(Sign);
        things.Add(MoldBefore);
        things.Add(MoldAfter);
        things.Add(MoldSheet);
        if (_live.HasBody)
            things.Add(View);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        >= 0 and < 12 => Box(3 + id * 18, 144, 17, 18),
        > Pot and <= Pot + Pots => Box(224 + (id - Pot - 1) % 5 * 18, 17 + (id - Pot - 1) / 5 * 17, 18, 17),
        >= Tab and < Tab + 5 => Box(222 + (id - Tab) * 19, 70, 18, 13),
        >= Cell and < Cell + CellsPerLeaf => Box(224 + (id - Cell) % 6 * 15, 85 + (id - Cell) / 6 * 15, 15, 15),
        PageBefore => Box(224, 130, 12, 11),
        PageAfter => Box(302, 130, 12, 11),
        Field => Box(226, 86, MixingBowl.FieldWide, MixingBowl.FieldTall),
        Ribbon => Box(226, 127, MixingBowl.RibbonWide, 12),
        >= Chip and < Chip + Chips => Box(287 + (id - Chip) % 2 * 13, 104 + (id - Chip) / 2 * 7, 13, 7),
        MoldBefore => Box(5, 106, 13, 16),
        MoldAfter => Box(52, 106, 13, 16),
        MoldSheet => Box(18, 98, 34, 32),
        Way => Box(50, 124, 14, 14),
        View => Box(8, 10, 54, 78),
        Model => Box(47, 73, 18, 18),
        Cloth => Box(144 - _trade.Width * _side / 2, 72 - _trade.Height * _side / 2, _trade.Width * _side, _trade.Height * _side),
        Sign => Box(222, 143, 94, 20),
        Close => Box(303, 1, 14, 13),
        OrderCard => Box(221, 0, 79, 13),
        _ => BoxOfStage(id),
    };

    protected override bool IsUp(int id) => id switch
    {
        >= 0 and < Mirror => _tool == (Tool)id,
        Mirror => _board.Twins != Twins.None,
        > Pot and <= Pot + Pots => id == Pot + _dye,
        >= Tab and < Tab + 5 => id == Tab + (int)_page,
        _ => false,
    };

    // ------------------------------------------------------------------ the life of the table
    /// <summary>What everybody is looking at: the drawing or, while something is pointed at in the drawer, what it would become.</summary>
    private CraftDesign Shown => _peek ?? _board.Design;

    /// <summary>The piece has changed: it is painted again where it is seen.</summary>
    private void Refresh()
    {
        _shownVersion = _board.Version;
        _live.Show(Shown, isSettled: !_isDown && _mixing == Nothing);
        _isSettled = !_isDown && _mixing == Nothing;
        Paint(Shown);
        Compare(Shown);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        _live.Update(time);
        _stir *= MathF.Exp(-(float)time.ElapsedGameTime.TotalMilliseconds * 0.006f);
        if (UpdateStage(time))
            return;
        if (_board.Version != _shownVersion)
            Refresh();
        if (!_isSettled && !_isDown && _mixing == Nothing)
        {
            _isSettled = true;
            _live.Settle();
        }
    }

    // ------------------------------------------------------------------ the hand
    /// <summary>The cell of the piece under a point; outside of it, one that does not exist.</summary>
    private Point CellAt(int x, int y)
    {
        Rectangle box = BoxOf(Cloth);
        int one = _side * Px;
        return new Point((int)MathF.Floor((x - box.X) / (float)one), (int)MathF.Floor((y - box.Y) / (float)one));
    }

    protected override Point Hand
    {
        get
        {
            if (Over != Cloth || !_board.IsInside(_cell.X, _cell.Y))
                return base.Hand;
            Rectangle box = BoxOf(Cloth);
            int one = _side * Px;
            return new Point(box.X + _cell.X * one + one / 2, box.Y + _cell.Y * one + one / 2);
        }
    }

    public override void performHoverAction(int x, int y)
    {
        bool isNew = Mouse.X != x || Mouse.Y != y;
        base.performHoverAction(x, y);
        _usesKeys &= !isNew;
        if (!isNew || IsBusy)
            return;
        Point cell = Over == Cloth ? CellAt(x, y) : new Point(-99, -99);
        if (cell != _cell && !_isDown)
        {
            _cell = cell;
            Foresee();
        }
    }

    protected override void Point(int over)
    {
        bool isNew = over != Over;
        // only the few large things chirp when the hand goes over them
        if (IsBusy && over != Hands || over is Sign or Close or Model or Way or OrderCard)
            base.Point(over);
        else
            Over = over;
        if (!isNew || IsBusy)
            return;
        Peek(over);
        // what has just been said gives way to what is under the hand now
        if (over != Nothing && Age - _noticeAt > 900)
            _noticeAt = -99999;
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (IsLeaving || PressStage(x, y))
            return;
        if (_isDown)
        {
            // a gamepad repeats the press while its button is held
            Drag(CellAt(x, y));
            return;
        }
        switch (At(x, y))
        {
            case Nothing:
                return;
            case Cloth:
                _cell = CellAt(x, y);
                Press(_cell);
                return;
            case Field or Ribbon:
                _mixing = At(x, y);
                _board.Begin();
                Blend(x, y);
                return;
            case var id:
                Do(id);
                return;
        }
    }

    public override void leftClickHeld(int x, int y)
    {
        if (IsLeaving || HoldStage(x, y))
            return;
        if (_mixing != Nothing)
            Blend(x, y);
        else if (_isDown)
            Drag(CellAt(x, y));
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (ReleaseStage(x, y))
            return;
        if (_mixing != Nothing)
        {
            _mixing = Nothing;
            if (_board.End())
                Game1.playSound("bubbles");
            _isSettled = false;
        }
        if (_isDown)
            Lift();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (IsLeaving || IsBusy || _isDown)
            return;
        int id = At(x, y);
        switch (id)
        {
            case Cloth when _tool == Tool.Stamp:
                _quarters = (_quarters + 1) % 4;
                Foresee();
                Game1.playSound("shwip");
                return;
            case Cloth:
                PickUp(CellAt(x, y));
                return;
            case > Pot and <= Pot + Pots:
                Choose((byte)(id - Pot));
                TurnTo(Page.Mix);
                return;
            case View:
                _live.Turn();
                return;
            case >= Cell and < Cell + CellsPerLeaf:
                DoOther(id - Cell);
                return;
            case Mirror:
                Reflect(back: true);
                return;
        }
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (IsLeaving || IsBusy)
            return;
        int step = direction > 0 ? 1 : -1;
        switch (Over)
        {
            case Cloth or >= 0 and < Mirror:
                Resize(step);
                return;
            case MoldBefore or MoldAfter or MoldSheet or Way:
                Browse(-step);
                return;
            case View:
                _live.Turn();
                return;
            case > Pot and <= Pot + Pots:
                Choose((byte)(1 + (_dye - 1 - step + Pots) % Pots));
                Game1.playSound("smallSelect");
                return;
            default:
                if (At(Mouse.X, Mouse.Y) is >= Tab and <= Chip + Chips || BoxOfDrawer.Contains(Mouse))
                    Leaf(-step);
                return;
        }
    }

    private Rectangle BoxOfDrawer => Box(221, 82, 96, 60);

    // ------------------------------------------------------------------ painting
    /// <summary>The largest brush makes sense in the largest piece only.</summary>
    private int LargestSize => Math.Clamp(Math.Min(_trade.Width, _trade.Height) / 4, 2, 6);

    private byte Paint0 => _tool == Tool.Sponge ? (byte)0 : _dye;

    private void Press(Point cell)
    {
        (_from, _last) = (cell, cell);
        switch (_tool)
        {
            case Tool.Dropper:
                PickUp(cell);
                return;
            case Tool.Bucket:
                _board.Begin();
                _board.Flood(cell.X, cell.Y, _dye);
                Sing(_board.End(), "slosh");
                return;
            case Tool.Stamp:
                _board.Begin();
                _cells.Clear();
                PaintBoard.Stamp(_cells, CraftBank.Stamps[_stamp], cell.X, cell.Y, _quarters, _stampSize);
                _board.Put(_cells, _dye);
                Sing(_board.End(), "woodyStep");
                return;
            default:
                _isDown = true;
                _board.Begin();
                if (_tool is Tool.Brush or Tool.Sponge)
                    Stroke(cell);
                Foresee();
                return;
        }
    }

    private void Drag(Point cell)
    {
        if (cell == _last && _cell == cell)
            return;
        _cell = cell;
        if (_tool is Tool.Brush or Tool.Sponge)
            Stroke(cell);
        else if (_tool == Tool.Hand)
            _board.Push(cell.X - _from.X, cell.Y - _from.Y);
        _last = cell;
        Foresee();
    }

    /// <summary>From where the brush was to where it is, without gaps however fast the hand goes.</summary>
    private void Stroke(Point to)
    {
        _cells.Clear();
        PaintBoard.Line(_cells, _last, to, _size);
        if (!_board.Put(_cells, Paint0) || Age - _noteAt < 42)
            return;
        _noteAt = Age;
        if (_tool == Tool.Sponge)
            Game1.playSound("sandyStep");
        else
            Game1.playSound("dwop", 900 + _dye * 90);          // every dye has its own note
        _stir = 1f;
    }

    /// <summary>The hand leaves the cloth; a line, a box or a circle is painted now.</summary>
    private void Lift()
    {
        _isDown = false;
        if (_tool is Tool.Line or Tool.Box or Tool.Circle)
        {
            _cells.Clear();
            Shape(_cells);
            _board.Put(_cells, _dye);
            Sing(_board.End(), "dwop");
        }
        else
        {
            bool changed = _board.End();
            if (_tool == Tool.Hand && changed)
                Game1.playSound("shwip");
        }
        _isSettled = false;
        Foresee();
    }

    private void Shape(List<Point> into)
    {
        Point a = _from, b = _cell;
        // with Shift, a line goes straight and a box is square
        if (Game1.input.GetKeyboardState().IsKeyDown(Keys.LeftShift))
        {
            int dx = b.X - a.X, dy = b.Y - a.Y, most = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (_tool == Tool.Line)
                b = Math.Abs(dx) > 2 * Math.Abs(dy) ? new Point(b.X, a.Y) : Math.Abs(dy) > 2 * Math.Abs(dx) ? new Point(a.X, b.Y) : new Point(a.X + Math.Sign(dx) * most, a.Y + Math.Sign(dy) * most);
            else
                b = new Point(a.X + (dx < 0 ? -most : most), a.Y + (dy < 0 ? -most : most));
        }
        if (_tool == Tool.Line)
            PaintBoard.Line(into, a, b, _size);
        else if (_tool == Tool.Box)
            PaintBoard.Box(into, a, b, _size, _isFull);
        else
            PaintBoard.Circle(into, a, b, _size, _isFull);
    }

    /// <summary>What the tool would paint right now, to see it before it is done.</summary>
    private void Foresee()
    {
        _ghost.Clear();
        if (_isDown || _board.IsInside(_cell.X, _cell.Y))
        {
            switch (_tool)
            {
                case Tool.Brush or Tool.Sponge:
                    if (!_isDown)
                        PaintBoard.Brush(_ghost, _cell.X, _cell.Y, _size);
                    break;
                case Tool.Line or Tool.Box or Tool.Circle:
                    if (_isDown)
                        Shape(_ghost);
                    else
                        PaintBoard.Brush(_ghost, _cell.X, _cell.Y, _tool == Tool.Line ? _size : 1);
                    break;
                case Tool.Stamp:
                    PaintBoard.Stamp(_ghost, CraftBank.Stamps[_stamp], _cell.X, _cell.Y, _quarters, _stampSize);
                    break;
                case Tool.Bucket:
                    // what already has this dye has nothing to gain
                    if (_board.DyeAt(_cell.X, _cell.Y) != _dye)
                        _board.SameAround(_ghost, _cell.X, _cell.Y);
                    break;
                case Tool.Dropper:
                    _ghost.Add(_cell);
                    break;
            }
        }
        _board.Mark(_ghost, _marked);
    }

    /// <summary>The dye of a cell goes to the hand.</summary>
    private void PickUp(Point cell)
    {
        byte dye = _board.DyeAt(cell.X, cell.Y);
        if (dye == 0)
        {
            Game1.playSound("cancel");
            return;
        }
        Choose(dye);
        Game1.playSound("drumkit6");
        if (_tool == Tool.Dropper)
            Take(_toolBefore == Tool.Dropper || _toolBefore == Tool.Sponge ? Tool.Brush : _toolBefore);
        Burst(new Vector2(Mouse.X, Mouse.Y), CloudBit.Dot, 6, 9f, _board.Design.Dyes[dye], 420);
    }

    private static void Sing(bool isDone, string cue) => Game1.playSound(isDone ? cue : "cancel");

    // ------------------------------------------------------------------ choosing
    private void Take(Tool tool)
    {
        if (_tool != tool)
            _toolBefore = _tool;
        _tool = tool;
        Foresee();
    }

    /// <summary>A pot comes to the hand; the ones used before stay as the second and the third dye of the cloths.</summary>
    private void Choose(byte dye)
    {
        if (dye != _dye)
        {
            if (dye == _second)
                _second = _dye;
            else
                (_third, _second) = (_second == dye ? _third : _second, _dye);
            _dye = dye;
            if (_third == _dye || _third == _second)
                _third = FirstFree(_dye, _second);
        }
        _bowl.Take(_board.Design.Dyes[dye]);
        if (_tool is Tool.Sponge or Tool.Dropper or Tool.Hand)
            Take(Tool.Brush);
    }

    private static byte FirstFree(byte a, byte b)
    {
        for (byte i = 1; ; i++)
        {
            if (i != a && i != b)
                return i;
        }
    }

    private void Resize(int step)
    {
        if (_tool == Tool.Stamp)
            _stampSize = Math.Clamp(_stampSize + step, 1, Math.Max(1, Math.Min(_trade.Width, _trade.Height) / 10));
        else
            _size = Math.Clamp(_size + step, 1, LargestSize);
        Foresee();
        Game1.playSound("smallSelect");
    }

    private void Reflect(bool back = false)
    {
        _board.Twins = (Twins)(((int)_board.Twins + (back ? 3 : 1)) % 4);
        Game1.playSound(_board.Twins == Twins.None ? "bigDeSelect" : "bigSelect");
        Foresee();
    }

    /// <summary>Turns to another paper pattern. The closed ones can be looked at too.</summary>
    private void Browse(int step)
    {
        _sheet = (_sheet + step + _cuts) % _cuts;
        Game1.playSound("shwip");
        if (_sheet < _open)
            CutOut();
    }

    private void CutOut()
    {
        int mold = Way0 * _cuts + _sheet;
        if (mold == _board.Design.Mold)
            return;
        _board.Cut(mold);
        Foresee();
    }

    protected override void Do(int id)
    {
        if (IsBusy)
        {
            DoStage(id);
            return;
        }
        switch (id)
        {
            case Cloth:
                // with the keys, a press is a whole stroke
                Press(_cell);
                if (_isDown && _tool is Tool.Brush or Tool.Sponge)
                    Lift();
                return;
            case Mirror:
                Reflect();
                return;
            case Back:
                GoTo(_board.Undo());
                return;
            case Forth:
                GoTo(_board.Redo());
                return;
            case Wash:
                Sing(_board.Wash(), "waterSlosh");
                return;
            case >= 0 and < Mirror:
                if (_tool == (Tool)id && _tool is Tool.Box or Tool.Circle)
                    _isFull = !_isFull;
                else if (_tool == (Tool)id && _tool is Tool.Brush or Tool.Sponge or Tool.Line)
                    _size = _size % LargestSize + 1;
                Take((Tool)id);
                Game1.playSound("toolSwap");
                return;
            case > Pot and <= Pot + Pots:
                byte dye = (byte)(id - Pot);
                if (dye == _dye && _tool is not (Tool.Sponge or Tool.Dropper or Tool.Hand))
                    TurnTo(Page.Mix);
                Choose(dye);
                Game1.playSound("dwop", 900 + dye * 90);
                return;
            case >= Tab and < Tab + 5:
                TurnTo((Page)(id - Tab));
                return;
            case PageBefore:
                Leaf(-1);
                return;
            case PageAfter:
                Leaf(1);
                return;
            case >= Cell and < Cell + CellsPerLeaf:
                DoCell(id - Cell);
                return;
            case >= Chip and < Chip + Chips:
                if (_board.Mix(_dye, MixingBowl.Drop(_board.Design.Dyes[_dye], id - Chip)))
                    Game1.playSound("bubbles");
                _bowl.Take(_board.Design.Dyes[_dye]);
                return;
            case MoldBefore:
                Browse(-1);
                return;
            case MoldSheet when _sheet < _open && _sheet != Cut0:
                // one that was only being looked at
                CutOut();
                Game1.playSound("scissors");
                return;
            case MoldAfter or MoldSheet:
                Browse(1);
                return;
            case Way:
                _board.Cut((_board.Design.Mold + _cuts) % (_cuts * 2));
                Game1.playSound("bigSelect");
                return;
            case View:
                _live.Turn();
                Game1.playSound("shwip");
                return;
            case Model:
                _live.PassOn(Shown);
                Connect();
                Game1.playSound("give_gift");
                return;
            case Sign:
                Begin();
                return;
            case OrderCard:
                NextOrder();
                return;
            case Close:
                GoBack();
                return;
        }
    }

    private void GoTo(bool isDone)
    {
        _sheet = Cut0;
        _bowl.Take(_board.Design.Dyes[_dye]);
        Sing(isDone, "shwip");
    }

    // ------------------------------------------------------------------ keys and buttons
    protected override void GoBack()
    {
        if (BackStage())
            return;
        Leave();
        Game1.playSound("bigDeSelect");
    }

    protected override void Step(int x, int y)
    {
        // over the cloth, the arrows go from cell to cell until its edge
        _usesKeys = true;
        if (Over == Cloth && !IsBusy)
        {
            Point next = _board.IsInside(_cell.X, _cell.Y) ? new Point(_cell.X + x, _cell.Y + y) : new Point(_trade.Width / 2, _trade.Height / 2);
            if (_board.IsInside(next.X, next.Y))
            {
                _cell = next;
                Foresee();
                Game1.playSound("smallSelect");
                return;
            }
        }
        base.Step(x, y);
        if (Over == Cloth && !_board.IsInside(_cell.X, _cell.Y))
        {
            _cell = new Point(x < 0 ? _trade.Width - 1 : x > 0 ? 0 : _trade.Width / 2, y < 0 ? _trade.Height - 1 : y > 0 ? 0 : _trade.Height / 2);
            Foresee();
        }
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_act == Act.Working && !IsLeaving && Over is Hands or Nothing && IsAction(key) && !IsFromPad(key))
        {
            HoldKey(key);
            return;
        }
        if (!IsBusy && !IsLeaving && !_isDown && !IsFromPad(key))
        {
            KeyboardState keys = Game1.input.GetKeyboardState();
            if (keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl))
            {
                if (key == Keys.Z)
                    Do(keys.IsKeyDown(Keys.LeftShift) ? Forth : Back);
                else if (key == Keys.Y)
                    Do(Forth);
                else if (key == Keys.C)
                    CopyText();
                else if (key == Keys.V)
                    PasteText();
                return;
            }
            // the numbers are the tools, in the order of the roll
            int number = key is >= Keys.D1 and <= Keys.D9 ? key - Keys.D1 : key is >= Keys.NumPad1 and <= Keys.NumPad9 ? key - Keys.NumPad1 : -1;
            if (number >= 0)
            {
                Do(number);
                return;
            }
            if (key == Keys.Tab)
            {
                TurnTo((Page)(((int)_page + 1) % 5));
                return;
            }
        }
        base.receiveKeyPress(key);
    }

    /// <summary>On a gamepad: the shoulders go through the pots, the triggers through the cuts, Y turns the drawer, Start signs.</summary>
    public override void receiveGamePadButton(Buttons b)
    {
        if (IsLeaving || IsBusy)
            return;
        switch (b)
        {
            case Buttons.RightShoulder:
                Do(Pot + _dye % Pots + 1);
                return;
            case Buttons.LeftShoulder:
                Do(Pot + (_dye + Pots - 2) % Pots + 1);
                return;
            case Buttons.RightTrigger:
                Browse(1);
                return;
            case Buttons.LeftTrigger:
                Browse(-1);
                return;
            case Buttons.Y:
                TurnTo((Page)(((int)_page + 1) % 5));
                return;
            case Buttons.RightStick:
                Do(Back);
                return;
            case Buttons.Start:
                Begin();
                return;
        }
    }

    // ------------------------------------------------------------------ closing
    protected override void Finish()
    {
        FinishStage();
        DesignBook.LeaveOn(_trade, _board.Design, _board.IsPainted);
        _live.Dispose();
        _bowl.Dispose();
        _wish?.Dispose();
        ForgetTextures();
    }
}
