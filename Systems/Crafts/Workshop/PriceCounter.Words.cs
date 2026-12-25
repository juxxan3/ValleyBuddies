using System;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The strip of paper of the counter: what is under the hand and what it does; and, while nothing is pointed at, the piece
/// that is on the scale with its price and what is good to know about selling.
/// </summary>
internal sealed partial class PriceCounter
{
    private const int Tips = 6;
    private const double TipMs = 9000, NoticeMs = 3200;

    private (int Over, int At, int Ask, int Turn, bool IsTied, Answer Says) _about = (-99, 0, 0, 0, false, Answer.Nothing);
    private (string First, string Second) _said = (string.Empty, string.Empty);
    private double _saidAt, _noticeAt = -99999;
    private string? _notice;

    private static string PriceText(int gold) => I18n.Get("crafts.price.gold", new { gold });

    /// <summary>Something that has just happened, said once.</summary>
    private void Notice(string text) => (_notice, _noticeAt) = (text, Age);

    /// <summary>The numbers of the slate have to be written again.</summary>
    private void Reckon()
    {
        _changedAt = Age;
        if (Shown is { IsTied: true } good)
            _tagText = PriceText(good.Ask);
    }

    private void DrawStrip(SpriteBatch b)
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
        int turn = Over == Nothing ? (int)(Age / TipMs) % Tips : Over is Before or After ? _page : 0;
        var about = (Over, _at, Shown?.Ask ?? 0, turn, Shown?.IsTied ?? false, Over >= Folk && Over - Folk < _folk.Count ? _folk[Over - Folk].Next : Answer.Nothing);
        if (about != _about)
        {
            _about = about;
            if (WordsOf(turn) is var now && now != _said)
                (_said, _saidAt) = (now, Age);
        }
        Paper.DrawStrip(b, Px, width, height, _said.First, _said.Second, Age - _saidAt);
    }

    private (string First, string Second) WordsOf(int turn)
    {
        switch (Over)
        {
            case Close:
                return (I18n.Get("counter.close"), I18n.Get("counter.close.tip"));
            case Sign:
                return (I18n.Get("counter.sign"), I18n.Get("counter.close.tip"));
            case Bell:
                return (I18n.Get("counter.bell"), I18n.Get("counter.bell.tip"));
            case Before or After:
                return (I18n.Get("counter.page", new { page = _page + 1, pages = Pages }), I18n.Get("counter.page.tip"));
            case >= Cell and < Cell + Cells when InCell(Over) is { } piece:
                return (piece.Item.DisplayName, piece == Shown ? I18n.Get("counter.cell.shown") : I18n.Get(piece.IsTied ? "counter.cell.tied" : "counter.cell.tip", new { gold = piece.Ask }));
            case >= Folk when Over - Folk < _folk.Count:
                Shopper who = _folk[Over - Folk];
                return (who.Who.displayName, I18n.Get(Shown == null ? "counter.folk.none" : who.Next switch { Answer.Yes => "counter.folk.yes", Answer.Maybe => "counter.folk.maybe", _ => "counter.folk.no" }));
        }
        if (Shown is not { } good)
            return (I18n.Get("counter.none"), I18n.Get("counter.none.tip"));
        switch (Over)
        {
            case Show:
                return (good.Item.DisplayName, I18n.Get("counter.show.tip", new { gold = good.Usual }));
            case Purse:
                return (I18n.Get("counter.more", new { gold = good.Step }), I18n.Get("counter.more.tip"));
            case Coins:
                return (I18n.Get("counter.less", new { gold = good.Step }), I18n.Get("counter.less.tip"));
            case Key + 2:
                return (I18n.Get("counter.usual", new { gold = good.Usual }), I18n.Get("counter.usual.tip"));
            case >= Key and < Key + 5:
                int coins = KeyCoins[Over - Key], ask = CraftTags.Clamp(Math.Max(1, good.Ask + coins * good.Step), good.Usual);
                return (I18n.Get(coins > 0 ? "counter.key.more" : "counter.key.less", new { count = Math.Abs(coins) }), I18n.Get("counter.key.tip", new { gold = ask }));
            case Crank:
                return good.IsTied ? (I18n.Get("counter.tied", new { gold = good.Ask }), I18n.Get("counter.tied.tip")) : (I18n.Get("counter.crank", new { gold = good.Ask }), I18n.Get("counter.crank.tip"));
            case Slate:
                double odds = good.OddsAt(good.Ask);
                return (I18n.Get("counter.slate", new { percent = (int)Math.Round(odds * 100) }), good.Ask == good.Best ? I18n.Get("counter.slate.best", new { gold = (int)Math.Round(odds * good.Ask / 100) * 100 }) : I18n.Get("counter.slate.tip", new { gold = (int)Math.Round(odds * good.Ask / 100) * 100, best = good.Best }));
            default:
                return (I18n.Get("counter.rest", new { item = good.Item.DisplayName, gold = good.Ask }), I18n.Get($"counter.tip.{turn + 1}"));
        }
    }
}
