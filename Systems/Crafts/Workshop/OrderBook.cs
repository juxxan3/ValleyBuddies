using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData.Characters;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What the neighbours have asked this player to make: which notes are on the board, when the next one comes, who has been
/// answered and what is left to be told. Every player has their own, written on themselves, so a guest keeps theirs too.
/// </summary>
internal static class OrderBook
{
    private const string Prefix = "juxxan.valleybuddies/Orders";
    private const string OpenKey = Prefix, NextKey = Prefix + "Next", DoneKey = Prefix + "Done", RestKey = Prefix + "Rest", CountKey = Prefix + "Count", LineKey = Prefix + "Line";

    /// <summary>How many notes fit on the board, and how many pieces hang from the string under it.</summary>
    internal const int Most = 3, Hung = 8;

    /// <summary>How many days a note waits, and how long somebody lets you be after an answer.</summary>
    private const int Waits = 14, RestDays = 5;

    /// <summary>How often a note is one of the stories, while there are any left that can be told.</summary>
    private const double Stories = 0.85;

    /// <summary>
    /// What they pay, as a part of the travel price of the piece, for hands of each level: a beginner's shirt is a kindness
    /// between neighbours and a master's is worth all of it.
    /// </summary>
    private static readonly double[] Shares = { 0.03, 0.08, 0.20, 0.45, 1.0 };

    private sealed class Ledger
    {
        internal string? Text;
        internal List<Order> Notes = new();
    }

    /// <summary>One of the pieces that hang from the string: what it is, whose and since when.</summary>
    internal readonly record struct Delivered(string ItemId, string Who, int Day);

    private static readonly PerScreen<Ledger> Ledgers = new(static () => new Ledger());
    private static readonly List<Order> None = new();

    internal static int Today => Game1.Date.TotalDays;

    private static bool IsOn => TogetherOptions.Current.Orders && Game1.player != null;

    // ------------------------------------------------------------------ what is written
    internal static string Read(string key) => Game1.player?.modData.TryGetValue(key, out string? text) == true ? text : string.Empty;

    internal static void Write(string key, string text)
    {
        if (text.Length > 0)
            Game1.player.modData[key] = text;
        else
            Game1.player.modData.Remove(key);
    }

    private static int ReadNumber(string key, int otherwise = 0)
        => int.TryParse(Read(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : otherwise;

    private static void WriteNumber(string key, int number) => Write(key, number.ToString(CultureInfo.InvariantCulture));

    /// <summary>The entries of a list with a day at the end of each, like <c>name:112</c>.</summary>
    private static Dictionary<string, int> ReadDays(string key)
    {
        var days = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string entry in Read(key).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = entry.LastIndexOf(':');
            if (colon > 0 && int.TryParse(entry[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day))
                days[entry[..colon]] = day;
        }
        return days;
    }

    private static void WriteDays(string key, Dictionary<string, int> days)
        => Write(key, string.Join(';', days.Select(static pair => pair.Key + ":" + pair.Value.ToString(CultureInfo.InvariantCulture))));

    /// <summary>The notes on the board of this player, the oldest first.</summary>
    internal static IReadOnlyList<Order> Notes => IsOn ? NotesOf() : None;

    private static List<Order> NotesOf()
    {
        Ledger ledger = Ledgers.Value;
        string text = Read(OpenKey);
        if (ledger.Text == text)
            return ledger.Notes;
        ledger.Text = text;
        ledger.Notes = new List<Order>();
        foreach (string line in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Order.Read(line) is { } order)
                ledger.Notes.Add(order);
        }
        return ledger.Notes;
    }

    private static void Save(List<Order> notes)
    {
        string text = string.Join(';', notes.Select(static order => order.Write()));
        Write(OpenKey, text);
        Ledgers.Value.Text = text;
        Ledgers.Value.Notes = notes;
    }

    /// <summary>How many pieces have been made for others.</summary>
    internal static int Count => ReadNumber(CountKey);

    /// <summary>The last pieces that were given, the newest last.</summary>
    internal static List<Delivered> Line
    {
        get
        {
            var line = new List<Delivered>();
            foreach (string entry in Read(LineKey).Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = entry.Split('~');
                if (parts.Length == 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day))
                    line.Add(new Delivered(parts[0], parts[1], day));
            }
            return line;
        }
    }

