using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// Your counter, where the pieces you made get their price. The piece goes on one side of the scale and the gold on the other;
/// on the other side of the counter half the town plays the customers and raises a paddle, as many of every ten as would
/// really buy it on a trip. The crank of the till ties the tag.
/// </summary>
internal sealed partial class PriceCounter : PaintedRoom
{
    internal const string TillCue = "juxxan.valleybuddies_till", DingCue = "juxxan.valleybuddies_ding", ClinkCue = "juxxan.valleybuddies_clink", DoorCue = "juxxan.valleybuddies_door";

    private const int Cell = 0, Cells = 6, Before = 40, After = 41, Show = 50, Purse = 51, Coins = 52, Key = 60, Crank = 65, Bell = 66, Slate = 67, Sign = 68, Close = 90, Folk = 100;

    private const double LookEveryMs = 1000, HoldMs = 420, AgainMs = 90, CoinMs = 300, PullMs = 900, NextMs = 2100, SignMs = 360, FirstMs = 620;

    /// <summary>What each key of the till adds, in coins; the one of the middle goes back to the usual price.</summary>
    private static readonly int[] KeyCoins = { -5, -1, 0, 1, 5 };

    /// <summary>One of your pieces, with what its tag asks for.</summary>
    private sealed class Good : IDisposable
    {
        private ShowPiece? _look;
        private int _best;

        internal Good(Item item, ICraftTrade trade, CraftDesign design)
        {
            (Item, Trade, Design, Usual) = (item, trade, design, CraftTags.BaseOf(trade, design));
            int own = CraftTags.Read(item);
            (Ask, IsTied) = (CraftTags.Clamp(own, Usual), own > 0);
        }

        internal Item Item { get; }

        internal ICraftTrade Trade { get; }

        private CraftDesign Design { get; }

        internal int Quality => Design.Quality;

        internal int Usual { get; }

        /// <summary>What a coin of the scale is worth.</summary>
        internal int Step => CraftTags.Step(Usual);

        internal int Ask;

        /// <summary>Whether its price has been put on a tag, here or another day.</summary>
        internal bool IsTied;

        internal ShowPiece Look => _look ??= ShowPiece.Of(Trade, Design, 40, 30);

        internal double OddsAt(int ask) => CraftTags.BuyerOdds(ask, Usual, Quality);

        /// <summary>The price that brings the most in the long run, of those that can be asked for coin by coin.</summary>
        internal int Best
        {
            get
            {
                if (_best > 0)
                    return _best;
                double most = 0;
                for (int coins = -12; coins <= 44; coins++)
                {
                    int ask = CraftTags.Clamp(Math.Max(1, Usual + coins * Step), Usual);
                    if (OddsAt(ask) * ask > most + 0.5)
                        (most, _best) = (OddsAt(ask) * ask, ask);
                }
                return _best;
            }
        }

        public void Dispose() => _look?.Dispose();
    }

    private readonly List<Good> _goods = new();
    private int _at = Nothing, _page, _next = Nothing;
    private double _comesSince = FirstMs, _leavesSince = -9999, _touchedAt, _changedAt = -9999, _crankAt = -9999, _bellAt = -9999, _signAt = double.MaxValue, _pressedAt = -9999, _nextLook = LookEveryMs;
    private Good? _leaves;
    private int _pressed = Nothing;
    private bool _isComing;

    // the gold on the scale
    private readonly List<(Vector2 From, Vector2 To, double Since, bool IsIn)> _air = new();
    private int _coins;
    private double _nextCoin;
    private Vector2? _fromHand;
    private float _tilt, _tiltSpeed;

    // the figures of the till: which part of its strip each reel shows
    private const int Reels = 6, ReelCells = 11, NoFigure = 10;
    private readonly float[] _reels = new float[Reels];
    private int _rolls = 1;

    // the tag that is tied, and the one that falls when the price is another one
    private double _fallsAt = -9999;
    private string _tagText = string.Empty, _fallen = string.Empty;

    // what the hand holds
    private int _grabbed = Nothing;
    private double _grabbedSince, _againAt;
    private bool _isCarried, _hasRepeated;
    private Keys _heldKey;

    // ------------------------------------------------------------------ opening
    /// <summary>With the piece of the hand on the scale or, without one, the first of the bag that has no price of its own.</summary>
    internal static void Open()
    {
        if (CraftsModule.Registry != null && Context.IsWorldReady)
            Game1.activeClickableMenu = new PriceCounter();
    }

