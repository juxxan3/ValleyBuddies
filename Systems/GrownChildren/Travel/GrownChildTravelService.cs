using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.5.0 Travelling children. The player's independent child leaves for two days with a backpack of goods and comes back
/// with money, a letter and whatever was not sold. Without consent (the default) the visited farm is made up on this
/// computer. With consent, the visit happens at the farm of another player who speaks the same language, and their
/// children can stay here (see the Guest part).
/// Rules: main player only; nothing leaves the inventory, the world or the server before the save that contains it;
/// prices are always computed on this computer; no free text travels.
/// </summary>
public sealed partial class GrownChildTravelService
{
    public static GrownChildTravelService Instance { get; } = new();

    private const string SaveDataKey = "ValleyBuddies.GrownChildTravel";
    private const string ConsentKey = "grown-child-travel";

    public const int MaxKinds = 9;
    public const int MaxBackpackValue = 20_000;
    /// <summary>The host's present for the parent stays small (valued like the goods, at the travel price).</summary>
    public const int MaxGiftValue = 2_000;
    public const int MaxGiftCount = 99;
    /// <summary>Five clues, one per trip; with the fifth the child finds the ruined town.</summary>
    public const int ClueCount = 5;
    public const string FoundRuinsFlag = "ValleyBuddies_TravelFoundRuins";
    private static string ClueItemId(int n) => $"(O)Juxxan3.Vientoclaro.CP_Pista{n}";
    public const int PriceFactor = 2;
    public const int LetterCount = 4;
    private const int DaysAway = 2;
    private const int RestDaysBetweenTrips = 4;
    /// <summary>Days a child already at home waits for the letter of a real farm before the trip is told as an ordinary one.</summary>
    private const int DaysWaitingForNews = 3;
    private const int MaxNameLength = 24;

    private static readonly string[] MadeUpFarmers = { "Elena", "Teo", "Mika", "Nadia", "Oskar", "Yuki" };
    private static readonly string[] MadeUpFarms = { "Arroyo", "Bellweather", "Kestrel", "Marigold", "Osoberry", "Sunfield" };

    private readonly GrownChildTravelClient _client = new();
    private IModHelper? _helper;
    private IMonitor? _monitor;
    private TravelSaveState _state = new();
    private TravelConsent _consent = new();
    private bool _loadFailed;

    private GrownChildTravelService() { }

    private static int Today => Game1.Date.TotalDays;
    /// <summary>The connection belongs to the optional Valley Dreams mod: without it (or with its online option off) there is none.</summary>
    private bool HasRelay => _client.IsAvailable(_helper);
    private bool IsOnline => _consent.OnlineEnabled && !string.IsNullOrEmpty(_consent.SecretToken) && HasRelay;

    private static bool IsEnabled => Context.IsWorldReady && Context.IsMainPlayer && GrownChildRegistryService.Instance.IsSystemActive;

    // ── Lifecycle ────────────────────────────────────────────────────────────────────────────────────────────

    public void Initialize(IModHelper? helper, IMonitor? monitor)
    {
        _helper = helper;
        _monitor = monitor;
        if (helper == null)
            return;
        _consent = helper.Data.ReadGlobalData<TravelConsent>(ConsentKey) ?? new TravelConsent();
        helper.Events.Multiplayer.PeerContextReceived += OnPeerContextReceived;
    }

    public void OnReturnedToTitle()
    {
        _client.StartNewSession();
        RemoveGuestNpc();
        EndFarewell();
        ResetGuestRuntime();
        ResetFairRuntime();
        _packing = null;
        _syncRequested = false;
        _state = new TravelSaveState();
        _loadFailed = false;
    }

