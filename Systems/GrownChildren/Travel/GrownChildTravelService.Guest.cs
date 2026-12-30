using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using System.Text.Json.Nodes;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.5.0 The visiting child of another player. It answers its own conversation (no input hooks, no Harmony patch) and is
/// removed before every save, so it never reaches the save file.
/// </summary>
internal sealed class TravelGuestNpc : NPC
{
    public TravelGuestNpc(AnimatedSprite sprite, Vector2 position, string map, string name)
        : base(sprite, position, map, 2, name, null, eventActor: false)
    {
    }

    /// <summary>Not a neighbor: the valley's ambient chatter, greetings and recruiting leave the guest alone.</summary>
    public override bool IsVillager => false;

    public override bool checkAction(Farmer who, GameLocation l)
    {
        if (!who.IsLocalPlayer || !who.CanMove || Game1.activeClickableMenu != null)
            return false;
        Halt();
        controller = null;
        faceGeneralDirection(who.Position);
        GrownChildTravelService.Instance.TalkToGuest(this);
        return true;
    }
}

/// <summary>v9.5.0 Guest side: arrival at the door, letter, small shop, walk around the farm, night indoors and goodbye.</summary>
public sealed partial class GrownChildTravelService
{
    public const string GuestNpcId = "VB_Child_TravelGuest";
    private const int DaysBetweenGuests = 4;
    private const int ArrivalTime = 600;
    private const int DaysUntilArrival = 2;
    private const int IndoorsTime = 1900;
    private const int SleepTime = 2200;
    private const int LeaveTime = 1130;
    private const int LastLeaveTime = 1400;
    private const int StrollRadius = 16;
    private const int StuckChecks = 16;

    private readonly Random _strollRng = new();
    private TravelGuestNpc? _guestNpc;
    private bool _askingForGuest;
    private bool _guestLeaving;
    private bool _guestOffended;
    private ulong _nextStrollTick;
    private ulong _nextSleepTick;
    private Point _lastGuestTile;
    private int _guestStillChecks;

    private void ResetGuestRuntime()
    {
        _askingForGuest = false;
        _guestLeaving = false;
        _guestOffended = false;
        _nextStrollTick = 0UL;
        _nextSleepTick = 0UL;
        _guestStillChecks = 0;
    }

    /// <summary>Travellers arrive on Sundays: market day. Total day 0 is a Monday, so Sundays are the days with remainder 6.</summary>
    private static int NextMarketDay(int fromTotalDay) => fromTotalDay + (6 - fromTotalDay % 7 + 7) % 7;

    private static bool IsQuietDay()
        => !Utility.isFestivalDay(Game1.dayOfMonth, Game1.season) && !Game1.weddingToday;

    /// <summary>
    /// One visit at a time, only in single player and only if the player accepts visits. It is fetched together with the
    /// player's own request and kept in the save: the guest shows up a couple of days later, on a quiet day.
    /// </summary>
    private void TryReceiveGuest()
    {
        if (!IsEnabled || !IsOnline || !_consent.ReceiveGuests || _askingForGuest || _state.Guest != null || Game1.IsMultiplayer
            || Today - _state.LastGuestTotalDay < DaysBetweenGuests)
        {
            return;
        }
        _askingForGuest = true;
        Post("claim", new { lang = I18n.GetActiveLanguageCode() }, answer =>
        {
            _askingForGuest = false;
            if (_state.Guest != null || answer?["trip"] is not JsonObject trip)
                return;
            var guest = ReadGuest(trip);
            if (guest != null)
                _state.Guest = guest;
        });
    }

    /// <summary>The server already checks the shape; this computer checks it again and drops what it does not know.</summary>
    /// <summary>The other farmer's handwritten lines: anything that is not a clean, acceptable text arrives as no note at all.</summary>
    private static string ReadNote(JsonNode? node)
    {
        try
        {
            string raw = (string?)node ?? string.Empty;
            string cleaned = TravelNoteFilter.Clean(raw);
            return raw.Length <= TravelNoteFilter.MaxLength * 2 && TravelNoteFilter.IsAcceptable(cleaned) ? cleaned : string.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            return string.Empty; // not a text at all
        }
    }