    private PriceCounter()
    {
        SeeValley();
        ReadBag();
        _isComing = Shown != null;
        Array.Fill(_reels, NoFigure);
        Title = I18n.Get("counter.title", new { name = Game1.player.displayName });
        ComeIn();
        Arrange();
        Reckon();
        Consult(isNew: true);
        if (Game1.options.SnappyMenus)
        {
            Mouse = new Point(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
            Point(Shown == null ? Close : Purse);
        }
        Game1.playSound("doorCreak");
    }

    /// <summary>Everything of the bag that you made with your hands and can be sold.</summary>
    private void ReadBag()
    {
        Item? held = Game1.player.CurrentItem;
        foreach (Item? item in Game1.player.Items)
        {
            if (item == null || CraftRegistry.IsLive(item.ItemId) || !CraftsModule.Registry!.TryRead(item.ItemId, out ICraftTrade trade, out CraftDesign design, out _))
                continue;
            if (ReferenceEquals(item, held))
                _at = _goods.Count;
            _goods.Add(new Good(item, trade, design));
        }
        if (_at == Nothing && _goods.Count > 0)
            _at = Math.Max(0, _goods.FindIndex(static good => !good.IsTied));
        _page = Math.Max(0, _at) / Cells;
    }

    /// <summary>The piece that is on the scale.</summary>
    private Good? Shown => _at >= 0 && _at < _goods.Count ? _goods[_at] : null;

    private int Pages => Math.Max(1, (_goods.Count + Cells - 1) / Cells);

    private Good? InCell(int id) => _page * Cells + id - Cell is var at && at < _goods.Count ? _goods[at] : null;

    // ------------------------------------------------------------------ where everything is
    protected override void Tell(List<int> things)
    {
        things.Add(Close);
        for (int i = 0; i < KeyCoins.Length; i++)
            things.Add(Key + i);
        things.Add(Crank);
        things.Add(Purse);
        things.Add(Coins);
        things.Add(Show);
        if (Pages > 1)
        {
            things.Add(Before);
            things.Add(After);
        }
        for (int i = 0; i < Cells && InCell(Cell + i) != null; i++)
            things.Add(Cell + i);
        things.Add(Bell);
        // those of the first row are in front of the others
        for (int i = _folk.Count - 1; i >= 0; i--)
        {
            if (IsHere(_folk[i]))
                things.Add(Folk + i);
        }
        things.Add(Slate);
        things.Add(Sign);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        >= Cell and < Cell + Cells => Box(CellAt(id).X, CellAt(id).Y, 17, 17),
        Before => Box(4, 155, 13, 11),
        After => Box(45, 155, 13, 11),
        Show => Box(71, 100, 48, 44),
        Purse => Box(204, 125, 28, 30),
        Coins => Box(153, 108, 49, 36),
        >= Key and < Key + 5 => Box(TillAt.X + 11 + (id - Key) * 11, TillAt.Y + 32, 11, 18),
        Crank => Box(TillAt.X + 74, TillAt.Y + 12, 16, 34),
        Bell => Box(BellAt.X, BellAt.Y - 1, 17, 16),
        Slate => Box(127, 0, 66, 25),
        Sign => Box(147, 32, 26, 22),
        Close => new Rectangle(width - 17 * Px, Math.Max(0, Top) + Px, 14 * Px, 13 * Px),
        >= Folk when id - Folk < _folk.Count => BoxOf(_folk[id - Folk]),
        _ => Rectangle.Empty,
    };

    private static readonly Point TillAt = new(230, 91), BellAt = new(59, 108), PurseAt = new(204, 125), ScaleAt = new(136, 143);

    private static Point CellAt(int id) => new(5 + 17 * ((id - Cell) % 3), 119 + 18 * ((id - Cell) / 3));

    private Vector2 MiddleOf(int id) => new(BoxOf(id).Center.X, BoxOf(id).Center.Y);

    protected override void Point(int over)
    {
        if (over == Over)
            return;
        Over = over;
        if (over is not (Nothing or Slate or Show or Coins) && over < Folk)
            Game1.playSound("smallSelect");
    }

    protected override int Natural => Shown == null ? Nothing : Crank;

    // ------------------------------------------------------------------ what each thing does
    private static bool IsShift => Game1.input.GetKeyboardState().IsKeyDown(Keys.LeftShift);

    protected override void Do(int id)
    {
        _touchedAt = Age;
        switch (id)
        {
            case Close:
                GoBack();
                return;
            case Sign:
                // it is turned around, and then the shop closes
                if (_signAt > Age)
                {
                    _signAt = Age;
                    HandWork.Say("shwip", 900, 0.7f);
                }
                return;
            case >= Cell and < Cell + Cells:
                Select(_page * Cells + id - Cell);
                return;
            case Before or After:
                Turn(id == After ? 1 : -1);
                return;
            case Bell:
                Ring();
                return;
            case >= Folk:
                Ask(id - Folk);
                return;
        }
        if (Shown is not { } good)
        {
            No(id);
            Grumble();
            return;
        }
        switch (id)
        {
            case Purse:
                Change(IsShift ? 5 : 1, id);
                return;
            case Coins:
                Change(IsShift ? -5 : -1, id);
                return;
            case >= Key and < Key + 5:
                (_pressed, _pressedAt) = (id, Age);
                HandWork.Say("metal_tap", 1500 + (id - Key) * 90, 0.45f);
                if (KeyCoins[id - Key] is var coins and not 0)
                    Change(coins, id);
                else if (!SetAsk(good.Usual))
                    Shake(id);
                return;
            case Crank:
                Tie(good);
                return;
            case Slate:
                _changedAt = Age;
                HandWork.Say("sandyStep", 1700, 0.5f);
                return;
            case Show:
                _tiltSpeed -= 0.5f;
                HandWork.Say("dwop", 1400, 0.5f);
                return;
        }
    }

    /// <summary>So many coins more, or less: always to a whole number of them from the usual price.</summary>
    private void Change(int coins, int id)
    {
        if (Shown is not { } good)
            return;
        _touchedAt = Age;
        int now = (int)Math.Round((good.Ask - good.Usual) / (double)good.Step) + coins;
        if (SetAsk(CraftTags.Clamp(Math.Max(1, good.Usual + now * good.Step), good.Usual)))
            return;
        // there is no lower or higher price than that
        if (SinceShake(id) > 260)
            No(id);
    }

    /// <returns>Whether the price is another one now.</returns>
    private bool SetAsk(int ask)
    {
        if (Shown is not { } good || ask == good.Ask)
            return false;
        _rolls = Math.Sign(ask - good.Ask);
        good.Ask = ask;
        if (good.IsTied)
        {
            // what the tag says is not true any more
            good.IsTied = false;
            (_fallen, _fallsAt) = (_tagText, Age);
            HandWork.Say("shwip", 700, 0.5f);
        }
        Reckon();
        Consult();
        return true;
    }

    /// <summary>The next piece goes on the scale; the one that was there goes back to its velvet, with whatever price it had.</summary>
    private void Select(int index)
    {
        if (index < 0 || index >= _goods.Count)
            return;
        _next = Nothing;
        if (index == _at)
        {
            _tiltSpeed -= 0.5f;
            HandWork.Say("dwop", 1400, 0.5f);
            return;
        }
        Keep();
        (_leaves, _leavesSince, _at, _comesSince, _fallsAt, _isComing) = (Shown, Age, index, Age, -9999, true);
        _rolls = 1;
        if (_page != index / Cells)
        {
            _page = index / Cells;
            Connect();
        }
        HandWork.Say("shwip", 1200, 0.8f);
        Reckon();
        Consult(isNew: true);
    }

    private void Turn(int way)
    {
        if (Pages < 2)
            return;
        _page = (_page + way + Pages) % Pages;
        Game1.playSound("shwip");
        Connect();
    }

    /// <summary>The price is written on the piece, whether its tag has been tied or not.</summary>
    private void Keep()
    {
        if (Shown is { } good)
            CraftTags.Write(good.Item, good.Ask, good.Usual);
    }

    /// <summary>The crank goes down, the drawer comes out, and the tag flies to its piece.</summary>
    private void Tie(Good good)
    {
        if (Age - _crankAt < PullMs)
            return;
        Keep();
        (good.IsTied, _crankAt, _tagText) = (true, Age, PriceText(good.Ask));
        if (Game1.soundBank?.Exists(TillCue) == true)
            HandWork.Say(TillCue);
        else
            Game1.playSound("purchaseClick");
        Celebrate();
        Notice(I18n.Get("counter.done", new { gold = good.Ask }));
        // the next one that nobody has priced comes by itself, if the hands stay still
        _next = Nothing;
        for (int i = 1; i < _goods.Count && _next == Nothing; i++)
        {
            if (!_goods[(_at + i) % _goods.Count].IsTied)
                _next = (_at + i) % _goods.Count;
        }
    }

    // ------------------------------------------------------------------ the hand
    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (IsLeaving || _grabbed != Nothing)
            return;
        Mouse = new Point(x, y);
        int id = At(x, y);
        if (id == Nothing)
            return;
        // coins can be carried, and so can what is in the tray; what is held goes on and on
        if (Shown != null && (id is Purse or Coins or >= Key and < Key + 5) || id is >= Cell and < Cell + Cells)
        {
            (_grabbed, _grabbedSince, _againAt, _isCarried, _hasRepeated) = (id, Age, Age + HoldMs, false, false);
            if (id >= Key)
                Do(id);
            return;
        }
        Do(id);
    }

