using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// The fitting room: a companion on the stand, three mirrors behind, the clothes of your bag on a rail and what they wear on
/// a board. A garment is taken from its hanger and left on them; the curtain closes, something flies over it, and out they
/// come to look at themselves. This half keeps what happens; the other one draws it.
/// </summary>
internal sealed partial class FittingMenu : IClickableMenu, IDisposable
{
    private const int Wide = 320, Tall = 180;                       // the part of the room that is always seen, in squares of the art
    private const int Hooks = 6, PerRail = 3;

    // what can be touched
    private const int Nothing = -1, Slot = 10, TurnLeft = 20, TurnRight = 21, PageBefore = 22, PageAfter = 23, Close = 30, Friend = 40, Body = 50;

    private enum Act { Opening, Waiting, Closing, Behind, Showing, Leaving }

    /// <summary>What is about to happen behind the curtain.</summary>
    private sealed class Change
    {
        internal Item? PutOn;
        internal WearSlot? TakeOff;
        internal NPC? Next;
    }

    /// <summary>A garment in the air, on its way to the rail.</summary>
    private struct Flight
    {
        internal Item Item;
        internal Vector2 From, To;
        internal double Since, Lasts;
        internal float Spin;
    }

    private struct Spark
    {
        internal Vector2 At, Way;
        internal double Born;
        internal CloudBit Bit;
    }

    private readonly List<NPC> _friends;
    private readonly List<Item> _rail = new();
    private readonly List<Flight> _flights = new();
    private readonly List<Spark> _sparks = new();
    private readonly float[] _tilt = new float[Hooks], _push = new float[Hooks], _swell = new float[60];
    private readonly HashSet<string> _firsts = new(StringComparer.Ordinal), _changed = new(StringComparer.Ordinal);

    private NPC _who;
    private string? _sheet;                                         // their day clothes, if they came in a bathing suit
    private bool _onlyHats;
    private int _px = 4, _left, _top, _page, _facing, _over = Nothing, _spin;
    private Act _act = Act.Opening;
    private double _age, _actSince, _spinAt = -1, _nextGlance = 6200;
    private bool _hurry, _isDone, _settled = true;
    private Change? _change;
    private float _hop, _curtain = 1f;
    private Point _mouse = new(-1, -1);
    private CloudNote? _note, _oldNote;

    // the garment in the hand
    private Item? _held;
    private bool _heldFromBoard, _hasMoved;
    private Vector2 _grabbedAt, _heldAt;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    // ------------------------------------------------------------------ opening
    /// <summary>Opens the fitting room for a companion; the other companions wait for their turn in a corner.</summary>
    internal static void Open(NPC who)
    {
        if (!Context.IsWorldReady || Game1.eventUp || !WardrobeModule.CanWear(who, out _))
            return;
        List<NPC> friends = CloudWheel.Companions(who);
        friends.RemoveAll(static friend => !WardrobeModule.CanWear(friend, out _));
        Game1.activeClickableMenu = new FittingMenu(who, friends);
    }

