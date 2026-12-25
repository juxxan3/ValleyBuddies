using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The strip of paper of the kitchen: what is under the hand and what can be done with it, what the hands have to do next,
/// and what has come out of the pot.
/// </summary>
internal sealed partial class KitchenRoom
{
    private const int Tips = 5, HangRow = 37;
    private const double TipMs = 9000, NoticeMs = 3200, HangMs = 500;

    private readonly string _cookText = I18n.Get("crafts.cook.button"), _emptyText = I18n.Get("kitchen.empty"), _enjoyText = I18n.Get("kitchen.table.enjoy");
    private (int, int, int, int, int, string?, string?) _about = (-99, 0, 0, 0, 0, null, null);
    private (string First, string Second) _said = (string.Empty, string.Empty);
    private double _saidAt, _noticeAt = -99999;
    private string? _notice;

    /// <summary>Something that has just happened, said once.</summary>
    private void Notice(string text) => (_notice, _noticeAt) = (text, Age);

    private void DrawStrip(SpriteBatch b)
    {
        bool isAtTable = _act is Act.Result or Act.Eating;
        if (_act is Act.ToTable or Act.Serving || isAtTable && Since < HangMs)
            return;
        // everybody is sitting at the foot of the window: there the paper hangs under the title
        int foot = isAtTable ? Top + HangRow * Px + Math.Max(2, Px / 2) : height;
        if (_notice != null && Age - _noticeAt < NoticeMs)
        {
            Paper.DrawStrip(b, Px, width, foot, _notice, string.Empty, 0);
            return;
        }
        if (_notice != null)
        {
            _notice = null;
            _saidAt = Age;
        }

        // the words are only looked for again when there is something else to say
        var about = _act switch
        {
            Act.Cutting or Act.Cooking => (Over, (int)_act, 0, 0, 0, Worker?.Words, null),
            Act.Result or Act.Eating => (Over, (int)_act, _isEaten ? 1 : 0, 0, 0, _gotText, _moreText),
            _ => (Over, (int)_act, _kind * 10 + _plate, _count * 1000 + _page, Over == Nothing ? (int)(Age / TipMs) % Tips : FlourLeft, _picked[0], _picked[1]),
        };
        if (about != _about)
        {
            _about = about;
            (string, string) now = _act switch
            {
                Act.Boarding or Act.Cutting or Act.Cooking => WorkWords(),
                Act.Result or Act.Eating => TableWords(),
                _ => PantryWords(),
            };
            if (now != _said)
                (_said, _saidAt) = (now, Age);
        }
        Paper.DrawStrip(b, Px, width, foot, _said.First, _said.Second, Age - _saidAt);
        if (_act == Act.Result && Over == Nothing && !_isEaten && _batch is { Quality: > 0 } batch)
            DrawSeal(b, batch.Quality);
    }

    /// <summary>The star of the whole batch, pinned to the corner of the paper.</summary>
    private void DrawSeal(SpriteBatch b, int quality)
    {
        Rectangle star = quality switch { SObject.bestQuality => new Rectangle(346, 392, 8, 8), SObject.highQuality => new Rectangle(346, 400, 8, 8), _ => new Rectangle(338, 400, 8, 8) };
        float beat = 1f + 0.08f * MathF.Sin((float)Age * 0.005f);
        DrawPiece(b, Game1.mouseCursors, star, Whole(new Vector2(Paper.Area.X + 3f * Px, Paper.Area.Y + 3f * Px)), Px * beat, 0.5f * Px);
    }