    public override void leftClickHeld(int x, int y)
    {
        Mouse = new Point(x, y);
        _isCarried |= _grabbed is not (Nothing or >= Key) && !BoxOf(_grabbed).Contains(Mouse);
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (_grabbed == Nothing)
            return;
        Mouse = new Point(x, y);
        int id = _grabbed;
        bool isCarried = _isCarried;
        (_grabbed, _isCarried) = (Nothing, false);
        if (IsLeaving || id >= Key)
            return;
        if (!isCarried)
        {
            if (!_hasRepeated)
                Do(id);
            return;
        }
        var hand = new Vector2(x, y);
        switch (id)
        {
            case Purse when IsOnScale(hand, 1):
                _fromHand = hand;
                Change(1, Purse);
                break;
            case Purse:
                _air.Add((hand, PurseMouth, Age, false));
                break;
            case Coins when !IsOnScale(hand, 1):
                _fromHand = hand;
                Change(-1, Coins);
                break;
            case >= Cell and < Cell + Cells when IsOnScale(hand, -1):
                Do(id);
                break;
        }
    }

    /// <summary>Whether something is let go over one of the pans: -1 the one of the piece, 1 the one of the gold.</summary>
    private bool IsOnScale(Vector2 hand, int side)
    {
        Vector2 pan = PanAt(side);
        return Math.Abs(hand.X - pan.X) < 34f * Px && hand.Y > pan.Y - 48f * Px && hand.Y < pan.Y + 26f * Px;
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (!IsLeaving && _grabbed == Nothing && At(x, y) is Coins or Purse && Shown != null)
            Change(IsShift ? -5 : -1, Coins);
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (IsLeaving || _grabbed != Nothing)
            return;
        if (Over is >= Cell and < Cell + Cells or Before or After)
            Turn(direction > 0 ? -1 : 1);
        else
            Change(Math.Sign(direction) * (IsShift ? 5 : 1), direction > 0 ? Purse : Coins);
    }

