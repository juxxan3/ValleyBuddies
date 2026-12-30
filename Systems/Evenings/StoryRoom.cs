using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// A bedtime story. The little one asks who it is about, where they went, what happened there and what they did, and whatever
/// is chosen comes out of the book and happens inside a cloud. When it ends the cloud comes apart, and the little one sleeps.
/// </summary>
internal sealed partial class StoryRoom : PaintedRoom
{
    private const int Choice = 20, Page = 60;
    private const double LettersPerSecond = 36, CardsAfter = 520;

    private enum Turn { Who, Start, Where, Place, What, Event, Then, Reply, End, Asleep, Door }

    private readonly Child _child;
    private readonly NPC? _mate;
    private readonly Farmer _me = Game1.player;
    private readonly StoryMemory _memory;

    private Turn _turn;
    private double _turnAt;
    private string[] _choices = Array.Empty<string>();
    private string _text = string.Empty;
    private CloudNote? _note, _old;

    private string _hero = string.Empty, _place = string.Empty, _what = string.Empty, _reply = string.Empty;
    private bool _isFinished, _isDone;

    protected override double DarkMs => _isFinished ? 900 : 240;

    internal StoryRoom(Child child, NPC? mate)
    {
        _child = child;
        _mate = mate;
        _memory = StoryMemory.Of(child);
        Arrange();
        Game1.playSound("sandyStep");
        Ask(Turn.Who);
    }

    private bool IsQuestion => _turn is Turn.Who or Turn.Where or Turn.What or Turn.Then;

    private double Since => Age - _turnAt;

    private object Tokens => new { hero = _hero.Length > 0 ? StoryShelf.NameOf(_hero) : string.Empty, childName = _child.displayName };

    /// <summary>How many letters of the page have been read aloud.</summary>
    private int Letters => (int)Math.Max(0, (Since - 260) * LettersPerSecond / 1000);

