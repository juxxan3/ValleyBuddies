using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.GameData;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The dining room. The dish crosses the whole kitchen at a run, covered and over your head; the lid is lifted, and it is
/// kept, or eaten there and then with whoever is around, bite by bite, until only the crockery is left.
/// </summary>
internal sealed partial class KitchenRoom
{
    /// <summary>The dish itself, while it is being eaten: a bite is taken wherever it is touched.</summary>
    internal const int Meal = 104;

    private const float ButtonGap = 66f, DishRow = 136f, CandleAside = 71f, CandleTop = 100f;
    private const int MostBites = 44;
    private const float NearEnd = 826f, FarFrom = 910f, UnderHand = 63f;
    private const double RiseMs = 340, ArriveMs = RiseMs + TableMs + 60, PutMs = 320, StarGoMs = 420, DrumMs = 620, LiftMs = 460, ShowMs = 560, BiteMs = 560, MyBiteMs = 1500, MouthMs = 260, LidMs = 700, FallStepMs = 17, BeatMs = 460;

    /// <summary>What the gramophone knows: songs of the valley that go well with a full table.</summary>
    private static readonly string[] Records = { "sweet", "honkytonky", "SettlingIn", "playful", "breezy", "50s" };

    /// <summary>Dishes that are not served hot, and those that are drunk.</summary>
    private static readonly HashSet<int> Cold = new() { 7, 11, 12, 13, 14, 22, 23, 24 }, Drunk = new() { 2, 12 };

    private sealed class Mouthful
    {
        internal Texture2D Piece = null!;
        internal Vector2 From;
        internal int Who;
        internal double Since;
    }

    // what is on the table; it is there from the moment it is served until the kitchen is empty again
    private CraftCooking.Batch? _batch;
    private DishPicture? _served;
    private SObject? _main;
    private string _title = string.Empty, _levelText = string.Empty, _nextText = string.Empty, _gotText = string.Empty, _moreText = string.Empty;
    private float _threadFrom, _threadTo;
    private int _newFrom, _newTo;
    private bool _isOpen, _isHandedOver, _isEaten, _hasPraised, _canRepeat;

    // the stars of the work
    private readonly List<(float How, Vector2 At, double When)> _stars = new();
    private int _steps = 1, _landed;

    // you
    private float _meX, _meFrom, _meLow;
    private double _meHopAt = -9999, _myStep;

    private readonly List<int> _buttons = new();
    private readonly List<string> _labels = new();

    // eating
    private readonly List<Mouthful> _mouthfuls = new();
    private int _bites, _biter;
    private double _nextBite, _myBite, _nextDrum, _nextFall;
    private float _reach = 10f;
    private bool _isFalling;

    // the gramophone
    private int _record = Nothing, _beat;
    private double _nextBeat;

    private bool HasSomething => _batch is { } batch && (batch.Dish != null || batch.Burnt > 0);

    private bool AreCandlesLit => Valley.Night > 0.35f;

    // ------------------------------------------------------------------ the stars
    private static double StarGoAt(int star) => 180 + 110 * star;

    /// <summary>When the last of them has gone into the dish.</summary>
    private double StarsEnd => _stars.Count == 0 ? 0 : StarGoAt(_stars.Count - 1) + StarGoMs;

    private double LiftAt => StarsEnd + 140 + DrumMs;

    /// <summary>Every step that has been finished gets its star, first those of the board and then the others.</summary>
    private void CountStars()
    {
        int cut = _chop?.Marks.Count ?? 0, all = cut + (_work?.Marks.Count ?? 0);
        while (_stars.Count < all)
        {
            HandWork.Step step = _stars.Count < cut ? _chop!.Marks[_stars.Count] : _work!.Marks[_stars.Count - cut];
            _stars.Add((step.How, step.At, Age));
            Cheer(step.How);
        }
    }

    // ------------------------------------------------------------------ from the stove to the table
    /// <summary>
    /// The hands are done, or were never wanted. Everything is decided here and nothing is told yet: the bag pays, the luck of
    /// the whole batch is drawn, and the lid keeps the secret until the dish is on the table.
    /// </summary>
    private void Serve()
    {
        LetGo();
        if (_isSkipping)
            _stars.Clear();
        float care = 0f;
        foreach ((float how, _, _) in _stars)
            care += how / _steps;

        ReadBag();
        SObject? main = ItemOf(_picked[0]), extra = ItemOf(_picked[1]);
        int count = Math.Min(_count, Most), made = CraftCooking.Made(Game1.player);
        CraftCooking.Batch? batch = main == null || count <= 0 ? null : CraftCooking.CookBatch(Game1.player, _kind, _plate, main.ItemId, extra?.ItemId, count, care);
        if (batch == null)
        {
            // something left the bag while the hands were busy
            string missing = FlourLeft <= 0 ? FlourWords() : I18n.Get("crafts.need", new { item = (main == null || _recipe?.Extra == null ? _recipe!.Main : _recipe.Extra).Item.DisplayName });
            Game1.playSound("cancel");
            Return();
            Notice(missing);
            return;
        }

        _main = (SObject)main!.getOne();
        _served = batch.Dish == null ? null : DishPicture.Of(_kind, _plate, CraftCooking.ColorOf(main), CraftCooking.GarnishOf(extra));
        Spend(main.ItemId, count);
        if (extra != null)
            Spend(extra.ItemId, count);
        ReadBag();
        _canRepeat = _picked[0] != null && Most > 0;
        (_batch, _isOpen, _isHandedOver, _isEaten, _hasPraised, _landed) = (batch, false, false, false, false, 0);
        ReadOutcome(batch, made);

        (_meFrom, _meLow, _meHopAt) = (_eye + Wide / 2f, HiddenLow, -9999);
        _meX = _meFrom;
        _note = null;
        Enter(Act.ToTable);
        Game1.playSound("dwop");
    }

