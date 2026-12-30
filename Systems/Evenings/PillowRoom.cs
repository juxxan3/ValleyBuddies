using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Tidy;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// The last talk of the day, sitting up in bed with the lamp on. They tell you what they did, ask about your day, promise you
/// something for tomorrow and tell you what is worth knowing. Everything that is seen in the room answers when it is touched,
/// and the day ends when the lamp is put out.
/// </summary>
internal sealed partial class PillowRoom : PaintedRoom
{
    private const int Lamp = 1, Window = 2, Quilt = 3, Face = 4, Paws = 5, Photo = 6, Drawing = 7, Books = 8, Topic = 10, Answer = 20, Page = 60;
    private const int Topics = 4, TheirDay = 0, YourDay = 1, Next = 2, Star = 3;

    private readonly record struct Said(string Text, int Look, CloudMood Mood);

    private readonly record struct Choice(string Text, Action Do);

    private readonly NPC _mate;
    private readonly Farmer _me = Game1.player;
    private readonly string _name;
    private readonly Pet? _pet;
    private readonly string? _child;

    /// <summary>Who the last bedtime story was about: it is what the little one has drawn.</summary>
    private readonly string? _tale;
    private readonly Queue<Said> _toSay = new();
    private readonly List<Choice> _choices = new(), _nextChoices = new();
    private readonly bool[] _done = new bool[Topics];
    private readonly List<string> _hints;
    private int _hint, _tugs;

    private CloudNote? _note, _old;
    private int _look = CloudIcons.Happy;
    private double _saidAt = -10000, _readUntil, _tugAt = -10000, _starAt = -10000, _kissAt = -10000, _choicesAt;
    private bool _isLampOff;
    private Promise _promise;

    protected override double DarkMs => _isLampOff ? 1500 : 240;

    internal PillowRoom(NPC mate)
    {
        _mate = mate;
        _name = EveningModule.NameFor(mate, _me);
        _pet = _me.getPet();
        (_child, _tale) = LittleOne();
        _hints = PillowTalk.Hints(mate, _me);
        SeeValley();
        Arrange();
        Game1.playSound("sandyStep");
        bool wasAsleep = mate.isSleeping.Value;
        Say(new Said(wasAsleep ? I18n.Get("pillow.hello.asleep", Tokens) : EveningModule.Line(_mate, "pillow.hello", Tokens, 2), wasAsleep ? CloudIcons.Neutral : CloudIcons.Happy, CloudMood.Night));
    }

    private object Tokens => new { playerName = _name, npcName = _mate.displayName };