    internal static bool HasNews => Notes.Any(static order => !order.IsSeen);

    /// <summary>The notes have been looked at.</summary>
    internal static void LookAt()
    {
        List<Order> notes = NotesOf();
        if (notes.TrueForAll(static order => order.IsSeen))
            return;
        foreach (Order order in notes)
            order.IsSeen = true;
        Save(notes);
    }

    // ------------------------------------------------------------------ the days
    /// <summary>The first time somebody opens their workshop, two neighbours have already heard of it.</summary>
    internal static void Begin()
    {
        if (!IsOn || Read(NextKey).Length > 0)
            return;
        List<Order> notes = NotesOf();
        Random dice = Utility.CreateDaySaveRandom(Game1.player.UniqueMultiplayerID % 9973, 7);
        for (int i = 0; i < 2; i++)
        {
            if (Invent(notes, dice) is { } order)
                notes.Add(order);
        }
        // with nobody around yet, it is asked again tomorrow
        WriteNumber(NextKey, Today + (notes.Count > 0 ? 2 : 1));
        Save(notes);
    }

    /// <summary>The notes nobody answered come down without a word, and now and then a new one goes up.</summary>
    internal static void NewDay()
    {
        if (!IsOn || Read(NextKey).Length == 0)
            return;
        List<Order> notes = NotesOf();
        foreach (Order late in notes.Where(static order => order.Until < Today).ToList())
        {
            notes.Remove(late);
            Rest(late.Who);
        }
        Order? fresh = null;
        if (Today >= ReadNumber(NextKey) && notes.Count < Most)
        {
            Random dice = Utility.CreateDaySaveRandom(Game1.player.UniqueMultiplayerID % 9973, 7);
            fresh = Invent(notes, dice);
            if (fresh != null)
                notes.Add(fresh);
            WriteNumber(NextKey, Today + 2 + dice.Next(2));
        }
        Save(notes);
        if (fresh != null)
            Game1.addHUDMessage(new HudNotice(I18n.Get("order.news", new { name = fresh.Name })) { noIcon = true });
    }

    /// <summary>There is room on the board again: somebody else will take it soon.</summary>
    private static void HurryNext() => WriteNumber(NextKey, Math.Min(ReadNumber(NextKey, Today + 2), Today + 2));

    private static void Rest(string who)
    {
        Dictionary<string, int> rests = ReadDays(RestKey);
        foreach (string name in rests.Where(static pair => pair.Value < Today).Select(static pair => pair.Key).ToList())
            rests.Remove(name);
        rests[who] = Today + RestDays;
        WriteDays(RestKey, rests);
    }

    // ------------------------------------------------------------------ who asks for what
    private static bool Knows(Farmer me, string who)
        => me.friendshipData.TryGetValue(who, out Friendship friendship) && !friendship.IsDivorced() && NPC.TryGetData(who, out _);

    private static bool IsMarried(string who)
    {
        foreach (Farmer farmer in Game1.getAllFarmers())
        {
            if (farmer.spouse == who && farmer.friendshipData.TryGetValue(who, out Friendship friendship) && (friendship.IsMarried() || friendship.IsRoommate()))
                return true;
        }
        return false;
    }