    /// <summary>Runs before the registry places the children in the world, so a child on the road is never placed.</summary>
    public void OnSaveLoaded()
    {
        if (!Context.IsMainPlayer || _helper == null)
            return;
        try
        {
            _state = _helper.Data.ReadSaveData<TravelSaveState>(SaveDataKey) ?? new TravelSaveState();
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            _state = new TravelSaveState();
            _monitor?.Log($"[GrownChildren][Travel] The trips could not be read; they will not be overwritten: {ex.Message}", LogLevel.Warn);
        }
        _state.Trips ??= new();
        _state.Trips.RemoveAll(t => t == null || t.Goods == null || string.IsNullOrWhiteSpace(t.TripId));
        _state.PendingReports ??= new();
        _state.PendingAcks ??= new();
        _state.PendingCancels ??= new();
        _state.ReturnedGoods ??= new();
        _state.RestUntilTotalDay = new Dictionary<string, int>(_state.RestUntilTotalDay ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    public void OnDayStarted()
    {
        ResetGuestRuntime();
        EndFarewell();
        MoneyOriginService.Reset();
        TownWhispersService.ResetDay();
        if (!IsEnabled)
            return;

        // The visit that is waiting starts on a quiet day
        if (_state.Guest != null && _state.Guest.ArrivalTotalDay == Today && !IsQuietDay())
            _state.Guest.ArrivalTotalDay = NextMarketDay(Today + 1);

        foreach (var trip in _state.Trips.ToList())
        {
            if (!TryGetChild(trip.ChildNpcId, out var profile))
            {
                // The child is no longer a grown child: the goods are never lost
                ReturnGoods(trip.Goods);
                _state.Trips.Remove(trip);
                continue;
            }

            if (!trip.DepartureAnnounced && Today >= trip.DepartTotalDay && Today < trip.ReturnTotalDay)
            {
                trip.DepartureAnnounced = true;
                // With a goodbye at the door, the notice waits until the child has really walked away
                if (Today != trip.DepartTotalDay || !PlanFarewell(trip))
                    Notify("grown_child.travel.hud.left", new { childName = profile.DisplayName });
            }
            if (Today < trip.ReturnTotalDay)
                continue;

            if (!trip.ReturnAnnounced)
            {
                trip.ReturnAnnounced = true;
                Notify("grown_child.travel.hud.back", new { childName = profile.DisplayName });
            }
            if (trip.Online && !trip.Uploaded)
                trip.Online = false; // never reached the server: an ordinary trip to a made-up farm
            if (!trip.Online)
                SettleMadeUpTrip(trip, profile);
            else if (!IsOnline)
                Settle(trip, profile, Array.Empty<int>(), string.Empty, string.Empty, 0); // connection turned off meanwhile
            else if (Today >= trip.ReturnTotalDay + DaysWaitingForNews)
            {
                // Nobody asked the server in all this time: the child and the goods are not kept waiting any longer.
                // The server is told at the next sync that the player asks for; until then the trip may still be received there.
                _state.PendingCancels.Add(trip.TripId);
                SettleMadeUpTrip(trip, profile);
            }
        }
    }

    /// <summary>
    /// No background traffic: the server is only contacted because the player sent a child on an online trip, checked the
    /// traveller mailbox, said goodbye to a visitor or asked to delete the data.
    /// </summary>
    private bool _syncRequested;

    public void OnDayEnding()
    {
        if (!Context.IsMainPlayer)
            return;
        AbandonPacking();
        EndFarewell();
        EndGuestDay();
        ResetFairRuntime();
    }

    public void OnSaving()
    {
        if (!Context.IsMainPlayer)
            return;
        RemoveGuestNpc();
        EndFarewell();
        RemoveFairNpcs();
        if (!_loadFailed)
            _helper?.Data.WriteSaveData(SaveDataKey, _state);
    }

    /// <summary>What the player asked to send leaves right after the save that contains it.</summary>
    public void OnSaved()
    {
        if (!_syncRequested)
            return;
        _syncRequested = false;
        SendSavedWork();
        AskForNews();
        TryReceiveGuest();
    }

    public void Update(ulong ticks)
    {
        if (ticks % 15UL == 0UL)
        {
            TickGuest(ticks);
            TickFarewell(ticks);
            TickFair();
        }
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren)
        {
            AbandonPacking();
            RemoveGuestNpc();
            EndFarewell();
        }
    }

    // ── Trips ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>True while a child from another farm is visiting today (the town talks about it).</summary>
    public bool HasGuestToday => _state.Guest != null && Today >= _state.Guest.ArrivalTotalDay;

    /// <summary>The id of one child who is on the road today, or null.</summary>
    public string? FindChildAway()
    {
        foreach (var trip in _state.Trips)
        {
            if (Today >= trip.DepartTotalDay && Today < trip.ReturnTotalDay)
                return trip.ChildNpcId;
        }
        return null;
    }

    /// <summary>True on the days the child is on the road: the registry keeps the child out of the world.</summary>
    public bool IsAway(string? childNpcId)
    {
        if (_state.Trips.Count == 0 || string.IsNullOrWhiteSpace(childNpcId))
            return false;
        foreach (var trip in _state.Trips)
        {
            if (Today >= trip.DepartTotalDay && Today < trip.ReturnTotalDay
                && string.Equals(trip.ChildNpcId, childNpcId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryGetChild(string childNpcId, out GrownChildProfile profile)
    {
        bool found = GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var p) && p != null;
        profile = p!;
        return found;
    }

    /// <summary>Ids of base-game objects are plain letters and digits; mod objects carry dots or underscores.</summary>
    private static bool IsPlainIdChar(char c) => c < 128 && char.IsLetterOrDigit(c);

    /// <summary>Only plain base-game objects travel: they can be rebuilt exactly from id, amount and quality.</summary>
    public static bool IsGoodForTrip(Item? item)
    {
        if (IsCraftPiece(item))
            return true;
        // A cooked dish is rebuilt from its way of cooking and its filling: both fit in one plain id
        if (Crafts.CraftCooking.IsDish(item))
            return Crafts.CraftCooking.CanTravel(item);
        return item != null
            && item.GetType() == typeof(SObject)
            && item is SObject obj
            && item.TypeDefinitionId == "(O)"
            && !string.IsNullOrEmpty(item.ItemId)
            && item.ItemId.All(IsPlainIdChar)
            && obj.Price > 0
            && !obj.IsRecipe
            && !obj.questItem.Value
            && !obj.specialItem
            && obj.canBeTrashed()
            && obj.heldObject.Value == null
            && string.IsNullOrEmpty(obj.preservedParentSheetIndex.Value)
            && obj.modData.Keys.All(k => k.Contains("ValleyBuddies", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Twice the normal sell price, from this computer's own game data (never from the network).</summary>
    private static int GetUnitPrice(TravelGood good)
    {
        if (IsCraft(good))
            return CraftUnitPrice(good);
        return CreateItem(good, 1) is SObject obj
            ? Math.Max(1, (int)(obj.Price * (1f + good.Quality * 0.25f))) * PriceFactor
            : 0;
    }

    /// <param name="maker">Who signs a cooked dish (its id has no room for a name): the visiting farm, or the player for goods that come home.</param>
    private static Item? CreateItem(TravelGood good, int count, string? maker = null)
    {
        if (IsCraft(good))
            return CreateCraft(good);
        if (Crafts.CraftCooking.IsWireId(good.Id))
        {
            // A signature dish keeps its star on the road
            SObject? dish = Crafts.CraftCooking.FromWireId(good.Id, count, maker);
            if (dish != null && good.Quality == SObject.bestQuality)
                dish.Quality = SObject.bestQuality;
            return dish;
        }
        string id = $"(O){good.Id}";
        return ItemRegistry.Exists(id) ? ItemRegistry.Create(id, count, good.Quality, allowNull: true) : null;
    }

    /// <summary>
    /// A present that came from the network is rebuilt and limited here: a plain base-game object, small in value.
    /// Anything else is dropped, so a tampered game on the other side cannot send riches.
    /// </summary>
    private static TravelGood? CleanGift(string? id, int count, int quality)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 32 || !id.All(IsPlainIdChar) || quality is not (0 or 1 or 2 or 4))
            return null;
        var gift = new TravelGood { Id = id, Count = 1, Quality = quality };
        int unit = GetUnitPrice(gift);
        if (unit <= 0 || unit > MaxGiftValue || !IsGoodForTrip(CreateItem(gift, 1)))
            return null;
        gift.Count = Math.Clamp(count, 1, Math.Min(MaxGiftCount, MaxGiftValue / unit));
        return gift;
    }

    private static int GetValue(IEnumerable<TravelGood> goods) => goods.Sum(g => GetUnitPrice(g) * g.Count);

    /// <summary>The value of the ordinary goods only: the part of a backpack that the value limit applies to.</summary>
    private static int PlainValue(IEnumerable<TravelGood> goods) => goods.Where(g => !IsCraft(g)).Sum(g => GetUnitPrice(g) * g.Count);

    private void SettleMadeUpTrip(TravelTrip trip, GrownChildProfile profile)
    {
        int seed = int.Parse(trip.TripId.AsSpan(0, 7), System.Globalization.NumberStyles.HexNumber);
        var rng = new Random(seed);
        string farmer = MadeUpFarmers[rng.Next(MadeUpFarmers.Length)];
        string farm = MadeUpFarms[rng.Next(MadeUpFarms.Length)];
        // A child who was comforted after a bad trip walks in with their head up: no bad luck, and a little more charm
        bool cheered = _state.Cheered.RemoveAll(id => string.Equals(id, trip.ChildNpcId, StringComparison.OrdinalIgnoreCase)) > 0;
        bool badLuck = rng.Next(10) == 0 && !cheered;
        var sold = trip.Goods.Select(g => badLuck ? 0 : Math.Min(g.Count, (int)Math.Ceiling(g.Count * (0.35 + rng.NextDouble() * 0.75)))).ToList();
        // A hand-made piece with a dear tag finds a buyer less often (the odds are the ones the price tag showed its maker)
        for (int i = 0; i < sold.Count; i++)
        {
            double odds = SellOdds(trip.Goods[i]) + (cheered ? CheeredCharm : 0);
            if (odds < 1 && sold[i] > 0 && rng.NextDouble() >= odds)
                sold[i] = 0;
        }
        int reply = 1 + rng.Next(LetterCount);
        // One made-up farm in three sends something small from its pantry
        var gift = !badLuck && rng.Next(3) == 0 ? CleanGift(MadeUpGifts[rng.Next(MadeUpGifts.Length)], 1, 0) : null;
        Settle(trip, profile, sold, farmer, farm, reply, gift);
    }

    /// <summary>Honey, bread, milk, a daffodil, an egg, maple syrup.</summary>
    private static readonly string[] MadeUpGifts = { "340", "216", "184", "18", "176", "724" };

    /// <summary>Pays, keeps the unsold goods safe and writes the letter. The trip leaves the list, so it can only happen once.</summary>
    private void Settle(TravelTrip trip, GrownChildProfile profile, IReadOnlyList<int> sold, string farmer, string farm, int reply, TravelGood? gift = null)
    {
        if (!_state.Trips.Remove(trip))
            return;

        int total = 0;
        var unsold = new List<TravelGood>();
        for (int i = 0; i < trip.Goods.Count; i++)
        {
            var good = trip.Goods[i];
            int n = i < sold.Count ? Math.Clamp(sold[i], 0, good.Count) : 0;
            total += GetUnitPrice(good) * n;
            if (n < good.Count)
                unsold.Add(CopyGood(good, good.Count - n));
        }
        ReturnGoods(unsold);
        string giftName = gift != null ? CreateItem(gift, 1)?.DisplayName ?? string.Empty : string.Empty;
        if (giftName.Length > 0)
            ReturnGoods(new[] { gift! });

        int parentShare = trip.AllToChild ? 0 : total / 2;
        int childShare = total - parentShare;
        if (childShare > 0)
        {
            profile.SavingsGold += childShare;
            profile.TotalGoldEarned += childShare;
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, childShare, "sale_travel", I18n.Get("grown_child.ledger.kind.sale_travel"), notifyParentIfSale: false);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
        }
        _state.TripsCompleted++;
        // Nothing sold at all: the child comes home low, and for a few days a kind word is welcome
        if (total == 0 && trip.Goods.Count > 0)
            _state.SadUntilTotalDay[trip.ChildNpcId] = Today + SadDays;
        else
            _state.SadUntilTotalDay.Remove(trip.ChildNpcId);
        if (!string.IsNullOrEmpty(CleanName(farmer)) && !string.IsNullOrEmpty(CleanName(farm)))
        {
            int kinds = 0;
            for (int i = 0; i < trip.Goods.Count && i < sold.Count; i++)
                kinds += sold[i] > 0 ? 1 : 0;
            AddStamp(new TravelStamp
            {
                ChildNpcId = trip.ChildNpcId, Farm = CleanName(farm), Farmer = CleanName(farmer),
                TotalDay = Today, Gold = total, Kinds = kinds, Real = trip.Online,
            });
        }

        // The finding: one clue per trip in which the child stayed somewhere, real farm or made-up (never needs a connection).
        // Only when the town that the clues lead to is installed; its items are looked up, never required.
        int clue = 0;
        bool stayed = !string.IsNullOrEmpty(CleanName(farmer)) && !string.IsNullOrEmpty(CleanName(farm));
        if (stayed && _state.CluesFound < ClueCount && ItemRegistry.Exists(ClueItemId(_state.CluesFound + 1)))
        {
            clue = ++_state.CluesFound;
            _state.ReturnedGoods.Add(new TravelGood { Id = ClueItemId(clue)[3..], Count = 1, Quality = 0 });
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        string safeFarmer = CleanName(farmer);
        string safeFarm = CleanName(farm);
        bool visited = safeFarmer.Length > 0 && safeFarm.Length > 0;
        var tokens = new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner),
            childName = profile.DisplayName,
            farmer = safeFarmer,
            farm = safeFarm,
            total = total.ToString("N0"),
            parentShare = parentShare.ToString("N0"),
            childShare = childShare.ToString("N0"),
            gift = giftName,
            giftCount = gift?.Count ?? 0,
            reply = reply is >= 1 and <= LetterCount ? I18n.Get($"grown_child.travel.reply.{reply}.text") : string.Empty
        };

        var body = new StringBuilder();
        body.Append(I18n.Get(
            !visited ? (total > 0 ? "grown_child.travel.home.sold_unnamed" : "grown_child.travel.home.nobody")
            : total > 0 ? "grown_child.travel.home.sold" : "grown_child.travel.home.none", tokens));
        if (total > 0)
            body.Append("^^").Append(I18n.Get("grown_child.travel.home.money", tokens));
        if (visited && giftName.Length > 0)
            body.Append("^^").Append(I18n.Get("grown_child.travel.home.gift", tokens));
        if (unsold.Count > 0)
            body.Append("^^").Append(I18n.Get("grown_child.travel.home.rest", tokens));
        if (visited && tokens.reply.Length > 0)
            body.Append("^^").Append(I18n.Get("grown_child.travel.home.reply", tokens));
        if (clue > 0)
            body.Append("^^").Append(I18n.Get($"grown_child.travel.home.clue.{clue}", tokens));
        if (clue == ClueCount)
        {
            body.Append("^^").Append(I18n.Get("grown_child.travel.home.found", tokens));
            // The town reads this mark to open the way to its ruins
            foreach (var farmerInGame in Game1.getAllFarmers())
                farmerInGame.mailReceived.Add(FoundRuinsFlag);
            // The child who found it is the one who buys it and rebuilds it, whatever the siblings save
            Town.GrownChildTownModule.RememberFounder(profile.ChildNpcId);
        }
        body.Append("^^   -").Append(profile.DisplayName);
        if (parentShare > 0)
            body.Append($"%item money {parentShare} %%");
        body.Append("[#]").Append(I18n.Get("grown_child.travel.home.title", tokens));

        string mailId = $"ValleyBuddies_ChildTravel_{trip.TripId}";
        DynamicMailService.Instance?.RegisterAndScheduleLetter(mailId, body.ToString(), owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);
        if (owner.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            owner.mailForTomorrow.Remove(mailId);
            if (!owner.mailbox.Contains(mailId))
                owner.mailbox.Add(mailId);
        }
        Notify("grown_child.travel.hud.news", new { childName = profile.DisplayName });
    }

    private void ReturnGoods(IEnumerable<TravelGood> goods)
    {
        foreach (var good in goods)
        {
            if (good == null || good.Count <= 0)
                continue;
            var same = _state.ReturnedGoods.FirstOrDefault(g => g.Id == good.Id && g.Quality == good.Quality);
            if (same != null)
                same.Count += good.Count;
            else
                _state.ReturnedGoods.Add(CopyGood(good, good.Count));
        }
    }

    // ── Server ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One private key per farm: the server only ever sees its hash.</summary>
    private string BuildFarmToken()
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{_consent.SecretToken}:{Game1.uniqueIDForThisGame}"));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private void Post(string route, object body, Action<JsonObject?> done) => _client.Post(_helper, route, BuildFarmToken(), body, done);

    /// <summary>Right after a save (or a load) everything in the state is on disk: only then it may be sent.</summary>
    private void SendSavedWork()
    {
        if (!Context.IsMainPlayer || _loadFailed || !IsOnline)
            return;

        foreach (var trip in _state.Trips)
        {
            if (trip.Online && !trip.Uploaded && Today < trip.ReturnTotalDay && TryGetChild(trip.ChildNpcId, out var profile))
                Upload(trip, profile);
        }

        foreach (var report in _state.PendingReports.ToList())
        {
            Post("finish", new
            {
                tripId = report.TripId,
                sold = report.Sold,
                reply = report.Reply,
                gift = report.Gift == null ? null : new { id = report.Gift.Id, count = report.Gift.Count, quality = report.Gift.Quality },
                farmer = CleanName(Game1.player.Name),
                farm = CleanName(Game1.player.farmName.Value)
            }, answer =>
            {
                if (answer != null)
                    _state.PendingReports.Remove(report);
            });
        }

        if (_state.PendingCancels.Count > 0)
        {
            var gone = _state.PendingCancels.Take(12).ToList();
            Post("status", new { ids = gone, withdraw = true }, answer =>
            {
                if (answer != null)
                    _state.PendingCancels.RemoveAll(gone.Contains);
            });
        }

        if (_state.PendingAcks.Count > 0)
        {
            var ids = _state.PendingAcks.Take(12).ToList();
            Post("ack", new { ids }, answer =>
            {
                if (answer != null)
                    _state.PendingAcks.RemoveAll(ids.Contains);
            });
        }
    }

    private void Upload(TravelTrip trip, GrownChildProfile profile)
    {
        var look = profile.Appearance ?? new GrownChildAppearance();
        Post("send", new
        {
            tripId = trip.TripId,
            lang = I18n.GetActiveLanguageCode(),
            childName = CleanName(profile.DisplayName),
            farmer = CleanName(Game1.player.Name),
            farm = CleanName(Game1.player.farmName.Value),
            letter = trip.Letter,
            note = trip.Note ?? string.Empty,
            goods = trip.Goods.Select(g => IsCraft(g)
                ? (object)new { id = WireId(g), count = g.Count, quality = g.Quality, code = g.Code, maker = g.Maker, farm = g.Farm, ask = g.Ask }
                : new { id = g.Id, count = g.Count, quality = g.Quality }),
            look = new
            {
                isMale = look.IsMale,
                pronouns = look.Pronouns,
                skin = look.SkinIndex,
                hair = look.HairStyle,
                hairColor = look.HairColorHex,
                eyeColor = look.EyeColorHex,
                shirt = look.ShirtId,
                shirtTint = look.ShirtTintHex,
                pants = look.PantsId,
                pantsColor = look.PantsColorHex,
                accessory = look.AccessoryIndex,
                shoes = look.ShoeColorIndex,
                portrait = look.PortraitId
            }
        }, answer =>
        {
            if (answer == null)
                return;
            trip.Uploaded = true;
            // A server that does not carry price tags yet would sell at the usual price: then the maker is paid the usual price too
            bool asksKept = false;
            try
            {
                asksKept = (bool?)answer["asks"] == true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException)
            {
                _monitor?.Log($"[Travel] Unexpected 'asks' field in the server's answer: {ex.Message}", LogLevel.Trace);
            }

            if (!asksKept)
            {
                foreach (TravelGood good in trip.Goods)
                    good.Ask = 0;
            }
        });
    }

    /// <summary>Asks only about children who are already back home; the goods and the money are computed here.</summary>
    private void AskForNews(bool tell = false)
    {
        if (!IsOnline)
            return;
        var ids = _state.Trips.Where(t => t.Online && t.Uploaded && Today >= t.ReturnTotalDay).Select(t => t.TripId).Take(12).ToList();
        if (ids.Count == 0)
        {
            if (tell)
                Notify("grown_child.travel.hud.no_news");
            return;
        }

        // withdraw: these children are already home, so what no farm received is taken back and told as an ordinary trip
        Post("status", new { ids, withdraw = true }, answer =>
        {
            if (answer?["trips"] is not JsonArray list || !IsEnabled)
            {
                if (tell)
                    Notify("grown_child.travel.hud.offline");
                return;
            }
            if (tell && !list.Any(e => (string?)e?["status"] is "visited" or "expired" or "unknown" or "withdrawn"))
                Notify("grown_child.travel.hud.no_news");
            CelebrateCrowns(answer["crowns"] as JsonArray);
            foreach (var entry in list)
            {
                if (entry == null)
                    continue;
                string id = (string?)entry["tripId"] ?? string.Empty;
                string status = (string?)entry["status"] ?? string.Empty;
                var trip = _state.Trips.FirstOrDefault(t => t.TripId == id);
                if (trip == null || status is not ("visited" or "expired" or "unknown" or "withdrawn") || !TryGetChild(trip.ChildNpcId, out var profile))
                    continue;
                if (status == "withdrawn")
                {
                    // The server confirmed that nobody had received it: no real farm can get a child whose trip is paid here
                    SettleMadeUpTrip(trip, profile);
                    continue;
                }
                var sold = status == "visited" && entry["sold"] is JsonArray counts ? counts.Select(c => (int?)c ?? 0).ToList() : new List<int>();
                var gift = status == "visited" && entry["gift"] is JsonObject g
                    ? CleanGift((string?)g["id"], (int?)g["count"] ?? 0, (int?)g["quality"] ?? 0)
                    : null;
                Settle(trip, profile, sold, (string?)entry["farmer"] ?? string.Empty, (string?)entry["farm"] ?? string.Empty, (int?)entry["reply"] ?? 0, gift);
                if (status != "unknown")
                    _state.PendingAcks.Add(id);
            }
        });
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────

    private const int MaxStamps = 240;
    private const int SadDays = 4;
    private const int ComfortLines = 4;
    private const double CheeredCharm = 0.15;

    private bool IsSad(string childNpcId) => _state.SadUntilTotalDay.TryGetValue(childNpcId, out int until) && Today < until;

    /// <summary>
    /// The parent sits down with a child who sold nothing. The child answers with one line, the sadness goes, and the
    /// next made-up trip is walked with the head up. No gold, no numbers on screen: only what a parent would do.
    /// </summary>
    private void Comfort(GrownChildProfile profile)
    {
        if (!IsSad(profile.ChildNpcId))
            return;
        _state.SadUntilTotalDay.Remove(profile.ChildNpcId);
        if (!_state.Cheered.Contains(profile.ChildNpcId, StringComparer.OrdinalIgnoreCase))
            _state.Cheered.Add(profile.ChildNpcId);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        var tokens = new { parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner), childName = profile.DisplayName };
        string key = $"comfort.say.{1 + Game1.random.Next(ComfortLines)}";
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc != null)
        {
            npc.doEmote(20);   // a heart
            Say(npc, key, tokens, () => Notify("grown_child.travel.hud.cheered", tokens));
        }
        else
            Notify("grown_child.travel.hud.cheered", tokens);
        Game1.playSound("give_gift");
    }

    /// <summary>A new stamp in the passport. The book is long but not endless: the oldest stamps fall out.</summary>
    private void AddStamp(TravelStamp stamp)
    {
        _state.Passport.Add(stamp);
        if (_state.Passport.Count > MaxStamps)
            _state.Passport.RemoveRange(0, _state.Passport.Count - MaxStamps);
    }

    /// <summary>The prize that comes with the news of a merchant crown.</summary>
    private const string CrownPrizeId = "(O)StardropTea";

    /// <summary>
    /// Merchant crowns (server 1.8+): every three days the travelling child who sold the most different kinds of goods
    /// in the whole world is crowned. The news rides on the answer about a trip, so it costs no connection of its own;
    /// the server tells each crown once. The name is the one this farm sent, but it is cleaned again all the same.
    /// </summary>
    private void CelebrateCrowns(JsonArray? crowns)
    {
        if (crowns == null || crowns.Count == 0 || !Context.IsMainPlayer)
            return;
        foreach (var crown in crowns.Take(5))
        {
            string child = CleanName((string?)crown?["child"]);
            int kinds = Math.Clamp((int?)crown?["kinds"] ?? 0, 0, 999);
            if (child.Length == 0 || kinds <= 0)
                continue;
            Notify("grown_child.travel.hud.champion", new { childName = child, kinds });
            _state.MerchantCrowns++;
            var crowned = GrownChildRegistryService.Instance.GetAllProfiles()
                .FirstOrDefault(p => string.Equals(CleanName(p.DisplayName), child, StringComparison.OrdinalIgnoreCase));
            if (crowned != null)
                AddStamp(new TravelStamp { ChildNpcId = crowned.ChildNpcId, TotalDay = Today, Kinds = kinds, Crown = true });
            var prize = ItemRegistry.Create(CrownPrizeId, 1, allowNull: true);
            if (prize != null && !Game1.player.addItemToInventoryBool(prize))
                Game1.createItemDebris(prize, Game1.player.getStandingPosition(), Game1.player.FacingDirection, Game1.player.currentLocation);
        }
        Game1.playSound("yoba");
    }

    /// <summary>Names come from other players: no letter codes, no dialogue codes, no line breaks.</summary>
    private static string CleanName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        var sb = new StringBuilder(MaxNameLength);
        foreach (char c in raw.Trim())
        {
            if (sb.Length >= MaxNameLength)
                break;
            // Letters, digits and single spaces only: no room for mail, dialogue or markup commands
            if (char.IsLetterOrDigit(c) || (c == ' ' && sb.Length > 0 && sb[^1] != ' '))
                sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    private static void Notify(string key, object? tokens = null)
        => Game1.addHUDMessage(new HudNotice(I18n.Get(key, tokens), HUDMessage.newQuest_type));

    private static void Ask(string question, IEnumerable<(string Key, string Text)> options, Action<string> onAnswer)
    {
        if (Game1.currentLocation == null)
            return;
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, options.Select(o => new Response(o.Key, o.Text)).ToArray(), (_, answer) => onAnswer(answer ?? string.Empty));
    }

    private static void Next(string tag, Action open)
        => GrownChildMenuLauncher.Enqueue($"Travel:{tag}", Game1.player, open, fromQuestionDialogue: true, maxWaitTicks: 600UL);
}
