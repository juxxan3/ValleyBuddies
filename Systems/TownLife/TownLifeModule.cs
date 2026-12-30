using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.TownLife;

/// <summary>What really happened in one week of this save. Counted by the host, a little every day.</summary>
public sealed class WeekFacts
{
    public int Rain { get; set; }
    public int Storm { get; set; }
    public int Snow { get; set; }
    public int PassedOut { get; set; }
    public int Gifts { get; set; }
    public int Fish { get; set; }
    public int MineFloors { get; set; }
    public int Buildings { get; set; }
    public int Gold { get; set; }
    /// <summary>The key of the festival, like "spring13": everybody reads its name in their own language.</summary>
    public string Festival { get; set; } = string.Empty;
    /// <summary>The day of the last festival and of the last storm. People talk about them on the days after.</summary>
    public int FestivalDay { get; set; } = -99;
    public int StormDay { get; set; } = -99;
    public List<string> Birthdays { get; set; } = new();
    public List<string> BirthdayGifts { get; set; } = new();
    public Dictionary<string, int> Shipped { get; set; } = new();
    public bool Wedding { get; set; }
    public bool Baby { get; set; }
    public bool SeasonStart { get; set; }
}

public sealed class TownLifeState
{
    public int Week { get; set; } = -1;
    public WeekFacts ThisWeek { get; set; } = new();
    public WeekFacts LastWeek { get; set; } = new();
    public string Farmer { get; set; } = string.Empty;
    public bool Primed { get; set; }
    public uint SeenEarned { get; set; }
    public uint SeenFish { get; set; }
    public int SeenMine { get; set; }
    public int SeenBuildings { get; set; }
    public int SeenChildren { get; set; }
    public string SeenSpouse { get; set; } = string.Empty;
    /// <summary>What the town has already said, and in which week: a piece of news is not told twice in the same words.</summary>
    public Dictionary<string, int> Told { get; set; } = new();
}

/// <summary>One thing a villager says. It travels as a key and its ingredients, so every player reads it in their own language.</summary>
public sealed class TownLine
{
    public string Where { get; set; } = string.Empty;
    public string Speaker { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Farmer { get; set; } = string.Empty;
    public string Npc { get; set; } = string.Empty;
    public string Item { get; set; } = string.Empty;
    public string Festival { get; set; } = string.Empty;
    public string Keeper { get; set; } = string.Empty;
    public string Customer { get; set; } = string.Empty;
    public string Toward { get; set; } = string.Empty;
    public int Count { get; set; }
    public int Duration { get; set; } = 4200;
    public int Delay { get; set; }
    public int Emote { get; set; } = -1;
}

/// <summary>One thing a villager does with a dish, a glass or a present.</summary>
public sealed class TownAct
{
    public string Where { get; set; } = string.Empty;
    public string Npc { get; set; } = string.Empty;
    public string Toward { get; set; } = string.Empty;
    public string ItemId { get; set; } = string.Empty;
    public int Kind { get; set; }
    public bool Drink { get; set; }
    public bool Last { get; set; }
    public string Sound { get; set; } = string.Empty;
    public int Delay { get; set; }
}

/// <summary>
/// v9.6.0 "Living town". Small scenes made from the game's own data, so they reach the villagers of any mod:
/// 1. The valley's week: a ledger of what really happened. Villagers bring it up, a neighbour answers, somebody who loves
///    what the farm shipped says so, a short gazette arrives every week and the Saloon keeps a chalkboard you can read.
/// 2. The counter: a customer next to the keeper of the place asks for "the usual", a real item of that shop.
/// 3. The table: people hold a real dish or glass, take bites and sips, clink glasses, and sit down on a free stool.
/// 4. Birthdays among neighbours: a visible present changes hands.
/// 5. People notice the farmer: worn out, hurt, out too late, soaked, or carrying something they love.
/// No Harmony patch. Multiplayer: in each place one player (the lowest id present) decides what happens and tells the others
/// there, as keys, so everybody sees the same scene in their own language. The ledger and the seats belong to the host.
/// </summary>
internal static partial class TownLifeModule
{
    private const string SaveKey = "ValleyBuddies.TownLife";
    private const string LineMessage = "TownLife.Line", ActMessage = "TownLife.Act", WeekMessage = "TownLife.Week";
    private const string BoardAction = "ValleyBuddies_TownBoard";
    private const string BoardAsset = "Mods/Juxxan.ValleyBuddies/TownBoard";
    private const int CheckEveryTicks = 60;
    private const float HearingTiles = 9f;
    private const int WeekTalkPerDay = 6, CounterPerDay = 10, OrdersSpokenPerDay = 5, ToastsPerDay = 4, BirthdaysPerDay = 3, NoticesPerDay = 3;
    private const int ReplyDelayMs = 2400;
    private const int MinStock = 6;                              // fewer things than this is a side stall, not the place's keeper
    private const int SpriteIdBase = 7_310_000, BoardSpriteId = 7_309_999;
    private static readonly string[] Topics =
    {
        "wedding", "baby", "festival", "birthday_gift", "birthday", "shipped", "gold", "storm", "rain", "snow", "mine", "fish",
        "building", "passed_out", "gifts", "season",
    };