    /// <summary>Something new for the board, or nothing if there is nobody to ask for it.</summary>
    private static Order? Invent(List<Order> notes, Random dice)
    {
        Farmer me = Game1.player;
        if (CraftsModule.Registry is not { } registry)
            return null;
        Dictionary<string, int> done = ReadDays(DoneKey), rests = ReadDays(RestKey);
        var busy = new HashSet<string>(notes.Select(static order => order.Who), StringComparer.Ordinal);
        busy.UnionWith(rests.Where(static pair => pair.Value > Today).Select(static pair => pair.Key));
        HashSet<string> friends = LiveView.Near().Select(static friend => friend.Name).ToHashSet(StringComparer.Ordinal);

        double Liking(string who, ICraftTrade trade)
        {
            double weight = 1 + me.getFriendshipHeartLevelForNPC(who) / 10.0;
            if (friends.Contains(who))
                weight *= 1.5;
            if (me.Items.ContainsId(trade.MaterialId))
                weight *= 2.5;
            if (notes.Any(order => order.Trade == trade.Key))
                weight *= 0.2;                                  // two of the same at once are less fun
            return weight;
        }

        var stories = new List<(Wish Wish, double Weight)>();
        foreach (Wish wish in OrderWishes.All)
        {
            if (done.ContainsKey(wish.Key) || busy.Contains(wish.Who) || !Knows(me, wish.Who) || wish.OnlyFirstYear && Game1.year > 1 || Array.Exists(wish.AtHome, IsMarried))
                continue;
            if (registry.FindTrade(wish.Trade) is not { } trade)
                continue;
            int open = CraftsModule.MoldsOpen(me, trade);
            if (wish.Cuts.Length == 0 || Array.Exists(wish.Cuts, cut => cut < open))
                stories.Add((wish, Liking(wish.Who, trade)));
        }
        if (stories.Count > 0 && dice.NextDouble() < Stories)
        {
            Wish wish = Pick(stories, dice);
            return Order.Of(wish, Today, Today + Waits, PayFor(registry.FindTrade(wish.Trade)!), dice.Next(1000));
        }

        var plain = new List<((string Who, ICraftTrade Trade) Ask, double Weight)>();
        foreach (string who in me.friendshipData.Keys)
        {
            if (busy.Contains(who) || !Knows(me, who) || !CanAsk(who, out string[] things))
                continue;
            foreach (string thing in things)
            {
                if (registry.FindTrade(thing) is { } trade)
                    plain.Add(((who, trade), Liking(who, trade) / things.Length));
            }
        }
        if (plain.Count == 0)
            return null;
        (string name, ICraftTrade its) = Pick(plain, dice);
        return Invent(name, its, dice);
    }

    private static Order Invent(string who, ICraftTrade trade, Random dice)
    {
        OrderTone[] colors = OrderWishes.ColorsFor(trade.Key);
        return new Order { Who = who, Trade = trade.Key, Tones = new[] { colors[dice.Next(colors.Length)] }, From = Today, Until = Today + Waits, Pay = PayFor(trade), Look = dice.Next(1000) };
    }

    private static T Pick<T>(List<(T What, double Weight)> all, Random dice)
    {
        double left = dice.NextDouble() * all.Sum(static one => one.Weight);
        foreach ((T what, double weight) in all)
        {
            left -= weight;
            if (left <= 0)
                return what;
        }
        return all[^1].What;
    }

    /// <summary>Whether somebody can order something without a story of their own, and what.</summary>
    private static bool CanAsk(string who, out string[] things)
    {
        things = Array.Empty<string>();
        if (!NPC.TryGetData(who, out CharacterData data) || GrownChildRegistryService.Instance.IsPlayerChildNpcName(who) || data.CanSocialize != null && !GameStateQuery.CheckConditions(data.CanSocialize))
            return false;
        if (data.Age == NpcAge.Child)
            things = OrderWishes.ForChildren;
        else if (who is "Krobus" or "Dwarf")
            things = OrderWishes.ForTheDeep;
        else
            things = WardrobeModule.CanWear(who, out _) ? OrderWishes.Everything : Array.FindAll(OrderWishes.Everything, static thing => thing is not ("shirt" or "pants" or "hat" or "boots"));
        return true;
    }

    /// <summary>What they offer for a piece of this trade, for hands like yours.</summary>
    private static int PayFor(ICraftTrade trade)
    {
        double share = Shares[Math.Clamp(CraftsModule.LevelFor(CraftsModule.Made(Game1.player, trade)), 1, Shares.Length) - 1];
        return (int)Math.Round(CraftTags.Base(trade.IdLetter) * share / 10) * 10;
    }

    /// <summary>What they pay in the end: a fine piece is worth more.</summary>
    internal static int PayFor(Order order, CraftDesign design) => (int)Math.Round(order.Pay * CraftTags.QualityFactor(design.Quality) / 10) * 10;

    // ------------------------------------------------------------------ the pieces of the bag
    /// <summary>Whether something is a piece of that trade, and how it does with what was asked.</summary>
    internal static bool TryJudge(Order order, Item? item, out CraftDesign design, out Fitness fit)
    {
        design = null!;
        fit = default;
        if (item == null || CraftRegistry.IsLive(item.ItemId) || Closets.IsTheirs(item) || CraftsModule.Registry?.TryRead(item.ItemId, out ICraftTrade trade, out design, out _) != true || trade.Key != order.Trade)
            return false;
        fit = order.Judge(trade, design);
        return true;
    }