    private bool IsRead => Letters >= _text.Length;

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (!IsQuestion)
            return;
        for (int i = 0; i < _choices.Length; i++)
            things.Add(Choice + i);
    }

    protected override Rectangle BoxOf(int id) => id is >= Choice and < Page
        ? _choices.Length == 3 ? Box(13 + (id - Choice) * 66, 119, 46, 38) : Box(6 + (id - Choice) * 50, 119, 46, 38)
        : Rectangle.Empty;

    protected override int Behind(int x, int y) => IsQuestion ? Nothing : Page;

    protected override void Point(int over)
    {
        if (over == Page)
            Over = Page;
        else
            base.Point(over);
    }

    protected override int Natural => IsQuestion ? Choice : Page;

    protected override void GoBack()
    {
        // once it has an ending, a story is over however it is closed
        Game1.playSound("bigDeSelect");
        Leave();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true) => GoBack();

    // ------------------------------------------------------------------ the little one asks
    private void Ask(Turn turn)
    {
        (_turn, _turnAt) = (turn, Age);
        string words;
        switch (turn)
        {
            case Turn.Who:
                _choices = StoryShelf.HeroesFor(_child, _memory);
                // they want last night's again, as everybody does
                words = _memory.LastHero is { } last && _memory.IsFrom(Game1.Date.TotalDays - 1)
                    ? I18n.Get("story.ask.again", new { hero = StoryShelf.NameOf(last) })
                    : EveningModule.Turned("story.ask.hero", 2);
                break;
            case Turn.Where:
                _choices = StoryShelf.PlacesFor(_child);
                words = I18n.Get("story.ask.place", Tokens);
                break;
            case Turn.What:
                _choices = StoryShelf.EventsFor(_child, _place);
                words = I18n.Get("story.ask.event", Tokens);
                break;
            default:
                _choices = StoryShelf.RepliesFor(_child, _what);
                words = I18n.Get("story.ask.then", Tokens);
                break;
        }
        Speak(_child, words, turn == Turn.Who ? CloudMood.Night : CloudMood.Shiny, 104);
        Connect();
    }

    private void Speak(NPC who, string words, CloudMood mood, int widest)
    {
        _note?.Leave(Now);
        _old = _note;
        _note = new CloudNote(who, words, mood, widest * Px, 0, Px);
    }

    /// <summary>A page of the story.</summary>
    private void Read(Turn turn, string key)
    {
        (_turn, _turnAt, _text) = (turn, Age, I18n.Get(key, Tokens));
        _choices = Array.Empty<string>();
        _note?.Leave(Now);
        Game1.playSound(TradesBook.PageCue);
        Connect();
        PlayStage();
    }

    protected override void Do(int id)
    {
        if (id == Page)
        {
            GoOn();
            return;
        }
        if (id - Choice is var which && (which < 0 || which >= _choices.Length))
            return;
        string picked = _choices[which];
        Rectangle card = BoxOf(id);
        Burst(card.Center.ToVector2(), CloudBit.Star, 6, 26f);
        Game1.playSound("smallSelect");
        switch (_turn)
        {
            case Turn.Who:
                _hero = picked;
                Read(Turn.Start, "story.start." + picked);
                break;
            case Turn.Where:
                _place = picked;
                Read(Turn.Place, "story.place." + picked);
                break;
            case Turn.What:
                _what = picked;
                Read(Turn.Event, "story.event." + picked);
                break;
            case Turn.Then:
                _reply = picked;
                Read(Turn.Reply, "story.reply." + picked);
                break;
        }
    }

    /// <summary>A click finishes the page that is being read, and the next one turns it.</summary>
    private void GoOn()
    {
        if (_turn is not (Turn.Asleep or Turn.Door) && !IsRead)
        {
            _turnAt = Age - 260 - _text.Length * 1000 / LettersPerSecond;
            return;
        }
        switch (_turn)
        {
            case Turn.Start:
                Ask(Turn.Where);
                break;
            case Turn.Place:
                Ask(Turn.What);
                break;
            case Turn.Event:
                Ask(Turn.Then);
                break;
            case Turn.Reply:
                Read(Turn.End, "story.end." + _what);
                // from here on it counts, however it is closed
                BedtimeModule.Finish(_child, _hero, _reply);
                _isFinished = true;
                break;
            case Turn.End:
                FallAsleep();
                break;
            case Turn.Asleep when Since > 900:
                ComeIn();
                break;
            case Turn.Door when Since > 1500:
                LeaveOnce();
                break;
        }
    }

    // ------------------------------------------------------------------ good night
    private void FallAsleep()
    {
        (_turn, _turnAt) = (Turn.Asleep, Age);
        Speak(_child, EveningModule.Turned("story.sleep", 3, Tokens), CloudMood.Sleepy, 104);
        Game1.playSound("breathin");
        BreakStage();
        Connect();
    }

    private void ComeIn()
    {
        if (_mate == null)
        {
            LeaveOnce();
            return;
        }
        (_turn, _turnAt) = (Turn.Door, Age);
        _isMateHeard = false;
        Game1.playSound("woodyStep");
    }

    private bool _isMateHeard;

    private void LeaveOnce()
    {
        if (_isDone)
            return;
        _isDone = true;
        Leave();
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        switch (_turn)
        {
            // nobody has to click to hear the end of a page, only to choose
            case Turn.Start or Turn.Place or Turn.Event or Turn.Reply or Turn.End when IsRead && Since > 260 + _text.Length * 1000 / LettersPerSecond + (_turn is Turn.End ? 4600 : 2400):
                GoOn();
                break;
            case Turn.Asleep when Since > 4400:
                ComeIn();
                break;
            case Turn.Door:
                if (!_isMateHeard && Since > 1500)
                {
                    _isMateHeard = true;
                    Speak(_mate!, EveningModule.Turned("story.mate", 3, Tokens), CloudMood.Love, 120);
                }
                if (Since > 6800)
                    LeaveOnce();
                break;
        }
        TickStage();
    }
}
