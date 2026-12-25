using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The board of the workshop, where the neighbours pin what they want made: a photo, a few words and a drawing with
/// crayons. A note is taken down to be read; from there one goes to the table with everything ready, or the finished piece
/// is wrapped and put in the letterbox. Under the board hang the last ones that made somebody happy.
/// </summary>
internal sealed partial class OrderBoard : PaintedRoom
{
    // what can be touched: the notes are 0 to 2, the pieces that hang 10 to 17
    internal const int Note = 0, Hanging = 10, Letterbox = 20, Slate = 21, Close = 30, Table = 40, Send = 41, Refuse = 42, Back = 43, Which = 44, Sheet = 45, Purse = 46;

    internal const string BitsAsset = "assets/workshop/orders_bits.png";

    /// <summary>The recordings of a pin that goes into the cork and of a crayon on paper.</summary>
    internal const string PinCue = "juxxan.valleybuddies_pin", CrayonCue = "juxxan.valleybuddies_crayon";

    private const double UnpinMs = 300, HangMs = 200, FlyMs = 440, LetterMs = 22, SayMs = 5200;

    private enum Scene { None, Wrapping, Away }

    /// <summary>A note and its place on the board.</summary>
    private sealed class Leaf : IDisposable
    {
        internal Leaf(Order order, ICraftTrade trade, int place, double pinnedAt)
        {
            (Order, Trade, Place, PinnedAt) = (order, trade, place, pinnedAt);
            Cut = order.Drawn(CraftsModule.MoldsOpen(Game1.player, trade));
            Small = OrderSketch.Of(order, trade, Cut, 32);
            IsPinned = pinnedAt < 0;
            if (IsPinned)
                Small.Go(1f);
        }

        internal Order Order { get; }

        internal ICraftTrade Trade { get; }

        internal int Place { get; }

        /// <summary>The cut they have drawn.</summary>
        internal int Cut { get; }

        internal OrderSketch Small { get; }

        /// <summary>When it reaches the board; before the beginning if it was already there.</summary>
        internal double PinnedAt { get; }

        internal bool IsPinned { get; set; }

        /// <summary>Whether there is something in the bag that is what they want.</summary>
        internal bool HasReady { get; set; }

        public void Dispose() => Small.Dispose();
    }

    private readonly List<Leaf> _leaves = new();
    private readonly List<(ShowPiece Piece, string Name, string Who)> _line = new();
    private readonly Dictionary<string, Texture2D?> _faces = new();
    private double _overSince, _saidAt = -10000, _hungAt = -10000;
    private string _said = string.Empty;

    // the note that is being read
    private Leaf? _open;
    private double _openAt, _shutAt = -1, _scratchAt;
    private OrderSketch? _drawing;
    private double _drawingAt;
    private CloudText? _words;
    private int _letters, _spoken;
    private bool _isDrawingPinned;
    private NPC? _voice;
    private List<OrderBook.Candidate> _pieces = new();
    private int _chosen;
    private ShowPiece? _shown;

    // ------------------------------------------------------------------ opening
    internal static void Open() => OpenAt(null);

    /// <param name="order">The note to begin with, already in the hand.</param>
    internal static void OpenAt(Order? order)
    {
        if (CraftsModule.Registry == null || !Context.IsWorldReady)
            return;
        Game1.activeClickableMenu = new OrderBoard(order);
    }

    private OrderBoard(Order? first)
    {
        OrderBook.Begin();
        int news = 0;
        foreach (Order order in OrderBook.Notes)
        {
            if (CraftsModule.Registry!.FindTrade(order.Trade) is { } trade && _leaves.Count < OrderBook.Most)
                _leaves.Add(new Leaf(order, trade, _leaves.Count, order.IsSeen || order.Is(first) ? -1 : 560 + 640 * news++));
        }
        LookInBag();
        ReadLine();
        Arrange();
        Leaf? wanted = _leaves.Find(leaf => leaf.Order.Is(first));
        if (wanted != null)
            Unpin(wanted);
        else if (Game1.options.SnappyMenus)
            Point(_leaves.Exists(static leaf => leaf.IsPinned) ? Note + _leaves.Find(static leaf => leaf.IsPinned)!.Place : Letterbox);
        Game1.playSound("shwip");
    }

    /// <summary>One of our recordings, or something like it if it could not be loaded.</summary>
    private static void Play(string cue, string otherwise, float pitch = 0f, float volume = 1f)
    {
        if (Game1.soundBank?.Exists(cue) == true && Game1.playSound(cue, out ICue sound))
            (sound.Pitch, sound.Volume) = (Math.Clamp(pitch + (float)(Game1.random.NextDouble() - 0.5) * 0.12f, -1f, 1f), volume);
        else if (otherwise.Length > 0)
            HandWork.Say(otherwise, null, volume);
    }