    public override void receiveKeyPress(Keys key)
    {
        if (!IsLeaving && _grabbed == Nothing && !IsFromPad(key))
        {
            switch (key)
            {
                case Keys.OemPlus or Keys.Add or Keys.OemMinus or Keys.Subtract:
                    (_heldKey, _againAt) = (key, Age + HoldMs);
                    Press(key);
                    return;
                case Keys.PageUp or Keys.PageDown:
                    Change(key == Keys.PageUp ? 5 : -5, key == Keys.PageUp ? Purse : Coins);
                    return;
                case Keys.Home:
                    Do(Key + 2);
                    return;
                case Keys.Tab when _goods.Count > 1:
                    _touchedAt = Age;
                    Select((_at + (IsShift ? -1 : 1) + _goods.Count) % _goods.Count);
                    return;
            }
        }
        base.receiveKeyPress(key);
    }

    private void Press(Keys key)
    {
        bool isMore = key is Keys.OemPlus or Keys.Add;
        Change((isMore ? 1 : -1) * (IsShift ? 5 : 1), isMore ? Purse : Coins);
    }

    /// <summary>The shoulders of a gamepad change the price from wherever the cursor is.</summary>
    public override void receiveGamePadButton(Buttons button)
    {
        if (IsLeaving)
            return;
        switch (button)
        {
            case Buttons.LeftShoulder or Buttons.RightShoulder:
                Change(button == Buttons.RightShoulder ? 1 : -1, button == Buttons.RightShoulder ? Purse : Coins);
                return;
            case Buttons.LeftTrigger or Buttons.RightTrigger:
                Change(button == Buttons.RightTrigger ? 5 : -5, button == Buttons.RightTrigger ? Purse : Coins);
                return;
        }
        base.receiveGamePadButton(button);
    }