    /// <summary>Takes so many of something out of the bag, the plainest first.</summary>
    private static void Spend(string id, int count)
    {
        IList<Item?> bag = Game1.player.Items!;
        while (count > 0)
        {
            int at = Nothing;
            for (int i = 0; i < bag.Count; i++)
            {
                if (bag[i] is SObject item && item.ItemId == id && CraftCooking.CanBeFilling(item) && (at == Nothing || item.Quality < bag[at]!.Quality))
                    at = i;
            }
            if (at == Nothing)
                return;
            int part = Math.Min(count, bag[at]!.Stack);
            bag[at] = bag[at]!.ConsumeStack(part);
            count -= part;
        }
    }

    /// <summary>What will be said of it, found once.</summary>
    private void ReadOutcome(CraftCooking.Batch batch, int madeBefore)
    {
        _title = I18n.Get(batch.Dish == null ? "crafts.cook.all_burnt" : batch.Quality switch { SObject.bestQuality => "crafts.cook.master", SObject.highQuality => "crafts.cook.gold", SObject.medQuality => "crafts.cook.silver", _ => "crafts.cook.done" });
        string flour = ItemRegistry.GetDataOrErrorItem(CraftCooking.FlourId).DisplayName, burnt = I18n.Get("crafts.cook.burnt_count", new { count = batch.Burnt });
        _gotText = batch.Dish == null ? burnt : I18n.Get("crafts.cook.got", new { count = batch.Dish.Stack, item = _dishName });
        _moreText = batch.Dish == null ? I18n.Get("kitchen.burnt.tip") : batch.Burnt > 0 ? burnt : batch.FlourSaved > 0 ? I18n.Get("crafts.kept_material", new { item = flour }) : string.Empty;

        int made = CraftCooking.Made(Game1.player), left = CraftsModule.LeftToNext(made);
        _levelText = batch.LeveledUp ? I18n.Get("crafts.level_up", new { trade = I18n.Get("crafts.cook.trade"), level = batch.LevelNow }) : I18n.Get("table.level", new { level = batch.LevelNow });
        (_threadFrom, _threadTo) = (CraftsModule.WayToNext(madeBefore), CraftsModule.WayToNext(made));
        (_newFrom, _newTo) = batch.NewForm ? (CraftCooking.TypesAt(CraftsModule.LevelFor(madeBefore)), CraftCooking.TypesAt(batch.LevelNow)) : (0, 0);
        _nextText = batch.NewForm ? I18n.Get("kitchen.learnt", new { count = _newTo - _newFrom }) : left > 0 ? I18n.Get("crafts.book.next", new { left }) : I18n.Get("crafts.book.master");
    }

    /// <summary>Everybody jumps, one after another.</summary>
    private void HopAll(double after = 0)
    {
        _meHopAt = Age + after;
        for (int i = 0; i < _guests.Count; i++)
            _guests[i].HopAt = Age + after + 60 * (i + 1);
    }

    private void UpdateTable(float past)
    {
        switch (_act)
        {
            case Act.ToTable:
                Run();
                break;
            case Act.Serving:
                Unveil();
                break;
            case Act.Result:
                if (!_hasPraised && Since > 1300)
                    Praise();
                if (_batch is { Dish: not null, Quality: > 0 } && !_isEaten && Game1.random.NextDouble() < past / (_batch.Master ? 170 : 430))
                    Burst(Spot(TableX - 50f + Game1.random.Next(100), DishRow - 60f + Game1.random.Next(56)), _batch.Master && Game1.random.Next(3) == 0 ? CloudBit.Star : CloudBit.Sparkle, 1, 2f, null, 700);
                break;
            case Act.Eating:
                Eat();
                break;
        }
        if (_record != Nothing && _act is Act.Result or Act.Eating && Age > _nextBeat)
        {
            // nobody can keep still with that music
            _nextBeat = Age + BeatMs;
            int who = _beat++ % (_guests.Count + 1);
            if (who == 0)
                _meHopAt = Age;
            else
                _guests[who - 1].HopAt = Age;
        }
    }

    private const float HiddenLow = 122f;

    /// <summary>
    /// The floor under you, a row of the room. With the dish you run along this side of the counter, nearer to us than anything
    /// else, and from there up to your place behind the table.
    /// </summary>
    private float MyRow => MathHelper.Lerp((height - Top) / (float)Px + 8f, Seats[0].Y, Ease(Math.Clamp((_meX - NearEnd) / (FarFrom - NearEnd), 0f, 1f)));

