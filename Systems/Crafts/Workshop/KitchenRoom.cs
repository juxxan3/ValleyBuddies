using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The kitchen: a long room that is walked from end to end while something is being cooked. At the pantry the dish, the
/// crockery and what goes inside are chosen; on the marble everything is made ready; at the hearth it is cooked, and in the
/// dining room it is served to whoever is there. Nothing leaves the bag until the dish is done.
/// </summary>
internal sealed partial class KitchenRoom : PaintedRoom
{
    internal const int Dish = 0, Cell = 30, Slot = 50, Plate = 60, Fewer = 70, More = 71, Board = 72, CookIt = 73, Before = 74, After = 75, Close = 76, Flour = 77, Friend = 80,
        Hands = 90, Skip = 91, Together = 100, KeepAll = 101, Again = 102, Gramophone = 103;

    private const int Cells = 20, Columns = 5, MostPortions = 99, Pantry = 0, Dining = 3;
    private const double BoardMs = 640, HearthMs = 720, TableMs = 1100, HomeMs = 1000, FlyMs = 260;

    /// <summary>What is seen from each stop: the left end of the window, in squares of the room.</summary>
    private static readonly int[] Stops = { 0, 280, 560, 878 };

    private enum Act { Choosing, Boarding, Cutting, Cooking, ToTable, Serving, Result, Eating, Returning }

    /// <summary>A thing of the bag on its way from one place to another.</summary>
    private sealed class Flight
    {
        internal Item Item = null!;
        internal Vector2 From, To;
        internal double Since;
        internal int Lands = Nothing;
    }

    private struct Falling
    {
        internal KitchenWork.Bit Bit;
        internal Vector2 To;
        internal double Since;
    }

    // what is chosen
    private readonly List<(SObject Item, int Count)> _bag = new();
    private readonly string?[] _picked = new string?[2];
    private readonly List<Flight> _flights = new();
    private int _kind, _plate, _count = 1, _page, _level = 1, _open = 4;
    private DishPicture? _picture;
    private (int, int, string?, string?) _pictureOf = (-1, -1, null, null);
    private SObject? _preview;
    private string _dishName = string.Empty;
    private (string Gold, string Energy, string Risk) _facts = (string.Empty, string.Empty, string.Empty);
    private double _drawnAt = -9999, _waveAt = -9999, _sackAt = -9999, _countAt = -9999;

    // what the hand holds
    private int _grabbed = Nothing;
    private Point _grabbedAt;
    private double _grabbedSince;

    // the room and the acts
    private Act _act = Act.Choosing;
    private double _actSince, _nextLook;
    private float _eye, _eyeFrom, _eyeTo;
    private double _eyeSince = -9999, _eyeMs = 1;
    private Bench? _bench;
    private Recipe? _recipe;
    private ChopWork? _chop;
    private KitchenWork? _work;
    private readonly List<Falling> _falling = new();
    private bool _isPressing, _isSkipping, _usesKeys;
    private Keys _heldKey;

    // ------------------------------------------------------------------ opening
    /// <param name="kind">The dish to begin with, from 1 to 24; without one, the last that was cooked.</param>
    internal static void Open(int kind = 0)
    {
        if (Context.IsWorldReady)
            Game1.activeClickableMenu = new KitchenRoom(kind);
    }