    /// <summary>Which notes could be answered with something that is already in the bag.</summary>
    private void LookInBag()
    {
        foreach (Leaf leaf in _leaves)
            leaf.HasReady = OrderBook.Fitting(leaf.Order).Count > 0;
    }

    /// <summary>The pieces that hang under the board: the last ones that were made for somebody.</summary>
    private void ReadLine()
    {
        foreach ((ShowPiece piece, _, _) in _line)
            piece.Dispose();
        _line.Clear();
        foreach (OrderBook.Delivered given in OrderBook.Line)
        {
            if (CraftsModule.Registry!.TryRead(given.ItemId, out ICraftTrade trade, out CraftDesign design, out CraftRecord record))
                _line.Add((ShowPiece.Of(trade, design, 22, 16), I18n.Get($"crafts.{trade.Key}.name", new { maker = record.Maker }), NPC.GetDisplayName(given.Who)));
        }
    }

    /// <summary>The portraits of a neighbour, also when they are far from here.</summary>
    private Texture2D? FaceOf(string who)
    {
        if (_faces.TryGetValue(who, out Texture2D? face))
            return face;
        face = Game1.getCharacterFromName(who)?.Portrait;
        string asset = "Portraits\\" + NPC.getTextureNameForCharacter(who);
        if (face == null && Game1.content.DoesAssetExist<Texture2D>(asset))
            face = Game1.content.Load<Texture2D>(asset);
        return _faces[who] = face;
    }

    // ------------------------------------------------------------------ where everything is
    private static readonly int[] NoteTops = { 29, 32, 28 };

    private static Point CornerOf(int place) => new(19 + 76 * place, NoteTops[place]);

    protected override void Arrange()
    {
        base.Arrange();
        _words = null;
    }

    protected override void Tell(List<int> things)
    {
        if (_scene != Scene.None || _shutAt >= 0)
            return;
        things.Add(Close);
        if (_open != null)
        {
            things.Add(Send);
            things.Add(Table);
            things.Add(Refuse);
            things.Add(Back);
            things.Add(Which);
            things.Add(Purse);
            things.Add(Sheet);
            return;
        }
        foreach (Leaf leaf in _leaves)
        {
            if (leaf.IsPinned)
                things.Add(Note + leaf.Place);
        }
        things.Add(Letterbox);
        things.Add(Slate);
        for (int i = 0; i < _line.Count; i++)
            things.Add(Hanging + i);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        >= Note and < Note + OrderBook.Most => Box(CornerOf(id).X, CornerOf(id).Y, 72, 98),
        >= Hanging and < Hanging + OrderBook.Hung => Box(3 + (id - Hanging) * 32, 145, 31, 24),
        Letterbox => Box(264, 91, 52, 56),
        Slate => Box(262, 22, 50, 32),
        Table => Box(54, 124, 26, 26),
        Send => Box(116, 124, 26, 26),
        Refuse => Box(178, 124, 26, 26),
        Back => Box(240, 124, 26, 26),
        Which => Box(250, 90, 62, 32),
        Purse => Box(15, 95, 74, 22),
        Sheet => Box(226, 6, 82, 82),
        Close => new Rectangle(width - 16 * Px, Math.Max(0, Top) + Px, 14 * Px, 13 * Px),
        _ => Rectangle.Empty,
    };