    /// <summary>You come up in front of the work with it over your head, and run.</summary>
    private void Run()
    {
        float up = 1f - (float)Math.Clamp(Since / RiseMs, 0, 1);
        _meLow = HiddenLow * up * up;
        // it is under the lid from the moment the lid passes in front of it
        if (_work != null && Since > RiseMs * 0.5)
            _work.IsServed = true;
        if (Since >= RiseMs)
            LookAt(Dining, TableMs);
        _meX = MathHelper.Lerp(_meFrom, SeatOf(0).X, Ease((float)Math.Clamp((Since - RiseMs) / (ArriveMs - RiseMs), 0, 1)));
        if (Since is > RiseMs and < ArriveMs && Age > _myStep)
        {
            _myStep = Age + 95;
            HandWork.Say("woodyStep", 1100 + (int)(Age / 95 % 2) * 180, 0.45f);
        }
        if (Since < ArriveMs + PutMs)
            return;
        DropWorks();
        Enter(Act.Serving);
        HandWork.Say("clank", 900);
        Burst(Spot(TableX, DishRow + 4f), CloudBit.Dot, 10, 30f, new Color(250, 240, 220), 520);
        HopAll();
        _nextDrum = 0;
    }

    /// <summary>The stars of the work go into the dish, the drum rolls, and the lid flies away.</summary>
    private void Unveil()
    {
        while (_landed < _stars.Count && Since >= StarGoAt(_landed) + StarGoMs)
        {
            int star = StarOf(_stars[_landed].How);
            if (star > 0)
            {
                HandWork.Say("miniharp_note", 900 + _landed * 200, 0.9f);
                Burst(Spot(TableX, DishRow - 40f), star == 3 ? CloudBit.Star : CloudBit.Sparkle, 6, 26f, null, 620);
            }
            _landed++;
        }
        if (_isOpen)
        {
            if (Since >= LiftAt + ShowMs)
                ShowResult();
            return;
        }
        double rolling = Since - StarsEnd - 140;
        if (rolling > 0 && Age > _nextDrum)
        {
            _nextDrum = Age + 70;
            HandWork.Say("drumkit6", 1200, 0.3f + 0.4f * (float)Math.Min(1, rolling / DrumMs));
        }
        if (Since < LiftAt)
            return;

        _isOpen = true;
        CraftCooking.Batch batch = _batch!;
        Vector2 dish = Spot(TableX, DishRow - 26f);
        if (batch.Dish == null)
        {
            HandWork.Say("fireball");
            Burst(dish, CloudBit.Dot, 18, 40f, new Color(70, 62, 66), 1000);
            Burst(dish, CloudBit.SteamA, 6, 22f, new Color(120, 110, 114), 1500);
        }
        else
        {
            Game1.playSound("reward");
            if (batch.LeveledUp)
                DelayedAction.playSoundAfterDelay("newArtifact", 700);
            if (batch.Master)
                DelayedAction.playSoundAfterDelay("yoba", 350);
            else if (batch.Quality > 0)
                DelayedAction.playSoundAfterDelay("discoverMineral", 350);
            Burst(dish, batch.Quality > 0 ? CloudBit.Star : CloudBit.Sparkle, 14 + Math.Min(3, batch.Quality) * 6, 62f, null, 1100);
        }
        HopAll();
    }

    /// <summary>Whoever cannot wait sees it at once.</summary>
    private void Hurry()
    {
        if (_act != Act.Serving)
            return;
        double now = _isOpen ? LiftAt + ShowMs : LiftAt;
        _landed = _stars.Count;
        _actSince = Math.Min(_actSince, Age - now);
    }

    private void ShowResult()
    {
        FindButtons();
        Enter(Act.Result);
    }

    private void FindButtons()
    {
        _buttons.Clear();
        _labels.Clear();
        if (_batch?.Dish != null && !_isEaten)
            Add(Together, _guests.Count > 0 ? "kitchen.table.together" : "kitchen.table.alone");
        Add(KeepAll, HasSomething ? "table.keep" : "kitchen.table.leave");
        if (_canRepeat)
            Add(Again, "crafts.cook.again");

        void Add(int id, string label)
        {
            _buttons.Add(id);
            _labels.Add(I18n.Get(label));
        }
    }

    // ------------------------------------------------------------------ what can be done with it
    private void DoAtTable(int id)
    {
        if (id == Gramophone)
        {
            NextRecord();
            return;
        }
        if (id == Meal)
        {
            BiteHere();
            return;
        }
        if (_act != Act.Result || Since < 700)
            return;
        switch (id)
        {
            case Together:
                Sit();
                return;
            case KeepAll:
                HandWork.Say(HasSomething ? "coin" : "smallSelect");
                HandOut();
                Return();
                return;
            case Again:
                HandOut();
                Refresh();
                if (_picked[0] != null && Most > 0)
                {
                    Start();
                    return;
                }
                Return();
                Notice(FlourLeft <= 0 ? FlourWords() : I18n.Get("kitchen.pick"));
                return;
        }
    }

    /// <summary>What was cooked and nobody has eaten goes to the bag. Once.</summary>
    private void HandOut()
    {
        if (_batch is not { } batch || _isHandedOver)
            return;
        _isHandedOver = true;
        ToTheBag(batch.Dish);
        if (batch.Burnt > 0)
            ToTheBag(CraftCooking.CreateBurnt(batch.Burnt));
    }