    private KitchenRoom(int kind)
    {
        SeeValley();
        _nextLook = LookEveryMs;
        Learn();
        ReadBag();
        Remember(kind);
        ComeIn();
        StageLight.Prepare();
        Arrange();
        Renew();
        if (Game1.options.SnappyMenus)
        {
            _usesKeys = true;
            Mouse = new Point(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
            Point(Dish + _kind - 1);
        }
        Game1.playSound("doorCreak");
    }

    private void Learn()
    {
        _level = CraftsModule.LevelFor(CraftCooking.Made(Game1.player));
        _open = CraftCooking.TypesAt(_level);
        Reckon();
    }

    /// <summary>What there is in the bag to cook with: each thing once, food first.</summary>
    private void ReadBag()
    {
        _bag.Clear();
        foreach (Item? item in Game1.player.Items)
        {
            // what somebody gave you to remember them by is not an ingredient
            if (!CraftCooking.CanBeFilling(item) || item is not SObject food || food.ItemId.StartsWith(Keepsakes.KeepsakeCatalog.IdPrefix, StringComparison.Ordinal))
                continue;
            int known = _bag.FindIndex(one => one.Item.ItemId == food.ItemId);
            if (known < 0)
                _bag.Add((food, food.Stack));
            else
                _bag[known] = (_bag[known].Item, _bag[known].Count + food.Stack);
        }
        List<(SObject Item, int Count)> sorted = _bag.OrderBy(static one => IsFood(one.Item) ? 0 : 1).ToList();
        _bag.Clear();
        _bag.AddRange(sorted);
        _page = Math.Clamp(_page, 0, Pages - 1);
    }

    private static bool IsFood(SObject item) => item.Edibility > 0 || item.Category is SObject.VegetableCategory or SObject.FruitsCategory or SObject.GreensCategory or SObject.FishCategory
        or SObject.EggCategory or SObject.MilkCategory or SObject.meatCategory or SObject.ingredientsCategory or SObject.syrupCategory or SObject.flowersCategory;

    private int Pages => Math.Max(1, (_bag.Count + Cells - 1) / Cells);

    private int Have(string? id)
    {
        foreach ((SObject item, int count) in _bag)
        {
            if (item.ItemId == id)
                return count;
        }
        return 0;
    }

    private SObject? ItemOf(string? id)
    {
        foreach ((SObject item, _) in _bag)
        {
            if (item.ItemId == id)
                return item;
        }
        return null;
    }

    private static int FlourLeft => Game1.player.Items.CountId(CraftCooking.FlourId);

    /// <summary>How many portions there is enough for.</summary>
    private int Most => _picked[0] == null ? Math.Min(FlourLeft, MostPortions) : Math.Min(MostPortions, Math.Min(FlourLeft, Math.Min(Have(_picked[0]), _picked[1] == null ? int.MaxValue : Have(_picked[1]))));

    private static string MemoryKey => CraftsModule.LastPrefix + CraftCooking.TradeKey;

    /// <summary>The last recipe comes back, as far as there is still something to make it with.</summary>
    private void Remember(int kind)
    {
        (_kind, _plate) = (1, 0);
        if (Game1.player.modData.TryGetValue(MemoryKey, out string memory) && memory.Split('|') is { Length: 4 } parts && int.TryParse(parts[0], out int last) && int.TryParse(parts[1], out int plate))
        {
            _kind = Math.Clamp(last, 1, _open);
            _plate = Math.Clamp(plate, 0, CraftCooking.PlateCount - 1);
            if (kind <= 0)
            {
                _picked[0] = Have(parts[2]) > 0 ? parts[2] : null;
                _picked[1] = _picked[0] != null && parts[3] != parts[2] && Have(parts[3]) > 0 ? parts[3] : null;
            }
        }
        if (kind > 0)
            _kind = Math.Clamp(kind, 1, _open);
    }

    private void Write() => Game1.player.modData[MemoryKey] = $"{_kind}|{_plate}|{_picked[0]}|{_picked[1]}";

    // ------------------------------------------------------------------ where everything is
    /// <summary>The left end of what is always seen, in pixels: some things go with the eyes and not with the room.</summary>
    private int PaneLeft => (width - Wide * Px) / 2;

    private Rectangle Pane(int x, int y, int w, int h) => new(PaneLeft + x * Px, Top + y * Px, w * Px, h * Px);

    private Vector2 PaneSpot(float x, float y) => new(PaneLeft + x * Px, Top + y * Px);

    private int Stop => _eyeTo >= Stops[Dining] - 1 ? Dining : _eyeTo >= Stops[2] - 1 ? 2 : _eyeTo >= Stops[1] - 1 ? 1 : Pantry;

    protected override void Arrange()
    {
        base.Arrange();
        Settle();
        if (_bench != null)
            SetBench();
    }

    /// <summary>The room is where the eyes are, and everything that can be touched moves with it.</summary>
    private void Settle()
    {
        Left = PaneLeft - (int)MathF.Round(_eye * Px);
        foreach (ClickableComponent thing in allClickableComponents)
            thing.bounds = BoxOf(thing.myID);
    }

    private void LookAt(int stop, double ms)
    {
        if (Math.Abs(_eyeTo - Stops[stop]) < 0.5f && _eyeSince > -9000)
            return;
        (_eyeFrom, _eyeTo, _eyeSince, _eyeMs) = (_eye, Stops[stop], Age, ms);
    }

    private bool IsMoving => Age - _eyeSince < _eyeMs;

    protected override void Tell(List<int> things)
    {
        switch (_act)
        {
            case Act.Choosing:
                things.Add(Close);
                things.Add(CookIt);
                if (_picked[0] != null)
                    things.Add(Slot);
                things.Add(Slot + 1);
                if (_picked[0] == null)
                    things.Add(Slot);
                things.Add(Fewer);
                things.Add(More);
                if (Pages > 1)
                {
                    things.Add(Before);
                    things.Add(After);
                }
                for (int i = 0; i < CraftCooking.TypeCount; i++)
                    things.Add(Dish + i);
                for (int i = 0; i < Cells && _page * Cells + i < _bag.Count; i++)
                    things.Add(Cell + i);
                for (int i = 0; i < CraftCooking.PlateCount; i++)
                    things.Add(Plate + i);
                things.Add(Flour);
                things.Add(Board);
                for (int i = 0; i < Math.Min(_guests.Count, CounterSpots.Length); i++)
                    things.Add(Friend + i);
                return;
            case Act.Cutting or Act.Cooking:
                things.Add(Close);
                things.Add(Skip);
                things.Add(Hands);
                return;
            case Act.Result:
                things.AddRange(_buttons);
                things.Add(Gramophone);
                return;
            case Act.Eating:
                things.Add(Meal);
                things.Add(Gramophone);
                return;
        }
    }

    protected override Rectangle BoxOf(int id)
    {
        switch (id)
        {
            case >= Dish and < Dish + CraftCooking.TypeCount:
                return Box(105 + id % 12 * 17, id < 12 ? 11 : 33, 17, 18);
            case >= Cell and < Cell + Cells:
                return Box(9 + (id - Cell) % Columns * 18, 67 + (id - Cell) / Columns * 18, 18, 18);
            case Slot or Slot + 1:
                return Box(id == Slot ? 111 : 151, 106, 32, 32);
            case >= Plate and < Plate + CraftCooking.PlateCount:
                return Box(4 + (id - Plate) * 15, 20, 15, 17);
            case Fewer:
                return Box(122, 151, 14, 14);
            case More:
                return Box(158, 151, 14, 14);
            case Flour:
                return Box(193, 103, 33, 44);
            case Board:
                return Box(230, 58, 86, 85);
            case CookIt:
                return Box(226, 145, 94, 20);
            case Before:
                return Box(82, 57, 11, 11);
            case After:
                return Box(94, 57, 11, 11);
            case >= Friend and < Friend + 3:
                return Box(CounterSpots[id - Friend] - 14, 62, 28, 36);
            case Close:
                return new Rectangle(width - 17 * Px, Math.Max(0, Top) + Px, 14 * Px, 13 * Px);
            case Skip:
                return Pane(282, 17, 34, 18);
            case Hands:
                return Pane(40, 24, 236, 140);
            case Gramophone:
                return Box(1148, 40, 42, 62);
            case Meal:
                return Box(TableX - 36, (int)DishRow - 52, 72, 56);
            default:
                int place = _buttons.IndexOf(id);
                return place < 0 ? Rectangle.Empty : Pane(160 + (int)((place - (_buttons.Count - 1) / 2f) * ButtonGap) - RoundSide / 2, 142, RoundSide, RoundSide);
        }
    }

    protected override bool IsUp(int id) => _act == Act.Choosing && (id == Dish + _kind - 1 || id == Plate + _plate);

    protected override void Point(int over)
    {
        if (over == Over)
            return;
        Over = over;
        if (over is not (Nothing or Hands or Meal))
            Game1.playSound("smallSelect");
    }

    // ------------------------------------------------------------------ the dish on the blackboard
    /// <summary>The drawing follows what is chosen: chalk while there is nothing to make it with, and then the dish itself.</summary>
    private void Renew()
    {
        _count = Math.Clamp(_count, 1, Math.Max(1, Most));
        var now = (_kind, _plate, _picked[0], _picked[1]);
        if (_picture != null && now == _pictureOf)
            return;
        bool isOther = _picture != null && _pictureOf.Item1 != _kind;
        _pictureOf = now;
        _picture?.Dispose();
        SObject? main = ItemOf(_picked[0]), extra = ItemOf(_picked[1]);
        _picture = main == null ? DishPicture.Sketch(_kind) : DishPicture.Of(_kind, _plate, CraftCooking.ColorOf(main), CraftCooking.GarnishOf(extra));
        _preview = main == null ? null : CraftCooking.Create(_kind, _plate, main.ItemId, extra?.ItemId, 1);
        _dishName = _preview?.DisplayName ?? I18n.Get($"crafts.cook.form.{_kind}", new { filling = "..." });
        _drawnAt = Age;
        if (isOther)
            HandWork.Say("sandyStep", 1700, 0.5f);
        Reckon();
    }

    /// <summary>What the blackboard says under the dish: what it is sold for, the energy it gives and the risk of burning it.</summary>
    private void Reckon()
    {
        string risk = (int)Math.Round(CraftCooking.BurnChance(_level) * 100) + "%";
        // the coin, the bolt and the flame drawn beside them say the rest
        _facts = _preview == null ? (string.Empty, string.Empty, risk) : (_preview.sellToStorePrice().ToString(), "+" + _preview.staminaRecoveredOnConsumption(), risk);
    }

    // ------------------------------------------------------------------ what each thing does
    protected override void Do(int id)
    {
        if (id is >= Together and <= Meal)
        {
            DoAtTable(id);
            return;
        }
        switch (id)
        {
            case Close:
                GoBack();
                return;
            case Skip:
                _isSkipping = true;
                Game1.playSound("shwip");
                return;
            case >= Dish and < Dish + CraftCooking.TypeCount:
                if (id - Dish >= _open)
                {
                    No(id);
                    return;
                }
                _kind = id - Dish + 1;
                Game1.playSound("woodyStep");
                break;
            case >= Plate and < Plate + CraftCooking.PlateCount:
                _plate = id - Plate;
                _waveAt = Age;
                HandWork.Say("clank", 1300 + _plate * 100, 0.6f);
                break;
            case >= Cell and < Cell + Cells:
                Pick(id);
                return;
            case Slot or Slot + 1:
                PutBack(id - Slot);
                return;
            case Fewer or More:
                Change((id == More ? 1 : -1) * (Game1.input.GetKeyboardState().IsKeyDown(Keys.LeftShift) ? 5 : 1));
                return;
            case Before or After:
                Turn(id == After ? 1 : -1);
                return;
            case Flour:
                _sackAt = Age;
                Game1.playSound("dustMeep");
                Burst(Spot(209f, 106f), CloudBit.Dot, 8, 13f, new Color(255, 252, 240), 620);
                return;
            case Board:
                _drawnAt = Age;
                HandWork.Say("sandyStep", 1700, 0.5f);
                return;
            case CookIt:
                Begin();
                return;
            case >= Friend and < Friend + 3:
                Ask(id - Friend);
                return;
        }
        Renew();
    }

    private void Turn(int way)
    {
        int next = (_page + way + Pages) % Pages;
        if (next == _page)
            return;
        _page = next;
        Game1.playSound("shwip");
        Connect();
    }

    private void Change(int by)
    {
        int next = Math.Clamp(_count + by, 1, Math.Max(1, Most));
        if (next == _count)
        {
            No(by > 0 ? More : Fewer);
            return;
        }
        (_count, _countAt) = (next, Age);
        Game1.playSound("smallSelect");
    }

    private SObject? InCell(int id)
    {
        int at = _page * Cells + id - Cell;
        return at >= 0 && at < _bag.Count ? _bag[at].Item : null;
    }

    private Vector2 MiddleOf(int id) => id is Slot or Slot + 1 ? Spot(id == Slot ? 127f : 167f, 122f) : new Vector2(BoxOf(id).Center.X, BoxOf(id).Center.Y);

    /// <summary>From the crate to the board: to the first ring that is free, or to the second if both are taken.</summary>
    private void Pick(int cell)
    {
        if (InCell(cell) is not { } food)
            return;
        int taken = Array.IndexOf(_picked, food.ItemId);
        if (taken >= 0)
        {
            PutBack(taken);
            return;
        }
        Place(food, _picked[0] == null ? 0 : 1, MiddleOf(cell));
    }

    private void Place(SObject food, int ring, Vector2 from)
    {
        // the first ring is filled first
        if (ring == 1 && _picked[0] == null)
            ring = 0;
        if (_picked[ring] is { } before && ItemOf(before) is { } old)
            _flights.Add(new Flight { Item = old, From = MiddleOf(Slot + ring), To = HomeOf(old), Since = Age });
        _picked[ring] = food.ItemId;
        _notice = null;
        _flights.Add(new Flight { Item = food, From = from, To = MiddleOf(Slot + ring), Since = Age, Lands = ring });
        HandWork.Say("shwip", 1200, 0.7f);
        if (ring == 0)
        {
            _waveAt = Age + FlyMs;
            React(food);
        }
        Renew();
        Connect();
    }

    private void PutBack(int ring)
    {
        if (_picked[ring] is not { } id)
        {
            No(Slot + ring);
            return;
        }
        if (ItemOf(id) is { } food)
            _flights.Add(new Flight { Item = food, From = MiddleOf(Slot + ring), To = HomeOf(food), Since = Age });
        _picked[ring] = null;
        // what is left becomes the main thing
        if (ring == 0 && _picked[1] != null)
        {
            (_picked[0], _picked[1]) = (_picked[1], null);
            _waveAt = Age;
        }
        HandWork.Say("shwip", 900, 0.7f);
        Renew();
        Connect();
    }

    /// <summary>Its place in the crate, or the crate if that page is not open.</summary>
    private Vector2 HomeOf(SObject food)
    {
        int at = _bag.FindIndex(one => one.Item.ItemId == food.ItemId) - _page * Cells;
        return at is >= 0 and < Cells ? MiddleOf(Cell + at) : Spot(54f, 144f);
    }

    // ------------------------------------------------------------------ the hand
    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (IsLeaving || _grabbed != Nothing)
            return;
        Mouse = new Point(x, y);
        int id = At(x, y);
        if (_act is Act.Cutting or Act.Cooking)
        {
            if (id is Skip or Close)
                Do(id);
            else if (!_isPressing)
            {
                _isPressing = true;
                Worker?.Press(ArtHand, byKeys: false);
            }
            return;
        }
        if (_act == Act.Serving)
        {
            Hurry();
            return;
        }
        if (id == Nothing)
            return;
        // what can be carried is taken in the hand; where it goes is known when it is let go
        if (_act == Act.Choosing && (id is >= Cell and < Cell + Cells && InCell(id) != null || id is Slot or Slot + 1 && _picked[id - Slot] != null))
        {
            (_grabbed, _grabbedAt, _grabbedSince) = (id, Mouse, Age);
            HandWork.Say("dwop", 1400, 0.5f);
            return;
        }
        Do(id);
        _heldAt = id is Fewer or More ? Age : -1;
    }

