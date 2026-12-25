using System;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>The strip of paper at the foot of the table: what is under the hand and what can be done with it.</summary>
internal sealed partial class WorkTable
{
    private const int Tips = 8;
    private const double TipMs = 9000, NoticeMs = 3200;

    private string _makeText = string.Empty, _noThings = string.Empty;
    private (int, int, int, int, int, int) _about = (-99, 0, 0, 0, 0, 0);
    private (string First, string Second) _said = (string.Empty, string.Empty);
    private double _saidAt, _noticeAt = -99999;
    private string? _notice;

    private void ReadWords()
    {
        _makeText = I18n.Get($"table.make.{_trade.Key}");
        _noThings = I18n.Get("table.things.none");
    }

    /// <summary>Something that has just happened, said once.</summary>
    private void Notice(string text) => (_notice, _noticeAt) = (text, Age);

    private void DrawWords(SpriteBatch b)
    {
        if (_notice != null && Age - _noticeAt < NoticeMs)
        {
            Paper.DrawStrip(b, Px, width, height, _notice, string.Empty, 0);
            return;
        }
        if (_notice != null)
        {
            _notice = null;
            _saidAt = Age;
        }

        // the words are only looked for again when there is something else to say
        var about = IsBusy
            ? (1000 + Over, (int)_act, 0, _ask, 0, 0)
            : (Over, (int)_tool, (int)_page * 1000 + _leaf[(int)_page], _sheet, _dye, Over == Nothing ? (int)(Age / TipMs) % Tips : (int)_board.Twins);
        if (about != _about)
        {
            _about = about;
            (string, string) now = IsBusy ? StageWords() : TableWords();
            if (now != _said)
                (_said, _saidAt) = (now, Age);
        }
        Paper.DrawStrip(b, Px, width, height, _said.First, _said.Second, Age - _saidAt);
    }

    private (string First, string Second) TableWords()
    {
        switch (Over)
        {
            case Nothing:
                return (I18n.Get("table.rest", new { table = I18n.Get($"table.name.{_trade.Key}"), level = _level }), I18n.Get($"table.tip.{(int)(Age / TipMs) % Tips + 1}"));
            case Cloth:
                return _tool == Tool.Stamp ? (I18n.Get("table.stamp", new { number = _stamp + 1 }), I18n.Get("table.stamp.tip")) : ToolWords((int)_tool);
            case >= 0 and < 12:
                return ToolWords(Over);
            case > Pot and <= Pot + Pots:
                return (I18n.Get("table.pot", new { number = Over - Pot }), I18n.Get("table.pot.tip"));
            case >= Tab and < Tab + 5:
                string tab = ((Page)(Over - Tab)).ToString().ToLowerInvariant();
                return (I18n.Get("table.tab." + tab), I18n.Get("table.tab." + tab + ".tip"));
            case >= Cell and < Cell + CellsPerLeaf when IndexOf(Over - Cell) is var index and >= 0:
                return CellWords(index);
            case PageBefore or PageAfter:
                return (I18n.Get("table.page", new { number = _leaf[(int)_page] + 1, total = LeavesOf(_page) }), I18n.Get("table.page.tip"));
            case Field:
                return (I18n.Get("table.mix.field"), I18n.Get("table.mix.tip"));
            case Ribbon:
                return (I18n.Get("table.mix.hue"), I18n.Get("table.mix.tip"));
            case >= Chip and < Chip + Chips:
                return (I18n.Get($"table.chip.{Over - Chip + 1}"), I18n.Get("table.mix.tip"));
            case MoldBefore or MoldAfter or MoldSheet:
                string mold = I18n.Get("crafts.mold", new { number = _sheet + 1, total = _cuts });
                return (mold, _sheet < _open ? I18n.Get("table.mold.tip") : I18n.Get("table.mold.closed", new { level = LevelOf(_sheet) }));
            case Way:
                return (I18n.Get($"crafts.{_trade.Key}.way.{Way0 + 1}"), I18n.Get("table.way.tip"));
            case View:
                return (I18n.Get("table.view"), I18n.Get("table.view.tip"));
            case Model:
                return (_live.NextWearer is { } next ? I18n.Get("table.model", new { name = next.displayName }) : I18n.Get("table.model.me"), I18n.Get("table.model.tip"));
            case Sign:
                bool has = Game1.player.Items.ContainsId(_trade.MaterialId);
                return (I18n.Get(has ? "crafts.sign_tip" : "crafts.need", new { item = _material.DisplayName }), has ? I18n.Get("crafts.risk", new { percent = (int)Math.Round(CraftsModule.SpoilChance(_level) * 100) }) : string.Empty);
            case OrderCard when Wanted is { } order:
                return OrderWords(order);
            case Close:
                return (I18n.Get("table.close"), I18n.Get("table.close.tip"));
            default:
                return (string.Empty, string.Empty);
        }
    }