    /// <summary>The table is cleared: nothing of the last dish is left.</summary>
    private void ClearTable()
    {
        _served?.Dispose();
        foreach (Mouthful bite in _mouthfuls)
            bite.Piece.Dispose();
        _mouthfuls.Clear();
        _buttons.Clear();
        _labels.Clear();
        (_batch, _served, _main) = (null, null, null);
        (_isOpen, _isEaten) = (false, false);
    }

    // ------------------------------------------------------------------ eating
    /// <summary>
    /// Everybody takes a bite in turns, each from their own side of the dish. You bite where you touch it, and if you are
    /// slow you bite all the same: nobody lets it go cold.
    /// </summary>
    private void Sit()
    {
        int people = 1 + _guests.Count, bites = Math.Clamp(people * 3 + 3, 7, 14);
        _reach = MathF.Sqrt((_served?.Size ?? 900) / (bites * MathF.PI)) * 1.3f;
        (_bites, _biter, _nextBite, _myBite, _nextFall, _isFalling) = (0, 0, Age + 520, Age + 1700, 0, false);
        HandWork.Say("clank", 1700, 0.6f);
        HopAll();
        Enter(Act.Eating);
        if (_served?.Uncover() is not { } lid)
            return;
        _mouthfuls.Add(new Mouthful { Piece = lid.Piece, From = PlaceOf(lid), Who = Nothing, Since = Age });
        HandWork.Say("dwop", 1500);
    }

    /// <summary>Where a piece of the dish was, in the room.</summary>
    private static Vector2 PlaceOf((Texture2D Piece, Point Corner) bite) => new Vector2(TableX, DishRow) - DishPicture.Foot + new Vector2(bite.Corner.X + bite.Piece.Width / 2f, bite.Corner.Y + bite.Piece.Height / 2f);

    private void Eat()
    {
        for (int i = _mouthfuls.Count - 1; i >= 0; i--)
        {
            Mouthful bite = _mouthfuls[i];
            if (Age - bite.Since < (bite.Who == Nothing ? LidMs : MouthMs))
                continue;
            if (bite.Who != Nothing)
                HandWork.Say(Drunk.Contains(_kind) ? "gulp" : "eat", 1100 + bite.Who * 120, bite.Who == 0 ? 0.8f : 0.5f);
            if (bite.Who == 0)
                _meHopAt = Age;
            else if (bite.Who != Nothing && bite.Who <= _guests.Count)
                _guests[bite.Who - 1].HopAt = Age;
            bite.Piece.Dispose();
            _mouthfuls.RemoveAt(i);
        }
        if (_served != null && Age >= _nextFall)
        {
            // what was over a bite comes down
            _nextFall = Age + FallStepMs;
            bool wasFalling = _isFalling;
            _isFalling = _served.Settle();
            if (wasFalling && !_isFalling)
                HandWork.Say("dwop", 700, 0.3f);
        }
        if (_served is not { Eaten: < 1f } || _bites >= MostBites)
        {
            if (_mouthfuls.Count == 0)
                FinishEating();
            return;
        }
        if (_guests.Count > 0 && Age >= _nextBite)
        {
            _nextBite = Age + BiteMs;
            Bite(1 + _biter++ % _guests.Count, null);
        }
        if (Age >= _myBite)
            Bite(0, null);
    }

    /// <summary>With the mouse, the bite is taken where it points at.</summary>
    private void BiteHere()
    {
        if (_act != Act.Eating || _served == null || Since < 250)
            return;
        Vector2? wanted = null;
        if (!_usesKeys)
        {
            Vector2 corner = Whole(Spot(TableX, DishRow)) - DishPicture.Foot * Px;
            wanted = _served.NearestTo((new Vector2(Mouse.X, Mouse.Y) - corner) / Px);
        }
        Bite(0, wanted);
    }

    /// <param name="who">0 is you; the others, in the order they sit.</param>
    private void Bite(int who, Vector2? wanted)
    {
        if (who == 0)
            _myBite = Age + MyBiteMs;
        if (_served == null || (wanted ?? _served.FoodAt(Game1.random, SeatOf(who).X < TableX ? -1 : 1)) is not { } place || _served.Bite(place, _reach) is not { } bite)
            return;
        _bites++;
        Vector2 from = PlaceOf(bite);
        _mouthfuls.Add(new Mouthful { Piece = bite.Piece, From = from, Who = who, Since = Age });
        HandWork.Say("clank", 1900 + who * 90, 0.25f);
        if (_main != null)
            Burst(Spot(from.X, from.Y), CloudBit.Dot, 3, 9f, CraftCooking.ColorOf(_main), 420);
    }

    private Vector2 MouthOf(int who)
    {
        (float x, double hop) = who == 0 || who > _guests.Count ? (_meX, _meHopAt) : (_guests[who - 1].X, _guests[who - 1].HopAt);
        return new Vector2(x, RowOf(x, Math.Min(who, _guests.Count)) - 38f - HopOf(hop));
    }