    private double _heldAt = -1;

    private SObject? Grabbed => _grabbed == Nothing ? null : _grabbed >= Slot ? ItemOf(_picked[_grabbed - Slot]) : InCell(_grabbed);

    /// <summary>Whether what was taken has gone far enough to be carried and not just touched.</summary>
    private bool IsCarried => _grabbed != Nothing && (Math.Abs(Mouse.X - _grabbedAt.X) + Math.Abs(Mouse.Y - _grabbedAt.Y) > 5 * Px || Age - _grabbedSince > 420);

    private int RingAt(Point at)
    {
        for (int ring = 0; ring < 2; ring++)
        {
            if (Vector2.Distance(MiddleOf(Slot + ring), new Vector2(at.X, at.Y)) < 21f * Px)
                return ring;
        }
        return Nothing;
    }

    public override void leftClickHeld(int x, int y) => Mouse = new Point(x, y);

    public override void releaseLeftClick(int x, int y)
    {
        _heldAt = -1;
        LetGo();
        if (_grabbed == Nothing)
            return;
        Mouse = new Point(x, y);
        (int from, SObject? food, bool isCarried) = (_grabbed, Grabbed, IsCarried);
        _grabbed = Nothing;
        if (food == null || IsLeaving || _act != Act.Choosing)
            return;
        if (!isCarried)
        {
            Do(from);
            return;
        }
        var hand = new Vector2(x, y);
        int ring = RingAt(Mouse);
        if (from >= Slot)
        {
            int own = from - Slot;
            if (ring == Nothing)
            {
                PutBack(own);
                if (_flights.Count > 0)
                    _flights[^1].From = hand;
            }
            else if (ring != own && _picked[0] != null && _picked[1] != null)
            {
                // from one ring to the other: the main thing is another one now
                (_picked[0], _picked[1]) = (_picked[1], _picked[0]);
                _waveAt = Age;
                Game1.playSound("dwop");
                Renew();
            }
            else
            {
                _flights.Add(new Flight { Item = food, From = hand, To = MiddleOf(Slot + own), Since = Age, Lands = own });
            }
            return;
        }
        if (ring == Nothing || _picked[ring] == food.ItemId)
        {
            _flights.Add(new Flight { Item = food, From = hand, To = MiddleOf(from), Since = Age });
            return;
        }
        // the same thing cannot be in both
        int other = Array.IndexOf(_picked, food.ItemId);
        if (other >= 0)
            _picked[other] = null;
        Place(food, ring, hand);
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (IsLeaving || _act != Act.Choosing || _grabbed != Nothing)
            return;
        switch (At(x, y))
        {
            case var id and (Slot or Slot + 1) when _picked[id - Slot] != null:
                PutBack(id - Slot);
                return;
            case >= Dish and < Dish + CraftCooking.TypeCount or >= Plate and < Plate + CraftCooking.PlateCount or Board:
                Browse(1);
                return;
        }
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (IsLeaving || _act != Act.Choosing || _grabbed != Nothing)
            return;
        int step = direction > 0 ? -1 : 1;
        switch (Over)
        {
            case >= Cell and < Cell + Cells or Before or After:
                Turn(step);
                return;
            case Fewer or More or Flour:
                Change(-step);
                return;
            case >= Plate and < Plate + CraftCooking.PlateCount:
                Do(Plate + (_plate + step + CraftCooking.PlateCount) % CraftCooking.PlateCount);
                return;
            default:
                Browse(step);
                return;
        }
    }