    private static IModHelper? _helper;
    private static IMonitor? _monitor;
    private static string _modId = string.Empty;
    private static TownLifeState _state = new();
    private static readonly HashSet<string> SaidToday = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<string>> MenuByKeeper = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Patron> Patrons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, int> OrdersToday = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<NPC> Near = new();
    private static ulong _nextWeekTalk, _nextCounter, _nextToast, _nextBirthday, _nextNotice;
    private static int _weekTalks, _counters, _ordersSpoken, _toasts, _birthdays, _notices;
    private static string _patronsMap = string.Empty;
    private static bool _wasDriver;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        _modId = helper.ModRegistry.ModID;
        helper.Events.GameLoop.SaveLoaded += (_, _) => Load();
        helper.Events.GameLoop.DayStarted += (_, _) => OnDayStarted();
        helper.Events.GameLoop.DayEnding += (_, _) => OnDayEnding();
        helper.Events.GameLoop.Saving += (_, _) => Save();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Forget();
        helper.Events.Player.Warped += (_, e) =>
        {
            if (!e.IsLocalPlayer)
                return;
            ClearTable(e.OldLocation);
            PlaceBoard(e.NewLocation);
        };
        helper.Events.Multiplayer.ModMessageReceived += OnMessage;
        helper.Events.Multiplayer.PeerConnected += (_, _) => ShareWeek();
        helper.Events.Content.AssetRequested += (_, e) =>
        {
            if (e.NameWithoutLocale.IsEquivalentTo(BoardAsset))
                e.LoadFrom(BakeBoard, AssetLoadPriority.Exclusive);
        };
        GameLocation.RegisterTileAction(BoardAction, (_, _, who, _) =>
        {
            if (who == Game1.player)
                OpenBoard();
            return true;
        });
        helper.ConsoleCommands.Add("vb_townlife", "Valley Buddies: living town. Usage: vb_townlife [status|week|counter|table|seat|birthday|notice|board|gazette]", Command);
    }

    // ------------------------------------------------------------------ the week's ledger

    private static void Load()
    {
        Forget();
        if (!Context.IsMainPlayer || _helper == null)
            return;
        try
        {
            _state = _helper.Data.ReadSaveData<TownLifeState>(SaveKey) ?? new TownLifeState();
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[TownLife] Could not read the week's ledger, starting a new one: {ex.Message}", LogLevel.Warn);
            _state = new TownLifeState();
        }
    }

    private static void Save()
    {
        StandEverybodyUp(Game1.currentLocation);
        if (!Context.IsMainPlayer || _helper == null)
            return;
        try
        {
            _helper.Data.WriteSaveData(SaveKey, _state);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[TownLife] Could not save the week's ledger: {ex.Message}", LogLevel.Warn);
        }
    }

    private static void Forget()
    {
        _state = new TownLifeState();
        ResetDay();
        MenuByKeeper.Clear();
    }

    private static void ResetDay()
    {
        SaidToday.Clear();
        Patrons.Clear();
        OrdersToday.Clear();
        _patronsMap = string.Empty;
        _wasDriver = false;
        _nextWeekTalk = _nextCounter = _nextToast = _nextBirthday = _nextNotice = 0UL;
        _weekTalks = _counters = _ordersSpoken = _toasts = _birthdays = _notices = 0;
    }