    /// <summary>One dish for you and one for each of them, as far as there are; sharing the last one feeds everybody the same.</summary>
    private void FinishEating()
    {
        if (_act != Act.Eating || _batch?.Dish is not { } dish)
            return;
        foreach (Mouthful bite in _mouthfuls)
            bite.Piece.Dispose();
        _mouthfuls.Clear();
        _served?.EatUp();

        Farmer me = Game1.player;
        int energy = dish.staminaRecoveredOnConsumption(), health = dish.healthRecoveredOnConsumption();
        me.Stamina = Math.Min(me.MaxStamina, me.Stamina + energy);
        me.health = Math.Min(me.maxHealth, me.health + health);
        for (int i = 0; i < _guests.Count; i++)
        {
            NPC who = _guests[i].Who;
            Taste taste = OpinionOf(i);
            Show(i, taste);
            NpcActionExecutor.TryAwardDailyActivityFriendship(me, who, "kitchen_meal", taste switch { Taste.Love => 30, Taste.Like => 20, Taste.Fine => 12, _ => 5 }, 30);
            NpcActionExecutor.Instance?.RecordMemory(who.Name, "The farmer cooked for me in the workshop kitchen, and we ate it together at the big table until there was nothing left on the plate.");
            SkyMoments.Tell(me, who.Name, "eat");
        }

        _batch.Dish = dish.ConsumeStack(Math.Min(dish.Stack, 1 + _guests.Count)) as SObject;
        _isEaten = true;
        _title = I18n.Get("kitchen.table.empty");
        _gotText = I18n.Get("kitchen.energy", new { energy });
        _moreText = _batch.Dish == null ? string.Empty : I18n.Get("kitchen.left", new { count = _batch.Dish.Stack });
        Burst(Spot(_meX, RowOf(_meX, 0) - 60f), CloudBit.Bolt, 5, 16f, new Color(255, 226, 90), 1000);
        HandWork.Say("healSound", null, 0.7f);
        Thank();
        ShowResult();
    }

    /// <summary>Nobody turns up their nose at something that came out so well.</summary>
    private Taste OpinionOf(int i)
    {
        Taste taste = _main == null ? Taste.Fine : TasteOf(_guests[i].Who, _main);
        return taste == Taste.Fine && _batch is { Quality: >= SObject.highQuality } ? Taste.Like : taste == Taste.Like && _batch is { Master: true } ? Taste.Love : taste;
    }

    /// <summary>The first thing that is said when the lid goes up.</summary>
    private void Praise()
    {
        _hasPraised = true;
        if (_guests.Count == 0 || _batch is not { } batch)
            return;
        (string key, CloudMood mood) = batch.Dish == null ? (Any("kitchen.serve.burnt", 3), CloudMood.Sad) : batch.Master ? (Any("kitchen.serve.master", 2), CloudMood.Shiny) : batch.Quality > 0 ? (Any("kitchen.serve.good", 2), CloudMood.Shiny) : (Any("kitchen.serve.fine", 2), CloudMood.Yummy);
        Say(0, I18n.Get(key, new { item = _dishName, name = NameFor(0) }), mood);
    }

    /// <summary>And the last one, from whoever felt it most.</summary>
    private void Thank()
    {
        if (_guests.Count == 0 || _main == null)
            return;
        int loudest = 0, most = 0;
        for (int i = 0; i < _guests.Count; i++)
        {
            int strength = OpinionOf(i) switch { Taste.Love => 4, Taste.Hate => 3, Taste.Dislike => 2, _ => 1 };
            if (strength > most)
                (most, loudest) = (strength, i);
        }
        Taste taste = OpinionOf(loudest);
        string key = Morsel.IsStone(_main) ? LineOf(loudest, "kitchen.eat.stone", 3) : taste switch
        {
            Taste.Love => Any("kitchen.eat.love", 3),
            Taste.Dislike or Taste.Hate => Any("kitchen.eat.bad", 2),
            _ => Any("kitchen.eat.like", 3),
        };
        Say(loudest, I18n.Get(key, new { item = _main.DisplayName, name = NameFor(loudest) }), Morsel.IsStone(_main) ? CloudMood.Shiny : MoodOf(taste));
        _hasPraised = true;
    }

    // ------------------------------------------------------------------ the gramophone
    /// <summary>The next record, and silence after the last one.</summary>
    private void NextRecord()
    {
        int next = _record;
        StopRecord();
        do
            next++;
        while (next < Records.Length && Game1.soundBank?.Exists(Records[next]) != true);
        if (next >= Records.Length)
        {
            HandWork.Say("bigDeSelect");
            Notice(I18n.Get("kitchen.music.off"));
            return;
        }
        string song = Records[next];
        _record = next;
        _nextBeat = Age + BeatMs;
        bool isKnown = Game1.player.songsHeard.Contains(song);
        Game1.changeMusicTrack(song, track_interruptable: false, MusicContext.MiniGame);
        // hearing it here does not put it in anybody's jukebox
        if (!isKnown)
            Game1.player.songsHeard.Remove(song);
        HandWork.Say("bigSelect");
        Notice(I18n.Get("kitchen.music.on", new { song = Utility.getSongTitleFromCueName(song) }));
    }

    private void StopRecord()
    {
        if (_record == Nothing)
            return;
        _record = Nothing;
        Game1.stopMusicTrack(MusicContext.MiniGame);
    }