    /// <summary>The next of the dishes that are already known.</summary>
    private void Browse(int step) => Do(Dish + (_kind - 1 + step + _open) % _open);

    private KitchenWork? Worker => _act == Act.Cutting ? _chop : _act == Act.Cooking ? _work : null;

    /// <summary>The hand, in squares of the room.</summary>
    private Vector2 ArtHand => new((Mouse.X - Left) / (float)Px, (Mouse.Y - Top) / (float)Px);

    private void HoldKey(Keys key)
    {
        if (_isPressing)
            return;
        (_isPressing, _heldKey) = (true, key);
        Worker?.Press(ArtHand, byKeys: true);
    }

    private void LetGo()
    {
        _heldKey = Keys.None;
        if (!_isPressing)
            return;
        _isPressing = false;
        Worker?.Release();
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_act is Act.Cutting or Act.Cooking && !IsLeaving && Over is Hands or Nothing && IsAction(key) && !IsFromPad(key))
        {
            HoldKey(key);
            return;
        }
        if (_act == Act.Choosing && !IsLeaving && _grabbed == Nothing && !IsFromPad(key))
        {
            switch (key)
            {
                case Keys.OemPlus or Keys.Add:
                    Change(1);
                    return;
                case Keys.OemMinus or Keys.Subtract:
                    Change(-1);
                    return;
                case Keys.Tab:
                    Browse(Game1.input.GetKeyboardState().IsKeyDown(Keys.LeftShift) ? -1 : 1);
                    return;
                case Keys.PageDown or Keys.PageUp:
                    Turn(key == Keys.PageDown ? 1 : -1);
                    return;
            }
        }
        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons button)
    {
        if (IsLeaving || _act != Act.Choosing || _grabbed != Nothing)
            return;
        switch (button)
        {
            case Buttons.RightShoulder:
                Browse(1);
                return;
            case Buttons.LeftShoulder:
                Browse(-1);
                return;
            case Buttons.RightTrigger:
                Change(1);
                return;
            case Buttons.LeftTrigger:
                Change(-1);
                return;
            case Buttons.Start:
                Do(CookIt);
                return;
        }
    }

    protected override void Step(int x, int y)
    {
        _usesKeys = true;
        base.Step(x, y);
    }

    public override void performHoverAction(int x, int y)
    {
        if (Mouse.X != x || Mouse.Y != y)
            _usesKeys = false;
        base.performHoverAction(x, y);
    }

    /// <summary>With the keys, the key that has just been used goes on: it cooks, and then keeps what was cooked.</summary>
    protected override int Natural => _act switch
    {
        Act.Choosing when _usesKeys && _picked[0] != null => CookIt,
        Act.Result when Since > 1500 && IsThere(KeepAll) => KeepAll,
        Act.Eating => Meal,
        _ => Nothing,
    };

    protected override void GoBack()
    {
        switch (_act)
        {
            case Act.Choosing:
                Leave();
                Game1.playSound("bigDeSelect");
                return;
            case Act.Cutting or Act.Cooking:
                Game1.playSound("bigDeSelect");
                Return();
                return;
            case Act.Serving:
                Hurry();
                return;
            case Act.Result:
                Do(KeepAll);
                return;
            case Act.Eating:
                FinishEating();
                return;
        }
    }

    // ------------------------------------------------------------------ the acts
    private double Since => Age - _actSince;

    private void Enter(Act act)
    {
        (_act, _actSince) = (act, Age);
        Over = Nothing;
        Connect();
        Settle();
    }

    /// <summary>The plaque has been pressed: either something is missing, and it is said, or the hands begin.</summary>
    private void Begin()
    {
        if (_act != Act.Choosing || IsLeaving)
            return;
        if (FlourLeft <= 0)
        {
            No(Flour);
            Notice(FlourWords());
            return;
        }
        if (_picked[0] == null)
        {
            No(Slot);
            Notice(I18n.Get(_bag.Count == 0 ? "kitchen.empty" : "kitchen.pick"));
            return;
        }
        Start();
    }

    private static string FlourWords() => I18n.Get("crafts.need", new { item = ItemRegistry.GetDataOrErrorItem(CraftCooking.FlourId).DisplayName });

    /// <summary>To the marble, from the pantry or straight from the table.</summary>
    private void Start()
    {
        if (ItemOf(_picked[0]) is not { } main)
            return;
        _count = Math.Clamp(_count, 1, Math.Max(1, Most));
        Write();
        DropWorks();
        _recipe = new Recipe(_kind, _plate, Morsel.Of(main), ItemOf(_picked[1]) is { } extra ? Morsel.Of(extra) : null);
        _bench = new Bench { Burst = (at, bit, count, strength, tint, lasts) => Burst(Spot(at.X, at.Y), bit, count, strength, tint, lasts) };
        SetBench();
        _chop = new ChopWork(_bench, _recipe);
        _steps = _chop.Steps + KitchenWork.AfterBoard;
        _stars.Clear();
        (_isPressing, _isSkipping, _notice) = (false, false, null);
        _flights.Clear();
        // nobody goes on chatting when there is a knife in between
        _note?.Leave(Now);
        LookAt(KitchenWork.Marble, BoardMs);
        Enter(Act.Boarding);
        Game1.playSound("shwip");
    }

    private void SetBench()
    {
        if (_bench is { } bench)
            (bench.Corner, bench.Px) = (new Vector2(Left, Top), Px);
    }

    private void DropWorks()
    {
        _chop?.Dispose();
        _work?.Dispose();
        _recipe?.Dispose();
        (_chop, _work, _recipe) = (null, null, null);
        _falling.Clear();
    }

    /// <summary>With a gamepad the cursor is still on what was pressed, and there is no time to lose.</summary>
    private void BringHand()
    {
        if (!Game1.options.gamepadControls)
            return;
        Mouse = BoxOf(Hands).Center;
        Game1.setMousePosition(Mouse.X, Mouse.Y, ui_scale: true);
        Point(Hands);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        if (Age >= _nextLook)
        {
            _nextLook = Age + LookEveryMs;
            SeeValley();
        }
        MoveEyes();
        UpdateGuests(past);
        SetBench();
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            if (Age - _flights[i].Since < FlyMs)
                continue;
            if (_flights[i].Lands != Nothing)
                HandWork.Say("woodyStep", 1300, 0.7f);
            _flights.RemoveAt(i);
        }
        if (_heldAt >= 0 && Age - _heldAt > 420)
        {
            // it goes on while the button is held
            _heldAt += 90;
            if (Over is Fewer or More && (Over == More ? _count < Most : _count > 1))
                Change(Over == More ? 1 : -1);
        }

        switch (_act)
        {
            case Act.Boarding when Since >= BoardMs - 60:
                ClearTable();
                Enter(Act.Cutting);
                BringHand();
                break;
            case Act.Cutting or Act.Cooking:
                Work(past);
                break;
            case Act.Returning when Since >= HomeMs - 120:
                DropWorks();
                ClearTable();
                Enter(Act.Choosing);
                break;
            case Act.ToTable or Act.Serving or Act.Result or Act.Eating:
                UpdateTable(past);
                break;
        }
    }

    private void MoveEyes()
    {
        float t = (float)Math.Clamp((Age - _eyeSince) / _eyeMs, 0, 1), eye = MathHelper.Lerp(_eyeFrom, _eyeTo, Ease(t));
        if (MathF.Abs(eye - _eye) < 0.001f)
            return;
        _eye = eye;
        Settle();
        if (!IsLeaving && !_usesKeys && _act is not (Act.Cutting or Act.Cooking))
            Point(At(Mouse.X, Mouse.Y));
    }

    /// <summary>The hands at work: first on the board, then with whatever the dish is cooked with.</summary>
    private void Work(float past)
    {
        if (_heldKey != Keys.None && !Game1.input.GetKeyboardState().IsKeyDown(_heldKey))
            LetGo();
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            Falling fall = _falling[i];
            if (Age - fall.Since < FallMs)
                continue;
            _falling.RemoveAt(i);
            _work?.Take(fall.Bit);
        }
        if (_isSkipping)
        {
            Serve();
            return;
        }
        if (_act == Act.Cutting)
        {
            _chop!.Update(past, ArtHand, _isPressing);
            CountStars();
            if (_chop.IsDone)
                StartCooking();
            return;
        }
        if (_chop is { Exit: < 1f })
            _chop.Exit = Math.Min(1f, _chop.Exit + past / 420f);
        // on the marble, one thing has to go before the other comes
        if (_work!.Stop == KitchenWork.Marble && _chop is { Exit: < 0.7f })
            return;
        _work.Update(past, ArtHand, _isPressing);
        CountStars();
        if (_work.Stop != Stop)
            LookAt(_work.Stop, HearthMs);
        if (_work.IsDone)
            Serve();
    }

    private const double FallMs = 700;

    private void StartCooking()
    {
        LetGo();
        _work = KitchenWork.Of(_bench!, _recipe!, _chop!.Heap);
        _chop.IsHeapGone = true;
        if (_work.Mouth is { } mouth)
        {
            // the pieces go through the air, along with the eyes
            double from = Age + (_work.Stop == KitchenWork.Marble ? 420 : 60);
            for (int i = 0; i < _chop.Heap.Count; i++)
                _falling.Add(new Falling { Bit = _chop.Heap[i], To = mouth, Since = from + i * 55 });
        }
        if (_work.Stop == KitchenWork.Hearth)
            LookAt(_work.Stop, HearthMs);
        Enter(Act.Cooking);
        BringHand();
        Game1.playSound("shwip");
    }

    /// <summary>Back to the pantry.</summary>
    private void Return()
    {
        LetGo();
        _note = null;
        Refresh();
        LookAt(Pantry, HomeMs);
        Enter(Act.Returning);
    }

    /// <summary>The hands know more and the bag has less: everything is looked at again.</summary>
    private void Refresh()
    {
        Learn();
        ReadBag();
        FindLoved();
        for (int ring = 1; ring >= 0; ring--)
        {
            if (_picked[ring] != null && Have(_picked[ring]) == 0)
                _picked[ring] = null;
        }
        if (_picked[0] == null && _picked[1] != null)
            (_picked[0], _picked[1]) = (_picked[1], null);
        Renew();
    }

    protected override void Finish()
    {
        HandOut();
        StopRecord();
        DropWorks();
        ClearTable();
        _picture?.Dispose();
        _picture = null;
    }
}