    private static TravelGuestVisit? ReadGuest(JsonObject trip)
    {
        string id = (string?)trip["tripId"] ?? string.Empty;
        string childName = CleanName((string?)trip["childName"]);
        string farmer = CleanName((string?)trip["farmer"]);
        string farm = CleanName((string?)trip["farm"]);
        if (id.Length != 32 || childName.Length == 0 || farmer.Length == 0 || farm.Length == 0 || trip["goods"] is not JsonArray goods)
            return null;

        var look = trip["look"] as JsonObject ?? new JsonObject();
        int Num(string key, int count, int min = 0) => Math.Clamp((int?)look[key] ?? min, min, Math.Max(min, count - 1));
        string Hex(string key, string fallback) => GrownChildAppearance.ToHexColor(
            GrownChildAppearance.ParseHexColor((string?)look[key], GrownChildAppearance.ParseHexColor(fallback, Color.White)));
        bool isMale = (bool?)look["isMale"] ?? false;
        string shirt = (string?)look["shirt"] ?? string.Empty;
        string pants = (string?)look["pants"] ?? string.Empty;
        string pronouns = (string?)look["pronouns"] ?? "Neutral";

        return new TravelGuestVisit
        {
            TripId = id,
            ChildName = childName,
            Farmer = farmer,
            Farm = farm,
            Letter = Math.Clamp((int?)trip["letter"] ?? 1, 1, LetterCount),
            Note = ReadNote(trip["note"]),
            Goods = goods.Take(MaxKinds).Select(g => (string?)g?["code"] is { Length: > 0 } code
                // A hand-made piece that does not check out keeps its place in the list (the counts go by position) with nothing to sell
                ? ReadCraft((string?)g?["id"] ?? string.Empty, code, (string?)g?["maker"], (string?)g?["farm"], ReadAsk(g)) ?? new TravelGood()
                : new TravelGood
            {
                Id = new string(((string?)g?["id"] ?? string.Empty).Where(IsPlainIdChar).ToArray()),
                Count = Math.Clamp((int?)g?["count"] ?? 0, 0, 999),
                Quality = (int?)g?["quality"] is (1 or 2 or 4) and int quality ? quality : 0
            }).ToList(),
            Sold = new List<int>(new int[Math.Min(MaxKinds, goods.Count)]),
            ArrivalTotalDay = NextMarketDay(Today + DaysUntilArrival),
            Look = new GrownChildAppearance
            {
                IsMale = isMale,
                Pronouns = pronouns is "Male" or "Female" ? pronouns : "Neutral",
                SkinIndex = Num("skin", GrownChildSpriteBaker.GetSkinColorCount()),
                HairStyle = Num("hair", GrownChildSpriteBaker.GetHairStyleCount()),
                HairColorHex = Hex("hairColor", "#5A3825"),
                EyeColorHex = Hex("eyeColor", "#3A7D44"),
                ShirtId = GrownChildSpriteBaker.GetAvailableShirtIds().Contains(shirt) ? shirt : GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale),
                ShirtTintHex = Hex("shirtTint", "#FFFFFF"),
                PantsId = GrownChildSpriteBaker.GetAvailablePantsIds().Contains(pants) ? pants : "0",
                PantsColorHex = Hex("pantsColor", "#2E4F7A"),
                AccessoryIndex = Num("accessory", GrownChildSpriteBaker.GetAccessoryCount(), min: -1),
                ShoeColorIndex = Num("shoes", GrownChildSpriteBaker.GetShoeColorCount()),
                PortraitId = (string?)look["portrait"] ?? string.Empty
            }
        };
    }

    private string StartTestGuest()
    {
        if (_state.Guest != null)
            return "There is already a guest.";
        if (Game1.IsMultiplayer)
            return "Guests only come in single player.";
        var model = GrownChildRegistryService.Instance.GetAllProfiles().FirstOrDefault();
        _state.Guest = new TravelGuestVisit
        {
            TripId = Guid.NewGuid().ToString("N"),
            ChildName = "Robbie",
            Farmer = MadeUpFarmers[0],
            Farm = MadeUpFarms[0],
            Letter = 1,
            Note = TravelNoteFilter.Clean("Thank you for looking after our kid! If it rains, the umbrella is in the backpack."),
            Goods = new() { new() { Id = "388", Count = 500 }, new() { Id = "24", Count = 10, Quality = 2 }, new() { Id = "424", Count = 3 } },
            Sold = new() { 0, 0, 0 },
            Look = model?.Appearance?.Clone() ?? new GrownChildAppearance(),
            ArrivalTotalDay = Today,
            IsTest = true
        };
        if (MakeTestCraft(MadeUpFarmers[0], MadeUpFarms[0]) is { } shirt)
        {
            _state.Guest.Goods.Add(shirt);
            _state.Guest.Sold.Add(0);
        }
        return $"A test guest arrives today from {ArrivalTime}. Nothing is sent to the server.";
    }

    private string DescribeGuest()
    {
        var g = _state.Guest;
        return g == null ? "\n  no guest"
            : $"\n  guest {g.ChildName} of {g.Farm} day={Today - g.ArrivalTotalDay} greeted={g.Greeted} thanked={g.Thanked} leaving={_guestLeaving} sold={string.Join(",", g.Sold)} reply={g.Reply} at={_guestNpc?.currentLocation?.NameOrUniqueName} {_guestNpc?.TilePoint}";
    }

    // ── World ────────────────────────────────────────────────────────────────────────────────────────────────

    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (LoadFairSprite(e))
            return;
        if (_state.Guest != null && string.IsNullOrEmpty(e.Name.LocaleCode) && e.NameWithoutLocale.IsEquivalentTo($"Characters/{GuestNpcId}"))
        {
            var look = _state.Guest.Look;
            e.LoadFrom(() => GrownChildSpriteBaker.Instance.CreatePreviewTexture(look, GuestNpcId), AssetLoadPriority.Medium);
        }
    }

    /// <summary>Another player is joining: the guest steps out before the world is shared.</summary>
    private void OnPeerContextReceived(object? sender, PeerContextReceivedEventArgs e)
    {
        RemoveGuestNpc();
        EndFarewell();
        RemoveFairNpcs();
    }

    private void RemoveGuestNpc()
    {
        var npc = _guestNpc;
        _guestNpc = null;
        if (npc == null)
            return;
        npc.controller = null;
        GrownChildNavigationService.Instance.ClearWatch(GuestNpcId, npc);
        npc.currentLocation?.characters.Remove(npc);
        if (Context.IsWorldReady)
            Game1.getFarm()?.characters.Remove(npc);
    }

    private void SpawnGuest(GameLocation loc, Point tile)
    {
        RemoveGuestNpc();
        var guest = _state.Guest!;
        _helper?.GameContent.InvalidateCache($"Characters/{GuestNpcId}");
        // A portrait this computer does not have (a custom picture of the other player): the closest one of the shared bank
        var bank = GrownChildPortraitBankService.Instance;
        if (!DrawnPortrait.IsHead(guest.Look.PortraitId) && !bank.TryGetEntry(guest.Look.PortraitId, out _))
            guest.Look.PortraitId = bank.RankPortraitsForAppearance(guest.Look).FirstOrDefault(p => !p.IsCustomUserFile)?.Id ?? string.Empty;

        var npc = new TravelGuestNpc(new AnimatedSprite($"Characters/{GuestNpcId}", 0, 16, 32), new Vector2(tile.X * 64f, tile.Y * 64f), loc.NameOrUniqueName, GuestNpcId)
        {
            displayName = guest.ChildName,
            SimpleNonVillagerNPC = true, // no gifts, no friendship, no villager events, no recruiting
            Portrait = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(new GrownChildProfile { ChildNpcId = GuestNpcId, Appearance = guest.Look })
        };
        loc.addCharacter(npc);
        npc.faceDirection(2);
        _guestNpc = npc;
        _lastGuestTile = tile;
    }

    private static bool CanStand(GameLocation loc, Point p)
    {
        return loc.isTileOnMap(p.X, p.Y)
            && loc.isTilePassable(new Vector2(p.X, p.Y))
            && !loc.IsTileOccupiedBy(new Vector2(p.X, p.Y), ignorePassables: CollisionMask.All)
            && loc.getLargeTerrainFeatureAt(p.X, p.Y) == null;
    }

    private static Point FindPorchTile(Farm farm)
    {
        Point door = farm.GetMainFarmHouseEntry();
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (1, 1), (-1, 1), (0, 1), (2, 1), (-2, 1), (0, 2) })
        {
            var p = new Point(door.X + dx, door.Y + dy);
            if (CanStand(farm, p))
                return p;
        }
        return new Point(door.X, door.Y + 1);
    }

    private static Point FindExitTile(Farm farm)
    {
        var warp = farm.warps.FirstOrDefault(w => w.TargetName == "BusStop") ?? farm.warps.FirstOrDefault();
        if (warp == null)
            return Point.Zero;
        int w = farm.Map.Layers[0].LayerWidth, h = farm.Map.Layers[0].LayerHeight;
        return new Point(Math.Clamp(warp.X, 0, w - 1), Math.Clamp(warp.Y, 0, h - 1));
    }

    private void TickGuest(ulong ticks)
    {
        var guest = _state.Guest;
        if (guest == null || !IsEnabled || Game1.eventUp || Game1.IsMultiplayer)
            return;

        int day = Today - guest.ArrivalTotalDay;
        if (day < 0)
            return;
        if (day > 1 || !IsQuietDay())
        {
            FinishGuest(announce: day == 1);
            return;
        }
        if (day == 0 && Game1.timeOfDay < ArrivalTime)
            return;

        var farm = Game1.getFarm();
        var house = Utility.getHomeOfFarmer(Game1.player);
        bool indoorsNow = day == 0 && Game1.timeOfDay >= IndoorsTime;
        if (_guestNpc?.currentLocation == null)
        {
            if (indoorsNow)
                SpawnGuest(house, GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(house, 3));
            else
                SpawnGuest(farm, FindPorchTile(farm));
            if (!guest.Announced)
            {
                guest.Announced = true;
                Notify("grown_child.travel.guest.hud");
                Game1.playSound("doorCreak");
            }
        }

        var npc = _guestNpc!;
        if (Game1.activeClickableMenu != null)
            return;
        TrackGuestProgress(npc);

        if (day == 1 || _guestOffended)
        {
            TickGuestGoodbye(npc, farm, guest);
            return;
        }
        if (indoorsNow)
        {
            TickGuestNight(npc, farm, house, ticks);
            return;
        }
        if (!guest.Greeted)
        {
            if (Game1.currentLocation == farm && Vector2.Distance(Game1.player.Tile, npc.Tile) < 7f)
                npc.faceGeneralDirection(Game1.player.Position);
            return;
        }
        if (GuestKeepsStall(npc, guest))
            return;
        Stroll(_guestNpc ?? npc, ticks, farm.GetMainFarmHouseEntry(), StrollRadius, speak: true);
    }

    private void TrackGuestProgress(NPC npc)
    {
        if (npc.controller == null || npc.TilePoint != _lastGuestTile)
        {
            _guestStillChecks = 0;
            _lastGuestTile = npc.TilePoint;
            return;
        }
        if (++_guestStillChecks < StuckChecks)
            return;
        _guestStillChecks = 0;
        npc.controller = null;
        npc.Halt();
    }

    /// <summary>Short walks, only while somebody is there to see them.</summary>
    private void Stroll(NPC npc, ulong ticks, Point center, int radius, bool speak)
    {
        if (npc.controller != null || ticks < _nextStrollTick || npc.currentLocation != Game1.currentLocation)
            return;
        _nextStrollTick = ticks + 240UL + (ulong)_strollRng.Next(300);
        if (speak && _strollRng.Next(3) == 0)
            npc.showTextAboveHead(T($"guest.admire.{1 + _strollRng.Next(3)}"));
        for (int i = 0; i < 8; i++)
        {
            var p = new Point(center.X + _strollRng.Next(-radius, radius + 1), center.Y + _strollRng.Next(-radius / 2, radius + 1));
            if (p != npc.TilePoint && CanStand(npc.currentLocation, p))
            {
                GrownChildNavigationService.Instance.TryAssignPath(npc, npc.currentLocation, p, avoidOccupiedTiles: true, maxExpansions: 2500, avoidWarpTiles: true);
                return;
            }
        }
    }

    private void TickGuestNight(NPC npc, Farm farm, GameLocation house, ulong ticks)
    {
        if (npc.currentLocation != house)
        {
            Point door = farm.GetMainFarmHouseEntry();
            bool atDoor = Math.Abs(npc.TilePoint.X - door.X) + Math.Abs(npc.TilePoint.Y - door.Y) <= 2;
            bool seen = Game1.currentLocation == farm;
            if (seen && !atDoor && Game1.timeOfDay < IndoorsTime + 100
                && (npc.controller != null || GrownChildNavigationService.Instance.TryAssignPath(npc, farm, door, maxExpansions: 6500)))
            {
                return;
            }
            SpawnGuest(house, GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(house, 3));
            return;
        }
        if (Game1.timeOfDay < SleepTime)
        {
            Stroll(npc, ticks, npc.TilePoint, 5, speak: false);
            return;
        }
        npc.controller = null;
        if (ticks >= _nextSleepTick)
        {
            _nextSleepTick = ticks + 600UL;
            npc.doEmote(Character.sleepEmote);
        }
    }

    private void TickGuestGoodbye(NPC npc, Farm farm, TravelGuestVisit guest)
    {
        if (!_guestLeaving)
        {
            if (!guest.Thanked && Game1.timeOfDay < LeaveTime)
                return;
            _guestLeaving = true;
        }
        // The host is usually standing right in front after the goodbye: never a wall
        npc.farmerPassesThrough = true;
        npc.isCharging = true;
        Point exit = FindExitTile(farm);
        bool arrived = Math.Abs(npc.TilePoint.X - exit.X) + Math.Abs(npc.TilePoint.Y - exit.Y) <= 2;
        if (arrived || Game1.currentLocation != farm || Game1.timeOfDay >= LastLeaveTime)
        {
            FinishGuest(announce: true);
            return;
        }
        if (npc.controller == null && !GrownChildNavigationService.Instance.TryAssignPath(npc, farm, exit, maxExpansions: 12000))
            FinishGuest(announce: true);
    }

    /// <summary>The night has come: the guest is out of the world before the save, and the second night ends the visit.</summary>
    private void EndGuestDay()
    {
        RemoveGuestNpc();
        if (_state.Guest != null && (_guestOffended || Today - _state.Guest.ArrivalTotalDay >= 1))
            FinishGuest(announce: false);
    }

    private void FinishGuest(bool announce)
    {
        var guest = _state.Guest;
        if (guest == null)
            return;
        _state.Guest = null;
        _state.LastGuestTotalDay = Today;
        bool sentAway = _guestOffended;
        _guestLeaving = false;
        _guestOffended = false;
        RemoveGuestNpc();
        if (guest.Greeted && !sentAway)
            RememberFairFriend(guest);
        if (!guest.IsTest)
            _state.PendingReports.Add(new TravelGuestReport { TripId = guest.TripId, Sold = guest.Sold, Reply = guest.Reply, Gift = guest.Gift });
        else if (guest.Gift != null)
            ReturnGoods(new[] { guest.Gift }); // a test visit goes nowhere: the present waits in the family menu
        if (announce)
            Notify("grown_child.travel.guest.hud_left", new { childName = guest.ChildName });
    }

    // ── Conversation ─────────────────────────────────────────────────────────────────────────────────────────

    internal void TalkToGuest(NPC npc)
    {
        if (TalkAtFair(npc))
            return;
        var guest = _state.Guest;
        if (guest == null)
            return;
        var tokens = new { childName = guest.ChildName, farmer = guest.Farmer, farm = guest.Farm };
        if (!guest.Greeted)
        {
            guest.Greeted = true;
            Say(npc, "guest.greet", tokens, () => ShowLetter(guest, () => Next("guest", () => OpenGuestMenu(npc))));
            return;
        }
        // Somebody else spoke in between and the letter never opened: it is handed over now
        if (!guest.LetterRead)
        {
            ShowLetter(guest, () => Next("guest", () => OpenGuestMenu(npc)));
            return;
        }
        if (Today > guest.ArrivalTotalDay && !guest.Thanked)
        {
            Say(npc, "guest.thanks", tokens, () =>
            {
                guest.Thanked = guest.Reply > 0;
                Next("guest", () => OpenGuestMenu(npc));
            });
            return;
        }
        OpenGuestMenu(npc);
    }

    private static void Say(NPC npc, string key, object? tokens, Action? after = null)
    {
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.DrawDialogue(new Dialogue(npc, null, T(key, tokens)));
        if (after != null)
            Game1.afterDialogues = () => after();
    }

    private static void ShowLetter(TravelGuestVisit guest, Action? after)
    {
        Next("guestletter", () =>
        {
            var tokens = new { childName = guest.ChildName, farmer = guest.Farmer, farm = guest.Farm };
            guest.LetterRead = true;
            string text = T($"letter.{guest.Letter}.text", tokens);
            // Checked when it arrived and once more now: the list of words or the host's choice may have changed since
            if (Instance._consent.ShowNotes && TravelNoteFilter.IsAcceptable(guest.Note))
                text += "^^" + T("note.ps", new { farmer = guest.Farmer, note = guest.Note });
            Game1.activeClickableMenu = new LetterViewerMenu(text)
            {
                exitFunction = after == null ? null : () => after()
            };
        });
    }

    private void OpenGuestMenu(NPC npc)
    {
        var guest = _state.Guest;
        if (guest == null)
            return;
        bool hasGoods = guest.Goods.Where((g, i) => g.Count > guest.Sold[i] && GetUnitPrice(g) > 0).Any();
        bool lastDay = Today > guest.ArrivalTotalDay;
        var tokens = new { childName = guest.ChildName, farmer = guest.Farmer };
        var options = new List<(string, string)>();
        if (hasGoods)
            options.Add(("buy", T("guest.opt.buy")));
        if (guest.Reply == 0)
            options.Add(("reply", T("guest.opt.reply", tokens)));
        if (guest.Gift == null)
            options.Add(("gift", T("guest.opt.gift", tokens)));
        options.Add(("letter", T("guest.opt.letter")));
        options.Add(("refuse", T("guest.opt.refuse")));
        options.Add(("bye", T(lastDay ? "guest.opt.farewell" : "guest.opt.bye")));

        Ask(npc.Name, T(hasGoods ? "guest.menu" : "guest.sold_out"), options, answer =>
        {
            switch (answer)
            {
                case "buy":
                    if (MoneyOriginService.IsOdd(Game1.player))
                    {
                        // Gold that fell from the sky: the guest will not take it, says so and walks home.
                        // The visit ends like any other, so the other farm still gets its news (nothing sold).
                        Next("guestodd", () => Say(npc, $"guest.dirty.{1 + Game1.random.Next(4)}", tokens, () =>
                        {
                            _guestOffended = true;
                            _guestLeaving = true;
                        }));
                        break;
                    }
                    Next("guestshop", () => OpenGuestShop(npc));
                    break;
                case "reply":
                    Next("guestreply", () => AskReply(npc));
                    break;
                case "gift":
                    Next("guestgift", () => GiveGift(npc));
                    break;
                case "letter":
                    ShowLetter(guest, null);
                    break;
                case "refuse":
                    Next("guestrefuse", () => AskRefuse());
                    break;
                default:
                    if (lastDay)
                    {
                        // Explicit goodbye: the news of the visit leaves after tonight's save
                        guest.Thanked = true;
                        _syncRequested = true;
                    }
                    break;
            }
        });
    }

    private void OpenGuestShop(NPC npc)
    {
        var guest = _state.Guest;
        if (guest == null)
            return;
        var stock = new Dictionary<ISalable, ItemStockInformation>();
        var index = new Dictionary<ISalable, int>();
        for (int i = 0; i < guest.Goods.Count; i++)
        {
            int left = guest.Goods[i].Count - guest.Sold[i];
            int price = GetUnitPrice(guest.Goods[i]);
            if (left <= 0 || price <= 0 || CreateItem(guest.Goods[i], 1, guest.Farmer) is not { } item)
                continue;
            stock[item] = new ItemStockInformation(price, left, stockMode: StardewValley.GameData.Shops.LimitedStockMode.None);
            index[item] = i;
        }
        Game1.activeClickableMenu = new ShopMenu("VB_TravelGuest", stock, 0, null, (salable, _, count, _) =>
        {
            if (index.TryGetValue(salable, out int i))
                guest.Sold[i] = Math.Min(guest.Goods[i].Count, guest.Sold[i] + count);
            return false;
        })
        {
            portraitTexture = npc.Portrait,
            potraitPersonDialogue = Game1.parseText(T("guest.shop"), Game1.dialogueFont, 304)
        };
    }

    /// <summary>The host hands over what is in hand: one small present per visit, for the parent of the guest.</summary>
    private void GiveGift(NPC npc)
    {
        var guest = _state.Guest;
        if (guest == null || guest.Gift != null)
            return;
        var held = Game1.player.ActiveObject;
        if (held == null || !IsGoodForTrip(held))
        {
            Say(npc, "guest.gift_none", null);
            return;
        }
        var gift = CleanGift(held.ItemId, held.Stack, held.Quality);
        if (gift == null)
        {
            Say(npc, "guest.gift_too_much", null);
            return;
        }
        string name = held.DisplayName;
        Ask(npc.Name, T("guest.gift_question", new { count = gift.Count, gift = name, farmer = guest.Farmer }), new[] { ("yes", T("opt.yes")), ("no", T("opt.no")) }, answer =>
        {
            // Checked again: the hand may hold something else by now
            if (answer != "yes" || _state.Guest != guest || guest.Gift != null || Game1.player.ActiveObject != held || held.Stack < gift.Count)
                return;
            if (held.Stack == gift.Count)
                Game1.player.removeItemFromInventory(held);
            else
                held.Stack -= gift.Count;
            guest.Gift = gift;
            Game1.playSound("coin");
            Next("guestgiftkept", () => Say(npc, "guest.gift_kept", new { farmer = guest.Farmer }));
        });
    }

    private void AskReply(NPC npc)
    {
        var guest = _state.Guest;
        if (guest == null)
            return;
        var options = new List<(string, string)>();
        for (int i = 1; i <= LetterCount; i++)
            options.Add(($"reply_{i}", T($"reply.{i}.label")));
        options.Add(("cancel", T("opt.close")));
        Ask(npc.Name, T("reply_question", new { farmer = guest.Farmer }), options, answer =>
        {
            if (!answer.StartsWith("reply_", StringComparison.Ordinal) || !int.TryParse(answer.AsSpan(6), out int reply))
                return;
            guest.Reply = reply;
            Next("guestkept", () => Say(npc, "guest.reply_kept", null));
        });
    }

    private void AskRefuse()
    {
        var guest = _state.Guest;
        if (guest == null)
            return;
        Ask(GuestNpcId, T("guest.refuse_question", new { childName = guest.ChildName }), new[] { ("yes", T("opt.yes")), ("no", T("opt.no")) }, answer =>
        {
            if (answer != "yes")
                return;
            if (guest.Gift != null)
            {
                // Sent away: the present stays here
                ReturnGoods(new[] { guest.Gift });
                guest.Gift = null;
            }
            if (!guest.IsTest && IsOnline)
                Post("refuse", new { tripId = guest.TripId }, _ => { });
            FinishGuest(announce: true);
        });
    }
}