    // ------------------------------------------------------------------ drawing
    /// <summary>You: in front of everything while you run, and then in your place behind the table.</summary>
    private void DrawMe(SpriteBatch b, bool isNear)
    {
        if (_batch == null || _meX < 880f != isNear || !IsSeen(_meX - 16f, 32f))
            return;
        bool isRunning = _act == Act.ToTable && Since is > RiseMs and < ArriveMs, isCarrying = _act == Act.ToTable && Since < ArriveMs;
        Vector2 feet = Whole(Spot(_meX, MyRow + _meLow));
        DrawShade(b, feet);
        DrawFarmer(b, Game1.player, feet - new Vector2(0f, HopOf(_meHopAt) * Px), isRunning ? 1 : 2, isRunning ? (int)(Age / 75) % 4 : 0, Matrix.Identity, isCarrying);
    }

    /// <summary>The table with everybody behind it, the candles, the cat on its cushion and the gramophone.</summary>
    private void DrawDining(SpriteBatch b, float age)
    {
        if (!IsSeen(870f, 350f))
            return;
        DrawSunbeam(b, age);
        DrawGuests(b, isAtTable: true);
        DrawMe(b, isNear: false);
        Put(b, KitchenArt.Bits, KitchenArt.Table, TableX - 126f, 112f);
        // where nobody sits there is bread, and flowers of the season
        if (_guests.Count < 2)
            Put(b, KitchenArt.Bits, KitchenArt.Bread, TableX - 118f, 104f);
        if (_guests.Count < 3)
            Put(b, KitchenArt.Bits, KitchenArt.Flowers[Math.Clamp(Valley.Season, 0, 3)], TableX + 75f, 98f);
        for (int side = -1; side <= 1; side += 2)
        {
            float x = TableX + side * CandleAside;
            Put(b, KitchenArt.Bits, KitchenArt.Candle, x - 8f, CandleTop);
            if (AreCandlesLit)
                Put(b, KitchenArt.Bits, KitchenArt.Wick[(int)(age / 130f + side + 1f) % KitchenArt.Wick.Length], x - 4.5f, CandleTop - 5f, null, side < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
        }
        DrawNap(b, _pet, PetSpot);
        DrawGramophone(b, age);
    }

    /// <summary>It calls for attention a little when it is pointed at; when it plays, the record turns and the notes come out of its horn.</summary>
    private void DrawGramophone(SpriteBatch b, float age)
    {
        float swell = SwellOf(Gramophone);
        if (swell > 0.02f)
            DuoInk.Soft(b, Spot(1168f, 72f), 64f * Px, 72f * Px, Gold, 0.45f * swell);
        if (_record == Nothing)
        {
            if (swell > 0.02f)
                CloudBits.Draw(b, CloudBit.Note, Whole(Spot(1158f, 32f - 2f * swell)), Color.White * swell, Px);
            return;
        }
        // the shine of the record goes round and round
        float turn = age * 0.0082f;
        Fill(b, 1166.5f + MathF.Round(MathF.Cos(turn) * 9f), 76.5f + MathF.Round(MathF.Sin(turn) * 2f), 1f, 1f, Color.White * 0.9f);
        Fill(b, 1166.5f - MathF.Round(MathF.Cos(turn) * 6f), 76.5f - MathF.Round(MathF.Sin(turn) * 1.4f), 1f, 1f, Color.White * 0.6f);
        for (int i = 0; i < 4; i++)
        {
            float t = (age / 2600f + i / 4f) % 1f;
            CloudBits.Draw(b, i % 2 == 0 ? CloudBit.Note : CloudBit.NotePair, Whole(Spot(1158f - t * 34f + MathF.Sin(t * 9f + i) * 4f, 46f - t * 38f)), Color.White * Math.Min(1f, Math.Min(t * 6f, (1f - t) * 3f)), Px);
        }
    }

    /// <summary>The middle of the tray: over your head, through the air, and on the table.</summary>
    private Vector2 TrayAt
    {
        get
        {
            var home = new Vector2(TableX, DishRow + 2f);
            if (_act != Act.ToTable)
                return home;
            float bob = Since > RiseMs ? MathF.Round(MathF.Abs(MathF.Sin((float)Age * 0.021f)) * 2f) : 0f, t = (float)Math.Clamp((Since - ArriveMs) / PutMs, 0, 1);
            return Vector2.Lerp(new Vector2(_meX, MyRow + _meLow - UnderHand - bob), home, Ease(t)) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 18f);
        }
    }

