using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The workshop: a long room with a real thing for every trade and, on each of them, the last piece you made there. The
/// room is wider than the window and looks to where the cursor goes; you and whoever is with you walk to what is pointed
/// at. A click dives into it, and when that is over the workshop is still there.
/// </summary>
internal sealed partial class ShopRoom : PaintedRoom
{
    internal const int Arch = 0, Form = 1, Sewing = 2, Kite = 3, Block = 4, Window = 5, Cobbler = 6, Loom = 7, Toys = 8, Jeweller = 9, Orders = 10, Oven = 11, Stove = 12,
        Lectern = 13, Counter = 14, Clock = 15, Friend = 20, Pet = 24, Close = 30;

    /// <summary>How long the room is, in squares of the art.</summary>
    internal const int Length = 548;

    private const int Things = 16;

    /// <summary>What can be touched in the room: the trade that is worked there, if any, and its place.</summary>
    private static readonly (string Trade, Rectangle Place)[] Stations =
    {
        ("", new Rectangle(9, 36, 42, 84)), ("shirt", new Rectangle(57, 54, 42, 84)), ("pants", new Rectangle(104, 68, 60, 66)), ("kite", new Rectangle(108, 12, 44, 54)),
        ("hat", new Rectangle(172, 46, 28, 90)), ("glass", new Rectangle(206, 8, 68, 92)), ("boots", new Rectangle(212, 83, 58, 56)), ("rug", new Rectangle(282, 60, 62, 74)),
        ("toy", new Rectangle(282, 5, 62, 54)), ("ring", new Rectangle(352, 66, 56, 69)), ("", new Rectangle(352, 12, 56, 44)), ("treat", new Rectangle(414, 45, 66, 88)),
        ("", new Rectangle(486, 66, 52, 70)), ("", new Rectangle(134, 116, 44, 62)), ("", new Rectangle(3, 128, 60, 50)), ("", new Rectangle(171, 17, 27, 27)),
    };

    /// <summary>From the nearest to the farthest: whatever is in front gets the click.</summary>
    private static readonly int[] Nearest = { Counter, Lectern, Form, Stove, Cobbler, Sewing, Block, Jeweller, Oven, Loom, Toys, Orders, Kite, Window, Arch, Clock };

    /// <summary>Where to go back when what was opened from the workshop closes, for each screen.</summary>
    private static readonly PerScreen<(int From, bool ByKeys, GameLocation Place)?> Back = new();

    private readonly Dictionary<int, ShowPiece> _pieces = new();
    private readonly int[] _levels = new int[Things];
    private readonly ShowPiece? _heldPiece;
    private readonly int _toSell, _notes;
    private readonly bool _hasNews, _hasReady;
    private float _pan;
    private bool _usesKeys, _isDiving;
    private int _divesAt = Nothing;
    private double _diveSince, _overSince;

    // ------------------------------------------------------------------ opening
    /// <param name="from">What one comes back from, if the workshop was already open a moment ago.</param>
    /// <param name="byKeys">Whether that was chosen with the keys, to go on with them.</param>
    internal static void Open(int from = Nothing, bool byKeys = false)
    {
        if (CraftsModule.Registry == null || !Context.IsWorldReady)
            return;
        Back.Value = null;
        Game1.activeClickableMenu = new ShopRoom(from, byKeys);
    }

    /// <summary>The workshop is not waiting any more: what was opened from it goes on in the world.</summary>
    internal static void Forget() => Back.Value = null;

    /// <summary>What was opened from here has been closed: the workshop comes back, unless the world has gone on without it.</summary>
    internal static void Watch()
    {
        if (Back.Value is not { } back || Game1.activeClickableMenu != null)
            return;
        Back.Value = null;
        if (Context.IsWorldReady && ReferenceEquals(Game1.currentLocation, back.Place) && !Game1.eventUp && !Game1.dialogueUp && !Game1.isWarping && !Game1.fadeToBlack
            && !Game1.newDay && !Game1.isFestival() && Game1.currentMinigame == null && Game1.player.health > 0)
        {
            Open(back.From, back.ByKeys);
        }
    }