    /// <summary>The level at which a paper pattern opens.</summary>
    private int LevelOf(int cut)
    {
        int level = 1;
        while (level < CraftsModule.MaxLevel && CraftsModule.MoldsAt(level, _trade) <= cut)
            level++;
        return level;
    }

    private static (string First, string Second) ToolWords(int tool) => tool switch
    {
        0 => (I18n.Get("crafts.tool.brush"), I18n.Get("table.tip.size")),
        1 => (I18n.Get("crafts.tool.fill"), I18n.Get("table.tip.fill")),
        2 => (I18n.Get("crafts.tool.eraser"), I18n.Get("table.tip.size")),
        3 => (I18n.Get("crafts.tool.dropper"), I18n.Get("table.tip.dropper")),
        4 => (I18n.Get("table.tool.line"), I18n.Get("table.tip.line")),
        5 => (I18n.Get("table.tool.box"), I18n.Get("table.tip.shape")),
        6 => (I18n.Get("table.tool.circle"), I18n.Get("table.tip.shape")),
        7 => (I18n.Get("table.tool.hand"), I18n.Get("table.tip.hand")),
        Mirror => (I18n.Get("crafts.tool.mirror"), I18n.Get("table.tip.mirror")),
        Back => (I18n.Get("crafts.tool.undo"), "Ctrl+Z"),
        Forth => (I18n.Get("table.tool.redo"), "Ctrl+Y"),
        _ => (I18n.Get("crafts.clear"), I18n.Get("table.tip.wash")),
    };

    private (string First, string Second) CellWords(int index)
    {
        switch (_page)
        {
            case Page.Cloths:
                return index == 0 ? (I18n.Get("crafts.surprise"), I18n.Get("table.surprise.tip")) : (I18n.Get("table.cloth", new { number = index, total = CraftBank.PatternCount }), I18n.Get("table.cloth.tip"));
            case Page.Stamps:
                return (I18n.Get("table.stamp", new { number = index + 1 }), I18n.Get("table.stamp.tip"));
            case Page.Things:
                return (_bag[index].Item.DisplayName, I18n.Get("table.things.tip"));
            case Page.Book when index == Keep:
                return (I18n.Get("table.book.keep"), I18n.Get("table.book.keep.tip"));
            case Page.Book when index == Copy:
                return (I18n.Get("table.book.copy"), I18n.Get("table.book.copy.tip"));
            case Page.Book when index == Paste:
                return (I18n.Get("table.book.paste"), I18n.Get("table.book.paste.tip"));
            case Page.Book:
                DesignBook.Leaf leaf = _designs[index - FirstDesign];
                if (leaf.Record is not { } record)
                    return (I18n.Get("table.book.sketch"), I18n.Get("table.book.sketch.tip"));
                return (record.Maker is { Length: > 0 } maker ? I18n.Get("crafts.signed_any", new { maker, farm = record.Farm }) : I18n.Get("crafts.unsigned_any"), I18n.Get("table.book.lay"));
            default:
                return (string.Empty, string.Empty);
        }
    }
}