    private void DrawServed(SpriteBatch b, float age)
    {
        if (_batch is not { } batch)
            return;
        Vector2 tray = TrayAt;
        if (!IsSeen(tray.X - 90f, 180f))
            return;
        double opened = _act == Act.Serving ? Since - LiftAt : 99999;
        bool isThere = _isOpen && !(_isHandedOver && !_isEaten);
        if (isThere && batch.Dish != null || isThere && _isEaten)
        {
            float open = Ease((float)Math.Clamp(opened / 380, 0, 1)) * (1f + 0.03f * MathF.Sin(age * 0.003f)), strength = _isEaten ? 0.25f : 0.6f + 0.1f * Math.Min(3, batch.Quality);
            Color tint = batch.Quality switch { SObject.bestQuality => new Color(255, 214, 120), SObject.highQuality => new Color(255, 200, 96), SObject.medQuality => new Color(196, 214, 250), _ => new Color(250, 206, 142) };
            StageLight.Draw(b, Spot(TableX, DishRow - 26f), Px * open, tint * strength, age);
            if (batch.Quality > SObject.medQuality && !_isEaten)
                StageLight.Draw(b, Spot(TableX, DishRow - 26f), Px * open * 1.3f, tint * (batch.Master ? 0.4f : 0.2f), -age * 0.7 + 90000);
        }
        DrawMe(b, isNear: true);
        Put(b, KitchenArt.Bits, KitchenArt.Tray, tray.X - 55f, tray.Y - 11f);

        if (isThere)
        {
            // it stands up when it is uncovered
            float up = opened < 260 ? MathF.Sin((float)Math.Max(0, opened) / 260f * MathF.PI) * 5f : 0f;
            if (_served != null)
                _served.Draw(b, Whole(Spot(TableX, DishRow - MathF.Round(up))), Px, Color.White);
            else
                Put(b, KitchenArt.Bits, KitchenArt.Coal, TableX - 29f, DishRow - 34f - MathF.Round(up));
            DrawSteam(b, age, batch.Dish == null && !_isEaten);
        }
        if (!_isOpen || opened < LiftMs)
        {
            float gone = _isOpen ? (float)Math.Clamp(opened / LiftMs, 0, 1) : 0f, tremble = 0f;
            if (_act == Act.ToTable)
                tremble = Since > RiseMs && (int)(Age / 60) % 2 == 0 ? 1f : 0f;
            else if (!_isOpen && Since > StarsEnd + 140)
                tremble = (int)(Age / 35) % 3 - 1;
            Put(b, KitchenArt.Bits, KitchenArt.Cloche, tray.X - 51f + tremble + gone * gone * 46f, tray.Y - 59f - gone * gone * 170f);
        }
        DrawMouthfuls(b);
    }

    /// <summary>What is hot, smokes; what is burnt, much more.</summary>
    private void DrawSteam(SpriteBatch b, float age, bool isBurnt)
    {
        if (_isEaten || !isBurnt && Cold.Contains(_kind))
            return;
        int many = isBurnt ? 6 : 3;
        for (int i = 0; i < many; i++)
        {
            float t = (age / (isBurnt ? 1700f : 2300f) + i / (float)many) % 1f, x = TableX - 14f + 28f * ((i * 2 + 1) / (float)(many * 2)) + MathF.Sin(t * 6f + i * 2f) * 4f;
            Rectangle puff = WorkArt.Steam[Math.Min(3, (int)(t * 4f))];
            b.Draw(WorkArt.Sheet, Whole(Spot(x, DishRow - 42f - t * 44f)), puff, (isBurnt ? new Color(74, 66, 72) : Color.White) * ((isBurnt ? 0.8f : 0.55f) * Math.Min(1f, (1f - t) * 2f)), 0f, new Vector2(9f), Px, i % 2 == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 1f);
        }
    }