    // ------------------------------------------------------------------ the life of the counter
    public override void update(GameTime time)
    {
        base.update(time);
        float past = Math.Min(50f, (float)time.ElapsedGameTime.TotalMilliseconds);
        if (Age >= _nextLook)
        {
            _nextLook = Age + LookEveryMs;
            SeeValley();
        }
        Repeat();
        UpdateCoins();
        UpdateScale(past / 1000f);
        UpdateReels(past / 1000f);
        UpdateFolk(past);
        if (_isComing && Age - _comesSince >= CarryMs)
        {
            _isComing = false;
            _tiltSpeed -= 0.8f;
            HandWork.Say("thudStep", 1500, 0.45f);
        }
        if (Age - _signAt > SignMs + 90)
            GoBack();
        if (_next != Nothing && Age - _crankAt > NextMs && !IsLeaving)
        {
            int next = _next;
            _next = Nothing;
            if (_touchedAt <= _crankAt)
                Select(next);
        }
    }

    /// <summary>What is kept pressed goes on.</summary>
    private void Repeat()
    {
        if (_heldKey != Keys.None)
        {
            if (!Game1.input.GetKeyboardState().IsKeyDown(_heldKey))
                _heldKey = Keys.None;
            else if (Age >= _againAt)
            {
                _againAt = Age + AgainMs;
                Press(_heldKey);
            }
        }
        if (_grabbed is not (Purse or Coins or >= Key and < Key + 5) || _isCarried || Age < _againAt || _grabbed == Key + 2 || !BoxOf(_grabbed).Contains(Mouse))
            return;
        _againAt = Age + AgainMs;
        _hasRepeated = true;
        Do(_grabbed);
    }

    /// <summary>How many coins the price is.</summary>
    private int CoinsAsked => Shown is { } good ? Math.Max(1, (int)Math.Round(good.Ask / (double)good.Step)) : 0;

    private Vector2 PurseMouth => Spot(PurseAt.X + 15.5f, PurseAt.Y + 7f);

    /// <summary>The coins go one by one from the purse to the scale and back, until there are as many as the price asks for.</summary>
    private void UpdateCoins()
    {
        int coming = 0;
        for (int i = _air.Count - 1; i >= 0; i--)
        {
            if (Age - _air[i].Since < CoinMs)
            {
                coming += _air[i].IsIn ? 1 : 0;
                continue;
            }
            if (_air[i].IsIn)
            {
                _coins++;
                _tiltSpeed += 0.22f;
            }
            HandWork.Say(ClinkCue, 1100 + Game1.random.Next(5) * 60, _air[i].IsIn ? 0.55f : 0.3f);
            _air.RemoveAt(i);
        }
        int away = CoinsAsked - _coins - coming;
        if (away == 0 || Age < _nextCoin)
            return;
        // when there are many, they rain
        _nextCoin = Age + Math.Clamp(420.0 / Math.Abs(away), 16, 80);
        if (away > 0)
        {
            _air.Add((_fromHand ?? PurseMouth, CoinAt(_coins + coming), Age, true));
            _fromHand = null;
        }
        else if (_coins > 0)
        {
            _coins--;
            _air.Add((_fromHand ?? CoinAt(_coins), PurseMouth, Age, false));
            _fromHand = null;
        }
    }

    /// <summary>The scale is level at the usual price: a dearer piece needs more gold on the other side.</summary>
    private void UpdateScale(float past)
    {
        float goal = Shown == null ? 0f : Math.Clamp(MathF.Log2(Math.Max(1, _coins) / 20f) * 0.085f, -0.15f, 0.145f);
        _tiltSpeed += ((goal - _tilt) * 105f - _tiltSpeed * 5.4f) * past;
        _tilt = Math.Clamp(_tilt + _tiltSpeed * past, -0.19f, 0.19f);
    }

    /// <summary>The figures roll up when it gets dearer and down when it gets cheaper, and stop one after another.</summary>
    private void UpdateReels(float past)
    {
        string price = Shown is { } good ? good.Ask.ToString() : string.Empty;
        for (int i = 0; i < Reels; i++)
        {
            int at = price.Length - Reels + i;
            float goal = at < 0 ? NoFigure : price[at] - '0', left = ((_rolls > 0 ? goal - _reels[i] : _reels[i] - goal) % ReelCells + ReelCells) % ReelCells;
            if (left is < 0.03f or > ReelCells - 0.03f)
            {
                _reels[i] = goal;
                continue;
            }
            float step = Math.Min(left, Math.Clamp(left * (7f + i), 5f, 34f) * past);
            _reels[i] = ((_reels[i] + _rolls * step) % ReelCells + ReelCells) % ReelCells;
        }
    }

    protected override void GoBack()
    {
        if (IsLeaving)
            return;
        Game1.playSound("doorClose");
        Leave();
    }

    protected override void Finish()
    {
        Keep();
        foreach (Good good in _goods)
            good.Dispose();
    }
}