    /// <summary>A little one of the house, if there is one: there is a drawing of theirs on the wall.</summary>
    private (string? Name, string? Tale) LittleOne()
    {
        foreach (Child child in (_mate.currentLocation ?? Game1.currentLocation).characters.OfType<Child>())
        {
            if (child.Age != 3)
                continue;
            // (whoever has just heard a story is asleep: the drawing of it is for tomorrow)
            StoryMemory stories = StoryMemory.Of(child);
            return (child.displayName, stories.Day < Game1.Date.TotalDays ? stories.LastHero : null);
        }
        return (null, null);
    }

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_isLampOff)
            return;
        if (_choices.Count > 0)
        {
            for (int i = 0; i < _choices.Count; i++)
                things.Add(Answer + i);
            return;
        }
        if (_toSay.Count > 0)
            return;
        for (int i = 0; i < Topics; i++)
            things.Add(Topic + i);
        things.Add(Lamp);
        things.Add(Face);
        if (_pet != null)
            things.Add(Paws);
        things.Add(Quilt);
        things.Add(Photo);
        if (_child != null)
            things.Add(Drawing);
        things.Add(Books);
        things.Add(Window);
    }

    private const int StripTall = 15;

    protected override Rectangle BoxOf(int id) => id switch
    {
        Lamp => Box(290, 53, 32, 42),
        Window => Box(12, 12, 74, 54),
        Face => Box(186, 28, 92, 84),
        Quilt => Box(186, 124, 40, 14),
        Paws => Box(206, 136, 66, 38),
        Photo => Box(65, 59, 24, 22),
        Drawing => Box(152, 11, 32, 26),
        Books => Box(104, 18, 44, 20),
        >= Answer and < Page => Box(6, 177 - (_choices.Count - (id - Answer)) * StripTall, 176, StripTall - 1),
        >= Topic and < Answer => Box(12 + (id - Topic) * 43, 135, RoundSide, RoundSide),
        _ => Rectangle.Empty
    };

    /// <summary>While there is more to be said, a click anywhere goes on.</summary>
    protected override int Behind(int x, int y) => _toSay.Count > 0 && !_isLampOff ? Page : Nothing;

    protected override void Point(int over)
    {
        if (over == Page)
            Over = Page;
        else
            base.Point(over);
    }

    protected override int Natural => _toSay.Count > 0 ? Page : _choices.Count > 0 ? Answer : Lamp;

    protected override void GoBack()
    {
        if (_choices.Count > 0)
        {
            // nothing has to be answered
            _choices.Clear();
            _nextChoices.Clear();
            Hush();
            Connect();
            Game1.playSound("smallSelect");
            return;
        }
        if (_toSay.Count > 0)
        {
            GoOn();
            return;
        }
        Game1.playSound("bigDeSelect");
        Leave();
    }

    // ------------------------------------------------------------------ talking
    private void Say(params Said[] words)
    {
        _toSay.Clear();
        foreach (Said each in words)
            _toSay.Enqueue(each);
        _choices.Clear();
        _nextChoices.Clear();
        GoOn();
    }

    private void Ask(Said words, params Choice[] choices)
    {
        Say(words);
        _nextChoices.AddRange(choices);
        ShowChoices();
    }

    private void GoOn()
    {
        if (_toSay.Count == 0)
            return;
        Said now = _toSay.Dequeue();
        _note?.Leave(Now);
        _old = _note;
        _note = new CloudNote(_mate, now.Text, now.Mood, 142 * Px, 0, Px);
        _look = now.Look;
        _saidAt = Age;
        _readUntil = Age + CloudNote.TimeFor(now.Text) + 1500;
        ShowChoices();
        Connect();
    }

    /// <summary>The answers come out with the last of the words.</summary>
    private void ShowChoices()
    {
        if (_toSay.Count > 0 || _nextChoices.Count == 0)
            return;
        _choices.AddRange(_nextChoices);
        _nextChoices.Clear();
        _choicesAt = Age;
        Connect();
    }

    private void Hush()
    {
        _note?.Leave(Now);
        _look = CloudIcons.Happy;
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        if (_toSay.Count > 0 ? Age > _readUntil : _choices.Count == 0 && Age > _readUntil + 2600 && _note is { IsLeaving: false })
        {
            if (_toSay.Count > 0)
                GoOn();
            else
                Hush();
        }
        if (_isLampOff && Age > _saidAt + 2100)
            Leave(static () =>
            {
                Game1.exitActiveMenu();
                if (Game1.currentLocation is { } house)
                    EveningModule.Sleep(house);
            });
    }

    // ------------------------------------------------------------------ what each thing does
    protected override void Do(int id)
    {
        if (id == Page)
        {
            GoOn();
            return;
        }
        if (id >= Answer)
        {
            Choice choice = _choices[id - Answer];
            Game1.playSound("smallSelect");
            _choices.Clear();
            Connect();
            choice.Do();
            return;
        }
        switch (id)
        {
            case Topic + TheirDay:
                Game1.playSound("dwop");
                Talked(TheirDay);
                Say(new Said(PillowTalk.TheirDay(_mate, _me), CloudIcons.Neutral, CloudMood.Night), new Said(EveningModule.Line(_mate, "pillow.own", Tokens, 2), CloudIcons.Happy, CloudMood.Shiny));
                break;
            case Topic + YourDay:
                Game1.playSound("dwop");
                AskAboutYou();
                break;
            case Topic + Next:
                Game1.playSound("dwop");
                AskTomorrow();
                break;
            case Topic + Star:
                Game1.playSound("dwop");
                TellHint();
                break;
            case Lamp:
                PutOut();
                break;
            case Window:
                LookOut();
                break;
            case Quilt:
                Tug();
                break;
            case Face:
                Kiss();
                break;
            case Paws:
                _pet!.playContentSound();
                Burst(Spot(238f, 146f), CloudBit.HeartSmall, 5, 20f);
                Say(new Said(I18n.Get("pillow.pet", new { playerName = _name, petName = _pet.displayName }), CloudIcons.Happy, CloudMood.Sleepy));
                break;
            case Photo:
                Game1.playSound("shwip");
                Say(new Said(PhotoLine(), CloudIcons.Love, CloudMood.Love));
                break;
            case Drawing:
                Game1.playSound("shwip");
                Say(new Said(_tale != null
                    ? I18n.Get("pillow.drawing.story", new { childName = _child, hero = StoryShelf.NameOf(_tale) })
                    : I18n.Get("pillow.drawing", new { playerName = _name, childName = _child }), CloudIcons.Happy, CloudMood.Sunny));
                break;
            case Books:
                Game1.playSound("shwip");
                Say(new Said(EveningModule.Line(_mate, "pillow.book", Tokens, 2), CloudIcons.Neutral, CloudMood.Night));
                break;
        }
    }

    private void Talked(int topic)
    {
        if (!_done.AsSpan().Contains(true))
        {
            // a good talk is worth more than a gift
            _me.changeFriendship(20, _mate);
            Tomorrow.SleepWell(_me);
        }
        _done[topic] = true;
    }

    private string PhotoLine()
    {
        int days = _me.friendshipData.TryGetValue(_mate.Name, out Friendship? bond) ? Math.Max(0, Game1.Date.TotalDays - (bond.WeddingDate ?? Game1.Date).TotalDays) : 0;
        return days < 2 ? I18n.Get("pillow.photo.new", Tokens) : I18n.Get("pillow.photo", new { playerName = _name, count = days });
    }

    // ------------------------------------------------------------------ your day
    private void AskAboutYou()
    {
        Ask(new Said(EveningModule.Line(_mate, "pillow.ask", Tokens, 2), CloudIcons.Neutral, CloudMood.Night),
            new Choice(I18n.Get("pillow.you.good"), () => Hear("pillow.good", CloudIcons.Happy, CloudMood.Sunny)),
            new Choice(I18n.Get("pillow.you.hard"), () => Hear("pillow.hard", CloudIcons.Love, CloudMood.Love)),
            new Choice(I18n.Get("pillow.you.tale"), TellTale));
    }

    private void Hear(string key, int look, CloudMood mood)
    {
        Talked(YourDay);
        if (mood == CloudMood.Love)
            Burst(Spot(232f, 40f), CloudBit.HeartSmall, 6, 24f);
        Say(new Said(EveningModule.Line(_mate, key, Tokens, 2), look, mood));
    }

    private void TellTale()
    {
        Talked(YourDay);
        int which = 1 + Game1.random.Next(5);
        Say(new Said(I18n.Get("pillow.tale." + which, Tokens), CloudIcons.Special, CloudMood.Shiny), new Said(EveningModule.Line(_mate, "pillow.tale.end", Tokens, 2), CloudIcons.Happy, CloudMood.Sunny));
    }

    // ------------------------------------------------------------------ tomorrow
    private void AskTomorrow()
    {
        if (_promise != Promise.None)
        {
            Say(new Said(I18n.Get("pillow.promised", Tokens), CloudIcons.Happy, CloudMood.Sunny));
            return;
        }
        if (PillowTalk.IsFestivalTomorrow)
        {
            Talked(Next);
            Say(new Said(I18n.Get("pillow.tomorrow.festival", Tokens), CloudIcons.Happy, CloudMood.Sunny));
            return;
        }
        var choices = new List<Choice>();
        foreach (Promise offer in PillowTalk.Offers(_mate, _me))
        {
            Promise what = offer;
            choices.Add(what == Promise.BreakfastMine
                ? new Choice(I18n.Get("pillow.plan.breakfast"), AskBreakfast)
                : new Choice(I18n.Get("pillow.plan." + what.ToString().ToLowerInvariant()), () => Agree(what)));
        }
        if (choices.Count == 0)
        {
            Rest();
            return;
        }
        choices.Add(new Choice(I18n.Get("pillow.plan.none"), Rest));
        string words = PillowTalk.LeavesTomorrow(_mate) ? I18n.Get("pillow.tomorrow.town", Tokens) : EveningModule.Line(_mate, "pillow.tomorrow", Tokens, 2);
        Ask(new Said(words, CloudIcons.Neutral, CloudMood.Breeze), choices.ToArray());
    }

    private void Rest()
    {
        Talked(Next);
        Say(new Said(EveningModule.Line(_mate, "pillow.plan.rest", Tokens, 2), CloudIcons.Happy, CloudMood.Sleepy));
    }

    private void AskBreakfast()
    {
        var choices = new List<Choice>();
        foreach (Promise breakfast in PillowTalk.Breakfasts)
        {
            Promise what = breakfast;
            choices.Add(new Choice(I18n.Get("pillow.plan." + what.ToString().ToLowerInvariant()), () => Agree(what)));
        }
        Ask(new Said(I18n.Get("pillow.breakfast.ask", Tokens), CloudIcons.Neutral, CloudMood.Yummy), choices.ToArray());
    }

    private void Agree(Promise what)
    {
        _promise = what;
        Tomorrow.Agree(_me, _mate, what);
        Talked(Next);
        Game1.playSound("newRecipe");
        Burst(Spot(12 + Next * 43 + 13f, 148f), CloudBit.Star, 6, 22f);
        string dish = Tomorrow.DishFor(what) is { } id ? ItemRegistry.GetDataOrErrorItem(id).DisplayName : string.Empty;
        string key = dish.Length > 0 ? "pillow.promise.breakfast" : "pillow.promise." + what.ToString().ToLowerInvariant();
        Say(new Said(I18n.Get(key, new { playerName = _name, dish }), CloudIcons.Happy, CloudMood.Sunny));
    }

    // ------------------------------------------------------------------ good to know
    private void TellHint()
    {
        Talked(Star);
        if (_hints.Count == 0)
        {
            Say(new Said(I18n.Get("pillow.hint.none", Tokens), CloudIcons.Neutral, CloudMood.Night));
            return;
        }
        Say(new Said(_hints[_hint % _hints.Count], CloudIcons.Neutral, CloudMood.Shiny));
        _hint++;
    }

    // ------------------------------------------------------------------ the things of the room
    private void LookOut()
    {
        string sky = Valley.IsStormy ? "storm" : Valley.IsRaining ? "rain" : Valley.IsSnowing ? "snow" : Valley.Night < 0.6f ? "dusk" : Valley.Season == 1 ? "summer" : "clear";
        Game1.playSound(sky switch { "storm" => "thunder_small", "rain" => "waterSlosh", "snow" => "snowyStep", "summer" => "crickets", _ => "owl" });
        if (sky is "clear" or "summer")
            _starAt = Age + 500;
        Say(new Said(I18n.Get("pillow.window." + sky, Tokens), CloudIcons.Neutral, sky is "clear" or "summer" ? CloudMood.Night : sky == "snow" ? CloudMood.Snow : sky == "dusk" ? CloudMood.Sad : CloudMood.Rain));
    }

    /// <summary>The oldest war there is: whose the blanket is.</summary>
    private void Tug()
    {
        _tugAt = Age;
        Game1.playSound("sandyStep");
        _tugs++;
        if (_tugs % 3 == 0)
            Say(new Said(I18n.Get("pillow.quilt.peace", Tokens), CloudIcons.Love, CloudMood.Love));
        else
            Say(new Said(EveningModule.Line(_mate, "pillow.quilt", Tokens, 2), _tugs % 3 == 1 ? CloudIcons.Special : CloudIcons.Happy, CloudMood.Breeze));
    }

    private void Kiss()
    {
        _kissAt = Age;
        Game1.playSound("dwop");
        Burst(Spot(232f, 52f), CloudBit.Heart, 5, 30f);
        Burst(Spot(232f, 52f), CloudBit.HeartSmall, 7, 44f);
        Say(new Said(EveningModule.Line(_mate, "pillow.kiss", Tokens, 2), CloudIcons.Love, CloudMood.Love));
    }

    /// <summary>Good night: the lamp goes out, and with it the day.</summary>
    private void PutOut()
    {
        Say(new Said(EveningModule.Line(_mate, "pillow.night", Tokens, 2), CloudIcons.Love, CloudMood.Sleepy));
        Game1.playSound("openBox");
        _isLampOff = true;
        _saidAt = Age;
        Over = Nothing;
        Connect();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true) => GoBack();
}