    // ------------------------------------------------------------------ at the pantry
    private (string First, string Second) PantryWords()
    {
        SObject? main = ItemOf(_picked[0]);
        switch (Over)
        {
            case >= Dish and < Dish + CraftCooking.TypeCount:
                return DishWords(Over - Dish + 1, main);
            case >= Cell and < Cell + Cells when InCell(Over) is { } food:
                return (food.DisplayName, WhoLoves(food) is { } fan ? I18n.Get("kitchen.cell.loved", new { name = fan.displayName }) : I18n.Get("kitchen.cell.tip"));
            case Slot:
                return main == null ? (I18n.Get("crafts.cook.slot_main"), I18n.Get("kitchen.slot.main")) : (main.DisplayName, I18n.Get("kitchen.slot.back"));
            case Slot + 1:
                return ItemOf(_picked[1]) is { } extra ? (extra.DisplayName, I18n.Get("kitchen.slot.back")) : (I18n.Get("crafts.cook.slot_extra"), I18n.Get("kitchen.slot.extra"));
            case >= Plate and < Plate + CraftCooking.PlateCount:
                return (I18n.Get($"kitchen.plate.{Over - Plate + 1}"), I18n.Get("kitchen.plate.tip"));
            case Flour:
                return (I18n.Get("crafts.cook.flour", new { count = FlourLeft }), I18n.Get(FlourLeft > 0 ? "kitchen.flour.tip" : "kitchen.flour.none"));
            case Fewer or More:
                return (I18n.Get("kitchen.portions", new { count = _count }), Missing() ?? I18n.Get("kitchen.portions.most", new { most = Most }));
            case Board:
                return (_dishName, _preview == null ? I18n.Get("kitchen.board.empty") : I18n.Get("kitchen.board.tip", new { gold = _preview.sellToStorePrice(), energy = _preview.staminaRecoveredOnConsumption(), percent = (int)Math.Round(CraftCooking.BurnChance(_level) * 100) }));
            case CookIt:
                return (_cookText, Missing() ?? I18n.Get("kitchen.cook.tip"));
            case Before or After:
                return (I18n.Get("kitchen.page", new { page = _page + 1, pages = Pages }), I18n.Get("kitchen.page.tip"));
            case Close:
                return (I18n.Get("kitchen.close"), I18n.Get("kitchen.close.tip"));
            case >= Friend and < Friend + 3 when Over - Friend < _guests.Count:
                return (_guests[Over - Friend].Who.displayName, I18n.Get("kitchen.friend.tip"));
            default:
                return (I18n.Get("kitchen.rest", new { level = _level }), I18n.Get($"kitchen.tip.{(int)(Age / TipMs) % Tips + 1}"));
        }
    }

    /// <summary>A dish by its name, with what it would carry inside, and what it is cooked with; or when it will be learnt.</summary>
    private (string First, string Second) DishWords(int kind, SObject? main)
    {
        if (kind > _open)
        {
            int left = CraftsModule.LeftToNext(CraftCooking.Made(Game1.player));
            return (I18n.Get("crafts.cook.locked", new { level = CraftCooking.LevelOfType(kind) }), left > 0 ? I18n.Get("crafts.book.next", new { left }) : string.Empty);
        }
        return (kind == _kind ? _dishName : I18n.Get($"crafts.cook.form.{kind}", new { filling = main?.DisplayName ?? "..." }), I18n.Get("kitchen.with." + KitchenWork.With(kind)));
    }

    /// <summary>What has to be found before there is anything to cook, if something has.</summary>
    private string? Missing() => FlourLeft <= 0 ? FlourWords() : _picked[0] == null ? I18n.Get(_bag.Count == 0 ? "kitchen.empty" : "kitchen.pick") : null;

    private NPC? WhoLoves(SObject food)
    {
        foreach (Guest guest in _guests)
        {
            if (TasteOf(guest.Who, food) == Taste.Love)
                return guest.Who;
        }
        return null;
    }

    // ------------------------------------------------------------------ while the hands are busy
    private (string First, string Second) WorkWords() => Over switch
    {
        Skip => (I18n.Get("table.skip"), I18n.Get("table.skip.tip")),
        Close => (I18n.Get("kitchen.stop"), I18n.Get("kitchen.stop.tip")),
        _ => Worker is { } hands ? (I18n.Get(hands.Words), string.Empty) : (_dishName, I18n.Get("kitchen.portions", new { count = _count })),
    };

    // ------------------------------------------------------------------ at the table
    private (string First, string Second) TableWords()
    {
        switch (Over)
        {
            case Gramophone:
                return (I18n.Get("kitchen.music"), I18n.Get("kitchen.music.tip"));
            case Together:
                int plates = Math.Min(_batch?.Dish?.Stack ?? 1, 1 + _guests.Count);
                return _guests.Count > 0 ? (I18n.Get("kitchen.table.together"), I18n.Get("kitchen.table.together.tip", new { count = plates })) : (I18n.Get("kitchen.table.alone"), I18n.Get("kitchen.table.alone.tip"));
            case KeepAll:
                return HasSomething ? (I18n.Get("table.keep"), I18n.Get("kitchen.table.keep.tip")) : (I18n.Get("kitchen.table.leave"), I18n.Get("kitchen.table.leave.tip"));
            case Again:
                return (I18n.Get("crafts.cook.again"), I18n.Get("kitchen.again.tip"));
        }
        return _act == Act.Eating ? (I18n.Get("kitchen.table.bite"), string.Empty) : (_gotText, _moreText);
    }
}