    private static void OnDayStarted()
    {
        ResetDay();
        MenuByKeeper.Clear();
        PlaceBoard(Game1.currentLocation);
        int week = Game1.Date.TotalDays / 7;
        foreach (string old in _state.Told.Where(one => one.Value < week - 1).Select(static one => one.Key).ToList())
            _state.Told.Remove(old);
        if (!Context.IsMainPlayer)
            return;

        Farmer player = Game1.player;
        _state.Farmer = player.Name;
        if (!_state.Primed)                                     // first morning with this version: nothing before today counts
        {
            _state.Primed = true;
            Snapshot(player);
            _state.Week = week;
        }

        if (week != _state.Week)
        {
            _state.LastWeek = _state.ThisWeek;
            _state.ThisWeek = new WeekFacts();
            _state.Week = week;
            SendGazette();
        }

        // what has not ended yet (a storm, a festival, a birthday) is written down at night: nobody talks about it as if it were over
        WeekFacts facts = _state.ThisWeek;
        if (Game1.isRaining && !Game1.isLightning)
            facts.Rain++;
        else if (Game1.isSnowing)
            facts.Snow++;
        if (Game1.dayOfMonth == 1)
            facts.SeasonStart = true;
        ShareWeek();
    }

    /// <summary>The name of a festival in the language of this computer. Old saves kept the name itself.</summary>
    private static string FestivalName(string key)
    {
        if (key.Length == 0)
            return key;
        try
        {
            return DataLoader.Festivals_FestivalDates(Game1.temporaryContent).TryGetValue(key, out string? name) && !string.IsNullOrWhiteSpace(name) ? name : key;
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[TownLife] Could not read the name of the festival: {ex.Message}", LogLevel.Trace);
            return key;
        }
    }

    private static void OnDayEnding()
    {
        ClearTable(Game1.currentLocation);
        if (!Context.IsMainPlayer)
            return;
        Farmer player = Game1.player;
        WeekFacts facts = _state.ThisWeek;
        int today = Game1.Date.TotalDays;
        if (Game1.isLightning)
            (facts.Storm, facts.StormDay) = (facts.Storm + 1, today);
        if (Utility.isFestivalDay())
            (facts.Festival, facts.FestivalDay) = (Game1.currentSeason + Game1.dayOfMonth, today);

        foreach (Item? item in Game1.getFarm().getShippingBin(player))
        {
            if (item == null)
                continue;
            facts.Shipped[item.QualifiedItemId] = (facts.Shipped.TryGetValue(item.QualifiedItemId, out int had) ? had : 0) + item.Stack;
        }

        if (player.totalMoneyEarned > _state.SeenEarned)
            facts.Gold += (int)Math.Min(int.MaxValue / 2, player.totalMoneyEarned - _state.SeenEarned);
        if (player.stats.FishCaught > _state.SeenFish)
            facts.Fish += (int)(player.stats.FishCaught - _state.SeenFish);
        if (player.deepestMineLevel > _state.SeenMine)
            facts.MineFloors += player.deepestMineLevel - _state.SeenMine;
        int buildings = Game1.getFarm().buildings.Count;
        if (buildings > _state.SeenBuildings)
            facts.Buildings += buildings - _state.SeenBuildings;
        if (player.getChildrenCount() > _state.SeenChildren)
            facts.Baby = true;
        string spouse = player.isMarriedOrRoommates() ? player.spouse ?? string.Empty : string.Empty;
        if (spouse.Length > 0 && spouse != _state.SeenSpouse)
            facts.Wedding = true;
        if (Game1.timeOfDay >= 2600 || player.stamina <= 0f)
            facts.PassedOut++;

        NPC? birthday = ValleyBuddies.Utilities.Birthday.Today();
        if (birthday != null && !facts.Birthdays.Contains(birthday.Name))
            facts.Birthdays.Add(birthday.Name);
        foreach (string name in player.friendshipData.Keys)
        {
            int gifts = player.friendshipData[name].GiftsToday;
            if (gifts <= 0)
                continue;
            facts.Gifts += gifts;
            if (birthday != null && birthday.Name == name && !facts.BirthdayGifts.Contains(name))
                facts.BirthdayGifts.Add(name);
        }

        Snapshot(player);
    }

    private static void Snapshot(Farmer player)
    {
        _state.SeenEarned = player.totalMoneyEarned;
        _state.SeenFish = player.stats.FishCaught;
        _state.SeenMine = player.deepestMineLevel;
        _state.SeenBuildings = Game1.getFarm().buildings.Count;
        _state.SeenChildren = player.getChildrenCount();
        _state.SeenSpouse = player.isMarriedOrRoommates() ? player.spouse ?? string.Empty : string.Empty;
    }