    // ------------------------------------------------------------------ the life of the board
    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        foreach (Leaf leaf in _leaves)
        {
            if (leaf.IsPinned || Age < leaf.PinnedAt)
                continue;
            leaf.IsPinned = true;
            Play(PinCue, "woodyStep");
            Burst(Spot(CornerOf(leaf.Place).X + 36, CornerOf(leaf.Place).Y + 1), CloudBit.Dot, 5, 7f, new Color(214, 160, 98), 420);
            Connect();
            if (Over == Nothing && !Game1.options.SnappyMenus && Mouse.X >= 0)
                Point(At(Mouse.X, Mouse.Y));
        }
        foreach (Leaf leaf in _leaves)
        {
            if (leaf.IsPinned && !leaf.Small.IsDone)
                leaf.Small.Go((float)((Age - leaf.PinnedAt - 160) / 1500));
        }
        if (_scene != Scene.None)
            UpdateScene((float)time.ElapsedGameTime.TotalMilliseconds);
        else if (_open != null)
            UpdateLetter();
    }

    /// <summary>The note comes to the hand, they say what is on it and the drawing draws itself.</summary>
    private void UpdateLetter()
    {
        if (_shutAt >= 0)
        {
            if (Age - _shutAt < HangMs)
                return;
            Play(PinCue, "woodyStep", 0.1f);
            Shut();
            return;
        }

        double since = Age - _openAt;
        if (!_isDrawingPinned && since >= 380)
        {
            _isDrawingPinned = true;
            Play(PinCue, "woodyStep", 0.25f, 0.8f);
        }
        if (_drawing is { IsDone: false } drawing && Age >= _drawingAt)
        {
            float until = (float)((Age - _drawingAt) / OrderSketch.DrawMs);
            drawing.Go(until);
            if (Age - _scratchAt > 960 && until < 0.86f)
            {
                _scratchAt = Age;
                Play(CrayonCue, string.Empty, until < 0.4f ? 0.18f : 0f, 0.55f);
            }
            if (drawing.IsDone)
                Burst(Spot(267f, 47f), CloudBit.Sparkle, 9, 34f, null, 620);
        }
        if (_words is { } words && _spoken < _letters)
        {
            _spoken = Math.Min(_letters, (int)Math.Max(0, (since - 340) / LetterMs));
            if (_voice != null && _spoken < _letters)
                CloudVoice.SpeakInMenu(_voice, _spoken);
        }
    }

    // ------------------------------------------------------------------ a note in the hand
    private void Unpin(Leaf leaf)
    {
        (_open, _openAt, _shutAt, _spoken, _words, _isDrawingPinned) = (leaf, Age, -1, 0, null, false);
        _voice = Game1.getCharacterFromName(leaf.Order.Who);
        _drawing?.Dispose();
        _drawing = OrderSketch.Of(leaf.Order, leaf.Trade, leaf.Cut, 64);
        (_drawingAt, _scratchAt) = (Age + 520, -10000);
        _pieces = OrderBook.Candidates(leaf.Order);
        Choose(0);
        Over = Nothing;
        Connect();
        if (Game1.options.SnappyMenus)
            Point(Natural);
        Play(TradesBook.PageCue, "shwip", 0.12f);
    }

    /// <summary>One of the pieces of the bag goes under the drawing, to be compared with it.</summary>
    private void Choose(int which)
    {
        _shown?.Dispose();
        _shown = null;
        if (_open == null || _pieces.Count == 0)
            return;
        _chosen = (which % _pieces.Count + _pieces.Count) % _pieces.Count;
        _shown = ShowPiece.Of(_open.Trade, _pieces[_chosen].Design, 44, 30);
    }

    private OrderBook.Candidate? Chosen => _pieces.Count > 0 ? _pieces[_chosen] : null;

    private bool CanSend => Chosen is { Fit.IsGood: true };

    /// <summary>The note goes back to its pin.</summary>
    private void Hang()
    {
        if (_open == null || _shutAt >= 0)
            return;
        _shutAt = Age;
        Play(TradesBook.PageCue, "shwip", -0.2f);
        Connect();
    }

    /// <summary>There is no note in the hand any more.</summary>
    private void Shut()
    {
        int place = _open?.Place ?? 0;
        _open = null;
        _shutAt = -1;
        _drawing?.Dispose();
        _shown?.Dispose();
        (_drawing, _shown, _words, _voice) = (null, null, null, null);
        Over = Nothing;
        Connect();
        if (Game1.options.SnappyMenus)
            Point(IsThere(Note + place) ? Note + place : Letterbox);
        else if (Mouse.X >= 0)
            Point(At(Mouse.X, Mouse.Y));
    }

    // ------------------------------------------------------------------ touching
    protected override void Point(int over)
    {
        if (over == Over)
            return;
        Over = over;
        _overSince = Age;
        if (over is not (Nothing or Sheet or Purse))
            Game1.playSound("smallSelect");
    }

    protected override int Natural => _open != null ? CanSend ? Send : Table : _leaves.Find(static leaf => leaf.IsPinned) is { } leaf ? Note + leaf.Place : Nothing;

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_scene != Scene.None)
        {
            _isHurried = true;
            return;
        }
        if (_open != null && !IsLeaving && At(x, y) == Nothing && _shutAt < 0)
        {
            // a click on the letter reads it at once; one outside of it leaves it where it was
            if (Box(10, 10, 208, 110).Contains(x, y))
                _spoken = _letters;
            else if (Age - _openAt > UnpinMs && !Box(226, 6, 92, 118).Contains(x, y))
                Hang();
            return;
        }
        base.receiveLeftClick(x, y, playSound);
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (_open != null && _scene == Scene.None && !IsLeaving)
            Hang();
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (_open != null && _scene == Scene.None && !IsLeaving && _pieces.Count > 1)
            Turn(direction > 0 ? -1 : 1);
    }

    private void Turn(int step)
    {
        Choose(_chosen + step);
        _overSince = Age;
        Game1.playSound("shwip");
    }

    protected override void Do(int id)
    {
        switch (id)
        {
            case Close:
                GoBack();
                return;
            case >= Note and < Note + OrderBook.Most when _leaves.Find(leaf => leaf.Place == id - Note) is { } leaf:
                Unpin(leaf);
                return;
            case Letterbox:
                // whoever comes with something in the bag comes to send it
                if (_leaves.Find(static leaf => leaf.HasReady && leaf.IsPinned) is { } ready)
                    Unpin(ready);
                else
                    No(id);
                return;
            case Slate:
                Burst(BoxOf(id).Center.ToVector2(), CloudBit.Dot, 7, 9f, new Color(232, 238, 228), 520);
                HandWork.Say("dwop", 1500, 0.7f);
                return;
            case >= Hanging and < Hanging + OrderBook.Hung:
                Shake(id);
                HandWork.Say("dwop", 1000 + (id - Hanging) * 120, 0.7f);
                return;
            case Sheet when _drawing is { IsDone: true } && _open != null:
                // they like to draw it again
                _drawing.Dispose();
                _drawing = OrderSketch.Of(_open.Order, _open.Trade, _open.Cut, 64);
                (_drawingAt, _scratchAt) = (Age + 60, -10000);
                Play(TradesBook.PageCue, "shwip", 0.3f, 0.7f);
                return;
            case Purse:
                HandWork.Say("moneyDial", null, 0.8f);
                Burst(Spot(27f, 104f), CloudBit.Sparkle, 6, 12f, new Color(255, 222, 120), 480);
                return;
            case Which when _pieces.Count > 1:
                Turn(1);
                return;
            case Which:
                No(id);
                return;
            case Table:
                ToTheTable();
                return;
            case Send when CanSend:
                Wrap();
                return;
            case Send:
                No(id);
                Say(Chosen is { } piece ? _open!.Order.Missing(piece.Fit) : I18n.Get("order.send.none"));
                return;
            case Refuse:
                LetGo();
                return;
            case Back:
                Hang();
                return;
        }
    }

    /// <summary>Something that has just happened, on the paper at the foot for a while.</summary>
    private void Say(string text) => (_said, _saidAt) = (text, Age);

    /// <summary>The table of its trade, with a cut that will do and the dye they want already in the hand.</summary>
    private void ToTheTable()
    {
        if (_open is not { } leaf || IsLeaving)
            return;
        Order order = leaf.Order;
        int cuts = leaf.Trade is ICraftTwoWays two ? two.Cuts : leaf.Trade.MoldCount, there = DesignBook.LeftOn(leaf.Trade) is { } left ? left.Mold % cuts : Nothing, cut = Nothing;
        // a drawing that was left there goes on, if its cut will do
        if (order.Cuts.Length > 0 ? Array.IndexOf(order.Cuts, there) < 0 : there == Nothing && order.First >= 0)
            cut = leaf.Cut;
        Game1.playSound("bigSelect");
        Burst(BoxOf(Table).Center.ToVector2(), CloudBit.Sparkle, 7, 13f);
        Leave(() =>
        {
            WorkTable.Open(leaf.Trade, null, cut, order);
            if (ReferenceEquals(Game1.activeClickableMenu, this))
                exitThisMenuNoSound();
        });
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_scene != Scene.None)
        {
            _isHurried = true;
            return;
        }
        base.receiveKeyPress(key);
    }

    protected override void GoBack()
    {
        if (IsLeaving || _scene != Scene.None)
            return;
        if (_open != null)
        {
            Hang();
            return;
        }
        Game1.playSound("shwip");
        Leave();
    }

    public override bool readyToClose() => base.readyToClose() && _scene == Scene.None && _open == null;

    protected override void Finish()
    {
        if (Context.IsWorldReady)
            OrderBook.LookAt();
        foreach (Leaf leaf in _leaves)
            leaf.Dispose();
        foreach ((ShowPiece piece, _, _) in _line)
            piece.Dispose();
        _line.Clear();
        _drawing?.Dispose();
        _shown?.Dispose();
        _wrapped?.Dispose();
    }
}