    /// <summary>A piece of the bag that could be the one, and how it does.</summary>
    internal readonly record struct Candidate(Item Item, CraftDesign Design, Fitness Fit);

    /// <summary>The pieces of that trade in the bag: first those that are what was asked for, and the finest before the rest.</summary>
    internal static List<Candidate> Candidates(Order order)
    {
        var pieces = new List<Candidate>();
        foreach (Item? item in Game1.player.Items)
        {
            if (item?.ItemId.StartsWith(CraftRegistry.IdPrefix, StringComparison.Ordinal) == true && TryJudge(order, item, out CraftDesign design, out Fitness fit))
                pieces.Add(new Candidate(item, design, fit));
        }
        return pieces.OrderByDescending(static piece => piece.Fit.IsGood).ThenByDescending(static piece => piece.Design.Quality)
            .ThenByDescending(static piece => piece.Fit.Of(OrderGoal.Cut) + piece.Fit.Tone + piece.Fit.Hand).ToList();
    }

    /// <summary>Only those that are what was asked for, the finest first.</summary>
    internal static List<Item> Fitting(Order order) => Candidates(order).Where(static piece => piece.Fit.IsGood).Select(static piece => piece.Item).ToList();

    // ------------------------------------------------------------------ answers
    /// <summary>The answer is no. Nobody is angry: they ask for something else another day.</summary>
    internal static void Refuse(Order order)
    {
        List<Order> notes = NotesOf();
        if (notes.RemoveAll(order.Is) == 0)
            return;
        Save(notes);
        Rest(order.Who);
        HurryNext();
    }

    /// <summary>The note comes down because it is done: it is counted, and the piece is remembered on the string.</summary>
    internal static void Close(Order order, string itemId)
    {
        List<Order> notes = NotesOf();
        notes.RemoveAll(order.Is);
        Save(notes);
        Rest(order.Who);
        HurryNext();
        if (!order.IsPlain)
        {
            Dictionary<string, int> done = ReadDays(DoneKey);
            done[order.Key] = Today;
            WriteDays(DoneKey, done);
        }
        WriteNumber(CountKey, Count + 1);
        List<Delivered> line = Line;
        line.Add(new Delivered(itemId, order.Who, Today));
        Write(LineKey, string.Join(';', line.Skip(Math.Max(0, line.Count - Hung)).Select(static piece => $"{piece.ItemId}~{piece.Who}~{piece.Day.ToString(CultureInfo.InvariantCulture)}")));
    }

    // ------------------------------------------------------------------ for whoever tests it
    /// <summary>Pins one in particular: a story by its key, or a plain one of somebody.</summary>
    internal static Order? Pin(string key, string who = "", string trade = "", string tones = "")
    {
        List<Order> notes = NotesOf();
        if (CraftsModule.Registry is not { } registry)
            return null;
        Order? order = null;
        if (OrderWishes.All.FirstOrDefault(wish => string.Equals(wish.Key, key, StringComparison.OrdinalIgnoreCase)) is { } story && registry.FindTrade(story.Trade) is { } its)
            order = Order.Of(story, Today, Today + Waits, PayFor(its), Game1.random.Next(1000));
        else if (registry.FindTrade(trade) is { } made && NPC.TryGetData(who, out _))
            order = new Order { Who = who, Trade = made.Key, Tones = OrderWishes.TonesOf(tones), From = Today, Until = Today + Waits, Pay = PayFor(made), Look = Game1.random.Next(1000) };
        if (order == null)
            return null;
        if (notes.Count >= Most)
            notes.RemoveAt(0);
        notes.Add(order);
        if (Read(NextKey).Length == 0)
            WriteNumber(NextKey, Today + 2);
        Save(notes);
        return order;
    }

    /// <summary>As if the workshop had never been opened.</summary>
    internal static void Wipe()
    {
        foreach (string key in new[] { OpenKey, NextKey, DoneKey, RestKey, CountKey, LineKey })
            Game1.player.modData.Remove(key);
        Forget();
    }

    internal static void Forget() => Ledgers.ResetAllScreens();
}