    /// <summary>The topics a week gives, the most interesting first. Empty when it was a quiet week.</summary>
    private static List<string> TopicsOf(WeekFacts facts)
    {
        var list = new List<string>();
        foreach (string topic in Topics)
        {
            bool has = topic switch
            {
                "wedding" => facts.Wedding,
                "baby" => facts.Baby,
                "festival" => facts.Festival.Length > 0,
                "birthday_gift" => facts.BirthdayGifts.Count > 0,
                "birthday" => facts.Birthdays.Count > 0 && facts.BirthdayGifts.Count == 0,
                "shipped" => facts.Shipped.Count > 0 && facts.Shipped.Values.Max() >= 10 && ItemName(TopShipped(facts)).Length > 0,
                "gold" => facts.Gold >= 20000,
                "storm" => facts.Storm >= 1,
                "rain" => facts.Rain >= 3,
                "snow" => facts.Snow >= 2,
                "mine" => facts.MineFloors >= 10,
                "fish" => facts.Fish >= 15,
                "building" => facts.Buildings >= 1,
                "passed_out" => facts.PassedOut >= 2,
                "gifts" => facts.Gifts >= 8,
                "season" => facts.SeasonStart,
                _ => false,
            };
            if (has)
                list.Add(topic);
        }
        return list;
    }

    /// <summary>Who or what a piece of news is about.</summary>
    private static string SubjectOf(string topic, WeekFacts facts) => topic switch
    {
        "birthday" => facts.Birthdays[^1],
        "birthday_gift" => facts.BirthdayGifts[^1],
        "shipped" => TopShipped(facts),
        _ => string.Empty
    };

    /// <summary>A way to tell it that has not been heard yet. Nothing, when the town has already said it in every way.</summary>
    private static string? Fresh(string stem, int count, string about)
    {
        int start = Game1.random.Next(count);
        for (int i = 0; i < count; i++)
        {
            string key = $"{stem}.v{1 + ((start + i) % count)}";
            if (!_state.Told.ContainsKey(key + "|" + about))
                return key;
        }
        return null;
    }

    private static List<string> NewsNow(WeekFacts facts, GameLocation here)
    {
        List<string> topics = TopicsOf(facts);
        topics.RemoveAll(topic => !IsTimely(topic, facts, here) || Fresh($"townlife.week.{topic}", 3, SubjectOf(topic, facts)) == null);
        return topics;
    }

    /// <summary>People talk about the weather that they see, about a storm on the day after it, and about a festival for a few days.</summary>
    private static bool IsTimely(string topic, WeekFacts facts, GameLocation here) => topic switch
    {
        "storm" => Game1.Date.TotalDays - facts.StormDay == 1 && !Game1.isLightning,
        "festival" => Game1.Date.TotalDays - facts.FestivalDay is >= 1 and <= 4,
        "rain" => here.IsRainingHere(),
        "snow" => here.IsSnowingHere(),
        "season" => Game1.dayOfMonth <= 4,
        _ => true
    };

    private static string TopShipped(WeekFacts facts) => facts.Shipped.OrderByDescending(static pair => pair.Value).First().Key;

    /// <summary>Fills a line with what a topic of a week needs to be told.</summary>
    private static TownLine About(TownLine line, WeekFacts facts, string topic)
    {
        line.Festival = facts.Festival;
        switch (topic)
        {
            case "birthday_gift": line.Npc = facts.BirthdayGifts[^1]; break;
            case "birthday": line.Npc = facts.Birthdays[^1]; break;
            case "shipped":
                line.Item = TopShipped(facts);
                line.Count = facts.Shipped[line.Item];
                break;
            case "gold": line.Count = facts.Gold; break;
            case "storm": line.Count = facts.Storm; break;
            case "rain": line.Count = facts.Rain; break;
            case "snow": line.Count = facts.Snow; break;
            case "mine": line.Count = facts.MineFloors; break;
            case "fish": line.Count = facts.Fish; break;
            case "building": line.Count = facts.Buildings; break;
            case "passed_out": line.Count = facts.PassedOut; break;
            case "gifts": line.Count = facts.Gifts; break;
        }
        return line;
    }

    private static string FarmName() => _state.Farmer.Length > 0 ? _state.Farmer : Game1.MasterPlayer?.Name ?? Game1.player.Name;

    private static string Display(string npcName) => npcName.Length == 0 ? string.Empty : Game1.getCharacterFromName(npcName)?.displayName ?? npcName;

    private static string ItemName(string itemId) => itemId.Length == 0 ? string.Empty : ItemRegistry.GetData(itemId)?.DisplayName ?? string.Empty;