    private ShopRoom(int from, bool byKeys)
    {
        Farmer me = Game1.player;
        CraftRegistry registry = CraftsModule.Registry!;
        OrderBook.Begin();
        (_notes, _hasNews) = (OrderBook.Notes.Count, OrderBook.HasNews);
        foreach (Order order in OrderBook.Notes)
            _hasReady |= OrderBook.Fitting(order).Count > 0;
        for (int id = 0; id < Stations.Length; id++)
        {
            if (registry.FindTrade(Stations[id].Trade) is not { } trade)
                continue;
            _levels[id] = CraftsModule.LevelFor(CraftsModule.Made(me, trade));
            (int wide, int tall) = id == Sewing ? (30, 34) : (42, 28);
            _pieces[id] = ShowPiece.Of(trade, CraftsModule.LastOf(me, trade) ?? CraftDesign.Blank(0, trade.Width, trade.Height), wide, tall);
        }
        _levels[Stove] = CraftsModule.LevelFor(CraftCooking.Made(me));
        // the finished pieces of the bag wait for their price: on the counter is the one in the hand, or the first of them
        foreach (Item? item in me.Items)
        {
            if (item == null || CraftRegistry.IsLive(item.ItemId) || !registry.TryRead(item.ItemId, out ICraftTrade its, out CraftDesign design, out _))
                continue;
            if (_toSell++ > 0 && !ReferenceEquals(item, me.CurrentItem))
                continue;
            _heldPiece?.Dispose();
            _heldPiece = ShowPiece.Of(its, design, 26, 22);
        }

        LookOutside();
        ComeIn(from);
        Arrange();
        _pan = Math.Clamp((from == Nothing ? 240f : Stations[from].Place.Center.X) - Visible / 2f, 0f, Range);
        SettlePlace();
        if (from != Nothing)
            _divesAt = from;
        else
            Title = I18n.Get("shop.title", new { name = me.displayName });
        if (byKeys || Game1.options.SnappyMenus)
        {
            _usesKeys = true;
            Mouse = new Point(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
            Point(from == Nothing ? Form : from);
            FollowWithHand();
        }
        Game1.playSound(from == Nothing ? "doorCreak" : "woodyStep");
        if (from == Nothing)
            Greet();
    }

    // ------------------------------------------------------------------ where everything is
    /// <summary>How much of the room is seen at once, in squares.</summary>
    private float Visible => width / (float)Px;

    private float Range => Math.Max(0f, Length - Visible);

    protected override void Arrange()
    {
        base.Arrange();
        _pan = Math.Clamp(_pan, 0f, Range);
        SettlePlace();
    }

    /// <summary>The room is where the eyes are: everything that can be touched moves with it.</summary>
    private void SettlePlace()
    {
        Left = Range > 0f ? -(int)MathF.Round(_pan * Px) : (width - Length * Px) / 2;
        foreach (ClickableComponent thing in allClickableComponents)
            thing.bounds = BoxOf(thing.myID);
    }

    protected override void Tell(List<int> things)
    {
        things.Add(Close);
        things.AddRange(Nearest);
        if (_pet != null)
            things.Add(Pet);
        // people walk about: they never take the click from a thing that is behind them
        for (int i = 0; i < _friends.Count; i++)
            things.Add(Friend + i);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        >= 0 and < Things => Box(Stations[id].Place.X, Stations[id].Place.Y, Stations[id].Place.Width, Stations[id].Place.Height),
        >= Friend and < Friend + MostFriends => id - Friend < _friends.Count ? Box((int)_friends[id - Friend].X - 10, FeetRow - 60, 20, 58) : Rectangle.Empty,
        Pet => Box(PetSpot.X - 20, PetSpot.Y - 18, 40, 24),
        Close => new Rectangle(width - 17 * Px, Math.Max(0, Top) + Px, 14 * Px, 13 * Px),
        _ => Rectangle.Empty,
    };

    // ------------------------------------------------------------------ the life of the room
    /// <summary>
    /// The room looks to where the cursor is: at the left of the window, its left end. It depends on nothing else, so what is
    /// pointed at does not run away from the hand. With the keys, it looks at what they have chosen.
    /// </summary>
    private float Goal
    {
        get
        {
            if (_usesKeys)
                return Over is Nothing or Close ? _pan : Math.Clamp((BoxOf(Over).Center.X - Left) / (float)Px - Visible / 2f, 0f, Range);
            return Mouse.X < 0 ? _pan : Math.Clamp((Mouse.X / (float)Math.Max(1, width) - 0.12f) / 0.76f, 0f, 1f) * Range;
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        float past = (float)time.ElapsedGameTime.TotalMilliseconds, goal = _isDiving ? _pan : Goal, before = _pan;
        _pan = MathF.Abs(goal - _pan) < 0.05f ? goal : _pan + (goal - _pan) * (1f - MathF.Exp(-past * 0.0062f));
        UpdateFolk(time);
        if (_pan != before || _friends.Count > 0)
            SettlePlace();
        if (_pan == before)
            return;
        if (_usesKeys)
            FollowWithHand();
        else if (!IsLeaving)
            Point(At(Mouse.X, Mouse.Y));
    }

    /// <summary>With a gamepad the cursor stays on what was chosen while the room moves under it.</summary>
    private void FollowWithHand()
    {
        if (Over == Nothing || !Game1.options.gamepadControls)
            return;
        Mouse = Hand;
        Game1.setMousePosition(Mouse.X, Mouse.Y, ui_scale: true);
    }

    public override void performHoverAction(int x, int y)
    {
        // where the hand was put is not exactly where it is read
        if (_usesKeys && Math.Abs(Mouse.X - x) <= 2 && Math.Abs(Mouse.Y - y) <= 2)
            return;
        if (Mouse.X != x || Mouse.Y != y)
            _usesKeys = false;
        base.performHoverAction(x, y);
    }

    protected override void Step(int x, int y)
    {
        _usesKeys = true;
        base.Step(x, y);
    }

    protected override void Point(int over)
    {
        if (over == Over)
            return;
        Over = over;
        _overSince = Age;
        if (over != Nothing)
            Greets(over);
    }

    // ------------------------------------------------------------------ what each thing does
    protected override void Do(int id)
    {
        switch (id)
        {
            case Close:
                GoBack();
                return;
            case Pet:
                Purr();
                return;
            case Clock:
                Sing();
                return;
            case Lectern:
                Go(id, CraftsModule.OpenBook);
                return;
            case Stove:
                Go(id, CraftCooking.Open);
                return;
            case Orders:
                Go(id, OrderBoard.Open);
                return;
            case Counter:
                Go(id, PriceCounter.Open);
                return;
            case Arch:
                Fit(_friends.Find(static friend => WardrobeModule.CanWear(friend.Who, out _)), id);
                return;
            case >= Friend and < Friend + MostFriends:
                if (id - Friend < _friends.Count)
                    Fit(_friends[id - Friend], id);
                return;
        }
        if (id is >= 0 and < Things && CraftsModule.Registry?.FindTrade(Stations[id].Trade) is { } trade)
            Go(id, () => CraftsModule.OpenTable(trade));
    }

    /// <summary>To the fitting room with somebody; whoever cannot change clothes stays as they are.</summary>
    private void Fit(Walker? friend, int id)
    {
        if (friend?.Who is not { } who || !WardrobeModule.CanWear(who, out _))
        {
            No(id);
            return;
        }
        // they come out of there to the world, wearing it
        Go(id, () => FittingMenu.Open(who), comesBack: false);
    }

    /// <summary>The eyes go into a thing, and there it is.</summary>
    private void Go(int id, Action open, bool comesBack = true)
    {
        if (IsLeaving)
            return;
        (_divesAt, _diveSince, _isDiving) = (id, Age, true);
        Game1.playSound("shwip");
        GameLocation place = Game1.currentLocation;
        Leave(() =>
        {
            open();
            if (ReferenceEquals(Game1.activeClickableMenu, this))
                exitThisMenuNoSound();
            else if (comesBack)
                Back.Value = (id, _usesKeys, place);
        });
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
        HandWork.Hush(ref _hum);
        foreach (ShowPiece piece in _pieces.Values)
            piece.Dispose();
        _pieces.Clear();
        _heldPiece?.Dispose();
        _magnified?.Dispose();
    }
}