    private FittingMenu(NPC who, List<NPC> friends) : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height)
    {
        _who = who;
        _friends = friends;
        WardrobeModule.CanWear(who, out _onlyHats);
        _sheet = WardrobeModule.DayClothes(who);
        ReadBag();
        Arrange();
        Game1.playSound("doorCreak");
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>The clothes of the bag that this person can wear, first those made by hand, and what they have in their own closet.</summary>
    private void ReadBag()
    {
        _rail.Clear();
        foreach (Item? item in Game1.player.Items)
        {
            if (Garments.SlotOf(item) is { } slot && (!_onlyHats || slot == WearSlot.Hat))
                _rail.Add(item!);
        }
        foreach (Item item in Closets.In(_who.Name))
        {
            if (Garments.SlotOf(item) is { } slot && (!_onlyHats || slot == WearSlot.Hat))
                _rail.Add(item);
        }
        _rail.Sort(static (a, b) =>
        {
            int made = IsHandMade(b).CompareTo(IsHandMade(a));
            return made != 0 ? made : ((int)Garments.SlotOf(a)!.Value).CompareTo((int)Garments.SlotOf(b)!.Value);
        });
        _page = Math.Clamp(_page, 0, Pages - 1);
    }

    private static bool IsHandMade(Item item) => item.ItemId.StartsWith("VBC.", StringComparison.Ordinal);

    private int Pages => Math.Max(1, (_rail.Count + Hooks - 1) / Hooks);

    private Item? OnHook(int hook) => _page * Hooks + hook is var at && at < _rail.Count ? _rail[at] : null;

    // ------------------------------------------------------------------ where everything is
    private void Arrange()
    {
        int w = Game1.uiViewport.Width, h = Game1.uiViewport.Height;
        (xPositionOnScreen, yPositionOnScreen, width, height) = (0, 0, w, h);
        _px = Math.Max(2, Math.Min(w / Wide, h / Tall));
        _left = (w - Wide * _px) / 2;
        _top = (h - Tall * _px) / 2;
        _paper.Forget();
        Connect();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Arrange();

    private Rectangle Box(int x, int y, int w, int h) => new(_left + x * _px, _top + y * _px, w * _px, h * _px);

    private Vector2 Spot(float x, float y) => new(_left + x * _px, _top + y * _px);

    /// <summary>Where a hanger hangs from.</summary>
    private Vector2 HookAt(int hook) => Spot(22.5f + hook % PerRail * 22, hook / PerRail == 0 ? 31 : 89);

    private Rectangle HookBox(int hook) => Box(12 + hook % PerRail * 22, hook / PerRail == 0 ? 31 : 89, 21, 46);

    private Rectangle SlotBox(int slot) => Box(252 + slot % 2 * 28, 38 + slot / 2 * 31, 25, 28);

    private Rectangle BodyBox => Box(136, 74, 48, 78);

    private Rectangle StageBox => Box(90, 12, 140, 142);

    /// <summary>How much larger than usual the faces and the letters are: they grow with the room in a large window.</summary>
    private float Grown => Math.Max(1f, _px / 4f);

    private Rectangle FriendBox(int i) => new((int)((24 + i * 78) * Grown), height - (int)(92 * Grown), (int)(70 * Grown), (int)(70 * Grown));

    private Rectangle CloseBox => Box(300, 11, 16, 16);

    private Rectangle BoxOf(int id) => id switch
    {
        >= 0 and < Hooks => HookBox(id),
        >= Slot and < Slot + 4 => SlotBox(id - Slot),
        TurnLeft => Box(92, 141, 24, 18),
        TurnRight => Box(204, 141, 24, 18),
        PageBefore => Box(20, 136, 14, 13),
        PageAfter => Box(55, 136, 14, 13),
        Close => CloseBox,
        >= Friend and < Friend + 8 => FriendBox(id - Friend),
        Body => BodyBox,
        _ => Rectangle.Empty,
    };

    private bool IsThere(int id) => id switch
    {
        >= 0 and < Hooks => OnHook(id) != null,
        >= Slot and < Slot + 4 => !_onlyHats || id == Slot,
        PageBefore or PageAfter => Pages > 1,
        >= Friend and < Friend + 8 => id - Friend < _friends.Count,
        TurnLeft or TurnRight or Close or Body => true,
        _ => false,
    };

    private static readonly int[] Everything = { 0, 1, 2, 3, 4, 5, Slot, Slot + 1, Slot + 2, Slot + 3, TurnLeft, TurnRight, PageBefore, PageAfter, Close, Friend, Friend + 1, Friend + 2, Friend + 3, Body };

    private void Connect()
    {
        const int near = ClickableComponent.SNAP_AUTOMATIC;
        allClickableComponents = new List<ClickableComponent>();
        foreach (int id in Everything)
        {
            if (IsThere(id))
                allClickableComponents.Add(new ClickableComponent(BoxOf(id), "fitting") { myID = id, leftNeighborID = near, rightNeighborID = near, upNeighborID = near, downNeighborID = near });
        }
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(OnHook(0) != null ? 0 : Slot);
        snapCursorToCurrentSnappedComponent();
    }

    private int At(int x, int y)
    {
        foreach (int id in Everything)
        {
            if (IsThere(id) && BoxOf(id).Contains(x, y))
                return id;
        }
        return Nothing;
    }

    // ------------------------------------------------------------------ the life of the room
    private const double FirstDarkMs = 220, OpenMs = 520, CloseMs = 250, BehindMs = 620, ShowMs = 380, SpinMs = 135, LastDarkMs = 190;

    private double Lasts(double ms) => _hurry ? ms * 0.35 : ms;

    private void Go(Act act)
    {
        _act = act;
        _actSince = _age;
        if (act == Act.Waiting)
            _hurry = false;
    }

    public override void update(GameTime time)
    {
        base.update(time);
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        _age += past;
        double since = _age - _actSince;
        _hop *= MathF.Exp(-past * 0.0085f);

        switch (_act)
        {
            case Act.Opening:
                float open = (float)Math.Clamp((since - FirstDarkMs) / OpenMs, 0, 1);
                if (_curtain >= 1f && open > 0f)
                    Game1.playSound("shwip");
                _curtain = 1f - open;
                if (open >= 1f)
                {
                    Go(Act.Waiting);
                    Greet();
                }
                break;
            case Act.Closing:
                _curtain = (float)Math.Clamp(since / Lasts(CloseMs), 0, 1);
                if (_curtain >= 1f)
                    Go(Act.Behind);
                break;
            case Act.Behind:
                _curtain = 1f;
                if (!_settled)
                    Settle();
                else if (since >= Lasts(BehindMs))
                {
                    Go(Act.Showing);
                    Game1.playSound("shwip");
                }
                break;
            case Act.Showing:
                _curtain = 1f - (float)Math.Clamp(since / Lasts(ShowMs), 0, 1);
                if (_curtain <= 0f)
                {
                    Change? change = _change;
                    _change = null;
                    Go(Act.Waiting);
                    Appear(change);
                }
                break;
            case Act.Leaving:
                _curtain = (float)Math.Clamp(since / CloseMs, 0, 1);
                if (since >= CloseMs + LastDarkMs && !_isDone)
                {
                    _isDone = true;
                    exitThisMenuNoSound();
                    return;
                }
                break;
        }

        // somebody who has just changed turns all the way round; now and then they have a look at the mirror
        if (_spin > 0 && _age >= _spinAt)
        {
            _facing = (_facing + 1) % 4;
            _spinAt = _age + SpinMs;
            _spin--;
        }
        if (_act == Act.Waiting && _spin == 0 && _held == null && _age > _nextGlance)
        {
            _nextGlance = _age + 5200 + Game1.random.Next(5200);
            (_spin, _spinAt) = (4, _age);
        }

        Swing(past);
        if (_oldNote?.IsGone(Now) == true)
            _oldNote = null;
        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            if (_age - _sparks[i].Born > 900)
                _sparks.RemoveAt(i);
        }
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            if (_age - _flights[i].Since < _flights[i].Lasts)
                continue;
            Item landed = _flights[i].Item;
            _flights.RemoveAt(i);
            Game1.playSound("woodyStep");
            for (int hook = 0; hook < Hooks; hook++)
            {
                if (ReferenceEquals(OnHook(hook), landed))
                    _push[hook] += 0.012f;
            }
        }
        if (_held != null && Garments.SlotOf(_held) != null && !_heldFromBoard && !Game1.player.Items.Contains(_held) && !Closets.Has(_who.Name, _held))
            _held = null;                           // it is not there any more
        foreach (int id in Everything)
        {
            float goal = id == _over && _held == null || id == Body && _held != null && !_heldFromBoard && StageBox.Contains((int)_heldAt.X, (int)_heldAt.Y) ? 1f : 0f;
            _swell[id] += (goal - _swell[id]) * (1f - MathF.Exp(-past * 0.016f));
        }
    }

    private void Swing(float past)
    {
        for (int i = 0; i < Hooks; i++)
        {
            _push[i] += (-_tilt[i] * 0.00006f - _push[i] * 0.0022f) * past;
            _tilt[i] = Math.Clamp(_tilt[i] + _push[i] * past, -0.5f, 0.5f);
        }
    }

    private void Burst(Vector2 at, CloudBit bit, int count, float strength)
    {
        for (int i = 0; i < count; i++)
        {
            float way = i * MathF.Tau / count + 0.3f;
            _sparks.Add(new Spark { At = at, Way = new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f) * (strength * _px * (i % 2 == 0 ? 1f : 0.62f)), Born = _age, Bit = bit });
        }
    }

    // ------------------------------------------------------------------ changing clothes
    /// <summary>Puts on something of the bag. A hat goes straight to the head; for the rest, the curtain.</summary>
    private void PutOn(Item item)
    {
        if (Garments.SlotOf(item) is not { } slot || _onlyHats && slot != WearSlot.Hat)
        {
            Refuse(I18n.Get("wear.say.only_hats"));
            return;
        }
        Begin(new Change { PutOn = item }, needsCurtain: slot != WearSlot.Hat);
    }

    private void TakeOff(WearSlot slot)
    {
        if (WardrobeModule.Wearing(_who.Name, slot) is not { } item)
            return;
        if (!Closets.IsTheirs(item) && !Game1.player.couldInventoryAcceptThisItem(item))
        {
            Refuse(I18n.Get("wear.full"));
            return;
        }
        Begin(new Change { TakeOff = slot }, needsCurtain: slot != WearSlot.Hat);
    }

    private void Begin(Change change, bool needsCurtain)
    {
        _change = change;
        _settled = false;
        Hush();
        if (needsCurtain)
        {
            Go(Act.Closing);
            Game1.playSound("shwip");
            return;
        }
        Settle();
        _change = null;
        Appear(change);
    }

    /// <summary>What was decided is done, all at once: nothing is lost if the room closes halfway.</summary>
    private void Settle()
    {
        if (_settled)
            return;
        _settled = true;
        if (_change is not { } change)
            return;

        if (change.Next != null)
        {
            _friends[_friends.IndexOf(change.Next)] = _who;
            _who = change.Next;
            WardrobeModule.CanWear(_who, out _onlyHats);
            _sheet = WardrobeModule.DayClothes(_who);
            _facing = _spin = 0;
            ReadBag();
            Connect();
            return;
        }

        Item? back;
        if (change.PutOn != null)
        {
            if (!Closets.Take(_who.Name, change.PutOn))
            {
                if (!Game1.player.Items.Contains(change.PutOn))
                {
                    change.PutOn = null;
                    return;
                }
                Game1.player.removeItemFromInventory(change.PutOn);
            }
            back = WardrobeModule.PutOn(_who.Name, change.PutOn);
        }
        else
        {
            back = change.TakeOff is { } slot ? WardrobeModule.TakeOff(_who.Name, slot) : null;
        }
        _changed.Add(_who.Name);
        Vector2 from = Spot(160, change.PutOn is StardewValley.Objects.Hat || change.TakeOff == WearSlot.Hat ? 84 : 26);
        if (Closets.IsTheirs(back))
            Closets.Keep(_who.Name, back!);
        else if (back != null && Game1.player.addItemToInventory(back) is { } tooMuch)
            Game1.createItemDebris(tooMuch, Game1.player.getStandingPosition(), 2);
        ReadBag();
        Connect();
        if (back != null && _rail.IndexOf(back) is var at and >= 0)
        {
            _page = at / Hooks;
            _flights.Add(new Flight { Item = back, From = from, To = HookAt(at % Hooks) + new Vector2(0f, 14f * _px), Since = _age + (_curtain > 0.5f ? 180 : 0), Lasts = 420, Spin = -1f });
        }
        Game1.playSound("sandyStep");
        DelayedAction.playSoundAfterDelay("sandyStep", 170);
        DelayedAction.playSoundAfterDelay("shwip", 300);
    }

    /// <summary>The curtain is open again: they come out and say something.</summary>
    private void Appear(Change? change)
    {
        if (change?.Next != null)
        {
            Greet();
            return;
        }
        _hop = 1f;
        (_spin, _spinAt) = (_facing == 0 ? 4 : 4 - _facing, _age + 140);
        if (change?.PutOn is { } item)
        {
            (string line, CloudMood mood, CloudBit bit) = React(item);
            Burst(Spot(160, 108), bit, 12, 30f);
            Burst(Spot(160, 104), CloudBit.Sparkle, 6, 18f);
            Game1.playSound(CraftOf(item)?.Quality == CraftDesign.MasterQuality ? "reward" : "shiny4");
            Say(line, mood);
        }
        else if (change?.TakeOff != null)
        {
            Say(I18n.Get("wear.off." + (1 + Game1.random.Next(3)), Names()), CloudMood.Day);
        }
    }

    private void Refuse(string text)
    {
        Game1.playSound("cancel");
        Say(text, CloudMood.Day);
        _hop = 0.5f;
    }

    private void Hush()
    {
        _note?.Leave(Now);
        _oldNote = _note;
        _note = null;
    }

    private void Say(string text, CloudMood mood)
    {
        Hush();
        _note = new CloudNote(_who, text, mood, Math.Max(230, 84 * _px), CloudNote.TimeFor(text), _px);
    }

    // ------------------------------------------------------------------ touching
    private void Point(int over)
    {
        if (over == _over)
            return;
        _over = over;
        if (over is >= 0 and < Hooks)
        {
            _push[over] += Game1.random.Next(2) == 0 ? 0.0035f : -0.0035f;
            Game1.playSound("smallSelect");
        }
    }

    public override void performHoverAction(int x, int y)
    {
        if (_mouse.X == x && _mouse.Y == y || _held != null)
            return;
        _mouse = new Point(x, y);
        Point(At(x, y));
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_act != Act.Waiting)
        {
            _hurry = _act != Act.Leaving;
            return;
        }
        int at = At(x, y);
        Item? item = at is >= 0 and < Hooks ? OnHook(at) : at is >= Slot and < Slot + 4 ? WardrobeModule.Wearing(_who.Name, (WearSlot)(at - Slot)) : null;
        if (item == null)
        {
            Do(at);
            return;
        }
        _held = item;
        _heldFromBoard = at >= Slot;
        _hasMoved = false;
        _grabbedAt = _heldAt = new Vector2(x, y);
        Game1.playSound("pickUpItem");
    }

    public override void leftClickHeld(int x, int y)
    {
        if (_held == null)
            return;
        _heldAt = new Vector2(x, y);
        _hasMoved |= Vector2.Distance(_heldAt, _grabbedAt) > 10f;
    }

    public override void releaseLeftClick(int x, int y)
    {
        if (_held is not { } item)
            return;
        _held = null;
        _mouse = new Point(-1, -1);
        if (_act != Act.Waiting)
            return;
        // a simple click does it too
        if (_heldFromBoard)
        {
            if (!_hasMoved || !BoardBox.Contains(x, y) && !StageBox.Contains(x, y))
                TakeOff(Garments.SlotOf(item)!.Value);
        }
        else if (!_hasMoved || StageBox.Contains(x, y) || BoardBox.Contains(x, y))
        {
            PutOn(item);
        }
        else
        {
            int hook = _rail.IndexOf(item) - _page * Hooks;
            if (hook is >= 0 and < Hooks)
                _flights.Add(new Flight { Item = item, From = new Vector2(x, y), To = HookAt(hook) + new Vector2(0f, 14f * _px), Since = _age, Lasts = 220 });
        }
    }

    private Rectangle BoardBox => Box(244, 30, 68, 74);

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (_act != Act.Waiting)
            return;
        int at = At(x, y);
        if (at is >= Slot and < Slot + 4)
            TakeOff((WearSlot)(at - Slot));
        else if (at == Body)
            Turn(1);
        else
            Leave();
    }

    public override void receiveScrollWheelAction(int direction)
    {
        if (Pages > 1 && _act == Act.Waiting)
            Leaf(direction > 0 ? -1 : 1);
    }

    private void Do(int what)
    {
        switch (what)
        {
            case Close: Leave(); return;
            case TurnLeft: Turn(1); return;
            case TurnRight or Body: Turn(3); return;
            case PageBefore: Leaf(-1); return;
            case PageAfter: Leaf(1); return;
            case >= 0 and < Hooks:
                if (OnHook(what) is { } item)
                    PutOn(item);
                return;
            case >= Slot and < Slot + 4:
                if (WardrobeModule.Wearing(_who.Name, (WearSlot)(what - Slot)) != null)
                    TakeOff((WearSlot)(what - Slot));
                else
                    Game1.playSound("smallSelect");
                return;
            case >= Friend and < Friend + 8:
                Begin(new Change { Next = _friends[what - Friend] }, needsCurtain: true);
                return;
        }
    }

    private void Turn(int quarters)
    {
        _spin = 0;
        _facing = (_facing + quarters) % 4;
        _hop = Math.Max(_hop, 0.35f);
        _nextGlance = _age + 9000;
        Game1.playSound("shwip");
    }

    private void Leaf(int step)
    {
        _page = (_page + step + Pages) % Pages;
        for (int i = 0; i < Hooks; i++)
            _push[i] += 0.006f * step;
        Connect();
        Game1.playSound("shwip");
    }

    private void Leave()
    {
        if (_act == Act.Leaving)
            return;
        Hush();
        _held = null;
        Go(Act.Leaving);
        Game1.playSound("shwip");
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_act == Act.Leaving)
            return;
        bool Means(InputButton[] keys, Keys arrow) => key == arrow || Game1.options.doesInputListContain(keys, key);
        // every button of a gamepad arrives here as a key too, and most of them have already done their work
        bool isPad = Crafts.Workshop.PaintedRoom.IsFromPad(key);
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            if (isPad && !Game1.input.GetGamePadState().IsButtonDown(Buttons.B))
                return;
            if (_act == Act.Waiting)
                Leave();
            else
                _hurry = true;
            return;
        }
        if (Game1.options.SnappyMenus)
        {
            base.receiveKeyPress(key);
            return;
        }
        if (Means(Game1.options.moveRightButton, Keys.Right))
            Step(1, 0);
        else if (Means(Game1.options.moveLeftButton, Keys.Left))
            Step(-1, 0);
        else if (Means(Game1.options.moveDownButton, Keys.Down))
            Step(0, 1);
        else if (Means(Game1.options.moveUpButton, Keys.Up))
            Step(0, -1);
        else if (key is Keys.PageDown or Keys.Tab && Pages > 1)
            Leaf(1);
        else if (key == Keys.PageUp && Pages > 1)
            Leaf(-1);
        else if (!isPad && (key is Keys.Enter or Keys.Space || Game1.options.doesInputListContain(Game1.options.actionButton, key)) && _act == Act.Waiting)
            Do(_over);
    }

    /// <summary>With the keys, one goes to whatever is nearest in that direction.</summary>
    private void Step(int x, int y)
    {
        if (_over == Nothing || !IsThere(_over))
        {
            Point(OnHook(0) != null ? 0 : Slot);
            return;
        }
        Point from = BoxOf(_over).Center;
        int best = Nothing;
        float least = float.MaxValue;
        foreach (int id in Everything)
        {
            if (id == _over || !IsThere(id))
                continue;
            Point to = BoxOf(id).Center;
            float along = (to.X - from.X) * x + (to.Y - from.Y) * y, aside = Math.Abs((to.X - from.X) * y) + Math.Abs((to.Y - from.Y) * x);
            if (along > 6f && along + aside * 2f < least)
                (least, best) = (along + aside * 2f, id);
        }
        if (best != Nothing)
            Point(best);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (b == Buttons.LeftShoulder)
            Turn(1);
        else if (b == Buttons.RightShoulder)
            Turn(3);
        else if (b is Buttons.LeftTrigger or Buttons.RightTrigger && Pages > 1)
            Leaf(b == Buttons.LeftTrigger ? -1 : 1);
        else if (b == Buttons.B && _act == Act.Waiting)
            Leave();
        else
            base.receiveGamePadButton(b);
    }

    public override bool readyToClose() => _act == Act.Waiting && _held == null;

    // ------------------------------------------------------------------ closing
    protected override void cleanupBeforeExit()
    {
        Finish();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        Finish();
        base.emergencyShutDown();
    }

    public void Dispose() => Finish();

    private bool _finished;

    /// <summary>Whatever was halfway is done, and those who changed say so in the world.</summary>
    private void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        Settle();
        AfterFitting(_who, _changed, _firsts);
    }
}