    /// <summary>The words of a line, in this player's language.</summary>
    private static string Words(TownLine line)
    {
        return I18n.Get(line.Key, new
        {
            farmerName = line.Farmer,
            npc = Display(line.Npc),
            item = ItemName(line.Item),
            count = line.Count,
            festival = FestivalName(line.Festival),
            keeper = Display(line.Keeper),
            customer = Display(line.Customer),
        });
    }

    /// <summary>The lines a week leaves written, for the gazette and for the chalkboard.</summary>
    private static List<string> Written(WeekFacts facts, int most)
    {
        var lines = new List<string>();
        foreach (string topic in TopicsOf(facts).Take(most))
            lines.Add("- " + Words(About(new TownLine { Key = $"townlife.gazette.{topic}", Farmer = FarmName() }, facts, topic)));
        return lines;
    }

    /// <summary>On the first day of a new week, last week becomes a short letter. It arrives the next morning, to everybody.</summary>
    private static void SendGazette()
    {
        if (DynamicMailService.Instance == null)
            return;
        var lines = new List<string> { I18n.Get("townlife.gazette.intro", new { farmerName = FarmName() }) };
        List<string> written = Written(_state.LastWeek, 6);
        if (written.Count == 0)
            lines.Add(I18n.Get("townlife.gazette.quiet"));
        lines.AddRange(written);
        lines.Add(I18n.Get("townlife.gazette.outro"));
        string title = I18n.Get("townlife.gazette.title"), body = string.Join("^^", lines);
        DynamicMailService.Instance.QueueLetter("ValleyGazette", title, body);
        if (!Context.IsMultiplayer)
            return;
        foreach (Farmer other in Game1.getOnlineFarmers())
        {
            if (other.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                DynamicMailService.Instance.QueueLetter("ValleyGazette", title, body, null, other.UniqueMultiplayerID, ModEntry.MultiplayerSync);
        }
    }

    // ------------------------------------------------------------------ multiplayer

    /// <summary>In each place one player decides what happens: the one with the lowest id who is there.</summary>
    private static bool IsDriver(GameLocation here)
    {
        if (!Context.IsMultiplayer)
            return true;
        long mine = Game1.player.UniqueMultiplayerID;
        foreach (Farmer other in here.farmers)
        {
            if (other.UniqueMultiplayerID < mine)
                return false;
        }
        return true;
    }

    private static void Send<T>(T message, string type) where T : class
    {
        if (!Context.IsMultiplayer || _helper == null || Game1.currentLocation == null)
            return;
        long mine = Game1.player.UniqueMultiplayerID;
        long[] others = Game1.currentLocation.farmers.Where(farmer => farmer.UniqueMultiplayerID != mine).Select(static farmer => farmer.UniqueMultiplayerID).ToArray();
        if (others.Length > 0)
            _helper.Multiplayer.SendMessage(message, type, new[] { _modId }, others);
    }

    private static void ShareWeek()
    {
        if (Context.IsMultiplayer && Context.IsMainPlayer && Context.IsWorldReady && _helper != null)
            _helper.Multiplayer.SendMessage(new TownLifeState { Week = _state.Week, ThisWeek = _state.ThisWeek, LastWeek = _state.LastWeek, Farmer = _state.Farmer, Primed = true }, WeekMessage, new[] { _modId });
    }

    private static void OnMessage(object? sender, ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != _modId || !Context.IsWorldReady)
            return;
        try
        {
            switch (e.Type)
            {
                case LineMessage:
                    Play(e.ReadAs<TownLine>());
                    break;
                case ActMessage:
                    Play(e.ReadAs<TownAct>());
                    break;
                case WeekMessage when !Context.IsMainPlayer:
                    Dictionary<string, int> told = _state.Told;
                    _state = e.ReadAs<TownLifeState>() ?? _state;
                    _state.Told = told;
                    break;
            }
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"[TownLife] A message from another player could not be read: {ex.Message}", LogLevel.Trace);
        }
    }

    /// <summary>Says it here and tells the other players in this place.</summary>
    private static void Emit(TownLine line)
    {
        Play(line);
        Send(line, LineMessage);
    }

    private static void Emit(TownAct act)
    {
        Play(act);
        Send(act, ActMessage);
    }

    private static TownLine NewLine(GameLocation here, NPC speaker, string key, int duration = 4200, int delay = 0, NPC? toward = null)
    {
        return new TownLine { Where = here.NameOrUniqueName, Speaker = speaker.Name, Key = key, Duration = duration, Delay = delay, Farmer = FarmName(), Toward = toward?.Name ?? string.Empty };
    }

    private static void Play(TownLine? line)
    {
        if (line == null)
            return;
        if (line.Key.StartsWith("townlife.week.", StringComparison.Ordinal) || line.Key.StartsWith("townlife.sold.", StringComparison.Ordinal))
            _state.Told[line.Key + "|" + line.Npc + line.Item] = Game1.Date.TotalDays / 7;
        if (line.Delay > 0)
            DelayedAction.functionAfterDelay(() => Show(line), line.Delay);
        else
            Show(line);
    }

    private static void Show(TownLine line)
    {
        if (!Context.IsWorldReady || Game1.eventUp || Game1.currentLocation is not { } here || here.NameOrUniqueName != line.Where)
            return;
        NPC? npc = here.getCharacterFromName(line.Speaker);
        if (npc == null || npc.isSleeping.Value || npc.IsInvisible)
            return;
        string words = Words(line);
        if (string.IsNullOrWhiteSpace(words))
            return;
        if (line.Toward.Length > 0 && !npc.isMoving() && here.getCharacterFromName(line.Toward) is { } other)
            npc.faceGeneralDirection(other.getStandingPosition());
        if (!Clouds.TalkAmount.IsSilent)
            Clouds.TalkAmount.Say(npc, words, line.Duration);
        if (line.Emote >= 0 && !npc.isMoving())
            npc.doEmote(line.Emote);
    }

    // ------------------------------------------------------------------ every second

    public static void Update(ulong ticks)
    {
        if (ticks % CheckEveryTicks != 0UL)
            return;
        if (!Context.IsWorldReady || Game1.eventUp || Game1.isFestival() || Game1.currentMinigame != null || Game1.player == null || Game1.currentLocation == null)
            return;
        if (Context.IsSplitScreen && Context.ScreenId != 0)
            return;                                              // one screen keeps the scenes; the state here is one per machine
        GameLocation here = Game1.currentLocation;
        try
        {
            if (here.Name == "Saloon" && here.getTemporarySpriteByID(BoardSpriteId) == null)
                PlaceBoard(here);                                // the game sweeps temporary sprites when a player re-enters the room
            bool driver = IsDriver(here);
            if (_patronsMap != here.NameOrUniqueName || driver != _wasDriver)
            {
                Patrons.Clear();
                _patronsMap = here.NameOrUniqueName;
                _wasDriver = driver;
                if (driver)
                    SweepHands(here);
            }

            if (_nextCounter == 0UL)
            {
                _nextCounter = ticks + 600UL;
                _nextWeekTalk = ticks + 1500UL;
                _nextToast = ticks + 1200UL;
                _nextBirthday = ticks + 900UL;
                _nextNotice = ticks + 1200UL;
                return;
            }

            if (driver)
            {
                TickTable(here, ticks);
                if (ticks >= _nextCounter && _counters < CounterPerDay && TryCounter(here))
                    _nextCounter = ticks + (ulong)Game1.random.Next(2700, 5400);
                if (ticks >= _nextBirthday && _birthdays < BirthdaysPerDay && TryBirthday(here))
                    _nextBirthday = ticks + (ulong)Game1.random.Next(3600, 7200);
                if (ticks >= _nextWeekTalk && _weekTalks < WeekTalkPerDay && TryWeekTalk(here))
                    _nextWeekTalk = ticks + (ulong)Game1.random.Next(5400, 10800);
            }

            if (ticks >= _nextNotice && _notices < NoticesPerDay && Game1.activeClickableMenu == null && !Game1.dialogueUp && TryNotice(here))
                _nextNotice = ticks + (ulong)Game1.random.Next(2400, 6000);
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"[TownLife] A living-town scene failed and was skipped: {ex}", LogLevel.Warn);
        }
    }

    private static bool CanAct(NPC? npc)
    {
        return npc != null && npc.IsVillager && !npc.IsInvisible && !npc.isSleeping.Value && npc is not TravelGuestNpc
            && !string.IsNullOrEmpty(npc.Name) && !NpcActionExecutor.Instance.IsManagedCompanion(npc.Name)
            && !LivingEvents.BubbleBreathingDirector.HasActiveBubble(npc) && !Evenings.EveningModule.IsAtSupper(npc);
    }

    private static bool IsOfTheFamily(NPC npc) => npc is StardewValley.Characters.Child || GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildNpc(npc);

    /// <summary>A variant of a line that nobody has said yet today, while there is one left.</summary>
    private static string Pick(string stem, int count)
    {
        int start = Game1.random.Next(count);
        for (int i = 0; i < count; i++)
        {
            string key = $"{stem}.v{1 + ((start + i) % count)}";
            if (SaidToday.Add("line:" + key))
                return key;
        }
        return $"{stem}.v{1 + start}";
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            int hash = 23;
            foreach (char c in text)
                hash = (hash * 31) + c;
            return hash & 0x7FFFFFFF;
        }
    }

    // ------------------------------------------------------------------ the Saloon's chalkboard

    /// <summary>A small chalkboard, painted here pixel by pixel: wooden frame, slate, chalk lines and a ledge with a piece of chalk.</summary>
    private static Texture2D BakeBoard()
    {
        const int w = 16, h = 28;
        var pixels = new Color[w * h];
        Color wood = new(133, 84, 46), woodDark = new(92, 54, 30), woodLight = new(176, 121, 70);
        Color slate = new(42, 66, 58), slateDark = new(30, 49, 44), chalk = new(226, 232, 218), chalkSoft = new(150, 172, 160), pink = new(232, 154, 170);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                Color color = Color.Transparent;
                if (y >= 2 && y <= 22 && x >= 1 && x <= 14)
                {
                    bool frame = y <= 3 || y >= 21 || x <= 2 || x >= 13;
                    color = frame ? (y == 2 || x == 1 ? woodLight : y == 22 || x == 14 ? woodDark : wood) : ((x + y) % 7 == 0 ? slateDark : slate);
                }
                else if (y == 23)
                    color = woodLight;                           // the ledge
                else if (y == 24)
                    color = woodDark;
                else if (y >= 25 && (x == 3 || x == 12))
                    color = woodDark;                            // two short legs down to the skirting board
                pixels[(y * w) + x] = color;
            }
        }

        void Chalk(int y, int from, int to, Color color)
        {
            for (int x = from; x <= to; x++)
                pixels[(y * w) + x] = color;
        }

        Chalk(5, 5, 10, chalk);                                  // a title
        Chalk(8, 4, 5, pink);
        Chalk(8, 7, 11, chalkSoft);
        Chalk(11, 4, 5, pink);
        Chalk(11, 7, 10, chalkSoft);
        Chalk(14, 4, 5, pink);
        Chalk(14, 7, 11, chalkSoft);
        Chalk(17, 4, 9, chalkSoft);
        Chalk(22, 10, 11, chalk);                                // the piece of chalk on the ledge

        var texture = new Texture2D(Game1.graphics.GraphicsDevice, w, h);
        texture.SetData(pixels);
        return texture;
    }

    /// <summary>The board hangs in the Saloon between the fireplace and the bear, when the room is the one the game ships.</summary>
    private static void PlaceBoard(GameLocation? here)
    {
        if (here == null || here.Name != "Saloon" || here.map == null)
            return;
        try
        {
            var buildings = here.map.GetLayer("Buildings");
            var front = here.map.GetLayer("Front");
            if (buildings == null || buildings.LayerWidth <= 24 || buildings.LayerHeight <= 17)
                return;
            var wall = buildings.Tiles[24, 16];
            if (wall == null || buildings.Tiles[24, 17] != null || front?.Tiles[24, 15] != null || front?.Tiles[24, 16] != null
                || (wall.Properties.TryGetValue("Action", out var action) && action.ToString() != BoardAction))
                return;                                          // another mod rearranged the room: no board rather than a board in a bad spot
            wall.Properties["Action"] = BoardAction;
            here.removeTemporarySpritesWithIDLocal(BoardSpriteId);   // the plain one also removes it for every other player here
            here.temporarySprites.Add(new TemporaryAnimatedSprite(BoardAsset, new Rectangle(0, 0, 16, 28), 600_000f, 1, 999_999, new Vector2(24 * 64f, (15 * 64f) + 12f), false, false, ((16 * 64f) + 40f) / 10000f, 0f, Color.White, 4f, 0f, 0f, 0f)
            {
                id = BoardSpriteId,
            });
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"[TownLife] The Saloon's chalkboard could not be hung: {ex.Message}", LogLevel.Trace);
        }
    }

    private static void OpenBoard()
    {
        var lines = new List<string> { I18n.Get("townlife.board.title"), string.Empty };
        List<string> written = Written(_state.ThisWeek, 5);
        if (written.Count == 0)
            written = Written(_state.LastWeek, 5);
        lines.Add(written.Count == 0 ? I18n.Get("townlife.board.quiet") : I18n.Get("townlife.board.week"));
        lines.AddRange(written);
        NPC? birthday = ValleyBuddies.Utilities.Birthday.Today();
        if (birthday != null)
        {
            lines.Add(string.Empty);
            lines.Add(I18n.Get("townlife.board.birthday", new { npc = birthday.displayName }));
        }
        if (OrdersToday.Count > 0)
        {
            string top = OrdersToday.OrderByDescending(static pair => pair.Value).First().Key;
            if (ItemName(top).Length > 0)
            {
                lines.Add(string.Empty);
                lines.Add(I18n.Get("townlife.board.order", new { item = ItemName(top) }));
            }
        }
        lines.Add(string.Empty);
        lines.Add(I18n.Get($"townlife.board.note.v{1 + (Game1.Date.TotalDays % 4)}"));
        Game1.playSound("woodyStep");
        Game1.activeClickableMenu = new LetterViewerMenu(string.Join("^", lines));
    }

    // ------------------------------------------------------------------ console

    private static void Command(string name, string[] args)
    {
        if (!Context.IsWorldReady)
        {
            _monitor?.Log("Load a save first.", LogLevel.Info);
            return;
        }
        GameLocation here = Game1.currentLocation;
        switch (args.Length > 0 ? args[0].ToLowerInvariant() : "status")
        {
            case "week":
                _state.ThisWeek.Rain = Math.Max(_state.ThisWeek.Rain, 3);
                _weekTalks = 0;
                SaidToday.RemoveWhere(static key => key.StartsWith("week:", StringComparison.Ordinal));
                _monitor?.Log($"week talk: {TryWeekTalk(here)}", LogLevel.Info);
                break;
            case "counter":
                _counters = 0;
                SaidToday.RemoveWhere(static key => key.StartsWith("counter:", StringComparison.Ordinal));
                _monitor?.Log($"counter talk: {TryCounter(here)}", LogLevel.Info);
                break;
            case "table":
            case "seat":
                foreach (Patron patron in Patrons.Values)
                {
                    patron.Still = 10;
                    patron.NextTick = 0UL;
                    patron.SeatTried = false;
                }
                _nextToast = 0UL;
                TickTable(here, ModEntry.CurrentTick);
                break;
            case "birthday":
                _birthdays = 0;
                SaidToday.RemoveWhere(static key => key.StartsWith("bday:", StringComparison.Ordinal));
                _monitor?.Log($"birthday scene: {TryBirthday(here)}", LogLevel.Info);
                break;
            case "notice":
                _notices = 0;
                SaidToday.RemoveWhere(static key => key.StartsWith("notice:", StringComparison.Ordinal));
                _monitor?.Log($"notice: {TryNotice(here)}", LogLevel.Info);
                break;
            case "board":
                PlaceBoard(here);
                OpenBoard();
                break;
            case "gazette":
                _state.LastWeek = _state.ThisWeek;
                SendGazette();
                _monitor?.Log("The gazette arrives tomorrow morning.", LogLevel.Info);
                break;
        }
        NPC? keeper = KeeperOf(here, mustServeFood: false);
        _monitor?.Log(keeper == null
            ? "keeper here: nobody"
            : $"keeper here: {keeper.Name}, sells {MenuOf(keeper).Count} things, {MenuOf(keeper).Count(IsFoodOrDrink)} to eat or drink, free to talk: {CanAct(keeper)}", LogLevel.Info);
        WeekFacts now = _state.ThisWeek;
        _monitor?.Log($"week {_state.Week}: this=[{string.Join(", ", TopicsOf(now))}] last=[{string.Join(", ", TopicsOf(_state.LastWeek))}] rain={now.Rain} storm={now.Storm} gold={now.Gold} shipped={now.Shipped.Count} gifts={now.Gifts} | driver here: {IsDriver(here)} | today: week talks {_weekTalks}, counters {_counters}, toasts {_toasts}, birthdays {_birthdays}, notices {_notices} | patrons here: "
            + string.Join(", ", Patrons.Select(static pair => $"{pair.Key}:{ItemName(pair.Value.ItemId)} x{pair.Value.Left}{(pair.Value.Holding ? "*" : string.Empty)}{(pair.Value.Seated ? " seated" : string.Empty)}")), LogLevel.Info);
    }
}