    private void DrawMouthfuls(SpriteBatch b)
    {
        foreach (Mouthful bite in _mouthfuls)
        {
            if (bite.Who == Nothing)
            {
                // the cloth of the jar flies away like a kite
                float gone = (float)Math.Clamp((Age - bite.Since) / LidMs, 0, 1);
                b.Draw(bite.Piece, Whole(Spot(bite.From.X + gone * 30f, bite.From.Y - 150f * gone * (0.35f + 0.65f * gone))), null, Color.White, gone * 1.3f, new Vector2(bite.Piece.Width / 2f, bite.Piece.Height / 2f), Px, SpriteEffects.None, 1f);
                continue;
            }
            float t = (float)Math.Clamp((Age - bite.Since) / MouthMs, 0, 1);
            Vector2 at = Vector2.Lerp(bite.From, MouthOf(bite.Who), Ease(t)) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 10f);
            b.Draw(bite.Piece, Whole(Spot(at.X, at.Y)), null, Color.White, 0f, new Vector2(bite.Piece.Width / 2f, bite.Piece.Height / 2f), Px * (1f - 0.45f * t), SpriteEffects.None, 1f);
        }
    }

    // ------------------------------------------------------------------ how it came out
    private void DrawResult(SpriteBatch b)
    {
        if (_act is not (Act.Result or Act.Eating) || _batch is not { } batch)
            return;
        double since = Since;
        bool isLost = batch.Dish == null && !_isEaten;
        if (_act == Act.Result)
            DrawOutcome(b, _title, Math.Min(3, batch.Quality), isLost, since);
        else
            DrawOutcome(b, _enjoyText, 0, false, since);
        if (_act != Act.Result)
            return;
        if (!_isEaten)
        {
            DrawLearnt(b, batch, since);
            DrawNew(b, since);
        }
        for (int i = 0; i < _buttons.Count; i++)
            DrawChoice(b, _buttons[i], _labels[i], Ease((float)Math.Clamp((since - (_isEaten ? 500 : 900) - i * 110) / 240, 0, 1)));
    }

    /// <summary>A little card with the level, a golden thread that grows with every batch, and what is left for the next one.</summary>
    private void DrawLearnt(SpriteBatch b, CraftCooking.Batch batch, double since)
    {
        float open = Ease((float)Math.Clamp((since - 500) / 380, 0, 1));
        if (open <= 0f)
            return;
        const int wide = 78, bar = 5, gap = 3, edge = 6;
        CloudText head = Words(_levelText, wide - 14), rest = Words(_nextText, wide - 14);
        int tall = (int)MathF.Ceiling((head.Height + rest.Height) / Px) + bar + 2 * gap + 2 * edge;
        Rectangle card = Pane(4, 39, wide, tall);
        card.X -= (int)((1f - open) * (card.Right + 4 * Px));
        PaperSign.DrawCard(b, Px, card);
        float middle = card.Center.X, y = card.Y + edge * Px, beat = batch.LeveledUp ? 0.5f + 0.5f * MathF.Sin((float)Age * 0.008f) : 0f;
        head.Draw(b, new Vector2(middle, y + head.Height / 2f), Color.Lerp(PaperSign.Ink, new Color(196, 96, 20), beat));
        y += head.Height + gap * Px;
        float full = MathHelper.Lerp(_threadFrom, batch.LeveledUp ? 1f : _threadTo, Ease((float)Math.Clamp((since - 900) / 700, 0, 1)));
        if (batch.LeveledUp && since > 1700)
            full = _threadTo;
        DrawSpool(b, new Rectangle((int)middle - 29 * Px, (int)y, 58 * Px, bar * Px), full, 1f);
        y += (bar + gap) * Px;
        rest.Draw(b, new Vector2(middle, y + rest.Height / 2f), PaperSign.Pale);
    }

    /// <summary>The dishes that have just been learnt come up one by one in front of the window.</summary>
    private void DrawNew(SpriteBatch b, double since)
    {
        int many = _newTo - _newFrom;
        if (many <= 0)
            return;
        Texture2D sheet = Game1.content.Load<Texture2D>(CraftCooking.TextureName);
        for (int i = 0; i < many; i++)
        {
            float t = (float)Math.Clamp((since - 1200 - i * 170) / 260, 0, 1);
            if (t <= 0f)
                continue;
            int kind = _newFrom + i, sprite = CraftCooking.SpriteOf(kind + 1, 0, 0);
            Vector2 middle = Whole(PaneSpot(160f + (i - (many - 1) / 2f) * 21f, 52f - MathF.Round(MathF.Sin(t * MathF.PI) * 6f) + MathF.Round(MathF.Sin((float)Age * 0.004f + i) * 1.2f)));
            DuoInk.Soft(b, middle, 30f * Px, 30f * Px, Gold, 0.75f * t);
            foreach ((int which, Color tint) in new[] { (sprite, Color.White), (sprite + 1, Samples[kind]) })
            {
                b.Draw(sheet, middle + new Vector2(0.5f, 1f) * Px, CraftCooking.SourceOf(which), Color.Black * (0.3f * t), 0f, new Vector2(8f), Px, SpriteEffects.None, 1f);
                b.Draw(sheet, middle, CraftCooking.SourceOf(which), tint * t, 0f, new Vector2(8f), Px, SpriteEffects.None, 1f);
            }
        }
    }

    private void DrawChoice(SpriteBatch b, int id, string label, float open)
    {
        if (open <= 0f)
            return;
        float swell = SwellOf(id);
        (Vector2 middle, float size) = DrawRound(b, id, open);
        switch (id)
        {
            case Together when _guests.Count == 0:
                CloudMedallion.DrawSmall(b, Game1.player, SkyKind.Home, CloudMood.Yummy, middle, 1f, open, Now, swell * 2f, 11f * size / CloudMedallion.SmallReach);
                break;
            case Together:
                // as many faces as fit
                int faces = Math.Min(3, _guests.Count);
                float reach = faces switch { 1 => 11f, 2 => 8f, _ => 7f };
                for (int i = faces - 1; i >= 0; i--)
                {
                    float aside = (i - (faces - 1) / 2f) * (faces == 2 ? 11f : 8f);
                    CloudMedallion.DrawSmall(b, _guests[i].Who, swell > 0.5f ? CloudIcons.Happy : CloudIcons.Neutral, SkyKind.Home, CloudMood.Yummy, middle + new Vector2(aside, 0f) * size, 1f, open, Now, swell * 2f, -1f, reach * size / CloudMedallion.SmallReach);
                }
                break;
            case Again:
                Texture2D sheet = Game1.content.Load<Texture2D>(CraftCooking.TextureName);
                int sprite = CraftCooking.SpriteOf(_kind, _plate, 0);
                b.Draw(sheet, middle, CraftCooking.SourceOf(sprite), Color.White * open, 0f, new Vector2(8f), size, SpriteEffects.None, 1f);
                b.Draw(sheet, middle, CraftCooking.SourceOf(sprite + 1), (_main == null ? Samples[_kind - 1] : CraftCooking.ColorOf(_main)) * open, 0f, new Vector2(8f), size, SpriteEffects.None, 1f);
                break;
            default:
                if (HasSomething)
                    b.Draw(Game1.mouseCursors, middle, BagPiece, Color.White * open, 0f, new Vector2(4.5f, 6.5f), size * 1.3f, SpriteEffects.None, 1f);
                else
                    DrawPiece(b, Tools, BeforePiece, middle, size * 1.4f, swell * Px);
                break;
        }
        DrawUnder(b, id, label, (int)(ButtonGap - 10f), open, isOnTag: true);
    }
}
